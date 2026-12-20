using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstage.Core.GhostPerformer;

public enum MidiMessageKind
{
    NoteOn,
    NoteOff,
    ControlChange,
    PitchBend,
    ProgramChange,
    Clock,
}

public enum PerformanceAction
{
    Fret1,
    Fret2,
    Fret3,
    Fret4,
    Fret5,
    Fret6,
    StrumUp,
    StrumDown,
    StarPower,
    Whammy,
    Tilt,
    Start,
    Select,
    Pause,
    Quickplay,
    Practice,
    RestartSong,
    DpadUp,
    DpadDown,
    DpadLeft,
    DpadRight,
    MenuBack,
}

/// <summary>Live performance controls and normal Clone Hero controls stay in separate domains.</summary>
public enum ControlDomain
{
    LivePerformance,
    CloneHero,
}

public static class GhostMidiKeys
{
    public static string ForMessage(MidiMessageKind kind, int channel, int data1)
    {
        var ch = Math.Clamp(channel, 0, 15);
        return kind switch
        {
            MidiMessageKind.NoteOn or MidiMessageKind.NoteOff => $"note:{ch}:{data1}",
            MidiMessageKind.ControlChange => $"cc:{ch}:{data1}",
            MidiMessageKind.PitchBend => $"pitchbend:{ch}",
            MidiMessageKind.ProgramChange => $"program:{ch}",
            _ => $"clock:{ch}",
        };
    }
}

public sealed record MidiEvent(
    string DeviceId,
    long TimestampTicks,
    MidiMessageKind Kind,
    int Channel,
    int Data1,
    int Data2)
{
    public string SourceKey => GhostMidiKeys.ForMessage(Kind, Channel, Data1);
}

public sealed record MidiActionEvent(
    string DeviceId,
    PerformanceAction Action,
    ControlDomain Domain,
    double Value,
    bool Pressed,
    bool IsContinuous,
    string Source,
    long TimestampTicks,
    bool IsVirtual);

public sealed class MidiMapping
{
    public string Source { get; set; } = "";
    public PerformanceAction Action { get; set; }
    public ControlDomain Domain { get; set; } = ControlDomain.LivePerformance;
    public double Min { get; set; }
    public double Max { get; set; } = 1;
    public double DeadZone { get; set; } = 0.02;
    public int VelocityThreshold { get; set; } = 1;
    public double Sensitivity { get; set; } = 1;
    public bool Invert { get; set; }
    public int Bank { get; set; }
    public string? ModifierSource { get; set; }
}

public sealed class MidiMacro
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public int Bank { get; set; }
    public string? ModifierSource { get; set; }
    public List<PerformanceAction> Actions { get; set; } = new();
}

public sealed class MidiProfile
{
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Default";
    public string? DeviceId { get; set; }
    public string? DeviceNameContains { get; set; }
    public int BankCount { get; set; } = 1;
    public List<MidiMapping> Mappings { get; set; } = new();
    public List<MidiMacro> Macros { get; set; } = new();
}

