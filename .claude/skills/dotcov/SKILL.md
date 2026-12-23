---
name: dotcov
description: >-
  Use DotCov (DotCov.Tool 4.8.1 and DotCov.Fallout) in consuming repositories to
  collect Cobertura coverage, run `dotcov test`, `dotcov check`, `dotcov report`,
  `dotcov crap`, `dotcov diff`, or `dotcov snapshot`, enforce `--min-line` and
  `--min-branch` gates, configure `--exclude-test-code`, `--exclude-generated`,
  `--exclude-external`, `--keep`, `--source-root`, `--probe-sources`, or
  `--badge-dir`, diagnose exit codes 0-6 (`FAIL`, `NODATA`, `DISABLED`), parse
  JSON `gate.offenders` and `partialBranches`, or wire `ICoverageReport`
  (`ReportCoverage`) in Fallout builds. Applies when using or explaining DotCov
  in consumer repos; not for maintaining, reviewing, or releasing DotCov itself
  (use behavioral-review, dotcov-ci-workflows, or dotcov-release).
---

# DotCov (consumer usage)

Checked against **DotCov 4.8.1** (`src/DotCov.Tool/DotCovCli.Help.cs` and
`src/DotCov.Fallout/README.md`, 2026-12-23). Inspect `dotcov --version` and
`dotcov <command> --help` when a consumer pins a different version.

## Choose the repository's measurement contract

Read the consuming repository's instructions, test commands, coverage configuration,
tool manifest, and threshold policy. Keep its runner, coverage provider, source scope,
and exclusions; DotCov's own 100% policy does not set a consumer's policy. If a
repository defines no threshold policy, run `report` and confirm target minimums
before introducing a gate.

Prefer a repository-pinned `DotCov.Tool`: run `dotnet tool restore` and invoke
`dotnet dotcov`. Otherwise inspect `dotcov --version`, or install globally with
`dotnet tool install --global DotCov.Tool`.

## Commands and CLI traps

| Command | Synopsis | Key options |
| --- | --- | --- |
| `report` | `dotcov report <path> [options]` | `--format`, `--top`, `--threshold` (display only), exclusions, identity, `--pattern`, `--max-chars`, `--upload`, `--github-summary` |
| `check` | `dotcov check <path> --min-line N [--min-branch N]` | `--format`, `--top`, exclusions, identity, `--pattern`, `--max-chars`, `--upload`, `--github-summary`, `--badge-dir` |
| `test` | `dotcov test [<project>] --min-line N [-- <dotnet test args>]` | `--format`, `--top`, exclusions, identity, `--github-summary`, `--badge-dir` (no `--pattern`, `--max-chars`, or `--upload`) |
| `crap` | `dotcov crap <path> [options]` | `--max-crap` (default `30`, at-threshold passes), `--top`, `--metrics <file>`, `--format`, exclusions, identity, `--pattern`, `--github-summary` |
| `diff` | `dotcov diff <before> <after> [options]` | `--format`, exclusions, identity, `--pattern`, `--max-chars` |
| `snapshot` | `dotcov snapshot <path> [options]` | `--commit`, `--branch`, `--project` (default `'unknown'`, warned), exclusions, identity, `--pattern`, `--upload` |

Non-obvious parser and runtime contracts in DotCov 4.8.1:

- **Strict option syntax:** pass `--min-line 80`, never `--min-line=80`. Unknown flags,
  `--name=value`, options belonging to another command, or stray shell-glob paths
  exit **2** immediately instead of being ignored.
- **No default thresholds on `check` and `test`:** pass `--min-line`, `--min-branch`,
  or both (`0`–`100`; `0` disables a dimension). Omitting both exits **2** before
  reading reports or running tests.
- **Streams split cleanly:** `stdout` carries only data (`table`, `md`/`markdown`, or
  `json`); `stderr` line 1 is always the verdict (`PASS`, `FAIL`, `NODATA`, `DISABLED`)
  in every format, followed by warnings and merged report paths.
- **Directory merging:** `<path>` accepts a file or directory. Directories scan for
  `**/*cobertura*.xml` (use a direct file or `--pattern '**/coverage.xml'` for
  `coverage.py`/`gcovr`) and **merge every match**. Give each collection a fresh
  directory so earlier runs do not inflate coverage.
- **Exclusions and `--keep`:** `--exclude-generated` also excludes `Program.cs`,
  `GlobalUsings.cs`, and migrations; `--exclude-test-code` skips `*.Tests/`,
  `TestSupport/`, `TestFixtures/`; `--exclude-external` drops SourceLink dependency
  paths (`/_/...`). `--keep a,b` takes comma-separated case-insensitive **substrings**
  (not globs) and **requires** at least one `--exclude-*` flag (e.g.
  `--exclude-generated --keep Program.cs`).
