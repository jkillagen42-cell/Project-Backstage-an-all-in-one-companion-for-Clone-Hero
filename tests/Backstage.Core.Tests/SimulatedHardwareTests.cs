using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class SimulatedHardwareTests
{
    [Fact]
    public void Detection_covers_models_and_adapter_states()
    {
        var lab = new VirtualHardwareLab(7);
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.AddController("strat", SimulatedControllerModel.Rb4Stratocaster);
        lab.AddController("riff", SimulatedControllerModel.Riffmaster);
        lab.AddController("usb", SimulatedControllerModel.GenericUsbGuitar);

        Assert.True(lab.IsSimulated);
        Assert.Contains("Simulated", lab.ScopeNote);
        Assert.False(lab.Connect("jaguar"));
        lab.SetAdapterState(SimulatedLinkState.DriverMissing);
        Assert.False(lab.Connect("jaguar"));
        Assert.True(lab.Connect("riff"));
        Assert.True(lab.Connect("usb"));

        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));
        Assert.True(lab.Connect("strat"));

        var detection = lab.Detect();
        Assert.True(detection.IsSimulated);
        Assert.Contains("Simulated", detection.AdapterLine);
        Assert.Contains("Simulated", detection.Note);
        Assert.Equal(4, detection.Controllers.Count);
        Assert.All(detection.Controllers, c => Assert.True(c.IsSimulated));
        Assert.Contains(detection.Controllers, c => c.DeviceId == "jaguar" && c.Link == SimulatedLinkState.Connected);
        Assert.Contains(detection.Controllers, c => c.DeviceId == "usb" && c.Link == SimulatedLinkState.Connected);
    }

    [Fact]
    public void Pairing_guidance_matches_adapter_state_and_model()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.AddController("strat", SimulatedControllerModel.Rb4Stratocaster);
        lab.AddController("riff", SimulatedControllerModel.Riffmaster);
        lab.AddController("usb", SimulatedControllerModel.GenericUsbGuitar);
        lab.AddController("bt", SimulatedControllerModel.GenericBluetoothGuitar);

        Assert.Null(lab.PairingGuide("missing"));

        lab.SetAdapterState(SimulatedLinkState.AdapterMissing);
        var missing = lab.PairingGuide("jaguar")!;
        Assert.True(missing.IsSimulated);
        Assert.Contains(missing.Steps, s => s.Contains("USB port"));

        lab.SetAdapterState(SimulatedLinkState.DriverMissing);
        Assert.Contains(lab.PairingGuide("jaguar")!.Steps, s => s.Contains("Device Manager"));

        lab.SetAdapterState(SimulatedLinkState.Unpaired);
        var unpairedJaguar = lab.PairingGuide("jaguar")!;
        Assert.Contains(unpairedJaguar.Steps, s => s.Contains("firmware") && s.Contains("Jaguar"));
        Assert.Contains(unpairedJaguar.Steps, s => s.Contains("sync button"));
        var unpairedStrat = lab.PairingGuide("strat")!;
        Assert.Contains(unpairedStrat.Steps, s => s.Contains("no firmware update"));

        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));
        var connected = lab.PairingGuide("jaguar")!;
        Assert.Contains(connected.Steps, s => s.Contains("simulated link is connected"));
        Assert.Contains("unverified", connected.Steps.Last());

        Assert.Contains(lab.PairingGuide("riff")!.Steps, s => s.Contains("dongle"));
        Assert.Contains(lab.PairingGuide("usb")!.Steps, s => s.Contains("game controller"));
        Assert.Contains(lab.PairingGuide("bt")!.Steps, s => s.Contains("Bluetooth"));
    }

    [Fact]
    public void Stuck_fret_and_unresponsive_strum_faults_are_simulated()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));

        var press = Assert.Single(lab.Press("jaguar", SimulatedControl.Green, true));
        Assert.True(press.IsSimulated);
        Assert.True(press.Pressed);
        lab.SetStuckFretFault("jaguar", true);
        Assert.Empty(lab.Press("jaguar", SimulatedControl.Green, false));
        Assert.Equal(SimulatedFrets.Green, lab.Find("jaguar")!.Frets);
        var released = Assert.Single(lab.ClearStuckFretFault("jaguar"));
        Assert.False(released.Pressed);
        Assert.Equal(SimulatedControl.Green, released.Control);
        Assert.Equal(SimulatedFrets.None, lab.Find("jaguar")!.Frets);

        lab.SetUnresponsiveStrumFault("jaguar", true);
        Assert.Empty(lab.Press("jaguar", SimulatedControl.StrumDown, true));
        lab.SetUnresponsiveStrumFault("jaguar", false);
        Assert.Single(lab.Press("jaguar", SimulatedControl.StrumDown, true));
        Assert.Empty(lab.Press("missing", SimulatedControl.Green, true));
    }

    [Fact]
    public void Simultaneous_frets_whammy_and_tilt_are_reported()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("strat", SimulatedControllerModel.Rb4Stratocaster);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("strat"));

        Assert.Single(lab.Press("strat", SimulatedControl.Green, true));
        Assert.Single(lab.Press("strat", SimulatedControl.Red, true));
        Assert.Equal(SimulatedFrets.Green | SimulatedFrets.Red, lab.Find("strat")!.Frets);

        var whammy = Assert.Single(lab.SetWhammy("strat", 0.5));
        Assert.Equal(SimulatedControl.Whammy, whammy.Control);
        Assert.InRange(whammy.Value, 0.49, 0.51);
        Assert.True(whammy.Pressed);
        Assert.Empty(lab.SetWhammy("strat", 0.5));

        Assert.Single(lab.Press("strat", SimulatedControl.Tilt, true));
        Assert.True(lab.Find("strat")!.Tilt);
    }

    [Fact]
    public void Intermittent_link_drops_inputs_deterministically()
    {
        var lab = new VirtualHardwareLab(seed: 123);
        lab.AddController("usb", SimulatedControllerModel.GenericUsbGuitar);
        Assert.True(lab.Connect("usb"));
        Assert.True(lab.SetIntermittentLink("usb", 0.5));

        int delivered = 0;
        for (int i = 0; i < 200; i++)
            delivered += lab.Press("usb", i % 2 == 0 ? SimulatedControl.Green : SimulatedControl.Red, true).Count;

        var controller = lab.Find("usb")!;
        Assert.True(controller.DroppedInputs > 0);
        Assert.True(delivered > 0);
        Assert.Equal(200, delivered + controller.DroppedInputs);
        Assert.Equal(SimulatedLinkState.Intermittent, lab.Detect().Controllers[0].Link);
    }

    [Fact]
    public void Disconnect_releases_held_inputs_and_reconnect_restores_use()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));
        Assert.Single(lab.Press("jaguar", SimulatedControl.Green, true));
        Assert.Single(lab.Press("jaguar", SimulatedControl.StarPower, true));
        Assert.Single(lab.SetWhammy("jaguar", 0.4));

        var recovery = lab.Disconnect("jaguar");
        Assert.True(recovery.IsSimulated);
        Assert.Contains(recovery.Released, e => e.Control == SimulatedControl.Green && !e.Pressed);
        Assert.Contains(recovery.Released, e => e.Control == SimulatedControl.StarPower && !e.Pressed);
        Assert.Contains(recovery.Released, e => e.Control == SimulatedControl.Whammy && !e.Pressed);

        var controller = lab.Find("jaguar")!;
        Assert.Equal(SimulatedFrets.None, controller.Frets);
        Assert.Equal(0, controller.Whammy, 3);
        Assert.Equal(SimulatedLinkState.Disconnected, controller.Link);
        Assert.Empty(lab.Press("jaguar", SimulatedControl.Green, true));

        Assert.True(lab.Connect("jaguar"));
        Assert.Single(lab.Press("jaguar", SimulatedControl.Green, true));
    }

    [Fact]
    public void Multiple_controllers_and_adapter_loss_stay_isolated()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar-a", SimulatedControllerModel.Rb4Jaguar);
        lab.AddController("jaguar-b", SimulatedControllerModel.Rb4Jaguar);
        lab.AddController("usb", SimulatedControllerModel.GenericUsbGuitar);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar-a"));
        Assert.True(lab.Connect("jaguar-b"));
        Assert.True(lab.Connect("usb"));

        Assert.Single(lab.Press("jaguar-a", SimulatedControl.Green, true));
        Assert.Equal(SimulatedFrets.Green, lab.Find("jaguar-a")!.Frets);
        Assert.Equal(SimulatedFrets.None, lab.Find("jaguar-b")!.Frets);

        var released = lab.SetAdapterState(SimulatedLinkState.AdapterMissing);
        Assert.Contains(released, e => e.DeviceId == "jaguar-a" && e.Control == SimulatedControl.Green);
        Assert.DoesNotContain(released, e => e.DeviceId == "usb");
        Assert.Equal(SimulatedFrets.None, lab.Find("jaguar-a")!.Frets);

        var detection = lab.Detect();
        Assert.Contains(detection.Controllers, c => c.DeviceId == "jaguar-a" && c.Link == SimulatedLinkState.AdapterMissing);
        Assert.Contains(detection.Controllers, c => c.DeviceId == "usb" && c.Link == SimulatedLinkState.Connected);
    }

    [Fact]
    public void Low_battery_and_diagnostics_are_labelled_simulated()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.SetBattery("jaguar", 15);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));
        Assert.True(lab.Find("jaguar")!.IsLowBattery);

        var detection = lab.Detect();
        Assert.Contains(detection.Controllers, c => c.DeviceId == "jaguar" && c.LowBattery);
        Assert.Contains("low battery", detection.Controllers[0].Description);

        var status = SimulatedDiagnostics.ToAdapterStatus(lab);
        Assert.True(status.IsOk);
        Assert.Contains("Simulated", status.Message);

        var checks = SimulatedDiagnostics.Evaluate(lab, null, 0);
        Assert.Contains(checks, c => c.Name == "Simulated controller lab" && c.Detail.Contains("Simulated"));
        Assert.Contains(checks, c => c.Name == "Simulated controller jaguar" && c.Status == "WARN" && c.Detail.Contains("Simulated"));
        Assert.Contains(checks, c => c.Name == "Xbox Wireless Adapter" && c.Detail.Contains("Simulated"));
        Assert.Contains(checks, c => c.Name == "Guitar input" && c.Status == "UNVERIFIED");
    }

    [Fact]
    public void Mappings_are_assumed_and_labelled_for_every_model()
    {
        foreach (var model in Enum.GetValues<SimulatedControllerModel>())
        {
            var mappings = SimulatedControllerMap.ForModel(model);
            Assert.All(mappings, m => Assert.True(m.IsSimulated));
            Assert.Contains(mappings, m => m.Control == SimulatedControl.Green && m.Button == CloneHeroButton.Green);
            Assert.Contains(mappings, m => m.Control == SimulatedControl.Orange && m.Button == CloneHeroButton.Orange);
            Assert.Contains(mappings, m => m.Control == SimulatedControl.StrumUp && m.Button == CloneHeroButton.StrumUp);
            Assert.Contains(mappings, m => m.Control == SimulatedControl.StarPower && m.Button == CloneHeroButton.StarPower);
            Assert.Contains(mappings, m => m.Control == SimulatedControl.Tilt && m.Button == CloneHeroButton.Tilt);
            Assert.Contains(mappings, m => m.Note.Contains("Simulated"));
        }
    }
}
