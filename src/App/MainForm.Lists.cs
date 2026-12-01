using NotasyonOtomasyonu.App.Lists;
using NotasyonOtomasyonu.App.Folder;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;

namespace NotasyonOtomasyonu.App;

/// <summary>
/// Pano listeleri: her kategorinin son turunun EŞLEŞTİRME listesi ve sonucu girilmiş son turun
/// SONUÇ + SIRALAMA listesi (A4, salon panosuna asılacak), tek tıkla. Hızlı erişimin altında
/// küçük iki satır: "Eşleştirme: [Açık · T5] … [Tümü]" ve "Sonuç: [Açık · T4] … [Tümü]".
/// Sağdaki listenin altındaki "📋 Liste" menüsü de ekranda seçili kategori/turun listesini basar.
/// </summary>
public partial class MainForm
{
    private GroupBox? _grpLists;
    private FlowLayoutPanel? _flowPairLists, _flowResultLists;
    private Label? _lblPairLists, _lblResultLists, _lblArbiter;
    private Button? _btnArbiter, _btnIncidents;
    private Button? _btnGridList;
    private FlowLayoutPanel? _flowArbiter;
    private Button? _btnAllArbiter;
    private readonly ContextMenuStrip _gridListMenu = new();
    private readonly ToolTip _listTip = new();

    /// <summary>Kategori → sıralaması yayımlanmış (sonucu girilmiş) son tur; chess-results "5. Turdan Sonra Sıralama".</summary>
    private readonly Dictionary<int, int> _ranked = new();
    private readonly Dictionary<int, List<(int Round, DateTime? Date, string Time)>> _scheduleCache = new();

    private void InitListButtons()
    {
        _grpLists = new GroupBox
        {
            Text = "Listeler — A4 (pano: eşleştirme · sonuç ve sıralama; hakem kağıtları)",
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Location = new Point(grpQuick.Left, grpQuick.Bottom + 6),
            Size = new Size(grpQuick.Width, 76),
        };
        _lblPairLists = SmallLabel("Eşleştirme");
        _lblResultLists = SmallLabel("Sonuç");
        _flowPairLists = new FlowLayoutPanel { WrapContents = true, Location = new Point(92, 20), Size = new Size(grpQuick.Width - 102, 28) };
        _flowResultLists = new FlowLayoutPanel { WrapContents = true, Location = new Point(92, 50), Size = new Size(grpQuick.Width - 102, 28) };
        _lblArbiter = SmallLabel("Hakem");
        _flowArbiter = new FlowLayoutPanel { WrapContents = true, Location = new Point(92, 80), Size = new Size(grpQuick.Width - 102, 28) };
        _btnArbiter = new Button { Text = "Hakem eşleştirme kağıtları…", AutoSize = true, BackColor = Color.White, Font = new Font("Segoe UI", 8.5f) };
        StyleButton(_btnArbiter);
        Icons.Set(_btnArbiter, Ico.ClipboardCheck);
        _btnArbiter.Click += (_, _) => OpenArbiterSheets();
        _listTip.SetToolTip(_btnArbiter, "Tur başında hakemlere verilen eşleştirme kağıtları (Ctrl+H): iri yazı, her masada sonuç kutusu; " +
                                         "kategoriler ayrı sayfaya, sığdıkça aynı sayfaya ya da seçtiğiniz gruplara göre.");
        _btnIncidents = new Button { Text = "Ceza / itiraz kayıtları…", AutoSize = true, BackColor = Color.White, Font = new Font("Segoe UI", 8.5f) };
        StyleButton(_btnIncidents);
        Icons.Set(_btnIncidents, Ico.DocAlert);
        _btnIncidents.Click += (_, _) => OpenIncidents();
        _listTip.SetToolTip(_btnIncidents, "Turnuvada verilen cezalar ve yapılan itirazlar: Ceza Tutanağı, İtiraz Tutanağı ve Turnuva Sonu Raporu bunlarla dolar.");
        _grpLists.Controls.AddRange(new Control[] { _lblPairLists, _flowPairLists, _lblResultLists, _flowResultLists, _lblArbiter, _flowArbiter, _btnArbiter, _btnIncidents });
        Controls.Add(_grpLists);

        // Sağdaki listenin altında: ekranda seçili kategori + tur için liste.
        _btnGridList = new Button
        {
            Text = "Liste ▾",
            Size = new Size(UiScale.Px(96), btnSelectNone.Height),
            Location = new Point(btnSelectNone.Right + 4, btnSelectNone.Top),
            Anchor = btnSelectNone.Anchor,
            BackColor = Color.White
        };
        StyleButton(_btnGridList);
        Icons.Set(_btnGridList, Ico.ClipboardList);
        grpPairings.Controls.Add(_btnGridList);
        lblSelection.Left += _btnGridList.Width + 4;
        lblSelection.Width -= _btnGridList.Width + 4;
        Icons.SetItem(_gridListMenu.Items.Add("Bu turun eşleştirme listesi", null, async (_, _) => await PrintGridListAsync(results: false)), Ico.ClipboardList);
        var resultItem = _gridListMenu.Items.Add("Bu turun sonuçları", null, async (_, _) => await PrintGridListAsync(results: true));
        Icons.SetItem(resultItem, Ico.Podium);
        _gridListMenu.Opening += (_, _) => resultItem.Text = rbOnline.Checked ? "Bu turun sonuçları ve sıralama" : "Bu turun sonuçları";
        _gridListMenu.Items.Add(new ToolStripSeparator());
        Icons.SetItem(_gridListMenu.Items.Add("Hakem eşleştirme kağıtları…", null, (_, _) => OpenArbiterSheets()), Ico.ClipboardCheck);
        Icons.SetItem(_gridListMenu.Items.Add("Ceza / itiraz kayıtları…", null, (_, _) => OpenIncidents()), Ico.DocAlert);
        _btnGridList.Click += (_, _) => _gridListMenu.Show(_btnGridList, new Point(0, _btnGridList.Height));
        _listTip.SetToolTip(_btnGridList, "Listede görünen kategori ve turun eşleştirme ya da sonuç listesini A4 olarak bas (salon panosu için).");

        foreach (var name in new[] { "colWIl", "colBIl" })
        {
            dgvPairings.Columns[name]!.DefaultCellStyle.ForeColor = Color.DimGray;
            dgvPairings.Columns[name]!.ToolTipText = "TSF kayıt listesinden kendiliğinden gelir. Düzeltmek için çift tıklayın.";
        }
    }

