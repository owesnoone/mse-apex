using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        private static string CompactHotSessionField(string value, int max)
        {
            string safe = SafeText(value, "NONE").Replace("\r", " ").Replace("\n", " ").Trim();
            string suffix = "|session_compacted=true";
            while (safe.IndexOf(suffix + suffix, StringComparison.OrdinalIgnoreCase) >= 0)
                safe = safe.Replace(suffix + suffix, suffix);
            if (safe.Length <= max)
                return safe;
            if (safe.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                safe = safe.Substring(0, safe.Length - suffix.Length).TrimEnd('|', '~', ';');
            int usable = Math.Max(16, max - suffix.Length);
            int boundary = safe.LastIndexOfAny(new[] { '|', '~', ';' }, usable - 1, usable);
            if (boundary >= 16)
                usable = boundary;
            return safe.Substring(0, usable).TrimEnd('|', '~', ';') + suffix;
        }

        private static string NormalizeCompactFilterStatusText(string value)
        {
            string safe = SafeText(value, "NONE").Replace("\r", " ").Replace("\n", " ").Trim();
            if (safe.Length <= 0)
                return safe;
            if (safe.IndexOf("filter_status=NONE|filter_source=DIRECT_TESTNET_FILTERS", StringComparison.OrdinalIgnoreCase) >= 0)
                safe = safe.Replace("filter_status=NONE|filter_source=DIRECT_TESTNET_FILTERS", "filter_status=TESTNET_POSITION_SIZE_ZERO|filter_source=DIRECT_TESTNET_FILTERS");
            if (safe.IndexOf("filter_status:NONE~filter_source:DIRECT_TESTNET_FILTERS", StringComparison.OrdinalIgnoreCase) >= 0)
                safe = safe.Replace("filter_status:NONE~filter_source:DIRECT_TESTNET_FILTERS", "filter_status:TESTNET_POSITION_SIZE_ZERO~filter_source:DIRECT_TESTNET_FILTERS");
            string filterStatus = FirstNonNone(ExtractDelimitedValue(safe, "filter_status"), "NONE");
            if (!string.Equals(filterStatus, "NONE", StringComparison.OrdinalIgnoreCase))
                return safe;
            string filterSource = FirstNonNone(
                ExtractDelimitedValue(safe, "filter_source"),
                ExtractDelimitedValue(safe, "canonical_sizing_source"),
                "NONE");
            if (filterSource.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) < 0)
                return safe;
            decimal size = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(safe, "computed_size_usdt"),
                ExtractDelimitedValue(safe, "canonical_computed_size_usdt"),
                ExtractDelimitedValue(safe, "size_usdt"),
                "0"), 0m);
            decimal qty = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(safe, "computed_qty"),
                ExtractDelimitedValue(safe, "canonical_computed_qty"),
                ExtractDelimitedValue(safe, "qty"),
                "0"), 0m);
            string normalized = size > 0m && qty > 0m ? "FILTERS_READY" : "TESTNET_POSITION_SIZE_ZERO";
            return SetDelimitedValue(safe, "filter_status", normalized);
        }

        private static void ApplyHotSessionCompaction(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            if (session == null)
                return;
            if (string.IsNullOrWhiteSpace(session.OosRouteValidity) && !string.IsNullOrWhiteSpace(session.RouteSurvivalVerdict))
                session.OosRouteValidity = session.RouteSurvivalVerdict;
            ApplyCriticalSurfacePrefixRuntime.ApplyCriticalSurfacePrefix(session);
            ApplyOneKernelCandidateScanCardProjection(session);
            session.RiskSizingTruth = BuildRiskSizingTruthLine(session, testnetClient);
            session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "risk_sizing_truth", session.RiskSizingTruth);
            // session.SurvivorProductReadbackBundle = CompactHotSessionField(session.SurvivorProductReadbackBundle, 1500);
            session.NoLegalSlotRankedRejects = CompactHotSessionField(session.NoLegalSlotRankedRejects, 1200);
            session.LegalSlotDryProofTruth = CompactHotSessionField(session.LegalSlotDryProofTruth, 1200);
            session.DecisionCardTruth = CompactHotSessionField(NormalizeCompactFilterStatusText(session.DecisionCardTruth), 2400);
            session.TradeProofBundle = CompactHotSessionField(session.TradeProofBundle, 420);
            session.RouteProofBundle = CompactHotSessionField(session.RouteProofBundle, 420);
            session.CostForensicTruth = CompactHotSessionField(session.CostForensicTruth, 1200);
            session.CourtSpeedBundle = CompactHotSessionField(session.CourtSpeedBundle, 420);
            session.NearLegalEdgeTruth = CompactHotSessionField(session.NearLegalEdgeTruth, 420);
            session.OosPassLowCostBoard = CompactHotSessionField(session.OosPassLowCostBoard, 420);
            session.OosPassMtcProximityBoard = CompactHotSessionField(NormalizeCompactFilterStatusText(session.OosPassMtcProximityBoard), 420);
            session.NearLegalCostUnlockBoard = CompactHotSessionField(session.NearLegalCostUnlockBoard, 420);
            session.LiquidityFirstOosMinerBoard = CompactHotSessionField(session.LiquidityFirstOosMinerBoard, 420);
            session.FalseNegativeProbationQueue = CompactHotSessionField(session.FalseNegativeProbationQueue, 420);
            session.ExpectedMoveRealityBoard = CompactHotSessionField(session.ExpectedMoveRealityBoard, 420);
            session.EventStrengthQueueBoard = CompactHotSessionField(session.EventStrengthQueueBoard, 420);
            session.OosNearPassQueue = CompactHotSessionField(session.OosNearPassQueue, 420);
            session.OosNearPassRepairBoard = CompactHotSessionField(session.OosNearPassRepairBoard, 420);
            session.SideCourtExecutionQueue = CompactHotSessionField(session.SideCourtExecutionQueue, 420);
            session.CostCompressionWatchlist = CompactHotSessionField(session.CostCompressionWatchlist, 420);
            session.OosPassGapBoard = CompactHotSessionField(session.OosPassGapBoard, 420);
            session.OosFailDistributionBoard = CompactHotSessionField(session.OosFailDistributionBoard, 420);
            session.OosFailOutcomeAuditBoard = CompactHotSessionField(session.OosFailOutcomeAuditBoard, 420);
            session.OosPassDryGateBoard = CompactHotSessionField(NormalizeCompactFilterStatusText(session.OosPassDryGateBoard), 420);
            session.OosPassCardHydrationBoard = CompactHotSessionField(NormalizeCompactFilterStatusText(session.OosPassCardHydrationBoard), 420);
            session.MarketRadarBoard = CompactHotSessionField(session.MarketRadarBoard, 420);
            session.EventTriggerBoard = CompactHotSessionField(session.EventTriggerBoard, 420);
            session.BlockerBackoffBoard = CompactHotSessionField(session.BlockerBackoffBoard, 420);
            session.OutcomeLearningBoard = CompactHotSessionField(session.OutcomeLearningBoard, 420);
            session.MoneyPrinterReadinessTruth = CompactHotSessionField(session.MoneyPrinterReadinessTruth, 420);
        }


        private static void ApplyFlatBlockerReadbackProjection(ExecutionSessionState session)
        {
            if (session == null)
                return;
            string blocker = session.ExactBlocker;
            string readback = session.SurvivorProductReadbackBundle;
            readback = SafeText(session.SurvivorProductReadbackBundle, readback);
            session.ExactBlocker = blocker;
            readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, blocker);
            readback = SetDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker, blocker);
            session.SurvivorProductReadbackBundle = readback;
            ApplyCanonicalDecisionCardBlockerProjection(session);
        }


        private static string BuildRecoveredActiveSubmitSnapshotLine(
            string symbol,
            string side,
            string horizon,
            string orderId,
            string clientOrderId,
            string status)
        {
            DateTime nowUtc = DateTime.UtcNow;
            return "state=ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT"
                + "|symbol=" + SafeRuntimeToken(symbol)
                + "|side=" + SafeRuntimeToken(side)
                + "|horizon=" + SafeRuntimeToken(horizon)
                + "|order=" + SafeRuntimeToken(orderId)
                + "|client=" + SafeRuntimeToken(clientOrderId)
                + "|status=" + SafeRuntimeToken(status)
                + "|route=USDT_MAKER|style=MAKER_POST_ONLY"
                + "|snapshot=missing_original_submit_evidence"
                + "|cost=UNKNOWN_COST_BLOCK"
                + "|verdict=ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT"
                + "|utc=" + nowUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture)
                + "|israel=" + BuildIsraelTimeText(nowUtc);
        }

        private static bool IsRecoveredOrMissingSubmitSnapshot(string value)
        {
            string safe = SafeText(value, "NONE");
            return safe.IndexOf("state=RECOVERED_PENDING_ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ACTIVE_ORDER_MISSING_SUBMIT_SNAPSHOT", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("missing_original_submit_evidence", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
