using System.Text.Json;
using Backstage.Core.GhostPerformer;
using Xunit;

namespace Backstage.Core.Tests;

public class GhostPerformanceClockTests
{
    [Fact]
    public void Fresh_audio_anchor_is_extrapolated_and_expires_into_a_labelled_fallback()
    {
        double now = 0;
        var clock = new GhostPerformanceClock(() => now);
        Assert.False(clock.HasAnchor);
        var empty = clock.Get();
        Assert.Equal(SyncQuality.Unavailable, empty.Quality);
        Assert.Equal(SyncFallback.NoClock, empty.Fallback);

        Assert.True(clock.Anchor(1000, SyncSource.AudioCorrelation, 0.9, now));
        now = 100;
        var fresh = clock.Get();
        Assert.Equal(1100.0, fresh.PositionMs, 3);
        Assert.Equal(SyncQuality.High, fresh.Quality);
        Assert.Equal(SyncSource.AudioCorrelation, fresh.Source);
        Assert.False(fresh.IsFallback);
        Assert.Equal(SyncFallback.None, fresh.Fallback);

        now = 5000;
        var stale = clock.Get();
        Assert.True(stale.IsFallback);
        Assert.Equal(SyncFallback.StaleAnchor, stale.Fallback);
        Assert.Equal(SyncQuality.Low, stale.Quality);
        Assert.Contains("extrapolated", stale.Note);
        Assert.Equal(1000 + clock.MaxExtrapolationMs, stale.PositionMs, 3);
    }

    [Fact]
    public void Metadata_only_never_claims_a_real_playback_clock()
    {
        var clock = new GhostPerformanceClock(() => 0);
        Assert.True(clock.Anchor(5000, SyncSource.MetadataOnly, 0.95, 0));
        var estimate = clock.Get(1000);
        Assert.True(estimate.IsFallback);
        Assert.Equal(SyncFallback.MetadataOnly, estimate.Fallback);
        Assert.Equal(SyncSource.MetadataOnly, estimate.Source);
        Assert.Equal(SyncQuality.Low, estimate.Quality);
        Assert.True(estimate.Confidence <= 0.2);
        Assert.Equal(5000.0, estimate.PositionMs, 3);
        Assert.Contains("manual tap", estimate.Note);
    }

    [Fact]
    public void Manual_correction_is_labelled_and_user_offset_is_applied()
    {
        var clock = new GhostPerformanceClock(() => 0);
        clock.SetUserOffset(120);
        Assert.True(clock.ApplyManualCorrection(2000, 0));
        var estimate = clock.Get(50);
        Assert.Equal(SyncSource.ManualTap, estimate.Source);
        Assert.Equal(120.0, estimate.OffsetMs, 3);
        Assert.Equal(2170.0, estimate.PositionMs, 3);
        Assert.Contains("Manual tap", estimate.Note);

        clock.SetUserOffset(999999);
        Assert.Equal(GhostPerformanceClock.MaxUserOffsetMs, clock.UserOffsetMs);
        clock.SetUserOffset(double.NaN);
        Assert.Equal(0.0, clock.UserOffsetMs);
    }

    [Fact]
    public void Reset_removes_the_clock()
    {
        var clock = new GhostPerformanceClock(() => 0);
        clock.Anchor(400, SyncSource.ChartTiming, 0.8, 0);
        Assert.True(clock.HasAnchor);
        clock.Reset();
        Assert.False(clock.HasAnchor);
        Assert.Equal(SyncFallback.NoClock, clock.Get().Fallback);
    }

    [Fact]
    public void Invalid_anchors_are_rejected()
    {
        var clock = new GhostPerformanceClock(() => 0);
        Assert.False(clock.Anchor(double.NaN, SyncSource.AudioOnset, 0.5, 0));
        Assert.False(clock.Anchor(1, SyncSource.Unavailable, 0.5, 0));
        Assert.False(clock.Anchor(1, SyncSource.AudioOnset, 0.01, 0));
        Assert.False(clock.HasAnchor);
    }
}

public class GhostMidiTests
{
    private static string Source(MidiMessageKind kind, int channel, int data1) =>
        GhostMidiKeys.ForMessage(kind, channel, data1);

    private static MidiProfile ProfileWithMapping(string id, MappingSetup setup)
    {
        var profile = new MidiProfile { Id = id, Name = id };
        setup(profile);
        return profile;
    }

