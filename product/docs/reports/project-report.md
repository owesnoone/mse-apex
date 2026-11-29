# MSE APEX — Engineering Project Report

**Design, implementation, empirical evaluation and controlled decommissioning of an autonomous cryptocurrency futures trading system**

Historical project report · 2 September 2026  
English portfolio edition · 29 November 2026

[Project overview](../../../README.md) · [Architecture](../architecture/system-overview.md) · [Verification](../verification/windows/README.md) · [Trade Review](../applications/trade-review.md)

> **Scope and evidence.** This is an edited English translation of the original September project report, not a new independent audit or a translation of the separate 111-page extended report. Figures below are historical findings reported by the project author; they do not describe the size or current live status of this public checkout. Current offline verification is documented separately. Historical account data and credentials are not included. This report is not investment advice or a claim of demonstrated profitability.

## Abstract

MSE APEX was designed, implemented and deployed as an autonomous trading system for Binance perpetual futures, with a C# execution engine, an independently implemented Python research environment, an automated deployment pipeline and unattended operation.

The historical report records 614 live-account trades. The system was decommissioned after its own measurement framework indicated that the statistical evidence for the underlying trading effect was insufficient to justify scaling.

The main result is neither a claim of commercial success nor a claim that all trading strategies are ineffective. It is a documented negative finding within the tested search space, and an engineering demonstration of how a system can detect measurement defects, challenge its own hypotheses and support an evidence-based decision to stop.

## 1. Project scale

| Historical metric | Reported value |
| --- | ---: |
| Commits | 813 |
| C# execution engine | 226 files; 170,098 lines |
| Python research environment | 54 scripts; 15,107 lines |
| Architecture documentation | 15 documents; 4,867 lines |
| Registered trials | 5,551 |
| Unique hypothesis formulations | 1,940 across 18 sources |
| Rejected verdicts | 3,695 |
| Trading universe | 839 symbols |
| Live-account trades | 614; 226 attributed to the live edge |
| Order execution events | 3,499 |
| Live trading period in the short report | 26 July–1 September 2026 |

The extended historical report gives a different starting date (23 July). The short report's date is retained here; the discrepancy requires reconciliation against primary logs. Trial counts are not counts of independent experiments, and lines of code are a scale metric rather than a quality metric.

## 2. System architecture

```mermaid
flowchart LR
    D[Market data and collectors] --> R[Independent Python research]
    R --> P[Strategy and risk policies]
    P --> E[C# execution engine]
    D --> E
    E --> X[Exchange adapter]
    X --> J[Trade journal and reconciliation]
    J --> V[Trade Review and operator telemetry]
    J --> R
```

**Execution layer — C# and .NET.** Two continuously running Windows services handled the fast decision cycle and exchange reconciliation. Responsibilities included signal routing, correlation-aware position sizing, gross exposure limits, side neutrality, catastrophic stops, orphaned-position recovery after restart, and hash-linked journal records for integrity checks.

**Research layer — Python.** An independent implementation of the trading logic made it possible to compare research conclusions with the execution engine. The research framework covered 27 historical quarters, simulated account position sizes, exchange minimum order sizes and available position slots, and supported the statistical controls described in Section 4.

**Data layer.** Custom collectors and caches covered funding rates, candles, mark prices, open interest, order books, liquidations, premium indices, Bybit and OKX data, and Deribit options. Historical coverage extended back to the first quarter of 2020.

**Operations.** The operational system included one-command deployment, a deployment watchdog, scheduled data-integrity checks, daily model-to-account reconciliation, telemetry and operator-controlled live-trading authorization.

For the current implementation, see the [system overview](../architecture/system-overview.md) and [historical data guide](../architecture/binance-vision-historical-data-guide.md).

## 3. Live-account operation and engineering controls

The system traded on a real Binance Futures account, subject to actual fees and slippage. The following controls were designed for that environment.

