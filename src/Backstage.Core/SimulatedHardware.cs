namespace Backstage.Core;

/// <summary>Controllers the virtual lab can simulate. No real device or driver is used.</summary>
public enum SimulatedControllerModel
{
    Rb4Stratocaster,
    Rb4Jaguar,
    Riffmaster,
    GenericUsbGuitar,
    GenericBluetoothGuitar,
}

public enum SimulatedLinkState
{
    Connected,
    Disconnected,
    Unpaired,
    DriverMissing,
    AdapterMissing,
    Intermittent,
}

[Flags]
public enum SimulatedFrets
{
    None = 0,
    Green = 1,
    Red = 2,
    Yellow = 4,
    Blue = 8,
    Orange = 16,
}

public enum SimulatedControl
{
    Green,
    Red,
    Yellow,
    Blue,
    Orange,
    StrumUp,
    StrumDown,
    StarPower,
    Whammy,
    Tilt,
    Start,
    Select,
    Pause,
    PickupSwitch,
}

public enum CloneHeroButton
{
    Green,
    Red,
    Yellow,
    Blue,
    Orange,
    StrumUp,
    StrumDown,
    StarPower,
    Whammy,
    Tilt,
    Start,
    Select,
    Pause,
}

/// <summary>An input produced by the simulated lab. Always labelled simulated.</summary>
public sealed record SimulatedInputEvent(
    string DeviceId,
    SimulatedControl Control,
    bool Pressed,
    double Value,
    bool IsSimulated,
    string Note);

public sealed record SimulatedControllerStatus(
    string DeviceId,
    SimulatedControllerModel Model,
    SimulatedLinkState Link,
    int BatteryPercent,
    bool LowBattery,
    string Description,
    bool IsSimulated);

public sealed record SimulatedDetection(
    string AdapterLine,
    IReadOnlyList<SimulatedControllerStatus> Controllers,
    bool IsSimulated,
    string Note);

public sealed record SimulatedPairingGuide(
    string DeviceId,
    SimulatedControllerModel Model,
    SimulatedLinkState Link,
    IReadOnlyList<string> Steps,
    bool IsSimulated);

public sealed record SimulatedRecovery(
    string DeviceId,
    IReadOnlyList<SimulatedInputEvent> Released,
    string Note,
    bool IsSimulated);

public sealed record SimulatedMapping(
    SimulatedControl Control,
    CloneHeroButton Button,
    string Note,
    bool IsSimulated);

/// <summary>One virtual controller inside the lab. Every value here is simulated, not read from hardware.</summary>
public sealed class SimulatedController
{
    public const int LowBatteryThreshold = 20;

    public string Id { get; init; } = "";
    public SimulatedControllerModel Model { get; init; }
    public SimulatedLinkState Link { get; internal set; } = SimulatedLinkState.Disconnected;
    public int BatteryPercent { get; internal set; } = 100;
    public SimulatedFrets Frets { get; internal set; }
    public bool StrumUp { get; internal set; }
    public bool StrumDown { get; internal set; }
    public double Whammy { get; internal set; }
    public bool Tilt { get; internal set; }
    public bool StarPower { get; internal set; }
    public bool StuckFretFault { get; internal set; }
    public bool UnresponsiveStrumFault { get; internal set; }
    public bool DuplicateInputFault { get; internal set; }
    public int PickupPosition { get; internal set; }
    public double DropRate { get; internal set; }
    public int DroppedInputs { get; internal set; }

    public bool IsSimulated => true;

    public bool IsLowBattery => BatteryPercent <= LowBatteryThreshold;

    public bool HasHeldInput =>
        Frets != SimulatedFrets.None || StrumUp || StrumDown || Tilt || StarPower || Whammy > 0;
}

/// <summary>
/// Software-only laboratory for controller and adapter states. It installs no virtual drivers,
/// touches no real device and never reads Clone Hero. Every result is simulated and separate
/// from physical verification: RB4 Stratocaster, RB4 Jaguar, Riffmaster, generic controllers,
/// adapter states, low battery, stuck frets, unresponsive strum, intermittent links and
/// disconnect recovery.
/// </summary>
public sealed class VirtualHardwareLab
{
    public const string SimulatedScopeNote =
        "Simulated states only. No physical controller, adapter, driver or Clone Hero input was tested.";

