namespace NotasyonOtomasyonu.Core;

/// <summary>
/// Hazır GSB logolu yapışkanlı A4 madalya etiketi kağıdı: 40 mm çaplı 24 yuvarlak etiket (4 sütun × 6 satır).
/// Ölçüler 300 dpi taramadan çıkarıldı (2026-11-28): 24 etiketin kesim çizgisine çember oturtuldu, ızgara en küçük
/// kareler ile bulundu. Kesimler düzenli bir ızgarada (sapma &lt; 0,3 mm); kırmızı amblem ise her etikette kesimden
/// ortalama 1,67 mm sola, 0,29 mm aşağı kaymış basılmış (etiketten etikete ±0,8 mm oynuyor).
/// <para>
/// Amblemin içinde logoya ve kırmızıya değmeyen yazı alanı yok: orta logo 7 mm, yazı halkası 8,4–12 mm, yıldızlar
/// 12–15,5 mm, dış halat 16,6 mm yarıçapa kadar. Kırmızıya hiç değmeyen tek alan amblemle kesim arasındaki beyaz
/// şerit (≈3,4 mm): yazılar bu şeridin ortasından geçen yaylara (üstte ve altta) yazılır.
/// </para>
/// Bütün ölçüler milimetre; sayfanın sol üst köşesi (0, 0).
/// </summary>
public static class MedalSheet
{
    public const double PageW = 210, PageH = 297;
    public const int Cols = 4, Rows = 6, PerSheet = Cols * Rows;

    /// <summary>Etiket (kesim) merkezleri: ilk sütun/satır ve aralık.</summary>
    public const double FirstX = 35.20, PitchX = 45.87, FirstY = 33.65, PitchY = 46.08;

    /// <summary>Etiketin (kesimin) yarıçapı: 40 mm çap.</summary>
    public const double CutRadius = 20.0;

    /// <summary>Kırmızı amblemin dış halatının yarıçapı.</summary>
    public const double EmblemRadius = 16.6;

    /// <summary>Amblem merkezinin kesim merkezine göre ortalama kayması.</summary>
    public const double EmblemDx = -1.67, EmblemDy = 0.29;

    /// <summary>Orta logo (alev + yıldız-hilal) ve yazı halkasının iç sınırı.</summary>
    public const double LogoRadius = 7.0, TextRingInner = 8.4, TextRingOuter = 12.0;

    /// <summary>
    /// Beyaz şeridin orta çizgisi: amblem ile kesim merkezlerinin ortasında, (kesim + amblem) / 2 yarıçaplı çember.
    /// Şerit her yönde bu çemberin iki yanına eşit genişler (amblem kaydığı için şerit sağda geniş, solda dar).
    /// </summary>
    public const double RingRadius = (CutRadius + EmblemRadius) / 2;

    /// <summary>Şeridin yarı genişliği (kaymasız durumda).</summary>
    public const double RingHalfWidth = (CutRadius - EmblemRadius) / 2;

    /// <summary>
    /// Yayların en geniş açısı (ortasından her iki yana derece). Şeridin yarı genişliği açıyla değişir:
    /// 1,7 + 0,835·sin θ + 0,145·cos θ mm (θ tepeden saat yönünde): sağda 2,5 mm, tepede 1,85, dipte 1,55, solda 0,87.
    /// Bu yüzden yaylar dar sol taraftan uzak tutulur.
    /// </summary>
    public const double TopArcHalfDeg = 55, BottomArcHalfDeg = 50;

    /// <summary>
    /// Yayların ortası geniş olan sağa doğru bu kadar döndürülür (üst yay tepeden, alt yay dipten). Sol uçlarda
    /// şeridin yarı genişliği ≥1,15 mm kalır (büyük harf 1,7 mm + Ş/Ç çengeli + 0,1 mm pay sığar).
    /// </summary>
    public const double TopArcShiftDeg = 10, BottomArcShiftDeg = 20;

