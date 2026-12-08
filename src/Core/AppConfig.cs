using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotasyonOtomasyonu.Core;

/// <summary>
/// Uygulama yapılandırması. config.json'dan okunur, son kullanılan değerleri hatırlamak için
/// geri yazılabilir. Tüm alanların makul varsayılanları vardır; config.json olmasa da çalışır.
/// </summary>
public sealed class AppConfig
{
    public TournamentConfig Tournament { get; set; } = new();
    public LayoutConfig Layout { get; set; } = new();

    /// <summary>chess-results entegrasyonu ve son seçili turnuva/kategori (kalıcı).</summary>
    public OnlineConfig Online { get; set; } = new();

    /// <summary>Hazır notasyon kağıdına bindirme (overlay) şablonu — ETKİN olan.</summary>
    public OverlayTemplate Overlay { get; set; } = new();

    /// <summary>Kayıtlı hazır kağıt şablonları kütüphanesi (kullanıcı birden çok ekleyebilir).</summary>
    public List<OverlayTemplate> Templates { get; set; } = new();

    /// <summary>
    /// Sisteme göre şablon: "Swiss" / "RoundRobin" / "Team" → şablon adı. Boş/eksik ise etkin
    /// şablon (<see cref="Overlay"/>) kullanılır. Böylece aynı turnuvada Berger kategorisi ya da
    /// takım maçları farklı kağıda basılabilir.
    /// </summary>
    public Dictionary<string, string> TemplateBySystem { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Yerleşik şablon setinin sürümü. Yeni sürümde eklenen varsayılan şablon mevcut config'e
    /// bir kez eklenip etkin yapılır (bkz. OverlayDefaults.EnsureDefaults).
    /// </summary>
    public int TemplateSetVersion { get; set; }

    /// <summary>Yönerge/rapor: kullanıcının yüklediği .docx şablonları (exe yanındaki reports klasöründe).</summary>
    public List<string> ReportTemplates { get; set; } = new();

    /// <summary>Yönerge/rapor sihirbazında verilen cevaplar (telefon, e-posta…); sonraki raporda önerilir.</summary>
    public Dictionary<string, string> ReportAnswers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Turnuva bazında son rapor/tutanak değerleri (etkinlik tnr → alan → değer); tutanağa aktarılır.</summary>
    public Dictionary<string, Dictionary<string, string>> ReportEventValues { get; set; } = new();

    /// <summary>
    /// Turnuva bazında ceza ve itiraz kayıtları (etkinlik tnr → kayıtlar). Ceza / itiraz tutanaklarına
    /// ve turnuva sonu raporuna ({{ceza.…}}, {{itiraz.…}}, CEZA_SAYISI, ITIRAZ_SAYISI) kendiliğinden gelir.
    /// </summary>
    public Dictionary<string, List<IncidentRecord>> Incidents { get; set; } = new();

    /// <summary>TSF il sitesi adresini değiştirmek için (il → "https://…tsf.org.tr"); boşsa gömülü liste.</summary>
    public Dictionary<string, string> TsfSites { get; set; } = new();

    /// <summary>TSF kayıt listesinden turnuva başında alınan sporcu/il listesi (etkinlik tnr → kayıt).</summary>
    public Dictionary<string, EventRegistration> Registrations { get; set; } = new();

    /// <summary>Önceki turnuvalarda öğrenilen sporcu illeri (katlanmış ad → il); kayıt listesi yoksa önerilir.</summary>
    public Dictionary<string, string> PlayerProvinces { get; set; } = new();

    /// <summary>
    /// Logolarda (ana ekran köşesi, masa ve yaka kartları) TSF genel logosu (alt yazısı "1991");
    /// kapalıysa Ayarlar'daki varsayılan ilin TSF logosu.
    /// </summary>
    public bool GeneralTsfLogo { get; set; }

    /// <summary>Logolardaki il: Ayarlar'daki varsayılan il; genel logo seçiliyse ya da il seçilmemişse null (genel TSF logosu).</summary>
    public string? LogoProvince() => GeneralTsfLogo ? null : Provinces.Normalize(Online.Province);

    /// <summary>Kategori masa kartları: afiş/logo ve kategori renkleri (kategori tnr → "#RRGGBB").</summary>
    public CardConfig Cards { get; set; } = new();

    /// <summary>Hakem yaka kartları.</summary>
    public BadgeConfig Badges { get; set; } = new();

    /// <summary>Sporcu yaka kartı ve isimlik ayarları.</summary>
    public AthleteCardConfig Athletes { get; set; } = new();

    /// <summary>Uygulama güncellemeleri (GitHub sürümleri).</summary>
    public UpdateConfig Updates { get; set; } = new();

    /// <summary>Hakem eşleştirme kağıtları: sayfa düzeni ("Separate", "Fit", "Groups") ve ad puntosu.</summary>
    public ArbiterSheetConfig ArbiterSheets { get; set; } = new();

    /// <summary>Yazıcı: hedef yazıcı, tepsi, kopya, yazıcı tercihleri ve doğrudan yazdırma.</summary>
    public PrintConfig Printing { get; set; } = new();

    /// <summary>Pairing'in sistemine göre basılacak şablon (eşleme yoksa etkin şablon).</summary>
    public OverlayTemplate TemplateFor(TournamentSystem system)
    {
        if (TemplateBySystem.TryGetValue(system.TemplateKey(), out var name) && !string.IsNullOrWhiteSpace(name))
        {
            var t = Templates.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (t is not null && t.IsConfigured) return t;
        }
        return Overlay;
    }

    /// <summary>
    /// CSV/XLSX sütun başlığı eşlemesi. Her hedef alan için olası başlık adları (büyük/küçük harf duyarsız).
    /// Sürüme/dile göre değişen Swiss-Manager başlıklarını tek modele bağlar.
    /// </summary>
    public Dictionary<string, List<string>> Mapping { get; set; } = DefaultMapping();

    // ---- JSON ayarları ----
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Dosyadan yükle; yoksa varsayılanlar. Dosya bozuksa (yarım yazılmış vb.) son kaydın yedeği
    /// (config.json.bak) okunur ve bozuk dosya silinmeden "config.json.bozuk-…" adıyla saklanır;
    /// ayarlar ve şablonlar sessizce sıfırlanıp üzerine yazılmaz. Asla istisna fırlatmaz.
    /// </summary>
    public static AppConfig Load(string path)
    {
        if (!File.Exists(path)) return TryRead(path + ".bak") ?? new AppConfig();
        if (TryRead(path) is { } cfg) { lock (Unreadable) Unreadable.Remove(Path.GetFullPath(path)); return cfg; }
        try { File.Copy(path, $"{path}.bozuk-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); } catch { }
        // Sonraki kayıt bozuk dosyayı yedeğe (.bak) çevirmesin: sağlam yedek korunur.
        lock (Unreadable) Unreadable.Add(Path.GetFullPath(path));
        return TryRead(path + ".bak") ?? new AppConfig();
    }

    /// <summary>Bu oturumda okunamadığı görülen ayar dosyaları (kaydederken yedeğe alınmazlar).</summary>
    private static readonly HashSet<string> Unreadable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Dosyada açıkça null yazılmış bölümleri (ör. "Printing": null) varsayılanlarıyla doldurur: program bunları
    /// hep dolu sayar. Yalnız bu derlemedeki ayar sınıflarına iner; listeler ve sözlükler yalnız null ise yenilenir.
    /// </summary>
    private static void FillNullSections(object target, object defaults, int depth = 0)
    {
        if (depth > 4) return;
        foreach (var prop in target.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0 || prop.PropertyType.IsValueType || prop.PropertyType == typeof(string)) continue;
            var def = prop.GetValue(defaults);
            if (def is null) continue;
            var cur = prop.GetValue(target);
            if (cur is null) prop.SetValue(target, def);
            else if (prop.PropertyType.Assembly == typeof(AppConfig).Assembly && prop.PropertyType.IsClass)
                FillNullSections(cur, def, depth + 1);
        }
    }

    private static AppConfig? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOpts);
            if (cfg is null) return null;
            FillNullSections(cfg, new AppConfig());
            // Mapping boş geldiyse varsayılanlarla doldur ki parser çalışsın.
            if (cfg.Mapping is null || cfg.Mapping.Count == 0)
                cfg.Mapping = DefaultMapping();
            else
                MergeDefaults(cfg.Mapping);
            return cfg;
        }
        catch { return null; }
    }

    /// <summary>Son kaydın hatası (başarılıysa null): kullanıcıya bir kez söylenir, ayarlar sessizce kaybolmasın.</summary>
    public static string? LastSaveError { get; private set; }

    /// <summary>Diske kaydet (hata olursa yutulur, çökme yok; hata <see cref="LastSaveError"/>'da).</summary>
    public void Save(string path)
    {
        try
        {
            // Kalıcı seçimler sınırsız büyümesin: en eski kayıtları at.
            while (Online.Selections.Count > 400) Online.Selections.Remove(Online.Selections.Keys.First());
            while (ReportEventValues.Count > 40) ReportEventValues.Remove(ReportEventValues.Keys.First());
            while (Incidents.Count > 60) Incidents.Remove(Incidents.Keys.First());
            var json = JsonSerializer.Serialize(this, JsonOpts);
            // Önce geçici dosyaya yaz, sonra yerine koy (önceki kayıt .bak olarak kalır): yazarken
            // elektrik kesilse ya da program kapansa bile ayarlar ve şablonlar yarım kalmaz.
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            bool unreadable;
            lock (Unreadable) unreadable = Unreadable.Contains(Path.GetFullPath(path));
            if (!File.Exists(path)) File.Move(tmp, path);
            else if (unreadable) File.Replace(tmp, path, null, ignoreMetadataErrors: true);   // bozuk dosya yedeğin yerine geçmez
            else File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
            lock (Unreadable) Unreadable.Remove(Path.GetFullPath(path));
            LastSaveError = null;
        }
        catch (Exception ex) { LastSaveError = ex.Message; }
    }

    /// <summary>Config'te tanımlı olmayan eşleme anahtarlarını varsayılanlardan tamamla.</summary>
    private static void MergeDefaults(Dictionary<string, List<string>> map)
    {
        foreach (var (k, v) in DefaultMapping())
            if (!map.ContainsKey(k)) map[k] = v;
    }

    /// <summary>Türkçe + İngilizce Swiss-Manager başlık adayları.</summary>
    public static Dictionary<string, List<string>> DefaultMapping() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["board"]            = new() { "Br.", "Br", "Masa", "Board", "Bo.", "Bo", "Table", "No" },
        ["whiteStartNo"]     = new() { "SNo", "SNr", "Sıra", "StartNo", "No1", "WhiteNo" },
        ["whiteName"]        = new() { "Beyaz", "White", "Name", "Ad Soyad", "İsim", "Player1", "WhiteName" },
        ["whiteTitle"]       = new() { "Unvan", "Title", "Ttl", "WhiteTitle" },
        ["whiteRating"]      = new() { "Rtg", "RtgI", "ELO", "Rating", "WRtg", "WhiteRating", "Elo1" },
        ["whiteFederation"]  = new() { "Fed", "Federation", "Ülke", "WhiteFed" },
        ["whiteClub"]        = new() { "Kulüp", "Club", "Takım", "WhiteClub" },
        ["blackStartNo"]     = new() { "SNo2", "No2", "BlackNo" },
        ["blackName"]        = new() { "Siyah", "Black", "Player2", "BlackName", "Rakip" },
        ["blackTitle"]       = new() { "Unvan2", "Title2", "BlackTitle" },
        ["blackRating"]      = new() { "Rtg2", "ELO2", "BRtg", "BlackRating", "Elo2", "RtgII" },
        ["blackFederation"]  = new() { "Fed2", "BlackFed" },
        ["blackClub"]        = new() { "Kulüp2", "Club2", "BlackClub" },
        ["result"]           = new() { "Sonuç", "Result", "Res.", "Res" }
    };
}

