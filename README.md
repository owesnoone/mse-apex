<div align="center">
  <img src="product/docs/branding/mse-apex-logo-bw.png" width="144" alt="MSE APEX monochrome monogram">
  <h1>MSE APEX</h1>
  <p><strong>Windows futures research, execution engineering, reconciliation, and trade review platform</strong></p>
  <p><code>C#</code> · <code>.NET Framework 4.8</code> · <code>Python</code> · <code>PowerShell</code></p>
  <p><a href="https://owesnoone.github.io/mse-apex/">Live Page ↗</a> · <a href="product/docs/reports/project-report.md">Engineering Report</a> · <a href="#quick-start">Quick Start</a> · <a href="#architecture">Architecture</a> · <a href="#data-and-reconciliation">Data &amp; Reconciliation</a> · <a href="#verification">Verification</a> · <a href="#repository-structure">Repository Structure</a></p>
</div>

---

MSE APEX unifies market research, edge discovery, risk and capital policy gates, Windows execution services, exchange reconciliation, and an interactive Trade Review dashboard in a single codebase.

![MSE APEX Trade Review dashboard showing cumulative P&L, closed fills, carry estimates, and exchange reconciliation](product/docs/applications/screenshots/trade-review.png)

## Engineering Case Study

**From autonomous operation to an evidence-based shutdown.**

MSE APEX was originally developed as an end-to-end financial research and execution system. Its most important historical result was identifying insufficient statistical evidence to scale the tested strategy — and documenting the measurement failures and operational safeguards that led to that decision.

| Historical commits | Registered research trials | Reported live-account trades | Market symbols |
| :---: | :---: | :---: | :---: |
| **813** | **5,551** | **614** | **839** |

