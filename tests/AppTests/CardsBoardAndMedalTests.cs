using System.Reflection;
using NotasyonOtomasyonu.App.Cards;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Masa kartları penceresi: numaralı masa kartları, ek salon levhaları ve madalya etiketleri sekmesi.</summary>
public class CardsBoardAndMedalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "csp-boards-" + Guid.NewGuid().ToString("N"));
    public CardsBoardAndMedalTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static void Sta(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception("test başarısız", error);
    }

    /// <summary>12 Yaş: 7 masa, 14 Yaş: 5 masa, 10 Yaş Kız: 3 masa.</summary>
    private CardsForm Open(AppConfig cfg, Action? save = null)
    {
        var cats = new[] { new CategoryRef(1, "12 Yaş", true), new CategoryRef(2, "14 Yaş", false), new CategoryRef(3, "10 Yaş Kız", false) };
        var boards = new Dictionary<int, int> { [1] = 7, [2] = 5, [3] = 3 };
        var f = new CardsForm(new CardsContext("Isparta Şampiyona Hazırlık-1 Satranç Turnuvası", cats,
                                               c => Task.FromResult((boards[c.Tnr], "deneme")), cfg, save ?? (() => { }), _dir, _dir))
        {
            StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ShowInTaskbar = false
        };
        f.Show();
        for (int i = 0; i < 5; i++) Application.DoEvents();
        return f;
    }

    private static T Find<T>(Control root, Func<T, bool>? where = null) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t && (where is null || where(t))) return t;
            try { return Find(c, where); } catch (InvalidOperationException) { }
        }
        throw new InvalidOperationException(typeof(T).Name + " bulunamadı");
    }

    private static List<CardSpec> Selected(CardsForm f) =>
        ((IEnumerable<CardSpec>)typeof(CardsForm).GetMethod("Selected", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f, null)!).ToList();

    private static DataGridViewRow BoardRow(DataGridView grid)
        => grid.Rows.Cast<DataGridViewRow>().Single(r => (r.Cells["Kategori"].Value as string ?? "").StartsWith("NUMARALI MASA"));

    [Fact]
    public void BoardCards_CountComesFromAllCategories_AndPrintMasa1ToN()
    {
        Sta(() =>
        {
            var cfg = new AppConfig();
            using var f = Open(cfg);
            var grid = Find<DataGridView>(f);
            var row = BoardRow(grid);
            Assert.Equal("15", row.Cells["Masa"].Value);           // 7 + 5 + 3
            Assert.Equal("15", row.Cells["Adet"].Value);
            Assert.DoesNotContain(Selected(f), s => s.Kind == CardKind.Board);   // varsayılan: basılmaz

            row.Cells["Bas"].Value = true;
            var boards = Selected(f).Where(s => s.Kind == CardKind.Board).ToList();
            Assert.Equal(Enumerable.Range(1, 15).Select(n => "MASA " + n), boards.Select(b => b.Category));
            Assert.All(boards, b => Assert.Equal(1, b.Copies));
            Assert.True(cfg.Cards.BoardPrint);                    // seçim hatırlanır

            // tek kategori seçilince o kategorinin masası
            var src = (DataGridViewComboBoxCell)row.Cells["Ok"];
            Assert.Contains("14 Yaş (5)", src.Items.Cast<string>());
            row.Cells["Ok"].Value = "14 Yaş (5)";
            Assert.Equal("5", row.Cells["Adet"].Value);
            Assert.Equal(5, Selected(f).Count(s => s.Kind == CardKind.Board));

            // elle adet
            row.Cells["Adet"].Value = "9";
            Assert.Equal("MASA 9", Selected(f).Last(s => s.Kind == CardKind.Board).Category);
        });
    }

    [Fact]
    public void BoardCards_PrintWithPosterAndBigNumbers()
    {
        var cards = Enumerable.Range(1, 12).Select(n => new CardSpec(CardsForm.BoardText(n), CardSigns.Ink, 1, CardKind.Board)).ToList();
        using var p = new CardPrinter(cards, null, "Isparta Şampiyona Hazırlık-1");
        Assert.Equal(12, p.PageCount);
        Assert.NotEqual(p.PageKey(0), p.PageKey(11));
        var layout = CardLayout.For(true, null, false, CardBranding.None, "Isparta", null);
        float boardPt = CardPrinter.CommonBandPt(layout, cards.Select(c => c.Category), null);
        float signPt = CardPrinter.CommonSignPt(layout, new[] { "EŞLEŞTİRME / SONUÇ PANOSU", "MASA 12" }, null);
        Assert.True(boardPt > signPt, "masa numarası uzun levha yazısından büyük basılmalı");
    }

    [Fact]
    public void ExtraSigns_AreListedButNotPrintedUntilChecked_AndOldListsGetThemOnce()
    {
        // 1.7.10'da kaydedilmiş ayar: 6 levha, SignSet 2
        var cfg = new AppConfig();
        cfg.Cards.Signs = SignCardConfig.DefaultTexts.Select(t => new SignCardConfig { Text = t }).ToList();
        cfg.Cards.SignSet = 2;
        Assert.True(cfg.Cards.UpgradeSigns());
        Assert.Equal(12, cfg.Cards.Signs.Count);
        Assert.Equal(SignCardConfig.NoArrow, cfg.Cards.Signs.Single(s => s.Text == "SESSİZ OLUNUZ").Arrow);
        Assert.Equal("Right", cfg.Cards.Signs.Single(s => s.Text == "VELİ BEKLEME ALANI").Arrow);
        Assert.All(cfg.Cards.Signs.Skip(6), s => Assert.False(s.Print));
        Assert.False(cfg.Cards.UpgradeSigns());   // ikinci kez eklenmez
        Assert.Contains(cfg.Cards.Signs, s => s.Text == "WC");   // korunanlar
        Assert.Contains(cfg.Cards.Signs, s => s.Text == "İNCELEME MASASI");
    }

    // ================= Madalya etiketleri =================

    private static MedalPanel Medals(CardsForm f) => Find<MedalPanel>(f);

    private static MedalSheetPlan Plan(MedalPanel p) =>
        (MedalSheetPlan)typeof(MedalPanel).GetField("_plan", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(p)!;

    [Fact]
    public void MedalTab_IsInsideTheCardsWindow_AndBuildsLabelsPerCategory()
    {
        Sta(() =>
        {
            var cfg = new AppConfig();
            using var f = Open(cfg);
            var tabs = Find<TabControl>(f);
            Assert.Equal(2, tabs.TabPages.Count);
            f.ShowMedals();
            Application.DoEvents();
            var panel = Medals(f);
            var plan = Plan(panel);
            // 3 kategori × ilk 3 (kız kategorisinde kız derecesi yok)
            Assert.Equal(9, plan.Labels.Count);
            Assert.All(plan.Labels, l => Assert.Equal("ISPARTA ŞAMPİYONA HAZIRLIK-1", l.Event));
            Assert.Equal("12 YAŞ · BİRİNCİSİ", plan.At(0)!.BottomText);

            // yönergedeki kural: ilk 3 + kızlardan ilk 2 + en iyi kadın sporcu
            panel.ApplyRule(new AwardRule(3, 2, new[] { "EN İYİ KADIN SPORCU" }));
            Assert.Equal(3 * 4 + 2 * 2, plan.Labels.Count);
            Assert.Contains(plan.Labels, l => l.Category == "14 YAŞ" && l.Rank == "KIZLAR İKİNCİSİ");
            Assert.DoesNotContain(plan.Labels, l => l.Category == "10 YAŞ KIZ" && l.Rank.StartsWith("KIZLAR"));
            Assert.Equal(3, cfg.Cards.Medals.Categories.Count);
            Assert.Equal(2, cfg.Cards.Medals.Defaults.Girls);
        });
    }

    [Fact]
    public void MedalTab_UsedSlotsAndDragging_AreKept()
    {
        Sta(() =>
        {
            var cfg = new AppConfig();
            int saves = 0;
            using (var f = Open(cfg, () => saves++))
            {
                f.ShowMedals();
                Application.DoEvents();
                var view = Find<MedalSheetView>(f);
                var plan = Plan(Medals(f));
                // üstteki 4 etiket önceki turnuvada kullanılmış
                for (int s = 0; s < 4; s++) view.ToggleUsed(s);
                Assert.Equal(new[] { 0, 1, 2, 3 }, cfg.Cards.Medals.UsedSlots);
                Assert.Equal(4, plan.OnSheet(0).First().Slot);
                Assert.False(view.MoveLabel(4, 2));                 // kullanılmış yuvaya bırakılmaz
                Assert.True(view.MoveLabel(4, 23));                 // son yuvaya sürükle
                Assert.Equal("12 YAŞ · BİRİNCİSİ", plan.At(23)!.BottomText);
            }
            Assert.True(saves > 0);
            // yeniden açılınca kullanılmış yuvalar hatırlanır
            using var g = Open(cfg);
            var plan2 = Plan(Medals(g));
            Assert.True(plan2.IsUsed(0) && plan2.IsUsed(3));
            Assert.Equal(4, plan2.OnSheet(0).First().Slot);
        });
    }

    [Fact]
    public void MedalTab_EditedEventAndCategoryTexts_AreRemembered()
    {
        Sta(() =>
        {
            var cfg = new AppConfig();
            using (var f = Open(cfg))
            {
                f.ShowMedals();
                Application.DoEvents();
                var panel = Medals(f);
                Find<TextBox>(panel, t => t.AccessibleName == "Üst yaydaki turnuva adı").Text = "ISPARTA HAZIRLIK-1";
                var grid = Find<DataGridView>(panel, g => g.AccessibleName == "Madalya kategorileri");
                grid.Rows[0].Cells["Kategori"].Value = "12 Y";
                var plan = Plan(panel);
                Assert.Equal("ISPARTA HAZIRLIK-1", plan.At(0)!.Event);
                Assert.Equal("12 Y · BİRİNCİSİ", plan.At(0)!.BottomText);
            }
            using (var g = Open(cfg))
            {
                var plan = Plan(Medals(g));
                Assert.Equal("ISPARTA HAZIRLIK-1", plan.At(0)!.Event);
                Assert.Equal("12 Y · BİRİNCİSİ", plan.At(0)!.BottomText);
            }
            // başka turnuvada elle yazılan turnuva adı kullanılmaz
            var cats = new[] { new CategoryRef(9, "12 Yaş", false) };
            using var other = new CardsForm(new CardsContext("Burdur Kış Satranç Turnuvası", cats, _ => Task.FromResult((4, "x")), cfg, () => { }, _dir, _dir))
            { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ShowInTaskbar = false };
            other.Show();
            Application.DoEvents();
            var p3 = Plan(Medals(other));
            Assert.Equal("BURDUR KIŞ", p3.At(0)!.Event);
            Assert.Equal("12 Y · BİRİNCİSİ", p3.At(0)!.BottomText);   // kategori kısaltması kategori adıyla hatırlanır
        });
    }

    [Fact]
    public async Task MedalPdf_HasOneA4PagePerSheet()
    {
        var plan = new MedalSheetPlan();
        plan.SetUsed(new[] { 0, 1 });
        plan.SetLabels(Enumerable.Range(1, 30).Select(i => new MedalLabel("E", "K" + i, "BİRİNCİSİ")).ToList());   // 22 + 8
        var p = new MedalPrinter(plan, MedalConfig.Ring, MedalRender.DefaultFont, 0, 0);
        Assert.Equal(2, p.PageCount);
        var path = Path.Combine(_dir, "madalya.pdf");
        await NotasyonOtomasyonu.App.Overlay.PagedOutput.SavePdfAsync(p, path, null, CancellationToken.None);
        var pdf = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page[^s]").Count);
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+595(\.\d+)?\s+841(\.\d+)?|/MediaBox\s*\[\s*0\s+0\s+595(\.\d+)?\s+842", pdf);
    }

    [Fact]
    public void MedalPrint_ContainsOnlyText_AndAlignmentPageUsesOffset()
    {
        var plan = new MedalSheetPlan();
        plan.SetLabels(MedalAwards.ForCategory("E", "12 YAŞ", false, AwardRule.Default));
        var p = new MedalPrinter(plan, MedalConfig.Ring, MedalRender.DefaultFont, 0.5, -1);
        Assert.Equal(1, p.PageCount);
        Assert.False(p.Landscape);
        Assert.Equal(3, p.LabelCount);
        var a = MedalPrinter.Alignment(0.5, -1);
        Assert.Equal(1, a.PageCount);
        Assert.Contains("hizalama", a.DocumentName, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(MedalRender.Guide);   // ekran kılavuzu gömülü
    }
}
