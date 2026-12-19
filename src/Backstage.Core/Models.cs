using System.Text.Json.Serialization;

namespace Backstage.Core;

/// <summary>
/// One chart as returned by Chorus Encore API v1. Fields are mapped from the API response.
/// </summary>
public sealed class ChartResult
{
    [JsonPropertyName("chartId")]
    public string? ChartId { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("chartHash")]
    public string? ChartHash { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("artist")]
    public string? Artist { get; set; }

    [JsonPropertyName("album")]
    public string? Album { get; set; }

    [JsonPropertyName("genre")]
    public string? Genre { get; set; }

    [JsonPropertyName("year")]
    public string? Year { get; set; }

    [JsonPropertyName("charter")]
    public string? Charter { get; set; }

    [JsonPropertyName("song_length")]
    public long? SongLengthMs { get; set; }

    [JsonPropertyName("albumArtMd5")]
    public string? AlbumArtMd5 { get; set; }

    [JsonPropertyName("diff_guitar")]
    public int? DiffGuitar { get; set; }

    [JsonPropertyName("diff_bass")]
    public int? DiffBass { get; set; }

    [JsonPropertyName("diff_drums")]
    public int? DiffDrums { get; set; }

    [JsonPropertyName("diff_keys")]
    public int? DiffKeys { get; set; }

    [JsonPropertyName("diff_guitarghl")]
    public int? DiffGuitarGhl { get; set; }

    [JsonPropertyName("hasVideoBackground")]
    public bool HasVideoBackground { get; set; }

    [JsonPropertyName("modifiedTime")]
    public string? ModifiedTime { get; set; }

    [JsonPropertyName("folderIssues")]
    public string[]? FolderIssues { get; set; }

    [JsonPropertyName("metadataIssues")]
    public string[]? MetadataIssues { get; set; }

    [JsonPropertyName("notesData")]
    public NotesData? NotesData { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "(untitled)" : Name!;

    [JsonIgnore]
    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "Unknown artist" : Artist!;

    [JsonIgnore]
    public string DisplayCharter => string.IsNullOrWhiteSpace(Charter) ? "Unknown charter" : Charter!;

    [JsonIgnore]
    public bool HasIssues => (NotesData?.ChartIssues is { Length: > 0 })
        || (FolderIssues is { Length: > 0 })
        || (MetadataIssues is { Length: > 0 });

    /// <summary>Album art URL on files.enchor.us, or null if unknown.</summary>
    [JsonIgnore]
    public string? AlbumArtUrl => string.IsNullOrWhiteSpace(AlbumArtMd5) ? null : $"https://files.enchor.us/{AlbumArtMd5}.jpg";

    /// <summary>Chart file URL for a given md5, or null if unknown.</summary>
    [JsonIgnore]
    public string? GetSngUrl(bool noVideo = false)
    {
        if (string.IsNullOrWhiteSpace(Md5)) return null;
        return noVideo ? $"https://files.enchor.us/{Md5}_novideo.sng" : $"https://files.enchor.us/{Md5}.sng";
    }
}

public sealed class NotesData
{
    [JsonPropertyName("chartIssues")]
    public string[]? ChartIssues { get; set; }

    [JsonPropertyName("issues")]
    public string[]? Issues { get; set; }

    [JsonPropertyName("instruments")]
    public string[]? Instruments { get; set; }

    [JsonPropertyName("hasSoloSections")]
    public bool HasSoloSections { get; set; }

    [JsonPropertyName("hasLyrics")]
    public bool HasLyrics { get; set; }

    [JsonPropertyName("hasVocals")]
    public bool HasVocals { get; set; }

    [JsonPropertyName("hasTapNotes")]
    public bool HasTapNotes { get; set; }

    [JsonPropertyName("hasOpenNotes")]
    public bool HasOpenNotes { get; set; }

    [JsonPropertyName("hasForcedNotes")]
    public bool HasForcedNotes { get; set; }

    [JsonPropertyName("has2xKick")]
    public bool Has2xKick { get; set; }
}

/// <summary>Response envelope of POST /v1/search and /v1/search/advanced.</summary>
public sealed class SearchResponse
{
    [JsonPropertyName("found")]
    public int Found { get; set; }

    [JsonPropertyName("out_of")]
    public int OutOf { get; set; }

    [JsonPropertyName("page")]
    public int Page { get; set; }

    [JsonPropertyName("data")]
    public List<ChartResult> Data { get; set; } = new();

    [JsonPropertyName("search_time_ms")]
    public double SearchTimeMs { get; set; }

    /// <summary>Some error responses list problems here.</summary>
    [JsonPropertyName("problems")]
    public List<string>? Problems { get; set; }

    [JsonPropertyName("errors")]
    public List<string>? Errors { get; set; }
}

/// <summary>A chart the user has installed locally.</summary>
public sealed class InstalledChart
{
    public string FileName { get; set; } = "";
    public string FullPath { get; set; } = "";
    public string? Md5 { get; set; }
    public string? Name { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public string? Genre { get; set; }
    public string? Year { get; set; }
    public string? Charter { get; set; }
    public long? SongLengthMs { get; set; }
    public long SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public DateTimeOffset InstalledAt { get; set; }
}
