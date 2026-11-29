# Project: Algorithmic Improvements Integration

## Architecture
- Integrated improvements modify key components of the decision vector and execution pipeline:
  - **`CanonicalCostModel.cs`** under the cost domain (Zero Maker Exit Slippage, 0.04 bps fallback).
  - **`NativeRiskSizer.cs`** under risk domain (Dynamic Kelly Sizing, Gradient Correlation Sizing).
  - **`MicrostructureFilters.cs`** under microstructure filters domain (Velocity indicator, micro-size scaling).
  - **`PredictiveExitKernel.cs`** under prediction domain (Midpoint Cut, Trailing Stop Arm).
  - **`CandidateDecisionKernel.cs`** under decision domain (Confluence trend filter, Volatility Squeeze Filter).
  - **`AdaptiveMakerChaser.cs`** under execution domain (Adaptive Spread Chaser).
- Shared Interfaces and Data structures:
  - `CandidateSnapshot` contains fields for volatility, microstructure, and decision metrics.
  - `TradePredictionCard` containing target metrics.

## Milestones
| # | Name | Scope | Dependencies | Status | Conversation ID |
|---|------|-------|-------------|--------|-----------------|
| 1 | Exploration & Baseline Check | Investigate source files, check baseline compilation, identify dead code | None | DONE | ab9cbf96-257c-481e-a4b9-2cb86778c38e |
| 2 | Algorithmic Porting & Cleanup | Implement 5 primary + 5 secondary calibrated algorithmic improvements, prune dead code, maintain APEX laws | M1 | DONE | 696ebf19-fe6e-4f15-a487-b59ee958b9af |
| 3 | Verification & Compilation | Compile in Release, run ValidationSuite, verify with Forensic Auditor | M2 | DONE | d3ad9d6d-8598-4393-a075-aca073ff6a83, 23acc033-abdb-4543-9659-67415c4d3a52, e7f05509-e191-4f2b-b24a-ef73eae5fa17 |

## Interface Contracts
### `CanonicalCostModel` ↔ `FastLoopOrchestrator`
- Calculates round-trip costs. Slippage floor for maker exit must be evaluated dynamically and set to 0.0. Falls back to 0.04 bps maker fee if unhydrated.

### `NativeRiskSizer` ↔ `CandidateDecisionKernel`
- Scales candidate sizing dynamically using probability metrics, ATR/stop-loss ratios (Dynamic Kelly).
- Scales Kelly size down by 50% when cross-correlation is active/detected.

### `MicrostructureFilters` ↔ `CandidateDecisionKernel`
- Computes OBI/CVD momentum velocity indicator and scales candidate expected move.
- Multiplies OBI/CVD thresholds by 1.25x for trade sizes < $10.

### `PredictiveExitKernel` ↔ `FastLoopOrchestrator`
- Triggers breakeven exit targets when hold time passes 60% of the horizon's maximum (Midpoint Cut).
- Implements trailing stop at 50% of peak MFE when current MFE reaches 40% of expected move.

### `CandidateDecisionKernel` ↔ `CandidateUniverseBuilder`
- Filters candidate signals based on global timeframe trend confluence.
- Blocks candidates if vol_scale is < volatilityFloor (Squeeze Filter).

### `AdaptiveMakerChaser` ↔ `FastLoopOrchestrator`
- Tightens ATR offset scale by 50% when vol_scale is < 2.5.

## Code Layout
- `C:\APEX\product\source\domains\` - domain files (`ExchangeClient`, `MachineState`, etc.)
- `C:\APEX\product\tests\` - test files
