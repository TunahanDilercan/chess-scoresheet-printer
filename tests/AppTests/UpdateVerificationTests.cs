using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using NotasyonOtomasyonu.App.Update;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Taşınabilir ZIP ve Setup indirmesinde özet doğrulaması zorunlu: özet yoksa, biçimi bozuksa, başka dosyanınsa
/// ya da tutmuyorsa dosya açılmaz/çalıştırılmaz ve geçici klasör silinir. Her indirme ayrı klasör kullanır;
/// takılan bağlantı belirli süre sonra durur.
/// </summary>
[Collection("updater")]
public class UpdateVerificationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "csp-verify-" + Guid.NewGuid().ToString("N"));
    private const string ZipName = "ChessScoresheetPrinter-v9.9.9-win-x64.zip";
    private const string SetupName = "ChessScoresheetPrinter-win-Setup.exe";

    public UpdateVerificationTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private byte[] Package()
    {
        var src = Path.Combine(_dir, "pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "ChessScoresheetPrinter.exe"), "YENI");
        ZipFile.CreateFromDirectory(src, src + ".zip");
        return File.ReadAllBytes(src + ".zip");
    }

    private static readonly byte[] SetupBytes = "MZ-sahte-kurulum"u8.ToArray();
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static LocalServer Serve(byte[] zip, string? shaText)
        => new(req => req.Url!.AbsolutePath switch
        {
            "/p.zip" => (200, zip),
            "/s.exe" => (200, SetupBytes),
            "/p.sha256" when shaText is not null => LocalServer.Text(shaText),
            _ => LocalServer.Text("yok", 404)
        });

    private static ReleaseInfo Release(LocalServer s, bool sha = true)
        => new(new Version(9, 9, 9), "v9.9.9", "", s.BaseUrl + "/rel", null,
               s.BaseUrl + "/p.zip", ZipName, 0, sha ? s.BaseUrl + "/p.sha256" : null,
               s.BaseUrl + "/s.exe", SetupName, SetupBytes.Length);

    private static string[] WorkDirs() => Directory.GetDirectories(Path.GetTempPath(), "ChessScoresheetPrinter-update-9.9.9*");

    [Fact]
    public async Task CorrectSha_ZipAndSetupAccepted_InSeparateFolders()
    {
        var zip = Package();
        using var s = Serve(zip, $"{Sha(zip)}  {ZipName}\n{Sha(SetupBytes)}  {SetupName}\n");
        var r = Release(s);
        var extract = await Updater.DownloadAsync(r, null);
        var setup = await Updater.DownloadSetupAsync(r, null);
        Assert.True(File.Exists(Path.Combine(extract, "ChessScoresheetPrinter.exe")));
        Assert.True(File.Exists(setup));
        Assert.NotEqual(Path.GetDirectoryName(Path.GetDirectoryName(extract)), Path.GetDirectoryName(setup));   // ayrı çalışma klasörleri
        Directory.Delete(Path.GetDirectoryName(extract)!, true);
        Directory.Delete(Path.GetDirectoryName(setup)!, true);
    }

    [Fact]
    public async Task TwoDownloadsOfSameVersion_DoNotDeleteEachOther()
    {
        var zip = Package();
        using var s = Serve(zip, $"{Sha(zip)}  {ZipName}\n");
        var r = Release(s);
        var a = await Updater.DownloadAsync(r, null);
        var b = await Updater.DownloadAsync(r, null);
        Assert.NotEqual(a, b);
        Assert.True(File.Exists(Path.Combine(a, "ChessScoresheetPrinter.exe")));   // ikincisi birincinin klasörünü silmedi
        Directory.Delete(Path.GetDirectoryName(a)!, true);
        Directory.Delete(Path.GetDirectoryName(b)!, true);
    }

    public static IEnumerable<object?[]> BadSha()
    {
        yield return new object?[] { null, "özet dosyası yok" };
        yield return new object?[] { "", "boş" };
        yield return new object?[] { "abc123  " + ZipName, "kısa" };
        yield return new object?[] { new string('g', 64) + "  " + ZipName, "onaltılık değil" };
        yield return new object?[] { new string('0', 64) + "  başka-dosya.zip", "başka dosyanın özeti" };
        yield return new object?[] { new string('0', 64) + "  " + ZipName, "tutmayan özet" };
    }

    [Theory]
    [MemberData(nameof(BadSha))]
    public async Task Zip_WithoutValidMatchingSha_IsNotExtracted(string? shaText, string why)
    {
        var before = WorkDirs().Length;
        using var s = Serve(Package(), shaText);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => Updater.DownloadAsync(Release(s, sha: shaText is not null), null));
        Assert.Contains("SHA-256", ex.Message);
        Assert.Equal(before, WorkDirs().Length);   // yarım/kötü dosya temizlendi ({why})
        _ = why;
    }

    [Theory]
    [MemberData(nameof(BadSha))]
    public async Task Setup_WithoutValidMatchingSha_IsNotReturned(string? shaText, string why)
    {
        var text = shaText?.Replace(ZipName, SetupName);
        using var s = Serve(Package(), text);
        await Assert.ThrowsAsync<InvalidDataException>(() => Updater.DownloadSetupAsync(Release(s, sha: text is not null), null));
        _ = why;
    }

    [Fact]
    public async Task StalledBody_StopsAfterTimeout_AndCleansUp()
    {
        var zip = Package();
        using var listener = new HttpListener();
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var baseUrl = $"http://localhost:{port}";
        listener.Prefixes.Add(baseUrl + "/");
        listener.Start();
        var release = new TaskCompletionSource();
        _ = Task.Run(async () =>
        {
            try
            {
                var ctx = await listener.GetContextAsync();
                ctx.Response.ContentLength64 = zip.Length;
                ctx.Response.OutputStream.Write(zip, 0, 100);   // biraz gönder, sonra sus
                ctx.Response.OutputStream.Flush();
                await release.Task;
                ctx.Response.Abort();
            }
            catch { }
        });
        var old = Updater.StallTimeout;
        Updater.StallTimeout = TimeSpan.FromSeconds(1);
        try
        {
            var before = WorkDirs().Length;
            var r = new ReleaseInfo(new Version(9, 9, 9), "v9.9.9", "", "", null, baseUrl + "/p.zip", ZipName, zip.Length, baseUrl + "/p.sha256");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<TimeoutException>(() => Updater.DownloadAsync(r, null));
            Assert.Contains("ilerlemiyor", ex.Message);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), sw.Elapsed.ToString());
            Assert.Equal(before, WorkDirs().Length);
        }
        finally
        {
            Updater.StallTimeout = old;
            release.TrySetResult();
            listener.Stop();
        }
    }

    [Fact]
    public async Task UserCancel_IsCancellation_NotStall()
    {
        var zip = Package();
        using var s = Serve(zip, $"{Sha(zip)}  {ZipName}\n");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updater.DownloadAsync(Release(s), null, cts.Token));
    }
}
