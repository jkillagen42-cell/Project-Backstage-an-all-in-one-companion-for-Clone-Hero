using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstage.Core;

/// <summary>Controller models the Controller Center can guide. No physical check is implied.</summary>
public enum ControllerKind
{
    Rb4Jaguar,
    Rb4Stratocaster,
    Riffmaster,
    MidiKeyboard,
    DrumKit,
    OtherController,
}

public static class ControllerCatalog
{
    public const string JaguarName = "Jaguar";
    public const string StratocasterName = "Stratocaster";
    public const string RiffmasterName = "Riffmaster";
    public const string MidiKeyboardName = "MIDI keyboard (Nektar Impact LX25+)";
    public const string DrumKitName = "Drum kit";
    public const string OtherName = "Other controller";

    public static string[] DisplayNames { get; } =
    {
        JaguarName, StratocasterName, RiffmasterName, MidiKeyboardName, DrumKitName, OtherName,
    };

    public static string DisplayName(ControllerKind kind) => kind switch
    {
        ControllerKind.Rb4Jaguar => JaguarName,
        ControllerKind.Rb4Stratocaster => StratocasterName,
        ControllerKind.Riffmaster => RiffmasterName,
        ControllerKind.MidiKeyboard => MidiKeyboardName,
        ControllerKind.DrumKit => DrumKitName,
        _ => OtherName,
    };

    public static ControllerKind Parse(string? displayName) => displayName?.Trim() switch
    {
        StratocasterName => ControllerKind.Rb4Stratocaster,
        RiffmasterName => ControllerKind.Riffmaster,
        MidiKeyboardName => ControllerKind.MidiKeyboard,
        DrumKitName => ControllerKind.DrumKit,
        OtherName => ControllerKind.OtherController,
        _ => ControllerKind.Rb4Jaguar,
    };

    /// <summary>Only the Xbox One Rock Band 4 guitars use the Xbox Wireless Adapter for Windows.</summary>
    public static bool UsesXboxWirelessAdapter(ControllerKind kind) =>
        kind is ControllerKind.Rb4Jaguar or ControllerKind.Rb4Stratocaster;

    /// <summary>RB4InstrumentMapper supports the Xbox One Rock Band 4 instruments (guitars) and the Riffmaster.</summary>
    public static bool SupportsLegacyMapper(ControllerKind kind) =>
        kind is ControllerKind.Rb4Jaguar or ControllerKind.Rb4Stratocaster or ControllerKind.Riffmaster;

    public static bool IsJaguar(ControllerKind kind) => kind == ControllerKind.Rb4Jaguar;

    public static bool IsMidi(ControllerKind kind) =>
        kind is ControllerKind.MidiKeyboard or ControllerKind.DrumKit;

    public static SimulatedControllerModel? ToSimulatedModel(ControllerKind kind) => kind switch
    {
        ControllerKind.Rb4Jaguar => SimulatedControllerModel.Rb4Jaguar,
        ControllerKind.Rb4Stratocaster => SimulatedControllerModel.Rb4Stratocaster,
        ControllerKind.Riffmaster => SimulatedControllerModel.Riffmaster,
        ControllerKind.OtherController => SimulatedControllerModel.GenericUsbGuitar,
        _ => null,
    };

    public static ControllerKind FromSimulatedModel(SimulatedControllerModel model) => model switch
    {
        SimulatedControllerModel.Rb4Jaguar => ControllerKind.Rb4Jaguar,
        SimulatedControllerModel.Rb4Stratocaster => ControllerKind.Rb4Stratocaster,
        SimulatedControllerModel.Riffmaster => ControllerKind.Riffmaster,
        _ => ControllerKind.OtherController,
    };
}

/// <summary>Official links used by the Controller Center. Free tools and official pages only.</summary>
public static class ControllerLinks
{
    public const string Rb4InstrumentMapperReleases = "https://github.com/TheNathannator/RB4InstrumentMapper/releases/latest";
    public const string Rb4InstrumentMapperInstaller = "https://github.com/TheNathannator/RB4InstrumentMapper/releases/download/v5.3.0/RB4InstrumentMapperInstaller-x64.exe";
    public const string ViGEmBusReleases = "https://github.com/nefarius/ViGEmBus/releases/latest";
    public const string ViGEmBusInstaller = "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe";
    public const string JaguarFirmwareInstructions = "https://wiki.clonehero.net/books/guides-and-tutorials/page/rock-band-4-jaguar-firmware-update";
    public const string JaguarFirmwareDownload = "https://bit.ly/xb1jaguarfw";
    public const string JaguarFirmwareArchive = "https://web.archive.org/web/20230127151105/https://harmonix.zendesk.com/hc/en-us/articles/115004839308-MANDATORY-Xbox-One-Jaguar-guitar-controller-firmware-update";
    public const string CloneHeroSite = "https://clonehero.net/";
}

public sealed record ServiceSnapshot(string Name, string DisplayName, string State, bool Installed)
{
    public string StartMode { get; init; } = "";
    public bool IsRunning => Installed && string.Equals(State, "Running", StringComparison.OrdinalIgnoreCase);
    public bool IsDisabled => string.Equals(StartMode, "Disabled", StringComparison.OrdinalIgnoreCase);
}

public sealed record AdapterDriverSnapshot(string? Provider, string? Version, int ProblemCode, string? DriverDate, string? InfName)
{
    public bool IsHealthy => ProblemCode == 0;
}

public sealed record PairedControllerSnapshot(string Name, string? InstanceId, string? Status, bool Present)
{
    public bool IsXboxCompatible => Name.Contains("Xbox compatible game controller", StringComparison.OrdinalIgnoreCase)
        || Name.Contains("Xbox Wireless Controller", StringComparison.OrdinalIgnoreCase);
}

public sealed record LegacyToolSnapshot(string Name, bool Installed, string? Version, string? InstallLocation);

public sealed record MidiDeviceSnapshot(string Id, string Name, string Manufacturer, bool IsVirtual);

/// <summary>
/// One read-only observation of adapter, driver, service, paired devices, legacy tools, MIDI devices
/// and Clone Hero. A real snapshot comes from Windows PnP/WMI; a simulated snapshot comes from the lab.
/// </summary>
public sealed record ControllerProbeSnapshot
{
    public AdapterStatus Adapter { get; init; } = new(DeviceStates.AdapterMissing, null, null, null, "Not checked yet.");
    public AdapterDriverSnapshot? AdapterDriver { get; init; }
    public ServiceSnapshot? AdapterService { get; init; }
    public ServiceSnapshot? GameInputService { get; init; }
    public ServiceSnapshot? AccessoryService { get; init; }
    public IReadOnlyList<PairedControllerSnapshot> PairedControllers { get; init; } = Array.Empty<PairedControllerSnapshot>();
    public LegacyToolSnapshot Rb4InstrumentMapper { get; init; } = new("RB4InstrumentMapper", false, null, null);
    public LegacyToolSnapshot ViGEmBus { get; init; } = new("ViGEmBus", false, null, null);
    public IReadOnlyList<MidiDeviceSnapshot> MidiDevices { get; init; } = Array.Empty<MidiDeviceSnapshot>();
    public CloneHeroInstall? Install { get; init; }
    public bool IsSimulated { get; init; }
    public string Note { get; init; } = "";

    public bool HasXboxPairedController =>
        PairedControllers.Any(p => p.Present && p.IsXboxCompatible);

    public bool HasAnyPairedController => PairedControllers.Any(p => p.Present);
}

public enum ControllerConnectionPath
{
    NativeCloneHero,
    NativeMidi,
    LegacyRb4InstrumentMapperViGEm,
    GuideOnly,
}

public sealed record ControllerConnectionAdvice(
    ControllerConnectionPath Path,
    string Title,
    string Detail,
    bool UseLegacyMapper,
    bool PreferNative,
    string Note);

public sealed record ControllerMappingAdvice(string Control, string VirtualInput, string CloneHeroBinding, string Note);

public sealed record ControllerWizardStep(string Id, string Title, string Detail, string Status);

