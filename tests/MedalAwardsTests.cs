using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.Tests;

/// <summary>Madalya etiketi metinleri, yönergeden ödül sayısı ve etiket kağıdındaki yuvalar.</summary>
public class MedalAwardsTests
{
    // ================= Metinler =================

    [Fact]
    public void WordSample_IsReproduced()
    {
        // Madalya Baskısı (3).docx: her kategoride BİRİNCİSİ, İKİNCİSİ, ÜÇÜNCÜSÜ ve EN İYİ KADIN SPORCU
        var ev = MedalAwards.EventLine("Isparta Şampiyona Hazırlık-1 Satranç Turnuvası");
        Assert.Equal("ISPARTA ŞAMPİYONA HAZIRLIK-1", ev);
        Assert.Equal("10 YAŞ VE ALTI", MedalAwards.CategoryLine("10 Yaş ve Altı Kategorisi"));
        var labels = MedalAwards.ForCategory(ev, "10 YAŞ VE ALTI", false, new AwardRule(3, 0, MedalAwards.SplitExtras("En iyi kadın sporcu")));
        Assert.Equal(new[] { "BİRİNCİSİ", "İKİNCİSİ", "ÜÇÜNCÜSÜ", "EN İYİ KADIN SPORCU" }, labels.Select(l => l.Rank));
        Assert.Equal("10 YAŞ VE ALTI · BİRİNCİSİ", labels[0].BottomText);
    }

    [Fact]
    public void Girls_AreAddedOnlyOutsideGirlsCategories_AndNothingTwice()
    {
        var rule = new AwardRule(2, 2, new[] { "BİRİNCİSİ", "EN GENÇ SPORCU" });
        var open = MedalAwards.ForCategory("E", "12 YAŞ", false, rule).Select(l => l.Rank).ToList();
        Assert.Equal(new[] { "BİRİNCİSİ", "İKİNCİSİ", "KIZLAR BİRİNCİSİ", "KIZLAR İKİNCİSİ", "EN GENÇ SPORCU" }, open);
        var girls = MedalAwards.ForCategory("E", "12 YAŞ KIZ", true, rule).Select(l => l.Rank).ToList();
        Assert.Equal(new[] { "BİRİNCİSİ", "İKİNCİSİ", "EN GENÇ SPORCU" }, girls);
        Assert.Equal("ONUNCUSU", MedalAwards.Ordinal(10));
        Assert.Equal("ALTINCISI", MedalAwards.Ordinal(6));
    }

    [Theory]
    [InlineData("ÖDÜLLER: Her kategoride ilk 3 sporcuya madalya verilecektir.", 3, 0, "")]
    [InlineData("Ödüller: Her yaş grubunda ilk üç dereceye giren sporculara madalya, kız sporculardan ilk 3'e ayrıca madalya verilecektir.", 3, 3, "")]
    [InlineData("Turnuvada her kategoride ilk beş sporcuya kupa ve madalya, en iyi kız sporcuya madalya verilecektir.", 5, 0, "EN İYİ KIZ SPORCU")]
    [InlineData("Dereceye giren sporculara (1., 2. ve 3.) madalya verilecektir. En iyi kadın sporcu ödüllendirilecektir.", 3, 0, "EN İYİ KADIN SPORCU")]
    [InlineData("Kız ve erkek kategorilerinde ayrı ayrı ilk 3 sporcuya madalya verilecektir.", 3, 0, "")]
    [InlineData("Erkek ve kız sporcularda ilk 5'e kupa verilecektir.", 5, 0, "")]
    [InlineData("Dereceye giren sporculara 1. 2. ve 3. olanlara madalya verilecektir.", 3, 0, "")]
    [InlineData("ÖDÜLLER: Genel klasmanda ilk 3, kız sporcularda ilk 2 sporcuya madalya verilir.", 3, 2, "")]
    public void Directive_AwardsAreRead(string text, int top, int girls, string extra)
    {
        var r = MedalAwards.FromDirective("TÜRKİYE SATRANÇ FEDERASYONU\nTurnuva Yönergesi\nKatılım ücretsizdir. " + text + " Başvurular e-posta ile yapılır.");
        Assert.NotNull(r);
        Assert.Equal(top, r!.Rule.Top);
        Assert.Equal(girls, r.Rule.Girls);
        Assert.Equal(extra, string.Join(";", r.Rule.Extras));
        Assert.Matches("(?i)madalya|kupa", r.Evidence);
    }

    [Fact]
    public void Directive_WithoutAwards_IsNull()
    {
        Assert.Null(MedalAwards.FromDirective("Turnuva 5 tur İsviçre sistemiyle oynanacaktır. İlk tur saat 10.00'da başlar."));
        Assert.Null(MedalAwards.FromDirective(""));
        // program tablosundaki tur numaraları ödül sayısı değildir
        Assert.Null(MedalAwards.FromDirective("Dereceye giren sporculara madalya verilecektir. 6. TURNUVA PROGRAMI 10.00 1. Tur 12.30 2. Tur " +
                                              "15.00 3. Tur 17.30 4. Tur 10.00 5. Tur Son Turun Bitiminden Sonra Ödül Töreni"));
    }

    // ================= Kağıt geometrisi =================

