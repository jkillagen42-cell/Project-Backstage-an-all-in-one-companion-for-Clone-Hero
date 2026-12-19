using System.Text;

namespace Backstage.Core;

public static class FileNames
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9",
        "LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9",
    };

    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    /// <summary>
    /// Produce a safe Windows file name from arbitrary text. Removes path separators, control
    /// characters and reserved names, trims dots and spaces, and enforces a length cap.
    /// </summary>
    public static string Sanitize(string? input, string fallback = "chart", int maxLength = 150)
    {
        if (string.IsNullOrWhiteSpace(input)) return fallback;
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Normalize(NormalizationForm.FormC))
        {
            if (char.IsControl(ch)) { sb.Append(' '); continue; }
            if (Array.IndexOf(Invalid, ch) >= 0 || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|') { sb.Append(' '); continue; }
            sb.Append(ch);
        }
        var s = sb.ToString();
        while (s.Contains("  ", StringComparison.Ordinal)) s = s.Replace("  ", " ", StringComparison.Ordinal);
        s = s.Trim(' ', '.');
        if (s.Length > maxLength) s = s[..maxLength].Trim(' ', '.');
        if (s.Length == 0) return fallback;
        var stem = s.Split('.')[0];
        if (Reserved.Contains(stem)) s = "_" + s;
        return s;
    }

    /// <summary>
    /// Build a chart file name: "Artist - Title.sng". Collisions get " (2)", " (3)"...
    /// </summary>
    public static string ForChart(string? artist, string? title, string? md5, Func<string, bool> exists)
    {
        var a = Sanitize(artist, "", 60);
        var t = Sanitize(title, "", 80);
        string baseName;
        if (a.Length > 0 && t.Length > 0) baseName = $"{a} - {t}";
        else if (t.Length > 0) baseName = t;
        else if (!string.IsNullOrWhiteSpace(md5)) baseName = Sanitize(md5, "chart", 40);
        else baseName = "chart";
        if (baseName.Length > 140) baseName = baseName[..140].Trim(' ', '.', '-');
        var candidate = baseName + ".sng";
        if (!exists(candidate)) return candidate;
        for (int i = 2; i < 10000; i++)
        {
            candidate = $"{baseName} ({i}).sng";
            if (!exists(candidate)) return candidate;
        }
        return $"{baseName} ({Guid.NewGuid():N}).sng";
    }
}
