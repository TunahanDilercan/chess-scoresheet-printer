using System.Globalization;
using System.Text.RegularExpressions;
using NotasyonOtomasyonu.Core;

namespace NotasyonOtomasyonu.Online;

/// <summary>Bir kategoride verilecek dereceler: ilk N sporcu, kız sporculardan ilk M ve ek ödüller ("EN İYİ KADIN SPORCU").</summary>
public sealed record AwardRule(int Top, int Girls, IReadOnlyList<string> Extras)
{
    public static readonly AwardRule Default = new(3, 0, Array.Empty<string>());
}

/// <summary>Yönergeden okunan ödül kuralı ve dayandığı cümle (kullanıcı doğrulayabilsin).</summary>
public sealed record DirectiveAwards(AwardRule Rule, string Evidence);

/// <summary>
/// Madalya etiketi metinleri: turnuva adı, kategori ve derece ("BİRİNCİSİ", "KIZLAR İKİNCİSİ"). Ödül sayıları
/// turnuva yönergesinden okunabilir ("her kategoride ilk 3 sporcuya madalya", "kız sporculardan ilk 3'e").
/// </summary>
public static class MedalAwards
{
    private static readonly CultureInfo Tr = new("tr-TR");

    private static readonly string[] Ordinals =
    {
        "BİRİNCİSİ", "İKİNCİSİ", "ÜÇÜNCÜSÜ", "DÖRDÜNCÜSÜ", "BEŞİNCİSİ", "ALTINCISI", "YEDİNCİSİ", "SEKİZİNCİSİ", "DOKUZUNCUSU", "ONUNCUSU",
    };

    public const int MaxRank = 10;

    /// <summary>1 → "BİRİNCİSİ" … 10 → "ONUNCUSU"; daha büyük sıra "11.'Sİ" yerine "11." yazılır.</summary>
    public static string Ordinal(int n) => n >= 1 && n <= Ordinals.Length ? Ordinals[n - 1] : n + ".";

    /// <summary>Üst yaydaki turnuva adı: kategori eki ve sondaki "Satranç Turnuvası" atılır, büyük harf.</summary>
    public static string EventLine(string eventName)
    {
        var s = EventGrouping.BaseName(eventName ?? "").Trim();
        var cut = Regex.Replace(s, @"\s+satran[cç]\s+turnuvas[iı]\s*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        if (cut.Length >= 4) s = cut;
        return s.ToUpper(Tr);
    }

    /// <summary>Alt yaydaki kategori adı: "10 Yaş ve Altı Kategorisi" → "10 YAŞ VE ALTI".</summary>
    public static string CategoryLine(string category) => EventGrouping.ShortCategory(category ?? "").Trim().ToUpper(Tr);

    /// <summary>
    /// Kategorinin etiketleri: ilk N, kız kategorisi değilse kızlardan ilk M ("KIZLAR BİRİNCİSİ") ve ek ödüller.
    /// Aynı yazılı etiket iki kez üretilmez.
    /// </summary>
    public static List<MedalLabel> ForCategory(string eventLine, string categoryLine, bool girlsCategory, AwardRule rule)
    {
        var list = new List<MedalLabel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string rank)
        {
            rank = rank.Trim().ToUpper(Tr);
            if (rank.Length > 0 && seen.Add(rank)) list.Add(new MedalLabel(eventLine, categoryLine, rank));
        }
        for (int i = 1; i <= Math.Clamp(rule.Top, 0, MaxRank); i++) Add(Ordinal(i));
        if (!girlsCategory)
            for (int i = 1; i <= Math.Clamp(rule.Girls, 0, MaxRank); i++) Add("KIZLAR " + Ordinal(i));
        foreach (var e in rule.Extras) Add(e);
        return list;
    }

