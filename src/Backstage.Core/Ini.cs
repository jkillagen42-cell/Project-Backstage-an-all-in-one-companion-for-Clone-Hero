using System.Security.Cryptography;
using System.Text;

namespace Backstage.Core;

/// <summary>
/// Parse and edit Clone Hero's settings.ini as plain INI text. Only the requested key is changed;
/// every other line and section is kept as-is. Used by the settings backup and calibration helper.
/// </summary>
public static class Ini
{
    public static string? GetValue(string text, string section, string key)
    {
        var lines = SplitLines(text);
        string? currentSection = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }
            if (currentSection is null || !string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase)) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var k = line[..eq].Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                return line[(eq + 1)..].Trim();
        }
        return null;
    }

    public static Dictionary<string, string> GetSection(string text, string section)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? currentSection = null;
        foreach (var raw in SplitLines(text))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { currentSection = line[1..^1].Trim(); continue; }
            if (!string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase)) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            result[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return result;
    }

    /// <summary>
    /// Set a key, keeping the original line endings and all other lines unchanged. If the section
    /// or key does not exist it is appended.
    /// </summary>
    public static string SetValue(string text, string section, string key, string value)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var endsWithNewline = text.EndsWith('\n');
        var lines = SplitLines(text).ToList();

        bool sectionFound = false;
        int sectionStart = -1;
        int replaceIndex = -1;
        int sectionEnd = -1;
        string? currentSection = null;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                if (sectionFound && sectionEnd < 0) sectionEnd = i;
                currentSection = line[1..^1].Trim();
                if (string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase) && !sectionFound)
                {
                    sectionFound = true;
                    sectionStart = i;
                }
                continue;
            }
            if (sectionFound && sectionEnd < 0 && sectionStart < i)
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && string.Equals(line[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase)) replaceIndex = i;
            }
        }
        if (sectionFound && sectionEnd < 0) sectionEnd = lines.Count;

        if (replaceIndex >= 0)
        {
            lines[replaceIndex] = $"{key} = {value}";
        }
        else if (sectionFound)
        {
            // Insert at the end of the section, before trailing blank lines.
            int insertAt = sectionEnd;
            while (insertAt > sectionStart + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;
            lines.Insert(insertAt, $"{key} = {value}");
        }
        else
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key} = {value}");
        }

        var result = string.Join(newline, lines);
        if (endsWithNewline) result += newline;
        return result;
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
    }

    /// <summary>Read [directories] path0..pathN that are not empty.</summary>
    public static List<string> GetSongPaths(string settingsText)
    {
        var list = new List<string>();
        var dirs = GetSection(settingsText, "directories");
        for (int i = 0; i < 64; i++)
        {
            if (dirs.TryGetValue("path" + i, out var p) && !string.IsNullOrWhiteSpace(p)) list.Add(p.Trim());
        }
        return list;
    }
}

public static class Hashing
{
    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public static string Sha256Text(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
