using System.Buffers.Binary;
using System.Text;
using NotasyonOtomasyonu.Online;
using NotasyonOtomasyonu.Parsers;
using Xunit;

namespace NotasyonOtomasyonu.Tests;

/// <summary>
/// Swiss-Manager .TUNx okuyucusu. Testler, gerçek oyuncu adı içermeyen SENTETİK dosyalarla çalışır (aynı bayt
/// düzeni: başlık, bölüm işaretleri, UTF-16 yazılar, 21 baytlık eşleşme kayıtları). Gerçek bir dosyayla chess-results
/// karşılaştırması yalnız yerelde, CSP_TUNX_SAMPLE ve CSP_TUNX_TNR verilince çalışır.
/// </summary>
public class TunxReaderTests
{
    private const ushort Bye = 0xFFFF, NotPaired = 0xFFFE;

    /// <summary>Sentetik .TUNx üretir. records: (beyaz, siyah, sonuç); siyah 0xFFFF BAY, 0xFFFE eşlenmeyen.</summary>
    internal static byte[] Build(int players, IEnumerable<(ushort W, ushort B, ushort R)> records, int rounds = 7,
                                 byte type = 0, string name = "Deneme Açık Turnuvası", uint date = 20261128, bool trailer = true,
                                 string category = "A Kategorisi")
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void U16(int v) => w.Write((ushort)v);
        void Str(string s) { U16(s.Length); w.Write(Encoding.Unicode.GetBytes(s)); }
        w.Write(new byte[] { 0x93, 0xFF, 0x89, 0x44 });
        w.Write(new byte[0x6C - 4]);
        Str(name);
        Str(category);
        for (int i = 2; i < 25; i++) Str("");
        w.Write(new byte[] { 0x95, 0xFF, 0x89, 0x44 });
        var cfg = new byte[0x60];
        BinaryPrimitives.WriteUInt16LittleEndian(cfg, (ushort)rounds);
        cfg[0x0B] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(cfg.AsSpan(0x13), (ushort)players);
        BinaryPrimitives.WriteUInt32LittleEndian(cfg.AsSpan(0x47), date);
        w.Write(cfg);
        w.Write(new byte[] { 0xA5, 0xFF, 0x89, 0x44 });
        for (int i = 1; i <= players; i++)
        {
            for (int s = 0; s < 30; s++)
                Str(s switch { 0 => $"OYUNCU{i:00}", 1 => "Deneme", 9 => "Kulüp", 10 => "TUR", _ => "" });
            var num = new byte[110];
            BinaryPrimitives.WriteUInt16LittleEndian(num.AsSpan(0x08), (ushort)(2000 - i));
            w.Write(num);
        }
        w.Write(new byte[] { 0xB3, 0xFF, 0x89, 0x44 });
        foreach (var (a, b, r) in records)
        {
            U16(a); U16(b); U16(r);
            w.Write(new byte[15]);
        }
        if (trailer)
        {
            w.Write(new byte[] { 0xD3, 0xFF, 0x89, 0x44 });   // sonraki bölüm: kayıt sanılmamalı
            w.Write(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0, 0, 0, 0, 0, 0, 0, 0 });
            w.Write(new byte[] { 0xE3, 0xFF, 0x89, 0x44 });
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Gerçek dosyadaki düzen (küçültülmüş): 6 oyuncu; 1. tur 3 masa; 2. tur 2 masa + BAY; 3. turda 2 eşlenmeyen
    /// (kayıt sayısı turdan tura değişir: 3, 3, 4).
    /// </summary>
    private static readonly (ushort, ushort, ushort)[] Sample =
    {
        (4, 1, 3), (2, 5, 1), (6, 3, 2),                              // tur 1: 3 kayıt
        (1, 6, 1), (3, 2, 2), (5, Bye, 9), (4, NotPaired, 0),          // tur 2: 2 masa + BAY + 1 eşlenmeyen → 4 kayıt
        (2, 1, 0), (3, 4, 0), (5, NotPaired, 0), (6, NotPaired, 0),    // tur 3: 2 masa + 2 eşlenmeyen → 4 kayıt
    };

