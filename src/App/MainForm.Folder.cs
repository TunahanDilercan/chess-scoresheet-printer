using NotasyonOtomasyonu.App.Folder;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;

namespace NotasyonOtomasyonu.App;

/// <summary>
/// Üçüncü veri kaynağı: Swiss-Manager klasörü. Seçilen yerel klasördeki bireysel İsviçre .TUNx dosyaları kategori
/// olur; dosyalar SALT OKUNUR okunur ve Swiss-Manager kaydettikçe kendiliğinden yenilenir. Dosya yazılırken ekranda son
/// sağlam tablo kalır ve o kategoride yeni baskı bekletilir; baskı başlarken tablo sabitlenir (BuildTournament anlık
/// görüntü alır), baskı sırasında gelen kayıt hazırlanan kâğıtları değiştirmez.
/// </summary>
public partial class MainForm
{
    private RadioButton rbFolder = null!;
    private GroupBox grpFolder = null!;
    private TextBox _txtFolder = null!;
    private FlowLayoutPanel _flowFolderCats = null!, _flowFolderRounds = null!;
    private Label _lblFolderCats = null!, _lblFolderRounds = null!, _lblFolderState = null!, _lblFolderTitle = null!;
    private LinkLabel _lnkFolderRename = null!;
    private Button _btnFolderDir = null!, _btnFolderPrintAll = null!;
    private bool _folderSelRemoved;           // seçili kategorinin dosyası silindi: kendiliğinden başka kategoriye geçilmez
    private CheckBox _chkFollowLast = null!;
    private SwissManagerFolder? _folder;
    private string? _folderSel;              // seçili dosyanın yolu
    private int _folderRound;                 // seçili tur (0 = son tur)
    private Tournament? _folderTournament;    // ekrandaki tablo (son sağlam okuma)
    private DateTime? _folderShownReadAt;     // ekrandaki tablonun okunduğu an (dosyanın son okumasıyla aynı olmalı)
    private bool _folderLoading;

    /// <summary>
    /// Arayüz iş parçacığının eşitleme bağlamı (pencere kurulurken oluşturulur). Klasör olayları HER ZAMAN buraya
    /// gönderilir: klasör açılırken o anki bağlam yakalanınca bazı akışlarda düz (iş parçacığı havuzuna gönderen)
    /// bağlam geliyordu; kategori listesi başka iş parçacığından kurulup düğmeler ikileniyordu.
    /// </summary>
    private WindowsFormsSynchronizationContext _uiContext = null!;
    private int _uiThreadId;

