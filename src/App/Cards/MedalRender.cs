using System.Drawing.Drawing2D;
using System.Drawing.Text;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;

namespace NotasyonOtomasyonu.App.Cards;

/// <summary>Bir yazının yaya sığdırılması: punto, kapladığı açı (derece) ve izin verilen açıya sığıp sığmadığı.</summary>
public readonly record struct ArcFit(float Pt, float SpanDeg, bool Fits);

/// <summary>
/// Madalya etiketlerinin çizimi (punto koordinatlarında; ekran önizlemesi, baskı ve PDF aynı kodu kullanır).
/// "Halka" yerleşiminde üst yayda turnuva, alt yayda kategori ve derece amblemle kesim arasındaki beyaz şeride
/// yazılır; "Orta" yerleşiminde satırlar etiketin ortasında (boş/logosuz etiket için). Yazı her zaman siyah ve kalın.
/// </summary>
public static class MedalRender
{
    public const float PtPerMm = 72f / 25.4f;
    public static readonly Color Ink = Color.Black;
    public static readonly SizeF PageSizePt = new((float)(MedalSheet.PageW * PtPerMm), (float)(MedalSheet.PageH * PtPerMm));

    /// <summary>Harf aralığı (punto başına): küçük puntoda harfler birbirine yapışmasın.</summary>
    private const float TrackingPerPt = 0.05f;

    /// <summary>Madalya etiketinin varsayılan yazı tipi: dar (condensed) olduğundan uzun yazı halkaya büyük puntoyla sığar.</summary>
    public const string DefaultFont = "Oswald";

    /// <summary>Halkadaki büyük harflerin en büyük yüksekliği (mm): yay uçlarında şerit ≈2,1–2,4 mm.</summary>
    private const float MaxCapMm = 1.7f;

