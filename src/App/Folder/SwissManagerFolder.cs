using NotasyonOtomasyonu.Parsers;

namespace NotasyonOtomasyonu.App.Folder;

/// <summary>Klasördeki bir .TUNx dosyasının durumu (değişmez anlık görüntü).</summary>
public sealed record TunxEntry(
    string Path,
    TunxFile? File,        // son sağlam okuma (dosya yazılırken ya da bozukken de korunur)
    string? Error,         // son okumanın sorunu (null = son okuma başarılı)
    bool Pending,          // değişiklik bildirildi, yeniden okuma henüz bitmedi: bu kategoride baskı bekler
    DateTime? ReadAt)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Klasörde değişen dosya. Ad değişikliğinde <see cref="OldPath"/> eski yoldur; silinmişse <see cref="Removed"/>.</summary>
public sealed record FolderChange(string Path, string? OldPath = null, bool Removed = false, bool Rescanned = false);

/// <summary>
/// Swiss-Manager turnuva klasörü: klasördeki bireysel .TUNx dosyalarını SALT OKUNUR okur ve değişiklikleri izler.
/// Klasöre hiçbir şey yazılmaz, dosyalar kilitlenmez (okuyup hemen kapatılır). Değişiklik bildirimi gelince dosya
/// "bekliyor" olarak işaretlenir (baskı bekletilir), birden çok bildirim birleştirilir, dosya yazılırken okunamazsa
/// kısa aralıklarla yeniden denenir; okunamazsa son sağlam veri korunur. Ağ klasörü ve USB'de bildirim
/// güvenilmez olabildiği için ayrıca belirli aralıkla boyut ve değişiklik zamanı denetlenir.
/// </summary>
public sealed class SwissManagerFolder : IDisposable
{
    public string Dir { get; }
    private readonly SynchronizationContext? _ctx;
    private readonly TimeSpan _debounce;
    private readonly object _gate = new();
    private readonly Dictionary<string, TunxEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long Len, DateTime Stamp)> _stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _timers = new(StringComparer.OrdinalIgnoreCase);
    private readonly FileSystemWatcher? _watcher;
    private readonly System.Threading.Timer? _poll;
    private bool _disposed;

    /// <summary>Değişiklik (arayüz iş parçacığında, bağlam verildiyse).</summary>
    public event EventHandler<FolderChange>? Changed;

    /// <summary>Klasöre erişilebiliyor mu (USB çıkarıldı, ağ koptu → false; son okunanlar korunur).</summary>
    public bool Available { get; private set; } = true;

    /// <summary>Silinmiş görünen dosya için ikinci bakıştan önceki bekleme (kaydederken sil + yeniden oluştur).</summary>
    internal static TimeSpan DeleteGrace = TimeSpan.FromMilliseconds(600);

    /// <summary>Taramada aynı anda okunan en çok dosya.</summary>
    internal const int MaxParallelReads = 4;

    /// <summary>Toplam dosya okuma sayısı (bildirimlerin birleştirildiğini sınamak için).</summary>
    public int Reads => Volatile.Read(ref _reads);
    private int _reads;

    /// <summary>Yazılırken okunamayan dosyada bekleme aralıkları (toplam ~4 sn).</summary>
    internal static TimeSpan[] RetryDelays = { TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) };

    public SwissManagerFolder(string dir, SynchronizationContext? ctx = null, TimeSpan? debounce = null, TimeSpan? poll = null, bool watch = true)
    {
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"Klasör bulunamadı: {dir}");
        Dir = Path.GetFullPath(dir);
        _ctx = ctx;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(400);
        if (!watch) return;
        try
        {
            _watcher = new FileSystemWatcher(Dir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024
            };
            _watcher.Filters.Add("*.tunx");
            _watcher.Changed += (_, e) => Touch(e.FullPath);
            _watcher.Created += (_, e) => Touch(e.FullPath);
            _watcher.Deleted += (_, e) => Touch(e.FullPath);   // kaydederken silip yeniden yazılabilir: okuma anında karar verilir
            _watcher.Renamed += (_, e) => Renamed(e.OldFullPath, e.FullPath);
            _watcher.Error += (_, _) => _ = RescanAsync();   // bildirim taştı: baştan tara
            _watcher.EnableRaisingEvents = true;
        }
        catch { _watcher = null; /* izleme kurulamadı: yalnız aralıklı denetim */ }
        var every = poll ?? TimeSpan.FromSeconds(5);
        _poll = new System.Threading.Timer(_ => PollOnce(), null, every, every);
    }

    /// <summary>Klasördeki .TUNx dosyaları (ada göre sıralı).</summary>
    public IReadOnlyList<TunxEntry> Entries
    {
        get { lock (_gate) return _entries.Values.OrderBy(e => e.FileName, StringComparer.CurrentCultureIgnoreCase).ToList(); }
    }

    public TunxEntry? Get(string path) { lock (_gate) return _entries.GetValueOrDefault(path); }

    private readonly Dictionary<string, string> _renames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Dosyanın ad değişiklikleri izlenerek bugünkü yolu (art arda değişiklikler dahil); bilinmiyorsa null.</summary>
    public string? RenamedTo(string oldPath)
    {
        lock (_gate)
        {
            string? cur = null;
            for (int i = 0; i < 16 && _renames.TryGetValue(cur ?? oldPath, out var next); i++) cur = next;
            return cur is not null && _entries.ContainsKey(cur) ? cur : null;
        }
    }

    private static bool IsTunx(string path)
        => string.Equals(Path.GetExtension(path), ".tunx", StringComparison.OrdinalIgnoreCase)
           && !Path.GetFileName(path).StartsWith("~", StringComparison.Ordinal);

    private IEnumerable<string> ListFiles()
    {
        try { return Directory.EnumerateFiles(Dir, "*.tunx", SearchOption.TopDirectoryOnly).Where(IsTunx).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Klasörü baştan tarar ve bütün dosyaları yeniden okur (ilk açılış, F5).</summary>
    public async Task RescanAsync()
    {
        if (!Directory.Exists(Dir))
        {
            // Klasöre erişilemiyor: son okunan veriler korunur, kategoriler silinmez.
            Available = false;
            Raise(new FolderChange(Dir, Rescanned: true));
            return;
        }
        Available = true;
        var files = ListFiles().ToList();
        lock (_gate)
        {
            foreach (var gone in _entries.Keys.Where(k => !files.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            { _entries.Remove(gone); _stamps.Remove(gone); }
            foreach (var f in files)
                _entries[f] = (_entries.GetValueOrDefault(f) ?? new TunxEntry(f, null, null, false, null)) with { Pending = true };
        }
        // En çok 4 dosya aynı anda (ağ klasöründe/USB'de onlarca dosyayı birden açmak diski ve ağı boğar).
        using var gate = new SemaphoreSlim(MaxParallelReads);
        await Task.WhenAll(files.Select(async f =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try { await ReadAndStore(f).ConfigureAwait(false); }
            finally { gate.Release(); }
        })).ConfigureAwait(false);
        Raise(new FolderChange(Dir, Rescanned: true));
    }

    /// <summary>Değişiklik bildirimi: dosya hemen "bekliyor" olur, okuma kısa bir sessizlikten sonra yapılır.</summary>
    internal void Touch(string path)
    {
        if (_disposed || !IsTunx(path)) return;
        CancellationTokenSource cts;
        bool wasPending;
        lock (_gate)
        {
            wasPending = _entries.TryGetValue(path, out var cur) && cur.Pending;
            _entries[path] = (cur ?? new TunxEntry(path, null, null, false, null)) with { Pending = true };
            if (_timers.Remove(path, out var old)) old.Cancel();
            _timers[path] = cts = new CancellationTokenSource();
        }
        if (!wasPending) Raise(new FolderChange(path));   // arayüz baskıyı hemen bekletsin
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(_debounce, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }   // yeni bildirim geldi: o okuyacak
            lock (_gate) { if (_timers.TryGetValue(path, out var c) && c == cts) _timers.Remove(path); }
            await ReadAndStore(path).ConfigureAwait(false);
            Raise(new FolderChange(path));
        });
    }

    private void Remove(string path)
    {
        if (!IsTunx(path)) return;
        lock (_gate)
        {
            if (_timers.Remove(path, out var t)) t.Cancel();
            if (!_entries.Remove(path)) return;
            _stamps.Remove(path);
        }
        Raise(new FolderChange(path, Removed: true));
    }

    private void Renamed(string oldPath, string newPath)
    {
        if (IsTunx(oldPath) && !IsTunx(newPath)) { Touch(oldPath); return; }   // ör. yedeğe çevrildi; yerine yenisi gelebilir
        if (!IsTunx(oldPath)) { Touch(newPath); return; }                       // geçici dosyadan yerine kondu
        TunxEntry? moved = null;
        lock (_gate)
        {
            _renames[oldPath] = newPath;   // olay arayüze gecikmeli ulaşsa da seçim yeni ada taşınabilsin
            if (_entries.Remove(oldPath, out var e)) moved = e with { Path = newPath };
            _stamps.Remove(oldPath);
            if (_timers.Remove(oldPath, out var t)) t.Cancel();
            if (moved is not null && IsTunx(newPath)) _entries[newPath] = moved;
        }
        if (!IsTunx(newPath)) { if (moved is not null) Raise(new FolderChange(oldPath, Removed: true)); return; }
        Raise(new FolderChange(newPath, OldPath: oldPath));
        Touch(newPath);   // içerik de değişmiş olabilir (geçici dosyadan yerine konma)
    }

    /// <summary>Aralıklı denetim: bildirimi kaçan ekleme, silme ve değişiklikleri yakalar.</summary>
    internal void PollOnce()
    {
        if (_disposed) return;
        if (!Directory.Exists(Dir))
        {
            if (Available) { Available = false; Raise(new FolderChange(Dir, Rescanned: true)); }
            return;
        }
        if (!Available) { _ = RescanAsync(); return; }   // erişim geri geldi: baştan tara
        var files = ListFiles().ToList();
        List<string> gone, changed = new();
        lock (_gate)
        {
            gone = _entries.Keys.Where(k => !files.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var f in files)
            {
                (long, DateTime) now;
                try { var fi = new FileInfo(f); now = (fi.Length, fi.LastWriteTimeUtc); } catch { continue; }
                if (!_entries.ContainsKey(f) || !_stamps.TryGetValue(f, out var was) || was != now)
                    if (!_timers.ContainsKey(f)) changed.Add(f);
            }
        }
        foreach (var g in gone) Touch(g);      // silinme okuma anında doğrulanır
        foreach (var c in changed) Touch(c);
    }

    /// <summary>Okur (yazılıyorsa bekleyip yeniden dener) ve sonucu saklar; son sağlam veri korunur.</summary>
    private async Task ReadAndStore(string path)
    {
        TunxFile? file = null;
        string? error = null;
        (long, DateTime)? stamp = null;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    await Task.Delay(DeleteGrace).ConfigureAwait(false);   // kaydederken silinip yeniden yazılıyor olabilir
                    fi = new FileInfo(path);
                    if (!fi.Exists) { if (Directory.Exists(Dir)) Remove(path); return; }
                }
                var s = (fi.Length, fi.LastWriteTimeUtc);
                stamp = s;
                Interlocked.Increment(ref _reads);
                file = TunxReader.Read(path);
                error = null;
                break;
            }
            catch (FileNotFoundException) when (attempt < RetryDelays.Length) { await Task.Delay(RetryDelays[attempt]).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ParseException)
            {
                error = ex.Message;   // yarım yazılmış dosya da ParseException verebilir: biraz bekleyip yeniden dene
                if (attempt >= RetryDelays.Length || _disposed) break;
                await Task.Delay(RetryDelays[attempt]).ConfigureAwait(false);
            }
        }
        lock (_gate)
        {
            if (!_entries.TryGetValue(path, out var cur)) cur = new TunxEntry(path, null, null, false, null);
            bool stillWaiting = _timers.ContainsKey(path);   // okurken yeni bildirim geldi: o tamamlayacak
            _entries[path] = file is not null
                ? cur with { File = file, Error = null, Pending = stillWaiting, ReadAt = DateTime.Now }
                : cur with { Error = error, Pending = stillWaiting };
            if (stamp is { } st) _stamps[path] = st;   // okunamasa da: dosya değişmedikçe yeniden denenmez
        }
    }

    private void Raise(FolderChange change)
    {
        if (_disposed) return;
        var h = Changed;
        if (h is null) return;
        if (_ctx is null) h(this, change);
        else _ctx.Post(_ => { if (!_disposed) h(this, change); }, null);
    }

    public void Dispose()
    {
        _disposed = true;
        _poll?.Dispose();
        if (_watcher is not null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); }
        lock (_gate) { foreach (var t in _timers.Values) t.Cancel(); _timers.Clear(); }
    }
}
