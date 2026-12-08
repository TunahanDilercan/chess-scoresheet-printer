using System.Globalization;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;

namespace NotasyonOtomasyonu.App.Cards;

/// <summary>
/// Masa kartları penceresindeki "Madalya etiketleri" bölümü: hazır GSB logolu 24'lük yuvarlak etiket kağıdına
/// derece yazıları. Solda A4 kağıt (taranmış kağıt kılavuzuyla; etiketler sürüklenir, kullanılmış yuvalar
/// işaretlenir), sağda kategoriler ve derece sayıları (yönergeden okunabilir), yerleşim, yazıcı kaydırması ve seçili
/// etiketin büyütülmüş görünümü. Baskı ve PDF'te kılavuz yoktur: yalnız siyah yazılar basılır.
/// </summary>
public sealed class MedalPanel : UserControl
{
    private static readonly Color GreenDark = Color.FromArgb(95, 122, 70);
    private static readonly Color Green = Color.FromArgb(118, 150, 86);
    private static readonly Color Border = Color.FromArgb(208, 208, 198);
    private static readonly CultureInfo Tr = new("tr-TR");

    private readonly CardsContext _ctx;
    private MedalConfig Cfg => _ctx.Config.Cards.Medals;
    private readonly MedalSheetPlan _plan = new();
    private bool _loading = true;