public sealed record ControllerFirmwareAdvice(
    ControllerKind Kind,
    string Title,
    string Detail,
    bool CanDetectFirmwareVersion,
    bool UpdateNeededWhenNotPairing,
    IReadOnlyList<string> Steps,
    string? InstructionsUrl,
    string? DownloadUrl,
    string Note);

public enum RepairActionKind
{
    OpenDeviceManager,
    OpenWindowsUpdate,
    OpenBluetoothSettings,
    OpenJoyCpl,
    OpenServices,
    InstallViGEmBus,
    InstallRb4InstrumentMapper,
    OpenFirmwareInstructions,
    OpenFirmwareDownload,
    OpenCloneHero,
    StartLiveInputTest,
    RestartPc,
}

public sealed record ControllerRepairAction(
    RepairActionKind Kind,
    string Title,
    string Description,
    bool RequiresConfirmation,
    bool RequiresAdmin,
    string Note);

public sealed record ControllerCenterReport(
    ControllerKind Kind,
    ControllerConnectionAdvice Connection,
    IReadOnlyList<DiagnosticCheck> Health,
    IReadOnlyList<ControllerWizardStep> Wizard,
    IReadOnlyList<ControllerMappingAdvice> Mappings,
    ControllerFirmwareAdvice Firmware,
    IReadOnlyList<ControllerRepairAction> Repairs,
    string Summary,
    bool IsSimulated,
    string Note);

/// <summary>
/// Controller Center rules. They are deterministic and testable. They never claim physical hardware was
/// tested and never perform an install, restart or registry write themselves.
/// </summary>
public static class ControllerCenterRules
{
    public const string PhysicalNote =
        "Physical verification is still required: no real Jaguar, adapter, driver or Clone Hero input was tested by Backstage.";

    public static ControllerCenterReport Evaluate(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var connection = Connection(snapshot, kind);
        var health = Health(snapshot, kind);
        var wizard = Wizard(snapshot, kind);
        var mappings = Mappings(connection, kind);
        var firmware = Firmware(snapshot, kind);
        var repairs = RepairPlan(snapshot, kind);
        var current = wizard.FirstOrDefault(s => s.Status == "CURRENT");
        var summary = (snapshot.IsSimulated ? "Simulated diagnosis (not a physical check). " : "Read-only diagnosis. ")
            + connection.Title + ". "
            + (current is null ? "All wizard steps are done." : "Next wizard step: " + current.Title + ".")
            + " Physical controller input and firmware state are unverified.";
        return new ControllerCenterReport(kind, connection, health, wizard, mappings, firmware, repairs,
            summary, snapshot.IsSimulated, snapshot.Note);
    }

    public static List<DiagnosticCheck> Health(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        var checks = new List<DiagnosticCheck>();
        var sim = snapshot.IsSimulated ? "Simulated: " : "";
        bool wireless = ControllerCatalog.UsesXboxWirelessAdapter(kind);

        // Adapter
        if (wireless)
        {
            var status = snapshot.Adapter.State == DeviceStates.AdapterOk ? "OK" : "WARN";
            var detail = sim + snapshot.Adapter.Message;
            if (snapshot.Adapter.State == DeviceStates.AdapterMissing)
                detail += " The Xbox Wireless Adapter for Windows is required; an Xbox 360 receiver or Bluetooth will not work.";
            checks.Add(new DiagnosticCheck("Xbox Wireless Adapter", status, detail));
        }
        else
        {
            checks.Add(new DiagnosticCheck("Xbox Wireless Adapter", "INFO", "Not used by this controller."));
        }

        // Driver and services
        if (wireless)
        {
            if (snapshot.AdapterDriver is null)
            {
                checks.Add(new DiagnosticCheck("Adapter driver",
                    snapshot.Adapter.State == DeviceStates.AdapterMissing ? "INFO" : "UNVERIFIED",
                    sim + "Driver details were not read from Windows." + (snapshot.IsSimulated ? "" : " Run Diagnose and Repair to read them.")));
            }
            else if (snapshot.AdapterDriver.ProblemCode < 0)
            {
                checks.Add(new DiagnosticCheck("Adapter driver", "INFO",
                    sim + "A driver record exists, but the adapter is not plugged in or not present, so the driver health cannot be read." + DescribeDriver(snapshot.AdapterDriver)));
            }
            else if (snapshot.AdapterDriver.IsHealthy)
            {
                checks.Add(new DiagnosticCheck("Adapter driver", "OK", sim + "Driver problem code is 0." + DescribeDriver(snapshot.AdapterDriver)));
            }
            else
            {
                checks.Add(new DiagnosticCheck("Adapter driver", "WARN",
                    sim + $"Windows reports driver problem code {snapshot.AdapterDriver.ProblemCode}." + DescribeDriver(snapshot.AdapterDriver)
                    + " Try Windows Update optional driver updates, or Device Manager: uninstall the adapter entry, unplug the adapter, restart the PC and plug it back in."));
            }

            checks.Add(ServiceCheck("Adapter service (mt7612US)", snapshot.AdapterService, sim,
                "This is the adapter's driver service. If it is stopped, check the adapter in Device Manager and restart the PC."));
            checks.Add(ServiceCheck("Xbox Game Input service (xboxgip)", snapshot.GameInputService, sim,
                "On clonehero.net/guides/first-time-setup: on Windows 11, Xbox Game Input can prevent RB4InstrumentMapper from working. Installing an Xbox Game Input update from Microsoft Store has fixed this for some. Backstage only reads this service."));
            checks.Add(AccessoryServiceCheck(snapshot.AccessoryService, sim));
        }

        // Paired controller
        if (wireless)
        {
            if (snapshot.HasXboxPairedController)
            {
                var names = string.Join(", ", snapshot.PairedControllers.Where(p => p.Present && p.IsXboxCompatible).Select(p => p.Name));
                checks.Add(new DiagnosticCheck("Paired guitar", "OK",
                    sim + "Windows lists: " + names + ". A listing is not proof that inputs work; run the input test."));
            }
            else
            {
                // The sync order follows the official Clone Hero set-up guide: turn the guitar on
                // first, then hold the adapter button, then the guitar button.
                checks.Add(new DiagnosticCheck("Paired guitar", "UNVERIFIED",
                    sim + "Windows did not list an \"Xbox compatible game controller\". The guitar may not be paired yet, or the listing may use another name. Turn the guitar on, hold the adapter button until it flashes, then hold the guitar's Xbox button until both stay solid. Follow the pairing wizard and test inputs."));
            }
        }
        else if (ControllerCatalog.IsMidi(kind))
        {
            if (snapshot.MidiDevices.Count == 0)
            {
                checks.Add(new DiagnosticCheck("MIDI device", "UNVERIFIED",
                    sim + "No MIDI device was read from Windows. Connect the keyboard by USB; physical MIDI input is untested."));
            }
            else
            {
                checks.Add(new DiagnosticCheck("MIDI device", "INFO",
                    sim + "Windows lists: " + string.Join(", ", snapshot.MidiDevices.Select(d => d.Name)) + ". Physical MIDI input and latency are untested."));
            }
        }

        // Clone Hero
        if (snapshot.Install is null)
        {
            checks.Add(new DiagnosticCheck("Clone Hero", "FAIL",
                sim + "Clone Hero was not found. Install it from clonehero.net or pick its folder in Settings.", true));
        }
        else
        {
            var install = snapshot.Install;
            checks.Add(new DiagnosticCheck("Clone Hero install", "OK",
                $"{install.ExePath} (v{install.Version}, {install.Mode} mode, version from {install.VersionSource})"));
            checks.Add(new DiagnosticCheck("Clone Hero native controller support",
                install.MeetsNativeGuitarGate ? "OK" : "WARN",
                install.MeetsNativeGuitarGate
                    ? $"v{install.Version} is 1.1 or newer: native Xbox One instrument support is available (official v1.1 release note, 2026-04-30, names the RB4 Jaguar and says no RB4InstrumentMapper is required)."
                    : $"v{install.Version} is older than 1.1: no native Xbox One instrument support. Use RB4InstrumentMapper or update Clone Hero."));
        }

        // Connection path
        var connection = Connection(snapshot, kind);
        checks.Add(new DiagnosticCheck("Connection path",
            connection.Path == ControllerConnectionPath.GuideOnly ? "INFO" : "OK",
            connection.Title + ". " + connection.Detail));

        // Xbox Accessories app can reset the adapter since some accessories require it.
        if (wireless && snapshot.Adapter.State == DeviceStates.AdapterOk && !snapshot.HasXboxPairedController)
        {
            checks.Add(new DiagnosticCheck("Xbox Accessories app", "INFO",
                sim + "If the adapter never shows as ready (XBOX ACC), the official Clone Hero set-up guide suggests resetting the adapter in the Xbox Accessories app. Backstage does not open or change the app."));
        }

        // Legacy tools
        if (ControllerCatalog.SupportsLegacyMapper(kind))
        {
            bool needed = connection.UseLegacyMapper;
            checks.Add(ToolCheck("RB4InstrumentMapper", snapshot.Rb4InstrumentMapper, needed, sim));
            checks.Add(ToolCheck("ViGEmBus", snapshot.ViGEmBus, needed, sim));
        }

        // Controller input
        checks.Add(new DiagnosticCheck("Controller input", "UNVERIFIED",
            sim + (ControllerCatalog.IsMidi(kind)
                ? "Use the live MIDI test and Clone Hero's input viewer. Physical Nektar Impact LX25+ input is untested."
                : "Use the live XInput test (with RB4InstrumentMapper running) or Clone Hero's input viewer. Physical guitar input is untested.")));
        checks.Add(new DiagnosticCheck("Physical verification", "UNVERIFIED", PhysicalNote));
        return checks;
    }

