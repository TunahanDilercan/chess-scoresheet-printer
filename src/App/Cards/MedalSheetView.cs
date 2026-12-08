using System.Drawing.Drawing2D;
using NotasyonOtomasyonu.Core;

namespace NotasyonOtomasyonu.App.Cards;

/// <summary>
/// A4 madalya etiketi kağıdının ekrandaki görünümü: arkada taranmış kağıt (kılavuz), üstte etiket yazıları — baskıyla
/// aynı çizim. Etiket sürüklenip başka yuvaya bırakılır (dolu yuvayla yer değiştirir); çift tık ya da sağ tık yuvayı
/// "kullanılmış" işaretler (önceki turnuvada kullanılan etiket). Klavye: oklar yuva seçer, Ctrl+ok etiketi taşır,
/// Boşluk kullanılmış işaretini değiştirir.
/// </summary>
public sealed class MedalSheetView : Control
{
    private MedalSheetPlan _plan = new();
    private int _sheet;
    private int _hover = -1, _selected = -1, _dragFrom = -1, _dropTarget = -1;
    private Point _downAt;
    private bool _dragging;

    public MedalSheetView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.FromArgb(236, 236, 230);
        AccessibleName = "Madalya etiketi kağıdı";
        AccessibleRole = AccessibleRole.Diagram;
    }

    public MedalSheetPlan Plan { get => _plan; set { _plan = value; _sheet = Math.Min(_sheet, value.SheetCount - 1); Invalidate(); } }

    /// <summary>Gösterilen kağıt (0'dan).</summary>
    public int Sheet
    {
        get => _sheet;
        set { _sheet = Math.Clamp(value, 0, _plan.SheetCount - 1); Invalidate(); }
    }

    public string Layout { get; set; } = MedalConfig.Ring;
    public string? FontName { get; set; } = MedalRender.DefaultFont;
    public bool ShowGuide { get; set; } = true;

    /// <summary>Seçili yuva (sayfalar boyunca numara); -1 yok.</summary>
    public int SelectedSlot => _selected;

    /// <summary>Taşıma ya da kullanılmış işareti değişti (yerleşim değişti).</summary>
    public event Action? PlanChanged;

    /// <summary>Seçili ya da fareyle üstünde durulan yuva değişti (büyütülmüş önizleme için).</summary>
    public event Action<int>? FocusSlotChanged;

    /// <summary>Kullanıcıya kısa bilgi ("kullanılmış yuvaya taşınamaz").</summary>
    public event Action<string>? Message;

    // ================= Ölçek =================

    /// <summary>Kağıdın ekrandaki dikdörtgeni (piksel) ve mm başına piksel.</summary>
    private (RectangleF Page, float PxPerMm) Geometry()
    {
        const float pad = 8;
        float w = ClientSize.Width - 2 * pad, h = ClientSize.Height - 2 * pad;
        float s = Math.Max(0.1f, Math.Min(w / (float)MedalSheet.PageW, h / (float)MedalSheet.PageH));
        float pw = (float)MedalSheet.PageW * s, ph = (float)MedalSheet.PageH * s;
        return (new RectangleF((ClientSize.Width - pw) / 2, (ClientSize.Height - ph) / 2, pw, ph), s);
    }

    private int SlotAt(Point p)
    {
        var (page, s) = Geometry();
        int local = MedalSheet.HitTest((p.X - page.X) / s, (p.Y - page.Y) / s);
        return local < 0 ? -1 : _sheet * MedalSheet.PerSheet + local;
    }

    private RectangleF SlotRect(int slot, RectangleF page, float s)
    {
        var (x, y) = MedalSheet.Center(slot);
        float r = (float)MedalSheet.CutRadius * s;
        return new RectangleF(page.X + (float)x * s - r, page.Y + (float)y * s - r, 2 * r, 2 * r);
    }

    // ================= Çizim =================

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var (page, s) = Geometry();
        using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillRectangle(shadow, page.X + 3, page.Y + 3, page.Width, page.Height);
        g.FillRectangle(Brushes.White, page);

        // kılavuz ve yazılar: baskıdaki çizim, punto biriminde ölçeklenmiş
        var state = g.Save();
        g.PageUnit = GraphicsUnit.Point;
        float toPt = 72f / g.DpiX;
        g.TranslateTransform(page.X * toPt, page.Y * toPt);
        float k = s * 25.4f / g.DpiX;   // 1 punto → s·25,4/72 piksel
        g.ScaleTransform(k, k);
        Overlay.PagedOutput.Prepare(g);
        lock (Overlay.PagedOutput.Gate)
        {
            MedalRender.DrawGuide(g, ShowGuide);
            foreach (var (slot, label) in _plan.OnSheet(_sheet))
                if (!(_dragging && slot == _dragFrom)) MedalRender.DrawLabel(g, label, slot, Layout, FontName);
        }
        g.Restore(state);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var small = new Font("Segoe UI", Math.Max(6.5f, Math.Min(9f, s * 3.2f)));
        for (int i = 0; i < MedalSheet.PerSheet; i++)
        {
            int slot = _sheet * MedalSheet.PerSheet + i;
            var rc = SlotRect(i, page, s);
            if (_plan.IsUsed(slot))
            {
                using var hatch = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(150, 90, 90, 90), Color.FromArgb(120, 255, 255, 255));
                g.FillEllipse(hatch, rc);
                TextRenderer.DrawText(g, "kullanılmış", small, Rectangle.Round(rc), Color.FromArgb(60, 60, 60),
                                      TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            else if (_plan.At(slot) is { } l && !MedalRender.Fits(l, Layout, FontName))
            {
                using var warn = new Pen(Color.FromArgb(220, 30, 30), 2f) { DashStyle = DashStyle.Dash };
                g.DrawEllipse(warn, rc);
            }
            // yuva numarası (sol üstte, kağıdın dışında kalan boşlukta)
            TextRenderer.DrawText(g, (i + 1).ToString(), small, new Point((int)(rc.X - 2), (int)(rc.Y - 2)), Color.FromArgb(120, 120, 120));
            Color? ring = slot == _dropTarget ? (_plan.IsUsed(slot) ? Color.FromArgb(220, 30, 30) : Color.FromArgb(40, 140, 60))
                        : slot == _selected ? Color.FromArgb(30, 110, 200)
                        : slot == _hover ? Color.FromArgb(140, 30, 110, 200) : null;
            if (ring is { } c)
                using (var pen = new Pen(c, slot == _dropTarget || slot == _selected ? 3f : 2f)) g.DrawEllipse(pen, rc);
        }

        // sürüklenen etiket fareyle birlikte (yarı saydam daire ve kısa yazı)
        if (_dragging && _plan.At(_dragFrom) is { } dragged)
        {
            var p = PointToClient(Cursor.Position);
            float r = (float)MedalSheet.CutRadius * s;
            var rc = new RectangleF(p.X - r, p.Y - r, 2 * r, 2 * r);
            using var fill = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
            g.FillEllipse(fill, rc);
            using var pen = new Pen(Color.FromArgb(30, 110, 200), 2f) { DashStyle = DashStyle.Dash };
            g.DrawEllipse(pen, rc);
            TextRenderer.DrawText(g, dragged.Category + "\n" + dragged.Rank, small, Rectangle.Round(rc), Color.Black,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
        if (Focused && _selected < 0)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Round(RectangleF.Inflate(page, 2, 2)));
    }

    // ================= Fare =================

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int slot = SlotAt(e.Location);
        if (_dragFrom >= 0 && e.Button == MouseButtons.Left)
        {
            if (!_dragging && (Math.Abs(e.X - _downAt.X) > 4 || Math.Abs(e.Y - _downAt.Y) > 4)) { _dragging = true; Cursor = Cursors.SizeAll; }
            if (_dragging) { _dropTarget = slot; Invalidate(); return; }
        }
        if (slot != _hover)
        {
            _hover = slot;
            Cursor = slot >= 0 && _plan.At(slot) is not null ? Cursors.Hand : Cursors.Default;
            Invalidate();
            FocusSlotChanged?.Invoke(slot >= 0 ? slot : _selected);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover >= 0) { _hover = -1; Invalidate(); FocusSlotChanged?.Invoke(_selected); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int slot = SlotAt(e.Location);
        if (e.Button == MouseButtons.Right) { if (slot >= 0) ToggleUsed(slot); return; }
        if (e.Button != MouseButtons.Left) return;
        Select(slot);
        _downAt = e.Location;
        _dragFrom = slot >= 0 && _plan.At(slot) is not null ? slot : -1;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            int to = SlotAt(e.Location);
            if (to >= 0) MoveLabel(_dragFrom, to);
        }
        _dragging = false;
        _dragFrom = _dropTarget = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && SlotAt(e.Location) is var slot && slot >= 0) ToggleUsed(slot);
    }

    // ================= Klavye =================

    protected override bool IsInputKey(Keys keyData)
        => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int cur = _selected >= 0 ? _selected : _sheet * MedalSheet.PerSheet;
        int local = cur % MedalSheet.PerSheet;
        int delta = e.KeyCode switch
        {
            Keys.Left when local % MedalSheet.Cols > 0 => -1,
            Keys.Right when local % MedalSheet.Cols < MedalSheet.Cols - 1 => 1,
            Keys.Up when local >= MedalSheet.Cols => -MedalSheet.Cols,
            Keys.Down when local < MedalSheet.PerSheet - MedalSheet.Cols => MedalSheet.Cols,
            _ => 0,
        };
        if (delta != 0)
        {
            if (e.Control && _plan.At(cur) is not null) { if (MoveLabel(cur, cur + delta)) Select(cur + delta); }
            else Select(cur + delta);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Space && _selected >= 0) { ToggleUsed(_selected); e.Handled = true; }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    // ================= İşlemler =================

    private void Select(int slot)
    {
        _selected = slot;
        Invalidate();
        FocusSlotChanged?.Invoke(slot);
        if (slot >= 0)
        {
            var l = _plan.At(slot);
            AccessibilityNotifyClients(AccessibleEvents.Focus, -1);
            AccessibleDescription = $"Yuva {slot % MedalSheet.PerSheet + 1}: " + (_plan.IsUsed(slot) ? "kullanılmış" : l is null ? "boş" : l.BottomText);
        }
    }

    /// <summary>Etiketi taşır (ya da yer değiştirir); kullanılmış yuvaya taşınmaz.</summary>
    public bool MoveLabel(int from, int to)
    {
        if (_plan.IsUsed(to)) { Message?.Invoke($"{to % MedalSheet.PerSheet + 1}. yuva kullanılmış: etiket oraya taşınamaz."); return false; }
        if (!_plan.Move(from, to)) return false;
        Invalidate();
        PlanChanged?.Invoke();
        return true;
    }

    /// <summary>İlk kağıtta yuvayı kullanılmış/boş işaretler (sonraki kağıtlar yenidir).</summary>
    public void ToggleUsed(int slot)
    {
        if (slot >= MedalSheet.PerSheet) { Message?.Invoke("Yalnız ilk kağıtta kullanılmış yuva işaretlenir; sonraki kağıtlar yenidir."); return; }
        if (!_plan.ToggleUsed(slot)) return;
        _sheet = Math.Min(_sheet, _plan.SheetCount - 1);
        Invalidate();
        PlanChanged?.Invoke();
        FocusSlotChanged?.Invoke(slot);
    }
}