- **Explicit live authorization.** An operator-created authorization file was required for live trading. Unlike a persistent configuration setting or a compile-time constant, a separate operator-controlled mechanism was intended to make the decision to expose funds explicit and reversible. Section 5 documents an important defect in the original implementation.
- **Separation of permissions.** Authorization to trade did not authorize an increase in order size. A hard-coded maximum notional constrained the initial deployment independently of configuration.
- **Drawdown circuit breaker.** The historical design used a high-water mark and a 30% drawdown threshold to block new entries.
- **External reconciliation.** Daily comparison of the internal journal with exchange records measured discrepancies in basis points per trade and generated warnings. This independent reference helped detect errors that internally consistent telemetry could miss.
- **Journal integrity.** Each closed-trade record included the preceding record's hash. A broken chain was detectable as an integrity violation. This provides tamper evidence under appropriate trust assumptions, not proof against an attacker able to rewrite the entire chain.

These historical controls should not be interpreted as a guarantee of present production readiness.

## 4. Research methodology and statistical discipline

The primary research contribution was a measurement framework intended to separate genuine effects from artifacts.

### 4.1 Trial registry and multiple testing

Every tested hypothesis was recorded. The acceptance threshold increased as the search expanded rather than remaining fixed at a conventional significance level. For example, under 20 independent true null hypotheses and a 5% per-test error rate, the expected number of false positives is one; the probability of at least one is approximately 64%, not a certainty. Dependence changes that probability.

### 4.2 Empirical null distribution

The feature search was dependent: 412 features were evaluated on a common construction, with reported return correlations of 0.33–0.75. The project therefore estimated a null distribution empirically by permuting the feature–future-return relationship, rerunning the search, and retaining the maximum result. Two hundred repetitions provided a reference for the strongest result obtainable under the chosen null procedure.

The validity of this method depends on the permutation design preserving relevant time-series and cross-sectional dependence. Two hundred repetitions also limit tail-resolution precision.

### 4.3 Distinguishing measurement levels

Basket-level and account-level statistics are not interchangeable. Account returns include execution costs, position slots, sizing constraints and side-neutrality rules. The project discovered and corrected an error in which a threshold of 3.38 calibrated at basket level had been applied to account-level statistics.

### 4.4 Candidate-specific nulls

The final research day exposed a comparison artifact: the denominator of the t-statistic depended on the number of positions held. A narrower portfolio could display a higher statistic without a correspondingly stronger economic effect. Candidate-specific nulls were therefore needed to make comparisons meaningful.

### 4.5 Temporal concentration

A candidate was rejected if more than 40% of total returns arose in a single quarter, regardless of its aggregate statistic. This heuristic rejected all sixteen regime filters, the open-interest turnover filter and listing-age cohorts.

### 4.6 Paired live reconciliation

Model and account performance were compared trade by trade rather than only through aggregate averages. Differences were decomposed into price effects and funding or carry effects to identify their sources.

### 4.7 Preregistered acceptance criteria

Acceptance bands for live testing were fixed before the trial and deliberately not recalculated during it. Changing criteria after observing the evaluation sample would risk fitting the test to the data it was meant to judge.

## 5. Measurement defects discovered during the project

Several errors initially generated plausible or unusually promising results. The project recorded them rather than treating them as successful findings.

| Finding | Historical evidence | Interpretation |
| --- | --- | --- |
| Open-interest look-ahead bias | t = 28.1; 16 features appeared to pass preliminary checks across 11/11 quarters | Buckets were timestamped at the beginning of an eight-hour interval, allowing information after the decision timestamp into the feature. The unusually large effect relative to the live edge (t = 3.37) triggered investigation. |
| Basis-trading timing leakage | t = 107; 27/27 positive quarters | Entering on the same bar used to observe basis expansion contaminated the result. Shifting the entry timing by one bar reversed its sign. |
| Silent universe loss | 513 of 605 funding-cache files omitted | Three incompatible row formats and swallowed parsing exceptions silently excluded approximately 85% of files. |
| Stale mark-price cache | 331 hours without refresh; affected parameter sweeps represented 32% of the registry | The simulated catastrophic stop effectively never triggered because its reference series was stale. |
| Position-size mismatch | Simulated positions approximately 13% larger | The model rejected entries at the gross-exposure cap, whereas live execution scaled their sizes. |
| Stop-slippage calibration mismatch | 75 bps calibration versus 1,600 bps live stop; modeled annual return changed from 53% to 40% | Slippage observed under a narrow stop was not representative of the wider stop's market conditions. These are model estimates, not realized returns. |
| Funding double counting | 117.5 bps from cache rows versus 48.5 bps in exchange records | The cache mixed settlement records with sampled rate snapshots. Summing both overestimated carry by approximately 2.4 times. |
| End-date sensitivity | t ranged from 1.015 to 1.320; reported p = 0.055 was cutoff-specific | The apparent verdict depended on where the data sample ended. |
| Misleading reconciliation alert | 65 bps gap across 158 matched trades; five divergent stop exits explained the gap | The model and account had taken different exit paths, not simply priced the same trades differently. |
| Shutdown control defect | Removing authorization blocked both entry and exit management | Code inspection before decommissioning revealed that the gate returned before exit handling. Removing authorization with open positions could leave them unmanaged. |