    public static ControllerConnectionAdvice Connection(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (kind == ControllerKind.MidiKeyboard)
        {
            return new ControllerConnectionAdvice(ControllerConnectionPath.NativeMidi, "MIDI keyboard path",
                "Clone Hero's native MIDI support applies to MIDI drum kits; a general MIDI keyboard may need a MIDI Learn profile (five-fret or six-fret template) and mapping in Clone Hero. "
                + "For keyboard play without a guitar, the official wiki confirms the keyboard is Clone Hero's default controller (Green A, Red S, Yellow J, Blue K, Orange L, strum Up/Down arrows, Start/Pause Enter, Select/Star Power H, whammy ;), and Gamepad Mode in the profile settings auto-strums every fret press. Backstage recommends those built-in game features and never sends its own keystrokes or strums. "
                + "Nektar Impact LX25+ behavior is untested.",
                false, false, "No RB4InstrumentMapper or Xbox Wireless Adapter is used. Physical LX25+ MIDI input is unverified.");
        }
        if (kind == ControllerKind.DrumKit)
        {
            return new ControllerConnectionAdvice(ControllerConnectionPath.NativeMidi, "MIDI drum kit path",
                "Clone Hero has a built-in MIDI mapper for e-kits (official wiki, Drum Mapping Guide): set the profile's Controller to Drums, open MIDI Settings, select the kit in Input Device, then run Quick Setup. "
                + "Quick Setup maps by detection: Red pad = snare, Yellow pad = high tom, Blue pad = middle tom, Green pad = low tom, Orange = kick, Yellow cymbal = hi-hat, Blue cymbal = ride, Green cymbal = crash. It supports multiple notes per mapping and per-note velocity thresholds. Connect by USB-B or MIDI Out to a MIDI-to-USB cable, and close other software that can claim the MIDI input (or use MIDI loopback software such as loopMIDI). "
                + "Do not also run this device through a Backstage MIDI Learn profile for Clone Hero actions: the game maps it natively, and a second mapping path would create duplicate inputs. Backstage's live MIDI test is read-only diagnostics.",
                false, false, "Physical drum kit input is unverified.");
        }
        if (kind == ControllerKind.OtherController)
        {
            return new ControllerConnectionAdvice(ControllerConnectionPath.NativeCloneHero, "Other controller path",
                "Connect the controller by USB or its dongle. Use Clone Hero's native controller support and map buttons in Clone Hero's control settings. RB4InstrumentMapper applies only to Xbox One Rock Band 4 instruments.",
                false, false, "Mapping and physical behavior are unverified.");
        }

        bool riffmaster = kind == ControllerKind.Riffmaster;
        var install = snapshot.Install;
        if (install is null)
        {
            return new ControllerConnectionAdvice(ControllerConnectionPath.GuideOnly, "Clone Hero not found",
                "Install Clone Hero from clonehero.net. Version 1.1 or newer supports Xbox One instruments natively; older versions use RB4InstrumentMapper with ViGEmBus (vJoy alternative).",
                false, false, "Clone Hero was not detected.");
        }
        if (install.MeetsNativeGuitarGate)
        {
            return new ControllerConnectionAdvice(ControllerConnectionPath.NativeCloneHero, "Native path preferred (Clone Hero v1.1+)",
                $"Clone Hero v{install.Version} is 1.1 or newer. The official v1.1 release note (2026-04-30) says Xbox One instruments are supported natively with no third-party software like RB4InstrumentMapper required, and names the RB4 Jaguar. Try the native path first."
                + (riffmaster ? " The Riffmaster uses its own wireless dongle." : " The guitar still needs the Xbox Wireless Adapter for Windows."),
                false, true,
                "Default native bindings were not listed in the release note [ASSUMPTION]; verify every control in Clone Hero's controller mapper and input viewer. RB4InstrumentMapper is optional for older Clone Hero or diagnostics; running it beside Clone Hero v1.1 is untested.");
        }
        return new ControllerConnectionAdvice(ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm, "Legacy path (Clone Hero older than 1.1)",
            $"Clone Hero v{install.Version} is older than 1.1, so native Xbox One instrument support is not available. Use RB4InstrumentMapper v5.3.0 (latest release, 2025-07-31) with ViGEmBus v1.22.0 (latest release, 2023-11-02; vJoy is the alternative). Updating Clone Hero to v1.1 or newer gives the native path instead.",
            true, false,
            "RB4InstrumentMapper needs admin rights to install ViGEmBus or vJoy and must stay running while you play. Physical behavior is unverified.");
    }

