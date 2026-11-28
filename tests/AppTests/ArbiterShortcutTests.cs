using NotasyonOtomasyonu.App.Lists;
using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Ana ekrandaki hakem kısayolu, hakem kağıdı penceresinde kaydedilen tercihleri uygular.</summary>
public class ArbiterShortcutTests
{
    private static ArbiterSheet Sheet(string cat) => new(cat, 3, null, ArbiterSheetTests.Pairings(6));

    [Fact]
    public void SavedPenaltyForm_IsIncluded()
    {
        var sheets = new[] { Sheet("Açık") };
        var none = ArbiterSheetPrinter.FromConfig(sheets, "Deneme", new ArbiterSheetConfig { Penalty = "None", Layout = "Separate" });
        var filled = ArbiterSheetPrinter.FromConfig(sheets, "Deneme", new ArbiterSheetConfig { Penalty = "FilledPage", Layout = "Separate" });
        Assert.True(filled.PageCount > none.PageCount, "kayıtlı 'dolu ceza formu' tercihi kısayolda da basılmalı");
    }

    [Fact]
    public void SavedLayout_IsUsed()
    {
        var sheets = new[] { Sheet("Açık"), Sheet("B") };
        var fit = ArbiterSheetPrinter.FromConfig(sheets, "Deneme", new ArbiterSheetConfig { Layout = "Fit" });
        var separate = ArbiterSheetPrinter.FromConfig(sheets, "Deneme", new ArbiterSheetConfig { Layout = "Separate" });
        Assert.Equal(1, fit.PageCount);          // iki küçük kategori aynı sayfaya sığar
        Assert.Equal(2, separate.PageCount);     // her kategori ayrı sayfada
    }

    [Fact]
    public void UnknownValues_FallBackToDefaults()
    {
        var p = ArbiterSheetPrinter.FromConfig(new[] { Sheet("Açık") }, "Deneme", new ArbiterSheetConfig { Layout = "?", Penalty = "?" });
        Assert.Equal(1, p.PageCount);
    }
}
