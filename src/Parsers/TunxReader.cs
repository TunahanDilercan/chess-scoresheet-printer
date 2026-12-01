using System.Buffers.Binary;
using System.Text;
using NotasyonOtomasyonu.Core;

namespace NotasyonOtomasyonu.Parsers;

/// <summary>Bir turun eşleşmeleri (masa sırasıyla) ve o turda eşlenmeyen oyuncu sayısı.</summary>
public sealed record TunxRound(int Round, IReadOnlyList<Pairing> Pairings, int Unpaired);

/// <summary>
/// Swiss-Manager bireysel İsviçre turnuva dosyasının (.TUNx) okunan hâli. <see cref="Rounds"/> yalnız sınırı
/// güvenle belirlenen turlardır; belirlenemeyen tur varsa <see cref="Problem"/> nedenini söyler ve o tur
/// (ve sonrası) listede yer almaz: yanlış masa ya da renk kâğıda basılmasın.
/// </summary>
public sealed record TunxFile(
    string Name,
    string Category,   // Swiss-Manager'daki grup/kategori adı ("A Kategorisi", "10 Yaş ve Altı"); turnuva adında yer almaz
    string? Date,
    int PlannedRounds,
    int PlayerCount,
    IReadOnlyList<Player> Players,
    IReadOnlyList<TunxRound> Rounds,
    string? Problem,
    string? EndDate = null)
{
    public string? ChiefArbiter { get; init; }
    public string? DeputyArbiters { get; init; }
    public string? OtherArbiters { get; init; }
    public string? Venue { get; init; }
    public string? City { get; init; }
    public string? TimeControl { get; init; }
    public IReadOnlyList<(int Round, DateTime? Date, string Time)> Schedule { get; init; } =
        Array.Empty<(int, DateTime?, string)>();

    /// <summary>Turnuva günleri: "28.11.2026 - 29.11.2026" (tek günse yalnız tarih); bugün turnuva günüyse o gün seçilir.</summary>
    public string? DateRange => Date is null ? null : EndDate is { } end && end != Date ? $"{Date} - {end}" : Date;

    /// <summary>Basılabilen son tur (eşleşmesi tam okunan); yoksa 0.</summary>
    public int LastRound => Rounds.Count == 0 ? 0 : Rounds[^1].Round;

    /// <summary>Bir turun eşleşmeleri (programın ortak modeli). Tur okunamadıysa <see cref="ParseException"/>.</summary>
    public Tournament ToTournament(int round)
    {
        var r = Rounds.FirstOrDefault(x => x.Round == round)
            ?? throw new ParseException(Problem is not null && round > LastRound
                ? $"{round}. tur dosyadan güvenle okunamadı: {Problem}"
                : $"{round}. tur dosyada henüz eşlenmemiş.");
        return new Tournament(Name, round, r.Pairings, Date, TournamentSystem.Swiss);
    }
}

/// <summary>
/// Swiss-Manager .TUNx (bireysel İsviçre) dosyasını SALT OKUNUR okur. Biçim: küçük-sonlu (little-endian), yazılar
/// UTF-16 (önde 2 baytlık karakter sayısı), bölümler "?? FF 89 44" işaretleriyle başlar (yapı, MIT lisanslı
/// @echecs/tunx çalışmasına dayanır; tur sınırı ve BAY kuralları gerçek dosyalarla chess-results'a karşı doğrulandı).
/// <list type="bullet">
/// <item>Eşleşme kaydı 21 bayt: beyaz (U16), siyah (U16), sonuç (U16). Masa numarası dosyada YOKTUR: tur içindeki
///   kayıt sırasıdır (Swiss-Manager kayıtları masa sırasıyla yazar).</item>
/// <item>Siyah 0xFFFF = BAY; 0xFFFE = o turda eşlenmeyen oyuncu (masa değil).</item>
/// <item>Tur başına kayıt sayısı SABİT DEĞİLDİR (eşlenmeyenler de kayıt tutar): tur, bütün oyuncular tam birer kez
///   görülünce kapanır.</item>
/// <item>Eşleşmelerdeki numara oyuncu kaydının sırasıdır (1'den başlar; başlangıç sıra no).</item>
/// </list>
/// </summary>
public static class TunxReader
{
    private static readonly byte[] Magic = { 0x93, 0xFF, 0x89, 0x44 };
    private static readonly byte[] ConfigMarker = { 0x95, 0xFF, 0x89, 0x44 };
    private static readonly byte[] PlayerMarker = { 0xA5, 0xFF, 0x89, 0x44 };
    private static readonly byte[] PairingMarker = { 0xB3, 0xFF, 0x89, 0x44 };
    private const int HeaderSize = 0x6C, PlayerStrings = 30, PlayerNumeric = 110, RecordSize = 21;
    private const ushort Bye = 0xFFFF, NotPaired = 0xFFFE;

