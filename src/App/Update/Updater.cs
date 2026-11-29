using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace NotasyonOtomasyonu.App.Update;

/// <summary>GitHub'daki bir sürüm: numarası, notları ve Windows paketi.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string HtmlUrl, DateTime? Published,
                                 string ZipUrl, string ZipName, long ZipSize, string? ShaUrl,
                                 string? SetupUrl = null, string? SetupName = null, long SetupSize = 0)
{
    /// <summary>Sürümde kurulum programı (Velopack Setup) var mı: taşınabilir exe'den kurulu sürüme geçiş için.</summary>
    public bool HasSetup => SetupUrl is not null && SetupName is not null;
}

/// <summary>
/// Uygulama içinden güncelleme. Son sürüm GitHub'dan sorulur (herkese açık sürüm listesi; kimlik
/// bilgisi gönderilmez); yeniyse Windows ZIP paketi indirilir, SHA-256 özeti sürümdeki .sha256
/// dosyasıyla doğrulanır ve paket geçici klasöre açılır. Uygulanırken çalışan exe yeniden adlandırılır
/// (Windows çalışan dosyanın adını değiştirmeye izin verir, silmeye değil), yenisi yerine kopyalanır ve
/// program yeni sürümle yeniden başlar; eski dosya sonraki açılışta silinir. Pakette yalnız exe ve yazı
/// tipleri vardır: exe yanındaki config.json, şablonlar ve çıktılar olduğu gibi kalır.
/// </summary>
public static class Updater
{
    public const string Repo = "TunahanDilercan/chess-scoresheet-printer";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    private const string OldSuffix = ".old";

    /// <summary>
    /// Sürüm bilgisinin adresi. CSP_UPDATE_API ortam değişkeniyle değiştirilebilir (yerel deneme sunucusu
    /// ya da ayna); yoksa GitHub'daki son sürüm.
    /// </summary>
    public static string ApiUrl => Environment.GetEnvironmentVariable("CSP_UPDATE_API") is { Length: > 0 } u
        ? u : $"https://api.github.com/repos/{Repo}/releases/latest";