The general lesson is that valid-looking output is not evidence of valid measurement. Timestamp semantics, data completeness, freshness, execution equivalence and independent reconciliation are part of the experimental design.

## 6. Research directions evaluated and closed

The historical report recorded the following measured outcomes to avoid repeatedly revisiting rejected directions.

- **Deployed parameters:** sixteen configurations across entry threshold, holding period, stop width and position risk supported the deployed settings within the tested grid. No reliable tuning improvement was identified.
- **Trading universe:** restrictions based on turnover and listing age were rejected; the tested broad universe performed better than the validated narrow alternatives.
- **Listing age:** three approaches were closed. A cohort spread showed a modeled annualized account return of −19%; an within-cohort search was rejected on power grounds because rankings only became available in 2024, with adequate evidence estimated around 2028; the 30–90-day filter failed its own null comparison.
- **Microstructure:** order book, order flow, liquidations and sub-eight-hour open interest produced 26 hypotheses, none accepted and 24 below the estimated transaction-cost threshold.
- **Other venues:** Bybit and OKX price convergence did not yield a supported effect. Historical funding differences declined from 2023 to 2026 and were negative in the final two observed quarters, consistent with — but not proof of — competition eroding the opportunity.
- **Other instruments:** inverse COIN-M contracts produced t = −0.72 before costs. Quarterly versus perpetual futures basis closely tracked funding, with modeled net annualized returns of −1.33% for BTC and −2.26% for ETH.
- **Longer horizons:** evaluation beyond 80 hours found no stable plateau; each apparent peak was concentrated in one quarter.

These findings apply to the tested configurations, costs and historical samples rather than all possible strategies.

## 7. Final research diagnosis

The project identified a useful way to interpret why 5,551 trials yielded only a borderline result. Under simplifying assumptions, an approximate signal-to-noise relationship for a holding period h over N calendar hours is:

```text
t ≈ (sqrt(N) / σ) × (μ − c/h)
```

Here μ is mean hourly drift, σ is a compatible hourly volatility scale, and c is round-trip cost. This is a heuristic under assumptions about return aggregation and dependence, not a general annualized t-statistic formula.

- Calendar time N is limited.
- The cost term c/h was already relatively small at a 48-hour horizon; shorter holding periods increased it.
- The search had focused primarily on μ.
- Lowering σ offered another possible way to improve the signal-to-noise ratio.

The deployed strategy had a reported per-trade dispersion of 1,984 bps and mean of 44 bps. Holding other terms constant, halving volatility has the same algebraic effect as doubling net drift. It does not imply a costless or feasible improvement.

A same-underlying pair of perpetual contracts quoted in USDT and USDC was examined. The historical analysis reported leg correlation of 0.9973 and residual dispersion of 35.6 bps versus 1,984 bps, roughly a 56-fold difference. Quote-currency pairs had not been included in the earlier trials.

The measured funding differential was +0.098 bps per settlement, with t = 27.4 across 112,914 time-aligned observations and nine positive quarters out of eleven. Three artifact checks were reported as passed. An initial Sharpe estimate of 2.49 was identified as in-sample selection; after adjustment, the estimated return was about 2% annualized on notional with a six-month holding period.

