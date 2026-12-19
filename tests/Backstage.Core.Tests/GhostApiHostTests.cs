using System.Net;
using Backstage.Core;
using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class GhostApiHostTests
{
    [Fact]
    public async Task State_requires_token_and_returns_metadata_only_clock()
    {
        var session = new GhostPerformanceSession(() => 0);
        session.SetSong("Synthetic Test Song", "Synthetic Artist", "Synthetic Charter", "0123456789abcdef0123456789abcdef");
        var tokenPath = Path.Combine(Path.GetTempPath(), "bs-ghost-" + Guid.NewGuid().ToString("N"), "token");
        await using var host = new GhostApiHost(session, tokenFilePath: tokenPath);
        host.Start();
        try
        {
            Assert.StartsWith("http://127.0.0.1:", host.BaseUrl);
            Assert.True(host.Port > 0);
            Assert.Equal(64, host.Token.Length);
            Assert.Equal(host.Token, File.ReadAllText(tokenPath));
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(tokenPath);
                Assert.False(mode.HasFlag(UnixFileMode.GroupRead) || mode.HasFlag(UnixFileMode.OtherRead));
            }

            using var client = new GhostApiClient(host.BaseUrl, host.Token);
            var state = await client.GetStateAsync();
            Assert.Equal("ghost/v1", state.Protocol);
            Assert.Equal("Synthetic Test Song", state.Song.Name);
            Assert.Equal(SyncQuality.Unavailable, state.Clock.Quality);
            Assert.Equal(SyncFallback.NoClock, state.Clock.Fallback);

            using var wrong = new GhostApiClient(host.BaseUrl, "not-the-token");
            await Assert.ThrowsAsync<HttpRequestException>(() => wrong.GetStateAsync());

            using var http = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, host.BaseUrl + "/ghost/v1/does-not-exist");
            request.Headers.Add("Authorization", "Bearer " + host.Token);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await host.StopAsync();
        }
        Assert.False(File.Exists(tokenPath));
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task Anchor_updates_clock_and_route_claim_mutes_other_players()
    {
        double now = 1000;
        var session = new GhostPerformanceSession(() => now);
        await using var host = new GhostApiHost(session);
        host.Start();
        try
        {
            using var client = new GhostApiClient(host.BaseUrl, host.Token);
            Assert.True(await client.AnchorAsync(1200, SyncSource.AudioCorrelation, 0.9, monotonicMs: now));
            var state = await client.GetStateAsync();
            Assert.Equal(SyncSource.AudioCorrelation, state.Clock.Source);
            Assert.Equal(SyncQuality.High, state.Clock.Quality);
            Assert.InRange(state.Clock.PositionMs, 1199, 1201);

            var first = await client.ClaimRouteAsync(new AudioRouteClaim(AudioOwner.CloneHero, "speakers", null, true, false, 0.4));
            Assert.Equal(AudioOwner.CloneHero, first.ActiveOwner);
            Assert.False(first.DuplicatePlaybackPrevented);

            var second = await client.ClaimRouteAsync(new AudioRouteClaim(AudioOwner.PocketRemix, "speakers", null, true, false, 0.4));
            Assert.Equal(AudioOwner.CloneHero, second.ActiveOwner);
            Assert.True(second.DuplicatePlaybackPrevented);
            Assert.Contains(AudioOwner.PocketRemix, second.MutedOwners);
            Assert.Contains("CloneHero", second.Note);

            Assert.False(await client.AnchorAsync(2000, SyncSource.Unavailable, 0.9));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Midi_intent_is_accepted_only_when_a_device_is_connected()
    {
        var session = new GhostPerformanceSession(() => 0);
        await using var host = new GhostApiHost(session);
        host.Start();
        try
        {
            using var client = new GhostApiClient(host.BaseUrl, host.Token);
            var rejected = await client.SendMidiIntentAsync(
                new GhostMidiIntent("ghost-api", PerformanceAction.StrumDown, true, 1, ControlDomain.LivePerformance));
            Assert.False(rejected.Accepted);
            Assert.Null(rejected.Event);
            Assert.Contains("No MIDI device", rejected.Reason);

            session.Midi.Devices.Connect("virtual-lx25", "Virtual Nektar Impact LX25+", "Nektar (simulated)", isVirtual: true);
            var accepted = await client.SendMidiIntentAsync(
                new GhostMidiIntent("ghost-api", PerformanceAction.StrumDown, true, 0.8, ControlDomain.CloneHero));
            Assert.True(accepted.Accepted);
            Assert.NotNull(accepted.Event);
            Assert.True(accepted.Event!.IsVirtual);
            Assert.Equal(PerformanceAction.StrumDown, accepted.Event.Action);
            Assert.Equal(ControlDomain.CloneHero, accepted.Event.Domain);
            Assert.Equal(0.8, accepted.Event.Value, 3);
            Assert.Equal("ghost-api", accepted.Event.Source);

            var wrongDevice = await client.SendMidiIntentAsync(
                new GhostMidiIntent("unknown-device", PerformanceAction.Fret1, true, 1, ControlDomain.LivePerformance));
            Assert.False(wrongDevice.Accepted);
            Assert.Contains("not connected", wrongDevice.Reason);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Event_stream_sends_initial_state_and_then_live_events()
    {
        var session = new GhostPerformanceSession(() => 0);
        await using var host = new GhostApiHost(session);
        host.Start();
        try
        {
            using var client = new GhostApiClient(host.BaseUrl, host.Token);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var events = client.ReadEventsAsync(cts.Token).GetAsyncEnumerator();
            Assert.True(await events.MoveNextAsync());
            Assert.Equal("state", events.Current.Type);
            Assert.Contains("ghost/v1", events.Current.Data);

            Assert.True(await client.AnchorAsync(500, SyncSource.ManualTap, 0.8, monotonicMs: 0));

            var gotClock = false;
            while (await events.MoveNextAsync())
            {
                if (events.Current.Type != "clock") continue;
                Assert.Contains("ManualTap", events.Current.Data);
                gotClock = true;
                break;
            }
            Assert.True(gotClock);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
