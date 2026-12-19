using Backstage.Platform;
using Xunit;

namespace Backstage.Platform.Tests;

public sealed class WindowsControllerProbeTests
{
    [Fact]
    public void Probe_is_read_only_and_labels_physical_input_unverified()
    {
        var snapshot = WindowsControllerProbe.Probe(null);

        Assert.False(snapshot.IsSimulated);
        Assert.True(snapshot.Note.Contains("unverified", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(snapshot.Adapter);
        Assert.NotNull(snapshot.PairedControllers);
    }

    [Fact]
    public void XInput_poll_is_safe_without_hardware()
    {
        var states = XInputProbe.PollAll();

        Assert.NotNull(states);
    }

    [Fact]
    public void Adapter_probe_checks_both_official_hardware_ids()
    {
        Assert.Contains("VID_045E&PID_02E6", WindowsDeviceProbe.AdapterWhereClause);
        Assert.Contains("VID_045E&PID_02FE", WindowsDeviceProbe.AdapterWhereClause);
    }
}