    /// <summary>Halka yazısının punto aralığı: büyük harf yüksekliği şeride sığsın, 5 puntodan küçüğü okunmaz.</summary>
    public const float RingMaxPt = 7.5f, RingMinPt = 5f;

    public static int SheetOf(int slot) => slot / PerSheet;

    /// <summary>Etiketin (kesimin) merkezi; sayfadaki sıra soldan sağa, yukarıdan aşağı.</summary>
    public static (double X, double Y) Center(int slot)
    {
        int s = slot % PerSheet;
        return (FirstX + s % Cols * PitchX, FirstY + s / Cols * PitchY);
    }

    /// <summary>Kırmızı amblemin (ortalama) merkezi.</summary>
    public static (double X, double Y) EmblemCenter(int slot)
    {
        var (x, y) = Center(slot);
        return (x + EmblemDx, y + EmblemDy);
    }

    /// <summary>Halka yazısının çemberinin merkezi.</summary>
    public static (double X, double Y) RingCenter(int slot)
    {
        var (x, y) = Center(slot);
        return (x + EmblemDx / 2, y + EmblemDy / 2);
    }

    /// <summary>Sayfadaki (mm) nokta hangi etiketin içinde; hiçbiri değilse -1.</summary>
    public static int HitTest(double x, double y)
    {
        for (int s = 0; s < PerSheet; s++)
        {
            var (cx, cy) = Center(s);
            if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= CutRadius * CutRadius) return s;
        }
        return -1;
    }

    /// <summary>1 puntonun milimetresi.</summary>
    public const double MmPerPt = 25.4 / 72;
}

/// <summary>Bir madalya etiketi: üst yayda turnuva, alt yayda kategori ve derece.</summary>
public sealed record MedalLabel(string Event, string Category, string Rank)
{
    /// <summary>Etiketin kimliği (yerleşim yeniden üretilince aynı etiketin yuvası korunur).</summary>
    public string Key => Category + "|" + Rank;

    /// <summary>Alt yay: "10 YAŞ · BİRİNCİSİ"; kategorisiz etikette yalnız derece.</summary>
    public string BottomText => Category.Length == 0 ? Rank : Rank.Length == 0 ? Category : Category + " · " + Rank;
}

/// <summary>
/// Etiketlerin kağıttaki yuvaları. Yuva numarası sayfalar boyunca sürer (25. yuva 2. sayfanın ilki). İlk sayfada
/// önceden kullanılmış yuvalar işaretlenir; etiketler o yuvalara konmaz. Etiketler sürüklenip başka yuvaya taşınabilir.
/// </summary>
public sealed class MedalSheetPlan
{
    private readonly HashSet<int> _used = new();
    private readonly Dictionary<int, MedalLabel> _slots = new();
    private List<MedalLabel> _labels = new();

    public IReadOnlyList<MedalLabel> Labels => _labels;

    /// <summary>
    /// Kullanıcı bir etiketi elle taşıdı mı. Taşımadıysa etiketler her değişiklikte (derece sayısı, kullanılmış yuva)
    /// sırayla yeniden dizilir; taşıdıysa taşınan yerler korunur. "Sırayı sıfırla" bunu kaldırır.
    /// </summary>
    public bool ManuallyArranged { get; private set; }

    /// <summary>İlk sayfada önceden kullanılmış (dolu) yuvalar.</summary>
    public IReadOnlyCollection<int> Used => _used;

    public int SheetCount => _slots.Count == 0 ? 1 : _slots.Keys.Max() / MedalSheet.PerSheet + 1;

    public bool IsUsed(int slot) => slot < MedalSheet.PerSheet && _used.Contains(slot);

    public MedalLabel? At(int slot) => _slots.GetValueOrDefault(slot);

    public int SlotOf(MedalLabel label) => _slots.Where(p => ReferenceEquals(p.Value, label)).Select(p => p.Key).DefaultIfEmpty(-1).First();

