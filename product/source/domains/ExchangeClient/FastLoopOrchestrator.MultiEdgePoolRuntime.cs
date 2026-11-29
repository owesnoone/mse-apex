using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// Real Binance TESTNET execution runtime.
    ///
    /// Orchestrates the full execution cycle on every autonomy pass:
    ///   Phase 2 ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â Market session lifecycle
    ///   Phase 3 ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â Order lifecycle (place ÃƒÂ¢Ã¢â‚¬Â Ã¢â‚¬â„¢ track ÃƒÂ¢Ã¢â‚¬Â Ã¢â‚¬â„¢ close)
    ///   Phase 4 ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â Position and P&L lifecycle
    ///   Phase 6 ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â Multi-edge readiness assessment
    ///
    /// State is persisted in runtime/live/execution_session_state.json each cycle
    /// so the machine is restart-safe and idempotent.
    ///
    /// Truthfulness laws:
    ///   - Session is STARTED only after BUY order is accepted by exchange
    ///   - Trade is OPEN only after exchange acceptance
    ///   - Position is ACTIVE only after FILLED status confirmed from exchange
    ///   - P&L is written only after exchange confirms SELL fill
    ///   - dryRun=true produces DRY_RUN_ACKNOWLEDGED ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â no fake fills, no fake pnl
    ///   - MULTI_EDGE_ACTIVE only after two real concurrent governed edges
    ///
    /// Hold time: 3600 seconds (1 hour) from BUY fill to SELL placement.
    /// Trade quantity: 1.0 LINK per testnet wave (above min notional, restart-safe).
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {


        private static string BuildEntryParityExactBlocker(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "ENTRY_FORMULA_MISMATCH";
            if (string.Equals(BuildRowEntryParityVerdict(evaluation), "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_PARITY_OK";
            if (string.Equals(evaluation.ExpectationReplayMismatchReason, "TIME_ALIGNMENT_ERROR", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_BAR_TIME_MISMATCH";
            if (!string.Equals(SafeText(evaluation.SideDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SafeText(evaluation.SideDiff, "MATCH"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_SIDE_MISMATCH";
            if (!string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_HORIZON_MISMATCH";
            if (string.Equals(evaluation.ExpectationReplayMismatchReason, "COST_MODEL_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_COST_MODEL_MISMATCH";
            if (string.Equals(evaluation.ExpectationReplayMismatchReason, "ENTRY_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(evaluation.EntryParityVerdict, "ENTRY_MISMATCH_FIXED", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_FORMULA_MISMATCH";
            return "ENTRY_FORMULA_MISMATCH";
        }


        private static decimal ResolveBestPositiveDecimal(string bundle, params string[] keys)
        {
            if (string.IsNullOrWhiteSpace(bundle) || keys == null)
                return 0m;
            for (int i = 0; i < keys.Length; i++)
            {
                decimal value = ExtractBundleDecimal(bundle, keys[i]);
                if (value > 0m && value < 999m)
                    return value;
            }
            return 0m;
        }


        private static string BuildDominantCostComponent(ExecutionSessionState probe)
        {
            if (probe == null)
                return "UNKNOWN";
            decimal fee = probe.ExpectedFeeCostUsdt;
            decimal spread = probe.ExpectedSpreadCostUsdt;
            decimal slippage = probe.ExpectedSlippageCostUsdt;
            decimal maker = probe.ExpectedMakerMissCostUsdt;
            decimal haircut = Math.Max(0m, probe.ExpectedGrossMoveUsdt - probe.ForecastAdjustedExpectedGrossMoveUsdt);
            decimal lowGross = probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m ? 999m : 0m;
            decimal max = fee;
            string component = "FEE";
            if (spread > max) { max = spread; component = "SPREAD"; }
            if (slippage > max) { max = slippage; component = "SLIPPAGE"; }
            if (maker > max) { max = maker; component = "MAKER_MISS"; }
            if (haircut > max) { max = haircut; component = "HAIRCUT"; }
            if (lowGross > max) { component = "LOW_GROSS"; }
            if (max <= 0m && lowGross <= 0m)
                return "MIXED";
            return component;
        }


        private static decimal BuildExpectedEntryWaitSec(ExecutionSessionState probe)
        {
            if (probe == null)
                return 90m;
            decimal fill = probe.FillProbabilityScore;
            if (fill <= 0m)
                fill = probe.ExpectedMakerMissCostUsdt <= 0m ? 0.65m : 0.35m;
            return Math.Round(Math.Max(15m, Math.Min(300m, (1m - Math.Min(1m, fill)) * 300m)));
        }

        private static string BuildMakerAdmissionVerdict(
            decimal makerOnlyCostGross,
            decimal makerFillProbability,
            decimal makerWaitTimeRisk,
            int expectedEntryWaitSec,
            decimal longMakerExpectedNetUsdt,
            decimal fullyLoadedSafetyMarginUsdt,
            string depthReadinessVerdict,
            decimal spreadSnapshotBps,
            decimal symbolSpreadToleranceBps,
            bool isTestnet)
        {
            return string.Equals(BuildMakerAdmissionBlocker(
                    makerOnlyCostGross,
                    makerFillProbability,
                    makerWaitTimeRisk,
                    expectedEntryWaitSec,
                    longMakerExpectedNetUsdt,
                    fullyLoadedSafetyMarginUsdt,
                    depthReadinessVerdict,
                    spreadSnapshotBps,
                    symbolSpreadToleranceBps,
                    isTestnet), "NONE", StringComparison.Ordinal)
                ? "MAKER_FULLY_LOADED_ENTRY_ADMITTED"
                : "MAKER_FULLY_LOADED_ENTRY_DENIED";
        }

        private static string BuildMakerAdmissionBlocker(
            decimal makerOnlyCostGross,
            decimal makerFillProbability,
            decimal makerWaitTimeRisk,
            int expectedEntryWaitSec,
            decimal longMakerExpectedNetUsdt,
            decimal fullyLoadedSafetyMarginUsdt,
            string depthReadinessVerdict,
            decimal spreadSnapshotBps,
            decimal symbolSpreadToleranceBps,
            bool isTestnet)
        {
            bool makerCostPasses = makerOnlyCostGross > 0m && makerOnlyCostGross <= MaxExpectedCostToGrossRatio;
            bool makerFillRealistic = makerFillProbability >= MinMakerFillProbabilityForAdmission
                && makerWaitTimeRisk <= MaxMakerWaitTimeRiskForAdmission
                && expectedEntryWaitSec <= MaxMakerEntryWaitSecForAdmission;
            bool makerSidePositive = longMakerExpectedNetUsdt > fullyLoadedSafetyMarginUsdt;
            bool makerBookFresh = depthReadinessVerdict != null && depthReadinessVerdict.StartsWith("DEPTH_READY_BOOK_TICKER", StringComparison.OrdinalIgnoreCase);
            bool makerSpreadOk = spreadSnapshotBps <= symbolSpreadToleranceBps;
            if (!makerCostPasses)
                return "MAKER_COST_GROSS_OVER_0_4200";
            if (!makerFillRealistic)
                return "MAKER_FILL_NOT_REALISTIC";
            if (!makerSidePositive)
                return "MAKER_LONG_FL_BELOW_MARGIN";
            if (!makerBookFresh)
                return "MAKER_BOOK_NOT_FRESH";
            if (!makerSpreadOk)
                return "MAKER_SPREAD_OVER_TOLERANCE";
            return "NONE";
        }


    }
}
