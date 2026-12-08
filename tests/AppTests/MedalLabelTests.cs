using System.Drawing.Imaging;
using NotasyonOtomasyonu.App.Cards;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Madalya etiketi çizimi: yazılar beyaz şeritte kalır, baskıda kılavuz yoktur, kaydırma uygulanır.</summary>
public class MedalLabelTests
{
    private static List<MedalLabel> Sample()
    {
        var ev = MedalAwards.EventLine("Isparta Şampiyona Hazırlık-1 Satranç Turnuvası");
        var rule = new AwardRule(3, 0, new[] { "EN İYİ KADIN SPORCU" });
        return new[] { "10 Yaş ve Altı Kategorisi", "12 Yaş ve Altı Kategorisi", "Açık Kategorisi" }
            .SelectMany(c => MedalAwards.ForCategory(ev, MedalAwards.CategoryLine(c), false, rule)).ToList();
    }

    /// <summary>Sayfayı 300 dpi resme çizer (baskıdaki gibi).</summary>
    private static Bitmap Render(Action<Graphics> draw, int dpi = 300)
    {
        int w = (int)Math.Round(MedalRender.PageSizePt.Width / 72f * dpi), h = (int)Math.Round(MedalRender.PageSizePt.Height / 72f * dpi);
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.PageUnit = GraphicsUnit.Point;
        PagedOutput.Prepare(g);
        draw(g);
        return bmp;
    }

    private static bool Dark(Color c) => c.R < 110 && c.G < 110 && c.B < 110;

    [Fact]
    public void SampleLabels_AllFitTheRing_InDefaultFont()
    {
        foreach (var l in Sample())
        {
            Assert.True(MedalRender.FitArc(MedalRender.DefaultFont, l.Event, true).Fits, l.Event);
            Assert.True(MedalRender.FitArc(MedalRender.DefaultFont, l.BottomText, false).Fits, l.BottomText);
        }
    }

    [Fact]
    public void RingText_StaysInTheWhiteBand_NeverOnTheEmblemOrOutsideTheLabel()
    {
        var plan = new MedalSheetPlan();
        plan.SetLabels(Sample());
        var printer = new MedalPrinter(plan, MedalConfig.Ring, MedalRender.DefaultFont, 0, 0);
        using var bmp = Render(g => printer.DrawPage(g, 0));
        var path = Environment.GetEnvironmentVariable("CSP_MEDAL_SAMPLE");
        if (!string.IsNullOrEmpty(path))
        {
            bmp.Save(path, ImageFormat.Png);
            using var withGuide = Render(g => { MedalRender.DrawGuide(g, true); printer.DrawPage(g, 0); }, 150);
            withGuide.Save(Path.ChangeExtension(path, ".guide.png"), ImageFormat.Png);
        }
        double pxPerMm = 300 / 25.4;
        int ink = 0;
        double minToEmblem = 99, maxFromCut = 0;
        for (int y = 0; y < bmp.Height; y += 2)
            for (int x = 0; x < bmp.Width; x += 2)
            {
                if (!Dark(bmp.GetPixel(x, y))) continue;
                ink++;
                double mx = x / pxPerMm, my = y / pxPerMm;
                int slot = -1;
                double best = 99;
                for (int s = 0; s < MedalSheet.PerSheet; s++)
                {
                    var (cx, cy) = MedalSheet.Center(s);
                    double dc = Math.Sqrt((mx - cx) * (mx - cx) + (my - cy) * (my - cy));
                    if (dc < best) (best, slot) = (dc, s);
                }
                maxFromCut = Math.Max(maxFromCut, best);
                var (ex, ey) = MedalSheet.EmblemCenter(slot);
                minToEmblem = Math.Min(minToEmblem, Math.Sqrt((mx - ex) * (mx - ex) + (my - ey) * (my - ey)));
            }
        Assert.True(ink > 2000, "yazı çizilmedi");
        // Büyük harfler şeridin içinde; yalnız Ş/Ç çengelinin ucu kesime 0,1 mm'den fazla yaklaşamaz.
        Assert.True(maxFromCut <= MedalSheet.CutRadius - 0.1, $"yazı etiketin kenarını aşıyor: merkezden {maxFromCut:0.00} mm");
        Assert.True(minToEmblem >= MedalSheet.EmblemRadius + 0.15, $"yazı amblemin halatına değiyor: {minToEmblem:0.00} mm");
    }

    [Fact]
    public void Print_HasNoGuide_AndOffsetMovesText()
    {
        var plan = new MedalSheetPlan();
        plan.SetLabels(Sample().Take(1).ToList());
        const int dpi = 200;
        static (double X, double Y) InkCentre(Bitmap b)
        {
            // mürekkep koyuluğuyla ağırlıklı ağırlık merkezi (kenar yumuşatması ölçümü kaydırmasın)
            double sx = 0, sy = 0, n = 0;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    var c = b.GetPixel(x, y);
                    if (c.R == 255 && c.G == 255 && c.B == 255) continue;
                    Assert.True(c.R == c.G && c.G == c.B, "baskıda renkli (kılavuz) piksel var");
                    double w = 255 - c.R;
                    sx += x * w; sy += y * w; n += w;
                }
            return (sx / n / (dpi / 25.4), sy / n / (dpi / 25.4));
        }
        using var a = Render(g => new MedalPrinter(plan, MedalConfig.Ring, MedalRender.DefaultFont, 0, 0).DrawPage(g, 0), dpi);
        using var b = Render(g => new MedalPrinter(plan, MedalConfig.Ring, MedalRender.DefaultFont, 1.5, -2.0).DrawPage(g, 0), dpi);
        var (ax, ay) = InkCentre(a);
        var (bx, by) = InkCentre(b);
        Assert.InRange(bx - ax, 1.35, 1.65);
        Assert.InRange(by - ay, -2.15, -1.85);

        // "Orta" yerleşim (boş etiket): yazı bloğu kesimin ortasında (amblemin kaymış merkezinde değil)
        using var c = Render(g => new MedalPrinter(plan, MedalConfig.Center, MedalRender.DefaultFont, 0, 0).DrawPage(g, 0), dpi);
        var (cx, _) = InkCentre(c);
        var (slotX, _) = MedalSheet.Center(0);
        Assert.InRange(cx, slotX - 0.6, slotX + 0.6);
    }
}
