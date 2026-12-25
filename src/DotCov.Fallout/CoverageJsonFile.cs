using System.Diagnostics.CodeAnalysis;

namespace DotCov.Fallout;

/// <summary>
/// Writes the gate's JSON document to the <c>JsonPath</c> file. Rendering stays in DotCov; this
/// only creates the directory and writes, reporting a failure to the caller, which decides what
/// it costs — the same contract as <see cref="CoverageBadge"/>.
/// </summary>
internal static class CoverageJsonFile
{
    public static bool TryWrite(string path, string json, [NotNullWhen(false)] out string? error,
        string basePath)
    {
        try
        {
            var resolved = Path.GetFullPath(path, basePath);
            if (Path.GetDirectoryName(resolved) is { Length: > 0 } dir)
                Directory.CreateDirectory(dir);
            File.WriteAllText(resolved, json);
            error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = e.Message;
            return false;
        }
    }
}
