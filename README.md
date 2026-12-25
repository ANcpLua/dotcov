[![Build](https://img.shields.io/github/actions/workflow/status/ANcpLua/dotcov/nuget-publish.yml?branch=main&style=flat-square&label=Build)](https://github.com/ANcpLua/dotcov/actions/workflows/nuget-publish.yml)
[![Coverage](https://ancplua.github.io/dotcov/coverage-badge.svg)](https://github.com/ANcpLua/dotcov/actions/workflows/nuget-publish.yml?query=branch%3Amain)
[![NuGet](https://img.shields.io/nuget/v/DotCov.Tool?style=flat-square&label=DotCov.Tool)](https://www.nuget.org/packages/DotCov.Tool/)

# DotCov

A coverage gate for any Cobertura report: one command tells you, your CI, or your coding agent
whether coverage passes, and exactly which lines and branches to test next.

```bash
dotnet tool install -g DotCov.Tool
```

## Quick start

Run the tests and gate them in one step (.NET):

```bash
dotcov test --min-line 90 --min-branch 80 --exclude-test-code
```

`dotcov test` measures with Microsoft Code Coverage, which also counts the test project's own
lines; `--exclude-test-code` leaves them out, so the tests do not raise the rates.

Or gate a report you already have (.NET, TypeScript, Python, anything that writes Cobertura):

```bash
dotcov check TestResults/ --min-line 90 --min-branch 80 --exclude-test-code
```

```
FAIL: line 73.3% (min 90%), branch 40.0% (min 80%) - line and branch coverage below threshold
files below line or branch threshold:
  …/src/Shop/Orders.cs  71.4% lines  40.0% branches
    uncovered 8,12,20-21 · branches 7 (1/2), 11 (2/4), 17 (1/4)
exclusion rules: .Tests/, .Tests\, TestSupport/, TestSupport\, /TestFixtures/, \TestFixtures\
excluded 1 files:
  …/tests/Shop.Tests/OrdersTests.cs
```

The first line is the verdict, and the exit code says the same: `0` pass, `1` fail. Below it,
every file under a threshold, worst first, with the lines no test runs and the branches only
partly taken, then what the exclusion left out. Add tests for those lines, run the command
again, repeat until it passes. Paths appear as the coverage tool recorded them, joined to the
report's `<source>` root when it has one: absolute with Microsoft Code Coverage and Coverlet,
shortened to `…/` in these examples.

`check` merges every report under the directory, earlier runs included: after three
`dotcov test` runs, `check TestResults/` gates the three together, and a line that only a
deleted test covered still counts. `dotcov test` gates only its own run and names it on stderr
(`reports: TestResults/<run>`); pass that directory to `check`, or empty `TestResults/` first.

Thresholds are required: pass `--min-line`, `--min-branch`, or both (0 to 100). A dimension you
leave out is not checked.

## For AI agents

dotcov is built to be driven by a coding agent:

- **One verdict, one place.** Stdout carries only data; the verdict (`PASS`, `FAIL`, `NODATA`,
  `DISABLED`) is always the first line of stderr. The exit code alone is enough to branch on.
- **JSON everywhere.** `--format json` on `report`, `check`, `test`, `crap` and `diff` (and
  `snapshot`, which is JSON) prints one document with `schemaVersion`, `command`, `inputs` and
  `warnings`. `check`, `test` and `crap` add a `gate` object; its `offenders` list is the work
  queue:

  ```bash
  dotcov check TestResults/ --min-line 90 --min-branch 80 --exclude-test-code --format json
  ```

  ```json
  "gate": {
    "outcome": "fail", "exitCode": 1,
    "reason": "FAIL: line 73.3% (min 90%), branch 40.0% (min 80%) - line and branch coverage below threshold",
    "line": { "rate": 73.33, "min": 90 }, "branch": { "rate": 40, "min": 80 },
    "offenders": [
      { "path": "…/src/Shop/Orders.cs", "lineRate": 71.42, "branchRate": 40, "uncovered": "8,12,20-21",
        "partialBranches": [ { "line": 7, "covered": 1, "total": 2 }, { "line": 11, "covered": 2, "total": 4 },
                             { "line": 17, "covered": 1, "total": 4 } ] }
    ],
    "moreOffenders": 0
  }
  ```

- **Percentages.** Text shows one decimal and JSON two. A rate below its minimum is cut
  rather than rounded, so a failing rate never reads as the minimum it missed: 10 of 14 lines
  (71.428…%) read `71.4%` and `71.42` above; every other rate is rounded.

- **Few tokens.** Uncovered lines are ranges (`"14-15,21"`), `--top N` caps the list (default 20)
  and says how many more there are, and `--no-color` (accepted by every command that reads a
  report) or `NO_COLOR=1` strips ANSI.
- **Help where you are.** `dotcov <command> --help` prints only that command. A mistyped flag
  answers `Did you mean '--min-line'?` and lists the command's valid options, with exit `2`.
- **Nothing silent.** An exclusion, a report that matched no file, a method that could not be
  scored: each is named on stderr and in the JSON, never dropped.

## Commands

| Command | Does |
|---|---|
| `dotcov test [<project>] --min-line N` | Runs `dotnet test` with coverage into a fresh `TestResults/<run>`, then gates that run like `check`. Arguments after `--` go to `dotnet test` |
| `dotcov check <path> --min-line N` | Gates line and branch coverage of a report file or directory |
| `dotcov report <path>` | Shows coverage per file; `--top N` shows the N worst files |
| `dotcov crap <path>` | Gates per-method risk, `comp² · (1 − cov)³ + comp`, worst first with `file:line` |
| `dotcov diff <before> <after>` | Shows the files whose coverage changed |
| `dotcov snapshot <path>` | Writes JSON stamped with `--commit`, `--branch`, `--project` |

A directory is searched for `**/*cobertura*.xml` and every match is merged, so a sharded test
matrix needs no merge step. Other file names need `--pattern` (`--pattern "**/coverage.xml"`).

With Microsoft coverage, `dotcov test` also flushes pending counters when a managed child
terminates with an unhandled exception. Existing startup hooks, the exception and its
process exit are preserved.
`dotcov --help` lists every option.

## Exit codes

| Code | Verdict | Meaning |
|---|---|---|
| 0 | `PASS` | Thresholds met (`report`, `diff`, `snapshot`: the command succeeded) |
| 1 | `FAIL` | Below a threshold |
| 2 | `error:` | Usage: unknown command or option, invalid value, no threshold |
| 3 | `NODATA` | Nothing to judge: no lines measured, an unscored method, an unresolved file |
| 4 | `DISABLED` | Every threshold is 0, or `--max-crap` is infinite, so the gate cannot fail |
| 5 | `error:` | A report or file could not be read, written or uploaded |
| 6 | `error:` | `dotcov test`: the test run failed; coverage was not evaluated |

Source lines count once per file and line. Branches from distinct packages, classes
and methods count separately, even when they share a source line and condition
numbers. Repeated method data and class summaries are deduplicated across reports.

Library consumers can inspect branch ownership through `FileCoverage.BranchesByOrigin`,
keyed by package, class, method and signature. `BranchesByLine` contains the combined
counts. Conflicting condition identities within one owner produce a warning.

## Risky methods: `crap`

```bash
dotcov crap TestResults/ --max-crap 30 --exclude-test-code
```

```
Method               Comp     Cov %      CRAP  Location
-------------------------------------------------------
Shop.Orders.Place       6     75.0%       6.6  …/src/Shop/Orders.cs:6
Shop.Orders.Cancel      4     66.7%       4.6  …/src/Shop/Orders.cs:17
Shop.Money.Round        1    100.0%       1.0  …/src/Shop/Money.cs:5
-------------------------------------------------------
PASS: worst CRAP 6.6 (max 30) - all 3 methods at or below threshold
exclusion rules: .Tests/, .Tests\, TestSupport/, TestSupport\, /TestFixtures/, \TestFixtures\
excluded 1 files:
  …/tests/Shop.Tests/OrdersTests.cs
```

A fully covered method scores its complexity, so a high score on covered code means split it,
not test it. `crap` is for .NET: Coverlet and Microsoft Code Coverage (which `dotcov test`
runs) embed complexity in their reports, and for other .NET emitters `--metrics <file>` from
`dotnet msbuild /t:Metrics` supplies it. Istanbul (Vitest, c8, Jest) and coverage.py write
none, so `crap` answers `NODATA` for their reports; gate them with `check`. Every method must be scored: one the gate cannot score makes it `NODATA`, never a pass.

## Other languages

DotCov reads any Cobertura report. TypeScript with Vitest (`@vitest/coverage-v8`):

```bash
npx vitest run --coverage.enabled --coverage.reporter=cobertura --coverage.include='src/**'
dotcov check coverage/cobertura-coverage.xml --min-line 90 --min-branch 90
```

With c8, around `node --test` or any other runner, no config needed:

```bash
npx c8 --all --src src --reporter=cobertura node --test
dotcov check coverage/cobertura-coverage.xml --min-line 90 --min-branch 90
```

Both report only the files a test loaded unless told where the sources are:
`--coverage.include` and `--all --src` keep a module no test imports in the report, at 0%.
Vitest maps V8 coverage back to the TypeScript source, so every branch counts; c8 counts the
blocks V8 ran and leaves out the branches of functions no test called, so its branch rate can
read higher. Jest works too:
`npm test -- --coverage --coverageProvider=v8 --coverageReporters=cobertura`.

Python with coverage.py:

```bash
python -m coverage run --branch --source=your_package -m pytest
python -m coverage xml -o coverage.xml
dotcov check coverage.xml --min-line 90 --min-branch 90
```

When a report declares several `<source>` roots, a relative file name does not say which root
it belongs to. DotCov never guesses: the gate answers `NODATA` until you add `--probe-sources`
(resolve against the disk, where the sources are checked out) or `--source-root <root>`. CI
checks DotCov's counts against the producers' own numbers on real upstream projects; see the
[consumer test notes](.github/tests/README.md).

## Exclusions

`--exclude-generated` skips generated code, build output, migrations, `GlobalUsings.cs` and
`Program.cs`. `--exclude-test-code` skips test projects and fixtures. `--exclude-external` skips
code built elsewhere: dependencies your coverage tool instrumented, reported under SourceLink
paths (`/_/src/...`); without it a warning names them, because they count toward every rate.
`--keep <substrings>` exempts paths from all three. Every command that reads a report takes
them (`diff` applies them to both sides). Stderr and the JSON (`excluded`, `exclusionRules`)
list what was left out.

## GitHub badge

`check` and `test` draw their verdict with `--badge-dir <dir>`. The badge action gates and
publishes it to a `badges` branch in one step:

```yaml
permissions:
  contents: write

steps:
  # … checkout, setup-dotnet, and a test run writing Cobertura to TestResults/
  - uses: ANcpLua/dotcov/.github/actions/badge@v4.8.3
    with:
      reports: TestResults
      min-line: 80
      min-branch: 60
      publish: ${{ github.ref == 'refs/heads/main' }}
```

```markdown
![Coverage](https://raw.githubusercontent.com/<owner>/<repo>/badges/coverage-badge.svg)
```

Green is `PASS`, red `FAIL`, grey `NODATA`, yellow `DISABLED`. If the number is far below what
you expect and dotcov warns about SourceLink paths (`/_/...`), your coverage tool measured your
dependencies too: limit it to your assemblies (coverlet: `--coverlet-include "[YourAssembly]*"`)
or pass `args: --exclude-external`. The other inputs are in
[action.yml](.github/actions/badge/action.yml). A private repository cannot serve the image
to GitHub's image proxy.

## Packages

| Package | For |
|---|---|
| [DotCov.Tool](src/DotCov.Tool/README.md) | The `dotcov` command; Native AOT on macOS ARM64 and Linux, portable elsewhere |
| [DotCov](src/DotCov/README.md) | The parser and gates as a library, no dependencies |
| [DotCov.Fallout](src/DotCov.Fallout/README.md) | One interface that adds coverage targets to a [Fallout](https://fallout.build) build |

## Contributing

```bash
dotnet tool install -g Fallout.GlobalTool   # once
fallout Test                                # the tests
fallout Coverage                            # the tests plus the 100% coverage gate
fallout Warnings                            # the build and Rider's inspections report nothing
```

[Issues](https://github.com/ANcpLua/dotcov/issues) · [Release notes](docs/releases/4.8.3.md) · [MIT](LICENSE)
