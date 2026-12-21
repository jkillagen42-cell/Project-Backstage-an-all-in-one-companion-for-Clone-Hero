using System.Diagnostics;
using Backstage.Core;
using Backstage.Platform;
using Xunit;

namespace Backstage.Platform.Tests;

public sealed class SessionAndSingleInstanceTests
{
    [Fact]
    public void Single_instance_guard_blocks_a_second_owner_and_releases_on_dispose()
    {
        var name = @"Local\BackstageTest-" + Guid.NewGuid().ToString("N");
        var first = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(first);
        try
        {
            var second = SingleInstanceGuard.TryAcquire(name);
            Assert.Null(second);
        }
        finally
        {
            first!.Dispose();
        }

        using var third = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(third);
    }

    [Fact]
    public async Task Close_gracefully_refuses_a_process_whose_start_time_no_longer_matches()
    {
        using var current = Process.GetCurrentProcess();
        var owned = SessionProcesses.Capture(current, current.MainModule!.FileName!, "Test app");
        Assert.NotNull(owned);
        Assert.Equal(current.Id, owned!.Pid);

        var altered = owned with { StartTimeUtc = owned.StartTimeUtc.AddMinutes(-5) };
        var result = await SessionProcesses.CloseGracefullyAsync(altered, TimeSpan.FromMilliseconds(50));

        Assert.False(result.Owned);
        Assert.False(result.Closed);
        Assert.Contains("left running", result.Detail);
        Assert.False(current.HasExited);
    }

    [Fact]
    public async Task Close_gracefully_reports_an_already_closed_process()
    {
        var owned = new OwnedProcess(int.MaxValue, DateTime.UtcNow, @"C:\missing\app.exe", "Test app");

        var result = await SessionProcesses.CloseGracefullyAsync(owned, TimeSpan.FromMilliseconds(50));

        Assert.True(result.Owned);
        Assert.True(result.Closed);
        Assert.Contains("Already closed", result.Detail);
    }

    [Fact]
    public async Task Window_placement_leave_as_opened_does_nothing()
    {
        using var current = Process.GetCurrentProcess();

        var result = await WindowPlacement.ApplyAsync(current, SessionWindowPlacement.LeaveAsOpened, TimeSpan.Zero);

        Assert.False(result.Moved);
        Assert.Contains("leave as opened", result.Detail);
    }

    [Fact]
    public void Launch_executable_rejects_a_missing_file_with_a_clear_error()
    {
        var missing = Path.Combine(Path.GetTempPath(), "bs-missing-" + Guid.NewGuid().ToString("N") + ".exe");

        var error = Assert.Throws<FileNotFoundException>(() => GameLauncher.LaunchExecutable(missing));

        Assert.Contains("executable was not found", error.Message);
    }
}
