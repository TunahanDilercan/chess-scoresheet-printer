using NotasyonOtomasyonu.Online;

namespace NotasyonOtomasyonu.App;

/// <summary>
/// Kullanım kolaylıkları: açılır/kapanır işlem kaydı, F5 sonrası yeni turu gelen kategorilerin
/// vurgulanması, liste kısayolları (Ctrl+E eşleştirme, Ctrl+R sonuç).
/// </summary>
public partial class MainForm
{
    private LinkLabel? _lnkLog;
    private LinkLabel? _lnkLogWindow, _lnkPrintDetails;
    private LogWindow? _logWindow;
    private int _logLines, _logErrors;
    private bool _busy;
    private static readonly Color Highlight = Color.FromArgb(232, 160, 32);

    private void InitUx()
    {
        _lnkLog = new LinkLabel
        {
            AutoSize = true,
            LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = ThGreenDark, ActiveLinkColor = ThGreenDark,
            Location = new Point(lblStatus.Left, lblStatus.Bottom + 2),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        _lnkLog.LinkClicked += (_, _) => ToggleLog();
        Controls.Add(_lnkLog);
        new ToolTip().SetToolTip(_lnkLog, "İşlem kaydını aç/kapat (çekilen turlar, basılanlar, uyarılar).");
        // Kaydı ayrı, boyutlandırılabilir pencerede aç (sol alt kutu küçük kaldığında)
        _lnkLogWindow = new LinkLabel
        {
            AutoSize = true, Text = "ayrı pencerede", LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = ThGreenDark, ActiveLinkColor = ThGreenDark, Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        _lnkLogWindow.LinkClicked += (_, _) => ShowLogWindow();
        Controls.Add(_lnkLogWindow);
        new ToolTip().SetToolTip(_lnkLogWindow, "İşlem kaydını ve baskı ayrıntılarını (yazıcı, kağıt, kenar, kaydırma) istediğiniz boyutta ayrı bir pencerede açar.");
        // Doğrudan baskı ayrıntıları sekmesi (kayma sorununda)
        _lnkPrintDetails = new LinkLabel
        {
            AutoSize = true, Text = "baskı ayrıntıları", LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = ThGreenDark, ActiveLinkColor = ThGreenDark, Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        _lnkPrintDetails.LinkClicked += (_, _) => { ShowLogWindow(); _logWindow?.ShowDetailsTab(); };
        Controls.Add(_lnkPrintDetails);
        new ToolTip().SetToolTip(_lnkPrintDetails, "Yazıcının kağıdı, basılamayan kenar, kaydırma ve son baskıda yazıların kağıttaki yeri: kaymayı çözmek ya da göndermek için.");
        Load += (_, _) => { ApplyLogState(); RelayoutLeft(); };

        // Yazdır düğmesinin altında ince yazıcı satırı: hangi yazıcıya basılacağı her an görünür, tıklayınca ayarlar.
        btnPrint.Height -= UiScale.Px(28);
        int queueW = UiScale.Px(128), stopW = UiScale.Px(82), rowH = UiScale.Px(24);
        _btnPrinter = new Button
        {
            Location = new Point(btnPrint.Left, btnPrint.Bottom + 4),
            Size = new Size(btnPrint.Width - queueW - stopW - 8, rowH),
            Anchor = btnPrint.Anchor,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(60, 60, 60),
            Font = new Font("Segoe UI", 8.75f),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        StyleButton(_btnPrinter);
        Icons.Set(_btnPrinter, Ico.Print);
        _btnPrinter.Click += (_, _) => OpenPrinterPreferences();
        _btnPrinter.AccessibleName = "Yazıcı tercihleri";
        var printerMenu = new ContextMenuStrip();
        Icons.SetItem(printerMenu.Items.Add("Başka yazıcı seç… (Windows yazıcı penceresi)", null, (_, _) => OpenSystemPrinterDialog()), Ico.Print);
        Icons.SetItem(printerMenu.Items.Add("Ayrıntılı yazıcı ayarları… (tepsi, doğrudan yazdır, çoklu yazıcı)", null, (_, _) => OpenPrinterSettings()), Ico.Settings);
        _btnPrinter.ContextMenuStrip = printerMenu;
        grpPairings.Controls.Add(_btnPrinter);
        new ToolTip().SetToolTip(_btnPrinter, "Yazıcının tercihlerini açar (Ayarlar → Yazıcı tercihleri ile aynı): sessiz mod, kalite, renkli / siyah-beyaz. " +
                                              "Seçimler kaydedilir ve her baskıda uygulanır. Başka yazıcı, tepsi, doğrudan yazdır ve çoklu yazıcı: sağ tık.");

        // Yanında yazdırma sırası: bekleyen/takılan işler tek tıkla görülsün (Ctrl+Q).
        _btnQueue = new Button
        {
            Text = "Yazdırma sırası",
            Location = new Point(_btnPrinter.Right + 4, _btnPrinter.Top),
            Size = new Size(queueW, rowH),
            Anchor = btnPrint.Anchor & ~AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(60, 60, 60),
            Font = new Font("Segoe UI", 8.75f)
        };
        StyleButton(_btnQueue);
        Icons.Set(_btnQueue, Ico.ListLines);
        _btnQueue.Click += (_, _) => OpenPrintQueue();
        grpPairings.Controls.Add(_btnQueue);

        // Yazdırmayı durdur: programın gönderdiği, henüz basılmamış işleri yazdırma sırasından siler.
        _btnStopPrint = new Button
        {
            Text = "Durdur",
            Location = new Point(_btnQueue.Right + 4, _btnPrinter.Top),
            Size = new Size(stopW, rowH),
            Anchor = btnPrint.Anchor & ~AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(160, 50, 50),
            Font = new Font("Segoe UI", 8.75f),
            AccessibleName = "Yazdırmayı durdur"
        };
        StyleButton(_btnStopPrint);
        Icons.Set(_btnStopPrint, Ico.Close);
        _btnStopPrint.Click += (_, _) => StopPrinting();
        grpPairings.Controls.Add(_btnStopPrint);
        new ToolTip().SetToolTip(_btnStopPrint, "Bu programın gönderdiği ve henüz basılmamış yazdırma işlerini iptal eder (başka programların işlerine dokunmaz).");
        new ToolTip().SetToolTip(_btnQueue, "Hedef yazıcının yazdırma sırasını açar: bekleyen, takılan ya da hatalı işleri görün, iptal edin (Ctrl+Q).");
        // Genişlikler yazıya ve yere göre hesaplanır (sabit genişlikler dar pencerede/yüksek ölçekte yazıcı düğmesini ezer).
        foreach (var b in new[] { _btnPrinter, _btnQueue, _btnStopPrint }) b.Anchor = (btnPrint.Anchor & (AnchorStyles.Top | AnchorStyles.Bottom)) | AnchorStyles.Left;
        btnPrint.SizeChanged += (_, _) => LayoutPrinterRow();
        btnPrint.LocationChanged += (_, _) => LayoutPrinterRow();
        LayoutPrinterRow();

        foreach (var item in _gridListMenu.Items.OfType<ToolStripMenuItem>())
            item.ShortcutKeyDisplayString = item.Text!.Contains("Hakem") ? "Ctrl+H" : item.Text.Contains("eşleştirme") ? "Ctrl+E" : "Ctrl+R";
        _listTip.SetToolTip(_btnGridList!, "Listede görünen kategori ve turun eşleştirme (Ctrl+E) ya da sonuç (Ctrl+R) listesini A4 bas.");
    }

    private Button? _btnPrinter, _btnQueue, _btnStopPrint;

    /// <summary>
    /// Yazdır düğmesinin altındaki satır: yazıcı (tercihler) en geniş düğmedir ve satırın en az yarısını alır. Yer
    /// daralırsa önce "Yazdırma sırası" "Sıra" olur, sonra iki küçük düğme yalnız simge kalır (ipuçları ve erişilebilir
    /// adlar yerinde).
    /// </summary>
    internal void LayoutPrinterRow()
    {
        if (_btnPrinter is null || _btnQueue is null || _btnStopPrint is null) return;
        int gap = UiScale.Px(4), total = btnPrint.Width, pad = UiScale.Px(34);
        int W(Button b, string text) => text.Length == 0 ? UiScale.Px(30) : TextRenderer.MeasureText(text, b.Font).Width + pad;
        foreach (var (queue, stop) in new[] { ("Yazdırma sırası", "Durdur"), ("Sıra", "Durdur"), ("Sıra", ""), ("", "") })
        {
            int qw = W(_btnQueue, queue), sw = W(_btnStopPrint, stop), pw = total - qw - sw - 2 * gap;
            if (pw >= total / 2 || queue.Length == 0)
            {
                _btnQueue.Text = queue; _btnStopPrint.Text = stop;
                _btnQueue.AccessibleName = "Yazdırma sırası"; _btnStopPrint.AccessibleName = "Yazdırmayı durdur";
                int top = btnPrint.Bottom + gap, x = btnPrint.Left;
                _btnPrinter.SetBounds(x, top, Math.Max(pw, UiScale.Px(60)), _btnPrinter.Height);
                _btnQueue.SetBounds(_btnPrinter.Right + gap, top, qw, _btnPrinter.Height);
                _btnStopPrint.SetBounds(_btnQueue.Right + gap, top, sw, _btnPrinter.Height);
                return;
            }
        }
    }

    /// <summary>Programın gönderdiği, yazdırma sırasında bekleyen işleri siler (arka planda: ağ yazıcısında pencere donmaz).</summary>
    private async void StopPrinting()
    {
        if (_btnStopPrint is { Enabled: false }) return;
        if (_btnStopPrint is not null) _btnStopPrint.Enabled = false;
        (int, string?) result;
        try { result = await Task.Run(Overlay.PrintJobs.CancelPending); }
        finally { if (_btnStopPrint is { IsDisposed: false }) _btnStopPrint.Enabled = true; }
        if (IsDisposed) return;
        var (n, problem) = result;
        if (problem is not null) Log("Uyarı: yazdırma durdurulurken: " + problem);
        SetStatus(n > 0 ? $"■ Yazdırma durduruldu: bekleyen {n} iş iptal edildi."
                        : problem is null ? "Bekleyen yazdırma işi yok (gönderilenler basılmış ya da sıradan çıkmış)." : "Yazdırma durdurulamadı: " + problem,
                  ok: problem is null);
        if (n > 0) Log($"Yazdırma durduruldu: {n} iş yazdırma sırasından silindi.");
    }

    /// <summary>
    /// Ana ekrandaki yazıcı satırı: ara pencere olmadan doğrudan Windows yazıcı penceresi (yazıcı, kopya, "Tercihler").
    /// Seçilen yazıcı, kopya ve sürücü tercihleri (sessiz mod, renk) kaydedilir ve sonraki baskılarda uygulanır.
    /// </summary>
    private void OpenSystemPrinterDialog()
    {
        using var doc = new System.Drawing.Printing.PrintDocument();
        try { Overlay.PrintRouter.ApplyTarget(doc); }
        catch (Overlay.PrinterWaitCanceledException ex) { SetStatus(ex.Message, ok: false); return; }
        using var pd = new PrintDialog { Document = doc, UseEXDialog = true, AllowSomePages = false, AllowPrintToFile = false, AllowSelection = false };
        if (pd.ShowDialog(this) != DialogResult.OK) return;
        var name = doc.PrinterSettings.PrinterName;
        _config.Printing.PrinterName = string.Equals(name, Overlay.PrintRouter.DefaultPrinter(), StringComparison.OrdinalIgnoreCase) ? null : name;
        _config.Printing.Copies = Math.Clamp((int)doc.PrinterSettings.Copies, 1, 20);
        if (Overlay.PrinterPreferences.Capture(doc.PrinterSettings) is { } devmode) _config.Printing.DevModes[name] = devmode;
        bool saved = SaveConfig();
        Overlay.PrintRouter.Config = _config.Printing;
        UpdatePrintButtonsForSilent();
        if (saved) SetStatus($"Yazıcı: {name}" + (_config.Printing.Copies > 1 ? $" • {_config.Printing.Copies} kopya" : "") + " — tercihler kaydedildi.", ok: true);
        WarmPrinters();
    }

    /// <summary>
    /// Ana ekrandaki yazıcı satırı: Ayarlar → "Yazıcı tercihleri…" ile aynı pencere (yazıcının kendi tercihleri).
    /// Tamam'a basılırsa tercihler bu yazıcı için kaydedilir ve her baskıda uygulanır.
    /// </summary>
    private void OpenPrinterPreferences()
    {
        var name = Overlay.PrintRouter.TargetName;
        if (string.IsNullOrWhiteSpace(name)) { SetStatus("Yazıcı bulunamadı: Windows'ta varsayılan yazıcı yok.", ok: false); return; }
        if (!Overlay.PrinterWarmup.EnsureReady(name, this)) { SetStatus($"“{name}” yazıcısına bağlanılamadı; tercihler açılmadı.", ok: false); return; }
        var result = Overlay.PrinterPreferences.Edit(this, name, _config.Printing.DevModes.GetValueOrDefault(name));
        if (result is null) return;   // vazgeçildi ya da yazıcı açılamadı
        _config.Printing.DevModes[name] = result;
        bool saved = SaveConfig();
        Overlay.PrintRouter.Config = _config.Printing;
        UpdatePrintButtonsForSilent();
        if (saved) SetStatus($"Yazıcı tercihleri kaydedildi: {name} (her baskıda uygulanır).", ok: true);
    }

    /// <summary>Hedef yazıcının Windows yazdırma sırası penceresi (bekleyen işler).</summary>
    private void OpenPrintQueue()
    {
        var printer = Overlay.PrintRouter.TargetName;
        if (string.IsNullOrWhiteSpace(printer)) { SetStatus("Yazıcı bulunamadı: Windows'ta varsayılan yazıcı yok.", ok: false); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("rundll32.exe", $"printui.dll,PrintUIEntry /o /n \"{printer}\"") { UseShellExecute = false });
            SetStatus($"Yazdırma sırası açıldı: {printer}", ok: true);
        }
        catch (Exception ex) { SetStatus("Yazdırma sırası açılamadı: " + ex.Message, ok: false); }
    }

    private void OpenPrinterSettings()
    {
        using var f = new Overlay.PrinterSettingsForm(_config.Printing) { Icon = Icon };
        if (f.ShowDialog(this) != DialogResult.OK) return;
        bool saved = SaveConfig();
        Overlay.PrintRouter.Config = _config.Printing;
        UpdatePrintButtonsForSilent();
        if (saved) SetStatus("Yazıcı ayarları kaydedildi: " + Overlay.PrintRouter.TargetName, ok: true);
    }

    /// <summary>Yazıcı satırının yazısı ("HP LaserJet • Tepsi 2 • doğrudan · tercihler"; bağlanırken "· bağlanıyor…").</summary>
    private void UpdatePrinterButton()
    {
        if (_btnPrinter is null) return;
        var target = Overlay.PrintRouter.TargetName;
        var waiting = Overlay.PrinterWarmup.Pending(target);
        _btnPrinter.Text = Overlay.PrinterSettingsPanel.Summary(_config.Printing) +
                           (waiting is null ? " · tercihler" : waiting > TimeSpan.FromSeconds(5) ? " · yanıt bekleniyor…" : " · bağlanıyor…");
    }

    /// <summary>
    /// Hedef yazıcılara (ve çoklu yazıcı listesine) arka planda bağlanır: ağ yazıcısının ilk yanıtı dakikayı bulabilir,
    /// bu sırada program kullanılabilir kalır. Bağlantı bitince yazıcı satırı güncellenir.
    /// </summary>
    private void WarmPrinters()
    {
        foreach (var p in new[] { Overlay.PrintRouter.TargetName }.Concat(Overlay.PrintRouter.MultiTargets()).Distinct(StringComparer.OrdinalIgnoreCase))
            Overlay.PrinterWarmup.Warm(p);
        UpdatePrinterButton();
        if (Overlay.PrinterWarmup.Pending(Overlay.PrintRouter.TargetName) is not null) _printerRowTimer.Start();
    }

    private void InitPrinterWarmup()
    {
        _printerRowTimer.Tick += (_, _) =>
        {
            UpdatePrinterButton();
            if (Overlay.PrinterWarmup.Pending(Overlay.PrintRouter.TargetName) is null) _printerRowTimer.Stop();
        };
        Action<string> done = p =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(UpdatePrinterButton)); } catch (InvalidOperationException) { }
        };
        Overlay.PrinterWarmup.Completed += done;
        FormClosed += (_, _) => { Overlay.PrinterWarmup.Completed -= done; _printerRowTimer.Dispose(); };
        WarmPrinters();
    }

