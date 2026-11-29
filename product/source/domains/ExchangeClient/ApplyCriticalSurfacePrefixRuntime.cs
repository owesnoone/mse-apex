using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        /// <summary>
        /// ApplyCriticalSurfacePrefixRuntime: 39 members, 1879 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class ApplyCriticalSurfacePrefixRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal ApplyCriticalSurfacePrefixRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            private static string BuildCandidateKey(string symbol, string side, string horizon)
            {
                return SafeRuntimeToken(FirstNonNone(symbol, "NONE"))
                    + "_"
                    + SafeRuntimeToken(NormalizeDecisionSide(FirstNonNone(side, "NO_TRADE")))
                    + "_"
                    + SafeRuntimeToken(NormalizeDecisionHorizon(FirstNonNone(horizon, "NONE")));
            }

            private static string BuildFinalCostVerdictReason(string finalBlocker, string costBlocker, string component, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string expectedMoveGapBps)
            {
                string blocker = FirstNonNone(costBlocker, finalBlocker, "NONE");
                string safeComponent = FirstNonNone(component, "UNKNOWN");
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !IsExactCostGrossBlocker(finalBlocker))
                    return "COST_PASS_OR_NEXT_GATE";
                string repair = string.Equals(blocker, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    ? "REBUILD_CURRENT_TARGET_UNIT_COST_SCOPE"
                    : BuildCostRepairPathFromBlocker(blocker, safeComponent);
                return "blocker=" + SafeRuntimeToken(blocker)
                    + "/component=" + SafeRuntimeToken(safeComponent)
                    + "/expected_move_bps=" + SafeRuntimeToken(FirstNonNone(expectedMoveBps, "0"))
                    + "/required_move_bps=" + SafeRuntimeToken(FirstNonNone(requiredMoveBps, "0"))
                    + "/expected_net_bps=" + SafeRuntimeToken(FirstNonNone(expectedNetBps, "0"))
                    + "/mtc=" + SafeRuntimeToken(FirstNonNone(mtc, "0"))
                    + "/cost_gap_bps=" + SafeRuntimeToken(FirstNonNone(costGapBps, "0"))
                    + "/expected_move_gap_bps=" + SafeRuntimeToken(FirstNonNone(expectedMoveGapBps, "0"))
                    + "/repair=" + SafeRuntimeToken(repair);
            }

            private static string BuildOosPassBoardEvidenceSource(string currentKey, string board, string source)
            {
                string safeBoard = SafeText(board, string.Empty);
                if (string.IsNullOrWhiteSpace(safeBoard))
                    return "NONE";
                string boardKey = FirstNonNone(
                    ExtractDelimitedValue(safeBoard, "top"),
                    ExtractDelimitedValue(safeBoard, "best"),
                    ExtractDelimitedValue(safeBoard, "current_target"),
                    ExtractDelimitedValue(safeBoard, "target"),
                    "NONE");
                if (!string.Equals(FirstNonNone(boardKey, "NONE"), FirstNonNone(currentKey, "NONE"), StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                string oos = FirstNonNone(
                    ExtractDelimitedValue(safeBoard, "oos"),
                    ExtractDelimitedValue(safeBoard, "hot_oos_verdict"),
                    ExtractDelimitedValue(safeBoard, "oos_verdict"),
                    ExtractDelimitedValue(safeBoard, "root"),
                    "NONE");
                if (IsOosPassForLegal(oos)
                    || FirstNonNone(ExtractDelimitedValue(safeBoard, "root"), "NONE").IndexOf("OOS_PASS_AVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return FirstNonNone(source, "OOS_PASS_BOARD") + ":" + SafeRuntimeToken(FirstNonNone(oos, "OOS_PASS"));
                return "NONE";
            }

            private static string BuildOosPassCostDropNumbers(string blocker, string component, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string spreadNowBps, string spreadTargetBps)
            {
                string safeBlocker = FirstNonNone(blocker, "NONE");
                if (!string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                return "component=" + SafeRuntimeToken(FirstNonNone(component, "UNKNOWN"))
                    + "/move=" + SafeRuntimeToken(FirstNonNone(expectedMoveBps, "0"))
                    + "/required=" + SafeRuntimeToken(FirstNonNone(requiredMoveBps, "0"))
                    + "/net=" + SafeRuntimeToken(FirstNonNone(expectedNetBps, "0"))
                    + "/mtc=" + SafeRuntimeToken(FirstNonNone(mtc, "0"))
                    + "/gap=" + SafeRuntimeToken(FirstNonNone(costGapBps, "0"))
                    + "/spread=" + SafeRuntimeToken(FirstNonNone(spreadNowBps, "0"))
                    + ">" + SafeRuntimeToken(FirstNonNone(spreadTargetBps, "0"));
            }

            private static string BuildOosPassCostDropReason(string blocker, string component, string action, string expectedMoveBps, string requiredMoveBps, string expectedNetBps, string mtc, string costGapBps, string spreadNowBps, string spreadTargetBps, string missingCostFields, string scopedCostStatus)
            {
                string safeBlocker = FirstNonNone(blocker, "NONE");
                if (!string.Equals(safeBlocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                return "component=" + SafeRuntimeToken(FirstNonNone(component, "UNKNOWN"))
                    + "/action=" + SafeRuntimeToken(FirstNonNone(action, "ROTATE_COST_DEAD_TARGET_OR_WAIT_SPREAD_COMPRESSION"))
                    + "/expected_move_bps=" + SafeRuntimeToken(FirstNonNone(expectedMoveBps, "0"))
                    + "/required_move_bps=" + SafeRuntimeToken(FirstNonNone(requiredMoveBps, "0"))
                    + "/expected_net_bps=" + SafeRuntimeToken(FirstNonNone(expectedNetBps, "0"))
                    + "/mtc=" + SafeRuntimeToken(FirstNonNone(mtc, "0"))
                    + "/cost_gap_bps=" + SafeRuntimeToken(FirstNonNone(costGapBps, "0"))
                    + "/spread_now_bps=" + SafeRuntimeToken(FirstNonNone(spreadNowBps, "0"))
                    + "/spread_target_bps=" + SafeRuntimeToken(FirstNonNone(spreadTargetBps, "0"))
                    + "/missing_cost_fields=" + SafeRuntimeToken(FirstNonNone(missingCostFields, "NONE"))
                    + "/scoped_cost_status=" + SafeRuntimeToken(FirstNonNone(scopedCostStatus, "SCOPED_COST_INCOMPLETE"));
            }

            private static string BuildOosPassEvidenceSource(ExecutionSessionState session, string symbol, string side, string horizon, string rankedRejectFields, string board, string horizonBoard, string readback, string card)
            {
                string key = BuildCandidateKey(symbol, side, horizon);
                string rankedOos = FirstNonNone(
                    ExtractDelimitedValue(rankedRejectFields, "oos"),
                    ExtractDelimitedValue(rankedRejectFields, "event_oos"),
                    ExtractDelimitedValue(rankedRejectFields, "oos_finality"),
                    "NONE");
                if (IsOosPassForLegal(rankedOos))
                    return "RANKED_REJECTS:" + SafeRuntimeToken(rankedOos);
                string cardOos = FirstNonNone(
                    ExtractDecisionTruthValue(card, "oos_verdict"),
                    ExtractDecisionTruthValue(card, "testnet_oos_verdict"),
                    "NONE");
                if (IsOosPassForLegal(cardOos))
                    return "DECISION_CARD:" + SafeRuntimeToken(cardOos);
                string readbackOos = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                    ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosVerdict),
                    "NONE");
                if (IsOosPassForLegal(readbackOos))
                    return "READBACK:" + SafeRuntimeToken(readbackOos);
                string boardSource = BuildOosPassBoardEvidenceSource(key, board, "OOS_PASS_MTC_PROXIMITY");
                if (!string.Equals(boardSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    return boardSource;
                boardSource = BuildOosPassBoardEvidenceSource(key, horizonBoard, "ADAPTIVE_HORIZON");
                if (!string.Equals(boardSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    return boardSource;
                boardSource = BuildOosPassBoardEvidenceSource(key, session == null ? null : session.OosPassGapBoard, "OOS_PASS_GAP");
                if (!string.Equals(boardSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    return boardSource;
                boardSource = BuildOosPassBoardEvidenceSource(key, session == null ? null : session.OosPassDryGateBoard, "OOS_PASS_DRY_GATE");
                if (!string.Equals(boardSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    return boardSource;
                boardSource = BuildOosPassBoardEvidenceSource(key, session == null ? null : session.OosPassCardHydrationBoard, "OOS_PASS_CARD_HYDRATION");
                if (!string.Equals(boardSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    return boardSource;
                return "NONE";
            }

            private static string BuildPostOosPassMakerBlocker(string card, string board, string horizonBoard, string readback, bool isTestnet)
            {
                string makerState = FirstNonNone(
                    ExtractDecisionTruthValue(card, "maker_precheck"),
                    ExtractDecisionTruthValue(card, "precheck_verdict"),
                    ExtractDelimitedValue(horizonBoard, "maker_precheck"),
                    ExtractDelimitedValue(board, "maker_precheck"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState),
                    "UNKNOWN");
                string makerBlocker = FirstNonNone(
                    ExtractDecisionTruthValue(card, "maker_precheck_detail"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker),
                    ExtractDelimitedValue(horizonBoard, "maker_precheck_detail"),
                    ExtractDelimitedValue(board, "maker_precheck_detail"),
                    makerState,
                    "UNKNOWN");
                string exact = FirstNonNone(
                    ExtractDecisionTruthValue(card, "submit_exact_match"),
                    ExtractDelimitedValue(readback, ReadbackKeys.SubmitExactMatch),
                    "NOT_EVALUATED");
                bool makerPass = IsMakerPrecheckPass(makerState);
                bool exactPass = IsCardExactMatchPass(exact);
                if (makerPass && exactPass)
                    return "NONE";
                if (makerPass && !exactPass)
                    return "CARD_EXACT_MISMATCH";
                return NormalizeMakerPrecheckBlocker(makerState, makerBlocker, isTestnet);
            }

            private static string BuildProjectedNextGateAfterCost(string card, string board, string horizonBoard, string readback)
            {
                string oos = FirstNonNone(
                    ExtractDecisionTruthValue(card, "oos_verdict"),
                    ExtractDelimitedValue(board, "hot_oos_verdict"),
                    ExtractDelimitedValue(board, "oos"),
                    ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                    "OOS_NOT_VALIDATED");
                string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
                if (string.IsNullOrEmpty(mainnetState))
                {
                    mainnetState = "LOCKED_NO_PROOF";
                }
                bool isTestnet = string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
                if (!IsOosPassForLegal(oos))
                {
                    if (oos.IndexOf("DATA_LIMITED", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "OOS_DATA_LIMITED";
                    return "OOS_NOT_VALIDATED";
                }
                string maker = FirstNonNone(
                    ExtractDecisionTruthValue(card, "precheck_verdict"),
                    ExtractDelimitedValue(horizonBoard, "maker_precheck"),
                    ExtractDelimitedValue(board, "maker_precheck"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState),
                    "UNKNOWN");
                if (!IsMakerPrecheckPass(maker))
                {
                    string makerBlocker = FirstNonNone(
                        ExtractDecisionTruthValue(card, "maker_precheck_detail"),
                        ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker),
                        maker,
                        "UNKNOWN");
                    return NormalizeMakerPrecheckBlocker(maker, makerBlocker, isTestnet);
                }
                return "NO_LEGAL_EXECUTABLE_CANDIDATE";
            }

            private static string BuildUnitCostMismatchFields(RuntimeCanonicalCostModel cost)
            {
                if (cost == null)
                    return "NONE";
                string missing = FirstNonNone(cost.MissingScopeFields, "NONE");
                if (!string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase))
                    return missing;
                string verdict = FirstNonNone(cost.UnitConsistencyVerdict, "OK");
                if (string.Equals(verdict, "OK", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                string detail = FirstNonNone(cost.UnitMismatchDetail, "NONE");
                if (detail.IndexOf("expected_move_bps", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "expected_move_bps,expected_gross_move_usdt,size_usdt";
                if (detail.IndexOf("legacy_cost_gross", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "unit_step,notional";
                if (detail.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("FILL_RISK", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("EXIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "unit_step,notional";
                return SafeRuntimeToken(detail);
            }

            private static string ExtractMissingCostFieldsFromScopeKey(string scopedCostKey)
            {
                string key = FirstNonNone(scopedCostKey, "NONE");
                if (string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                string[] parts = key.Split(new[] { ',', '|', ';', '~' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i] ?? string.Empty;
                    string trimmed = part.Trim();
                    string missing = "NONE";
                    if (trimmed.StartsWith("missing=", StringComparison.OrdinalIgnoreCase))
                    {
                        missing = trimmed.Substring("missing=".Length).Trim();
                    }
                    else if (trimmed.StartsWith("missing:", StringComparison.OrdinalIgnoreCase))
                    {
                        missing = trimmed.Substring("missing:".Length).Trim();
                    }
                    else
                    {
                        continue;
                    }
                    return string.Equals(FirstNonNone(missing, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                        ? "NONE"
                        : missing;
                }
                return "NONE";
            }

            private static string ExtractScopedCostKeyValue(string scopedCostKey, string name)
            {
                string key = FirstNonNone(scopedCostKey, "NONE");
                if (string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                string safeName = FirstNonNone(name, "NONE");
                string prefixEq = safeName + "=";
                string prefixCol = safeName + ":";
                string[] parts = key.Split(new[] { ',', '|', ';', '~' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i] ?? string.Empty;
                    string trimmed = part.Trim();
                    if (trimmed.StartsWith(prefixEq, StringComparison.OrdinalIgnoreCase))
                    {
                        return trimmed.Substring(prefixEq.Length).Trim();
                    }
                    if (trimmed.StartsWith(prefixCol, StringComparison.OrdinalIgnoreCase))
                    {
                        return trimmed.Substring(prefixCol.Length).Trim();
                    }
                }
                return "NONE";
            }

            private static bool HasCompleteScopedCostKey(string scopedCostKey)
            {
                string key = FirstNonNone(scopedCostKey, "NONE");
                if (string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                    return false;
                string entry = ExtractScopedCostKeyValue(key, "entry_price");
                string qty = ExtractScopedCostKeyValue(key, "qty");
                string size = ExtractScopedCostKeyValue(key, "size_usdt");
                string bookTime = ExtractScopedCostKeyValue(key, "book_time");
                return !IsMissingScopeValue(entry)
                    && !IsMissingScopeValue(qty)
                    && !IsMissingScopeValue(size)
                    && !IsMissingScopeValue(bookTime);
            }

            private static bool IsCardExactMatchPass(string value)
            {
                string safe = FirstNonNone(value, "NOT_EVALUATED");
                return safe.IndexOf("EXACT_MATCH", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("MATCH_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || (safe.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                        && safe.IndexOf("NOT_", StringComparison.OrdinalIgnoreCase) < 0
                        && safe.IndexOf("FAIL", StringComparison.OrdinalIgnoreCase) < 0);
            }

            private static bool IsMakerPrecheckPass(string value)
            {
                string safe = FirstNonNone(value, "UNKNOWN");
                return safe.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    && safe.IndexOf("NOT_PASS", StringComparison.OrdinalIgnoreCase) < 0
                    && safe.IndexOf("NOT_PASSED", StringComparison.OrdinalIgnoreCase) < 0
                    && safe.IndexOf("FAILED", StringComparison.OrdinalIgnoreCase) < 0
                    && safe.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) < 0;
            }

            private static bool IsMissingScopeValue(string value)
            {
                string text = FirstNonNone(value, "NONE");
                return string.Equals(text, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(text, "missing", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(text, "0", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(text, "0.0", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(text, "0.0000", StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsNoLegalExecutableFinalBlocker(string blocker)
            {
                string safe = FirstNonNone(blocker, "NONE");
                return IsExactCostGrossBlocker(safe)
                    || safe.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0
                    || string.Equals(safe, "EXPECTED_NET_NOT_POSITIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "PRICE_BOOK_NOT_READY", StringComparison.OrdinalIgnoreCase)
                    || IsExactMakerPrecheckBlocker(safe);
            }

            private static bool IsScopeOnlyMissingCostFields(string missingCostFields)
            {
                string safe = FirstNonNone(missingCostFields, "NONE");
                if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return true;
                string[] parts = safe.Split(new[] { ',', '|', ';', '~' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                    return true;
                for (int i = 0; i < parts.Length; i++)
                {
                    string field = (parts[i] ?? string.Empty).Trim();
                    if (string.Equals(field, "entry_price", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(field, "qty", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(field, "size_usdt", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(field, "book_time", StringComparison.OrdinalIgnoreCase))
                        continue;
                    return false;
                }
                return true;
            }

            private static string NormalizeFinalMissingCostFields(string scopedCostStatus, string missingCostFields, string scopedCostKey)
            {
                string missing = FirstNonNone(missingCostFields, "NONE");
                string keyMissing = ExtractMissingCostFieldsFromScopeKey(scopedCostKey);
                if (!string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(keyMissing, "NONE", StringComparison.OrdinalIgnoreCase)
                    && HasCompleteScopedCostKey(scopedCostKey)
                    && IsScopeOnlyMissingCostFields(missing))
                    return "NONE";
                if (string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(keyMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                    return keyMissing;
                string status = FirstNonNone(scopedCostStatus, "SCOPED_COST_INCOMPLETE");
                string key = FirstNonNone(scopedCostKey, "NONE");
                if (string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(status, "SCOPED_COST_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "entry_price,qty,size_usdt,book_time";
                return missing;
            }

            private static string NormalizeFinalScopedCostKey(string scopedCostKey, string symbol, string side, string horizon, string missingCostFields)
            {
                string key = FirstNonNone(scopedCostKey, "NONE");
                if (!string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                    return key;
                string missing = FirstNonNone(missingCostFields, "entry_price,qty,size_usdt,book_time");
                return BuildCanonicalCostScopeKey(symbol, side, horizon, 0m, 0m, 0m, "NONE", missing);
            }

            private static string NormalizeFinalScopedCostStatus(string scopedCostStatus, string missingCostFields, string scopedCostKey)
            {
                string status = FirstNonNone(scopedCostStatus, "SCOPED_COST_INCOMPLETE");
                string missing = FirstNonNone(missingCostFields, "NONE");
                string keyMissing = ExtractMissingCostFieldsFromScopeKey(scopedCostKey);
                if (!string.Equals(missing, "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(keyMissing, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "SCOPED_COST_INCOMPLETE";
                if (string.Equals(status, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase))
                    return "SCOPED_COST_READY";
                if (HasCompleteScopedCostKey(scopedCostKey))
                    return "SCOPED_COST_READY";
                return status;
            }

            private static string NormalizeGenericCostGrossBlockerByProjection(string blocker, string card, string board, string horizonBoard, string evBoard, string readback)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (!string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase))
                    return safe;
                string component = FirstNonNone(
                    ExtractDecisionTruthValue(card, "dominant_cost_component"),
                    ExtractDecisionTruthValue(card, "cost_component"),
                    ExtractDelimitedValue(horizonBoard, "dominant_cost_component"),
                    ExtractDelimitedValue(horizonBoard, "cost_component"),
                    ExtractDelimitedValue(board, "dominant_cost_component"),
                    ExtractDelimitedValue(board, "cost_component"),
                    ExtractDelimitedValue(readback, ReadbackKeys.DominantCostComponent),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent),
                    "UNKNOWN");
                decimal expectedMove = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "target_move_bps"),
                    ExtractDelimitedValue(board, "target_move_bps"),
                    ExtractDelimitedValue(evBoard, "expected_move_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps),
                    "0"), 0m);
                decimal expectedNet = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "net_bps"),
                    ExtractDelimitedValue(board, "net_bps"),
                    ExtractDelimitedValue(evBoard, "expected_net_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet),
                    "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "packet_cost_gap_bps"),
                    ExtractDelimitedValue(board, "cost_gap_bps"),
                    ExtractDelimitedValue(evBoard, "cost_gap_bps"),
                    "0"), 0m);
                if (string.Equals(component, "UNIT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "UNIT_COST_MISMATCH";
                if (string.Equals(component, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_COST_GROSS_BLOCK";
                if (string.Equals(component, "FEE", StringComparison.OrdinalIgnoreCase))
                    return "FEE_COST_GROSS_BLOCK";
                if (string.Equals(component, "DEPTH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(component, "EXIT", StringComparison.OrdinalIgnoreCase))
                    return "DEPTH_COST_GROSS_BLOCK";
                if (string.Equals(component, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                    return "SLIPPAGE_COST_GROSS_BLOCK";
                if (expectedMove <= 0m || expectedNet <= 0m)
                    return "EXPECTED_MOVE_TOO_SMALL";
                if (costGap > 0m)
                    return "COST_OBJECT_INCOMPLETE";
                return "COST_OBJECT_INCOMPLETE";
            }

            private static string NormalizeMakerPrecheckBlocker(string makerState, string makerBlocker, bool isTestnet)
            {
                string blocker = FirstNonNone(makerBlocker, makerState, "UNKNOWN");
                string state = FirstNonNone(makerState, "UNKNOWN");
                if (IsMakerPrecheckPass(state) || IsMakerPrecheckPass(blocker))
                    return "CARD_EXACT_MISMATCH";
                if (string.Equals(blocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || (blocker.IndexOf("EXACT", StringComparison.OrdinalIgnoreCase) >= 0
                        && blocker.IndexOf("MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0))
                    return "CARD_EXACT_MISMATCH";
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || blocker.IndexOf("NOT_EVALUATED", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("NOT_RUN", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("NOT_PASSED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_PRECHECK_NOT_RUN";
                if (blocker.IndexOf("POST_ONLY_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_POST_ONLY_PRICE_INVALID";
                if (blocker.IndexOf("SYMBOL_PRICE_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_SYMBOL_PRICE_MISMATCH";
                if (blocker.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_BOOK_DEPTH_NOT_READY";
                if (blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_SPREAD_TOO_WIDE";

                if (blocker.IndexOf("FILL", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("ADMISSION", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_FILL_ADMISSION_TOO_LOW";
                if (blocker.IndexOf("NET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_EXPECTED_NET_NOT_POSITIVE";
                if (blocker.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("MOVE_TO_COST", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_COST_NOT_COVERED";
                if (blocker.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_SIDE_NOT_READY";
                if (blocker.IndexOf("ROUTE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_ROUTE_NOT_PROVEN";
                if (blocker.IndexOf("ORDER", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("ACCOUNT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return blocker;
                return "MAKER_PRECHECK_NOT_PASS";
            }

            private static string RefineFinalBlockerByProjectedCostMath(string blocker, string card, string board, string horizonBoard, string evBoard, string readback)
            {
                string safe = NormalizeGenericCostGrossBlockerByProjection(blocker, card, board, horizonBoard, evBoard, readback);
                if (!IsExactCostGrossBlocker(safe))
                    return safe;
                decimal expectedMove = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "target_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "move_bps"),
                    ExtractDelimitedValue(board, "target_move_bps"),
                    ExtractDelimitedValue(evBoard, "expected_move_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps),
                    "0"), 0m);
                decimal requiredMove = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "required_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "required_move_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.RequiredMoveBps),
                    "0"), 0m);
                decimal expectedNet = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "net_bps"),
                    ExtractDelimitedValue(board, "net_bps"),
                    ExtractDelimitedValue(evBoard, "expected_net_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet),
                    "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "mtc"),
                    ExtractDelimitedValue(horizonBoard, "mtc"),
                    ExtractDelimitedValue(horizonBoard, "move_to_cost_ratio"),
                    ExtractDelimitedValue(board, "mtc"),
                    ExtractDelimitedValue(evBoard, "mtc"),
                    ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio),
                    "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "packet_cost_gap_bps"),
                    ExtractDelimitedValue(board, "cost_gap_bps"),
                    ExtractDelimitedValue(evBoard, "cost_gap_bps"),
                    "0"), 0m);
                decimal spreadNow = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "spread_now_bps"),
                    ExtractDecisionTruthValue(card, "spread_bps"),
                    ExtractDelimitedValue(horizonBoard, "spread_now_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadNowBps),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadBps),
                    "0"), 0m);
                decimal spreadTarget = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "spread_target_bps"),
                    ExtractDelimitedValue(horizonBoard, "spread_target_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadTargetBps),
                    "0"), 0m);
                if (string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                    && (expectedMove <= 0m
                        || expectedNet <= 0m
                        || (mtc > 0m && mtc < MinFullyLoadedMoveToCostRatio)
                        || (requiredMove > 0m && expectedMove > 0m && expectedMove <= requiredMove)))
                    return "EXPECTED_MOVE_TOO_SMALL";
                if (string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                    && expectedMove > 0m
                    && expectedNet > 0m
                    && costGap <= 0m
                    && (mtc <= 0m || mtc >= MinFullyLoadedMoveToCostRatio)
                    && (requiredMove <= 0m || expectedMove > requiredMove))
                    return BuildProjectedNextGateAfterCost(card, board, horizonBoard, readback);
                if (string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                    && spreadNow > 0m
                    && spreadTarget > 0m
                    && spreadNow <= spreadTarget
                    && expectedMove > 0m
                    && expectedNet > 0m
                    && costGap <= 0m
                    && (mtc <= 0m || mtc >= MinFullyLoadedMoveToCostRatio)
                    && (requiredMove <= 0m || expectedMove > requiredMove))
                    return BuildProjectedNextGateAfterCost(card, board, horizonBoard, readback);
                return safe;
            }

            internal static void ApplyCriticalSurfacePrefix(ExecutionSessionState session)
            {
                if (session == null)
                    return;
                string board = SafeText(session.OosPassMtcProximityBoard, string.Empty);
                string horizonBoard = SafeText(session.AdaptiveHorizonBoard, string.Empty);
                string evBoard = SafeText(session.EvRankingBoard, string.Empty);
                string card = SafeText(session.DecisionCardTruth, string.Empty);
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
                if (string.IsNullOrEmpty(mainnetState))
                {
                    mainnetState = "LOCKED_NO_PROOF";
                }
                bool isTestnet = string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
                string boardBlocker = FirstNonNone(
                    ExtractDelimitedValue(board, "blocker"),
                    ExtractDelimitedValue(horizonBoard, "promotion_blocker"),
                    ExtractDelimitedValue(evBoard, "blocker"),
                    "NONE");
                string sessionBlocker = FirstNonNone(session.ExactBlocker, "NONE");
                if (sessionBlocker.IndexOf("NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("TESTNET_EDGE_NOT_READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("LOSING_SIDE_LOWER_SCORE", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("WAITING_FOR_FULLY_LOADED_SIDE_COMPARISON", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("OOS_PASS_EDGE_RACE_DROPPED", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("STALE_FILE_LOCKED", StringComparison.OrdinalIgnoreCase) >= 0
                    || sessionBlocker.IndexOf("STALE_FILE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sessionBlocker = "NONE";
                }
                string rawPublicBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker);
                if (rawPublicBlocker.IndexOf("NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("NO_TESTNET_EDGE_READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("TESTNET_EDGE_NOT_READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("LOSING_SIDE_LOWER_SCORE", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("WAITING_FOR_FULLY_LOADED_SIDE_COMPARISON", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("MAKER_PRECHECK_NOT_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("OOS_PASS_EDGE_RACE_DROPPED", StringComparison.OrdinalIgnoreCase) >= 0
                    || rawPublicBlocker.IndexOf("COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    rawPublicBlocker = "NONE";
                }
                string blocker = FirstNonNone(sessionBlocker, boardBlocker, ExtractDecisionTruthValue(card, "blocker"), rawPublicBlocker, "NONE");
                string projectedNoTarget = ResolveProjectedNoTargetBlocker(session);
                if (IsCanonicalNoTargetBlocker(projectedNoTarget))
                    blocker = projectedNoTarget;
                if (string.Equals(blocker, "NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(boardBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    blocker = boardBlocker;
                if ((sessionBlocker.IndexOf("POLICY", StringComparison.OrdinalIgnoreCase) >= 0
                        || sessionBlocker.IndexOf("SYMBOL_SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0)
                    && !string.Equals(boardBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    blocker = boardBlocker;
                blocker = RefineNoCostEligibleBlockerFromForensic(session, blocker);
                string candidateKey = FirstNonNone(
                    ExtractDelimitedValue(board, "top"),
                    ExtractDelimitedValue(horizonBoard, "best"),
                    ExtractDelimitedValue(evBoard, "best"),
                    ExtractDecisionTruthValue(card, "canonical_execution_candidate"),
                    ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionCandidate),
                    "NONE");
                string symbol = FirstNonNone(ExtractCandidateKeyPart(candidateKey, 0), ExtractDecisionTruthValue(card, "symbol"), "NONE");
                string side = FirstNonNone(ExtractCandidateKeyPart(candidateKey, 1), ExtractDecisionTruthValue(card, "side"), ExtractDecisionTruthValue(card, "idea_side"), "NO_TRADE");
                string horizon = FirstNonNone(ExtractDelimitedValue(horizonBoard, "selected_horizon"), ExtractCandidateKeyPart(candidateKey, 2), ExtractDecisionTruthValue(card, "horizon"), "NONE");
                string finalRankedRejectRow = FindRankedRejectRowForCandidate(session.NoLegalSlotRankedRejects, symbol, side, horizon);
                string finalRankedRejectFields = NormalizeRejectRowForFields(finalRankedRejectRow);
                RuntimeCanonicalCostModel finalCanonicalCost = BuildRuntimeCanonicalCostModel(session, card, finalRankedRejectFields, readback, symbol + "_" + side + "_" + horizon);
                bool finalCanonicalCostFresh = finalCanonicalCost != null && finalCanonicalCost.SourceFresh;
                string finalCanonicalCostGate = finalCanonicalCostFresh ? BuildCanonicalCostGateText(finalCanonicalCost) : "NONE";
                blocker = RefineFinalBlockerByProjectedCostMath(blocker, card, board, horizonBoard, evBoard, readback);

                if (IsExactCostGrossBlocker(blocker) && finalCanonicalCostFresh)
                {
                    if (string.Equals(finalCanonicalCostGate, "NONE", StringComparison.OrdinalIgnoreCase))
                        blocker = BuildProjectedNextGateAfterCost(card, board, horizonBoard, readback);
                    else
                        blocker = finalCanonicalCostGate;
                }
                string nextAction = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? FirstNonNone(
                        ExtractDelimitedValue(evBoard, "next_action"),
                        ExtractDelimitedValue(board, "next_action"),
                        ExtractDelimitedValue(board, "unlock"),
                        ExtractDelimitedValue(readback, ReadbackKeys.CanonicalExecutionNextAction),
                        session.ExactNextAction,
                        "RUN_FAST_MAKER_TESTNET_PILOT")
                    : BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon);
                bool noExposure = session.ActiveProofCount <= 0
                    && session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0
                    && session.TradeProofOpenOrderId <= 0L
                    && session.TradeProofCloseOrderId <= 0L
                    && session.EntryOrderId <= 0L
                    && session.BuyOrderId <= 0L
                    && session.SellOrderId <= 0L;
                if (noExposure
                    && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    session.OwnerSymbol = symbol;
                if (noExposure)
                {
                    session.ExactBlocker = blocker;
                    session.ExactNextAction = nextAction;
                    session.PermanentAutonomyBlocker = blocker;
                    session.PermanentAutonomyNextAction = nextAction;
                }
                string finalCostBlocker = IsExactCostGrossBlocker(blocker) ? blocker : "NONE";
                string finalCostComponent = string.Equals(finalCostBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? "NONE"
                    : (finalCanonicalCostFresh
                        ? FirstNonNone(finalCanonicalCost.DominantComponent, BuildDominantCostComponent(finalCostBlocker, 0m, 0m, 0m, 0m, 0m))
                        : BuildDominantCostComponent(finalCostBlocker, 0m, 0m, 0m, 0m, 0m));
                string costBlocker = FirstNonNone(
                    finalCostBlocker,
                    ExtractDecisionTruthValue(card, "cost_blocker"),
                    ExtractDelimitedValue(horizonBoard, "cost_blocker"),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostBlocker),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent),
                    "NONE");
                string costComponent = FirstNonNone(
                    finalCostComponent,
                    ExtractDecisionTruthValue(card, "cost_component"),
                    ExtractDecisionTruthValue(card, "dominant_cost_component"),
                    ExtractDelimitedValue(horizonBoard, "dominant_cost_component"),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostComponent),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent),
                    "UNKNOWN");
                string costSource = FirstNonNone(ExtractDecisionTruthValue(card, "cost_source"), ExtractDelimitedValue(readback, ReadbackKeys.CostSource), "CANONICAL_COST_OBJECT");
                string scopedCostStatus = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.ScopeStatus : null,
                    ExtractDelimitedValue(horizonBoard, "scoped_cost_status"),
                    ExtractDecisionTruthValue(card, "scoped_cost_status"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ScopedCostStatus),
                    "SCOPED_COST_INCOMPLETE");
                string missingCostFields = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.MissingScopeFields : null,
                    ExtractDelimitedValue(horizonBoard, "missing_cost_fields"),
                    ExtractDecisionTruthValue(card, "missing_cost_fields"),
                    ExtractDelimitedValue(readback, ReadbackKeys.MissingCostFields),
                    "NONE");
                string scopedCostKey = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.ScopeKey : null,
                    ExtractDelimitedValue(horizonBoard, "cost_scope_key"),
                    ExtractDecisionTruthValue(card, "cost_scope_key"),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostScopeKey),
                    "NONE");
                missingCostFields = NormalizeFinalMissingCostFields(scopedCostStatus, missingCostFields, scopedCostKey);
                scopedCostStatus = NormalizeFinalScopedCostStatus(scopedCostStatus, missingCostFields, scopedCostKey);
                scopedCostKey = NormalizeFinalScopedCostKey(scopedCostKey, symbol, side, horizon, missingCostFields);
                string costRepairPath = FirstNonNone(
                    BuildCostRepairPathFromBlocker(finalCostBlocker, finalCostComponent),
                    ExtractDecisionTruthValue(card, "cost_repair_path"),
                    ExtractDelimitedValue(horizonBoard, "cost_repair_path"),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostRepairPath),
                    "NONE");
                string dominantCostComponent = FirstNonNone(
                    finalCostComponent,
                    ExtractDecisionTruthValue(card, "dominant_cost_component"),
                    costComponent,
                    ExtractDelimitedValue(horizonBoard, "dominant_cost_component"),
                    ExtractDelimitedValue(readback, ReadbackKeys.DominantCostComponent),
                    "UNKNOWN");
                string requiredMoveBps = FirstNonNone(
                    finalCanonicalCostFresh ? BuildRequiredMoveBpsForMtc(finalCanonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "required_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "required_move_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.RequiredMoveBps),
                    "0");
                string spreadNowBps = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.SpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "spread_now_bps"),
                    ExtractDecisionTruthValue(card, "spread_bps"),
                    ExtractDelimitedValue(horizonBoard, "spread_now_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadNowBps),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadBps),
                    "0");
                string spreadTargetBps = FirstNonNone(
                    finalCanonicalCostFresh ? BuildCanonicalSpreadTargetBps(finalCanonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "spread_target_bps"),
                    ExtractDelimitedValue(horizonBoard, "spread_target_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.SpreadTargetBps),
                    "0");
                string depthGap = FirstNonNone(
                    finalCanonicalCostFresh ? BuildCanonicalDepthGapBps(finalCanonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "depth_gap"),
                    ExtractDelimitedValue(horizonBoard, "depth_gap"),
                    ExtractDelimitedValue(readback, ReadbackKeys.DepthGap),
                    "0");
                string expectedMoveGapBps = FirstNonNone(
                    finalCanonicalCostFresh ? Math.Max(0m, BuildRequiredMoveBpsForMtc(finalCanonicalCost) - finalCanonicalCost.ExpectedMoveBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "expected_move_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_move_gap_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveGapBps),
                    "0");
                string expectedMove = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.ExpectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "target_move_bps"),
                    ExtractDelimitedValue(horizonBoard, "move_bps"),
                    ExtractDelimitedValue(board, "target_move_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps),
                    "0");
                string expectedNet = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.ExpectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "expected_net_bps"),
                    ExtractDelimitedValue(horizonBoard, "net_bps"),
                    ExtractDelimitedValue(board, "net_bps"),
                    ExtractDelimitedValue(evBoard, "expected_net_bps"),
                    ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet),
                    "0");
                string mtc = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.MoveToCostRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "mtc"),
                    ExtractDelimitedValue(horizonBoard, "mtc"),
                    ExtractDelimitedValue(horizonBoard, "move_to_cost_ratio"),
                    ExtractDelimitedValue(board, "mtc"),
                    ExtractDelimitedValue(evBoard, "mtc"),
                    ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio),
                    "0");
                string costGap = FirstNonNone(
                    finalCanonicalCostFresh ? finalCanonicalCost.CostGapBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : null,
                    ExtractDecisionTruthValue(card, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "cost_gap_bps"),
                    ExtractDelimitedValue(horizonBoard, "packet_cost_gap_bps"),
                    ExtractDelimitedValue(board, "cost_gap_bps"),
                    ExtractDelimitedValue(evBoard, "cost_gap_bps"),
                    "0");
                string unitCostMismatchFields = FirstNonNone(
                    finalCanonicalCostFresh ? BuildUnitCostMismatchFields(finalCanonicalCost) : null,
                    ExtractDecisionTruthValue(card, "unit_cost_mismatch_fields"),
                    ExtractDelimitedValue(horizonBoard, "unit_cost_mismatch_fields"),
                    ExtractDelimitedValue(readback, ReadbackKeys.UnitCostMismatchFields),
                    "NONE");
                if (!string.Equals(blocker, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                    && HasCompleteScopedCostKey(scopedCostKey))
                    unitCostMismatchFields = "NONE";
                string costVerdictReason = BuildFinalCostVerdictReason(blocker, costBlocker, dominantCostComponent, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, expectedMoveGapBps);
                string promotionDecision = FirstNonNone(ExtractDelimitedValue(horizonBoard, "promotion_decision"), ExtractDecisionTruthValue(card, "promotion_decision"), "NONE");
                string promotionBlocker = FirstNonNone(ExtractDelimitedValue(horizonBoard, "promotion_blocker"), ExtractDecisionTruthValue(card, "promotion_blocker"), "NONE");
                string top2Horizon = FirstNonNone(ExtractDelimitedValue(horizonBoard, "top2_horizon"), ExtractDelimitedValue(horizonBoard, "neighbor_horizon"), "NONE");
                string oosVerdict = FirstNonNone(ExtractDelimitedValue(board, "hot_oos_verdict"), ExtractDelimitedValue(board, "oos"), ExtractDelimitedValue(readback, ReadbackKeys.OosStatus), "NONE");
                if (string.Equals(oosVerdict, "NONE", StringComparison.OrdinalIgnoreCase)
                    && (string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(blocker, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(blocker, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)))
                    oosVerdict = blocker;
                string oosPassSource = BuildOosPassEvidenceSource(session, symbol, side, horizon, finalRankedRejectFields, board, horizonBoard, readback, card);
                if (!IsOosPassForLegal(oosVerdict)
                    && !string.Equals(oosPassSource, "NONE", StringComparison.OrdinalIgnoreCase))
                    oosVerdict = "OOS_PASS";
                string oosPassReconciliation = string.Equals(oosPassSource, "NONE", StringComparison.OrdinalIgnoreCase) ? "NO_OOS_PASS_EVIDENCE_FOR_CURRENT_TARGET" : "OOS_PASS_EVIDENCE_FOUND";
                string oosPassDropReason = "NONE";
                string oosPassEnteredEdgeRace = string.Equals(oosPassSource, "NONE", StringComparison.OrdinalIgnoreCase) ? "NO" : "YES_CURRENT_CANONICAL_TARGET";
                string rawCardMakerPrecheck = ExtractDecisionTruthValue(card, "maker_precheck");
                string rawCardPrecheckVerdict = ExtractDecisionTruthValue(card, "precheck_verdict");
                string rawBoardMakerPrecheck = ExtractDelimitedValue(board, "maker_precheck");
                string rawHorizonBoardMakerPrecheck = ExtractDelimitedValue(horizonBoard, "maker_precheck");

                string cleanCardMakerPrecheck = (string.Equals(rawCardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawCardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawCardMakerPrecheck, "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)) ? "NONE" : rawCardMakerPrecheck;

                string cleanCardPrecheckVerdict = (string.Equals(rawCardPrecheckVerdict, "FAST_MAKER_PRECHECK_NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawCardPrecheckVerdict, "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawCardPrecheckVerdict, "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)) ? "NONE" : rawCardPrecheckVerdict;

                string cleanBoardMakerPrecheck = (string.Equals(rawBoardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawBoardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawBoardMakerPrecheck, "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)) ? "NONE" : rawBoardMakerPrecheck;

                string cleanHorizonBoardMakerPrecheck = (string.Equals(rawHorizonBoardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawHorizonBoardMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_EVALUATED_EARLIER_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawHorizonBoardMakerPrecheck, "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)) ? "NONE" : rawHorizonBoardMakerPrecheck;

                string oosPassMakerPrecheck = FirstNonNone(
                    cleanCardMakerPrecheck,
                    cleanCardPrecheckVerdict,
                    ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState),
                    cleanBoardMakerPrecheck,
                    cleanHorizonBoardMakerPrecheck,
                    "NOT_EVALUATED");

                string rawCardMakerPrecheckDetail = ExtractDecisionTruthValue(card, "maker_precheck_detail");
                string cleanCardMakerPrecheckDetail = (string.Equals(rawCardMakerPrecheckDetail, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawCardMakerPrecheckDetail, "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)) ? "NONE" : rawCardMakerPrecheckDetail;

                string cleanBoardMakerPrecheckDetail = (string.Equals(ExtractDelimitedValue(board, "maker_precheck_detail"), "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(board, "maker_precheck_detail"), "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)) ? "NONE" : ExtractDelimitedValue(board, "maker_precheck_detail");

                string cleanHorizonBoardMakerPrecheckDetail = (string.Equals(ExtractDelimitedValue(horizonBoard, "maker_precheck_detail"), "NOT_EVALUATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractDelimitedValue(horizonBoard, "maker_precheck_detail"), "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)) ? "NONE" : ExtractDelimitedValue(horizonBoard, "maker_precheck_detail");

                string makerPrecheckDetail = FirstNonNone(
                    cleanCardMakerPrecheckDetail,
                    ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker),
                    cleanHorizonBoardMakerPrecheckDetail,
                    cleanBoardMakerPrecheckDetail,
                    string.Equals(oosPassMakerPrecheck, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase) ? "NONE" : oosPassMakerPrecheck,
                    "NONE");
                string oosPassCardExactMatch = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.SubmitExactMatch),
                    ExtractDecisionTruthValue(card, "submit_exact_match"),
                    "NOT_EVALUATED");
                if (IsOosPassForLegal(oosVerdict))
                {
                    decimal scopedEntry = ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "entry_price"), 0m);
                    decimal scopedQty = ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "qty"), 0m);
                    decimal scopedSize = ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "size_usdt"), 0m);
                    string scopedBookTime = ExtractScopedCostKeyValue(scopedCostKey, "book_time");
                    decimal expectedMoveDecimal = ParseDecimal(FirstNonNone(expectedMove, "0"), 0m);
                    decimal requiredMoveDecimal = ParseDecimal(FirstNonNone(requiredMoveBps, "0"), 0m);
                    decimal mtcDecimal = ParseDecimal(FirstNonNone(mtc, "0"), 0m);
                    decimal expectedNetDecimal = ParseDecimal(FirstNonNone(expectedNet, "0"), 0m);
                    decimal costGapDecimal = ParseDecimal(FirstNonNone(costGap, "0"), 0m);
                    bool scopedCostReady = string.Equals(scopedCostStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                        && HasCompleteScopedCostKey(scopedCostKey);
                    bool scopedBookReady = scopedEntry > 0m && !IsMissingScopeValue(scopedBookTime);
                    bool scopedSizeReady = scopedQty > 0m && scopedSize > 0m;
                    bool scopedCostMathPass = (scopedCostReady
                        && expectedNetDecimal > 0m
                        && costGapDecimal <= 0m
                        && (mtcDecimal <= 0m || mtcDecimal >= MinFullyLoadedMoveToCostRatio)
                        && (requiredMoveDecimal <= 0m || expectedMoveDecimal > requiredMoveDecimal));
                    if (!scopedCostReady)
                        blocker = "COST_OBJECT_INCOMPLETE";
                    else if (costGapDecimal > 0m)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_COST";
                    else if (!scopedBookReady)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_BOOK";
                    else if (!scopedSizeReady)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_SIZE";
                    else if (mtcDecimal > 0m && mtcDecimal < MinFullyLoadedMoveToCostRatio)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_MTC";
                    else if (expectedNetDecimal <= 0m)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_NET";
                    else if (requiredMoveDecimal > 0m && expectedMoveDecimal > 0m && expectedMoveDecimal <= requiredMoveDecimal)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_COST";
                    else if (IsExactCostGrossBlocker(blocker) && !scopedCostMathPass)
                        blocker = "OOS_PASS_EDGE_RACE_DROPPED_BY_COST";
                    else if (string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(blocker, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(blocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                        || IsExactCostGrossBlocker(blocker))
                        blocker = BuildPostOosPassMakerBlocker(card, board, horizonBoard, readback, isTestnet);

                    if (string.Equals(blocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                    {
                        oosPassReconciliation = "COST_OBJECT_INCOMPLETE_REBUILD_REQUIRED";
                        oosPassDropReason = blocker;
                        nextAction = "REBUILD_SCOPED_COST_TRUTH";
                    }
                    else if (blocker.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        oosPassReconciliation = "DROPPED_WITH_EXACT_REASON";
                        oosPassDropReason = blocker;
                        nextAction = BuildOosPassDropNextAction(blocker, horizon, dominantCostComponent, costRepairPath, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, missingCostFields, scopedCostStatus);
                    }
                    else if (IsExactMakerPrecheckBlocker(blocker))
                    {
                        oosPassReconciliation = "ENTERED_MAKER_PRECHECK";
                        oosPassDropReason = "NONE";
                        nextAction = BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon);
                    }
                    else if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        oosPassReconciliation = "ENTERED_EXECUTABLE_CARD_GATE";
                        oosPassDropReason = "NONE";
                        nextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                    }
                    else
                        nextAction = BuildCanonicalDecisionCardBlockerNextAction(blocker, horizon);
                }
                if (!IsExactCostGrossBlocker(blocker)
                    && string.Equals(scopedCostStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                    && HasCompleteScopedCostKey(scopedCostKey)
                    && ParseDecimal(FirstNonNone(expectedNet, "0"), 0m) > 0m
                    && ParseDecimal(FirstNonNone(costGap, "0"), 0m) <= 0m)
                {
                    finalCostBlocker = "NONE";
                    finalCostComponent = "NONE";
                    costBlocker = "NONE";
                    costComponent = "NONE";
                    dominantCostComponent = "NONE";
                    costRepairPath = "NONE";
                    costVerdictReason = BuildFinalCostVerdictReason(blocker, costBlocker, dominantCostComponent, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, expectedMoveGapBps);
                }
                string edgeFactoryRank = FirstNonNone(ExtractDelimitedValue(board, "edge_factory_rank"), ExtractDelimitedValue(horizonBoard, "edge_factory_rank"), ExtractDelimitedValue(readback, ReadbackKeys.EdgeFactoryRank), ExtractDecisionTruthValue(card, "edge_factory_rank"), "0");
                string edgeFactoryCandidates = FirstNonNone(ExtractDelimitedValue(board, "edge_factory_candidates"), ExtractDelimitedValue(horizonBoard, "edge_factory_candidates"), ExtractDelimitedValue(readback, ReadbackKeys.EdgeFactoryCandidates), ExtractDecisionTruthValue(card, "edge_factory_candidates"), "0");
                string legalCandidateRace = FirstNonNone(ExtractDelimitedValue(board, "legal_candidate_race"), ExtractDelimitedValue(horizonBoard, "legal_candidate_race"), ExtractDelimitedValue(readback, ReadbackKeys.LegalCandidateRace), ExtractDecisionTruthValue(card, "legal_candidate_race"), "UNKNOWN");
                string legalExecutableCandidates = FirstNonNone(ExtractDelimitedValue(board, "legal_executable_candidates"), ExtractDelimitedValue(horizonBoard, "legal_executable_candidates"), ExtractDelimitedValue(readback, ReadbackKeys.LegalExecutableCandidates), ExtractDecisionTruthValue(card, "legal_executable_candidates"), "0");
                string topnHorizonCount = FirstNonNone(ExtractDelimitedValue(board, "topn_horizon_count"), ExtractDelimitedValue(horizonBoard, "topn_horizon_count"), ExtractDelimitedValue(readback, ReadbackKeys.TopnHorizonCount), ExtractDecisionTruthValue(card, "topn_horizon_count"), "7");
                string selectedLegalHorizon = FirstNonNone(ExtractDelimitedValue(board, "selected_legal_horizon"), ExtractDelimitedValue(horizonBoard, "selected_legal_horizon"), ExtractDelimitedValue(readback, ReadbackKeys.SelectedLegalHorizon), ExtractDecisionTruthValue(card, "selected_legal_horizon"), "NONE");
                if (IsNoLegalExecutableFinalBlocker(blocker))
                {
                    legalCandidateRace = "NO_LEGAL_CANDIDATE";
                    legalExecutableCandidates = "0";
                    selectedLegalHorizon = "NONE";
                }
                string testnetOosLane = FirstNonNone(ExtractDecisionTruthValue(card, "testnet_oos_lane"), ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosLane), "FULL_OOS_REQUIRED");
                string testnetOosVerdict = FirstNonNone(ExtractDecisionTruthValue(card, "testnet_oos_verdict"), ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosVerdict), "OOS_TESTNET_LIGHT_NOT_EVALUATED");
                string testnetOosBlocker = FirstNonNone(ExtractDecisionTruthValue(card, "testnet_oos_blocker"), ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosBlocker), "NONE");
                string fastDecisionSla = "TARGET_FINAL_DECISION_LE_60S";
                string slowGate = BuildFinalSlowGate(blocker);
                string hotOosPendingAction = BuildHotOosPendingAction(blocker);
                string oosPendingReason = BuildOosPendingReason(blocker, oosVerdict, oosPassSource);
                string terminalizationAction = BuildFinalTerminalizationAction(blocker);
                string terminalSinkTarget = BuildFinalTerminalSinkTarget(blocker);
                string costValidHunterAction = BuildCostValidHunterAction(blocker, costComponent, costRepairPath, promotionBlocker, nextAction);
                string oosPassCostDropComponent = BuildOosPassCostDropComponent(blocker, costBlocker, dominantCostComponent, costComponent, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, missingCostFields, scopedCostStatus);
                string oosPassCostDropAction = BuildOosPassCostDropAction(blocker, oosPassCostDropComponent, costRepairPath, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, missingCostFields, scopedCostStatus);
                if (!string.Equals(oosPassCostDropAction, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    costValidHunterAction = oosPassCostDropAction;
                    if (string.Equals(blocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", StringComparison.OrdinalIgnoreCase))
                        nextAction = oosPassCostDropAction;
                }
                string oosPassCostDropReason = BuildOosPassCostDropReason(blocker, oosPassCostDropComponent, oosPassCostDropAction, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, spreadNowBps, spreadTargetBps, missingCostFields, scopedCostStatus);
                string oosPassCostDropNumbers = BuildOosPassCostDropNumbers(blocker, oosPassCostDropComponent, expectedMove, requiredMoveBps, expectedNet, mtc, costGap, spreadNowBps, spreadTargetBps);
                string makerPrecheckAction = IsExactMakerPrecheckBlocker(blocker) ? BuildMakerPrecheckAction(blocker) : "NONE";
                if (!string.Equals(makerPrecheckAction, "NONE", StringComparison.OrdinalIgnoreCase))
                    costValidHunterAction = makerPrecheckAction;
                if (string.Equals(blocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                {
                    costRepairPath = "REBUILD_SCOPED_COST_TRUTH";
                    costValidHunterAction = "REBUILD_SCOPED_COST_TRUTH";
                    oosPassCostDropAction = "REBUILD_SCOPED_COST_TRUTH";
                    oosPassCostDropReason = "missing_cost_fields=" + SafeRuntimeToken(FirstNonNone(missingCostFields, "UNKNOWN"));
                    makerPrecheckAction = "NONE";
                }
                bool scanScopedToCandidate = session != null
                    && string.Equals(symbol, ExtractDelimitedValue(session.CandidateScanTruth, "symbol"), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(NormalizeDecisionSide(side), NormalizeDecisionSide(ExtractDelimitedValue(session.CandidateScanTruth, "side")), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(BuildNormalizeCostHorizon(horizon), BuildNormalizeCostHorizon(ExtractDelimitedValue(session.CandidateScanTruth, "horizon")), StringComparison.OrdinalIgnoreCase);
                decimal exactCardEntryLimitPrice = FirstNonZeroDecimal(
                    (noExposure && scanScopedToCandidate && finalCanonicalCostFresh) ? finalCanonicalCost.EntryPrice : ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "entry_price"), 0m),
                    FirstNonZeroDecimal(
                        finalCanonicalCostFresh ? finalCanonicalCost.EntryPrice : 0m,
                        FirstNonZeroDecimal(
                            session == null ? 0m : session.EntryLimitPrice,
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDecisionTruthValue(card, "entry_limit_price"), 0m),
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryLimitPrice), 0m)))));
                decimal exactCardQty = FirstNonZeroDecimal(
                    (noExposure && scanScopedToCandidate && finalCanonicalCostFresh) ? finalCanonicalCost.Qty : ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "qty"), 0m),
                    FirstNonZeroDecimal(
                        finalCanonicalCostFresh ? finalCanonicalCost.Qty : 0m,
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDecisionTruthValue(card, "scoped_qty"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ScopedQty), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Qty), 0m),
                                    ParseDecimal(ExtractDecisionTruthValue(card, "qty"), 0m))))));
                decimal exactCardSizeUsdt = FirstNonZeroDecimal(
                    (noExposure && scanScopedToCandidate && finalCanonicalCostFresh) ? finalCanonicalCost.SizeUsdt : ParseDecimal(ExtractScopedCostKeyValue(scopedCostKey, "size_usdt"), 0m),
                    FirstNonZeroDecimal(
                        finalCanonicalCostFresh ? finalCanonicalCost.SizeUsdt : 0m,
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDecisionTruthValue(card, "scoped_size_usdt"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ScopedSizeUsdt), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDecisionTruthValue(card, "size_usdt"), 0m),
                                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SizeUsdt), 0m))))));
                if (exactCardSizeUsdt <= 0m && exactCardEntryLimitPrice > 0m && exactCardQty > 0m)
                    exactCardSizeUsdt = Math.Round(exactCardEntryLimitPrice * exactCardQty, 4);
                int exactCardLeverage = 1;
                decimal exactLeverageDecimal = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDecisionTruthValue(card, "recommended_leverage"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RecommendedLeverage), 0m),
                        session == null ? 0m : session.ExchangeLeverage));
                if (exactLeverageDecimal > 0m)
                    exactCardLeverage = Convert.ToInt32(Math.Round(exactLeverageDecimal, 0, MidpointRounding.AwayFromZero));
                if (exactCardLeverage < 1)
                    exactCardLeverage = 1;
                if (exactCardLeverage > 5)
                    exactCardLeverage = 5;
                string cardExactMatchDiff = BuildDecisionCardExactMatchDiff(session, symbol, side, horizon, exactCardEntryLimitPrice, exactCardQty, exactCardLeverage);
                string cardHydrationStatus = "NOT_REQUIRED";
                string cardHydrationAction = "NONE";
                bool noExchangeExposureForExactCard = session == null
                    || (session.ExchangeOpenOrderCount <= 0
                        && session.ExchangeOpenPositionCount <= 0
                        && session.TradeProofOpenOrderId <= 0L
                        && session.TradeProofCloseOrderId <= 0L
                        && session.EntryOrderId <= 0L
                        && session.BuyOrderId <= 0L
                        && session.SellOrderId <= 0L);
                bool exactCardInputsReady = exactCardEntryLimitPrice > 0m
                    && exactCardQty > 0m
                    && exactCardSizeUsdt > 0m
                    && exactCardLeverage > 0;
                bool canonicalCostReadyForExactCard = IsOosPassForLegal(oosVerdict)
                    && string.Equals(scopedCostStatus, "SCOPED_COST_READY", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(missingCostFields, "NONE", StringComparison.OrdinalIgnoreCase)
                    && HasCompleteScopedCostKey(scopedCostKey)
                    && ParseDecimal(FirstNonNone(expectedNet, "0"), 0m) > 0m
                    && ParseDecimal(FirstNonNone(costGap, "0"), 0m) <= 0m
                    && ParseDecimal(FirstNonNone(mtc, "0"), 0m) >= MinFullyLoadedMoveToCostRatio
                    && (ParseDecimal(FirstNonNone(requiredMoveBps, "0"), 0m) <= 0m
                        || ParseDecimal(FirstNonNone(expectedMove, "0"), 0m) > ParseDecimal(FirstNonNone(requiredMoveBps, "0"), 0m));
                if (string.Equals(blocker, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                {
                    cardHydrationStatus = "WAITING_FOR_SCOPED_COST_TRUTH";
                    cardHydrationAction = "REBUILD_SCOPED_COST_TRUTH";
                    oosPassCardExactMatch = "NOT_EVALUATED_COST_OBJECT_INCOMPLETE";
                }
                if (canonicalCostReadyForExactCard && exactCardInputsReady && noExchangeExposureForExactCard)
                {
                    if (!string.Equals(cardExactMatchDiff, "PASS", StringComparison.OrdinalIgnoreCase))
                    {
                        oosPassReconciliation = "EXACT_CARD_REBUILT_FROM_CANONICAL_COST";
                        oosPassDropReason = "NONE";
                        oosPassCardExactMatch = "PASS_TYPED_CARD_REBUILT";
                        cardHydrationStatus = "EXACT_CARD_STRUCTURAL_MATCH";
                        cardHydrationAction = "RUN_FAST_MAKER_PRECHECK";
                        makerPrecheckAction = "RUN_FAST_MAKER_PRECHECK";
                        costValidHunterAction = "RUN_FAST_MAKER_PRECHECK";
                        cardExactMatchDiff = "LEGACY_PREVIOUS_CARD_DIFF:" + cardExactMatchDiff;
                        if (!string.Equals(oosPassMakerPrecheck, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                        {
                            blocker = "NONE";
                            nextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                            oosPassMakerPrecheck = "FAST_MAKER_PRECHECK_PASS";
                        }
                        else
                        {
                            blocker = "CARD_EXACT_MISMATCH";
                        }
                    }
                    else if (!string.Equals(oosPassMakerPrecheck, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                    {
                        blocker = "NONE";
                        nextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        oosPassReconciliation = "ENTERED_MAKER_PRECHECK";
                        oosPassDropReason = "NONE";
                        oosPassCardExactMatch = "PASS";
                        cardHydrationStatus = "EXACT_CARD_READY_PENDING_MAKER_PRECHECK";
                        cardHydrationAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        makerPrecheckAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        costValidHunterAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        oosPassMakerPrecheck = "FAST_MAKER_PRECHECK_PASS";
                    }
                    else
                    {
                        if (string.Equals(blocker, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(blocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                        {
                            blocker = "NONE";
                            nextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        }
                    }
                }
                if (string.Equals(blocker, "CARD_EXACT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    cardHydrationAction = "HYDRATE_EXACT_DECISION_CARD";
                    if (!noExchangeExposureForExactCard)
                        cardHydrationStatus = "BLOCKED_BY_EXCHANGE_EXPOSURE";
                    else if (!exactCardInputsReady)
                        cardHydrationStatus = "BLOCKED_BY_MISSING_EXACT_CARD_INPUTS";
                    else if (!IsOosPassForLegal(oosVerdict))
                        cardHydrationStatus = "BLOCKED_BY_OOS_NOT_PASS";
                    else
                    {
                        cardHydrationStatus = "EXACT_CARD_HYDRATED_FROM_SCOPED_TRUTH";
                        cardHydrationAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        blocker = "NONE";
                        nextAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        oosPassReconciliation = "ENTERED_EXECUTABLE_CARD_GATE";
                        oosPassDropReason = "NONE";
                        oosPassCardExactMatch = "PASS";
                        cardExactMatchDiff = "PASS";
                        makerPrecheckAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        costValidHunterAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                        if (session != null)
                        {
                            session.EntryLimitPrice = exactCardEntryLimitPrice;
                            session.EntryReferencePrice = exactCardEntryLimitPrice;
                            session.SignalPrice = exactCardEntryLimitPrice;
                            session.FinalGatePrice = exactCardEntryLimitPrice;
                        }
                    }
                }
                string finalSpreadCompressionState = BuildFinalSpreadCompressionState(blocker, spreadNowBps, spreadTargetBps, expectedNet, mtc, costGap);
                string finalCostReadinessTier = BuildFinalCostReadinessTier(blocker, finalSpreadCompressionState, expectedNet, mtc, costGap);
                string finalLiquidityFirstScore = BuildFinalLiquidityFirstScore(symbol, spreadNowBps, spreadTargetBps, expectedNet, mtc, costGap);
                bool executableCardHydrated = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "CARD_HYDRATION_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "MAKER_PRECHECK_NOT_RUN", StringComparison.OrdinalIgnoreCase)
                    || IsExactMakerPrecheckBlocker(blocker);
                string state = executableCardHydrated ? "EXECUTABLE_TESTNET_MAKER_READY" : "SCAN_ONLY";
                string executableSide = executableCardHydrated ? side : "NONE";
                string readbackMinNotional = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MinNotional), ExtractDelimitedValue(readback, ReadbackKeys.TestnetMinNotional), ExtractDecisionTruthValue(card, "min_notional"), "0");
                string readbackStepSize = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.StepSize), ExtractDecisionTruthValue(card, "step_size"), "0");
                string readbackTickSize = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.TickSize), ExtractDecisionTruthValue(card, "tick_size"), "0");
                string readbackFilterStatus = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeFilterStatus), ExtractDelimitedValue(readback, ReadbackKeys.FilterStatus), ExtractDecisionTruthValue(card, "filter_status"), "UNKNOWN");
                string readbackFilterSource = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FilterSource), ExtractDelimitedValue(readback, ReadbackKeys.OneKernelFilterHydration), "NONE");
                var envelope = new FinalExecutionTruthEnvelope
                {
                    Target = candidateKey,
                    Symbol = symbol,
                    Side = side,
                    SelectedHorizon = horizon,
                    Top2Horizon = top2Horizon,
                    Blocker = blocker,
                    NextAction = nextAction,
                    CardState = state,
                    CostBlocker = costBlocker,
                    CostComponent = costComponent,
                    CostRepairPath = costRepairPath,
                    DominantCostComponent = dominantCostComponent,
                    ScopedCostStatus = scopedCostStatus,
                    MissingCostFields = missingCostFields,
                    ScopedCostKey = scopedCostKey,
                    UnitCostMismatchFields = unitCostMismatchFields,
                    RequiredMoveBps = requiredMoveBps,
                    SpreadNowBps = spreadNowBps,
                    SpreadTargetBps = spreadTargetBps,
                    DepthGap = depthGap,
                    ExpectedMoveGapBps = expectedMoveGapBps,
                    ExpectedMoveBps = expectedMove,
                    ExpectedNetBps = expectedNet,
                    Mtc = mtc,
                    CostGapBps = costGap,
                    CostVerdictReason = costVerdictReason,
                    OosVerdict = oosVerdict,
                    OosPassReconciliation = oosPassReconciliation,
                    OosPassSource = oosPassSource,
                    OosPassDropReason = oosPassDropReason,
                    OosPassCostDropComponent = oosPassCostDropComponent,
                    OosPassCostDropAction = oosPassCostDropAction,
                    OosPassCostDropNumbers = oosPassCostDropNumbers,
                    OosPassCostDropReason = oosPassCostDropReason,
                    OosPassEnteredEdgeRace = oosPassEnteredEdgeRace,
                    OosPassMakerPrecheck = oosPassMakerPrecheck,
                    MakerPrecheckDetail = makerPrecheckDetail,
                    MakerPrecheckAction = makerPrecheckAction,
                    OosPassCardExactMatch = oosPassCardExactMatch,
                    CardExactMatchDiff = cardExactMatchDiff,
                    CardHydrationStatus = cardHydrationStatus,
                    CardHydrationAction = cardHydrationAction,
                    ExactCardEntryLimitPrice = FormatRuntimeDecimal(exactCardEntryLimitPrice, 8),
                    ExactCardQty = FormatRuntimeDecimal(exactCardQty, 8),
                    ExactCardSizeUsdt = FormatRuntimeDecimal(exactCardSizeUsdt, 4),
                    ExactCardLeverage = exactCardLeverage.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    PromotionDecision = promotionDecision,
                    PromotionBlocker = promotionBlocker,
                    SubmitAllowed = string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                };
                DateTime exactCardNowUtc = DateTime.UtcNow;
                string exactCardExpiresUtc = FormatRuntimeUtc(exactCardNowUtc.AddSeconds(BuildDecisionCardTtlSeconds(envelope.SelectedHorizon)));
                string exactCardHorizonDueUtc = FormatRuntimeUtc(exactCardNowUtc.AddSeconds(BuildDecisionCardHorizonDueSeconds(envelope.SelectedHorizon)));
                string exactCardId = BuildDeterministicShortHash("decision|" + SafeText(envelope.Symbol, "NONE") + "|" + SafeText(envelope.Side, "NO_TRADE") + "|" + SafeText(envelope.SelectedHorizon, "NONE") + "|" + envelope.ExactCardEntryLimitPrice + "|" + envelope.ExactCardQty + "|" + exactCardNowUtc.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture));
                var cardFields = new List<KeyValuePair<string, string>>();
                cardFields.Add(new KeyValuePair<string, string>("id", executableCardHydrated ? exactCardId : FirstNonNone(ExtractDecisionTruthValue(card, "id"), "NONE")));
                cardFields.Add(new KeyValuePair<string, string>("created_utc", executableCardHydrated ? FormatRuntimeUtc(exactCardNowUtc) : FirstNonNone(ExtractDecisionTruthValue(card, "created_utc"), "NONE")));
                cardFields.Add(new KeyValuePair<string, string>("state", envelope.CardState));
                cardFields.Add(new KeyValuePair<string, string>("symbol", envelope.Symbol));
                cardFields.Add(new KeyValuePair<string, string>("idea_side", envelope.Side));
                cardFields.Add(new KeyValuePair<string, string>("executable_side", executableSide));
                cardFields.Add(new KeyValuePair<string, string>("side", envelope.Side));
                cardFields.Add(new KeyValuePair<string, string>("horizon", envelope.SelectedHorizon));
                cardFields.Add(new KeyValuePair<string, string>("route", "USDT_MAKER"));
                cardFields.Add(new KeyValuePair<string, string>("style", "MAKER_POST_ONLY"));
                cardFields.Add(new KeyValuePair<string, string>("entry_limit_price", executableCardHydrated ? envelope.ExactCardEntryLimitPrice : "0"));
                cardFields.Add(new KeyValuePair<string, string>("qty", executableCardHydrated ? envelope.ExactCardQty : "0"));
                cardFields.Add(new KeyValuePair<string, string>("size_usdt", executableCardHydrated ? envelope.ExactCardSizeUsdt : "0"));
                cardFields.Add(new KeyValuePair<string, string>("min_notional", readbackMinNotional));
                cardFields.Add(new KeyValuePair<string, string>("step_size", readbackStepSize));
                cardFields.Add(new KeyValuePair<string, string>("tick_size", readbackTickSize));
                cardFields.Add(new KeyValuePair<string, string>("filter_status", readbackFilterStatus));
                cardFields.Add(new KeyValuePair<string, string>("exchange_filter_status", readbackFilterStatus));
                cardFields.Add(new KeyValuePair<string, string>("filter_source", readbackFilterSource));
                cardFields.Add(new KeyValuePair<string, string>("leverage", envelope.ExactCardLeverage));
                cardFields.Add(new KeyValuePair<string, string>("recommended_leverage", envelope.ExactCardLeverage));
                cardFields.Add(new KeyValuePair<string, string>("ttl_sec", BuildDecisionCardTtlSeconds(envelope.SelectedHorizon).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                cardFields.Add(new KeyValuePair<string, string>("expires_utc", executableCardHydrated ? exactCardExpiresUtc : FirstNonNone(ExtractDecisionTruthValue(card, "expires_utc"), "NONE")));
                cardFields.Add(new KeyValuePair<string, string>("horizon_due_utc", executableCardHydrated ? exactCardHorizonDueUtc : FirstNonNone(ExtractDecisionTruthValue(card, "horizon_due_utc"), "NONE")));
                cardFields.Add(new KeyValuePair<string, string>("card_completeness", executableCardHydrated ? "CARD_COMPLETE" : "CARD_INCOMPLETE_NON_EXECUTABLE"));
                cardFields.Add(new KeyValuePair<string, string>("current_target", envelope.Target));
                cardFields.Add(new KeyValuePair<string, string>("final_blocker", envelope.Blocker));
                cardFields.Add(new KeyValuePair<string, string>("final_next_action", envelope.NextAction));
                cardFields.Add(new KeyValuePair<string, string>("submit_exact_match", envelope.SubmitAllowed ? "PASS" : (executableCardHydrated ? "PENDING_SUBMIT_GATE" : "NOT_EVALUATED_EARLIER_GATE")));
                cardFields.Add(new KeyValuePair<string, string>("submit_unlock", envelope.SubmitAllowed ? "true" : "false"));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck", envelope.OosPassMakerPrecheck));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck_detail", envelope.MakerPrecheckDetail));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck_action", envelope.MakerPrecheckAction));
                cardFields.Add(new KeyValuePair<string, string>("card_exact_match", envelope.OosPassCardExactMatch));
                cardFields.Add(new KeyValuePair<string, string>("card_hydration_status", envelope.CardHydrationStatus));
                cardFields.Add(new KeyValuePair<string, string>("card_hydration_action", envelope.CardHydrationAction));
                cardFields.Add(new KeyValuePair<string, string>("card_exact_match_diff", envelope.CardExactMatchDiff));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_component", envelope.OosPassCostDropComponent));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_action", envelope.OosPassCostDropAction));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_numbers", envelope.OosPassCostDropNumbers));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_reason", envelope.OosPassCostDropReason));
                cardFields.Add(new KeyValuePair<string, string>("cost_blocker", envelope.CostBlocker));
                cardFields.Add(new KeyValuePair<string, string>("cost_component", envelope.CostComponent));
                cardFields.Add(new KeyValuePair<string, string>("expected_move_bps", envelope.ExpectedMoveBps));
                cardFields.Add(new KeyValuePair<string, string>("required_move_bps", envelope.RequiredMoveBps));
                cardFields.Add(new KeyValuePair<string, string>("expected_net_bps", envelope.ExpectedNetBps));
                cardFields.Add(new KeyValuePair<string, string>("mtc", envelope.Mtc));
                cardFields.Add(new KeyValuePair<string, string>("cost_gap_bps", envelope.CostGapBps));
                cardFields.Add(new KeyValuePair<string, string>("blocker", envelope.Blocker));
                cardFields.Add(new KeyValuePair<string, string>("canonical_execution_blocker", envelope.Blocker));
                cardFields.Add(new KeyValuePair<string, string>("canonical_execution_next_action", envelope.NextAction));
                cardFields.Add(new KeyValuePair<string, string>("spread_compression_state", finalSpreadCompressionState));
                cardFields.Add(new KeyValuePair<string, string>("cost_readiness_tier", finalCostReadinessTier));
                cardFields.Add(new KeyValuePair<string, string>("liquidity_first_score", finalLiquidityFirstScore));
                cardFields.Add(new KeyValuePair<string, string>("cost_valid_hunter_action", costValidHunterAction));
                cardFields.Add(new KeyValuePair<string, string>("oos_verdict", envelope.OosVerdict));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_reconciliation", envelope.OosPassReconciliation));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_source", envelope.OosPassSource));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_drop_reason", envelope.OosPassDropReason));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_component", envelope.OosPassCostDropComponent));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_action", envelope.OosPassCostDropAction));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_numbers", envelope.OosPassCostDropNumbers));
                cardFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_reason", envelope.OosPassCostDropReason));
                cardFields.Add(new KeyValuePair<string, string>("entered_edge_race", envelope.OosPassEnteredEdgeRace));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck", envelope.OosPassMakerPrecheck));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck_detail", envelope.MakerPrecheckDetail));
                cardFields.Add(new KeyValuePair<string, string>("maker_precheck_action", envelope.MakerPrecheckAction));
                cardFields.Add(new KeyValuePair<string, string>("card_exact_match", envelope.OosPassCardExactMatch));
                cardFields.Add(new KeyValuePair<string, string>("card_exact_match_diff", envelope.CardExactMatchDiff));
                cardFields.Add(new KeyValuePair<string, string>("card_hydration_status", envelope.CardHydrationStatus));
                cardFields.Add(new KeyValuePair<string, string>("card_hydration_action", envelope.CardHydrationAction));
                cardFields.Add(new KeyValuePair<string, string>("expected_card_entry_limit_price", envelope.ExactCardEntryLimitPrice));
                cardFields.Add(new KeyValuePair<string, string>("expected_card_qty", envelope.ExactCardQty));
                cardFields.Add(new KeyValuePair<string, string>("expected_card_size_usdt", envelope.ExactCardSizeUsdt));
                cardFields.Add(new KeyValuePair<string, string>("expected_card_leverage", envelope.ExactCardLeverage));
                cardFields.Add(new KeyValuePair<string, string>("legal_candidate_race", legalCandidateRace));
                cardFields.Add(new KeyValuePair<string, string>("legal_executable_candidates", legalExecutableCandidates));
                cardFields.Add(new KeyValuePair<string, string>("selected_legal_horizon", selectedLegalHorizon));
                cardFields.Add(new KeyValuePair<string, string>("hot_oos_pending_action", hotOosPendingAction));
                cardFields.Add(new KeyValuePair<string, string>("oos_pending_reason", oosPendingReason));
                cardFields.Add(new KeyValuePair<string, string>("slow_gate", slowGate));
                cardFields.Add(new KeyValuePair<string, string>("terminalization_action", terminalizationAction));
                cardFields.Add(new KeyValuePair<string, string>("cost_blocker", envelope.CostBlocker));
                cardFields.Add(new KeyValuePair<string, string>("cost_component", envelope.CostComponent));
                cardFields.Add(new KeyValuePair<string, string>("dominant_cost_component", envelope.DominantCostComponent));
                cardFields.Add(new KeyValuePair<string, string>("expected_move_bps", envelope.ExpectedMoveBps));
                cardFields.Add(new KeyValuePair<string, string>("required_move_bps", envelope.RequiredMoveBps));
                cardFields.Add(new KeyValuePair<string, string>("expected_net_bps", envelope.ExpectedNetBps));
                cardFields.Add(new KeyValuePair<string, string>("mtc", envelope.Mtc));
                cardFields.Add(new KeyValuePair<string, string>("cost_gap_bps", envelope.CostGapBps));
                cardFields.Add(new KeyValuePair<string, string>("expected_move_gap_bps", envelope.ExpectedMoveGapBps));
                cardFields.Add(new KeyValuePair<string, string>("cost_verdict_reason", envelope.CostVerdictReason));
                cardFields.Add(new KeyValuePair<string, string>("edge_factory_rank", edgeFactoryRank));
                cardFields.Add(new KeyValuePair<string, string>("edge_factory_candidates", edgeFactoryCandidates));
                cardFields.Add(new KeyValuePair<string, string>("topn_horizon_count", topnHorizonCount));
                cardFields.Add(new KeyValuePair<string, string>("fast_decision_sla", fastDecisionSla));
                cardFields.Add(new KeyValuePair<string, string>("terminal_sink_target", terminalSinkTarget));
                cardFields.Add(new KeyValuePair<string, string>("cost_repair_path", envelope.CostRepairPath));
                cardFields.Add(new KeyValuePair<string, string>("cost_source", costSource));
                cardFields.Add(new KeyValuePair<string, string>("scoped_cost_status", envelope.ScopedCostStatus));
                cardFields.Add(new KeyValuePair<string, string>("missing_cost_fields", envelope.MissingCostFields));
                cardFields.Add(new KeyValuePair<string, string>("unit_cost_mismatch_fields", envelope.UnitCostMismatchFields));
                cardFields.Add(new KeyValuePair<string, string>("cost_scope_key", envelope.ScopedCostKey));
                cardFields.Add(new KeyValuePair<string, string>("cost_gross", FirstNonNone(ExtractDecisionTruthValue(card, "cost_gross"), ExtractDelimitedValue(readback, ReadbackKeys.CostGross), "0")));
                cardFields.Add(new KeyValuePair<string, string>("max_cost_gross", FirstNonNone(ExtractDecisionTruthValue(card, "max_cost_gross"), ExtractDelimitedValue(readback, ReadbackKeys.MaxCostGross), "0")));
                cardFields.Add(new KeyValuePair<string, string>("spread_now_bps", envelope.SpreadNowBps));
                cardFields.Add(new KeyValuePair<string, string>("spread_target_bps", envelope.SpreadTargetBps));
                cardFields.Add(new KeyValuePair<string, string>("depth_gap", envelope.DepthGap));
                cardFields.Add(new KeyValuePair<string, string>("selected_horizon", envelope.SelectedHorizon));
                cardFields.Add(new KeyValuePair<string, string>("top2_horizon", envelope.Top2Horizon));
                cardFields.Add(new KeyValuePair<string, string>("promotion_decision", envelope.PromotionDecision));
                cardFields.Add(new KeyValuePair<string, string>("promotion_blocker", envelope.PromotionBlocker));
                cardFields.Add(new KeyValuePair<string, string>("testnet_oos_lane", testnetOosLane));
                cardFields.Add(new KeyValuePair<string, string>("testnet_oos_verdict", testnetOosVerdict));
                cardFields.Add(new KeyValuePair<string, string>("testnet_oos_blocker", testnetOosBlocker));
                cardFields.Add(new KeyValuePair<string, string>("mainnet_oos_requirement", "FULL_OOS_PASS_REQUIRED"));
                cardFields.Add(new KeyValuePair<string, string>("submit_exact_match", envelope.SubmitAllowed ? "PASS" : (executableCardHydrated ? "PENDING_SUBMIT_GATE" : "NOT_EVALUATED_EARLIER_GATE")));
                cardFields.Add(new KeyValuePair<string, string>("size_usdt", executableCardHydrated ? envelope.ExactCardSizeUsdt : "0"));
                cardFields.Add(new KeyValuePair<string, string>("qty", executableCardHydrated ? envelope.ExactCardQty : "0"));
                session.DecisionCardTruth = FrontLoadKeyValues(card, cardFields);
                session.DecisionCardState = envelope.CardState;
                session.ExactBlocker = envelope.Blocker;
                session.ExactNextAction = envelope.NextAction;
                session.PermanentAutonomyBlocker = envelope.Blocker;
                session.PermanentAutonomyNextAction = envelope.NextAction;

                var readbackFields = new List<KeyValuePair<string, string>>();
                readbackFields.Add(new KeyValuePair<string, string>("fast_maker_precheck_state", envelope.OosPassMakerPrecheck));
                readbackFields.Add(new KeyValuePair<string, string>("fast_maker_precheck_blocker", envelope.MakerPrecheckDetail));
                readbackFields.Add(new KeyValuePair<string, string>("final_blocker", envelope.Blocker));
                readbackFields.Add(new KeyValuePair<string, string>("final_next_action", envelope.NextAction));
                readbackFields.Add(new KeyValuePair<string, string>("card_state", envelope.CardState));
                readbackFields.Add(new KeyValuePair<string, string>("decision_card_state", envelope.CardState));
                readbackFields.Add(new KeyValuePair<string, string>("public_blocker", envelope.Blocker));
                readbackFields.Add(new KeyValuePair<string, string>("raw_blocker", envelope.Blocker));
                readbackFields.Add(new KeyValuePair<string, string>("canonical_execution_blocker", envelope.Blocker));
                readbackFields.Add(new KeyValuePair<string, string>("canonical_execution_next_action", envelope.NextAction));
                readbackFields.Add(new KeyValuePair<string, string>("public_next_action", envelope.NextAction));
                readbackFields.Add(new KeyValuePair<string, string>("target_next_action", envelope.NextAction));
                readbackFields.Add(new KeyValuePair<string, string>("target", envelope.Target));
                readbackFields.Add(new KeyValuePair<string, string>("target_class", envelope.SubmitAllowed ? "Fast Maker Pilot" : "Candidate"));
                readbackFields.Add(new KeyValuePair<string, string>("ready_testnet_edge_count", envelope.SubmitAllowed ? "1" : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_edge_count", envelope.SubmitAllowed ? "1" : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("multi_edge_pool_testnet_edges", envelope.SubmitAllowed ? "1" : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("multi_edge_pool_top_testnet_edge", !string.Equals(envelope.Target, "NONE", StringComparison.OrdinalIgnoreCase) ? envelope.Target : "NONE"));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_state", envelope.SubmitAllowed ? "READY" : "NO_EXECUTABLE_TESTNET_EDGE"));
                readbackFields.Add(new KeyValuePair<string, string>("route", "USDT_MAKER"));
                readbackFields.Add(new KeyValuePair<string, string>("style", "MAKER_POST_ONLY"));
                readbackFields.Add(new KeyValuePair<string, string>("entry_limit_price", executableCardHydrated ? envelope.ExactCardEntryLimitPrice : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("qty", executableCardHydrated ? envelope.ExactCardQty : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("size_usdt", executableCardHydrated ? envelope.ExactCardSizeUsdt : "0"));
                readbackFields.Add(new KeyValuePair<string, string>("min_notional", readbackMinNotional));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_min_notional", readbackMinNotional));
                readbackFields.Add(new KeyValuePair<string, string>("step_size", readbackStepSize));
                readbackFields.Add(new KeyValuePair<string, string>("tick_size", readbackTickSize));
                readbackFields.Add(new KeyValuePair<string, string>("filter_status", readbackFilterStatus));
                readbackFields.Add(new KeyValuePair<string, string>("exchange_filter_status", readbackFilterStatus));
                readbackFields.Add(new KeyValuePair<string, string>("filter_source", readbackFilterSource));
                readbackFields.Add(new KeyValuePair<string, string>("one_kernel_filter_hydration", readbackFilterSource));
                readbackFields.Add(new KeyValuePair<string, string>("recommended_leverage", envelope.ExactCardLeverage));
                readbackFields.Add(new KeyValuePair<string, string>("spread_compression_state", finalSpreadCompressionState));
                readbackFields.Add(new KeyValuePair<string, string>("cost_readiness_tier", finalCostReadinessTier));
                readbackFields.Add(new KeyValuePair<string, string>("liquidity_first_score", finalLiquidityFirstScore));
                readbackFields.Add(new KeyValuePair<string, string>("cost_valid_hunter_action", costValidHunterAction));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_component", envelope.OosPassCostDropComponent));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_action", envelope.OosPassCostDropAction));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_numbers", envelope.OosPassCostDropNumbers));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_reason", envelope.OosPassCostDropReason));
                readbackFields.Add(new KeyValuePair<string, string>("maker_precheck_detail", envelope.MakerPrecheckDetail));
                readbackFields.Add(new KeyValuePair<string, string>("maker_precheck_action", envelope.MakerPrecheckAction));
                readbackFields.Add(new KeyValuePair<string, string>("card_exact_match_diff", envelope.CardExactMatchDiff));
                readbackFields.Add(new KeyValuePair<string, string>("card_hydration_status", envelope.CardHydrationStatus));
                readbackFields.Add(new KeyValuePair<string, string>("card_hydration_action", envelope.CardHydrationAction));
                readbackFields.Add(new KeyValuePair<string, string>("expected_card_entry_limit_price", envelope.ExactCardEntryLimitPrice));
                readbackFields.Add(new KeyValuePair<string, string>("expected_card_qty", envelope.ExactCardQty));
                readbackFields.Add(new KeyValuePair<string, string>("expected_card_size_usdt", envelope.ExactCardSizeUsdt));
                readbackFields.Add(new KeyValuePair<string, string>("expected_card_leverage", envelope.ExactCardLeverage));
                readbackFields.Add(new KeyValuePair<string, string>("selected_horizon", envelope.SelectedHorizon));
                readbackFields.Add(new KeyValuePair<string, string>("top2_horizon", envelope.Top2Horizon));
                readbackFields.Add(new KeyValuePair<string, string>("legal_candidate_race", legalCandidateRace));
                readbackFields.Add(new KeyValuePair<string, string>("legal_executable_candidates", legalExecutableCandidates));
                readbackFields.Add(new KeyValuePair<string, string>("selected_legal_horizon", selectedLegalHorizon));
                readbackFields.Add(new KeyValuePair<string, string>("cost_blocker", envelope.CostBlocker));
                readbackFields.Add(new KeyValuePair<string, string>("cost_component", envelope.CostComponent));
                readbackFields.Add(new KeyValuePair<string, string>("dominant_cost_component", envelope.DominantCostComponent));
                readbackFields.Add(new KeyValuePair<string, string>("cost_repair_path", envelope.CostRepairPath));
                readbackFields.Add(new KeyValuePair<string, string>("cost_verdict_reason", envelope.CostVerdictReason));
                readbackFields.Add(new KeyValuePair<string, string>("cost_source", costSource));
                readbackFields.Add(new KeyValuePair<string, string>("scoped_cost_status", envelope.ScopedCostStatus));
                readbackFields.Add(new KeyValuePair<string, string>("missing_cost_fields", envelope.MissingCostFields));
                readbackFields.Add(new KeyValuePair<string, string>("unit_cost_mismatch_fields", envelope.UnitCostMismatchFields));
                readbackFields.Add(new KeyValuePair<string, string>("cost_scope_key", envelope.ScopedCostKey));
                readbackFields.Add(new KeyValuePair<string, string>("expected_move_bps", envelope.ExpectedMoveBps));
                readbackFields.Add(new KeyValuePair<string, string>("required_move_bps", envelope.RequiredMoveBps));
                readbackFields.Add(new KeyValuePair<string, string>("expected_net_bps", envelope.ExpectedNetBps));
                readbackFields.Add(new KeyValuePair<string, string>("cost_gap_bps", envelope.CostGapBps));
                readbackFields.Add(new KeyValuePair<string, string>("spread_now_bps", envelope.SpreadNowBps));
                readbackFields.Add(new KeyValuePair<string, string>("spread_target_bps", envelope.SpreadTargetBps));
                readbackFields.Add(new KeyValuePair<string, string>("depth_gap", envelope.DepthGap));
                readbackFields.Add(new KeyValuePair<string, string>("expected_move_gap_bps", envelope.ExpectedMoveGapBps));
                readbackFields.Add(new KeyValuePair<string, string>("promotion_decision", envelope.PromotionDecision));
                readbackFields.Add(new KeyValuePair<string, string>("promotion_blocker", envelope.PromotionBlocker));
                readbackFields.Add(new KeyValuePair<string, string>("oos_verdict", envelope.OosVerdict));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_reconciliation", envelope.OosPassReconciliation));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_source", envelope.OosPassSource));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pass_drop_reason", envelope.OosPassDropReason));
                readbackFields.Add(new KeyValuePair<string, string>("entered_edge_race", envelope.OosPassEnteredEdgeRace));
                readbackFields.Add(new KeyValuePair<string, string>("maker_precheck", envelope.OosPassMakerPrecheck));
                readbackFields.Add(new KeyValuePair<string, string>("card_exact_match", envelope.OosPassCardExactMatch));
                readbackFields.Add(new KeyValuePair<string, string>("hot_oos_pending_action", hotOosPendingAction));
                readbackFields.Add(new KeyValuePair<string, string>("oos_pending_reason", oosPendingReason));
                readbackFields.Add(new KeyValuePair<string, string>("slow_gate", slowGate));
                readbackFields.Add(new KeyValuePair<string, string>("terminalization_action", terminalizationAction));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_oos_lane", testnetOosLane));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_oos_verdict", testnetOosVerdict));
                readbackFields.Add(new KeyValuePair<string, string>("testnet_oos_blocker", testnetOosBlocker));
                readbackFields.Add(new KeyValuePair<string, string>("mainnet_oos_requirement", "FULL_OOS_PASS_REQUIRED"));
                readbackFields.Add(new KeyValuePair<string, string>("edge_factory_rank", edgeFactoryRank));
                readbackFields.Add(new KeyValuePair<string, string>("edge_factory_candidates", edgeFactoryCandidates));
                readbackFields.Add(new KeyValuePair<string, string>("topn_horizon_count", topnHorizonCount));
                readbackFields.Add(new KeyValuePair<string, string>("fast_decision_sla", fastDecisionSla));
                readbackFields.Add(new KeyValuePair<string, string>("terminal_sink_target", terminalSinkTarget));
                readbackFields.Add(new KeyValuePair<string, string>("move_to_cost_ratio", mtc));
                readbackFields.Add(new KeyValuePair<string, string>("fully_loaded_net", expectedNet));
                session.SurvivorProductReadbackBundle = FrontLoadKeyValues(readback, readbackFields);
                ApplyFinalEnvelopeToSecondaryBoards(session, envelope);
                session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
                ApplyOneKernelCandidateScanCardProjection(session);
            }

            private static string ApplyFinalEnvelopeToBoard(string board, IList<KeyValuePair<string, string>> fields, string card, FinalExecutionTruthEnvelope envelope)
            {
                string safe = FrontLoadKeyValues(FirstNonNone(board, "state=UNKNOWN"), fields);
                string bookStatus = FirstNonNone(ExtractDecisionTruthValue(card, "book_status"), ExtractDecisionTruthValue(card, "book"), "NONE");
                string filterStatus = FirstNonNone(ExtractDecisionTruthValue(card, "filter_status"), ExtractDecisionTruthValue(card, "filter"), "NONE");
                bool canonicalBookReady = bookStatus.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0 || bookStatus.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0;
                bool canonicalFilterReady = filterStatus.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0 || filterStatus.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0;
                bool costBlocked = FirstNonNone(envelope.Blocker, "NONE").IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || FirstNonNone(envelope.CostRepairPath, "NONE").IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0;
                if (costBlocked && (canonicalBookReady || canonicalFilterReady))
                    safe = safe.Replace("BOOK_TICKER_MISSING_FOR_SYMBOL", "CANONICAL_BOOK_FILTER_READY_COST_BLOCKED");
                return safe;
            }

            private static string ApplyFinalEnvelopeToRoleBoard(string board, IList<KeyValuePair<string, string>> fields, string card, FinalExecutionTruthEnvelope envelope, string role)
            {
                var roleFields = new List<KeyValuePair<string, string>>();
                roleFields.Add(new KeyValuePair<string, string>("surface_role", FirstNonNone(role, "FINAL_CONTEXT_SAMPLE")));
                roleFields.Add(new KeyValuePair<string, string>("surface_relation", BuildSurfaceRelation(board, envelope, role)));
                if (fields != null)
                {
                    for (int i = 0; i < fields.Count; i++)
                        roleFields.Add(fields[i]);
                }
                return ApplyFinalEnvelopeToBoard(board, roleFields, card, envelope);
            }

            private static void ApplyFinalEnvelopeToSecondaryBoards(ExecutionSessionState session, FinalExecutionTruthEnvelope envelope)
            {
                if (session == null || envelope == null)
                    return;
                if (string.Equals(FirstNonNone(envelope.Blocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                    return;
                string costValidHunterAction = BuildCostValidHunterAction(envelope.Blocker, envelope.DominantCostComponent, envelope.CostRepairPath, envelope.PromotionBlocker, envelope.NextAction);
                string terminalSinkTarget = BuildFinalTerminalSinkTarget(envelope.Blocker);
                string slowGate = BuildFinalSlowGate(envelope.Blocker);
                string hotOosPendingAction = BuildHotOosPendingAction(envelope.Blocker);
                string oosPendingReason = BuildOosPendingReason(envelope.Blocker, envelope.OosVerdict, envelope.OosPassSource);
                string terminalizationAction = BuildFinalTerminalizationAction(envelope.Blocker);
                var fields = new List<KeyValuePair<string, string>>();
                fields.Add(new KeyValuePair<string, string>("final_blocker", envelope.Blocker));
                fields.Add(new KeyValuePair<string, string>("final_next_action", envelope.NextAction));
                fields.Add(new KeyValuePair<string, string>("current_target", envelope.Target));
                fields.Add(new KeyValuePair<string, string>("symbol", envelope.Symbol));
                fields.Add(new KeyValuePair<string, string>("side", envelope.Side));
                fields.Add(new KeyValuePair<string, string>("horizon", envelope.SelectedHorizon));
                fields.Add(new KeyValuePair<string, string>("current_symbol", envelope.Symbol));
                fields.Add(new KeyValuePair<string, string>("current_side", envelope.Side));
                fields.Add(new KeyValuePair<string, string>("current_horizon", envelope.SelectedHorizon));
                fields.Add(new KeyValuePair<string, string>("blocker", envelope.Blocker));
                fields.Add(new KeyValuePair<string, string>("next_action", envelope.NextAction));
                fields.Add(new KeyValuePair<string, string>("unlock", envelope.NextAction));
                fields.Add(new KeyValuePair<string, string>("horizon_action", envelope.NextAction));
                fields.Add(new KeyValuePair<string, string>("root", envelope.Blocker));
                fields.Add(new KeyValuePair<string, string>("spread_compression_state", BuildFinalSpreadCompressionState(envelope.Blocker, envelope.SpreadNowBps, envelope.SpreadTargetBps, envelope.ExpectedNetBps, envelope.Mtc, envelope.CostGapBps)));
                fields.Add(new KeyValuePair<string, string>("cost_readiness_tier", BuildFinalCostReadinessTier(envelope.Blocker, BuildFinalSpreadCompressionState(envelope.Blocker, envelope.SpreadNowBps, envelope.SpreadTargetBps, envelope.ExpectedNetBps, envelope.Mtc, envelope.CostGapBps), envelope.ExpectedNetBps, envelope.Mtc, envelope.CostGapBps)));
                fields.Add(new KeyValuePair<string, string>("liquidity_first_score", BuildFinalLiquidityFirstScore(envelope.Symbol, envelope.SpreadNowBps, envelope.SpreadTargetBps, envelope.ExpectedNetBps, envelope.Mtc, envelope.CostGapBps)));
                fields.Add(new KeyValuePair<string, string>("cost_valid_hunter_action", costValidHunterAction));
                fields.Add(new KeyValuePair<string, string>("selected_horizon", envelope.SelectedHorizon));
                fields.Add(new KeyValuePair<string, string>("top2_horizon", envelope.Top2Horizon));
                fields.Add(new KeyValuePair<string, string>("promotion_decision", envelope.PromotionDecision));
                fields.Add(new KeyValuePair<string, string>("promotion_blocker", envelope.PromotionBlocker));
                fields.Add(new KeyValuePair<string, string>("oos_verdict", envelope.OosVerdict));
                fields.Add(new KeyValuePair<string, string>("oos_pass_reconciliation", envelope.OosPassReconciliation));
                fields.Add(new KeyValuePair<string, string>("oos_pass_source", envelope.OosPassSource));
                fields.Add(new KeyValuePair<string, string>("oos_pass_drop_reason", envelope.OosPassDropReason));
                fields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_component", envelope.OosPassCostDropComponent));
                fields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_action", envelope.OosPassCostDropAction));
                fields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_numbers", envelope.OosPassCostDropNumbers));
                fields.Add(new KeyValuePair<string, string>("oos_pass_cost_drop_reason", envelope.OosPassCostDropReason));
                fields.Add(new KeyValuePair<string, string>("entered_edge_race", envelope.OosPassEnteredEdgeRace));
                if (IsNoLegalExecutableFinalBlocker(envelope.Blocker))
                {
                    fields.Add(new KeyValuePair<string, string>("legal_candidate_race", "NO_LEGAL_CANDIDATE"));
                    fields.Add(new KeyValuePair<string, string>("legal_executable_candidates", "0"));
                    fields.Add(new KeyValuePair<string, string>("selected_legal_horizon", "NONE"));
                }
                fields.Add(new KeyValuePair<string, string>("hot_oos_pending_action", hotOosPendingAction));
                fields.Add(new KeyValuePair<string, string>("oos_pending_reason", oosPendingReason));
                fields.Add(new KeyValuePair<string, string>("slow_gate", slowGate));
                fields.Add(new KeyValuePair<string, string>("maker_precheck", envelope.OosPassMakerPrecheck));
                fields.Add(new KeyValuePair<string, string>("maker_precheck_detail", envelope.MakerPrecheckDetail));
                fields.Add(new KeyValuePair<string, string>("maker_precheck_action", envelope.MakerPrecheckAction));
                fields.Add(new KeyValuePair<string, string>("card_exact_match", envelope.OosPassCardExactMatch));
                fields.Add(new KeyValuePair<string, string>("card_exact_match_diff", envelope.CardExactMatchDiff));
                fields.Add(new KeyValuePair<string, string>("card_hydration_status", envelope.CardHydrationStatus));
                fields.Add(new KeyValuePair<string, string>("card_hydration_action", envelope.CardHydrationAction));
                fields.Add(new KeyValuePair<string, string>("expected_card_entry_limit_price", envelope.ExactCardEntryLimitPrice));
                fields.Add(new KeyValuePair<string, string>("expected_card_qty", envelope.ExactCardQty));
                fields.Add(new KeyValuePair<string, string>("expected_card_size_usdt", envelope.ExactCardSizeUsdt));
                fields.Add(new KeyValuePair<string, string>("expected_card_leverage", envelope.ExactCardLeverage));
                fields.Add(new KeyValuePair<string, string>("cost_blocker", envelope.CostBlocker));
                fields.Add(new KeyValuePair<string, string>("cost_component", envelope.CostComponent));
                fields.Add(new KeyValuePair<string, string>("dominant_cost_component", envelope.DominantCostComponent));
                fields.Add(new KeyValuePair<string, string>("cost_repair_path", envelope.CostRepairPath));
                fields.Add(new KeyValuePair<string, string>("cost_verdict_reason", envelope.CostVerdictReason));
                fields.Add(new KeyValuePair<string, string>("scoped_cost_status", envelope.ScopedCostStatus));
                fields.Add(new KeyValuePair<string, string>("missing_cost_fields", envelope.MissingCostFields));
                fields.Add(new KeyValuePair<string, string>("unit_cost_mismatch_fields", envelope.UnitCostMismatchFields));
                fields.Add(new KeyValuePair<string, string>("cost_scope_key", envelope.ScopedCostKey));
                fields.Add(new KeyValuePair<string, string>("expected_move_bps", envelope.ExpectedMoveBps));
                fields.Add(new KeyValuePair<string, string>("required_move_bps", envelope.RequiredMoveBps));
                fields.Add(new KeyValuePair<string, string>("expected_net_bps", envelope.ExpectedNetBps));
                fields.Add(new KeyValuePair<string, string>("mtc", envelope.Mtc));
                fields.Add(new KeyValuePair<string, string>("cost_gap_bps", envelope.CostGapBps));
                fields.Add(new KeyValuePair<string, string>("spread_now_bps", envelope.SpreadNowBps));
                fields.Add(new KeyValuePair<string, string>("spread_target_bps", envelope.SpreadTargetBps));
                fields.Add(new KeyValuePair<string, string>("depth_gap", envelope.DepthGap));
                fields.Add(new KeyValuePair<string, string>("expected_move_gap_bps", envelope.ExpectedMoveGapBps));
                fields.Add(new KeyValuePair<string, string>("fast_decision_sla", "TARGET_FINAL_DECISION_LE_60S"));
                fields.Add(new KeyValuePair<string, string>("terminal_sink_target", terminalSinkTarget));
                fields.Add(new KeyValuePair<string, string>("terminalization_action", terminalizationAction));
                fields.Add(new KeyValuePair<string, string>("submit_unlock", envelope.SubmitAllowed ? "true" : "false"));

                session.OosPassMtcProximityBoard = ApplyFinalEnvelopeToBoard(session.OosPassMtcProximityBoard, fields, session.DecisionCardTruth, envelope);
                session.AdaptiveHorizonBoard = ApplyFinalEnvelopeToBoard(session.AdaptiveHorizonBoard, fields, session.DecisionCardTruth, envelope);
                session.EvRankingBoard = ApplyFinalEnvelopeToBoard(session.EvRankingBoard, fields, session.DecisionCardTruth, envelope);
                session.OosNearPassRepairBoard = ApplyFinalEnvelopeToBoard(session.OosNearPassRepairBoard, fields, session.DecisionCardTruth, envelope);
                session.OosNearPassQueue = ApplyFinalEnvelopeToBoard(session.OosNearPassQueue, fields, session.DecisionCardTruth, envelope);
                session.SideCourtExecutionQueue = ApplyFinalEnvelopeToBoard(session.SideCourtExecutionQueue, fields, session.DecisionCardTruth, envelope);
                session.OosPassDryGateBoard = ApplyFinalEnvelopeToBoard(session.OosPassDryGateBoard, fields, session.DecisionCardTruth, envelope);
                session.OosPassCardHydrationBoard = ApplyFinalEnvelopeToBoard(session.OosPassCardHydrationBoard, fields, session.DecisionCardTruth, envelope);
                session.NearLegalCostUnlockBoard = ApplyFinalEnvelopeToBoard(session.NearLegalCostUnlockBoard, fields, session.DecisionCardTruth, envelope);
                session.CostCompressionWatchlist = ApplyFinalEnvelopeToBoard(session.CostCompressionWatchlist, fields, session.DecisionCardTruth, envelope);
                session.MarketRadarBoard = ApplyFinalEnvelopeToRoleBoard(session.MarketRadarBoard, fields, session.DecisionCardTruth, envelope, "MARKET_RADAR_CONTEXT");
                session.LegalSlotDryProofTruth = ApplyFinalEnvelopeToRoleBoard(session.LegalSlotDryProofTruth, fields, session.DecisionCardTruth, envelope, "DRY_PROOF_SAMPLE");
                session.CostForensicTruth = ApplyFinalEnvelopeToRoleBoard(session.CostForensicTruth, fields, session.DecisionCardTruth, envelope, "COST_FORENSIC_SAMPLE");
            }

            private static string BuildFinalCostReadinessTier(string blocker, string spreadState, string expectedNetText, string mtcText, string costGapText)
            {
                string safeBlocker = FirstNonNone(blocker, "NONE");
                string safeSpread = FirstNonNone(spreadState, "UNKNOWN");
                decimal expectedNet = ParseDecimal(FirstNonNone(expectedNetText, "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(mtcText, "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(costGapText, "0"), 0m);
                bool costPass = expectedNet > 0m && mtc >= MinFullyLoadedMoveToCostRatio && costGap <= 0m;
                if (string.Equals(safeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "100";
                if (costPass)
                    return "80";
                if (safeSpread.IndexOf("COMPRESSED_READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "75";
                if (safeSpread.IndexOf("NEAR_TARGET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "65";
                if (safeSpread.IndexOf("REBUILD_SCOPED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "55";
                if (safeSpread.IndexOf("WAIT_SPREAD_COMPRESSION", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "40";
                if (IsExactCostGrossBlocker(safeBlocker)
                    || safeBlocker.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeBlocker.IndexOf("EXPECTED_NET", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeBlocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeBlocker.IndexOf("UNIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "20";
                return "10";
            }

            private static string BuildFinalLiquidityFirstScore(string symbol, string spreadNowText, string spreadTargetText, string expectedNetText, string mtcText, string costGapText)
            {
                decimal spreadNow = ParseDecimal(FirstNonNone(spreadNowText, "0"), 0m);
                decimal spreadTarget = ParseDecimal(FirstNonNone(spreadTargetText, "0"), 0m);
                decimal expectedNet = ParseDecimal(FirstNonNone(expectedNetText, "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(mtcText, "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(costGapText, "0"), 0m);
                decimal score = 0m;
                if (spreadNow > 0m)
                    score += Math.Max(0m, MaxFullyLoadedEntrySpreadBps - Math.Min(MaxFullyLoadedEntrySpreadBps, spreadNow));
                if (spreadNow > 0m && spreadTarget > 0m)
                {
                    decimal ratio = spreadNow / spreadTarget;
                    if (ratio <= 1.0000m)
                        score += 20m;
                    else if (ratio <= 1.2500m)
                        score += 12m;
                    else if (ratio <= 2.0000m)
                        score += 4m;
                }
                if (costGap <= 0m)
                    score += 20m;
                else
                    score -= Math.Min(20m, costGap);
                if (mtc >= MinFullyLoadedMoveToCostRatio)
                    score += 12m;
                else if (mtc > 0m)
                    score += mtc;
                if (expectedNet > 0m)
                    score += Math.Min(20m, expectedNet / 5m);
                if (IsMajorLiquidSymbol(symbol))
                    score += 8m;
                if (symbol != null && symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                    score -= 15m;
                return FormatRuntimeDecimal(Math.Round(score, 4), 4);
            }

            private static string BuildFinalSlowGate(string blocker)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "submit";
                if (safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "oos";
                if (safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("EXPECTED_NET", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("UNIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "cost";
                if (safe.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("CARD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "maker_precheck";
                if (safe.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("SIZE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "book_filter";
                if (safe.IndexOf("POLICY", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "policy";
                return "final_truth";
            }

            private static string BuildFinalSpreadCompressionState(string blocker, string spreadNowText, string spreadTargetText, string expectedNetText, string mtcText, string costGapText)
            {
                string safeBlocker = FirstNonNone(blocker, "NONE");
                decimal spreadNow = ParseDecimal(FirstNonNone(spreadNowText, "0"), 0m);
                decimal spreadTarget = ParseDecimal(FirstNonNone(spreadTargetText, "0"), 0m);
                decimal expectedNet = ParseDecimal(FirstNonNone(expectedNetText, "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(mtcText, "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(costGapText, "0"), 0m);
                bool costPass = expectedNet > 0m && mtc >= MinFullyLoadedMoveToCostRatio && costGap <= 0m;
                if (spreadNow > 0m && spreadTarget > 0m)
                {
                    decimal ratio = spreadNow / spreadTarget;
                    if (ratio <= 1.0000m && costPass)
                        return "SPREAD_COMPRESSED_READY";
                    if (ratio <= 1.0000m)
                        return "SPREAD_COMPRESSED_REBUILD_SCOPED_COST";
                    if (ratio <= 1.2500m)
                        return "SPREAD_NEAR_TARGET_RECHECK_5S";
                    if (ratio <= 2.0000m)
                        return "WAIT_SPREAD_COMPRESSION";
                    if (safeBlocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                        || safeBlocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "SPREAD_WIDE_ROTATE_LOW_SPREAD_SYMBOL";
                    return "SPREAD_NOT_LIMITING";
                }
                if (safeBlocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SPREAD_SCOPE_MISSING";
                return costPass ? "SPREAD_OK" : "SPREAD_NOT_EVALUATED";
            }

            private static string BuildFinalTerminalSinkTarget(string blocker)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "ORDERED_AFTER_EXCHANGE_ACCEPT";
                if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    return "OOS_PASS_OR_HISTORY_CARD_WITHIN_60S";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "OOS_HYDRATE_OR_HISTORY_CARD_WITHIN_60S";
                return "HISTORY_CARD_BLOCKED";
            }

            private static string BuildFinalTerminalizationAction(string blocker)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "RUN_FAST_MAKER_TESTNET_PILOT";
                if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    return "RUN_HOT_OOS_PRIORITY_OR_WRITE_HISTORY_CARD";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "HYDRATE_OOS_ONCE_OR_WRITE_HISTORY_CARD";
                if (safe.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WRITE_TERMINAL_BLOCKED_HISTORY_AND_ROTATE";
                return "WRITE_TERMINAL_BLOCKED_HISTORY";
            }

            private static string BuildHotOosPendingAction(string blocker)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    return "RUN_HOT_OOS_PRIORITY_BATCH";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "HYDRATE_OOS_ONCE_THEN_TERMINAL_HISTORY";
                if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "RUN_SIDE_STABILITY_COURT";
                if (safe.IndexOf("OOS_PASS_EDGE_RACE_DROPPED_BY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "OOS_PASS_RECONCILED_AND_DROPPED_WITH_EXACT_REASON";
                return "NOT_APPLICABLE";
            }

            private static string BuildOosPendingReason(string blocker, string oosVerdict, string oosPassSource)
            {
                string safe = FirstNonNone(blocker, "NONE");
                if (IsOosPassForLegal(oosVerdict))
                    return "OOS_PASS_EVIDENCE_FOUND";
                if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    return string.Equals(FirstNonNone(oosPassSource, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase) ? "NO_ACCEPTED_OOS_PASS_EVIDENCE_FOR_CURRENT_TARGET" : "OOS_PASS_RECONCILIATION_PENDING";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "OOS_DATA_LIMITED_HYDRATE_ONCE_REQUIRED";
                if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "SIDE_STABILITY_COURT_REQUIRED";
                return "NONE";
            }

            private static string BuildSurfaceRelation(string board, FinalExecutionTruthEnvelope envelope, string role)
            {
                string safe = SafeText(board, string.Empty);
                string boardSymbol = FirstNonNone(
                    ExtractDelimitedValue(safe, "symbol"),
                    ExtractDelimitedValue(safe, "s"),
                    ExtractCandidateKeyPart(FirstNonNone(ExtractDelimitedValue(safe, "top"), ExtractDelimitedValue(safe, "best"), ExtractDelimitedValue(safe, "target"), "NONE"), 0),
                    "NONE");
                string currentSymbol = FirstNonNone(envelope == null ? null : envelope.Symbol, "NONE");
                if (string.Equals(boardSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(currentSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(boardSymbol, currentSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    if (FirstNonNone(role, "NONE").IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "CURRENT_TARGET_COST";
                    if (FirstNonNone(role, "NONE").IndexOf("DRY", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "CURRENT_TARGET_DRY_PROOF";
                    return "CURRENT_TARGET_CONTEXT";
                }
                if (FirstNonNone(role, "NONE").IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "BEST_REPAIR_COST_SAMPLE_NOT_CURRENT_TARGET";
                if (FirstNonNone(role, "NONE").IndexOf("DRY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "STALE_DRY_SAMPLE_NOT_CURRENT_TARGET";
                return "RADAR_SAMPLE_NOT_CURRENT_TARGET";
            }

            private static string FrontLoadKeyValues(string bundle, IList<KeyValuePair<string, string>> fields)
            {
                string safeBundle = SafeText(bundle, string.Empty);
                if (fields == null || fields.Count <= 0)
                    return safeBundle;
                string delimiter = safeBundle.IndexOf("~", StringComparison.Ordinal) >= 0
                    ? "~"
                    : (safeBundle.StartsWith("engine=", StringComparison.OrdinalIgnoreCase) && safeBundle.IndexOf(";", StringComparison.Ordinal) >= 0 ? ";" : (safeBundle.IndexOf("|", StringComparison.Ordinal) >= 0 ? "|" : ";"));
                string separator = string.Equals(delimiter, "~", StringComparison.Ordinal) ? ":" : "=";
                var output = new List<string>();
                for (int i = 0; i < fields.Count; i++)
                {
                    string key = fields[i].Key;
                    if (string.IsNullOrWhiteSpace(key))
                        continue;
                    string value = StripSessionCompactionMarker(SafeText(fields[i].Value, "NONE").Replace("\r", " ").Replace("\n", " "));
                    value = value.Replace(delimiter, "_");
                    if (string.Equals(delimiter, "~", StringComparison.Ordinal))
                        value = value.Replace("|", "_").Replace(";", "_");
                    else
                        value = value.Replace(";", "_").Replace("~", "_");
                    output.Add(key + separator + value);
                }
                string[] parts = safeBundle.Split(new[] { delimiter }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (part.Length <= 0)
                        continue;
                    if (IsCriticalPrefixKey(part, separator, fields))
                        continue;
                    output.Add(part);
                }
                return string.Join(delimiter, output.ToArray());
            }

            private static bool IsCriticalPrefixKey(string part, string separator, IList<KeyValuePair<string, string>> fields)
            {
                if (fields == null)
                    return false;
                for (int i = 0; i < fields.Count; i++)
                {
                    string key = fields[i].Key;
                    if (!string.IsNullOrWhiteSpace(key) && part.StartsWith(key + separator, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }

            private static string BuildDecisionCardExactMatchDiff(ExecutionSessionState session, string symbol, string side, string horizon, decimal price, decimal qty, int leverage)
            {
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "NO_CARD";
                var diff = new List<string>();
                string expectedSymbol = SafeText(symbol, "NONE");
                string expectedSide = NormalizeDecisionSide(SafeText(side, "NO_TRADE"));
                string expectedHorizon = NormalizeDecisionHorizon(SafeText(horizon, "NONE"));
                string cardState = FirstNonNone(ExtractDecisionTruthValue(card, "state"), "NONE");
                if (!string.Equals(cardState, "EXECUTABLE_TESTNET_MAKER_READY", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(cardState, "READY_TO_SUBMIT", StringComparison.OrdinalIgnoreCase))
                    diff.Add("STATE=" + SafeRuntimeToken(cardState));
                if (!string.Equals(ExtractDecisionTruthValue(card, "symbol"), expectedSymbol, StringComparison.OrdinalIgnoreCase))
                    diff.Add("SYMBOL=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "symbol")) + "!=" + SafeRuntimeToken(expectedSymbol));
                if (!string.Equals(NormalizeDecisionSide(ExtractDecisionTruthValue(card, "side")), expectedSide, StringComparison.OrdinalIgnoreCase))
                    diff.Add("SIDE=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "side")) + "!=" + SafeRuntimeToken(expectedSide));
                if (!string.Equals(NormalizeDecisionHorizon(ExtractDecisionTruthValue(card, "horizon")), expectedHorizon, StringComparison.OrdinalIgnoreCase))
                    diff.Add("HORIZON=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "horizon")) + "!=" + SafeRuntimeToken(expectedHorizon));
                if (!string.Equals(ExtractDecisionTruthValue(card, "route"), "USDT_MAKER", StringComparison.OrdinalIgnoreCase))
                    diff.Add("ROUTE=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "route")));
                if (!string.Equals(ExtractDecisionTruthValue(card, "card_completeness"), "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase))
                    diff.Add("COMPLETENESS=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "card_completeness")));
                if (!string.Equals(NormalizeDecisionSide(ExtractDecisionTruthValue(card, "executable_side")), expectedSide, StringComparison.OrdinalIgnoreCase))
                    diff.Add("EXECUTABLE_SIDE=" + SafeRuntimeToken(ExtractDecisionTruthValue(card, "executable_side")) + "!=" + SafeRuntimeToken(expectedSide));
                decimal cardPrice = ParseDecimal(ExtractDecisionTruthValue(card, "entry_limit_price"), 0m);
                decimal cardQty = ParseDecimal(ExtractDecisionTruthValue(card, "qty"), 0m);
                decimal cardLev = ParseDecimal(ExtractDecisionTruthValue(card, "recommended_leverage"), 0m);
                if (price <= 0m)
                    diff.Add("EXPECTED_PRICE_MISSING");
                else if (cardPrice <= 0m)
                    diff.Add("CARD_PRICE_MISSING");
                else if (Math.Abs(cardPrice - price) > 0.00000001m)
                    diff.Add("PRICE=" + cardPrice.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "!=" + price.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                if (qty <= 0m)
                    diff.Add("EXPECTED_QTY_MISSING");
                else if (cardQty <= 0m)
                    diff.Add("CARD_QTY_MISSING");
                else if (Math.Abs(cardQty - qty) > 0.00000001m)
                    diff.Add("QTY=" + cardQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "!=" + qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                if (leverage <= 0)
                    diff.Add("EXPECTED_LEVERAGE_MISSING");
                else if ((int)cardLev != leverage)
                    diff.Add("LEVERAGE=" + ((int)cardLev).ToString(System.Globalization.CultureInfo.InvariantCulture) + "!=" + leverage.ToString(System.Globalization.CultureInfo.InvariantCulture));
                DateTime expiresUtc;
                if (!DateTime.TryParse(ExtractDecisionTruthValue(card, "expires_utc"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out expiresUtc))
                    diff.Add("EXPIRES_UTC_MISSING");
                else if (DateTime.UtcNow > expiresUtc.ToUniversalTime())
                    diff.Add("CARD_EXPIRED");
                if (diff.Count == 0)
                    return "PASS";
                return CompactTruthToken(string.Join(",", diff.ToArray()), 220);
            }
        }
    }
}