/// <summary>Kategori masa kartları ayarları (kalıcı).</summary>
/// <summary>Salon levhası: yazı, ok yönü ("None", "Left", "Right", "Up", "Down"), adet ve basılsın mı.</summary>
public sealed class SignCardConfig
{
    public const string NoArrow = "None";
    public string Text { get; set; } = "";
    public string Arrow { get; set; } = "Right";
    public int Copies { get; set; } = 1;
    public bool Print { get; set; } = true;

    public static List<SignCardConfig> Defaults() =>
        DefaultTexts.Select(t => new SignCardConfig { Text = t }).Concat(Extras()).ToList();

    public static readonly string[] DefaultTexts = { "İNCELEME MASASI", "KAYIT KONTROL", "WC", "SPORCU GİRİŞİ", "SPORCU ÇIKIŞI", "YÖNERGE" };

    /// <summary>
    /// Seçilebilir ek salon levhaları: varsayılan olarak basılmaz, işaretlenince basılır. Masaya ya da panoya konanlar
    /// oksuz, yön gösterenler sağ oklu.
    /// </summary>
    public static readonly (string Text, string Arrow)[] ExtraTexts =
    {
        ("HAKEM MASASI", NoArrow), ("EŞLEŞTİRME / SONUÇ PANOSU", NoArrow), ("SPORCU BEKLEME ALANI", "Right"),
        ("VELİ BEKLEME ALANI", "Right"), ("SESSİZ OLUNUZ", NoArrow), ("İLK YARDIM", "Right"),
    };

