using System.Text.Json;

namespace Backstage.Core.GhostPerformer;

public sealed record SimulatedMidiDevice(string Id, string Name, string Manufacturer, bool IsVirtual);

/// <summary>Software-only stand-in for Windows MIDI device enumeration. No driver or real device is touched.</summary>
public sealed class SimulatedMidiDeviceBus
{
    private readonly List<SimulatedMidiDevice> _devices = new();

    public bool Attach(string id, string name, string manufacturer = "", bool isVirtual = true)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        _devices.RemoveAll(d => string.Equals(d.Id, id, StringComparison.Ordinal));
        _devices.Add(new SimulatedMidiDevice(id, name ?? "", manufacturer ?? "", isVirtual));
        return true;
    }

    public bool Detach(string id) =>
        _devices.RemoveAll(d => string.Equals(d.Id, id, StringComparison.Ordinal)) > 0;

    public IReadOnlyList<SimulatedMidiDevice> Present() => _devices.ToList();
}

public sealed record MidiDiscoveryResult(
    IReadOnlyList<string> Connected,
    IReadOnlyList<string> Disconnected,
    IReadOnlyList<MidiActionEvent> Released,
    bool IsSimulated,
    string Note);

/// <summary>
/// Software discovery over a simulated MIDI bus. It connects newly present devices, releases and
/// removes missing devices, and lets the engine restore the remembered profile on reconnect.
/// It never claims a real MIDI driver, Nektar Impact LX25+ or Clone Hero input was tested.
/// </summary>
public sealed class MidiDeviceDiscovery
{
    private readonly MidiPerformanceEngine _engine;
    private readonly SimulatedMidiDeviceBus _bus;

    public MidiDeviceDiscovery(MidiPerformanceEngine engine, SimulatedMidiDeviceBus bus)
    {
        _engine = engine;
        _bus = bus;
    }

    public bool IsSimulated => true;

    public MidiDiscoveryResult Refresh()
    {
        var connected = new List<string>();
        var disconnected = new List<string>();
        var released = new List<MidiActionEvent>();
        var present = _bus.Present();

        foreach (var device in present)
        {
            if (_engine.Devices.Find(device.Id) is not null) continue;
            if (_engine.Devices.Connect(device.Id, device.Name, device.Manufacturer, device.IsVirtual))
                connected.Add(device.Id);
        }

        foreach (var existing in _engine.Devices.Connected.ToList())
        {
            if (present.Any(d => string.Equals(d.Id, existing.Id, StringComparison.Ordinal))) continue;
            released.AddRange(_engine.Disconnect(existing.Id));
            disconnected.Add(existing.Id);
        }

        return new MidiDiscoveryResult(connected, disconnected, released, true,
            "Simulated MIDI discovery only; no physical MIDI driver or device was used.");
    }
}

public sealed record MidiDiagnosticEntry(
    long TimestampTicks,
    string DeviceId,
    string SourceKey,
    int EmittedEvents,
    string Summary);

/// <summary>Bounded live event log for MIDI diagnostics. Events are simulated or received, never uploaded.</summary>
public sealed class MidiEventLog
{
    private readonly int _capacity;
    private readonly Queue<MidiDiagnosticEntry> _entries = new();

    public MidiEventLog(int capacity = 100, bool isSimulatedOnly = false)
    {
        _capacity = Math.Max(1, capacity);
        IsSimulatedOnly = isSimulatedOnly;
    }

    public int UnmappedMessages { get; private set; }

    public int TotalMessages { get; private set; }

    public bool IsSimulatedOnly { get; }

    public IReadOnlyList<MidiActionEvent> Process(MidiPerformanceEngine engine, MidiEvent message)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(message);
        var events = engine.Process(message);
        TotalMessages++;
        if (events.Count == 0) UnmappedMessages++;
        Record(message, events);
        return events;
    }

    public void Record(MidiEvent message, IReadOnlyList<MidiActionEvent> events)
    {
        var summary = events.Count == 0
            ? $"No action for {message.SourceKey}."
            : $"{events.Count} event(s): {string.Join(", ", events.Select(e => e.Action + (e.Pressed ? " on" : " off")))}";
        Add(new MidiDiagnosticEntry(message.TimestampTicks, message.DeviceId, message.SourceKey, events.Count, summary));
    }

    public IReadOnlyList<MidiDiagnosticEntry> Recent => _entries.ToList();

    private void Add(MidiDiagnosticEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > _capacity) _entries.Dequeue();
    }
}

