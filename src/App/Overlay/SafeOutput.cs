namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Çıktı dosyalarını güvenli yazar: önce hedefle AYNI klasörde benzersiz adlı geçici dosyaya, başarıyla bitince
/// seçili hedefe veya boş olan bir sonraki ada taşır. Hata ya da iptal olursa önceki dosya korunur, geçici dosya silinir.
/// </summary>
public static class SafeOutput
{
    /// <summary>
    /// <paramref name="write"/> verilen geçici yola yazar. Yerine koymadan hemen önce iptal denetlenir. Hedef açık
    /// (ör. PDF görüntüleyicide) olduğu için değiştirilemezse anlaşılır bir hata verilir; önceki dosya bozulmaz.
    /// </summary>
    public static void Write(string path, Action<string> write, CancellationToken ct = default)
        => WriteCore(path, write, overwrite: true, ct);

    /// <summary>Önce bir kez üretir, ardından var olan dosyaları değiştirmeden boş olan ilk ada taşır.</summary>
    /// <returns>Yazılan dosyanın tam yolu.</returns>
    public static string WriteUnique(string path, Action<string> write, CancellationToken ct = default)
        => WriteCore(path, write, overwrite: false, ct);

    private static string WriteCore(string path, Action<string> write, bool overwrite, CancellationToken ct)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            write(tmp);
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(tmp)) throw new IOException("Çıktı üretilemedi (geçici dosya oluşmadı).");
            if (!overwrite) return MoveToUnique(tmp, full, dir, ct);

            try { File.Move(tmp, full, overwrite: true); }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(full))
            {
                throw new IOException($"“{Path.GetFileName(full)}” şu an açık ya da kilitli olduğu için değiştirilemedi " +
                                      "(PDF görüntüleyicide açık olabilir). Kapatıp yeniden deneyin; önceki dosya olduğu gibi duruyor.", ex);
            }
            return full;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* sonra temizlenir */ }
        }
    }

    private const int ErrorFileExists = unchecked((int)0x80070050);
    private const int ErrorAlreadyExists = unchecked((int)0x800700B7);

    private static string MoveToUnique(string tmp, string path, string dir, CancellationToken ct)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            ct.ThrowIfCancellationRequested();
            var candidate = i == 1 ? path : Path.Combine(dir, $"{name} ({i}){ext}");
            try
            {
                // Aynı klasörde üstüne yazmayan taşıma adı tek işlemde alır. Önceden File.Exists ile ayırmak yarışa açıktır.
                File.Move(tmp, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException ex) when (ex.HResult is ErrorFileExists or ErrorAlreadyExists || File.Exists(candidate))
            {
                // Başka bir kayıt bu adı almış olabilir; aynı geçici dosyayı bir sonraki adla dene.
            }
            catch (UnauthorizedAccessException) when (Directory.Exists(candidate))
            {
                // Bu ad bir klasör tarafından kullanılıyor.
            }
        }
    }
}