    [Fact]
    public void Sheet_MeasuredGrid_FitsA4_AndLabelsDoNotOverlap()
    {
        for (int s = 0; s < MedalSheet.PerSheet; s++)
        {
            var (x, y) = MedalSheet.Center(s);
            Assert.InRange(x - MedalSheet.CutRadius, 10, MedalSheet.PageW - 10);
            Assert.InRange(x + MedalSheet.CutRadius, 10, MedalSheet.PageW - 10);
            Assert.InRange(y - MedalSheet.CutRadius, 10, MedalSheet.PageH - 10);
            Assert.InRange(y + MedalSheet.CutRadius, 10, MedalSheet.PageH - 10);
            Assert.Equal(s, MedalSheet.HitTest(x, y));
        }
        Assert.True(MedalSheet.PitchX > 2 * MedalSheet.CutRadius && MedalSheet.PitchY > 2 * MedalSheet.CutRadius);
        Assert.Equal(-1, MedalSheet.HitTest(MedalSheet.FirstX + MedalSheet.PitchX / 2, MedalSheet.FirstY));   // iki etiketin arası
        // halka: amblemle kesim arası, her yönde amblemin dışında ve kesimin içinde
        Assert.True(MedalSheet.RingRadius - MedalSheet.RingHalfWidth >= MedalSheet.EmblemRadius - 1e-9);
    }

    // ================= Yuvalar =================

    private static List<MedalLabel> Labels(int n) => Enumerable.Range(1, n).Select(i => new MedalLabel("E", "K", MedalAwards.Ordinal(i))).ToList();

    [Fact]
    public void Plan_SkipsUsedSlots_AndOpensNewSheets()
    {
        var plan = new MedalSheetPlan();
        plan.SetUsed(new[] { 0, 1, 2, 3 });   // üstteki 4 etiket önceki turnuvada kullanılmış
        plan.SetLabels(Labels(22));
        Assert.Equal(2, plan.SheetCount);
        Assert.Null(plan.At(0));
        Assert.Equal("BİRİNCİSİ", plan.At(4)!.Rank);
        Assert.Equal(20, plan.OnSheet(0).Count());
        Assert.Equal(new[] { 24, 25 }, plan.OnSheet(1).Select(p => p.Slot));
    }

    [Fact]
    public void Plan_MoveSwaps_RefusesUsed_AndKeepsPlacesWhenLabelsChange()
    {
        var plan = new MedalSheetPlan();
        plan.SetLabels(Labels(3));
        Assert.True(plan.Move(0, 10));                 // boş yuvaya taşı
        Assert.Null(plan.At(0));
        Assert.Equal("BİRİNCİSİ", plan.At(10)!.Rank);
        Assert.True(plan.Move(1, 10));                 // dolu yuvayla yer değiştir
        Assert.Equal("İKİNCİSİ", plan.At(10)!.Rank);
        Assert.Equal("BİRİNCİSİ", plan.At(1)!.Rank);
        Assert.True(plan.ToggleUsed(20));
        Assert.False(plan.Move(1, 20));                // kullanılmış yuvaya taşınmaz
        Assert.False(plan.Move(1, 24 * 3));            // açılmamış kağıda taşınmaz

        // derece sayısı artınca eskiler yerinde kalır, yeni etiket ilk boş yuvaya
        plan.SetLabels(Labels(4));
        Assert.Equal("İKİNCİSİ", plan.At(10)!.Rank);
        Assert.Equal("BİRİNCİSİ", plan.At(1)!.Rank);
        Assert.Equal("DÖRDÜNCÜSÜ", plan.At(0)!.Rank);
    }

    [Fact]
    public void Plan_MarkingUsed_ReflowsInOrder_UnlessLabelsWereMovedByHand()
    {
        var plan = new MedalSheetPlan();
        plan.SetLabels(Labels(3));
        Assert.True(plan.ToggleUsed(1));
        Assert.True(plan.IsUsed(1));
        Assert.Equal(new[] { "BİRİNCİSİ", "İKİNCİSİ", "ÜÇÜNCÜSÜ" }, new[] { 0, 2, 3 }.Select(s => plan.At(s)!.Rank));   // sıra bozulmaz
        Assert.True(plan.ToggleUsed(1));                // geri al: yuva yine dolar
        Assert.False(plan.IsUsed(1));
        Assert.Equal(new[] { 0, 1, 2 }, plan.OnSheet(0).Select(p => p.Slot));
        Assert.False(plan.ToggleUsed(30));              // yalnız ilk kağıt

        // elle taşındıysa yalnız kullanılmış işaretlenen yuvadaki etiket yer değiştirir
        Assert.True(plan.Move(2, 15));
        Assert.True(plan.ManuallyArranged);
        Assert.True(plan.ToggleUsed(0));
        Assert.Equal("ÜÇÜNCÜSÜ", plan.At(15)!.Rank);
        Assert.Equal("İKİNCİSİ", plan.At(1)!.Rank);
        Assert.Equal("BİRİNCİSİ", plan.At(2)!.Rank);
        plan.Reset();
        Assert.False(plan.ManuallyArranged);
        Assert.Equal(new[] { 1, 2, 3 }, plan.OnSheet(0).Select(p => p.Slot));
    }
}
