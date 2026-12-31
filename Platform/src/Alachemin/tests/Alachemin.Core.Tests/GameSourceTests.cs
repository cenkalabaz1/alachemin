using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Her oyunun kendi kaynağı (pencere ya da ekran) ve katman ekranı profilde saklanır.</summary>
public class GameSourceTests
{
    [Fact]
    public void Switching_games_restores_each_games_source_and_screen()
    {
        var a = new AppSettings { GameName = "Alpha", SourceWindowTitle = "Ekran 2", SourceWindowProcess = "ekran", OverlayScreen = 2 };
        // Beta'ya geç, Beta'nın profili yok: kaynak aynen kalır, Alpha'nınki kaydedilir.
        var beta = (a with { GameName = "Beta" }).SwitchedGame("Alpha");
        Assert.Equal("Ekran 2", beta.SourceWindowTitle);
        Assert.Equal("Ekran 2", beta.Profiles["alpha"].SourceWindowTitle);
        Assert.Equal(2, beta.Profiles["alpha"].OverlayScreen);

        // Beta'da pencere seç, Alpha'ya dön: Alpha'nın ekranı geri gelir.
        var edited = beta with { SourceWindowTitle = "Oyun Penceresi", SourceWindowProcess = "game", OverlayScreen = 0 };
        var back = (edited with { GameName = "Alpha" }).SwitchedGame("Beta");
        Assert.Equal("Ekran 2", back.SourceWindowTitle);
        Assert.Equal("ekran", back.SourceWindowProcess);
        Assert.Equal(2, back.OverlayScreen);
        Assert.Equal("Oyun Penceresi", back.Profiles["beta"].SourceWindowTitle);
        Assert.Equal(0, back.Profiles["beta"].OverlayScreen);
    }

    [Fact]
    public void Old_profiles_without_source_keep_the_current_one()
    {
        var old = new GameProfile(new SubtitleStyle(), OverlayPlacement.Cover, 100, Geometry.NormRect.SubtitleBand);
        var s = new AppSettings { GameName = "Beta", SourceWindowTitle = "Ekran 1", SourceWindowProcess = "ekran", OverlayScreen = 1, Profiles = new() { ["gamma"] = old } };
        var g = (s with { GameName = "Gamma" }).SwitchedGame("Beta");
        Assert.Equal("Ekran 1", g.SourceWindowTitle);
        Assert.Equal(1, g.OverlayScreen);
    }

    [Fact]
    public void Profile_screen_is_clamped()
    {
        var p = new GameProfile(new SubtitleStyle(), OverlayPlacement.Cover, 100, Geometry.NormRect.SubtitleBand, OverlayScreen: 99, SourceWindowTitle: "  ").Sanitized();
        Assert.Equal(8, p.OverlayScreen);
        Assert.Null(p.SourceWindowTitle);
    }
}
