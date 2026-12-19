using Backstage.Core;
using Backstage.Platform;
using Xunit;

namespace Backstage.Platform.Tests;

public sealed class GameLauncherTests
{
    [Fact]
    public void Running_process_with_matching_executable_path_is_detected()
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        var executablePath = current.MainModule!.FileName!;

        Assert.True(GameLauncher.IsRunning(executablePath));
    }

    [Fact]
    public void Missing_game_executable_fails_with_a_clear_file_error()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-launch-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var exe = Path.Combine(root, "Clone Hero.exe");
        var install = new CloneHeroInstall { ExePath = exe, GameDir = root };

        var error = Assert.Throws<FileNotFoundException>(() => GameLauncher.Launch(install));

        Assert.Contains("Clone Hero.exe was not found", error.Message);
    }

    [Fact]
    public void Invalid_executable_is_reported_by_the_operating_system()
    {
        var root = Path.Combine(Path.GetTempPath(), "bs-launch-invalid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var exe = Path.Combine(root, "Clone Hero.exe");
        File.WriteAllText(exe, "not an executable");
        var install = new CloneHeroInstall { ExePath = exe, GameDir = root };

        Assert.ThrowsAny<System.ComponentModel.Win32Exception>(() => GameLauncher.Launch(install));
    }
}
