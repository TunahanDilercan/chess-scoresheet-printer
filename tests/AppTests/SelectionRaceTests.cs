using System.Net;
using System.Reflection;
using NotasyonOtomasyonu.App;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

public sealed class SelectionRaceTests
{
    private const string OnlineHtml = """
        <html><body><h2>Sentetik çevrimiçi turnuva</h2><table>
          <tr class="CRg1"><th>Masa</th><th>Beyaz</th><th>Sonuç</th><th>Siyah</th></tr>
          <tr class="CRng1"><td>1</td><td>Çevrimiçi Beyaz</td><td></td><td>Çevrimiçi Siyah</td></tr>
        </table></body></html>
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateResponseMustNotReplaceTheNewSelection(bool switchToFile)
    {
        Exception? error = null;
        var sta = new Thread(() =>
        {
            try { CheckSelection(switchToFile); }
            catch (Exception ex) { error = ex; }
        });
        sta.IsBackground = true;
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(TimeSpan.FromSeconds(10)), "STA test timeout");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static void CheckSelection(bool switchToFile)
    {
        var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
        var dir = Path.Combine(AppContext.BaseDirectory, "race-config", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", dir);
        try
        {
            AppPaths.Init(AppContext.BaseDirectory);
            var httpHandler = new PendingPairings();
            using var http = new HttpClient(httpHandler);
            using var client = new ChessResultsClient(http);
            using var online = new ChessResultsService(client);
            using var app = new MainForm();
            Field<ChessResultsService>(app, "_online").Dispose();
            Info("_online").SetValue(app, online);
            Info("_eventTnr").SetValue(app, 9001);
            var round = Field<NumericUpDown>(app, "numRound");
            round.Value = 1;
            var categories = Field<FlowLayoutPanel>(app, "flowCategories");
            categories.Controls.Add(new RadioButton { Checked = true, Tag = new CategoryRef(9001, "A", true) });
            var rounds = Field<FlowLayoutPanel>(app, "flowRounds");
            rounds.Controls.Add(new RadioButton { Checked = true, Tag = 1 });

            Assert.Equal("Çevrimiçi Beyaz", ChessResultsParser.ParsePairings(OnlineHtml, 9001, 1).Pairings.Single().White.Name);
            var pending = (Task)Call(app, "SyncPairingsAsync", false)!;
            Assert.NotNull(httpHandler.LastRequest);
            Assert.False(pending.IsCompleted);

            var current = new Tournament("Yeni etkin veri", 1,
                new[] { new Pairing(1, new Player(1, "Yeni Beyaz"), new Player(2, "Yeni Siyah")) });
            if (switchToFile)
            {
                Info("_fileTournament").SetValue(app, current);
                Field<RadioButton>(app, "rbFile").Checked = true;
                Field<RadioButton>(app, "rbOnline").Checked = false;
                Assert.Equal("Dosya", Field<RadioButton>(app, "rbFile").Text);
            }
            else
            {
                ((RadioButton)categories.Controls[0]).Checked = false;
                categories.Controls.Add(new RadioButton { Checked = true, Tag = new CategoryRef(9002, "B", true) });
                Call(app, "ShowPairings", current);
            }
            Assert.Equal("Yeni Beyaz", Field<Tournament>(app, "_gridTournament").Pairings.Single().White.Name);

            httpHandler.Complete(OnlineHtml);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!pending.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(4))
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Assert.True(pending.IsCompleted, "Delayed response did not finish");
            pending.GetAwaiter().GetResult();
            Assert.Equal("Yeni Beyaz", Field<Tournament>(app, "_gridTournament").Pairings.Single().White.Name);
        }
        finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", prior); }
    }

    [Fact]
    public void BulkFetch_PinsRoundAndMetadata_AndRejectsReturningToOldSource()
    {
        Exception? error = null;
        var sta = new Thread(() => { try { CheckPinnedRound(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(TimeSpan.FromSeconds(10)), "STA test timeout");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static void CheckPinnedRound()
    {
        var prior = Environment.GetEnvironmentVariable("CSP_CONFIG_DIR");
        Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", Path.Combine(AppContext.BaseDirectory, "race-config", Guid.NewGuid().ToString("N")));
        try
        {
            AppPaths.Init(AppContext.BaseDirectory);
            var handler = new PendingPairings();
            using var http = new HttpClient(handler);
            using var client = new ChessResultsClient(http);
            using var online = new ChessResultsService(client);
            using var app = new MainForm();
            Field<ChessResultsService>(app, "_online").Dispose();
            Info("_online").SetValue(app, online);
            var cache = Field<Dictionary<int, (int Max, int Current, TournamentSystem System)>>(app, "_roundCache");
            cache[9001] = (7, 5, TournamentSystem.Swiss);
            var rounds = Field<FlowLayoutPanel>(app, "flowRounds");
            var r2 = new RadioButton { Checked = true, Tag = 2 };
            var r3 = new RadioButton { Tag = 3 };
            rounds.Controls.Add(r2);
            rounds.Controls.Add(r3);
            Field<RadioButton>(app, "rbOnline").Checked = true;

            r3.Checked = true;   // önceki kategori çekilirken kullanıcı turu 3 yaptı; işlem başında sabitlenen tur 2
            Assert.Equal(3, (int)typeof(MainForm).GetMethod("SelectedRound", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, null)!);
            var meta = Field<AppConfig>(app, "_config").Tournament;
            meta.Name = "İlk test turnuvası";
            meta.Date = "28.11.2026";
            var source = Call(app, "CaptureOnlinePrintSource")!;
            var pending = (Task<Tournament>)typeof(MainForm).GetMethod("FetchCategoryAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(app, new object?[] { new CategoryRef(9001, "A", true), null, 2, source })!;
            Assert.Contains("rd=2", handler.LastRequest!.ToString());
            Assert.True((bool)Call(app, "ContinueOnlinePrint", source)!);

            Field<RadioButton>(app, "rbFile").Checked = true;
            Field<RadioButton>(app, "rbOnline").Checked = true;
            meta.Name = "Yeni test turnuvası";
            meta.Date = "29.11.2026";
            handler.Complete(OnlineHtml);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!pending.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(4))
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Assert.True(pending.IsCompleted, "Delayed print response did not finish");
            var tournament = pending.GetAwaiter().GetResult();
            Assert.Equal("İlk test turnuvası", tournament.Name);
            Assert.Equal("28.11.2026", tournament.Date);
            Assert.Equal(2, tournament.RoundNo);
            Assert.False((bool)Call(app, "ContinueOnlinePrint", source)!);
        }
        finally { Environment.SetEnvironmentVariable("CSP_CONFIG_DIR", prior); }
    }

    private static FieldInfo Info(string name) => typeof(MainForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static T Field<T>(MainForm app, string name) => (T)Info(name).GetValue(app)!;
    private static object? Call(MainForm app, string name, params object[] values)
        => typeof(MainForm).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, values);

    private sealed class PendingPairings : HttpMessageHandler
    {
        private readonly TaskCompletionSource<HttpResponseMessage> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Uri? LastRequest { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request.RequestUri;
            return _response.Task.WaitAsync(ct);
        }
        public void Complete(string html) => _response.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html")
        });
    }
}
