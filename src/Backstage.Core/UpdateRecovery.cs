using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstage.Core;

public enum UpdatePhase
{
    Pending,
    Downloaded,
    Applying,
    Completed,
    Failed,
    RolledBack,
}

public enum UpdateStartupOutcome
{
    Normal,
    Pending,
    Updated,
    Interrupted,
    RolledBack,
    Failed,
    Unverified,
}

/// <summary>One persisted update attempt. It lives in Backstage's own data folder, not the app install folder.</summary>
public sealed class UpdateJournal
{
    public string PreviousVersion { get; set; } = "";
    public string TargetVersion { get; set; } = "";
    public string? ExpectedSha256 { get; set; }
    public string? DownloadedSha256 { get; set; }
    public long DownloadedSizeBytes { get; set; }
    public UpdatePhase Phase { get; set; }
    public bool IsRollback { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? Message { get; set; }
}

public sealed record UpdateVerificationResult(bool IsVerified, string Message, UpdateJournal? Journal);

public sealed record UpdateRecoveryResult(UpdateStartupOutcome Outcome, string Message, UpdateJournal? Journal);

/// <summary>
/// Software-only update recovery journal for Backstage's own updates. It records a pending update,
/// verifies the downloaded file's SHA-256 when a hash is published, and decides what happened on the
/// next startup after an interrupted or failed apply. It never touches Clone Hero files and preserves
/// Backstage's data folder. The Velopack install and the real v0.1.0 to v0.1.1 release path are not
/// exercised here; those need a published release build.
/// </summary>
public static class UpdateRecovery
{
    public const long MaxReleaseBytes = 512L * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string JournalPath(string dataRoot) => Path.Combine(dataRoot, "update-journal.json");

    public static UpdateJournal? ReadJournal(string dataRoot)
    {
        var path = JournalPath(dataRoot);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<UpdateJournal>(File.ReadAllText(path), Options);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    /// <summary>Starts updating to a newer version, or rolling back to an older one, and writes the journal.</summary>
    public static UpdateJournal Begin(string dataRoot, string previousVersion, string targetVersion,
        string? expectedSha256 = null, bool isRollback = false, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(previousVersion))
            throw new ArgumentException("The previous version is required.", nameof(previousVersion));
        if (string.IsNullOrWhiteSpace(targetVersion))
            throw new ArgumentException("The target version is required.", nameof(targetVersion));
        var comparison = VersionText.Compare(targetVersion, previousVersion);
        if (isRollback && comparison >= 0)
            throw new InvalidDataException("A rollback target must be older than the previous version.");
        if (!isRollback && comparison <= 0)
            throw new InvalidDataException("An update target must be newer than the previous version.");
        if (!string.IsNullOrWhiteSpace(expectedSha256) && !IsSha256(expectedSha256))
            throw new InvalidDataException("The expected SHA-256 must be 64 hex characters.");

        var timestamp = now ?? DateTimeOffset.UtcNow;
        var journal = new UpdateJournal
        {
            PreviousVersion = previousVersion.Trim(),
            TargetVersion = targetVersion.Trim(),
            ExpectedSha256 = string.IsNullOrWhiteSpace(expectedSha256) ? null : expectedSha256.Trim().ToLowerInvariant(),
            Phase = UpdatePhase.Pending,
            IsRollback = isRollback,
            StartedAt = timestamp,
            UpdatedAt = timestamp,
            Message = isRollback ? "Rollback started." : "Update started.",
        };
        Write(dataRoot, journal);
        return journal;
    }

    /// <summary>Hashes the downloaded release and marks it verified only when its SHA-256 matches.</summary>
    public static UpdateVerificationResult VerifyDownloaded(string dataRoot, string filePath, DateTimeOffset? now = null)
    {
        var journal = ReadJournal(dataRoot);
        if (journal is null)
            return new UpdateVerificationResult(false, "No update journal was found.", null);
        if (journal.Phase is not (UpdatePhase.Pending or UpdatePhase.Failed))
            return new UpdateVerificationResult(false, "No update is waiting for download verification.", journal);

        journal.UpdatedAt = now ?? DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            journal.Phase = UpdatePhase.Failed;
            journal.Message = "The downloaded update file was not found; the previous version is unchanged.";
            Write(dataRoot, journal);
            return new UpdateVerificationResult(false, journal.Message, journal);
        }

        var length = new FileInfo(filePath).Length;
        if (length <= 0 || length > MaxReleaseBytes)
        {
            journal.Phase = UpdatePhase.Failed;
            journal.Message = $"The update file size is invalid ({length} bytes; limit {MaxReleaseBytes}); the previous version is unchanged.";
            Write(dataRoot, journal);
            return new UpdateVerificationResult(false, journal.Message, journal);
        }

