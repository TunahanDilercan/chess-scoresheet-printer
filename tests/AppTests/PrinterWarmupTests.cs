using System.Drawing.Printing;
using System.Reflection;
using NotasyonOtomasyonu.App;
using NotasyonOtomasyonu.App.Overlay;
using NotasyonOtomasyonu.Core;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Yavaş ağ yazıcısı (ölçüldü: WSD portundaki Brother'a ilk dokunuş 46 sn): bağlantı arka planda kurulur; baskı
/// hazırlığı beklemek zorundaysa pencere donmaz, iptal edilebilir bekleme penceresi açılır.
/// </summary>
[Collection("PrinterWarmupSerial")]
public sealed class PrinterWarmupTests : IDisposable
{
    private readonly Func<string, bool> _realTouch = PrinterWarmup.Touch;
    private const string SlowPrinter = "Yavaş Yazıcı";
    private int _touches;

    public PrinterWarmupTests()
    {
        PrinterWarmup.ResetForTests();
        PrinterWarmup.Touch = p =>
        {
            if (p == SlowPrinter) Interlocked.Increment(ref _touches);
            Thread.Sleep(1500);
            return true;
        };
        PrintRouter.Config = new PrintConfig();
    }

    public void Dispose()
    {
        PrinterWarmup.Touch = _realTouch;
        PrinterWarmup.ResetForTests();
        PrintRouter.Config = new PrintConfig();
    }

    [Fact]
    public async Task Warm_IsSharedPerPrinter_AndReportsPending()
    {
        using var entered = new ManualResetEventSlim();
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PrinterWarmup.Touch = p =>
        {
            if (p == SlowPrinter)
            {
                Interlocked.Increment(ref _touches);
                entered.Set();
                finish.Task.Wait(TimeSpan.FromSeconds(10));
            }
            return true;
        };

        var requests = new Task<bool>[16];
        try
        {
            Parallel.For(0, requests.Length, i => requests[i] = PrinterWarmup.Warm(SlowPrinter));
            Assert.All(requests, task => Assert.Same(requests[0], task));
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(PrinterWarmup.IsReady(SlowPrinter));
            Assert.NotNull(PrinterWarmup.Pending(SlowPrinter));
        }
        finally { finish.TrySetResult(); }

        await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(PrinterWarmup.IsReady(SlowPrinter));
        Assert.Null(PrinterWarmup.Pending(SlowPrinter));
        Assert.Equal(1, _touches);
    }

    [Fact]
    public void ApplyTarget_OffTheUiThread_WaitsForTheConnection()
    {
        using var doc = new PrintDocument();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        PrintRouter.ApplyTarget(doc);    // test iş parçacığı: düz bekleme
        Assert.True(sw.ElapsedMilliseconds >= 1200, sw.ElapsedMilliseconds.ToString());
        Assert.True(PrinterWarmup.IsReady(doc.PrinterSettings.PrinterName));
        sw.Restart();
        using var doc2 = new PrintDocument();
        PrintRouter.ApplyTarget(doc2);   // ikinci kez: bağlantı hazır, beklemez
        Assert.True(sw.ElapsedMilliseconds < 500, sw.ElapsedMilliseconds.ToString());
    }

    private static T OnUi<T>(Func<Form, T> body)
    {
        T result = default!;
        Exception? err = null;
        var t = new Thread(() =>
        {
            try
            {
                using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) };
                form.Shown += (_, _) =>
                {
                    try { result = body(form); }
                    catch (Exception ex) { err = ex; }
                    finally { form.BeginInvoke(new Action(form.Close)); }
                };
                Application.Run(form);
            }
            catch (Exception ex) { err = ex; }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(20000), "UI testi süresi doldu");
        if (err is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err).Throw();
        return result;
    }

    [Fact]
    public void OnTheUiThread_WindowStaysResponsive_DialogClosesWhenConnected()
    {
        var (ok, ticks) = OnUi(form =>
        {
            int ticks = 0;
            using var timer = new System.Windows.Forms.Timer { Interval = 50 };
            timer.Tick += (_, _) => ticks++;
            timer.Start();
            bool ok = PrinterWarmup.EnsureReady("Yavaş Yazıcı", form);
            timer.Stop();
            return (ok, ticks);
        });
        Assert.True(ok);
        Assert.True(ticks >= 10, $"bekleme sırasında arayüz {ticks} kez çalıştı (donmuş olmamalı)");
    }

    [Fact]
    public void Cancel_MeansNoPrint()
    {
        var prepared = OnUi(form =>
        {
            // Bekleme penceresi açılınca "Vazgeç"
            using var timer = new System.Windows.Forms.Timer { Interval = 300 };
            timer.Tick += (_, _) =>
            {
                var dlg = form.OwnedForms.FirstOrDefault(f => f.Text == "Yazıcıya bağlanılıyor");
                if (dlg is null) return;
                timer.Stop();
                dlg.DialogResult = DialogResult.Cancel;
            };
            timer.Start();
            using var doc = new PrintDocument();
            return PrintRouter.Prepare(doc, form, options: new PrintOptions(NoDialog: true));
        });
        Assert.False(prepared);
    }

    [Fact]
    public void PrinterRow_SaysConnecting_ThenPreferences()
    {
        Exception? err = null;
        var t = new Thread(() =>
        {
            var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
            Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", Path.Combine(AppContext.BaseDirectory, "warm-config", Guid.NewGuid().ToString("N")));
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                AppPaths.Init(AppContext.BaseDirectory);
                using var app = new MainForm();
                var row = (Button)typeof(MainForm).GetField("_btnPrinter", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
                Assert.EndsWith("· bağlanıyor…", row.Text);
                app.StartPosition = FormStartPosition.Manual; app.Location = new Point(-3000, 0);
                app.Show();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!row.Text.EndsWith("· tercihler") && sw.ElapsedMilliseconds < 6000) { Application.DoEvents(); Thread.Sleep(20); }
                Assert.EndsWith("· tercihler", row.Text);
            }
            catch (Exception ex) { err = ex; }
            finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", prior); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(30000));
        if (err is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err).Throw();
    }

    [Theory]
    [InlineData(860)]
    [InlineData(520)]
    [InlineData(380)]
    [InlineData(260)]
    public void PrinterRow_PreferencesButtonIsAlwaysTheWidest(int printWidth)
    {
        Exception? err = null;
        var t = new Thread(() =>
        {
            var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
            Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", Path.Combine(AppContext.BaseDirectory, "warm-config", Guid.NewGuid().ToString("N")));
            try
            {
                AppPaths.Init(AppContext.BaseDirectory);
                using var app = new MainForm();
                Button F(string n) => (Button)typeof(MainForm).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
                var print = F("btnPrint");
                print.Width = printWidth;   // pencere daraldı / ölçek büyüdü
                app.LayoutPrinterRow();
                var (p, q, s) = (F("_btnPrinter"), F("_btnQueue"), F("_btnStopPrint"));
                Assert.True(p.Width > q.Width && p.Width > s.Width, $"yazıcı {p.Width}, sıra {q.Width}, durdur {s.Width}");
                Assert.True(p.Width >= printWidth / 2 - 1, $"yazıcı {p.Width} < yarı ({printWidth / 2})");
                Assert.True(s.Right <= print.Right + 1, $"satır taşıyor: {s.Right} > {print.Right}");
                Assert.Equal("Yazdırma sırası", q.AccessibleName);
            }
            catch (Exception ex) { err = ex; }
            finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", prior); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(30000));
        if (err is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err).Throw();
    }
}

/// <summary>
/// Yavaş yazıcı taklidi paylaşılan statik alanı değiştirir: başka testler (ana pencere açılışı yazıcıya bağlanır)
/// aynı anda çalışırsa birbirini etkiler. Bu testler tek başına çalışır.
/// </summary>
[CollectionDefinition("PrinterWarmupSerial", DisableParallelization = true)]
public sealed class PrinterWarmupSerial { }
