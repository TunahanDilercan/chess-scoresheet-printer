using System.Reflection;
using NotasyonOtomasyonu.App;
using NotasyonOtomasyonu.App.Folder;
using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Ana ekrandaki "Swiss-Manager klasörü" kaynağı (sentetik .TUNx dosyalarıyla): kategori ve tur seçimi, hızlı
/// kategori geçişi, kayıttan sonra tur takibi, dosya kaydedilirken baskının bekletilmesi, baskı anında tablonun
/// sabitlenmesi, dosya silme ve yeniden adlandırma.
/// </summary>
[Collection("TunxFolder")]
public sealed class FolderSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "csp-folder-ui-" + Guid.NewGuid().ToString("N"));
    public FolderSourceTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly (ushort, ushort, ushort)[] Two = TunxSamples.Three.Take(7).ToArray();

    private static void OnSta(Action<MainForm> body, string? configDir = null)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
            Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", configDir ?? Path.Combine(AppContext.BaseDirectory, "folder-ui-config", Guid.NewGuid().ToString("N")));
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                AppPaths.Init(AppContext.BaseDirectory);
                using var app = new MainForm();
                body(app);
            }
            catch (Exception ex) { error = ex; }
            finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", prior); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(40)), "STA test süresi doldu");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static FieldInfo Info(string name) => typeof(MainForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static T F<T>(MainForm app, string name) => (T)Info(name).GetValue(app)!;
    private static object? Call(MainForm app, string name, params object?[] args)
        => typeof(MainForm).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, args);

    private static void Pump(Func<bool> until, int ms = 6000, string what = "")
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!until())
        {
            if (sw.ElapsedMilliseconds > ms) throw new Xunit.Sdk.XunitException("Süre doldu: " + what);
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void Open(MainForm app, string dir)
    {
        F<RadioButton>(app, "rbFolder").Checked = true;
        var task = (Task)Call(app, "OpenFolderAsync", dir)!;
        Pump(() => task.IsCompleted, what: "klasör taranması");
        task.GetAwaiter().GetResult();
        Pump(() => F<FlowLayoutPanel>(app, "_flowFolderCats").Controls.Count > 0, what: "kategori düğmeleri");
    }

    private static List<RadioButton> Cats(MainForm app) => F<FlowLayoutPanel>(app, "_flowFolderCats").Controls.OfType<RadioButton>().ToList();
    private static List<RadioButton> Rounds(MainForm app) => F<FlowLayoutPanel>(app, "_flowFolderRounds").Controls.OfType<RadioButton>().ToList();
    private static Tournament? Grid(MainForm app) => F<Tournament?>(app, "_gridTournament");
    private static string? Blocked(MainForm app) => (string?)Call(app, "FolderPrintBlockReason");
    private static SwissManagerFolder Folder(MainForm app) => F<SwissManagerFolder>(app, "_folder");

    private string Put(string name, byte[] data) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, data); return p; }

    [Fact]
    public void Categories_Rounds_AndPairings_FromTheFolder()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, name: "Deneme Turnuvası", category: "A Kategorisi"));
        Put("b.TUNX", TunxSamples.Build(6, Two, name: "Deneme Turnuvası", category: "B Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Assert.Equal(new[] { "A · T3", "B · T2" }, Cats(app).Select(c => c.Text));   // chess-results kısayolu gibi
            Assert.Equal(3, Rounds(app).Count);
            Assert.Equal(3, Grid(app)!.RoundNo);                 // varsayılan: son eşli tur
            Assert.Null(Blocked(app));
            var t = (Tournament)Call(app, "BuildTournament")!;   // baskı/PDF'in kullandığı veri
            Assert.Equal(3, t.RoundNo);
            Assert.All(t.Pairings, p => Assert.Equal("A", p.Category));
            Rounds(app)[0].Checked = true;
            Assert.Equal(1, Grid(app)!.RoundNo);
            Assert.Equal(3, Grid(app)!.Pairings.Count);
        });
    }

    [Fact]
    public void FastCategorySwitching_ShowsTheLastSelected()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, name: "Deneme Turnuvası", category: "A Kategorisi"));
        Put("b.TUNX", TunxSamples.Build(6, Two, name: "Deneme Turnuvası", category: "B Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            for (int i = 0; i < 10; i++) { Cats(app)[1].Checked = true; Cats(app)[0].Checked = true; }
            Cats(app)[1].Checked = true;
            Assert.All(Grid(app)!.Pairings, p => Assert.Equal("B", p.Category));
            Assert.Equal(2, Grid(app)!.RoundNo);
            Assert.Equal(2, Rounds(app).Count);
            Assert.All(((Tournament)Call(app, "BuildTournament")!).Pairings, p => Assert.Equal("B", p.Category));
        });
    }

    [Fact]
    public void Saving_NewRound_FollowsWhenOnLastRound_StaysWhenOnOlderRound()
    {
        var a = Put("a.TUNX", TunxSamples.Build(6, Two, name: "Deneme A Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Assert.Equal(2, Grid(app)!.RoundNo);
            File.WriteAllBytes(a, TunxSamples.Build(6, TunxSamples.Three, name: "Deneme A Kategorisi"));   // 3. tur eşlendi
            Pump(() => Grid(app)?.RoundNo == 3, what: "son tura geçiş");
            Assert.Equal(3, Rounds(app).Count);

            Rounds(app)[0].Checked = true;   // kullanıcı 1. tura bakıyor
            File.WriteAllBytes(a, TunxSamples.Build(6, TunxSamples.Three, name: "Deneme A Kategorisi", date: 20261129));
            var folder = Folder(app);
            Pump(() => folder.Get(a) is { Pending: false, File.Date: "29.11.2026" } && Blocked(app) is null, what: "yeniden okuma");
            Assert.Equal(1, Grid(app)!.RoundNo);   // aynı turda kaldı
        });
    }

    [Fact]
    public void WhileSwissManagerSaves_PrintWaits_ShowsLastGoodTable_AndPrintSnapshotIsFixed()
    {
        var a = Put("a.TUNX", TunxSamples.Build(6, Two, name: "Deneme A Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            var printed = (Tournament)Call(app, "BuildTournament")!;   // baskı başladı: bu veri sabit
            var shown = Grid(app);

            var folder = Folder(app);
            File.WriteAllBytes(a, TunxSamples.Build(6, TunxSamples.Three, name: "Deneme A Kategorisi"));
            folder.Touch(a);   // değişiklik bildirimi (izleyicinin yaptığı)
            Pump(() => Blocked(app) is not null, what: "bekletme");
            Assert.Contains("kaydediyor", Blocked(app));
            var ex = Assert.ThrowsAny<TargetInvocationException>(() => Call(app, "BuildTournament"));
            Assert.Contains("kaydediyor", ex.InnerException!.Message);
            Assert.Same(shown, Grid(app));   // ekranda son sağlam tablo

            Pump(() => Blocked(app) is null && Grid(app)?.RoundNo == 3, what: "yeni hâl");
            Assert.Equal(2, printed.RoundNo);                 // baskıya giden veri değişmedi
            Assert.Equal(3, Rounds(app).Count);
        });
    }

    [Fact]
    public void DeletedFile_BlocksPrint_RenamedFile_KeepsSelection()
    {
        var a = Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        var b = Put("b.TUNX", TunxSamples.Build(6, Two, category: "B Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Cats(app)[1].Checked = true;   // B
            var renamed = Path.Combine(_dir, "b_yeni.TUNX");
            File.Move(b, renamed);
            Pump(() => Cats(app).Any(c => (string)c.Tag! == renamed) && Blocked(app) is null, what: "yeniden adlandırma");
            Assert.All(Grid(app)!.Pairings, p => Assert.Equal("B", p.Category));
            Assert.True(Cats(app).Single(c => (string)c.Tag! == renamed).Checked);

            File.Delete(renamed);
            Pump(() => Cats(app).Count == 1, what: "silme");
            Assert.DoesNotContain(Grid(app)?.Pairings ?? new List<Pairing>(), p => p.Category == "B");   // silinen dosyanın tablosu kalmadı
            Assert.Equal(a, (string)Cats(app)[0].Tag!);
        });
    }

    private static string Title(MainForm app) => F<Label>(app, "_lblFolderTitle").Text;
    private static AppConfig Cfg(MainForm app) => F<AppConfig>(app, "_config");

    [Fact]
    public void MainTitle_IsFolderName_Renamable_PrintedAsTournamentName()
    {
        var cup = Path.Combine(_dir, "Cumhuriyet_Kupasi");
        Directory.CreateDirectory(cup);
        File.WriteAllBytes(Path.Combine(cup, "8_yas.TUNX"), TunxSamples.Build(6, TunxSamples.Three, name: "Dosyadaki Ad", category: "8 Yaş"));
        OnSta(app =>
        {
            Open(app, cup);
            Assert.Equal("Cumhuriyet Kupasi", Title(app));
            Assert.Equal("Cumhuriyet Kupasi", ((Tournament)Call(app, "BuildTournament")!).Name);   // kâğıttaki turnuva adı
            Assert.Equal("Klasör değiştir", F<Button>(app, "_btnFolderDir").Text);
            Cfg(app).Online.SwissManagerTitles[Path.GetFullPath(cup)] = "Cumhuriyet Kupası 2026";
            Call(app, "ApplyFolderTitle");
            Assert.Equal("Cumhuriyet Kupası 2026", Title(app));
            Assert.Equal("Cumhuriyet Kupası 2026", ((Tournament)Call(app, "BuildTournament")!).Name);
        });
    }

    [Fact]
    public void SavingAnotherCategory_UpdatesOnlyItsButton_SelectionStays()
    {
        Put("8_yas.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "8 Yaş"));
        var acik = Put("acik.TUNX", TunxSamples.Build(6, Two, category: "Açık Kategori"));
        OnSta(app =>
        {
            Open(app, _dir);
            Assert.Equal(new[] { "8 Yaş · T3", "Açık · T2" }, Cats(app).Select(c => c.Text));
            Cats(app)[0].Checked = true;                // 8 Yaş'a bakılıyor
            Rounds(app)[1].Checked = true;              // 2. tur
            File.WriteAllBytes(acik, TunxSamples.Build(6, TunxSamples.Three, category: "Açık Kategori"));   // Açık'ta 3. tur kaydedildi
            Pump(() => Cats(app)[1].Text == "Açık · T3", what: "Açık · T3");
            Assert.True(Cats(app)[0].Checked);          // seçim yerinde
            Assert.Equal(2, Grid(app)!.RoundNo);
            Assert.All(Grid(app)!.Pairings, p => Assert.Equal("8 Yaş", p.Category));
        });
    }

    [Fact]
    public void NewFileInFolder_GetsAButton()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Assert.Single(Cats(app));
            Put("b.TUNX", TunxSamples.Build(6, Two, category: "B Kategorisi"));
            Pump(() => Cats(app).Count == 2 && Cats(app)[1].Text == "B · T2", what: "yeni kategori düğmesi (okunuyor → B · T2)");
            Assert.Equal("B · T2", Cats(app)[1].Text);
            Assert.True(Cats(app)[0].Checked);   // seçim değişmedi
        });
    }

    [Fact]
    public void SelectedFileDeleted_DoesNotJumpToAnotherCategory()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        var b = Put("b.TUNX", TunxSamples.Build(6, Two, category: "B Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Cats(app)[1].Checked = true;
            File.Delete(b);
            Pump(() => Cats(app).Count == 1, what: "silme");
            Assert.False(Cats(app)[0].Checked);          // A kendiliğinden seçilmedi
            Assert.Null(Grid(app));
            Assert.Equal("Kategori seçin.", Blocked(app));
            Cats(app)[0].Checked = true;
            Assert.Null(Blocked(app));
        });
    }

    [Fact]
    public void FolderAndCategory_AreRememberedAfterRestart()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        Put("b.TUNX", TunxSamples.Build(6, Two, category: "B Kategorisi"));
        var cfg = Path.Combine(AppContext.BaseDirectory, "folder-ui-config", Guid.NewGuid().ToString("N"));
        OnSta(app =>
        {
            Open(app, _dir);
            Cfg(app).Online.SwissManagerFolder = _dir;   // klasör seçme penceresinin yaptığı
            Cats(app)[1].Checked = true;                 // B
            Call(app, "UpdateConfigFromUi");
            Call(app, "SaveConfig");
        }, cfg);
        OnSta(app =>
        {
            Assert.True(F<RadioButton>(app, "rbFolder").Checked);
            Pump(() => Cats(app).Count == 2 && Grid(app) is not null, what: "açılışta klasör");
            Assert.True(Cats(app)[1].Checked);
            Assert.All(Grid(app)!.Pairings, p => Assert.Equal("B", p.Category));
        }, cfg);
    }

    [Fact]
    public void SelectedFile_SavedByDeleteAndRecreate_KeepsSelection()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        var b = Put("b.TUNX", TunxSamples.Build(6, Two, category: "B Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            Cats(app)[1].Checked = true;
            File.Delete(b);
            Thread.Sleep(100);
            File.WriteAllBytes(b, TunxSamples.Build(6, TunxSamples.Three, category: "B Kategorisi"));
            Pump(() => Cats(app).Count == 2 && Cats(app)[1].Text == "B · T3" && Blocked(app) is null, what: "kayıt sonrası");
            Assert.True(Cats(app)[1].Checked);
            Assert.All(Grid(app)!.Pairings, p => Assert.Equal("B", p.Category));
        });
    }

    [Fact]
    public void ListShortcut_UsesTheTableRound_NotTheFileSpinner()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            F<NumericUpDown>(app, "numRound").Value = 1;   // dosya kaynağının tur kutusu
            Assert.Equal(3, ((Tournament)Call(app, "GridListTournament")!).RoundNo);
        });
    }

    [Fact]
    public void FolderUnavailable_BlocksPrint()
    {
        Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        OnSta(app =>
        {
            Open(app, _dir);
            var away = _dir + "-cikarildi";
            Directory.Move(_dir, away);
            try
            {
                Folder(app).PollOnce();
                Pump(() => Blocked(app) is { } b && b.Contains("erişilemiyor"), what: "erişim yok");
                Assert.NotNull(Grid(app));   // son tablo ekranda
            }
            finally { Directory.Move(away, _dir); }
            Folder(app).PollOnce();
            Pump(() => Blocked(app) is null, what: "erişim geri geldi");
        });
    }

    [Fact]
    public void UnreadableSave_KeepsLastGoodTable_PrintStaysBlocked_UntilAValidSave()
    {
        var a = Put("a.TUNX", TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi"));
        var old = SwissManagerFolder.RetryDelays;
        SwissManagerFolder.RetryDelays = new[] { TimeSpan.FromMilliseconds(50) };
        try
        {
            OnSta(app =>
            {
                Open(app, _dir);
                var good = Grid(app);
                Assert.Null(Blocked(app));
                var full = TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi", date: 20261129);
                File.WriteAllBytes(a, full[..(full.Length / 2)]);          // bozuk kayıt
                Folder(app).Touch(a);
                Pump(() => Folder(app).Get(a) is { Pending: false, Error: not null } && Blocked(app) is { } b && b.Contains("okunamadı"), what: "bozuk kayıt engeli");
                Assert.Same(good, Grid(app));                               // son sağlam tablo ekranda
                Assert.Contains("okunamadı", Assert.ThrowsAny<TargetInvocationException>(() => Call(app, "BuildTournament")).InnerException!.Message);
                Assert.False(F<Button>(app, "btnPrint").Enabled);
                Assert.False(F<Button>(app, "btnPdf").Enabled);
                Thread.Sleep(300);
                Assert.NotNull(Blocked(app));                               // kendiliğinden kalkmıyor

                File.WriteAllBytes(a, full);                                 // geçerli kayıt
                Folder(app).Touch(a);
                Pump(() => Blocked(app) is null, what: "geçerli kayıt");
                Assert.True(F<Button>(app, "btnPrint").Enabled);
                Assert.Equal("29.11.2026", Folder(app).Get(a)!.File!.Date);
            });
        }
        finally { SwissManagerFolder.RetryDelays = old; }
    }

    [Fact]
    public void FolderRefresh_WhileJsonIsActive_DoesNotChangeItsTitleDateOrPrintData()
    {
        var a = Put("a.TUNX", TunxSamples.Build(6, Two, category: "A Kategorisi", date: 20261128));
        OnSta(app =>
        {
            Open(app, _dir);
            // JSON dosyası açıldı
            var json = new Tournament("JSON Turnuvası", 4, new[] { new Pairing(1, new Player(1, "Dosya Beyaz"), new Player(2, "Dosya Siyah")) });
            Info("_fileTournament").SetValue(app, json);
            F<RadioButton>(app, "rbFile").Checked = true;
            Cfg(app).Tournament.Name = "JSON Turnuvası";
            Cfg(app).Tournament.Date = "01.03.2026";
            Cfg(app).Tournament.DateRange = "01.03.2026";
            var before = (Tournament)Call(app, "BuildTournament")!;

            File.WriteAllBytes(a, TunxSamples.Build(6, TunxSamples.Three, category: "A Kategorisi", date: 20261130));   // arka planda yeni tur
            Pump(() => Folder(app).Get(a) is { Pending: false, File.LastRound: 3 }, what: "arka plan yenilemesi");
            for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(10); }

            Assert.Equal("JSON Turnuvası", Cfg(app).Tournament.Name);
            Assert.Equal("01.03.2026", Cfg(app).Tournament.Date);
            Assert.Equal("Dosya Beyaz", Grid(app)!.Pairings.Single().White.Name);
            var after = (Tournament)Call(app, "BuildTournament")!;
            Assert.Equal(before.Name, after.Name);
            Assert.Equal(before.Date, after.Date);
            Assert.Equal(before.Pairings.Select(p => p.White.Name), after.Pairings.Select(p => p.White.Name));
            Assert.Equal(before.RoundNo, after.RoundNo);

            F<RadioButton>(app, "rbFolder").Checked = true;            // klasöre dönünce klasörün adı/tarihi gelir
            Pump(() => Grid(app)?.RoundNo == 3, what: "klasöre dönüş");
            Assert.NotEqual("JSON Turnuvası", Cfg(app).Tournament.Name);
        });
    }
}