    public static List<ControllerMappingAdvice> Mappings(ControllerConnectionAdvice connection, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var rows = new List<ControllerMappingAdvice>();

        if (ControllerCatalog.IsMidi(kind))
        {
            const string templateNote = "Assumed template from MidiProfileTemplates (Backstage); verify every note or CC in Clone Hero's input viewer with the physical device.";
            if (kind == ControllerKind.DrumKit)
            {
                rows.Add(new ControllerMappingAdvice("Drum pads and cymbals", "Detected by Quick Setup", "Clone Hero native MIDI drum mapping",
                    "Verified: Clone Hero's built-in MIDI mapper maps e-kits with Quick Setup (snare, high tom, middle tom, low tom, kick, hi-hat, ride, crash), supports multiple notes per mapping and per-note velocity thresholds. Backstage adds no second mapping path, which would create duplicate inputs."));
                rows.Add(new ControllerMappingAdvice("Start / Select from the kit", "Optional MIDI mapping in the game", "Menus",
                    "Verified: the game's MIDI Settings Mappings menu can map a kit pad or cymbal to Start or Select; otherwise use a keyboard or controller on standby."));
            }
            else
            {
                rows.Add(new ControllerMappingAdvice("Fret 1..5", "MIDI notes 60..64", "Frets (5-fret)", templateNote));
                rows.Add(new ControllerMappingAdvice("Strum up / down", "MIDI notes 70 / 71", "Strum up / down", templateNote));
                rows.Add(new ControllerMappingAdvice("Star Power", "MIDI note 72", "Star Power", templateNote));
                rows.Add(new ControllerMappingAdvice("Tilt", "MIDI note 73", "Tilt", templateNote));
                rows.Add(new ControllerMappingAdvice("Start / Select / Pause", "MIDI notes 74 / 75 / 76", "Start / Select / Pause", templateNote));
                rows.Add(new ControllerMappingAdvice("Practice / Restart / Back", "MIDI notes 77 / 78 / 79", "Practice / Restart / Back", templateNote));
                rows.Add(new ControllerMappingAdvice("Whammy", "MIDI CC 1 and pitch bend", "Whammy axis", templateNote + " Dead zone 0.05."));
                rows.Add(new ControllerMappingAdvice("Six-fret option", "MIDI note 65", "Sixth fret (six-fret template)", templateNote));
                rows.Add(new ControllerMappingAdvice("Keyboard play (verified)", "Clone Hero default keys", "Frets, strum, menus",
                    "Verified: the keyboard is Clone Hero's default controller (Green A, Red S, Yellow J, Blue K, Orange L, strum Up/Down arrows, Start/Pause Enter, Select/Star Power H, whammy ;); keyboard is player 1 only. Backstage recommends the game's own keyboard bindings and does not send keystrokes."));
                rows.Add(new ControllerMappingAdvice("MIDI Learn", "Next Note On or CC", "Custom mapping",
                    "MIDI Learn captures the next Note On or CC; mappings are editable and can be imported or exported as JSON. Physical Nektar Impact LX25+ input is untested."));
            }
            return rows;
        }

        if (connection.Path == ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm)
        {
            const string note = "From RB4InstrumentMapper GuitarViGEmMapper.cs (main), read 2026; Clone Hero v1.1 auto-maps a guitar in ViGEmBus guitar mode (README). Verify in Clone Hero's input viewer.";
            rows.Add(new ControllerMappingAdvice("Green fret", "Xbox 360 A", "Green", note));
            rows.Add(new ControllerMappingAdvice("Red fret", "Xbox 360 B", "Red", note));
            rows.Add(new ControllerMappingAdvice("Yellow fret", "Xbox 360 Y", "Yellow", note));
            rows.Add(new ControllerMappingAdvice("Blue fret", "Xbox 360 X", "Blue", note));
            rows.Add(new ControllerMappingAdvice("Orange fret", "Xbox 360 LB", "Orange", note));
            if (ControllerCatalog.IsJaguar(kind))
                rows.Add(new ControllerMappingAdvice("Solo (lower) frets", "Same fret buttons (upper OR lower); lower fret flag on L3", "Same frets",
                    note + " The mapper ORs upper and lower frets and sets L3 while lower frets are held."));
            rows.Add(new ControllerMappingAdvice("Strum up / down", "D-pad up / down", "Strum up / down", note));
            rows.Add(new ControllerMappingAdvice("Whammy", "Right stick X", "Whammy",
                note + " Whammy at rest is the negative end of the axis; full whammy is the positive end."));
            rows.Add(new ControllerMappingAdvice("Tilt", "Right stick Y (positive half only since v5.3.0)", "Tilt / Star Power", note));
            rows.Add(new ControllerMappingAdvice("Menu / Options", "Start / Back", "Start / Back", note));
            rows.Add(new ControllerMappingAdvice("D-pad left / right", "D-pad left / right", "D-pad left / right", note));
            if (ControllerCatalog.IsJaguar(kind))
                rows.Add(new ControllerMappingAdvice("Pickup switch", "Left trigger (positions 1..5)", "Pickup switch (if mapped)",
                    note + " The mapper maps the pickup switch to left trigger; bind it in Clone Hero if you want to use it."));
            return rows;
        }

        var nativeNote = kind == ControllerKind.Riffmaster
            ? "Riffmaster uses its own wireless dongle. Clone Hero v1.1 or newer should read it natively; default bindings are not verified by Backstage."
            : "Clone Hero v1.1 or newer reads Xbox One instruments natively. Default bindings were not listed in the release note [ASSUMPTION]; use Clone Hero's controller mapper and input viewer to confirm each control.";
        rows.Add(new ControllerMappingAdvice("Green / Red / Yellow / Blue / Orange frets", "Clone Hero native controller input", "Frets", nativeNote));
        if (ControllerCatalog.IsJaguar(kind))
            rows.Add(new ControllerMappingAdvice("Solo (lower) frets", "Clone Hero native controller input", "Same frets (assumed)", nativeNote));
        rows.Add(new ControllerMappingAdvice("Strum up / down", "Clone Hero native controller input", "Strum up / down", nativeNote));
        rows.Add(new ControllerMappingAdvice("Whammy", "Clone Hero native controller input", "Whammy", nativeNote));
        rows.Add(new ControllerMappingAdvice("Tilt", "Clone Hero native controller input", "Tilt / Star Power", nativeNote));
        rows.Add(new ControllerMappingAdvice("Menu / Options / D-pad", "Clone Hero native controller input", "Start / Back / D-pad", nativeNote));
        if (ControllerCatalog.IsJaguar(kind))
            rows.Add(new ControllerMappingAdvice("Pickup switch", "Clone Hero native controller input", "Pickup switch (if offered)", nativeNote));
        return rows;
    }

    public static ControllerFirmwareAdvice Firmware(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (kind == ControllerKind.Rb4Jaguar)
        {
            var steps = new List<string>
            {
                "Check pairing first: if the Jaguar already pairs with the Xbox Wireless Adapter and its inputs register, stop here. Do not run the firmware update.",
                "Download the official Harmonix Jaguar firmware update. The Clone Hero wiki re-hosts the instructions and the download link; the original Harmonix help page is archived. The instructions say the firmware cannot be applied using a Mac.",
                "Remove the pickguard: slide the neck clasp up on the back of the neck so the neck can fold, fold the neck back against the body, then pull the pickguard up using the small notch under it. Be careful not to damage the pickguard.",
                "Connect the guitar with a microUSB cable to the PC. The microUSB port is next to the D-pad under the pickguard. Run HmxGuitarFlashTool.exe and click Ready.",
                "Hold the large Red and Blue fret buttons plus the Xbox Guide button. Keep holding the Xbox Guide button until the update completes.",
                "If the update fails, the tool shows \"Please try again and make sure to hold down the buttons until complete.\" Click Retry and hold the buttons again.",
                "When it completes, put the pickguard back on, fold the neck back up, and pair the guitar again.",
            };
            return new ControllerFirmwareAdvice(kind, "Jaguar firmware: check pairing first",
                "The official RB4InstrumentMapper README and the Clone Hero wiki say a Jaguar needs a firmware update before it can connect to an Xbox One wireless receiver. There is no documented way to read the Jaguar firmware version from Windows, so the pairing and input test is the check: if the guitar pairs with the adapter and inputs register, no firmware change is needed. If it will not pair after the sync fallback and a PC restart, apply the official update.",
                false, true, steps,
                ControllerLinks.JaguarFirmwareInstructions, ControllerLinks.JaguarFirmwareDownload,
                "Ask before installing the firmware. The tool runs on Windows only. Backstage only opens the official instructions or download; it does not run HmxGuitarFlashTool.exe for you.");
        }
        if (kind == ControllerKind.Rb4Stratocaster)
        {
            return new ControllerFirmwareAdvice(kind, "Stratocaster: no firmware update needed",
                "The official Harmonix instructions say the Xbox One Fender Stratocaster needs no firmware update.",
                false, false, Array.Empty<string>(), null, null, "No firmware action is needed.");
        }
        return new ControllerFirmwareAdvice(kind, "No documented firmware requirement",
            "No firmware requirement for this controller is recorded in the Backstage research. Check the manufacturer's instructions before updating.",
            false, false, Array.Empty<string>(), null, null, "Backstage has not verified firmware state for this controller.");
    }

