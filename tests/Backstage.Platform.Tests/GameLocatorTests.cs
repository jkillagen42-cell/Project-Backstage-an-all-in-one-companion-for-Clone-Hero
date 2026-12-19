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
