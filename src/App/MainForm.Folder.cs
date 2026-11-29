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
    private Label _lblFolderCats = null!, _lblFolderRounds = null!, _lblFolderState = null!;
    private CheckBox _chkFollowLast = null!;
    private SwissManagerFolder? _folder;
    private string? _folderSel;              // seçili dosyanın yolu
    private int _folderRound;                 // seçili tur (0 = son tur)
    private Tournament? _folderTournament;    // ekrandaki tablo (son sağlam okuma)
    private DateTime? _folderShownReadAt;     // ekrandaki tablonun okunduğu an (dosyanın son okumasıyla aynı olmalı)
    private bool _folderLoading;

    private void InitFolderUi()
    {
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
        var lblDir = new Label { AutoSize = true, Text = "Klasör:", Location = new Point(12, 28) };
        _txtFolder = new TextBox { ReadOnly = true, Location = new Point(70, 24), Size = new Size(320, 25), AccessibleName = "Swiss-Manager klasörü yolu" };
        var btnDir = new Button { Text = "Klasör seç…", Location = new Point(396, 22), Size = new Size(120, 29) };
        Icons.Set(btnDir, Ico.Folder);
        btnDir.Click += (_, _) => ChooseFolder();
        _lblFolderCats = new Label { AutoSize = true, Text = "Kategori:", Location = new Point(12, 64), Font = new Font("Segoe UI", 9.75F, FontStyle.Bold) };
        _flowFolderCats = new FlowLayoutPanel { Location = new Point(96, 58), Size = new Size(420, 38), AutoScroll = true, WrapContents = true, AccessibleName = "Swiss-Manager kategorileri" };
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
        grpFolder.Controls.AddRange(new Control[] { lblDir, _txtFolder, btnDir, _lblFolderCats, _flowFolderCats, _lblFolderRounds, _flowFolderRounds, _chkFollowLast, _lblFolderState });
        Controls.Add(grpFolder);
        FormClosed += (_, _) => _folder?.Dispose();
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
        _folder?.Dispose();
        _folder = null;
        _folderSel = null;
        _folderTournament = null;
        _txtFolder.Text = dir;
        try { _folder = new SwissManagerFolder(dir, SynchronizationContext.Current); }
        catch (Exception ex) { SetFolderState("Klasör açılamadı: " + ex.Message, warn: true); RebuildFolderCategories(); return; }
        _folder.Changed += OnFolderChanged;
        SetFolderState("Klasör okunuyor…");
        var folder = _folder;
        await folder.RescanAsync();
        if (folder != _folder) return;   // bu arada başka klasör seçildi
        RebuildFolderCategories();
        Log($"Swiss-Manager klasörü: {dir} ({folder.Entries.Count} dosya).");
    }

    private void OnFolderChanged(object? sender, FolderChange change)
    {
        if (sender != _folder || IsDisposed) return;
        if (change.Rescanned) { RebuildFolderCategories(); return; }
        if (change.Removed)
        {
            if (string.Equals(_folderSel, change.Path, StringComparison.OrdinalIgnoreCase))
            {
                Log($"Uyarı: {Path.GetFileName(change.Path)} klasörden silindi ya da taşındı.");
                _folderSel = null;
            }
            RebuildFolderCategories();
            return;
        }
        if (change.OldPath is not null)
        {
            if (string.Equals(_folderSel, change.OldPath, StringComparison.OrdinalIgnoreCase)) _folderSel = change.Path;   // ad değişti: seçim korunur
            RebuildFolderCategories();
            return;
        }
        // içerik değişti (ya da değişmek üzere: bekliyor)
        UpdateFolderButton(change.Path);
        if (string.Equals(_folderSel, change.Path, StringComparison.OrdinalIgnoreCase)) RefreshSelectedFolderFile(resetRound: false);
        else if (_folder.Get(change.Path) is null) RebuildFolderCategories();
    }

    /// <summary>Kategori düğmeleri: her .TUNx bir kategori (ad dosyadaki turnuva adı; aynı adlar dosya adıyla ayrılır).</summary>
    private void RebuildFolderCategories()
    {
        _folderLoading = true;
        _flowFolderCats.Controls.Clear();
        var entries = _folder?.Entries ?? Array.Empty<TunxEntry>();
        var prefer = _folderSel
            ?? entries.FirstOrDefault(e => string.Equals(e.FileName, _config.Online.SwissManagerFile, StringComparison.OrdinalIgnoreCase))?.Path
            ?? entries.FirstOrDefault()?.Path;
        foreach (var e in entries)
        {
            var rb = MakeToggle(FolderButtonText(e, entries), e.Path);
            rb.CheckedChanged += folderCategory_CheckedChanged;
            if (string.Equals(e.Path, prefer, StringComparison.OrdinalIgnoreCase)) rb.Checked = true;
            _flowFolderCats.Controls.Add(rb);
        }
        _folderLoading = false;
        _folderSel = entries.Any(e => string.Equals(e.Path, prefer, StringComparison.OrdinalIgnoreCase)) ? prefer : null;
        if (entries.Count == 0)
        {
            _flowFolderRounds.Controls.Clear();
            _folderTournament = null;
            if (rbFolder.Checked) ShowPairings(null);
            SetFolderState(_folder is null ? "Swiss-Manager turnuva klasörünü seçin." : "Bu klasörde bireysel turnuva dosyası (.TUNx) yok.", warn: _folder is not null);
        }
        else RefreshSelectedFolderFile(resetRound: false);
        RelayoutLeft();
    }

    /// <summary>Kategori düğmesi: Swiss-Manager'daki kategori adı kısa hâliyle ("A Kategorisi" → "A"); yoksa turnuva ya da dosya adı.</summary>
    private static string FolderTitle(TunxEntry e)
        => e.File?.Category is { Length: > 0 } c ? EventGrouping.ShortCategory(c)
         : e.File?.Name is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(e.Path);

    private static string FolderButtonText(TunxEntry e, IReadOnlyList<TunxEntry> all)
    {
        var title = FolderTitle(e);
        if (all.Count(x => FolderTitle(x) == title) > 1) title += $" ({Path.GetFileNameWithoutExtension(e.Path)})";
        var mark = e.Pending ? "⟳ " : e.Error is not null ? "⚠ " : "";
        return mark + title;
    }

    private void UpdateFolderButton(string path)
    {
        var entries = _folder?.Entries ?? Array.Empty<TunxEntry>();
        var e = entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        var rb = _flowFolderCats.Controls.OfType<RadioButton>().FirstOrDefault(r => string.Equals(r.Tag as string, path, StringComparison.OrdinalIgnoreCase));
        if (e is null || rb is null) return;
        rb.Text = FolderButtonText(e, entries);
    }

    private void folderCategory_CheckedChanged(object? sender, EventArgs e)
    {
        if (_folderLoading || sender is not RadioButton { Checked: true, Tag: string path }) return;
        _folderSel = path;
        _folderRound = 0;
        _config.Online.SwissManagerFile = Path.GetFileName(path);
        RefreshSelectedFolderFile(resetRound: true);
    }

    private void folderRound_CheckedChanged(object? sender, EventArgs e)
    {
        if (_folderLoading || sender is not RadioButton { Checked: true, Tag: int r }) return;
        _folderRound = r;
        ShowFolderRound();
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
            var rb = MakeToggle(r.ToString(), r);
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
            if (!_config.Tournament.ManualOverride && !string.IsNullOrWhiteSpace(e.File.Name))
            {
                _config.Tournament.Name = EventGrouping.BaseName(e.File.Name);
                if (e.File.Date is { } d) ApplyAutoDate(d);
                UpdateInfoLabel();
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
        if (_folderSel is null) return "Kategori seçin.";
        var e = _folder.Get(_folderSel);
        if (e is null) return "Seçili turnuva dosyası klasörde yok (silinmiş ya da taşınmış).";
        if (e.Pending) return "Swiss-Manager dosyayı kaydediyor; yeni hâli okununca basılabilir (birkaç saniye).";
        if (e.File is null) return "Turnuva dosyası okunamadı: " + (e.Error ?? "bilinmeyen sorun");
        if (_folderTournament is null) return "Tur seçin.";
        if (_folderShownReadAt != e.ReadAt) return "Liste dosyanın son hâliyle güncelleniyor; birazdan yeniden deneyin.";
        return null;
    }

    /// <summary>Seçimlerin (işaretli masalar) kategori anahtarı: dosya yolundan kararlı, negatif (chess-results no'larıyla çakışmaz).</summary>
    private int? FolderCategoryKey()
    {
        if (_folderSel is null) return null;
        uint h = 2166136261;
        foreach (var ch in _folderSel.ToUpperInvariant()) { h ^= ch; h *= 16777619; }
        return -(int)(h & 0x3FFFFFFF) - 1;
    }

    private void LayoutFolderGroup()
    {
        if (grpFolder is null || !grpFolder.Visible) return;
        FitFlow(_flowFolderCats);
        _flowFolderRounds.Top = _flowFolderCats.Bottom + UiScale.Px(4);
        FitFlow(_flowFolderRounds);
        _lblFolderRounds.Top = _flowFolderRounds.Top + UiScale.Px(6);
        _chkFollowLast.Top = _flowFolderRounds.Top + UiScale.Px(4);
        _lblFolderState.Top = _flowFolderRounds.Bottom + UiScale.Px(4);
        grpFolder.Height = _lblFolderState.Bottom + UiScale.Px(8);
    }

    /// <summary>Etkin kaynağın tablosu.</summary>
    private Tournament? CurrentSourceTournament()
        => rbOnline.Checked ? _syncedTournament : rbFolder.Checked ? _folderTournament : _fileTournament;
}
