using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class ControllerCenterTests
{
    private static CloneHeroInstall Install(string version)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-cc-" + Guid.NewGuid().ToString("N"));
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

    private static ControllerProbeSnapshot JaguarSnapshot(CloneHeroInstall? install, bool adapterConnected = true, bool legacyTools = false)
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.SetAdapterState(adapterConnected ? SimulatedLinkState.Connected : SimulatedLinkState.AdapterMissing);
        if (adapterConnected) Assert.True(lab.Connect("jaguar"));
        return ControllerProbeFactory.FromSimulatedLab(lab, ControllerKind.Rb4Jaguar, install, legacyTools);
    }

    [Fact]
    public void Healthy_native_path_is_preferred_and_labelled_simulated()
    {
        var snapshot = JaguarSnapshot(Install("1.1.0.6169"));
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.True(report.IsSimulated);
        Assert.Equal(ControllerConnectionPath.NativeCloneHero, report.Connection.Path);
        Assert.True(report.Connection.PreferNative);
        Assert.False(report.Connection.UseLegacyMapper);
        Assert.Contains(report.Health, c => c.Name == "Xbox Wireless Adapter" && c.Status == "OK" && c.Detail.Contains("Simulated"));
        Assert.Contains(report.Health, c => c.Name == "Adapter driver" && c.Status == "OK");
        Assert.Contains(report.Health, c => c.Name == "Adapter service (mt7612US)" && c.Status == "OK");
        Assert.Contains(report.Health, c => c.Name == "Xbox Game Input service (xboxgip)" && c.Status == "OK");
        Assert.Contains(report.Health, c => c.Name == "Paired guitar" && c.Status == "OK");
        Assert.Contains(report.Health, c => c.Name == "Clone Hero native controller support" && c.Status == "OK");
        Assert.Contains(report.Health, c => c.Name == "Controller input" && c.Status == "UNVERIFIED");
        Assert.Contains(report.Health, c => c.Name == "Physical verification" && c.Status == "UNVERIFIED");
        Assert.Equal(1, report.Wizard.Count(s => s.Status == "CURRENT"));
        Assert.Contains(report.Mappings, m => m.Control.Contains("Green") && m.Note.Contains("ASSUMPTION"));
    }

    [Fact]
    public void Old_clone_hero_uses_legacy_path_and_repair_asks_before_installing()
    {
        var snapshot = JaguarSnapshot(Install("1.0.0.4080"));
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Equal(ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm, report.Connection.Path);
        Assert.True(report.Connection.UseLegacyMapper);
        Assert.False(report.Connection.PreferNative);
        Assert.Contains(report.Health, c => c.Name == "Clone Hero native controller support" && c.Status == "WARN");
        Assert.Contains(report.Health, c => c.Name == "RB4InstrumentMapper" && c.Status == "WARN");
        Assert.Contains(report.Health, c => c.Name == "ViGEmBus" && c.Status == "WARN");

        var vigem = Assert.Single(report.Repairs, r => r.Kind == RepairActionKind.InstallViGEmBus);
        Assert.True(vigem.RequiresConfirmation);
        Assert.True(vigem.RequiresAdmin);
        var mapper = Assert.Single(report.Repairs, r => r.Kind == RepairActionKind.InstallRb4InstrumentMapper);
        Assert.True(mapper.RequiresConfirmation);
        Assert.True(mapper.RequiresAdmin);
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenJoyCpl);

        Assert.Contains(report.Mappings, m => m.Control == "Green fret" && m.VirtualInput == "Xbox 360 A");
        Assert.Contains(report.Mappings, m => m.Control == "Orange fret" && m.VirtualInput == "Xbox 360 LB");
        Assert.Contains(report.Mappings, m => m.Control == "Strum up / down" && m.VirtualInput == "D-pad up / down");
        Assert.Contains(report.Mappings, m => m.Control == "Whammy" && m.VirtualInput == "Right stick X");
        Assert.Contains(report.Mappings, m => m.Control == "Tilt" && m.VirtualInput.Contains("positive half"));
        Assert.Contains(report.Mappings, m => m.Control == "Solo (lower) frets" && m.VirtualInput.Contains("OR lower"));
        Assert.Contains(report.Mappings, m => m.Control == "Pickup switch" && m.VirtualInput.Contains("Left trigger"));
    }

    [Fact]
    public void Missing_adapter_plans_checks_and_firmware_guidance()
    {
        var snapshot = JaguarSnapshot(Install("1.1.0.6169"), adapterConnected: false);
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Contains(report.Health, c => c.Name == "Xbox Wireless Adapter" && c.Status == "WARN");
        Assert.Contains(report.Health, c => c.Name == "Paired guitar" && c.Status == "UNVERIFIED");
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenDeviceManager);
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenWindowsUpdate);
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenBluetoothSettings);
        var firmware = Assert.Single(report.Repairs, r => r.Kind == RepairActionKind.OpenFirmwareInstructions);
        Assert.False(firmware.RequiresConfirmation);
        Assert.Contains(report.Wizard, s => s.Id == "adapter" && s.Status == "CURRENT");
        Assert.Contains(report.Wizard, s => s.Title.Contains("sync") && s.Detail.Contains("D-pad") && s.Detail.Contains("Everything else"));
    }

    [Fact]
    public void Jaguar_firmware_is_guided_because_version_cannot_be_read()
    {
        var snapshot = JaguarSnapshot(null, adapterConnected: false);
        var firmware = ControllerCenterRules.Firmware(snapshot, ControllerKind.Rb4Jaguar);

        Assert.False(firmware.CanDetectFirmwareVersion);
        Assert.True(firmware.UpdateNeededWhenNotPairing);
        Assert.Contains(firmware.Steps, s => s.Contains("Check pairing first"));
        Assert.Contains(firmware.Steps, s => s.Contains("HmxGuitarFlashTool.exe"));
        Assert.Contains(firmware.Steps, s => s.Contains("microUSB"));
        Assert.Contains(firmware.Steps, s => s.Contains("pickguard"));
        Assert.Contains(firmware.Steps, s => s.Contains("Red and Blue") && s.Contains("Xbox Guide"));
        Assert.Contains(firmware.Steps, s => s.Contains("cannot be applied using a Mac"));
        Assert.Contains(firmware.Steps, s => s.Contains("Retry"));
        Assert.Contains("bit.ly/xb1jaguarfw", firmware.DownloadUrl);
        Assert.Contains("wiki.clonehero.net", firmware.InstructionsUrl);
        Assert.Contains("Ask before installing", firmware.Note);

        var strat = ControllerCenterRules.Firmware(snapshot, ControllerKind.Rb4Stratocaster);
        Assert.False(strat.UpdateNeededWhenNotPairing);
        Assert.False(strat.CanDetectFirmwareVersion);
        Assert.Empty(strat.Steps);
        Assert.True(strat.Title.Contains("no firmware update needed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Driver_and_service_problems_are_reported_and_restart_asks()
    {
        var snapshot = new ControllerProbeSnapshot
        {
            Adapter = new AdapterStatus(DeviceStates.AdapterOk, "Xbox Wireless Adapter for Windows", "USB\\VID_045E&PID_02FE\\1", "OK", "Adapter is present and OK."),
            AdapterDriver = new AdapterDriverSnapshot("Microsoft", "1.0.0.0", 10, null, "mt7612us.inf"),
            AdapterService = new ServiceSnapshot("mt7612US", "Xbox Wireless Adapter driver service", "Stopped", true),
            GameInputService = new ServiceSnapshot("xboxgip", "Xbox Game Input Protocol Driver", "Stopped", true),
            PairedControllers = new[] { new PairedControllerSnapshot("Xbox compatible game controller", "HID\\1", "OK", true) },
            Install = Install("1.1.0.6169"),
            IsSimulated = false,
            Note = "Read-only test snapshot.",
        };
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Contains(report.Health, c => c.Name == "Adapter driver" && c.Status == "WARN" && c.Detail.Contains("problem code 10"));
        Assert.Contains(report.Health, c => c.Name == "Adapter service (mt7612US)" && c.Status == "WARN");
        Assert.Contains(report.Health, c => c.Name == "Xbox Game Input service (xboxgip)" && c.Status == "WARN");
        Assert.Contains(report.Health, c => c.Name == "Paired guitar" && c.Status == "OK");
        var restart = Assert.Single(report.Repairs, r => r.Kind == RepairActionKind.RestartPc);
        Assert.True(restart.RequiresConfirmation);
        Assert.False(restart.RequiresAdmin);
        Assert.Contains("mt7612US", restart.Description);
        // xboxgip may legitimately stay stopped while the adapter is OK, so it is not part of the restart advice.
        Assert.DoesNotContain("xboxgip", restart.Description);
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenDeviceManager);
    }

    [Fact]
    public void Stopped_xboxgip_is_part_of_the_restart_advice_only_when_the_adapter_is_not_ok()
    {
        var snapshot = new ControllerProbeSnapshot
        {
            Adapter = new AdapterStatus(DeviceStates.AdapterNotReady, "Xbox Wireless Adapter for Windows", "USB\\VID_045E&PID_02FE\\1", "Error", "Adapter present but not ready."),
            AdapterDriver = new AdapterDriverSnapshot("Microsoft", "1.0.0.0", 10, null, "mt7612us.inf"),
            AdapterService = new ServiceSnapshot("mt7612US", "Xbox Wireless Adapter driver service", "Stopped", true),
            GameInputService = new ServiceSnapshot("xboxgip", "Xbox Game Input Protocol Driver", "Stopped", true),
            Install = Install("1.1.0.6169"),
            IsSimulated = false,
        };
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        var restart = Assert.Single(report.Repairs, r => r.Kind == RepairActionKind.RestartPc);
        Assert.Contains("mt7612US", restart.Description);
        Assert.Contains("xboxgip", restart.Description);
    }

    [Fact]
    public void No_clone_hero_is_blocking_and_guide_only()
    {
        var snapshot = new ControllerProbeSnapshot { IsSimulated = true, Note = "Simulated test snapshot." };
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Equal(ControllerConnectionPath.GuideOnly, report.Connection.Path);
        Assert.Contains(report.Health, c => c.Name == "Clone Hero" && c.Status == "FAIL" && c.IsBlocking);
        Assert.Contains(report.Repairs, r => r.Kind == RepairActionKind.OpenCloneHero);
        Assert.DoesNotContain(report.Repairs, r => r.Kind == RepairActionKind.InstallViGEmBus);
    }

    [Fact]
    public void Midi_advice_uses_assumed_templates_and_midi_learn()
    {
        var lab = new VirtualHardwareLab();
        var snapshot = ControllerProbeFactory.FromSimulatedLab(lab, ControllerKind.MidiKeyboard, Install("1.1.0.6169"));
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.MidiKeyboard);

        Assert.Equal(ControllerConnectionPath.NativeMidi, report.Connection.Path);
        Assert.Contains(report.Health, c => c.Name == "MIDI device" && c.Status == "INFO" && c.Detail.Contains("Simulated Nektar Impact LX25+"));
        Assert.Contains(report.Mappings, m => m.VirtualInput.Contains("MIDI notes 60..64"));
        Assert.Contains(report.Mappings, m => m.VirtualInput.Contains("MIDI CC 1") && m.VirtualInput.Contains("pitch bend"));
        Assert.Contains(report.Mappings, m => m.Control == "MIDI Learn");
        Assert.Contains(report.Mappings, m => m.Note.Contains("Assumed template"));
        Assert.Equal(1, report.Wizard.Count(s => s.Status == "CURRENT"));

        var drum = ControllerCenterRules.Evaluate(snapshot, ControllerKind.DrumKit);
        Assert.Equal(ControllerConnectionPath.NativeMidi, drum.Connection.Path);
        Assert.Contains(drum.Mappings, m => m.Control == "Drum pads and cymbals");
        Assert.Contains("built-in MIDI mapper", drum.Connection.Detail);
        Assert.Contains("duplicate inputs", drum.Connection.Detail);
    }

    [Fact]
    public void Simulated_lab_models_pickup_switch_and_duplicate_input_fault()
    {
        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar", SimulatedControllerModel.Rb4Jaguar);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("jaguar"));

        var pickup = Assert.Single(lab.SetPickupSwitch("jaguar", 3));
        Assert.Equal(SimulatedControl.PickupSwitch, pickup.Control);
        Assert.True(pickup.IsSimulated);
        Assert.InRange(pickup.Value, 0.49, 0.51);
        Assert.Empty(lab.SetPickupSwitch("jaguar", 3));
        Assert.Equal(3, lab.Find("jaguar")!.PickupPosition);

        lab.SetDuplicateInputFault("jaguar", true);
        var doubled = lab.Press("jaguar", SimulatedControl.Green, true);
        Assert.Equal(2, doubled.Count);
        Assert.All(doubled, e => Assert.Equal(SimulatedControl.Green, e.Control));
        Assert.Equal(2, lab.SetPickupSwitch("jaguar", 5).Count);
        lab.SetDuplicateInputFault("jaguar", false);
        Assert.Single(lab.Press("jaguar", SimulatedControl.Green, false));
        Assert.Empty(lab.SetPickupSwitch("missing", 2));
    }

    [Fact]
    public void Duplicate_detector_finds_repeats_chatter_and_bad_releases()
    {
        var detector = new DuplicateInputDetector();
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Green, true, 0, true)));
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Green, false, 100, true)));
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Red, true, 200, true)));
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Red, false, 300, true)));

        // Simultaneous different controls and the same control on another device are not duplicates.
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Green, true, 400, true)));
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Red, true, 401, true)));
        Assert.Empty(detector.Observe(new InputObservation("b", SimulatedControl.Green, true, 402, true)));

        var repeated = detector.Observe(new InputObservation("a", SimulatedControl.Yellow, true, 500, true));
        Assert.Empty(repeated);
        var repeatFinding = Assert.Single(detector.Observe(new InputObservation("a", SimulatedControl.Yellow, true, 520, true)));
        Assert.Equal("Repeated press without release", repeatFinding.Kind);
        Assert.Contains("Simulated", repeatFinding.Detail);

        detector.Reset();
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Blue, true, 0, false)));
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Blue, false, 10, false)));
        var chatter = Assert.Single(detector.Observe(new InputObservation("a", SimulatedControl.Blue, true, 20, false)));
        Assert.Equal("Chatter / double press", chatter.Kind);

        detector.Reset();
        var stray = Assert.Single(detector.Observe(new InputObservation("a", SimulatedControl.Orange, false, 50, true)));
        Assert.Equal("Release without press", stray.Kind);

        detector.Reset();
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Whammy, true, 100, true, 0.5)));
        var axis = Assert.Single(detector.Observe(new InputObservation("a", SimulatedControl.Whammy, true, 105, true, 0.5)));
        Assert.Equal("Duplicate axis event", axis.Kind);
        Assert.Empty(detector.Observe(new InputObservation("a", SimulatedControl.Whammy, true, 200, true, 0.5)));
    }

    [Fact]
    public void Latency_probe_reports_software_samples_only()
    {
        var probe = new ControllerLatencyProbe();
        var empty = probe.Summary();
        Assert.Equal(0, empty.Samples);
        Assert.True(empty.IsSoftwareEstimate);
        Assert.Contains("unverified", empty.Note);

        const long ticks = 10000;
        probe.Record(0, 80, ticks);
        probe.Record(0, 120, ticks);
        probe.Record(0, 50, 0);
        probe.Record(100, 50, ticks);
        var summary = probe.Summary();
        Assert.Equal(2, summary.Samples);
        Assert.Equal(10.0, summary.AverageMs, 3);
        Assert.Equal(12.0, summary.MaxMs, 3);
        Assert.Equal(2.0, summary.JitterMs, 3);
        Assert.True(summary.IsSoftwareEstimate);
        Assert.Contains("Software timing estimate", summary.Note);

        probe.Reset();
        Assert.Equal(0, probe.Summary().Samples);
    }

    [Fact]
    public void Profiles_round_trip_validate_and_restore_on_reconnect()
    {
        var profile = new ControllerProfile
        {
            Id = "jaguar-main",
            Name = "Jaguar main",
            Kind = ControllerKind.Rb4Jaguar,
            Path = ControllerConnectionPath.NativeCloneHero,
        };
        var json = ControllerProfileCodec.Serialize(profile);
        var loaded = ControllerProfileCodec.Deserialize(json);
        Assert.Equal("jaguar-main", loaded.Id);
        Assert.Equal(ControllerKind.Rb4Jaguar, loaded.Kind);
        Assert.Equal(ControllerConnectionPath.NativeCloneHero, loaded.Path);
        Assert.True(loaded.AutoReconnect);
        Assert.Empty(ControllerProfileCodec.Validate(loaded));
        Assert.Throws<InvalidDataException>(() => ControllerProfileCodec.Deserialize("not json"));
        Assert.NotEmpty(ControllerProfileCodec.Validate(new ControllerProfile()));

        var root = Path.Combine(Path.GetTempPath(), "bs-cc-profiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "profiles.json");
        var store = new ControllerProfileStore(path);
        store.Save(profile);
        store.Save(new ControllerProfile
        {
            Id = "strat-legacy",
            Name = "Strat legacy",
            Kind = ControllerKind.Rb4Stratocaster,
            Path = ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm,
        });
        Assert.Equal(2, store.Profiles.Count);
        Assert.Equal("jaguar-main", store.Find("jaguar-main")!.Id);
        Assert.Equal("strat-legacy", store.FindForKind(ControllerKind.Rb4Stratocaster)!.Id);

        var reopened = new ControllerProfileStore(path);
        Assert.Equal(2, reopened.Profiles.Count);
        Assert.True(reopened.Remove("strat-legacy"));
        Assert.False(reopened.Remove("strat-legacy"));
        Assert.Single(reopened.Profiles);

        File.WriteAllText(path, "not json");
        var corrupt = new ControllerProfileStore(path);
        Assert.Empty(corrupt.Profiles);
        Assert.Single(Directory.GetFiles(root, "profiles.json.bak-*"));

        var lab = new VirtualHardwareLab();
        lab.AddController("jaguar-a", SimulatedControllerModel.Rb4Jaguar);
        lab.AddController("jaguar-b", SimulatedControllerModel.Rb4Jaguar);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        var session = new ControllerSession(lab, reopened.Profiles);
        Assert.True(session.Connect("jaguar-a"));
        Assert.True(session.Connect("jaguar-b"));
        Assert.Equal("jaguar-main", session.ActiveProfile("jaguar-a")!.Id);
        Assert.Equal("jaguar-main", session.ActiveProfile("jaguar-b")!.Id);

        var recovery = session.Disconnect("jaguar-a");
        Assert.True(recovery.IsSimulated);
        Assert.Null(session.ActiveProfile("jaguar-a"));
        Assert.Equal("jaguar-main", session.ActiveProfile("jaguar-b")!.Id);
        Assert.True(session.Connect("jaguar-a"));
        Assert.Equal("jaguar-main", session.ActiveProfile("jaguar-a")!.Id);
    }

    [Fact]
    public void XInput_decoder_maps_frets_strum_whammy_tilt_and_pickup()
    {
        uint buttons = XInputDecoder.A | XInputDecoder.B | XInputDecoder.Y | XInputDecoder.X
            | XInputDecoder.LeftShoulder | XInputDecoder.LeftThumb | XInputDecoder.DpadUp
            | XInputDecoder.DpadLeft | XInputDecoder.MenuStart | XInputDecoder.MenuBack;
        var state = XInputDecoder.Decode(1, 42, buttons, 128, 0, 0, 0, 0, 16384);

        Assert.Equal(1, state.Slot);
        Assert.True(state.Connected);
        Assert.Equal(42u, state.PacketNumber);
        Assert.Equal(SimulatedFrets.Green | SimulatedFrets.Red | SimulatedFrets.Yellow | SimulatedFrets.Blue | SimulatedFrets.Orange, state.Frets);
        Assert.True(state.LowerFretFlag);
        Assert.True(state.StrumUp);
        Assert.False(state.StrumDown);
        Assert.InRange(state.Whammy, 0.49, 0.51);
        Assert.InRange(state.Tilt, 0.49, 0.51);
        Assert.Equal(3, state.PickupPosition);
        Assert.True(state.Start);
        Assert.True(state.Back);
        Assert.True(state.DpadLeft);
        Assert.False(state.DpadRight);
        Assert.False(state.IsSimulated);

        Assert.Equal(0.0, XInputDecoder.Decode(0, 0, 0, 0, 0, 0, 0, -32768, -100).Whammy);
        Assert.Equal(1.0, XInputDecoder.Decode(0, 0, 0, 255, 0, 0, 0, 32767, 32767).Whammy, 3);
        Assert.Equal(0.0, XInputDecoder.Decode(0, 0, 0, 0, 0, 0, 0, 0, -1000).Tilt);
        Assert.Equal(1.0, XInputDecoder.Decode(0, 0, 0, 0, 0, 0, 0, 0, 32767).Tilt, 3);
        Assert.Equal(1, XInputDecoder.Decode(0, 0, 0, 26, 0, 0, 0, 0, 0).PickupPosition);
        Assert.Equal(2, XInputDecoder.Decode(0, 0, 0, 77, 0, 0, 0, 0, 0).PickupPosition);
        Assert.Equal(4, XInputDecoder.Decode(0, 0, 0, 179, 0, 0, 0, 0, 0).PickupPosition);
        Assert.Equal(5, XInputDecoder.Decode(0, 0, 0, 230, 0, 0, 0, 0, 0).PickupPosition);
        Assert.Equal(0, XInputDecoder.Decode(0, 0, 0, 0, 0, 0, 0, 0, 0).PickupPosition);
    }

    [Fact]
    public void Disabled_xbox_accessory_service_is_reported_without_automatic_changes()
    {
        ControllerProbeSnapshot Snapshot(ServiceSnapshot accessory) => new()
        {
            Adapter = new AdapterStatus(DeviceStates.AdapterOk, "Xbox Wireless Adapter for Windows", "USB\\VID_045E&PID_02FE\\1", "OK", "ok"),
            AdapterDriver = new AdapterDriverSnapshot("Microsoft", "1.0", 0, null, null),
            AdapterService = new ServiceSnapshot("mt7612US", "Xbox Wireless Adapter driver service", "Running", true),
            GameInputService = new ServiceSnapshot("xboxgip", "Xbox Game Input Protocol Driver", "Running", true),
            AccessoryService = accessory,
            PairedControllers = new[] { new PairedControllerSnapshot("Xbox compatible game controller", "HID\\1", "OK", true) },
            Install = Install("1.1.0.6169"),
            IsSimulated = false,
        };

        var disabled = ControllerCenterRules.Evaluate(
            Snapshot(new ServiceSnapshot("XboxGipSvc", "Xbox Accessory Management Service", "Stopped", true) { StartMode = "Disabled" }),
            ControllerKind.Rb4Jaguar);
        Assert.Contains(disabled.Health, c => c.Name == "Xbox Accessory Management Service (XboxGipSvc)"
            && c.Status == "WARN"
            && c.Detail.Contains("Disabled")
            && c.Detail.Contains("Manual (Trigger Start)")
            && c.Detail.Contains("Backstage makes no changes"));
        var open = Assert.Single(disabled.Repairs, r => r.Kind == RepairActionKind.OpenServices);
        Assert.False(open.RequiresConfirmation);
        Assert.Contains("does not modify", open.Note);

        var normal = ControllerCenterRules.Evaluate(
            Snapshot(new ServiceSnapshot("XboxGipSvc", "Xbox Accessory Management Service", "Stopped", true) { StartMode = "Manual" }),
            ControllerKind.Rb4Jaguar);
        Assert.Contains(normal.Health, c => c.Name == "Xbox Accessory Management Service (XboxGipSvc)"
            && c.Status == "OK"
            && c.Detail.Contains("Stopped is normal"));
        Assert.DoesNotContain(normal.Repairs, r => r.Kind == RepairActionKind.OpenServices);

        var unknown = ControllerCenterRules.Evaluate(
            Snapshot(new ServiceSnapshot("XboxGipSvc", "Xbox Accessory Management Service", "Running", true) { StartMode = "Auto" }),
            ControllerKind.Rb4Jaguar);
        Assert.Contains(unknown.Health, c => c.Name == "Xbox Accessory Management Service (XboxGipSvc)" && c.Status == "OK");
    }

    [Fact]
    public void Absent_adapter_with_leftover_driver_record_is_not_reported_healthy()
    {
        var snapshot = new ControllerProbeSnapshot
        {
            Adapter = new AdapterStatus(DeviceStates.AdapterMissing, null, null, null, "No Xbox Wireless Adapter for Windows was found."),
            AdapterDriver = new AdapterDriverSnapshot("Microsoft", "1.0.0.0", -1, "2023-01-01", "mt7612us.inf"),
            IsSimulated = false,
        };
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Contains(report.Health, c => c.Name == "Adapter driver" && c.Status == "INFO" && c.Detail.Contains("not present"));
        Assert.DoesNotContain(report.Health, c => c.Name == "Adapter driver" && c.Status == "OK");
        Assert.False(new AdapterDriverSnapshot(null, null, -1, null, null).IsHealthy);
    }

    [Fact]
    public void Healthy_adapter_does_not_offer_a_service_restart_for_a_stopped_game_input_driver()
    {
        var snapshot = JaguarSnapshot(Install("1.1.0.6169")) with
        {
            GameInputService = new ServiceSnapshot("xboxgip", "Xbox Game Input Protocol Driver", "Stopped", true),
        };
        var report = ControllerCenterRules.Evaluate(snapshot, ControllerKind.Rb4Jaguar);

        Assert.Contains(report.Health, c => c.Name == "Xbox Game Input service (xboxgip)" && c.Status == "WARN");
        Assert.DoesNotContain(report.Repairs, r => r.Kind == RepairActionKind.RestartPc);
    }

    [Fact]
    public void Wizard_uses_model_specific_sync_and_stratocaster_has_no_firmware_step()
    {
        var jaguar = ControllerCenterRules.Wizard(JaguarSnapshot(null, adapterConnected: false), ControllerKind.Rb4Jaguar);
        Assert.Equal(1, jaguar.Count(s => s.Status == "CURRENT"));
        Assert.Contains(jaguar, s => s.Id == "pair" && s.Detail.Contains("D-pad"));
        Assert.Contains(jaguar, s => s.Id == "pair" && s.Detail.Contains("Everything else"));
        Assert.Contains(jaguar, s => s.Id == "firmware" && s.Detail.Contains("HmxGuitarFlashTool.exe"));

        var lab = new VirtualHardwareLab();
        lab.AddController("strat", SimulatedControllerModel.Rb4Stratocaster);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        Assert.True(lab.Connect("strat"));
        var snapshot = ControllerProbeFactory.FromSimulatedLab(lab, ControllerKind.Rb4Stratocaster, Install("1.1.0.6169"));
        var strat = ControllerCenterRules.Wizard(snapshot, ControllerKind.Rb4Stratocaster);
        Assert.Contains(strat, s => s.Id == "pair" && s.Detail.Contains("power light"));
        Assert.Contains(strat, s => s.Id == "firmware" && s.Title.Contains("No firmware update needed"));
        Assert.Equal(1, strat.Count(s => s.Status == "CURRENT"));
    }
}
