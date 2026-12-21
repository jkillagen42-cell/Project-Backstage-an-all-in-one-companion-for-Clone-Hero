using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class MidiReconnectWatchTests
{
    [Fact]
    public void Device_disconnect_and_return_produce_one_reconnect_cycle()
    {
        var watch = new MidiReconnectWatch("Nektar Impact LX25+");
        Assert.Equal(MidiLinkState.Connected, watch.State);
        Assert.True(watch.IsConnected);

        Assert.Equal(MidiLinkState.WaitingForReconnect, watch.Update(new[] { "Some other device" }));
        Assert.Equal(1, watch.DisconnectCount);
        Assert.False(watch.IsConnected);
        Assert.False(watch.NeedsReopen);

        Assert.Equal(MidiLinkState.WaitingForReconnect, watch.Update(Array.Empty<string>()));

        Assert.Equal(MidiLinkState.Reconnecting, watch.Update(new[] { "nektar impact lx25+ " }));
        Assert.True(watch.NeedsReopen);
        Assert.False(watch.IsConnected);
        Assert.True(watch.MarkReconnected());
        Assert.Equal(MidiLinkState.Reconnected, watch.State);
        Assert.Equal(1, watch.ReconnectCount);
        Assert.False(watch.NeedsReopen);

        // While present again, polling keeps the reconnected state.
        Assert.Equal(MidiLinkState.Reconnected, watch.Update(true));
        Assert.Equal(1, watch.ReconnectCount);

        // A second unplug returns to waiting and counts a second disconnect.
        Assert.Equal(MidiLinkState.WaitingForReconnect, watch.Update(false));
        Assert.Equal(2, watch.DisconnectCount);
        Assert.Equal(MidiLinkState.Reconnecting, watch.Update(true));
        Assert.True(watch.MarkReconnected());
        Assert.Equal(2, watch.ReconnectCount);
    }

    [Fact]
    public void Mark_reconnected_is_ignored_when_no_reopen_is_pending()
    {
        var watch = new MidiReconnectWatch("Device A");
        Assert.False(watch.MarkReconnected());
        Assert.Equal(MidiLinkState.Connected, watch.State);
        Assert.Equal(0, watch.ReconnectCount);

        watch.Update(false);
        Assert.False(watch.MarkReconnected()); // still absent, not present again
        Assert.Equal(MidiLinkState.WaitingForReconnect, watch.State);
        Assert.Equal(0, watch.ReconnectCount);
    }
}

public class AudioCaptureCoreTests
{
    [Fact]
    public void Level_meter_reports_peak_and_rms()
    {
        var levels = AudioLevelMeter.Measure(new[] { 0.5f, -0.5f, 0.25f, -0.25f });
        Assert.Equal(0.5, levels.Peak, 6);
        Assert.Equal(Math.Sqrt((0.25 + 0.25 + 0.0625 + 0.0625) / 4), levels.Rms, 6);
        Assert.Equal(4, levels.Frames);
        Assert.Equal(0, AudioLevelMeter.Measure(ReadOnlySpan<float>.Empty).Frames);
    }

    [Fact]
    public void Downmix_averages_interleaved_channels()
    {
        var mono = AudioLevelMeter.Downmix(new[] { 1.0f, 0f, -1.0f, -1.0f }, 2);
        Assert.Equal(new[] { 0.5f, -1.0f }, mono);
        Assert.Equal(new[] { 0.1f, 0.2f }, AudioLevelMeter.Downmix(new[] { 0.1f, 0.2f }, 1));
    }

    [Fact]
    public void Pulse_monitor_sources_are_parsed_from_short_listing()
    {
        const string listing =
            "0\talsa_output.pci-0000_00_1f.3.analog-stereo\tPipeWire\ts32le 2ch 48000Hz\tRUNNING\n" +
            "1\talsa_output.pci-0000_00_1f.3.analog-stereo.monitor\tPipeWire\tfloat32le 2ch 48000Hz\tIDLE\n" +
            "2\talsa_input.pci-0000_00_1f.3.analog-stereo\tPipeWire\ts32le 2ch 48000Hz\tSUSPENDED\n" +
            "3\tbluez_output.monitor\tmodule-x\tfloat32le 1ch 48000Hz\tSUSPENDED\n";
        var sources = PulseAudioParsing.ParseMonitorSources(listing);

        Assert.Equal(2, sources.Count);
        Assert.Equal("alsa_output.pci-0000_00_1f.3.analog-stereo.monitor", sources[0].Name);
        Assert.Equal("IDLE", sources[0].State);
        Assert.Equal("bluez_output.monitor", sources[1].Name);
        Assert.Equal("SUSPENDED", sources[1].State);
    }

