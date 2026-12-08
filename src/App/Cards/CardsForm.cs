using NotasyonOtomasyonu.App.Overlay;
using System.Globalization;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;

namespace NotasyonOtomasyonu.App.Cards;

/// <summary>Kartlar penceresinin ana pencereden aldığı bağlam.</summary>
public sealed record CardsContext(
    string EventName,
    IReadOnlyList<CategoryRef> Categories,
    Func<CategoryRef, Task<(int Boards, string Source)>> BoardCount,
    AppConfig Config,
    Action SaveConfig,
    string BaseDir,
    string OutputDir);

/// <summary>
/// Kategori masa kartları: her kategorinin tek bir (kalıcı) tema rengi vardır; kart stili ya beyaz
/// zeminde tema renginde yazı ya da tema renginde zeminde beyaz yazıdır. Üstte turnuva afişi (oranı
/// korunur, kırpma aracıyla yuvaya göre kırpılabilir), altta büyük kategori adı. Adet varsayılan
/// olarak kategorideki masa sayısıdır.
/// </summary>
public sealed class CardsForm : AppForm
{
    private static readonly Color Green = Color.FromArgb(118, 150, 86);
    private static readonly Color GreenDark = Color.FromArgb(95, 122, 70);
    private static readonly Color Border = Color.FromArgb(208, 208, 198);
    private static readonly CultureInfo Tr = new("tr-TR");

    private readonly CardsContext _ctx;
    private CardConfig Cfg => _ctx.Config.Cards;
    private readonly HashSet<int> _countEdited = new();   // kullanıcının adedini elle değiştirdiği satırlar
    private int _countsPending;                           // masa sayısı henüz gelmemiş kategori sayısı
    private bool _initializing = true;

    private readonly PictureBox _picLogo = new() { Width = 270, Height = 120, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White };
    private readonly Button _btnLogo = Icons.Set(new Button { Text = "Afiş seç…", AutoSize = true, Height = 32 }, Ico.Image);
    private readonly Button _btnCrop = Icons.Set(new Button { Text = "Kırp…", AutoSize = true, Height = 32 }, Ico.Crop);
    private readonly Button _btnLogoClear = new() { Text = "Kaldır", AutoSize = true, Height = 32 };
    private readonly PictureBox _picPreview = new() { SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill };
    private readonly DataGridView _grid = new() { AccessibleName = "Kategoriler" };
    private readonly Label _lblStatus = new() { AutoSize = true, ForeColor = Color.DimGray };
    private readonly Button _btnPdf = Icons.Set(new Button { Text = "PDF Kaydet", Width = 150, Height = 40 }, Ico.Pdf);
    private readonly Button _btnPrint = Icons.Set(new Button { Text = "Önizle ve Yazdır", Width = 200, Height = 40, BackColor = Green, ForeColor = Color.White }, Ico.Print);
    private readonly Button _btnAll = new() { Text = "Tümünü seç", AutoSize = true, Height = 32 };
    /// <summary>Uzun işlerin (yazdırma, PDF) ilerlemesi; iş arka planda yürür.</summary>
    private readonly BusyStrip _busy = new();
    private readonly Button _btnNone = new() { Text = "Tümünü kaldır", AutoSize = true, Height = 32 };

    /// <summary>Kategori dışındaki satırlar: salon levhası (Index = Signs sırası), yasak levhası ya da boş kart (Index = -1).</summary>
    private sealed record SignRow(CardKind Kind, int Index);
    private const string HeaderTag = "başlık";
    private const string BanText = "YASAK LEVHASI";
    private static readonly (CardArrow Arrow, string Label, string Key)[] Arrows =
    {
        (CardArrow.None, "Yok", "None"), (CardArrow.Left, "← Sol", "Left"), (CardArrow.Right, "→ Sağ", "Right"),
        (CardArrow.Up, "↑ Yukarı", "Up"), (CardArrow.Down, "↓ Aşağı", "Down"),
    };
    private static string ArrowLabel(string? key) => Arrows.FirstOrDefault(a => a.Key == key).Label ?? "Yok";
    private static CardArrow ArrowOf(object? label) => Arrows.FirstOrDefault(a => a.Label == label as string).Arrow;
    private static string ArrowKey(object? label) => Arrows.FirstOrDefault(a => a.Label == label as string).Key ?? "None";
    private readonly ComboBox _cboFont = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly RadioButton _rbLandscape = new() { Text = "Yatay", AutoSize = true };
    private readonly RadioButton _rbPortrait = new() { Text = "Dikey", AutoSize = true };
    private readonly CheckBox _chkFullWidth = new() { Text = "Afişi tam genişliğe yay (kenardan kenara)", AutoSize = true };
    private readonly RadioButton _rbTextColored = new() { Text = "Yazı renkli / beyaz zemin", AutoSize = true };
    private readonly RadioButton _rbFilled = new() { Text = "Zemin renkli / beyaz yazı", AutoSize = true };
    private readonly Label _lblLogos = new() { AutoSize = false, Width = 280, Height = 36, ForeColor = Color.DimGray };
    private readonly Button _btnDesign = Icons.Set(new Button { Text = "Kart tasarımı (logo yerleşimi)…", AutoSize = true, Height = 32 }, Ico.Template);
    private Image? _gsbImg, _tsfImg;   // önizlemede kullanılan resmi logolar