    private readonly Random _random;
    private readonly List<SimulatedController> _controllers = new();

    public VirtualHardwareLab(int seed = 1) => _random = new Random(seed);

    public bool IsSimulated => true;

    public string ScopeNote => SimulatedScopeNote;

    public SimulatedLinkState AdapterState { get; private set; } = SimulatedLinkState.AdapterMissing;

    public IReadOnlyList<SimulatedController> Controllers => _controllers;

    /// <summary>Role-based assumption: only the Xbox wireless RB4 guitars need the Xbox Wireless Adapter.</summary>
    public static bool UsesXboxWirelessAdapter(SimulatedControllerModel model) =>
        model is SimulatedControllerModel.Rb4Jaguar or SimulatedControllerModel.Rb4Stratocaster;

    public SimulatedController AddController(string id, SimulatedControllerModel model)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A simulated controller needs an id.", nameof(id));
        var existing = Find(id);
        if (existing is not null) return existing;
        var controller = new SimulatedController { Id = id, Model = model };
        _controllers.Add(controller);
        return controller;
    }

    public SimulatedController? Find(string id) =>
        _controllers.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));

    /// <summary>Changes the adapter's simulated state and releases inputs of affected controllers.</summary>
    public IReadOnlyList<SimulatedInputEvent> SetAdapterState(SimulatedLinkState state)
    {
        AdapterState = state;
        if (state is SimulatedLinkState.Connected or SimulatedLinkState.Intermittent)
            return Array.Empty<SimulatedInputEvent>();

        var released = new List<SimulatedInputEvent>();
        foreach (var controller in _controllers)
        {
            if (!UsesXboxWirelessAdapter(controller.Model)) continue;
            if (IsLive(controller)) released.AddRange(ReleaseHeld(controller, "Simulated adapter link lost."));
            controller.Link = state;
        }
        return released;
    }

    /// <summary>Connects a simulated controller when its simulated link is available.</summary>
    public bool Connect(string deviceId)
    {
        var controller = Find(deviceId);
        if (controller is null) return false;
        if (UsesXboxWirelessAdapter(controller.Model) && !IsAdapterOk()) return false;
        controller.Link = AdapterState == SimulatedLinkState.Intermittent && UsesXboxWirelessAdapter(controller.Model)
            ? SimulatedLinkState.Intermittent
            : SimulatedLinkState.Connected;
        return true;
    }

    /// <summary>Marks a live link intermittent. A deterministic seeded drop rate applies to later inputs.</summary>
    public bool SetIntermittentLink(string deviceId, double dropRate)
    {
        var controller = Find(deviceId);
        if (controller is null || !IsLive(controller)) return false;
        controller.DropRate = Math.Clamp(double.IsFinite(dropRate) ? dropRate : 0, 0, 1);
        controller.Link = SimulatedLinkState.Intermittent;
        return true;
    }

    public void SetBattery(string deviceId, int percent)
    {
        var controller = Find(deviceId);
        if (controller is not null) controller.BatteryPercent = Math.Clamp(percent, 0, 100);
    }

    /// <summary>Modelled fault: a held fret stays held when the user releases it.</summary>
    public void SetStuckFretFault(string deviceId, bool stuck)
    {
        var controller = Find(deviceId);
        if (controller is not null) controller.StuckFretFault = stuck;
    }

    /// <summary>Modelled fault: strum presses emit nothing while the fault is on.</summary>
    public void SetUnresponsiveStrumFault(string deviceId, bool unresponsive)
    {
        var controller = Find(deviceId);
        if (controller is not null) controller.UnresponsiveStrumFault = unresponsive;
    }

    /// <summary>Modelled fault: every input event is emitted twice, as if two programs or drivers both reported it.</summary>
    public void SetDuplicateInputFault(string deviceId, bool duplicate)
    {
        var controller = Find(deviceId);
        if (controller is not null) controller.DuplicateInputFault = duplicate;
    }

    /// <summary>Sets the Jaguar pickup switch position (1..5). An unchanged position emits nothing.</summary>
    public IReadOnlyList<SimulatedInputEvent> SetPickupSwitch(string deviceId, int position)
    {
        var controller = Find(deviceId);
        if (controller is null || !IsLive(controller)) return Array.Empty<SimulatedInputEvent>();
        var clamped = Math.Clamp(position, 1, 5);
        if (controller.PickupPosition == clamped) return Array.Empty<SimulatedInputEvent>();
        if (ShouldDrop(controller)) return Array.Empty<SimulatedInputEvent>();

        controller.PickupPosition = clamped;
        var evt = Event(deviceId, SimulatedControl.PickupSwitch, true, (clamped - 1) / 4.0, "Simulated pickup switch position.");
        return controller.DuplicateInputFault ? new[] { evt, evt } : new[] { evt };
    }

    /// <summary>Clears a stuck-fret fault and releases any frets that were left held.</summary>
    public IReadOnlyList<SimulatedInputEvent> ClearStuckFretFault(string deviceId)
    {
        var controller = Find(deviceId);
        if (controller is null) return Array.Empty<SimulatedInputEvent>();
        controller.StuckFretFault = false;
        if (!IsLive(controller) || controller.Frets == SimulatedFrets.None)
            return Array.Empty<SimulatedInputEvent>();

        var events = new List<SimulatedInputEvent>();
        foreach (var fret in FretControls())
        {
            var flag = FretFlag(fret);
            if (!controller.Frets.HasFlag(flag)) continue;
            controller.Frets &= ~flag;
            events.Add(Event(controller.Id, fret, false, 0, "Simulated stuck fret released."));
        }
        return events;
    }

    public IReadOnlyList<SimulatedInputEvent> Press(string deviceId, SimulatedControl control, bool pressed)
    {
        var controller = Find(deviceId);
        if (controller is null || !IsLive(controller)) return Array.Empty<SimulatedInputEvent>();
        if (control == SimulatedControl.PickupSwitch) return Array.Empty<SimulatedInputEvent>();

        var fret = FretFlagOrNull(control);
        if (fret is not null && !pressed && controller.StuckFretFault && controller.Frets.HasFlag(fret.Value))
            return Array.Empty<SimulatedInputEvent>();
        if (fret is null
            && control is (SimulatedControl.StrumUp or SimulatedControl.StrumDown)
            && controller.UnresponsiveStrumFault)
            return Array.Empty<SimulatedInputEvent>();
        if (ShouldDrop(controller)) return Array.Empty<SimulatedInputEvent>();

        if (fret is { } flag)
        {
            controller.Frets = pressed ? controller.Frets | flag : controller.Frets & ~flag;
        }
        else
        {
            switch (control)
            {
                case SimulatedControl.StrumUp: controller.StrumUp = pressed; break;
                case SimulatedControl.StrumDown: controller.StrumDown = pressed; break;
                case SimulatedControl.StarPower: controller.StarPower = pressed; break;
                case SimulatedControl.Tilt: controller.Tilt = pressed; break;
                default: break;
            }
        }

        var evt = Event(deviceId, control, pressed, pressed ? 1 : 0, "Simulated controller input.");
        return controller.DuplicateInputFault ? new[] { evt, evt } : new[] { evt };
    }

    /// <summary>Sets whammy 0..1. An unchanged value emits nothing.</summary>
    public IReadOnlyList<SimulatedInputEvent> SetWhammy(string deviceId, double value)
    {
        var controller = Find(deviceId);
        if (controller is null || !IsLive(controller) || !double.IsFinite(value))
            return Array.Empty<SimulatedInputEvent>();
        var clamped = Math.Clamp(value, 0, 1);
        if (Math.Abs(controller.Whammy - clamped) < 0.0001) return Array.Empty<SimulatedInputEvent>();
        if (ShouldDrop(controller)) return Array.Empty<SimulatedInputEvent>();

        controller.Whammy = clamped;
        var evt = Event(deviceId, SimulatedControl.Whammy, clamped > 0, clamped, "Simulated whammy value.");
        return controller.DuplicateInputFault ? new[] { evt, evt } : new[] { evt };
    }

    /// <summary>Releases every held input for a controller, then forgets it as connected.</summary>
    public SimulatedRecovery Disconnect(string deviceId)
    {
        var controller = Find(deviceId);
        if (controller is null)
            return new SimulatedRecovery(deviceId, Array.Empty<SimulatedInputEvent>(),
                "Simulated: no controller with that id.", true);

        var released = ReleaseHeld(controller, "Simulated disconnect released held input.");
        controller.Link = SimulatedLinkState.Disconnected;
        return new SimulatedRecovery(deviceId, released,
            "Simulated: held inputs released on disconnect. Physical disconnect behaviour is untested.", true);
    }

    public SimulatedDetection Detect()
    {
        var statuses = new List<SimulatedControllerStatus>();
        foreach (var controller in _controllers)
        {
            var link = EffectiveLink(controller);
            var parts = new List<string>();
            if (controller.Frets != SimulatedFrets.None) parts.Add("held frets: " + controller.Frets);
            if (controller.IsLowBattery) parts.Add($"low battery: {controller.BatteryPercent}%");
            if (controller.StuckFretFault) parts.Add("stuck fret fault");
            if (controller.UnresponsiveStrumFault) parts.Add("unresponsive strum fault");
            var description = $"Simulated {controller.Model}: {link}."
                + (parts.Count > 0 ? " " + string.Join("; ", parts) + "." : "");
            statuses.Add(new SimulatedControllerStatus(controller.Id, controller.Model, link,
                controller.BatteryPercent, controller.IsLowBattery, description, true));
        }

        return new SimulatedDetection(
            $"Simulated Xbox Wireless Adapter state: {AdapterState}.",
            statuses,
            true,
            SimulatedScopeNote);
    }

    public SimulatedPairingGuide? PairingGuide(string deviceId)
    {
        var controller = Find(deviceId);
        if (controller is null) return null;

        var link = EffectiveLink(controller);
        var steps = new List<string>();
        if (UsesXboxWirelessAdapter(controller.Model))
        {
            switch (link)
            {
                case SimulatedLinkState.AdapterMissing:
                    steps.Add("Plug the Xbox Wireless Adapter for Windows into a USB port.");
                    break;
                case SimulatedLinkState.DriverMissing:
                    steps.Add("Windows sees the adapter, but its driver is not ready. Open Device Manager and check for driver errors (the entry may show as XBOX ACC).");
                    break;
                case SimulatedLinkState.Unpaired:
                case SimulatedLinkState.Disconnected:
                case SimulatedLinkState.Intermittent:
                    steps.Add("Turn the guitar on.");
                    steps.Add(controller.Model == SimulatedControllerModel.Rb4Jaguar
                        ? "Jaguar firmware: a firmware update may be needed before it can pair with the Xbox Wireless Adapter. Do this first if you have not."
                        : "Stratocaster: no firmware update is needed.");
                    steps.Add("Hold the sync button until the Xbox button light flashes quickly.");
                    steps.Add("Windows Settings > Bluetooth & other devices > Add Bluetooth or other device > Everything else > hold guitar sync > choose Xbox compatible game controller.");
                    break;
                case SimulatedLinkState.Connected:
                    steps.Add("The simulated link is connected; no pairing steps are needed in the lab.");
                    break;
            }
        }
        else if (controller.Model == SimulatedControllerModel.Riffmaster)
        {
            steps.Add(link == SimulatedLinkState.Connected
                ? "The simulated Riffmaster link is connected. Its real USB/dongle behaviour and mapping are untested."
                : "Simulated Riffmaster: connect its USB cable or dongle. Real connection behaviour is untested.");
        }
        else
        {
            steps.Add(controller.Model == SimulatedControllerModel.GenericBluetoothGuitar
                ? "Pair the generic guitar in Windows Bluetooth settings. Real behaviour is untested."
                : "Plug in the generic USB guitar; Windows should list it as a game controller. Real behaviour is untested.");
        }
        steps.Add("Simulated guidance only: real pairing and Clone Hero input remain unverified.");
        return new SimulatedPairingGuide(deviceId, controller.Model, link, steps, true);
    }

    private bool IsAdapterOk() => AdapterState is SimulatedLinkState.Connected or SimulatedLinkState.Intermittent;

    private static bool IsLive(SimulatedController controller) =>
        controller.Link is SimulatedLinkState.Connected or SimulatedLinkState.Intermittent;

    private SimulatedLinkState EffectiveLink(SimulatedController controller)
    {
        if (IsLive(controller) && UsesXboxWirelessAdapter(controller.Model) && !IsAdapterOk())
            return AdapterState;
        return controller.Link;
    }

    private bool ShouldDrop(SimulatedController controller)
    {
        if (controller.Link != SimulatedLinkState.Intermittent || controller.DropRate <= 0) return false;
        if (_random.NextDouble() >= controller.DropRate) return false;
        controller.DroppedInputs++;
        return true;
    }

    private static List<SimulatedInputEvent> ReleaseHeld(SimulatedController controller, string note)
    {
        var events = new List<SimulatedInputEvent>();
        foreach (var fret in FretControls())
        {
            var flag = FretFlag(fret);
            if (!controller.Frets.HasFlag(flag)) continue;
            controller.Frets &= ~flag;
            events.Add(Event(controller.Id, fret, false, 0, note));
        }
        if (controller.StrumUp)
        {
            controller.StrumUp = false;
            events.Add(Event(controller.Id, SimulatedControl.StrumUp, false, 0, note));
        }
        if (controller.StrumDown)
        {
            controller.StrumDown = false;
            events.Add(Event(controller.Id, SimulatedControl.StrumDown, false, 0, note));
        }
        if (controller.StarPower)
        {
            controller.StarPower = false;
            events.Add(Event(controller.Id, SimulatedControl.StarPower, false, 0, note));
        }
        if (controller.Tilt)
        {
            controller.Tilt = false;
            events.Add(Event(controller.Id, SimulatedControl.Tilt, false, 0, note));
        }
        if (controller.Whammy > 0)
        {
            controller.Whammy = 0;
            events.Add(Event(controller.Id, SimulatedControl.Whammy, false, 0, note));
        }
        return events;
    }

    private static SimulatedInputEvent Event(string deviceId, SimulatedControl control, bool pressed, double value, string note) =>
        new(deviceId, control, pressed, value, true, note);

    private static IEnumerable<SimulatedControl> FretControls()
    {
        yield return SimulatedControl.Green;
        yield return SimulatedControl.Red;
        yield return SimulatedControl.Yellow;
        yield return SimulatedControl.Blue;
        yield return SimulatedControl.Orange;
    }

    private static SimulatedFrets? FretFlagOrNull(SimulatedControl control) => control switch
    {
        SimulatedControl.Green => SimulatedFrets.Green,
        SimulatedControl.Red => SimulatedFrets.Red,
        SimulatedControl.Yellow => SimulatedFrets.Yellow,
        SimulatedControl.Blue => SimulatedFrets.Blue,
        SimulatedControl.Orange => SimulatedFrets.Orange,
        _ => null,
    };

    private static SimulatedFrets FretFlag(SimulatedControl control) =>
        FretFlagOrNull(control) ?? SimulatedFrets.None;
}