    private Label SmallLabel(string text) => new()
    {
        Text = text, AutoSize = false, Size = new Size(UiScale.Px(80), UiScale.Px(26)), TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = ThGreenDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold)
    };

    private Button SmallButton(string text, object? tag, EventHandler click, bool strong = false)
    {
        var b = new Button
        {
            Text = text, Tag = tag, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, UiScale.Px(26)), Margin = new Padding(1, 2, 1, 2), Padding = new Padding(2, 0, 2, 0),
            BackColor = Color.White, ForeColor = strong ? ThGreenDark : Color.FromArgb(40, 40, 40),
            Font = new Font("Segoe UI", 9f, strong ? FontStyle.Bold : FontStyle.Regular)
        };
        StyleButton(b);
        b.Click += click;
        return b;
    }

    /// <summary>Kategoriler yüklenince küçük liste düğmelerini kurar (BuildQuickButtons'tan).</summary>
    private void BuildListButtons(IReadOnlyList<CategoryRef> cats)
    {
        if (_grpLists is null || _flowPairLists is null || _flowResultLists is null) return;
        foreach (var panel in new[] { _flowPairLists, _flowResultLists, _flowArbiter })
        {
            if (panel is null) continue;
            while (panel.Controls.Count > 0) panel.Controls[0].Dispose();
        }
        foreach (var c in cats)
        {
            _flowPairLists.Controls.Add(SmallButton("", c, async (_, _) => await PrintListsAsync(new[] { c }, results: false)));
            _flowResultLists.Controls.Add(SmallButton("", c, async (_, _) => await PrintListsAsync(new[] { c }, results: true)));
            _flowArbiter?.Controls.Add(SmallButton("", c, async (_, _) => await PrintArbiterShortcutAsync(new[] { c })));
            UpdateListButtons(c);
        }
        if (_btnAllArbiter is null && _grpLists is not null)
        {
            _btnAllArbiter = Icons.Set(SmallButton("Tümü", null, async (_, _) => await PrintArbiterShortcutAsync(CurrentListCategories()), strong: true), Ico.Layers);
            _btnAllArbiter.AccessibleName = "Tüm kategorilerin hakem eşleştirme kağıdı";
            _listTip.SetToolTip(_btnAllArbiter, "Tüm kategorilerin hakem eşleştirme kağıdı — hakem kağıdı penceresindeki son tercihlerle (ceza formu, düzen, yazı boyu).");
            _grpLists.Controls.Add(_btnAllArbiter);
        }
        if (_btnAllArbiter is not null) _btnAllArbiter.Visible = cats.Count > 1;
        // "Tümü" düğmeleri sağda ayrı sütunda (hızlı erişimdeki "Tüm Kategoriler" gibi); tek kategoride gerek yok.
        if (_btnAllPairLists is null)
        {
            _btnAllPairLists = Icons.Set(SmallButton("Tümü", null, async (_, _) => await PrintListsAsync(CurrentListCategories(), results: false), strong: true), Ico.Layers);
            _btnAllResultLists = Icons.Set(SmallButton("Tümü", null, async (_, _) => await PrintListsAsync(CurrentListCategories(), results: true), strong: true), Ico.Layers);
            _btnAllPairLists.AccessibleName = "Tüm kategorilerin eşleştirme listesi";
            _btnAllResultLists!.AccessibleName = "Tüm kategorilerin sonuç listesi";
            _listTip.SetToolTip(_btnAllPairLists, "Tüm kategorilerin son eşlenen turunun eşleştirme listesi (her kategori ayrı sayfa).");
            _listTip.SetToolTip(_btnAllResultLists, "Her kategorinin tamamlanmış son turunun sonuç listesi (her kategori ayrı sayfa).");
            _grpLists.Controls.Add(_btnAllPairLists);
            _grpLists.Controls.Add(_btnAllResultLists);
        }
        _btnAllPairLists.Visible = _btnAllResultLists!.Visible = cats.Count > 1;
        if (rbOnline.Checked) _btnAllPairLists.Enabled = _btnAllResultLists.Enabled = _btnAllArbiter!.Enabled = true;
    }

    private Button? _btnAllPairLists, _btnAllResultLists;
    private readonly Dictionary<int, (int Paired, int Completed)> _folderListRounds = new();

    private List<CategoryRef> CurrentListCategories()
        => rbFolder.Checked ? FolderToolEntries().Select(e => e.Category).ToList() : CurrentCategories();

    private void RefreshFolderListButtons(bool rebuild)
    {
        var entries = FolderToolEntries();
        _folderListRounds.Clear();
        if (_folder is { Available: true })
            foreach (var (category, entry) in entries)
                if (FolderEntryReady(entry))
                    _folderListRounds[category.Tnr] = (entry.File!.LastRound, FolderToolData.LastResultRound(entry.File));

        UpdateFolderBulkButton();
        var cats = entries.Select(x => x.Category).ToList();
        if (rebuild) BuildListButtons(cats);
        else foreach (var c in cats) UpdateListButtons(c);
        if (_btnAllPairLists is not null) _btnAllPairLists.Enabled = _folderListRounds.Values.Any(r => r.Paired > 0);
        if (_btnAllResultLists is not null) _btnAllResultLists.Enabled = _folderListRounds.Values.Any(r => r.Completed > 0);
        if (_btnAllArbiter is not null) _btnAllArbiter.Enabled = _folderListRounds.Values.Any(r => r.Paired > 0);
    }

    private void UpdateFolderBulkButton()
        => _btnFolderPrintAll.Enabled = !_busy && _folderRound > 0 && FolderCategoryKey() is int active
            && _folderListRounds.GetValueOrDefault(active).Paired >= _folderRound;

    /// <summary>Kategorinin liste düğmelerinin yazısı: "Açık · T5" (eşleştirme) ve "Açık · T4" (sonuç).</summary>
    private void UpdateListButtons(CategoryRef c)
    {
        if (_flowPairLists is null || _flowResultLists is null) return;
        var name = CompactName(c);
        if (rbFolder.Checked)
        {
            var (paired, completed) = _folderListRounds.GetValueOrDefault(c.Tnr);
            void Update(FlowLayoutPanel? panel, int round)
            {
                if (panel is null) return;
                foreach (var b in panel.Controls.OfType<Button>().Where(b => b.Tag is CategoryRef key && key.Tnr == c.Tnr))
                {
                    b.Enabled = round > 0;
                    b.Text = round > 0 ? $"{name} T{round}" : $"{name} —";
                    _listTip.SetToolTip(b, round > 0 ? $"{c.Name} • {round}. tur (Swiss-Manager)" : $"{c.Name} • hazır tur yok");
                }
            }
            Update(_flowPairLists, paired);
            Update(_flowResultLists, completed);
            Update(_flowArbiter, paired);
            return;
        }
        bool known = _roundCache.TryGetValue(c.Tnr, out var r);
        int pr = known ? PrintRound(r) : 0;
        foreach (var b in _flowPairLists.Controls.OfType<Button>().Where(x => x.Tag is CategoryRef k && k.Tnr == c.Tnr))
        {
            b.Text = !known ? $"{name} …" : r.Current > 0 ? $"{name} T{pr}" : $"{name} —";
            b.Enabled = !known || r.Current > 0;
            _listTip.SetToolTip(b, known && r.Current > 0
                ? $"{c.Name} — {pr}. tur eşleştirme listesini A4 bas (masa, oyuncular, puanlar)."
                : $"{c.Name} — henüz eşleştirme yok.");
        }
        if (_flowArbiter is not null)
            foreach (var b in _flowArbiter.Controls.OfType<Button>().Where(x => x.Tag is CategoryRef k && k.Tnr == c.Tnr))
            {
                b.Text = !known ? $"{name} …" : r.Current > 0 ? $"{name} T{pr}" : $"{name} —";
                b.Enabled = !known || r.Current > 0;
                _listTip.SetToolTip(b, known && r.Current > 0
                    ? $"{c.Name} — {pr}. tur hakem eşleştirme kağıdı; hakem kağıdı penceresindeki son tercihlerle (ceza formu, düzen, yazı boyu)."
                    : $"{c.Name} — henüz eşleştirme yok.");
            }
        bool rk = _ranked.TryGetValue(c.Tnr, out var ranked);
        foreach (var b in _flowResultLists.Controls.OfType<Button>().Where(x => x.Tag is CategoryRef k && k.Tnr == c.Tnr))
        {
            b.Text = !rk ? $"{name} …" : ranked > 0 ? $"{name} T{ranked}" : $"{name} —";
            b.Enabled = !rk || ranked > 0;
            _listTip.SetToolTip(b, rk && ranked > 0
                ? $"{c.Name} — {ranked}. tur sonuçları ve {ranked}. turdan sonra sıralama (A4)."
                : $"{c.Name} — henüz sonuç girilmemiş.");
        }
    }

    /// <summary>Küçük düğme için kısa ad: "12 Yaş ve Altı Kategorisi" → "12 Yaş".</summary>
    private static string CompactName(CategoryRef c)
        => System.Text.RegularExpressions.Regex.Replace(ButtonText(c), @"\s+ve\s+(Altı|Alti|ALTI|Üstü|Ustu|ÜSTÜ)\b", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();

    /// <summary>Liste grubunun iç yerleşimi; yüksekliği içeriğe göre (RelayoutLeft'ten).</summary>
    private void LayoutListGroup()
    {
        if (_grpLists is null || _flowPairLists is null || _flowResultLists is null || _lblPairLists is null || _lblResultLists is null) return;
        int pad = flowQuick.Left, top = flowQuick.Top;
        int labelW = Math.Max(TextRenderer.MeasureText("Eşleştirme", _lblPairLists.Font).Width, TextRenderer.MeasureText("Sonuç", _lblPairLists.Font).Width) + 8;
        bool all = _btnAllPairLists is { Visible: true } && _btnAllResultLists is not null;
        int allW = all ? Math.Max(_btnAllPairLists!.PreferredSize.Width, 64) : 0;
        int flowLeft = pad + labelW, flowW = _grpLists.ClientSize.Width - flowLeft - pad - (all ? allW + 4 : 0);
        _lblPairLists.SetBounds(pad, top, labelW, Math.Min(_lblPairLists.Height, _flowPairLists.Height));
        _flowPairLists.SetBounds(flowLeft, top, flowW, _flowPairLists.Height);
        FitFlow(_flowPairLists);
        _flowResultLists.SetBounds(flowLeft, _flowPairLists.Bottom + 2, flowW, _flowResultLists.Height);
        FitFlow(_flowResultLists);
        _lblResultLists.SetBounds(pad, _flowResultLists.Top, labelW, Math.Min(_lblResultLists.Height, _flowResultLists.Height));
        if (all)
        {
            int x = _grpLists.ClientSize.Width - pad - allW;
            _btnAllPairLists!.SetBounds(x, _flowPairLists.Top + 2, allW, _btnAllPairLists.PreferredSize.Height);
            _btnAllResultLists!.SetBounds(x, _flowResultLists.Top + 2, allW, _btnAllResultLists.PreferredSize.Height);
        }
        int bottom = _flowResultLists.Bottom;
        if (_lblArbiter is not null && _btnArbiter is not null && _flowArbiter is not null)
        {
            // Hakem kısayolları (kategori başına) eşleştirme ve sonuç satırları gibi; altında pencereyi açan düğmeler.
            _flowArbiter.SetBounds(flowLeft, _flowResultLists.Bottom + 2, flowW, _flowArbiter.Height);
            FitFlow(_flowArbiter);
            _lblArbiter.SetBounds(pad, _flowArbiter.Top, labelW, Math.Min(_lblArbiter.Height, _flowArbiter.Height));
            if (all && _btnAllArbiter is { Visible: true })
                _btnAllArbiter.SetBounds(_grpLists.ClientSize.Width - pad - allW, _flowArbiter.Top + 2, allW, _btnAllArbiter.PreferredSize.Height);
            _btnArbiter.Location = new Point(flowLeft + 2, _flowArbiter.Bottom + 4);
            if (_btnIncidents is not null) _btnIncidents.Location = new Point(_btnArbiter.Right + 6, _btnArbiter.Top);
            bottom = _btnArbiter.Bottom + 2;
        }
        int height = bottom + _quickPadBottom;
        if (_grpLists.Height == height) return;
        _grpLists.Height = height;
        // Kategoriler yüklenince grup uzar: altındaki durum satırı ve işlem kaydı da yeniden yerleşsin (üst üste binmesin).
        if (!_inRelayout && IsHandleCreated) BeginInvoke(RelayoutLeft);
    }

    // ================= Liste baskısı =================
    /// <summary>
    /// Kategorilerin listelerini basar: eşleştirme = son eşlenen tur (ya da <paramref name="forceRound"/>),
    /// sonuç = sonucu girilmiş son tur + o turdan sonraki sıralama. Her kategori yeni sayfada.
    /// </summary>
    private async Task PrintListsAsync(IReadOnlyList<CategoryRef> cats, bool results, int? forceRound = null)
    {
        if (cats.Count == 0) { SetStatus("Önce bir turnuva yükleyin.", ok: false); return; }
        SetBusy(true);
        try
        {
            UpdateConfigFromUi();
            if (rbFolder.Checked)
            {
                if (GetFolderTools() is not { } folder) return;
                var keys = cats.Select(c => c.Tnr).ToHashSet();
                var localBlocks = new List<ListBlock>();
                foreach (var (cat, file) in folder.Categories.Where(c => keys.Contains(c.Category.Tnr)))
                {
                    int round = forceRound ?? (results ? FolderToolData.LastResultRound(file) : file.LastRound);
                    if (round <= 0 || round > file.LastRound) continue;
                    var t = file.ToTournament(round);
                    localBlocks.Add(new ListBlock(EventGrouping.BaseName(folder.EventName), cat.Name,
                        new[] { ListPrinter.RoundSection(t, round, results, FolderToolData.RoundWhen(file, round)) }));
                }
                if (localBlocks.Count == 0)
                    SetStatus(results ? "Dosyalarda tamamlanmış tur sonucu yok." : "Dosyalarda eşleştirme yok.", ok: false);
                else await ShowListAsync(localBlocks, results);
                return;
            }
            var source = CaptureOnlinePrintSource();
            var eventName = EventGrouping.BaseName(string.IsNullOrWhiteSpace(source.Name) ? CurrentEventName() : source.Name);
            var blocks = new List<ListBlock>();
            var skipped = new List<string>();
            foreach (var cat in cats)
            {
                if (cat.Tnr < 0) { skipped.Add(cat.Name); continue; } // kayıttaki turnuva: henüz eşleştirme yok
                SetStatus($"Liste hazırlanıyor: {cat.Name}…", ok: true);
                var r = await RoundsOfAsync(cat.Tnr);
                if (!ContinueOnlinePrint(source)) return;
                if (results && forceRound is null && !_ranked.ContainsKey(cat.Tnr))
                {
                    var info = await _online.GetEventAsync(cat.Tnr);
                    if (!ContinueOnlinePrint(source)) return;
                    _ranked[cat.Tnr] = info.RankedRound;
                }
                UpdateListButtons(cat);
                int round = forceRound ?? (results ? _ranked.GetValueOrDefault(cat.Tnr) : PrintRound(r, source.BergerRound));
                if (round <= 0) { skipped.Add(cat.Name); continue; }

                Tournament t;
                try { t = await _online.GetPairingsAsync(cat.Tnr, round, r.System); }
                catch (InvalidOperationException) { skipped.Add(cat.Name); continue; }

                if (!ContinueOnlinePrint(source)) return;
                var sections = new List<ListSection> { ListPrinter.RoundSection(t, round, results, await RoundWhenAsync(cat.Tnr, round)) };
                if (!ContinueOnlinePrint(source)) return;
                if (results)
                {
                    try
                    {
                        if (await _online.GetStandingsAsync(cat.Tnr, round) is { Rows.Count: > 0 } st)
                            sections.Add(ListPrinter.StandingsSection(st));
                    }
                    catch (Exception ex) { Log($"• {cat.Name}: sıralama alınamadı ({FriendlyNet(ex)})."); }
                }
                if (!ContinueOnlinePrint(source)) return;
                blocks.Add(new ListBlock(eventName, cat.Name, sections));
            }

            if (!ContinueOnlinePrint(source)) return;
            if (blocks.Count == 0)
            {
                SetStatus(results ? "Henüz sonucu girilmiş tur yok." : "Henüz eşleştirme yayımlanmamış.", ok: false);
                return;
            }
            if (skipped.Count > 0) Log($"• Atlandı ({(results ? "sonuç yok" : "eşleştirme yok")}): {string.Join(", ", skipped)}");
            await ShowListAsync(blocks, results);
        }
        catch (Exception ex) { Fail("Liste yazdırılamadı", FriendlyNet(ex)); }
        finally { SetBusy(false); }
    }

    /// <summary>Sağdaki listede görünen kategori/turun listesi (dosyadan gelen eşleştirme de olabilir).</summary>
    private async Task PrintGridListAsync(bool results)
    {
        if (_gridTournament is null) { SetStatus("Önce eşleştirmeyi listeye getirin.", ok: false); return; }
        if (rbOnline.Checked && SelectedCategory() is { } cat)
        {
            await PrintListsAsync(new[] { cat }, results, _gridTournament.RoundNo);
            return;
        }
        // Dosya / Swiss-Manager klasörü: elimizdeki eşleştirmeden (sıralama yok).
        if (FolderPrintBlockReason() is { } blocked) { SetStatus(blocked, ok: false); return; }
        var t = GridListTournament();
        if (results && rbFolder.Checked && !t.Pairings.Any(p => !p.IsBye && !string.IsNullOrWhiteSpace(p.Result)))
            SetStatus("Bu turun sonuçları Swiss-Manager dosyasında henüz yok; liste boş sonuç sütunuyla açılıyor.", ok: false);
        var folderEntry = rbFolder.Checked && _folderSel is { } path ? _folder?.Get(path) : null;
        var category = folderEntry is not null ? FolderTitle(folderEntry) : t.Pairings.FirstOrDefault()?.Category ?? "";
        var when = folderEntry?.File is { } f ? FolderToolData.RoundWhen(f, t.RoundNo) : null;
        var block = new ListBlock(t.Name, category, new[] { ListPrinter.RoundSection(t, t.RoundNo, results, when) });
        await ShowListAsync(new[] { block }, results);
    }

    /// <summary>Listedeki eşleştirme (liste baskısı için). Tur: dosya kaynağında tur kutusu, klasörde tablonun kendi turu.</summary>
    internal Tournament GridListTournament()
        => ApplyConfigMeta(_gridTournament! with { RoundNo = rbFile.Checked ? (int)numRound.Value : _gridTournament!.RoundNo });

    private Task ShowListAsync(IReadOnlyList<ListBlock> blocks, bool results)
    {
        var kind = results ? "sonuç listesi" : "eşleştirme listesi";
        var printer = new ListPrinter(blocks, $"{blocks[0].EventName} - {kind}");
        bool printed = printer.PrintWithPreview(this, new PrintOptions(Bulk: blocks.Count > 1));
        var what = string.Join(", ", blocks.Select(b => b.Category));
        if (printed)
        {
            SetStatus($"✓ {char.ToUpper(kind[0]) + kind[1..]} yazıcıya gönderildi ({printer.PageCount} sayfa).", ok: true);
            Log($"Basıldı: {kind} — {what} ({printer.PageCount} sayfa).");
        }
        else SetStatus("Önizleme kapatıldı; liste basılmadı.", ok: true);
        return Task.CompletedTask;
    }

    // ================= Ceza / itiraz kayıtları =================
    /// <summary>Kayıtlarda kullanılan kategori adı: kısa ad ("17 Yaş"), yoksa tam ad.</summary>
    private static string IncidentCategoryName(CategoryRef c)
        => EventGrouping.ShortCategory(c.Name) is { Length: > 0 } s ? s : c.Name;

    private void OpenIncidents()
    {
        UpdateConfigFromUi();
        IncidentsContext ctx;
        int tnr;
        if (rbFolder.Checked)
        {
            if (GetFolderTools() is not { } folder) return;
            tnr = folder.EventKey;
            var cats = folder.Categories.Select(c => IncidentCategoryName(c.Category)).Distinct().ToList();
            var active = folder.Categories.FirstOrDefault(c => c.Category.IsCurrent).Category;
            ctx = new IncidentsContext(tnr, folder.EventName, cats, active is null ? null : IncidentCategoryName(active), _folderRound, null,
                (category, round, board) =>
                {
                    var file = folder.Categories.FirstOrDefault(c => IncidentCategoryName(c.Category) == category).File;
                    var p = file?.Rounds.FirstOrDefault(r => r.Round == round)?.Pairings.FirstOrDefault(p => p.BoardText == board);
                    return Task.FromResult<(string, string)?>(p?.Black is { } black ? (p.White.Name, black.Name) : null);
                }, _config, () => SaveConfig());
        }
        else
        {
            if (!rbOnline.Checked || _eventTnr is not int onlineKey)
            {
                SetStatus("Önce bir turnuva seçin.", ok: false);
                return;
            }
            tnr = onlineKey;
            var sel = SelectedCategory();
            ctx = new IncidentsContext(tnr, CurrentEventName(), CurrentCategories().Select(IncidentCategoryName).Distinct().ToList(),
                sel is null ? null : IncidentCategoryName(sel), IsTsfEvent ? 0 : SelectedRound(), null,
                IsTsfEvent ? null : LookupBoardAsync, _config, () => SaveConfig());
        }
        using var f = new IncidentsForm(ctx) { Icon = Icon };
        f.ShowDialog(this);
        var n = _config.Incidents.GetValueOrDefault(tnr.ToString())?.Count ?? 0;
        SetStatus(n == 0 ? "Ceza / itiraz kaydı yok." : $"Ceza / itiraz kayıtları: {n} kayıt (tutanaklara kendiliğinden gelir).", ok: true);
    }

    /// <summary>Kategori + tur + masa → beyaz ve siyah oyuncu (eşleştirmeden); bulunamazsa null.</summary>
    private async Task<(string White, string Black)?> LookupBoardAsync(string category, int round, string board)
    {
        var cat = CurrentCategories().FirstOrDefault(c => IncidentCategoryName(c) == category);
        if (cat is null || cat.Tnr <= 0) return null;
        var t = await _online.GetPairingsAsync(cat.Tnr, round, SystemOf(cat.Tnr));
        var p = t.Pairings.FirstOrDefault(x => x.BoardText == board);
        return p is null || p.IsBye ? null : (p.White.Name, p.Black!.Name);
    }

    // ================= Hakem eşleştirme kağıtları =================
    /// <summary>
    /// Kısayol: hakem kağıdını pencereyi açmadan, pencerede kaydedilen son tercihlerle basar (ceza formu, düzen, yazı boyu,
    /// sayfa grupları; döner kategorilerde istenmişse bütün turlar).
    /// </summary>
    private async Task PrintArbiterShortcutAsync(IReadOnlyList<CategoryRef> cats)
    {
        if (BlockedForTsfEvent("Hakem eşleştirme kağıtları")) return;
        var folder = rbFolder.Checked ? GetFolderTools() : null;
        if (rbFolder.Checked && folder is null) return;
        var localKeys = folder?.Categories.Select(c => c.Category.Tnr).ToHashSet();
        cats = cats.Where(c => localKeys?.Contains(c.Tnr) ?? c.Tnr > 0).ToList();
        if (cats.Count == 0) { SetStatus("Önce bir turnuva yükleyin.", ok: false); return; }
        var cfg = _config.ArbiterSheets;
        SetBusy(true);
        try
        {
            UpdateConfigFromUi();
            var source = CaptureOnlinePrintSource();
            var eventName = EventGrouping.BaseName(folder?.EventName ??
                (string.IsNullOrWhiteSpace(source.Name) ? CurrentEventName() : source.Name));
            var sheets = new List<ArbiterSheet>();
            foreach (var c in cats)
            {
                SetStatus($"Hakem kağıdı hazırlanıyor: {c.Name}…", ok: true);
                var one = folder is null ? await LoadArbiterSheetAsync(c, null, source.BergerRound)
                    : FolderArbiterSheet(folder.FileFor(c.Tnr), c, null);
                if (folder is null && !ContinueOnlinePrint(source)) return;
                if (one is null) { Log($"• {c.Name}: eşleştirme yok, hakem kağıdına alınmadı."); continue; }
                var list = cfg.AllRounds && one.Pairings.System.IsRoundRobin() ? await LoadArbiterRoundsAsync(c) : new List<ArbiterSheet> { one };
                if (folder is null && !ContinueOnlinePrint(source)) return;
                int group = cfg.Groups.GetValueOrDefault(c.Name, 1);
                sheets.AddRange(list.Select(s => s with { Group = group }));
            }
            if (sheets.Count == 0) { SetStatus("Hakem kağıdı için eşleştirme bulunamadı.", ok: false); return; }
            if (folder is null && cfg.AllRounds && Lists.ArbiterSheetsForm.MissingRoundsMessage(cats.Select(c => (c.Name, (IReadOnlyList<int>)_arbiterMissing.GetValueOrDefault(c.Tnr, new List<int>())))) is { } miss
                && MessageBox.Show(this, miss, "Eksik turlar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            { SetStatus("Hakem kağıdı basılmadı (eksik turlar).", ok: true); return; }
            var printer = ArbiterSheetPrinter.FromConfig(sheets, eventName, cfg);
            if (printer.PrintWithPreview(this, PrintOptions.ForPages(printer.PageCount)))   // pencereyle aynı kural
            {
                SetStatus($"✓ Hakem kağıdı yazıcıya gönderildi: {printer.PageCount} sayfa.", ok: true);
                Log($"Hakem kağıdı: {string.Join(", ", cats.Select(c => c.Name))} — {printer.PageCount} sayfa (ceza formu: {cfg.Penalty}, düzen: {cfg.Layout}).");
            }
            else SetStatus("Önizleme kapatıldı; hakem kağıdı basılmadı.", ok: true);
        }
        catch (Exception ex) { Fail("Hakem kağıdı", FriendlyNet(ex)); }
        finally { SetBusy(false); }
    }

    private void OpenArbiterSheets()
    {
        if (BlockedForTsfEvent("Hakem eşleştirme kağıtları")) return;
        UpdateConfigFromUi();
        ArbiterSheetsContext ctx;
        if (rbFolder.Checked)
        {
            if (GetFolderTools() is not { } folder) return;
            ctx = new ArbiterSheetsContext(EventGrouping.BaseName(folder.EventName), folder.Categories.Select(c => c.Category).ToList(),
                (c, round) => Task.FromResult(FolderArbiterSheet(folder.FileFor(c.Tnr), c, round)),
                _ => Task.FromResult(new List<ArbiterSheet>()),
                _config.ArbiterSheets, () => SaveConfig(), _outputDir);
        }
        else
        {
            var cats = ToolCategories();
            if (cats is null) return;
            var eventName = EventGrouping.BaseName(string.IsNullOrWhiteSpace(_config.Tournament.Name) ? CurrentEventName() : _config.Tournament.Name);
            ctx = new ArbiterSheetsContext(eventName, cats.Where(c => c.Tnr > 0).ToList(), LoadArbiterSheetAsync, LoadArbiterRoundsAsync,
                _config.ArbiterSheets, () => SaveConfig(), _outputDir,
                c => _arbiterMissing.GetValueOrDefault(c.Tnr, new List<int>()));
        }
        using var f = new ArbiterSheetsForm(ctx) { Icon = Icon };
        f.ShowDialog(this);
    }

    private static ArbiterSheet? FolderArbiterSheet(Parsers.TunxFile f, CategoryRef cat, int? round)
    {
        int rd = round ?? f.LastRound;
        if (rd <= 0 || rd > f.LastRound) return null;
        var t = f.ToTournament(rd);
        return t.Pairings.Any(p => !p.IsBye) ? new ArbiterSheet(cat.Name, rd, FolderToolData.RoundWhen(f, rd), t) : null;
    }

    /// <summary>Kategorinin hakem kağıdı: verilen tur (yoksa son eşlenen tur); eşleştirme yoksa null.</summary>
    private Task<ArbiterSheet?> LoadArbiterSheetAsync(CategoryRef cat, int? round)
        => LoadArbiterSheetAsync(cat, round, _rrRound);

    private async Task<ArbiterSheet?> LoadArbiterSheetAsync(CategoryRef cat, int? round, int? bergerRound)
    {
        var r = await RoundsOfAsync(cat.Tnr);
        UpdateListButtons(cat);
        int rd = round ?? PrintRound(r, bergerRound);
        if (rd <= 0) return null;
        Tournament t;
        try { t = await _online.GetPairingsAsync(cat.Tnr, rd, r.System); }
        catch (InvalidOperationException) { return null; }
        return t.Pairings.Count == 0 ? null : new ArbiterSheet(cat.Name, rd, await RoundWhenAsync(cat.Tnr, rd), t);
    }

    /// <summary>
    /// Döner (Berger) kategorinin bütün turları: eşleştirmeler baştan bellidir ve masa numaraları
    /// turdan tura değişmez, hakem kağıdı bir kerede basılabilir. Eşleştirmesi okunamayan tur atlanır ve işlem
    /// kaydına yazılır (sonraki turlar yine alınır); ağ hatası olduğu gibi bildirilir.
    /// </summary>
    private async Task<List<ArbiterSheet>> LoadArbiterRoundsAsync(CategoryRef cat)
    {
        var r = await RoundsOfAsync(cat.Tnr);
        var list = new List<ArbiterSheet>();
        var missing = new List<int>();
        for (int rd = 1; rd <= Math.Min(r.Max, MaxArbiterRounds); rd++)
        {
            var s = await LoadArbiterSheetAsync(cat, rd);
            if (s is null) missing.Add(rd);
            else list.Add(s);
        }
        _arbiterMissing[cat.Tnr] = missing;   // baskı onayında gösterilir
        if (missing.Count > 0)
            Log($"Uyarı: {cat.Name}: {string.Join(", ", missing)}. tur eşleştirmesi bulunamadı; hakem kağıdına alınmadı.");
        if (r.Max > MaxArbiterRounds)
            Log($"Uyarı: {cat.Name}: {r.Max} turun ilk {MaxArbiterRounds} turu alındı.");
        return list;
    }

    /// <summary>"Bütün turlar" yüklenirken eşleştirmesi bulunamayan turlar (kategori tnr → turlar).</summary>
    private readonly Dictionary<int, List<int>> _arbiterMissing = new();

    /// <summary>Tek seferde alınacak en çok tur (çift devreli 32 kişilik Berger = 62 tur).</summary>
    private const int MaxArbiterRounds = 62;

    /// <summary>Turun tarihi ve saati ("11.10.2026 • 10.00"); program yoksa null.</summary>
    private async Task<string?> RoundWhenAsync(int catTnr, int round)
    {
        try
        {
            if (!_scheduleCache.TryGetValue(catTnr, out var s))
                _scheduleCache[catTnr] = s = await _online.GetScheduleAsync(catTnr);
            var hit = s.FirstOrDefault(x => x.Round == round);
            if (hit.Round == 0) return null;
            var parts = new[] { hit.Date?.ToString("dd.MM.yyyy"), hit.Time }.Where(x => !string.IsNullOrWhiteSpace(x));
            var text = string.Join(" • ", parts);
            return text.Length == 0 ? null : text;
        }
        catch { return null; }
    }
}
