using NotasyonOtomasyonu.App.Update;
using Xunit;

namespace NotasyonOtomasyonu.AppTests;

/// <summary>Kurulu sürüm güncelken güncelleme penceresi bu sürümün notlarını gösterir (eskiden boş kutu).</summary>
public class CurrentReleaseNotesTests
{
    private static ReleaseInfo Gh(Version v) => new(v, "v" + v, "## Yeni özellikler\n- Deneme", "https://example.invalid/rel", new DateTime(2026, 11, 28), "z", "z.zip", 1, null);

    [Fact]
    public void SameVersionOnGitHub_NotesAndDateShown()
    {
        var r = Updater.CurrentRelease(Gh(Updater.Current));
        Assert.Equal(Updater.Current, r.Version);
        Assert.Contains("Deneme", r.Notes);
        Assert.NotNull(r.Published);
        Assert.False(Updater.IsNewer(r));
    }

    [Fact]
    public void DifferentVersionOrNoInfo_NoForeignNotes()
    {
        var newer = new Version(Updater.Current.Major, Updater.Current.Minor, Updater.Current.Build + 1);
        Assert.Equal("", Updater.CurrentRelease(Gh(newer)).Notes);
        Assert.Equal("", Updater.CurrentRelease(null).Notes);
        Assert.Equal(Updater.Current, Updater.CurrentRelease(null).Version);
    }
}
