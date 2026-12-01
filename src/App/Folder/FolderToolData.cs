using NotasyonOtomasyonu.Core;
using NotasyonOtomasyonu.Online;
using NotasyonOtomasyonu.Parsers;

namespace NotasyonOtomasyonu.App.Folder;

/// <summary>Bir çıktı hazırlanırken aynı klasör taramasının geçerli dosyalarını kullanır.</summary>
internal sealed class FolderToolData(
    int eventKey, string eventName, IReadOnlyList<(CategoryRef Category, TunxFile File)> categories, int unavailableCount)
{
    public int EventKey { get; } = eventKey;
    public string EventName { get; } = eventName;
    public int UnavailableCount { get; } = unavailableCount;
    public IReadOnlyList<(CategoryRef Category, TunxFile File)> Categories { get; } = categories;

    public TunxFile FileFor(int key) => Categories.First(c => c.Category.Tnr == key).File;

    public IReadOnlyDictionary<string, string> Info()
    {
        var sources = Categories.OrderByDescending(c => c.Category.IsCurrent).Select(c => c.File);
        var info = new Dictionary<string, string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) info[key] = value;
        }
        string Roles(Func<TunxFile, string?> pick)
            => string.Join("; ", sources.SelectMany(f => (pick(f) ?? "").Split(new[] { ';', '\n', '\r' },
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase));
        Add("Başhakem", Roles(f => f.ChiefArbiter));
        Add("Başhakem Yardımcısı", Roles(f => f.DeputyArbiters));
        Add("Hakem", Roles(f => f.OtherArbiters));
        Add("Yer", sources.Select(f => f.Venue ?? f.City).FirstOrDefault(place => place is not null));
        Add("Zaman kontrolü", sources.Select(f => f.TimeControl).FirstOrDefault(tempo => tempo is not null));
        var dates = sources.SelectMany(f => TournamentDates.Parse(f.DateRange)).Order().ToList();
        if (dates.Count > 0)
            Add("Tarih", dates[0] == dates[^1] ? $"{dates[0]:dd.MM.yyyy}" : $"{dates[0]:dd.MM.yyyy} - {dates[^1]:dd.MM.yyyy}");
        return info;
    }

    // Bir tur numarasının tek tarih/saat hücresi var. Kategoriler farklı saatteyse hücreyi boş bırak.
    public List<(int Round, DateTime? Date, string Time)> Schedule()
        => Categories.SelectMany(c => c.File.Schedule).GroupBy(r => r.Round)
            .Where(g => g.Select(r => (r.Date, r.Time.Replace('.', ':'))).Distinct().Count() == 1)
            .Select(g => g.First()).OrderBy(r => r.Round).ToList();

    public static int LastResultRound(TunxFile f)
        => f.Rounds.LastOrDefault(r => r.Pairings.Any(p => !p.IsBye)
            && r.Pairings.All(p => p.IsBye || !string.IsNullOrWhiteSpace(p.Result)))?.Round ?? 0;

    public static string? RoundWhen(TunxFile file, int round)
    {
        var slot = file.Schedule.FirstOrDefault(r => r.Round == round);
        var parts = new[] { slot.Date?.ToString("dd.MM.yyyy"), slot.Time }.Where(s => !string.IsNullOrWhiteSpace(s));
        var value = string.Join(" • ", parts);
        return value.Length > 0 ? value : null;
    }

    public EndReportData Participation(DateTime reportDate)
    {
        var data = new EndReportData();
        data.Values["RAPOR_TARIHI"] = reportDate.ToString("dd.MM.yyyy");
        data.Values["SPORCU_SAYISI"] = Categories.Sum(c => c.File.PlayerCount).ToString();
        data.Lists["katilim"] = Categories.Select(c =>
        {
            int completed = LastResultRound(c.File);
            return new Dictionary<string, string>
            {
                ["kategori"] = c.Category.Name,
                ["sporcu"] = c.File.PlayerCount.ToString(),
                ["tur"] = completed > 0 ? $"{completed}/{c.File.PlannedRounds}" : ""
            };
        }).ToList();
        return data;
    }
}