    /// <summary>Bir sayfadaki etiketler (yuva → etiket).</summary>
    public IEnumerable<(int Slot, MedalLabel Label)> OnSheet(int sheet)
        => _slots.Where(p => MedalSheet.SheetOf(p.Key) == sheet).OrderBy(p => p.Key).Select(p => (p.Key, p.Value));

    public void SetUsed(IEnumerable<int> slots)
    {
        _used.Clear();
        foreach (var s in slots) if (s >= 0 && s < MedalSheet.PerSheet) _used.Add(s);
        Reflow(keepPositions: ManuallyArranged);
    }

    /// <summary>
    /// Etiket listesini değiştirir. Elle taşıma yapıldıysa önceki listede de olan etiket (aynı kategori ve derece)
    /// yuvasında kalır, yeniler sıradaki boş yuvalara konur; yapılmadıysa hepsi sırayla dizilir.
    /// </summary>
    public void SetLabels(IReadOnlyList<MedalLabel> labels)
    {
        if (!ManuallyArranged) { _labels = labels.ToList(); Reflow(keepPositions: false); return; }
        var old = _slots.GroupBy(p => p.Value.Key).ToDictionary(g => g.Key, g => g.Min(p => p.Key));
        _labels = labels.ToList();
        _slots.Clear();
        var pending = new List<MedalLabel>();
        foreach (var l in _labels)
        {
            if (old.TryGetValue(l.Key, out var s) && !_slots.ContainsKey(s) && !IsUsed(s)) _slots[s] = l;
            else pending.Add(l);
        }
        foreach (var l in pending) _slots[NextFree(0)] = l;
    }

    /// <summary>Etiketleri sırayla ilk boş yuvalardan başlayarak yeniden dizer (elle taşımalar silinir).</summary>
    public void Reset()
    {
        ManuallyArranged = false;
        Reflow(keepPositions: false);
    }

    /// <summary>
    /// Etiketi başka yuvaya taşır; hedefte etiket varsa yer değiştirirler. Kullanılmış yuvaya taşınamaz.
    /// Hedef son sayfadan sonraki ilk sayfada olabilir (yeni sayfa açılır).
    /// </summary>
    public bool Move(int from, int to)
    {
        if (from == to || to < 0 || IsUsed(to) || !_slots.TryGetValue(from, out var a)) return false;
        if (MedalSheet.SheetOf(to) > SheetCount) return false;
        if (_slots.TryGetValue(to, out var b)) _slots[from] = b; else _slots.Remove(from);
        _slots[to] = a;
        ManuallyArranged = true;
        return true;
    }

    /// <summary>
    /// İlk sayfadaki bir yuvayı kullanılmış/boş işaretler. Elle taşıma yoksa etiketler sırayla yeniden dizilir;
    /// varsa yalnız kullanılmış işaretlenen yuvadaki etiket ilk boş yuvaya geçer (öteki taşınmış etiketler yerinde kalır).
    /// </summary>
    public bool ToggleUsed(int slot)
    {
        if (slot < 0 || slot >= MedalSheet.PerSheet) return false;
        if (!_used.Remove(slot)) _used.Add(slot);
        if (!ManuallyArranged) Reflow(keepPositions: false);
        else if (_used.Contains(slot) && _slots.Remove(slot, out var moved)) _slots[NextFree(0)] = moved;
        return true;
    }

    private void Reflow(bool keepPositions)
    {
        var order = keepPositions ? _slots.OrderBy(p => p.Key).Select(p => p.Value).ToList() : _labels;
        var keep = keepPositions ? _slots.Where(p => !IsUsed(p.Key)).ToDictionary(p => p.Key, p => p.Value) : new();
        _slots.Clear();
        foreach (var p in keep) _slots[p.Key] = p.Value;
        var placed = new HashSet<MedalLabel>(_slots.Values, ReferenceEqualityComparer.Instance);
        foreach (var l in order) if (placed.Add(l)) _slots[NextFree(0)] = l;
    }

    private int NextFree(int from)
    {
        int s = from;
        while (IsUsed(s) || _slots.ContainsKey(s)) s++;
        return s;
    }
}
