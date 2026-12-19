using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class UpdateRecoveryTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    [Fact]
    public void Interrupted_update_is_detected_and_a_retry_can_complete()
    {
        var dir = TempDir();
        try
        {
            var release = Path.Combine(dir, "backstage-0.1.1-setup.exe");
            File.WriteAllText(release, "synthetic release bytes");
            var hash = Hashing.Sha256File(release);
            var dataRoot = Path.Combine(dir, "data");
            var start = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

            var journal = UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1", hash, now: start);
            Assert.Equal(UpdatePhase.Pending, journal.Phase);
            var verified = UpdateRecovery.VerifyDownloaded(dataRoot, release, start);
            Assert.True(verified.IsVerified);
            Assert.Equal(UpdatePhase.Downloaded, verified.Journal!.Phase);
            Assert.True(UpdateRecovery.MarkApplying(dataRoot, start));

            var interrupted = UpdateRecovery.CompleteStartup(dataRoot, "0.1.0", start.AddMinutes(1));
            Assert.Equal(UpdateStartupOutcome.Interrupted, interrupted.Outcome);
            Assert.Contains("interrupted", interrupted.Message);
            Assert.Equal(UpdatePhase.Failed, interrupted.Journal!.Phase);

            journal = UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1", hash, now: start.AddMinutes(2));
            Assert.Equal(UpdatePhase.Pending, journal.Phase);
            Assert.True(UpdateRecovery.VerifyDownloaded(dataRoot, release, start.AddMinutes(2)).IsVerified);
            Assert.True(UpdateRecovery.MarkApplying(dataRoot, start.AddMinutes(2)));
            var updated = UpdateRecovery.CompleteStartup(dataRoot, "0.1.1", start.AddMinutes(3));
            Assert.Equal(UpdateStartupOutcome.Updated, updated.Outcome);
            Assert.Equal(UpdatePhase.Completed, updated.Journal!.Phase);
            Assert.Contains("Update completed", updated.Message);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Corrupt_missing_and_unhashed_releases_are_handled_safely()
    {
        var dir = TempDir();
        try
        {
            var dataRoot = Path.Combine(dir, "data");
            var release = Path.Combine(dir, "release.bin");
            File.WriteAllText(release, "tampered bytes");

            UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1", new string('0', 64));
            var mismatch = UpdateRecovery.VerifyDownloaded(dataRoot, release);
            Assert.False(mismatch.IsVerified);
            Assert.Equal(UpdatePhase.Failed, mismatch.Journal!.Phase);
            Assert.Contains("does not match", mismatch.Message);
            Assert.False(UpdateRecovery.MarkApplying(dataRoot));

            UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1", new string('a', 64));
            var missing = UpdateRecovery.VerifyDownloaded(dataRoot, Path.Combine(dir, "missing.bin"));
            Assert.False(missing.IsVerified);
            Assert.Contains("not found", missing.Message);
            Assert.False(UpdateRecovery.MarkApplying(dataRoot));

            UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1");
            var unverified = UpdateRecovery.VerifyDownloaded(dataRoot, release);
            Assert.False(unverified.IsVerified);
            Assert.Equal(UpdatePhase.Downloaded, unverified.Journal!.Phase);
            Assert.Equal(Hashing.Sha256File(release), unverified.Journal.DownloadedSha256);
            Assert.Contains("unverified", unverified.Message);

            Assert.Throws<InvalidDataException>(() => UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.1", "not-a-hash"));
            Assert.Throws<InvalidDataException>(() => UpdateRecovery.Begin(dataRoot, "0.1.1", "0.1.0"));
            Assert.Throws<InvalidDataException>(() => UpdateRecovery.Begin(dataRoot, "0.1.0", "0.1.0", isRollback: true));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Rollback_to_an_older_version_is_recorded_and_verified()
    {
        var dir = TempDir();
        try
        {
            var release = Path.Combine(dir, "backstage-0.1.0-setup.exe");
            File.WriteAllText(release, "older synthetic release");
            var dataRoot = Path.Combine(dir, "data");
            var hash = Hashing.Sha256File(release);

            UpdateRecovery.Begin(dataRoot, "0.1.1", "0.1.0", hash, isRollback: true);
            Assert.True(UpdateRecovery.VerifyDownloaded(dataRoot, release).IsVerified);
            Assert.True(UpdateRecovery.MarkApplying(dataRoot));
            var result = UpdateRecovery.CompleteStartup(dataRoot, "0.1.0");
            Assert.Equal(UpdateStartupOutcome.RolledBack, result.Outcome);
            Assert.Contains("Rollback completed", result.Message);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Settings_and_library_survive_uninstall_and_reinstall_in_isolated_folders()
    {
        var dir = TempDir();
        try
        {
            var dataRoot = Path.Combine(dir, "BackstageData");
            var installDir = Path.Combine(dir, "app-0.1.0");
            Directory.CreateDirectory(installDir);
            File.WriteAllText(Path.Combine(installDir, "Backstage.exe"), "synthetic app binary");

            var settings = new SettingsStore(Path.Combine(dataRoot, "config.json"));
            var exePath = Path.Combine(dir, "Clone Hero", "Clone Hero.exe");
            settings.Save(new BackstageConfig { CloneHeroExePath = exePath, GuitarModel = "Stratocaster" });
            using (var store = LibraryStore.Open(Path.Combine(dataRoot, "library.db")))
            {
                store.UpsertInstalled(new InstalledChart
                {
                    FileName = "A - B.sng",
                    FullPath = Path.Combine(dir, "Songs", "A - B.sng"),
                    Md5 = new string('b', 32),
                    Name = "B",
                    Artist = "A",
                    SizeBytes = 10,
                    InstalledAt = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero),
                });
            }

            Directory.Delete(installDir, recursive: true);
            Directory.CreateDirectory(installDir);

            var reloaded = settings.Load();
            Assert.Equal("Stratocaster", reloaded.GuitarModel);
            Assert.Equal(exePath, reloaded.CloneHeroExePath);
            using (var reopened = LibraryStore.Open(Path.Combine(dataRoot, "library.db")))
            {
                var installed = reopened.GetInstalled();
                Assert.Single(installed);
                Assert.Equal("B", installed[0].Name);
            }
            Assert.Equal(UpdateStartupOutcome.Normal,
                UpdateRecovery.CompleteStartup(dataRoot, "0.1.1").Outcome);
        }
        finally
        {
            TryDelete(dir);
        }
    }
}