    /// <summary>Çalışan sürüm (üç haneli).</summary>
    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ChessScoresheetPrinter", Current.ToString()));
        return http;
    }

    /// <summary>
    /// Yeni sürüm denetimi: kurulu sürümde Velopack paket listesinden (indirilecek boyut da hesaplanır), taşınabilir
    /// exe'de GitHub sürüm bilgisinden. Güncelse kullanılan sürümün bilgisi döner.
    /// </summary>
    public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
    {
        if (!Velo.IsInstalled) return await LatestAsync(ct).ConfigureAwait(false);
        var plan = await Task.Run(Velo.PlanAsync, ct).ConfigureAwait(false);
        Velo.LastPlan = plan;
        if (plan is not null) return Velo.ToRelease(plan);
        // Güncel: "bu sürümde neler var" notları GitHub'daki aynı sürümün kaydından (alınamazsa notsuz).
        ReleaseInfo? gh = null;
        try { gh = await LatestAsync(ct).ConfigureAwait(false); } catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { }
        return CurrentRelease(gh);
    }

    /// <summary>Kullanılan sürümün bilgisi: GitHub'daki son sürüm bu sürümse onun notu ve tarihi.</summary>
    public static ReleaseInfo CurrentRelease(ReleaseInfo? latest)
        => latest is not null && latest.Version == Current
            ? new ReleaseInfo(Current, latest.Tag, latest.Notes, latest.HtmlUrl, latest.Published, "", "", 0, null)
            : new ReleaseInfo(Current, "v" + Current, "", ReleasesPage, null, "", "", 0, null);

    /// <summary>GitHub'daki son yayımlanmış sürüm (taslak/ön sürüm değil). Windows paketi yoksa null.</summary>
    public static async Task<ReleaseInfo?> LatestAsync(CancellationToken ct = default)
    {
        using var http = NewClient(TimeSpan.FromSeconds(20));
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return Parse(doc.RootElement);
    }

    /// <summary>GitHub sürüm JSON'undan bilgi (test edilebilsin diye ayrı).</summary>
    public static ReleaseInfo? Parse(JsonElement r)
    {
        var tag = r.GetProperty("tag_name").GetString() ?? "";
        if (ParseVersion(tag) is not { } version) return null;
        string? zipUrl = null, zipName = null, shaUrl = null, setupUrl = null, setupName = null;
        long size = 0, setupSize = 0;
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            if (name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)) { zipUrl = url; zipName = name; size = a.GetProperty("size").GetInt64(); }
            else if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)) shaUrl = url;
            else if (name.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase)) { setupUrl = url; setupName = name; setupSize = a.GetProperty("size").GetInt64(); }
        }
        if (zipUrl is null) return null;
        DateTime? published = r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTime(out var d) ? d.ToLocalTime() : null;
        return new ReleaseInfo(version, tag, r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                               r.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage,
                               published, zipUrl, zipName!, size, shaUrl, setupUrl, setupName, setupSize);
    }

    /// <summary>"v1.6.0" → 1.6.0; tanınmazsa null.</summary>
    public static Version? ParseVersion(string? tag)
    {
        var s = (tag ?? "").Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) s = s[..cut];
        if (!Version.TryParse(s, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static bool IsNewer(ReleaseInfo r) => r.Version > Current;

    /// <summary>
    /// Paketi indirir, özetini doğrular ve geçici klasöre açar; açılan klasörü döndürür.
    /// <paramref name="progress"/>: (indirilen, toplam) bayt.
    /// </summary>
    public static async Task<string> DownloadAsync(ReleaseInfo r, IProgress<(long Done, long Total)>? progress, CancellationToken ct = default)
    {
        var work = NewWorkDir(r);
        var zip = Path.Combine(work, r.ZipName);

        using var http = NewClient(TimeSpan.FromMinutes(15));
        try
        {
            await DownloadFileAsync(http, r.ZipUrl, zip, r.ZipSize, progress, ct).ConfigureAwait(false);
            await VerifyAsync(http, r, zip, r.ZipName, ct).ConfigureAwait(false);
        }
        catch { TryDelete(work); throw; }

        var extract = Path.Combine(work, "paket");
        ZipFile.ExtractToDirectory(zip, extract);
        if (FindExe(extract) is null)
            throw new InvalidDataException("Pakette ChessScoresheetPrinter.exe bulunamadı.");
        return extract;
    }

    /// <summary>
    /// .sha256 dosyasından bir dosyanın özeti. Dosya "özet  ad" satırlarından oluşur (ilk satır ZIP paketi:
    /// eski sürümler yalnız ilk sözcüğü okur). Yalnız tam dosya adıyla eşleşen ve 64 onaltılık karakter olan özet
    /// kabul edilir; dosyada tek bir adsız özet varsa o (belirsizlik yok). Bulunamazsa boş: indirme doğrulanmaz, durur.
    /// </summary>
    public static string ExpectedSha(string text, string fileName)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries))
                        .Where(p => p.Length > 0).ToList();
        foreach (var parts in lines)
            if (parts.Length > 1 && string.Equals(parts[^1], fileName, StringComparison.OrdinalIgnoreCase))
                return IsSha256(parts[0]) ? parts[0].ToLowerInvariant() : "";
        return lines.Count == 1 && lines[0].Length == 1 && IsSha256(lines[0][0]) ? lines[0][0].ToLowerInvariant() : "";
    }

    private static bool IsSha256(string s) => s.Length == 64 && s.All(Uri.IsHexDigit);

    /// <summary>Her indirmeye ayrı geçici klasör (aynı sürümü iki pencere indirse de birbirini silmez).</summary>
    private static string NewWorkDir(ReleaseInfo r)
    {
        var work = Path.Combine(Path.GetTempPath(), $"ChessScoresheetPrinter-update-{r.Version}-{Guid.NewGuid():N}"[..^24]);
        Directory.CreateDirectory(work);
        return work;
    }

    private static void TryDelete(string dir) { try { Directory.Delete(dir, recursive: true); } catch { } }

    /// <summary>İndirme sırasında bu kadar süre hiç veri gelmezse indirme durur (bağlantı takıldı).</summary>
    internal static TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    private static async Task DownloadFileAsync(HttpClient http, string url, string path, long expectedSize,
                                                IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? expectedSize;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(path);
        var buf = new byte[1 << 16];
        long done = 0;
        while (true)
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(StallTimeout);
            int n;
            try { n = await src.ReadAsync(buf, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"İndirme {StallTimeout.TotalSeconds:0} saniyedir ilerlemiyor; bağlantıyı denetleyip yeniden deneyin.");
            }
            if (n == 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            progress?.Report((done, total));
        }
    }

    /// <summary>Özet doğrulaması zorunlu: özet bulunamaz ya da tutmazsa dosya kullanılmaz.</summary>
    private static async Task VerifyAsync(HttpClient http, ReleaseInfo r, string file, string name, CancellationToken ct)
    {
        string expected = "";
        if (r.ShaUrl is not null)
            expected = ExpectedSha(await http.GetStringAsync(r.ShaUrl, ct).ConfigureAwait(false), name);
        if (expected.Length != 64)
            throw new InvalidDataException("Bu sürümde indirilen dosyanın özeti (SHA-256) bulunamadı; güvenlik için güncelleme uygulanmadı. " +
                                           "Yeni sürümü sürüm sayfasından elle indirebilirsiniz.");
        string actual;
        await using (var fs = File.OpenRead(file)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
        if (expected != actual)
            throw new InvalidDataException("İndirilen dosyanın özeti (SHA-256) sürümdekiyle tutmuyor; dosya bozuk inmiş olabilir. Güncelleme uygulanmadı, lütfen yeniden deneyin.");
    }

    /// <summary>
    /// Kurulum programını (Setup.exe) indirir ve özetini doğrular; dosyanın yolunu döndürür. Program kendisi
    /// indirdiği için dosyada "internetten indirildi" işareti olmaz: Windows kurulumda ayrıca uyarmaz.
    /// </summary>
    public static async Task<string> DownloadSetupAsync(ReleaseInfo r, IProgress<(long Done, long Total)>? progress, CancellationToken ct = default)
    {
        if (!r.HasSetup) throw new InvalidOperationException("Bu sürümde kurulum programı yok.");
        var work = NewWorkDir(r);
        var setup = Path.Combine(work, r.SetupName!);
        using var http = NewClient(TimeSpan.FromMinutes(15));
        try
        {
            await DownloadFileAsync(http, r.SetupUrl!, setup, r.SetupSize, progress, ct).ConfigureAwait(false);
            await VerifyAsync(http, r, setup, r.SetupName!, ct).ConfigureAwait(false);   // doğrulanmayan kurulum çalıştırılmaz
        }
        catch { TryDelete(work); throw; }
        return setup;
    }

    /// <summary>
    /// Kurulumu başlatır (çağıran ardından programı kapatır). Kurulum %LocalAppData%\ChessScoresheetPrinter'a kurar,
    /// masaüstü ve Başlat menüsüne kısayol koyar ve yeni programı açar; ayarlar %APPDATA%'da aynen kalır.
    /// </summary>
    public static void RunSetup(string setupExe)
        => Process.Start(new ProcessStartInfo(setupExe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setupExe)! });

    /// <summary>Kurulu sürümün exe'si (Setup ile kurulduysa): %LocalAppData%\ChessScoresheetPrinter\current.</summary>
    public static string InstalledExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                      "ChessScoresheetPrinter", "current", "ChessScoresheetPrinter.exe");

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool DeleteFileW(string path);

    /// <summary>
    /// "İnternetten indirildi" işaretini (Zone.Identifier) kaldırır: ZIP tarayıcıyla indirilip açıldıysa Windows her
    /// açılışta "Bu dosyayı çalıştırmak istiyor musunuz?" diye sorar. Kullanıcı programı bir kez açtıktan sonra
    /// sorulmasın diye exe'nin ve yanındaki yazı tiplerinin işareti silinir (Dosya → Özellikler → "Engellemeyi kaldır" ile aynı).
    /// Kaç dosyanın işareti kaldırıldığını döndürür.
    /// </summary>
    public static int Unblock(string dir, string exe)
    {
        int n = 0;
        var files = new List<string> { exe };
        try
        {
            var fonts = Path.Combine(dir, "LatoFont");
            if (Directory.Exists(fonts)) files.AddRange(Directory.EnumerateFiles(fonts, "*", SearchOption.AllDirectories));
        }
        catch { }
        foreach (var f in files)
            try { if (DeleteFileW(f + ":Zone.Identifier")) n++; } catch { }
        return n;
    }

    private static string? FindExe(string dir)
        => Directory.EnumerateFiles(dir, "ChessScoresheetPrinter.exe", SearchOption.AllDirectories).FirstOrDefault();

    /// <summary>
    /// Açılmış paketi programın klasörüne kurar ve yeni sürümü başlatır (çağıran ardından programı kapatır).
    /// Hata olursa eski exe geri konur ve hata fırlatılır.
    /// </summary>
    public static void Install(string extractDir, string? targetExe = null, bool restart = true)
    {
        var exe = targetExe ?? Environment.ProcessPath ?? throw new InvalidOperationException("Programın yolu bulunamadı.");
        var appDir = Path.GetDirectoryName(exe)!;
        var newExe = FindExe(extractDir)!;
        var root = Path.GetDirectoryName(newExe)!;   // paket kökü (exe'nin bulunduğu klasör)
        var old = exe + OldSuffix;

        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);                         // çalışan exe'nin adı değişir; dosya kilidi sürer
        try
        {
            File.Copy(newExe, exe);
            // Paketteki diğer dosyalar (yazı tipleri vb.) üzerine yazılır; pakette olmayanlara dokunulmaz.
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(f, newExe, StringComparison.OrdinalIgnoreCase)) continue;
                var rel = Path.GetRelativePath(root, f);
                if (rel.Equals("config.json", StringComparison.OrdinalIgnoreCase)) continue; // ayarlar asla ezilmez
                var dest = Path.Combine(appDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest, overwrite: true);
            }
        }
        catch
        {
            try { if (File.Exists(exe)) File.Delete(exe); File.Move(old, exe); } catch { /* geri alma da olmadıysa eski dosya .old adıyla durur */ }
            throw;
        }
        if (!restart) return;
        // Yeni sürüm bu sürecin kapanmasını bekler (config.json'u ikisi aynı anda yazmasın), sonra eski exe'yi siler.
        Process.Start(new ProcessStartInfo(exe, $"--updated {Current} --wait {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = appDir });
    }

    /// <summary>Program klasörüne yazılabiliyor mu (Program Files gibi korumalı klasörde değilse).</summary>
    public static bool CanWriteAppDir()
    {
        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory)!;
            var probe = Path.Combine(dir, ".update-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Önceki güncellemeden kalanları siler (açılışta): eski exe ve geçici klasördeki indirilmiş paket.
    /// Eski süreç henüz kapanmadıysa sonraki açılışa kalır.
    /// </summary>
    public static void CleanupOld()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is not null && File.Exists(exe + OldSuffix)) File.Delete(exe + OldSuffix);
        }
        catch { /* sonra */ }
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Path.GetTempPath(), "ChessScoresheetPrinter-update-*"))
                if (DateTime.Now - Directory.GetLastWriteTime(d) > TimeSpan.FromHours(1))   // başka pencerede süren indirmeye dokunma
                    try { Directory.Delete(d, recursive: true); } catch { /* kullanımda */ }
        }
        catch { /* sonra */ }
    }
}
