using System.Runtime.InteropServices;
using NotasyonOtomasyonu.Core;

namespace NotasyonOtomasyonu.App;

/// <summary>
/// Kullanıcı verisinin yeri. Varsayılan %APPDATA%\ChessScoresheetPrinter: config.json (ayarlar ve
/// şablonlar) ile kullanıcının eklediği dosyalar (cards: afiş, badges: logo ve fotoğraflar, reports:
/// rapor şablonları, templates: notasyon kağıdı görselleri). Güncellemede, exe başka klasöre taşınınca
/// ya da yeni sürüm ayrı klasöre kurulunca hiçbiri kaybolmaz.
/// Exe yanında "portable" adlı dosya varsa (USB bellekle taşınabilir kullanım) exe klasörü; CSP_CONFIG_DIR
/// ortam değişkeni verilmişse o klasör (testler) kullanılır. AppData'da henüz ayar yoksa exe yanındaki eski
/// config.json oraya bir kez kopyalanır (eskisi yedek olarak yerinde kalır); eski dosyalar
/// <see cref="MigrateAssets"/> ile taşınır.
/// </summary>
internal static class AppPaths
{
    public const string FolderName = "ChessScoresheetPrinter";
    private static readonly string[] AssetFolders = { "cards", "badges", "reports", "templates" };

    /// <summary>Kullanıcı verisi klasörü (config.json ve eklenen dosyalar).</summary>
    public static string DataDir { get; private set; } = AppContext.BaseDirectory;

    /// <summary>
    /// Üretilen PDF ve raporların varsayılan klasörü: veri klasöründe (güncellemede silinmez). Eskiden program
    /// klasöründeydi; kurulu sürümde Velopack o klasörü her güncellemede değiştirdiği için dosyalar kaybolabiliyordu.
    /// </summary>
    public static string OutputDir => Path.Combine(DataDir, "outputs");

    /// <summary>
    /// Program klasöründeki eski "outputs" dosyalarını yeni çıktı klasörüne kopyalar (kaynak yerinde kalır).
    /// Yeniden çalıştırılabilir: aynı içerikli dosya atlanır, aynı adla farklı içerik "ad (2).pdf" olarak kopyalanır.
    /// Döner: kopyalanan dosya sayısı ve (varsa) sorun.
    /// </summary>
    public static (int Copied, string? Problem) MigrateOutputs(string baseDir) => MigrateOutputs(baseDir, OutputDir);

    /// <summary>
    /// Kurulu sürüm güncellenirken (Velopack) eski program klasörü önce packages\VelopackTemp\tmp_* altına yedeklenir,
    /// yeni sürümün "güncellendi" kancası çalışır, yedek ancak ondan sonra silinir. 1.7.6 ve öncesi çıktıları program
    /// klasörüne (current\outputs) yazıyordu: kanca o yedekteki çıktıları veri klasörüne taşır (aynı diskte anında;
    /// kancanın süresi kısıtlı). <paramref name="currentDir"/>: yeni sürümün klasörü (…\current).
    /// </summary>
    public static (int Copied, string? Problem) RescueOutputsAfterUpdate(string currentDir) => RescueOutputsAfterUpdate(currentDir, OutputDir);

