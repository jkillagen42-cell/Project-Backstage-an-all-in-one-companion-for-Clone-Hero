using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Backstage.Core;
using Backstage.Platform;
using Xunit;

namespace Backstage.Platform.Tests;

public sealed class SettingsBackupTests
{
    private static string NewDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static CloneHeroInstall CreateInstall(string root, string settings)
    {
        var gameDir = Path.Combine(root, "Clone Hero");
        var dataDir = Path.Combine(gameDir, "PlayerData");
        var scoreDir = Path.Combine(root, "score-data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(scoreDir);
        var exe = Path.Combine(gameDir, "Clone Hero.exe");
        var settingsPath = Path.Combine(dataDir, "settings.ini");
        File.WriteAllText(exe, "not executed");
        File.WriteAllText(settingsPath, settings);
        File.WriteAllText(Path.Combine(dataDir, "profile.dat"), "profile sentinel");
        File.WriteAllText(Path.Combine(scoreDir, "scoredata.bin"), "score sentinel");
        return new CloneHeroInstall
        {
            ExePath = exe,
            GameDir = gameDir,
            DataDir = dataDir,
            SongsDir = Path.Combine(dataDir, "Songs"),
            ScoreDir = scoreDir,
            SettingsIniPath = settingsPath,
            Version = "1.1.0",
        };
    }

    private static string ReadSettingsFromZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("settings.ini")!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Restore_verifies_backup_and_saves_a_safety_copy_without_touching_other_data()
    {
        var root = NewDir();
        const string original = "[audio]\nvolume = 0.8\n";
        const string changed = "[audio]\nvolume = 0.2\n";
        var install = CreateInstall(root, original);
        var backups = Path.Combine(root, "settings-backups");
        var restorePoint = SettingsBackup.Backup(install, backups);
        File.WriteAllText(install.SettingsIniPath!, changed);
        File.WriteAllText(Path.Combine(install.DataDir, "profile.dat"), "profile changed after backup");
        File.WriteAllText(Path.Combine(install.ScoreDir!, "scoredata.bin"), "scores changed after backup");

        var result = SettingsBackup.Restore(install, restorePoint.ZipPath, backups, isGameRunning: _ => false);

        Assert.Equal(original, File.ReadAllText(install.SettingsIniPath!));
        Assert.NotNull(result.SafetyBackup);
        Assert.Equal(changed, ReadSettingsFromZip(result.SafetyBackup!.ZipPath));
        Assert.Equal("profile changed after backup", File.ReadAllText(Path.Combine(install.DataDir, "profile.dat")));
        Assert.Equal("scores changed after backup", File.ReadAllText(Path.Combine(install.ScoreDir!, "scoredata.bin")));
        Assert.Equal(64, result.Sha256.Length);
    }

    [Fact]
    public void Restore_refuses_to_run_while_clone_hero_is_open()
    {
        var root = NewDir();
        var install = CreateInstall(root, "current settings");
        var backups = Path.Combine(root, "settings-backups");
        var restorePoint = SettingsBackup.Backup(install, backups);
        File.WriteAllText(install.SettingsIniPath!, "leave unchanged");
        var backupCount = Directory.GetFiles(backups, "*.zip").Length;

        var error = Assert.Throws<InvalidOperationException>(() => SettingsBackup.Restore(
            install, restorePoint.ZipPath, backups, isGameRunning: _ => true));

        Assert.Contains("Close Clone Hero", error.Message);
        Assert.Equal("leave unchanged", File.ReadAllText(install.SettingsIniPath!));
        Assert.Equal(backupCount, Directory.GetFiles(backups, "*.zip").Length);
    }

    [Fact]
    public void Restore_rejects_a_tampered_backup_before_changing_settings()
    {
        var root = NewDir();
        var install = CreateInstall(root, "keep current");
        var backups = Path.Combine(root, "settings-backups");
        Directory.CreateDirectory(backups);
        var invalidBackup = Path.Combine(backups, "tampered.zip");
        using (var zip = ZipFile.Open(invalidBackup, ZipArchiveMode.Create))
        {
            var settings = zip.CreateEntry("settings.ini");
            using (var writer = new StreamWriter(settings.Open())) writer.Write("untrusted settings");
            var manifest = zip.CreateEntry("backup.json");
            using (var writer = new StreamWriter(manifest.Open()))
                writer.Write(JsonSerializer.Serialize(new { settingsSha256 = new string('0', 64) }));
        }

        Assert.Throws<InvalidDataException>(() => SettingsBackup.Restore(
            install, invalidBackup, backups, isGameRunning: _ => false));
        Assert.Equal("keep current", File.ReadAllText(install.SettingsIniPath!));
        Assert.Single(Directory.GetFiles(backups, "*.zip"));
    }

    [Fact]
    public void Backup_contains_profile_and_score_files_but_excludes_songs_and_transient_data()
    {
        var root = NewDir();
        var install = CreateInstall(root, "settings data");
        foreach (var directory in new[] { "Songs", "Custom", "Logs", "Screenshots", "Cache" })
        {
            var folder = Path.Combine(install.DataDir, directory, "nested");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "ignored.txt"), directory);
        }
        var backup = SettingsBackup.Backup(install, Path.Combine(root, "backups"));

