using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class GhostMidiLabTests
{
    private static MidiProfile Lx25Profile() => new()
    {
        Id = "lx25",
        DeviceNameContains = "LX25",
        Mappings =
        {
            new MidiMapping
            {
                Source = GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 60),
                Action = PerformanceAction.Fret1,
            },
        },
    };

    [Fact]
    public void Discovery_connects_reconnects_and_releases_missing_devices()
    {
        var engine = new MidiPerformanceEngine();
        engine.AddProfile(Lx25Profile());
        var bus = new SimulatedMidiDeviceBus();
        bus.Attach("lx25-a", "Nektar Impact LX25+", "Nektar", isVirtual: true);
        var discovery = new MidiDeviceDiscovery(engine, bus);

        var first = discovery.Refresh();
        Assert.True(first.IsSimulated);
        Assert.Contains("Simulated", first.Note);
        Assert.Equal("lx25-a", Assert.Single(first.Connected));
        Assert.Equal("lx25", engine.ActiveProfile("lx25-a")?.Id);
        Assert.Single(engine.Process(new MidiEvent("lx25-a", 10, MidiMessageKind.NoteOn, 0, 60, 100)));

        Assert.True(bus.Detach("lx25-a"));
        var second = discovery.Refresh();
        Assert.Equal("lx25-a", Assert.Single(second.Disconnected));
        Assert.False(Assert.Single(second.Released).Pressed);
        Assert.Null(engine.Devices.Find("lx25-a"));

        Assert.True(bus.Attach("lx25-a", "Nektar Impact LX25+", "Nektar", isVirtual: true));
        var third = discovery.Refresh();
        Assert.Equal("lx25-a", Assert.Single(third.Connected));
        Assert.Equal("lx25", engine.ActiveProfile("lx25-a")?.Id);
        Assert.Single(engine.Process(new MidiEvent("lx25-a", 20, MidiMessageKind.NoteOn, 0, 60, 100)));
    }

    [Fact]
    public void Event_log_records_mapped_and_unmapped_messages_and_stays_bounded()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("virtual", "Virtual Pad", "", isVirtual: true);
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "virtual",
            Mappings =
            {
                new MidiMapping
                {
                    Source = GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 36),
                    Action = PerformanceAction.StrumDown,
                },
            },
        });
        var log = new MidiEventLog(capacity: 2, isSimulatedOnly: true);
        Assert.True(log.IsSimulatedOnly);

        Assert.Single(log.Process(engine, new MidiEvent("virtual", 1, MidiMessageKind.NoteOn, 0, 36, 100)));
        Assert.Equal(0, log.UnmappedMessages);
        Assert.Single(log.Process(engine, new MidiEvent("virtual", 2, MidiMessageKind.NoteOff, 0, 36, 0)));
        Assert.Empty(log.Process(engine, new MidiEvent("virtual", 3, MidiMessageKind.ControlChange, 0, 9, 64)));

        Assert.Equal(1, log.UnmappedMessages);
        Assert.Equal(3, log.TotalMessages);
        Assert.Equal(2, log.Recent.Count);
        Assert.Contains(log.Recent, e => e.EmittedEvents == 0 && e.Summary.Contains("No action"));
    }

    [Fact]
    public void Latency_probe_reports_a_software_estimate_in_milliseconds()
    {
        var probe = new MidiLatencyProbe();
        Assert.Equal(0, probe.Summary().Samples);
        Assert.True(probe.Summary().IsSoftwareEstimate);

        probe.Record(0, 50, 10_000);
        probe.Record(1000, 1150, 10_000);
        probe.Record(200, 100, 10_000);

        var summary = probe.Summary();
        Assert.Equal(2, summary.Samples);
        Assert.Equal(10, summary.AverageMs, 3);
        Assert.Equal(15, summary.MaxMs, 3);
        Assert.Contains("Software timing estimate", summary.Note);

        probe.Reset();
        Assert.Equal(0, probe.Summary().Samples);
    }

    [Fact]
    public void Five_and_six_fret_templates_validate_and_map_expected_actions()
    {
        var five = MidiProfileTemplates.FiveFret();
        Assert.Empty(MidiProfileCodec.Validate(five));
        Assert.Equal(17, five.Mappings.Count);
        Assert.Contains(five.Mappings, m => m.Source == GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 60)
            && m.Action == PerformanceAction.Fret1);
        Assert.DoesNotContain(five.Mappings, m => m.Action == PerformanceAction.Fret6);
        Assert.Contains(five.Name, "assumed");

        var six = MidiProfileTemplates.SixFret();
        Assert.Empty(MidiProfileCodec.Validate(six));
        Assert.Equal(18, six.Mappings.Count);
        Assert.Contains(six.Mappings, m => m.Source == GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 65)
            && m.Action == PerformanceAction.Fret6);
        Assert.Contains(six.Mappings, m => m.Action == PerformanceAction.Whammy && m.Source.StartsWith("pitchbend:", StringComparison.Ordinal));
    }
}