    /// <summary>Bağlantı sürerken yazıcı satırını tazeler ("bağlanıyor…" → "yanıt bekleniyor…" → "tercihler").</summary>
    private readonly System.Windows.Forms.Timer _printerRowTimer = new() { Interval = 1000 };

    private bool LogExpanded => _config?.Layout.LogExpanded ?? false;

    private void ToggleLog()
    {
        _config.Layout.LogExpanded = !_config.Layout.LogExpanded;
        SaveConfig();
        ApplyLogState();
        RelayoutLeft();
        if (LogExpanded) { txtLog.SelectionStart = txtLog.TextLength; txtLog.ScrollToCaret(); }
    }

    private void ApplyLogState()
    {
        txtLog.Visible = LogExpanded;
        UpdateLogLink();
    }

    private void OnLogged(string line)
    {
        if (_logWindow is { Visible: true }) _logWindow.RefreshText();
        _logLines++;
        if (line.StartsWith("✗") || line.StartsWith("Uyarı")) _logErrors++;
        UpdateLogLink();
    }

    private void UpdateLogLink()
    {
        if (_lnkLog is null) return;
        var errors = _logErrors > 0 ? $", {_logErrors} uyarı" : "";
        _lnkLog.Text = (LogExpanded ? "▾ İşlem kaydını gizle" : "▸ İşlem kaydı") + $" ({_logLines} satır{errors})";
        _lnkLog.LinkColor = _logErrors > 0 && !LogExpanded ? Color.FromArgb(160, 60, 60) : ThGreenDark;
        PlaceLogWindowLink();
    }

