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
    public void AfterVelopackUpdate_OutputsInBackupAreMovedToDataFolder()
    {
        // Velopack: eski "current" packages\VelopackTemp	mp_* altına yedeklenir, yeni sürüm current'a gelir.
        var root = Path.Combine(_root, "kurulum");
        var backup = Path.Combine(root, "packages", "VelopackTemp", "tmp_eski");
        var fresh = Path.Combine(root, "packages", "VelopackTemp", "tmp_yeni_bos");
        Directory.CreateDirectory(Path.Combine(backup, "outputs", "raporlar"));
        Directory.CreateDirectory(fresh);
        Directory.CreateDirectory(Path.Combine(root, "current"));
        File.WriteAllText(Path.Combine(backup, "outputs", "tur5.pdf"), "PDF-176");
        File.WriteAllText(Path.Combine(backup, "outputs", "raporlar", "tutanak.docx"), "DOCX-176");
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "tur5.pdf"), "BAŞKA");   // aynı adlı başka dosya ezilmez

        var (n, problem) = AppPaths.RescueOutputsAfterUpdate(Path.Combine(root, "current") + "\\", Data);
        Assert.Null(problem);
        Assert.Equal(2, n);
        Assert.Equal("BAŞKA", File.ReadAllText(Path.Combine(Data, "tur5.pdf")));
        Assert.Equal("PDF-176", File.ReadAllText(Path.Combine(Data, "tur5 (2).pdf")));
        Assert.Equal("DOCX-176", File.ReadAllText(Path.Combine(Data, "raporlar", "tutanak.docx")));
    }

    [Fact]
    public void AfterUpdate_DataFolderNotWritable_FilesGoToInstallRoot_NotLost()
    {
        var root = Path.Combine(_root, "kurulum2");
        var backup = Path.Combine(root, "packages", "VelopackTemp", "tmp_eski");
        Directory.CreateDirectory(Path.Combine(backup, "outputs"));
        Directory.CreateDirectory(Path.Combine(root, "current"));
        File.WriteAllText(Path.Combine(backup, "outputs", "tur7.pdf"), "PDF-176");
        var blocked = Path.Combine(_root, "yazilamaz");
        File.WriteAllText(blocked, "klasör değil dosya");   // hedef klasör oluşturulamaz

        var (n, problem) = AppPaths.RescueOutputsAfterUpdate(Path.Combine(root, "current"), Path.Combine(blocked, "outputs"));
        Assert.Equal(1, n);
        Assert.NotNull(problem);
        Assert.Contains("eski-ciktilar", problem);
        Assert.Equal("PDF-176", File.ReadAllText(Path.Combine(root, "eski-ciktilar", "tur7.pdf")));
        Assert.False(File.Exists(Path.Combine(backup, "outputs", "tur7.pdf")));
    }

    [Fact]
    public void AfterUpdate_NoBackup_DoesNothing()
        => Assert.Equal((0, (string?)null), AppPaths.RescueOutputsAfterUpdate(Path.Combine(_root, "yok", "current"), Data));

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