    public static List<ControllerWizardStep> Wizard(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var steps = new List<ControllerWizardStep>();
        var sim = snapshot.IsSimulated ? "Simulated: " : "";
        var install = snapshot.Install;
        bool wireless = ControllerCatalog.UsesXboxWirelessAdapter(kind);
        var connection = Connection(snapshot, kind);
        bool adapterOk = snapshot.Adapter.State == DeviceStates.AdapterOk;
        bool paired = wireless ? snapshot.HasXboxPairedController : snapshot.HasAnyPairedController;

        if (wireless)
        {
            steps.Add(new ControllerWizardStep("adapter", "Plug in the Xbox Wireless Adapter for Windows",
                "Plug the adapter into a USB port directly on the PC, not an unpowered hub. Both official adapter versions work: original (hardware ID VID_045E&PID_02E6, model 1713) and slim (VID_045E&PID_02FE, model 1790). This is not an Xbox 360 receiver and not Bluetooth. "
                + sim + snapshot.Adapter.Message,
                adapterOk ? "DONE" : "CURRENT"));

            bool driverOk = snapshot.AdapterDriver is { IsHealthy: true };
            steps.Add(new ControllerWizardStep("driver", "Check the adapter driver and Windows services",
                (snapshot.AdapterDriver is null
                    ? "Driver details were not read."
                    : $"Driver problem code: {snapshot.AdapterDriver.ProblemCode}." + DescribeDriver(snapshot.AdapterDriver))
                + " Adapter service (mt7612US): " + DescribeService(snapshot.AdapterService)
                + ". Xbox Game Input service (xboxgip): " + DescribeService(snapshot.GameInputService)
                + ". If something is wrong open Windows Update optional driver updates or Device Manager (the entry may show as XBOX ACC), then restart the PC. " + sim,
                driverOk ? "DONE" : "PENDING"));
        }
        else
        {
            steps.Add(new ControllerWizardStep("connection", "Connect the controller",
                kind == ControllerKind.Riffmaster
                    ? "Connect the Riffmaster's USB cable or its own wireless dongle. The Xbox Wireless Adapter is not used."
                    : kind == ControllerKind.MidiKeyboard
                        ? "Connect the MIDI keyboard by USB. Windows should list a MIDI device; physical Nektar Impact LX25+ behavior is untested."
                        : kind == ControllerKind.DrumKit
                            ? "Connect the drum kit's USB or MIDI interface."
                            : "Connect the controller by USB or its dongle; Windows should list it as a game controller.",
                "CURRENT"));
        }

        if (install is null)
        {
            steps.Add(new ControllerWizardStep("clone-hero", "Install or find Clone Hero",
                "Clone Hero was not found. Install it from clonehero.net (v1.1 or newer for native Xbox One instruments) or pick Clone Hero.exe in Settings.",
                "CURRENT"));
        }
        else
        {
            steps.Add(new ControllerWizardStep("clone-hero", "Clone Hero version",
                $"Found Clone Hero v{install.Version} ({install.Mode} mode) at {install.ExePath}. "
                + (install.MeetsNativeGuitarGate
                    ? "v1.1 or newer: native Xbox One instrument support is available."
                    : "Older than 1.1: native support is not available; use RB4InstrumentMapper with ViGEmBus."),
                "DONE"));
        }

        if (wireless || kind == ControllerKind.Riffmaster)
        {
            steps.Add(new ControllerWizardStep("pair",
                kind == ControllerKind.Riffmaster ? "Pair the Riffmaster" : "Turn on the guitar and sync it",
                kind == ControllerKind.Riffmaster
                    ? "Turn the guitar on and connect it to its own wireless dongle. Clone Hero v1.1 or newer should read it natively; for older Clone Hero use RB4InstrumentMapper."
                    : "Turn the guitar on first. Hold the adapter button until its light flashes, then hold the guitar's Xbox button (the round button near the D-pad on the Jaguar; near the power light on the Stratocaster) until the Xbox light flashes quickly, and release it. The guitar connects; reset the adapter in the Xbox Accessories app if the adapter light never goes solid."
                      + " If it still will not connect: Windows Settings > Bluetooth & other devices > Add device > Everything else > hold the guitar's Xbox button > choose \"Xbox compatible game controller\"; restart the PC and try again if needed.",
                paired ? "DONE" : "CURRENT"));
        }

        if (kind == ControllerKind.Rb4Jaguar)
        {
            steps.Add(new ControllerWizardStep("firmware", "Jaguar firmware check (only if pairing fails)",
                paired
                    ? "A paired controller was found. Do not run the firmware update unless the input test fails."
                    : "No paired controller was found yet. The firmware update is required only if the guitar will not pair with the adapter. There is no documented way to read the Jaguar firmware version from Windows; pairing is the check. Ask before installing: it runs on Windows only via HmxGuitarFlashTool.exe with a microUSB cable to the port behind the pickguard. Open the official instructions for the full steps.",
                paired ? "INFO" : "PENDING"));
        }
        else if (kind == ControllerKind.Rb4Stratocaster)
        {
            steps.Add(new ControllerWizardStep("firmware", "No firmware update needed",
                "The official Harmonix instructions say the Xbox One Stratocaster needs no firmware update.", "DONE"));
        }

        steps.Add(new ControllerWizardStep("connection-path", "Choose the connection path",
            connection.Title + ". " + connection.Detail,
            connection.Path == ControllerConnectionPath.GuideOnly ? "CURRENT" : "DONE"));

        if (connection.UseLegacyMapper)
        {
            steps.Add(new ControllerWizardStep("legacy-tools", "Install RB4InstrumentMapper and ViGEmBus",
                $"RB4InstrumentMapper: {ToolState(snapshot.Rb4InstrumentMapper)}. ViGEmBus: {ToolState(snapshot.ViGEmBus)}. "
                + "Install ViGEmBus first (admin rights; vJoy is the alternative), then RB4InstrumentMapper v5.3.0. Restart the PC if a virtual gamepad appears but inputs do not respond. Confirm before installing.",
                snapshot.Rb4InstrumentMapper.Installed && snapshot.ViGEmBus.Installed ? "DONE" : "CURRENT"));
        }

        steps.Add(new ControllerWizardStep("verify", "Verify every control",
            ControllerCatalog.IsMidi(kind)
                ? "Use the MIDI test and Clone Hero's input viewer to press every key, pad, knob and pitch bend. Physical Nektar Impact LX25+ input is untested."
                : "Use the live XInput test with RB4InstrumentMapper running (legacy path), or Clone Hero's input viewer (native path), to press every fret, strum up/down, whammy, tilt, pickup switch, D-pad and Start/Back. Physical input is unverified.",
            "CURRENT"));

        steps.Add(new ControllerWizardStep("map", "Map in Clone Hero",
            connection.Path == ControllerConnectionPath.NativeCloneHero || connection.Path == ControllerConnectionPath.NativeMidi
                ? "Clone Hero's controller mapper and calibration are in its settings. Verify each binding; default bindings were not listed in the release note [ASSUMPTION]."
                : connection.Path == ControllerConnectionPath.LegacyRb4InstrumentMapperViGEm
                    ? "With ViGEmBus guitar mode, Clone Hero auto-maps a guitar. If a binding is wrong (for example whammy or tilt), map it in Clone Hero: press Space on the main menu > Assign Controller > press a guitar button > click each slot > Done."
                    : "Map the controller in Clone Hero's control settings and verify each button in its input viewer.",
            "PENDING"));

        return NormalizeWizard(steps);
    }

    public static List<ControllerRepairAction> RepairPlan(ControllerProbeSnapshot snapshot, ControllerKind kind)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var actions = new List<ControllerRepairAction>();
        var install = snapshot.Install;
        bool wireless = ControllerCatalog.UsesXboxWirelessAdapter(kind);
        var connection = Connection(snapshot, kind);

