# DotCov, for agy

DotCov is a Cobertura coverage gate, report inspector, and .NET CRAP analyzer
(`README.md`). [DotCov.slnx](DotCov.slnx) holds four shipping projects under `src/`
(`DotCov`, `DotCov.Tool`, `DotCov.CoverageHook`, `DotCov.Fallout`), the Fallout build
wrapper in `build/`, and tests under `tests/` (`DotCov.Tests`, `DotCov.Fallout.TestBuild`).

`agy` (Neon, Helium) reads this file; Claude Code reads [CLAUDE.md](CLAUDE.md), which
carries the same facts for Claude. When a fact here changes, update both files.

`agy` does not auto-load nested `CLAUDE.md` files: read
[src/DotCov.Fallout/CLAUDE.md](src/DotCov.Fallout/CLAUDE.md) for Fallout targets and
[tests/CLAUDE.md](tests/CLAUDE.md) for MSTest/MTP and Coverlet contracts before editing
tests or build code.

## Skills

[.agents/skills.json](.agents/skills.json) points `agy` directly at `.claude/skills`
without symlinks (verified 2026-12-23 on `agy`). Load the matching skill before
starting that work:

- **Code reviews (diffs, PRs, snippets, audits):** load [behavioral-review](.claude/skills/behavioral-review/SKILL.md)
  first — it owns DotCov's full defect checklist (gate exit codes, stream/hook
  ownership, branch owners, Fallout boundaries, test isolation) and read-only
  verification steps.
- **GitHub Actions, Renovate, and badge action edits:** load [dotcov-ci-workflows](.claude/skills/dotcov-ci-workflows/SKILL.md)
- **Release preparation, tags, and NuGet verification:** load [dotcov-release](.claude/skills/dotcov-release/SKILL.md)
- **Consumer-repository DotCov usage** (hosted here for downstream repos, not for
  maintaining DotCov itself): [dotcov](.claude/skills/dotcov/SKILL.md)

## Build, tests, and gates

`Directory.Build.props` uses `ANcpLua.NET.Sdk` (pinned in [global.json](global.json)),
targets `net10.0` with `LangVersion=preview`, and treats warnings as errors in every
configuration. `ANcpLua.Ward` applies to shipping projects and is off in `*Tests`.

Restore the tools pinned in [.config/dotnet-tools.json](.config/dotnet-tools.json)
(`fallout`, `jb`, `ref`, `ward`), then run Fallout targets sequentially from the repo
root. On this Mac, wrap build, test, and gate commands in `heavy <command>` (exit 75
means retry):

```sh
dotnet tool restore
heavy dotnet fallout Test --filter 'FullyQualifiedName~DotCov.Tests.<Class>'
heavy dotnet fallout Coverage
heavy dotnet fallout Warnings
heavy dotnet fallout Purity
```

- **Coverage (`dotnet fallout Coverage`):** enables Coverlet MTP (`-p:Coverage=true`
  in `tests/DotCov.Tests/DotCov.Tests.csproj`) and requires **100% line and branch
  coverage** across all four `src/` assemblies. Close gaps by testing public entry
  points or deleting unreachable code; leave coverlet filters and exclusions intact
  (`WD4001` checks `[ExcludeFromCodeCoverage]` hygiene in shipping code).
- **Warnings (`dotnet fallout Warnings`):** runs `ref warnings --gate` in `Release`
  (MSBuild + Rider inspections under `ANcpLua.NET.Sdk`'s shared rule set). Fix
  findings at the reported line rather than suppressing them.
- **Purity (`dotnet fallout Purity`):** runs `ref effects --pure` on `DotCov`'s 42 pure
  core types (all domain, analysis, and non-streaming formatter types) and fails on any
  `FP0901` suppression in `src/`; `ANcpLua.Fprog.Analyzers` (`PrivateAssets="all"`)
  checks `[Fprog.FunctionalCore]` types during compilation.
- Leave formatting and lint checks to CI.

## Landing and CI

Commit changed files by name on `main` and push after local verification.
[.github/workflows/nuget-publish.yml](.github/workflows/nuget-publish.yml) runs `build`,
Linux/Windows `test`, `warnings`, and `badge-action` on every push and PR, plus
`consumer-coverage` and Pages `coverage-badge` on `main`. Package publication and
GitHub Releases run only on a `v<version>` tag or manual workflow dispatch
(`dotcov-release`).