/// <summary>Assumed Clone Hero mappings for each simulated controller. Never a verified physical mapping.</summary>
public static class SimulatedControllerMap
{
    public static IReadOnlyList<SimulatedMapping> ForModel(SimulatedControllerModel model)
    {
        var note = model switch
        {
            SimulatedControllerModel.Rb4Jaguar or SimulatedControllerModel.Rb4Stratocaster =>
                "Simulated: assumed native Xbox One controller mapping in Clone Hero v1.1 or newer. Verify in Clone Hero's input viewer.",
            SimulatedControllerModel.Riffmaster =>
                "Simulated: assumed Riffmaster mapping. The physical mapping is untested.",
            _ => "Simulated: assumed generic game-controller mapping. Verify in Clone Hero's input viewer.",
        };
        return new[]
        {
            new SimulatedMapping(SimulatedControl.Green, CloneHeroButton.Green, note, true),
            new SimulatedMapping(SimulatedControl.Red, CloneHeroButton.Red, note, true),
            new SimulatedMapping(SimulatedControl.Yellow, CloneHeroButton.Yellow, note, true),
            new SimulatedMapping(SimulatedControl.Blue, CloneHeroButton.Blue, note, true),
            new SimulatedMapping(SimulatedControl.Orange, CloneHeroButton.Orange, note, true),
            new SimulatedMapping(SimulatedControl.StrumUp, CloneHeroButton.StrumUp, note, true),
            new SimulatedMapping(SimulatedControl.StrumDown, CloneHeroButton.StrumDown, note, true),
            new SimulatedMapping(SimulatedControl.StarPower, CloneHeroButton.StarPower, note, true),
            new SimulatedMapping(SimulatedControl.Whammy, CloneHeroButton.Whammy, note, true),
            new SimulatedMapping(SimulatedControl.Tilt, CloneHeroButton.Tilt, note, true),
            new SimulatedMapping(SimulatedControl.Start, CloneHeroButton.Start, note, true),
            new SimulatedMapping(SimulatedControl.Select, CloneHeroButton.Select, note, true),
            new SimulatedMapping(SimulatedControl.Pause, CloneHeroButton.Pause, note, true),
        };
    }
}