    [Fact]
    public void RoundsCloseWhenEveryPlayerSeenOnce_NotByFixedSize()
    {
        var f = TunxReader.Parse(Build(6, Sample));
        Assert.Null(f.Problem);
        Assert.Equal(new[] { 1, 2, 3 }, f.Rounds.Select(r => r.Round));
        Assert.Equal(new[] { 3, 3, 2 }, f.Rounds.Select(r => r.Pairings.Count));   // BAY masa sayılır, eşlenmeyen sayılmaz
        Assert.Equal(new[] { 0, 1, 2 }, f.Rounds.Select(r => r.Unpaired));
        Assert.Equal(3, f.LastRound);
    }

    [Fact]
    public void BoardIsRecordOrder_ColoursAndNamesFromPlayerRecords()
    {
        var f = TunxReader.Parse(Build(6, Sample));
        var t = f.ToTournament(1);
        Assert.Equal("Deneme Açık Turnuvası", t.Name);
        Assert.Equal("A Kategorisi", f.Category);
        Assert.Equal("28.11.2026", f.DateRange);   // sentetik dosyada bitiş tarihi yok: tek gün
        Assert.Equal("28.11.2026", t.Date);
        Assert.Equal(new[] { 1, 2, 3 }, t.Pairings.Select(p => p.Board));
        Assert.Equal("OYUNCU04, Deneme", t.Pairings[0].White.Name);
        Assert.Equal("OYUNCU01, Deneme", t.Pairings[0].Black!.Name);
        Assert.Equal(1, t.Pairings[0].Black!.StartNo);
        Assert.Equal(1999, t.Pairings[0].Black!.Rating);
        Assert.Equal("Kulüp", t.Pairings[0].White.Club);
    }

