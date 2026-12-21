namespace Tav;

/// <summary>The <c>.ans</c> files in the repo, so an edit survives the next build.</summary>
public class AnsiSource
{
    public string? ResRoot { get; } = FindResRoot();

    public bool Available => ResRoot is not null;

    public IReadOnlyList<string> ListFiles()
    {
        if (ResRoot is null)
            return [];

        return Directory.GetFiles(ResRoot, "*.ans", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(ResRoot, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string ReadText(string relativePath)
    {
        string path = FullPath(relativePath);
        return File.ReadAllText(path);
    }

    public void WriteText(string relativePath, string text)
    {
        string path = FullPath(relativePath);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public string? TryReadForResource(string stem, string? subfolder)
    {
        if (ResRoot is null || string.IsNullOrWhiteSpace(stem))
            return null;

        string path = string.IsNullOrWhiteSpace(subfolder)
            ? Path.Combine(ResRoot, stem.Trim() + ".ans")
            : Path.Combine(ResRoot, subfolder.Trim(), stem.Trim() + ".ans");
        if (!File.Exists(path))
            return null;

        return File.ReadAllText(path);
    }

    private string FullPath(string relativePath)
    {
        if (ResRoot is null)
            throw new InvalidOperationException("The ANSI source folder is not available.");

        string combined = Path.GetFullPath(Path.Combine(ResRoot, relativePath));
        string root = Path.GetFullPath(ResRoot);
        if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ANSI path is outside the resource folder.");

        return combined;
    }

    public static string? FindResRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            string? dir = start;
            while (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "TavLib", "res");
                if (File.Exists(Path.Combine(candidate, "title.ans")))
                    return candidate;

                dir = Directory.GetParent(dir)?.FullName;
            }
        }

        return null;
    }
}
