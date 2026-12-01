using System.Buffers.Binary;
using System.Text;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Sentetik Swiss-Manager .TUNx dosyaları (gerçek oyuncu adı yok; TunxReaderTests ile aynı bayt düzeni).</summary>
internal static class TunxSamples
{
    public const ushort Bye = 0xFFFF, NotPaired = 0xFFFE;

    /// <summary>6 oyuncu, 3 tur (3, 3+BAY, 2 masa).</summary>
    public static readonly (ushort, ushort, ushort)[] Three =
    {
        (4, 1, 3), (2, 5, 1), (6, 3, 2),
        (1, 6, 1), (3, 2, 2), (5, Bye, 9), (4, NotPaired, 0),
        (2, 1, 0), (3, 4, 0), (5, NotPaired, 0), (6, NotPaired, 0),
    };

    public static byte[] Build(int players, IEnumerable<(ushort W, ushort B, ushort R)> records, int rounds = 7,
                                 byte type = 0, string name = "Deneme Açık Turnuvası", uint date = 20261128, bool trailer = true,
                                 string category = "A Kategorisi", string chief = "", string deputy = "", string arbiters = "")
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void U16(int v) => w.Write((ushort)v);
        void Str(string s) { U16(s.Length); w.Write(Encoding.Unicode.GetBytes(s)); }
        w.Write(new byte[] { 0x93, 0xFF, 0x89, 0x44 });
        w.Write(new byte[0x6C - 4]);
        Str(name);
        Str(category);
        for (int i = 2; i < 25; i++)
            Str(i switch { 3 => chief, 4 => deputy, 5 => "Deneme Salonu", 6 => arbiters, 14 => "15+5", _ => "" });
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
            BinaryPrimitives.WriteUInt16LittleEndian(num.AsSpan(0x08), i == 1 ? (ushort)0 : (ushort)(2000 - i));
            BinaryPrimitives.WriteUInt16LittleEndian(num.AsSpan(0x0A), (ushort)(1500 - i));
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
}