The historical report covers system design, data engineering, statistical validation, exchange reconciliation, incident analysis and controlled decommissioning. These author-reported September 2026 figures describe the historical project, not the current public checkout; historical account logs are not distributed. Current build and offline-test evidence is listed under [Verification](#verification).

**[Read the full English project report →](product/docs/reports/project-report.md)**

## Key Capabilities

| Area | Architecture |
| --- | --- |
| Research & Edge Discovery | Historical Binance Vision futures archives and microstructure collectors feed deterministic backtests and policy contracts. |
| Bounded Execution Kernel | Capital allocation, risk compression, runtime permission blacklisting, and exit-preserving stop/kill-switch gates between decisions and exchange adapters. |
| Auditable Trade Journal & Reconciliation | Closed fills are persisted with integrity chains and reconciled side-by-side against exchange income, funding, and fees. |
| Windows Service Runtime | .NET Framework 4.8 `ServiceHost` with automated release publishing, service health watchdog, and read-only operator tools. |

## Quick Start

### Open a trade journal (Windows, macOS, Linux)

Use Python 3.9 or later from the repository root. On Windows, use `py -3` in place of `python3`.

```sh
python3 product/tools/backup/build_trade_review.py --journal ../closed_trades.jsonl --output ../apex-trade-review.html
```

Add `--income ../exchange_income.json` for exchange reconciliation. Open the HTML in a browser to filter trades by symbol or side, inspect calculations, and export filtered rows as CSV. Keep reports with account data outside the Git checkout.

For a generated sample, use `--sample` instead of `--journal`. [Trade Review guide](product/docs/applications/trade-review.md)

### Windows Build & Validation Suite (.NET Framework 4.8)

On Windows with Visual Studio Build Tools (.NET Framework 4.8 targeting pack):

```powershell
# Compile Release solution
msbuild product\workspace\APEX.sln -target:Rebuild -property:Configuration=Release "-property:Platform=Any CPU" -verbosity:minimal

# Run staged build and ValidationSuite
powershell -ExecutionPolicy Bypass -File .\run_tests.ps1
```

## Architecture

```mermaid
flowchart TD
    Market["Market Data & Historical Archives"] --> Research["Discovery & Research"]
    Research --> Decision["Decision Kernel & Policy Gates"]
    Decision --> Execution["Execution & Reconciliation"]
    Execution --> Ledger["Closed-Trade Journal & Integrity Chain"]
    Ledger --> Review["Trade Review Dashboard"]
    Ledger --> Operator["Windows ServiceHost & Operator Surfaces"]
```

| Layer | Responsibility | Source |
| --- | --- | --- |
| Contracts & Platform | Configuration, runtime state, paths, validation, secret redaction, and Windows services | [Contracts](product/source/contracts/) · [Platform](product/source/platform/) |
| Domains | Edge discovery, capital and safety checks, decision kernel, exchange adapters, execution, and analytics | [Domains](product/source/domains/) |
| Applications | `ServiceHost`, operator tools, Telegram Mini App, and read-only Trade Review | [Applications](product/source/applications/) |
| Research & Replay | Backtests, execution-cost modeling, and strategy diagnostics | [Research](product/research/) · [System Overview](product/docs/architecture/system-overview.md) |

## Data & Reconciliation

| Input | Role | Reference |
| --- | --- | --- |
| Historical futures datasets | Binance Vision klines, funding, and microstructure archives for research and backtesting | [Historical Data Guide](product/docs/architecture/binance-vision-historical-data-guide.md) |
| Closed-trade journal | Persisted fills with entry/exit prices, booked P&L, and cryptographic integrity fields | [Trade Review Guide](product/docs/applications/trade-review.md) |
| Exchange income & funding | Independent exchange statements reconciled against journaled trades with explicit residual tracking | [Reconciliation Rules](product/docs/applications/trade-review.md) |
| Secret vault templates | Placeholder `.example` templates under `secrets/` — real credentials remain local and gitignored | [Secret Vault Setup](product/docs/runbooks/secret-vault-setup.md) |

## Verification

| Check | Scope | Workflow / Tool |
| --- | --- | --- |
| Static source integrity | Python AST (90 files), JSON contracts (488 files), C# `.csproj` XML (11 projects), and `.sln` references (2 solutions) | [source-static.yml](.github/workflows/source-static.yml) · [Static Checks](product/docs/verification/source-checks.md) |
| Trade Review tests | Isolated unit tests covering journal import, integrity hashes, calculations, and exchange reconciliation | [test_build_trade_review.py](product/tests/TradeReview/test_build_trade_review.py) |
| Windows Release build | Full .NET Framework 4.8 Release compilation of `product/workspace/APEX.sln` on Windows Server 2022 | [windows-build.yml](.github/workflows/windows-build.yml) |
| ValidationSuite | Isolated Windows validation suite covering execution kernel, journal determinism, and policy gates | [Windows Validation Reports](product/docs/verification/windows/README.md) |

The Windows suite runs offline against a mock exchange with outbound network traffic blocked.

## Repository Structure

```text
mse-apex/
├── product/
│   ├── workspace/             # Visual Studio solutions (APEX.sln)
│   ├── source/                # C# platform, contracts, domains, and applications
│   ├── tests/                 # ValidationSuite (C#) and TradeReview tests (Python)
│   ├── configuration/         # Default runtime configurations and schemas
│   ├── contracts/             # Policy and strategy JSON contracts
│   ├── research/              # Research, backtesting, and cost-analysis tools
│   ├── tools/                 # Static verifier, manifest builder, and Trade Review generator
│   └── docs/                  # Architecture, guides, runbooks, and verification reports
├── ops/                       # Windows service, collector, and data-refresh scripts
├── secrets/                   # Gitignored secret vault layout and .example templates
├── stop_publish_start.ps1     # Canonical Windows Release publish & deploy script
├── restart_services.ps1       # Non-elevated Windows service restart entrypoint
└── run_tests.ps1              # Staged build and ValidationSuite runner
```

See the [Documentation Index](product/docs/README.md) for architecture specifications and operational runbooks.

Maintained by [Vladislav Gubanov](https://github.com/owesnoone).