- **`DotCov.Fallout` (`ICoverageReport` -> `ReportCoverage`):** boolean and cap
  parameters carry a `-param` suffix and take explicit values (`--coverage-exclude-generated-param true`,
  `--coverage-exclude-test-code-param true`, `--coverage-exclude-external-param true`,
  `--coverage-probe-sources-param true`, `--coverage-max-chars-param 50000000`); threshold and output
  flags are `--coverage-min-line`, `--coverage-min-branch`, `--coverage-format`,
  `--coverage-json-path`, `--coverage-source-root`, `--coverage-pattern`, and
  `--coverage-badge-directory`. `DotCov.Fallout` has **no** `--keep` parameter — use
  `dotcov check` or `dotcov test` when `--keep` is needed.

For a new measurement (`.NET`, Vitest/c8/Jest, Python/coverage.py, or other Cobertura
producers), read [collecting coverage](references/collecting-coverage.md). Example
structured gate call:

```sh
if dotcov check "$coverage_report" --min-line "$minimum_line" --format json \
    > "$result_json" 2> "$diagnostics_log"; then
  dotcov_status=0
else
  dotcov_status=$?
fi
```

## Exit codes and JSON contract

| Exit | Meaning | Next action |
| :---: | --- | --- |
| `0` | Measured pass (`check`/`test`/`crap`), or command succeeded (`report`/`diff`/`snapshot`) | State exact evaluated thresholds and scope |
| `1` | `FAIL`: line/branch coverage below minimum, or a method strictly above `--max-crap` | Inspect `gate.offenders[]` or top CRAP methods |
| `2` | Usage error: bad command/option, `--name=value`, missing threshold, undeclared `--source-root` | Fix invocation against `dotcov <cmd> --help` |
| `3` | `NODATA`: no measurements, unscored CRAP method, or ambiguous multi-root file identity | Repair collection, `--metrics`, or source root |
| `4` | `DISABLED`: every supplied threshold is `0` | Report that no threshold was enforced |
| `5` | Input/IO/size-cap/upload/badge error, or `dotnet` failed to start (`test`) | Diagnose named error (a non-passing gate keeps `1`/`3`/`4` even if upload or badge write also fails) |
| `6` | `dotcov test`'s `dotnet test` exited nonzero; coverage not evaluated | Inspect failing tests in `TestResults/<run>/dotnet-test.log` |

JSON output (`--format json`) has `schemaVersion: 1`, `command`, `inputs`, `warnings`,
and (when exclusions apply) `excluded` and `exclusionRules`. Gate commands add `gate`
(`outcome`, `exitCode`, `reason`, thresholds) and, for `check`/`test`, `gate.offenders[]`
with `uncovered` line-range strings (e.g. `"8,12,20-21"`) and `partialBranches`
(`line`, `covered`, `total`). `--top N` (default `20`) caps displayed rows, never the
evaluated gate. `report --threshold N` affects markdown display only, never exit code.

## Multi-root, branch-owner, and CRAP rules

- **Multiple `<source>` roots:** DotCov does not guess from disk by default; `check`,
  `test`, and `crap` exit `3` (`NODATA`) until `--source-root <declared-root>` or
  `--probe-sources` resolves relative filenames.
- **Same-line branch owners:** distinct methods or generated classes can share a line
  and reuse condition numbers. DotCov 4.5.0+ preserves per-owner counts; keep raw XML
  when investigating producer discrepancies.
- **Fast unhandled child crashes (.NET):** Microsoft static coverage 18.11.0–18.12.0
  can drop trailing hits on unhandled child termination. `dotcov test` (4.7.0+) injects
  a managed startup hook that flushes active counters before termination while chaining
  existing `DOTNET_STARTUP_HOOKS` and preserving exceptions and exit codes.
- **CRAP scoring:** requires cyclomatic complexity for every method. Coverlet embeds it
  in XML; other .NET emitters need `--metrics <file>` from `dotnet msbuild /t:Metrics`
  (`Microsoft.CodeAnalysis.Metrics`). Vitest/c8/Jest and `coverage.py` emit none — gate
  those with `check`. A 100%-covered method has CRAP equal to its complexity, so
  lowering it requires simplifying the method.

## Deliver an actionable result

Report the DotCov version, exact commands and exit statuses, test outcome, report
paths, measured scope, separate line and branch counts/rates, thresholds, material
warnings, and next behaviors to test. Keep failed tests (`6`), failed gates (`1`), and
missing measurements (`3`) distinct. Reuse a valid report directory for multiple
inspections until inputs change.
