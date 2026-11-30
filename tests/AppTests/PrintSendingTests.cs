using System.Drawing.Printing;
using NotasyonOtomasyonu.App.Overlay;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>
/// Yazıcıya gönderim ayrı STA iş parçacığında (ölçüm: notasyon kâğıdı başına ~0,4 sn; 400 kâğıt arayüzü 160 sn
/// donduruyordu). Pencere yanıt verir, Durdur gönderimi keser. Yazıcı sürücüsü gerekmez: sayfalar önizleme
/// denetleyicisiyle üretilir, her sayfa yavaş sürücüyü taklit eder.
/// </summary>
[Collection("PrintRouter")]
public sealed class PrintSendingTests
{
    private static PrintDocument SlowDoc(int pages, int msPerPage, Action<int>? onPage = null)
    {
        var doc = new PrintDocument { PrintController = new PreviewPrintController() };
        int i = 0;
        doc.BeginPrint += (_, _) => i = 0;
        doc.PrintPage += (_, e) =>
        {
            Thread.Sleep(msPerPage);
            e.Graphics!.DrawString($"Sayfa {i + 1}", SystemFonts.DefaultFont, Brushes.Black, 50, 50);
            onPage?.Invoke(i);
            i++;
            e.HasMorePages = i < pages;
        };
        return doc;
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
        Assert.True(t.Join(60000), "UI testi süresi doldu");
        if (err is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err).Throw();
        return result;
    }

    private static bool HasPrinter() => PrinterSettings.InstalledPrinters.Count > 0;

    [Fact]
    public void LongSend_WindowStaysResponsive_StopEndsItQuickly()
    {
        if (!HasPrinter()) return;   // sayfa ayarları için kurulu bir yazıcı gerekir (CI'da Microsoft Print to PDF var)
        int printed = 0;
        var clicked = System.Diagnostics.Stopwatch.StartNew();
        var (sent, ticks, elapsedMs) = OnUi(form =>
        {
            using var doc = SlowDoc(60, 100, i => printed = i + 1);   // 60 sayfa × 0,1 sn = 6 sn sürerdi
            int ticks = 0;
            using var tick = new System.Windows.Forms.Timer { Interval = 50 };
            tick.Tick += (_, _) => ticks++;
            tick.Start();
            using var stopper = new System.Windows.Forms.Timer { Interval = 1200 };
            stopper.Tick += (_, _) =>
            {
                var dlg = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text == "Yazıcıya gönderiliyor");
                var btn = dlg?.Controls.OfType<FlowLayoutPanel>().First().Controls.OfType<Button>().First(b => b.Text == "Durdur");
                if (btn is null) return;
                stopper.Stop();
                clicked.Restart();   // Durdur'a basıldığı an
                btn.PerformClick();
            };
            stopper.Start();
            bool sent = PrintSending.Run(doc, form, 60);
            return (sent, ticks, clicked.ElapsedMilliseconds);
        });
        Assert.False(sent);
        Assert.True(PrintSending.LastStopped);
        Assert.True(printed < 60, $"{printed} sayfa gönderildi (durdurulmalıydı)");
        Assert.True(elapsedMs < 3000, $"Durdur'dan sonra gönderim {elapsedMs} ms daha sürdü");
        Assert.True(ticks >= 10, $"gönderim sırasında arayüz {ticks} kez çalıştı (donmamalı)");
    }

    [Fact]
    public void ShortSend_CompletesWithoutDialog()
    {
        if (!HasPrinter()) return;
        bool dialogSeen = false;
        var oldDelay = PrintSending.DialogDelay;
        PrintSending.DialogDelay = TimeSpan.FromSeconds(5);   // yük altında da "kısa" sayılsın (sınanan: kısa işte pencere yok)
        try
        {
        var sent = OnUi(form =>
        {
            using (var warm = SlowDoc(1, 0)) PrintSending.Run(warm, form, 1);   // sürücünün ilk başlatılması ölçüme girmesin
            using var doc = SlowDoc(3, 10);
            using var watch = new System.Windows.Forms.Timer { Interval = 20 };
            watch.Tick += (_, _) => dialogSeen |= Application.OpenForms.OfType<Form>().Any(f => f.Text == "Yazıcıya gönderiliyor");
            watch.Start();
            return PrintSending.Run(doc, form, 3);
        });
        Assert.True(sent);
        Assert.False(PrintSending.LastStopped);
        Assert.False(dialogSeen);
        }
        finally { PrintSending.DialogDelay = oldDelay; }
    }

    [Fact]
    public void SendError_IsRaised()
    {
        if (!HasPrinter()) return;
        var ex = Assert.Throws<InvalidOperationException>(() => OnUi<bool>(form =>
        {
            using var doc = SlowDoc(20, 50, i => { if (i == 12) throw new InvalidOperationException("sürücü hatası"); });
            return PrintSending.Run(doc, form, 20);
        }));
        Assert.Equal("sürücü hatası", ex.Message);
    }
}
