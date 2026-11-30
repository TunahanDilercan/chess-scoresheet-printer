using System.Net;
using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using Xunit;

namespace NotasyonOtomasyonu.Tests;

/// <summary>Berger: bütün turlar tek sayfada; turlar art arda istenince sayfa bir kez indirilir, F5 tazeler.</summary>
public class RoundRobinFetchTests
{
    private sealed class Counting : HttpMessageHandler
    {
        public int Calls;
        private readonly string _html;
        public Counting(string html) => _html = html;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_html, System.Text.Encoding.UTF8, "text/html") });
        }
    }

    [Fact]
    public async Task AllRounds_OneDownload_RefreshDownloadsAgain()
    {
        var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "roundrobin_all_rounds.html"), System.Text.Encoding.UTF8);
        var handler = new Counting(html);
        using var http = new HttpClient(handler);
        using var client = new ChessResultsClient(http);
        using var svc = new ChessResultsService(client);
        int max = ChessResultsParser.ParseRoundSections(html).Where(s => s.Round is not null).Max(s => s.Round!.Value);
        var rounds = new List<Tournament>();
        for (int r = 1; r <= max; r++) rounds.Add(await svc.GetPairingsAsync(1510313, r, TournamentSystem.RoundRobin));
        Assert.Equal(1, handler.Calls);
        Assert.Equal(Enumerable.Range(1, max), rounds.Select(t => t.RoundNo));
        Assert.All(rounds, t => Assert.NotEmpty(t.Pairings));
        Assert.NotEqual(rounds[0].Pairings[0].White.Name + rounds[0].Pairings[0].Black?.Name,
                        rounds[1].Pairings[0].White.Name + rounds[1].Pairings[0].Black?.Name);   // her tur kendi bölümü
        svc.ForgetPages();
        await svc.GetPairingsAsync(1510313, 1, TournamentSystem.RoundRobin);
        Assert.Equal(2, handler.Calls);
    }
}
