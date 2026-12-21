using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Backstage.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Backstage.App.ViewModels;

public sealed partial class MainViewModel
{
    private ControllerProfileStore? _controllerProfileStore;
    private ControllerCenterReport? _controllerReport;
    private ControllerProbeSnapshot _controllerSnapshot = new();
    private VirtualHardwareLab? _simLab;
    private ControllerSession? _simSession;
    private DispatcherTimer? _xinputTimer;
    private readonly Dictionary<int, LiveControllerState> _lastXInputStates = new();
    private MidiPerformanceEngine? _midiEngine;
    private MidiLearnSession? _midiLearn;
    private MidiProfile? _midiProfile;
    private MidiEventLog? _midiLog;
    private readonly DuplicateInputDetector _duplicateDetector = new();
    private readonly ControllerLatencyProbe _latencyProbe = new();
    private MidiInputMonitor? _liveMidiMonitor;
    private MidiReconnectWatch? _liveMidiWatch;
    private long _nextMidiPortCheckMs;
    private DispatcherTimer? _midiPollTimer;
    private IReadOnlyList<WindowsMidiProbe.MidiInputDevice> _midiPorts = Array.Empty<WindowsMidiProbe.MidiInputDevice>();

    public ObservableCollection<string> MidiPortNames { get; } = new();
    [ObservableProperty] private string? selectedMidiPortName;
    [ObservableProperty] private string midiLiveStatus = "Live MIDI test is stopped. Click Refresh MIDI devices to list Windows MIDI inputs.";

    private ControllerProfileStore ProfilesStore =>
        _controllerProfileStore ??= new ControllerProfileStore(BackstagePaths.ControllerProfilesFile);

    [ObservableProperty] private string controllerSummary = "Select Diagnose and Repair to run a read-only check.";
    [ObservableProperty] private string controllerConnectionTitle = "";
    [ObservableProperty] private string controllerConnectionDetail = "";
    [ObservableProperty] private string controllerFirmwareTitle = "";
    [ObservableProperty] private string controllerFirmwareDetail = "";
    [ObservableProperty] private string controllerFirmwareSteps = "";
    [ObservableProperty] private string controllerDiagnosisStatus = "";
    [ObservableProperty] private string controllerLiveStatus = "Live input test is stopped.";
    [ObservableProperty] private string controllerLiveStateText = "";
    [ObservableProperty] private string controllerLatencyText = "No software latency samples yet. End-to-end latency is unverified.";
    [ObservableProperty] private string controllerDuplicateText = "No duplicate inputs detected yet.";
    [ObservableProperty] private string controllerProfileName = "";
    [ObservableProperty] private string controllerProfileStatus = "";
    [ObservableProperty] private ControllerProfileRow? selectedControllerProfile;
    [ObservableProperty] private string midiStatus = "Load the five-fret or six-fret template to start. Physical Nektar Impact LX25+ input is untested.";
    [ObservableProperty] private string midiProfileJson = "";
    [ObservableProperty] private string midiEventText = "";
    [ObservableProperty] private string selectedMidiLearnAction = "StrumDown";
    [ObservableProperty] private string midiLearnMessageKind = "NoteOn";
    [ObservableProperty] private string midiLearnNumber = "36";
    [ObservableProperty] private string midiLearnChannel = "0";

    public ObservableCollection<CheckRow> ControllerHealthRows { get; } = new();
    public ObservableCollection<WizardStepRow> ControllerWizardRows { get; } = new();
    public ObservableCollection<RepairActionRow> ControllerRepairRows { get; } = new();
    public ObservableCollection<MappingAdviceRow> ControllerMappingRows { get; } = new();
    public ObservableCollection<ControllerProfileRow> ControllerProfiles { get; } = new();
    public ObservableCollection<LiveInputRow> ControllerLiveRows { get; } = new();
    public string[] MidiLearnActions { get; } = Enum.GetNames<PerformanceAction>();
    public string[] MidiLearnKinds { get; } = new[] { "NoteOn", "ControlChange" };

    private void RefreshControllerCenter()
    {
        var kind = ControllerCatalog.Parse(SelectedControllerModel);
        var report = ControllerCenterRules.Evaluate(_controllerSnapshot, kind);
        ApplyControllerReport(report);
        RefreshControllerProfiles();
        if (_midiProfile is null) LoadMidiProfileFromDisk();
    }

    private void ApplyControllerReport(ControllerCenterReport report)
    {
        _controllerReport = report;
        ControllerSummary = report.Summary;
        ControllerConnectionTitle = report.Connection.Title;
        ControllerConnectionDetail = report.Connection.Detail
            + (string.IsNullOrWhiteSpace(report.Connection.Note) ? "" : "\n" + report.Connection.Note);
        ControllerFirmwareTitle = report.Firmware.Title;
        ControllerFirmwareDetail = report.Firmware.Detail
            + (string.IsNullOrWhiteSpace(report.Firmware.Note) ? "" : "\n\n" + report.Firmware.Note)
            + (report.Firmware.CanDetectFirmwareVersion ? "" : "\n\nFirmware version detection: not supported; pairing and input testing are the check.");
        ControllerFirmwareSteps = report.Firmware.Steps.Count == 0
            ? ""
            : string.Join("\n", report.Firmware.Steps.Select((s, i) => (i + 1) + ". " + s));

        ControllerHealthRows.Clear();
        foreach (var c in report.Health) ControllerHealthRows.Add(new CheckRow(c.Status, c.Name, c.Detail));
        ControllerWizardRows.Clear();
        foreach (var s in report.Wizard) ControllerWizardRows.Add(new WizardStepRow(s.Status, s.Title, s.Detail));
        ControllerRepairRows.Clear();
        foreach (var a in report.Repairs)
        {
            var detail = a.Description + (string.IsNullOrWhiteSpace(a.Note) ? "" : "\n" + a.Note);
            ControllerRepairRows.Add(new RepairActionRow(a.Kind, a.Title, detail, a.RequiresConfirmation, a.RequiresAdmin, a.Note));
        }
        ControllerMappingRows.Clear();
        foreach (var m in report.Mappings)
            ControllerMappingRows.Add(new MappingAdviceRow(m.Control, m.VirtualInput, m.CloneHeroBinding, m.Note));
    }