    /// <summary>
    /// En büyük kabul edilen dosya. Ölçüm: 28 oyuncu/5 tur = 15 KB, 400 oyuncu/11 tur sentetik ≈ 0,7 MB (oyuncu kaydı
    /// ~180 B, eşleşme 21 B). 32 MB, bilinen en büyük açık turnuvaların çok üstünde; daha büyüğü yanlış seçilmiş dosyadır.
    /// </summary>
    public const long MaxFileBytes = 32L * 1024 * 1024;

    /// <summary>Dosya okunurken değişti (Swiss-Manager yazıyor): kısa süre sonra yeniden denenmeli.</summary>
    public sealed class FileChangingException : IOException
    {
        public FileChangingException() : base("Dosya şu an yazılıyor (Swiss-Manager kaydediyor); birazdan yeniden okunacak.") { }
    }

    /// <summary>
    /// Dosyayı salt okunur açar (Swiss-Manager'ın yazmasını, adını değiştirmesini ve silmesini engellemez), belleğe alıp
    /// hemen kapatır ve ayrıştırır. Okuma sırasında boyut ya da değişiklik zamanı değiştiyse <see cref="FileChangingException"/>.
    /// </summary>
    public static TunxFile Read(string path)
    {
        var before = new FileInfo(path);
        if (!before.Exists) throw new ParseException($"Dosya bulunamadı: {path}");
        long len = before.Length;
        if (len > MaxFileBytes)
            throw new ParseException($"Dosya bir Swiss-Manager turnuva dosyası için çok büyük ({len / 1048576.0:0.0} MB); yanlış dosya olabilir.");
        var stamp = before.LastWriteTimeUtc;
        byte[] data;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                       bufferSize: 1, FileOptions.SequentialScan))
        {
            data = new byte[fs.Length];
            fs.ReadExactly(data);
        }
        var after = new FileInfo(path);
        if (!after.Exists || after.Length != len || after.LastWriteTimeUtc != stamp || data.Length != len)
            throw new FileChangingException();
        return Parse(data);
    }

    /// <summary>Bellekteki dosya içeriğini ayrıştırır. Biçim tanınmazsa <see cref="ParseException"/>.</summary>
    public static TunxFile Parse(byte[] b)
    {
        if (b.Length < HeaderSize + 2 || !b.AsSpan(0, 4).SequenceEqual(Magic))
            throw new ParseException("Bu dosya bir Swiss-Manager .TUNx turnuva dosyası değil.");
        int cfg = Find(b, ConfigMarker, 4), ply = Find(b, PlayerMarker, 4), pai = Find(b, PairingMarker, 4);
        if (cfg < 0 || ply < 0 || pai < 0 || !(cfg < ply && ply < pai))
            throw new ParseException("Swiss-Manager dosyasının bölümleri bulunamadı (dosya eksik ya da desteklenmeyen sürüm).");
        int c = cfg + 4;
        Need(b, c + 0x4F);
        int plannedRounds = U16(b, c);
        int type = b[c + 0x0B];
        int n = U16(b, c + 0x13);
        if (type != 0)
            throw new ParseException("Bu dosya bireysel İsviçre turnuvası değil (Berger ve takım dosyaları henüz okunmuyor).");
        if (n > 5000) throw new ParseException("Dosyadaki oyuncu sayısı okunamadı.");

        int pos = HeaderSize;
        var metadata = b.AsSpan(0, cfg);
        string name = Str(metadata, ref pos).Trim();
        string category = Str(metadata, ref pos).Trim();
        // @echecs/tunx metadata indices, verified against saved tournament files.
        var fields = new string?[15];
        for (int i = 2; i < fields.Length && cfg - pos >= 2; i++)
        {
            if (U16(metadata, pos) * 2 > cfg - pos - 2) break;
            fields[i] = Blank(Str(metadata, ref pos));
        }
        string? date = DateOf(U32(b, c + 0x47));
        string? endDate = DateOf(U32(b, c + 0x4B));

        // Oyuncular: 30 yazı + 110 baytlık sayısal blok; bölüm tam eşleşme işaretinde bitmeli (yapı tutarlılığı).
        var players = new List<Player>(n);
        pos = ply + 4;
        for (int i = 0; i < n; i++)
        {
            var s = new string[PlayerStrings];
            for (int k = 0; k < PlayerStrings; k++) s[k] = Str(b, ref pos);
            Need(b, pos + PlayerNumeric);
            int fide = U16(b, pos + 0x08), national = U16(b, pos + 0x0A);
            pos += PlayerNumeric;
            var surname = s[0].Trim();
            var first = s[1].Trim();
            var full = first.Length == 0 ? surname : surname.Length == 0 ? first : $"{surname}, {first}";
            players.Add(new Player(i + 1, full,
                Title: Blank(s[4]), Rating: fide > 0 ? fide : national > 0 ? national : null,
                Federation: Blank(s[10]), Club: Blank(s[9]))
            {
                FideRating = fide > 0 ? fide : null,
                NationalRating = national > 0 ? national : null
            });
        }
        if (pos != pai)
            throw new ParseException("Oyuncu bölümü beklenen yerde bitmiyor (desteklenmeyen Swiss-Manager sürümü olabilir).");

        // Eşleşme bölümü bir sonraki bölüm işaretine ("?? FF 89 44") kadar: gerçek kayıtta beyaz no 0xFF00'ı geçemez.
        var records = new List<(ushort W, ushort B, ushort R)>();
        bool sectionEnded = false;
        for (int o = pai + 4; o + 4 <= b.Length; o += RecordSize)
        {
            if (b[o + 1] == 0xFF && b[o + 2] == 0x89 && b[o + 3] == 0x44) { sectionEnded = true; break; }
            if (o + RecordSize > b.Length) throw new ParseException("Eşleşme bölümü yarım (dosya kesik olabilir).");
            records.Add((U16(b, o), U16(b, o + 2), U16(b, o + 4)));
        }
        // Swiss-Manager eşleşmelerden sonra başka bölümler yazar (gerçek dosyalarda hep var): işaret yoksa dosya kaydedilirken
        // kesilmiştir; son tur eksik okunup tamamlanmış sayılmasın.
        if (!sectionEnded)
            throw new ParseException("Swiss-Manager dosyası yarım kaydedilmiş (dosya sonu eksik); kayıt bitince yeniden okunacak.");

        var (rounds, problem) = SplitRounds(records, n, players);
        return new TunxFile(name, category, date, plannedRounds, n, players, rounds, problem, endDate)
        {
            ChiefArbiter = fields[3], DeputyArbiters = fields[4], OtherArbiters = fields[6],
            Venue = fields[5], City = fields[10], TimeControl = fields[14],
            Schedule = ReadSchedule(b.AsSpan(c, ply - c), plannedRounds)
        };
    }

    /// <summary>
    /// Kayıtları turlara böler: tur, bütün oyuncular tam birer kez görülünce kapanır. Aynı turda bir oyuncu iki kez
    /// geçerse, geçersiz numara görülürse ya da son tur yarım kalırsa o turdan itibaren okuma durur (sorun bildirilir).
    /// </summary>
    internal static (List<TunxRound> Rounds, string? Problem) SplitRounds(IReadOnlyList<(ushort W, ushort B, ushort R)> recs, int n, IReadOnlyList<Player> players)
    {
        var rounds = new List<TunxRound>();
        var seen = new HashSet<int>();
        var pairings = new List<Pairing>();
        int unpaired = 0, board = 0, round = 1;
        foreach (var (w, k, r) in recs)
        {
            if (w < 1 || w > n) return (rounds, $"{round}. turda geçersiz oyuncu numarası ({w}).");
            if (!seen.Add(w)) return (rounds, $"{round}. turun sınırı belirlenemedi (oyuncu {w} iki kez geçiyor).");
            if (k == NotPaired) unpaired++;
            else if (k == Bye) pairings.Add(new Pairing(++board, players[w - 1], null, Round: round, System: TournamentSystem.Swiss));
            else
            {
                if (k < 1 || k > n) return (rounds, $"{round}. turda geçersiz oyuncu numarası ({k}).");
                if (!seen.Add(k)) return (rounds, $"{round}. turun sınırı belirlenemedi (oyuncu {k} iki kez geçiyor).");
                pairings.Add(new Pairing(++board, players[w - 1], players[k - 1], ResultText(r), Round: round, System: TournamentSystem.Swiss));
            }
            if (seen.Count == n)
            {
                rounds.Add(new TunxRound(round, pairings, unpaired));
                round++; seen.Clear(); pairings = new List<Pairing>(); unpaired = 0; board = 0;
            }
        }
        return seen.Count == 0 ? (rounds, null) : (rounds, $"{round}. tur yarım kaydedilmiş ({seen.Count}/{n} oyuncu).");
    }

    /// <summary>
    /// Sonuç kodu → chess-results biçimi ("1 - 0"). Kodlar gerçek dosyalarda chess-results'a karşı doğrulandı:
    /// 1 beyaz kazandı, 2 berabere, 3 siyah kazandı, 4/5 hükmen (+/-), 6 iki taraf hükmen. 0 = henüz oynanmadı; tanınmayan kod boş kalır
    /// (sonuç listesinde uydurma sonuç basılmaz).
    /// </summary>
    internal static string? ResultText(ushort code) => code switch
    {
        1 => "1 - 0",
        2 => "½ - ½",
        3 => "0 - 1",
        4 => "+ - -",
        5 => "- - +",
        6 => "- - -",   // iki taraf da hükmen yenik (gerçek dosyada doğrulandı)
        _ => null
    };

    private static IReadOnlyList<(int Round, DateTime? Date, string Time)> ReadSchedule(ReadOnlySpan<byte> config, int rounds)
    {
        const int roundDataSize = 106, roundDateOffset = 30;
        var schedule = new List<(int, DateTime?, string)>();
        int marker = config.IndexOf(new byte[] { 0xA3, 0xFF, 0x89, 0x44 });
        if (marker < 0) return schedule;
        int pos = marker + 4;
        for (int round = 1; round <= rounds && config.Length - pos >= 2; round++)
        {
            int textBytes = U16(config, pos) * 2;
            if (textBytes > 64 || config.Length - pos < 2 + textBytes + roundDataSize) break;
            string time = Str(config, ref pos).Trim();
            DateTime? date = ParseDate(U32(config, pos + roundDateOffset));
            pos += roundDataSize;
            if (date.HasValue || time.Length > 0) schedule.Add((round, date, time));
        }
        return schedule;
    }

    private static int Find(byte[] b, byte[] marker, int from) => b.AsSpan(from).IndexOf(marker) is var i and >= 0 ? i + from : -1;
    private static void Need(ReadOnlySpan<byte> b, int end) { if (end > b.Length) throw new ParseException("Swiss-Manager dosyası eksik (beklenenden kısa)."); }
    private static ushort U16(ReadOnlySpan<byte> b, int o) { Need(b, o + 2); return BinaryPrimitives.ReadUInt16LittleEndian(b[o..]); }
    private static uint U32(ReadOnlySpan<byte> b, int o) { Need(b, o + 4); return BinaryPrimitives.ReadUInt32LittleEndian(b[o..]); }

    private static string Str(ReadOnlySpan<byte> b, ref int pos)
    {
        int count = U16(b, pos);
        pos += 2;
        Need(b, pos + count * 2);
        var s = Encoding.Unicode.GetString(b.Slice(pos, count * 2));
        pos += count * 2;
        return s;
    }

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>YYYYMMDD → "dd.MM.yyyy" (geçersizse null).</summary>
    private static string? DateOf(uint v) => ParseDate(v)?.ToString("dd.MM.yyyy");

    private static DateTime? ParseDate(uint v)
    {
        int y = (int)(v / 10000), m = (int)(v / 100 % 100), d = (int)(v % 100);
        if (y < 1990 || y > 2100 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return null;
        return new DateTime(y, m, d);
    }
}