    private void InitFolderUi()
    {
        _uiThreadId = Environment.CurrentManagedThreadId;
        _uiContext = new WindowsFormsSynchronizationContext();
        // Kaynak satırı: üç seçenek sığsın diye dosya türleri grubun başlığına taşındı.
        rbFile.Text = "Dosya";
        grpFile.Text = "Dosyadan oku (JSON / CSV / XLSX)";
        rbFolder = new RadioButton
        {
            AutoSize = true,
            Text = "Swiss-Manager klasörü",
            Location = new Point(rbFile.Left + 70, rbFile.Top),
            Anchor = rbFile.Anchor,
            AccessibleName = "Swiss-Manager klasörü"
        };
        rbFolder.CheckedChanged += source_CheckedChanged;
        Controls.Add(rbFolder);
        new ToolTip().SetToolTip(rbFolder, "Swiss-Manager'ın turnuva klasöründeki .TUNx dosyalarını doğrudan okur (salt okunur). " +
                                           "Swiss-Manager kaydettikçe eşleştirmeler kendiliğinden yenilenir.");

        grpFolder = new GroupBox
        {
            Text = "Swiss-Manager klasöründen oku",
            Location = grpFile.Location,
            Size = new Size(grpFile.Width, 160),
            Anchor = grpFile.Anchor,
            Visible = false
        };
        var lblDir = new Label { AutoSize = true, Text = "1) Klasör:", Location = new Point(12, 27), Font = new Font("Segoe UI", 9.75F, FontStyle.Bold) };
        _txtFolder = new TextBox { ReadOnly = true, Location = new Point(96, 24), Size = new Size(294, 25), AccessibleName = "Swiss-Manager klasörü yolu" };
        _btnFolderDir = new Button { Text = "Klasör seç…", Location = new Point(396, 22), Size = new Size(120, 29) };
        Icons.Set(_btnFolderDir, Ico.Folder);
        _btnFolderDir.Click += (_, _) => ChooseFolder();
        // Ana turnuva: klasörün adı (değiştirilebilir) — chess-results'taki turnuva satırı gibi.
        _lblFolderTitle = new Label { AutoSize = false, AutoEllipsis = true, Text = "", Location = new Point(12, 58), Size = new Size(280, 22), Font = new Font("Segoe UI", 10.5F, FontStyle.Bold), ForeColor = ThGreenDark, AccessibleName = "Ana turnuva" };
        _lnkFolderRename = new LinkLabel { AutoSize = true, Text = "adı değiştir", Location = new Point(300, 61), LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = ThGreenDark, ActiveLinkColor = ThGreenDark, Visible = false };
        _lnkFolderRename.LinkClicked += (_, _) => RenameFolderTitle();
        _lblFolderCats = new Label { AutoSize = true, Text = "2) Kategori:", Location = new Point(12, 94), Font = new Font("Segoe UI", 9.75F, FontStyle.Bold) };
        _flowFolderCats = new FlowLayoutPanel { Location = new Point(96, 88), Size = new Size(420, 38), AutoScroll = true, WrapContents = true, AccessibleName = "Swiss-Manager kategorileri" };
        _lblFolderRounds = new Label { AutoSize = true, Text = "Tur:", Location = new Point(12, 104) };
        _flowFolderRounds = new FlowLayoutPanel { Location = new Point(96, 98), Size = new Size(290, 38), AutoScroll = true, WrapContents = true, AccessibleName = "Swiss-Manager turları" };
        _chkFollowLast = new CheckBox { AutoSize = true, Text = "Son turu izle", Location = new Point(396, 104) };
        new ToolTip().SetToolTip(_chkFollowLast, "Açıkken son tura bakıyorsanız Swiss-Manager yeni turu kaydedince liste o tura geçer. " +
                                                 "Önceki bir tura bakıyorsanız o turda kalırsınız.");
        _chkFollowLast.CheckedChanged += (_, _) =>
        {
            if (_folderLoading) return;
            _config.Online.FollowLastRound = _chkFollowLast.Checked;
            SaveConfig();
        };
        _lblFolderState = new Label { AutoSize = false, Location = new Point(12, 140), Size = new Size(504, 34), ForeColor = Color.FromArgb(90, 90, 90), Font = new Font("Segoe UI", 8.5F) };
        _btnFolderPrintAll = Icons.Set(new Button { Text = "Tüm kategorileri yazdır", AutoSize = true, Enabled = false, BackColor = Color.White }, Ico.Layers);
        StyleButton(_btnFolderPrintAll);
        _btnFolderPrintAll.Click += btnPrintAll_Click;
        grpFolder.Controls.AddRange(new Control[] { lblDir, _txtFolder, _btnFolderDir, _lblFolderTitle, _lnkFolderRename, _lblFolderCats, _flowFolderCats, _lblFolderRounds, _flowFolderRounds, _chkFollowLast, _lblFolderState, _btnFolderPrintAll });
        Controls.Add(grpFolder);
        FormClosed += (_, _) => _folder?.Dispose();
    }