    [RelayCommand]
    private async Task DiagnoseControllerAsync()
    {
        var kind = ControllerCatalog.Parse(SelectedControllerModel);
        ControllerDiagnosisStatus = "Running read-only diagnosis...";
        try
        {
            var install = _install;
            _controllerSnapshot = await Task.Run(() => WindowsControllerProbe.Probe(install));
            _adapter = _controllerSnapshot.Adapter;
            AdapterTitle = "Xbox Wireless Adapter: " + _adapter.State;
            AdapterDetail = _adapter.Message + " Guitar pairing and Clone Hero input remain unverified.";
            ControllerProbeStatus = AdapterTitle + "\n" + AdapterDetail;
            var report = ControllerCenterRules.Evaluate(_controllerSnapshot, kind);
            ApplyControllerReport(report);
            RefreshControllerProfiles();
            ControllerDiagnosisStatus = report.Summary + (_controllerSnapshot.Note.Length == 0 ? "" : " " + _controllerSnapshot.Note);
        }
        catch (Exception ex)
        {
            ControllerDiagnosisStatus = "Diagnosis failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task DiagnoseAndRepairAsync()
    {
        await DiagnoseControllerAsync();
        if (ControllerDiagnosisStatus.StartsWith("Diagnosis failed", StringComparison.Ordinal)) return;
        var fix = ControllerRepairRows.FirstOrDefault(r => r.Kind is not (RepairActionKind.OpenFirmwareInstructions or RepairActionKind.OpenJoyCpl));
        if (fix is null)
        {
            ControllerDiagnosisStatus += " No repair action is needed right now.";
            return;
        }
        RunControllerRepair(fix);
    }

    [RelayCommand]
    private void RunSimulatedControllerCheck()
    {
        var kind = ControllerCatalog.Parse(SelectedControllerModel);
        var model = ControllerCatalog.ToSimulatedModel(kind);
        var lab = new VirtualHardwareLab();
        if (model is not null)
        {
            lab.AddController("selected", model.Value);
            lab.SetAdapterState(_adapter.IsOk ? SimulatedLinkState.Connected : SimulatedLinkState.AdapterMissing);
            lab.Connect("selected");
        }
        _controllerSnapshot = ControllerProbeFactory.FromSimulatedLab(lab, kind, _install,
            legacyToolsInstalled: _install is { MeetsNativeGuitarGate: false });
        var report = ControllerCenterRules.Evaluate(_controllerSnapshot, kind);
        ApplyControllerReport(report);
        ControllerDiagnosisStatus = report.Summary + " Simulated probe only; no real device was read.";
    }

    [RelayCommand]
    private void RunRecommendedRepair()
    {
        var first = ControllerRepairRows.FirstOrDefault();
        if (first is null)
        {
            ControllerDiagnosisStatus = "No repair action is recommended. Check the health list and the pairing wizard.";
            return;
        }
        RunControllerRepair(first);
    }

    [RelayCommand]
    private void ApplyRepair(RepairActionRow? row) => RunControllerRepair(row);

    private void RunControllerRepair(RepairActionRow? row)
    {
        if (row is null) return;
        if (row.RequiresConfirmation)
        {
            var message = row.Description
                + (string.IsNullOrWhiteSpace(row.Note) ? "" : "\n\n" + row.Note)
                + (row.RequiresAdmin ? "\n\nWindows may show a User Account Control (UAC) prompt." : "")
                + "\n\nContinue?";
            if (MessageBox.Show(message, row.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                ControllerDiagnosisStatus = "Repair cancelled: " + row.Title;
                return;
            }
        }
        try
        {
            if (row.Kind == RepairActionKind.StartLiveInputTest)
            {
                StartSimulatedLiveTest();
                ControllerDiagnosisStatus = "Started the live input test.";
                return;
            }
            ControllerDiagnosisStatus = ControllerRepairRunner.Execute(row.Kind, _install);
        }
        catch (Exception ex)
        {
            ControllerDiagnosisStatus = "Repair action failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private void OpenFirmwareInstructions()
    {
        RunControllerRepair(new RepairActionRow(RepairActionKind.OpenFirmwareInstructions,
            "Jaguar firmware instructions",
            "Official Harmonix instructions re-hosted by the Clone Hero wiki. Do not update if the guitar already pairs and works.",
            false, false, ""));
    }

    [RelayCommand]
    private void OpenFirmwareDownload()
    {
        RunControllerRepair(new RepairActionRow(RepairActionKind.OpenFirmwareDownload,
            "Jaguar firmware download",
            "Opening the official Harmonix firmware download does not run the flash tool.",
            true, false, "Install only if the guitar does not pair with the adapter. Windows only; the instructions say it cannot be applied using a Mac."));
    }

    // ---------- Live input test ----------

    [RelayCommand]
    private void StartSimulatedLiveTest()
    {
        StopXInputTimer();
        var kind = ControllerCatalog.Parse(SelectedControllerModel);
        var model = ControllerCatalog.ToSimulatedModel(kind);
        _duplicateDetector.Reset();
        ControllerLiveRows.Clear();
        if (model is null)
        {
            _simLab = null;
            _simSession = null;
            ControllerLiveRows.Add(new LiveInputRow("Simulated lab", "mode"));
            ControllerLiveStatus = "The simulated lab models guitar controllers. For a MIDI keyboard or drum kit use the MIDI test above; physical input is untested.";
            ControllerLiveStateText = "";
            return;
        }

        var lab = new VirtualHardwareLab();
        lab.AddController("sim", model.Value);
        lab.SetAdapterState(SimulatedLinkState.Connected);
        var session = new ControllerSession(lab, ProfilesStore.Profiles);
        bool connected = session.Connect("sim");
        _simLab = lab;
        _simSession = session;

        foreach (var name in new[]
                 {
                     "Green", "Red", "Yellow", "Blue", "Orange", "Strum up", "Strum down",
                     "Whammy", "Tilt", "Star Power", "Pickup switch", "Start / Select / Pause",
                 })
            ControllerLiveRows.Add(new LiveInputRow(name, name));

        ControllerLiveStatus = connected
            ? "Simulated lab test running. Adapter simulated as connected. Every input here is simulated; no physical hardware is read."
            : "Simulated lab test could not connect the controller.";
        UpdateSimulatedLiveRows();
        var profile = session.ActiveProfile("sim");
        ControllerLiveStateText = profile is null
            ? "Simulated controller connected. No saved profile for this controller yet."
            : "Simulated controller connected; profile restored: " + profile.Name + ".";
    }

    [RelayCommand]
    private void StartXInputTest()
    {
        _simLab = null;
        _simSession = null;
        _duplicateDetector.Reset();
        StopXInputTimer();
        ControllerLiveRows.Clear();
        foreach (var name in new[]
                 {
                     "Green", "Red", "Yellow", "Blue", "Orange", "Strum up", "Strum down",
                     "Whammy (right stick X)", "Tilt (right stick Y)", "Pickup switch (left trigger)",
                     "Lower-fret flag (L3)", "Start / Back / D-pad",
                 })
            ControllerLiveRows.Add(new LiveInputRow(name, name));

        ControllerDuplicateText = "No duplicate inputs detected in the current XInput test. Keep playing; duplicate findings appear here.";
        _xinputTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _xinputTimer.Tick += (_, _) => PollXInput();
        _xinputTimer.Start();
        PollXInput();
    }

    private void StopXInputTimer()
    {
        if (_xinputTimer is not null)
        {
            _xinputTimer.Stop();
            _xinputTimer = null;
        }
        _lastXInputStates.Clear();
    }

    [RelayCommand]
    private void StopLiveTest()
    {
        StopXInputTimer();
        _simLab = null;
        _simSession = null;
        foreach (var row in ControllerLiveRows)
        {
            row.State = "off";
            row.Value = "";
        }
        ControllerLiveStatus = "Live input test is stopped.";
        ControllerLiveStateText = "";
    }

    private void StopControllerCenterLive()
    {
        StopXInputTimer();
        StopLiveMidiMonitor();
        _simLab = null;
        _simSession = null;
    }

    private void PollXInput()
    {
        try
        {
            var states = XInputProbe.PollAll();
            if (states.Count == 0)
            {
                ControllerLiveStatus = "XInput live test running: no XInput controller found. For the legacy path, start RB4InstrumentMapper (ViGEmBus mode, guitar mode) and click Start. Clone Hero v1.1 reads native Xbox One guitars through Windows GameInput; check those in Clone Hero's input viewer. Whether the adapter-paired Jaguar also appears in XInput is untested.";
                ControllerLiveStateText = "";
                SetLiveRowsFromXInput(null);
                return;
            }

            var state = states[0];
            long ms = Environment.TickCount64;
            foreach (var slot in states) ObserveXInputState(slot, ms);
            ControllerLiveStateText = string.Join("\n", states.Select(DescribeXInputState));
            ControllerLiveStatus = "XInput live test running (" + states.Count + " slot(s) connected). With RB4InstrumentMapper running this reads its virtual controller; any other XInput device is labelled with the mapper's guitar layout, so read it as raw input only. Physical input is still unverified.";
            SetLiveRowsFromXInput(state);
        }
        catch (Exception ex)
        {
            ControllerLiveStatus = "XInput live test failed: " + ex.Message;
            StopXInputTimer();
        }
    }

    private static string DescribeXInputState(LiveControllerState state) =>
        "XInput slot " + state.Slot + " (virtual Xbox 360 controller). Frets: " + FretsText(state.Frets)
        + "; strum: " + (state.StrumUp ? "up " : "") + (state.StrumDown ? "down" : "")
        + "; whammy " + state.Whammy.ToString("0.00")
        + "; tilt " + state.Tilt.ToString("0.00")
        + "; pickup " + (state.PickupPosition > 0 ? state.PickupPosition.ToString() : "unset")
        + "; lower-fret flag " + (state.LowerFretFlag ? "on" : "off")
        + "; start " + (state.Start ? "on" : "off")
        + "; back " + (state.Back ? "on" : "off") + ".";

    private void ObserveXInputState(LiveControllerState state, long ms)
    {
        var hasPrevious = _lastXInputStates.TryGetValue(state.Slot, out var previous);
        _lastXInputStates[state.Slot] = state;
        if (!hasPrevious || previous is null) return;

        var findings = new List<DuplicateInputFinding>();
        void Watch(SimulatedControl control, bool now, bool before)
        {
            if (now == before) return;
            findings.AddRange(_duplicateDetector.Observe(
                new InputObservation("xinput-" + state.Slot, control, now, ms, false)));
        }

        Watch(SimulatedControl.Green, state.Frets.HasFlag(SimulatedFrets.Green), previous.Frets.HasFlag(SimulatedFrets.Green));
        Watch(SimulatedControl.Red, state.Frets.HasFlag(SimulatedFrets.Red), previous.Frets.HasFlag(SimulatedFrets.Red));
        Watch(SimulatedControl.Yellow, state.Frets.HasFlag(SimulatedFrets.Yellow), previous.Frets.HasFlag(SimulatedFrets.Yellow));
        Watch(SimulatedControl.Blue, state.Frets.HasFlag(SimulatedFrets.Blue), previous.Frets.HasFlag(SimulatedFrets.Blue));
        Watch(SimulatedControl.Orange, state.Frets.HasFlag(SimulatedFrets.Orange), previous.Frets.HasFlag(SimulatedFrets.Orange));
        Watch(SimulatedControl.StrumUp, state.StrumUp, previous.StrumUp);
        Watch(SimulatedControl.StrumDown, state.StrumDown, previous.StrumDown);
        Watch(SimulatedControl.Start, state.Start, previous.Start);
        Watch(SimulatedControl.Select, state.Back, previous.Back);

        if (findings.Count > 0)
            ControllerDuplicateText = string.Join(" ", findings.Select(f => f.Kind + ": " + f.Detail));
    }

    private void SetLiveRowsFromXInput(LiveControllerState? state)
    {
        if (ControllerLiveRows.Count < 12) return;
        if (state is null)
        {
            foreach (var row in ControllerLiveRows)
            {
                row.State = "off";
                row.Value = "";
            }
            return;
        }
        SetLiveRow(0, state.Frets.HasFlag(SimulatedFrets.Green));
        SetLiveRow(1, state.Frets.HasFlag(SimulatedFrets.Red));
        SetLiveRow(2, state.Frets.HasFlag(SimulatedFrets.Yellow));
        SetLiveRow(3, state.Frets.HasFlag(SimulatedFrets.Blue));
        SetLiveRow(4, state.Frets.HasFlag(SimulatedFrets.Orange));
        SetLiveRow(5, state.StrumUp);
        SetLiveRow(6, state.StrumDown);
        SetLiveRow(7, state.Whammy > 0.01, state.Whammy.ToString("0.00"));
        SetLiveRow(8, state.Tilt > 0.01, state.Tilt.ToString("0.00"));
        SetLiveRow(9, state.PickupPosition > 0, state.PickupPosition > 0 ? "position " + state.PickupPosition : "");
        SetLiveRow(10, state.LowerFretFlag);
        var extras = new List<string>();
        if (state.Start) extras.Add("Start");
        if (state.Back) extras.Add("Back");
        if (state.DpadLeft) extras.Add("D-pad left");
        if (state.DpadRight) extras.Add("D-pad right");
        SetLiveRow(11, extras.Count > 0, string.Join(", ", extras));
    }

    [RelayCommand]
    private void SimulatePress(string? name)
    {
        if (_simLab is null)
        {
            ControllerLiveStatus = "Start the simulated lab test first.";
            return;
        }
        var controller = _simLab.Find("sim");
        if (controller is null) return;

        if (!Enum.TryParse<SimulatedControl>(name, true, out var control))
        {
            control = name switch
            {
                "Strum up" => SimulatedControl.StrumUp,
                "Strum down" => SimulatedControl.StrumDown,
                "Star power" => SimulatedControl.StarPower,
                "Pickup switch" => SimulatedControl.PickupSwitch,
                _ => control,
            };
        }

        if (control is SimulatedControl.StrumUp or SimulatedControl.StrumDown)
        {
            RecordSimulatedEvents(_simLab.Press("sim", control, true));
            RecordSimulatedEvents(_simLab.Press("sim", control, false));
            ControllerLiveStatus = "Simulated " + (control == SimulatedControl.StrumUp ? "strum up" : "strum down") + " sent.";
        }
        else if (control is SimulatedControl.Start or SimulatedControl.Select or SimulatedControl.Pause)
        {
            RecordSimulatedEvents(_simLab.Press("sim", control, true));
            RecordSimulatedEvents(_simLab.Press("sim", control, false));
            ControllerLiveStatus = "Simulated " + control + " sent.";
        }
        else
        {
            bool pressed = control switch
            {
                SimulatedControl.Green => controller.Frets.HasFlag(SimulatedFrets.Green),
                SimulatedControl.Red => controller.Frets.HasFlag(SimulatedFrets.Red),
                SimulatedControl.Yellow => controller.Frets.HasFlag(SimulatedFrets.Yellow),
                SimulatedControl.Blue => controller.Frets.HasFlag(SimulatedFrets.Blue),
                SimulatedControl.Orange => controller.Frets.HasFlag(SimulatedFrets.Orange),
                SimulatedControl.Tilt => controller.Tilt,
                SimulatedControl.StarPower => controller.StarPower,
                _ => false,
            };
            if (control == SimulatedControl.PickupSwitch)
                ControllerLiveStatus = "Use the Pickup 1..5 buttons for the pickup switch.";
            else
            {
                RecordSimulatedEvents(_simLab.Press("sim", control, !pressed));
                ControllerLiveStatus = "Simulated " + control + (pressed ? " released." : " pressed.");
            }
        }
        UpdateSimulatedLiveRows();
    }

    [RelayCommand]
    private void SimulateWhammy(string? percent)
    {
        if (_simLab is null)
        {
            ControllerLiveStatus = "Start the simulated lab test first.";
            return;
        }
        if (!int.TryParse(percent, out var value)) return;
        var clamped = Math.Clamp(value, 0, 100);
        RecordSimulatedEvents(_simLab.SetWhammy("sim", clamped / 100.0));
        ControllerLiveStatus = "Simulated whammy set to " + clamped + "%.";
        UpdateSimulatedLiveRows();
    }

    [RelayCommand]
    private void SimulatePickup(string? position)
    {
        if (_simLab is null)
        {
            ControllerLiveStatus = "Start the simulated lab test first.";
            return;
        }
        if (!int.TryParse(position, out var value)) return;
        var clamped = Math.Clamp(value, 1, 5);
        RecordSimulatedEvents(_simLab.SetPickupSwitch("sim", clamped));
        ControllerLiveStatus = "Simulated pickup switch set to position " + clamped + ".";
        UpdateSimulatedLiveRows();
    }

    [RelayCommand]
    private void SimulateDisconnect()
    {
        if (_simSession is null || _simLab is null)
        {
            ControllerLiveStatus = "Start the simulated lab test first.";
            return;
        }
        var recovery = _simSession.Disconnect("sim");
        ControllerLiveStatus = recovery.Note;
        UpdateSimulatedLiveRows();
    }

    [RelayCommand]
    private void SimulateReconnect()
    {
        if (_simLab is null)
        {
            ControllerLiveStatus = "Start the simulated lab test first.";
            return;
        }
        _simSession = new ControllerSession(_simLab, ProfilesStore.Profiles);
        bool connected = _simSession.Connect("sim");
        var profile = _simSession.ActiveProfile("sim");
        ControllerLiveStatus = connected
            ? (profile is null
                ? "Simulated controller reconnected; no saved profile matched this controller."
                : "Simulated controller reconnected; profile restored: " + profile.Name + ".")
            : "Simulated controller could not reconnect (simulated adapter may be missing).";
        UpdateSimulatedLiveRows();
    }

    [RelayCommand]
    private void MeasureSimulatedLatency()
    {
        _latencyProbe.Reset();
        long ticksPerSecond = System.Diagnostics.Stopwatch.Frequency;
        long[] sampleMs = { 8, 9, 7, 10, 8, 9 };
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < sampleMs.Length; i++)
            _latencyProbe.Record(now, now + (long)(sampleMs[i] * ticksPerSecond / 1000.0), ticksPerSecond);
        var summary = _latencyProbe.Summary();
        ControllerLatencyText = $"Simulated latency samples: {summary.Samples}; average {summary.AverageMs:0.0} ms, max {summary.MaxMs:0.0} ms, jitter {summary.JitterMs:0.0} ms. {summary.Note}";
    }

    private void RecordSimulatedEvents(IReadOnlyList<SimulatedInputEvent> events)
    {
        if (events.Count == 0) return;
        long ms = Environment.TickCount64;
        foreach (var e in events)
        {
            var findings = _duplicateDetector.Observe(
                new InputObservation(e.DeviceId, e.Control, e.Pressed, ms, true, e.Value));
            if (findings.Count > 0)
                ControllerDuplicateText = string.Join(" ", findings.Select(f => f.Kind + ": " + f.Detail));
        }
    }

    private void UpdateSimulatedLiveRows()
    {
        if (_simLab is null || ControllerLiveRows.Count < 12) return;
        var controller = _simLab.Find("sim");
        if (controller is null)
        {
            foreach (var row in ControllerLiveRows)
            {
                row.State = "off";
                row.Value = "";
            }
            return;
        }
        SetLiveRow(0, controller.Frets.HasFlag(SimulatedFrets.Green));
        SetLiveRow(1, controller.Frets.HasFlag(SimulatedFrets.Red));
        SetLiveRow(2, controller.Frets.HasFlag(SimulatedFrets.Yellow));
        SetLiveRow(3, controller.Frets.HasFlag(SimulatedFrets.Blue));
        SetLiveRow(4, controller.Frets.HasFlag(SimulatedFrets.Orange));
        SetLiveRow(6, controller.StrumDown);
        SetLiveRow(5, controller.StrumUp);
        SetLiveRow(7, controller.Whammy > 0.01, controller.Whammy.ToString("0.00"));
        SetLiveRow(8, controller.Tilt);
        SetLiveRow(9, controller.StarPower);
        SetLiveRow(10, controller.PickupPosition > 0, controller.PickupPosition > 0 ? "position " + controller.PickupPosition : "");
        SetLiveRow(11, false);
        ControllerLiveStateText = "Simulated (not physical): frets " + (controller.Frets == SimulatedFrets.None ? "none" : controller.Frets.ToString())
            + ", strum " + (controller.StrumUp ? "up " : "") + (controller.StrumDown ? "down" : "")
            + ", whammy " + controller.Whammy.ToString("0.00")
            + ", tilt " + (controller.Tilt ? "on" : "off")
            + ", Star Power " + (controller.StarPower ? "on" : "off")
            + ", pickup " + (controller.PickupPosition > 0 ? controller.PickupPosition.ToString() : "unset") + ".";
    }

    private void SetLiveRow(int index, bool on, string value = "")
    {
        if (ControllerLiveRows.Count <= index) return;
        ControllerLiveRows[index].State = on ? "ON" : "off";
        ControllerLiveRows[index].Value = value;
    }

    private static string FretsText(SimulatedFrets frets)
    {
        if (frets == SimulatedFrets.None) return "none";
        var parts = new List<string>();
        if (frets.HasFlag(SimulatedFrets.Green)) parts.Add("green");
        if (frets.HasFlag(SimulatedFrets.Red)) parts.Add("red");
        if (frets.HasFlag(SimulatedFrets.Yellow)) parts.Add("yellow");
        if (frets.HasFlag(SimulatedFrets.Blue)) parts.Add("blue");
        if (frets.HasFlag(SimulatedFrets.Orange)) parts.Add("orange");
        return string.Join(", ", parts);
    }

    // ---------- Saved controller profiles ----------

    private void RefreshControllerProfiles()
    {
        ControllerProfiles.Clear();
        SelectedControllerProfile = null;
        foreach (var profile in ProfilesStore.Profiles)
        {
            var kindName = ControllerCatalog.DisplayName(profile.Kind);
            var pathName = ConnectionPathText(profile.Path);
            ControllerProfiles.Add(new ControllerProfileRow(profile.Id,
                profile.Name + " - " + kindName + " (" + pathName + ")",
                kindName, pathName));
        }
    }

    private static string ConnectionPathText(ControllerConnectionPath path) => path switch
    {
        ControllerConnectionPath.NativeCloneHero => "native Clone Hero",
        ControllerConnectionPath.NativeMidi => "native MIDI",
        ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm => "legacy RB4InstrumentMapper + ViGEmBus",
        _ => "guide only",
    };

    [RelayCommand]
    private void SaveControllerProfile()
    {
        var kind = ControllerCatalog.Parse(SelectedControllerModel);
        var name = string.IsNullOrWhiteSpace(ControllerProfileName)
            ? ControllerCatalog.DisplayName(kind) + " profile"
            : ControllerProfileName.Trim();
        try
        {
            var connection = _controllerReport?.Connection ?? ControllerCenterRules.Connection(_controllerSnapshot, kind);
            var profile = new ControllerProfile
            {
                Id = "profile-" + Guid.NewGuid().ToString("N")[..8],
                Name = name,
                Kind = kind,
                Path = connection.Path,
                AutoReconnect = true,
                MidiProfileId = _midiProfile?.Id,
                Notes = "Saved from Controller Center" + (_controllerSnapshot.IsSimulated ? " after a simulated check only." : " after a read-only check."),
            };
            ProfilesStore.Save(profile);
            ControllerProfileName = "";
            RefreshControllerProfiles();
            ControllerProfileStatus = "Saved profile \"" + name + "\" for " + ControllerCatalog.DisplayName(kind)
                + ". It is restored automatically when the simulated controller reconnects.";
        }
        catch (Exception ex)
        {
            ControllerProfileStatus = "Could not save profile: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ApplySelectedControllerProfile()
    {
        var row = SelectedControllerProfile;
        if (row is null)
        {
            ControllerProfileStatus = "Select a saved profile first.";
            return;
        }
        var profile = ProfilesStore.Find(row.Id);
        if (profile is null)
        {
            ControllerProfileStatus = "That profile was not found. Refresh and try again.";
            return;
        }
        var display = ControllerCatalog.DisplayName(profile.Kind);
        if (SelectedControllerModel != display) SelectedControllerModel = display;
        ControllerProfileStatus = "Profile \"" + profile.Name + "\" selected for " + display
            + ". The simulated reconnect test restores it.";
    }

    [RelayCommand]
    private void DeleteSelectedControllerProfile()
    {
        var row = SelectedControllerProfile;
        if (row is null)
        {
            ControllerProfileStatus = "Select a saved profile first.";
            return;
        }
        if (!ProfilesStore.Remove(row.Id))
        {
            ControllerProfileStatus = "That profile was not found.";
            return;
        }
        RefreshControllerProfiles();
        ControllerProfileStatus = "Deleted profile " + row.Display + ".";
    }

    // ---------- MIDI Learn and MIDI profiles ----------

    private MidiPerformanceEngine EnsureMidiEngine()
    {
        if (_midiEngine is not null) return _midiEngine;
        _midiEngine = new MidiPerformanceEngine();
        _midiLog = new MidiEventLog(100, isSimulatedOnly: true);
        _midiEngine.Devices.Connect("sim-lx25", "Simulated Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
        _midiLearn = new MidiLearnSession();
        return _midiEngine;
    }

    [RelayCommand]
    private void LoadMidiFiveFretTemplate() =>
        LoadMidiTemplate(MidiProfileTemplates.FiveFret("sim-five-fret", "LX25"));

    [RelayCommand]
    private void LoadMidiSixFretTemplate() =>
        LoadMidiTemplate(MidiProfileTemplates.SixFret("sim-six-fret", "LX25"));

    private void LoadMidiTemplate(MidiProfile profile)
    {
        try
        {
            var engine = EnsureMidiEngine();
            _midiProfile = profile;
            engine.AddProfile(profile);
            engine.SetProfile("sim-lx25", profile.Id);
            MidiProfileJson = MidiProfileCodec.Serialize(profile);
            MidiEventText = "";
            MidiStatus = "Loaded " + profile.Mappings.Count + " mappings from \"" + profile.Name
                + "\". This is an assumed template; physical Nektar Impact LX25+ input is untested.";
        }
        catch (Exception ex)
        {
            MidiStatus = "Could not load MIDI template: " + ex.Message;
        }
    }

    private void LoadMidiProfileFromDisk()
    {
        try
        {
            if (!File.Exists(BackstagePaths.MidiProfileFile)) return;
            var profile = MidiProfileCodec.Deserialize(File.ReadAllText(BackstagePaths.MidiProfileFile));
            var problems = MidiProfileCodec.Validate(profile);
            if (problems.Count > 0)
            {
                MidiStatus = "Saved MIDI profile has problems: " + string.Join(" ", problems);
                return;
            }
            var engine = EnsureMidiEngine();
            _midiProfile = profile;
            engine.AddProfile(profile);
            engine.SetProfile("sim-lx25", profile.Id);
            MidiProfileJson = MidiProfileCodec.Serialize(profile);
        }
        catch (Exception ex)
        {
            MidiStatus = "Saved MIDI profile could not be loaded: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ArmMidiLearn()
    {
        if (!Enum.TryParse<PerformanceAction>(SelectedMidiLearnAction, true, out var action))
        {
            MidiStatus = "Pick an action to learn first.";
            return;
        }
        EnsureMidiEngine();
        _midiLearn = new MidiLearnSession();
        _midiLearn.Arm(action, "sim-lx25");
        MidiStatus = "MIDI Learn armed for " + action
            + ". Use Simulate MIDI event to capture the next Note On or Control Change. Physical LX25+ input is not read in this draft.";
    }

    [RelayCommand]
    private void SendMidiEvent()
    {
        var engine = EnsureMidiEngine();
        if (_midiProfile is null)
        {
            MidiStatus = "Load a five-fret or six-fret MIDI template first.";
            return;
        }
        if (!Enum.TryParse<MidiMessageKind>(MidiLearnMessageKind, true, out var kind)
            || kind is not (MidiMessageKind.NoteOn or MidiMessageKind.ControlChange))
        {
            MidiStatus = "Pick NoteOn or ControlChange.";
            return;
        }
        if (!int.TryParse(MidiLearnNumber, out var number) || number < 0 || number > 127)
        {
            MidiStatus = "MIDI note or CC number must be 0..127.";
            return;
        }
        if (!int.TryParse(MidiLearnChannel, out var channel) || channel < 0 || channel > 15)
        {
            MidiStatus = "MIDI channel must be 0..15.";
            return;
        }

        var message = new MidiEvent("sim-lx25", Environment.TickCount64, kind, channel, number, 100);
        var actionEvents = _midiLog is not null ? _midiLog.Process(engine, message) : engine.Process(message);
        var learned = "";
        if (_midiLearn is not null && _midiLearn.TryLearn(message, out var learnedMapping) && learnedMapping is not null)
        {
            var existing = _midiProfile.Mappings.FirstOrDefault(m =>
                m.Bank == 0 && string.Equals(m.Source, learnedMapping.Source, StringComparison.Ordinal) && m.Action == learnedMapping.Action);
            if (existing is null) _midiProfile.Mappings.Add(learnedMapping);
            learned = " Learned " + message.SourceKey + " for " + learnedMapping.Action + ".";
            MidiProfileJson = MidiProfileCodec.Serialize(_midiProfile);
        }

        MidiEventText = actionEvents.Count == 0
            ? "No mapped action for " + message.SourceKey + "."
            : string.Join(", ", actionEvents.Select(a => a.Action + (a.Pressed ? " on" : " off")
                + (a.IsContinuous ? " " + a.Value.ToString("0.00") : "")));
        MidiStatus = "Simulated MIDI " + message.SourceKey + " processed: " + MidiEventText + learned;
    }

    [RelayCommand]
    private void ImportMidiProfileJson()
    {
        try
        {
            var profile = MidiProfileCodec.Deserialize(MidiProfileJson);
            var problems = MidiProfileCodec.Validate(profile);
            if (problems.Count > 0)
            {
                MidiStatus = "MIDI profile problems: " + string.Join(" ", problems);
                return;
            }
            var engine = EnsureMidiEngine();
            _midiProfile = profile;
            engine.AddProfile(profile);
            engine.SetProfile("sim-lx25", profile.Id);
            MidiProfileJson = MidiProfileCodec.Serialize(profile);
            MidiStatus = "Imported MIDI profile \"" + profile.Name + "\" with " + profile.Mappings.Count
                + " mappings. Simulated device only; physical LX25+ input is untested.";
        }
        catch (Exception ex)
        {
            MidiStatus = "Import failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private void SaveMidiProfile()
    {
        try
        {
            if (_midiProfile is null)
            {
                MidiStatus = "Nothing to save; load or import a MIDI profile first.";
                return;
            }
            var json = MidiProfileCodec.Serialize(_midiProfile);
            Directory.CreateDirectory(BackstagePaths.ControllersDir);
            var temp = BackstagePaths.MidiProfileFile + ".tmp";
            File.WriteAllText(temp, json);
            if (File.Exists(BackstagePaths.MidiProfileFile)) File.Replace(temp, BackstagePaths.MidiProfileFile, null);
            else File.Move(temp, BackstagePaths.MidiProfileFile);
            MidiProfileJson = json;
            MidiStatus = "Saved MIDI profile to " + BackstagePaths.MidiProfileFile + ". Physical LX25+ input remains untested.";
        }
        catch (Exception ex)
        {
            MidiStatus = "Could not save MIDI profile: " + ex.Message;
        }
    }

    // ---------- Live MIDI input (real Windows MIDI ports, read-only) ----------

    [RelayCommand]
    private void RefreshMidiPorts()
    {
        _midiPorts = WindowsMidiProbe.ListInputs();
        MidiPortNames.Clear();
        foreach (var port in _midiPorts) MidiPortNames.Add(port.Name);
        SelectedMidiPortName = _midiPorts.Count > 0 && string.IsNullOrWhiteSpace(SelectedMidiPortName)
            ? _midiPorts[0].Name
            : SelectedMidiPortName;
        MidiLiveStatus = _midiPorts.Count == 0
            ? "Windows MIDI listed no input devices. Connect the keyboard by USB, wait a few seconds, then refresh. Physical Nektar Impact LX25+ behavior is untested."
            : "Windows MIDI lists: " + string.Join(", ", _midiPorts.Select(p => p.Name))
              + ". Select one device and click Start live MIDI test. No MIDI data has been read yet.";
    }

    private WindowsMidiProbe.MidiInputDevice? FindSelectedMidiPort()
    {
        if (_midiPorts.Count == 0 && SelectedMidiPortName is { Length: > 0 })
            RefreshMidiPorts();
        return _midiPorts.FirstOrDefault(p => string.Equals(p.Name, SelectedMidiPortName, StringComparison.OrdinalIgnoreCase))
            ?? (string.IsNullOrWhiteSpace(SelectedMidiPortName) ? null : _midiPorts.FirstOrDefault());
    }

    [RelayCommand]
    private void StartLiveMidiTest()
    {
        StopLiveMidiMonitor();
        var port = FindSelectedMidiPort();
        if (port is null)
        {
            MidiLiveStatus = "Refresh MIDI devices and select one first. Physical Nektar Impact LX25+ input is untested.";
            return;
        }
        try
        {
            var engine = EnsureMidiEngine();
            _midiPorts = WindowsMidiProbe.ListInputs();
            var monitor = MidiInputMonitor.Open(port);
            monitor.Attach(engine, _ghostSession, _midiLearn);
            _liveMidiMonitor = monitor;
            _liveMidiWatch = new MidiReconnectWatch(monitor.DeviceName);
            _nextMidiPortCheckMs = 0;
            MidiEventText = "";
            MidiLiveStatus = "Live MIDI test running on \"" + port.Name + "\". Every message is routed through the MIDI engine and shown in the event text. If the device is unplugged, held notes are released and Backstage reopens the same device when it returns. Physical MIDI input and latency are unverified.";
            _midiPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            _midiPollTimer.Tick += (_, _) => PollLiveMidi();
            _midiPollTimer.Start();
        }
        catch (Exception ex)
        {
            StopLiveMidiMonitor();
            MidiLiveStatus = "Could not open the MIDI input: " + ex.Message;
        }
    }

    [RelayCommand]
    private void StopLiveMidiTest()
    {
        StopLiveMidiMonitor();
        MidiLiveStatus = "Live MIDI test stopped. Held notes were released.";
    }

    private void StopLiveMidiMonitor()
    {
        if (_midiPollTimer is not null)
        {
            _midiPollTimer.Stop();
            _midiPollTimer = null;
        }
        if (_liveMidiMonitor is not null)
        {
            _liveMidiMonitor.Dispose();
            _liveMidiMonitor = null;
        }
        _liveMidiWatch = null;
    }

    private void CheckLiveMidiPresence()
    {
        var monitor = _liveMidiMonitor;
        var watch = _liveMidiWatch;
        if (monitor is null || watch is null) return;
        long now = Environment.TickCount64;
        if (now < _nextMidiPortCheckMs) return;
        _nextMidiPortCheckMs = now + 1000; // check the winmm device list once per second
        try
        {
            var ports = WindowsMidiProbe.ListInputs();
            var state = watch.Update(ports.Select(p => p.Name));
            if (state == MidiLinkState.WaitingForReconnect && monitor.IsRunning)
            {
                monitor.Disconnect();
                MidiLiveStatus = "MIDI device \"" + monitor.DeviceName + "\" disconnected. Held notes were released. Waiting for the device to reconnect...";
                return;
            }
            if (state == MidiLinkState.Reconnecting && monitor.TryReconnect(ports))
            {
                watch.MarkReconnected();
                MidiLiveStatus = "MIDI device \"" + monitor.DeviceName + "\" reconnected automatically (reconnect " + monitor.ReconnectCount + "). The live test continues with the same device id and MIDI profile.";
            }
        }
        catch (Exception ex)
        {
            MidiLiveStatus = "Could not check MIDI device presence: " + ex.Message;
        }
    }

    private void PollLiveMidi()
    {
        if (_liveMidiMonitor is null) return;
        try
        {
            CheckLiveMidiPresence();
            var engine = EnsureMidiEngine();
            var monitor = _liveMidiMonitor;
            var emitted = monitor.Pump(message =>
            {
                long ms = Environment.TickCount64;
                var events = _midiLog is not null ? _midiLog.Process(engine, message) : engine.Process(message);
                foreach (var a in events) ObserveDuplicateFromAction(a, ms);
                return events;
            });
            if (emitted.Count == 0) return;
            if (_liveMidiMonitor is null) return;
            MidiEventText = string.Join(", ", emitted.Select(a => a.Action + (a.Pressed ? " on" : " off")
                + (a.IsContinuous ? " " + a.Value.ToString("0.00") : "")));
            if (_midiLearn is not null && !_midiLearn.IsArmed && _midiProfile is not null)
                MidiProfileJson = MidiProfileCodec.Serialize(_midiProfile);
        }
        catch (Exception ex)
        {
            MidiLiveStatus = "Live MIDI test failed: " + ex.Message;
            StopLiveMidiMonitor();
        }
    }

    private void ObserveDuplicateFromAction(MidiActionEvent action, long ms)
    {
        SimulatedControl? control = action.Action switch
        {
            PerformanceAction.Fret1 => SimulatedControl.Green,
            PerformanceAction.Fret2 => SimulatedControl.Red,
            PerformanceAction.Fret3 => SimulatedControl.Yellow,
            PerformanceAction.Fret4 => SimulatedControl.Blue,
            PerformanceAction.Fret5 => SimulatedControl.Orange,
            PerformanceAction.StrumUp => SimulatedControl.StrumUp,
            PerformanceAction.StrumDown => SimulatedControl.StrumDown,
            PerformanceAction.StarPower => SimulatedControl.StarPower,
            PerformanceAction.Whammy => SimulatedControl.Whammy,
            PerformanceAction.Tilt => SimulatedControl.Tilt,
            PerformanceAction.Start => SimulatedControl.Start,
            PerformanceAction.Select => SimulatedControl.Select,
            PerformanceAction.Pause => SimulatedControl.Pause,
            _ => null,
        };
        if (control is null) return;
        var findings = _duplicateDetector.Observe(
            new InputObservation("midi:" + action.DeviceId, control.Value, action.Pressed && !action.IsContinuous, ms, false, action.Value));
        if (findings.Count > 0)
            ControllerDuplicateText = string.Join(" ", findings.Select(f => f.Kind + ": " + f.Detail));
    }
}

public sealed record WizardStepRow(string Status, string Title, string Detail);

public sealed record RepairActionRow(
    RepairActionKind Kind,
    string Title,
    string Description,
    bool RequiresConfirmation,
    bool RequiresAdmin,
    string Note);

public sealed record MappingAdviceRow(string Control, string VirtualInput, string CloneHeroBinding, string Note);

public sealed record ControllerProfileRow(string Id, string Display, string KindName, string PathName);

public sealed partial class LiveInputRow : ObservableObject
{
    public LiveInputRow(string name, string key)
    {
        Name = name;
        Key = key;
    }

    public string Name { get; }
    public string Key { get; }

    [ObservableProperty] private string state = "off";
    [ObservableProperty] private string value = "";
}
