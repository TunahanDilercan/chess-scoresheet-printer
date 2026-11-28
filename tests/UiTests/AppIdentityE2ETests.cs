using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA2;
using Xunit;
using Xunit.Abstractions;

namespace NotasyonOtomasyonu.UiTests;

/// <summary>
/// Gerçek programda (CSP_UI_E2E=1): pencere başlığı ve üst başlık "Notasyon Yazdırıcı", görev çubuğu simgesi
/// ana pencerede ve alt pencerede programın simgesi, "Durdur" düğmesi görünür ve çalışır.
/// </summary>
[Collection("RealApp")]
public class AppIdentityE2ETests
{
    private readonly ITestOutputHelper _out;
    public AppIdentityE2ETests(ITestOutputHelper o) => _out = o;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    private const int WM_GETICON = 0x7F, ICON_SMALL = 0, ICON_BIG = 1;

    private static string ExePath()
    {
        var env = Environment.GetEnvironmentVariable("CSP_UI_EXE");
        if (!string.IsNullOrEmpty(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NotasyonOtomasyonu.sln"))) dir = dir.Parent;
        return Directory.GetFiles(Path.Combine(dir!.FullName, "src", "App", "bin", "Debug"), "ChessScoresheetPrinter.exe", SearchOption.AllDirectories)
                        .OrderByDescending(File.GetLastWriteTime).First();
    }

    private static string AppIconFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NotasyonOtomasyonu.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets", "app.ico");
    }

    private static FlaUI.Core.Application Launch(string cfgDir, string? open = null)
    {
        var psi = new ProcessStartInfo(ExePath()) { UseShellExecute = false };
        psi.Environment["CSP_CONFIG_DIR"] = cfgDir;
        psi.Environment["CSP_NO_REDIRECT"] = "1";
        if (open is not null) psi.Environment["CSP_UI_OPEN"] = open;
        return FlaUI.Core.Application.Launch(psi);
    }

    /// <summary>Pencerenin görev çubuğu / başlık simgesi programın simgesiyle aynı mı (16 ve 32 px'te renk karşılaştırması).</summary>
    private static void AssertAppIcon(IntPtr hwnd, string what)
    {
        foreach (var (kind, size) in new[] { (ICON_SMALL, 16), (ICON_BIG, 32) })
        {
            var h = SendMessage(hwnd, WM_GETICON, (IntPtr)kind, IntPtr.Zero);
            Assert.True(h != IntPtr.Zero, $"{what}: {(kind == ICON_SMALL ? "küçük" : "büyük")} simge yok");
            using var got = Icon.FromHandle(h).ToBitmap();
            using var ours = new Icon(AppIconFile(), size, size);
            using var want = ours.ToBitmap();
            long diff = 0;
            int n = Math.Min(got.Width, want.Width);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var a = got.GetPixel(x * got.Width / n, y * got.Height / n);
                    var b = want.GetPixel(x * want.Width / n, y * want.Height / n);
                    diff += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) + Math.Abs(a.A - b.A);
                }
            double avg = diff / (double)(n * n * 4);
            Assert.True(avg < 24, $"{what}: {size}px simge programın simgesi değil (ortalama fark {avg:0.0})");
        }
    }

    private static T? Wait<T>(Func<T?> f, int seconds) where T : class
    {
        var until = DateTime.Now.AddSeconds(seconds);
        while (DateTime.Now < until) { if (f() is { } v) return v; Thread.Sleep(300); }
        return null;
    }

    [Fact]
    public void Title_Icon_AndStopButton()
    {
        if (Environment.GetEnvironmentVariable("CSP_UI_E2E") != "1") return;
        var cfgDir = Path.Combine(Path.GetTempPath(), "csp-ui-id-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cfgDir);
        File.WriteAllText(Path.Combine(cfgDir, "config.json"), "{\"Updates\":{\"AutoCheck\":false},\"Online\":{\"Province\":\"Isparta\"}}");
        using var automation = new UIA2Automation();
        try
        {
            var app = Launch(cfgDir);
            try
            {
                var main = app.GetMainWindow(automation, TimeSpan.FromSeconds(30))!;
                Assert.Equal("Notasyon Yazdırıcı", main.Title);
                Assert.NotNull(main.FindFirstDescendant(c => c.ByControlType(ControlType.Text).And(c.ByName("Notasyon Yazdırıcı"))));
                Assert.Null(main.FindFirstDescendant(c => c.ByName("Notasyon Kâğıdı Yazdırıcı")));
                AssertAppIcon((IntPtr)main.Properties.NativeWindowHandle.Value, "ana pencere");

                var stop = Wait(() => main.FindFirstDescendant(c => c.ByControlType(ControlType.Button).And(c.ByName("Yazdırmayı durdur"))), 20);
                Assert.NotNull(stop);
                Assert.True(stop!.IsEnabled && !stop.IsOffscreen, "Durdur düğmesi görünür ve etkin olmalı");
                stop.AsButton().Invoke();
                var status = Wait(() => main.FindAllDescendants().FirstOrDefault(e =>
                                            (e.Properties.Name.ValueOrDefault ?? "") is var n && (n.Contains("Bekleyen yazdırma işi yok") || n.Contains("Yazdırma durduruldu"))), 10);
                Assert.NotNull(status);
                _out.WriteLine("Durdur sonrası: " + status!.Name);
            }
            finally { try { app.Kill(); app.Dispose(); } catch { } Thread.Sleep(500); }

            // Alt pencere (Ayarlar) da programın simgesiyle açılır
            // ayrı ayar klasörü: tek kopya kuralı, kapanmakta olan ilk programı beklemesin
            var cfgDir2 = cfgDir + "-2";
            Directory.CreateDirectory(cfgDir2);
            File.Copy(Path.Combine(cfgDir, "config.json"), Path.Combine(cfgDir2, "config.json"), true);
            var app2 = Launch(cfgDir2, "Ayarlar");
            try
            {
                // kalıcı (modal) pencere UI Automation ağacında ana pencerenin altında da olabilir
                var settings = Wait(() => automation.GetDesktop().FindAllChildren(c => c.ByProcessId(app2.ProcessId))
                                              .SelectMany(t => new[] { t }.Concat(t.FindAllChildren(c => c.ByControlType(ControlType.Window))))
                                              .Select(e => e.AsWindow()).FirstOrDefault(w => w.Title == "Ayarlar"), 150);   // program kancayı turnuva yüklenince çalıştırır
                if (settings is null)
                    foreach (var t in automation.GetDesktop().FindAllChildren(c => c.ByProcessId(app2.ProcessId)))
                        _out.WriteLine($"açık pencere: '{t.Name}' ({t.ControlType}); çocuk pencereler: " +
                                       string.Join(", ", t.FindAllChildren(c => c.ByControlType(ControlType.Window)).Select(w => "'" + w.Name + "'")));
                Assert.NotNull(settings);
                AssertAppIcon((IntPtr)settings!.Properties.NativeWindowHandle.Value, "Ayarlar penceresi");
            }
            finally { try { app2.Kill(); app2.Dispose(); } catch { } Thread.Sleep(500); try { Directory.Delete(cfgDir2, true); } catch { } }
        }
        finally { try { Directory.Delete(cfgDir, true); } catch { } }
    }
}