    [Fact]
    public void TwoDayTournament_GivesADateRange()
    {
        var data = Build(6, Sample, date: 20261128);
        int cfg = data.AsSpan().IndexOf(new byte[] { 0x95, 0xFF, 0x89, 0x44 }) + 4;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(cfg + 0x4B), 20261129);
        var f = TunxReader.Parse(data);
        Assert.Equal("28.11.2026 - 29.11.2026", f.DateRange);
        Assert.Equal(2, NotasyonOtomasyonu.Core.TournamentDates.Parse(f.DateRange).Count);   // iki gün de seçilebilir
    }

    [Theory]
    [InlineData(1, "1 - 0")]
    [InlineData(2, "½ - ½")]
    [InlineData(3, "0 - 1")]
    [InlineData(4, "+ - -")]
    [InlineData(5, "- - +")]
    [InlineData(6, "- - -")]
    [InlineData(0, null)]     // henüz oynanmadı
    [InlineData(7, null)]     // tanınmayan kod: uydurma sonuç yok
    public void ResultCodes_MatchChessResults(int code, string? expected)
    {
        var recs = new (ushort, ushort, ushort)[] { (4, 1, (ushort)code), (2, 5, 1), (6, 3, 2) };
        Assert.Equal(expected, TunxReader.Parse(Build(6, recs)).ToTournament(1).Pairings[0].Result);
    }

    [Fact]
    public void MissingFooter_IsAHalfSave_NotACleanFile()
    {
        var full = Build(6, Sample);
        int footer = full.AsSpan().IndexOf(new byte[] { 0xD3, 0xFF, 0x89, 0x44 });
        Assert.Contains("yarım", Assert.Throws<ParseException>(() => TunxReader.Parse(full[..(footer + 3)])).Message);
        Assert.Contains("yarım", Assert.Throws<ParseException>(() => TunxReader.Parse(full[..footer])).Message);   // son kayıtla bitiyor
        Assert.Throws<ParseException>(() => TunxReader.Parse(Build(6, Sample, trailer: false)));
    }

    [Fact]
    public void OversizedFile_IsRejectedBeforeReading()
    {
        var path = Path.Combine(Path.GetTempPath(), $"csp-big-{Guid.NewGuid():N}.TUNX");
        using (var fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(TunxReader.MaxFileBytes + 1);
        try { Assert.Contains("çok büyük", Assert.Throws<ParseException>(() => TunxReader.Read(path)).Message); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Bye_IsFFFF_UnpairedFFFE_IsNotABoard()
    {
        var r2 = TunxReader.Parse(Build(6, Sample)).ToTournament(2).Pairings;
        Assert.Equal(3, r2.Count);
        Assert.True(r2[2].IsBye);
        Assert.Equal(3, r2[2].Board);                       // BAY gerçek masalardan sonra
        Assert.Equal("OYUNCU05, Deneme", r2[2].White.Name);
        Assert.DoesNotContain(r2, p => p.White.StartNo == 4);   // eşlenmeyen oyuncu listede yok
    }

    [Fact]
    public void NextSectionMarker_IsNotReadAsARecord()
    {
        var f = TunxReader.Parse(Build(6, Sample, trailer: true));
        Assert.Null(f.Problem);
        Assert.Equal(3, f.Rounds.Count);
    }

    [Fact]
    public void HalfSavedLastRound_IsNotPrintable()
    {
        var f = TunxReader.Parse(Build(6, Sample.Take(9)));   // 3. turun 2 kaydı eksik
        Assert.Equal(2, f.LastRound);
        Assert.Contains("yarım", f.Problem);
        var ex = Assert.Throws<ParseException>(() => f.ToTournament(3));
        Assert.Contains("güvenle okunamadı", ex.Message);
    }

    [Fact]
    public void PlayerTwiceInARound_StopsReadingFromThatRound()
    {
        var bad = Sample.Take(3).Concat(new (ushort, ushort, ushort)[] { (1, 6, 0), (6, 2, 0) }).Concat(Sample.Skip(7));
        var f = TunxReader.Parse(Build(6, bad));
        Assert.Equal(1, f.LastRound);
        Assert.Contains("sınırı belirlenemedi", f.Problem);
    }

    [Fact]
    public void InvalidPlayerNumber_StopsReading()
    {
        var f = TunxReader.Parse(Build(6, Sample.Take(3).Append(((ushort)9, (ushort)1, (ushort)0))));
        Assert.Equal(1, f.LastRound);
        Assert.Contains("geçersiz", f.Problem);
    }

    [Fact]
    public void NotYetPairedRound_SaysSo()
    {
        var ex = Assert.Throws<ParseException>(() => TunxReader.Parse(Build(6, Sample)).ToTournament(5));
        Assert.Contains("henüz eşlenmemiş", ex.Message);
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    public void NonSwiss_IsRejected(byte type)
        => Assert.Contains("İsviçre", Assert.Throws<ParseException>(() => TunxReader.Parse(Build(6, Sample, type: type))).Message);

    [Fact]
    public void NotATunxFile_OrTruncated_IsRejectedClearly()
    {
        Assert.Throws<ParseException>(() => TunxReader.Parse(Encoding.UTF8.GetBytes("Masa;Beyaz;Siyah\n1;A;B")));
        var full = Build(6, Sample);
        Assert.Throws<ParseException>(() => TunxReader.Parse(full[..(full.Length / 2)]));
    }

    [Fact]
    public void Read_IsReadOnly_WorksWhileSwissManagerHoldsTheFileOpen_AndChangesNothing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"csp-tunx-{Guid.NewGuid():N}.TUNX");
        File.WriteAllBytes(path, Build(6, Sample));
        var stamp = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        var bytes = File.ReadAllBytes(path);
        try
        {
            // Swiss-Manager dosyayı yazmak için açık tutuyor (okumaya izin vererek)
            using (var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Assert.Equal(3, TunxReader.Read(path).LastRound);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
            // okuma sırasında başkası silebilir/yeniden adlandırabilir (kilit tutulmaz)
            File.Move(path, path + ".yeni");
            File.Move(path + ".yeni", path);
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// YEREL doğrulama: gerçek Swiss-Manager dosyaları chess-results'taki aynı turnuvalarla masa masa karşılaştırılır
    /// (masa, beyaz ve siyahın sıra no'su VE adı, BAY, masa sayısı). CSP_TUNX_SAMPLES = "yol|tnr;yol|tnr" (ya da eski
    /// CSP_TUNX_SAMPLE + CSP_TUNX_TNR) verilmezse çalışmaz. Rapor depo dışına (TEMP) yazılır; gerçek dosya depoya girmez.
    /// </summary>
    [Fact]
    public async Task Local_RealFiles_MatchChessResults_BoardByBoard()
    {
        var spec = Environment.GetEnvironmentVariable("CSP_TUNX_SAMPLES");
        if (spec is null && Environment.GetEnvironmentVariable("CSP_TUNX_SAMPLE") is { } one && Environment.GetEnvironmentVariable("CSP_TUNX_TNR") is { } t1)
            spec = one + "|" + t1;
        if (string.IsNullOrWhiteSpace(spec)) return;
        using var online = new ChessResultsService();
        var report = new List<string>();
        int mismatches = 0, results = 0;
        foreach (var item in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split('|');
            var path = parts[0];
            int tnr = int.Parse(parts[1]);
            var hashBefore = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            var timeBefore = File.GetLastWriteTimeUtc(path);
            var f = TunxReader.Read(path);
            report.Add($"== {Path.GetFileName(path)} (#{tnr}): {f.PlayerCount} oyuncu, {f.Rounds.Count}/{f.PlannedRounds} tur okundu; sorun: {f.Problem ?? "yok"}");
            foreach (var r in f.Rounds)
            {
                var web = (await online.GetPairingsAsync(tnr, r.Round)).Pairings;
                var mine = r.Pairings;
                report.Add($"tur {r.Round}: dosya {mine.Count(p => !p.IsBye)} masa + {mine.Count(p => p.IsBye)} BAY, {r.Unpaired} eşlenmeyen; site {web.Count(p => !p.IsBye)} masa + {web.Count(p => p.IsBye)} BAY");
                if (web.Count(p => !p.IsBye) != mine.Count(p => !p.IsBye)) { mismatches++; report.Add("  ✗ masa sayısı farklı"); }
                foreach (var w in web)
                {
                    var m = w.IsBye ? mine.FirstOrDefault(p => p.IsBye && SamePlayer(p.White, w.White)) : mine.FirstOrDefault(p => p.Board == w.Board);
                    string? why = m is null ? "dosyada yok"
                        : !SamePlayer(m.White, w.White) ? $"beyaz: dosya {m.White.StartNo} {Key(m.White.Name)} / site {w.White.StartNo} {Key(w.White.Name)}"
                        : !w.IsBye && (m.Black is null || !SamePlayer(m.Black, w.Black!)) ? $"siyah: dosya {m.Black?.StartNo} {Key(m.Black?.Name)} / site {w.Black!.StartNo} {Key(w.Black!.Name)}"
                        : null;
                    if (why is null && m is not null && !w.IsBye && Res(w.Result) is { Length: > 0 } wr)
                    {
                        results++;
                        if (Res(m.Result) != wr) why = $"sonuç: dosya '{m.Result}' / site '{w.Result}'";
                    }
                    if (why is not null) { mismatches++; report.Add($"  ✗ masa {w.BoardText}{(w.IsBye ? " (BAY)" : "")}: {why}"); }
                }
            }
            var hashAfter = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            bool same = hashBefore == hashAfter && timeBefore == File.GetLastWriteTimeUtc(path);
            report.Add($"özet ve son yazma zamanı aynı: {same}");
            if (!same) mismatches++;
        }
        report.Add($"karşılaştırılan sonuç: {results}");
        report.Add($"uyuşmazlık: {mismatches}");
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "csp-tunx-karsilastirma.txt"), report);
        Assert.Equal(0, mismatches);
    }

    /// <summary>Aynı oyuncu: sıra no ve ad (büyük/küçük harf, Türkçe harf, virgül ve ad/soyad sırası farkı gözetilmeden).</summary>
    private static bool SamePlayer(NotasyonOtomasyonu.Core.Player a, NotasyonOtomasyonu.Core.Player b)
        => a.StartNo == b.StartNo && Key(a.Name) == Key(b.Name);

    /// <summary>Sonuç karşılaştırması için: boşluksuz, "½" ve "1/2" aynı.</summary>
    private static string Res(string? r) => (r ?? "").Replace(" ", "").Replace("1/2", "½");

    private static string Key(string? name)
    {
        var s = (name ?? "").ToUpper(new System.Globalization.CultureInfo("tr-TR"))
            .Replace('Ç', 'C').Replace('Ğ', 'G').Replace('İ', 'I').Replace('Ö', 'O').Replace('Ş', 'S').Replace('Ü', 'U');
        // Ad sırası siteden siteye değişir ("Soyad, Ad" / "Ad Soyad"): kelimeler sıralanıp karşılaştırılır.
        var words = new string(s.Select(ch => char.IsLetter(ch) ? ch : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", words.OrderBy(w => w, StringComparer.Ordinal));
    }
}