public sealed record MidiLatencyResult(int Samples, double AverageMs, double MaxMs, bool IsSoftwareEstimate, string Note);

/// <summary>
/// Software timing estimate for synthetic MIDI events. It measures the time between a simulated
/// send timestamp and processing, not MIDI driver, USB or physical device latency.
/// </summary>
public sealed class MidiLatencyProbe
{
    private readonly List<double> _latencyMs = new();

    public void Record(long sentTimestampTicks, long processedTimestampTicks, long ticksPerSecond)
    {
        if (ticksPerSecond <= 0) return;
        var ms = (processedTimestampTicks - sentTimestampTicks) * 1000.0 / ticksPerSecond;
        if (double.IsFinite(ms) && ms >= 0) _latencyMs.Add(ms);
    }

    public MidiLatencyResult Summary()
    {
        if (_latencyMs.Count == 0)
            return new MidiLatencyResult(0, 0, 0, true,
                "No synthetic MIDI latency samples yet. Physical MIDI driver and device latency are unverified.");
        return new MidiLatencyResult(_latencyMs.Count, _latencyMs.Average(), _latencyMs.Max(), true,
            "Software timing estimate only; it does not measure MIDI driver, USB or physical device latency.");
    }

    public void Reset() => _latencyMs.Clear();
}

/// <summary>Assumed five-fret and six-fret Clone Hero templates for virtual device qualification.</summary>
public static class MidiProfileTemplates
{
    public const string AssumedNote =
        "Assumed virtual template. Verify every mapping in Clone Hero's input viewer with a physical Nektar Impact LX25+ before relying on it.";

    public static MidiProfile FiveFret(string id = "virtual-five-fret", string? deviceNameContains = "LX25") =>
        Build(id, deviceNameContains, sixFret: false);

    public static MidiProfile SixFret(string id = "virtual-six-fret", string? deviceNameContains = "LX25") =>
        Build(id, deviceNameContains, sixFret: true);

    private static MidiProfile Build(string id, string? deviceNameContains, bool sixFret)
    {
        var profile = new MidiProfile
        {
            Id = id,
            Name = (sixFret ? "Six" : "Five") + "-fret virtual template (assumed)",
            DeviceNameContains = deviceNameContains,
            Mappings =
            {
                Note(60, PerformanceAction.Fret1),
                Note(61, PerformanceAction.Fret2),
                Note(62, PerformanceAction.Fret3),
                Note(63, PerformanceAction.Fret4),
                Note(64, PerformanceAction.Fret5),
                Note(70, PerformanceAction.StrumUp),
                Note(71, PerformanceAction.StrumDown),
                Note(72, PerformanceAction.StarPower),
                Note(73, PerformanceAction.Tilt),
                Note(74, PerformanceAction.Start),
                Note(75, PerformanceAction.Select),
                Note(76, PerformanceAction.Pause),
                Note(77, PerformanceAction.Practice),
                Note(78, PerformanceAction.RestartSong),
                Note(79, PerformanceAction.MenuBack),
                Control(1, PerformanceAction.Whammy),
                new MidiMapping
                {
                    Source = GhostMidiKeys.ForMessage(MidiMessageKind.PitchBend, 0, 0),
                    Action = PerformanceAction.Whammy,
                    DeadZone = 0.05,
                },
            },
        };
        if (sixFret) profile.Mappings.Add(Note(65, PerformanceAction.Fret6));
        return profile;
    }

    private static MidiMapping Note(int note, PerformanceAction action) => new()
    {
        Source = GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, note),
        Action = action,
    };

    private static MidiMapping Control(int controller, PerformanceAction action) => new()
    {
        Source = GhostMidiKeys.ForMessage(MidiMessageKind.ControlChange, 0, controller),
        Action = action,
        DeadZone = 0.05,
    };
}
