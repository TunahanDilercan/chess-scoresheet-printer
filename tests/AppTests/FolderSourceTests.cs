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

    private static void OnSta(Action<MainForm> body)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
            Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", Path.Combine(AppContext.BaseDirectory, "folder-ui-config", Guid.NewGuid().ToString("N")));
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
            Assert.Equal(new[] { "A", "B" }, Cats(app).Select(c => c.Text));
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
}
