using NotasyonOtomasyonu.App.Folder;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Swiss-Manager klasörü: salt okunur tarama, kayıttan sonra kendiliğinden yenileme (hedef ~2 sn), bildirimlerin
/// birleştirilmesi, yazılırken son sağlam verinin korunması, silme ve yeniden adlandırma.
/// </summary>
[Collection("TunxFolder")]
public class SwissManagerFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "csp-smf-" + Guid.NewGuid().ToString("N"));
    public SwissManagerFolderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Write(string name, byte[] data) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, data); return p; }
    private static byte[] Rounds(int n) => TunxSamples.Build(6, TunxSamples.Three.Take(n switch { 1 => 3, 2 => 7, _ => 11 }));

    private static void WaitFor(Func<bool> ok, int ms = 4000, string what = "")
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!ok())
        {
            if (sw.ElapsedMilliseconds > ms) throw new Xunit.Sdk.XunitException("Süre doldu: " + what);
            Thread.Sleep(20);
        }
    }

    [Fact]
    public async Task Scan_ListsOnlyTunx_ReadOnly_NothingWrittenToFolder()
    {
        var a = Write("a_kategorisi.TUNX", Rounds(3));
        Write("b.tunx", Rounds(2));
        Write("notlar.txt", new byte[] { 1, 2, 3 });
        Write("~gecici.TUNX", new byte[] { 0 });
        var stamp = new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(a, stamp);
        var before = File.ReadAllBytes(a);
        var listing = Directory.GetFiles(_dir).OrderBy(x => x).ToArray();

        using var f = new SwissManagerFolder(_dir, watch: false);
        await f.RescanAsync();
        Assert.Equal(new[] { "a_kategorisi.TUNX", "b.tunx" }, f.Entries.Select(e => e.FileName));
        Assert.Equal(3, f.Get(a)!.File!.LastRound);
        Assert.False(f.Get(a)!.Pending);
        Assert.Equal(before, File.ReadAllBytes(a));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(a));
        Assert.Equal(listing, Directory.GetFiles(_dir).OrderBy(x => x).ToArray());   // klasöre dosya eklenmedi
    }

    [Fact]
    public async Task SavingTheFile_RefreshesWithinTwoSeconds_AndCoalescesNotifications()
    {
        var a = Write("a.TUNX", Rounds(2));
        using var f = new SwissManagerFolder(_dir);
        await f.RescanAsync();
        Assert.Equal(2, f.Get(a)!.File!.LastRound);
        int readsBefore = f.Reads;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // Swiss-Manager kaydı: aynı dosyaya art arda birkaç yazma
        for (int i = 0; i < 4; i++) { File.WriteAllBytes(a, Rounds(3)); Thread.Sleep(30); }
        WaitFor(() => f.Get(a) is { Pending: false, File.LastRound: 3 }, 4000, "yeni tur");
        Assert.True(sw.ElapsedMilliseconds < 2500, $"yenileme {sw.ElapsedMilliseconds} ms sürdü");
        Assert.True(f.Reads - readsBefore <= 2, $"{f.Reads - readsBefore} okuma (bildirimler birleşmeli)");
    }

    [Fact]
    public async Task HalfWrittenFile_KeepsLastGoodData_ThenRecovers()
    {
        var old = SwissManagerFolder.RetryDelays;
        SwissManagerFolder.RetryDelays = new[] { TimeSpan.FromMilliseconds(50) };
        try
        {
            var a = Write("a.TUNX", Rounds(2));
            using var f = new SwissManagerFolder(_dir);
            await f.RescanAsync();
            var full = Rounds(3);
            File.WriteAllBytes(a, full[..(full.Length / 2)]);   // yarım yazılmış
            WaitFor(() => f.Get(a) is { Pending: false, Error: not null }, 4000, "hata");
            Assert.Equal(2, f.Get(a)!.File!.LastRound);          // son sağlam veri duruyor
            File.WriteAllBytes(a, full);
            WaitFor(() => f.Get(a) is { Pending: false, Error: null, File.LastRound: 3 }, 4000, "toparlanma");
        }
        finally { SwissManagerFolder.RetryDelays = old; }
    }

    [Fact]
    public async Task ChangeNotification_MarksPending_ImmediatelyForThePrintGuard()
    {
        var a = Write("a.TUNX", Rounds(2));
        using var f = new SwissManagerFolder(_dir, debounce: TimeSpan.FromSeconds(2));
        await f.RescanAsync();
        var seen = new List<FolderChange>();
        f.Changed += (_, c) => { lock (seen) seen.Add(c); };
        File.WriteAllBytes(a, Rounds(3));
        WaitFor(() => f.Get(a)!.Pending, 1500, "bekliyor işareti");
        Assert.Equal(2, f.Get(a)!.File!.LastRound);   // okuma bitmeden eski tablo
        WaitFor(() => f.Get(a) is { Pending: false, File.LastRound: 3 }, 5000, "okuma");
    }

    [Fact]
    public async Task DeleteAndRename_AreReported()
    {
        var a = Write("a.TUNX", Rounds(2));
        var b = Write("b.TUNX", Rounds(3));
        using var f = new SwissManagerFolder(_dir);
        await f.RescanAsync();
        var seen = new List<FolderChange>();
        f.Changed += (_, c) => { lock (seen) seen.Add(c); };

        File.Delete(a);
        WaitFor(() => f.Get(a) is null, 3000, "silme");
        var renamed = Path.Combine(_dir, "b_yeni.TUNX");
        File.Move(b, renamed);
        WaitFor(() => f.Get(renamed) is { Pending: false, File.LastRound: 3 } && f.Get(b) is null, 4000, "yeniden adlandırma");
        lock (seen)
        {
            Assert.Contains(seen, c => c.Removed && string.Equals(c.Path, a, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(seen, c => string.Equals(c.OldPath, b, StringComparison.OrdinalIgnoreCase) && string.Equals(c.Path, renamed, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Poll_CatchesChangesWithoutNotifications()
    {
        var a = Write("a.TUNX", Rounds(2));
        using var f = new SwissManagerFolder(_dir, watch: false);
        await f.RescanAsync();
        File.WriteAllBytes(a, Rounds(3));
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddSeconds(5));
        var c = Write("c.TUNX", Rounds(1));
        f.PollOnce();
        WaitFor(() => f.Get(a) is { Pending: false, File.LastRound: 3 } && f.Get(c) is { Pending: false, File.LastRound: 1 }, 4000, "aralıklı denetim");
        File.Delete(c);
        f.PollOnce();
        Assert.Null(f.Get(c));
    }
}