    /// <summary>"EN İYİ KADIN SPORCU; EN GENÇ SPORCU" → iki ek ödül.</summary>
    public static IReadOnlyList<string> SplitExtras(string? text)
        => (text ?? "").Split(new[] { ';', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                       .Select(s => s.ToUpper(Tr)).Distinct().ToList();

    private static readonly Dictionary<string, int> Words = new()
    {
        ["bir"] = 1, ["iki"] = 2, ["uc"] = 3, ["dort"] = 4, ["bes"] = 5, ["alti"] = 6, ["yedi"] = 7, ["sekiz"] = 8, ["dokuz"] = 9, ["on"] = 10,
    };

    private const string Num = @"(\d{1,2}|bir|iki|uc|dort|bes|alti|yedi|sekiz|dokuz|on)\b";

    private static int ParseNum(string s) => int.TryParse(s, out var n) ? n : Words.GetValueOrDefault(s);

    /// <summary>
    /// Yönerge metninden ödül kuralı: ödül/madalya/kupa geçen cümlelerde "ilk 3", "ilk üç", "1., 2. ve 3."
    /// sayısı; "kız sporculardan ilk 3" kız derecesi; "en iyi kız/kadın/bayan sporcu" ek ödül. Bulunamazsa null.
    /// </summary>
    public static DirectiveAwards? FromDirective(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Cümlelere böl (satır sonları PDF'ten gelişigüzel geldiği için boşluğa çevrilir).
        var flat = Regex.Replace(text, @"\s+", " ");
        // "1. 2. ve 3. olanlara" gibi sıra sayılarının noktasında cümle bölünmez.
        var sentences = Regex.Split(flat, @"(?<=[.!?;:])(?<!(?:^|\s|\()\d{1,2}\.)\s+(?=[A-ZÇĞİÖŞÜ0-9(•\-])").Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        int? top = null, girls = null;
        var extras = new List<string>();
        var evidence = new List<string>();
        foreach (var s in sentences)
        {
            var f = EventGrouping.Fold(s);
            if (!Regex.IsMatch(f, @"\b(odul\w*|madalya\w*|kupa\w*|derece\w*)")) continue;
            bool used = false;
            // kız sporculardan ilk 3 / kızlarda ilk üç / bayan sporculara ilk 3
            var g = Regex.Match(f, @"\b(kiz|kizlar|kadin|kadinlar|bayan|bayanlar)\w*(\s+\w+){0,3}?\s+ilk\s+" + Num);
            // "kız ve erkek kategorilerinde ilk 3" / "erkek ve kız sporcularda ilk 5": ayrı kız derecesi değil, genel sıra
            if (g.Success && (g.Value.Contains("erkek") || f[..g.Index].TrimEnd().EndsWith("erkek ve") || f[..g.Index].TrimEnd().EndsWith("erkek,")))
                g = Match.Empty;
            if (g.Success) { girls ??= ParseNum(g.Groups[3].Value); used = true; }
            // en iyi kız/kadın/bayan sporcu
            var best = Regex.Match(f, @"\ben iyi (kiz|kadin|bayan) sporcu");
            if (best.Success)
            {
                extras.Add(best.Groups[1].Value == "kiz" ? "EN İYİ KIZ SPORCU" : best.Groups[1].Value == "bayan" ? "EN İYİ BAYAN SPORCU" : "EN İYİ KADIN SPORCU");
                used = true;
            }
            // genel ilk N: kız ifadesinin dışındaki "ilk N"
            var rest = g.Success ? f.Remove(g.Index, g.Length) : f;
            var t = Regex.Match(rest, @"\bilk\s+" + Num);
            if (t.Success) { top ??= ParseNum(t.Groups[1].Value); used = true; }
            else
            {
                // "1., 2. ve 3. olan sporculara" / "birinci, ikinci ve üçüncü"
                // Yalnız 1'den başlayan ve "ve/ile" ile biten sıra listesi; program tablosundaki "1. Tur 2. Tur … Ödül
                // Töreni" sayılmaz.
                var list = Regex.Match(rest, @"(?<![\d.])1\s*\.\s*,?(?:\s*\d{1,2}\s*\.\s*,?)*\s*(?:ve|ile)\s+(\d{1,2})\s*\.(?!\d)");
                if (list.Success) { top ??= int.Parse(list.Groups[1].Value); used = true; }
                else if (Regex.IsMatch(rest, @"\bbirinci\w*.{0,20}\bikinci\w*.{0,20}\bucuncu")) { top ??= 3; used = true; }
            }
            if (used && evidence.Count < 3) evidence.Add(s.Length > 220 ? s[..220] + "…" : s);
        }
        if (top is null && girls is null && extras.Count == 0) return null;
        return new DirectiveAwards(new AwardRule(Math.Clamp(top ?? 3, 0, MaxRank), Math.Clamp(girls ?? 0, 0, MaxRank), extras.Distinct().ToList()),
                                   string.Join(" … ", evidence));
    }
}
