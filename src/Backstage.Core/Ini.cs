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
        var lines = SplitLinesWithEndings(text);
        var newline = lines.Select(line => line.Ending).FirstOrDefault(ending => ending.Length > 0) ?? "\n";
        var endsWithNewline = text.EndsWith('\n') || text.EndsWith('\r');

        bool sectionFound = false;
        int sectionStart = -1;
        int replaceIndex = -1;
        int sectionEnd = -1;
        string? currentSection = null;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Text.Trim();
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
            lines[replaceIndex] = lines[replaceIndex] with { Text = $"{key} = {value}" };
        }
        else if (sectionFound)
        {
            // Insert at the end of the section, before trailing blank lines.
            int insertAt = sectionEnd;
            while (insertAt > sectionStart + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1].Text)) insertAt--;
            if (insertAt > 0 && lines[insertAt - 1].Ending.Length == 0)
                lines[insertAt - 1] = lines[insertAt - 1] with { Ending = newline };
            var ending = insertAt < lines.Count || endsWithNewline ? newline : "";
            lines.Insert(insertAt, new IniLine($"{key} = {value}", ending));
        }
        else
        {
            if (lines.Count > 0)
            {
                if (lines[^1].Ending.Length == 0)
                    lines[^1] = lines[^1] with { Ending = newline };
                if (!endsWithNewline && !string.IsNullOrWhiteSpace(lines[^1].Text))
                    lines.Add(new IniLine("", newline));
            }
            lines.Add(new IniLine($"[{section}]", newline));
            lines.Add(new IniLine($"{key} = {value}", endsWithNewline ? newline : ""));
        }

        return string.Concat(lines.Select(line => line.Text + line.Ending));
    }

    private readonly record struct IniLine(string Text, string Ending);

    private static List<IniLine> SplitLinesWithEndings(string text)
    {
        var lines = new List<IniLine>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\r' or '\n')) continue;
            var ending = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : text[i].ToString();
            lines.Add(new IniLine(text[start..i], ending));
            if (ending.Length == 2) i++;
            start = i + 1;
        }
        if (start < text.Length) lines.Add(new IniLine(text[start..], ""));
        return lines;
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