    internal static (int Copied, string? Problem) RescueOutputsAfterUpdate(string currentDir, string target)
    {
        var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(currentDir));
        if (root is null) return (0, null);
        var temp = Path.Combine(root, "packages", "VelopackTemp");
        if (!Directory.Exists(temp)) return (0, null);
        int total = 0;
        string? problem = null;
        foreach (var backup in Directory.EnumerateDirectories(temp).Where(d => Directory.Exists(Path.Combine(d, "outputs"))))
        {
            var (n, p) = MigrateOutputs(backup, target, move: true);
            total += n;
            if (p is null) continue;
            // Veri klasörüne yazılamadı: kalanlar yedekle birlikte silinmesin, kurulum köküne (güncellemede dokunulmaz) taşınır.
            var fallback = FallbackOutputsDir(currentDir)!;
            var (m, p2) = MigrateOutputs(backup, fallback, move: true);
            total += m;
            problem ??= p2 is null
                ? $"{m} dosya veri klasörüne yazılamadı ({p}); {fallback} klasörüne taşındı"
                : $"{p}; yedek klasöre de taşınamadı: {p2}";
        }
        return (total, problem);
    }

    /// <summary>Kurtarılan çıktılar veri klasörüne yazılamazsa: kurulum kökünde "eski-ciktilar" (güncellemede silinmez).</summary>
    public static string? FallbackOutputsDir(string currentDir)
        => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(currentDir)) is { } root ? Path.Combine(root, "eski-ciktilar") : null;

    private const string RescueNote = "guncellemede-kurtarilan-ciktilar.txt";

    /// <summary>Kancada kurtarılan çıktıların sayısını not eder (kanca arayüz gösteremez; program açılınca söylenir).</summary>
    public static void NoteRescue((int Copied, string? Problem) r)
    {
        if (r.Copied == 0 && r.Problem is null) return;
        try { File.WriteAllText(Path.Combine(DataDir, RescueNote), $"{r.Copied}\n{r.Problem}"); } catch { }
    }

    /// <summary>Notu okuyup siler (bir kez gösterilir).</summary>
    public static (int Copied, string? Problem)? TakeRescueNote()
    {
        var path = Path.Combine(DataDir, RescueNote);
        try
        {
            if (!File.Exists(path)) return null;
            var lines = File.ReadAllText(path).Split('\n', 2);
            File.Delete(path);
            return (int.TryParse(lines[0], out var n) ? n : 0, lines.Length > 1 && lines[1].Trim().Length > 0 ? lines[1].Trim() : null);
        }
        catch { return null; }
    }

    internal static (int Copied, string? Problem) MigrateOutputs(string baseDir, string target, bool move = false)
    {
        var old = Path.Combine(baseDir, "outputs");
        if (!Directory.Exists(old) || SameDir(old, target)) return (0, null);
        int copied = 0;
        string? problem = null;
        foreach (var src in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
        {
            try
            {
                var rel = Path.GetRelativePath(old, src);
                var dst = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                var name = Path.GetFileNameWithoutExtension(dst);
                var ext = Path.GetExtension(dst);
                bool same = false;
                for (int i = 2; File.Exists(dst); i++)
                {
                    if (SameContent(src, dst)) { same = true; break; }
                    dst = Path.Combine(Path.GetDirectoryName(dst)!, $"{name} ({i}){ext}");
                }
                if (same) continue;
                if (move) { File.Move(src, dst); copied++; continue; }   // güncelleme yedeğinden: kaynak zaten silinecek
                File.Copy(src, dst);
                if (!SameContent(src, dst)) { problem ??= $"{rel} doğru kopyalanamadı"; continue; }
                copied++;
            }
            catch (Exception ex) { problem ??= ex.Message; }
        }
        return (copied, problem);
    }

    /// <summary>İki dosya aynı içerikte mi (önce boyut, eşitse SHA-256).</summary>
    internal static bool SameContent(string a, string b)
    {
        var fa = new FileInfo(a); var fb = new FileInfo(b);
        if (!fa.Exists || !fb.Exists || fa.Length != fb.Length) return false;
        using var sa = File.OpenRead(a);
        using var sb = File.OpenRead(b);
        return System.Security.Cryptography.SHA256.HashData(sa).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(sb));
    }

    /// <summary>Ayar dosyası.</summary>
    public static string ConfigFile { get; private set; } = Path.Combine(AppContext.BaseDirectory, "config.json");

    /// <summary>Taşınabilir kullanım: exe yanında "portable" dosyası var (ayarlar exe yanında; kuruluma geçilmez).</summary>
    public static bool IsPortableMode { get; private set; }

    /// <summary>Bu açılışta exe yanından taşındıysa eski config.json'un yolu.</summary>
    public static string? MigratedFrom { get; private set; }

    /// <summary>Veri klasörünü belirler (program başında bir kez).</summary>
    public static void Init(string baseDir)
    {
        var local = Path.Combine(baseDir, "config.json");
        DataDir = baseDir;
        ConfigFile = local;
        var env = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(env))
        {
            try { Directory.CreateDirectory(env); DataDir = env; ConfigFile = Path.Combine(env, "config.json"); return; }
            catch { /* geçersiz klasör: varsayılana düş */ }
        }
        IsPortableMode = File.Exists(Path.Combine(baseDir, "portable"));
        if (IsPortableMode) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "config.json");
            if (!File.Exists(path) && File.Exists(local))
            {
                File.Copy(local, path);
                MigratedFrom = local;
            }
            DataDir = dir;
            ConfigFile = path;
        }
        catch { /* AppData yazılamıyorsa eskisi gibi exe yanı */ }
    }

    /// <summary>
    /// Ayarlardaki dosya yollarını veri klasörüne taşır: exe klasöründeki afiş, logo, fotoğraf, rapor
    /// şablonu ve kağıt görselleri kopyalanır; başka yerden seçilmiş kağıt görselleri de templates'e
    /// kopyalanır (asıl dosya silinse ya da taşınsa da şablon bozulmasın). Yolu kırık bir dosya veri
    /// klasöründe aynı adla varsa ona bağlanır. Değişen yol sayısını döndürür.
    /// </summary>
    public static int MigrateAssets(AppConfig cfg, string baseDir)
    {
        int changed = 0;
        bool separate = !SameDir(baseDir, DataDir);
        if (separate)
            foreach (var f in AssetFolders)
                if (f != "templates") CopyTree(Path.Combine(baseDir, f), Path.Combine(DataDir, f));   // rapor şablonları adla tutulur

        string? Fix(string? path, string folder)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string? result = null;
            if (separate && Under(baseDir, path) is { } rel && AssetFolders.Contains(rel.Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase))
            {
                var dst = Path.Combine(DataDir, rel);
                if (!File.Exists(dst) && File.Exists(path)) TryCopy(path, dst);
                if (File.Exists(dst)) result = dst;
            }
            else if (!File.Exists(path))
            {
                // Taşınmış/silinmiş eski klasör: veri klasöründe aynı adla duruyorsa ona bağla
                var cand = Path.Combine(DataDir, folder, Path.GetFileName(path));
                if (File.Exists(cand)) result = cand;
            }
            if (result is null || string.Equals(result, path, StringComparison.OrdinalIgnoreCase)) return path;
            changed++;
            return result;
        }

        cfg.Cards.LogoPath = Fix(cfg.Cards.LogoPath, "cards");
        cfg.Cards.LogoSourcePath = Fix(cfg.Cards.LogoSourcePath, "cards");
        cfg.Badges.LogoPath = Fix(cfg.Badges.LogoPath, "badges");
        cfg.Badges.BannerPath = Fix(cfg.Badges.BannerPath, "badges");
        foreach (var k in cfg.Badges.Photos.Keys.ToList())
            cfg.Badges.Photos[k] = Fix(cfg.Badges.Photos[k], Path.Combine("badges", "photos"))!;
        foreach (var t in cfg.Templates.Append(cfg.Overlay))
        {
            var before = t.BackgroundImagePath;
            t.BackgroundImagePath = Fix(t.BackgroundImagePath, "templates");
            // Exe ve veri klasörü dışından seçilmiş görsel: kopyası templates'e
            if (t.BackgroundImagePath == before && t.BackgroundImagePath is { } bg && File.Exists(bg)
                && Under(DataDir, bg) is null && Under(baseDir, bg) is null)
            {
                t.BackgroundImagePath = KeepCopy(bg);
                if (t.BackgroundImagePath != bg) changed++;
            }
        }
        return changed;
    }

    /// <summary>Seçilen notasyon kağıdı görselinin veri klasöründeki kopyası (templates); kopyalanamazsa asıl yol.</summary>
    public static string KeepCopy(string source)
    {
        try
        {
            var dir = Path.Combine(DataDir, "templates");
            if (Under(dir, source) is not null) return source;
            Directory.CreateDirectory(dir);
            var name = Path.GetFileNameWithoutExtension(source);
            var ext = Path.GetExtension(source);
            var dst = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(dst) && !SameContent(dst, source); i++)   // aynı ad ve boyut yetmez: içerik (SHA-256) karşılaştırılır
                dst = Path.Combine(dir, $"{name}-{i}{ext}");
            if (!File.Exists(dst)) File.Copy(source, dst);
            return dst;
        }
        catch { return source; }
    }

    private static bool SameDir(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary><paramref name="path"/> <paramref name="dir"/> altındaysa göreli yolu; değilse null.</summary>
    private static string? Under(string dir, string path)
    {
        try
        {
            var rel = Path.GetRelativePath(Path.GetFullPath(dir), Path.GetFullPath(path));
            return rel.StartsWith("..") || Path.IsPathRooted(rel) ? null : rel;
        }
        catch { return null; }
    }

    private static void CopyTree(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from)) return;
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var dst = Path.Combine(to, Path.GetRelativePath(from, file));
                if (!File.Exists(dst)) TryCopy(file, dst);
            }
        }
        catch { /* kopyalanamayan dosyanın eski yolu geçerli kalır */ }
    }

    private static void TryCopy(string from, string to)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to); } catch { }
    }

    // ================= Tek pencere =================
    private static Mutex? _instance;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);

    /// <summary>
    /// Aynı veri klasörüyle ikinci kez açılmayı önler: iki pencere aynı config.json'u yazarsa biri ötekinin
    /// değişikliklerini (şablonlar dahil) ezer. Açık pencere öne getirilir. Güncellemeden sonra eski sürüm
    /// kapanana kadar beklenir. false = program açık, bu süreç kapanmalı.
    /// </summary>
    public static bool AcquireSingleInstance(bool afterUpdate)
    {
        var name = @"Local\ChessScoresheetPrinter-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(DataDir).ToLowerInvariant())))[..16];
        _instance = new Mutex(false, name);
        try
        {
            if (_instance.WaitOne(afterUpdate ? TimeSpan.FromSeconds(30) : TimeSpan.Zero)) return true;
        }
        catch (AbandonedMutexException) { return true; }   // önceki süreç çöktü: kilit bizde
        try
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero)
                {
                    ShowWindow(p.MainWindowHandle, 9);   // SW_RESTORE
                    SetForegroundWindow(p.MainWindowHandle);
                    return false;
                }
        }
        catch { }
        MessageBox.Show("Notasyon Yazdırıcı zaten açık. Açık pencereyi kullanın (görev çubuğunda).",
                        "Program açık", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }
}
