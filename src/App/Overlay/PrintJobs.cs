using System.Runtime.InteropServices;

namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Programın yazıcıya gönderdiği işler. "Durdur" bunları Windows yazdırma sırasından siler: henüz basılmamış (ya da
/// basılmakta olan) işler iptal olur; başka programların işlerine dokunulmaz.
/// </summary>
public static class PrintJobs
{
    private sealed record Sent(string Printer, string Document, DateTime At);
    private static readonly List<Sent> Tracked = new();
    private static readonly object Gate = new();

    /// <summary>Gönderilen belge (yazıcı + belge adı; çok işe bölünen çıktıda "Ad (1/3)" gibi adlar da eşleşir).</summary>
    public static void Track(string printer, string document)
    {
        if (string.IsNullOrWhiteSpace(printer) || string.IsNullOrWhiteSpace(document)) return;
        lock (Gate)
        {
            Tracked.RemoveAll(t => DateTime.Now - t.At > TimeSpan.FromHours(12));
            Tracked.Add(new Sent(printer, document, DateTime.Now));
        }
    }

    /// <summary>Takip edilen gönderim var mı (Durdur düğmesinin anlamı için).</summary>
    public static bool HasTracked { get { lock (Gate) return Tracked.Count > 0; } }

    /// <summary>
    /// Bu programın gönderdiği ve yazdırma sırasında bekleyen işleri siler. Döner: silinen iş sayısı ve (varsa) sorun.
    /// </summary>
    public static (int Cancelled, string? Problem) CancelPending()
    {
        List<Sent> sent;
        lock (Gate) sent = Tracked.ToList();
        int cancelled = 0;
        string? problem = null;
        foreach (var printer in sent.Select(s => s.Printer).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var docs = sent.Where(s => string.Equals(s.Printer, printer, StringComparison.OrdinalIgnoreCase)).Select(s => s.Document).ToList();
            try
            {
                foreach (var job in Jobs(printer))
                {
                    if (!string.Equals(job.User, Environment.UserName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!docs.Any(d => job.Document.StartsWith(d, StringComparison.OrdinalIgnoreCase))) continue;
                    if (job.Deleting) continue;   // zaten siliniyor
                    if (Delete(printer, job.Id)) cancelled++;
                    else problem ??= $"“{job.Document}” iptal edilemedi (yazıcı izin vermedi).";
                }
            }
            catch (Exception ex) { problem ??= $"{printer}: {ex.Message}"; }
        }
        lock (Gate) Tracked.Clear();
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

    /// <summary>Yazıcının sırasındaki işler.</summary>
    public static List<Job> Jobs(string printer)
    {
        var list = new List<Job>();
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) throw new InvalidOperationException("yazıcı açılamadı");
        try
        {
            EnumJobs(h, 0, 999, 1, IntPtr.Zero, 0, out var needed, out _);
            if (needed == 0) return list;
            var buf = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!EnumJobs(h, 0, 999, 1, buf, needed, out _, out var count)) return list;
                int size = Marshal.SizeOf<JOB_INFO_1>();
                for (int i = 0; i < count; i++)
                {
                    var j = Marshal.PtrToStructure<JOB_INFO_1>(buf + i * size);
                    list.Add(new Job(j.JobId, Marshal.PtrToStringUni(j.pDocument) ?? "", Marshal.PtrToStringUni(j.pUserName) ?? "", j.Status));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { ClosePrinter(h); }
        return list;
    }

    private static bool Delete(string printer, uint jobId)
    {
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) return false;
        try { return SetJob(h, jobId, 0, IntPtr.Zero, JOB_CONTROL_DELETE); }
        finally { ClosePrinter(h); }
    }
}