    private static readonly Dictionary<string, (float Top, float Bottom)> CapCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// "H" harfinin mürekkebinin üst ve alt kenarı (satır kutusunun tepesinden, punto başına): yazı tipinin gerçek
    /// büyük harf yüksekliği ve taban çizgisi. Bir kez çizilip ölçülür.
    /// </summary>
    private static (float Top, float Bottom) CapBand(string? font)
    {
        lock (CapCache)
        {
            if (CapCache.TryGetValue(font ?? "", out var v)) return v;
            using var bmp = new Bitmap(220, 220, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            bmp.SetResolution(72, 72);   // 1 punto = 1 piksel
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.PageUnit = GraphicsUnit.Point;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using var f = CardFonts.Create(font, 100);
                using var b = new SolidBrush(Color.Black);
                g.DrawString("H", f, b, 10, 0, StringFormat.GenericTypographic);
            }
            int top = -1, bottom = -1;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y).R < 128) { if (top < 0) top = y; bottom = y; break; }
            v = top < 0 ? (0.25f, 0.95f) : (top / 100f, (bottom + 1) / 100f);
            return CapCache[font ?? ""] = v;
        }
    }

    /// <summary>Halka yazısının en büyük puntosu: büyük harf <see cref="MaxCapMm"/>'yi geçmesin.</summary>
    public static float MaxRingPt(string? font)
    {
        var (t, b) = CapBand(font);
        return Math.Min(MedalSheet.RingMaxPt, (float)Math.Floor(MaxCapMm / (b - t) / (float)MedalSheet.MmPerPt * 4) / 4);
    }

    private static readonly object GuideLock = new();
    private static Image? _guide;

    /// <summary>Taranmış etiket kağıdı (A4, 120 dpi): yalnız ekranda kılavuz; baskıya ve PDF'e hiç girmez.</summary>
    public static Image? Guide
    {
        get
        {
            lock (GuideLock)
            {
                if (_guide is not null) return _guide;
                using var s = typeof(MedalRender).Assembly.GetManifestResourceStream("NotasyonOtomasyonu.App.medal.gsb_etiket_kagidi.jpg");
                if (s is null) return null;
                using var img = Image.FromStream(s);
                return _guide = new Bitmap(img);
            }
        }
    }

    private static float Pt(double mm) => (float)(mm * PtPerMm);

    // ================= Sığdırma =================

    /// <summary>Tek karakterin genişliği (boşluk dahil; tipografik ölçü boşluğu 0 sayar).</summary>
    private static float CharWidth(string? font, char ch, float pt)
        => ch == ' ' ? CardFonts.MeasureWidth(font, "a a", pt) - CardFonts.MeasureWidth(font, "aa", pt)
                     : CardFonts.MeasureWidth(font, ch.ToString(), pt);

    private static float ArcLength(string? font, string text, float pt)
    {
        float w = 0;
        foreach (var ch in text) w += CharWidth(font, ch, pt);
        return w + TrackingPerPt * pt * Math.Max(0, text.Length - 1);
    }

    /// <summary>Yazının halka yayına sığdığı en büyük punto (en çok <see cref="MedalSheet.RingMaxPt"/>, en az <see cref="MedalSheet.RingMinPt"/>).</summary>
    public static ArcFit FitArc(string? font, string text, bool top)
    {
        double half = top ? MedalSheet.TopArcHalfDeg : MedalSheet.BottomArcHalfDeg;
        float r = Pt(MedalSheet.RingRadius);
        float max = MaxRingPt(font);
        if (string.IsNullOrWhiteSpace(text)) return new ArcFit(max, 0, true);
        for (float pt = max; pt >= MedalSheet.RingMinPt - 0.001f; pt -= 0.25f)
        {
            float span = (float)(ArcLength(font, text, pt) / r * 180 / Math.PI);
            if (span <= 2 * half) return new ArcFit(pt, span, true);
        }
        float min = MedalSheet.RingMinPt;
        return new ArcFit(min, (float)(ArcLength(font, text, min) / r * 180 / Math.PI), false);
    }

    /// <summary>Etiketin yazıları sığıyor mu (sığmayan etiket ekranda kırmızı çerçeveyle gösterilir).</summary>
    public static bool Fits(MedalLabel l, string layout, string? font)
        => layout == MedalConfig.Center ? FitCenter(l, font).Fits : FitArc(font, l.Event, true).Fits && FitArc(font, l.BottomText, false).Fits;

    // ================= Çizim =================

    /// <summary>
    /// Etiketin yazıları. <paramref name="dxMm"/>/<paramref name="dyMm"/>: yazıcı kaydırması (yalnız baskıda verilir).
    /// </summary>
    public static void DrawLabel(Graphics g, MedalLabel l, int slot, string layout, string? font, double dxMm = 0, double dyMm = 0)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        if (layout == MedalConfig.Center)
        {
            // boş (logosuz) etiket: kesimin ortasına
            var (cx, cy) = MedalSheet.Center(slot);
            DrawCenter(g, l, new PointF(Pt(cx + dxMm), Pt(cy + dyMm)), font);
        }
        else
        {
            var (rx, ry) = MedalSheet.RingCenter(slot);
            var c = new PointF(Pt(rx + dxMm), Pt(ry + dyMm));
            DrawArc(g, l.Event, c, top: true, font);
            DrawArc(g, l.BottomText, c, top: false, font);
        }
        g.Restore(state);
    }

    /// <summary>
    /// Yay yazısı: harfler tek tek, büyük harf ortası şeridin orta çizgisinde. Üst yayda harflerin tepesi dışa,
    /// alt yayda içe bakar; ikisi de soldan sağa okunur.
    /// </summary>
    private static void DrawArc(Graphics g, string text, PointF c, bool top, string? font)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var fit = FitArc(font, text, top);
        float pt = fit.Pt, r = Pt(MedalSheet.RingRadius), track = TrackingPerPt * pt;
        var (capTop, capBottom) = CapBand(font);
        float capMid = (capTop + capBottom) / 2 * pt;   // satır kutusunun tepesinden büyük harf ortasına
        using var f = CardFonts.Create(font, pt);
        using var brush = new SolidBrush(Ink);
        var fmt = StringFormat.GenericTypographic;
        // üst yayda açı tepeden saat yönünde; alt yayda dipten saat yönünde (artı = sola). İkisi de sağa kaydırılır.
        float shift = (float)(top ? MedalSheet.TopArcShiftDeg : MedalSheet.BottomArcShiftDeg);
        float angle = top ? shift - fit.SpanDeg / 2 : -shift + fit.SpanDeg / 2;
        foreach (var ch in text)
        {
            float w = CharWidth(font, ch, pt);
            float deg = (float)(w / r * 180 / Math.PI), trackDeg = (float)(track / r * 180 / Math.PI);
            float mid = top ? angle + deg / 2 : angle - deg / 2;
            if (ch != ' ')
            {
                var s = g.Save();
                g.TranslateTransform(c.X, c.Y);
                g.RotateTransform(mid);
                // Büyük harfin ortası şeridin orta çizgisinde (üstte harf dışa, altta içe bakar). Ş/Ç çengeli taban
                // çizgisinin altına sarkar: üst yayda amblemden, alt yayda kesimden uzaklaşsın diye biraz kaydırılır.
                float y = (top ? -(r + CedillaBias) : r - CedillaBias) - capMid;
                g.DrawString(ch.ToString(), f, brush, -w / 2, y, fmt);
                g.Restore(s);
            }
            angle += (top ? 1 : -1) * (deg + trackDeg);
        }
    }

    /// <summary>Çengel payı (0,2 mm): yay, çengelin sarktığı kenardan bu kadar uzaklaştırılır.</summary>
    private static readonly float CedillaBias = Pt(0.2);

    /// <summary>Orta yerleşimin kutusu: 28 × 19 mm (yazı halkasının içinde değil; boş etiket içindir).</summary>
    private static readonly SizeF CenterBoxMm = new(28, 19);

    private static string[] CenterLines(MedalLabel l)
        => new[] { l.Event, l.Category, l.Rank }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();

    private static (float Pt, bool Fits) FitCenter(MedalLabel l, string? font)
    {
        var lines = CenterLines(l);
        if (lines.Length == 0) return (10, true);
        float w = Pt(CenterBoxMm.Width), h = Pt(CenterBoxMm.Height), spacing = CardFonts.LineSpacing(font);
        for (float pt = 11; pt >= 5; pt -= 0.25f)
            if (lines.Max(s => CardFonts.MeasureWidth(font, s, pt)) <= w && lines.Length * pt * spacing <= h) return (pt, true);
        return (5, false);
    }

    private static void DrawCenter(Graphics g, MedalLabel l, PointF c, string? font)
    {
        var lines = CenterLines(l);
        if (lines.Length == 0) return;
        var (pt, _) = FitCenter(l, font);
        using var f = CardFonts.Create(font, pt);
        using var brush = new SolidBrush(Ink);
        float lh = pt * CardFonts.LineSpacing(font);
        float y = c.Y - lh * lines.Length / 2;
        foreach (var s in lines)
        {
            float w = CardFonts.MeasureWidth(font, s, pt);
            g.DrawString(s, f, brush, c.X - w / 2, y, StringFormat.GenericTypographic);
            y += lh;
        }
    }

    /// <summary>Ekran kılavuzu: taranmış kağıt (varsa) ya da kesim ve amblem çizgileri. Baskıda çağrılmaz.</summary>
    public static void DrawGuide(Graphics g, bool scan)
    {
        var page = new RectangleF(0, 0, PageSizePt.Width, PageSizePt.Height);
        if (scan && Guide is { } img)
        {
            var prev = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(img, page);
            g.InterpolationMode = prev;
            return;
        }
        using var cut = new Pen(Color.FromArgb(170, 170, 170), 0.6f);
        using var emb = new Pen(Color.FromArgb(235, 160, 160), 0.6f) { DashStyle = DashStyle.Dash };
        for (int s = 0; s < MedalSheet.PerSheet; s++)
        {
            var (x, y) = MedalSheet.Center(s);
            var (ex, ey) = MedalSheet.EmblemCenter(s);
            float r = Pt(MedalSheet.CutRadius), er = Pt(MedalSheet.EmblemRadius);
            g.DrawEllipse(cut, Pt(x) - r, Pt(y) - r, 2 * r, 2 * r);
            g.DrawEllipse(emb, Pt(ex) - er, Pt(ey) - er, 2 * er, 2 * er);
        }
    }

    /// <summary>
    /// Hizalama sayfası (düz A4'e basılır, etiket kağıdının üstüne konup ışığa tutulur): her etiketin kesim çemberi,
    /// amblem çemberi, merkez artısı ve 1 mm'lik cetvel çizgileri. Yazıcı kaydırması uygulanır.
    /// </summary>
    public static void DrawAlignment(Graphics g, double dxMm, double dyMm)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var thin = new Pen(Ink, 0.35f);
        using var dash = new Pen(Color.FromArgb(200, 30, 30), 0.35f) { DashStyle = DashStyle.Dash };
        using var f = CardFonts.Create(null, 6);
        using var brush = new SolidBrush(Ink);
        for (int s = 0; s < MedalSheet.PerSheet; s++)
        {
            var (x, y) = MedalSheet.Center(s);
            var (ex, ey) = MedalSheet.EmblemCenter(s);
            float cx = Pt(x + dxMm), cy = Pt(y + dyMm), r = Pt(MedalSheet.CutRadius);
            g.DrawEllipse(thin, cx - r, cy - r, 2 * r, 2 * r);
            float ecx = Pt(ex + dxMm), ecy = Pt(ey + dyMm), er = Pt(MedalSheet.EmblemRadius);
            g.DrawEllipse(dash, ecx - er, ecy - er, 2 * er, 2 * er);
            // merkez artısı ve iki yana ±5 mm cetvel
            g.DrawLine(thin, cx - Pt(6), cy, cx + Pt(6), cy);
            g.DrawLine(thin, cx, cy - Pt(6), cx, cy + Pt(6));
            for (int mm = -5; mm <= 5; mm++)
            {
                float t = Pt(mm == 0 ? 0 : mm % 5 == 0 ? 1.6 : 0.8);
                g.DrawLine(thin, cx + Pt(mm), cy - t, cx + Pt(mm), cy + t);
                g.DrawLine(thin, cx - t, cy + Pt(mm), cx + t, cy + Pt(mm));
            }
            g.DrawString((s + 1).ToString(), f, brush, cx - r, cy - r, StringFormat.GenericTypographic);
        }
        var note = $"Hizalama sayfası • düz kağıda basın, etiket kağıdının üstüne koyup ışığa tutun • kaydırma X {dxMm:+0.0;-0.0;0} mm, Y {dyMm:+0.0;-0.0;0} mm";
        g.DrawString(note, f, brush, Pt(12), Pt(MedalSheet.PageH - 8), StringFormat.GenericTypographic);
    }
}

