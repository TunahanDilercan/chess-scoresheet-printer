using NotasyonOtomasyonu.App.Lists;
using NotasyonOtomasyonu.App.Overlay;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Hakem kağıdı: eksik turlar tur hücresinde görünür; kısayol ve pencere aynı toplu baskı kuralını kullanır.</summary>
public class ArbiterRoundsTextTests
{
    [Theory]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7 }, "1–7")]
    [InlineData(new[] { 1, 2, 3, 5, 6, 7 }, "1–3, 5–7")]
    [InlineData(new[] { 4 }, "4")]
    [InlineData(new[] { 3, 1, 2, 2 }, "1–3")]
    [InlineData(new[] { 1, 3, 5 }, "1, 3, 5")]
    public void RoundsText_ShowsGaps(int[] rounds, string expected) => Assert.Equal(expected, ArbiterSheetsForm.RoundsText(rounds));

    [Fact]
    public void MissingRounds_AreSpelledOutForTheConfirmation()
    {
        var msg = ArbiterSheetsForm.MissingRoundsMessage(new (string, IReadOnlyList<int>)[] { ("A", new[] { 3, 5 }), ("B", Array.Empty<int>()) });
        Assert.NotNull(msg);
        Assert.Contains("• A: 3, 5. tur", msg);
        Assert.DoesNotContain("• B", msg);
        Assert.Contains("GİRMEDİ", msg);
        Assert.Null(ArbiterSheetsForm.MissingRoundsMessage(new (string, IReadOnlyList<int>)[] { ("A", Array.Empty<int>()) }));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(40, true)]
    public void BulkRule_DependsOnPages(int pages, bool bulk) => Assert.Equal(bulk, PrintOptions.ForPages(pages).Bulk);
}