        if (wireless && snapshot.Adapter.State != DeviceStates.AdapterOk)
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenDeviceManager, "Check the adapter in Device Manager",
                "Look for \"Xbox Wireless Adapter for Windows\" (Network adapters or System devices) or an error entry such as \"XBOX ACC\". Read-only check; Backstage makes no changes here.",
                false, false, ""));
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenWindowsUpdate, "Open Windows Update optional drivers",
                "Settings > Windows Update > Advanced options > Optional updates > Driver updates. Nothing installs until you click it.",
                true, false, ""));
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenBluetoothSettings, "Open Windows Bluetooth & other devices",
                "Add device > Everything else > hold the guitar's Xbox button > choose \"Xbox compatible game controller\". This uses the adapter, not Bluetooth.",
                false, false, ""));
        }
        else if (wireless && snapshot.AdapterDriver is { IsHealthy: false })
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenDeviceManager, "Check the adapter driver error",
                "Device Manager shows the adapter problem. If needed, uninstall the adapter entry, unplug the adapter, restart the PC and plug it back in.",
                false, false, ""));
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenWindowsUpdate, "Open Windows Update optional drivers",
                "Settings > Windows Update > Advanced options > Optional updates > Driver updates.",
                true, false, ""));
        }

        if (wireless && snapshot.Adapter.State == DeviceStates.AdapterOk && !snapshot.HasXboxPairedController)
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.StartLiveInputTest, "Test inputs / pair the guitar",
                "Follow the pairing wizard, then run the input test. No live input has been verified yet.",
                false, false, ""));
        }

        bool adapterServiceStopped = wireless && snapshot.AdapterService is { Installed: true, IsRunning: false };
        // xboxgip can legitimately stay stopped until an Xbox One instrument is attached, so it is
        // only added to the restart advice when the adapter itself is not in the Adapter OK state.
        bool gameInputStopped = wireless && snapshot.GameInputService is { Installed: true, IsRunning: false }
            && snapshot.Adapter.State != DeviceStates.AdapterOk;
        if (adapterServiceStopped || gameInputStopped)
        {
            var which = adapterServiceStopped && gameInputStopped
                ? "The adapter driver service (mt7612US) and Xbox Game Input (xboxgip) are not running."
                : adapterServiceStopped ? "The adapter driver service (mt7612US) is not running." : "Xbox Game Input (xboxgip) is not running.";
            actions.Add(new ControllerRepairAction(RepairActionKind.RestartPc, "Restart the PC for the Windows services",
                which + " A restart reloads them. Close Clone Hero and save your work first.",
                true, false, ""));
        }

        if (wireless && snapshot.AccessoryService is { IsDisabled: true })
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenServices, "Check Xbox Accessory Management Service in Services",
                "Xbox Accessory Management Service (XboxGipSvc) is Disabled. If Xbox controllers or accessories fail, set it to Manual (Trigger Start) in Services (services.msc), or reset the Xbox Accessories app.",
                false, false, "Read-only report. Backstage does not modify Windows services."));
        }

        if (install is null)
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenCloneHero, "Install or open Clone Hero",
                "Clone Hero was not found. Open clonehero.net to install it (v1.1 or newer for native Xbox One instruments), or set its path in Settings.",
                false, false, ""));
        }

        if (connection.UseLegacyMapper)
        {
            if (!snapshot.ViGEmBus.Installed)
            {
                actions.Add(new ControllerRepairAction(RepairActionKind.InstallViGEmBus, "Download ViGEmBus (official GitHub release)",
                    "Opens the official ViGEmBus v1.22.0 installer download in your browser. Installing it needs admin rights (UAC). It is the virtual gamepad driver used by RB4InstrumentMapper.",
                    true, true, "The ViGEmBus repository is archived and read-only; v1.22.0 is the latest release."));
            }
            if (!snapshot.Rb4InstrumentMapper.Installed)
            {
                actions.Add(new ControllerRepairAction(RepairActionKind.InstallRb4InstrumentMapper, "Download RB4InstrumentMapper (official GitHub release)",
                    "Opens the official RB4InstrumentMapper v5.3.0 installer download in your browser. The installer may ask for UAC. Run it, choose ViGEmBus mode and click Start.",
                    true, true, "Restart the PC if a virtual gamepad appears but inputs do not respond. On Windows 11 an out-of-date Xbox Game Input can stop the mapper; update it from Microsoft Store."));
            }
        }

        if (kind == ControllerKind.Rb4Jaguar)
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenFirmwareInstructions, "Jaguar firmware instructions (only if pairing fails)",
                "Official Harmonix instructions re-hosted by the Clone Hero wiki. Do not run the firmware update if the guitar already pairs and works.",
                false, false, "Windows only; the instructions say the firmware cannot be applied using a Mac."));
        }

        if (ControllerCatalog.IsMidi(kind) || wireless || kind == ControllerKind.Riffmaster)
        {
            actions.Add(new ControllerRepairAction(RepairActionKind.OpenJoyCpl, "Open Windows game controller test (joy.cpl)",
                ControllerCatalog.IsMidi(kind)
                    ? "Use the Windows controller test and Clone Hero's input viewer. Physical MIDI input is untested."
                    : "Shows the mapper's virtual Xbox 360 controller while RB4InstrumentMapper is running. Press every control to check its output.",
                false, false, ""));
        }

        return actions;
    }

    private static DiagnosticCheck AccessoryServiceCheck(ServiceSnapshot? service, string sim)
    {
        const string context = "The official Clone Hero set-up guide describes XboxGipSvc as the Xbox Accessory Management Service and notes it can cause issues with the adapter on Windows 11; the common fix is to change its Startup type to Manual (Trigger Start) in Services (services.msc) and restart the PC. Windows normally starts it on demand, so a stopped service is only a finding when it is Disabled. Backstage only reads it and never changes Windows services or the registry.";
        const string name = "Xbox Accessory Management Service (XboxGipSvc)";
        if (service is null)
            return new DiagnosticCheck(name, "UNVERIFIED", sim + "Service state was not read. " + context);
        if (!service.Installed)
            return new DiagnosticCheck(name, "WARN", sim + service.DisplayName + " is not installed. The Xbox Accessories app can reinstall or reset it. " + context);
        if (service.IsDisabled)
            return new DiagnosticCheck(name, "WARN",
                sim + service.DisplayName + " is Disabled. If Xbox controllers or accessories do not work, open Services (services.msc) and set it to Manual (Trigger Start), or reset the Xbox Accessories app. Backstage makes no changes. " + context);
        if (service.IsRunning)
            return new DiagnosticCheck(name, "OK", sim + service.DisplayName + " is running (" + service.StartMode + "). " + context);
        return new DiagnosticCheck(name, "OK",
            sim + service.DisplayName + " is " + service.State + " (StartMode: " + (string.IsNullOrWhiteSpace(service.StartMode) ? "unknown" : service.StartMode) + "). Stopped is normal for Manual (Trigger Start) when no accessory is active. " + context);
    }

    private static DiagnosticCheck ServiceCheck(string name, ServiceSnapshot? service, string sim, string context)
    {
        if (service is null)
            return new DiagnosticCheck(name, "UNVERIFIED", sim + "Service state was not read. " + context);
        if (!service.Installed)
            return new DiagnosticCheck(name, "WARN", sim + service.DisplayName + " is not installed. " + context);
        if (service.IsRunning)
            return new DiagnosticCheck(name, "OK", sim + service.DisplayName + " is running (" + service.Name + "). " + context);
        return new DiagnosticCheck(name, "WARN", sim + service.DisplayName + " is " + service.State + ". " + context);
    }

    private static DiagnosticCheck ToolCheck(string name, LegacyToolSnapshot tool, bool needed, string sim)
    {
        if (tool.Installed)
        {
            return new DiagnosticCheck(name, "OK",
                sim + tool.Name + " is installed" + (string.IsNullOrWhiteSpace(tool.Version) ? "." : " (version " + tool.Version + ").")
                + (needed
                    ? " It is part of the legacy RB4InstrumentMapper path."
                    : " It is optional when Clone Hero v1.1 or newer reads the guitar natively."));
        }
        return new DiagnosticCheck(name, needed ? "WARN" : "INFO",
            sim + (needed
                ? tool.Name + " is not installed. It is needed for the legacy path (Clone Hero older than 1.1). Download it from the official GitHub releases page."
                : tool.Name + " is not installed. It is not needed when Clone Hero v1.1 or newer reads the guitar natively."));
    }

    private static string DescribeDriver(AdapterDriverSnapshot driver)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(driver.Provider)) parts.Add("provider " + driver.Provider);
        if (!string.IsNullOrWhiteSpace(driver.Version)) parts.Add("version " + driver.Version);
        if (!string.IsNullOrWhiteSpace(driver.DriverDate)) parts.Add("date " + driver.DriverDate);
        if (!string.IsNullOrWhiteSpace(driver.InfName)) parts.Add("INF " + driver.InfName);
        return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ").";
    }

    private static string DescribeService(ServiceSnapshot? service)
    {
        if (service is null) return "not read";
        if (!service.Installed) return "not installed";
        return service.State;
    }

    private static string ToolState(LegacyToolSnapshot tool) =>
        tool.Installed ? "installed" + (string.IsNullOrWhiteSpace(tool.Version) ? "" : " " + tool.Version) : "not installed";

    private static List<ControllerWizardStep> NormalizeWizard(List<ControllerWizardStep> steps)
    {
        bool currentTaken = false;
        var result = new List<ControllerWizardStep>(steps.Count);
        foreach (var step in steps)
        {
            if (step.Status == "DONE" || step.Status == "INFO")
            {
                result.Add(step);
                continue;
            }
            if (!currentTaken)
            {
                currentTaken = true;
                result.Add(step with { Status = "CURRENT" });
            }
            else
            {
                result.Add(step with { Status = "PENDING" });
            }
        }
        return result;
    }
}

