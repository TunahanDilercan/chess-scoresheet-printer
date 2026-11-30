namespace NotasyonOtomasyonu.App.Overlay;

/// <summary>
/// Çıktı dosyalarını güvenli yazar: önce hedefle AYNI klasörde benzersiz adlı geçici dosyaya, başarıyla bitince
/// hedefin yerine. Hata ya da iptal olursa önceki dosya olduğu gibi kalır ve geçici dosya silinir; aynı hedefe iki
/// kayıt birbirinin geçici dosyasını kullanmaz.
/// </summary>
public static class SafeOutput
{
    /// <summary>
    /// <paramref name="write"/> verilen geçici yola yazar. Yerine koymadan hemen önce iptal denetlenir. Hedef açık
    /// (ör. PDF görüntüleyicide) olduğu için değiştirilemezse anlaşılır bir hata verilir; önceki dosya bozulmaz.
    /// </summary>
    public static void Write(string path, Action<string> write, CancellationToken ct = default)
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
            try { File.Move(tmp, full, overwrite: true); }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(full))
            {
                throw new IOException($"“{Path.GetFileName(full)}” şu an açık ya da kilitli olduğu için değiştirilemedi " +
                                      "(PDF görüntüleyicide açık olabilir). Kapatıp yeniden deneyin; önceki dosya olduğu gibi duruyor.", ex);
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* sonra temizlenir */ }
        }
    }

    /// <summary>Hedef doluysa kullanılmamış ad: "x.pdf" → "x (2).pdf", "x (3).pdf" … (var olan dosya ezilmez).</summary>
    public static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
