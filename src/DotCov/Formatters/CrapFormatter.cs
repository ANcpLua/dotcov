using System.Globalization;
using System.Text;
using static System.FormattableString;

namespace DotCov.Formatters;

/// <summary>
/// Renders a <see cref="CrapReport"/> + <see cref="CrapGateResult"/> as a worst-first method
/// table (terminal), JSON (machines), or markdown (PR summaries). All numeric rendering is
/// invariant-formatted — same locale-proof contract as the other formatters — and offender
/// highlighting routes through the same threshold comparison as the verdict
/// (<see cref="CrapAnalysis.Exceeds"/>), so display and exit code can never drift.
/// </summary>
public static class CrapFormatter
{
    public static string Format(CrapReport report, CrapGateResult gate, int? top = null) =>
        Format(report, gate, top, color: false);

    public static string Format(CrapReport report, CrapGateResult gate, int? top, bool color)
    {
        var pen = new AnsiPen(color);
        var sb = new StringBuilder();
        var rows = WorstFirst(report, top);
        var maxName = Math.Max("Method".Length, rows.Count > 0 ? rows.Max(static m => m.Method.Length) : 0);

        // Location last and unpadded: file:line is what an editor or agent jumps to.
        var headerPlain = $"{"Method".PadRight(maxName)}  {"Comp",5}  {"Cov %",8}  {"CRAP",8}  Location";
        sb.AppendLine(pen.Bold(pen.Cyan(headerPlain)));
        sb.AppendLine(pen.Dim(new string('-', headerPlain.Length)));

        foreach (var m in rows)
        {
            var over = CrapAnalysis.Exceeds(m.Score, gate.MaxCrap);
            // One rounding rule with the verdict line (CrapGateResult.ToString): an offender rounds up.
            var crapCell = Invariant($"{CrapAnalysis.DisplayScore(m.Score, gate.MaxCrap),8:F1}");
            sb.AppendLine(
                $"{m.Method.PadRight(maxName)}  " +
                Invariant($"{m.Complexity,5}  ") +
                Invariant($"{m.Coverage * 100,7:F1}%  ") +
                (over ? pen.Red(crapCell) : pen.Green(crapCell)) +
                $"  {Location(m)}");
        }

        sb.AppendLine(pen.Dim(new string('-', headerPlain.Length)));
        if (top is { } t && report.Methods.Count > t)
            sb.AppendLine(pen.Dim(Invariant($"... {report.Methods.Count - t} more methods below (--top {t})")));

        sb.Append(RenderHonestyTrailers(report, pen));
        return sb.ToString();
    }

