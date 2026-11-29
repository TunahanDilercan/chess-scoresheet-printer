using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Bozuk ayar dosyasından yedekle kurtulduktan sonraki kayıt sağlam yedeği ezmez; açıkça null yazılmış bölümler
/// varsayılanla dolar (program çökmez, öbür ayarlar korunur).
/// </summary>
public class ConfigRecoveryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"csp-cfgrec-{Guid.NewGuid():N}");
    private string P => Path.Combine(_dir, "config.json");

    public ConfigRecoveryTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static AppConfig Named(string name)
    {
        var c = new AppConfig();
        c.Templates.Add(new OverlayTemplate { Name = name });
        return c;
    }

    [Fact]
    public void SaveAfterRecovery_DoesNotTurnCorruptFileIntoBackup()
    {
        Named("Sağlam").Save(P);
        Named("Son").Save(P);                                   // .bak = Sağlam
        File.WriteAllText(P, "{ \"Templates\": [ { \"Name\": \"yar");
        var cfg = AppConfig.Load(P);                            // yedekten: Sağlam
        Assert.Equal("Sağlam", cfg.Templates[0].Name);
        cfg.Templates[0].Name = "Kurtarılan";
        cfg.Save(P);
        Assert.Null(AppConfig.LastSaveError);
        Assert.Equal("Kurtarılan", AppConfig.Load(P).Templates[0].Name);
        // .bak hâlâ okunabilir sağlam kayıt (bozuk dosya yedeğin yerine geçmedi)
        File.WriteAllText(P, "bozuk yine");
        Assert.Equal("Sağlam", AppConfig.Load(P).Templates[0].Name);
    }

    [Fact]
    public void NormalSaves_StillRotateBackup()
    {
        Named("A").Save(P);
        Named("B").Save(P);
        Named("C").Save(P);
        File.Delete(P);
        Assert.Equal("B", AppConfig.Load(P).Templates[0].Name);
    }

    [Fact]
    public void ExplicitNullSections_AreFilledWithDefaults_OthersKept()
    {
        File.WriteAllText(P, "{ \"Printing\": null, \"Cards\": null, \"Online\": { \"Selections\": null }, \"Templates\": [ { \"Name\": \"Korunan\" } ] }");
        var cfg = AppConfig.Load(P);
        Assert.NotNull(cfg.Printing);
        Assert.NotNull(cfg.Printing.MultiPrinters);
        Assert.NotNull(cfg.Cards);
        Assert.NotNull(cfg.Online.Selections);
        Assert.Equal("Korunan", cfg.Templates[0].Name);
        Assert.Empty(Directory.GetFiles(_dir, "config.json.bozuk-*"));   // okunabilir dosya bozuk sayılmadı
        cfg.Save(P);
        Assert.Null(AppConfig.LastSaveError);
    }
}