    [Fact]
    public void Pulse_parser_handles_older_five_column_rows_and_garbage()
    {
        const string listing =
            "0\talsa_output.hdmi-stereo.monitor\tmodule-alsa-card.c\tfloat32le 2ch 48000Hz\tSUSPENDED\n" +
            "not a row\n\n" +
            "1\talsa_input.mic\tmodule-x\tfloat32le 1ch 44100Hz\tSUSPENDED\n";
        var sources = PulseAudioParsing.ParseMonitorSources(listing);
        Assert.Single(sources);
        Assert.Equal("alsa_output.hdmi-stereo.monitor", sources[0].Name);
        Assert.Equal("SUSPENDED", sources[0].State);
        Assert.Empty(PulseAudioParsing.ParseMonitorSources(""));
    }

    [Fact]
    public void Default_monitor_prefers_the_default_sink_and_falls_back_to_first()
    {
        var sources = new[]
        {
            new PulseAudioParsing.MonitorSource("bluez_output.monitor", "SUSPENDED"),
            new PulseAudioParsing.MonitorSource("alsa_output.analog.monitor", "RUNNING"),
        };
        Assert.Equal("alsa_output.analog.monitor", PulseAudioParsing.PickDefaultMonitor(sources, "alsa_output.analog")!.Name);
        Assert.Equal("bluez_output.monitor", PulseAudioParsing.PickDefaultMonitor(sources, "missing_sink")!.Name);
        Assert.Equal("bluez_output.monitor", PulseAudioParsing.PickDefaultMonitor(sources, null)!.Name);
        Assert.Null(PulseAudioParsing.PickDefaultMonitor(Array.Empty<PulseAudioParsing.MonitorSource>(), "x"));
    }

    [Fact]
    public async Task Simulated_source_is_labelled_simulated_and_stops_after_its_block_limit()
    {
        await using var source = new SimulatedAudioCaptureSource(sampleRate: 8000, channels: 1, blockFrames: 400,
            realtime: false, maxBlocks: 10);
        Assert.True(source.Info.IsSimulated);
        Assert.Contains("simulated", source.Info.Id);

        var counter = new AudioOnsetCounter();
        int blocks = 0, onsets = 0;
        double peak = 0;
        await source.StartAsync();
        while (true)
        {
            var block = await source.ReadAsync();
            if (block is null) break;
            blocks++;
            onsets += counter.Observe(block);
            peak = Math.Max(peak, AudioLevelMeter.Measure(block.Samples).Peak);
        }

        Assert.Equal(10, blocks);
        Assert.Equal(2, onsets); // bursts on blocks 5 and 10
        Assert.InRange(peak, 0.25, 0.31);
        Assert.False(source.IsRunning);
        await source.StopAsync();
    }

    [Fact]
    public async Task Simulated_source_can_be_stopped_while_running()
    {
        await using var source = new SimulatedAudioCaptureSource(sampleRate: 8000, channels: 1, blockFrames: 400,
            realtime: true, delayMs: 5);
        await source.StartAsync();
        var first = await source.ReadAsync();
        Assert.NotNull(first);
        Assert.True(source.IsRunning);
        await source.StopAsync();
        Assert.False(source.IsRunning);
        await source.DisposeAsync();
    }

    [Fact]
    public async Task Unavailable_source_explains_itself_and_cannot_start()
    {
        await using var source = new UnavailableAudioCaptureSource("test", "No adapter on this platform.");
        Assert.False(source.Info.IsLoopback);
        await Assert.ThrowsAsync<NotSupportedException>(() => source.StartAsync());
        Assert.Null(await source.ReadAsync());
    }
}