    private readonly MedalSheetView _view = new() { Dock = DockStyle.Left, Width = 460 };
    private readonly TextBox _txtEvent = new() { Width = 330, AccessibleName = "Üst yaydaki turnuva adı" };
    private readonly Button _btnEventReset = new() { Text = "↺", Width = 32, Height = 28, AccessibleName = "Turnuva adını geri al" };
    private readonly Button _btnDirective = Icons.Set(new Button { Text = "Yönergeden oku…", AutoSize = true, Height = 32 }, Ico.Doc);
    private readonly Label _lblDirective = new() { AutoSize = false, Width = 330, Height = 34, ForeColor = Color.DimGray };
    private readonly DataGridView _grid = new() { AccessibleName = "Madalya kategorileri", Width = 520, Height = 168 };
    private readonly RadioButton _rbRing = new() { Text = "Halka: logoya ve kırmızıya binmez", AutoSize = true };
    private readonly RadioButton _rbCenter = new() { Text = "Orta: boş (logosuz) etiket", AutoSize = true };
    private readonly ComboBox _cboFont = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, AccessibleName = "Etiket yazı tipi" };
    private readonly CheckBox _chkGuide = new() { Text = "Taranmış kağıdı göster (yalnız ekranda, basılmaz)", AutoSize = true };
    private readonly NumericUpDown _numX = Offset("Yazıcı kaydırması X (mm)");
    private readonly NumericUpDown _numY = Offset("Yazıcı kaydırması Y (mm)");
    private readonly Button _btnAlign = Icons.Set(new Button { Text = "Hizalama sayfası…", AutoSize = true, Height = 30 }, Ico.Print);
    private readonly Button _btnPrev = new() { Text = "◀", Width = 34, Height = 30, AccessibleName = "Önceki kağıt" };
    private readonly Button _btnNext = new() { Text = "▶", Width = 34, Height = 30, AccessibleName = "Sonraki kağıt" };
    private readonly Label _lblSheet = new() { AutoSize = true, Margin = new Padding(4, 7, 4, 0) };
    private readonly Button _btnClearUsed = new() { Text = "Kullanılmışları temizle", AutoSize = true, Height = 30 };
    private readonly Button _btnReflow = new() { Text = "Sırayı sıfırla", AutoSize = true, Height = 30 };
    private readonly PictureBox _zoom = new() { Width = 160, Height = 160, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White };
    private readonly Label _lblZoom = new() { AutoSize = false, Width = 160, Height = 52, ForeColor = Color.DimGray, TextAlign = ContentAlignment.TopCenter };
    private readonly Label _lblStatus = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(10, 11, 0, 0) };
    private readonly BusyStrip _busy = new();
    private readonly Button _btnPdf = Icons.Set(new Button { Text = "PDF Kaydet", Width = 150, Height = 40 }, Ico.Pdf);
    private readonly Button _btnPrint = Icons.Set(new Button { Text = "Önizle ve Yazdır", Width = 200, Height = 40, BackColor = Color.FromArgb(118, 150, 86), ForeColor = Color.White }, Ico.Print);
    private int _zoomSlot = -1;

    private static NumericUpDown Offset(string name) => new()
    {
        Minimum = -15, Maximum = 15, DecimalPlaces = 1, Increment = 0.5m, Width = 64, AccessibleName = name, TextAlign = HorizontalAlignment.Right
    };

    public MedalPanel(CardsContext ctx)
    {
        _ctx = ctx;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(250, 250, 247);
        BuildLayout();

        foreach (var n in CardFonts.Names) _cboFont.Items.Add(n);
        _cboFont.SelectedItem = _cboFont.Items.Contains(Cfg.FontName) ? Cfg.FontName : MedalRender.DefaultFont;
        (Cfg.Layout == MedalConfig.Center ? _rbCenter : _rbRing).Checked = true;
        _chkGuide.Checked = Cfg.ShowGuide;
        _numX.Value = (decimal)Math.Clamp(Cfg.OffsetX, -15, 15);
        _numY.Value = (decimal)Math.Clamp(Cfg.OffsetY, -15, 15);
        var defaultEvent = MedalAwards.EventLine(ctx.EventName);
        _txtEvent.Text = Cfg.EventSource == defaultEvent && Cfg.EventText.Trim().Length > 0 ? Cfg.EventText : defaultEvent;
        _plan.SetUsed(Cfg.UsedSlots);
        FillGrid();
        _loading = false;
        Rebuild();

        _txtEvent.TextChanged += (_, _) =>
        {
            var def = MedalAwards.EventLine(_ctx.EventName);
            (Cfg.EventSource, Cfg.EventText) = _txtEvent.Text.Trim() == def ? ("", "") : (def, _txtEvent.Text.Trim());
            Rebuild();
        };
        _btnEventReset.Click += (_, _) => _txtEvent.Text = MedalAwards.EventLine(_ctx.EventName);
        _btnDirective.Click += async (_, _) => await ReadDirectiveAsync();
        _rbRing.CheckedChanged += (_, _) => { if (_rbRing.Checked) SetLayout(MedalConfig.Ring); };
        _rbCenter.CheckedChanged += (_, _) => { if (_rbCenter.Checked) SetLayout(MedalConfig.Center); };
        _cboFont.SelectedIndexChanged += (_, _) => { Cfg.FontName = (string)_cboFont.SelectedItem!; Save(); RefreshView(); };
        _chkGuide.CheckedChanged += (_, _) => { Cfg.ShowGuide = _chkGuide.Checked; Save(); RefreshView(); };
        _numX.ValueChanged += (_, _) => { Cfg.OffsetX = (double)_numX.Value; Save(); };
        _numY.ValueChanged += (_, _) => { Cfg.OffsetY = (double)_numY.Value; Save(); };
        _btnAlign.Click += (_, _) => PrintAlignment();
        new ToolTip { AutoPopDelay = 20000 }.SetToolTip(_btnAlign,
            "Her etiketin kesim çemberi, amblem çemberi ve mm cetvelli artı işareti düz A4'e basılır. Etiket kağıdının üstüne koyup " +
            "ışığa tutun; artı amblemin ortasına düşmüyorsa farkı X/Y kaydırmasına yazın (+ sağa / aşağı).");
        _btnPrev.Click += (_, _) => { _view.Sheet--; UpdateSheetNav(); };
        _btnNext.Click += (_, _) => { _view.Sheet++; UpdateSheetNav(); };
        _btnClearUsed.Click += (_, _) => { _plan.SetUsed(Array.Empty<int>()); PlanChanged(); };
        _btnReflow.Click += (_, _) => { _plan.Reset(); PlanChanged(); };
        _view.PlanChanged += PlanChanged;
        _view.FocusSlotChanged += ShowZoom;
        _view.Message += m => _lblStatus.Text = m;
        _btnPrint.Click += (_, _) => Print();
        _btnPdf.Click += (_, _) => SavePdf();
        _busy.BusyChanged += busy => { _btnPrint.Enabled = _btnPdf.Enabled = _btnAlign.Enabled = !busy; _lblStatus.Visible = !busy; };
        Resize += (_, _) => FitView();
    }

    /// <summary>Pencere kapanırken süren yazdırma/PDF durdurulur.</summary>
    public void CancelWork() => _busy.Cancel();

    // ================= Yerleşim =================
    private void BuildLayout()
    {
        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            Padding = new Padding(12, 10, 8, 0)
        };
        right.Controls.Add(Header("Etiket yazısı (üst yay: turnuva, alt yay: kategori · derece)", 0));
        right.Controls.Add(Row(new Label { Text = "Turnuva:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) }, _txtEvent, _btnEventReset));

        right.Controls.Add(Header("Dereceler (her kategoride)", 6));
        right.Controls.Add(Row(_btnDirective, _lblDirective));
        BuildGrid();
        right.Controls.Add(_grid);

        right.Controls.Add(Header("Yerleşim ve baskı", 6));
        var options = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        var layoutBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        layoutBox.Controls.AddRange(new Control[] { _rbRing, _rbCenter });
        options.Controls.Add(layoutBox);
        options.Controls.Add(Row(new Label { Text = "Yazı tipi:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) }, _cboFont));
        options.Controls.Add(_chkGuide);
        options.Controls.Add(Row(new Label { Text = "Yazıcı kaydırması  X:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, _numX,
                                 new Label { Text = "Y:", AutoSize = true, Margin = new Padding(8, 6, 4, 0) }, _numY,
                                 new Label { Text = "mm", AutoSize = true, Margin = new Padding(4, 6, 0, 0) }));
        options.Controls.Add(Row(_btnAlign, new Label
        {
            AutoSize = false, Width = 200, Height = 34, ForeColor = Color.Gray, Margin = new Padding(4, 0, 0, 0),
            Text = "Yalnız baskıya uygulanır: + sağa / aşağı."
        }));
        options.Controls.Add(Row(_btnPrev, _lblSheet, _btnNext, _btnClearUsed, _btnReflow));
        options.Controls.Add(new Label
        {
            AutoSize = false, Width = 340, Height = 58, ForeColor = Color.Gray,
            Text = "Etiketi sürükleyip başka yuvaya bırakın (dolu yuvayla yer değiştirir). Önceden kullanılmış yuvayı çift tık ya da sağ tıkla işaretleyin; etiketler boş yuvalara geçer."
        });
        var zoomBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(6, 0, 0, 0) };
        zoomBox.Controls.Add(_zoom);
        zoomBox.Controls.Add(_lblZoom);
        right.Controls.Add(Row(options, zoomBox));

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(12), BackColor = Color.FromArgb(242, 242, 236) };
        var bl = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        bl.Controls.AddRange(new Control[] { _lblStatus, _busy });
        var br = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        br.Controls.AddRange(new Control[] { _btnPdf, _btnPrint });
        bottom.Controls.Add(bl);
        bottom.Controls.Add(br);
        foreach (var b in new[] { _btnDirective, _btnAlign, _btnPrev, _btnNext, _btnClearUsed, _btnReflow, _btnPdf, _btnPrint, _btnEventReset }) Style(b);
        _btnPrint.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);

        var viewHost = new Panel { Dock = DockStyle.Left, Width = 470, Padding = new Padding(6, 6, 0, 6) };
        _view.Dock = DockStyle.Fill;
        viewHost.Controls.Add(_view);
        Controls.Add(right);
        Controls.Add(viewHost);
        Controls.Add(bottom);
    }

    /// <summary>Kağıt görünümü panelin yüksekliğine göre A4 oranında; sağ tarafa en az 560 piksel kalır.</summary>
    private void FitView()
    {
        if (_view.Parent is not { } host) return;
        int h = Math.Max(200, ClientSize.Height - 64);
        host.Width = Math.Clamp((int)(h * MedalSheet.PageW / MedalSheet.PageH) + 12, 260, Math.Max(260, ClientSize.Width - 560));
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        p.Controls.AddRange(controls);
        return p;
    }

    private Label Header(string text, int top) => new()
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI", 9.75f, FontStyle.Bold), ForeColor = GreenDark, Margin = new Padding(0, top, 0, 4)
    };

    private static void Style(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.Cursor = Cursors.Hand;
        b.Margin = new Padding(4, 0, 4, 0);
        bool primary = b.BackColor == Green;
        if (!primary) b.BackColor = Color.White;
        b.FlatAppearance.BorderColor = primary ? GreenDark : Border;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(134, 168, 100) : Color.FromArgb(236, 241, 231);
    }

    private void BuildGrid()
    {
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _grid.MultiSelect = false;
        _grid.RowTemplate.Height = 28;
        _grid.GridColor = Color.FromArgb(230, 230, 222);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Bas", HeaderText = "Bas", Width = 40 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kategori", HeaderText = "Etikette kategori", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ilk", HeaderText = "İlk", Width = 44, ToolTipText = "İlk kaç sporcuya derece etiketi (BİRİNCİSİ, İKİNCİSİ …)" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kiz", HeaderText = "Kız", Width = 44, ToolTipText = "Kız sporculardan ilk kaçına ayrı etiket (KIZLAR BİRİNCİSİ …); kız kategorisinde kullanılmaz" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ek", HeaderText = "Ek ödül (; ile ayırın)", Width = 170, ToolTipText = "ör. EN İYİ KADIN SPORCU; EN GENÇ SPORCU" });
        foreach (var c in new[] { "Ilk", "Kiz" }) _grid.Columns[c]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValidating += (_, e) =>
        {
            var col = _grid.Columns[e.ColumnIndex].Name;
            if (col is not ("Ilk" or "Kiz")) return;
            if (!int.TryParse(e.FormattedValue?.ToString(), out var n) || n < 0 || n > MedalAwards.MaxRank)
            {
                e.Cancel = true;
                _lblStatus.Text = $"Derece sayısı 0–{MedalAwards.MaxRank} arası olmalı.";
            }
        };
        _grid.CellValueChanged += (_, e) => { if (e.RowIndex >= 0 && !_loading) { SaveRow(_grid.Rows[e.RowIndex]); Rebuild(); } };
    }

    // ================= Veri =================
    private static string KeyOf(CategoryRef c) => CardConfig.CategoryKey(EventGrouping.ShortCategory(c.Name));

    private MedalCategoryConfig RuleFor(CategoryRef c)
        => Cfg.Categories.TryGetValue(KeyOf(c), out var r) ? r
         : new MedalCategoryConfig { Print = true, Top = Cfg.Defaults.Top, Girls = Cfg.Defaults.Girls, Extras = Cfg.Defaults.Extras };

    private void FillGrid()
    {
        _grid.Rows.Clear();
        foreach (var c in _ctx.Categories)
        {
            var r = RuleFor(c);
            bool girls = RegistrationCategories.IsGirls(c.Name);
            var label = r.Label.Trim().Length > 0 ? r.Label.Trim() : MedalAwards.CategoryLine(c.Name);
            int i = _grid.Rows.Add(r.Print, label, r.Top.ToString(), girls ? "—" : r.Girls.ToString(), r.Extras);
            var row = _grid.Rows[i];
            row.Tag = c;
            if (girls) { row.Cells["Kiz"].ReadOnly = true; row.Cells["Kiz"].ToolTipText = "Kız kategorisi: dereceler zaten kızlar arasında."; }
        }
    }

    private void SaveRow(DataGridViewRow row)
    {
        if (row.Tag is not CategoryRef c) return;
        Cfg.Categories[KeyOf(c)] = new MedalCategoryConfig
        {
            Print = row.Cells["Bas"].Value is true,
            Top = int.TryParse(row.Cells["Ilk"].Value?.ToString(), out var t) ? t : 0,
            Girls = int.TryParse(row.Cells["Kiz"].Value?.ToString(), out var g) ? g : 0,
            Extras = row.Cells["Ek"].Value?.ToString()?.Trim() ?? "",
            Label = (row.Cells["Kategori"].Value?.ToString() ?? "").Trim().ToUpper(Tr) is var l && l != MedalAwards.CategoryLine(c.Name) ? l : "",
        };
        Save();
    }

    private void Save() { if (!_loading) _ctx.SaveConfig(); }

    /// <summary>Basılacak etiketler: işaretli kategorilerin dereceleri, tablodaki sırayla.</summary>
    internal List<MedalLabel> BuildLabels()
    {
        var ev = _txtEvent.Text.Trim();
        var list = new List<MedalLabel>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is not CategoryRef c || row.Cells["Bas"].Value is not true) continue;
            var cat = (row.Cells["Kategori"].Value?.ToString() ?? "").Trim().ToUpper(Tr);
            int.TryParse(row.Cells["Ilk"].Value?.ToString(), out var top);
            int.TryParse(row.Cells["Kiz"].Value?.ToString(), out var girls);
            var rule = new AwardRule(top, girls, MedalAwards.SplitExtras(row.Cells["Ek"].Value?.ToString()));
            list.AddRange(MedalAwards.ForCategory(ev, cat, RegistrationCategories.IsGirls(c.Name), rule));
        }
        return list;
    }

    /// <summary>Etiketleri yeniden üretir; aynı kategori ve derecedeki etiket elle taşındığı yuvada kalır.</summary>
    private void Rebuild()
    {
        if (_loading) return;
        _plan.SetLabels(BuildLabels());
        PlanChanged();
    }

    private void PlanChanged()
    {
        Cfg.UsedSlots = _plan.Used.OrderBy(s => s).ToList();
        Save();
        _view.Plan = _plan;
        RefreshView();
    }

    private void RefreshView()
    {
        _view.Layout = _rbCenter.Checked ? MedalConfig.Center : MedalConfig.Ring;
        _view.FontName = _cboFont.SelectedItem as string;
        _view.ShowGuide = _chkGuide.Checked;
        _view.Invalidate();
        UpdateSheetNav();
        UpdateSummary();
        ShowZoom(_zoomSlot);
    }

    private void SetLayout(string layout)
    {
        Cfg.Layout = layout;
        Save();
        RefreshView();
    }

    private void UpdateSheetNav()
    {
        _lblSheet.Text = $"Kağıt {_view.Sheet + 1}/{_plan.SheetCount}";
        _btnPrev.Enabled = _view.Sheet > 0;
        _btnNext.Enabled = _view.Sheet < _plan.SheetCount - 1;
    }

    private void UpdateSummary()
    {
        int n = _plan.Labels.Count;
        var layout = _view.Layout;
        int tooLong = _plan.Labels.Count(l => !MedalRender.Fits(l, layout, _view.FontName));
        _lblStatus.Text = n == 0 ? "Basılacak etiket yok: kategori işaretleyin ya da derece sayısı girin."
            : $"{n} etiket, {_plan.SheetCount} kağıt" + (_plan.Used.Count > 0 ? $" (ilk kağıtta {_plan.Used.Count} kullanılmış yuva atlanır)" : "")
              + (tooLong > 0 ? $" • {tooLong} etiketin yazısı uzun: kırmızı kesikli çerçeveli, kısaltın" : "");
        _btnPrint.Enabled = _btnPdf.Enabled = n > 0 && !_busy.IsBusy;
    }

    // ================= Büyütülmüş etiket =================
    private void ShowZoom(int slot)
    {
        _zoomSlot = slot;
        if (slot < 0) slot = _plan.OnSheet(_view.Sheet).Select(p => p.Slot).DefaultIfEmpty(_view.Sheet * MedalSheet.PerSheet).First();
        const int size = 360;
        const float pxPerMm = 8f;
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.PageUnit = GraphicsUnit.Point;
            float toPt = 72f / g.DpiX, k = pxPerMm * 25.4f / g.DpiX;
            var (cx, cy) = MedalSheet.Center(slot);
            g.TranslateTransform(size / 2f * toPt, size / 2f * toPt);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-(float)cx * MedalRender.PtPerMm, -(float)cy * MedalRender.PtPerMm);
            PagedOutput.Prepare(g);
            lock (PagedOutput.Gate)
            {
                MedalRender.DrawGuide(g, _chkGuide.Checked);
                if (_plan.At(slot) is { } l) MedalRender.DrawLabel(g, l, slot, _view.Layout, _view.FontName);
            }
        }
        var old = _zoom.Image;
        _zoom.Image = bmp;
        old?.Dispose();
        var label = _plan.At(slot);
        _lblZoom.Text = $"Yuva {slot % MedalSheet.PerSheet + 1}" + (MedalSheet.SheetOf(slot) > 0 ? $" (kağıt {MedalSheet.SheetOf(slot) + 1})" : "") + ": "
                        + (_plan.IsUsed(slot) ? "kullanılmış" : label is null ? "boş" : label.BottomText);
    }

    // ================= Yönerge =================
    private async Task ReadDirectiveAsync()
    {
        var cache = Path.Combine(_ctx.BaseDir, "reports", "tsf");
        using var dlg = new OpenFileDialog
        {
            Title = "Turnuva yönergesini seç (PDF ya da Word)",
            Filter = "Yönerge (*.pdf;*.docx)|*.pdf;*.docx",
            InitialDirectory = Directory.Exists(cache) ? cache : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        _lblDirective.Text = "Yönerge okunuyor…";
        DirectiveAwards? found;
        try
        {
            var path = dlg.FileName;
            found = await Task.Run(() =>
            {
                var bytes = File.ReadAllBytes(path);
                var text = path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) ? YonergeExtractor.DocxText(bytes) : YonergeExtractor.PdfText(bytes);
                return MedalAwards.FromDirective(text);
            });
        }
        catch (Exception ex)
        {
            _lblDirective.Text = "Yönerge okunamadı: " + ex.Message;
            return;
        }
        if (IsDisposed) return;
        if (found is null)
        {
            _lblDirective.Text = "Yönergede ödül/madalya sayısı bulunamadı; tablodan elle girin.";
            return;
        }
        ApplyRule(found.Rule);
        var r = found.Rule;
        _lblDirective.Text = $"Yönerge: ilk {r.Top}" + (r.Girls > 0 ? $", kızlardan ilk {r.Girls}" : "") + (r.Extras.Count > 0 ? ", " + string.Join(", ", r.Extras) : "")
                             + " (bütün kategorilere uygulandı)";
        new ToolTip { AutoPopDelay = 30000 }.SetToolTip(_lblDirective, "Yönergedeki cümle: " + found.Evidence);
    }

    /// <summary>Kuralı bütün kategorilere uygular ve yeni kategoriler için varsayılan yapar.</summary>
    internal void ApplyRule(AwardRule r)
    {
        Cfg.Defaults = new MedalCategoryConfig { Top = r.Top, Girls = r.Girls, Extras = string.Join("; ", r.Extras) };
        _grid.EndEdit();
        _loading = true;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells["Ilk"].Value = r.Top.ToString();
            if (!row.Cells["Kiz"].ReadOnly) row.Cells["Kiz"].Value = r.Girls.ToString();
            row.Cells["Ek"].Value = Cfg.Defaults.Extras;
        }
        _loading = false;
        foreach (DataGridViewRow row in _grid.Rows) SaveRow(row);
        Rebuild();
    }

    // ================= Çıktı =================
    private MedalPrinter? Printer()
    {
        _grid.EndEdit();
        if (_plan.Labels.Count == 0) { _lblStatus.Text = "Basılacak etiket yok."; return null; }
        return new MedalPrinter(_plan, _view.Layout, _view.FontName, Cfg.OffsetX, Cfg.OffsetY);
    }

    private void ShowError(Exception ex) => _lblStatus.Text = "İşlem tamamlanamadı: " + BusyStrip.Friendly(ex);

    private async void Print()
    {
        int tooLong = _plan.Labels.Count(l => !MedalRender.Fits(l, _view.Layout, _view.FontName));
        await PrintAsync(Printer(), $"{_plan.Labels.Count} etiket, {_plan.SheetCount} kağıt • yalnız yazılar basılır (kılavuz basılmaz)"
                                    + (tooLong > 0 ? $" • DİKKAT: {tooLong} etiketin yazısı halkaya sığmıyor, kısaltın" : ""));
    }

    private async void PrintAlignment()
        => await PrintAsync(MedalPrinter.Alignment(Cfg.OffsetX, Cfg.OffsetY), "Hizalama sayfası: düz A4'e basın, etiket kağıdının üstüne koyup ışığa tutun");

    private async Task PrintAsync(MedalPrinter? p, string hint)
    {
        if (p is null || FindForm() is not { } owner) return;
        try
        {
            if (!PrintRouter.IsSilent && !PagedOutput.Preview(p, owner, hint)) return;
            if (IsDisposed || PagedOutput.PreparePrint(p, owner) is not { } doc) return;
            var ok = await _busy.RunAsync($"Yazıcıya gönderiliyor ({p.PageCount} kağıt)", "kağıt", (progress, ct) => PagedOutput.PrintAsync(p, doc, progress, ct), ShowError);
            if (ok && !IsDisposed) _lblStatus.Text = $"{p.PageCount} kağıt yazıcıya gönderildi.";
        }
        catch (Exception ex) when (!IsDisposed) { ShowError(ex); }
    }

    private async void SavePdf()
    {
        var p = Printer();
        if (p is null) return;
        try { Directory.CreateDirectory(_ctx.OutputDir); } catch (Exception ex) { ShowError(ex); return; }
        string path;
        using (var dlg = new SaveFileDialog
        {
            Title = "Madalya etiketlerini PDF olarak kaydet", Filter = "PDF belgesi (*.pdf)|*.pdf", InitialDirectory = _ctx.OutputDir,
            FileName = "madalya_etiketleri.pdf", OverwritePrompt = true,
        })
        {
            if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
            path = dlg.FileName;
        }
        var ok = await _busy.RunAsync($"PDF ({p.PageCount} kağıt)", "sayfa",
                                      async (progress, ct) => { await PagedOutput.SavePdfAsync(p, path, progress, ct); return true; }, ShowError);
        if (!ok || IsDisposed) return;
        _lblStatus.Text = "PDF kaydedildi: " + Path.GetFileName(path);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _zoom.Image?.Dispose(); _zoom.Image = null; }
        base.Dispose(disposing);
    }
}