/// <summary>Builds a simulated probe snapshot from the virtual lab for automated tests and the UI lab.</summary>
public static class ControllerProbeFactory
{
    public static ControllerProbeSnapshot FromSimulatedLab(
        VirtualHardwareLab lab,
        ControllerKind kind,
        CloneHeroInstall? install = null,
        bool legacyToolsInstalled = false)
    {
        ArgumentNullException.ThrowIfNull(lab);
        var adapter = SimulatedDiagnostics.ToAdapterStatus(lab);
        bool adapterOk = lab.AdapterState is SimulatedLinkState.Connected or SimulatedLinkState.Intermittent;
        var driver = new AdapterDriverSnapshot("Simulated", "simulated", adapterOk ? 0 : 10, null, null);
        var adapterService = new ServiceSnapshot("mt7612US", "Simulated Xbox Wireless Adapter driver service", adapterOk ? "Running" : "Stopped", true);
        var gameInput = new ServiceSnapshot("xboxgip", "Simulated Xbox Game Input Protocol Driver", "Running", true);
        var accessory = new ServiceSnapshot("XboxGipSvc", "Xbox Accessory Management Service", "Stopped", true) { StartMode = "Manual" };

        var paired = new List<PairedControllerSnapshot>();
        foreach (var controller in lab.Detect().Controllers)
        {
            if (controller.Link != SimulatedLinkState.Connected) continue;
            if (ControllerCatalog.FromSimulatedModel(controller.Model) != kind) continue;
            paired.Add(new PairedControllerSnapshot(
                ControllerCatalog.UsesXboxWirelessAdapter(kind) ? "Simulated Xbox compatible game controller" : "Simulated " + ControllerCatalog.DisplayName(kind),
                "SIM-" + controller.DeviceId, "OK", true));
        }

        var midi = new List<MidiDeviceSnapshot>();
        if (ControllerCatalog.IsMidi(kind))
            midi.Add(new MidiDeviceSnapshot("sim-lx25", "Simulated Nektar Impact LX25+", "Nektar (simulated)", true));

        return new ControllerProbeSnapshot
        {
            Adapter = adapter,
            AdapterDriver = driver,
            AdapterService = adapterService,
            GameInputService = gameInput,
            AccessoryService = accessory,
            PairedControllers = paired,
            Rb4InstrumentMapper = new LegacyToolSnapshot("RB4InstrumentMapper", legacyToolsInstalled, legacyToolsInstalled ? "simulated v5.3.0" : null, null),
            ViGEmBus = new LegacyToolSnapshot("ViGEmBus", legacyToolsInstalled, legacyToolsInstalled ? "simulated v1.22.0" : null, null),
            MidiDevices = midi,
            Install = install,
            IsSimulated = true,
            Note = "Simulated probe for automated tests and the Controller Center simulated lab. No real adapter, driver, service or controller was read.",
        };
    }
}

public sealed class ControllerProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public ControllerKind Kind { get; set; }
    public ControllerConnectionPath Path { get; set; } = ControllerConnectionPath.NativeCloneHero;
    public bool AutoReconnect { get; set; } = true;
    public string? MidiProfileId { get; set; }
    public string? Notes { get; set; }
}

public static class ControllerProfileCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(ControllerProfile profile) => JsonSerializer.Serialize(profile, Options);

    public static ControllerProfile Deserialize(string json)
    {
        try
        {
            var profile = JsonSerializer.Deserialize<ControllerProfile>(json, Options)
                ?? throw new InvalidDataException("Controller profile JSON is empty.");
            profile.Notes = string.IsNullOrWhiteSpace(profile.Notes) ? null : profile.Notes.Trim();
            profile.MidiProfileId = string.IsNullOrWhiteSpace(profile.MidiProfileId) ? null : profile.MidiProfileId.Trim();
            return profile;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Controller profile JSON is invalid: " + ex.Message, ex);
        }
    }

    public static IReadOnlyList<string> Validate(ControllerProfile profile)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.Id)) problems.Add("Profile id is required.");
        if (string.IsNullOrWhiteSpace(profile.Name)) problems.Add("Profile name is required.");
        if (!Enum.IsDefined(profile.Kind)) problems.Add("Controller kind is not valid.");
        if (!Enum.IsDefined(profile.Path)) problems.Add("Connection path is not valid.");
        return problems;
    }
}

/// <summary>Saved controller profiles in Backstage's own data folder. Atomic write; corrupt file gets a backup.</summary>
public sealed class ControllerProfileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly List<ControllerProfile> _profiles = new();

    public ControllerProfileStore(string path)
    {
        _path = path;
        Load();
    }

    public string FilePath => _path;

    public IReadOnlyList<ControllerProfile> Profiles => _profiles.ToList();

    public void Load()
    {
        _profiles.Clear();
        try
        {
            if (!File.Exists(_path)) return;
            var list = JsonSerializer.Deserialize<List<ControllerProfile>>(File.ReadAllText(_path), Options);
            if (list is null) return;
            foreach (var profile in list)
            {
                if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.Name)) continue;
                _profiles.RemoveAll(p => string.Equals(p.Id, profile.Id, StringComparison.Ordinal));
                _profiles.Add(profile);
            }
        }
        catch
        {
            // A corrupt profile file must not stop the app. Keep a copy and start with an empty list.
            try
            {
                if (File.Exists(_path))
                    File.Copy(_path, _path + ".bak-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), overwrite: true);
            }
            catch { }
            _profiles.Clear();
        }
    }

    public void Save(ControllerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var problems = ControllerProfileCodec.Validate(profile);
        if (problems.Count > 0) throw new InvalidDataException(string.Join(" ", problems));
        _profiles.RemoveAll(p => string.Equals(p.Id, profile.Id, StringComparison.Ordinal));
        _profiles.Add(profile);
        Write();
    }

    public bool Remove(string id)
    {
        if (_profiles.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal)) == 0) return false;
        Write();
        return true;
    }

    public ControllerProfile? Find(string id) =>
        _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

    public ControllerProfile? FindForKind(ControllerKind kind) =>
        _profiles.FirstOrDefault(p => p.Kind == kind && p.AutoReconnect);

    private void Write()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_profiles, Options));
        if (File.Exists(_path)) File.Replace(tmp, _path, null);
        else File.Move(tmp, _path);
    }
}

/// <summary>Simulated session: connect/disconnect through the lab and restore the saved profile on reconnect.</summary>
public sealed class ControllerSession
{
    private readonly VirtualHardwareLab _lab;
    private readonly List<ControllerProfile> _profiles = new();
    private readonly Dictionary<string, ControllerProfile> _active = new(StringComparer.Ordinal);

    public ControllerSession(VirtualHardwareLab lab, IEnumerable<ControllerProfile>? profiles = null)
    {
        _lab = lab ?? throw new ArgumentNullException(nameof(lab));
        if (profiles is not null) _profiles.AddRange(profiles);
    }

    public VirtualHardwareLab Lab => _lab;

    public IReadOnlyList<ControllerProfile> Profiles => _profiles.ToList();

    public bool Connect(string deviceId)
    {
        var controller = _lab.Find(deviceId);
        if (controller is null || !_lab.Connect(deviceId)) return false;
        var kind = ControllerCatalog.FromSimulatedModel(controller.Model);
        var profile = _profiles.FirstOrDefault(p => p.Kind == kind && p.AutoReconnect);
        if (profile is not null) _active[deviceId] = profile;
        return true;
    }

