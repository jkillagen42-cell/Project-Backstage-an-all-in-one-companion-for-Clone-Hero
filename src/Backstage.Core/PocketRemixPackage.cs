using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstage.Core;
/// <summary>
/// The pinned description of the Pocket Remix Studio desktop installer that the coordinated
/// Windows bootstrapper may download. Backstage never bundles or re-licenses Pocket Remix; the
/// installer stays Pocket Remix's own official build and keeps its own licence and uninstaller.
/// A SHA-256 must come either from <see cref="Sha256"/> or from a checksum asset published in the
/// same official release; an empty pair means the component is unavailable and must not be offered.
/// </summary>
public sealed class PocketRemixPackageManifest
{
    public const string FormatId = "backstage-pocket-remix/1";

    public string Format { get; set; } = FormatId;
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Pinned SHA-256 of the installer, 64 hex characters. Empty when the release publishes a checksum asset.</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>Name of the checksum asset in the same release, for example SHA256SUMS.txt.</summary>
    public string? ChecksumAsset { get; set; }
    /// <summary>Pocket Remix Studio's own licence identifier, recorded so notices stay accurate.</summary>
    public string License { get; set; } = "UNLICENSED";
    public string Note { get; set; } = "";
}

public sealed record PocketRemixPackageState(bool IsAvailable, string Reason)
{
    public static PocketRemixPackageState Available(string version) =>
        new(true, "The official Pocket Remix Studio " + version + " installer can be downloaded and its SHA-256 checked.");
}

public static class PocketRemixPackageCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string Serialize(PocketRemixPackageManifest manifest) => JsonSerializer.Serialize(manifest, Options);

    public static PocketRemixPackageManifest Deserialize(string json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<PocketRemixPackageManifest>(json, Options)
                ?? throw new InvalidDataException("The Pocket Remix package manifest is empty.");
            manifest.Format = manifest.Format?.Trim() ?? "";
            manifest.Version = manifest.Version?.Trim() ?? "";
            manifest.Url = manifest.Url?.Trim() ?? "";
            manifest.Sha256 = manifest.Sha256?.Trim() ?? "";
            manifest.ChecksumAsset = string.IsNullOrWhiteSpace(manifest.ChecksumAsset) ? null : manifest.ChecksumAsset!.Trim();
            manifest.License = string.IsNullOrWhiteSpace(manifest.License) ? "UNLICENSED" : manifest.License.Trim();
            manifest.Note = manifest.Note?.Trim() ?? "";
            return manifest;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The Pocket Remix package manifest is not valid JSON: " + ex.Message, ex);
        }
    }

    /// <summary>Every problem in a manifest; an empty list means the file may be used.</summary>
    public static IReadOnlyList<string> Validate(PocketRemixPackageManifest? manifest)
    {
        var problems = new List<string>();
        if (manifest is null) { problems.Add("The Pocket Remix package manifest is required."); return problems; }
        if (!string.Equals(manifest.Format, PocketRemixPackageManifest.FormatId, StringComparison.Ordinal))
            problems.Add("The manifest format must be " + PocketRemixPackageManifest.FormatId + ".");
        if (string.IsNullOrWhiteSpace(manifest.Version)) problems.Add("The Pocket Remix version is required.");

        if (string.IsNullOrWhiteSpace(manifest.Url))
        {
            problems.Add("The official Pocket Remix installer URL is required.");
        }
        else if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            problems.Add("The Pocket Remix installer URL must use https.");
        }
        else if (!IsOfficialHost(uri.Host))
        {
            problems.Add("The Pocket Remix installer must come from its official GitHub release host, not " + uri.Host + ".");
        }

        bool pinned = !string.IsNullOrWhiteSpace(manifest.Sha256);
        if (pinned && !PocketRemixPackageVerifier.IsSha256Hex(manifest.Sha256))
            problems.Add("The pinned SHA-256 must be 64 hexadecimal characters.");
        if (!pinned && string.IsNullOrWhiteSpace(manifest.ChecksumAsset))
            problems.Add("Either a pinned SHA-256 or a published checksum asset is required; Backstage never invents a hash.");
        if (!string.IsNullOrWhiteSpace(manifest.ChecksumAsset)
            && (manifest.ChecksumAsset!.Contains('/') || manifest.ChecksumAsset.Contains('\\') || manifest.ChecksumAsset.Contains("..", StringComparison.Ordinal)))
            problems.Add("The checksum asset name must be a plain file name.");
        return problems;
    }

    /// <summary>Availability shown by the installer and the app; never true without a verifiable hash source.</summary>
    public static PocketRemixPackageState GetState(PocketRemixPackageManifest? manifest)
    {
        var problems = Validate(manifest);
        if (problems.Count > 0)
            return new PocketRemixPackageState(false, string.Join(" ", problems));
        return PocketRemixPackageState.Available(manifest!.Version);
    }

    public static bool IsOfficialHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
}

/// <summary>SHA-256 handling for the downloaded Pocket Remix installer. Pure and testable.</summary>
public static class PocketRemixPackageVerifier
{
    public static bool IsSha256Hex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value!.Length != 64) return false;
        foreach (var c in value)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        return true;
    }

    /// <summary>Case-insensitive comparison of two SHA-256 values; false if either is not a hash.</summary>
    public static bool Matches(string? expected, string? actual)
    {
        if (!IsSha256Hex(expected) || !IsSha256Hex(actual)) return false;
        return string.Equals(expected!.Trim(), actual!.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads one file's SHA-256 from a checksum file in <c>sha256sum</c> format
    /// (<c>&lt;hash&gt;  &lt;name&gt;</c>, with an optional <c>*</c> before the name).
    /// Returns null when the file has no valid entry for <paramref name="fileName"/>.
    /// </summary>
    public static string? ParseChecksumFile(string? text, string fileName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(fileName)) return null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length < 66) continue;
            var hash = line[..64];
            if (!IsSha256Hex(hash)) continue;
            var rest = line[64..].TrimStart();
            rest = rest.TrimStart('*').Trim();
            if (rest.Length == 0) continue;
            // Some tools list a path; compare on the file name only.
            var name = rest.Replace('\\', '/');
            var slash = name.LastIndexOf('/');
            if (slash >= 0) name = name[(slash + 1)..];
            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return hash.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>The file name of an official installer URL, used to look its hash up in a checksum asset.</summary>
    public static string? FileNameFromUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var name = uri.Segments.Length == 0 ? "" : uri.Segments[^1];
        name = name.Trim('/');
        return string.IsNullOrWhiteSpace(name) ? null : Uri.UnescapeDataString(name);
    }
}
