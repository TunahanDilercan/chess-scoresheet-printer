using System.Collections.Concurrent;
using System.Drawing.Printing;

namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Yazıcıya ilk bağlantı arka planda. Ağ (WSD) yazıcısı kapalıysa ya da ağda yanıt vermiyorsa sürücünün ilk sorgusu
/// 40–50 saniye sürebilir (ölçüldü: Brother DCP-T536DW, WSD portu); bağlantı kurulduktan sonra aynı süreçteki bütün
/// sorgular hızlıdır. Program açılınca hedef yazıcıya bağlanılır; baskı hazırlığı bağlantı bitmeden yazıcıya dokunmak
/// zorundaysa pencere donmaz: iptal edilebilen "Yazıcıya bağlanılıyor…" penceresi açılır.
/// </summary>
public static class PrinterWarmup
{
    private sealed record Entry(Task<bool> Task, DateTime Started);
    private static readonly ConcurrentDictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object StartGate = new();

    /// <summary>Yazıcıya ilk dokunuş (testlerde yavaş yazıcı taklidi için değiştirilir).</summary>
    internal static Func<string, bool> Touch = p =>
    {
        try { return new PrinterSettings { PrinterName = p }.IsValid; } catch { return false; }
    };

    /// <summary>Bir yazıcının bağlantısı bitti (iş parçacığı havuzunda çağrılır).</summary>
    public static event Action<string>? Completed;

    /// <summary>Bağlantıyı başlatır (zaten başladıysa aynı iş). Başarısız olan bağlantı 30 sn sonra yeniden denenir.</summary>
    public static Task<bool> Warm(string? printer)
    {
        if (string.IsNullOrWhiteSpace(printer)) return Task.FromResult(false);
        lock (StartGate)
        {
            // AddOrUpdate can invoke its factory more than once before publishing the winning value.
            if (Entries.TryGetValue(printer, out var old)
                && (!old.Task.IsCompleted || old.Task.IsCompletedSuccessfully && old.Task.Result
                    || DateTime.UtcNow - old.Started <= TimeSpan.FromSeconds(30)))
                return old.Task;

            var touch = Touch;
            var task = Task.Run(() => touch(printer));
            Entries[printer] = new Entry(task, DateTime.UtcNow);
            _ = task.ContinueWith(_ =>
            {
                try { Completed?.Invoke(printer); } catch { /* dinleyici hatası bağlantıyı bozmasın */ }
            }, TaskScheduler.Default);
            return task;
        }
    }

    /// <summary>Bağlantı bitti mi (başarılı ya da değil): artık yazıcıya dokunmak pencereyi dondurmaz.</summary>
    public static bool IsReady(string? printer)
        => string.IsNullOrWhiteSpace(printer) || (Entries.TryGetValue(printer, out var e) && e.Task.IsCompleted);

    /// <summary>Bağlantı ne zamandır sürüyor (bitmediyse).</summary>
    public static TimeSpan? Pending(string? printer)
        => printer is not null && Entries.TryGetValue(printer, out var e) && !e.Task.IsCompleted ? DateTime.UtcNow - e.Started : null;

    internal static void ResetForTests()
    {
        lock (StartGate) Entries.Clear();
    }

    /// <summary>
    /// Yazıcıya dokunmadan önce çağrılır. Bağlantı hazırsa hemen döner. Değilse: arayüz iş parçacığında iptal edilebilen
    /// bekleme penceresi (pencere yanıt vermeye devam eder), başka iş parçacığında düz bekleme. false = kullanıcı vazgeçti.
    /// </summary>
    public static bool EnsureReady(string? printer, IWin32Window? owner = null)
    {
        if (string.IsNullOrWhiteSpace(printer)) return true;
        var task = Warm(printer);
        if (task.IsCompleted || task.Wait(TimeSpan.FromMilliseconds(250))) return true;
        if (!Application.MessageLoop || SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            task.Wait();
            return true;
        }
        using var dlg = new PrinterWaitDialog(printer, task);
        var o = owner ?? Form.ActiveForm;
        return (o is null ? dlg.ShowDialog() : dlg.ShowDialog(o)) == DialogResult.OK;
    }

    /// <summary>"Yazıcıya bağlanılıyor…": bağlantı bitince kendiliğinden kapanır; Vazgeç ile baskı yapılmaz.</summary>
    private sealed class PrinterWaitDialog : AppForm
    {
        private readonly Task<bool> _task;
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
        private readonly Label _elapsed = new() { AutoSize = true };
        private readonly DateTime _start = DateTime.Now;

        public PrinterWaitDialog(string printer, Task<bool> task)
        {
            _task = task;
            Text = "Yazıcıya bağlanılıyor";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            flow.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(UiScale.Px(420), 0), Font = new Font("Segoe UI", 9.75f, FontStyle.Bold),
                Text = $"“{printer}” yazıcısına bağlanılıyor…"
            });
            flow.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(UiScale.Px(420), 0), Margin = new Padding(3, 6, 3, 6),
                Text = "Yazıcı kapalıysa ya da ağa bağlı değilse Windows bir dakikaya kadar bekleyebilir. " +
                       "Bağlantı kurulunca baskı kendiliğinden devam eder."
            });
            flow.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Width = UiScale.Px(420), Height = UiScale.Px(14) });
            flow.Controls.Add(_elapsed);
            var cancel = new Button { Text = "Vazgeç", DialogResult = DialogResult.Cancel, AutoSize = true, Anchor = AnchorStyles.Right };
            flow.Controls.Add(cancel);
            Controls.Add(flow);
            CancelButton = cancel;
            AccessibleName = "Yazıcıya bağlanılıyor";
            _timer.Tick += (_, _) =>
            {
                if (_task.IsCompleted) { _timer.Stop(); DialogResult = DialogResult.OK; return; }
                _elapsed.Text = $"{(DateTime.Now - _start).TotalSeconds:0} sn";
            };
            Shown += (_, _) => _timer.Start();
            FormClosed += (_, _) => _timer.Dispose();
        }
    }
}

/// <summary>Kullanıcı yazıcı bağlantısını beklemekten vazgeçti: baskı yapılmadı.</summary>
public sealed class PrinterWaitCanceledException : OperationCanceledException
{
    public PrinterWaitCanceledException(string printer)
        : base($"“{printer}” yazıcısına bağlanmayı beklemekten vazgeçildi; baskı yapılmadı. Yazıcının açık ve ağa bağlı olduğunu denetleyin.") { }
}
