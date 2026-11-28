namespace NotasyonOtomasyonu.App;

/// <summary>
/// Programın simgesi (gömülü app.ico; 16–256 px katmanlı). Bütün pencereler bunu kendiliğinden alır: başlık çubuğu,
/// görev çubuğu ve Alt+Tab'da Windows'un varsayılan simgesi görünmez. Tek dosya exe'de de çalışır.
/// </summary>
internal static class AppIcon
{
    private static readonly Lazy<Icon?> Shared = new(() =>
    {
        try
        {
            using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("NotasyonOtomasyonu.App.app.ico");
            return s is null ? null : new Icon(s);
        }
        catch { return null; }
    });

    /// <summary>Ortak simge (yüklenemezse null: Windows varsayılanı kalır).</summary>
    public static Icon? Value => Shared.Value;

    /// <summary>Pencereye program simgesini verir.</summary>
    public static void Apply(Form f)
    {
        if (Value is { } i) f.Icon = i;
    }
}
