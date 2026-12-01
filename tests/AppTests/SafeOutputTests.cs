using System.Security.Cryptography;
using NotasyonOtomasyonu.App.Overlay;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>PDF kaydı: hata, iptal ve kilitli hedefte önceki dosyanın özeti aynı kalır; geçici dosya kalmaz.</summary>
public sealed class SafeOutputTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "csp-safe-" + Guid.NewGuid().ToString("N"));
    private string Target => Path.Combine(_dir, "tur3.pdf");
    public SafeOutputTests() { Directory.CreateDirectory(_dir); File.WriteAllText(Target, "ÖNCEKİ PDF"); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Hash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Target)));
    private string[] Leftovers() => Directory.GetFiles(_dir, "*.tmp");

    [Fact]
    public void Success_ReplacesTarget_NoTempLeft()
    {
        SafeOutput.Write(Target, tmp => File.WriteAllText(tmp, "YENİ PDF"));
        Assert.Equal("YENİ PDF", File.ReadAllText(Target));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void FailureMidway_KeepsPreviousPdf()
    {
        var before = Hash();
        Assert.Throws<InvalidOperationException>(() => SafeOutput.Write(Target, tmp =>
        {
            File.WriteAllText(tmp, "yarım");
            throw new InvalidOperationException("çizim hatası");
        }));
        Assert.Equal(before, Hash());
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void CancelledAfterRendering_KeepsPreviousPdf()
    {
        var before = Hash();
        using var cts = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => SafeOutput.Write(Target, tmp =>
        {
            File.WriteAllText(tmp, "bitmiş ama iptal");
            cts.Cancel();   // kullanıcı tam yerine konmadan önce vazgeçti
        }, cts.Token));
        Assert.Equal(before, Hash());
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void LockedTarget_ClearMessage_PreviousIntact()
    {
        var before = Hash();
        using (new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.None))   // görüntüleyicide açık
        {
            var ex = Assert.Throws<IOException>(() => SafeOutput.Write(Target, tmp => File.WriteAllText(tmp, "YENİ")));
            Assert.Contains("açık ya da kilitli", ex.Message);
        }
        Assert.Equal(before, Hash());
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void ParallelWritesToTheSameTarget_DoNotShareTempFiles()
    {
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            try { SafeOutput.Write(Target, tmp => { File.WriteAllText(tmp, "KAYIT " + i); Thread.Sleep(20); }); return true; }
            catch (IOException) { return false; }   // aynı anda yerine koyma çakışırsa biri hata verir, dosya bozulmaz
        })).ToArray();
        Task.WaitAll(tasks);
        Assert.Contains(tasks, t => t.Result);
        Assert.StartsWith("KAYIT ", File.ReadAllText(Target));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void UniqueWrite_UsesTheRequestedNameWhenFree()
    {
        var requested = Path.Combine(_dir, "yeni.pdf");
        var actual = SafeOutput.WriteUnique(requested, tmp => File.WriteAllText(tmp, "YENİ PDF"));
        Assert.Equal(requested, actual);
        Assert.Equal("YENİ PDF", File.ReadAllText(actual));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task ConcurrentUniqueWrites_KeepAllOutputsWithoutRenderingAgain()
    {
        var before = Hash();
        int renders = 0;
        using var bothReady = new Barrier(2);

        Task<string> Write(string content)
            => Task.Run(() => SafeOutput.WriteUnique(Target, tmp =>
            {
                Interlocked.Increment(ref renders);
                File.WriteAllText(tmp, content);
                Assert.True(bothReady.SignalAndWait(TimeSpan.FromSeconds(10)), "İki çıktı aynı anda tamamlanmadı.");
            }));

        var paths = await Task.WhenAll(Write("BİRİNCİ PDF"), Write("İKİNCİ PDF"));

        Assert.Equal(new[] { "tur3 (2).pdf", "tur3 (3).pdf" }, paths.Select(Path.GetFileName).Order());
        Assert.Equal("BİRİNCİ PDF", File.ReadAllText(paths[0]));
        Assert.Equal("İKİNCİ PDF", File.ReadAllText(paths[1]));
        Assert.Equal(before, Hash());
        Assert.Equal(2, renders);
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void GdiPdf_CancelledSave_KeepsPreviousPdf()
    {
        var before = Hash();
        using var cts = new CancellationTokenSource();
        var keys = Enumerable.Range(0, 3).ToList();
        Assert.ThrowsAny<OperationCanceledException>(() => GdiPdf.Save(Target, keys, 595, 842, (g, k) =>
        {
            g.FillRectangle(Brushes.Black, 10, 10, 50, 50);
            if (k == 2) cts.Cancel();
        }, dpi: 50, ct: cts.Token));
        Assert.Equal(before, Hash());
        Assert.Empty(Leftovers());
    }
}
