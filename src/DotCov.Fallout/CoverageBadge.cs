using System.Diagnostics.CodeAnalysis;
using DotCov.Formatters;

namespace DotCov.Fallout;

/// <summary>
/// Writes the evaluated gate as <see cref="BadgeFormatter.SvgFileName"/> and
/// <see cref="BadgeFormatter.JsonFileName"/>. Rendering stays in DotCov; this only creates the
/// directory and writes, reporting a failure to the caller, which decides what it costs.
/// </summary>
internal static class CoverageBadge
{
    public static bool TryWrite(string directory, GateResult gate, [NotNullWhen(false)] out string? error,
        string basePath)
    {
        var svg = BadgeFormatter.Svg(gate);
        var json = BadgeFormatter.ShieldsJson(gate);
        try
        {
            var resolved = Path.GetFullPath(directory, basePath);
            Directory.CreateDirectory(resolved);
            File.WriteAllText(Path.Combine(resolved, BadgeFormatter.SvgFileName), svg);
            File.WriteAllText(Path.Combine(resolved, BadgeFormatter.JsonFileName), json);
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