    public SimulatedRecovery Disconnect(string deviceId)
    {
        _active.Remove(deviceId);
        return _lab.Disconnect(deviceId);
    }

    public ControllerProfile? ActiveProfile(string deviceId) =>
        _active.TryGetValue(deviceId, out var profile) ? profile : null;
}

public sealed record InputObservation(
    string DeviceId,
    SimulatedControl Control,
    bool Pressed,
    long TimestampMs,
    bool IsSimulated,
    double Value = 0);

public sealed record DuplicateInputFinding(
    string DeviceId,
    SimulatedControl Control,
    string Kind,
    string Detail,
    long TimestampMs,
    bool IsSimulated);

/// <summary>
/// Finds duplicate inputs in a stream of simulated or observed input events: repeated presses,
/// chatter within 60 ms of a release, releases without a press and repeated axis samples.
/// It does not read other programs; those causes are suggestions only.
/// </summary>
public sealed class DuplicateInputDetector
{
    public const long RepeatWindowMs = 60;
    public const long AxisWindowMs = 15;

    private sealed class Track
    {
        public bool Pressed;
        public long LastReleaseMs;
        public bool HasAxis;
        public double LastAxisValue;
        public long LastAxisMs;
    }

    private readonly Dictionary<string, Track> _tracks = new(StringComparer.Ordinal);

    public IReadOnlyList<DuplicateInputFinding> Observe(InputObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var findings = new List<DuplicateInputFinding>();
        var key = observation.DeviceId + "|" + observation.Control;
        if (!_tracks.TryGetValue(key, out var track))
        {
            track = new Track();
            _tracks[key] = track;
        }
        var note = observation.IsSimulated ? "Simulated: " : "";

        if (observation.Control is SimulatedControl.Whammy or SimulatedControl.PickupSwitch)
        {
            if (track.HasAxis
                && observation.TimestampMs - track.LastAxisMs <= AxisWindowMs
                && Math.Abs(track.LastAxisValue - observation.Value) < 0.0001)
            {
                findings.Add(new DuplicateInputFinding(observation.DeviceId, observation.Control,
                    "Duplicate axis event",
                    note + "The same axis value was reported twice within 15 ms. Another program or driver may be duplicating inputs.",
                    observation.TimestampMs, observation.IsSimulated));
            }
            track.HasAxis = true;
            track.LastAxisValue = observation.Value;
            track.LastAxisMs = observation.TimestampMs;
            return findings;
        }

        if (observation.Pressed)
        {
            if (track.Pressed)
            {
                findings.Add(new DuplicateInputFinding(observation.DeviceId, observation.Control,
                    "Repeated press without release",
                    note + "The control was pressed again while already held. A second program or driver may be duplicating the input.",
                    observation.TimestampMs, observation.IsSimulated));
            }
            else if (track.LastReleaseMs > 0 && observation.TimestampMs - track.LastReleaseMs <= RepeatWindowMs)
            {
                findings.Add(new DuplicateInputFinding(observation.DeviceId, observation.Control,
                    "Chatter / double press",
                    note + "The control was pressed again within 60 ms of its release. Check for duplicate input sources (Steam Input, vJoy, Joy2Key, Xpadder).",
                    observation.TimestampMs, observation.IsSimulated));
            }
            track.Pressed = true;
            return findings;
        }

        if (!track.Pressed)
        {
            findings.Add(new DuplicateInputFinding(observation.DeviceId, observation.Control,
                "Release without press",
                note + "A release was reported without a press. A second program or driver may be duplicating the input.",
                observation.TimestampMs, observation.IsSimulated));
            return findings;
        }
        track.Pressed = false;
        track.LastReleaseMs = observation.TimestampMs;
        return findings;
    }

    public void Reset() => _tracks.Clear();
}

public sealed record LatencySummary(
    int Samples,
    double AverageMs,
    double MaxMs,
    double JitterMs,
    bool IsSoftwareEstimate,
    string Note);

/// <summary>Software timing samples only. It does not measure adapter, USB, driver or end-to-end latency.</summary>
public sealed class ControllerLatencyProbe
{
    private readonly List<double> _samples = new();

    public int Samples => _samples.Count;

    public void Record(long sentTicks, long receivedTicks, long ticksPerSecond)
    {
        if (ticksPerSecond <= 0) return;
        var ms = (receivedTicks - sentTicks) * 1000.0 / ticksPerSecond;
        if (double.IsFinite(ms) && ms >= 0) _samples.Add(ms);
    }

    public LatencySummary Summary()
    {
        if (_samples.Count == 0)
        {
            return new LatencySummary(0, 0, 0, 0, true,
                "No software latency samples yet. End-to-end guitar, adapter and Clone Hero latency is unverified.");
        }
        var average = _samples.Average();
        var max = _samples.Max();
        var jitter = _samples.Average(v => Math.Abs(v - average));
        return new LatencySummary(_samples.Count, average, max, jitter, true,
            "Software timing estimate only. It does not measure adapter, USB, driver or end-to-end latency; use Clone Hero's Calibration tool for audio and video offsets.");
    }

    public void Reset() => _samples.Clear();
}

public sealed record LiveControllerState(
    int Slot,
    bool Connected,
    uint PacketNumber,
    SimulatedFrets Frets,
    bool LowerFretFlag,
    bool StrumUp,
    bool StrumDown,
    double Whammy,
    double Tilt,
    int PickupPosition,
    bool Start,
    bool Back,
    bool DpadLeft,
    bool DpadRight,
    bool IsSimulated,
    string Note);

/// <summary>Decodes an XInput gamepad state as output by RB4InstrumentMapper in ViGEmBus guitar mode.</summary>
public static class XInputDecoder
{
    public const uint DpadUp = 0x0001;
    public const uint DpadDown = 0x0002;
    public const uint DpadLeft = 0x0004;
    public const uint DpadRight = 0x0008;
    public const uint MenuStart = 0x0010;
    public const uint MenuBack = 0x0020;
    public const uint LeftThumb = 0x0040;
    public const uint RightThumb = 0x0080;
    public const uint LeftShoulder = 0x0100;
    public const uint RightShoulder = 0x0200;
    public const uint A = 0x1000;
    public const uint B = 0x2000;
    public const uint X = 0x4000;
    public const uint Y = 0x8000;

    public static LiveControllerState Decode(int slot, uint packetNumber, uint buttons,
        byte leftTrigger, byte rightTrigger, short thumbLX, short thumbLY, short thumbRX, short thumbRY)
    {
        var frets = SimulatedFrets.None;
        if ((buttons & A) != 0) frets |= SimulatedFrets.Green;
        if ((buttons & B) != 0) frets |= SimulatedFrets.Red;
        if ((buttons & Y) != 0) frets |= SimulatedFrets.Yellow;
        if ((buttons & X) != 0) frets |= SimulatedFrets.Blue;
        if ((buttons & LeftShoulder) != 0) frets |= SimulatedFrets.Orange;

        // Whammy comes from ScaleToInt16: 0x00 is the negative end, 0xFF the positive end.
        var whammy = Math.Clamp((thumbRX + 32768.0) / 65535.0, 0, 1);
        // Tilt comes from ScaleToInt16_Positive: only the positive half of right stick Y is used.
        var tilt = Math.Clamp(thumbRY / 32767.0, 0, 1);
        var pickup = leftTrigger switch
        {
            < 13 => 0,
            < 52 => 1,
            < 103 => 2,
            < 154 => 3,
            < 205 => 4,
            _ => 5,
        };

        return new LiveControllerState(slot, true, packetNumber, frets, (buttons & LeftThumb) != 0,
            (buttons & DpadUp) != 0, (buttons & DpadDown) != 0, whammy, tilt, pickup,
            (buttons & MenuStart) != 0, (buttons & MenuBack) != 0,
            (buttons & DpadLeft) != 0, (buttons & DpadRight) != 0,
            false, "XInput virtual controller (RB4InstrumentMapper ViGEmBus guitar mode). Physical input is still unverified.");
    }
}
