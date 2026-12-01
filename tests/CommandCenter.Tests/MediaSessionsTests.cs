using CommandCenter.Agent.Host.Desktop;

namespace CommandCenter.Tests;

public class MediaSessionsTests
{
    [Theory]
    [InlineData("Spotify.exe", "Spotify", null, true)]
    [InlineData("Chrome", "chrome", null, true)]
    [InlineData("MSEdge", "msedge", null, true)]
    [InlineData("vlc.exe", "vlc", null, true)]
    [InlineData("Spotify.exe", "chrome", null, false)]
    [InlineData("Chrome", null, null, false)]
    [InlineData("", "chrome", null, false)]
    // Paketli uygulama: ses oturumu kimliğinde paket aile adı geçer
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Microsoft.Media.Player",
        @"{0.0.0.00000000}.{abc}|1%b#Microsoft.ZuneMusic_11.2_x64__8wekyb3d8bbwe%b{def}", true)]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Microsoft.Media.Player",
        @"{0.0.0.00000000}.{abc}|1%b#Microsoft.ZuneMusic_8wekyb3d8bbwe%b{def}", true)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", null, true)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "chrome", "x|chrome.exe", false)]
    public void MatchesPlayerToAudioSession(string aumid, string? process, string? instance, bool expected) =>
        Assert.Equal(expected, MediaSessions.Matches(aumid, process, instance));

    [Fact]
    public void PackagedPlayerMatchesByProcessPackage()
    {
        // Medya Oynatıcı: işlem adı ve oturum kimliği paketi göstermez, yalnızca işlemin paket aile adı eşleşir.
        const string aumid = "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic";
        const string instance = @"{0.0.0.00000000}.{dfd9}|#%b{B4350239-DFDA-40EB-A50E-09A8E627CC3E}|1%b#";
        Assert.False(MediaSessions.Matches(aumid, "Microsoft.Media.Player", instance));
        Assert.True(MediaSessions.Matches(aumid, "Microsoft.Media.Player", instance, "Microsoft.ZuneMusic_8wekyb3d8bbwe"));
        Assert.False(MediaSessions.Matches(aumid, "Microsoft.Media.Player", instance, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"));
    }

}