This was reinterpreted as compensation for tail risk rather than demonstrated market inefficiency. The historical stress scenario estimated a 4.2% loss on notional for a 4% USDC depeg — approximately two years of modeled annual returns. The evaluation sample beginning in January 2024 did not include that stress event and had a reported peg standard deviation of 5.7 bps. The stress estimate is conditional, not a forecast.

### Why the deployed strategy was not scaled

The original analysis attributed modeled profit to the difference between a stop-out rate of 17.4% and 19.4%. A one-percentage-point change was estimated to cost 21.4 bps per trade, compared with a modeled mean of 44 bps. The reported standard error of the stop-out rate was 2.87 percentage points.

The estimated edge was therefore smaller than the uncertainty associated with a key parameter. The historical report estimated about 6,400 trades, or approximately 26 months at the observed rate, to resolve a two-point difference under its sample-size assumptions. That estimate depends on the desired statistical power, dependence between trades and stability of the underlying process.

**Decision:** do not scale the tested strategy on the available evidence.

## 8. Controlled decommissioning

The project was closed as an engineering operation rather than by deleting the application directory. Reviewing the shutdown code revealed the authorization defect described in Section 5. The operating sequence was revised to close positions before disabling live authorization and stopping the services.

The historical report records that both Windows services and all fourteen scheduled tasks were removed, live authorization was revoked, and Windows persistence mechanisms were inspected for residual launch entries. Working data was removed from the operational disk and external storage after the archive was retained.

The retained private archive included source code, research scripts, documentation, live trade and order journals, the 5,551-trial registry and the text history of 813 commits. Exchange credentials were deliberately excluded.

The current public repository is a portfolio release and should not be mistaken for an active trading service.

## 9. Engineering contribution and conclusions

The project author reports responsibility for the complete lifecycle: data collection and research, implementation, deployment, operation and decommissioning.

| Capability | Evidence described in this report |
| --- | --- |
| Software engineering | C# domain logic, Windows services, exchange adapters and separate Python research implementation |
| Data engineering | Multi-source collectors, historical caches, schema and timestamp defect investigation |
| Quantitative research | Trial registry, multiple-testing controls, empirical nulls, temporal concentration checks and preregistered criteria |
| Reliability engineering | Deployment watchdog, external reconciliation, hash-linked journal and incident analysis |
| Engineering judgment | Rejection of unsupported findings, investigation of contradictory metrics and controlled shutdown |

The main achievement was not a profitable strategy claim. It was the construction and use of a system that could identify weaknesses in its own evidence. The project author recorded approximately ten material measurement or operational defects, including defects found on the same day as apparently promising results.

The original report also estimated an indicative business ceiling of around USD 50,000 annually at the then-available capital. This was conditional on an edge that the evidence did not support, so it is not realized income, a valuation, or a reliable forecast. The decision to stop was based on the observed limitations of the tested search space.

## Appendix A — Historical archive and public evidence

The following paths were cited in the original report. Some refer to the historical private archive, not files that can be downloaded from the current public repository.

| Historical path | Evidence |
| --- | --- |
| `product/source/` | C# execution engine |
| `product/research/` | Python research environment |
| `product/docs/architecture/` | Architecture documentation |
| `product/docs/architecture/measured-surface.md` | Historical measurement register |
| `runtime/live/mainnet/closed_trades.jsonl` | Private historical trade journal |
| `runtime/live/mainnet/el_fill_events.jsonl` | Private historical execution events |
| `storage/research/trials_ledger.jsonl` | Historical trial registry |
| `storage/research/` | Reconciliation and cost-calibration evidence |
| `GIT_HISTORY.txt` | Historical commit-message record |
| `product/docs/runbooks/` | Deployment and operational documentation |

For public evidence, use the [documentation index](../README.md), the [source verification guide](../verification/source-checks.md), the [Windows validation reports](../verification/windows/README.md), the [repository source](../../source/) and the [current GitHub Actions results](https://github.com/owesnoone/mse-apex/actions). These verify the public release within their documented scope; they do not independently establish the historical trading results.

## Publication note

Original Russian short and extended reports are retained in the private project archive. This English edition preserves the nine-section short report and its quantitative findings, with editorial qualifications for statistical claims and historical-versus-current scope. The separate extended report requires its own full translation, figure review and evidence audit before public release.
