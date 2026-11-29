using System.Net;
using System.Reflection;
using NotasyonOtomasyonu.App;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

public sealed class RoundOrderingTests
{
    [Fact]
    public void ReturningToACategoryDoesNotAcceptItsOlderRoundInfo()
    {
        Exception? failure = null;
        var sta = new Thread(() =>
        {
            try { CheckRoundOrdering(); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(TimeSpan.FromSeconds(12)), "STA test timeout");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void CheckRoundOrdering()
    {
        var previous = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
        var dir = Path.Combine(AppContext.BaseDirectory, "round-order-config", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", dir);
        try
        {
            AppPaths.Init(AppContext.BaseDirectory);
            var handler = new RoundInfoRequests();
            using var http = new HttpClient(handler);
            using var client = new ChessResultsClient(http);
            using var service = new ChessResultsService(client);
            using var app = new MainForm();
            ((ChessResultsService)Field("_online").GetValue(app)!).Dispose();
            Field("_online").SetValue(app, service);
            Field("_eventTnr").SetValue(app, 9001);
            ((RadioButton)Field("rbOnline").GetValue(app)!).Checked = true;
            var categories = (FlowLayoutPanel)Field("flowCategories").GetValue(app)!;
            var a = new RadioButton { Tag = new CategoryRef(9001, "A", true), Checked = true };
            var b = new RadioButton { Tag = new CategoryRef(9002, "B", true) };
            categories.Controls.Add(a);
            categories.Controls.Add(b);

            var older = (Task<int>)Call(app, "UpdateRoundsForCategoryAsync", 9001)!;
            a.Checked = false;
            b.Checked = true;
            b.Checked = false;
            a.Checked = true;
            var newer = (Task<int>)Call(app, "UpdateRoundsForCategoryAsync", 9001)!;
            Assert.Equal(2, handler.Pending.Count);

            handler.Complete(1, 3);
            Pump(newer);
            Assert.Equal(3, newer.Result);
            Assert.Equal(3, (int)Call(app, "SelectedRound")!);

            handler.Complete(0, 2);
            Pump(older);
            Assert.Equal(3, (int)Call(app, "SelectedRound")!);
        }
        finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", previous); }
    }

    private static FieldInfo Field(string name) => typeof(MainForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static object? Call(MainForm app, string name, params object[] arguments)
        => typeof(MainForm).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, arguments);

    private static void Pump(Task task)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(4))
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Assert.True(task.IsCompleted, "Response did not finish");
        task.GetAwaiter().GetResult();
    }

    private sealed class RoundInfoRequests : HttpMessageHandler
    {
        public List<TaskCompletionSource<HttpResponseMessage>> Pending { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending.Add(response);
            return response.Task.WaitAsync(cancellationToken);
        }

        public void Complete(int index, int round) => Pending[index].SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"<html><body><h2>Sentetik turnuva</h2><a href='/tnr9001.aspx?rd={round}'>Tur{round}/7</a></body></html>", System.Text.Encoding.UTF8, "text/html")
        });
    }
}
