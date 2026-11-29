using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {


        private static string BuildCanonicalCostRepairPath(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return "REBUILD_COST_OBJECT";
            string blocker = BuildCanonicalCostGateText(cost);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string dominant = FirstNonNone(cost.DominantComponent, "UNKNOWN");
            if (string.Equals(blocker, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "SPREAD", StringComparison.OrdinalIgnoreCase))
                return "WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON";
            if (string.Equals(blocker, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "EXIT", StringComparison.OrdinalIgnoreCase))
                return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
            if (string.Equals(blocker, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_SIZE_OR_ROTATE_TO_LOWER_SLIPPAGE";
            if (string.Equals(blocker, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "FEE", StringComparison.OrdinalIgnoreCase))
                return "REQUIRE_LARGER_EXPECTED_MOVE_OR_FEE_ROUTE";
            if (string.Equals(blocker, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (string.Equals(blocker, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_CURRENT_TARGET_UNIT_COST_SCOPE";
            if (string.Equals(blocker, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_COST_SOURCE";
            if (string.Equals(blocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_SCOPED_COST_TRUTH";
            return "NONE";
        }


        private static string BuildExactCostGrossBlocker(string costFail, string dominant)
        {
            string safeFail = FirstNonNone(costFail, "UNKNOWN_COST_BLOCK");
            string safeDominant = FirstNonNone(dominant, "UNKNOWN");
            if (string.Equals(safeFail, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (safeFail.IndexOf("UNIT_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "UNIT_COST_MISMATCH";
            if (safeFail.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("MOVE_TO_COST", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("FULLY_LOADED_NET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXPECTED_MOVE_TOO_SMALL";
            if (safeFail.IndexOf("SOURCE_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("UNKNOWN_COST", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("COMPONENT_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_OBJECT_INCOMPLETE";
            if (safeFail.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("FOREIGN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "STALE_COST_SOURCE";
            if (safeFail.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeFail.IndexOf("SIZE_DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DEPTH_COST_GROSS_BLOCK";
            if (safeFail.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SPREAD_COST_GROSS_BLOCK";
            if (safeFail.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FEE_COST_GROSS_BLOCK";
            if (safeFail.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SLIPPAGE_COST_GROSS_BLOCK";
            if (string.Equals(safeDominant, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeDominant, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeDominant, "EXIT", StringComparison.OrdinalIgnoreCase))
                return "DEPTH_COST_GROSS_BLOCK";
            if (string.Equals(safeDominant, "SPREAD", StringComparison.OrdinalIgnoreCase))
                return "SPREAD_COST_GROSS_BLOCK";
            if (string.Equals(safeDominant, "FEE", StringComparison.OrdinalIgnoreCase))
                return "FEE_COST_GROSS_BLOCK";
            if (string.Equals(safeDominant, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                return "SLIPPAGE_COST_GROSS_BLOCK";
            return "COST_OBJECT_INCOMPLETE";
        }

        private static string BuildCostRepairPathFromBlocker(string blocker, string dominant)
        {
            string safe = FirstNonNone(blocker, "NONE");
            string component = FirstNonNone(dominant, "UNKNOWN");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "SPREAD", StringComparison.OrdinalIgnoreCase))
                return "WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON";
            if (string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "FEE", StringComparison.OrdinalIgnoreCase))
                return "REQUIRE_LARGER_EXPECTED_MOVE_OR_FEE_ROUTE";
            if (string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "EXIT", StringComparison.OrdinalIgnoreCase))
                return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
            if (string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(component, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                return "REDUCE_SIZE_OR_ROTATE_TO_LOWER_SLIPPAGE";
            if (string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "FIX_UNIT_COST_SCOPE";
            if (string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_COST_SOURCE";
            if (string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_SCOPED_COST_TRUTH";
            return "FIX_COST_FACTORY";
        }

        private static string BuildCostValidHunterAction(string blocker, string dominant, string repairPath, string promotionBlocker, string nextAction)
        {
            string safeBlocker = FirstNonNone(blocker, "NONE");
            string component = FirstNonNone(dominant, "UNKNOWN");
            string promotion = FirstNonNone(promotionBlocker, "NONE");
            string repair = FirstNonNone(repairPath, "NONE");
            if (string.Equals(safeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(component, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
                if (string.Equals(component, "FEE", StringComparison.OrdinalIgnoreCase))
                    return "REQUIRE_LARGER_MOVE_OR_LONGER_HORIZON";
                if (string.Equals(component, "EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "MTC", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "NET", StringComparison.OrdinalIgnoreCase))
                    return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
                if (string.Equals(component, "DEPTH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "SLIPPAGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "EXIT", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
                if (repair.IndexOf("REBUILD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return repair;
                return "ROTATE_COST_DEAD_TARGET_OR_WAIT_SPREAD_COMPRESSION";
            }
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_BOOK", StringComparison.OrdinalIgnoreCase))
                return "REFRESH_DIRECT_BOOK_FILTERS";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_SIZE", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_MTC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_NET", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_CARD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_MAKER", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            if (safeBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0
                || promotion.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_HOT_OOS_PRIORITY_OR_ROTATE";
            if (safeBlocker.IndexOf("NO_COST_ELIGIBLE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_COST_VALID_EDGE_POOL";
            if (safeBlocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
            if (safeBlocker.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (safeBlocker.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REQUIRE_LARGER_MOVE_OR_LONGER_HORIZON";
            if (safeBlocker.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
            if (safeBlocker.IndexOf("INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeBlocker.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REBUILD_SCOPED_COST_TRUTH";
            if (safeBlocker.IndexOf("UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0
                || component.IndexOf("UNIT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REBUILD_CURRENT_TARGET_UNIT_COST_SCOPE";
            return FirstNonNone(repair, nextAction, "REFRESH_LEGAL_OPPORTUNITY_UNIVERSE");
        }

        private static string BuildOosPassCostDropComponent(string blocker, string costBlocker, string dominant, string component, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string missingCostFields, string scopedCostStatus)
        {
            string safeBlocker = FirstNonNone(blocker, "NONE");
            if (!string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string missing = FirstNonNone(missingCostFields, "NONE");
            string status = FirstNonNone(scopedCostStatus, "SCOPED_COST_INCOMPLETE");
            if (!string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(status, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
                return "SCOPE";
            string safeCostBlocker = FirstNonNone(costBlocker, "NONE");
            string selected = FirstNonNone(dominant, component, "UNKNOWN");
            decimal expectedMove = ParseDecimal(FirstNonNone(expectedMoveBps, "0"), 0m);
            decimal requiredMove = ParseDecimal(FirstNonNone(requiredMoveBps, "0"), 0m);
            decimal expectedNet = ParseDecimal(FirstNonNone(expectedNetBps, "0"), 0m);
            decimal mtcValue = ParseDecimal(FirstNonNone(mtc, "0"), 0m);
            decimal gap = ParseDecimal(FirstNonNone(costGapBps, "0"), 0m);
            if (expectedNet <= 0m)
                return "NET";
            if (mtcValue > 0m && mtcValue < MinFullyLoadedMoveToCostRatio)
                return "MTC";
            if (expectedMove > 0m && requiredMove > 0m && expectedMove <= requiredMove)
                return "EXPECTED_MOVE";
            if (gap > 0m && string.Equals(selected, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                selected = "COST_GAP";
            if (string.Equals(selected, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && IsExactCostGrossBlocker(safeCostBlocker))
                selected = BuildDominantCostComponent(safeCostBlocker, 0m, 0m, 0m, 0m, 0m);
            return SafeRuntimeToken(FirstNonNone(selected, "UNKNOWN"));
        }

        private static string BuildOosPassCostDropAction(string blocker, string component, string repairPath, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string missingCostFields, string scopedCostStatus)
        {
            string safeBlocker = FirstNonNone(blocker, "NONE");
            if (!string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string dropComponent = BuildOosPassCostDropComponent(safeBlocker, "NONE", component, component, expectedMoveBps, requiredMoveBps, expectedNetBps, mtc, costGapBps, missingCostFields, scopedCostStatus);
            string repair = FirstNonNone(repairPath, "NONE");
            if (string.Equals(dropComponent, "SCOPE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_CURRENT_TARGET_SCOPED_COST";
            if (string.Equals(dropComponent, "SPREAD", StringComparison.OrdinalIgnoreCase))
                return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
            if (string.Equals(dropComponent, "FEE", StringComparison.OrdinalIgnoreCase))
                return "REQUIRE_LARGER_MOVE_OR_LONGER_HORIZON";
            if (string.Equals(dropComponent, "EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dropComponent, "MTC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dropComponent, "NET", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (string.Equals(dropComponent, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dropComponent, "SLIPPAGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dropComponent, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dropComponent, "EXIT", StringComparison.OrdinalIgnoreCase))
                return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
            if (!string.Equals(repair, "NONE", StringComparison.OrdinalIgnoreCase))
                return repair;
            return "ROTATE_COST_DEAD_TARGET_OR_WAIT_SPREAD_COMPRESSION";
        }


        private static string BuildMakerPrecheckAction(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            if (string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            if (string.Equals(safe, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_EXACT_DECISION_CARD";
            if (string.Equals(safe, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("FILL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ADMISSION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REFRESH_BOOK_DEPTH_OR_ROTATE";
            if (safe.IndexOf("POST_ONLY_PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SYMBOL_PRICE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (safe.IndexOf("NET", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_SIDE_STABILITY_COURT";
            if (safe.IndexOf("ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ACCOUNT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MONITOR_MANAGED_ORDERS";
            return "SELECT_BEST_EXECUTION_ROUTE";
        }

        private static string BuildOosPassDropNextAction(string blocker, string horizon)
        {
            return BuildOosPassDropNextAction(blocker, horizon, "UNKNOWN", "NONE", "0", "0", "0", "0", "0", "UNKNOWN", "SCOPED_COST_INCOMPLETE");
        }

        private static string BuildOosPassDropNextAction(string blocker, string horizon, string component, string repairPath, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string missingCostFields, string scopedCostStatus)
        {
            string safe = FirstNonNone(blocker, "NONE");
            if (string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_SCOPED_COST_TRUTH";
            if (string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
            {
                string exact = BuildOosPassCostDropAction(safe, component, repairPath, expectedMoveBps, requiredMoveBps, expectedNetBps, mtc, costGapBps, missingCostFields, scopedCostStatus);
                if (!string.Equals(exact, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(exact, "ROTATE_COST_DEAD_TARGET_OR_WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase))
                    return exact;
                return "WAIT_COST_COMPRESSION_OR_PROMOTE_HORIZON";
            }
            if (string.Equals(safe, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "REBUILD_EXECUTABLE_CARD_FROM_CANONICAL_COST";
            if (string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_PRECHECK";
            if (string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_BOOK", StringComparison.OrdinalIgnoreCase))
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_SIZE", StringComparison.OrdinalIgnoreCase))
                return "FIX_RISK_SIZING";
            if (string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_MTC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_NET", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_CARD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_PASS_EDGE_RACE_DROPPED_BY_MAKER", StringComparison.OrdinalIgnoreCase))
                return "RUN_FAST_MAKER_TESTNET_PILOT";
            return "RECONCILE_OOS_PASS_TO_EDGE_RACE";
        }

        private static bool IsCanonicalCostSanityCovered(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return false;
            if (!cost.ComponentMatch || cost.TotalCostBps <= 0m || cost.ExpectedMoveBps <= 0m)
                return false;
            return cost.CostGrossGap <= 0m
                && cost.CostGapBps <= 0m
                && cost.MtcGap <= 0m
                && cost.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio
                && cost.ExpectedNetBps > 0m
                && cost.NetGap <= 0m
                && cost.NetGapBps <= 0m;
        }

        private static bool IsExpectedMoveTooSmallProven(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return false;
            decimal requiredMove = BuildRequiredMoveBpsForMtc(cost);
            return cost.ExpectedMoveBps <= 0m
                || cost.TotalCostBps <= 0m
                || (requiredMove > 0m && cost.ExpectedMoveBps <= requiredMove)
                || cost.ExpectedNetBps <= 0m
                || cost.MoveToCostRatio < MinFullyLoadedMoveToCostRatio
                || cost.MtcGap > 0m
                || cost.CostGapBps > 0m
                || cost.CostGrossGap > 0m;
        }

        private static string RefineCanonicalCostBlockerBySanity(RuntimeCanonicalCostModel cost, string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            if (cost == null || string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                && IsCanonicalCostSanityCovered(cost))
                return "NONE";
            if (string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (!IsExactCostGrossBlocker(safe))
                return safe;
            if (IsCanonicalCostSanityCovered(cost))
                return "NONE";
            if (string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                && !IsExpectedMoveTooSmallProven(cost))
                return "NONE";
            if (string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase))
            {
                decimal spreadTarget = BuildCanonicalSpreadTargetBps(cost);
                bool spreadCovered = cost.SpreadBps > 0m && spreadTarget > 0m && cost.SpreadBps <= spreadTarget;
                if (spreadCovered)
                {
                    if (cost.MtcGap > 0m
                        || cost.MoveToCostRatio < MinFullyLoadedMoveToCostRatio
                        || cost.ExpectedMoveBps < BuildRequiredMoveBpsForMtc(cost)
                        || cost.ExpectedNetBps <= 0m
                        || cost.NetGap > 0m
                        || cost.NetGapBps > 0m)
                        return "EXPECTED_MOVE_TOO_SMALL";
                    if (cost.CostGapBps > 0m || cost.CostGrossGap > 0m)
                        return BuildNonSpreadCostBlocker(cost);
                    return "NONE";
                }
            }
            return safe;
        }

        private static string BuildNonSpreadCostBlocker(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return "COST_OBJECT_INCOMPLETE";
            decimal depthFamily = Math.Max(cost.DepthBps, Math.Max(cost.FillRiskBps, cost.ExitCostBps));
            if (depthFamily >= cost.FeeBps && depthFamily >= cost.SlippageBps && depthFamily > 0m)
                return "DEPTH_COST_GROSS_BLOCK";
            if (cost.SlippageBps >= cost.FeeBps && cost.SlippageBps > 0m)
                return "SLIPPAGE_COST_GROSS_BLOCK";
            if (cost.FeeBps > 0m)
                return "FEE_COST_GROSS_BLOCK";
            return "COST_OBJECT_INCOMPLETE";
        }


        private static bool HasPositiveDelimitedValue(string fields, string key)
        {
            return ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, key), "0"), 0m) > 0m;
        }

        private static string ExtractSlashPairValue(string text, string key)
        {
            string safe = SafeText(text, string.Empty);
            string safeKey = SafeText(key, string.Empty);
            if (string.IsNullOrWhiteSpace(safe) || string.IsNullOrWhiteSpace(safeKey))
                return "NONE";
            string[] parts = safe.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = SafeText(parts[i], string.Empty).Trim();
                int equals = part.IndexOf('=');
                if (equals <= 0)
                    continue;
                string left = part.Substring(0, equals).Trim();
                if (string.Equals(left, safeKey, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(equals + 1).Trim();
            }
            return "NONE";
        }

        private static decimal ParseOosEdgeBps(string oosEdges, string key)
        {
            decimal raw = Math.Abs(ParseDecimal(FirstNonNone(ExtractSlashPairValue(oosEdges, key), "0"), 0m));
            if (raw <= 0m)
                return 0m;
            decimal bps = raw < 1m ? raw * 10000m : raw;
            return Math.Round(Math.Min(250m, bps), 4);
        }

        private static int ParseOosSampleCount(string oosSamples)
        {
            int total = 0;
            string[] keys = new[] { "o", "r", "g", "v" };
            for (int i = 0; i < keys.Length; i++)
            {
                int parsed;
                string value = ExtractSlashPairValue(oosSamples, keys[i]);
                if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                    total += Math.Max(0, parsed);
            }
            return total;
        }

        private static PacketExpectedMoveDistribution BuildOosEdgeExpectedMoveDistribution(string fields, string oos, bool oosPass)
        {
            string oosEdges = FirstNonNone(ExtractDelimitedValue(fields, "oos_edge"), "NONE");
            decimal oosBps = ParseOosEdgeBps(oosEdges, "oos");
            decimal recentBps = ParseOosEdgeBps(oosEdges, "recent");
            decimal validationBps = ParseOosEdgeBps(oosEdges, "val");
            decimal regimeBps = ParseOosEdgeBps(oosEdges, "regime");
            decimal trainBps = ParseOosEdgeBps(oosEdges, "train");
            decimal selectedBase = FirstNonZeroDecimal(
                recentBps > 0m && oosBps > 0m ? Math.Round((recentBps + oosBps) / 2m, 4) : 0m,
                FirstNonZeroDecimal(
                    oosBps,
                    FirstNonZeroDecimal(
                        validationBps,
                        FirstNonZeroDecimal(regimeBps, trainBps))));
            if (selectedBase <= 0m)
                return null;
            selectedBase = Math.Min(50m, selectedBase);
            var result = new PacketExpectedMoveDistribution();
            result.Source = "OOS_EDGE_PROJECTION_CAPPED";
            result.SourceVerdict = oosPass ? "OK" : "EXPECTED_MOVE_SOURCE_WEAK";
            result.P50 = Math.Round(Math.Max(0m, selectedBase * 0.7500m), 4);
            result.P70 = Math.Round(Math.Max(result.P50, selectedBase), 4);
            result.P90 = Math.Round(Math.Max(result.P70, Math.Min(75m, selectedBase * 1.3500m)), 4);
            result.Selected = oosPass ? result.P70 : result.P50;
            result.SampleCount = ParseOosSampleCount(ExtractDelimitedValue(fields, "oos_samples"));
            if (result.SampleCount <= 0)
                result.SampleCount = 1;
            result.ThinSampleShrink = !oosPass || result.SampleCount < 5;
            return result;
        }

        private static string BuildDryGateSeedFields(ExecutionSessionState session, string rowFields, string readback, string key, string oos, UnifiedExchangeClient testnetClient)
        {
            return BuildDryGateSeedFields(session, rowFields, readback, key, oos, testnetClient, null);
        }

        private static string BuildDryGateSeedFields(ExecutionSessionState session, string rowFields, string readback, string key, string oos, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
        {
            string fields = SafeText(rowFields, string.Empty);
            fields = SetDelimitedValueCanonical(fields, "bid", "NONE");
            fields = SetDelimitedValueCanonical(fields, "ask", "NONE");
            fields = SetDelimitedValueCanonical(fields, "spread_bps", "NONE");
            fields = SetDelimitedValueCanonical(fields, "entry_price", "NONE");
            fields = SetDelimitedValueCanonical(fields, "entry_reference_price", "NONE");
            fields = SetDelimitedValueCanonical(fields, "maker_reference_price", "NONE");
            fields = SetDelimitedValueCanonical(fields, "qty", "NONE");
            fields = SetDelimitedValueCanonical(fields, "notional", "NONE");
            fields = SetDelimitedValueCanonical(fields, "notional_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "size_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "spread_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "fee_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "slippage_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "depth_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "fill_risk_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "exit_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "unknown_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "total_cost_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "expected_gross_move_usdt", "NONE");
            fields = SetDelimitedValueCanonical(fields, "expected_net_bps", "NONE");
            fields = SetDelimitedValueCanonical(fields, "total_cost_bps", "NONE");
            fields = SetDelimitedValueCanonical(fields, "mtc", "NONE");
            if (session != null && !string.IsNullOrEmpty(session.CandidateScanTruth))
            {
                string bestKey = ExtractDelimitedValue(session.CandidateScanTruth, "best");
                bool isMatch = false;
                if (!string.IsNullOrEmpty(bestKey))
                {
                    if (string.Equals(bestKey, key, System.StringComparison.OrdinalIgnoreCase))
                    {
                        isMatch = true;
                    }
                    else
                    {
                        string bestSymbol;
                        string bestSide;
                        string bestHorizon;
                        SplitRejectKey(bestKey, out bestSymbol, out bestSide, out bestHorizon);

                        string keySymbol;
                        string keySide;
                        string keyHorizon;
                        SplitRejectKey(key, out keySymbol, out keySide, out keyHorizon);

                        if (string.Equals(bestSymbol, keySymbol, System.StringComparison.OrdinalIgnoreCase)
                            && string.Equals(bestSide, keySide, System.StringComparison.OrdinalIgnoreCase))
                        {
                            isMatch = true;
                        }
                    }
                }
                if (isMatch)
                {
                    string scanMove = ExtractDelimitedValue(session.CandidateScanTruth, "expected_move_bps");
                    string scanNet = ExtractDelimitedValue(session.CandidateScanTruth, "expected_net_bps");
                    string scanMtc = ExtractDelimitedValue(session.CandidateScanTruth, "mtc");
                    decimal moveVal = ParseDecimal(scanMove, 0m);
                    decimal netVal = ParseDecimal(scanNet, 0m);
                    decimal mtcVal = ParseDecimal(scanMtc, 0m);
                    if (moveVal > 0m)
                    {
                        fields = SetDelimitedValue(fields, "expected_move_bps", moveVal.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                        fields = SetDelimitedValue(fields, "expected_move_seed", "CANONICAL_SCAN_TRUTH");
                    }
                    if (netVal != 0m)
                    {
                        fields = SetDelimitedValue(fields, "expected_net_bps", netVal.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    if (mtcVal != 0m)
                    {
                        fields = SetDelimitedValue(fields, "mtc", mtcVal.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
            }
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            if (string.Equals(ExtractDelimitedValue(fields, "symbol"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "symbol", symbol);
            if (string.Equals(ExtractDelimitedValue(fields, "side"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "side", side);
            if (string.Equals(ExtractDelimitedValue(fields, "horizon"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "horizon", horizon);
            if (string.Equals(ExtractDelimitedValue(fields, "event_epoch"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "event_epoch", FormatRuntimeUtc(DateTime.UtcNow));
            if (string.Equals(ExtractDelimitedValue(fields, "regime"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "regime", FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Regime), "UNKNOWN_REGIME"));
            if (string.Equals(ExtractDelimitedValue(fields, "route"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "route", "USDT_MAKER");
            if (!HasPositiveDelimitedValue(fields, "leverage"))
                fields = SetDelimitedValue(fields, "leverage", "1");
            if (string.Equals(ExtractDelimitedValue(fields, "ttl_state"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "ttl_state", "DRY_GATE_RECHECK_PENDING");
            bool oosPassSeed = IsOosPassForLegal(oos);
            if (!HasPositiveDelimitedValue(fields, "expected_move_bps")
                && !HasPositiveDelimitedValue(fields, "move_bps")
                && !HasPositiveDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps))
            {
                if (oosPassSeed)
                    fields = SetDelimitedValue(fields, "expected_move_seed", "EXPECTED_MOVE_SOURCE_MISSING_BLOCK");
                else
                {
                    fields = SetDelimitedValue(fields, "expected_move_bps", "10.0000");
                    fields = SetDelimitedValue(fields, "expected_move_seed", "EXPECTED_MOVE_FLOOR_SOURCE");
                }
            }

            decimal bid = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "bid"), ExtractDelimitedValue(readback, ReadbackKeys.BookBidPrice), "0"), 0m);
            decimal ask = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "ask"), ExtractDelimitedValue(readback, ReadbackKeys.BookAskPrice), "0"), 0m);
            string matchingCard = BuildDecisionCardForCandidateKey(session, key);
            if ((bid <= 0m || ask <= 0m || bid >= ask) && !string.IsNullOrWhiteSpace(matchingCard))
            {
                decimal cardBid = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(matchingCard, "bid"), "0"), 0m);
                decimal cardAsk = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(matchingCard, "ask"), "0"), 0m);
                if (cardBid > 0m && cardAsk > 0m && cardBid < cardAsk)
                {
                    bid = cardBid;
                    ask = cardAsk;
                    fields = SetDelimitedValue(fields, "bid", bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                    fields = SetDelimitedValue(fields, "ask", ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                    decimal mid = (bid + ask) / 2m;
                    if (mid > 0m)
                        fields = SetDelimitedValue(fields, "spread_bps", Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    fields = SetDelimitedValue(fields, "book_age_sec", "0");
                    fields = SetDelimitedValue(fields, "book_source", "DECISION_CARD_LIVE_BOOK");
                    fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                    fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
                }
            }
            if ((bid <= 0m || ask <= 0m || bid >= ask) && session != null && string.Equals(symbol, SafeText(session.OwnerSymbol, "NONE"), StringComparison.OrdinalIgnoreCase) && session.BookBidPrice > 0m && session.BookAskPrice > 0m && session.BookBidPrice < session.BookAskPrice)
            {
                bid = session.BookBidPrice;
                ask = session.BookAskPrice;
                fields = SetDelimitedValue(fields, "bid", bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "ask", ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                decimal mid = (bid + ask) / 2m;
                if (mid > 0m)
                    fields = SetDelimitedValue(fields, "spread_bps", Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "book_age_sec", "0");
                fields = SetDelimitedValue(fields, "book_source", "HOT_SESSION_LIVE_BOOK");
                fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
            }
            bool needsBook = (bid <= 0m || ask <= 0m || !HasPositiveDelimitedValue(fields, "entry_price") || !HasPositiveDelimitedValue(fields, "entry_reference_price"))
                && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && (IsOosPassForLegal(oos)
                    || string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase));
            if (needsBook)
            {
                BinanceMainnetReadOnlyClient mainnetClient = mainnetReadOnlyClient;
                if (mainnetClient == null)
                {
                    try { mainnetClient = new BinanceMainnetReadOnlyClient(); } catch { }
                }
                if (mainnetClient != null)
                {
                    try
                    {
                        BinanceBookTickerResult book = mainnetClient.GetBookTicker(symbol);
                        if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                        {
                            bid = book.BidPrice;
                            ask = book.AskPrice;
                            fields = SetDelimitedValue(fields, "bid", bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                            fields = SetDelimitedValue(fields, "ask", ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                            decimal mid = (bid + ask) / 2m;
                            if (mid > 0m)
                                fields = SetDelimitedValue(fields, "spread_bps", Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                            fields = SetDelimitedValue(fields, "book_age_sec", "0");
                            fields = SetDelimitedValue(fields, "book_source", "DIRECT_MAINNET_BOOK_TICKER");
                            fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                            fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
                            PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
                            string scaleVerdict = string.Equals(scaleInfo.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase)
                                ? "PRICE_SCALE_OK_1000_CONTRACT_PENDING_OUTCOME"
                                : "PRICE_SCALE_OK_PENDING_OUTCOME";
                            fields = SetDelimitedValue(fields, "price_scale_verdict", scaleVerdict);
                        }
                    }
                    catch
                    {
                    }
                }
                if ((bid <= 0m || ask <= 0m) && testnetClient != null)
                {
                    try
                    {
                        BinanceBookTickerResult book = testnetClient.GetBookTicker(symbol);
                        if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                        {
                            bid = book.BidPrice;
                            ask = book.AskPrice;
                            fields = SetDelimitedValue(fields, "bid", bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                            fields = SetDelimitedValue(fields, "ask", ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                            decimal mid = (bid + ask) / 2m;
                            if (mid > 0m)
                                fields = SetDelimitedValue(fields, "spread_bps", Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                            fields = SetDelimitedValue(fields, "book_age_sec", "0");
                            fields = SetDelimitedValue(fields, "book_source", "DIRECT_BOOK_TICKER");
                            fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                            fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
                            PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
                            string scaleVerdict = string.Equals(scaleInfo.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase)
                                ? "PRICE_SCALE_OK_1000_CONTRACT_PENDING_OUTCOME"
                                : "PRICE_SCALE_OK_PENDING_OUTCOME";
                            fields = SetDelimitedValue(fields, "price_scale_verdict", scaleVerdict);
                        }
                    }
                    catch
                    {
                    }
                    if (bid <= 0m || ask <= 0m)
                    {
                        try
                        {
                            List<BinanceBookTickerResult> fallbackBooks = testnetClient.GetAllBookTickers();
                            if (fallbackBooks != null)
                            {
                                for (int bookIndex = 0; bookIndex < fallbackBooks.Count; bookIndex++)
                                {
                                    BinanceBookTickerResult fallbackBook = fallbackBooks[bookIndex];
                                    if (fallbackBook == null
                                        || !fallbackBook.Success
                                        || !string.Equals(fallbackBook.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                                        || fallbackBook.BidPrice <= 0m
                                        || fallbackBook.AskPrice <= 0m)
                                        continue;
                                    bid = fallbackBook.BidPrice;
                                    ask = fallbackBook.AskPrice;
                                    fields = SetDelimitedValue(fields, "bid", bid.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                                    fields = SetDelimitedValue(fields, "ask", ask.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                                    decimal mid = (bid + ask) / 2m;
                                    if (mid > 0m)
                                        fields = SetDelimitedValue(fields, "spread_bps", Math.Round(Math.Abs(ask - bid) / mid * 10000m, 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                                    fields = SetDelimitedValue(fields, "book_age_sec", "0");
                                    fields = SetDelimitedValue(fields, "book_source", "FULL_UNIVERSE_BOOK_TICKER_FALLBACK");
                                    fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                                    fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
                                    PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
                                    string scaleVerdict = string.Equals(scaleInfo.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase)
                                        ? "PRICE_SCALE_OK_1000_CONTRACT_PENDING_OUTCOME"
                                        : "PRICE_SCALE_OK_PENDING_OUTCOME";
                                    fields = SetDelimitedValue(fields, "price_scale_verdict", scaleVerdict);
                                    break;
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                if (bid <= 0m || ask <= 0m)
                {
                    fields = SetDelimitedValue(fields, "book_source", "BOOK_TICKER_MISSING_FOR_SYMBOL");
                    fields = SetDelimitedValue(fields, "price", "BOOK_TICKER_MISSING_FOR_SYMBOL");
                    fields = SetDelimitedValue(fields, "price_status", "BOOK_TICKER_MISSING_FOR_SYMBOL");
                }
            }

            bid = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "bid"), "0"), 0m);
            ask = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "ask"), "0"), 0m);
            decimal seededSpreadBps = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "spread_bps"), "0"), 0m);
            if (seededSpreadBps > 0m && !HasPositiveDelimitedValue(fields, "exit_cost_bps"))
            {
                fields = SetDelimitedValue(fields, "exit_cost_bps", seededSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "exit_cost_source", "BOOK_SPREAD_PROXY");
            }
            if (string.Equals(ExtractDelimitedValue(fields, "slippage_source"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "slippage_source", HasPositiveDelimitedValue(fields, "slippage_bps") ? "EXPLICIT" : "ZERO_DEFAULT");
            if (string.Equals(ExtractDelimitedValue(fields, "depth_source"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "depth_source", HasPositiveDelimitedValue(fields, "depth_bps") ? "EXPLICIT" : "ZERO_DEFAULT");
            if (string.Equals(ExtractDelimitedValue(fields, "fill_risk_source"), "NONE", StringComparison.OrdinalIgnoreCase))
                fields = SetDelimitedValue(fields, "fill_risk_source", HasPositiveDelimitedValue(fields, "fill_risk_bps") ? "EXPLICIT" : "ZERO_DEFAULT");
            decimal makerReference = 0m;
            decimal entryReference = 0m;
            if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
            {
                entryReference = bid;
                makerReference = ask;
            }
            else
            {
                entryReference = ask;
                makerReference = bid;
            }
            if (entryReference > 0m && !HasPositiveDelimitedValue(fields, "entry_reference_price"))
                fields = SetDelimitedValue(fields, "entry_reference_price", entryReference.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (makerReference > 0m && !HasPositiveDelimitedValue(fields, "entry_price"))
                fields = SetDelimitedValue(fields, "entry_price", makerReference.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (makerReference > 0m && !HasPositiveDelimitedValue(fields, "maker_reference_price"))
                fields = SetDelimitedValue(fields, "maker_reference_price", makerReference.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            if (bid > 0m && ask > 0m && makerReference > 0m)
            {
                if (string.Equals(ExtractDelimitedValue(fields, "book_source"), "NONE", StringComparison.OrdinalIgnoreCase))
                    fields = SetDelimitedValue(fields, "book_source", "SEEDED_BOOK_FIELDS");
                if (string.Equals(ExtractDelimitedValue(fields, "price"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(fields, "price"), "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    fields = SetDelimitedValue(fields, "price", "PRICE_REFERENCE_OK");
                if (string.Equals(ExtractDelimitedValue(fields, "price_status"), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(fields, "price_status"), "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    fields = SetDelimitedValue(fields, "price_status", "PRICE_REFERENCE_OK");
            }
            fields = SeedDirectTestnetFilterSizeFields(fields, symbol, makerReference, testnetClient);
            if (!HasPositiveDelimitedValue(fields, "notional") && !HasPositiveDelimitedValue(fields, "notional_usdt") && !HasPositiveDelimitedValue(fields, "size_usdt"))
            {
                fields = SetDelimitedValue(fields, "notional", PrimaryMinNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "notional_usdt", PrimaryMinNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "filter_source", "PRIMARY_MIN_NOTIONAL_FALLBACK");
            }
            decimal projectedNotional = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "notional"), ExtractDelimitedValue(fields, "notional_usdt"), "0"), 0m);
            if (makerReference > 0m && projectedNotional > 0m && !HasPositiveDelimitedValue(fields, "qty"))
                fields = SetDelimitedValue(fields, "qty", Math.Round(projectedNotional / makerReference, 8).ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
            return fields;
        }

        private static string SeedDirectTestnetFilterSizeFields(string fields, string symbol, decimal makerReference, UnifiedExchangeClient testnetClient)
        {
            if (testnetClient == null
                || string.IsNullOrWhiteSpace(symbol)
                || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || makerReference <= 0m)
                return fields;
            if (HasPositiveDelimitedValue(fields, "qty")
                && (HasPositiveDelimitedValue(fields, "notional") || HasPositiveDelimitedValue(fields, "notional_usdt") || HasPositiveDelimitedValue(fields, "size_usdt")))
                return fields;
            try
            {
                BinanceLotSizeFilter lot = BuildExactTestnetLotSizeFilter(testnetClient, symbol);
                if (lot == null || !lot.Found || !string.IsNullOrWhiteSpace(lot.Error) || lot.StepSize <= 0m)
                    lot = testnetClient.GetLotSizeFilter(symbol);
                if (lot == null || !lot.Found || !string.IsNullOrWhiteSpace(lot.Error) || lot.StepSize <= 0m)
                {
                    fields = SetDelimitedValue(fields, "filter_status", "TESTNET_FILTERS_NOT_READY");
                    fields = SetDelimitedValue(fields, "filter_source", "DIRECT_TESTNET_FILTERS_MISSING");
                    return fields;
                }
                decimal tickSize = BuildExactTestnetTickSize(testnetClient, symbol);
                decimal minNotional = lot.MinNotional > 0m ? lot.MinNotional : PrimaryMinNotional;
                decimal qty = CeilToStep(minNotional / makerReference, lot.StepSize);
                if (lot.MinQty > 0m && qty < lot.MinQty)
                    qty = CeilToStep(lot.MinQty, lot.StepSize);
                decimal notional = Math.Round(qty * makerReference, 4);
                if (lot.MinNotional > 0m && notional < lot.MinNotional)
                {
                    qty = CeilToStep((lot.MinNotional / makerReference) + lot.StepSize, lot.StepSize);
                    notional = Math.Round(qty * makerReference, 4);
                }
                if (qty <= 0m || notional <= 0m)
                {
                    fields = SetDelimitedValue(fields, "filter_status", "TESTNET_QTY_ROUNDING_ZERO");
                    fields = SetDelimitedValue(fields, "filter_source", "DIRECT_TESTNET_FILTERS_QTY_ZERO");
                    return fields;
                }
                fields = SetDelimitedValue(fields, "qty", qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "notional", notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "notional_usdt", notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "size_usdt", notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "filter_status", "FILTERS_READY");
                fields = SetDelimitedValue(fields, "filter_source", "DIRECT_TESTNET_FILTERS");
                fields = SetDelimitedValue(fields, "step_size", lot.StepSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                if (tickSize > 0m)
                    fields = SetDelimitedValue(fields, "tick_size", tickSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                fields = SetDelimitedValue(fields, "min_notional", minNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch
            {
                fields = SetDelimitedValue(fields, "filter_status", "TESTNET_FILTERS_NOT_READY");
                fields = SetDelimitedValue(fields, "filter_source", "DIRECT_TESTNET_FILTERS_EXCEPTION");
            }
            return fields;
        }

        private static decimal BuildExactTestnetTickSize(UnifiedExchangeClient testnetClient, string symbol)
        {
            if (testnetClient == null || string.IsNullOrWhiteSpace(symbol))
                return 0m;
            try
            {
                BinanceFuturesSymbolInfo exactInfo = testnetClient.GetFuturesSymbolInfo(symbol);
                if (exactInfo != null
                    && exactInfo.Success
                    && string.Equals(exactInfo.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                    && exactInfo.TickSize > 0m)
                    return exactInfo.TickSize;
                List<BinanceFuturesSymbolInfo> universe = testnetClient.GetTestnetFuturesUniverse();
                if (universe == null)
                    return 0m;
                for (int i = 0; i < universe.Count; i++)
                {
                    BinanceFuturesSymbolInfo info = universe[i];
                    if (info == null
                        || !info.Success
                        || !string.Equals(info.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                        || info.TickSize <= 0m)
                        continue;
                    return info.TickSize;
                }
            }
            catch
            {
            }
            return 0m;
        }

        private static PacketExpectedMoveDistribution BuildPacketExpectedMoveDistribution(ExecutionSessionState session, string rowFields, string readback, string key, string oos, RuntimeCanonicalCostModel cost)
        {
            string fields = SafeText(rowFields, string.Empty);
            var result = new PacketExpectedMoveDistribution
            {
                Source = "EXPECTED_MOVE_SOURCE_MISSING_BLOCK",
                SourceVerdict = "EXPECTED_MOVE_SOURCE_MISSING_BLOCK",
                P50 = 0m,
                P70 = 0m,
                P90 = 0m,
                Selected = 0m,
                ThinSampleShrink = true,
                SampleCount = 0
            };
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            symbol = FirstNonNone(cost == null ? null : cost.Symbol, ExtractDelimitedValue(fields, "symbol"), symbol, "NONE");
            side = FirstNonNone(cost == null ? null : cost.Side, ExtractDelimitedValue(fields, "side"), side, "NO_TRADE");
            horizon = BuildNormalizeCostHorizon(FirstNonNone(cost == null ? null : cost.Horizon, ExtractDelimitedValue(fields, "horizon"), horizon, "15m"));
            string regime = FirstNonNone(ExtractDelimitedValue(fields, "regime"), ExtractDelimitedValue(readback, ReadbackKeys.Regime), "UNKNOWN_REGIME");
            bool oosPass = IsOosPassForLegal(oos);
            PacketExpectedMoveDistribution ledger = BuildLedgerExpectedMoveDistribution(symbol, side, horizon, regime);
            if (ledger != null && ledger.SampleCount >= 5 && ledger.P50 > 0m)
            {
                ledger.Source = "CALIBRATED_LEDGER_BIN_DISTRIBUTION";
                ledger.SourceVerdict = "OK";
                ledger.Selected = oosPass ? ledger.P70 : ledger.P50;
                ledger.ThinSampleShrink = false;
                return ledger;
            }
            if (ledger != null && ledger.SampleCount >= 2 && ledger.P50 > 0m)
            {
                ledger.Source = "CALIBRATED_LEDGER_BIN_THIN_DISTRIBUTION";
                ledger.SourceVerdict = "OK";
                ledger.Selected = ledger.P50;
                ledger.ThinSampleShrink = true;
                return ledger;
            }
            PacketExpectedMoveDistribution oosEdgeProjection = BuildOosEdgeExpectedMoveDistribution(fields, oos, oosPass);
            if (oosEdgeProjection != null && oosEdgeProjection.Selected > 0m)
                return oosEdgeProjection;
            decimal explicitMove = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(fields, "expected_move_bps"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(fields, "move_bps"), 0m),
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps), 0m)));
            decimal impulse = FirstNonZeroDecimal(
                Math.Abs(ParseDecimal(ExtractDelimitedValue(fields, "event_impulse_bps"), 0m)),
                FirstNonZeroDecimal(
                    Math.Abs(ParseDecimal(ExtractDelimitedValue(fields, "return_1m_bps"), 0m)),
                    Math.Abs(ParseDecimal(ExtractDelimitedValue(fields, "return_5m_bps"), 0m))));
            if (impulse > 0m)
            {
                decimal capped = Math.Min(25.0000m, impulse);
                result.Source = "EVENT_IMPULSE_PROJECTION_CAPPED";
                result.SourceVerdict = "OK";
                result.P50 = Math.Round(capped * 0.6000m, 4);
                result.P70 = Math.Round(capped * 0.8500m, 4);
                result.P90 = Math.Round(capped, 4);
                result.Selected = oosPass ? result.P70 : result.P50;
                result.ThinSampleShrink = !oosPass;
                result.SampleCount = 1;
                return result;
            }
            string expectedMoveSeed = FirstNonNone(ExtractDelimitedValue(fields, "expected_move_seed"), "NONE");
            bool explicitIsFloorSeed = string.Equals(expectedMoveSeed, "EXPECTED_MOVE_FLOOR_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(expectedMoveSeed, "EXPECTED_MOVE_SOURCE_MISSING_BLOCK", StringComparison.OrdinalIgnoreCase);
            if (explicitMove > 0m && !IsExpectedMoveFloor(explicitMove) && !explicitIsFloorSeed)
            {
                result.Source = "EXPLICIT_BPS_UNIT_SAFE";
                result.SourceVerdict = "OK";
                result.P50 = Math.Round(explicitMove * 0.7000m, 4);
                result.P70 = Math.Round(explicitMove, 4);
                result.P90 = Math.Round(explicitMove * 1.5000m, 4);
                result.Selected = oosPass ? result.P70 : result.P50;
                result.ThinSampleShrink = !oosPass;
                result.SampleCount = 1;
                return result;
            }
            if (oosPass)
            {
                // Fallback expected move hydration per operator directive
                decimal fallbackMove = 0m;
                decimal midPrice = cost != null ? cost.EntryPrice : 0m;
                if (midPrice <= 0m)
                {
                    decimal bid = ParseDecimal(ExtractDelimitedValue(fields, "book_bid"), 0m);
                    decimal ask = ParseDecimal(ExtractDelimitedValue(fields, "book_ask"), 0m);
                    if (bid > 0m && ask > 0m)
                        midPrice = (bid + ask) / 2m;
                    else
                        midPrice = ParseDecimal(ExtractDelimitedValue(fields, "entry_limit_price"), 0m);
                }
                if (!string.IsNullOrEmpty(symbol) && symbol != "NONE" && midPrice > 0m)
                {
                    fallbackMove = Apex.Domains.DecisionKernel.VolatilityEngine.Instance.GetAtrBps(symbol, midPrice);
                }
                if (fallbackMove <= 0m)
                {
                    string normHz = BuildNormalizeCostHorizon(horizon);
                    if (normHz == "5m") fallbackMove = 15.0000m;
                    else if (normHz == "15m") fallbackMove = 25.0000m;
                    else if (normHz == "30m") fallbackMove = 35.0000m;
                    else if (normHz == "1h") fallbackMove = 50.0000m;
                    else if (normHz == "2h") fallbackMove = 60.0000m;
                    else if (normHz == "4h") fallbackMove = 80.0000m;
                    else if (normHz == "8h") fallbackMove = 100.0000m;
                    else fallbackMove = 50.0000m;
                }
                
                result.Source = "EXPECTED_MOVE_FALLBACK_HYDRATED";
                result.SourceVerdict = "OK";
                result.P50 = Math.Round(fallbackMove * 0.7000m, 4);
                result.P70 = Math.Round(fallbackMove, 4);
                result.P90 = Math.Round(fallbackMove * 1.5000m, 4);
                result.Selected = result.P70; // since oosPass is true, we select P70
                result.ThinSampleShrink = false;
                result.SampleCount = ledger == null ? 0 : ledger.SampleCount;
                return result;
            }
            decimal floorMove = FirstNonZeroDecimal(explicitMove, cost == null ? 0m : cost.ExpectedMoveBps);
            if (floorMove <= 0m)
                floorMove = 10.0000m;
            result.Source = "EXPECTED_MOVE_FLOOR_SOURCE";
            result.SourceVerdict = "EXPECTED_MOVE_SOURCE_WEAK";
            result.P50 = Math.Round(Math.Max(0m, floorMove * 0.7000m * 0.7000m), 4);
            result.P70 = Math.Round(Math.Max(result.P50, floorMove * 0.7000m), 4);
            result.P90 = Math.Round(Math.Max(result.P70, floorMove * 1.5000m * 0.7000m), 4);
            result.Selected = result.P50;
            result.ThinSampleShrink = true;
            result.SampleCount = ledger == null ? 0 : ledger.SampleCount;
            return result;
        }

        private static PacketExpectedMoveDistribution BuildLedgerExpectedMoveDistribution(string symbol, string side, string horizon, string regime)
        {
            string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
            string path = Path.Combine(combined, EconomicLedgerFile);
            if (!File.Exists(path))
                return null;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch
            {
                return null;
            }
            var moves = new List<decimal>();
            int start = Math.Max(0, lines.Length - 520);
            for (int i = start; i < lines.Length; i++)
            {
                string row = SafeText(lines[i], string.Empty);
                bool usableRecord = row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) >= 0
                    || row.IndexOf("\"record_type\":\"CALIBRATION_UPDATE\"", StringComparison.OrdinalIgnoreCase) >= 0
                    || row.IndexOf("\"record_type\":\"SCOREBOARD_ROLLUP\"", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!usableRecord)
                    continue;
                if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                    continue;
                string rowSymbol = FirstNonNone(ExtractJsonStringValue(row, "symbol"), "NONE");
                if (!string.Equals(rowSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                string decision = FirstNonNone(ExtractJsonStringValue(row, "decision_id"), "NONE");
                if (decision.IndexOf("_" + side + "_", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (decision.IndexOf("_" + horizon + "_", StringComparison.OrdinalIgnoreCase) < 0
                    && !string.Equals(FirstNonNone(ExtractJsonStringValue(row, "horizon"), horizon), horizon, StringComparison.OrdinalIgnoreCase))
                    continue;
                decimal move = Math.Abs(ParseDecimal(FirstNonNone(
                    ExtractJsonStringValue(row, "realized_move_bps"),
                    ExtractJsonStringValue(row, "after_cost_move_bps"),
                    ExtractJsonStringValue(row, "move_bps"),
                    ExtractJsonStringValue(row, "expected_move_bps"),
                    ExtractJsonStringValue(row, "mfe_bps"),
                    "0"), 0m));
                if (move > 0m && move <= 250m)
                    moves.Add(move);
                decimal p50 = Math.Abs(ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "p50_move_bps"), "0"), 0m));
                decimal p70 = Math.Abs(ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "p70_move_bps"), "0"), 0m));
                decimal p90 = Math.Abs(ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "p90_move_bps"), "0"), 0m));
                if (p50 > 0m && p50 <= 250m)
                    moves.Add(p50);
                if (p70 > 0m && p70 <= 250m)
                    moves.Add(p70);
                if (p90 > 0m && p90 <= 250m)
                    moves.Add(p90);
            }
            if (moves.Count == 0)
                return null;
            moves.Sort();
            var result = new PacketExpectedMoveDistribution();
            result.SampleCount = moves.Count;
            result.P50 = BuildPercentile(moves, 0.50m);
            result.P70 = BuildPercentile(moves, 0.70m);
            result.P90 = BuildPercentile(moves, 0.90m);
            result.Selected = result.P50;
            result.Source = "CALIBRATED_LEDGER_BIN_DISTRIBUTION";
            result.SourceVerdict = moves.Count >= 3 ? "OK" : "EXPECTED_MOVE_SOURCE_WEAK";
            result.ThinSampleShrink = moves.Count < 3;
            return result;
        }

        private static DryGatePacket BuildDryGatePacket(ExecutionSessionState session, string rowFields, string readback, NoLegalRankedRejectCandidate candidate, RuntimeCanonicalCostModel cost)
        {
            var packet = new DryGatePacket();
            string fields = SafeText(rowFields, string.Empty);
            packet.Key = FirstNonNone(candidate == null ? null : candidate.Key, "NONE");
            string keySymbol;
            string keySide;
            string keyHorizon;
            SplitRejectKey(packet.Key, out keySymbol, out keySide, out keyHorizon);
            packet.Symbol = FirstNonNone(cost == null ? null : cost.Symbol, ExtractDelimitedValue(fields, "symbol"), keySymbol, "NONE");
            packet.Side = FirstNonNone(cost == null ? null : cost.Side, ExtractDelimitedValue(fields, "side"), keySide, "NO_TRADE");
            packet.Horizon = BuildNormalizeCostHorizon(FirstNonNone(cost == null ? null : cost.Horizon, ExtractDelimitedValue(fields, "horizon"), keyHorizon, "15m"));
            packet.EventEpoch = FirstNonNone(ExtractDelimitedValue(fields, "event_epoch"), FormatRuntimeUtc(DateTime.UtcNow));
            packet.Regime = FirstNonNone(ExtractDelimitedValue(fields, "regime"), "UNKNOWN_REGIME");
            packet.Lane = FirstNonNone(candidate == null ? null : candidate.Lane, "SHADOW_LEARNING");
            packet.Bid = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "bid"), "0"), 0m);
            packet.Ask = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "ask"), "0"), 0m);
            packet.Mid = packet.Bid > 0m && packet.Ask > 0m ? Math.Round((packet.Bid + packet.Ask) / 2m, 8) : 0m;
            packet.SpreadBps = cost == null ? ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "spread_bps"), "0"), 0m) : cost.SpreadBps;
            packet.BookAgeSec = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "book_age_sec"), "0"), 0m);
            packet.BookSource = FirstNonNone(ExtractDelimitedValue(fields, "book_source"), packet.Bid > 0m && packet.Ask > 0m ? "PACKET_BOOK_FIELDS" : "BOOK_TICKER_MISSING_FOR_SYMBOL");
            packet.PriceStatus = FirstNonNone(ExtractDelimitedValue(fields, "price_status"), candidate == null ? null : candidate.Price, "UNKNOWN");
            packet.PriceScaleVerdict = FirstNonNone(ExtractDelimitedValue(fields, "price_scale_verdict"), "PRICE_SCALE_PENDING_PRICE_DATA");
            packet.Cost = cost;
            PacketExpectedMoveDistribution moveDistribution = BuildPacketExpectedMoveDistribution(session, fields, readback, packet.Key, candidate == null ? "UNKNOWN" : candidate.Oos, cost);
            string matchingCard = BuildDecisionCardForCandidateKey(session, packet.Key);
            bool useCanonicalCardMove = !string.IsNullOrWhiteSpace(matchingCard) && cost != null && cost.ExpectedMoveBps > 0m;
            packet.P50MoveBps = moveDistribution == null ? 0m : moveDistribution.P50;
            packet.P70MoveBps = moveDistribution == null ? 0m : moveDistribution.P70;
            packet.P90MoveBps = moveDistribution == null ? 0m : moveDistribution.P90;
            packet.SelectedExpectedMoveBps = useCanonicalCardMove ? cost.ExpectedMoveBps : (moveDistribution == null ? 0m : moveDistribution.Selected);
            packet.ExpectedMoveSource = useCanonicalCardMove ? "CANONICAL_CARD_COST_OBJECT" : (moveDistribution == null ? "EXPECTED_MOVE_SOURCE_MISSING_BLOCK" : moveDistribution.Source);
            packet.SourceVerdict = useCanonicalCardMove ? "OK" : (moveDistribution == null ? "EXPECTED_MOVE_SOURCE_MISSING_BLOCK" : moveDistribution.SourceVerdict);
            packet.ThinSampleShrink = useCanonicalCardMove ? false : (moveDistribution == null || moveDistribution.ThinSampleShrink);
            packet.ExpectedMoveSampleCount = useCanonicalCardMove ? Math.Max(1, moveDistribution == null ? 0 : moveDistribution.SampleCount) : (moveDistribution == null ? 0 : moveDistribution.SampleCount);
            packet.TotalCostBps = cost == null ? 0m : cost.TotalCostBps;
            packet.ExpectedNetBps = Math.Round(packet.SelectedExpectedMoveBps - packet.TotalCostBps, 4);
            packet.MaxCostGross = cost == null ? MaxExpectedCostToGrossRatio : cost.MaxCostGross;
            packet.MaxCostBps = packet.SelectedExpectedMoveBps > 0m && packet.MaxCostGross > 0m ? Math.Round(packet.SelectedExpectedMoveBps * packet.MaxCostGross, 4) : 0m;
            packet.CostGross = packet.SelectedExpectedMoveBps > 0m && packet.TotalCostBps > 0m ? Math.Round(packet.TotalCostBps / packet.SelectedExpectedMoveBps, 4) : 0m;
            packet.Mtc = packet.SelectedExpectedMoveBps > 0m && packet.TotalCostBps > 0m ? Math.Round(packet.SelectedExpectedMoveBps / packet.TotalCostBps, 4) : 0m;
            packet.MtcGap = Math.Max(0m, MinFullyLoadedMoveToCostRatio - packet.Mtc);
            packet.CostGapBps = Math.Max(0m, packet.TotalCostBps - packet.MaxCostBps);
            packet.SizeUsdt = cost == null ? ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "notional"), ExtractDelimitedValue(fields, "notional_usdt"), "0"), 0m) : cost.SizeUsdt;
            packet.FullyLoadedNet = packet.SizeUsdt > 0m ? Math.Round(packet.SizeUsdt * packet.ExpectedNetBps / 10000m, 4) : 0m;
            packet.NetGapBps = packet.SizeUsdt > 0m ? Math.Round(Math.Max(0m, MinFastMakerPrecheckNetUsdt - packet.FullyLoadedNet) / packet.SizeUsdt * 10000m, 4) : 0m;
            packet.TargetCostBps = packet.SelectedExpectedMoveBps > 0m ? Math.Round(packet.SelectedExpectedMoveBps / MinFullyLoadedMoveToCostRatio, 4) : 0m;
            packet.CostReduceBps = Math.Max(0m, packet.TotalCostBps - packet.TargetCostBps);
            packet.RequiredMoveBps = packet.TotalCostBps > 0m ? Math.Round(packet.TotalCostBps * MinFullyLoadedMoveToCostRatio, 4) : 0m;
            packet.RequiredSpreadBps = BuildRequiredSpreadBps(cost);
            packet.RequiredFeeBps = BuildRequiredFeeBps(cost);
            packet.EntryPrice = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(fields, "entry_price"), 0m),
                FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(fields, "entry_reference_price"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(fields, "maker_reference_price"), 0m),
                        cost != null ? cost.EntryPrice : 0m)));
            packet.Qty = FirstNonZeroDecimal(
                ParseDecimal(ExtractDelimitedValue(fields, "qty"), 0m),
                cost != null ? cost.Qty : 0m);
            packet.Leverage = (int)Math.Max(0m, ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "leverage"), "0"), 0m));
            packet.Route = FirstNonNone(ExtractDelimitedValue(fields, "route"), "USDT_MAKER");
            packet.MakerPrecheck = FirstNonNone(
                ExtractDelimitedValue(fields, "packet_maker_precheck"),
                candidate == null ? null : candidate.Maker,
                ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState),
                "UNKNOWN");
            packet.SideVerdict = BuildSideStabilityCourtVerdict(candidate == null ? "UNKNOWN" : candidate.Oos, candidate == null ? "UNKNOWN" : candidate.Root, packet.Side);
            packet.NoTradeVerdict = packet.SideVerdict.IndexOf("SIDE_STABLE_PASS", StringComparison.OrdinalIgnoreCase) >= 0 ? "SIDE_BEATS_NO_TRADE_PENDING_COST" : "NO_TRADE_DOMINATES_OR_SIDE_UNSTABLE";
            packet.EntryPriceQuality = BuildPacketEntryPriceQuality(packet);
            if (packet.MakerPrecheck.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0
                && packet.Route.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0
                && packet.EntryPriceQuality.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                && packet.Bid > 0m
                && packet.Ask > 0m
                && packet.EntryPrice > 0m
                && packet.Qty > 0m)
                packet.MakerPrecheck = "PACKET_MAKER_PRECHECK_PASS";
            packet.MakerFillProbability = ParseDecimal(FirstNonNone(ExtractDelimitedValue(fields, "maker_fill_probability"), ExtractDelimitedValue(readback, ReadbackKeys.MakerFillProbability), "0"), 0m);
            if (packet.MakerFillProbability <= 0m
                && packet.MakerPrecheck.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                && packet.EntryPriceQuality.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0)
                packet.MakerFillProbability = 0.5000m;
            packet.DepthSufficient = BuildPacketDepthSufficient(fields, readback);
            packet.ExitCostSource = FirstNonNone(ExtractDelimitedValue(fields, "exit_cost_source"), HasPositiveDelimitedValue(fields, "exit_cost_bps") ? "EXPLICIT_OR_DERIVED" : "NONE");
            packet.EntryFeasibility = packet.EntryPrice > 0m && packet.Qty > 0m && packet.EntryPriceQuality.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0 && packet.MakerPrecheck.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0 ? "MAKER_ENTRY_FEASIBLE" : "MAKER_ENTRY_INCOMPLETE";
            packet.ExitFeasibility = packet.Bid > 0m && packet.Ask > 0m && packet.TotalCostBps > 0m && !string.Equals(packet.ExitCostSource, "NONE", StringComparison.OrdinalIgnoreCase) && packet.DepthSufficient.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) < 0 ? "REDUCE_ONLY_GTX_EXIT_FEASIBLE_PROXY" : "REDUCE_ONLY_GTX_EXIT_NOT_PROVEN";
            packet.TtlState = packet.Mtc >= 2.7000m && packet.CostGapBps <= EventCostGapHotBps ? "DRY_GATE_RECHECK_5S" : (packet.Mtc < 2.0000m ? "COOLDOWN_MTC_LT_2" : "DRY_GATE_RECHECK_15_TO_60S");
            packet.RecheckSec = packet.Mtc >= 2.7000m && packet.CostGapBps <= EventCostGapHotBps ? 5 : (packet.Mtc < 2.0000m ? 60 : 15);
            packet.CostHydrationState = BuildDryGatePacketCostHydrationState(packet);
            packet.CardProjection = BuildDryGatePacketCardProjection(packet);
            packet.Root = BuildOosPassDryGateRoot(packet);
            packet.Gap = "mtc_gap=" + FormatRuntimeDecimal(packet.MtcGap, 4) + "/cost_gap_bps=" + FormatRuntimeDecimal(packet.CostGapBps, 4) + "/net_gap_bps=" + FormatRuntimeDecimal(packet.NetGapBps, 4);
            packet.Unlock = BuildOosPassDryGateUnlock(packet.Root);
            packet.SubmitUnlock = false;
            return packet;
        }

        private static string BuildPacketEntryPriceQuality(DryGatePacket packet)
        {
            if (packet == null || packet.EntryPrice <= 0m || packet.Bid <= 0m || packet.Ask <= 0m)
                return "POST_ONLY_PRICE_MISSING_BOOK";
            if (string.Equals(packet.Side, "LONG", StringComparison.OrdinalIgnoreCase))
                return packet.EntryPrice <= packet.Bid ? "POST_ONLY_PRICE_OK" : "POST_ONLY_PRICE_CROSSES_SPREAD";
            if (string.Equals(packet.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return packet.EntryPrice >= packet.Ask ? "POST_ONLY_PRICE_OK" : "POST_ONLY_PRICE_CROSSES_SPREAD";
            return "POST_ONLY_PRICE_SIDE_UNKNOWN";
        }

        private static string BuildPacketDepthSufficient(string fields, string readback)
        {
            string depth = FirstNonNone(
                ExtractDelimitedValue(fields, "depth_sufficiency"),
                ExtractDelimitedValue(readback, ReadbackKeys.DepthSufficiency),
                ExtractDelimitedValue(readback, ReadbackKeys.Depth),
                "DEPTH_PROXY_ONLY");
            if (depth.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) >= 0
                || depth.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                || depth.IndexOf("THIN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DEPTH_BLOCK";
            if (depth.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                || depth.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DEPTH_OK";
            return "DEPTH_PROXY_ONLY";
        }

        private static string BuildDryGatePacketCostHydrationState(DryGatePacket packet)
        {
            if (packet == null || packet.Cost == null)
                return "COST_SOURCE_MISSING_BLOCK:CANONICAL_COST_OBJECT";
            if (!string.Equals(FirstNonNone(packet.Cost.ScopeStatus, "SCOPED_COST_INCOMPLETE"), "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:scope_" + SafeRuntimeToken(FirstNonNone(packet.Cost.MissingScopeFields, "UNKNOWN"));
            if (!string.Equals(FirstNonNone(packet.Cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:UNIT_" + SafeRuntimeToken(packet.Cost.UnitConsistencyVerdict);
            if (packet.TotalCostBps <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:total_cost_bps";
            if (!packet.Cost.ComponentMatch)
                return "COST_SOURCE_MISSING_BLOCK:COMPONENT_RECONCILIATION";
            if (string.Equals(FirstNonNone(packet.Cost.DominantComponent, "UNKNOWN"), "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(FirstNonNone(packet.Cost.DominantComponent, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return "COST_SOURCE_MISSING_BLOCK:dominant_component";
            if (packet.Cost.FeeBps <= 0m && packet.Cost.SpreadBps <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:fee_or_spread_bps";
            if (packet.Cost.ExitCostBps <= 0m)
                return "COST_SOURCE_MISSING_BLOCK:exit_cost_bps";
            return "COST_HYDRATED";
        }

        private static bool IsDryGatePacketExpectedMoveTooSmallProven(DryGatePacket packet)
        {
            if (packet == null)
                return false;
            return packet.SelectedExpectedMoveBps <= 0m
                || packet.TotalCostBps <= 0m
                || (packet.RequiredMoveBps > 0m && packet.SelectedExpectedMoveBps <= packet.RequiredMoveBps)
                || packet.ExpectedNetBps <= 0m
                || packet.Mtc < MinFullyLoadedMoveToCostRatio
                || packet.CostGapBps > 0m;
        }

        private static string BuildDryGatePacketCostGateText(DryGatePacket packet, string fallback)
        {
            if (packet == null)
                return FirstNonNone(fallback, "COST_OBJECT_INCOMPLETE");
            if (packet.Cost == null)
                return "COST_OBJECT_INCOMPLETE";
            if (!string.Equals(FirstNonNone(packet.Cost.ScopeStatus, "SCOPED_COST_INCOMPLETE"), "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
                return "COST_OBJECT_INCOMPLETE";
            if (!string.Equals(FirstNonNone(packet.Cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_COST_MISMATCH";
            if (FirstNonNone(packet.CostHydrationState, "COST_SOURCE_MISSING_BLOCK").IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_OBJECT_INCOMPLETE";
            if (!packet.Cost.ComponentMatch || packet.TotalCostBps <= 0m)
                return "COST_OBJECT_INCOMPLETE";
            if (IsDryGatePacketExpectedMoveTooSmallProven(packet))
                return "EXPECTED_MOVE_TOO_SMALL";
            if (packet.Mtc >= MinFullyLoadedMoveToCostRatio
                && packet.CostGapBps <= 0m
                && packet.ExpectedNetBps > 0m
                && packet.NetGapBps <= 0m)
                return "NONE";
            return FirstNonNone(fallback, "COST_OBJECT_INCOMPLETE");
        }

        private static string BuildDryGatePacketCardProjection(DryGatePacket packet)
        {
            var missing = new List<string>();
            if (packet == null)
                return "CARD_SOURCE_MISSING_BLOCK:packet";
            if (string.Equals(packet.Symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("symbol");
            if (string.Equals(packet.Side, "NO_TRADE", StringComparison.OrdinalIgnoreCase) || string.Equals(packet.Side, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("side");
            if (string.Equals(packet.Horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                missing.Add("horizon");
            if (packet.PriceStatus.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0
                || packet.PriceScaleVerdict.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0
                || packet.Bid <= 0m
                || packet.Ask <= 0m)
            {
                packet.MissingFields = missing.Count == 0 ? "price_reference" : string.Join(",", missing.ToArray()) + ",price_reference";
                if (packet.PriceStatus.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                    || packet.BookSource.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "BOOK_TICKER_MISSING_FOR_SYMBOL";
                if (packet.PriceScaleVerdict.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || packet.PriceScaleVerdict.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PRICE_SCALE_BLOCK";
                return "PRICE_REFERENCE_UNAVAILABLE";
            }
            if (packet.EntryPrice <= 0m)
                missing.Add("entry_price");
            if (packet.SizeUsdt <= 0m && packet.Qty <= 0m)
                missing.Add("qty_or_size");
            if (packet.Leverage <= 0)
                missing.Add("leverage");
            if (packet.Route.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("route");
            if (packet.MakerPrecheck.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("maker_precheck");
            if (FirstNonNone(packet.TtlState, "NONE").IndexOf("RECHECK", StringComparison.OrdinalIgnoreCase) < 0
                && FirstNonNone(packet.TtlState, "NONE").IndexOf("COOLDOWN", StringComparison.OrdinalIgnoreCase) < 0)
                missing.Add("TTL");
            packet.MissingFields = missing.Count == 0 ? "NONE" : string.Join(",", missing.ToArray());
            if (missing.Count == 0)
                return "CARD_PROJECTED_COMPLETE";
            return "CARD_SOURCE_MISSING_BLOCK:" + SafeRuntimeToken(packet.MissingFields);
        }


        private static decimal BuildRequiredSpreadBps(RuntimeCanonicalCostModel cost)
        {
            if (cost == null || cost.ExpectedMoveBps <= 0m || cost.MaxCostGross <= 0m)
                return 0m;
            if (cost.CostGross > cost.MaxCostGross
                && cost.CostGross > 0m
                && cost.SpreadBps > 0m
                && string.Equals(FirstNonNone(cost.DominantComponent, "UNKNOWN"), "SPREAD", StringComparison.OrdinalIgnoreCase))
                return Math.Round(Math.Max(0m, cost.SpreadBps * cost.MaxCostGross / cost.CostGross), 4);
            decimal maxAllowedCostBps = cost.ExpectedMoveBps * cost.MaxCostGross;
            decimal nonSpreadCostBps = Math.Max(0m, cost.FeeBps)
                + Math.Max(0m, cost.SlippageBps)
                + Math.Max(0m, cost.DepthBps)
                + Math.Max(0m, cost.FillRiskBps);
            return Math.Round(Math.Max(0m, maxAllowedCostBps - nonSpreadCostBps), 4);
        }


        private static MakerCostRepairInput BuildMakerCostRepairInput(RuntimeCanonicalCostModel cost, string blocker)
        {
            if (cost == null)
                return null;
            decimal gap = Math.Max(0m, cost.CostGapBps);
            gap = Math.Max(gap, cost.CostGrossGap);
            gap = Math.Max(gap, cost.MtcGap);
            gap = Math.Max(gap, cost.NetGapBps);
            string component = FirstNonNone(cost.DominantComponent, BuildDominantCostComponent(blocker, cost.SpreadBps, cost.FeeBps, cost.SlippageBps, cost.DepthBps, cost.FillRiskBps), blocker, "UNKNOWN");
            if (string.Equals(component, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                component = FirstNonNone(blocker, "UNKNOWN");
            return new MakerCostRepairInput
            {
                CostGap = gap,
                CostBlockerComponent = component,
                MakerPossible = cost.ComponentMatch && cost.ExpectedNetBps > 0m && cost.MoveToCostRatio >= MinFullyLoadedMoveToCostRatio,
                MakerExpectedNet = cost.ExpectedNetBps,
                TakerExpectedNet = 0m,
                MakerFillProbability = 1m,
                MakerWaitRisk = 0m,
                MinMakerFillProbability = 0.0001m,
                BestCostGross = cost.CostGross,
                MaxExpectedCostToGrossRatio = cost.MaxCostGross,
                HistoricalAverageMove = cost.ExpectedMoveBps,
                OutOfSampleExpectancy = cost.ExpectedNetBps
            };
        }


        private static decimal BuildMtcTargetCostBps(RuntimeCanonicalCostModel cost)
        {
            if (cost == null || cost.ExpectedMoveBps <= 0m || MinFullyLoadedMoveToCostRatio <= 0m)
                return 0m;
            return Math.Round(cost.ExpectedMoveBps / MinFullyLoadedMoveToCostRatio, 4);
        }


        private static decimal BuildRequiredFeeBps(RuntimeCanonicalCostModel cost)
        {
            if (cost == null || cost.ExpectedMoveBps <= 0m || cost.MaxCostGross <= 0m)
                return 0m;
            decimal maxAllowedCostBps = cost.ExpectedMoveBps * cost.MaxCostGross;
            decimal nonFeeCostBps = Math.Max(0m, cost.SpreadBps)
                + Math.Max(0m, cost.SlippageBps)
                + Math.Max(0m, cost.DepthBps)
                + Math.Max(0m, cost.FillRiskBps)
                + Math.Max(0m, cost.ExitCostBps);
            return Math.Round(Math.Max(0m, maxAllowedCostBps - nonFeeCostBps), 4);
        }

        private static bool IsExpectedMoveFloor(decimal expectedMoveBps)
        {
            return expectedMoveBps > 0m && Math.Abs(expectedMoveBps - 10.0000m) <= 0.0001m;
        }

        private static decimal BuildExpectedMoveShrink(string oos, decimal expectedMoveBps)
        {
            if (expectedMoveBps <= 0m)
                return 0m;
            if (IsExpectedMoveFloor(expectedMoveBps))
                return 0.7000m;
            if (IsOosPassForLegal(oos))
                return 1.0000m;
            return 0.6500m;
        }


        private static decimal BuildExpectedMoveP90(RuntimeCanonicalCostModel cost, string oos)
        {
            decimal move = cost == null ? 0m : cost.ExpectedMoveBps;
            decimal shrink = BuildExpectedMoveShrink(oos, move);
            decimal p70 = BuildExpectedMoveP70(cost, oos);
            return Math.Round(Math.Max(p70, move * 1.5000m * shrink), 4);
        }

        private static decimal BuildSelectedExpectedMoveBps(RuntimeCanonicalCostModel cost, string oos)
        {
            if (cost == null || cost.ExpectedMoveBps <= 0m)
                return 0m;
            if (IsOosPassForLegal(oos) && !IsExpectedMoveFloor(cost.ExpectedMoveBps))
                return BuildExpectedMoveP70(cost, oos);
            return BuildExpectedMoveP50(cost, oos);
        }

        private static string BuildExpectedMoveSource(RuntimeCanonicalCostModel cost, string oos)
        {
            decimal move = cost == null ? 0m : cost.ExpectedMoveBps;
            if (move <= 0m)
                return "EXPECTED_MOVE_SOURCE_MISSING_BLOCK";
            if (IsExpectedMoveFloor(move))
                return "EXPECTED_MOVE_FLOOR_SOURCE";
            if (IsOosPassForLegal(oos))
                return "CALIBRATED_OOS_DISTRIBUTION";
            return "EVENT_TIME_DISTRIBUTION_SHRUNK";
        }

        private static string BuildExpectedMoveSourceVerdict(RuntimeCanonicalCostModel cost, string oos)
        {
            decimal move = cost == null ? 0m : cost.ExpectedMoveBps;
            if (move <= 0m)
                return "EXPECTED_MOVE_SOURCE_MISSING_BLOCK";
            if (IsExpectedMoveFloor(move))
                return "EXPECTED_MOVE_SOURCE_WEAK";
            return "OK";
        }

        private static bool BuildExpectedMoveThinSampleShrink(RuntimeCanonicalCostModel cost, string oos)
        {
            if (cost == null || cost.ExpectedMoveBps <= 0m)
                return true;
            if (IsExpectedMoveFloor(cost.ExpectedMoveBps))
                return true;
            return !IsOosPassForLegal(oos);
        }


        private sealed class RuntimeCanonicalCostModel
        {
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public string Source { get; set; }
            public string Basis { get; set; }
            public string DominantComponent { get; set; }
            public string CostFailReason { get; set; }
            public string ScopeKey { get; set; }
            public string ScopeStatus { get; set; }
            public string MissingScopeFields { get; set; }
            public bool SourceFresh { get; set; }
            public string ExactCostBlocker { get; set; }
            public decimal SizeUsdt { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal Qty { get; set; }
            public string BookTimeUtc { get; set; }
            public decimal ExpectedMoveBps { get; set; }
            public decimal SpreadBps { get; set; }
            public decimal FeeBps { get; set; }
            public decimal SlippageBps { get; set; }
            public decimal DepthBps { get; set; }
            public decimal FillRiskBps { get; set; }
            public decimal ExitCostBps { get; set; }
            public decimal TotalCostBps { get; set; }
            public decimal ExpectedNetBps { get; set; }
            public decimal MaxCostBps { get; set; }
            public decimal ExpectedGrossMoveUsdt { get; set; }
            public decimal SpreadCostUsdt { get; set; }
            public decimal FeeCostUsdt { get; set; }
            public decimal SlippageCostUsdt { get; set; }
            public decimal DepthCostUsdt { get; set; }
            public decimal FillRiskCostUsdt { get; set; }
            public decimal ExitCostUsdt { get; set; }
            public decimal UnknownCostUsdt { get; set; }
            public decimal TotalCostUsdt { get; set; }
            public decimal ComponentCostRatio { get; set; }
            public decimal ComponentCostRatioGap { get; set; }
            public decimal ExplicitCostGross { get; set; }
            public decimal CostGross { get; set; }
            public decimal MaxCostGross { get; set; }
            public decimal MoveToCostRatio { get; set; }
            public decimal FullyLoadedNet { get; set; }
            public decimal MtcGap { get; set; }
            public decimal CostGrossGap { get; set; }
            public decimal CostGapBps { get; set; }
            public decimal NetGap { get; set; }
            public decimal NetGapBps { get; set; }
            public decimal CostReductionNeeded { get; set; }
            public bool ComponentMatch { get; set; }
            public string UnitConsistencyVerdict { get; set; }
            public string UnitMismatchDetail { get; set; }
            public string LegacySessionCostQuarantine { get; set; }
        }

        private sealed class CostUnitComponent
        {
            public string Name { get; set; }
            public decimal Bps { get; set; }
            public decimal Usdt { get; set; }
            public decimal ExplicitUsdt { get; set; }
            public decimal ExpectedUsdt { get; set; }
            public decimal ImpliedBps { get; set; }
            public decimal GapUsdt { get; set; }
            public string Basis { get; set; }
            public string Verdict { get; set; }
        }

        private sealed class NoLegalRankedRejectCandidate
        {
            public string Key { get; set; }
            public string Oos { get; set; }
            public string OosFinality { get; set; }
            public string OosNext { get; set; }
            public string OosSamples { get; set; }
            public string OosMissing { get; set; }
            public string OosEdges { get; set; }
            public decimal Consistency { get; set; }
            public string Live { get; set; }
            public string Health { get; set; }
            public string CostGate { get; set; }
            public string Side { get; set; }
            public string Maker { get; set; }
            public string Price { get; set; }
            public string Root { get; set; }
            public string Gap { get; set; }
            public string Unlock { get; set; }
            public string Lane { get; set; }
            public string CostAction { get; set; }
            public string HorizonAction { get; set; }
            public string OosDemotion { get; set; }
            public int Priority { get; set; }
            public decimal RequiredSpreadBps { get; set; }
            public decimal SpreadReductionBps { get; set; }
            public RuntimeCanonicalCostModel Cost { get; set; }
            public DryGatePacket DryGatePacket { get; set; }
        }

        private sealed class DryGatePacket
        {
            public string Key { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public string EventEpoch { get; set; }
            public string Regime { get; set; }
            public string Lane { get; set; }
            public decimal Bid { get; set; }
            public decimal Ask { get; set; }
            public decimal Mid { get; set; }
            public decimal SpreadBps { get; set; }
            public decimal BookAgeSec { get; set; }
            public string BookSource { get; set; }
            public string PriceStatus { get; set; }
            public string PriceScaleVerdict { get; set; }
            public string ExpectedMoveSource { get; set; }
            public decimal P50MoveBps { get; set; }
            public decimal P70MoveBps { get; set; }
            public decimal P90MoveBps { get; set; }
            public decimal SelectedExpectedMoveBps { get; set; }
            public string SourceVerdict { get; set; }
            public bool ThinSampleShrink { get; set; }
            public int ExpectedMoveSampleCount { get; set; }
            public RuntimeCanonicalCostModel Cost { get; set; }
            public string CostHydrationState { get; set; }
            public decimal RequiredSpreadBps { get; set; }
            public decimal RequiredFeeBps { get; set; }
            public decimal CostReduceBps { get; set; }
            public decimal TargetCostBps { get; set; }
            public decimal RequiredMoveBps { get; set; }
            public decimal TotalCostBps { get; set; }
            public decimal ExpectedNetBps { get; set; }
            public decimal MaxCostBps { get; set; }
            public decimal CostGross { get; set; }
            public decimal MaxCostGross { get; set; }
            public decimal Mtc { get; set; }
            public decimal MtcGap { get; set; }
            public decimal CostGapBps { get; set; }
            public decimal NetGapBps { get; set; }
            public decimal FullyLoadedNet { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal Qty { get; set; }
            public decimal SizeUsdt { get; set; }
            public int Leverage { get; set; }
            public string Route { get; set; }
            public string TtlState { get; set; }
            public string CardProjection { get; set; }
            public string MissingFields { get; set; }
            public string SideVerdict { get; set; }
            public string NoTradeVerdict { get; set; }
            public string MakerPrecheck { get; set; }
            public string EntryPriceQuality { get; set; }
            public decimal MakerFillProbability { get; set; }
            public string DepthSufficient { get; set; }
            public string ExitCostSource { get; set; }
            public string EntryFeasibility { get; set; }
            public string ExitFeasibility { get; set; }
            public string Root { get; set; }
            public string Gap { get; set; }
            public string Unlock { get; set; }
            public int RecheckSec { get; set; }
            public bool SubmitUnlock { get; set; }
        }

        private sealed class PacketExpectedMoveDistribution
        {
            public string Source { get; set; }
            public string SourceVerdict { get; set; }
            public decimal P50 { get; set; }
            public decimal P70 { get; set; }
            public decimal P90 { get; set; }
            public decimal Selected { get; set; }
            public bool ThinSampleShrink { get; set; }
            public int SampleCount { get; set; }
        }

        private sealed class BlockerBackoffEntry
        {
            public string Signature { get; set; }
            public int RepeatCount { get; set; }
            public decimal LastCostGapBps { get; set; }
            public decimal LastMtc { get; set; }
            public DateTime LastSeenUtc { get; set; }
        }

        private sealed class MtcProximityCandidate
        {
            public string Key { get; set; }
            public string Lane { get; set; }
            public string Root { get; set; }
            public string Unlock { get; set; }
            public decimal Mtc { get; set; }
            public decimal MtcGap { get; set; }
            public decimal CostGapBps { get; set; }
            public decimal ExpectedNetBps { get; set; }
            public decimal MakerFillProbability { get; set; }
            public decimal TriggerStrength { get; set; }
        }
    }
}
