using System.Drawing;
using NotasyonOtomasyonu.App.Overlay;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>PDF için sayfa anahtarı dizini: her anahtar bir kez okunur, sıra ve tekrarlar korunur.</summary>
public class PagedKeyIndexTests
{
    private sealed class Counting : IPagedOutput
    {
        private readonly Func<int, object> _key;
        public int Reads;
        public Counting(int pages, Func<int, object> key) { PageCount = pages; _key = key; }
        public string DocumentName => "deneme";
        public SizeF PageSizePt => new(595, 842);
        public bool Landscape => false;
        public int PageCount { get; }
        public object PageKey(int page) { Reads++; return _key(page); }
        public void DrawPage(Graphics g, int page) { }
    }

    [Fact]
    public void TwoThousandDistinctKeys_EachReadOnce()
    {
        var o = new Counting(2000, i => i);
        var (keys, first) = PagedOutput.KeyIndex(o);
        Assert.Equal(2000, o.Reads);             // eskiden 2.001.000
        Assert.Equal(2000, keys.Count);
        Assert.Equal(1234, first[1234]);
    }

    [Fact]
    public void RepeatedPages_KeepOrderAndCount_FirstIndexWins()
    {
        // masa kartı adetleri: A A B A C C
        var seq = new[] { "A", "A", "B", "A", "C", "C" };
        var (keys, first) = PagedOutput.KeyIndex(new Counting(seq.Length, i => seq[i]));
        Assert.Equal(seq, keys.Cast<string>());
        Assert.Equal(3, first.Count);
        Assert.Equal(0, first["A"]);
        Assert.Equal(2, first["B"]);
        Assert.Equal(4, first["C"]);
    }
}
