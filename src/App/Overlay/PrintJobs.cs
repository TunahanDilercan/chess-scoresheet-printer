using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Programın yazıcıya gönderdiği işler. "Durdur" bunları Windows yazdırma sırasından siler: henüz basılmamış (ya da
/// basılmakta olan) işler iptal olur; başka programların işlerine dokunulmaz. Her gönderimin belge adına kısa,
/// benzersiz bir belirteç eklenir ("Masa kartları · #3fa21c"): eşleştirme bu belirteçle yapılır, adı benzeyen başka
/// bir iş (başka programın ya da önceki bir oturumun) silinmez.
/// </summary>
public static class PrintJobs
{
    private sealed record Sent(string Printer, string Document, DateTime At);
    private static readonly List<Sent> Tracked = new();
    private static readonly object Gate = new();

    private static readonly Regex TokenAtEnd = new(@" · #[0-9a-f]{6}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Gönderimi takibe alır ve belgeye verilecek adı döndürür: sonuna benzersiz belirteç eklenmiş ad (adda zaten
    /// belirteç varsa aynı ad). Çok işe bölünen çıktıda "Ad · #3fa21c (1/3)" gibi adlar da bu gönderime aittir.
    /// </summary>
    public static string Track(string printer, string document)
    {
        if (string.IsNullOrWhiteSpace(printer) || string.IsNullOrWhiteSpace(document)) return document;
        var tagged = TokenAtEnd.IsMatch(document) ? document : $"{document} · #{Guid.NewGuid().ToString("N")[..6]}";
        lock (Gate)
        {
            Tracked.RemoveAll(t => DateTime.Now - t.At > TimeSpan.FromHours(12));
            if (!Tracked.Any(t => t.Document == tagged && string.Equals(t.Printer, printer, StringComparison.OrdinalIgnoreCase)))
                Tracked.Add(new Sent(printer, tagged, DateTime.Now));
        }
        return tagged;
    }

    /// <summary>Kuyruktaki iş bu gönderime mi ait (tam ad ya da "ad (i/n)").</summary>
    internal static bool Belongs(string jobDocument, string tracked)
        => string.Equals(jobDocument, tracked, StringComparison.Ordinal)
           || (jobDocument.StartsWith(tracked + " (", StringComparison.Ordinal) && jobDocument.EndsWith(')'));

    /// <summary>Takip edilen gönderim var mı (Durdur düğmesinin anlamı için).</summary>
    public static bool HasTracked { get { lock (Gate) return Tracked.Count > 0; } }

    /// <summary>
    /// Bu programın gönderdiği ve yazdırma sırasında bekleyen işleri siler. Döner: silinen iş sayısı ve (varsa) sorun.
    /// Yalnız sonucu kesin olan gönderimler takipten düşer: yazıcı sırası okunamadıysa ya da bir iş silinemediyse o
    /// gönderim takipte kalır (Durdur yeniden denenebilir).
    /// </summary>
    public static (int Cancelled, string? Problem) CancelPending() => CancelPending(null, keepTracking: false);

    // A sending dialog stops only its own document. Keep its token until Print() finishes because the job
    // may still be in the driver and absent from the queue.
    internal static (int Cancelled, string? Problem) CancelSending(string document, bool keepTracking)
        => CancelPending(document, keepTracking);

    private static (int Cancelled, string? Problem) CancelPending(string? document, bool keepTracking)
    {
        List<Sent> sent;
        lock (Gate) sent = Tracked.Where(s => document is null || s.Document == document).ToList();
        int cancelled = 0;
        string? problem = null;
        var done = new List<Sent>();
        foreach (var group in sent.GroupBy(s => s.Printer, StringComparer.OrdinalIgnoreCase))
        {
            List<Job> jobs;
            try { jobs = Jobs(group.Key); }
            catch (Exception ex) { problem ??= $"{group.Key}: {ex.Message}"; continue; }   // bu yazıcının gönderimleri takipte kalır
            foreach (var s in group)
            {
                bool ok = true;
                foreach (var job in jobs.Where(j => Belongs(j.Document, s.Document) && !j.Deleting &&
                                                    string.Equals(j.User, Environment.UserName, StringComparison.OrdinalIgnoreCase)))
                {
                    if (Delete(group.Key, job.Id)) cancelled++;
                    else { ok = false; problem ??= $"“{job.Document}” iptal edilemedi (yazıcı izin vermedi)."; }
                }
                if (ok && !keepTracking) done.Add(s);
            }
        }
        lock (Gate) Tracked.RemoveAll(done.Contains);
        return (cancelled, problem);
    }

    // ---------------- winspool
    public sealed record Job(uint Id, string Document, string User, uint Status)
    {
        /// <summary>Silinmek üzere işaretli (yazan taraf kapanınca sıradan kalkar).</summary>
        public bool Deleting => (Status & (JOB_STATUS_DELETING | JOB_STATUS_DELETED)) != 0;
    }
    private const uint JOB_STATUS_DELETING = 0x4, JOB_STATUS_DELETED = 0x100;

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumJobs(IntPtr hPrinter, uint firstJob, uint noJobs, uint level, IntPtr pJob, uint cbBuf, out uint pcbNeeded, out uint pcReturned);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetJob(IntPtr hPrinter, uint jobId, uint level, IntPtr pJob, uint command);
    private const uint JOB_CONTROL_DELETE = 5;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JOB_INFO_1
    {
        public uint JobId;
        public IntPtr pPrinterName, pMachineName, pUserName, pDocument, pDatatype, pStatus;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    /// <summary>Yazıcının sırasındaki işler. Sıra okunamazsa hata verir (boş sıra sanılmaz).</summary>
    public static List<Job> Jobs(string printer)
    {
        var list = new List<Job>();
        if (!OpenPrinter(printer, out var h, IntPtr.Zero))
            throw new InvalidOperationException($"yazıcı açılamadı (Windows hata {Marshal.GetLastWin32Error()})");
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)   // iki çağrı arasında sıra büyürse arabellek yeniden ayrılır
            {
                if (EnumJobs(h, 0, 999, 1, IntPtr.Zero, 0, out var needed, out _)) return list;   // sıra boş
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_INSUFFICIENT_BUFFER) throw new InvalidOperationException($"yazdırma sırası okunamadı (Windows hata {err})");
                var buf = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!EnumJobs(h, 0, 999, 1, buf, needed, out _, out var count))
                    {
                        err = Marshal.GetLastWin32Error();
                        if (err == ERROR_INSUFFICIENT_BUFFER) continue;
                        throw new InvalidOperationException($"yazdırma sırası okunamadı (Windows hata {err})");
                    }
                    int size = Marshal.SizeOf<JOB_INFO_1>();
                    for (int i = 0; i < count; i++)
                    {
                        var j = Marshal.PtrToStructure<JOB_INFO_1>(buf + i * size);
                        list.Add(new Job(j.JobId, Marshal.PtrToStringUni(j.pDocument) ?? "", Marshal.PtrToStringUni(j.pUserName) ?? "", j.Status));
                    }
                    return list;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            throw new InvalidOperationException("yazdırma sırası okunamadı (sıra sürekli değişiyor)");
        }
        finally { ClosePrinter(h); }
    }

    private static bool Delete(string printer, uint jobId)
    {
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) return false;
        try { return SetJob(h, jobId, 0, IntPtr.Zero, JOB_CONTROL_DELETE); }
        finally { ClosePrinter(h); }
    }
}
