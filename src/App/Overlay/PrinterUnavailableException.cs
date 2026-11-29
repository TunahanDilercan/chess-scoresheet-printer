namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>Açıkça istenen yazıcı bulunamadı (kapalı, ağdan düşmüş ya da kaldırılmış); baskı başka yazıcıya yönlendirilmez.</summary>
public sealed class PrinterUnavailableException : Exception
{
    public string Printer { get; }

    public PrinterUnavailableException(string printer)
        : base($"“{printer}” yazıcısı bulunamadı (kapalı, ağdan düşmüş ya da kaldırılmış); baskı başka yazıcıya gönderilmedi.")
        => Printer = printer;
}
