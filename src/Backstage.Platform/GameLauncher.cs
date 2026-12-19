using System.Diagnostics;
using System.IO.Compression;
using Backstage.Core;

namespace Backstage.Platform;

/// <summary>Starts Clone Hero as a separate process with its own working directory. Never touches game files.</summary>
public static class GameLauncher
{
    public static bool IsRunning(string exePath) => WindowsDeviceProbe.IsGameRunning(exePath);

    public static Process? Launch(CloneHeroInstall install)
    {
        if (!File.Exists(install.ExePath)) throw new FileNotFoundException("Clone Hero.exe was not found. Use Re-detect or pick the folder in Settings.", install.ExePath);
        var psi = new ProcessStartInfo
        {
            FileName = install.ExePath,
            WorkingDirectory = install.GameDir,
            UseShellExecute = false,
        };
        return Process.Start(psi);
    }
}

public sealed record SettingsBackupResult(string ZipPath, string Sha256, DateTimeOffset CreatedAt);
public sealed record SettingsRestoreResult(string BackupZipPath, string SettingsIniPath, string Sha256, SettingsBackupResult? SafetyBackup);

/// <summary>Dated backup and verified restore of Clone Hero settings only.</summary>
public static class SettingsBackup
{
    private const long MaxSettingsBytes = 16L * 1024 * 1024;

    public static SettingsBackupResult Backup(CloneHeroInstall install, string backupsDir, LibraryStore? store = null, string? note = null)
    {
        if (install.SettingsIniPath is null || !File.Exists(install.SettingsIniPath))
            throw new FileNotFoundException("settings.ini was not found; nothing to back up.", install.SettingsIniPath);

        Directory.CreateDirectory(backupsDir);
        var now = DateTimeOffset.Now;
        var name = $"{now:yyyyMMdd-HHmmss}-settings.zip";
        var zipPath = Path.Combine(backupsDir, name);
        int n = 2;
        while (File.Exists(zipPath)) zipPath = Path.Combine(backupsDir, $"{now:yyyyMMdd-HHmmss}-settings-{n++}.zip");

        var temp = zipPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var settingsEntry = zip.CreateEntry("settings.ini");
                string settingsSha256;
                using (var source = File.OpenRead(install.SettingsIniPath))
                using (var settingsStream = settingsEntry.Open())
                using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        hash.AppendData(buffer, 0, read);
                        settingsStream.Write(buffer, 0, read);
                    }
                    settingsSha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                }
                var schema = Path.Combine(install.DataDir, "settings_schema.json");
                if (File.Exists(schema)) zip.CreateEntryFromFile(schema, "settings_schema.json");
                var manifest = zip.CreateEntry("backup.json");
                using (var w = new StreamWriter(manifest.Open()))
                {
                    w.WriteLine("{");
                    w.WriteLine($"  \"createdAt\": \"{now:o}\",");
                    w.WriteLine($"  \"settingsPath\": {System.Text.Json.JsonSerializer.Serialize(install.SettingsIniPath)},");
                    w.WriteLine($"  \"gameVersion\": {System.Text.Json.JsonSerializer.Serialize(install.Version)},");
                    w.WriteLine($"  \"settingsSha256\": \"{settingsSha256}\"");
                    w.WriteLine("}");
                }
            }
            File.Move(temp, zipPath);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        var sha = Hashing.Sha256File(zipPath);
        store?.AddSettingsBackup(zipPath, now, install.SettingsIniPath, note);
        return new SettingsBackupResult(zipPath, sha, now);
    }

    public static SettingsRestoreResult Restore(
        CloneHeroInstall install,
        string backupZipPath,
        string backupsDir,
        LibraryStore? store = null,
        Func<string, bool>? isGameRunning = null)
    {
        ArgumentNullException.ThrowIfNull(install);
        if (install.SettingsIniPath is null)
            throw new InvalidOperationException("Clone Hero settings.ini path is not available.");
        if ((isGameRunning ?? GameLauncher.IsRunning)(install.ExePath))
            throw new InvalidOperationException("Close Clone Hero before restoring settings.ini.");

        var settingsPath = Path.GetFullPath(install.SettingsIniPath);
        var restoredBytes = ReadSettingsFromBackup(backupZipPath);
        var restoredHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(restoredBytes)).ToLowerInvariant();
        var settingsDir = Path.GetDirectoryName(settingsPath)
            ?? throw new InvalidOperationException("The settings.ini path has no parent folder.");
        Directory.CreateDirectory(settingsDir);

        var temp = settingsPath + ".restore-" + Guid.NewGuid().ToString("N");
        SettingsBackupResult? safetyBackup = null;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(restoredBytes);
                output.Flush(flushToDisk: true);
            }

            if (File.Exists(settingsPath))
                safetyBackup = Backup(install, backupsDir, store, "before settings restore");

            if (File.Exists(settingsPath)) File.Replace(temp, settingsPath, null);
            else File.Move(temp, settingsPath);

            var actualHash = Hashing.Sha256File(settingsPath);
            if (!string.Equals(actualHash, restoredHash, StringComparison.OrdinalIgnoreCase))
            {
                if (safetyBackup is not null)
                {
                    var previousBytes = ReadSettingsFromBackup(safetyBackup.ZipPath);
                    RestoreBytes(settingsPath, previousBytes);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
                throw new IOException("Restored settings.ini did not verify; the previous file was recovered.");
            }

            return new SettingsRestoreResult(backupZipPath, settingsPath, actualHash, safetyBackup);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static byte[] ReadSettingsFromBackup(string backupZipPath)
    {
        if (!File.Exists(backupZipPath)) throw new FileNotFoundException("The selected settings backup was not found.", backupZipPath);
        using var zip = ZipFile.OpenRead(backupZipPath);
        var settingsEntries = zip.Entries.Where(e => e.FullName == "settings.ini").ToArray();
        var manifestEntries = zip.Entries.Where(e => e.FullName == "backup.json").ToArray();
        if (settingsEntries.Length != 1 || manifestEntries.Length != 1)
            throw new InvalidDataException("The backup must contain exactly one settings.ini and one backup.json entry.");

        var settingsEntry = settingsEntries[0];
        if (settingsEntry.Length > MaxSettingsBytes)
            throw new InvalidDataException("The backup settings.ini is larger than the allowed 16 MiB limit.");
        if (manifestEntries[0].Length > 64 * 1024)
            throw new InvalidDataException("The backup manifest is larger than the allowed 64 KiB limit.");

        string expectedHash;
        using (var manifestStream = manifestEntries[0].Open())
        using (var document = System.Text.Json.JsonDocument.Parse(manifestStream))
        {
            if (!document.RootElement.TryGetProperty("settingsSha256", out var hashElement)
                || hashElement.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new InvalidDataException("The backup manifest has no settings.ini checksum.");
            expectedHash = hashElement.GetString() ?? "";
        }
        if (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("The backup manifest contains an invalid settings.ini checksum.");

        using var input = settingsEntry.Open();
        using var output = new MemoryStream((int)settingsEntry.Length);
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > MaxSettingsBytes)
                throw new InvalidDataException("The backup settings.ini is larger than the allowed 16 MiB limit.");
            output.Write(buffer, 0, read);
        }
        var bytes = output.ToArray();
        var actualHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The settings.ini checksum does not match the backup manifest.");
        return bytes;
    }

    private static void RestoreBytes(string settingsPath, byte[] bytes)
    {
        var temp = settingsPath + ".restore-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            if (File.Exists(settingsPath)) File.Replace(temp, settingsPath, null);
            else File.Move(temp, settingsPath);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