/// <summary>Diagnostics over the simulated lab. They are labelled simulated and keep physical checks unverified.</summary>
public static class SimulatedDiagnostics
{
    public static AdapterStatus ToAdapterStatus(VirtualHardwareLab lab)
    {
        ArgumentNullException.ThrowIfNull(lab);
        var state = lab.AdapterState switch
        {
            SimulatedLinkState.AdapterMissing => DeviceStates.AdapterMissing,
            SimulatedLinkState.Connected or SimulatedLinkState.Intermittent => DeviceStates.AdapterOk,
            _ => DeviceStates.AdapterNotReady,
        };
        var message = lab.AdapterState switch
        {
            SimulatedLinkState.AdapterMissing =>
                "Simulated: Xbox Wireless Adapter was not found. Plug it into a USB port and try again.",
            SimulatedLinkState.DriverMissing =>
                "Simulated: adapter is present but its driver status is not OK. Check Device Manager (the entry may show as XBOX ACC).",
            SimulatedLinkState.Connected or SimulatedLinkState.Intermittent =>
                $"Simulated: adapter is {lab.AdapterState}. Physical adapter status is not tested.",
            SimulatedLinkState.Unpaired =>
                "Simulated: adapter exists but no guitar is paired yet.",
            _ => "Simulated: adapter exists but is disconnected right now.",
        };
        return new AdapterStatus(state, "Simulated Xbox Wireless Adapter", "SIMULATED", lab.AdapterState.ToString(), message);
    }

    public static List<DiagnosticCheck> Evaluate(VirtualHardwareLab lab, CloneHeroInstall? install, int librarySongs)
    {
        ArgumentNullException.ThrowIfNull(lab);
        var checks = DiagnosticsRules.Evaluate(install, ToAdapterStatus(lab), librarySongs);
        checks.Add(new DiagnosticCheck("Simulated controller lab", "INFO", lab.ScopeNote));
        foreach (var controller in lab.Controllers)
        {
            var link = controller.Link;
            var status = controller.IsLowBattery ? "WARN" : "INFO";
            var detail = $"Simulated {controller.Model} '{controller.Id}': {link}, battery {controller.BatteryPercent}%"
                + (controller.StuckFretFault ? ", stuck fret fault on." : "")
                + (controller.UnresponsiveStrumFault ? ", unresponsive strum fault on." : "")
                + ".";
            checks.Add(new DiagnosticCheck("Simulated controller " + controller.Id, status, detail));
        }
        return checks;
    }
}
