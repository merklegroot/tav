namespace Tav;

/// <summary>
/// Reads line-based ASCII art from <c>TavLib/res</c> when that folder is on disk, otherwise from the embedded <c>.ans</c> files.
/// </summary>
public static class EmbeddedImgTxtResource
{
    public static IEnumerable<string> ReadLines(string stem, string? resSubfolder = null, bool trimBlankEdges = true)
    {
        if (string.IsNullOrWhiteSpace(stem))
            yield break;

        var trimmedStem = stem.Trim();
        string? disk = new AnsiSource().TryReadForResource(trimmedStem, resSubfolder);
        var lines = new List<string>();
        if (disk is not null)
        {
            using var diskReader = new StringReader(disk);
            string? diskLine;
            while ((diskLine = diskReader.ReadLine()) is not null)
                lines.Add(diskLine);
        }
        else
        {
            var assembly = typeof(EmbeddedImgTxtResource).Assembly;
            var suffix = string.IsNullOrWhiteSpace(resSubfolder)
                ? $"{trimmedStem}.ans"
                : $"{ResourceSubfolderPrefix(resSubfolder)}{trimmedStem}.ans";
            var name = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (name is null)
                yield break;

            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                yield break;

            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
                lines.Add(line);
        }

        if (trimBlankEdges)
        {
            while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
                lines.RemoveAt(0);
            while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
                lines.RemoveAt(lines.Count - 1);
        }

        foreach (string l in lines)
            yield return l;
    }

    /// <summary>Maps <c>res/foo/bar/</c> layout to dotted manifest suffix <c>foo.bar.</c></summary>
    private static string ResourceSubfolderPrefix(string resSubfolder)
    {
        var segments = resSubfolder.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return segments.Length == 0 ? "" : string.Join('.', segments) + ".";
    }
}