public static class MidiProfileCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(MidiProfile profile) => JsonSerializer.Serialize(profile, Options);

    public static MidiProfile Deserialize(string json)
    {
        try
        {
            var profile = JsonSerializer.Deserialize<MidiProfile>(json, Options)
                ?? throw new InvalidDataException("MIDI profile JSON is empty.");
            profile.Mappings ??= new List<MidiMapping>();
            profile.Macros ??= new List<MidiMacro>();
            foreach (var mapping in profile.Mappings) mapping.ModifierSource = NullIfWhiteSpace(mapping.ModifierSource);
            foreach (var macro in profile.Macros)
            {
                macro.ModifierSource = NullIfWhiteSpace(macro.ModifierSource);
                macro.Actions ??= new List<PerformanceAction>();
            }
            return profile;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("MIDI profile JSON is invalid: " + ex.Message, ex);
        }
    }

    /// <summary>Returns every problem in a profile; an empty list means it can be imported.</summary>
    public static IReadOnlyList<string> Validate(MidiProfile profile)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.Id)) problems.Add("Profile id is required.");
        if (profile.BankCount < 1 || profile.BankCount > 8) problems.Add("Bank count must be between 1 and 8.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < profile.Mappings.Count; i++)
        {
            var m = profile.Mappings[i];
            var label = $"Mapping {i + 1}";
            if (string.IsNullOrWhiteSpace(m.Source)) problems.Add(label + ": source is required.");
            if (m.Bank < 0 || m.Bank >= profile.BankCount) problems.Add(label + ": bank is outside the profile bank count.");
            if (!double.IsFinite(m.Min) || !double.IsFinite(m.Max) || m.Min < 0 || m.Max > 1 || m.Min >= m.Max)
                problems.Add(label + ": Min and Max must be finite, in 0..1, and Min must be smaller than Max.");
            if (!double.IsFinite(m.DeadZone) || m.DeadZone < 0 || m.DeadZone > 0.45)
                problems.Add(label + ": dead zone must be between 0 and 0.45.");
            if (m.VelocityThreshold < 0 || m.VelocityThreshold > 127)
                problems.Add(label + ": velocity threshold must be between 0 and 127.");
            if (!double.IsFinite(m.Sensitivity) || m.Sensitivity <= 0 || m.Sensitivity > 4)
                problems.Add(label + ": sensitivity must be greater than 0 and at most 4.");
            var key = $"{m.Bank}|{m.ModifierSource ?? ""}|{m.Source}|{m.Action}|{m.Domain}";
            if (string.IsNullOrWhiteSpace(m.Source) || !seen.Add(key)) problems.Add(label + ": duplicate mapping for the same source, bank, modifier and action.");
        }

        var seenMacros = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < profile.Macros.Count; i++)
        {
            var macro = profile.Macros[i];
            var label = $"Macro {i + 1}";
            if (string.IsNullOrWhiteSpace(macro.Id)) problems.Add(label + ": id is required.");
            if (string.IsNullOrWhiteSpace(macro.Source)) problems.Add(label + ": source is required.");
            if (macro.Bank < 0 || macro.Bank >= profile.BankCount) problems.Add(label + ": bank is outside the profile bank count.");
            if (macro.Actions.Count == 0) problems.Add(label + ": at least one action is required.");
            if (!seenMacros.Add($"{macro.Bank}|{macro.ModifierSource ?? ""}|{macro.Source}")) problems.Add(label + ": duplicate macro for the same source, bank and modifier.");
        }
        return problems;
    }

    private static string? NullIfWhiteSpace(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

public sealed class MidiDeviceInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public bool IsVirtual { get; init; }
    public bool IsConnected { get; internal set; }
}

/// <summary>Tracks any number of simultaneous inputs and remembers the profile last used by each device.</summary>
public sealed class MidiDeviceRegistry
{
    private readonly Dictionary<string, MidiDeviceInfo> _connected = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _assignedProfile = new(StringComparer.Ordinal);

    public bool Connect(string id, string name, string manufacturer = "", bool isVirtual = false)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        _connected[id] = new MidiDeviceInfo
        {
            Id = id,
            Name = name ?? "",
            Manufacturer = manufacturer ?? "",
            IsVirtual = isVirtual,
            IsConnected = true,
        };
        return true;
    }

    public bool Disconnect(string id) => _connected.Remove(id);

    public MidiDeviceInfo? Find(string id) => _connected.TryGetValue(id, out var info) ? info : null;

    public IReadOnlyList<MidiDeviceInfo> Connected =>
        _connected.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToList();

    public void AssignProfile(string deviceId, string profileId)
    {
        if (!string.IsNullOrWhiteSpace(deviceId) && !string.IsNullOrWhiteSpace(profileId))
            _assignedProfile[deviceId] = profileId;
    }

    public string? AssignedProfile(string deviceId) =>
        _assignedProfile.TryGetValue(deviceId, out var profileId) ? profileId : null;
}

/// <summary>
/// Routes MIDI messages for several devices at once. It handles notes, CC, pitch bend, banks,
/// macros, modifiers, MIDI Learn and stuck-note cleanup. A Clone Hero mapping is tagged with
/// <see cref="ControlDomain.CloneHero"/> so callers can send it to a separate sink.
/// </summary>
public sealed class MidiPerformanceEngine
{
    private readonly MidiDeviceRegistry _devices;
    private readonly List<MidiProfile> _profiles = new();
    private readonly Dictionary<string, int> _activeBank = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _profileByDevice = new(StringComparer.Ordinal);
    private readonly HashSet<string> _activeNotes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MidiActionEvent> _pressed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _lastContinuous = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastTimestamp = new(StringComparer.Ordinal);

    public MidiPerformanceEngine(MidiDeviceRegistry? devices = null) =>
        _devices = devices ?? new MidiDeviceRegistry();

    public MidiDeviceRegistry Devices => _devices;

    public IReadOnlyList<MidiProfile> Profiles => _profiles;