    private delegate void MappingSetup(MidiProfile profile);

    [Fact]
    public void Two_inputs_map_independently_without_cross_talk()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar Impact LX25+", "Nektar");
        engine.Devices.Connect("virtual", "Virtual Pad", "", isVirtual: true);
        engine.AddProfile(new MidiProfile
        {
            Id = "guitar",
            DeviceId = "nano",
            Mappings = { new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 36), Action = PerformanceAction.StrumDown } },
        });
        engine.AddProfile(new MidiProfile
        {
            Id = "virtual",
            DeviceId = "virtual",
            Mappings = { new MidiMapping { Source = Source(MidiMessageKind.ControlChange, 0, 7), Action = PerformanceAction.Whammy } },
        });

        var strum = engine.Process(new MidiEvent("nano", 10, MidiMessageKind.NoteOn, 0, 36, 100));
        var whammy = engine.Process(new MidiEvent("virtual", 20, MidiMessageKind.ControlChange, 0, 7, 64));

        var strumEvent = Assert.Single(strum);
        Assert.Equal(PerformanceAction.StrumDown, strumEvent.Action);
        Assert.Equal("nano", strumEvent.DeviceId);
        Assert.True(strumEvent.Pressed);
        Assert.False(strumEvent.IsVirtual);
        Assert.False(strumEvent.IsContinuous);

        var whammyEvent = Assert.Single(whammy);
        Assert.Equal(PerformanceAction.Whammy, whammyEvent.Action);
        Assert.Equal("virtual", whammyEvent.DeviceId);
        Assert.True(whammyEvent.IsVirtual);
        Assert.True(whammyEvent.IsContinuous);
        Assert.InRange(whammyEvent.Value, 0.49, 0.51);
    }

    [Fact]
    public void Repeated_note_on_is_deduplicated_and_note_off_releases_once()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings = { new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret1 } },
        });

        Assert.Single(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100)));
        Assert.Empty(engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOn, 0, 60, 100)));
        var released = Assert.Single(engine.Process(new MidiEvent("nano", 3, MidiMessageKind.NoteOff, 0, 60, 0)));
        Assert.False(released.Pressed);
        Assert.Equal(0.0, released.Value);
        Assert.Empty(engine.Process(new MidiEvent("nano", 4, MidiMessageKind.NoteOff, 0, 60, 0)));
    }

    [Fact]
    public void Rapid_input_streams_are_processed_without_stuck_or_duplicate_notes()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret1 },
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 61), Action = PerformanceAction.Fret2 },
            },
        });

        long ms = 0;
        int presses = 0, releases = 0;
        for (var i = 0; i < 400; i++)
        {
            var note = (byte)(60 + (i & 1));
            var kind = (i & 2) == 0 ? MidiMessageKind.NoteOn : MidiMessageKind.NoteOff;
            var velocity = kind == MidiMessageKind.NoteOn ? (byte)(1 + (i % 100)) : (byte)0;
            var events = engine.Process(new MidiEvent("nano", ms += 1, kind, 0, note, velocity));
            presses += events.Count(e => e.Pressed);
            releases += events.Count(e => !e.Pressed);
        }

        // 400 alternating messages in 200 press/release pairs: no duplicates, no stuck notes.
        Assert.Equal(200, presses);
        Assert.Equal(200, releases);
        // A final strum-alike press leaves exactly one held note, not leftovers from the stream.
        var held = engine.Process(new MidiEvent("nano", ms + 1, MidiMessageKind.NoteOn, 0, 60, 100));
        Assert.Single(held);
        var released = Assert.Single(engine.Process(new MidiEvent("nano", ms + 2, MidiMessageKind.NoteOff, 0, 60, 0)));
        Assert.False(released.Pressed);
    }

    [Fact]
    public void Sustained_note_keeps_working_across_whammy_movement_and_releases_cleanly()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret1 },
                new MidiMapping { Source = Source(MidiMessageKind.ControlChange, 0, 1), Action = PerformanceAction.Whammy, DeadZone = 0.05 },
            },
        });

        var pressed = Assert.Single(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100)));
        Assert.True(pressed.Pressed);
        for (var value = 10; value <= 90; value += 10)
        {
            var whammy = Assert.Single(engine.Process(
                new MidiEvent("nano", 10 + value, MidiMessageKind.ControlChange, 0, 1, value)));
            Assert.True(whammy.IsContinuous);
            Assert.Equal(PerformanceAction.Whammy, whammy.Action);
        }
        var released = Assert.Single(engine.Process(new MidiEvent("nano", 200, MidiMessageKind.NoteOff, 0, 60, 0)));
        Assert.False(released.Pressed);
    }

    [Fact]
    public void Simultaneous_notes_on_channels_and_devices_map_independently()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.Devices.Connect("pad", "e-drum module");
        engine.AddProfile(new MidiProfile
        {
            Id = "keys",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret1 },
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 1, 60), Action = PerformanceAction.Fret2 },
            },
        });
        engine.AddProfile(new MidiProfile
        {
            Id = "drums",
            DeviceId = "pad",
            Mappings = { new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 9, 38), Action = PerformanceAction.Fret5 } },
        });

        var batch = new List<MidiActionEvent>();
        batch.AddRange(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100)));
        batch.AddRange(engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOn, 1, 60, 100)));
        batch.AddRange(engine.Process(new MidiEvent("pad", 3, MidiMessageKind.NoteOn, 9, 38, 127)));

        Assert.Equal(3, batch.Count);
        Assert.Equal(PerformanceAction.Fret1, batch[0].Action);
        Assert.Equal(PerformanceAction.Fret2, batch[1].Action);
        Assert.Equal(PerformanceAction.Fret5, batch[2].Action);
        Assert.Equal("pad", batch[2].DeviceId);

        // Disconnecting the drum module releases its held note; the keyboard notes stay held.
        var releases = engine.Disconnect("pad");
        var padRelease = Assert.Single(releases, r => !r.Pressed);
        Assert.Equal(PerformanceAction.Fret5, padRelease.Action);
        engine.Devices.Connect("pad", "e-drum module");
    }

    [Fact]
    public void Velocity_threshold_dead_zone_sensitivity_and_invert_are_applied()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret2, VelocityThreshold = 100 },
                new MidiMapping { Source = Source(MidiMessageKind.ControlChange, 0, 7), Action = PerformanceAction.Whammy, DeadZone = 0.1, Sensitivity = 1.5 },
                new MidiMapping { Source = Source(MidiMessageKind.ControlChange, 0, 8), Action = PerformanceAction.Tilt, Invert = true },
            },
        });

        Assert.Empty(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 80)));
        Assert.Empty(engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOff, 0, 60, 0)));
        Assert.Single(engine.Process(new MidiEvent("nano", 3, MidiMessageKind.NoteOn, 0, 60, 100)));

        Assert.Empty(engine.Process(new MidiEvent("nano", 4, MidiMessageKind.ControlChange, 0, 7, 5)));
        var mid = Assert.Single(engine.Process(new MidiEvent("nano", 5, MidiMessageKind.ControlChange, 0, 7, 64)));
        Assert.InRange(mid.Value, 0.7, 0.8);
        Assert.Equal(1.0, Assert.Single(engine.Process(new MidiEvent("nano", 6, MidiMessageKind.ControlChange, 0, 8, 0))).Value, 3);
        Assert.Equal(0.0, Assert.Single(engine.Process(new MidiEvent("nano", 7, MidiMessageKind.ControlChange, 0, 8, 127))).Value, 3);
    }

    [Fact]
    public void Banks_are_switched_by_program_change()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            BankCount = 2,
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 36), Action = PerformanceAction.StrumUp, Bank = 0 },
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 36), Action = PerformanceAction.StrumDown, Bank = 1 },
            },
        });

        Assert.Equal(PerformanceAction.StrumUp, Assert.Single(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 36, 100))).Action);
        engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOff, 0, 36, 0));
        Assert.Empty(engine.Process(new MidiEvent("nano", 3, MidiMessageKind.ProgramChange, 0, 1, 0)));
        Assert.Equal(1, engine.ActiveBank("nano"));
        Assert.Equal(PerformanceAction.StrumDown, Assert.Single(engine.Process(new MidiEvent("nano", 4, MidiMessageKind.NoteOn, 0, 36, 100))).Action);
    }

    [Fact]
    public void Macros_and_modifiers_emit_and_release_together()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping
                {
                    Source = Source(MidiMessageKind.NoteOn, 0, 50),
                    Action = PerformanceAction.Quickplay,
                    ModifierSource = Source(MidiMessageKind.NoteOn, 0, 51),
                },
            },
            Macros =
            {
                new MidiMacro
                {
                    Id = "transport",
                    Source = Source(MidiMessageKind.NoteOn, 0, 52),
                    Actions = { PerformanceAction.Start, PerformanceAction.Pause },
                },
            },
        });

        Assert.Empty(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 51, 100)));
        Assert.Single(engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOn, 0, 50, 100)));
        Assert.False(Assert.Single(engine.Process(new MidiEvent("nano", 3, MidiMessageKind.NoteOff, 0, 50, 0))).Pressed);
        Assert.Empty(engine.Process(new MidiEvent("nano", 4, MidiMessageKind.NoteOff, 0, 51, 0)));

        var macro = engine.Process(new MidiEvent("nano", 5, MidiMessageKind.NoteOn, 0, 52, 100));
        Assert.Equal(2, macro.Count);
        Assert.Contains(macro, e => e.Action == PerformanceAction.Start && e.Pressed);
        Assert.Contains(macro, e => e.Action == PerformanceAction.Pause && e.Pressed);
        var releases = engine.Process(new MidiEvent("nano", 6, MidiMessageKind.NoteOff, 0, 52, 0));
        Assert.Equal(2, releases.Count);
        Assert.All(releases, e => Assert.False(e.Pressed));
    }

    [Fact]
    public void Reconnect_restores_the_saved_profile_and_disconnect_releases_held_notes()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile { Id = "p1", Name = "First" });
        engine.AddProfile(new MidiProfile { Id = "p2", Name = "Second", Mappings = { new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Fret1 } } });
        Assert.True(engine.SetProfile("nano", "p2"));

        Assert.Single(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100)));
        var released = engine.Disconnect("nano");
        Assert.Single(released);
        Assert.False(released[0].Pressed);
        Assert.Null(engine.Devices.Find("nano"));

        Assert.True(engine.Devices.Connect("nano", "Nektar"));
        Assert.Equal("p2", engine.ActiveProfile("nano")?.Id);
    }

    [Fact]
    public void Learn_accepts_the_next_note_or_cc_and_ignores_other_messages()
    {
        var learn = new MidiLearnSession();
        Assert.False(learn.TryLearn(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100), out _));
        learn.Arm(PerformanceAction.StarPower);
        Assert.True(learn.IsArmed);
        Assert.False(learn.TryLearn(new MidiEvent("nano", 2, MidiMessageKind.ProgramChange, 0, 1, 0), out _));
        Assert.True(learn.TryLearn(new MidiEvent("nano", 3, MidiMessageKind.ControlChange, 0, 64, 127), out var mapping));
        Assert.NotNull(mapping);
        Assert.Equal(PerformanceAction.StarPower, mapping!.Action);
        Assert.Equal(Source(MidiMessageKind.ControlChange, 0, 64), mapping.Source);
        Assert.False(learn.IsArmed);
    }

    [Fact]
    public void Clone_Hero_mappings_keep_their_own_domain()
    {
        var engine = new MidiPerformanceEngine();
        engine.Devices.Connect("nano", "Nektar");
        engine.AddProfile(new MidiProfile
        {
            Id = "p",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 60), Action = PerformanceAction.Start, Domain = ControlDomain.CloneHero },
                new MidiMapping { Source = Source(MidiMessageKind.NoteOn, 0, 61), Action = PerformanceAction.Select, Domain = ControlDomain.LivePerformance },
            },
        });

        Assert.Equal(ControlDomain.CloneHero, Assert.Single(engine.Process(new MidiEvent("nano", 1, MidiMessageKind.NoteOn, 0, 60, 100))).Domain);
        Assert.Equal(ControlDomain.LivePerformance, Assert.Single(engine.Process(new MidiEvent("nano", 2, MidiMessageKind.NoteOn, 0, 61, 100))).Domain);
    }

    [Fact]
    public void Profiles_round_trip_through_json_and_validate_problems()
    {
        var profile = new MidiProfile
        {
            Id = "nano-live",
            Name = "Nektar live",
            DeviceNameContains = "LX25",
            BankCount = 2,
            Mappings =
            {
                new MidiMapping
                {
                    Source = Source(MidiMessageKind.NoteOn, 0, 60),
                    Action = PerformanceAction.Fret1,
                    Domain = ControlDomain.LivePerformance,
                    Bank = 1,
                    DeadZone = 0.05,
                },
            },
            Macros =
            {
                new MidiMacro { Id = "m1", Source = Source(MidiMessageKind.NoteOn, 0, 61), Actions = { PerformanceAction.Start } },
            },
        };
        Assert.Empty(MidiProfileCodec.Validate(profile));
        var json = MidiProfileCodec.Serialize(profile);
        var copy = MidiProfileCodec.Deserialize(json);
        Assert.Equal(profile.Id, copy.Id);
        Assert.Equal(PerformanceAction.Fret1, copy.Mappings[0].Action);
        Assert.Equal(PerformanceAction.Start, copy.Macros[0].Actions[0]);
        Assert.Equal(1, copy.Mappings[0].Bank);

        Assert.Throws<InvalidDataException>(() => MidiProfileCodec.Deserialize("{not json"));

        var bad = new MidiProfile
        {
            Id = "",
            BankCount = 0,
            Mappings =
            {
                new MidiMapping { Source = "", Action = PerformanceAction.Fret1, Bank = 0 },
                new MidiMapping { Source = "", Action = PerformanceAction.Fret1, Bank = 0 },
            },
        };
        var problems = MidiProfileCodec.Validate(bad);
        Assert.Contains(problems, p => p.Contains("Profile id", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("Bank count", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("source is required", StringComparison.Ordinal));
    }
}

public class GhostAudioSyncTests
{
    private const int Rate = 8000;

    private static float[] Pulses(double seconds, params double[] onsetSeconds)
    {
        var samples = new float[(int)(Rate * seconds)];
        foreach (var onset in onsetSeconds)
        {
            var start = (int)(onset * Rate);
            var length = (int)(0.08 * Rate);
            for (int i = 0; i < length && start + i < samples.Length; i++)
            {
                var envelope = Math.Min(1.0, i / (Rate * 0.004));
                samples[start + i] += (float)(0.4 * envelope * Math.Sin(2 * Math.PI * 440.0 * i / Rate));
            }
        }
        return samples;
    }

    [Fact]
    public void Correlation_finds_the_known_delay_in_a_synthetic_capture()
    {
        var random = new Random(42);
        var reference = new float[2000];
        for (int i = 0; i < reference.Length; i++) reference[i] = (float)(random.NextDouble() * 2 - 1) * 0.4f;
        int delay = 40;
        var capture = new float[reference.Length];
        for (int i = delay; i < capture.Length; i++) capture[i] = reference[i - delay] + (float)(random.NextDouble() - 0.5) * 0.01f;

        var result = AudioSyncProbe.FindLag(reference, capture, Rate, 400);

        Assert.True(result.IsReliable);
        Assert.InRange(result.LagSamples, delay - 1, delay + 1);
        Assert.InRange(result.LagMs, 4.5, 5.5);
        Assert.True(result.Confidence > 0.8);
    }

    [Fact]
    public void Onset_detection_finds_synthetic_note_starts()
    {
        double[] expected = { 100, 370, 510, 920 };
        var samples = Pulses(1.5, 0.10, 0.37, 0.51, 0.92);

        var onsets = AudioSyncProbe.DetectOnsets(samples, Rate, threshold: 0.02, minGapMs: 60);

        foreach (var ms in expected)
            Assert.Contains(onsets, o => Math.Abs(o - ms) <= 25);
        Assert.InRange(onsets.Count, 4, 6);
    }

    [Fact]
    public void Route_plan_keeps_one_playback_owner_mutes_others_and_flags_loopback()
    {
        var claims = new List<AudioRouteClaim>
        {
            new(AudioOwner.CloneHero, "speakers", null, true, false, 0.3),
            new(AudioOwner.PocketRemix, "speakers", null, true, false, 0.3),
        };
        var decision = AudioRoutePlanner.Plan("speakers", claims);
        Assert.Equal(AudioOwner.CloneHero, decision.ActiveOwner);
        Assert.True(decision.DuplicatePlaybackPrevented);
        Assert.Contains(AudioOwner.PocketRemix, decision.MutedOwners);
        Assert.False(decision.ClippingRisk);
        Assert.False(decision.FeedbackLoopRisk);

        var looped = new List<AudioRouteClaim>
        {
            new(AudioOwner.CloneHero, "speakers", null, true, false, 0.3),
            new(AudioOwner.GhostPerformer, "speakers", "speakers", false, true, 0),
        };
        Assert.True(AudioRoutePlanner.Plan("speakers", looped).FeedbackLoopRisk);
    }

    [Fact]
    public void Route_plan_flags_summed_peak_clipping()
    {
        var claims = new List<AudioRouteClaim>
        {
            new(AudioOwner.CloneHero, "speakers", null, true, false, 0.7),
            new(AudioOwner.PocketRemix, "speakers", null, true, false, 0.5),
        };
        var decision = AudioRoutePlanner.Plan("speakers", claims);
        Assert.True(decision.ClippingRisk);
        Assert.True(decision.DuplicatePlaybackPrevented);
        Assert.Contains("Summed peak", decision.Note);
    }

    [Fact]
    public void Song_audio_prefers_original_stems_then_preloaded_data_then_optional_demucs()
    {
        Assert.Equal(SongAudioSource.OriginalStems, SongAudioPolicy.Choose(true, true, true));
        Assert.Equal(SongAudioSource.PreloadedSongData, SongAudioPolicy.Choose(false, true, true));
        Assert.Equal(SongAudioSource.DemucsFallback, SongAudioPolicy.Choose(false, false, true));
        Assert.Equal(SongAudioSource.LoopbackCapture, SongAudioPolicy.Choose(false, false, false));
    }
}

public class GhostPerformanceSessionTests
{
    [Fact]
    public void Snapshot_has_protocol_clock_route_and_devices()
    {
        double now = 0;
        var session = new GhostPerformanceSession(() => now);
        session.SetSong("Test Song", "Artist", "Charter", "0123456789abcdef0123456789abcdef");
        session.Midi.Devices.Connect("nano", "Nektar Impact LX25+", "Nektar");
        session.Midi.AddProfile(new MidiProfile
        {
            Id = "live",
            DeviceId = "nano",
            Mappings =
            {
                new MidiMapping
                {
                    Source = GhostMidiKeys.ForMessage(MidiMessageKind.NoteOn, 0, 60),
                    Action = PerformanceAction.Fret1,
                },
            },
        });
        session.ClaimRoute(new AudioRouteClaim(AudioOwner.CloneHero, "speakers", null, true, false, 0.3));
        session.ClaimRoute(new AudioRouteClaim(AudioOwner.PocketRemix, "speakers", null, true, false, 0.3));
        session.Anchor(2500, SyncSource.MetadataOnly, 0.9, now);

        var snapshot = session.Snapshot("speakers");

        Assert.Equal("ghost/v1", snapshot.Protocol);
        Assert.True(snapshot.Clock.IsFallback);
        Assert.Equal(SyncFallback.MetadataOnly, snapshot.Clock.Fallback);
        Assert.Equal(AudioOwner.CloneHero, snapshot.Route.ActiveOwner);
        Assert.True(snapshot.Route.DuplicatePlaybackPrevented);
        Assert.Single(snapshot.Devices);
        Assert.Equal("live", snapshot.Devices[0].ProfileId);
        Assert.Equal("Test Song", snapshot.Song.Name);

        var json = GhostApiCodec.Serialize(snapshot);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("ghost/v1", doc.RootElement.GetProperty("protocol").GetString());
        Assert.Equal("MetadataOnly", doc.RootElement.GetProperty("clock").GetProperty("fallback").GetString());
        Assert.Equal("CloneHero", doc.RootElement.GetProperty("route").GetProperty("activeOwner").GetString());
        Assert.Equal("Test Song", doc.RootElement.GetProperty("song").GetProperty("name").GetString());
    }

    [Fact]
    public void Session_anchors_from_synthetic_audio_correlation_only_when_reliable()
    {
        var random = new Random(7);
        var reference = new float[1200];
        for (int i = 0; i < reference.Length; i++) reference[i] = (float)(random.NextDouble() * 2 - 1) * 0.4f;
        var capture = new float[reference.Length];
        for (int i = 20; i < capture.Length; i++) capture[i] = reference[i - 20];
        var session = new GhostPerformanceSession(() => 0);

        var result = session.AnchorFromCorrelation(4000, reference, capture, 8000, 200, 0);

        Assert.True(result.IsReliable);
        var estimate = session.Clock.Get(0);
        Assert.Equal(SyncSource.AudioCorrelation, estimate.Source);
        Assert.InRange(estimate.PositionMs, 4001, 4004);
        Assert.Equal(SyncQuality.High, estimate.Quality);
    }
}