    private void PlaceLogWindowLink()
    {
        if (_lnkLog is null || _lnkLogWindow is null) return;
        _lnkLogWindow.Location = new Point(_lnkLog.Right + 14, _lnkLog.Top);
        if (_lnkPrintDetails is not null) _lnkPrintDetails.Location = new Point(_lnkLogWindow.Right + 14, _lnkLog.Top);
    }

    private void ShowLogWindow()
    {
        _logWindow ??= new LogWindow(() => txtLog.Text, () => { txtLog.Clear(); _logLines = _logErrors = 0; UpdateLogLink(); }, PrintDiagnostics) { Icon = Icon };
        if (!_logWindow.Visible)
        {
            var wa = Screen.FromControl(this).WorkingArea;
            _logWindow.Location = new Point(Math.Max(wa.Left, Math.Min(Left + 40, wa.Right - _logWindow.Width)),
                                            Math.Max(wa.Top, Math.Min(Bottom - _logWindow.Height - 40, wa.Bottom - _logWindow.Height)));
            _logWindow.Show(this);
        }
        _logWindow.RefreshText();
        _logWindow.Activate();    }

    // ================= F5: yeni tur vurgusu =================
    /// <summary>Yenilemeden önce her kategorinin son eşlenen ve sonuçlanan turu.</summary>
    private Dictionary<int, (int Current, int Ranked)> SnapshotRounds(IEnumerable<CategoryRef> cats)
        => cats.ToDictionary(c => c.Tnr, c => (
            _roundCache.TryGetValue(c.Tnr, out var r) ? r.Current : -1,
            _ranked.TryGetValue(c.Tnr, out var k) ? k : -1));

