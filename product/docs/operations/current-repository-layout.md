# Current Repository Layout

MSE APEX separates product source, tests, research, configuration, operations, and documentation into dedicated top-level trees:

| Area | Path | Contents |
| --- | --- | --- |
| Root entrypoints | `/` | `README.md`, `.gitignore`, `omnisharp.json`, `stop_publish_start.ps1`, `restart_services.ps1`, `run_tests.ps1` |
| Solutions & C# source | `product/workspace/`, `product/source/` | Visual Studio solutions (`APEX.sln`) and layered C# projects (`contracts`, `platform`, `domains`, `applications`) |
| Automated tests | `product/tests/` | C# `ValidationSuite` and Python `TradeReview` unit tests |
| Configuration & contracts | `product/configuration/`, `product/contracts/` | Default runtime settings, schemas, and policy contracts |
| Research | `product/research/` | Backtests, edge discovery, and execution-cost calibration scripts |
| Tools & operations | `product/tools/`, `ops/` | Static source verifier, Trade Review generator, Windows service & data-refresh scripts |
| Documentation | `product/docs/` | Architecture specs, application guides, verification reports, runbooks, and engineering plans |
| CI & secret templates | `.github/workflows/`, `secrets/` | Automated static/Windows workflows and placeholder `.example` secret templates |

Root PowerShell scripts (`stop_publish_start.ps1`, `restart_services.ps1`, `run_tests.ps1`) maintain stable paths because Windows deployment tasks and service operations invoke them directly.
