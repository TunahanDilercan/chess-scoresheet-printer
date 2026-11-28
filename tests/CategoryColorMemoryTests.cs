using System.Text.Json;
using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.Tests;

/// <summary>Kategori renkleri bilgisayar genelinde, kategori adına göre ve turnuvalar arası hatırlanır.</summary>
public class CategoryColorMemoryTests
{
    /// <summary>Ayarlar diske yazılıp yeniden okunur (programın kapanıp sonraki hafta açılması).</summary>
    private static AppConfig Reload(AppConfig cfg) => JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(cfg))!;

    [Theory]
    [InlineData("10 Yaş ve Altı", "10 Yaş Altı")]
    [InlineData("A Kategorisi", "A")]
    [InlineData("Açık", "AÇIK")]
    [InlineData("Açık Kategori", "açık")]
    [InlineData("12 Yaş  Kızlar", "12 YAŞ KIZLAR")]
    public void SimilarNames_ShareKey(string a, string b) => Assert.Equal(CardConfig.CategoryKey(a), CardConfig.CategoryKey(b));

    [Fact]
    public void DifferentCategories_DoNotShareKey()
    {
        Assert.NotEqual(CardConfig.CategoryKey("10 Yaş"), CardConfig.CategoryKey("12 Yaş"));
        Assert.NotEqual(CardConfig.CategoryKey("A"), CardConfig.CategoryKey("B"));
    }

    [Fact]
    public void ChosenColor_IsDefault_InNextWeeksTournament()
    {
        var cfg = new AppConfig();
        var week1 = new[] { (101, "Açık"), (102, "10 Yaş ve Altı") };
        cfg.Cards.ColorFor(101, "Açık", week1);
        cfg.Cards.SetColor(101, "Açık", "#AA0000");                // kullanıcı "Açık"ı kırmızı yaptı
        cfg.Cards.SetColor(102, "10 Yaş ve Altı", "#0000AA");

        var next = Reload(cfg);                                     // program kapandı, sonraki hafta açıldı
        var week2 = new[] { (555, "10 Yaş Altı"), (556, "AÇIK"), (557, "B") };   // bambaşka turnuva, benzer adlar
        Assert.Equal("#AA0000", next.Cards.ColorFor(556, "AÇIK", week2));
        Assert.Equal("#0000AA", next.Cards.ColorFor(555, "10 Yaş Altı", week2));
        var b = next.Cards.ColorFor(557, "B", week2);
        Assert.DoesNotContain(b, new[] { "#AA0000", "#0000AA" });   // yeni kategori kullanılmamış renk alır
    }

    [Fact]
    public void OldPerTournamentColors_MoveToNameMemory()
    {
        // 1.7.5 ve öncesi: yalnız kategori numarasına göre kayıt
        var cfg = new CardConfig();
        cfg.CategoryColors["42"] = "#2E7D32";
        Assert.Equal("#2E7D32", cfg.ColorFor(42, "14 Yaş", new[] { (42, "14 Yaş") }));
        Assert.Equal("#2E7D32", cfg.ColorFor(9000, "14 Yaş", new[] { (9000, "14 Yaş") }));   // başka turnuvada da aynı
    }

    [Fact]
    public void NameOnlyCategories_AlsoRemembered()
    {
        var cfg = new AppConfig();
        cfg.Cards.SetColor(null, "Açık", "#F9A825");                 // Excel listesinden gelen kategori
        Assert.Equal("#F9A825", Reload(cfg).Cards.ColorForName("açık kategori", new[] { "B" }));
    }
}
