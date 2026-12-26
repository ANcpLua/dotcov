using static System.FormattableString;

namespace DotCov.Formatters;

/// <summary>
/// Line numbers spelled as comma-separated runs, e.g. <c>21,23-24</c>: the form every format uses
/// for uncovered lines, a fraction of the tokens a number array costs.
/// </summary>
[Fprog.FunctionalCore]
internal static class LineRanges
{
    internal static string Format(IEnumerable<int> lines)
    {
        var ranges = new List<string>();
        int? start = null;
        var end = 0;
        foreach (var line in lines.Order())
        {
            // A repeated number extends nothing; the next one up extends the run.
            if (start is not null && (line <= end || line == end + 1))
            {
                end = Math.Max(end, line);
                continue;
            }

            if (start is { } s) ranges.Add(FormatRange(s, end));
            start = end = line;
        }

        if (start is { } last) ranges.Add(FormatRange(last, end));
        return string.Join(",", ranges);
    }

    private static string FormatRange(int start, int end) =>
        start == end ? Invariant($"{start}") : Invariant($"{start}-{end}");

    /// <summary>Partially covered branch lines as <c>20 (1/2), 26 (0/4)</c>.</summary>
    internal static string Branches(IReadOnlyList<BranchDetail> branches) =>
        string.Join(", ", branches.Select(static b => Invariant($"{b.Line} ({b.Covered}/{b.Total})")));
}