    public static IEnumerable<SignCardConfig> Extras() =>
        ExtraTexts.Select(e => new SignCardConfig { Text = e.Text, Arrow = e.Arrow, Print = false });

    /// <summary>Levha listesinin sürümü: 2 = YÖNERGE eklendi (1.7.4), 3 = ek levhalar (hakem masası, sonuç panosu …).</summary>
    public const int CurrentSet = 3;
}

public sealed class CardConfig
{
    /// <summary>Kartın üst bölümüne basılacak turnuva afişi/logosu (kırpılmış hâli; boş = turnuva adı yazılır).</summary>
    public string? LogoPath { get; set; }

    /// <summary>Afişin kırpılmamış asıl hâli (yeniden kırpmak için).</summary>
    public string? LogoSourcePath { get; set; }

    /// <summary>
    /// Kart stili: false = yazı tema renginde, zemin beyaz (varsayılan); true = alt bant tema renginde,
    /// yazı beyaz.
    /// </summary>
    public bool FilledBand { get; set; }

    /// <summary>Kategori tnr → tema rengi ("#RRGGBB"). Atanan renk kalıcıdır; aynı kategori hep aynı renkte basılır.</summary>
    public Dictionary<string, string> CategoryColors { get; set; } = new();

    /// <summary>
    /// Kategori ADI → renk, bilgisayar genelinde ve turnuvalar arası: "Açık" bir kez kırmızı seçildiyse sonraki
    /// turnuvalarda da "Açık" (ya da "AÇIK", "Açık Kategori") kırmızı gelir. Anahtar <see cref="CategoryKey"/>.
    /// </summary>
    public Dictionary<string, string> NameColors { get; set; } = new(StringComparer.Ordinal);

