# MSE APEX — third staged isolated Windows ValidationSuite — 2026-11-20

## Verified outcome

**PASS: 14 of 14 selected, actually executed top-level cases; 0 failures.** [GitHub Actions run #44778847213](https://github.com/owesnoone/mse-apex/actions/runs/44778847213), [PR #12](https://github.com/owesnoone/mse-apex/pull/12). Windows Server 2022, .NET Framework 4.8 Release/MSBuild. All seven selected category invocations exited with code 0; job concluded `success`. The tests outside these categories were reported `SKIPPED`, **not PASS**.

| Selected category | Executed cases | Passed | Failed | What it covers |
| --- | ---: | ---: | ---: | --- |
| Path | 6 | 6 | 0 | Product/runtime/secrets-root resolution and reject rules |
| Disk | 2 | 2 | 0 | Allowlist and mode-specific proof/report discovery |
| OneKernel | 1 | 1 | 0 | Clean architecture/source contract |
| External | 2 | 2 | 0 | Placeholder-only secret templates and secret masking on synthetic inputs |
| ExecutionIntentTZ | 1 | 1 | 0 | Lot-step rounding, entry/exit intent, minimum quantity/notional and mainnet URL refusal |
| EdgeDiscovery | 1 | 1 | 0 | Discovery ranking, candidate gating, cluster grades and narrow-loop detection on synthetic inputs |
| RuntimeBoundaryTZ | 1 | 1 | 0 | Source-level runtime dependency pins and money-path boundary invariants |
| **Total** | **14** | **14** | **0** | Seven selected categories, not the full suite |

The final three entries are **batch cases** invoking multiple `Assert` statements or smaller internal test methods. The report counts the registered cases actually executed, **not** each internal assertion as a distinct test. The earlier [11/11 stage](windows-validation-staged-2026-11-20.md) covered the first four categories; this stage re-ran those and added exactly three cases.

## Reproduction and isolation

1. GitHub Actions [`offline-validation-smoke.yml`](https://github.com/owesnoone/mse-apex/blob/main/.github/workflows/offline-validation-smoke.yml) checked out a throwaway PR source tree without persistent Git credentials, compiled `product/workspace/APEX.sln` in Release via Windows MSBuild, and did not launch APEX services.
2. It set `APEX_PRODUCT_ROOT` to the temporary checkout, `APEX_SECRETS_ROOT` to a newly empty `RUNNER_TEMP` subdirectory, `APEX_MOCK_EXCHANGE=true`, and `APEX_VALIDATION=1`.
3. **Before test execution**, the job required enabled Windows Defender Firewall profiles, installed an outbound block specific to `ValidationSuite.exe`, and verified that blocking rule. Failure to establish it would stop the run.
4. It invoked `ValidationSuite.exe --category <category>` separately for the seven names in the table, collected each process exit code and failed the job on any nonzero exit.
5. The Windows log contains 14 explicit `PASS` case lines (six `Path`, two `Disk`, one `OneKernel`, two `External`, one for each new batch) and seven `PASSED category` markers. This excludes all `SKIPPED` lines.

No production secrets, exchange requests, live account data, service installation, publish directory or order placement were used. Tests may create temporary/mock ledger and proof state **inside the isolated runner**. Nothing was executed on the owner's original Windows host.

## Limitations — not a recovery-complete or production release

- `RunCase` labels filtered categories `Passed=true` with `Details=SKIPPED`; counting those as passing tests would be incorrect.
- `Service` and `Publish` expect deployment artifacts and Windows service topology; they require a dedicated synthetic fixture, not ordinary CI.
- Unselected large `ExecutionRuntime`, `RuntimePolicyActivation`, `EdgeLibraryRiskEngineTZ`, `MoneyPathCycleTZ`, `EdgeLedgerLifecycleTZ` and other registered batches have not been run in this stage. A few source tests include TCP/HTTP helpers; review side effects before further expansion.
- This test success **does not** prove end-to-end trading behavior, live execution safety, strategy profitability, all files' integrity against a newer Windows worktree, or recovery of the original 813-object Git history.

The remaining validation backlog is [issue #5](https://github.com/owesnoone/mse-apex/issues/5); original-history recovery is [issue #6](https://github.com/owesnoone/mse-apex/issues/6).