    /// <summary>Kullanıcı kaynağı "Swiss-Manager klasörü" yaptı ama henüz klasör seçmedi: seçim penceresi hemen açılır.</summary>
    private void PromptFolderIfNone()
    {
        if (!Visible || _folder is not null) return;
        var dir = _config.Online.SwissManagerFolder;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) return;
        BeginInvoke(new Action(() => { if (rbFolder.Checked && _folder is null) ChooseFolder(); }));
    }

    /// <summary>Ana turnuva adı: kullanıcı değiştirdiyse o, yoksa klasörün adı ("Cumhuriyet_Kupasi" → "Cumhuriyet Kupasi").</summary>
    private string FolderMainTitle(string dir)
        => _config.Online.SwissManagerTitles.TryGetValue(Path.GetFullPath(dir), out var t) && !string.IsNullOrWhiteSpace(t)
            ? t : Pretty(new DirectoryInfo(dir).Name);

    private static string Pretty(string s) => string.Join(" ", s.Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Ana turnuva adını değiştirir (bu klasör için hatırlanır; kâğıttaki turnuva adı da olur).</summary>
    private void RenameFolderTitle()
    {
        if (_folder is null) return;
        var cur = FolderMainTitle(_folder.Dir);
        using var f = new Form
        {
            Text = "Ana turnuva adı", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(UiScale.Px(460), UiScale.Px(112)), Icon = Icon, ShowInTaskbar = false
        };
        var box = new TextBox { Text = cur, Location = new Point(UiScale.Px(12), UiScale.Px(34)), Width = UiScale.Px(436), AccessibleName = "Ana turnuva adı" };
        var hint = new Label { AutoSize = true, Text = "Notasyon kâğıtlarına basılacak turnuva adı (boş bırakılırsa klasörün adı):", Location = new Point(UiScale.Px(12), UiScale.Px(10)) };
        var ok = new Button { Text = "Kaydet", DialogResult = DialogResult.OK, Location = new Point(UiScale.Px(266), UiScale.Px(72)), Size = new Size(UiScale.Px(88), UiScale.Px(30)) };
        var cancel = new Button { Text = "Vazgeç", DialogResult = DialogResult.Cancel, Location = new Point(UiScale.Px(360), UiScale.Px(72)), Size = new Size(UiScale.Px(88), UiScale.Px(30)) };
        f.Controls.AddRange(new Control[] { hint, box, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var name = box.Text.Trim();
        var key = Path.GetFullPath(_folder.Dir);
        if (name.Length == 0 || name == Pretty(new DirectoryInfo(_folder.Dir).Name)) _config.Online.SwissManagerTitles.Remove(key);
        else _config.Online.SwissManagerTitles[key] = name;
        _config.Tournament.ManualOverride = false;   // ana turnuva adı kâğıda gitsin
        ApplyFolderTitle();
        SaveConfig();
    }

    /// <summary>Ana turnuva satırını ve (elle değiştirilmediyse) kâğıttaki turnuva adını günceller.</summary>
    private void ApplyFolderTitle()
    {
        bool has = _folder is not null;
        _lblFolderTitle.Text = has ? FolderMainTitle(_folder!.Dir) : "";
        _folderTitleTip.SetToolTip(_lblFolderTitle, _lblFolderTitle.Text);   // kısaltılmışsa tam ad
        _lnkFolderRename.Visible = has;
        PlaceFolderTitle();
        _btnFolderDir.Text = has ? "Klasör değiştir" : "Klasör seç…";
        if (has && rbFolder.Checked && !_config.Tournament.ManualOverride)   // başka kaynak açıkken onun turnuva adı korunur
        {
            _config.Tournament.Name = _lblFolderTitle.Text;
            UpdateInfoLabel();
        }
    }

    /// <summary>Ayarlardan: kayıtlı klasör ve seçenekler (kaynak "Klasör" ise klasör açılır).</summary>
    private void LoadFolderFromConfig()
    {
        _folderLoading = true;
        _chkFollowLast.Checked = _config.Online.FollowLastRound;
        _folderLoading = false;
        var dir = _config.Online.SwissManagerFolder;
        _txtFolder.Text = dir ?? "";   // klasörü UpdateSourceVisibility açar (kaynak "Klasör" ise)
    }

    private void ChooseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Swiss-Manager turnuva dosyalarının (.TUNx) bulunduğu klasörü seçin. Dosyalar yalnız okunur, değiştirilmez.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        var cur = _config.Online.SwissManagerFolder;
        if (!string.IsNullOrWhiteSpace(cur) && Directory.Exists(cur)) dlg.SelectedPath = cur;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _config.Online.SwissManagerFolder = dlg.SelectedPath;
        _config.Online.SwissManagerFile = null;
        SaveConfig();
        _ = OpenFolderAsync(dlg.SelectedPath);
    }

    /// <summary>Klasörü açar ve tarar (önceki izleme kapatılır).</summary>
    internal async Task OpenFolderAsync(string dir)
    {
        bool sameFolder = _folder is not null && string.Equals(_folder.Dir, Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase);
        _folder?.Dispose();
        _folder = null;
        _folderSel = null;
        _folderSelRemoved = false;
        _folderTournament = null;
        _txtFolder.Text = dir;
        try { _folder = new SwissManagerFolder(dir, _uiContext); }
        catch (Exception ex)
        {
            ApplyFolderTitle();
            SetFolderState("Klasör açılamadı: " + ex.Message + " (USB bellek ya da ağ klasörü bağlı mı?) Klasör değiştir ile yeniden seçebilirsiniz.", warn: true);
            RebuildFolderCategories();
            return;
        }
        if (!sameFolder && !string.Equals(_config.Online.SwissManagerFolder, dir, StringComparison.OrdinalIgnoreCase)) _config.Tournament.ManualOverride = false;
        _folder.Changed += OnFolderChanged;
        ApplyFolderTitle();
        SetFolderState("Klasör okunuyor…");
        var folder = _folder;
        await folder.RescanAsync();
        if (folder != _folder) return;   // bu arada başka klasör seçildi
        RebuildFolderCategories();
        Log($"Swiss-Manager klasörü: {dir} ({folder.Entries.Count} dosya).");
    }

    private void OnFolderChanged(object? sender, FolderChange change)
    {
        if (Environment.CurrentManagedThreadId != _uiThreadId)
        {
            _uiContext.Post(_ => OnFolderChanged(sender, change), null);   // yanlış iş parçacığı: arayüze aktar
            return;
        }
        if (_folder is not { } folder || sender != folder || IsDisposed) return;
        if (change.Rescanned && !folder.Available)
        {
            SetFolderState("Klasöre şu an erişilemiyor (USB bellek çıkarıldı ya da ağ bağlantısı koptu). Bağlantı gelince liste " +
                           "kendiliğinden yenilenir; bu sırada baskı bekletilir.", warn: true);
            if (rbFolder.Checked)
            {
                if (!_busy) btnPrint.Enabled = btnPdf.Enabled = false;
                RefreshFolderListButtons(rebuild: false);
            }
            return;
        }
        if (change.Rescanned) { RebuildFolderCategories(); return; }
        if (change.Removed)
        {
            if (string.Equals(_folderSel, change.Path, StringComparison.OrdinalIgnoreCase))
            {
                Log($"Uyarı: {Path.GetFileName(change.Path)} klasörden silindi ya da taşındı; listedeki tablo kaldırıldı.");
                _folderSel = null;
                _folderSelRemoved = true;   // kendiliğinden başka kategoriye geçme: yanlış kategori basılmasın
            }
            RebuildFolderCategories();
            return;
        }
        if (change.OldPath is not null)
        {
            if (string.Equals(_folderSel, change.OldPath, StringComparison.OrdinalIgnoreCase)) _folderSel = change.Path;   // ad değişti: seçim korunur
            else if (_folderSel is null && _folderSelRemoved && folder.RenamedTo(change.OldPath) is { } back
                     && string.Equals(_config.Online.SwissManagerFile, Path.GetFileName(change.OldPath), StringComparison.OrdinalIgnoreCase))
            { _folderSel = back; _folderSelRemoved = false; }   // önceki yeniden kurulum seçimi bırakmıştı: aynı dosya, yeni ad
            RebuildFolderCategories();
            return;
        }
        // içerik değişti (ya da değişmek üzere: bekliyor)
        if (!UpdateFolderButton(change.Path)) { RebuildFolderCategories(); return; }   // yeni dosya: düğmesi eklensin
        if (string.Equals(_folderSel, change.Path, StringComparison.OrdinalIgnoreCase)) RefreshSelectedFolderFile(resetRound: false);
        if (rbFolder.Checked) RefreshFolderListButtons(rebuild: false);
    }

    /// <summary>Kategori düğmeleri: her .TUNx bir kategori (ad dosyadaki turnuva adı; aynı adlar dosya adıyla ayrılır).</summary>
    private bool _rebuilding, _rebuildAgain;

    /// <summary>Kategori düğmelerini kurar; iç içe çağrılırsa (kurma sürerken gelen olay) iş bitince bir kez daha kurulur.</summary>
    private void RebuildFolderCategories()
    {
        if (_rebuilding) { _rebuildAgain = true; return; }
        _rebuilding = true;
        try
        {
            do { _rebuildAgain = false; RebuildFolderCategoriesCore(); } while (_rebuildAgain);
        }
        finally { _rebuilding = false; }
    }

    private void RebuildFolderCategoriesCore()
    {
        _folderLoading = true;
        _flowFolderCats.Controls.Clear();
        // Gezgin'deki gibi sayı duyarlı sıra: 8 Yaş, 10 Yaş, 12 Yaş, Açık
        var entries = (_folder?.Entries ?? Array.Empty<TunxEntry>()).OrderBy(e => FolderTitle(e), NaturalOrder.Instance).ToList();
        if (_folderSel is not null && !entries.Any(e => string.Equals(e.Path, _folderSel, StringComparison.OrdinalIgnoreCase)))
        {
            // Seçili dosya listede yok: adı değiştiyse seçim yeni ada geçer; değilse (silindi/taşındı) başka kategoriye
            // KENDİLİĞİNDEN geçilmez (olaylar arayüze gecikmeli ulaşabilir: yanlış kategori basılmasın).
            if (_folder?.RenamedTo(_folderSel) is { } renamed) _folderSel = renamed;
            else { _folderSel = null; _folderSelRemoved = true; }
        }
        var prefer = _folderSel
            ?? (_folderSelRemoved ? null
                : entries.FirstOrDefault(e => string.Equals(e.FileName, _config.Online.SwissManagerFile, StringComparison.OrdinalIgnoreCase))?.Path
                  ?? entries.FirstOrDefault()?.Path);
        foreach (var e in entries)
        {
            var rb = FolderToggle(FolderButtonText(e, entries), e.Path);
            rb.CheckedChanged += folderCategory_CheckedChanged;
            if (string.Equals(e.Path, prefer, StringComparison.OrdinalIgnoreCase)) rb.Checked = true;
            _flowFolderCats.Controls.Add(rb);
        }
        _folderLoading = false;
        _folderSel = entries.Any(e => string.Equals(e.Path, prefer, StringComparison.OrdinalIgnoreCase)) ? prefer : null;
        if (entries.Count > 0 && _folderSel is null && _folderSelRemoved)
        {
            _flowFolderRounds.Controls.Clear();
            _folderTournament = null;
            if (rbFolder.Checked) ShowPairings(null);
            SetFolderState("Seçili kategorinin dosyası klasörden silindi ya da taşındı. Devam etmek için bir kategori seçin.", warn: true);
        }
        else if (entries.Count == 0)
        {
            _flowFolderRounds.Controls.Clear();
            _folderTournament = null;
            if (rbFolder.Checked) ShowPairings(null);
            SetFolderState(_folder is null ? "Swiss-Manager turnuva klasörünü seçin." : "Bu klasörde bireysel turnuva dosyası (.TUNx) yok.", warn: _folder is not null);
        }
        else RefreshSelectedFolderFile(resetRound: false);
        if (rbFolder.Checked) RefreshFolderListButtons(rebuild: true);
        RelayoutLeft();
    }

    /// <summary>Kategori düğmesi: Swiss-Manager'daki kategori adı kısa hâliyle ("A Kategorisi" → "A"); yoksa turnuva ya da dosya adı.</summary>
    private static string FolderTitle(TunxEntry e)
        => e.File?.Category is { Length: > 0 } c ? EventGrouping.ShortCategory(c) : FileTitle(e.Path);

    /// <summary>Kategori adı dosyada yoksa dosya adı: "acik_kategori_1552774.TUNX" → "acik kategori" (sondaki chess-results no atılır).</summary>
    private static string FileTitle(string path)
    {
        var words = Pretty(Path.GetFileNameWithoutExtension(path)).Split(' ').ToList();
        if (words.Count > 1 && words[^1].Length >= 6 && words[^1].All(char.IsDigit)) words.RemoveAt(words.Count - 1);
        return string.Join(" ", words);
    }

    private static string FolderButtonText(TunxEntry e, IReadOnlyList<TunxEntry> all)
    {
        var title = FolderTitle(e);
        if (all.Count(x => FolderTitle(x) == title) > 1) title += $" ({Path.GetFileNameWithoutExtension(e.Path)})";
        var mark = e.Pending ? "⟳ " : e.Error is not null ? "⚠ " : "";
        var round = e.File is { LastRound: > 0 } f ? $" · T{f.LastRound}" : " · —";   // chess-results kısayolu gibi: son eşli tur
        return mark + title + round;
    }

    /// <summary>Tek kategorinin düğmesini günceller (öbür kategoriler ve seçim yerinde kalır). false = düğmesi yok (yeni dosya).</summary>
    private bool UpdateFolderButton(string path)
    {
        var entries = _folder?.Entries ?? Array.Empty<TunxEntry>();
        var e = entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        var rb = _flowFolderCats.Controls.OfType<RadioButton>().FirstOrDefault(r => string.Equals(r.Tag as string, path, StringComparison.OrdinalIgnoreCase));
        if (e is null || rb is null) return false;
        var text = FolderButtonText(e, entries);
        if (rb.Text != text) { rb.Text = text; RelayoutLeft(); }
        return true;
    }

    /// <summary>
    /// Klasör kategori/tur düğmesi: Windows radyo düğmesinin "odak alınca kendini seç" davranışı kapalı. Düğmeler
    /// yeniden kurulurken (dosya kaydı, ad değişikliği) odak kayınca seçim başka kategoriye geçiyordu. Seçim yalnız
    /// tıklama, Boşluk/Enter ya da program tarafından değişir; diğer düğmelerin işareti burada kaldırılır.
    /// </summary>
    private static RadioButton FolderToggle(string text, object tag)
    {
        var rb = MakeToggle(text, tag);
        rb.AutoCheck = false;
        rb.Click += (_, _) => rb.Checked = true;
        rb.CheckedChanged += (_, _) =>
        {
            if (!rb.Checked || rb.Parent is null) return;
            foreach (var other in rb.Parent.Controls.OfType<RadioButton>())
                if (!ReferenceEquals(other, rb) && other.Checked) other.Checked = false;
        };
        return rb;
    }

    private void folderCategory_CheckedChanged(object? sender, EventArgs e)
    {
        if (_folderLoading || sender is not RadioButton { Checked: true, Tag: string path }) return;
        _folderSel = path;
        _folderSelRemoved = false;
        _folderRound = 0;
        _config.Online.SwissManagerFile = Path.GetFileName(path);   // klasör yeniden açılınca bu kategori seçili gelir
        SaveConfig();
        RefreshSelectedFolderFile(resetRound: true);
        UpdateFolderBulkButton();
    }

    private void folderRound_CheckedChanged(object? sender, EventArgs e)
    {
        if (_folderLoading || sender is not RadioButton { Checked: true, Tag: int r }) return;
        _folderRound = r;
        ShowFolderRound();
        UpdateFolderBulkButton();
    }

    /// <summary>
    /// Seçili dosyanın tur düğmelerini kurar ve tabloyu gösterir. Dosya kaydediliyorsa (bekliyor) ekrandaki tablo
    /// olduğu gibi kalır; yeni okuma bitince güncellenir. Son tura bakan kullanıcı "Son turu izle" açıksa yeni tura geçer.
    /// </summary>
    private void RefreshSelectedFolderFile(bool resetRound)
    {
        var e = _folderSel is null ? null : _folder?.Get(_folderSel);
        if (e is null)
        {
            _flowFolderRounds.Controls.Clear();
            _folderTournament = null;
            if (rbFolder.Checked) ShowPairings(null);
            SetFolderState(_folder is null ? "Swiss-Manager turnuva klasörünü seçin." : "Kategori seçin.");
            return;
        }
        if (e.Pending && _folderTournament is not null)
        {
            UpdateFolderState(e);   // son sağlam tablo ekranda; baskı bekletilir
            return;
        }
        if (e.File is null || e.File.LastRound == 0)
        {
            _flowFolderRounds.Controls.Clear();
            _folderTournament = null;
            _folderShownReadAt = e.ReadAt;
            if (rbFolder.Checked) ShowPairings(null);
            UpdateFolderState(e);
            return;
        }
        int last = e.File.LastRound;
        int prevShownLast = _flowFolderRounds.Controls.OfType<RadioButton>().Select(r => r.Tag).OfType<int>().DefaultIfEmpty(0).Max();
        bool wasOnLast = _folderRound == 0 || _folderRound == prevShownLast;
        if (resetRound || _folderRound <= 0 || _folderRound > last || (wasOnLast && _chkFollowLast.Checked)) _folderRound = last;

        _folderLoading = true;
        _flowFolderRounds.Controls.Clear();
        for (int r = 1; r <= last; r++)
        {
            var rb = FolderToggle(r.ToString(), r);
            rb.CheckedChanged += folderRound_CheckedChanged;
            if (r == _folderRound) rb.Checked = true;
            _flowFolderRounds.Controls.Add(rb);
        }
        _folderLoading = false;
        ShowFolderRound();
        RelayoutLeft();
    }

    private void ShowFolderRound()
    {
        var e = _folderSel is null ? null : _folder?.Get(_folderSel);
        if (e?.File is null) return;
        try
        {
            var t = e.File.ToTournament(_folderRound);
            t = StampCategory(t, e.File.Category.Length > 0 ? EventGrouping.ShortCategory(e.File.Category) : null);
            _folderTournament = t;
            _folderShownReadAt = e.ReadAt;
            if (rbFolder.Checked && !_config.Tournament.ManualOverride)   // başka kaynak açıkken onun adı/tarihi değişmesin
            {
                if (e.File.DateRange is { } d) ApplyAutoDate(d);   // bugün turnuva günüyse o gün, değilse ilk gün
                ApplyFolderTitle();   // turnuva adı: ana turnuva (klasör) adı
            }
            if (rbFolder.Checked) ShowPairings(t);
        }
        catch (Parsers.ParseException ex)
        {
            _folderTournament = null;
            if (rbFolder.Checked) ShowPairings(null);
            SetFolderState(ex.Message, warn: true);
            return;
        }
        UpdateFolderState(e);
    }

    private void UpdateFolderState(TunxEntry e)
    {
        var parts = new List<string> { e.FileName };
        if (e.File is { } f) parts.Add($"{f.LastRound}/{f.PlannedRounds} tur eşli");
        if (e.ReadAt is { } at) parts.Add($"{at:HH:mm:ss}'de okundu");
        var line = string.Join(" • ", parts);
        bool warn = false;
        if (e.Pending) { line += "\nSwiss-Manager kaydediyor… yeni hâli okununca basılabilir."; warn = true; }
        else if (e.Error is not null) { line += "\n⚠ " + e.Error + (e.File is not null ? " (son sağlam okuma gösteriliyor)" : ""); warn = true; }
        else if (e.File?.Problem is { } p) { line += "\n⚠ " + p + " Sonraki turlar basılmaz."; warn = true; }
        SetFolderState(line, warn);
        if (rbFolder.Checked && !_busy) btnPrint.Enabled = btnPdf.Enabled = FolderPrintBlockReason() is null;
    }

    private void SetFolderState(string text, bool warn = false)
    {
        _lblFolderState.Text = text;
        _lblFolderState.ForeColor = warn ? Color.FromArgb(170, 90, 0) : Color.FromArgb(90, 90, 90);
    }

    /// <summary>Klasör kaynağında baskıya engel varsa nedeni (yoksa null). BuildTournament bunu baskı/PDF öncesi denetler.</summary>
    internal string? FolderPrintBlockReason()
    {
        if (!rbFolder.Checked) return null;
        if (_folder is null) return "Önce Swiss-Manager turnuva klasörünü seçin.";
        if (!_folder.Available) return "Klasöre şu an erişilemiyor (USB bellek ya da ağ bağlantısı); bağlantı gelince yeniden deneyin.";
        if (_folderSel is null) return "Kategori seçin.";
        var e = _folder.Get(_folderSel);
        if (e is null) return "Seçili turnuva dosyası klasörde yok (silinmiş ya da taşınmış).";
        if (e.Pending) return "Swiss-Manager dosyayı kaydediyor; yeni hâli okununca basılabilir (birkaç saniye).";
        if (e.File is null) return "Turnuva dosyası okunamadı: " + (e.Error ?? "bilinmeyen sorun");
        // Son kayıt okunamadı (bozuk, kilitli, erişilemez): ekrandaki tablo son SAĞLAM okumadır ama dosyanın güncel
        // hâli değildir; dosya yeniden başarıyla okunana kadar yazdır, PDF ve listeler kapalı.
        if (e.Error is not null) return "Turnuva dosyasının son hâli okunamadı (" + e.Error + "). Ekrandaki tablo son sağlam okuma; " +
                                        "dosya Swiss-Manager'da yeniden kaydedilip okununca basılabilir.";
        if (_folderTournament is null) return "Tur seçin.";
        if (_folderShownReadAt != e.ReadAt) return "Liste dosyanın son hâliyle güncelleniyor; birazdan yeniden deneyin.";
        return null;
    }

    /// <summary>Seçimlerin (işaretli masalar) kategori anahtarı: dosya yolundan kararlı, negatif (chess-results no'larıyla çakışmaz).</summary>
    private int? FolderCategoryKey() => _folderSel is { } path ? FolderKey(path) : null;

    private static int FolderKey(string path)
    {
        uint h = 2166136261;
        foreach (var ch in path.ToUpperInvariant()) { h ^= ch; h *= 16777619; }
        return -(int)(h & 0x3FFFFFFF) - 1;
    }

    private List<(CategoryRef Category, TunxEntry Entry)> FolderToolEntries()
    {
        var entries = _folder?.Entries ?? Array.Empty<TunxEntry>();
        var labels = entries.GroupBy(FolderTitle, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return entries.Select(e =>
        {
            var name = FolderTitle(e);
            if (labels[name] > 1) name += $" ({Path.GetFileNameWithoutExtension(e.Path)})";
            return (new CategoryRef(FolderKey(e.Path), name, string.Equals(e.Path, _folderSel, StringComparison.OrdinalIgnoreCase)), e);
        }).ToList();
    }

    private static bool FolderEntryReady(TunxEntry e) => e is { File: not null, Pending: false, Error: null };

    private FolderToolData? GetFolderTools()
    {
        if (_folder is not { Available: true } folder || !Directory.Exists(folder.Dir))
        {
            SetStatus("Önce erişilebilir bir Swiss-Manager turnuva klasörü seçin.", ok: false);
            return null;
        }
        var entries = FolderToolEntries();
        var ready = entries.Where(x => FolderEntryReady(x.Entry))
            .Select(x => (x.Category, x.Entry.File!)).ToList();
        if (ready.Count == 0)
        {
            SetStatus("Klasörde henüz okunabilen .TUNx dosyası yok.", ok: false);
            return null;
        }
        var skipped = entries.Where(x => !FolderEntryReady(x.Entry)).Select(x => x.Category.Name).ToList();
        if (skipped.Count > 0)
        {
            var warning = $"Henüz okunamayan kategoriler atlandı: {string.Join(", ", skipped)}.";
            SetStatus(warning, ok: false);
            Log(warning);
        }
        string name = _config.Tournament.ManualOverride && !string.IsNullOrWhiteSpace(_config.Tournament.Name)
            ? _config.Tournament.Name : FolderMainTitle(folder.Dir);
        return new FolderToolData(FolderKey(folder.Dir), name, ready, skipped.Count);
    }

    private void LayoutFolderGroup()
    {
        if (grpFolder is null || !grpFolder.Visible) return;
        PlaceFolderTitle();
        FitFlow(_flowFolderCats);
        _flowFolderRounds.Top = _flowFolderCats.Bottom + UiScale.Px(4);
        FitFlow(_flowFolderRounds);
        _lblFolderRounds.Top = _flowFolderRounds.Top + UiScale.Px(6);
        _chkFollowLast.Top = _flowFolderRounds.Top + UiScale.Px(4);
        _lblFolderState.Top = _flowFolderRounds.Bottom + UiScale.Px(4);
        _btnFolderPrintAll.Location = new Point(_lblFolderState.Left, _lblFolderState.Bottom + UiScale.Px(2));
        grpFolder.Height = _btnFolderPrintAll.Bottom + UiScale.Px(8);
    }

    /// <summary>Windows Gezgini'nin sayı duyarlı karşılaştırması ("8 Yaş" &lt; "10 Yaş").</summary>
    private sealed class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new();
        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
    }

    private readonly ToolTip _folderTitleTip = new();

    /// <summary>
    /// Ana turnuva adı kalan genişliğe sığar (uzunsa "…" ile kısalır, tam ad ipucunda); "adı değiştir" bağlantısı her
    /// zaman grubun içinde ve adın hemen sağında kalır.
    /// </summary>
    private void PlaceFolderTitle()
    {
        if (grpFolder is null) return;
        int left = _lblFolderTitle.Left, gap = UiScale.Px(8), right = grpFolder.ClientSize.Width - UiScale.Px(10);
        int link = _lnkFolderRename.PreferredWidth;
        int want = TextRenderer.MeasureText(_lblFolderTitle.Text, _lblFolderTitle.Font).Width + UiScale.Px(4);
        int room = Math.Max(UiScale.Px(60), right - left - gap - link);
        _lblFolderTitle.Size = new Size(Math.Min(want, room), _lblFolderTitle.PreferredHeight);
        _lnkFolderRename.Left = _lblFolderTitle.Right + gap;
        _lnkFolderRename.Top = _lblFolderTitle.Top + UiScale.Px(3);
    }

    /// <summary>Etkin kaynağın tablosu.</summary>
    private Tournament? CurrentSourceTournament()
        => rbOnline.Checked ? _syncedTournament : rbFolder.Checked ? _folderTournament : _fileTournament;
}
