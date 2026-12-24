using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class UnifiedSessionTests
{
    private static PerformanceSessionPreset ValidPreset()
    {
        return new PerformanceSessionPreset
        {
            Id = "s1",
            Name = "Jaguar rig",
            ControllerModel = "Jaguar",
            Path = ControllerConnectionPath.NativeCloneHero,
            ControllerProfileId = "prof-1",
            MidiProfileId = "midi-1",
            MidiDeviceKey = "winmm:0:Nektar Impact LX25+",
            AudioInputDeviceId = "line-in",
            OutputDeviceId = "speakers",
            RoutingPolicy = "single-owner",
            AvoidDuplicatePlayback = true,
            UserOffsetMs = 12,
            AutoStartLoopbackApi = true,
            LaunchPocketRemix = true,
            PocketRemixExecutable = @"C:\Programs\Pocket Remix Studio\Pocket Remix Studio.exe",
            CloneHeroExePath = @"C:\Games\Clone Hero\Clone Hero.exe",
            Notes = "Living room rig",
            LastKnownDevices = { new SessionDeviceMemory("winmm:0:Nektar Impact LX25+", "Nektar Impact LX25+", "Listed", "2026-01-01T00:00:00.0000000Z") },
        };
    }

    [Fact]
    public void Codec_round_trips_every_preset_field()
    {
        var preset = ValidPreset();
        var json = PerformanceSessionCodec.Serialize(preset);
        var back = PerformanceSessionCodec.Deserialize(json);

        Assert.Equal(preset.Id, back.Id);
        Assert.Equal(preset.Name, back.Name);
        Assert.Equal(preset.ControllerModel, back.ControllerModel);
        Assert.Equal(preset.Path, back.Path);
        Assert.Equal(preset.ControllerProfileId, back.ControllerProfileId);
        Assert.Equal(preset.MidiProfileId, back.MidiProfileId);
        Assert.Equal(preset.MidiDeviceKey, back.MidiDeviceKey);
        Assert.Equal(preset.AutoReconnectMidi, back.AutoReconnectMidi);
        Assert.Equal(preset.AudioInputDeviceId, back.AudioInputDeviceId);
        Assert.Equal(preset.OutputDeviceId, back.OutputDeviceId);
        Assert.Equal(preset.RoutingPolicy, back.RoutingPolicy);
        Assert.Equal(preset.AvoidDuplicatePlayback, back.AvoidDuplicatePlayback);
        Assert.Equal(preset.UserOffsetMs, back.UserOffsetMs);
        Assert.Equal(preset.AutoStartLoopbackApi, back.AutoStartLoopbackApi);
        Assert.Equal(preset.LaunchPocketRemix, back.LaunchPocketRemix);
        Assert.Equal(preset.PocketRemixExecutable, back.PocketRemixExecutable);
        Assert.Equal(preset.CloneHeroExePath, back.CloneHeroExePath);
        Assert.Equal(preset.Notes, back.Notes);
        Assert.Single(back.LastKnownDevices);
        Assert.Equal(preset.LastKnownDevices[0], back.LastKnownDevices[0]);
    }

    /// <summary>Older presets without the newer fields still load: defaults fill the gaps.</summary>
    [Fact]
    public void Legacy_preset_json_migrates_with_defaults()
    {
        const string legacy = """
            {
              "Id": "old-1",
              "Name": "Old rig",
              "ControllerModel": "Jaguar",
              "Path": "NativeCloneHero",
              "OutputDeviceId": "speakers"
            }
            """;
        var preset = PerformanceSessionCodec.Deserialize(legacy);

        Assert.Equal("old-1", preset.Id);
        Assert.Equal("Old rig", preset.Name);
        Assert.True(preset.AutoReconnectMidi);
        Assert.Equal("single-owner", preset.RoutingPolicy);
        Assert.True(preset.AutoStartLoopbackApi);
        Assert.False(preset.LaunchPocketRemix);
        Assert.True(preset.PocketRemixIntegration);
        Assert.True(preset.AvoidDuplicatePlayback);
        Assert.Equal(0, preset.UserOffsetMs);
        Assert.Empty(preset.LastKnownDevices);
    }

    [Fact]
    public void Validate_rejects_an_empty_or_unknown_preset()
    {
        var problems = PerformanceSessionCodec.Validate(null);
        Assert.NotEmpty(problems);

        var empty = new PerformanceSessionPreset();
        Assert.NotEmpty(PerformanceSessionCodec.Validate(empty));

        var unknown = ValidPreset();
        unknown.ControllerModel = "Theremin";
        Assert.Contains(PerformanceSessionCodec.Validate(unknown), p => p.Contains("Controller model"));

        var badOffset = ValidPreset();
        badOffset.UserOffsetMs = double.PositiveInfinity;
        Assert.Contains(PerformanceSessionCodec.Validate(badOffset), p => p.Contains("offset"));
    }

    [Fact]
    public void Store_saves_replaces_removes_and_persists()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-sessions-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new PerformanceSessionStore(path);
            store.Save(ValidPreset());

            var duplicate = ValidPreset();
            duplicate.Id = "s2";
            duplicate.Name = "Jaguar rig (copy)";
            store.Save(duplicate);
            Assert.Equal(2, store.Presets.Count);

            Assert.NotNull(store.Find("s1"));
            Assert.Null(store.Find("missing"));

            Assert.True(store.Remove("s1"));
            Assert.False(store.Remove("s1"));

            var reloaded = new PerformanceSessionStore(path);
            Assert.Single(reloaded.Presets);
            Assert.Equal("Jaguar rig (copy)", reloaded.Presets[0].Name);
            Assert.Single(reloaded.Presets[0].LastKnownDevices);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void Store_rejects_an_invalid_preset_without_writing()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-sessions-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new PerformanceSessionStore(path);
            var invalid = ValidPreset();
            invalid.Name = "";
            Assert.Throws<InvalidDataException>(() => store.Save(invalid));
            Assert.Empty(store.Presets);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void Corrupt_store_file_is_backed_up_and_starts_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-sessions-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var store = new PerformanceSessionStore(path);
            Assert.Empty(store.Presets);
            var backups = Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".bak-*");
            Assert.NotEmpty(backups);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
            {
                try { File.Delete(file); } catch { }
            }
        }
    }

    [Fact]
    public void Ghost_session_store_round_trips_the_published_record()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-ghost-session-" + Guid.NewGuid().ToString("N") + ".json");
        var tokenFile = path + ".token";
        try
        {
            var written = GhostSessionStore.Write(path, tokenFile, "http://127.0.0.1:51731/");
            Assert.Equal("ghost/v1", written.Protocol);
            Assert.Equal(tokenFile, written.TokenFile);

            // The published file must use camelCase keys so Pocket Remix Studio's desktop
            // main process can discover the session.
            var json = File.ReadAllText(path);
            Assert.Contains("\"protocol\": \"ghost/v1\"", json);
            Assert.Contains("\"baseUrl\":", json);
            Assert.Contains("\"tokenFile\":", json);
            Assert.DoesNotContain("\"Protocol\":", json);
            Assert.DoesNotContain("\"BaseUrl\":", json);

            var read = GhostSessionStore.Read(path);
            Assert.NotNull(read);
            Assert.Equal(written.BaseUrl, read!.BaseUrl);
            Assert.Equal(written.TokenFile, read.TokenFile);

            // An older PascalCase record still reads back.
            var legacy = System.Text.Json.JsonSerializer.Serialize(new
            {
                Protocol = "ghost/v1",
                BaseUrl = "http://127.0.0.1:51731",
                TokenFile = tokenFile,
                Host = "pc",
                StartedAtUnixMs = 1L,
            });
            File.WriteAllText(path, legacy);
            var readLegacy = GhostSessionStore.Read(path);
            Assert.NotNull(readLegacy);
            Assert.Equal("http://127.0.0.1:51731", readLegacy!.BaseUrl);
        }
        finally
        {
            GhostSessionStore.Delete(path);
            try { File.Delete(tokenFile); } catch { }
        }
    }

    [Fact]
    public void Ghost_session_store_rejects_a_non_loopback_address()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-ghost-session-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.ThrowsAny<ArgumentException>(() =>
                GhostSessionStore.Write(path, "t", "https://example.org/ghost/"));
            Assert.ThrowsAny<ArgumentException>(() =>
                GhostSessionStore.Write(path, "t", "http://192.168.1.50:8080/"));
        }
        finally
        {
            GhostSessionStore.Delete(path);
        }
    }

    [Fact]
    public void Ghost_session_store_treats_a_wrong_protocol_or_missing_record_as_none()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-ghost-session-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"protocol":"ghost/v2","baseUrl":"http://127.0.0.1:1","tokenFile":"","host":"h","startedAtUnixMs":1}""");
            Assert.Null(GhostSessionStore.Read(path));

            Assert.Null(GhostSessionStore.Read(path + ".absent"));
            Assert.False(GhostSessionStore.Delete(path + ".absent"));

            File.WriteAllText(path, """{"protocol":"ghost/v1","baseUrl":"http://[::1]:1","tokenFile":"t","host":"h","startedAtUnixMs":1}""");
            Assert.NotNull(GhostSessionStore.Read(path));
        }
        finally
        {
            GhostSessionStore.Delete(path);
        }
    }
}
