using NotasyonOtomasyonu.App;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Eski program klasöründeki çıktılar (PDF, DOCX) güncellemede silinmeyen klasöre kopyalanır.</summary>
public class OutputMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "csp-out-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(_root, "current");
    private string Data => Path.Combine(_root, "data", "outputs");

    public OutputMigrationTests()
    {
        Directory.CreateDirectory(Path.Combine(App, "outputs", "raporlar"));
        File.WriteAllText(Path.Combine(App, "outputs", "tur3.pdf"), "PDF-1");
        File.WriteAllText(Path.Combine(App, "outputs", "raporlar", "tutanak.docx"), "DOCX-1");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void Copies_KeepsSource_AndIsRerunnable()
    {
        var (n, problem) = AppPaths.MigrateOutputs(App, Data);
        Assert.Null(problem);
        Assert.Equal(2, n);
        Assert.Equal("PDF-1", File.ReadAllText(Path.Combine(Data, "tur3.pdf")));
        Assert.Equal("DOCX-1", File.ReadAllText(Path.Combine(Data, "raporlar", "tutanak.docx")));
        Assert.True(File.Exists(Path.Combine(App, "outputs", "tur3.pdf")));     // kaynak yerinde

        Assert.Equal(0, AppPaths.MigrateOutputs(App, Data).Copied);              // ikinci çalıştırma: aynı içerik atlanır
        Assert.Single(Directory.GetFiles(Data, "tur3*.pdf"));
    }

    [Fact]
    public void SameNameDifferentContent_GetsNewName_NothingOverwritten()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "tur3.pdf"), "YENİ-SÜRÜMDE-ÜRETİLDİ");
        var (n, _) = AppPaths.MigrateOutputs(App, Data);
        Assert.Equal(2, n);
        Assert.Equal("YENİ-SÜRÜMDE-ÜRETİLDİ", File.ReadAllText(Path.Combine(Data, "tur3.pdf")));   // ezilmedi
        Assert.Equal("PDF-1", File.ReadAllText(Path.Combine(Data, "tur3 (2).pdf")));
    }

    [Fact]
    public void NoOldFolder_OrSameFolder_DoesNothing()
    {
        Assert.Equal((0, (string?)null), AppPaths.MigrateOutputs(Path.Combine(_root, "yok"), Data));
        Assert.Equal((0, (string?)null), AppPaths.MigrateOutputs(App, Path.Combine(App, "outputs")));
    }

    [Fact]
    public void OutputDir_IsNotInsideTheProgramFolder()
    {
        // Kurulu sürümde program klasörü (Velopack "current") güncellemede değişir; çıktılar onun dışında olmalı.
        Assert.False(AppPaths.OutputDir.StartsWith(Path.Combine(AppContext.BaseDirectory, "outputs"), StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(AppPaths.DataDir.TrimEnd('\\'), AppContext.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith("outputs", AppPaths.OutputDir);
        Assert.StartsWith(AppPaths.DataDir, AppPaths.OutputDir);
    }
}
