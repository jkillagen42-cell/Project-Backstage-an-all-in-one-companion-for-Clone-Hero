using Backstage.Core;
using Velopack;
using Velopack.Sources;

namespace Backstage.Platform;

public sealed record UpdateCheckResult(bool IsUpdate, bool IsDowngrade, string? CurrentVersion, string? TargetVersion, string? FileName, string? Notes, string Message);

public sealed record UpdateApplyResult(bool Applied, string Message);

/// <summary>
/// Backstage's own updates through Velopack and GitHub Releases of this repository.
/// </summary>
public sealed class VelopackUpdateService
{
    public const string RepoUrl = "https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero";
    public const string AppId = "ProjectBackstage";

    private IUpdateSource Source(bool includePrerelease = false) => new GithubSource(RepoUrl, null, includePrerelease);

    public bool IsInstalled
    {
        get
        {
            try { return new UpdateManager(Source()).IsInstalled; }
            catch { return false; }
        }
    }

    public string? CurrentVersion
    {
        get
        {
            try { return new UpdateManager(Source()).CurrentVersion?.ToString(); }
            catch { return null; }
        }
    }

    /// <summary>Check GitHub Releases for a newer stable version. Returns the result; never throws.</summary>
    public async Task<UpdateCheckResult> CheckAsync(string? channel = null, CancellationToken ct = default)
    {
        try
        {
            var options = new UpdateOptions { ExplicitChannel = string.IsNullOrWhiteSpace(channel) || channel == "stable" ? null : channel };
            var mgr = new UpdateManager(Source(includePrerelease: false), options);
            if (!mgr.IsInstalled)
                return new UpdateCheckResult(false, false, mgr.CurrentVersion?.ToString(), null, null, null,
                    "This copy is not installed by Setup.exe, so in-place updates are not available here. Install Backstage from the Setup file on GitHub Releases.");

            var info = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info is null)
                return new UpdateCheckResult(false, false, mgr.CurrentVersion?.ToString(), null, null, null,
                    $"You are up to date ({mgr.CurrentVersion}).");

            return new UpdateCheckResult(true, info.IsDowngrade, mgr.CurrentVersion?.ToString(), info.TargetFullRelease.Version.ToString(),
                info.TargetFullRelease.FileName, info.TargetFullRelease.NotesMarkdown,
                $"Update {info.TargetFullRelease.Version} is available (you have {mgr.CurrentVersion}).");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, CurrentVersion, null, null, null, "Update check failed: " + ex.Message);
        }
    }

    /// <summary>Download the newest update and restart the app into it (normal update path).</summary>
    public async Task<UpdateApplyResult> DownloadAndRestartAsync(Action<int>? progress = null, CancellationToken ct = default)
    {
        try
        {
            var mgr = new UpdateManager(Source());
            var info = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info is null) return new UpdateApplyResult(false, "No update is available.");

            // Record the update attempt so an abrupt termination during the restart is detected
            // on the next startup. Journaling problems must never block the update itself.
            var currentVersion = mgr.CurrentVersion?.ToString();
            var targetVersion = info.TargetFullRelease.Version.ToString();
            try
            {
                if (!string.IsNullOrWhiteSpace(currentVersion))
                    UpdateRecovery.Begin(BackstagePaths.DataRoot, currentVersion, targetVersion);
            }
            catch { /* journaling is best-effort */ }

            await mgr.DownloadUpdatesAsync(info, progress, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested)
            {
                try { if (!string.IsNullOrWhiteSpace(currentVersion)) UpdateRecovery.MarkApplying(BackstagePaths.DataRoot); }
                catch { /* journaling is best-effort */ }
                mgr.ApplyUpdatesAndRestart(info.TargetFullRelease);
                return new UpdateApplyResult(true, $"Restarting to {info.TargetFullRelease.Version}.");
            }
            return new UpdateApplyResult(false, "Update download cancelled.");
        }
        catch (Exception ex)
        {
            return new UpdateApplyResult(false, "Update failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Roll back to the newest release older than the installed version using Velopack's release
    /// feed: pick the latest VelopackAssetType.Full with version &lt; current, create
    /// UpdateInfo(asset, isDowngrade: true), download, then apply and restart.
    /// </summary>
    public async Task<UpdateApplyResult> RollbackAsync(string? targetVersion = null, Action<int>? progress = null, CancellationToken ct = default)
    {
        try
        {
            var mgr = new UpdateManager(Source());
            if (!mgr.IsInstalled) return new UpdateApplyResult(false, "Rollback needs an installed (Setup.exe) copy of Backstage.");
            var current = mgr.CurrentVersion;
            if (current is null) return new UpdateApplyResult(false, "Current version is unknown.");

            var previous = await PreviousFullReleaseAsync(current.ToString(), targetVersion, ct).ConfigureAwait(false);
            if (previous is null) return new UpdateApplyResult(false, "No older full release was found on GitHub Releases.");

            var options = new UpdateOptions { AllowVersionDowngrade = true, ExplicitChannel = null };
            var downgradeMgr = new UpdateManager(Source(), options);
            var info = new UpdateInfo(previous, isDowngrade: true);
            try
            {
                UpdateRecovery.Begin(BackstagePaths.DataRoot, current.ToString(), previous.Version.ToString(), isRollback: true);
            }
            catch { /* journaling is best-effort */ }
            await downgradeMgr.DownloadUpdatesAsync(info, progress, ct).ConfigureAwait(false);
            try { UpdateRecovery.MarkApplying(BackstagePaths.DataRoot); }
            catch { /* journaling is best-effort */ }
            downgradeMgr.ApplyUpdatesAndRestart(previous);
            return new UpdateApplyResult(true, $"Rolling back to {previous.Version}.");
        }
        catch (Exception ex)
        {
            return new UpdateApplyResult(false, "Rollback failed: " + ex.Message);
        }
    }

    private async Task<VelopackAsset?> PreviousFullReleaseAsync(string currentVersion, string? targetVersion, CancellationToken ct)
    {
        var source = Source();
        var feed = await source.GetReleaseFeed(NullLogger.Instance, AppId, "win", null, null).ConfigureAwait(false);
        var current = Velopack.SemanticVersion.Parse(currentVersion);
        var wanted = targetVersion is null ? null : Velopack.SemanticVersion.Parse(targetVersion);
        var older = feed.Assets
            .Where(a => a.Type == VelopackAssetType.Full && a.Version < current)
            .OrderByDescending(a => a.Version)
            .ToList();
        if (wanted is not null) return older.FirstOrDefault(a => a.Version == wanted);
        return older.FirstOrDefault();
    }

    private sealed class NullLogger : Velopack.Logging.IVelopackLogger
    {
        public static readonly NullLogger Instance = new();
        public void Log(Velopack.Logging.VelopackLogLevel logLevel, string? message, Exception? exception = null) { }
    }
}
