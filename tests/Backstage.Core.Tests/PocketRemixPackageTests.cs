using Backstage.Core;
using Xunit;

namespace Backstage.Core.Tests;

public class PocketRemixPackageTests
{
    private static PocketRemixPackageManifest Manifest(string sha = "") => new()
    {
        Version = "2.7.0",
        Url = "https://github.com/jkillagen42-cell/Pocket-Remix-Studio/releases/download/v2.7.0/Pocket-Remix-Studio-Setup-2.7.0-x64.exe",
        Sha256 = sha,
        ChecksumAsset = string.IsNullOrEmpty(sha) ? "SHA256SUMS.txt" : null,
    };

    [Fact]
    public void Manifest_round_trips_and_validates_an_official_release()
    {
        var manifest = Manifest(new string('a', 64));
        var back = PocketRemixPackageCodec.Deserialize(PocketRemixPackageCodec.Serialize(manifest));

        Assert.Empty(PocketRemixPackageCodec.Validate(back));
        Assert.Equal("2.7.0", back.Version);
        Assert.Equal("UNLICENSED", back.License);
        Assert.True(PocketRemixPackageCodec.GetState(back).IsAvailable);
        Assert.Throws<InvalidDataException>(() => PocketRemixPackageCodec.Deserialize("not json"));
    }

    [Fact]
    public void Manifest_rejects_insecure_or_unofficial_sources()
    {
        var http = Manifest(new string('a', 64));
        http.Url = http.Url.Replace("https://", "http://", StringComparison.Ordinal);
        Assert.Contains(PocketRemixPackageCodec.Validate(http), p => p.Contains("https"));

        var elsewhere = Manifest(new string('a', 64));
        elsewhere.Url = "https://example.com/setup.exe";
        Assert.Contains(PocketRemixPackageCodec.Validate(elsewhere), p => p.Contains("official GitHub release host"));

        var wrongFormat = Manifest(new string('a', 64));
        wrongFormat.Format = "something-else";
        Assert.Contains(PocketRemixPackageCodec.Validate(wrongFormat), p => p.Contains("format"));

        var noVersion = Manifest(new string('a', 64));
        noVersion.Version = "";
        Assert.Contains(PocketRemixPackageCodec.Validate(noVersion), p => p.Contains("version"));
    }

    [Fact]
    public void Empty_hash_needs_a_published_checksum_and_is_never_invented()
    {
        var neither = Manifest();
        neither.ChecksumAsset = null;
        var problems = PocketRemixPackageCodec.Validate(neither);
        Assert.Contains(problems, p => p.Contains("never invents a hash"));
        Assert.False(PocketRemixPackageCodec.GetState(neither).IsAvailable);

        var shortHash = Manifest("abc");
        shortHash.ChecksumAsset = null;
        Assert.Contains(PocketRemixPackageCodec.Validate(shortHash), p => p.Contains("64 hexadecimal"));

        var checksumName = Manifest();
        checksumName.ChecksumAsset = "../SHA256SUMS.txt";
        Assert.Contains(PocketRemixPackageCodec.Validate(checksumName), p => p.Contains("plain file name"));
        var published = Manifest();
        Assert.Empty(PocketRemixPackageCodec.Validate(published));
        Assert.True(PocketRemixPackageCodec.GetState(published).IsAvailable);
    }

    [Fact]
    public void Checksum_file_entries_are_parsed_for_the_official_installer()
    {
        var hash = new string('b', 64);
        var text = "\n" + new string('c', 64) + "  other.exe\n" + hash + "  Pocket-Remix-Studio-Setup-2.7.0-x64.exe\n";

        Assert.Equal(hash, PocketRemixPackageVerifier.ParseChecksumFile(text, "Pocket-Remix-Studio-Setup-2.7.0-x64.exe"));
        Assert.Equal(hash, PocketRemixPackageVerifier.ParseChecksumFile(text, "pocket-remix-studio-setup-2.7.0-X64.EXE"));
        Assert.Equal(hash, PocketRemixPackageVerifier.ParseChecksumFile(hash + " *dist/Pocket-Remix-Studio-Setup-2.7.0-x64.exe", "Pocket-Remix-Studio-Setup-2.7.0-x64.exe"));
        Assert.Null(PocketRemixPackageVerifier.ParseChecksumFile(text, "Pocket-Remix-Studio-Setup-9.9.9-x64.exe"));
        Assert.Null(PocketRemixPackageVerifier.ParseChecksumFile("garbage", "x.exe"));
        Assert.Null(PocketRemixPackageVerifier.ParseChecksumFile(null, "x.exe"));
        Assert.Null(PocketRemixPackageVerifier.ParseChecksumFile(text, ""));
    }

    [Fact]
    public void Sha256_comparison_is_strict_and_case_insensitive()
    {
        var hash = new string('d', 64);
        Assert.True(PocketRemixPackageVerifier.IsSha256Hex(hash));
        Assert.True(PocketRemixPackageVerifier.IsSha256Hex(hash.ToUpperInvariant()));
        Assert.False(PocketRemixPackageVerifier.IsSha256Hex(new string('d', 63)));
        Assert.False(PocketRemixPackageVerifier.IsSha256Hex(new string('g', 64)));
        Assert.False(PocketRemixPackageVerifier.IsSha256Hex(null));

        Assert.True(PocketRemixPackageVerifier.Matches(hash, hash.ToUpperInvariant()));
        Assert.False(PocketRemixPackageVerifier.Matches(hash, new string('e', 64)));
        Assert.False(PocketRemixPackageVerifier.Matches("", hash));
        Assert.False(PocketRemixPackageVerifier.Matches(hash, null));
    }

    [Fact]
    public void Installer_file_name_comes_from_the_official_url()
    {
        Assert.Equal("Pocket-Remix-Studio-Setup-2.7.0-x64.exe",
            PocketRemixPackageVerifier.FileNameFromUrl("https://github.com/o/r/releases/download/v2.7.0/Pocket-Remix-Studio-Setup-2.7.0-x64.exe"));
        Assert.Null(PocketRemixPackageVerifier.FileNameFromUrl("not a url"));
        Assert.Null(PocketRemixPackageVerifier.FileNameFromUrl("https://github.com/"));
    }

    [Fact]
    public void The_shipped_installer_manifest_is_valid()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? manifestPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "installer", "pocket-remix-manifest.json");
            if (File.Exists(candidate)) { manifestPath = candidate; break; }
            dir = dir.Parent;
        }
        Assert.NotNull(manifestPath);

        var manifest = PocketRemixPackageCodec.Deserialize(File.ReadAllText(manifestPath!));
        Assert.Empty(PocketRemixPackageCodec.Validate(manifest));
        Assert.Equal("UNLICENSED", manifest.License);
        Assert.StartsWith("https://github.com/", manifest.Url);
        // The official release must supply its own hash source; Backstage never invents one.
        Assert.True(!string.IsNullOrWhiteSpace(manifest.Sha256) || !string.IsNullOrWhiteSpace(manifest.ChecksumAsset));
    }
}
