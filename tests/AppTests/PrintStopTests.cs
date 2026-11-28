using System.Drawing.Printing;
using System.Runtime.InteropServices;
using NotasyonOtomasyonu.App.Overlay;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>"Durdur": programın gönderdiği, yazdırma sırasında bekleyen işler silinir; başka işlere dokunulmaz.</summary>
[Collection("PrintRouter")]
public class PrintStopTests
{
    private const string Pdf = "Microsoft Print to PDF";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1 { public string pDocName; public string? pOutputFile; public string pDatatype; }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool OpenPrinter(string n, out IntPtr h, IntPtr d);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int StartDocPrinter(IntPtr h, int level, ref DOC_INFO_1 di);
    [DllImport("winspool.drv", SetLastError = true)] private static extern bool EndDocPrinter(IntPtr h);

    /// <summary>Kuyrukta bekleyen (biriktirilmekte olan) iş açar; kapatılana dek sırada durur.</summary>
    private static IntPtr OpenJob(string doc, string outFile)
    {
        Assert.True(OpenPrinter(Pdf, out var h, IntPtr.Zero));
        var di = new DOC_INFO_1 { pDocName = doc, pOutputFile = outFile, pDatatype = "RAW" };
        Assert.True(StartDocPrinter(h, 1, ref di) > 0, "iş açılamadı");
        return h;
    }

    private static void Close(IntPtr h) { EndDocPrinter(h); ClosePrinter(h); }

    private static bool HasPdf() => PrinterSettings.InstalledPrinters.Cast<string>().Contains(Pdf);

    [Fact]
    public void Stop_DeletesOurPendingJob_LeavesOthers()
    {
        if (!HasPdf()) return;
        var tmp = Path.GetTempPath();
        var ours = "Notasyon Yazdırıcı deneme " + Guid.NewGuid().ToString("N")[..6];
        var other = "Başka program " + Guid.NewGuid().ToString("N")[..6];
        var h1 = OpenJob(ours + " (1/2)", Path.Combine(tmp, Guid.NewGuid() + ".pdf"));
        var h2 = OpenJob(other, Path.Combine(tmp, Guid.NewGuid() + ".pdf"));
        try
        {
            Assert.Contains(PrintJobs.Jobs(Pdf), j => j.Document == ours + " (1/2)");
            PrintJobs.Track(Pdf, ours);
            var (n, problem) = PrintJobs.CancelPending();
            Assert.Null(problem);
            Assert.Equal(1, n);
            var left = PrintJobs.Jobs(Pdf);
            Assert.All(left.Where(j => j.Document.StartsWith(ours)), j => Assert.True(j.Deleting));   // sıradan kalkıyor
            Assert.Contains(left, j => j.Document == other && !j.Deleting);   // başka programın işi yerinde
        }
        finally { Close(h1); Close(h2); }
    }

    [Fact]
    public void Stop_WithNothingPending_ReportsZero()
    {
        if (!HasPdf()) return;
        PrintJobs.Track(Pdf, "Hiç gönderilmemiş belge " + Guid.NewGuid());
        var (n, problem) = PrintJobs.CancelPending();
        Assert.Equal(0, n);
        Assert.Null(problem);
        Assert.False(PrintJobs.HasTracked);
    }
}
