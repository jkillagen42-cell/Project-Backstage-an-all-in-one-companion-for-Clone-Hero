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

        var result = SettingsBackup.Restore(install, restorePoint.ZipPath, backups, isGameRunning: _ => false);

        Assert.Equal(original, File.ReadAllText(install.SettingsIniPath!));
        Assert.NotNull(result.SafetyBackup);
        Assert.Equal(changed, ReadSettingsFromZip(result.SafetyBackup!.ZipPath));
        Assert.Equal("profile sentinel", File.ReadAllText(Path.Combine(install.DataDir, "profile.dat")));
        Assert.Equal("score sentinel", File.ReadAllText(Path.Combine(install.ScoreDir!, "scoredata.bin")));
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
