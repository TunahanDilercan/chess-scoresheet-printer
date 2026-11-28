using System.Reflection;
using NotasyonOtomasyonu.App;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Program adı ("Notasyon Yazdırıcı") ve simgesi her pencerede tutarlı.</summary>
public class AppIdentityTests
{
    private static readonly Assembly App = typeof(AppForm).Assembly;

    [Fact]
    public void EveryWindow_UsesAppFormBase_SoItGetsTheIcon()
    {
        var forms = App.GetTypes().Where(t => typeof(Form).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        Assert.NotEmpty(forms);
        var bad = forms.Where(t => t != typeof(MainForm) && !typeof(AppForm).IsAssignableFrom(t)).Select(t => t.FullName).ToList();
        Assert.True(bad.Count == 0, "AppForm'dan türemeyen pencere: " + string.Join(", ", bad));
    }

    [Fact]
    public void NewWindow_HasTheAppIcon_NotWindowsDefault()
    {
        Assert.NotNull(AppIcon.Value);
        using var f = new AppForm();
        Assert.Same(AppIcon.Value, f.Icon);
    }

    [Fact]
    public void IconFile_HasAllStandardSizes()
    {
        using var s = App.GetManifestResourceStream("NotasyonOtomasyonu.App.app.ico")!;
        var bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        int count = BitConverter.ToUInt16(bytes, 4);
        var sizes = Enumerable.Range(0, count).Select(i => bytes[6 + i * 16] == 0 ? 256 : bytes[6 + i * 16]).ToHashSet();
        foreach (var need in new[] { 16, 24, 32, 48, 64, 128, 256 })
            Assert.True(sizes.Contains(need), $"simgede {need}×{need} katmanı yok");
    }

    [Fact]
    public void ApplicationIcon_IsEmbeddedInTheExe()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ChessScoresheetPrinter.exe");
        if (!File.Exists(exe)) return;   // apphost yoksa (yalnız dll) atla
        using var ico = Icon.ExtractAssociatedIcon(exe)!;
        using var ours = new Icon(AppIcon.Value!, 32, 32);
        using var a = ico.ToBitmap();
        using var b = ours.ToBitmap();
        // exe'nin kendi simgesi programın simgesiyle aynı (Windows varsayılan exe simgesi değil)
        Assert.Equal(b.GetPixel(b.Width / 2, b.Height / 2).ToArgb(), a.GetPixel(a.Width / 2, a.Height / 2).ToArgb());
    }

    [Fact]
    public void ProductName_IsNotasyonYazdirici()
    {
        var product = App.GetCustomAttribute<AssemblyProductAttribute>()?.Product;
        Assert.Equal("Notasyon Yazdırıcı", product);
    }

    [Fact]
    public void NoOldNames_InUserVisibleStrings()
    {
        // Derlenmiş programdaki sabit metinlerde eski adlar kalmamalı (kullanıcı arayüzü).
        var dll = File.ReadAllBytes(App.Location);
        var text = System.Text.Encoding.Unicode.GetString(dll);
        Assert.DoesNotContain("Notasyon Kâğıdı Yazdırıcı", text);
        Assert.DoesNotContain("Notasyon Kağıdı Yazdırıcı", text);
        Assert.DoesNotContain("Chess Scoresheet Printer", text);
    }
}
