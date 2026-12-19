using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class DiagnosticsTests
{
    private static CloneHeroInstall Install(string version, bool writable = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-diag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return new CloneHeroInstall
        {
            ExePath = Path.Combine(dir, "Clone Hero.exe"),
            GameDir = dir,
            Version = version,
            VersionSource = GameVersionSource.VersionJson,
            IsPortable = true,
            DataDir = Path.Combine(dir, "PlayerData"),
            SongsDir = Path.Combine(dir, "PlayerData", "Songs"),
            SettingsIniPath = Path.Combine(dir, "PlayerData", "settings.ini"),
        };
    }

    [Fact]
    public void Missing_install_is_blocking()
    {
        var checks = DiagnosticsRules.Evaluate(null, new AdapterStatus(DeviceStates.AdapterMissing, null, null, null, "not found"), 0);
        Assert.Contains(checks, c => c.Name == "Clone Hero" && c.Status == "FAIL" && c.IsBlocking);
        Assert.Contains(checks, c => c.Name == "Xbox Wireless Adapter" && c.Status == "INFO");
        Assert.Contains(checks, c => c.Name == "Guitar input" && c.Status == "UNVERIFIED");
    }

    [Fact]
    public void Version_gate_passes_for_1_1_and_fails_for_1_0()
    {
        var v11 = DiagnosticsRules.Evaluate(Install("1.1.0.6169"), new AdapterStatus(DeviceStates.AdapterOk, "Xbox Wireless Adapter", "USB\\VID_045E&PID_02FE\\1", "OK", "ok"), 1);
        Assert.Contains(v11, c => c.Name == "Clone Hero version gate" && c.Status == "OK");
        Assert.Contains(v11, c => c.Name == "Xbox Wireless Adapter" && c.Status == "OK");

        var v10 = DiagnosticsRules.Evaluate(Install("1.0.0.4080"), new AdapterStatus(DeviceStates.AdapterMissing, null, null, null, "missing"), 0);
        Assert.Contains(v10, c => c.Name == "Clone Hero version gate" && c.Status == "WARN");
    }

    [Fact]
    public void Adapter_not_ready_is_warn()
    {
        var checks = DiagnosticsRules.Evaluate(Install("1.1.0.6169"), new AdapterStatus(DeviceStates.AdapterNotReady, "XBOX ACC", "USB\\VID_045E&PID_02FE\\1", "Error", "driver error"), 0);
        Assert.Contains(checks, c => c.Name == "Xbox Wireless Adapter" && c.Status == "WARN");
    }

    [Fact]
    public void Version_parsing_handles_v_prefix_and_suffix()
    {
        Assert.Equal(new CloneHeroVersion(1, 1, 0, 6169), CloneHeroVersion.Parse("v1.1.0.6169-final"));
        Assert.True(CloneHeroVersion.Parse("v1.1.0.6169-final") >= CloneHeroVersion.NativeGuitarMinimum);
        Assert.False(CloneHeroVersion.Parse("1.0.0.4080-final") >= CloneHeroVersion.NativeGuitarMinimum);
        Assert.True(CloneHeroVersion.Parse("1.2") >= CloneHeroVersion.NativeGuitarMinimum);
    }

    [Fact]
    public void Release_selection_picks_latest_and_detects_downgrade()
    {
        Assert.Equal("0.1.1", ReleaseSelection.Latest(new[] { "0.1.0", "0.1.1", "0.0.9" }));
        Assert.Equal("0.1.1", ReleaseSelection.Latest(new[] { "0.1.0", "0.1.1", "not a version" }));
        Assert.Null(ReleaseSelection.Latest(new[] { "" }));
        Assert.True(ReleaseSelection.IsUpdate("0.1.0", "0.1.1"));
        Assert.False(ReleaseSelection.IsUpdate("0.1.1", "0.1.0"));
        Assert.False(ReleaseSelection.IsUpdate("0.1.0", "0.1.0"));
        Assert.True(ReleaseSelection.IsDowngrade("0.1.1", "0.1.0"));
        Assert.False(ReleaseSelection.IsDowngrade("0.1.0", "0.1.1"));
    }
}