    public static string FormatMarkdown(CrapReport report, CrapGateResult gate, int? top = null)
    {
        var sb = new StringBuilder();
        sb.Append(RenderMarkdownHeader(gate));
        sb.Append(RenderMarkdownTable(report, gate, top));
        sb.Append(RenderMarkdownHonestyTrailers(report));

        // Backticked one-line verdict CI logs grep for — rendered here, from the same gate as
        // badge and rows, never spliced on by callers. Same shape as the check summary.
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"`{gate}`");
        return sb.ToString();
    }

    private static string RenderMarkdownHeader(CrapGateResult gate)
    {
        var badge = gate.Outcome switch
        {
            GateOutcome.Pass => " ✅",
            GateOutcome.Fail => " ❌",
            _ => " ⚠️",
        };

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"## CRAP Report{badge}");
        sb.AppendLine();
        sb.AppendLine(Invariant($"**Threshold:** max CRAP {gate.MaxCrap} — CRAP(m) = comp² · (1 − cov)³ + comp"));
        if (gate.Outcome is GateOutcome.NoData or GateOutcome.Disabled)
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"> **No verdict:** {gate.Reason}.");
            sb.AppendLine();   // close the blockquote against CommonMark lazy continuation, as MarkdownFormatter does
        }
        return sb.ToString();
    }

    private static string RenderMarkdownTable(CrapReport report, CrapGateResult gate, int? top)
    {
        var rows = WorstFirst(report, top);
        if (rows.Count is 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("| Method | Comp | Cov % | CRAP | Location |");
        sb.AppendLine("|--------|-----:|------:|-----:|----------|");
        foreach (var m in rows)
        {
            var over = CrapAnalysis.Exceeds(m.Score, gate.MaxCrap);
            sb.AppendLine(Invariant(
                $"| {MarkdownFormatter.TableCode(m.Method)} | {m.Complexity} | {m.Coverage * 100:F1}% | {CrapAnalysis.DisplayScore(m.Score, gate.MaxCrap):F1}{(over ? " ❌" : "")} | {MarkdownFormatter.TableCode(Location(m))} |"));
        }
        if (top is { } t && report.Methods.Count > t)
        {
            sb.AppendLine();
            sb.AppendLine(Invariant($"_… {report.Methods.Count - t} more methods below (top {t} shown; the gate evaluates all)._"));
        }
        return sb.ToString();
    }

    private static string RenderMarkdownHonestyTrailers(CrapReport report)
    {
        var sb = new StringBuilder();
        if (report.Unscored.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Unscored methods (no complexity source)");
            sb.AppendLine();
            foreach (var u in report.Unscored)
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {MarkdownFormatter.Code(u.Method)} — {u.Reason}");
        }

        if (report.UnmatchedMetricsMembers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Unmatched metrics members");
            sb.AppendLine();
            foreach (var name in report.UnmatchedMetricsMembers)
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {MarkdownFormatter.Code(name)}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Wire shape follows <see cref="JsonFormatter"/>'s conventions: the same envelope
    /// (<c>schemaVersion</c>, <c>command</c> <c>crap</c>, <c>inputs</c>, <c>warnings</c>),
    /// camelCase, two-space indentation, relaxed escaping, a trailing newline, empty per-item
    /// details omitted, hand-written tokens (no reflection — AOT/trim safe). The <c>gate</c>
    /// object carries the outcome, its exit code (<see cref="ExitCodes.For"/>) and the verdict
    /// line as <c>reason</c>, like check's. Each method names its <c>file</c>, start
    /// <c>line</c>, and <c>uncovered</c> line ranges. Percentages are rounded to two decimals
    /// like the coverage JSON; the raw 0..1 ratio is recoverable from the hit counts upstream.
    /// <c>gate.maxCrap</c> is <c>null</c> when the maximum is not a finite number (an infinite
    /// <c>--max-crap</c> disables the gate): JSON cannot spell infinity, and the outcome says
    /// <c>disabled</c>.
    /// </summary>
    public static string FormatJson(CrapReport report, CrapGateResult gate, int? top = null) =>
        JsonFormatter.Write(writer =>
        {
            JsonFormatter.WriteHeader(writer, "crap", report.Inputs, report.Warnings);

            writer.WriteStartObject("gate");
            writer.WriteString("outcome", gate.Outcome.ToString().ToLowerInvariant());
            writer.WriteNumber("exitCode", ExitCodes.For(gate.Outcome));
            // JSON has no Infinity or NaN, and Utf8JsonWriter throws on them. A non-finite max -
            // above all the documented infinite --max-crap that disables the gate - is written as
            // null: the mapping JSON.stringify applies, so the key keeps its number-or-null type
            // for every consumer, while "outcome" ("disabled") and "reason" carry the meaning.
            if (double.IsFinite(gate.MaxCrap)) writer.WriteNumber("maxCrap", gate.MaxCrap);
            else writer.WriteNull("maxCrap");
            writer.WriteNumber("scoredMethods", gate.ScoredMethods);
            writer.WriteNumber("aboveThreshold", gate.AboveThreshold);
            if (gate.WorstScore is { } worst)
                writer.WriteNumber("worstScore", ScoreForJson(worst, gate.MaxCrap));
            writer.WriteString("reason", gate.ToString());
            writer.WriteEndObject();

            writer.WriteStartArray("methods");
            foreach (var m in WorstFirst(report, top))
            {
                writer.WriteStartObject();
                writer.WriteString("method", m.Method);
                writer.WriteString("file", m.File);
                writer.WriteNumber("line", m.StartLine);
                writer.WriteNumber("complexity", m.Complexity);
                writer.WriteNumber("coverage", Round(m.Coverage * 100));
                writer.WriteNumber("crap", ScoreForJson(m.Score, gate.MaxCrap));
                writer.WriteBoolean("aboveThreshold", CrapAnalysis.Exceeds(m.Score, gate.MaxCrap));
                writer.WriteString("complexitySource",
                    m.ComplexitySource is CrapComplexitySource.CoverageReport ? "coverageReport" : "metricsFile");
                if (m.UncoveredLines.Count > 0) writer.WriteString("uncovered", LineRanges.Format(m.UncoveredLines));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            if (report.Unscored.Count > 0)
            {
                writer.WriteStartArray("unscored");
                foreach (var u in report.Unscored)
                {
                    writer.WriteStartObject();
                    writer.WriteString("method", u.Method);
                    writer.WriteString("file", u.File);
                    writer.WriteString("reason", u.Reason);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            if (report.UnmatchedMetricsMembers.Count > 0)
            {
                writer.WriteStartArray("unmatchedMetricsMembers");
                foreach (var name in report.UnmatchedMetricsMembers)
                    writer.WriteStringValue(name);
                writer.WriteEndArray();
            }

            JsonFormatter.WriteExclusion(writer, report.Exclusion);
        });

    /// <summary>Where a method starts, as <c>file:line</c>.</summary>
    private static string Location(CrapMethod m) => Invariant($"{m.File}:{m.StartLine}");

    /// <summary>
    /// The single worst-first ordering: descending score, ties keep document order (stable
    /// sort). <c>top</c> truncates the DISPLAY in every format; the gate always evaluates the
    /// full set.
    /// </summary>
    private static List<CrapMethod> WorstFirst(CrapReport report, int? top)
    {
        IEnumerable<CrapMethod> ordered = report.Methods.OrderByDescending(static m => m.Score);
        if (top is { } t) ordered = ordered.Take(t);
        return ordered.ToList();
    }

    private static string RenderHonestyTrailers(CrapReport report, AnsiPen pen)
    {
        var sb = new StringBuilder();
        if (report.Unscored.Count > 0)
        {
            sb.AppendLine(pen.Dim($"Unscored (no complexity source): {report.Unscored.Count}"));
            foreach (var u in report.Unscored)
                sb.AppendLine(pen.Dim($"  {u.Method} - {u.Reason}"));
        }

        if (report.UnmatchedMetricsMembers.Count > 0)
        {
            sb.AppendLine(pen.Dim($"Unmatched metrics members: {report.UnmatchedMetricsMembers.Count}"));
            foreach (var name in report.UnmatchedMetricsMembers)
                sb.AppendLine(pen.Dim($"  {name}"));
        }
        return sb.ToString();
    }

    // Failing scores round up toward the verdict so JSON never displays a failing CRAP score
    // equal to maxCrap (matching CrapAnalysis.DisplayScore and JsonFormatter's FloorToHundredth).
    private static double ScoreForJson(double score, double maxCrap) =>
        CrapAnalysis.Exceeds(score, maxCrap)
            ? Math.Ceiling(score * 100 - GateResult.RateEpsilon) / 100
            : Round(score);

    private static double Round(double value) => Math.Round(value, 2, MidpointRounding.ToEven);
}