/// <summary>Madalya etiketlerini basar ya da PDF'e kaydeder: her etiket kağıdı bir sayfa, yalnız yazılar (kılavuz yok).</summary>
public sealed class MedalPrinter : IPagedOutput
{
    private readonly List<List<(int Slot, MedalLabel Label)>> _sheets;
    private readonly string _layout;
    private readonly string? _font;
    private readonly double _dx, _dy;
    private readonly bool _alignment;

    public MedalPrinter(MedalSheetPlan plan, string layout, string? font, double dxMm, double dyMm)
    {
        _sheets = Enumerable.Range(0, plan.SheetCount).Select(s => plan.OnSheet(s).ToList()).Where(s => s.Count > 0).ToList();
        (_layout, _font, _dx, _dy) = (layout, font, dxMm, dyMm);
    }

    private MedalPrinter(double dxMm, double dyMm)
    {
        _sheets = new() { new() };
        (_layout, _font, _dx, _dy, _alignment) = (MedalConfig.Ring, null, dxMm, dyMm, true);
    }

    /// <summary>Tek sayfalık hizalama çıktısı.</summary>
    public static MedalPrinter Alignment(double dxMm, double dyMm) => new(dxMm, dyMm);

    public int LabelCount => _sheets.Sum(s => s.Count);
    public string DocumentName => _alignment ? "Madalya etiketi hizalama sayfası" : "Madalya etiketleri";
    public SizeF PageSizePt => MedalRender.PageSizePt;
    public bool Landscape => false;
    public int PageCount => _sheets.Count;
    public object PageKey(int page) => page;

    public void DrawPage(Graphics g, int page)
    {
        if (_alignment) { MedalRender.DrawAlignment(g, _dx, _dy); return; }
        foreach (var (slot, label) in _sheets[page]) MedalRender.DrawLabel(g, label, slot, _layout, _font, _dx, _dy);
    }
}
