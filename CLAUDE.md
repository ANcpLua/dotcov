# DotCov

A Cobertura coverage gate, report inspector, and .NET CRAP analyzer (`README.md`).
The solution [DotCov.slnx](DotCov.slnx) builds four shipping projects under `src/`
(`DotCov`, `DotCov.Tool`, `DotCov.CoverageHook`, `DotCov.Fallout`), the Fallout
wrapper in `build/`, and tests under `tests/` (`DotCov.Tests`, `DotCov.Fallout.TestBuild`).

Claude Code reads this file; `agy` reads [GEMINI.md](GEMINI.md), which carries the
same facts for Gemini. When a fact here changes, update both files.

## Build, tests, and gates

`Directory.Build.props` imports `ANcpLua.NET.Sdk` (pinned in [global.json](global.json)),
targets `net10.0` with `LangVersion=preview`, and treats warnings as errors in every
configuration. `ANcpLua.Ward` runs on shipping projects and is turned off in `*Tests`.

Restore local tools pinned in [.config/dotnet-tools.json](.config/dotnet-tools.json)
(`fallout`, `jb`, `ref`, `ward`), then run Fallout targets sequentially from the repo
root ([src/DotCov.Fallout/CLAUDE.md](src/DotCov.Fallout/CLAUDE.md)):

```sh
dotnet tool restore
dotnet fallout Test --filter 'FullyQualifiedName~DotCov.Tests.<Class>'
dotnet fallout Coverage
dotnet fallout Warnings
dotnet fallout Purity
```

- **Focused runs:** use `dotnet fallout Test --filter ...` or direct `dotnet test`
  for fast iteration and runner diagnostics ([tests/CLAUDE.md](tests/CLAUDE.md)).
- **Coverage (`dotnet fallout Coverage`):** runs coverlet.MTP (`-p:Coverage=true` in
  `tests/DotCov.Tests/DotCov.Tests.csproj`) and enforces **100% line and branch
  coverage** across all four `src/` assemblies. Close gaps by testing public entry
  points or removing unreachable code; leave coverlet filters and exclusions intact
  (`WD4001` checks `[ExcludeFromCodeCoverage]` hygiene in shipping code).
- **Warnings (`dotnet fallout Warnings`):** runs `ref warnings --gate` in `Release`
  (MSBuild + Rider inspections under `ANcpLua.NET.Sdk`'s shared rule set). Fix
  findings at the reported line instead of suppressing them.
- **Purity (`dotnet fallout Purity`):** runs `ref effects --pure` on `DotCov`'s 42 pure
  core types (all domain, analysis, and non-streaming formatter types) and fails on any
  `FP0901` suppression in `src/`; `ANcpLua.Fprog.Analyzers` (`PrivateAssets="all"`)
  checks `[Fprog.FunctionalCore]` types during compilation.
- Leave formatting and lint checks to CI.

## Skills

Repository-local skills live canonically in `.claude/skills/` (shared with `agy` via
[.agents/skills.json](.agents/skills.json), without symlinks). Load the matching skill
before starting that work:

- **Code reviews (diffs, PRs, snippets, audits):** load [behavioral-review](.claude/skills/behavioral-review/SKILL.md)
  first — it owns DotCov's full defect checklist (gate exit codes, stream/hook
  ownership, branch owners, Fallout boundaries, test isolation) and read-only
  verification steps.
- **GitHub Actions, Renovate, and badge action edits:** load [dotcov-ci-workflows](.claude/skills/dotcov-ci-workflows/SKILL.md)
- **Release preparation, tags, and NuGet verification:** load [dotcov-release](.claude/skills/dotcov-release/SKILL.md)
- **Consumer-repository DotCov usage** (hosted here for downstream repos, not for
  maintaining DotCov itself): [dotcov](.claude/skills/dotcov/SKILL.md)

## Landing and CI

Commit changed files by name on `main` and push after local verification.
[.github/workflows/nuget-publish.yml](.github/workflows/nuget-publish.yml) runs `build`,
Linux/Windows `test`, `warnings`, and `badge-action` on every push and PR, plus
`consumer-coverage` and Pages `coverage-badge` on `main`. Package publication and
GitHub Releases run only on a `v<version>` tag or manual workflow dispatch
(`dotcov-release`).