        journal.DownloadedSizeBytes = length;
        journal.DownloadedSha256 = Hashing.Sha256File(filePath);

        if (journal.ExpectedSha256 is null)
        {
            journal.Phase = UpdatePhase.Downloaded;
            journal.Message = "No expected SHA-256 was published; the downloaded file was hashed but stays unverified.";
            Write(dataRoot, journal);
            return new UpdateVerificationResult(false, journal.Message, journal);
        }

        if (!string.Equals(journal.DownloadedSha256, journal.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            journal.Phase = UpdatePhase.Failed;
            journal.Message = "The downloaded update SHA-256 does not match the expected hash; the update was not applied.";
            Write(dataRoot, journal);
            return new UpdateVerificationResult(false, journal.Message, journal);
        }

        journal.Phase = UpdatePhase.Downloaded;
        journal.Message = "The downloaded update SHA-256 matches the expected hash.";
        Write(dataRoot, journal);
        return new UpdateVerificationResult(true, journal.Message, journal);
    }

    /// <summary>Marks the verified update as applying just before the app restarts.</summary>
    public static bool MarkApplying(string dataRoot, DateTimeOffset? now = null)
    {
        var journal = ReadJournal(dataRoot);
        if (journal is null || journal.Phase != UpdatePhase.Downloaded) return false;
        journal.Phase = UpdatePhase.Applying;
        journal.UpdatedAt = now ?? DateTimeOffset.UtcNow;
        journal.Message = "Applying the update; the app will restart.";
        Write(dataRoot, journal);
        return true;
    }

    /// <summary>
    /// Called on startup. Compares the running version with the journal to detect a completed update,
    /// an interrupted apply (the old version is still running) or an unknown version.
    /// </summary>
    public static UpdateRecoveryResult CompleteStartup(string dataRoot, string runningVersion, DateTimeOffset? now = null)
    {
        var journal = ReadJournal(dataRoot);
        if (journal is null)
            return new UpdateRecoveryResult(UpdateStartupOutcome.Normal, "No unfinished update was recorded.", null);

        var running = (runningVersion ?? "").Trim();
        var timestamp = now ?? DateTimeOffset.UtcNow;

        switch (journal.Phase)
        {
            case UpdatePhase.Applying:
                if (string.Equals(running, journal.TargetVersion, StringComparison.OrdinalIgnoreCase))
                {
                    journal.Phase = UpdatePhase.Completed;
                    journal.UpdatedAt = timestamp;
                    journal.Message = journal.IsRollback
                        ? $"Rollback completed: running {running}."
                        : $"Update completed: running {running}.";
                    Write(dataRoot, journal);
                    return new UpdateRecoveryResult(
                        journal.IsRollback ? UpdateStartupOutcome.RolledBack : UpdateStartupOutcome.Updated,
                        journal.Message, journal);
                }
                if (string.Equals(running, journal.PreviousVersion, StringComparison.OrdinalIgnoreCase))
                {
                    journal.Phase = UpdatePhase.Failed;
                    journal.UpdatedAt = timestamp;
                    journal.Message = $"The update to {journal.TargetVersion} was interrupted; {running} is still running. Try the update again or roll back.";
                    Write(dataRoot, journal);
                    return new UpdateRecoveryResult(UpdateStartupOutcome.Interrupted, journal.Message, journal);
                }
                journal.Message = $"The update to {journal.TargetVersion} was interrupted, and the running version {running} matches neither the old nor the new version.";
                return new UpdateRecoveryResult(UpdateStartupOutcome.Unverified, journal.Message, journal);
            case UpdatePhase.Downloaded:
                return new UpdateRecoveryResult(UpdateStartupOutcome.Pending,
                    "A verified update is downloaded and waiting to be applied.", journal);
            case UpdatePhase.Pending:
                return new UpdateRecoveryResult(UpdateStartupOutcome.Pending,
                    "An update download was started but not verified; the running version is unchanged.", journal);
            case UpdatePhase.Completed:
                return new UpdateRecoveryResult(
                    journal.IsRollback ? UpdateStartupOutcome.RolledBack : UpdateStartupOutcome.Updated,
                    journal.Message ?? "The last update completed.", journal);
            case UpdatePhase.Failed:
                return new UpdateRecoveryResult(UpdateStartupOutcome.Failed,
                    journal.Message ?? "The last update failed; the previous version is still available.", journal);
            default:
                return new UpdateRecoveryResult(UpdateStartupOutcome.RolledBack,
                    journal.Message ?? "The last rollback completed.", journal);
        }
    }

    private static bool IsSha256(string text) =>
        text.Trim().Length == 64 && text.Trim().All(Uri.IsHexDigit);

    private static void Write(string dataRoot, UpdateJournal journal)
    {
        Directory.CreateDirectory(dataRoot);
        var path = JournalPath(dataRoot);
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(journal, Options));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}