        using var zip = ZipFile.OpenRead(backup.ZipPath);
        var names = zip.Entries.Select(entry => entry.FullName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("settings.ini", names);
        Assert.Contains("data/profile.dat", names);
        Assert.Contains("scores/scoredata.bin", names);
        Assert.Contains("backup.json", names);
        Assert.DoesNotContain(names, name => new[] { "Songs", "Custom", "Logs", "Screenshots", "Cache" }
            .Any(excluded => name.Contains("/" + excluded + "/", StringComparison.OrdinalIgnoreCase)));

        using var document = JsonDocument.Parse(zip.GetEntry("backup.json")!.Open());
        var checksums = document.RootElement.GetProperty("files").EnumerateArray()
            .ToDictionary(file => file.GetProperty("path").GetString()!, file => file.GetProperty("sha256").GetString()!);
        foreach (var path in new[] { "settings.ini", "data/profile.dat", "scores/scoredata.bin" })
        {
            using var input = zip.GetEntry(path)!.Open();
            using var content = new MemoryStream();
            input.CopyTo(content);
            var expected = Convert.ToHexString(SHA256.HashData(content.ToArray())).ToLowerInvariant();
            Assert.Equal(expected, checksums[path]);
        }
    }

    [Fact]
    public void Restore_only_changes_the_selected_installation()
    {
        var root = NewDir();
        var first = CreateInstall(Path.Combine(root, "first"), "first settings");
        var second = CreateInstall(Path.Combine(root, "second"), "second settings");
        var backups = Path.Combine(root, "backups");
        var backup = SettingsBackup.Backup(first, backups);
        File.WriteAllText(first.SettingsIniPath!, "changed first settings");
        File.WriteAllText(second.SettingsIniPath!, "keep second settings");
        File.WriteAllText(Path.Combine(second.DataDir, "profile.dat"), "keep second profile");

        SettingsBackup.Restore(first, backup.ZipPath, backups, isGameRunning: _ => false);

        Assert.Equal("first settings", File.ReadAllText(first.SettingsIniPath!));
        Assert.Equal("keep second settings", File.ReadAllText(second.SettingsIniPath!));
        Assert.Equal("keep second profile", File.ReadAllText(Path.Combine(second.DataDir, "profile.dat")));
    }

    [Fact]
    public void Restore_rejects_a_backup_from_another_install_without_changing_either_install()
    {
        var root = NewDir();
        var source = CreateInstall(Path.Combine(root, "source"), "source settings");
        var target = CreateInstall(Path.Combine(root, "target"), "target settings");
        var backups = Path.Combine(root, "backups");
        var backup = SettingsBackup.Backup(source, backups);

        var error = Assert.Throws<InvalidDataException>(() => SettingsBackup.Restore(
            target, backup.ZipPath, backups, isGameRunning: _ => false));

        Assert.Contains("different Clone Hero installation", error.Message);
        Assert.Equal("source settings", File.ReadAllText(source.SettingsIniPath!));
        Assert.Equal("target settings", File.ReadAllText(target.SettingsIniPath!));
        Assert.Single(Directory.GetFiles(backups, "*.zip"));
    }

    [Fact]
    public void Backup_manifest_contains_a_sha256_for_settings_ini()
    {
        var root = NewDir();
        var install = CreateInstall(root, "settings data");
        var backup = SettingsBackup.Backup(install, Path.Combine(root, "backups"));

        using var zip = ZipFile.OpenRead(backup.ZipPath);
        using var document = JsonDocument.Parse(zip.GetEntry("backup.json")!.Open());
        var hash = document.RootElement.GetProperty("settingsSha256").GetString();
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("settings data"))).ToLowerInvariant();
        Assert.Equal(expected, hash);
    }
}