    public void AddProfile(MidiProfile profile)
    {
        var problems = MidiProfileCodec.Validate(profile);
        if (problems.Count > 0) throw new InvalidDataException(string.Join(" ", problems));
        _profiles.RemoveAll(p => string.Equals(p.Id, profile.Id, StringComparison.Ordinal));
        _profiles.Add(profile);
    }

    public bool RemoveProfile(string profileId)
    {
        if (_profiles.All(p => !string.Equals(p.Id, profileId, StringComparison.Ordinal))) return false;
        _profiles.RemoveAll(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        return true;
    }

    public bool SetProfile(string deviceId, string profileId)
    {
        if (_profiles.All(p => !string.Equals(p.Id, profileId, StringComparison.Ordinal))) return false;
        _profileByDevice[deviceId] = profileId;
        _devices.AssignProfile(deviceId, profileId);
        return true;
    }

    public MidiProfile? ActiveProfile(string deviceId)
    {
        var device = _devices.Find(deviceId);
        return device is null ? null : ResolveProfile(device);
    }

    public void SetBank(string deviceId, int bank, MidiProfile profile)
    {
        var max = Math.Max(0, profile.BankCount - 1);
        _activeBank[deviceId] = Math.Clamp(bank, 0, max);
    }

    public int ActiveBank(string deviceId) => _activeBank.TryGetValue(deviceId, out var bank) ? bank : 0;

    public IReadOnlyList<MidiActionEvent> Process(MidiEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var events = new List<MidiActionEvent>();
        var device = _devices.Find(message.DeviceId);
        if (device is null) return events;
        var profile = ResolveProfile(device);
        if (profile is null) return events;

        _lastTimestamp[message.DeviceId] = message.TimestampTicks;
        var bank = ActiveBank(message.DeviceId);
        if (bank >= profile.BankCount) bank = 0;

        if (message.Kind == MidiMessageKind.ProgramChange)
        {
            _activeBank[message.DeviceId] = Math.Clamp(message.Data1, 0, Math.Max(0, profile.BankCount - 1));
            return events;
        }

        var source = message.SourceKey;
        var activeKey = message.DeviceId + "|" + source;

        if (message.Kind == MidiMessageKind.NoteOn && message.Data2 > 0)
        {
            var wasActive = _activeNotes.Contains(activeKey);
            _activeNotes.Add(activeKey);
            if (wasActive) return events;
            EmitPresses(events, message, device, profile, bank, source, message.Data2 / 127.0);
            return events;
        }

        if (message.Kind == MidiMessageKind.NoteOff || (message.Kind == MidiMessageKind.NoteOn && message.Data2 == 0))
        {
            var wasActive = _activeNotes.Remove(activeKey);
            if (!wasActive) return events;
            EmitReleases(events, message.DeviceId, source, message.TimestampTicks);
            return events;
        }

        if (message.Kind == MidiMessageKind.ControlChange)
        {
            EmitContinuous(events, message, device, profile, bank, source, message.Data2 / 127.0);
            return events;
        }

        if (message.Kind == MidiMessageKind.PitchBend)
        {
            var raw = message.Data2 < 0
                ? Math.Clamp(message.Data1, 0, 127) / 127.0
                : Math.Clamp((message.Data2 << 7) | Math.Clamp(message.Data1, 0, 127), 0, 16383) / 16383.0;
            EmitContinuous(events, message, device, profile, bank, source, raw);
        }

        return events;
    }

    /// <summary>Releases every held action for a device, then forgets it as a connected input.</summary>
    public IReadOnlyList<MidiActionEvent> Disconnect(string deviceId)
    {
        var events = new List<MidiActionEvent>();
        var prefix = deviceId + "|";
        var timestamp = _lastTimestamp.TryGetValue(deviceId, out var last) ? last : 0;

        foreach (var key in _pressed.Where(p => p.Value.DeviceId == deviceId).Select(p => p.Key).ToList())
        {
            var pressed = _pressed[key];
            _pressed.Remove(key);
            events.Add(new MidiActionEvent(pressed.DeviceId, pressed.Action, pressed.Domain, 0, false, false,
                pressed.Source, timestamp, pressed.IsVirtual));
        }
        _activeNotes.RemoveWhere(k => k.StartsWith(prefix, StringComparison.Ordinal));
        foreach (var key in _lastContinuous.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _lastContinuous.Remove(key);
        _lastTimestamp.Remove(deviceId);
        _activeBank.Remove(deviceId);
        _devices.Disconnect(deviceId);
        return events;
    }

    public IReadOnlyList<MidiActionEvent> DisconnectAll()
    {
        var events = new List<MidiActionEvent>();
        foreach (var device in _devices.Connected) events.AddRange(Disconnect(device.Id));
        return events;
    }

    private MidiProfile? ResolveProfile(MidiDeviceInfo device)
    {
        if (_profileByDevice.TryGetValue(device.Id, out var assigned))
        {
            var found = _profiles.FirstOrDefault(p => string.Equals(p.Id, assigned, StringComparison.Ordinal));
            if (found is not null) return found;
        }
        if (_devices.AssignedProfile(device.Id) is { } remembered)
        {
            var found = _profiles.FirstOrDefault(p => string.Equals(p.Id, remembered, StringComparison.Ordinal));
            if (found is not null)
            {
                _profileByDevice[device.Id] = found.Id;
                return found;
            }
        }

        var byId = _profiles.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.DeviceId)
            && string.Equals(p.DeviceId, device.Id, StringComparison.Ordinal));
        if (byId is not null) return Remember(device.Id, byId);

        var byName = _profiles.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.DeviceNameContains)
            && device.Name.Contains(p.DeviceNameContains!, StringComparison.OrdinalIgnoreCase));
        if (byName is not null) return Remember(device.Id, byName);

        return _profiles.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.DeviceId) && string.IsNullOrWhiteSpace(p.DeviceNameContains))
            ?? _profiles.FirstOrDefault(p => string.Equals(p.Id, "default", StringComparison.OrdinalIgnoreCase));
    }

    private MidiProfile Remember(string deviceId, MidiProfile profile)
    {
        _profileByDevice[deviceId] = profile.Id;
        return profile;
    }

    private void EmitPresses(List<MidiActionEvent> events, MidiEvent message, MidiDeviceInfo device,
        MidiProfile profile, int bank, string source, double raw)
    {
        foreach (var mapping in profile.Mappings)
        {
            if (mapping.Bank != bank || !string.Equals(mapping.Source, source, StringComparison.Ordinal)) continue;
            if (!ModifierHeld(message.DeviceId, mapping.ModifierSource)) continue;
            if (message.Kind == MidiMessageKind.NoteOn && message.Data2 < Math.Clamp(mapping.VelocityThreshold, 0, 127)) continue;
            // Momentary presses honour the velocity threshold, not the axis dead zone: without
            // this, a soft velocity 1–2 press (raw <= dead zone) was dropped entirely and the
            // note never played or released. Dead zones stay on axes (CC and pitch bend).
            var value = ScalePress(raw, mapping);
            if (value <= 0.0001) continue;
            var pressed = new MidiActionEvent(message.DeviceId, mapping.Action, mapping.Domain, value, true,
                false, source, message.TimestampTicks, device.IsVirtual);
            _pressed[PressKey(message.DeviceId, source, mapping.Action, mapping.Domain)] = pressed;
            events.Add(pressed);
        }
        foreach (var macro in profile.Macros)
        {
            if (macro.Bank != bank || !string.Equals(macro.Source, source, StringComparison.Ordinal)) continue;
            if (!ModifierHeld(message.DeviceId, macro.ModifierSource)) continue;
            foreach (var action in macro.Actions)
            {
                var pressed = new MidiActionEvent(message.DeviceId, action, ControlDomain.LivePerformance, 1, true,
                    false, source, message.TimestampTicks, device.IsVirtual);
                _pressed[PressKey(message.DeviceId, source, action, ControlDomain.LivePerformance)] = pressed;
                events.Add(pressed);
            }
        }
    }

    private void EmitContinuous(List<MidiActionEvent> events, MidiEvent message, MidiDeviceInfo device,
        MidiProfile profile, int bank, string source, double raw)
    {
        foreach (var mapping in profile.Mappings)
        {
            if (mapping.Bank != bank || !string.Equals(mapping.Source, source, StringComparison.Ordinal)) continue;
            if (!ModifierHeld(message.DeviceId, mapping.ModifierSource)) continue;
            var value = Scale(raw, mapping);
            var key = message.DeviceId + "|" + source + "|" + mapping.Action + "|" + mapping.Domain;
            var last = _lastContinuous.TryGetValue(key, out var recorded) ? recorded : 0;
            if (Math.Abs(last - value) < 0.0001) continue;
            _lastContinuous[key] = value;
            events.Add(new MidiActionEvent(message.DeviceId, mapping.Action, mapping.Domain, value, value > 0.0001,
                true, source, message.TimestampTicks, device.IsVirtual));
        }
    }

    private void EmitReleases(List<MidiActionEvent> events, string deviceId, string source, long timestamp)
    {
        var keys = _pressed
            .Where(p => string.Equals(p.Value.DeviceId, deviceId, StringComparison.Ordinal)
                && string.Equals(p.Value.Source, source, StringComparison.Ordinal))
            .Select(p => p.Key)
            .ToList();
        foreach (var key in keys)
        {
            var pressed = _pressed[key];
            _pressed.Remove(key);
            events.Add(new MidiActionEvent(pressed.DeviceId, pressed.Action, pressed.Domain, 0, false, false,
                pressed.Source, timestamp, pressed.IsVirtual));
        }
    }

    private static string PressKey(string deviceId, string source, PerformanceAction action, ControlDomain domain) =>
        deviceId + "|" + source + "|" + action + "|" + domain;

    private bool ModifierHeld(string deviceId, string? modifierSource) =>
        string.IsNullOrWhiteSpace(modifierSource)
        || _activeNotes.Contains(deviceId + "|" + modifierSource);

    private static double Scale(double raw, MidiMapping mapping)
    {
        var value = Math.Clamp(raw, 0, 1);
        if (mapping.Invert) value = 1 - value;
        var deadZone = Math.Clamp(mapping.DeadZone, 0, 0.45);
        if (value <= deadZone) value = 0;
        else if (value >= 1 - deadZone) value = 1;
        else value = (value - deadZone) / (1 - 2 * deadZone);
        return ScalePress(value, mapping);
    }

    /// <summary>Scales an already dead-zoned axis value or a momentary press value (no dead zone).</summary>
    private static double ScalePress(double raw, MidiMapping mapping)
    {
        var value = Math.Clamp(raw, 0, 1);
        if (mapping.Invert) value = 1 - value;
        value = Math.Clamp(value * (double.IsFinite(mapping.Sensitivity) ? mapping.Sensitivity : 1), 0, 1);
        var min = Math.Clamp(mapping.Min, 0, 1);
        var max = Math.Clamp(mapping.Max, 0, 1);
        if (min >= max) return value;
        return Math.Clamp(min + value * (max - min), 0, 1);
    }
}