    /// <summary>
    /// Yenilemeden sonra turu ilerleyen kategorilerin düğmelerini birkaç saniye turuncu yakar ve
    /// günlüğe yazar ("🆕 Yeni eşleştirme: 12 Yaş T6 • Yeni sonuç: Açık T5").
    /// </summary>
    private void FlashChangedRounds(IReadOnlyList<CategoryRef> cats, Dictionary<int, (int Current, int Ranked)> before)
    {
        var newPair = new List<string>();
        var newRes = new List<string>();
        var buttons = new List<(Button Button, bool Primary)>();
        foreach (var c in cats)
        {
            if (!before.TryGetValue(c.Tnr, out var old)) continue;
            if (_roundCache.TryGetValue(c.Tnr, out var r) && old.Current >= 0 && r.Current > old.Current)
            {
                newPair.Add($"{ButtonText(c)} T{r.Current}");
                buttons.AddRange(flowQuick.Controls.OfType<Button>().Where(b => b.Tag is CategoryRef k && k.Tnr == c.Tnr).Select(b => (b, true)));
                if (_flowPairLists is not null)
                    buttons.AddRange(_flowPairLists.Controls.OfType<Button>().Where(b => b.Tag is CategoryRef k && k.Tnr == c.Tnr).Select(b => (b, false)));
            }
            if (_ranked.TryGetValue(c.Tnr, out var rk) && old.Ranked >= 0 && rk > old.Ranked)
            {
                newRes.Add($"{ButtonText(c)} T{rk}");
                if (_flowResultLists is not null)
                    buttons.AddRange(_flowResultLists.Controls.OfType<Button>().Where(b => b.Tag is CategoryRef k && k.Tnr == c.Tnr).Select(b => (b, false)));
            }
        }
        if (newPair.Count == 0 && newRes.Count == 0) return;

        var parts = new List<string>();
        if (newPair.Count > 0) parts.Add("Yeni eşleştirme: " + string.Join(", ", newPair));
        if (newRes.Count > 0) parts.Add("Yeni sonuç: " + string.Join(", ", newRes));
        Log("🆕 " + string.Join(" • ", parts));
        SetStatus("🆕 " + string.Join(" • ", parts), ok: true);

        foreach (var (b, _) in buttons)
        {
            b.BackColor = Highlight;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(190, 120, 10);
        }
        var timer = new System.Windows.Forms.Timer { Interval = 8000 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            foreach (var (b, primary) in buttons)
            {
                if (b.IsDisposed) continue;
                b.BackColor = primary ? ThGreen : Color.White;
                b.ForeColor = primary ? Color.White : Color.FromArgb(40, 40, 40);
                StyleButton(b);
            }
        };
        timer.Start();
    }
}