    public CardsForm(CardsContext ctx)
    {
        _ctx = ctx;
        Text = "Masa Kartları ve Madalya Etiketleri — " + EventGrouping.BaseName(ctx.EventName);
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1160, 860);
        this.FitToScreen(); // küçük ekranda / yüksek ölçekte taşmasın
        MinimumSize = new Size(860, 680);
        BackColor = Color.FromArgb(250, 250, 247);

        BuildLayout();

        // Kalıcı seçimler önizleme çizilmeden ÖNCE yüklenir: aksi hâlde ilk çizim yön/stil seçilmemişken
        // (ikisi de kapalı → dikey) yapılıyordu ve yön ancak seçim değiştirilince düzeliyordu.
        FillFonts(Cfg.FontName);
        _chkFullWidth.Checked = Cfg.LogoFullWidth;
        (Cfg.Landscape ? _rbLandscape : _rbPortrait).Checked = true;
        (Cfg.FilledBand ? _rbFilled : _rbTextColored).Checked = true;
        LoadOfficialLogos();

        LoadLogo();
        FillGrid();
        UpdatePrintButton();
        _initializing = false;
        UpdatePreview();

        _cboFont.SelectedIndexChanged += (_, _) => { Cfg.FontName = (string)_cboFont.SelectedItem!; _ctx.SaveConfig(); UpdatePreview(); };
        _rbLandscape.CheckedChanged += (_, _) => { Cfg.Landscape = _rbLandscape.Checked; _ctx.SaveConfig(); UpdatePreview(); };
        _rbFilled.CheckedChanged += (_, _) => { Cfg.FilledBand = _rbFilled.Checked; _ctx.SaveConfig(); UpdatePreview(); };
        _chkFullWidth.CheckedChanged += (_, _) => { Cfg.LogoFullWidth = _chkFullWidth.Checked; _ctx.SaveConfig(); UpdatePreview(); };
        _btnDesign.Click += (_, _) => OpenDesigner();
        _picPreview.DoubleClick += (_, _) => OpenDesigner();
        _picPreview.Cursor = Cursors.Hand;
        new ToolTip().SetToolTip(_picPreview, "Logoları yerleştirmek için çift tıklayın (kart tasarımı).");
        FormClosing += (_, _) => { _busy.Cancel(); _medals.CancelWork(); };
        _busy.BusyChanged += busy => { _btnPrint.Enabled = _btnPdf.Enabled = !busy; _lblStatus.Visible = !busy; };
        FormClosed += (_, _) => { _gsbImg?.Dispose(); _tsfImg?.Dispose(); };
        _btnLogo.Click += (_, _) => ChooseLogo();
        _btnCrop.Click += (_, _) => CropLogo();
        _btnLogoClear.Click += (_, _) => { Cfg.LogoPath = null; Cfg.LogoSourcePath = null; _ctx.SaveConfig(); LoadLogo(); UpdatePreview(); };
        _btnAll.Click += (_, _) => SetAll(true);
        _btnNone.Click += (_, _) => SetAll(false);
        _btnPrint.Click += (_, _) => Print();
        _btnPdf.Click += (_, _) => SavePdf();
        Shown += async (_, _) =>
        {
            try { await LoadCountsAsync(); }
            catch (Exception ex) { _countsPending = 0; _lblStatus.Text = "Masa sayıları alınamadı: " + ex.Message; }
        };
    }

    // ================= Yerleşim =================
    private void BuildLayout()
    {
        // Sol sütun: üstte afiş ve kart ayarları, altta kalan yüksekliği dolduran kart önizlemesi.
        var leftHost = new Panel { Dock = DockStyle.Left, Width = 310 };
        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(14, 12, 8, 0)
        };
        left.Controls.Add(Header("Turnuva afişi / logosu", 0));
        left.Controls.Add(_picLogo);
        var logoButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        logoButtons.Controls.AddRange(new Control[] { _btnLogo, _btnCrop, _btnLogoClear });
        left.Controls.Add(logoButtons);
        left.Controls.Add(_chkFullWidth);
        left.Controls.Add(new Label
        {
            AutoSize = false, Width = 280, Height = 38, ForeColor = Color.Gray,
            Text = "Oranı korunur, \"Kırp\" ile kırpılır. Afiş yoksa turnuva adı yazılır."
        });
        left.Controls.Add(Header("Resmi logolar (GSB + TSF il)", 4));
        left.Controls.Add(_lblLogos);
        left.Controls.Add(_btnDesign);
        var fontRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        fontRow.Controls.Add(new Label { Text = "Yazı tipi:", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
        fontRow.Controls.Add(_cboFont);
        left.Controls.Add(fontRow);
        var orientRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
        orientRow.Controls.Add(new Label { Text = "Kağıt yönü:", AutoSize = true, Margin = new Padding(0, 5, 6, 0) });
        orientRow.Controls.AddRange(new Control[] { _rbLandscape, _rbPortrait });
        left.Controls.Add(orientRow);
        left.Controls.Add(Header("Kart stili (tema rengiyle)", 6));
        // Stil seçenekleri ayrı bir kapta: yön düğmeleriyle aynı grupta olmasınlar.
        var styleBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        styleBox.Controls.AddRange(new Control[] { _rbTextColored, _rbFilled });
        left.Controls.Add(styleBox);
        left.Controls.Add(Header("Önizleme (seçili satır)", 8));
        var previewHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 8, 10) };
        _picPreview.BackColor = BackColor;
        previewHost.Controls.Add(_picPreview);
        leftHost.Controls.Add(previewHost); // Fill önce
        leftHost.Controls.Add(left);        // Top sonra

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.RowTemplate.Height = 34;
        _grid.GridColor = Color.FromArgb(230, 230, 222);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Bas", HeaderText = "Bas", Width = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Kategori", HeaderText = "Kartta yazacak ad", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewButtonColumn { Name = "Renk", HeaderText = "Tema rengi", Width = 120, FlatStyle = FlatStyle.Flat });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Ok", HeaderText = "Ok / kaynak", Width = 150 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Adet", HeaderText = "Adet", Width = 70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Masa", HeaderText = "Masa sayısı", Width = 100, ReadOnly = true });
        _grid.Columns["Adet"]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.Columns["Masa"]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.Columns["Masa"]!.DefaultCellStyle.ForeColor = Color.Gray;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellContentClick += (_, e) => { if (e.RowIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "Renk") PickColor(e.RowIndex); };
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var col = _grid.Columns[e.ColumnIndex].Name;
            if (col == "Adet") _countEdited.Add(e.RowIndex);
            if (col == "Ok" && _grid.Rows[e.RowIndex].Tag is SignRow { Kind: CardKind.Board }) ApplyBoardSource();
            if (_grid.Rows[e.RowIndex].Tag is SignRow) SaveSignRow(_grid.Rows[e.RowIndex]);
            UpdateSummary();
            if (col is "Kategori" or "Ok") UpdatePreview(); // adet/masa sayısı kartın görünüşünü değiştirmez
        };
        _grid.CellValidating += (_, e) =>
        {
            if (_grid.Columns[e.ColumnIndex].Name != "Adet") return;
            if (!int.TryParse(e.FormattedValue?.ToString(), out var n) || n < 0 || n > 500)
            {
                e.Cancel = true;
                _lblStatus.Text = "Adet 0–500 arası bir sayı olmalı.";
            }
        };
        _grid.SelectionChanged += (_, _) => UpdatePreview();
        _grid.CellPainting += PaintCustomPlaceholder;

        var gridPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 12, 14, 8) };
        var hint = new Label
        {
            Dock = DockStyle.Top, Height = 62, ForeColor = Color.DimGray,
            Text = "Kategori kartlarının adedi kayıtlı sporcu sayısına göre (masa = sporcu ÷ 2) önerilir; renge tıklayıp kategori rengini değiştirebilirsiniz. " +
                   "Numaralı masa kartları MASA 1'den son masaya kadar tek seferde basılır. Altta salon levhaları (ek levhalar işaretlenince basılır), yasak levhası ve boş kart var."
        };
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 6) };
        tools.Controls.AddRange(new Control[] { _btnAll, _btnNone });
        gridPanel.Controls.Add(_grid);
        gridPanel.Controls.Add(tools);
        gridPanel.Controls.Add(hint);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(12), BackColor = Color.FromArgb(242, 242, 236) };
        var bl = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        bl.Controls.AddRange(new Control[] { _lblStatus, _busy });
        _lblStatus.Margin = new Padding(10, 11, 0, 0);
        var br = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        br.Controls.AddRange(new Control[] { _btnPdf, _btnPrint });
        bottom.Controls.Add(bl);
        bottom.Controls.Add(br);

        foreach (var b in new[] { _btnDesign, _btnLogo, _btnCrop, _btnLogoClear, _btnPdf, _btnPrint, _btnAll, _btnNone }) Style(b);
        _btnPrint.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);

        // İki sekme: masa kartları/levhalar ve madalya etiketleri (aynı çıktı penceresinde, ayrı sayfa açılmaz).
        var cardsPage = new TabPage("Masa kartları ve levhalar") { BackColor = BackColor, UseVisualStyleBackColor = false };
        cardsPage.Controls.Add(gridPanel);
        cardsPage.Controls.Add(leftHost);
        cardsPage.Controls.Add(bottom);
        _medals = new MedalPanel(_ctx);
        var medalPage = new TabPage("Madalya etiketleri (GSB logolu yuvarlak)") { BackColor = BackColor, UseVisualStyleBackColor = false };
        medalPage.Controls.Add(_medals);
        _tabs.TabPages.Add(cardsPage);
        _tabs.TabPages.Add(medalPage);
        _tabs.Dock = DockStyle.Fill;
        _tabs.Padding = new Point(14, 5);
        Controls.Add(_tabs);
    }

    private readonly TabControl _tabs = new() { AccessibleName = "Çıktı türü" };
    private MedalPanel _medals = null!;

    /// <summary>Madalya etiketleri sekmesini açar (ana pencereden doğrudan açmak için).</summary>
    public void ShowMedals() => _tabs.SelectedIndex = 1;

    private Label Header(string text, int top) => new()
    {
        Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), ForeColor = GreenDark, Margin = new Padding(0, top, 0, 4)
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

    private void UpdatePrintButton()
    {
        bool silent = Overlay.PrintRouter.IsSilent;
        _btnPrint.Text = silent ? "Yazdır" : "Önizle ve Yazdır";
        new ToolTip().SetToolTip(_btnPrint, silent
            ? $"Doğrudan yazdır açık: önizlemesiz “{Overlay.PrintRouter.TargetName}” yazıcısına gönderilir (Ayarlar → Yazıcı)."
            : "Önizleme açılır; oradan yazıcıya gönderilir.");
    }

    // ================= Veri =================
    private void FillGrid()
    {
        var eventCats = _ctx.Categories.Select(c => (c.Tnr, EventGrouping.ShortCategory(c.Name))).ToList();
        bool assigned = false;
        foreach (var c in _ctx.Categories)
        {
            var shortName = EventGrouping.ShortCategory(c.Name);
            assigned |= !Cfg.CategoryColors.ContainsKey(c.Tnr.ToString()) || !Cfg.NameColors.ContainsKey(CardConfig.CategoryKey(shortName));
            var color = CardLayout.ParseColor(Cfg.ColorFor(c.Tnr, shortName, eventCats), Color.Gray);
            var label = EventGrouping.ShortCategory(c.Name).ToUpper(Tr);
            int i = _grid.Rows.Add(true, label, "", "…", "…");
            var row = _grid.Rows[i];
            row.Tag = c;
            SetColorCell(row, color);
        }
        if (assigned) _ctx.SaveConfig(); // yeni atanan renkler kalıcı olsun
        FillSignRows();
        if (_grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
        UpdateSummary();
    }

    /// <summary>Kategorilerin altında: salon levhaları, yasak levhası ve en altta boş kart (seçim, adet ve ok hatırlanır).</summary>
    private void FillSignRows()
    {
        if (Cfg.UpgradeSigns()) _ctx.SaveConfig();
        foreach (DataGridViewRow r in _grid.Rows) if (r.Tag is CategoryRef) { r.Cells["Ok"].Value = ""; r.Cells["Ok"].ReadOnly = true; }
        AddBoardRow();
        int h = _grid.Rows.Add();
        var head = _grid.Rows[h];
        head.Tag = HeaderTag;
        head.Cells["Bas"] = new DataGridViewTextBoxCell { ValueType = typeof(string), Value = "" };   // onay kutusu yok
        head.Cells["Renk"] = new DataGridViewTextBoxCell { ValueType = typeof(string), Value = "" };
        head.Cells["Kategori"].Value = "Salon levhaları";
        head.ReadOnly = true;
        head.DefaultCellStyle.BackColor = head.DefaultCellStyle.SelectionBackColor = Color.FromArgb(243, 244, 238);
        head.DefaultCellStyle.ForeColor = head.DefaultCellStyle.SelectionForeColor = GreenDark;
        head.DefaultCellStyle.Font = new Font(_grid.Font, FontStyle.Bold);

        for (int i = 0; i < Cfg.Signs.Count; i++)
        {
            var c = Cfg.Signs[i];
            AddSignRow(new SignRow(CardKind.Sign, i), c.Print, c.Text, c.Arrow, c.Copies);
        }
        AddSignRow(new SignRow(CardKind.Ban, -1), Cfg.BanPrint, BanText, null, Cfg.BanCopies);
        _grid.Rows[_grid.Rows.Count - 1].Cells["Kategori"].ToolTipText = "Afişin altında yasak simgeleri: sigara, cep telefonu, elektronik cihaz, yiyecek-içecek.";
        AddSignRow(new SignRow(CardKind.Sign, -1), Cfg.Custom.Print, Cfg.Custom.Text, Cfg.Custom.Arrow, Cfg.Custom.Copies);
    }

    private void AddSignRow(SignRow tag, bool print, string text, string? arrow, int copies)
    {
        int i = _grid.Rows.Add(print, text, "", "", Math.Max(0, copies).ToString(), "—");
        var row = _grid.Rows[i];
        row.Tag = tag;
        row.Cells["Renk"] = new DataGridViewTextBoxCell { Value = "Siyah yazı" };
        row.Cells["Renk"].ReadOnly = true;
        row.Cells["Renk"].Style.ForeColor = Color.DimGray;
        if (tag.Kind == CardKind.Ban)
        {
            row.Cells["Kategori"].ReadOnly = true;
            row.Cells["Ok"].Value = "—";
            row.Cells["Ok"].ReadOnly = true;
        }
        else
        {
            var cell = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton };
            cell.Items.AddRange(Arrows.Select(a => (object)a.Label).ToArray());
            cell.Value = ArrowLabel(arrow);
            row.Cells["Ok"] = cell;
            row.Cells["Ok"].ReadOnly = false;
        }
        _countEdited.Add(i);   // adetleri masa sayısıyla değişmesin
    }

    /// <summary>Levha satırındaki değişiklik ayarlara yazılır (sonraki açılışta aynı gelir).</summary>
    private void SaveSignRow(DataGridViewRow row)
    {
        if (_initializing || row.Tag is not SignRow t) return;
        bool print = row.Cells["Bas"].Value is true;
        int.TryParse(row.Cells["Adet"].Value?.ToString(), out var copies);
        var text = (row.Cells["Kategori"].Value?.ToString() ?? "").Trim();
        if (t.Kind == CardKind.Board) { Cfg.BoardPrint = print; }
        else if (t.Kind == CardKind.Ban) { Cfg.BanPrint = print; Cfg.BanCopies = copies; }
        else
        {
            var c = t.Index >= 0 && t.Index < Cfg.Signs.Count ? Cfg.Signs[t.Index] : Cfg.Custom;
            c.Print = print; c.Copies = copies; c.Text = CardLayout.UpperTr(text); c.Arrow = ArrowKey(row.Cells["Ok"].Value);
        }
        _ctx.SaveConfig();
    }

    // ================= Numaralı masa kartları =================
    private const string AllCategories = "Tüm kategoriler";
    private const int MaxBoards = 500;
    private readonly Dictionary<int, int> _boards = new();   // kategori tnr → masa sayısı (yüklendikçe)

    /// <summary>Kartta yazan masa numarası: "MASA 7".</summary>
    public static string BoardText(int n) => "MASA " + n;

    private DataGridViewRow? BoardRow => _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is SignRow { Kind: CardKind.Board });

    /// <summary>
    /// "MASA 1 … MASA N" satırı (kategorilerin hemen altında): adet masa sayısından hesaplanır. Kaynak bütün
    /// kategorilerin toplamı (tek salon, sürekli numara) ya da tek bir kategori olabilir; adet elle de değiştirilebilir.
    /// </summary>
    private void AddBoardRow()
    {
        int i = _grid.Rows.Add(Cfg.BoardPrint, "NUMARALI MASA KARTLARI (MASA 1 – …)", "", "", "0", "…");
        var row = _grid.Rows[i];
        row.Tag = new SignRow(CardKind.Board, -1);
        row.Cells["Kategori"].ReadOnly = true;
        row.Cells["Kategori"].ToolTipText = "Üstte turnuva afişi, altta MASA 1, MASA 2 … son masaya kadar; az katılımlı turnuvalarda masa numarası için.";
        row.Cells["Renk"] = new DataGridViewTextBoxCell { Value = "Siyah yazı" };
        row.Cells["Renk"].ReadOnly = true;
        row.Cells["Renk"].Style.ForeColor = Color.DimGray;
        var src = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton };
        src.Items.Add(AllCategories);
        src.Value = AllCategories;
        row.Cells["Ok"] = src;
        row.Cells["Ok"].ReadOnly = false;
        row.Cells["Ok"].ToolTipText = "Masa sayısı nereden: bütün kategorilerin toplamı ya da tek kategori.";
        row.Cells["Adet"].ToolTipText = "Basılacak masa kartı sayısı (MASA 1'den bu sayıya kadar).";
    }

    private static string SourceLabel(string name, int boards) => $"{EventGrouping.ShortCategory(name)} ({boards})";

    /// <summary>Masa sayıları gelince kaynak listesi kurulur ve adet hesaplanır.</summary>
    private void FillBoardSources()
    {
        if (BoardRow is not { } row || row.Cells["Ok"] is not DataGridViewComboBoxCell cell) return;
        var keep = cell.Value as string;
        cell.Items.Clear();
        cell.Items.Add(AllCategories);
        foreach (var c in _ctx.Categories)
            if (_boards.TryGetValue(c.Tnr, out var n)) cell.Items.Add(SourceLabel(c.Name, n));
        _fillingSources = true;
        try { cell.Value = keep is not null && cell.Items.Contains(keep) ? keep : AllCategories; }
        finally { _fillingSources = false; }
        ApplyBoardSource(force: false);
    }

    private bool _fillingSources;

    /// <summary>
    /// Seçili kaynağın masa sayısı. Adet de o olur: kaynak elle seçildiyse her zaman (<paramref name="force"/>),
    /// masa sayıları yüklenince yalnız kullanıcı adedi elle değiştirmediyse.
    /// </summary>
    private void ApplyBoardSource(bool force = true)
    {
        if (_fillingSources || BoardRow is not { } row) return;
        var source = row.Cells["Ok"].Value as string ?? AllCategories;
        int n = source == AllCategories
            ? _ctx.Categories.Sum(c => _boards.GetValueOrDefault(c.Tnr))
            : _ctx.Categories.Where(c => SourceLabel(c.Name, _boards.GetValueOrDefault(c.Tnr)) == source).Select(c => _boards.GetValueOrDefault(c.Tnr)).FirstOrDefault();
        row.Cells["Masa"].Value = n.ToString();
        row.Cells["Masa"].ToolTipText = source == AllCategories ? "Bütün kategorilerin masaları (tek salonda sürekli numara)" : source;
        if (force || !_countEdited.Contains(row.Index))
        {
            row.Cells["Adet"].Value = Math.Min(n, MaxBoards).ToString();
            _countEdited.Remove(row.Index);   // programın yazdığı adet "elle" sayılmasın
        }
        UpdateSummary();
    }

    /// <summary>Boş kartın yazısı girilmemişse satırda silik bir ipucu görünür.</summary>
    private void PaintCustomPlaceholder(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "Kategori") return;
        var row = _grid.Rows[e.RowIndex];
        if (row.Tag is not SignRow { Kind: CardKind.Sign, Index: -1 } || !string.IsNullOrWhiteSpace(e.Value?.ToString())) return;
        if (_grid.IsCurrentCellInEditMode && _grid.CurrentCell?.RowIndex == e.RowIndex && _grid.CurrentCell.ColumnIndex == e.ColumnIndex) return;
        e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
        TextRenderer.DrawText(e.Graphics!, "Boş kart: yazmak için tıklayın", _grid.Font, Rectangle.Inflate(e.CellBounds, -4, 0), Color.Gray,
                              TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        e.Handled = true;
    }

    private static void SetColorCell(DataGridViewRow row, Color color)
    {
        var cell = row.Cells["Renk"];
        cell.Value = CardLayout.ToHex(color);
        cell.Style.BackColor = cell.Style.SelectionBackColor = color;
        cell.Style.ForeColor = cell.Style.SelectionForeColor = CardLayout.TextColorFor(color);
    }

    private async Task LoadCountsAsync()
    {
        _countsPending = _grid.Rows.Cast<DataGridViewRow>().Count(r => r.Tag is CategoryRef);
        UpdateSummary();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (IsDisposed) return;
            if (row.Tag is not CategoryRef c) continue;
            int n;
            string source;
            try { (n, source) = await _ctx.BoardCount(c); }
            catch { n = 0; source = "Masa sayısı bulunamadı"; }
            if (IsDisposed) return;
            // Tek sporculu kategoride masa sayısı 0 olabilir. "?" sayı bulunamadığında gösterilir.
            bool local = source.StartsWith("Swiss-Manager", StringComparison.Ordinal);
            row.Cells["Masa"].Value = n > 0 || local || source.StartsWith("TSF") ? n.ToString() : "?";
            _boards[c.Tnr] = Math.Max(0, n);
            row.Cells["Masa"].ToolTipText = source;
            if (!_countEdited.Contains(row.Index))
            {
                row.Cells["Adet"].Value = (local ? n : Math.Max(1, n)).ToString();
                _countEdited.Remove(row.Index); // programın yazdığı değer "elle" sayılmasın
            }
            _countsPending--;
            UpdateSummary();
        }
        FillBoardSources();
    }

    private void UpdateSummary()
    {
        var cards = Selected().ToList();
        int cats = _grid.Rows.Cast<DataGridViewRow>().Count(r => r.Tag is CategoryRef);
        int catCards = cards.Where(c => c.Kind == CardKind.Category).Sum(c => c.Copies), boardCards = cards.Where(c => c.Kind == CardKind.Board).Sum(c => c.Copies);
        int signCards = cards.Where(c => c.Kind is CardKind.Sign or CardKind.Ban).Sum(c => c.Copies);
        _lblStatus.Text = _countsPending > 0
            ? $"Masa sayıları hesaplanıyor… ({cats - _countsPending}/{cats})"
            : cards.Count == 0 ? "Basılacak kart seçilmedi."
            : $"Toplam {catCards + boardCards + signCards} kart (A4): {catCards} kategori kartı" + (boardCards > 0 ? $" + {boardCards} masa numarası" : "")
              + (signCards > 0 ? $" + {signCards} levha" : "");
        _btnPrint.Enabled = _btnPdf.Enabled = cards.Sum(c => c.Copies) > 0;
    }

    private IEnumerable<CardSpec> Selected()
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Cells["Bas"].Value is not true) continue;
            if (SpecOf(row) is not { Copies: > 0 } spec) continue;
            if (spec.Kind == CardKind.Board)
                for (int n = 1; n <= spec.Copies; n++) yield return spec with { Category = BoardText(n), Copies = 1 };
            else yield return spec;
        }
    }

    /// <summary>Satırın kartı (adet satırdaki); başlık satırı ya da yazısız kart için null.</summary>
    private static CardSpec? SpecOf(DataGridViewRow row)
    {
        var text = row.Cells["Kategori"].Value?.ToString()?.Trim() ?? "";
        int.TryParse(row.Cells["Adet"].Value?.ToString(), out var copies);
        return row.Tag switch
        {
            CategoryRef when text.Length > 0 => new CardSpec(text, CardLayout.ParseColor(row.Cells["Renk"].Value?.ToString(), Color.Gray), copies),
            SignRow { Kind: CardKind.Ban } => new CardSpec(BanText, CardSigns.Ink, copies, CardKind.Ban),
            SignRow { Kind: CardKind.Board } => new CardSpec(BoardText(1), CardSigns.Ink, Math.Min(copies, MaxBoards), CardKind.Board),
            SignRow when text.Length > 0 => new CardSpec(CardLayout.UpperTr(text), CardSigns.Ink, copies, CardKind.Sign, ArrowOf(row.Cells["Ok"].Value)),
            _ => null
        };
    }

    private void SetAll(bool on)
    {
        _initializing = true;   // her satır için ayrı kaydetme olmasın
        foreach (DataGridViewRow r in _grid.Rows) if (r.Cells["Bas"] is DataGridViewCheckBoxCell) r.Cells["Bas"].Value = on;
        _initializing = false;
        foreach (DataGridViewRow r in _grid.Rows) if (r.Tag is SignRow) SaveSignRow(r);
        UpdateSummary();
    }

    private void PickColor(int rowIndex)
    {
        var row = _grid.Rows[rowIndex];
        if (row.Tag is not CategoryRef c) return;
        using var dlg = new ColorDialog
        {
            FullOpen = true, AnyColor = true,
            Color = CardLayout.ParseColor(row.Cells["Renk"].Value?.ToString(), Color.Gray),
            CustomColors = CardConfig.Palette.Select(h => { var k = ColorTranslator.FromHtml(h); return k.R | (k.G << 8) | (k.B << 16); }).ToArray()
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SetColorCell(row, dlg.Color);
        Cfg.SetColor(c.Tnr, EventGrouping.ShortCategory(c.Name), CardLayout.ToHex(dlg.Color));   // sonraki turnuvalarda da bu renk
        _ctx.SaveConfig();
        UpdatePreview();
    }

    // ================= Afiş / logo =================
    private string CardsDir()
    {
        var dir = Path.Combine(_ctx.BaseDir, "cards");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void ChooseLogo()
    {
        using var dlg = new OpenFileDialog { Title = "Turnuva afişi / logosu seç", Filter = "Resim (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using (Image.FromFile(dlg.FileName)) { } // geçerli resim mi
            // Asıl görselin kopyası exe yanında tutulur: dosya taşınsa da yeniden kırpılabilsin.
            var src = Path.Combine(CardsDir(), "afis_asil_" + DateTime.Now.ToString("yyyyMMddHHmmss") + Path.GetExtension(dlg.FileName).ToLowerInvariant());
            File.Copy(dlg.FileName, src, overwrite: true);
            Cfg.LogoSourcePath = src;
            if (!CropLogo()) { Cfg.LogoPath = src; _ctx.SaveConfig(); LoadLogo(); UpdatePreview(); }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Resim açılamadı: " + ex.Message, "Afiş", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Asıl afişi kırpma aracında açar; kırpılan görsel kartta kullanılır. false = vazgeçildi.</summary>
    private bool CropLogo()
    {
        var srcPath = Cfg.LogoSourcePath is { } s && File.Exists(s) ? s : Cfg.LogoPath;
        if (string.IsNullOrWhiteSpace(srcPath) || !File.Exists(srcPath))
        {
            _lblStatus.Text = "Önce bir afiş seçin.";
            return false;
        }
        using var src = LoadBitmap(srcPath);
        if (src is null) return false;
        var slot = new CardLayout(_rbLandscape.Checked);
        using var crop = new CropForm(src, _chkFullWidth.Checked ? slot.HeaderAspect : slot.LogoAspect);
        if (crop.ShowDialog(this) != DialogResult.OK || crop.Result is null) return false;
        using var result = crop.Result;
        var dest = Path.Combine(CardsDir(), "afis_" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".png");
        result.Save(dest, System.Drawing.Imaging.ImageFormat.Png);
        Cfg.LogoPath = dest;
        _ctx.SaveConfig();
        LoadLogo();
        UpdatePreview();
        return true;
    }

    // ================= Yazı tipleri =================
    private void FillFonts(string? select)
    {
        _cboFont.Items.Clear();
        foreach (var n in CardFonts.Names) _cboFont.Items.Add(n);
        _cboFont.SelectedItem = select is not null && _cboFont.Items.Contains(select) ? select : CardFonts.Default;
    }

    // ================= Resmi logolar =================
    /// <summary>Logodaki il: Ayarlar'daki il (genel TSF logosu seçiliyse ya da il yoksa null).</summary>
    private string? LogoProvince() => _ctx.Config.LogoProvince();

    /// <summary>Basılacak resmi logolar ve yerleşimleri (kart tasarımında kaydedilen).</summary>
    private CardBranding Branding() => CardBranding.From(Cfg, LogoProvince());

    /// <summary>Logo durumunun tek satırlık özeti (masa kartları penceresinde).</summary>
    private void UpdateLogoSummary()
    {
        var b = Branding();
        var parts = new List<string>();
        if (b.Gsb) parts.Add("GSB");
        if (b.Tsf) parts.Add("TSF " + (b.Province ?? "(genel)"));
        _lblLogos.Text = parts.Count == 0 ? "Logo basılmıyor."
            : string.Join(" + ", parts) + " • " + CardBranding.Label(b.EffectiveMode(_picLogo.Image is not null), b.Single) + (b.Mode == CardBranding.Auto ? " (otomatik)" : "");
    }

    private void OpenDesigner()
    {
        var row = _grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is CategoryRef ? _grid.SelectedRows[0]
                : _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is CategoryRef);
        var sample = new CardSpec(row?.Cells["Kategori"].Value?.ToString() ?? "KATEGORİ",
                                  CardLayout.ParseColor(row?.Cells["Renk"].Value?.ToString(), Color.Gray), 1);
        var ctx = new CardDesignContext(_picLogo.Image, EventGrouping.BaseName(_ctx.EventName), _cboFont.SelectedItem as string,
                                        _rbLandscape.Checked, _rbFilled.Checked, _chkFullWidth.Checked, sample,
                                        Selected().Where(c => c.Kind == CardKind.Category).Select(c => c.Category).ToList(), LogoProvince());
        using var f = new CardDesignForm(ctx, Cfg) { Icon = Icon };
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _ctx.SaveConfig();
        LoadOfficialLogos();
        UpdatePreview();
    }

    private void LoadOfficialLogos()
    {
        _gsbImg?.Dispose(); _tsfImg?.Dispose();
        (_gsbImg, _tsfImg) = (null, null);
        try { (_gsbImg, _tsfImg) = Branding().Load(300); }
        catch (Exception ex) { _lblStatus.Text = "Logo yüklenemedi: " + ex.Message; }
    }

    private static Bitmap? LoadBitmap(string path)
    {
        try { using var fs = File.OpenRead(path); using var img = Image.FromStream(fs); return new Bitmap(img); } // dosyayı kilitlemeden
        catch { return null; }
    }

    private void LoadLogo()
    {
        _picLogo.Image?.Dispose();
        _picLogo.Image = null;
        if (!string.IsNullOrWhiteSpace(Cfg.LogoPath) && File.Exists(Cfg.LogoPath)) _picLogo.Image = LoadBitmap(Cfg.LogoPath);
        _btnCrop.Enabled = _picLogo.Image is not null;
    }

    private void UpdatePreview()
    {
        if (_initializing) return;
        var row = _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0] : (_grid.Rows.Count > 0 ? _grid.Rows[0] : null);
        if (row is null || SpecOf(row) is not { } spec) return;   // başlık satırı ya da yazısız boş kart
        var poster = _picLogo.Image is { } img ? new SizeF(img.Width, img.Height) : (SizeF?)null;
        var font = _cboFont.SelectedItem as string;
        var eventName = EventGrouping.BaseName(_ctx.EventName);
        var branding = Branding();
        var layout = CardLayout.For(_rbLandscape.Checked, poster, _chkFullWidth.Checked, branding, eventName, font);
        const float scale = 0.6f; // 842×595 pt → ~505×357 px
        var bmp = new Bitmap((int)(layout.PageW * scale), (int)(layout.PageH * scale));
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.PageUnit = GraphicsUnit.Point;         // yazı puntoları baskıdakiyle aynı ölçülsün
            float k = scale * 72f / bmp.HorizontalResolution; // Point biriminde 1 pt = dpi/72 px → scale px olsun
            g.ScaleTransform(k, k);
            // Önizleme de baskıdaki ortak puntoyu kullanır (seçili aynı türdeki kartların sığdığı en büyük)
            var names = Selected().Where(c => c.Kind == spec.Kind).Select(c => c.Category).Append(spec.Category);
            var pt = spec.Kind == CardKind.Sign ? CardPrinter.CommonSignPt(layout, names, font) : CardPrinter.CommonBandPt(layout, names, font);
            lock (PagedOutput.Gate)   // arka planda yazdırma/PDF sürerken de güvenle çizilsin
            CardPrinter.Draw(g, layout, spec with { Copies = 1 }, _picLogo.Image,
                             eventName, font, _rbFilled.Checked, _chkFullWidth.Checked, pt, branding, _gsbImg, _tsfImg);
            using var pen = new Pen(Color.FromArgb(200, 200, 200), 1f / k);
            g.DrawRectangle(pen, 0, 0, layout.PageW, layout.PageH); // beyaz zeminde kart kenarı görünsün
        }
        var old = _picPreview.Image;
        _picPreview.Image = bmp;
        old?.Dispose();
        UpdateLogoSummary();
    }

    // ================= Çıktı =================
    private CardPrinter? Printer()
    {
        _grid.EndEdit();
        var cards = Selected().ToList();
        if (cards.Count == 0) { _lblStatus.Text = "Basılacak kart seçilmedi."; return null; }
        return new CardPrinter(cards, Cfg.LogoPath, EventGrouping.BaseName(_ctx.EventName),
                               _cboFont.SelectedItem as string, _rbLandscape.Checked, _rbFilled.Checked, _chkFullWidth.Checked, Branding());
    }

    /// <summary>Önizleme (yalnız görünen sayfa), yazıcı seçimi; sayfalar arka planda gönderilir, pencere donmaz.</summary>
    private async void Print()
    {
        var p = Printer();
        if (p is null) return;
        try
        {
            if (!PrintRouter.IsSilent && !PagedOutput.Preview(p.PreviewPages, this, p.Hint)) return;
            if (IsDisposed || PagedOutput.PreparePrint(p, this) is not { } doc) return;
            var ok = await _busy.RunAsync($"Yazıcıya gönderiliyor ({p.PageCount} kart)", "kart", (progress, ct) => PagedOutput.PrintAsync(p, doc, progress, ct), ShowError);
            if (ok && !IsDisposed) _lblStatus.Text = $"{p.PageCount} kart yazıcıya gönderildi.";
        }
        finally { p.Dispose(); }
    }

    private void ShowError(Exception ex) => _lblStatus.Text = "İşlem tamamlanamadı: " + BusyStrip.Friendly(ex);

    /// <summary>PDF arka planda hazırlanır (ilerleme alttaki şeritte); bu sırada pencere ve program kullanılabilir.</summary>
    private async void SavePdf()
    {
        var p = Printer();
        if (p is null) return;
        try
        {
            Directory.CreateDirectory(_ctx.OutputDir);
            string path;
            using (var dlg = new SaveFileDialog { Title = "Masa kartlarını PDF olarak kaydet", Filter = "PDF belgesi (*.pdf)|*.pdf", InitialDirectory = _ctx.OutputDir, FileName = "masa_kartlari.pdf" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }
            var ok = await _busy.RunAsync($"PDF ({p.PageCount} kart)", "sayfa",
                                          async (progress, ct) => { await PagedOutput.SavePdfAsync(p, path, progress, ct); return true; }, ShowError);
            if (!ok || IsDisposed) return;
            _lblStatus.Text = "PDF kaydedildi: " + Path.GetFileName(path);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }
        finally { p.Dispose(); }
    }
}
