---
name: behavioral-review
description: >-
  Load before reviewing any DotCov diff, branch, pull request, PR snippet, or
  code scope for behavioral defects and test-contract gaps: gate exit codes
  0-6, false PASS on missing inputs/`NODATA`/disabled thresholds, Cobertura XML
  parsing and same-line branch owners, `CultureInfo.InvariantCulture` formatting,
  `ReportInput` stream ownership, `DotCov.CoverageHook` startup-hook chaining,
  `DotCov.Fallout` parameter binding, MSTest/MTP `[ResourceLock]` isolation,
  `WaitAsync` cancellation leaks, or `WD4001` coverage-exclusion hygiene. Not
  for ordinary feature edits, formatting/lint (left to CI), workflow-only edits
  (dotcov-ci-workflows), release prep (dotcov-release), or consumer coverage
  runs (dotcov).
---

# Behavioral review (DotCov)

Checked against `ANcpLua/dotcov` (`c893c14`, 2026-12-23). This skill owns the
read-only review procedure and DotCov's recurring defect classes; read `CLAUDE.md` /
`GEMINI.md`, `src/DotCov.Fallout/CLAUDE.md`, and `tests/CLAUDE.md` for current
project commands.

## 1. Establish the review boundary

1. Inspect checkout, branch, `HEAD`, and working-tree state (`git --no-pager status -sb`).
2. Resolve the requested base and head to fixed commit SHAs and state whether staged,
   unstaged, and untracked files are included; for a named-code audit, list the exact
   paths audited. Ask one short question only if the intended scope is genuinely
   ambiguous.
3. Keep review work **non-destructive**: no source edits, commits, pushes, or external
   PR comments unless requested.

Done when scope, fixed commits, and evidence sources are explicit.

## 2. DotCov defect classes to trace

Read the changed code and its callers through to the public CLI exit code, stdout/stderr
stream, JSON document, badge file, or Fallout target outcome. Check each applicable
contract below:

| Defect class | What breaks in DotCov | What to verify |
| --- | --- | --- |
| **Gate & exit integrity** | Silent `PASS` (`0`) on missing reports, empty measurements, unresolved multi-root files (`3` `NODATA`), or all-zero thresholds (`4` `DISABLED`) | Exit code, stderr line 1 verdict, JSON `gate.outcome`/`gate.exitCode`, and badge verdict agree; non-passing gates keep `1`/`3`/`4` even if upload or badge write fails; only the intended run's reports are merged |
| **CLI strictness** | Unknown flag, `--name=value`, wrong-command flag, or `--keep` without `--exclude-*` silently ignored instead of exiting `2` | `DotCovCli.Help.cs` option catalog and parser stay in lockstep; error advice names valid options |
| **Cobertura XML & branch owners** | Undercounting when distinct methods or generated classes share a line and reuse condition numbers (4.5.0 invariant); locale commas (`62,0%`) | Branch-owner identity preserved; streaming `XmlReader` keeps DTDs disabled and enforces `max-chars`; parser warnings survive file/method paths; `CultureInfo.InvariantCulture` used for numbers and help |
| **Stream, hook, & process ownership** | Leaked or double-disposed streams; `DotCov.CoverageHook` clobbering existing `DOTNET_STARTUP_HOOKS` or swallowing child exceptions/exit codes | Streams opened by `ReportInput` are disposed; caller-supplied streams remain caller-owned; startup hook appends/chains and preserves original exception and exit code |
| **Fallout adapter boundary** | Gate/XML logic duplicated in `src/DotCov.Fallout` or `build/Build.cs` instead of `src/DotCov` | Parameter binding (`-param` booleans, invariant percentages), validation-before-read, dependency order, and exit codes tested via `tests/DotCov.Fallout.TestBuild` |
| **Test contract & isolation** | Tests bypassing public entry points, weakening Coverlet filters / adding `[ExcludeFromCodeCoverage]` (`WD4001`), or leaking parallel state | Env-touching tests carry `[ResourceLock(ProcessState.Environment)]` with `EnvScope`/`CultureScope`; `ChildProcess` reaped and servers stopped/joined before `TempWorkspace` cleanup; `WaitAsync` timeouts also cancel and join the underlying operation; synchronous parser contracts stay synchronous |

Done when every candidate issue has a concrete input/scenario, expected behavior,
actual behavior, and consequence — not a stylistic preference.

## 3. Read-only evidence and checks

Trace test setup, action, and assertions: check whether each test actually distinguishes
the defect from correct behavior, and whether any test double bypasses the contract.
Test counts and 100% line/branch coverage do not establish assertion quality.

Run only focused, safe, read-only checks needed for the reviewed scope (sequentially;
wrap heavy runs in `heavy` on Alexander's Mac):

```sh
dotnet tool restore
dotnet fallout Test --filter 'FullyQualifiedName~DotCov.Tests.<AffectedClass>'
dotnet fallout Warnings
```

Use `dotnet fallout Coverage` only when the change affects coverage or gate behavior.
If reproducing a bug would require editing code, describe the exact reproducer instead
of modifying files. Mark every unexecuted check explicitly.

## 4. Report actionable findings

- Lead with findings ordered by consequence (`file:line`, trigger scenario, expected vs
  actual behavior, impact, safe fix direction).
- Separate introduced regressions from pre-existing issues; label unverified suspicions
  as questions, not findings.
- Leave formatting and lint to CI, and drop findings that invent unstated requirements.
- Close with reviewed scope/commits, exact commands and results, and material limits.
  An empty findings list is valid — state that no actionable issues were found without
  padding it with style advice or claiming proof of correctness.
