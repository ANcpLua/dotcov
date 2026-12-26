using static System.FormattableString;

namespace DotCov;

/// <summary>
/// What a threshold check concluded. A bool cannot express the difference between "coverage is
/// too low", "nothing was measured", and "no threshold was set" — yet those demand opposite
/// responses from CI, and collapsing them is how a green build comes to mean nothing.
/// </summary>
[Fprog.FunctionalCore]
public enum GateOutcome
{
    /// <summary>Coverage was measured and cleared every threshold.</summary>
    Pass,

    /// <summary>Coverage was measured and fell short. The only outcome that means "fix the code".</summary>
    Fail,

    /// <summary>
    /// The question is unanswerable: the report carries no data for something a threshold asked
    /// about. Not a pass — a gate that cannot see cannot vouch for anything.
    /// </summary>
    NoData,

    /// <summary>
    /// Every threshold was 0, so no input could have failed. Reported distinctly because a
    /// disabled gate and a passing gate are indistinguishable from the outside, which is exactly
    /// how a `--min-line 0` survives in CI looking like enforcement.
    /// </summary>
    Disabled,
}

/// <summary>
/// The verdict of <see cref="CoverageReport.Evaluate"/>: the outcome, the rates it was reached
/// from (null where unmeasured), the thresholds it was judged against, and why.
/// </summary>
/// <remarks>
/// Carries no exit code and no severity; this type only reports what is true. dotcov's own
/// mapping from outcome to exit code is <see cref="ExitCodes.For"/>, which a caller with another
/// policy for <see cref="GateOutcome.NoData"/> need not use.
/// </remarks>
[Fprog.FunctionalCore]
public readonly record struct GateResult(
    GateOutcome Outcome,
    double? LineRate,
    double? BranchRate,
    double MinLinePercent,
    double MinBranchPercent,
    string Reason)
{
    /// <summary>True only for <see cref="GateOutcome.Pass"/>.</summary>
    /// <remarks>
    /// <see cref="GateOutcome.Disabled"/> is deliberately not a pass: nothing was verified, so
    /// there is nothing to affirm. Callers that want "did not fail" must say so explicitly.
    /// </remarks>
    public bool IsPass => Outcome is GateOutcome.Pass;

    /// <summary>True when the gate produced no verdict either way — nothing measured, or nothing asked.</summary>
    public bool IsInconclusive => Outcome is GateOutcome.NoData or GateOutcome.Disabled;

    /// <summary>
    /// Absorbs the binary-floating-point error of <c>rate * 100</c> so an exactly-met threshold
    /// passes: (29.0/100) * 100 computes to 28.999999999999996 in IEEE 754, which a naive
    /// comparison reads as "below 29". Small enough that a genuinely-below rate
    /// (5799/10000 against a minimum of 58) still fails.
    /// </summary>
    internal const double RateEpsilon = 1e-9;

    /// <summary>
    /// The one threshold comparison. <see cref="CoverageReport.Evaluate"/>,
    /// <see cref="CoverageReport.Offenders"/>, <see cref="LineBelowThreshold"/>, and
    /// <see cref="BranchBelowThreshold"/> all route through here so verdict and display
    /// can never drift.
    /// </summary>
    internal static bool MeetsThreshold(double rate, double minPercent) =>
        rate * 100 >= minPercent - RateEpsilon;

    /// <summary>True when line coverage was measured and fell below <see cref="MinLinePercent"/>.</summary>
    /// <remarks>
    /// The structured counterpart to the prose in <see cref="Reason"/>: branch on this, not on
    /// wording. Same comparison <see cref="CoverageReport.Evaluate"/> uses, so the two never drift.
    /// </remarks>
    public bool LineBelowThreshold => LineRate is { } l && !MeetsThreshold(l, MinLinePercent);

    /// <summary>True when a branch threshold was armed, branch coverage was measured, and it fell below <see cref="MinBranchPercent"/>.</summary>
    public bool BranchBelowThreshold => MinBranchPercent > 0 && BranchRate is { } b && !MeetsThreshold(b, MinBranchPercent);

    /// <summary>One-line human summary, e.g. <c>FAIL: line 62.0% (min 80%), branch 50.5% (min 70%) - line coverage below threshold</c>.</summary>
    /// <remarks>
    /// Invariant-formatted: CI logs and scripts read this line, so a de-AT host must not turn
    /// <c>62.0%</c> into <c>62,0%</c>. A dimension that fell short rounds toward the verdict
    /// (floor), so a FAIL never prints a rate that reads as equal to the minimum it missed —
    /// 1999/2500 against a minimum of 80 renders <c>79.9%</c>, not the self-contradictory
    /// <c>FAIL: line 80.0% (min 80%)</c>.
    /// </remarks>
    public override string ToString() =>
        Invariant($"{Outcome.ToString().ToUpperInvariant()}: line {LineRateText} (min {MinLinePercent}%), ") +
        Invariant($"branch {BranchRateText} (min {MinBranchPercent}%) - {Reason}");

    /// <summary>The line rate as <see cref="ToString"/> prints it: one decimal, floored when it missed its minimum, <c>n/a</c> when unmeasured.</summary>
    internal string LineRateText => FormatRate(LineRate, LineBelowThreshold);

    /// <summary>The branch rate as <see cref="ToString"/> prints it.</summary>
    internal string BranchRateText => FormatRate(BranchRate, BranchBelowThreshold);

    private static string FormatRate(double? rate, bool belowThreshold)
    {
        if (rate is not { } r) return "n/a";
        var pct = r * 100;
        if (belowThreshold) pct = FloorToTenth(pct);
        return Invariant($"{pct:F1}%");
    }

    /// <summary>
    /// The one display floor for a failing percentage: one decimal, rounded toward the verdict.
    /// The epsilon keeps float noise a hair under a tenth boundary (61.999999999999996) from
    /// flooring an extra tenth down. Shared by <see cref="ToString"/> and the formatters' gate
    /// overloads so every surface prints the same failing number.
    /// </summary>
    internal static double FloorToTenth(double percent) => Math.Floor(percent * 10 + RateEpsilon) / 10;

    /// <summary>The same floor at the two decimals JSON carries: 79.996% is <c>79.99</c>, never <c>80</c>.</summary>
    internal static double FloorToHundredth(double percent) => Math.Floor(percent * 100 + RateEpsilon) / 100;
}