/// <summary>Arms one action and turns the next note or CC from any (or a chosen) device into a mapping.</summary>
public sealed class MidiLearnSession
{
    public PerformanceAction? ArmedAction { get; private set; }
    public string? ArmedDeviceId { get; private set; }
    public bool IsArmed => ArmedAction is not null;

    public void Arm(PerformanceAction action, string? deviceId = null)
    {
        ArmedAction = action;
        ArmedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
    }

    public void Cancel()
    {
        ArmedAction = null;
        ArmedDeviceId = null;
    }

    public bool TryLearn(MidiEvent message, out MidiMapping? mapping)
    {
        mapping = null;
        if (ArmedAction is null) return false;
        if (ArmedDeviceId is not null && !string.Equals(ArmedDeviceId, message.DeviceId, StringComparison.Ordinal)) return false;
        if (message.Kind is not (MidiMessageKind.NoteOn or MidiMessageKind.ControlChange)) return false;
        if (message.Kind == MidiMessageKind.NoteOn && message.Data2 == 0) return false;

        mapping = new MidiMapping
        {
            Source = message.SourceKey,
            Action = ArmedAction.Value,
            Domain = ControlDomain.LivePerformance,
            VelocityThreshold = 1,
        };
        ArmedAction = null;
        ArmedDeviceId = null;
        return true;
    }
}

/// <summary>Output-only MIDI clock preview. It is timer-based, not sample-accurate.</summary>
public sealed class GhostMidiClock
{
    public const int PulsesPerQuarterNote = 24;

    public double Bpm { get; private set; } = 120;
    public bool IsRunning { get; private set; }
    public bool IsTimerBased => true;

    public void Start(double bpm)
    {
        if (!double.IsFinite(bpm) || bpm <= 0) return;
        Bpm = Math.Clamp(bpm, 20, 300);
        IsRunning = true;
    }

    public void Stop() => IsRunning = false;

    public TimeSpan TickInterval => TimeSpan.FromSeconds(60.0 / (Bpm * PulsesPerQuarterNote));

    public int TicksFor(TimeSpan elapsed) =>
        elapsed <= TimeSpan.Zero ? 0 : (int)Math.Floor(elapsed.TotalSeconds / TickInterval.TotalSeconds);
}
