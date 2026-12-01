using System.Diagnostics;
using System.Drawing.Printing;
using System.Runtime.ExceptionServices;

namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Belgeyi yazıcıya ayrı bir STA iş parçacığında gönderir. Ölçüm: notasyon kâğıdı başına ~0,4 sn (120 kâğıt 50 sn,
/// 400 kâğıt 160 sn; Microsoft Print to PDF). Gönderim arayüz iş parçacığında yapılınca pencere bu süre boyunca donuyor,
/// "Durdur" basılamıyordu. Artık uzun gönderimde ilerleme ve Durdur düğmeli pencere açılır; pencere yanıt vermeye devam
/// eder. Durdur, kalan sayfaları göndermeyi keser ve yazdırma sırasındaki işlerimizi siler.
/// </summary>
public static class PrintSending
{
    /// <summary>Son gönderim kullanıcı tarafından durduruldu mu (çağıran "durduruldu" diyebilsin).</summary>
    public static bool LastStopped { get; private set; }

    /// <summary>Bu kadar sürede biten gönderimde pencere hiç açılmaz (kısa işlerde yanıp sönmesin).</summary>
    internal static TimeSpan DialogDelay = TimeSpan.FromMilliseconds(700);

    /// <summary>true = bütün sayfalar gönderildi; false = Durdur'a basıldı. Gönderim hatası olduğu gibi yükselir.</summary>
    public static bool Run(PrintDocument doc, IWin32Window? owner, int totalPages = 0)
    {
        LastStopped = false;
        int pages = 0, stop = 0;
        bool Stopping() => Volatile.Read(ref stop) != 0;
        PrintEventHandler cancelBeforeStart = (_, e) => e.Cancel |= Stopping();
        QueryPageSettingsEventHandler cancelBeforePage = (_, e) => e.Cancel |= Stopping();
        PrintPageEventHandler count = (_, e) =>
        {
            if (Stopping()) { e.Cancel = true; e.HasMorePages = false; }
            else Interlocked.Increment(ref pages);
        };
        doc.BeginPrint += cancelBeforeStart;
        doc.QueryPageSettings += cancelBeforePage;
        doc.PrintPage += count;
        try
        {
            if (!Application.MessageLoop || SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            {
                doc.Print();   // arayüz döngüsü yok (testler, arka plan): doğrudan
                return true;
            }
            var documentName = doc.DocumentName;
            Exception? error = null;
            using var done = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                try { if (!Stopping()) doc.Print(); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            }) { IsBackground = true, Name = "Yazıcıya gönderim" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!done.Wait(DialogDelay))
            {
                using var dlg = new SendingDialog(done, () => Volatile.Read(ref pages), totalPages,
                    () =>
                    {
                        Interlocked.Exchange(ref stop, 1);
                        _ = Task.Run(() => PrintJobs.CancelSending(documentName, keepTracking: true));
                    });
                var o = owner ?? Form.ActiveForm;
                if (o is null) dlg.ShowDialog(); else dlg.ShowDialog(o);
            }
            thread.Join();
            LastStopped = Stopping();
            // Stop can arrive before the driver has put the job in the queue. Check it again after the driver returns.
            if (LastStopped) _ = Task.Run(() => PrintJobs.CancelSending(documentName, keepTracking: false));
            else if (error is not null) ExceptionDispatchInfo.Throw(error);
            return !LastStopped;
        }
        finally
        {
            doc.BeginPrint -= cancelBeforeStart;
            doc.QueryPageSettings -= cancelBeforePage;
            doc.PrintPage -= count;
        }
    }

    /// <summary>"Yazıcıya gönderiliyor: 37/120 sayfa" + Durdur. Gönderim bitince kendiliğinden kapanır.</summary>
    private sealed class SendingDialog : AppForm
    {
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };

        public SendingDialog(ManualResetEventSlim done, Func<int> pages, int total, Action stop)
        {
            Text = "Yazıcıya gönderiliyor";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            ControlBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);
            AccessibleName = "Yazıcıya gönderiliyor";
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            var label = new Label { AutoSize = true, Font = new Font("Segoe UI", 9.75f, FontStyle.Bold), Text = "Yazıcıya gönderiliyor…" };
            var bar = new ProgressBar { Width = UiScale.Px(380), Height = UiScale.Px(14), Maximum = Math.Max(1, total),
                                        Style = total > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25 };
            var hint = new Label { AutoSize = true, MaximumSize = new Size(UiScale.Px(380), 0), Margin = new Padding(3, 6, 3, 6),
                                   Text = "Durdur, kalan sayfaların gönderimini ve bu yazdırma işini iptal eder." };
            Stopwatch? stopWait = null;
            var btnStop = new Button { Text = "Durdur", AutoSize = true, ForeColor = Color.FromArgb(160, 50, 50), AccessibleName = "Yazdırmayı durdur" };
            btnStop.Click += (_, _) =>
            {
                btnStop.Enabled = false;
                label.Text = "Durduruluyor…";
                stopWait = Stopwatch.StartNew();
                stop();
            };
            flow.Controls.AddRange(new Control[] { label, bar, hint, btnStop });
            Controls.Add(flow);
            _timer.Tick += (_, _) =>
            {
                if (done.IsSet) { _timer.Stop(); DialogResult = DialogResult.OK; return; }
                int n = pages();
                if (stopWait is null)
                    label.Text = total > 0 ? $"Yazıcıya gönderiliyor: {Math.Min(n, total)}/{total} sayfa" : $"Yazıcıya gönderiliyor: {n} sayfa";
                else if (stopWait.Elapsed >= TimeSpan.FromSeconds(1))
                    label.Text = "Yazıcı sürücüsünün yanıtı bekleniyor…";
                if (total > 0) bar.Value = Math.Clamp(n, 0, bar.Maximum);
            };
            Shown += (_, _) => _timer.Start();
            FormClosed += (_, _) => _timer.Dispose();
        }
    }
}
