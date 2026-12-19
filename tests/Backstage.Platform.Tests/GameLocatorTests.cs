using Backstage.Platform;
using Xunit;

namespace Backstage.Platform.Tests;

public sealed class GameLocatorTests
{
    [Fact]
    public void Valid_explicit_executable_override_is_selected()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-game-locator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var exe = Path.Combine(root, "Clone Hero.exe");
        File.WriteAllText(exe, "not executed");

        var detected = GameLocator.Detect(exe);

        Assert.NotNull(detected);
        Assert.Equal(Path.GetFullPath(exe), detected!.ExePath);
        Assert.False(detected.IsPortable);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clone Hero"), detected.DataDir);
    }

    [Fact]
    public void Portable_install_uses_its_local_player_data_and_score_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-game-locator-portable-" + Guid.NewGuid().ToString("N"));
        var playerData = Path.Combine(root, "PlayerData");
        Directory.CreateDirectory(playerData);
        var exe = Path.Combine(root, "Clone Hero.exe");
        File.WriteAllText(exe, "not executed");
        File.WriteAllText(Path.Combine(playerData, "settings.ini"), "[song]");

        var detected = GameLocator.Detect(exe);

        Assert.NotNull(detected);
        Assert.True(detected!.IsPortable);
        Assert.Equal(playerData, detected.DataDir);
        Assert.Equal(Path.Combine(root, "GameData"), detected.ScoreDir);
        Assert.Equal(Path.Combine(playerData, "settings.ini"), detected.SettingsIniPath);
    }

    [Fact]
    public void Nonportable_score_path_uses_sibling_LocalLow_without_rewriting_other_path_components()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-game-locator-local-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var exe = Path.Combine(root, "Clone Hero.exe");
        File.WriteAllText(exe, "not executed");

        var detected = GameLocator.Detect(exe);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var parent = Path.GetDirectoryName(localAppData.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? localAppData;

        Assert.NotNull(detected);
        Assert.Equal(Path.Combine(parent, "LocalLow", "srylain Inc_", "Clone Hero"), detected!.ScoreDir);
    }

    [Fact]
    public void Invalid_explicit_executable_override_does_not_silently_select_another_install()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-game-locator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var alternate = Path.Combine(root, "Clone Hero.exe");
        File.WriteAllText(alternate, "not executed");
        var invalidOverride = Path.Combine(root, "missing", "Clone Hero.exe");

        var detected = GameLocator.Detect(invalidOverride);

        Assert.Null(detected);
    }
}
