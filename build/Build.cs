using System.Globalization;
using System.Xml;
using DotCov.Formatters;
using DotCov.Tool;
using Fallout.Common;
using Fallout.Common.Git;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using JetBrains.Annotations;
using Serilog;
using static Fallout.Common.Tools.DotNet.DotNetTasks;

namespace DotCov.Build;

// Fallout reads [Parameter] properties and runs Target properties by reflection, by name
// (`fallout Coverage`). Fallout itself ships no JetBrains annotations, so [UsedImplicitly] tells
// Rider which members are entry points instead of dead code. A target that no code here names is
// internal and not private: the compiler's IDE0051 does not read that attribute, and calls an
// unused private member dead.
sealed class Build : FalloutBuild
{
    public static int Main() => Execute<Build>(x => x.Test);

    [Parameter("Test configuration")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string Configuration { get; set; } = "Release";

    [Parameter("MSTest test-case filter")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string Filter { get; set; } = "FullyQualifiedName~DotCov.Tests";

    [Parameter("Existing report file or directory; skips coverage collection")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string? Reports { get; set; }

    [Parameter("Minimum line coverage")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string MinLine { get; set; } = "100";

    [Parameter("Minimum branch coverage")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string MinBranch { get; set; } = "100";

    [Parameter("Output format: table, json, md")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string Format { get; set; } = "table";

    [Parameter("Maximum CRAP score")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string MaxCrap { get; set; } = "30";

    [Parameter("Number of methods displayed; the CRAP gate still checks all methods")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string Top { get; set; } = "20";

    [Parameter("Optional metrics XML for CRAP analysis")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string? Metrics { get; set; }

    [Parameter("Baseline Cobertura file or directory for Diff")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string? Before { get; set; }

    [Parameter("Directory Coverage writes coverage-badge.svg and coverage-badge.json to, for every outcome")]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string? BadgeDirectory { get; set; }

    private readonly string _runId = Guid.NewGuid().ToString("N");
    private AbsolutePath ResultsDirectory => RootDirectory / "TestResults" / _runId;
    private static AbsolutePath TestProject => RootDirectory / "tests" / "DotCov.Tests" / "DotCov.Tests.csproj";
    private string Input => Reports is null ? ResultsDirectory.ToString() : Path.GetFullPath(Reports, RootDirectory);

    Target Test => d => d
        .Description("Run MSTest tests; --filter selects test cases")
        .Executes(() => RunTests(coverage: false));

    Target CollectCoverage => d => d
        .Description("Run tests with Coverlet into an isolated results directory")
        .OnlyWhenStatic(() => Reports is null)
        .Executes(() => RunTests(coverage: true));

    [UsedImplicitly]
    internal Target Coverage => d => d
        .Description("Collect coverage, require every src project in it, and enforce line/branch thresholds; --badge-directory draws the verdict")
        .DependsOn(CollectCoverage)
        .Executes(async () =>
        {
            AssertEverySourceProjectMeasured();
            List<string> args = ["check", Input, "--min-line", MinLine, "--min-branch", MinBranch, "--github-summary"];
            if (BadgeDirectory is not null)
                args.AddRange(["--badge-dir", Path.GetFullPath(BadgeDirectory, RootDirectory)]);
            await RunDotCov([.. args],
                failure: "Coverage must stay at 100% of lines and branches. For each file dotcov lists above, add a test that " +
                         "drives the uncovered line or branch through a public entry point (tests/CLAUDE.md), or delete the " +
                         "code if no input can reach it. Never exclude code from measurement.");
        });

    [UsedImplicitly]
    internal Target Report => d => d
        .Description("Collect and display coverage; --format selects table/json/md")
        .DependsOn(CollectCoverage)
        .Executes(() => RunDotCov(["report", Input, "--format", Format]));

    [UsedImplicitly]
    internal Target Crap => d => d
        .Description("Collect method coverage and enforce the CRAP gate")
        .DependsOn(CollectCoverage)
        .Executes(() =>
        {
            List<string> args = ["crap", Input, "--max-crap", MaxCrap, "--top", Top, "--format", Format, "--github-summary"];
            if (Metrics is not null)
                args.AddRange(["--metrics", Path.GetFullPath(Metrics, RootDirectory)]);
            return RunDotCov([.. args]);
        });

    [UsedImplicitly]
    internal Target Snapshot => d => d
        .Description("Write snapshot JSON with Git identity under artifacts/<run>/")
        .DependsOn(CollectCoverage)
        .Executes(async () =>
        {
            var repository = GitRepository.FromLocalDirectory(RootDirectory);
            var directory = RootDirectory / "artifacts" / _runId;
            Directory.CreateDirectory(directory);
            var path = directory / "snapshot.json";
            // A detached HEAD (pull-request checkouts, bisect, worktrees) has no branch, and a null
            // argument would crash the target; without --branch the CLI stamps 'unknown' and warns.
            List<string> args = ["snapshot", Input, "--commit", repository.Commit, "--project", "dotcov"];
            if (repository.Branch is { } branch)
                args.AddRange(["--branch", branch]);
            await using (var output = new StreamWriter(path))
                await RunDotCov([.. args], output);
            Log.Information("Snapshot: {Path}", path);
        });

    [UsedImplicitly]
    internal Target Diff => d => d
        .Description("Compare --before with freshly collected coverage or --reports")
        .Requires(() => Before)
        .DependsOn(CollectCoverage)
        .Executes(() => RunDotCov(["diff", Path.GetFullPath(Before!, RootDirectory), Input, "--format", Format]));

    // `ref warnings --gate` (RefTrace) builds the solution itself, runs Rider's inspections (jb inspectcode)
    // on it and prints one line per finding of either engine; any finding fails the target. Both tools are
    // pinned in .config/dotnet-tools.json, and the rules are the shared rule set of ANcpLua.NET.Sdk
    // (Directory.Build.props, pinned in global.json). No DependsOn: ref restores and builds on its own, and where warnings are
    // errors a Compile target would stop at the first project that has one.
    [UsedImplicitly]
    internal Target Warnings => d => d
        .Description("Fail on every warning or error of the build and of Rider's inspections (ref warnings --gate)")
        .Executes(() =>
        {
            var solution = RootDirectory / "DotCov.slnx";
            DotNet($"tool run ref -- warnings \"{solution}\" --gate --configuration {Configuration}", workingDirectory: RootDirectory);
        });

    private static readonly string[] PureCoreTypes =
    [
        "DotCov.AmbiguousFile",
        "DotCov.BalancedText",
        "DotCov.BranchCoverage",
        "DotCov.BranchDetail",
        "DotCov.BranchOrigin",
        "DotCov.CodeMetricsMember",
        "DotCov.CoverageDiff",
        "DotCov.CoverageDiffResult",
        "DotCov.CoverageReport",
        "DotCov.CoverageSnapshot",
        "DotCov.CoverageWarning",
        "DotCov.CrapAnalysis*",
        "DotCov.CrapGateResult",
        "DotCov.CrapMethod",
        "DotCov.CrapReport",
        "DotCov.CrapUnscoredMethod",
        "DotCov.ExclusionRules",
        "DotCov.ExitCodes",
        "DotCov.FileCoverage",
        "DotCov.FileDelta",
        "DotCov.FileExclusion",
        "DotCov.FileIdentity",
        "DotCov.GateResult",
        "DotCov.LineDelta*",
        "DotCov.MethodCoverage",
        "DotCov.MethodCoverageReport",
        "DotCov.MethodIdentity",
        "DotCov.MethodKey",
        "DotCov.MethodSignatures",
        "DotCov.PathIdentity",
        "DotCov.ReportParseException",
        "DotCov.ReportPattern",
        "DotCov.SyntheticOrigin",
        "DotCov.UndeclaredSourceRootException",
        "DotCov.Formatters.AnsiPen",
        "DotCov.Formatters.BadgeFormatter",
        "DotCov.Formatters.CrapFormatter",
        "DotCov.Formatters.FormatterOrdering",
        "DotCov.Formatters.LineRanges",
        "DotCov.Formatters.MarkdownFormatter",
        "DotCov.Formatters.OffenderText",
        "DotCov.Formatters.TableFormatter"
    ];

    [UsedImplicitly]
    internal Target Purity => d => d
        .Description("Fail on any side effect in DotCov's pure functional core (ref effects --pure) or FP0901 suppressions")
        .Executes(() =>
        {
            DotNet($"build src/DotCov/DotCov.csproj -c {Configuration}", workingDirectory: RootDirectory);
            var assembly = RootDirectory / "src" / "DotCov" / "bin" / Configuration / "net10.0" / "DotCov.dll";
            var arguments = new ArgumentStringHandler(0, 0, out _);
            arguments.AppendLiteral("tool run ref -- effects ");
            arguments.AppendFormatted(assembly);
            arguments.AppendLiteral(" --pure");
            foreach (var type in PureCoreTypes)
            {
                arguments.AppendLiteral(" --type ");
                arguments.AppendFormatted(type);
            }
            DotNet(arguments, workingDirectory: RootDirectory);
            AssertNoPuritySuppressions();
        });

    private static void AssertNoPuritySuppressions()
    {
        var offenders = Directory.EnumerateFiles(RootDirectory / "src", "*.cs", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(static path => File.ReadAllText(path).Contains("\"FP0901", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(offenders.Length is 0,
            $"FP0901 source suppression is forbidden in src/: {string.Join(", ", offenders)}");
    }

    private void RunTests(bool coverage)
    {
        DotNet($"test --project {TestProject} -c {Configuration} -p:Coverage={(coverage ? "true" : "false")} --results-directory {ResultsDirectory} --filter {Filter} --minimum-expected-tests 1 --no-ansi --progress off",
            workingDirectory: RootDirectory);
        Log.Information("Test results: {Path}", ResultsDirectory);
    }

    // A Cobertura package is one measured assembly. coverlet can drop an assembly without failing,
    // so every src/ project needs a package before the thresholds count. Runs before `check` so a
    // failure never leaves a PASS summary or badge behind: the badge reads NODATA instead, since
    // the thresholds were judged on part of the code. A missing input stays `check`'s to report.
    private void AssertEverySourceProjectMeasured()
    {
        var source = RootDirectory / "src";
        if (!source.DirectoryExists() || !Path.Exists(Input))
            return;

        var measured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in ReportResolver.Resolve(Input))
        {
            using var reader = XmlReader.Create(input.OpenStream(), new XmlReaderSettings { CloseInput = true, DtdProcessing = DtdProcessing.Ignore });
            try
            {
                while (reader.ReadToFollowing("package"))
                    measured.Add(reader.GetAttribute("name") ?? "");
            }
            catch (XmlException ex)
            {
                Assert.Fail($"{input.SourceName}: {ex.Message}", ex);
            }
        }

        var missing = source.GlobFiles("*/*.csproj")
            .Select(project => project.NameWithoutExtension)
            .Where(name => !measured.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (missing.Length is 0)
            return;

        var reason = $"coverage report has no package for: {string.Join(", ", missing)}";
        if (BadgeDirectory is not null)
            WriteBadge(new GateResult(GateOutcome.NoData, null, null, Percent(MinLine, "min-line"), Percent(MinBranch, "min-branch"), reason));
        Assert.Fail($"Coverage report has no package for: {string.Join(", ", missing)}");
    }

    private void WriteBadge(GateResult gate)
    {
        var directory = Path.GetFullPath(BadgeDirectory!, RootDirectory);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, BadgeFormatter.SvgFileName), BadgeFormatter.Svg(gate));
        File.WriteAllText(Path.Combine(directory, BadgeFormatter.JsonFileName), BadgeFormatter.ShieldsJson(gate));
    }

    // The thresholds the badge's title names, under check's grammar; check validates them on
    // every other path.
    private static double Percent(string value, string flag) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 100
            ? percent
            : throw new ArgumentException($"Invalid --{flag} value: '{value}' (expected a number from 0 to 100).");

    private static async Task RunDotCov(string[] args, TextWriter? output = null, string? failure = null)
    {
        var exitCode = await DotCovCli.RunAsync(args, output ?? Console.Out, Console.Error);
        Assert.True(exitCode is 0, failure ?? $"dotcov {args[0]} exited with code {exitCode}");
    }
}
