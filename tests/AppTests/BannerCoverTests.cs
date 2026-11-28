using NotasyonOtomasyonu.App.Athletes;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>İsimlik şeridi ve yaka kartı afişi kenardan kenara dolar (kapak görseli gibi); kenarlarda boşluk kalmaz.</summary>
public class BannerCoverTests
{
    /// <summary>Tamamı tek renk (kırmızı) görsel: kartta beyaz kalan yer boşluktur.</summary>
    private static Bitmap Solid(int w, int h)
    {
        var b = new Bitmap(w, h);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.FromArgb(200, 30, 30));
        return b;
    }

    private static bool Red(Color c) => c.R > 150 && c.G < 80 && c.B < 80;

    private static Bitmap Render(AthleteCardConfig cfg, AthleteImages images, bool plate)
    {
        var a = new Athlete("Deneme Sporcu", "Açık", "ISPARTA", null, 1412);
        using var p = new AthleteSheetPrinter(new[] { a }, cfg, images, "Deneme");
        const float dpi = 80;
        var bmp = new Bitmap((int)(p.CardW / 72 * dpi), (int)(p.CardH / 72 * dpi));
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.PageUnit = GraphicsUnit.Point;
        lock (PagedOutput.Gate)
        {
            var r = new RectangleF(0, 0, p.CardW, p.CardH);
            if (plate) AthleteSheetPrinter.DrawPlate(g, r, a, cfg, images);
            else AthleteSheetPrinter.DrawBadge(g, r, a, cfg, images);
        }
        return bmp;
    }

    [Theory]
    [InlineData(1600, 900)]    // 16:9 afiş
    [InlineData(800, 1100)]    // dikey afiş
    [InlineData(3000, 560)]    // şerit oranına yakın
    public void PlateStrip_IsFilledEdgeToEdge(int w, int h)
    {
        using var img = Solid(w, h);
        using var bmp = Render(new AthleteCardConfig { Kind = AthleteCardConfig.Plate }, new AthleteImages(null, img, null, null), plate: true);
        int y = (int)(bmp.Height * 0.28);                         // şeridin ortası
        Assert.True(Red(bmp.GetPixel(3, y)), $"{w}×{h}: şeridin sol kenarı boş");
        Assert.True(Red(bmp.GetPixel(bmp.Width - 4, y)), $"{w}×{h}: şeridin sağ kenarı boş");
        Assert.True(Red(bmp.GetPixel(bmp.Width / 2, 3)), $"{w}×{h}: şeridin üstü boş");
    }

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(700, 1200)]    // çok uzun afiş: eskiden daralıp yanlarda boşluk kalıyordu
    public void BadgeBanner_SpansFullWidth(int w, int h)
    {
        using var img = Solid(w, h);
        using var bmp = Render(new AthleteCardConfig { Kind = AthleteCardConfig.Badge }, new AthleteImages(img, null, null, null), plate: false);
        int y = (int)(bmp.Height * 0.15);
        Assert.True(Red(bmp.GetPixel(4, y)), $"{w}×{h}: afişin sol kenarı boş");
        Assert.True(Red(bmp.GetPixel(bmp.Width - 5, y)), $"{w}×{h}: afişin sağ kenarı boş");
    }

    [Fact]
    public void Cover_KeepsAspect_AndCentres()
    {
        var c = AthleteSheetPrinter.Cover(new RectangleF(0, 0, 1600, 900), 5.3f);
        Assert.Equal(1600, c.Width, 1);
        Assert.Equal(1600 / 5.3f, c.Height, 1);
        Assert.Equal((900 - c.Height) / 2, c.Y, 1);
    }
}
