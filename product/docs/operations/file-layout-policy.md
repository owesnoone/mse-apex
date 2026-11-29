# Repository Layout Policy

Every tracked file in MSE APEX belongs to a single canonical directory based on its function.

| Category | Canonical Location |
| --- | --- |
| Visual Studio solutions | `product/workspace/` |
| C# source code | `product/source/` (`contracts/`, `platform/`, `domains/`, `applications/`) |
| Automated tests & fixtures | `product/tests/` (`EndgameTests/`, `TradeReview/`, `fixtures/`) |
| Configurations & policy contracts | `product/configuration/`, `product/contracts/` |
| Research & backtesting | `product/research/` |
| Verification & export utilities | `product/tools/` (`verify/`, `audit/`, `backup/`) |
| Documentation & runbooks | `product/docs/` (`architecture/`, `applications/`, `verification/`, `runbooks/`, `operations/`, `branding/`, `laws/`, `history/`) |
| Windows service & ops scripts | `ops/`, plus fixed root entrypoints (`stop_publish_start.ps1`, `restart_services.ps1`, `run_tests.ps1`) |
| Secret templates | `secrets/` (`.example` placeholders only; real credentials stay local and gitignored) |

## Contribution Guidelines

1. Place every new source file, test, script, and document directly in its canonical folder rather than the repository root.
2. Keep fixed Windows entrypoints and `.csproj` / `.sln` project references intact when refactoring.
3. Never commit secrets, live exchange keys, or runtime output directories.
4. Run `verify_static_sources.py` and the Trade Review unit suite before merging changes.