    private static readonly System.Globalization.CultureInfo TrCulture = new("tr-TR");
    private static readonly HashSet<string> NoiseWords = new(StringComparer.Ordinal) { "VE", "KATEGORİ", "KATEGORİSİ", "KATEGORI", "KATEGORISI", "KAT" };

    /// <summary>
    /// Kategori adının karşılaştırma anahtarı: büyük harf, noktalama ve fazla boşluk atılır, "ve" ve "kategorisi"
    /// gibi dolgu sözcükleri çıkarılır ("10 Yaş ve Altı" = "10 Yaş Altı", "A Kategorisi" = "A").
    /// </summary>
    public static string CategoryKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Trim().ToUpper(TrCulture).Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray();
        var words = new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !NoiseWords.Contains(w)).ToList();
        return words.Count == 0 ? new string(chars).Trim() : string.Join(" ", words);
    }

    /// <summary>
    /// Kategorinin rengi (turnuvalar arası kalıcı): önce adına kayıtlı renk, sonra bu turnuvadaki kayıt; ikisi de yoksa
    /// bu turnuvada kullanılmamış ilk palet rengi atanır ve hem kategoriye hem ada kaydedilir.
    /// </summary>
    public string ColorFor(int categoryTnr, string? name, IEnumerable<(int Tnr, string Name)> eventCategories)
    {
        var key = CategoryKey(name);
        var tnr = categoryTnr.ToString();
        if (key.Length > 0 && NameColors.TryGetValue(key, out var c)) { CategoryColors[tnr] = c; return c; }
        if (CategoryColors.TryGetValue(tnr, out c)) { if (key.Length > 0) NameColors[key] = c; return c; }
        var used = eventCategories.Select(e => NameColors.GetValueOrDefault(CategoryKey(e.Name)) ?? CategoryColors.GetValueOrDefault(e.Tnr.ToString()))
                                  .Where(x => x is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pick = Palette.FirstOrDefault(p => !used.Contains(p)) ?? Palette[CategoryColors.Count % Palette.Length];
        CategoryColors[tnr] = pick;
        if (key.Length > 0) NameColors[key] = pick;
        return pick;
    }

    /// <summary>Yalnız adı bilinen kategori (ör. Excel'den gelen sporcu listesi): adına kayıtlı renk ya da yeni palet rengi.</summary>
    public string ColorForName(string name, IEnumerable<string> otherNames)
    {
        var key = CategoryKey(name);
        if (NameColors.TryGetValue(key, out var c)) return c;
        var used = otherNames.Select(n => NameColors.GetValueOrDefault(CategoryKey(n))).Where(x => x is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pick = Palette.FirstOrDefault(p => !used.Contains(p)) ?? Palette[NameColors.Count % Palette.Length];
        NameColors[key] = pick;
        return pick;
    }

    /// <summary>Kullanıcının seçtiği renk: bu turnuvadaki kategoriye ve (sonraki turnuvalar için) adına yazılır.</summary>
    public void SetColor(int? categoryTnr, string name, string hex)
    {
        if (categoryTnr is int t) CategoryColors[t.ToString()] = hex;
        var key = CategoryKey(name);
        if (key.Length > 0) NameColors[key] = hex;
    }

    /// <summary>Kart yazı tipi (gömülü: "Montserrat", "Oswald", "Inter", "DejaVu Sans").</summary>
    public string FontName { get; set; } = "Montserrat";

    /// <summary>Kart yönü: yatay (varsayılan) ya da dikey A4.</summary>
    public bool Landscape { get; set; } = true;

    /// <summary>Afiş üst alanın tüm genişliğine (kenardan kenara) yayılsın; oran korunur, taşan kısım kırpılır.</summary>
    public bool LogoFullWidth { get; set; }

    /// <summary>Kartta T.C. Gençlik ve Spor Bakanlığı logosu.</summary>
    public bool ShowGsbLogo { get; set; } = true;

    /// <summary>Kartta TSF il logosu.</summary>
    public bool ShowTsfLogo { get; set; } = true;

    /// <summary>
    /// Logo yerleşimi: "Auto" (afiş yoksa başlıkta iki yanda, afiş varsa afiş bitişinde ortada),
    /// "HeaderSides", "SeamCenter", "SeamSides", "TopCorners", "BottomCorners" ya da "Custom" (elle taşınmış).
    /// </summary>
    public string LogoLayout { get; set; } = "Auto";

    /// <summary>Hazır yerleşimlerde logo boyutu çarpanı (0,5–1,6).</summary>
    public double LogoScale { get; set; } = 1.0;

    /// <summary>Logoların arkasına beyaz zemin (afiş ya da renkli bant üstünde okunsun).</summary>
    public bool LogoBacking { get; set; } = true;

    /// <summary>Elle yerleşim: "gsb:L" / "tsf:P" (logo:yön) → sayfaya oranla merkez ve yükseklik.</summary>
    public Dictionary<string, LogoSpot> LogoSpots { get; set; } = new();

    /// <summary>Salon levhaları (siyah yazı + yön oku); masa kartları penceresinde kategorilerin altında.</summary>
    public List<SignCardConfig> Signs { get; set; } = SignCardConfig.Defaults();

    /// <summary>Kayıtlı levha listesinin sürümü (bkz. <see cref="SignCardConfig.CurrentSet"/>); eski ayarlarda 0.</summary>
    public int SignSet { get; set; }

    /// <summary>Sonradan eklenen varsayılan levhaları (ör. YÖNERGE) eski listeye bir kez ekler; kullanıcının değiştirdiği ya da sildiği levhalara dokunmaz.</summary>
    public bool UpgradeSigns()
    {
        if (SignSet >= SignCardConfig.CurrentSet) return false;
        if (SignSet < 2 && !Signs.Any(s => string.Equals(s.Text, "YÖNERGE", StringComparison.OrdinalIgnoreCase)))
            Signs.Add(new SignCardConfig { Text = "YÖNERGE" });
        if (SignSet < 3)
            foreach (var e in SignCardConfig.Extras())
                if (!Signs.Any(s => string.Equals(s.Text, e.Text, StringComparison.OrdinalIgnoreCase))) Signs.Add(e);
        SignSet = SignCardConfig.CurrentSet;
        return true;
    }

    /// <summary>Yasak levhası (sigara, cep telefonu, elektronik cihaz, yiyecek-içecek).</summary>
    public bool BanPrint { get; set; } = true;
    public int BanCopies { get; set; } = 1;

    /// <summary>Numaralı masa kartları ("MASA 1" … "MASA N"): basılsın mı. Adet masa sayısından hesaplanır.</summary>
    public bool BoardPrint { get; set; }

    /// <summary>Madalya etiketleri (hazır GSB logolu yuvarlak etiket kağıdı).</summary>
    public MedalConfig Medals { get; set; } = new();

    /// <summary>Yazısı kullanıcının girdiği boş kart (listenin en altında).</summary>
    public SignCardConfig Custom { get; set; } = new() { Text = "", Arrow = SignCardConfig.NoArrow };

    /// <summary>Yazıcıda birbirinden net ayrılan temel renkler (otomatik atama sırası).</summary>
    public static readonly string[] Palette =
    {
        "#D32F2F", "#1565C0", "#2E7D32", "#F9A825", "#6A1B9A", "#EF6C00",
        "#212121", "#00838F", "#AD1457", "#5D4037", "#827717", "#283593"
    };

    /// <summary>Kategorinin rengi: kayıtlıysa o; değilse bu etkinlikte kullanılmamış ilk palet rengi atanır.</summary>
    public string ColorFor(int categoryTnr, IEnumerable<int> eventCategoryTnrs)
    {
        var key = categoryTnr.ToString();
        if (CategoryColors.TryGetValue(key, out var c)) return c;
        var used = eventCategoryTnrs.Select(t => CategoryColors.GetValueOrDefault(t.ToString()))
                                    .Where(x => x is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pick = Palette.FirstOrDefault(p => !used.Contains(p)) ?? Palette[CategoryColors.Count % Palette.Length];
        CategoryColors[key] = pick;
        return pick;
    }
}

/// <summary>Bir kategorinin madalya etiketi kuralı (kategori adı anahtarıyla, turnuvalar arası hatırlanır).</summary>
public sealed class MedalCategoryConfig
{
    public bool Print { get; set; } = true;
    public int Top { get; set; } = 3;
    public int Girls { get; set; }
    /// <summary>Ek ödüller, ";" ile ayrılmış ("EN İYİ KADIN SPORCU").</summary>
    public string Extras { get; set; } = "";
    /// <summary>Etikette kategori yazısı elle değiştirildiyse (kısaltma); boş = kategori adından.</summary>
    public string Label { get; set; } = "";
}

/// <summary>Madalya etiketi ayarları.</summary>
public sealed class MedalConfig
{
    public const string Ring = "Ring", Center = "Center";

    /// <summary>"Ring": yazılar amblemin dışındaki beyaz halkada (logoya binmez); "Center": ortada satırlar (boş etiket).</summary>
    public string Layout { get; set; } = Ring;

    /// <summary>Yazı tipi (gömülü kalın fontlardan); dar "Oswald" uzun yazıyı halkaya büyük puntoyla sığdırır.</summary>
    public string FontName { get; set; } = "Oswald";

    /// <summary>Yazıcı kaydırması (mm): + sağa / aşağı. Yalnız baskıya uygulanır.</summary>
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }

    /// <summary>Önizlemede taranmış kağıt kılavuzu gösterilsin (baskıya hiç girmez).</summary>
    public bool ShowGuide { get; set; } = true;

    /// <summary>
    /// Üst yaydaki turnuva yazısı elle değiştirildiyse: hangi turnuva adından (<see cref="EventSource"/>) üretilen
    /// yazının yerine geçtiği. Başka turnuvada kullanılmaz.
    /// </summary>
    public string EventSource { get; set; } = "";
    public string EventText { get; set; } = "";

    /// <summary>İlk sayfada önceden kullanılmış yuvalar (0–23).</summary>
    public List<int> UsedSlots { get; set; } = new();

    /// <summary>Yeni kategorilerde kullanılacak kural (son okunan yönergeden).</summary>
    public MedalCategoryConfig Defaults { get; set; } = new();

    /// <summary>Kategori adı anahtarı (<see cref="CardConfig.CategoryKey"/>) → kural.</summary>
    public Dictionary<string, MedalCategoryConfig> Categories { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Hakem eşleştirme kağıdı ayarları (kalıcı).</summary>
public sealed class ArbiterSheetConfig
{
    /// <summary>"Separate" (her kategori ayrı sayfa), "Fit" (sığdıkça aynı sayfa) ya da "Groups" (elle gruplar).</summary>
    public string Layout { get; set; } = "Fit";

    /// <summary>Oyuncu adı puntosu (11 normal, 12,5 büyük, 14 çok büyük).</summary>
    public double FontPt { get; set; } = 12.5;

    /// <summary>Elle sayfa grupları: kategori adı → sayfa grubu numarası.</summary>
    public Dictionary<string, int> Groups { get; set; } = new();

    /// <summary>Döner (Berger) kategorilerde tek tur yerine bütün turlar (masa numaraları turdan tura değişmez).</summary>
    public bool AllRounds { get; set; }

    /// <summary>Ceza bildirim formu: "None", "Below" (sayfa altında), "BlankPage" (ayrı boş sayfa), "FilledPage" (sporcularla dolu).</summary>
    public string Penalty { get; set; } = "None";

    /// <summary>Ayrı sayfa ceza formunda eşleştirme kağıtları basılmasın, yalnız form.</summary>
    public bool PenaltyOnly { get; set; }

    /// <summary>Ayrı sayfa ceza formunda bir A4'e iki form (ortadan kesilir).</summary>
    public bool PenaltyTwoPerPage { get; set; }
}

/// <summary>Güncelleme denetimi ayarları.</summary>
public sealed class UpdateConfig
{
    /// <summary>Program açılınca (günde en çok bir kez) yeni sürüm denetlensin.</summary>
    public bool AutoCheck { get; set; } = true;

    /// <summary>Son denetim zamanı.</summary>
    public DateTime? LastCheck { get; set; }

    /// <summary>Kullanıcının "bu sürümü atla" dediği sürüm (ör. "1.6.0"); bildirimi gösterilmez.</summary>
    public string? SkippedVersion { get; set; }
}

/// <summary>Elle yerleştirilmiş bir logonun yeri: merkez (X: sayfa genişliğine, Y: yüksekliğine oran) ve yükseklik (sayfa yüksekliğine oran).</summary>
public sealed class LogoSpot
{
    public double X { get; set; }
    public double Y { get; set; }
    public double H { get; set; }
}

public sealed class TournamentConfig
{
    public string Name { get; set; } = "Turnuva Adı";
    /// <summary>Notasyona basılan TEK tarih (örn. "14.06.2026").</summary>
    public string? Date { get; set; }
    /// <summary>Turnuvanın ham tarih ifadesi/aralığı (tarih seçimi listesi için).</summary>
    public string? DateRange { get; set; }
    /// <summary>UI'da son seçilen tur no'yu hatırlamak için.</summary>
    public int LastRound { get; set; } = 1;

    /// <summary>
    /// Kullanıcı ad/tarih bilgisini elle değiştirdi mi? true ise senkronda çekilen
    /// veriyle ezilmez. Farklı turnuva seçilince false'a döner (çekilen veri kullanılsın).
    /// </summary>
    public bool ManualOverride { get; set; }
}

/// <summary>
/// chess-results.com ayarları ve kullanıcının son seçimi. Tümü kalıcıdır; kullanıcı
/// başka turnuva/kategori seçene kadar burada saklı kalır.
/// </summary>
public sealed class OnlineConfig
{
    /// <summary>Ülke sabit (Türkiye = TUR federasyonu).</summary>
    public string Country { get; set; } = "Türkiye";
    public string Federation { get; set; } = "TUR";

    /// <summary>Arama kutusunda en son yazılan metin.</summary>
    public string CityFilter { get; set; } = "";

    /// <summary>Seçili il (filtre). "(Tüm iller)" = filtre yok.</summary>
    /// <summary>
    /// Varsayılan il (Ayarlar → Bölge). Program açılınca ana ekranda bu il seçili gelir ve en güncel
    /// turnuvası açılır; "(Tüm iller)" = seçilmedi (ana ekranda il kutusu boş gelir).
    /// </summary>
    public string Province { get; set; } = "(Tüm iller)";

    // Son seçili turnuva (etkinlik) ve kategori
    public int? SelectedTnr { get; set; }
    public string? SelectedTournamentName { get; set; }
    public int? SelectedCategoryTnr { get; set; }
    public string? SelectedCategoryName { get; set; }

    /// <summary>Son kullanılan veri kaynağı: "Online", "Dosya" ya da "Klasör" (Swiss-Manager klasörü).</summary>
    public string Source { get; set; } = "Online";

    /// <summary>Swiss-Manager turnuva klasörü (.TUNx dosyaları salt okunur okunur).</summary>
    public string? SwissManagerFolder { get; set; }

    /// <summary>Klasörde son seçilen dosyanın adı (kategori).</summary>
    public string? SwissManagerFile { get; set; }

    /// <summary>Son tura bakılıyorsa Swiss-Manager yeni turu kaydedince o tura geçilir.</summary>
    public bool FollowLastRound { get; set; } = true;

    /// <summary>Klasörlerin ana turnuva adı (kullanıcı değiştirdiyse; anahtar klasör yolu). Yoksa klasörün adı.</summary>
    public Dictionary<string, string> SwissManagerTitles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// "kategoriTnr:tur" → işareti KALDIRILMIŞ masalar. Seçimler baskıdan ve program kapanıp
    /// açıldıktan sonra da korunur (en son 400 kategori/tur tutulur).
    /// </summary>
    public Dictionary<string, List<int>> Selections { get; set; } = new();
}

public sealed class LayoutConfig
{
    /// <summary>Sayfa başına kağıt: 1 veya 2.</summary>
    public int PerPage { get; set; } = 2;
    /// <summary>Toplam hamle kapasitesi (2 bloğa bölünür).</summary>
    public int MoveRows { get; set; } = 60;
    public bool ShowRefereeSignature { get; set; } = true;
    /// <summary>BAY masaları için kağıt basılsın mı?</summary>
    public bool PrintByeSheets { get; set; } = true;

    /// <summary>Her masa için nüsha sayısı (varsayılan 4: iki oyuncuya ikişer).</summary>
    public int CopiesPerBoard { get; set; } = DefaultCopies;

    public const int DefaultCopies = 4;

    /// <summary>Ana penceredeki işlem kaydı açık mı (varsayılan kapalı: yalnız başlık satırı görünür).</summary>
    public bool LogExpanded { get; set; }

    /// <summary>Ana pencerenin son konumu ve boyutu ("x,y,genişlik,yükseklik,tam ekran"); boşsa ekrana göre açılır.</summary>
    public string? MainWindow { get; set; }

    /// <summary>Sayfa boyutu: "A4" veya "A5". Çıktılar genelde A5.</summary>
    public string PageSize { get; set; } = "A5";

    /// <summary>
    /// Yazıcı kaydırma düzeltmesi (mm). Her yazıcı hazır kağıdı biraz farklı konumda çeker;
    /// tüm yazılar bu kadar sağa (+X) / aşağı (+Y) kaydırılarak basılır. Şablonu bozmadan hizalar.
    /// </summary>
    public double PrintOffsetXmm { get; set; }
    public double PrintOffsetYmm { get; set; }

    /// <summary>
    /// Basılmayacak (hariç tutulacak) masa numaraları. "3,7,12-15" gibi. Boş = hepsini bas.
    /// Kullanıcı "Hariç Tut" ekranından seçer; kalıcıdır.
    /// </summary>
    public string ExcludedBoards { get; set; } = "";
}

/// <summary>Hakem yaka kartı ayarları.</summary>
public sealed class BadgeConfig
{
    /// <summary>Kartın sol üstündeki resmi logo (boş = aşağıdaki TSF il logosu ya da yalnız yazı).</summary>
    public string? LogoPath { get; set; }

    /// <summary>Logo seçilmemişse turnuva ilinin TSF logosu basılsın.</summary>
    public bool AutoTsfLogo { get; set; } = true;

    /// <summary>Kart ölçüsü: "85x54" (kredi kartı), "90x60" ya da büyük dikey "95x135" milimetre.</summary>
    public string Size { get; set; } = "85x54";

    /// <summary>Görev sade yazılsın: başhakem "Başhakem", diğer herkes "Hakem" (kapalıysa tablodaki görev aynen).</summary>
    public bool SimpleRoles { get; set; } = true;

    /// <summary>Kesim çizgileri ve köşe işaretleri basılsın mı.</summary>
    public bool CropMarks { get; set; } = true;

    /// <summary>Hakem adı (katlanmış) → vesikalık fotoğraf yolu.</summary>
    public Dictionary<string, string> Photos { get; set; } = new();

    /// <summary>
    /// Büyük dikey kartta fotoğraf alanı: "Photo" (her hakemin vesikalığı) ya da "Banner" (tüm kartlarda
    /// aynı yatay görsel: turnuva afişi ya da turnuva bilgisi, kırpılmadan).
    /// </summary>
    public string PortraitImage { get; set; } = "Photo";

    /// <summary>Dikey kartta fotoğraf yerine basılan yatay görsel (afiş / turnuva bilgisi).</summary>
    public string? BannerPath { get; set; }

    /// <summary>Hakem adı (katlanmış) → elle seçilen unvan (chess-results'ta olmayan TSF dereceleri için).</summary>
    public Dictionary<string, string> Grades { get; set; } = new();
}

/// <summary>
/// Turnuvada kayda geçen ceza ya da itiraz. <see cref="Kind"/>: "Ceza" ya da "İtiraz".
/// <see cref="Player"/>: cezada ceza alan sporcu, itirazda itiraz eden; <see cref="Reason"/>: ceza nedeni ya da
/// itirazın konusu; <see cref="Decision"/>: verilen ceza ya da itiraz kararı.
/// </summary>
public sealed class IncidentRecord
{
    public const string Penalty = "Ceza", Appeal = "İtiraz";
    public string Kind { get; set; } = Penalty;
    public string Date { get; set; } = "";
    public string Time { get; set; } = "";
    public string Round { get; set; } = "";
    public string Category { get; set; } = "";
    public string Board { get; set; } = "";
    public string Player { get; set; } = "";
    public string Move { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Decision { get; set; } = "";
    public string Arbiter { get; set; } = "";

    /// <summary>Hiçbir bilgi girilmemiş (boş satır) mı.</summary>
    public bool IsEmpty => new[] { Date, Time, Round, Category, Board, Player, Move, Reason, Decision, Arbiter }.All(string.IsNullOrWhiteSpace);
}

/// <summary>Yazıcı ayarları: hedef, tepsi, kopya, yazıcının kendi tercihleri (sessiz mod vb.) ve doğrudan yazdırma.</summary>
public sealed class PrintConfig
{
    /// <summary>Hedef yazıcı (boş = Windows varsayılan yazıcısı).</summary>
    public string? PrinterName { get; set; }

    /// <summary>Kağıt kaynağı / tepsi adı (boş = yazıcının otomatik seçimi).</summary>
    public string? PaperSource { get; set; }

    /// <summary>
    /// A5 baskıların (notasyon) kağıt kaynağı; boşsa <see cref="PaperSource"/>. A4 belgeler (hakem
    /// kağıdı, liste) ile A5 notasyon aynı tepsiden basılınca tepsi A4'e göre kalıp A5 kağıt kayabiliyor.
    /// </summary>
    public string? PaperSourceA5 { get; set; }

    /// <summary>Her baskı işinin kopya sayısı (notasyon nüshası bundan ayrıdır).</summary>
    public int Copies { get; set; } = 1;

    /// <summary>Doğrudan yazdır: önizleme ve yazdırma penceresi açılmadan hedef yazıcıya gönderilir.</summary>
    public bool Silent { get; set; }

    /// <summary>
    /// Toplu yazdırmada (tüm kategoriler, tüm listeler, çok sayfalı kartlar) "doğrudan yazdır" açık olsa da önce
    /// yazıcı penceresi açılır: renk/siyah-beyaz, sessiz mod gibi seçimler baskıdan önce kontrol edilir.
    /// </summary>
    public bool ConfirmBulk { get; set; } = true;

    /// <summary>Çoklu yazıcı: "Tüm kategoriler" notasyon baskısı kategoriler bölünmeden yazıcılara dengeli dağıtılır.</summary>
    public bool MultiPrinter { get; set; }

    /// <summary>Çoklu yazıcı modunda kullanılacak yazıcılar (2–3; sırayla ilk kategoriler ilk yazıcıya).</summary>
    public List<string> MultiPrinters { get; set; } = new();

    /// <summary>
    /// Yazıcı adı → yazıcının kendi tercihleri (DEVMODE, base64): sessiz mod, kalite, tepsi gibi üreticiye
    /// özel ayarlar. Ayarlar → "Yazıcı tercihleri…" ile seçilir, her baskıda uygulanır.
    /// </summary>
    public Dictionary<string, string> DevModes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
