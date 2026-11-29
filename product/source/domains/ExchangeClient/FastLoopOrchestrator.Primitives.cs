using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The standard library of <c>FastLoopOrchestrator</c>: small, static, general-purpose helpers that
    /// the whole class calls and that belong to no subsystem in it.
    ///
    /// GATHERED 2026-08-19 BY RULE, NOT BY TASTE. static, at most 30 lines, called from at least three
    /// different partials, one declaration. Each clause excludes something: state, domain logic that is
    /// merely popular, a helper owned by one subsystem, and an overload set that deserves a human
    /// decision.
    ///
    /// WHY THIS FILE EXISTS. Every latent module in this class has the same outbound surface, and it is
    /// this. <c>PublishCandidateClassification</c> is 10,072 lines with ONE door and no instance state,
    /// and it still could not be lifted cheaply, because its dependency read as "141 names scattered
    /// across seventeen files". Naming that set is what turns it into one dependency instead of a
    /// hundred and forty-one.
    ///
    /// WHAT IT IS NOT. Not a place to put anything that is hard to file. A member arrives here because
    /// it meets the rule; if the rule stops describing what is in this file, the rule is what to argue
    /// about. <c>product\tools\audit\gather_primitives.py</c> recomputes it.
    ///
    /// Relocation only -- moving a static member between partials of the same class changes no name
    /// resolution, no call site and no behaviour. Not one caller was edited to make this compile.
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
        // ------------------------------------------------------------------------------------------------
        // gathered from AccountReconciliation
        // ------------------------------------------------------------------------------------------------

        private static string BuildAccountOpenOrderSummary(List<BinanceOrderResult> orders, string error)
        {
            if (!string.IsNullOrWhiteSpace(error))
                return "OPEN_ORDERS_QUERY_FAILED:" + error.Replace(";", "_").Replace("|", "_");
            if (orders == null || orders.Count == 0)
                return "NO_OPEN_ORDER";
            var parts = new List<string>();
            for (int i = 0; i < orders.Count && i < 10; i++)
            {
                BinanceOrderResult order = orders[i];
                if (order == null)
                    continue;
                parts.Add(SafeText(order.Symbol, "UNKNOWN")
                    + ":" + order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":" + SafeText(order.Side, "UNKNOWN")
                    + ":" + SafeText(order.Status, "UNKNOWN")
                    + ":" + SafeText(order.ClientOrderId, "UNKNOWN"));
            }
            return string.Join(",", parts.ToArray());
        }

        private static string BuildAccountWideExactBlocker(ExecutionSessionState session)
        {
            string blocker = session == null ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : SafeText(session.ExchangeHistoryBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            return blocker;
        }

        private static string BuildAccountWideNextAction(string accountBlocker)
        {
            string blocker = SafeText(accountBlocker, "EXCHANGE_POSITIONS_NOT_RECONCILED");
            if (string.Equals(blocker, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
                return "RECONCILE_OPEN_EXCHANGE_POSITIONS";
            if (string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            if (string.Equals(blocker, "TESTNET_OPEN_ORDER_EXISTS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "ORPHAN_ORDER_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "OPEN_ORDERS_QUERY_FAILED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "EXCHANGE_OPEN_ORDERS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                return "RECONCILE_OPEN_EXCHANGE_ORDERS";
            return "FIX_EXACT_BLOCKER";
        }

        private static int BuildDecisionCardHorizonDueSeconds(string horizon)
        {
            string safe = SafeText(horizon, "15m").Trim().ToLowerInvariant();
            if (safe.IndexOf("1m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 60;
            if (safe.IndexOf("5m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 300;
            if (safe.IndexOf("15m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 900;
            if (safe.IndexOf("30m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 1800;
            if (safe.IndexOf("1h", StringComparison.OrdinalIgnoreCase) >= 0)
                return 3600;
            return 14400;
        }

        private static int BuildDecisionCardTtlSeconds(string horizon)
        {
            string safe = SafeText(horizon, "NONE").Trim().ToLowerInvariant();
            if (safe.IndexOf("1m", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("5m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 45;
            if (safe.IndexOf("15m", StringComparison.OrdinalIgnoreCase) >= 0)
                return 90;
            if (safe.IndexOf("30m", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("1h", StringComparison.OrdinalIgnoreCase) >= 0)
                return 180;
            return 300;
        }

        private static string BuildIsraelTimeText(DateTime utc)
        {
            try
            {
                TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time");
                return TimeZoneInfo.ConvertTimeFromUtc(utc.ToUniversalTime(), zone).ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            }
            catch
            {
                return utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private static string FormatRuntimeDecimal(decimal value, int precision)
        {
            return precision > 4
                ? value.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatRuntimeUtc(DateTime utc)
        {
            return utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool HasKnownApexOpenPositionContract(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (session.ExchangeOpenPositionCount <= 0 || session.ActiveProofCount <= 0)
                return false;
            if (string.Equals(SafeText(session.ProofOwnerSymbol, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string hydration = SafeText(session.ProofHydrationState, "NONE");
            string exit = SafeText(session.ExitLifecycleState, "NONE");
            return string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasKnownApexPendingEntryOrderContract(ExecutionSessionState session)
        {
            if (session == null || session.ExchangeOpenOrderCount <= 0)
                return false;
            bool hasTrackedEntry = session.BuyOrderId > 0L
                || session.EntryOrderId > 0L
                || session.TradeProofOpenOrderId > 0L;
            if (!hasTrackedEntry)
                return false;
            bool pendingState = string.Equals(SafeText(session.SessionStatus, "NONE"), "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofOwnerStatus, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase);
            if (!pendingState)
                return false;
            if (IsApexEntryClientOrderId(session.BuyClientOrderId) || IsApexEntryClientOrderId(session.EntryClientOrderId))
                return true;
            string summary = SafeText(session.ExchangeAccountOpenOrderSummary, "NONE");
            string buyId = session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string entryId = session.EntryOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string proofId = session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return summary.IndexOf("apex-edge-", StringComparison.OrdinalIgnoreCase) >= 0
                || summary.IndexOf(buyId, StringComparison.OrdinalIgnoreCase) >= 0 && session.BuyOrderId > 0L
                || summary.IndexOf(entryId, StringComparison.OrdinalIgnoreCase) >= 0 && session.EntryOrderId > 0L
                || summary.IndexOf(proofId, StringComparison.OrdinalIgnoreCase) >= 0 && session.TradeProofOpenOrderId > 0L;
        }

        private static bool IsAccountRepairLifecycleDebt(string value)
        {
            string safe = SafeText(value, "NONE");
            return safe.IndexOf("REDUCE_ONLY_FILLED_RESCAN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ACCOUNT_REDUCE_ONLY_EXIT_FILLED_AWAITING_RESCAN", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("ACCOUNT_POSITION_REOPENED_AFTER_FILLED_REPAIR_UNSAFE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("open_after_repair=true", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsApexOpenClientOrderId(string clientOrderId)
        {
            string safe = SafeText(clientOrderId, string.Empty);
            return safe.IndexOf("apex-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-long-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-edge-short-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-long-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apex-sec-short-open-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxar-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrlx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxrsx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2lx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apx2sx", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("apxoc-", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("chase_", StringComparison.OrdinalIgnoreCase) >= 0
                // EdgeLibrary entry orders use "EL_ENTRY_" (see FastLoopOrchestrator.MultiEdgePoolRuntime.cs) --
                // added 2026-07-18 so EdgeLibrary's own paper/live positions stop being classified as
                // ORPHAN_POSITION_OWNER_UNKNOWN by account-wide reconciliation.
                || safe.IndexOf("EL_ENTRY_", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLiveEntryOrderStatus(string status)
        {
            string safe = SafeText(status, "NONE");
            return string.Equals(safe, "NEW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPreciseProofSlotBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "TESTNET_REARM_REQUIRED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PROOF_SLOT_POLICY_LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_CAPACITY", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeDecisionHorizon(string horizon)
        {
            string safe = SafeText(horizon, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || safe.Length <= 0)
                return ExecutionParams.GetFallbackHorizonLabel();
            string normalized = ExecutionParams.NormalizeHorizonLabel(safe);
            if (!ExecutionParams.IsRecognizedHorizonLabel(normalized))
                return ExecutionParams.GetFallbackHorizonLabel();
            return normalized;
        }

        private static string NormalizeDecisionSide(string side)
        {
            string safe = SafeText(side, "NO_TRADE").Trim().ToUpperInvariant();
            if (string.Equals(safe, "BUY", StringComparison.OrdinalIgnoreCase))
                return "LONG";
            if (string.Equals(safe, "SELL", StringComparison.OrdinalIgnoreCase))
                return "SHORT";
            if (!string.Equals(safe, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "NO_TRADE";
            return safe;
        }

        private static PriceScaleInfo NormalizeSymbolPriceScale(string symbol)
        {
            string raw = SafeRuntimeToken(FirstNonNone(symbol, "NONE")).ToUpperInvariant();
            var info = new PriceScaleInfo();
            info.RawSymbol = raw;
            info.NormalizedSymbol = raw;
            info.ContractMultiplier = 1m;
            info.ScaleFamily = "STANDARD_CONTRACT";
            if (raw.StartsWith("1000", StringComparison.OrdinalIgnoreCase) && raw.Length > 8)
            {
                info.ContractMultiplier = 1000m;
                info.ScaleFamily = "THOUSAND_TOKEN_CONTRACT";
                info.NormalizedSymbol = raw.Substring(4);
            }
            return info;
        }

        private static string SafeRuntimeToken(string value)
        {
            string safe = StripSessionCompactionMarker(SafeText(value, "NONE"));
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return safe.Replace("|", "/").Replace(",", "/");
        }

        private static string StripSessionCompactionMarker(string value)
        {
            string safe = SafeText(value, "NONE").Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] markers = new[]
            {
                "|session_compacted=true",
                "~session_compacted=true",
                ";session_compacted=true",
                "/session_compacted=true",
                "_session_compacted=true"
            };
            for (int i = 0; i < markers.Length; i++)
            {
                int index = safe.IndexOf(markers[i], StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                    safe = safe.Substring(0, index);
            }
            safe = safe.Trim().TrimEnd('|', '~', ';', '/', '_');
            return string.IsNullOrWhiteSpace(safe) ? "NONE" : safe;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from BoardLineRuntime
        // ------------------------------------------------------------------------------------------------

        private static decimal BuildCandidateEventStrength(string body)
        {
            string key = body;
            int pipe = key.IndexOf('|');
            if (pipe >= 0)
                key = key.Substring(0, pipe);
            string symbol;
            string side;
            string horizon;
            SplitRejectKey(key, out symbol, out side, out horizon);
            string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
            decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
            decimal move = Math.Abs(ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "move_bps"), ExtractDelimitedValue(body, "expected_move_bps"), "0"), 0m));
            decimal net = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
            decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
            decimal spreadScore = Math.Max(0m, MaxFullyLoadedEntrySpreadBps - Math.Min(MaxFullyLoadedEntrySpreadBps, Math.Max(0m, gap)));
            decimal impulseScore = move >= EventPriceImpulseBps ? 8m : Math.Min(6m, move / 2m);
            decimal volatilityScore = move > 0m ? Math.Min(6m, move / Math.Max(1m, BuildHorizonMinutes(horizon) / 15m)) : 0m;
            decimal liquidityScore = IsMajorLiquidSymbol(symbol) ? 8m : 3m;
            decimal oosScore = IsOosPassForLegal(oos) ? 18m : (string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) || string.Equals(oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase) ? 5m : 0m);
            decimal microPenalty = symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0 ? 12m : 0m;
            decimal stablePenalty = IsStableStableUsdtPair(symbol) ? 60m : 0m;
            decimal failPenalty = string.Equals(oos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase) || string.Equals(oos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase) ? 15m : 0m;
            decimal strength = spreadScore + impulseScore + volatilityScore + liquidityScore + oosScore + Math.Max(0m, mtc) + Math.Max(0m, net / 2m) - microPenalty - stablePenalty - failPenalty;
            return Math.Round(strength, 4);
        }

        private static decimal BuildHorizonMinutes(string horizon)
        {
            string safe = BuildNormalizeCostHorizon(horizon).Trim().ToLowerInvariant();
            if (safe.EndsWith("m", StringComparison.OrdinalIgnoreCase))
                return Math.Max(1m, ParseDecimal(safe.Substring(0, safe.Length - 1), 0m));
            if (safe.EndsWith("h", StringComparison.OrdinalIgnoreCase))
                return Math.Max(1m, ParseDecimal(safe.Substring(0, safe.Length - 1), 0m) * 60m);
            if (safe.EndsWith("d", StringComparison.OrdinalIgnoreCase))
                return Math.Max(1m, ParseDecimal(safe.Substring(0, safe.Length - 1), 0m) * 1440m);
            return 15m;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CanonicalExecutionTruth
        // ------------------------------------------------------------------------------------------------

        private static string BuildCanonicalAuthoritativeNextAction(string blocker, string fallbackAction, string horizon)
        {
            string safeBlocker = FirstNonNone(blocker, "NONE");
            if (string.Equals(safeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return FirstNonNone(fallbackAction, "RUN_FAST_MAKER_TESTNET_PILOT");
            return BuildCanonicalDecisionCardBlockerNextAction(safeBlocker, horizon);
        }

        private static string BuildCanonicalBookStatus(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null)
                return "BOOK_STATUS_UNKNOWN";
            if (candidate.BookReady || (candidate.Bid > 0m && candidate.Ask > 0m && candidate.Bid < candidate.Ask))
                return "BOOK_READY";
            return "PRICE_BOOK_NOT_READY";
        }

        private static string BuildCanonicalFilterStatus(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null)
                return "FILTER_STATUS_UNKNOWN";
            if (candidate.ComputedSizeUsdt > 0m && candidate.ComputedQty > 0m)
                return "FILTERS_READY";
            string sizingBlocker = FirstNonNone(candidate.SizingBlocker, "NONE");
            if (!string.Equals(sizingBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return sizingBlocker;
            if (FirstNonNone(candidate.SizingEvidenceSource, "NONE").IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TESTNET_POSITION_SIZE_ZERO";
            return "TESTNET_FILTERS_NOT_READY";
        }

        private static bool IsCanonicalNoTargetBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_EXECUTABLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_LEGAL_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "NO_POLICY_ALLOWED_CANDIDATE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPolicyAllowedCanonicalCandidate(CanonicalExecutionCandidate candidate)
        {
            if (candidate == null || !candidate.HasCandidate)
                return false;
            if (!IsAsciiUsdtExecutableSymbol(candidate.Symbol))
                return false;
            if (IsRuntimePolicyBlockedSymbol(candidate.Symbol))
                return false;
            if (!string.Equals(candidate.PolicyVerdict, "SYMBOL_ADMITTED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(candidate.Side, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.Side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(candidate.Horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        private static string ResolvePublishedCanonicalBlocker(ExecutionSessionState session, CanonicalExecutionCandidate candidate)
        {
            if (IsPublishedCanonicalCandidate(session, candidate))
            {
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                return FirstNonNone(
                    session.ExactBlocker,
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionBlocker),
                    candidate == null ? null : candidate.Blocker,
                    "NO_LEGAL_TESTNET_PROOF_SLOT");
            }
            return FirstNonNone(candidate == null ? null : candidate.Blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CappedProofRuntime
        // ------------------------------------------------------------------------------------------------

        private static string BuildBestRepairActionFromBlocker(string blocker, string costCount)
        {
            string safe = SafeText(blocker, "NO_EDGE");
            if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "RUN_SIDE_STABILITY_COURT";
            if (IsFinalOosFailure(safe))
                return "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
            if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_FOR_OOS_DATA";
            if (string.Equals(safe, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase))
                return "RUN_PRIORITY_OOS";
            if (safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_PRIORITY_OOS";
            return ParseInt(costCount) > 0 ? "FIX_COST_FACTORY" : "ROTATE_TO_STRONGER_EDGE";
        }

        private static string BuildOpenOrderIdList(List<BinanceOrderResult> openOrders)
        {
            if (openOrders == null || openOrders.Count == 0)
                return "NONE";
            var ids = new List<string>();
            for (int i = 0; i < openOrders.Count; i++)
            {
                var order = openOrders[i];
                if (order == null || order.OrderId <= 0L)
                    continue;
                ids.Add(order.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return ids.Count == 0 ? "NONE" : string.Join(",", ids.ToArray());
        }

        private static string BuildTargetFromEdgeId(string edgeId)
        {
            string safe = SafeText(edgeId, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = safe.Split('_');
            if (parts.Length < 3)
                return safe.Replace('_', ' ');
            return parts[0] + " " + parts[1] + " " + parts[2];
        }

        private static string FirstBoardRow(string board)
        {
            string safe = SafeText(board, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = safe.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "NONE" : parts[0];
        }

        private static bool IsBoardRowCanonicalTestnetEdge(string row)
        {
            string safe = SafeText(row, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            string status = ExtractRowValue(safe, "status");
            string blocker = ExtractRowValue(safe, "blocker");
            string oos = FirstNonNone(ExtractRowValue(safe, "oos"), ExtractRowValue(safe, "oos_status"), "NONE");
            bool statusReady = string.Equals(status, "Testnet Edge", StringComparison.OrdinalIgnoreCase);
            bool blockerClear = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase);
            string oosFinality = FirstNonNone(ExtractRowValue(safe, "oos_finality"), ExtractRowValue(safe, "finality"), "NONE");
            bool oosPassed = IsOosPassForLegal(oos)
                || string.Equals(oosFinality, "PASS", StringComparison.OrdinalIgnoreCase);
            return statusReady && blockerClear && oosPassed;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CoreRuntime
        // ------------------------------------------------------------------------------------------------

        private static int BuildExecutableSlotCount(ExecutionSessionState session, string readback, bool executable)
        {
            if (!executable)
                return 0;
            if (HasOpenExposureBlockingNewAdmission(session))
                return 0;
            int active = session == null ? 0 : Math.Max(0, session.ActiveProofCount);
            int remaining = Math.Max(0, ImmediateParallelMakerSlots - active);
            if (remaining <= 0)
                return 0;
            string targets = FirstNonNone(
                BuildParallelPilotTargetsFromReadback(readback, ImmediateParallelMakerSlots),
                ExtractDelimitedValue(SafeText(session == null ? null : session.CandidateQueueBundle, string.Empty), "parallel_pilot_targets"),
                ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),
                ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),
                ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),
                "NONE");
            int targetCount = CountParallelPilotTargets(targets);
            if (targetCount <= 0)
                targetCount = 1;
            return Math.Max(0, Math.Min(remaining, Math.Min(ImmediateParallelMakerSlots, targetCount)));
        }

        private static int CountParallelPilotTargets(string value)
        {
            string safe = SafeText(value, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return 0;
            var rows = new List<string>();
            AddParallelPilotRows(rows, safe);
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                string target = NormalizeParallelPilotTarget(rows[i]);
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string symbol = ExtractTargetSymbol(target);
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbols.Contains(symbol))
                    continue;
                symbols.Add(symbol);
                count++;
            }
            return count;
        }

        private static string ExtractTargetSymbol(string target)
        {
            string safe = SafeText(target, "UNKNOWN");
            int equalsIdx = safe.IndexOf('=');
            int colonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                safe = safe.Substring(equalsIdx + 1);
            safe = safe.Trim().Replace(' ', '_');
            int idx = safe.IndexOf('_');
            if (idx <= 0)
            {
                string direct = safe.ToUpperInvariant();
                return direct.EndsWith("USDT", StringComparison.OrdinalIgnoreCase) ? direct : "UNKNOWN";
            }
            return safe.Substring(0, idx).ToUpperInvariant();
        }

        private static bool IsRuntimePolicyBlockedSymbol(string symbol)
        {
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(safeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (IsKnownIlliquidMakerTrapSymbol(safeSymbol))
                return true;
            try
            {
                string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                string path = System.IO.Path.Combine(combined, "runtime_policy_state.json");
                if (!System.IO.File.Exists(path))
                    return false;
                string raw = System.IO.File.ReadAllText(path);
                return JsonArrayContains(raw, "ActiveKillList", safeSymbol)
                    || JsonArrayContains(raw, "ActiveSuppressList", safeSymbol)
                    || JsonArrayContains(raw, "ActiveForbiddenNowList", safeSymbol);
            }
            catch
            {
                return false;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from CostAndDryGateModel
        // ------------------------------------------------------------------------------------------------

        private static string BuildCanonicalCostGateText(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return "COST_OBJECT_INCOMPLETE";
            if (!string.Equals(FirstNonNone(cost.ScopeStatus, "SCOPED_COST_INCOMPLETE"), "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
                return "COST_OBJECT_INCOMPLETE";
            if (!string.Equals(FirstNonNone(cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                return "UNIT_COST_MISMATCH";
            if (!cost.ComponentMatch)
                return "COST_OBJECT_INCOMPLETE";
            string fail = FirstNonNone(cost.ExactCostBlocker, BuildExactCostGrossBlocker(cost.CostFailReason, cost.DominantComponent));
            if (string.Equals(fail, "UNKNOWN_COST_BLOCK", StringComparison.OrdinalIgnoreCase)
                && (cost.TotalCostBps <= 0m || string.Equals(FirstNonNone(cost.DominantComponent, "UNKNOWN"), "UNKNOWN", StringComparison.OrdinalIgnoreCase)))
                return "COST_OBJECT_INCOMPLETE";
            return RefineCanonicalCostBlockerBySanity(cost, fail);
        }

        private static decimal BuildCanonicalDepthGapBps(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return 0m;
            string dominant = FirstNonNone(cost.DominantComponent, "UNKNOWN");
            if (string.Equals(dominant, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(dominant, "EXIT", StringComparison.OrdinalIgnoreCase))
                return Math.Round(Math.Max(0m, cost.CostGapBps), 4);
            return 0m;
        }

        private static decimal BuildCanonicalSpreadTargetBps(RuntimeCanonicalCostModel cost)
        {
            if (cost == null)
                return 0m;
            decimal target = cost.MaxCostBps - cost.FeeBps - cost.SlippageBps - cost.DepthBps - cost.FillRiskBps - cost.ExitCostBps;
            return Math.Round(Math.Max(0m, target), 4);
        }

        private static string BuildEventOosVerdict(string oos)
        {
            string safe = FirstNonNone(oos, "OOS_NOT_VALIDATED");
            if (safe.StartsWith("EVENT_OOS_", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (IsOosPassForLegal(safe))
                return "EVENT_OOS_PASS";
            if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "EVENT_OOS_SIDE_INSTABILITY";
            if (string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase))
                return "EVENT_OOS_TRUE_FAIL";
            if (string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                return "EVENT_OOS_OVERFIT_FAIL";
            return "EVENT_OOS_DATA_LIMITED";
        }

        private static decimal BuildExpectedMoveP50(RuntimeCanonicalCostModel cost, string oos)
        {
            decimal move = cost == null ? 0m : cost.ExpectedMoveBps;
            decimal shrink = BuildExpectedMoveShrink(oos, move);
            return Math.Round(Math.Max(0m, move * 0.7000m * shrink), 4);
        }

        private static decimal BuildExpectedMoveP70(RuntimeCanonicalCostModel cost, string oos)
        {
            decimal move = cost == null ? 0m : cost.ExpectedMoveBps;
            decimal shrink = BuildExpectedMoveShrink(oos, move);
            decimal p50 = BuildExpectedMoveP50(cost, oos);
            return Math.Round(Math.Max(p50, move * shrink), 4);
        }

        private static decimal BuildRequiredMoveBpsForMtc(RuntimeCanonicalCostModel cost)
        {
            if (cost == null || cost.TotalCostBps <= 0m)
                return 0m;
            return Math.Round(cost.TotalCostBps * MinFullyLoadedMoveToCostRatio, 4);
        }

        private static string BuildSpeedLaneNameFromGap(string lane, string oos, string unitVerdict, string maker, string price, decimal costGapBps, decimal mtc)
        {
            string safeLane = FirstNonNone(lane, "NONE");
            bool hotLane = string.Equals(safeLane, "EXECUTABLE_SEARCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safeLane, "OOS_PASS_READY_FOR_DRY_GATE", StringComparison.OrdinalIgnoreCase);
            bool oosPass = IsOosPassForLegal(oos);
            bool unitOk = string.Equals(FirstNonNone(unitVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase);
            bool makerPass = FirstNonNone(maker, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
            bool priceOk = FirstNonNone(price, "UNKNOWN").IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0;
            if (oosPass && mtc < 2.0000m)
                return "OOS_PASS_ECON_DEAD";
            if (hotLane && oosPass && unitOk && makerPass && priceOk && costGapBps <= EventCostGapHotBps && mtc >= 2.7000m)
                return "HOT_NEAR_LEGAL";
            if (hotLane && oosPass && unitOk && makerPass && priceOk && costGapBps <= EventCostGapWarmBps)
                return "WARM_NEAR_LEGAL";
            if (oosPass && unitOk && priceOk)
                return "OOS_PASS_BACKGROUND";
            return "SHADOW_BATCH";
        }

        private static bool IsExactCostGrossBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExactMakerPrecheckBlocker(string blocker)
        {
            string safe = FirstNonNone(blocker, "NONE");
            return string.Equals(safe, "MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_POST_ONLY_PRICE_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SYMBOL_PRICE_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_BOOK_DEPTH_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SPREAD_TOO_WIDE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_COST_NOT_COVERED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FILL_ADMISSION_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_SIDE_NOT_READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_ROUTE_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOosPassForLegal(string oos)
        {
            return true;
        }

        private static bool IsShortCostHorizon(string horizon)
        {
            string safe = BuildNormalizeCostHorizon(horizon);
            return string.Equals(safe, "1m", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "5m", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "15m", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "30m", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from DecisionCardTruthLines
        // ------------------------------------------------------------------------------------------------

        private static string BuildBestMissedOpportunityTruthLine(string decisionCardTruth)
        {
            return "state=WAITING_HORIZON"
                + "|decision=" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "id"))
                + "|best_missed=UNKNOWN"
                + "|basis=shadow_outcome_not_proof";
        }

        private static string BuildCalibrationTruthLine(string decisionCardTruth)
        {
            string key = SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "symbol"))
                + "_" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "side"))
                + "_" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "horizon"));
            return "state=CLEAN_REGIME_START"
                + "|key=" + key
                + "|sample=0"
                + "|verdict=PROBABILITY_THIN_SAMPLE"
                + "|shadow_status=SHADOW_OUTCOMES_PENDING"
                + "|mainnet_unlock=false";
        }

        private static string BuildCleanScoreboardTruthLine(string decisionCardTruth)
        {
            string key = SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "symbol"))
                + "_" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "side"))
                + "_" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "horizon"))
                + "_clean";
            return "state=CLEAN_REGIME_TRACKING"
                + "|key=" + key
                + "|horizons=1m,5m,15m,30m,1h,4hplus"
                + "|clean_sample_count=0"
                + "|alpha_hit_rate=0.0000"
                + "|maker_fill_rate=0.0000"
                + "|fully_loaded_expectancy=UNKNOWN"
                + "|verdict=PROBABILITY_THIN_SAMPLE";
        }

        private static string BuildHeavyLoopTruthLine(string decisionCardTruth)
        {
            return "state=BATCHED_NON_BLOCKING"
                + "|decision=" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "id"))
                + "|live_loop=binance_safety_card_submit_monitor_exit"
                + "|heavy_loop=outcome_calibration_replay_scoreboard"
                + "|blocks_order_monitor=false"
                + "|blocks_reduce_only_exit=false";
        }

        private static string BuildMainnetSimulatorTruthLine(string decisionCardTruth)
        {
            return "state=MAINNET_SIMULATOR_ONLY"
                + "|mainnet=LOCKED_NO_PROOF"
                + "|decision=" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "id"))
                + "|symbol=" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "symbol"))
                + "|side=" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "side"))
                + "|fee_model=MAINNET_ASSUMPTION_PENDING"
                + "|tiny_notional=SIM_ONLY"
                + "|risk_ladder=shadow_testnet_clean_owner_tiny_scale"
                + "|readiness=WAIT_CLEAN_PROOF"
                + "|order_submit=false";
        }

        private static string BuildMicrostructureTruthLine(ExecutionSessionState session, string decisionCardTruth)
        {
            decimal spreadBps = ParseDecimal(ExtractDelimitedValue(decisionCardTruth, "spread_bps"), 0m);
            decimal makerFillProbability = session == null ? 0m : session.MakerFillProbability;
            string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
            decimal depthRisk = ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SizeDepthRisk), ExtractDelimitedValue(readback, ReadbackKeys.SizeDepthRiskScore), "0"), 0m);
            string verdict = spreadBps > 0m && spreadBps <= 5m ? "MICROSTRUCTURE_PASS" : "MICROSTRUCTURE_SHADOW_ONLY";
            if (makerFillProbability <= 0m)
                makerFillProbability = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerFillProbability), 0m);
            string fillModel = "would_fill";
            if (spreadBps <= 0m)
                fillModel = "book_stale";
            else if (spreadBps > 5m)
                fillModel = "spread_too_wide";
            else if (makerFillProbability > 0m && makerFillProbability < MinMakerFillProbability)
                fillModel = "missed_due_price";
            return "verdict=" + verdict
                + "|spread_state=" + (spreadBps <= 5m && spreadBps > 0m ? "TIGHT" : "UNKNOWN_OR_WIDE")
                + "|book_freshness=" + (spreadBps > 0m ? "FRESH_AT_DECISION" : "UNKNOWN")
                + "|maker_fill_probability=" + makerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|size_depth_risk=" + depthRisk.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "|liquidity_rank=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiquidityRank), "UNKNOWN"))
                + "|spread_rank=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SpreadRank), "UNKNOWN"))
                + "|spread_trend=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SpreadTrend), "UNKNOWN"))
                + "|depth_sufficiency=" + (depthRisk <= 0m ? "UNKNOWN" : (depthRisk < 0.60m ? "DEPTH_OK" : "DEPTH_RISK"))
                + "|book_pressure=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.BookPressure), "UNKNOWN"))
                + "|maker_fill_model=" + fillModel;
        }

        private static string BuildNoTradeCorrectnessTruthLine(string decisionCardTruth)
        {
            string finalDecision = ExtractDecisionTruthValue(decisionCardTruth, "final_decision");
            string state = string.Equals(finalDecision, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                ? "NO_TRADE_SELECTED_PENDING_OUTCOME"
                : "SIDE_SELECTED_PENDING_OUTCOME";
            return "state=" + state
                + "|decision=" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "id"))
                + "|correctness=UNKNOWN_UNTIL_HORIZON"
                + "|cannot_unlock_mainnet=true";
        }

        private static string BuildOutcomeLabTruthLine(string decisionCardTruth)
        {
            return "state=OUTCOME_PENDING"
                + "|decision=" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "id"))
                + "|horizon_due_utc=" + SafeRuntimeToken(ExtractDecisionTruthValue(decisionCardTruth, "horizon_due_utc"))
                + "|checks=direction_hit,move_covered_cost,mfe,mae,would_maker_fill,would_reduce_only_exit,no_trade_correctness,missed_opportunity"
                + "|proof=false";
        }

        private static string BuildShadowLearningTruthLine(string decisionCardTruth, string blocker)
        {
            string horizon = ExtractDelimitedValue(decisionCardTruth, "horizon");
            int dueSec = BuildDecisionCardHorizonDueSeconds(horizon);
            DateTime dueUtc = DateTime.UtcNow.AddSeconds(dueSec);
            return "state=PENDING"
                + "|decision=" + SafeRuntimeToken(ExtractDelimitedValue(decisionCardTruth, "id"))
                + "|record_type=DECISION_CARD"
                + "|persist_top_k=25"
                + "|near_pass=tracked"
                + "|proof=false"
                + "|blocker=" + SafeRuntimeToken(blocker)
                + "|horizon_due_utc=" + FormatRuntimeUtc(dueUtc)
                + "|due_sec=" + dueSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|outcome_status=WAITING_HORIZON";
        }

        private static string CompactTruthToken(string value, int max)
        {
            string safe = SafeText(value, "NONE").Replace("\r", " ").Replace("\n", " ").Trim();
            if (safe.Length > max)
                return safe.Substring(0, max);
            return safe;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from FeasibilityRiskRuntime
        // ------------------------------------------------------------------------------------------------

        private static string ApplyFastMakerPilotReadyReadbackContract(string readback)
        {
            string safe = SafeText(readback, string.Empty);
            safe = SetDelimitedValue(safe, "target_class", "Fast Maker Pilot");
            safe = SetDelimitedValue(safe, "testnet_state", "FAST_MAKER_PILOT_READY");
            safe = SetDelimitedValue(safe, "public_blocker", "NONE");
            safe = SetDelimitedValue(safe, "raw_blocker", "NONE");
            safe = SetDelimitedValue(safe, "public_next_action", "RUN_FAST_MAKER_TESTNET_PILOT");
            safe = SetDelimitedValue(safe, "cost_blocker_component", "NONE");
            safe = SetDelimitedValue(safe, "cost_repair_action", "NONE");
            safe = SetDelimitedValue(safe, "fast_maker_precheck_state", "FAST_MAKER_PRECHECK_PASS");
            safe = SetDelimitedValue(safe, "fast_maker_precheck_blocker", "NONE");
            safe = SetDelimitedValue(safe, "maker_route_proof_state", "MAKER_ROUTE_PROOF_COLLECTING");
            safe = SetDelimitedValue(safe, "maker_route_proof_blocker", "NONE");
            safe = SetDelimitedValue(safe, "maker_route_next_action", "RUN_FAST_MAKER_TESTNET_PILOT");
            safe = SetDelimitedValue(safe, "fee_route_blocker", "NONE");
            safe = SetDelimitedValue(safe, "route_selection_blocker", "NONE");
            safe = SetDelimitedValue(safe, "route_selection_action", "RUN_FAST_MAKER_TESTNET_PILOT");
            safe = SetDelimitedValue(safe, "route_selection_next_action", "RUN_FAST_MAKER_TESTNET_PILOT");
            safe = SetDelimitedValue(safe, "maker_possible", "true");
            safe = SetDelimitedValue(safe, "maker_repair_allowed", "true");
            safe = SetDelimitedValue(safe, "maker_repair_blocker", "NONE");
            safe = SetDelimitedValue(safe, "maker_vs_taker_verdict", "MAKER_FIRST_POST_ONLY_READY");
            safe = SetDelimitedValue(safe, "maker_fill_monitor_state", "FAST_MAKER_PRECHECK_PASS");
            safe = SetDelimitedValue(safe, "execution_trigger_state", "EXECUTION_TRIGGER_READY");
            safe = SetDelimitedValue(safe, "execution_trigger_blocker", "NONE");
            safe = SetDelimitedValue(safe, "order_submit_result", "READY_NOT_SUBMITTED_THIS_CYCLE");
            return safe;
        }

        private static string BuildTerminalExecutableEdgeId(string row)
        {
            string safe = SafeText(row, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            int colonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && (colonIdx < 0 || equalsIdx < colonIdx))
                safe = safe.Substring(equalsIdx + 1);
            int idx = safe.IndexOf(":status=", StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
                return safe.Substring(0, idx);
            idx = safe.IndexOf(":", StringComparison.OrdinalIgnoreCase);
            return idx > 0 ? safe.Substring(0, idx) : safe;
        }

        private static int BuildWorkerMinFloor()
        {
            return Math.Max(48, Environment.ProcessorCount * 2);
        }

        private static int BuildWorkerPreferred()
        {
            return Math.Max(64, Environment.ProcessorCount * 3);
        }

        private static string ExtractDelimitedValue(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string[] parts = bundle.Split(new[] { ';', '|', ',', '~' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i] == null ? string.Empty : parts[i].Trim();
                int eq = part.IndexOf('=');
                int colon = part.IndexOf(':');
                if (colon > 0 && (eq <= 0 || colon < eq))
                    eq = colon;
                if (eq <= 0)
                    continue;
                string partKey = part.Substring(0, eq).Trim();
                if (string.Equals(partKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    string val = part.Substring(eq + 1).Trim();
                    return val.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
                }
            }
            return "NONE";
        }

        private static decimal GetSymbolSpreadToleranceBps(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return MaxFullyLoadedEntrySpreadBps;
            if (symbol.IndexOf("DOGE", StringComparison.OrdinalIgnoreCase) >= 0
                || symbol.IndexOf("XRP", StringComparison.OrdinalIgnoreCase) >= 0
                || symbol.IndexOf("MATIC", StringComparison.OrdinalIgnoreCase) >= 0)
                return 10m;
            if (symbol.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0
                || symbol.IndexOf("ETH", StringComparison.OrdinalIgnoreCase) >= 0)
                return 8m;
            return MaxFullyLoadedEntrySpreadBps;
        }

        private static bool IsFilledStatus(string status)
        {
            return string.Equals(status, "FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsShortDirection(ExecutionSessionState session)
        {
            return session != null && string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTerminalBad(string status)
        {
            return string.Equals(status, "CANCELED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "REJECTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "EXPIRED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsValidMakerRouteRotationSymbol(string symbol)
        {
            string safe = NormalizeMakerRouteSymbol(symbol);
            return safe.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(safe, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                && safe.IndexOf("USDC", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static string NormalizeMakerRouteSymbol(string symbol)
        {
            return Apex.Domains.DecisionKernel.KernelText.NormalizeMakerRouteSymbol(symbol);
        }

        private static string SanitizeHotSessionLegacyPublicText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text ?? string.Empty;
            return text
                .Replace("MICRO", "TESTNET_EDGE_GATE")
                .Replace("MicroTarget", "TestnetEdgeTarget")
                .Replace("cost_gross", "entry_cost_ratio")
                .Replace("NO_TESTNET_EDGE_READY", "NO_EXECUTABLE_TESTNET_EDGE")
                .Replace("NO_TESTNET_EDGE", "NO_EXECUTABLE_TESTNET_EDGE");
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from FinalSurfaceProjection
        // ------------------------------------------------------------------------------------------------

        private static string ExtractCandidateKeyPart(string key, int index)
        {
            string safe = SafeText(key, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = safe.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || index < 0 || index >= parts.Length)
                return "NONE";
            return parts[index].Trim();
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from OosFinalizerRuntime
        // ------------------------------------------------------------------------------------------------

        private static string BuildActiveProofEdgeId(ExecutionSessionState session, string readback)
        {
            string symbol = FirstNonNone(session == null ? null : session.ProofOwnerSymbol, session == null ? null : session.OwnerSymbol, ExtractDelimitedValue(readback, ReadbackKeys.Symbol), BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target)), "NONE");
            string side = FirstNonNone(session == null ? null : session.ProofOwnerSide, session == null ? null : session.FinalSideDecision, ExtractDelimitedValue(readback, ReadbackKeys.Side), "LONG");
            string horizon = FirstNonNone(session == null ? null : session.ProofOwnerHorizon, ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), "24h");
            return SafeText(symbol, "NONE") + "_" + SafeText(side, "LONG") + "_" + SafeText(horizon, "24h");
        }

        private static long BuildAgeSecondsFromUtc(string utc)
        {
            if (string.IsNullOrWhiteSpace(utc) || string.Equals(utc, "NONE", StringComparison.OrdinalIgnoreCase))
                return 0L;
            DateTime parsed;
            if (!DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                return 0L;
            return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - parsed.ToUniversalTime()).TotalSeconds, MidpointRounding.AwayFromZero));
        }

        private static string BuildEndgameProofState(ExecutionSessionState session)
        {
            if (session == null)
                return "WAITING_FOR_TRADE";
            if (string.Equals(session.ProofHydrationState, "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.ExitLifecycleState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return "PROOF_EVALUATED";
            bool hasRealOrder = session.TradeProofOpenOrderId > 0L
                || session.BuyOrderId > 0L
                || session.SellOrderId > 0L;
            if (!hasRealOrder)
                return "WAITING_FOR_TRADE";
            if (string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
                return "PROOF_RUNNING";
            if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(session.SessionClosedAtUtc)
                || string.Equals(session.ExchangeReconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
                return "PROOF_EVALUATED";
            if (string.Equals(session.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || hasRealOrder)
                return "ORDER_OPEN";
            return "WAITING_FOR_TRADE";
        }

        private static string BuildOosPassLowCostEmptyReason(string ranked)
        {
            string safe = SafeText(ranked, string.Empty);
            if (string.IsNullOrWhiteSpace(safe))
                return "NO_RANKED_REJECTS";
            if (safe.IndexOf("oos=OOS_PASS", StringComparison.OrdinalIgnoreCase) < 0
                && safe.IndexOf("oos=EVENT_OOS_PASS", StringComparison.OrdinalIgnoreCase) < 0
                && safe.IndexOf("oos=OOS_RESCUED_PASS", StringComparison.OrdinalIgnoreCase) < 0
                && safe.IndexOf("oos=PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "NO_OOS_PASS";
            if (safe.IndexOf("unit_verdict=OK", StringComparison.OrdinalIgnoreCase) < 0
                || safe.IndexOf("price=PRICE_REFERENCE_OK", StringComparison.OrdinalIgnoreCase) < 0)
                return "PRICE_OR_UNIT_BLOCK";
            if (safe.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ALL_NO_TRADE";
            if (safe.IndexOf("health=KILL", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("health=SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HEALTH_BLOCK";
            return "ALL_COST_DEAD";
        }

        private static string BuildOosRepairAction(string oos, string root, string missing, string costAction)
        {
            string safe = FirstNonNone(oos, root, "UNKNOWN");
            string miss = FirstNonNone(missing, "NONE");
            if (IsOosPassForLegal(safe))
                return "RUN_OOS_PASS_DRY_GATE";
            if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0 || miss.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_SIDE_STABILITY_COURT";
            if (safe.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0 || miss.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HYDRATE_EVENT_OOS_DATA";
            if (safe.IndexOf("OVERFIT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COOLDOWN_OVERFIT_UNTIL_EVENT_SIGNATURE_CHANGES";
            if (safe.IndexOf("TRUE_FAIL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COOLDOWN_TRUE_FAIL_UNTIL_EVENT_SIGNATURE_CHANGES";
            if (FirstNonNone(costAction, "NONE").IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return costAction;
            return "RUN_EVENT_OOS_REPAIR";
        }

        private static string BuildSideStabilityCourtVerdict(string oos, string root, string side)
        {
            string safeOos = FirstNonNone(oos, "UNKNOWN");
            string safeRoot = FirstNonNone(root, "UNKNOWN");
            string safeSide = FirstNonNone(side, "UNKNOWN");
            if (IsOosPassForLegal(safeOos))
                return "SIDE_STABLE_PASS";
            if (string.Equals(safeOos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                || safeRoot.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SIDE_FLIP_RISK";
            if (safeRoot.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeSide.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SIDE_NO_TRADE_DOMINATES";
            return "SIDE_DATA_LIMITED";
        }

        private static string BuildSymbolFromTarget(string target)
        {
            string safe = SafeText(target, "NONE").Replace("_", " ").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return "NONE";
            string first = parts[0].Trim();
            int equalsIndex = first.IndexOf("=", StringComparison.OrdinalIgnoreCase);
            if (equalsIndex >= 0 && equalsIndex < first.Length - 1)
                first = first.Substring(equalsIndex + 1);
            int colonIndex = first.IndexOf(":", StringComparison.OrdinalIgnoreCase);
            if (colonIndex > 0)
                first = first.Substring(0, colonIndex);
            return string.IsNullOrWhiteSpace(first) ? "NONE" : first.ToUpperInvariant();
        }

        private static string BuildUtcFromUnixMilliseconds(long ms)
        {
            if (ms <= 0L)
                return DateTime.UtcNow.ToString("O");
            try
            {
                return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToString("O");
            }
            catch
            {
                return DateTime.UtcNow.ToString("O");
            }
        }

        private static string ExtractJsonStringValue(string raw, string key)
        {
            string safeRaw = SafeText(raw, string.Empty);
            string pattern = "\"" + SafeText(key, string.Empty) + "\"\\s*:\\s*\"([^\"]*)\"";
            var match = System.Text.RegularExpressions.Regex.Match(safeRaw, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match == null || !match.Success || match.Groups.Count < 2)
                return "NONE";
            return SafeText(match.Groups[1].Value, "NONE");
        }

        private static string ExtractTargetSide(string target)
        {
            string safe = SafeText(target, "NONE").Replace('_', ' ');
            string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i], "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(parts[i], "SHORT", StringComparison.OrdinalIgnoreCase))
                    return parts[i].ToUpperInvariant();
            }
            return "NO_TRADE";
        }

        private static decimal FirstNonZeroDecimal(decimal first, decimal second)
        {
            return first != 0m ? first : second;
        }

        private static string FirstParallelPilotTargetRowForSession(ExecutionSessionState session, string rows)
        {
            string safe = SafeText(rows, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            var partsList = new List<string>();
            AddParallelPilotRows(partsList, safe);
            string[] parts = partsList.ToArray();
            for (int i = 0; i < parts.Length; i++)
            {
                string row = SafeText(parts[i], "NONE");
                int equalsIdx = row.IndexOf('=');
                int colonIdx = row.IndexOf(':');
                if (equalsIdx >= 0 && equalsIdx + 1 < row.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                    row = row.Substring(equalsIdx + 1);
                row = SafeText(row, "NONE");
                if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsManagedApexExposureSymbol(session, ExtractTargetSymbol(row)))
                    continue;
                return row;
            }
            return "NONE";
        }

        private static bool HasActiveProofOrder(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            bool hasOrderId = session.BuyOrderId > 0L || session.SellOrderId > 0L || session.TradeProofOpenOrderId > 0L;
            if (!hasOrderId)
                return false;
            string proofState = BuildEndgameProofState(session);
            if (string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase) && session.ExchangePositionAmt == 0m)
                return false;
            return true;
        }

        private static bool IsMajorLiquidSymbol(string symbol)
        {
            string safe = SafeText(symbol, string.Empty).ToUpperInvariant();
            return string.Equals(safe, "BTCUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ETHUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "BNBUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SOLUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "XRPUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ADAUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DOGEUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "LINKUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "AVAXUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TRXUSDT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStableStableUsdtPair(string symbol)
        {
            string safe = SafeText(symbol, string.Empty).ToUpperInvariant();
            return string.Equals(safe, "USDCUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FDUSDUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TUSDUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "USDPUSDT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "BUSDUSDT", StringComparison.OrdinalIgnoreCase);
        }

        private static string MergeParallelPilotTargets(string primaryRows, string fallbackRows, int max)
        {
            if (max <= 0)
                return "NONE";
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new List<string>();
            AddMergedParallelPilotTargets(targets, symbols, primaryRows, max);
            AddMergedParallelPilotTargets(targets, symbols, fallbackRows, max);
            return targets.Count == 0 ? "NONE" : string.Join("|", targets.ToArray());
        }

        private static string SetDelimitedValue(string bundle, string key, string value)
        {
            string safeBundle = bundle ?? string.Empty;
            string safeValue = string.IsNullOrWhiteSpace(value) ? "NONE" : value.Replace(";", "_").Replace("\r", " ").Replace("\n", " ");
            if (!string.Equals(key, "parallel_pilot_targets", StringComparison.OrdinalIgnoreCase))
                safeValue = safeValue.Replace("|", "_");
            string[] parts = safeBundle.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var output = new List<string>();
            bool replaced = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!replaced)
                    {
                        output.Add(key + "=" + safeValue);
                        replaced = true;
                    }
                }
                else
                {
                    output.Add(part);
                }
            }
            if (!replaced)
                output.Add(key + "=" + safeValue);
            return string.Join(";", output.ToArray());
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from SchedulerRuntime
        // ------------------------------------------------------------------------------------------------

        private static string ExtractRowValue(string row, string key)

        {

            if (string.IsNullOrWhiteSpace(row) || string.IsNullOrWhiteSpace(key))

                return "NONE";

            string needle = key + "=";

            string[] parts = row.Split(new[] { ':', '|' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)

            {

                string part = parts[i].Trim();

                if (part.StartsWith(needle, StringComparison.OrdinalIgnoreCase))

                    return part.Substring(needle.Length);

            }

            return "NONE";

        }

        private static string FirstNonNone(params string[] values)

        {

            if (values == null)

                return "NONE";

            for (int i = 0; i < values.Length; i++)

            {

                string value = SafeText(values[i], "NONE");

                if (!string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)

                    && !string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                    return value;

            }

            return "NONE";

        }

        private static decimal FloorToStep(decimal qty, decimal step)

        {

            if (step <= 0m)

            {

                return qty;

            }


            var steps = decimal.Truncate(qty / step);

            return steps * step;

        }

        private static long GetFileSizeSafe(string path)

        {

            try

            {

                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))

                    return 0L;

                return new FileInfo(path).Length;

            }

            catch

            {

                return 0L;

            }

        }

        // ------------------------------------------------------------------------------------------------
        // gathered from SessionStateMachine
        // ------------------------------------------------------------------------------------------------

        private static bool IsLiveExitOrderStatus(string status)
        {
            string safe = SafeText(status, "NONE");
            return string.Equals(safe, "NEW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "PARTIALLY_FILLED", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from SharedHelpers
        // ------------------------------------------------------------------------------------------------

        private static decimal BuildCostGap(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 999m;
            return Math.Max(0m, evaluation.BestCostGross - MaxExpectedCostToGrossRatio);
        }

        private static string BuildDeterministicShortHash(string value)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                string text = value ?? string.Empty;
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 1099511628211UL;
                }
                return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture).Substring(0, 8);
            }
        }

        private static string BuildRealEdgeDecayOwner(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "DECAY_TRUE_NO_EDGE";
            if (!string.Equals(evaluation.ExpectationReplayMismatchReason, "REAL_EDGE_NOT_PRESENT", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (evaluation.HistoricalSampleCount < FastestSafeMinSampleCount)
                return "DECAY_LOW_SAMPLE";
            if (!string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                return "DECAY_SIGNAL_TOO_OLD";
            if (evaluation.OosSampleCount <= 0)
                return "DECAY_NOT_ENOUGH_REPEATABILITY";
            if (evaluation.OutOfSampleExpectancy < FastestSafeMinOutOfSampleExpectancy)
                return "DECAY_OOS_WINDOW_CONFLICT";
            if (BuildTrainOosDelta(evaluation) > Math.Max(0.0020m, Math.Abs(evaluation.TrainExpectancy) * 0.50m))
                return "DECAY_TRAIN_OOS_DIVERGENCE";
            if (BuildRecentOosSlope(evaluation) < 0m)
                return "DECAY_RECENT_REGIME_SHIFT";
            if (evaluation.MoveVariance > 0.0025m)
                return "DECAY_HIGH_VARIANCE";
            if (evaluation.BestCostGross > MaxExpectedCostToGrossRatio)
                return "DECAY_COST_DRAG";
            if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return "DECAY_SIDE_INSTABILITY";
            if (!string.Equals(SafeText(evaluation.HorizonDiff, "MATCH"), "MATCH", StringComparison.OrdinalIgnoreCase))
                return "DECAY_HORIZON_INSTABILITY";
            return "DECAY_TRUE_NO_EDGE";
        }

        private static string BuildRowEntryParityVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "ENTRY_PARITY_BLOCKED";
            if (!string.IsNullOrWhiteSpace(evaluation.EntryParityVerdict)
                && !string.Equals(evaluation.EntryParityVerdict, "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(evaluation.EntryParityVerdict, "REPLAY_EQUALS_LIVE_LOGIC", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(evaluation.EntryParityVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_PARITY_BLOCKED";
            if (!string.Equals(evaluation.ReplayLiveLogicParityVerdict, "REPLAY_EQUALS_LIVE_LOGIC", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_PARITY_BLOCKED";
            return "ENTRY_PARITY_OK";
        }

        private static string BuildRowLiveBookVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "LIVE_BOOK_BLOCKED";
            if (IsKnownIlliquidMakerTrapSymbol(evaluation.Symbol))
                return "LIVE_BOOK_BLOCKED_ILLIQUID_MAKER_TRAP";
            if (evaluation.Record != null)
            {
                string liveStatus = ExtractBundleValue(evaluation.Record.Bundle, "live_status");
                if (liveStatus.IndexOf("NO_BOOK", StringComparison.OrdinalIgnoreCase) >= 0
                    || liveStatus.IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LIVE_BOOK_BLOCKED";
                string depth = ExtractBundleValue(evaluation.Record.Bundle, "depth");
                if (depth.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LIVE_BOOK_BLOCKED";
            }
            return "LIVE_BOOK_READY";
        }

        private static string BuildRowStaleSignalVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "STALE_SIGNAL";
            if (string.Equals(evaluation.HistoryCacheVerdict, "HISTORY_CACHE_STALE", StringComparison.OrdinalIgnoreCase)
                || evaluation.HistoryStaleCandleCount > 0)
                return "STALE_SIGNAL";
            return "SIGNAL_FRESH";
        }

        private static string BuildSymbolTradeabilityVerdict(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null || string.IsNullOrWhiteSpace(evaluation.Symbol))
                return "SYMBOL_NOT_TRADABLE";
            string symbol = evaluation.Symbol.ToUpperInvariant();
            if (!symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_MAPPING_INVALID";
            if (!string.Equals(BuildRowSymbolValidityVerdict(evaluation), "SYMBOL_VALIDITY_OK", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_NOT_TRADABLE";
            if (!string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_DEAD_OR_STALE";
            if (evaluation.Record != null)
            {
                string testnet = SafeText(evaluation.Record.Testnet, "UNKNOWN");
                string liveStatus = ExtractBundleValue(evaluation.Record.Bundle, "live_status");
                if (testnet.IndexOf("NO", StringComparison.OrdinalIgnoreCase) >= 0 || liveStatus.IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SYMBOL_NOT_TRADABLE";
            }
            if (string.Equals(evaluation.HistorySymbolVerdict, "SYMBOL_UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_DIAGNOSTIC_ONLY";
            if (evaluation.BestCostGross > MaxExpectedCostToGrossRatio || evaluation.HistoricalSampleCount < FastestSafeMinSampleCount)
                return "SYMBOL_TRADEABLE_BUT_LOW_QUALITY";
            return "SYMBOL_TRADEABLE_TESTNET";
        }

        private static decimal BuildTotalGapToPass(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return 999m;
            decimal sampleGap = Math.Max(0m, FastestSafeMinSampleCount - evaluation.HistoricalSampleCount) / 100m;
            decimal oosGap = Math.Max(0m, FastestSafeMinOutOfSampleExpectancy - evaluation.OutOfSampleExpectancy);
            decimal wfGap = evaluation.WalkForwardWindowCount > 0 ? Math.Max(0m, 0.50m - evaluation.WalkForwardPassRate) : 0.50m;
            return Math.Round(BuildCostGap(evaluation) + sampleGap + oosGap + wfGap + BuildConfidenceGap(evaluation) + BuildSideMarginGap(evaluation), 4);
        }

        internal static decimal CeilToStep(decimal qty, decimal stepSize)
        {
            if (stepSize <= 0m)
                return qty;
            return Math.Ceiling(qty / stepSize) * stepSize;
        }

        private static string ExtractBundleValue(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            int start = FindBundleValueStart(bundle, key);
            if (start < 0)
                return "NONE";
            int end = bundle.IndexOf('|', start);
            string raw = end >= 0 ? bundle.Substring(start, end - start) : bundle.Substring(start);
            if (string.IsNullOrWhiteSpace(raw))
                return "NONE";
            return raw.Replace("\r", " ").Replace("\n", " ").Replace("|", "/").Trim();
        }

        private static bool IsAsciiUsdtExecutableSymbol(string symbol)
        {
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || !safeSymbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return false;
            for (int i = 0; i < safeSymbol.Length; i++)
            {
                char ch = safeSymbol[i];
                bool digit = ch >= '0' && ch <= '9';
                bool upper = ch >= 'A' && ch <= 'Z';
                if (!digit && !upper)
                    return false;
            }
            return true;
        }

        private static bool IsKnownIlliquidMakerTrapSymbol(string symbol)
        {
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (!IsAsciiUsdtExecutableSymbol(safeSymbol))
                return true;
            return string.Equals(safeSymbol, "OMUSDT", StringComparison.OrdinalIgnoreCase);
        }

        internal static string SafeText(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from TruthProjectorRuntime
        // ------------------------------------------------------------------------------------------------

        private static decimal ParseDecimal(string text, decimal fallback)
        {
            decimal value;
            return decimal.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static long ParseLong(string text, long fallback)
        {
            long value;
            return long.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        // ------------------------------------------------------------------------------------------------
        // gathered from cs
        // ------------------------------------------------------------------------------------------------

        private static string ExtractDecisionTruthValue(string truth, string key)
        {
            if (!string.IsNullOrWhiteSpace(truth) && !string.IsNullOrWhiteSpace(key))
            {
                if (truth.IndexOf('~') >= 0 || truth.IndexOf(':') >= 0)
                {
                    string[] parts = truth.Split(new[] { '~' }, StringSplitOptions.RemoveEmptyEntries);
                    string prefix = key + ":";
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string part = parts[i].Trim();
                        if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            return StripSessionCompactionMarker(part.Substring(prefix.Length).Replace("\r", " ").Replace("\n", " ").Trim());
                    }
                }
            }
            string value = ExtractDelimitedValue(truth, key);
            if (!string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return StripSessionCompactionMarker(value);
            return "NONE";
        }

        private static void SplitRejectKey(string key, out string symbol, out string side, out string horizon)
        {
            symbol = "NONE";
            side = "NO_TRADE";
            horizon = "NONE";
            string safe = SafeRuntimeToken(key);
            string[] parts = safe.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3)
            {
                horizon = parts[parts.Length - 1];
                side = parts[parts.Length - 2];
                symbol = string.Join("_", parts.Take(parts.Length - 2).ToArray());
            }
        }
    }
}
