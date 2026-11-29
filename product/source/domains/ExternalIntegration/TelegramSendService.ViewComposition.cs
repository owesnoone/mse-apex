using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Apex.Contracts;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Platform.Serialization;

namespace Apex.Domains.ExternalIntegration
{
    /// <summary>
    /// Real Telegram send service. Loads credentials from canonical secrets,
    /// sends real HTTP messages to the Telegram Bot API, enforces anti-spam
    /// throttling, provides delivery tracking, and never leaks secrets.
    /// </summary>
    public sealed partial class TelegramSendService
    {
        private static string BuildSnapshotConsistencyVerdict(long sourceAgeSec, long AgeSec, long telegramCacheAgeSec, long executionSessionFileAgeSec)
        {
            if (executionSessionFileAgeSec > 300L)
                return "EXECUTION_SESSION_STALE";
            if (sourceAgeSec > 300L)
                return "RUNTIME_SOURCE_STALE";
            if (AgeSec > 300L)
                return "SNAPSHOT_STALE";
            if (telegramCacheAgeSec > 90L)
                return "TELEGRAM_CACHE_STALE";
            if (Math.Abs(sourceAgeSec - AgeSec) > 90L)
                return "COMMAND_MIXED_SNAPSHOT";
            return "SNAPSHOT_SYNC_OK";
        }

        private static string BuildTelegramStableHash(string value)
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






        private static string ShortUtc(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return "UNKNOWN";
            DateTime dt;
            if (DateTime.TryParse(value, out dt))
                return dt.ToUniversalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            return value.Length > 8 ? value.Substring(0, 8) : value;
        }






        private static string BuildMeasuredTradeSetupLine(ExecutionSessionState session, string canonicalTradeSetup, string canonicalTradeSide, string canonicalTradeHorizon)
        {
            if (session == null)
                return "NONE";
            string side = SafeField(canonicalTradeSide);
            if (!string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) && !string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string setup = SafeField(canonicalTradeSetup);
            string symbol = ExtractFirstToken(setup);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                symbol = SafeField(session.OwnerSymbol);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string horizon = SafeField(canonicalTradeHorizon);
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = ExtractThirdToken(setup);
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = "HORIZON_UNKNOWN";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string final = MeasuredAction(session);
            string prefix = (string.Equals(MeasuredGrade(session), "0_KILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(final, "KILL_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase)) ? "REJECTED_SETUP " : string.Empty;
            return SafeField(prefix + symbol + " " + side + " " + horizon
                + " EQ10=" + session.EdgeQuality10Score.ToString("F2", inv)
                + " grade=" + MeasuredGrade(session)
                + " gate=" + session.GateVectorPassingCount.ToString(inv) + "/9"
                + " weakest=" + MeasuredWeakestGate(session)
                + " action=" + final
                + (prefix.Length > 0 ? " FINAL=" + final : string.Empty));
        }



        private static string BuildMeasuredTradeProofLine(ExecutionSessionState session)
        {
            if (session == null)
                return "NO_CANDIDATE gap=0 action=HOLD_CAPITAL_PROTECTION";
            string weakest = MeasuredWeakestGate(session);
            return SafeField(weakest + " gap=" + ExtractGateGap(session.GateVector, weakest) + " action=" + MeasuredAction(session));
        }

        private static string BuildFirstTradeV5Summary(ExecutionSessionState session)
        {
            if (session == null)
                return "FirstTrade V5 active=0 rejected=0 killed=0 integrity=NO_SESSION first=NONE reject=NO_EVALUATIONS";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return SafeField("FirstTrade V5 active=" + session.FirstTradeV5ActiveCount.ToString(inv)
                + " rejected=" + session.FirstTradeV5RejectedCount.ToString(inv)
                + " killed=" + session.FirstTradeV5KilledCount.ToString(inv)
                + " integrity=" + SafeField(session.FirstTradeV5BoardIntegrityVerdict)
                + " reason=" + SafeField(session.FirstTradeV5EmptyReason)
                + " closest=" + SafeField(session.FirstTradeV5ClosestRejectedCandidate)
                + " gap=" + session.FirstTradeV5ClosestRejectedGap.ToString("F4", inv)
                + " action=" + SafeField(session.FirstTradeV5ClosestRescueAction));
        }



        private static string BuildBnbTelegramLine(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            string longVerdict = ExtractDelimitedValue(session.BnbusdtLongCourt, "final_verdict");
            string shortVerdict = ExtractDelimitedValue(session.BnbusdtShortCourt, "final_verdict");
            string delta = ExtractDelimitedValue(session.BnbusdtRescueDelta, "gap_delta");
            string verdict = SafeField(session.BnbusdtFirstTradePromotionVerdict);
            if (string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase))
                verdict = ExtractDelimitedValue(session.BnbusdtBothSidesSurgery, "verdict");
            // Pass 3: BNB SHORT deep court verdict and rescue delta
            string shortDeepVerdict = SafeField(session.BnbusdtShortPromotionVerdict);
            string shortRescueDelta = ExtractDelimitedValue(session.BnbusdtShortRescueDelta, "gap_delta");
            if (string.Equals(shortDeepVerdict, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(shortDeepVerdict, "candidate=NONE", StringComparison.OrdinalIgnoreCase))
                shortDeepVerdict = shortVerdict;
            string effectiveDelta = string.Equals(shortRescueDelta, "NONE", StringComparison.OrdinalIgnoreCase)
                ? delta : shortRescueDelta;
            // BNBUSDT SHORT OOS/WF rescue result: ladder_after and gap_delta from combined rescue
            string ooswfLadderAfter = ExtractDelimitedValue(session.BnbusdtShortOosWfRescueResult, "ladder_after");
            string ooswfGapDelta = ExtractDelimitedValue(session.BnbusdtShortOosWfRescueResult, "gap_delta");
            string ooswfVerdict = ExtractDelimitedValue(session.BnbusdtShortOosWfRescueResult, "verdict");
            if (!string.Equals(ooswfVerdict, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ooswfVerdict, "NO_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                shortDeepVerdict = ooswfVerdict;
            if (!string.Equals(ooswfGapDelta, "NONE", StringComparison.OrdinalIgnoreCase))
                effectiveDelta = ooswfGapDelta;
            return SafeField("L=" + SafeField(longVerdict)
                + " S=" + SafeField(shortDeepVerdict)
                + " d=" + SafeField(effectiveDelta)
                + " la=" + SafeField(ooswfLadderAfter)
                + " v=" + SafeField(verdict));
        }


        private static string BuildCompactFirstTradeV5Candidate(string topList, ExecutionSessionState session)
        {
            if (!string.IsNullOrWhiteSpace(topList)
                && !string.Equals(topList, "NONE", StringComparison.OrdinalIgnoreCase)
                && topList.IndexOf("board=EMPTY", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string compact = BuildCompactQualityCandidate(topList, true);
                if (compact.IndexOf("DIAG_UNSCORED", StringComparison.OrdinalIgnoreCase) < 0
                    && compact.IndexOf("UNMEASURED", StringComparison.OrdinalIgnoreCase) < 0
                    && compact.IndexOf("HOLD_DIAGNOSTIC", StringComparison.OrdinalIgnoreCase) < 0)
                    return compact;
                return BuildMeasuredFirstTradeV5Candidate(topList, session);
            }
            if (session == null)
                return "first=NONE reason=NO_EVALUATIONS closest=NONE";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return SafeField("first=NONE reason=" + SafeField(session.FirstTradeV5EmptyReason)
                + " closest=" + SafeField(session.FirstTradeV5ClosestRejectedCandidate)
                + " gap=" + session.FirstTradeV5ClosestRejectedGap.ToString("F4", inv)
                + " action=" + SafeField(session.FirstTradeV5ClosestRescueAction));
        }

        private static string BuildMeasuredFirstTradeV5Candidate(string topList, ExecutionSessionState session)
        {
            string first = FirstBoardRowForTelegram(topList);
            string symbol = ExtractBundleValue(first, "symbol");
            string side = ExtractBundleValue(first, "side");
            string horizon = ExtractBundleValue(first, "horizon");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string sourceRowId = ExtractBundleValue(first, "source_row_id");
                string[] parts = sourceRowId.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3)
                {
                    symbol = parts[0];
                    if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                        side = parts[1];
                    if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                        horizon = parts[2];
                }
            }
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return "first=NONE reason=NO_CANDIDATE_PASSES_MIN_FIRST_TRADE_FILTER";
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = "SIDE_UNKNOWN";
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = "HORIZON_UNKNOWN";
            string eq = ExtractBundleValue(first, "edge_quality_score_v5");
            if (IsForbiddenMeasuredToken(eq))
                eq = session == null ? "0.00" : session.EdgeQualityScoreV5.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            string owner = ExtractBundleValue(first, "edge_quality_10_weakest_gate");
            if (IsForbiddenMeasuredToken(owner))
                owner = MeasuredWeakestGate(session);
            string gap = ExtractBundleValue(first, "gate_vector_passing_count");
            if (!string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = gap + "/9_gates";
            if (IsForbiddenMeasuredToken(gap))
                gap = ExtractGateGap(session == null ? string.Empty : session.GateVector, owner);
            string action = ExtractBundleValue(first, "edge_quality_10_exact_next_action");
            if (IsForbiddenMeasuredToken(action))
                action = MeasuredAction(session);
            return SafeField("First " + symbol + " " + side + " " + horizon + " eq=" + eq + " gap=" + owner + ":" + gap + " action=" + action);
        }

        private static string FirstBoardRowForTelegram(string topList)
        {
            if (string.IsNullOrWhiteSpace(topList))
                return string.Empty;
            string first = topList;
            int split = first.IndexOf('~');
            if (split > 0)
                first = first.Substring(0, split);
            return first.Replace(",", "|");
        }

        private static string MeasuredGrade(ExecutionSessionState session)
        {
            string grade = session == null ? "0_KILL" : SafeField(session.EdgeQuality10Grade);
            if (IsForbiddenMeasuredToken(grade))
                return "0_KILL";
            return grade;
        }

        private static string MeasuredWeakestGate(ExecutionSessionState session)
        {
            string gate = session == null ? "NO_CANDIDATE" : SafeField(session.EdgeQuality10WeakestGate);
            if (IsForbiddenMeasuredToken(gate))
                return "NO_CANDIDATE";
            return gate;
        }

        private static string MeasuredAction(ExecutionSessionState session)
        {
            string action = session == null ? "HOLD_CAPITAL_PROTECTION" : SafeField(session.EdgeQuality10ExactNextAction);
            if (IsForbiddenMeasuredToken(action))
                action = session == null ? "HOLD_CAPITAL_PROTECTION" : SafeField(session.LadderRescueAction);
            if (IsForbiddenMeasuredToken(action))
                return "HOLD_CAPITAL_PROTECTION";
            return action;
        }

        private static bool IsForbiddenMeasuredToken(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "DIAG_UNSCORED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "UNMEASURED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "HOLD_DIAGNOSTIC", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractFirstToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0] : "NONE";
        }

        private static string ExtractThirdToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string[] parts = value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 2 ? parts[2] : "NONE";
        }

        private static string ExtractGateGap(string gateVector, string weakest)
        {
            string key = "confidence_gap";
            if (!string.IsNullOrWhiteSpace(weakest))
            {
                if (weakest.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0) key = "oos_gap";
                else if (weakest.IndexOf("WF", StringComparison.OrdinalIgnoreCase) >= 0 || weakest.IndexOf("WALK", StringComparison.OrdinalIgnoreCase) >= 0) key = "wf_gap";
                else if (weakest.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0) key = "side_gap";
                else if (weakest.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0) key = "cost_gap";
                else if (weakest.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0) key = "decay_gap";
                else if (weakest.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0) key = "symbol_gap";
                else if (weakest.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0) key = "entry_gap";
                else if (weakest.IndexOf("CAPITAL", StringComparison.OrdinalIgnoreCase) >= 0) key = "capital_gap";
            }
            string value = ExtractDelimitedValue(gateVector, key);
            return string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase) ? "0" : value;
        }





        private static string ExtractDelimitedValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string[] parts = text.Split(new[] { ';', '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    return part.Substring(key.Length + 1).Trim();
            }
            return "NONE";
        }

        private static string BuildCompactQualityCandidate(string topList, bool firstTradeBoard)
        {
            if (string.IsNullOrWhiteSpace(topList) || string.Equals(topList, "NONE", StringComparison.OrdinalIgnoreCase))
                return firstTradeBoard ? "first=NONE reason=NO_CANDIDATE_PASSES_MIN_FIRST_TRADE_FILTER" : "NONE";
            if (topList.IndexOf("board=EMPTY", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string emptyReason = ExtractBundleValue(topList, "reason");
                if (string.Equals(emptyReason, "NONE", StringComparison.OrdinalIgnoreCase))
                    emptyReason = "NO_CANDIDATE_PASSES_MIN_FIRST_TRADE_FILTER";
                return firstTradeBoard ? "first=NONE reason=" + SafeField(emptyReason) : "NONE";
            }
            string first = topList;
            int split = first.IndexOf('~');
            if (split > 0)
                first = first.Substring(0, split);
            first = first.Replace(",", "|");
            string symbol = ExtractBundleValue(first, "symbol");
            string side = ExtractBundleValue(first, "side");
            string horizon = ExtractBundleValue(first, "horizon");
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = ExtractBundleValue(first, "best_horizon");
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = ExtractBundleValue(first, "best_side");
            string eq = ExtractBundleValue(first, "edge_quality_score_v5");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "edge_quality_10_grade");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "edge_quality_10_score");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "edge_quality_score_v4");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "edge_quality_score_v3");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "edge_quality_score_v2");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = ExtractBundleValue(first, "probability_hint");
            if (string.Equals(eq, "NONE", StringComparison.OrdinalIgnoreCase))
                eq = "DIAG_UNSCORED";
            string gap = ExtractBundleValue(first, "gate_vector_passing_count");
            if (!string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = gap + "/9_gates";
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = ExtractBundleValue(first, "first_trade_v5_closest_rejected_gap");
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = ExtractBundleValue(first, "gap_to_");
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = ExtractBundleValue(first, "gap_to_score");
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = ExtractBundleValue(first, "gap_to_survivor");
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = ExtractBundleValue(first, "total_gap_to_pass");
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = "UNMEASURED";
            string owner = ExtractBundleValue(first, "edge_quality_10_weakest_gate");
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                owner = ExtractBundleValue(first, "gap_to_owner");
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                owner = ExtractBundleValue(first, "weakest_gate");
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                owner = ExtractBundleValue(first, "rescue_owner");
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                owner = "BLOCKER";
            string action = ExtractBundleValue(first, "edge_quality_10_exact_next_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "ladder_rescue_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "best_rescue_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "exact_next_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "capital_admission_next_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "next_rescue_action");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = ExtractBundleValue(first, "rescue_verdict");
            if (string.Equals(action, "NONE", StringComparison.OrdinalIgnoreCase))
                action = "HOLD_DIAGNOSTIC";
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string sourceRowId = ExtractBundleValue(first, "source_row_id");
                if (!string.Equals(sourceRowId, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = sourceRowId.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3)
                    {
                        symbol = parts[0];
                        if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                            side = parts[1];
                        if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                            horizon = parts[2];
                    }
                    else
                    {
                        symbol = sourceRowId;
                    }
                }
            }
            string prefix = firstTradeBoard ? "First " : string.Empty;
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return firstTradeBoard ? "first=NONE reason=NO_CANDIDATE_PASSES_MIN_FIRST_TRADE_FILTER" : "NONE";
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = "SIDE_UNKNOWN";
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = "HORIZON_UNKNOWN";
            string compactGap = string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase) ? gap : owner + ":" + gap;
            return SafeField(prefix + symbol + " " + side + " " + horizon + " eq=" + eq + " gap=" + compactGap + " action=" + action);
        }





        private static string SafeField(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "NONE";
            text = text.Replace("\r", " ").Replace("\n", " ").Replace("|", "/").Trim();
            return text.Length > 140 ? text.Substring(0, 140) : text;
        }

        private static string FirstNonNone(params string[] values)
        {
            if (values == null)
                return "NONE";
            for (int i = 0; i < values.Length; i++)
            {
                string value = SafeField(values[i]);
                if (!string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "0", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "0.0000", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "0.00000000", StringComparison.OrdinalIgnoreCase))
                    return value;
            }
            return "NONE";
        }

        private static decimal FirstNonZeroTelegramDecimal(params decimal[] values)
        {
            if (values == null)
                return 0m;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0m)
                    return values[i];
            }
            return 0m;
        }

        private static bool IsTelegramPriceClearlyDifferentSymbol(decimal candidate, decimal reference)
        {
            if (candidate <= 0m || reference <= 0m)
                return false;
            return candidate > reference * 20m || reference > candidate * 20m;
        }

        private static void SanitizeOperatorSnapshot(TelegramCommandSnapshot snapshot)
        {
            if (snapshot == null)
                return;
            snapshot.StatusReply = SanitizeOperatorReply(snapshot.StatusReply);
            snapshot.ProofReply = SanitizeOperatorReply(snapshot.ProofReply);
            snapshot.TierReply = SanitizeOperatorReply(snapshot.TierReply);
            snapshot.EdgeReply = SanitizeOperatorReply(snapshot.EdgeReply);
            snapshot.WorkersReply = SanitizeOperatorReply(snapshot.WorkersReply);
            snapshot.EventsReply = SanitizeOperatorReply(snapshot.EventsReply);
            snapshot.RouterReply = SanitizeOperatorReply(snapshot.RouterReply);
            snapshot.HealthReply = SanitizeOperatorReply(snapshot.HealthReply);
            snapshot.RegimeReply = SanitizeOperatorReply(snapshot.RegimeReply);
            snapshot.FactoryReply = SanitizeOperatorReply(snapshot.FactoryReply);
            snapshot.ShadowReply = SanitizeOperatorReply(snapshot.ShadowReply);
            snapshot.QualityReply = SanitizeOperatorReply(snapshot.QualityReply);
            snapshot.WatchReplyPage1 = SanitizeOperatorReply(snapshot.WatchReplyPage1);
            snapshot.WatchReplyPage2 = SanitizeOperatorReply(snapshot.WatchReplyPage2);
            snapshot.AllReply = SanitizeOperatorReply(snapshot.AllReply);
            snapshot.StrongReply = SanitizeOperatorReply(snapshot.StrongReply);
            snapshot.HistoryReply = SanitizeOperatorReply(snapshot.HistoryReply);
            snapshot.HorizonReply = SanitizeOperatorReply(snapshot.HorizonReply);
            snapshot.SetupReply = SanitizeOperatorReply(snapshot.SetupReply);
            snapshot.SidesReply = SanitizeOperatorReply(snapshot.SidesReply);
            snapshot.ValidationReply = SanitizeOperatorReply(snapshot.ValidationReply);
            snapshot.DistortionReply = SanitizeOperatorReply(snapshot.DistortionReply);
            snapshot.OpsReply = SanitizeOperatorReply(snapshot.OpsReply);
            snapshot.TradeReply = SanitizeOperatorReply(snapshot.TradeReply);
            snapshot.PortfolioReply = SanitizeOperatorReply(snapshot.PortfolioReply);
            snapshot.RiskReply = SanitizeOperatorReply(snapshot.RiskReply);
            snapshot.MainnetReply = SanitizeOperatorReply(snapshot.MainnetReply);
        }

        private static void ApplyOpenProofOperatorSnapshot(TelegramCommandSnapshot snapshot, ExecutionSessionState session, int runningServices, string mainnetState)
        {
            if (snapshot == null)
                return;
            if (HasTelegramExchangeOpenPositions(session))
            {
                string positionsLine = BuildTelegramExchangePositionsLine(session);
                snapshot.StatusReply = BuildTelegramExchangePositionBlockReply("COMMAND_DISABLED", session, positionsLine);
                snapshot.TradeReply = BuildTelegramExchangePositionBlockReply("COMMAND_DISABLED", session, positionsLine);
                snapshot.EdgeReply = BuildTelegramExchangePositionBlockReply("COMMAND_DISABLED", session, positionsLine);
                TelegramViewComposer.RetireLegacySnapshot(snapshot);
                return;
            }
            if (!HasTelegramOpenProof(session))
                return;
            string target = BuildTelegramProofTarget(session, "NONE");
            string orderId = session.TradeProofOpenOrderId > 0L
                ? session.TradeProofOpenOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : (session.BuyOrderId > 0L ? session.BuyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NONE");
            bool pendingByState = string.Equals(SafeField(session.SessionStatus), "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(session.ProofHydrationState), "OPEN_ORDER_RECONCILED_TO_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(session.ExitLifecycleState), "ENTRY_ORDER_PENDING", StringComparison.OrdinalIgnoreCase);
            decimal displayOrderPrice = FirstNonZeroTelegramDecimal(session.TradeProofEntryFillPrice, session.EntryLimitPrice, session.ExchangeFillPrice);
            decimal displayMarkPrice = session.ExchangeMarkPrice;
            if (pendingByState && displayOrderPrice > 0m && IsTelegramPriceClearlyDifferentSymbol(displayMarkPrice, displayOrderPrice))
                displayMarkPrice = 0m;
            string qty = pendingByState && session.TradeProofFilledQuantity <= 0m && session.ExchangeFilledQty <= 0m
                ? "PENDING"
                : FirstNonNone(session.TradeProofFilledQuantity.ToString("F8", System.Globalization.CultureInfo.InvariantCulture), session.ExchangeFilledQty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture), "0");
            string fill = displayOrderPrice > 0m
                ? displayOrderPrice.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                : "NONE";
            string mark = pendingByState && displayMarkPrice <= 0m
                ? "PENDING"
                : (displayMarkPrice > 0m ? displayMarkPrice.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "NONE");
            string net = BuildTelegramProofNetDisplay(session, "submit=NONE current=NONE");
            string entry = SafeField(FirstNonNone(session.FillQualityVerdict, "ENTRY_QUALITY_NOT_PROVEN"));
            int activeProofCount = session.ActiveProofCount;
            bool exclusiveKnownOrderOrProof = pendingByState
                || session.ExchangeOpenOrderCount > 0
                || session.ExchangeOpenPositionCount > 0
                || activeProofCount > 0;
            int displayCapacity = exclusiveKnownOrderOrProof ? 0 : session.ParallelProofCapacityRemaining;
            int configuredSlots = 3;
            int latentCapacity = Math.Max(0, configuredSlots - Math.Max(0, activeProofCount));
            string activeProofs = activeProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string capacity = displayCapacity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string latent = latentCapacity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string capBlocker = SafeField(FirstNonNone(session.ParallelProofBlocker, "NONE"));
            string mainnet = SafeTelegramState(mainnetState, "LOCKED_NO_PROOF");
            string monitor = SafeField(FirstNonNone(session.ProofMonitorState, "PROOF_MONITOR_FAST_LANE_ACTIVE"));
            string monitorOwner = SafeField(FirstNonNone(session.ProofMonitorOwner, "NONE"));
            string queryHealth = SafeField(FirstNonNone(session.ProofMonitorQueryHealth, "PROOF_MONITOR_QUERY_OK"));
            string lifecycleHealth = SafeField(FirstNonNone(session.ProofLifecycleHealth, "PROOF_LIFECYCLE_OK"));
            string sellClass = SafeField(FirstNonNone(session.SellOrderClassification, "NONE"));
            string openRecon = SafeField(FirstNonNone(session.OpenOrderReconciliationState, "NO_OPEN_ORDER"));
            string hydration = SafeField(FirstNonNone(session.ProofHydrationState, "PROOF_RUNNING_WITH_REAL_FILL"));
            string exitLifecycle = SafeField(FirstNonNone(session.ExitLifecycleState, "POSITION_MONITORING"));
            string autonomy = SafeField(FirstNonNone(session.PermanentAutonomyState, "PERMANENT_AUTONOMY_RUNNING"));
            string autonomyBlocker = SafeField(FirstNonNone(session.PermanentAutonomyBlocker, session.ExitRepairBlocker, "NONE"));
            string autonomyNext = SafeField(FirstNonNone(session.PermanentAutonomyNextAction, "MONITOR_OPEN_POSITION"));
            string activeExitStatus = SafeField(FirstNonNone(session.ActiveExitOrderStatus, "NONE"));
            string repairBlocker = SafeField(FirstNonNone(session.ExitRepairBlocker, "NONE"));
            bool monitorBlocked = string.Equals(monitor, "PROOF_MONITOR_QUERY_FAILED", StringComparison.OrdinalIgnoreCase);
            bool staleExit = string.Equals(exitLifecycle, "EXIT_ORDER_STALE_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase);
            bool readyToEvaluate = !monitorBlocked
                && !staleExit
                && (string.Equals(SafeField(session.ExchangeReconciliationState), "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(session.ProofHydrationState), "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(session.SessionStatus), "CLOSED", StringComparison.OrdinalIgnoreCase));
            bool entryPending = pendingByState;
            string proofStateText = entryPending
                ? "ENTRY_ORDER_PENDING/MAKER_POST_ONLY_WAITING_FILL"
                : (readyToEvaluate ? "FILLED/POSITION_CLOSED/PROOF_READY_TO_EVALUATE" : (monitorBlocked ? "FILLED/PROOF_MONITOR_BLOCKED" : "FILLED/POSITION_OPEN/PROOF_RUNNING"));
            string nextAction = entryPending ? "MONITOR_ENTRY_ORDER" : (readyToEvaluate ? "EVALUATE_PROOF" : (staleExit ? (string.Equals(autonomyNext, "NONE", StringComparison.OrdinalIgnoreCase) ? "REPAIR_STALE_EXIT_ORDER" : autonomyNext) : (monitorBlocked ? "FIX_EXACT_BLOCKER" : (string.Equals(autonomyNext, "NONE", StringComparison.OrdinalIgnoreCase) ? "MONITOR_OPEN_POSITION" : autonomyNext))));
            string blocker = entryPending ? (string.Equals(autonomyBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "ACTIVE_PROOF_ORDER_OPEN" : autonomyBlocker) : (staleExit ? (string.Equals(autonomyBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "EXIT_ORDER_STALE_NOT_ACTIVE" : autonomyBlocker) : (monitorBlocked ? (string.Equals(autonomyBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "PROOF_MONITOR_QUERY_FAILED" : autonomyBlocker) : (string.Equals(autonomyBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "NONE" : autonomyBlocker)));
            if (staleExit && string.Equals(capBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                capBlocker = "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED";
            string proofLine = target + " | Order " + orderId + " | " + proofStateText;
            string pnlLine = (entryPending ? "OrderPrice " : "Fill ") + fill + " | Mark " + mark + " | Qty " + qty + " | Net " + net;
            string monitorLine = "Monitor " + monitor + " | Query " + queryHealth + " | Owner " + monitorOwner;
            string reconLine = "Recon " + openRecon + " | Hydration " + hydration + " | Exit " + exitLifecycle;
            string repairLine = "Lifecycle " + lifecycleHealth + " | ActiveExit " + activeExitStatus + " | Repair " + repairBlocker;
            string autonomyLine = "Autonomy " + autonomy + " | Blocker " + blocker + " | Next " + nextAction;
            string nextLine = "Blocker " + blocker + " | Next " + nextAction + " | Mainnet " + mainnet;

            snapshot.StatusReply = "APEX Telegram is trade-alert only. Commands are disabled by policy.\n"
                + "Time: " + IsraelNowString() + "\n"
                + "State: " + (entryPending ? "ENTRY_ORDER_PENDING" : (readyToEvaluate ? "PROOF_READY_TO_EVALUATE" : "PROOF_RUNNING_WITH_REAL_FILL")) + " | Services: " + runningServices.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/2\n"
                + "Active Proof: " + proofLine + "\n"
                + pnlLine + "\n"
                + monitorLine + "\n"
                + reconLine + "\n"
                + repairLine + "\n"
                + "Exit Plan: " + BuildTelegramManagedActiveProofExitPlanLine(session) + "\n"
                + BuildTelegramExchangeSyncLine(session) + "\n"
                + autonomyLine + "\n"
                + "Parallel Slots: 3 configured | active " + activeProofs + " | latent " + latent + " | executable " + capacity + "\n"
                + "Executable Testnet Edge: 0 | NONE\n"
                + "TG Outbox: commands disabled | trade notices evidence-only\n"
                + nextLine;
            snapshot.TradeReply = "APEX Telegram is trade-alert only. Commands are disabled by policy.\n"
                + "Time: " + IsraelNowString() + "\n"
                + "Active Proof: " + proofLine + "\n"
                + pnlLine + "\n"
                + "Entry " + entry + " | Promotion OOS " + SafeField(FirstNonNone(session.PromotionOosVerdict, "UNKNOWN")) + "\n"
                + monitorLine + "\n"
                + repairLine + "\n"
                + "Exit Plan: " + BuildTelegramManagedActiveProofExitPlanLine(session) + "\n"
                + BuildTelegramExchangeSyncLine(session) + "\n"
                + autonomyLine + "\n"
                + "Parallel Slots: 3 configured | active " + activeProofs + " | latent " + latent + " | executable " + capacity + "\n"
                + "TG Outbox: commands disabled | trade notices evidence-only\n"
                + nextLine;
            snapshot.EdgeReply = "APEX Telegram is trade-alert only. Commands are disabled by policy.\n"
                + "Time: " + IsraelNowString() + "\n"
                + "Candidate: POOL_ACTIVE\n"
                + "Active Proof: " + target + "\n"
                + "Executable Testnet Edge: NONE\n"
                + "Mainnet Edge: LOCKED_NO_PROOF\n"
                + "Blocker: " + blocker + "\n"
                + "Parallel Slots: 3 configured | active " + activeProofs + " | latent " + latent + " | executable " + capacity + " | CapBlocker: " + capBlocker + "\n"
                + "Next: " + nextAction;
            TelegramViewComposer.RetireLegacySnapshot(snapshot);
        }

        private static string SanitizeOperatorReply(string reply)
        {
            return TelegramViewComposer.SanitizeOperatorReply(reply);
        }










        private static string FirstBundleRecord(string bundle, string prefix)
        {
            if (string.IsNullOrWhiteSpace(bundle))
                return string.Empty;
            var parts = bundle.Split(new[] { " || " }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return parts[i];
            return string.Empty;
        }

        private static string FirstNonSummaryBundleRecord(string bundle)
        {
            if (string.IsNullOrWhiteSpace(bundle))
                return string.Empty;
            var parts = bundle.Split(new[] { " || " }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].StartsWith("summary=", StringComparison.OrdinalIgnoreCase)
                    && parts[i].IndexOf("symbol=", StringComparison.OrdinalIgnoreCase) >= 0)
                    return parts[i];
            }
            return string.Empty;
        }

        private static string FirstLiveCandidateRecord(string bundle)
        {
            if (string.IsNullOrWhiteSpace(bundle))
                return string.Empty;
            var parts = bundle.Split(new[] { " || " }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].StartsWith("summary=", StringComparison.OrdinalIgnoreCase)
                    && parts[i].IndexOf("symbol=", StringComparison.OrdinalIgnoreCase) >= 0
                    && parts[i].IndexOf("testnet=TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return parts[i];
            }
            return FirstNonSummaryBundleRecord(bundle);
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
            return SafeField(raw);
        }


        private static int FindBundleValueStart(string bundle, string key)
        {
            if (string.IsNullOrWhiteSpace(bundle) || string.IsNullOrWhiteSpace(key))
                return -1;
            string prefix = key + "=";
            if (bundle.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return prefix.Length;
            string needle = "|" + key + "=";
            int start = bundle.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            return start < 0 ? -1 : start + needle.Length;
        }


        // --------------------------------------------------------------------
        // PRIVATE: CHANGE DETECTION
        // --------------------------------------------------------------------


        private static string GetCurrentOwner(MachineSnapshot snapshot)
        {
            return TelegramViewComposer.GetCurrentOwner(snapshot);
        }

        private static string GetCurrentBlocker(MachineSnapshot snapshot)
        {
            return TelegramViewComposer.GetCurrentBlocker(snapshot);
        }

        private static void UpdateObservedTruth(TelegramSendState state, MachineSnapshot snapshot)
        {
            TelegramViewComposer.ApplyObservedTruth(state, snapshot);
        }

        // --------------------------------------------------------------------
        // PRIVATE: THROTTLE
        // --------------------------------------------------------------------



        // --------------------------------------------------------------------
        // PRIVATE: MESSAGE FORMATTING
        // --------------------------------------------------------------------














        // --------------------------------------------------------------------
        // PRIVATE: HTTP SEND
        // --------------------------------------------------------------------

        private TelegramSendResult SendWithRetry(string token, string chatId, string text)
        {
            var url = TelegramApiBase + token + "/sendMessage";
            var payload = this.json.Serialize(new
            {
                chat_id = chatId,
                text = text,
                parse_mode = "HTML"
            });

            var lastError = string.Empty;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            for (var attempt = 1; attempt <= MaxRetries; attempt++)
            {
                try
                {
                    var result = this.SendRequest(url, payload);
                    if (result.Success)
                    {
                        result.RetryCount = attempt - 1;
                        result.LatencyMs = stopwatch.ElapsedMilliseconds;
                        return result;
                    }

                    lastError = result.Error;
                }
                catch (Exception ex)
                {
                    lastError = SecretMasking.MaskText(ex.Message);
                }

                if (attempt < MaxRetries)
                {
                    Thread.Sleep(RetryDelayMs * attempt);
                }
            }

            return new TelegramSendResult { Success = false, Error = lastError, RetryCount = Math.Max(0, MaxRetries - 1), LatencyMs = stopwatch.ElapsedMilliseconds };
        }

        private TelegramSendResult SendRequest(string url, string payload)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(url);
                ConfigureTelegramHttpRequest(request);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Timeout = RequestTimeoutMs;
                // Do not include Authorization header - token is in URL path (Telegram standard)

                var bytes = Encoding.UTF8.GetBytes(payload);
                request.ContentLength = bytes.Length;

                using (var stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }

                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    var success = (int)response.StatusCode >= 200 && (int)response.StatusCode < 300;
                    string responseBody;
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        responseBody = reader.ReadToEnd();
                    }

                    // Telegram returns {"ok":true,...} on success
                    var isOk = responseBody.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) >= 0;
                    return new TelegramSendResult
                    {
                        Success = success && isOk,
                        Error = success && isOk ? null : "Telegram API returned ok=false or non-2xx status.",
                        MessageId = ExtractTelegramApiMessageId(responseBody)
                    };
                }
            }
            catch (WebException webEx)
            {
                var errorMsg = webEx.Message;
                if (webEx.Response != null)
                {
                    try
                    {
                        using (var response = webEx.Response)
                        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                        {
                            errorMsg = reader.ReadToEnd();
                        }
                    }
                    catch
                    {
                        // ignore
                    }
                }

                // Never expose token in error - mask the entire error string
                return new TelegramSendResult
                {
                    Success = false,
                    Error = SecretMasking.MaskText(errorMsg)
                };
            }
        }

        private static string ExtractTelegramApiMessageId(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return "NONE";
            string marker = "\"message_id\":";
            int idx = responseBody.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return "NONE";
            int start = idx + marker.Length;
            while (start < responseBody.Length && char.IsWhiteSpace(responseBody[start]))
                start++;
            int end = start;
            while (end < responseBody.Length && char.IsDigit(responseBody[end]))
                end++;
            return end > start ? responseBody.Substring(start, end - start) : "NONE";
        }

        private TelegramSendState LoadSendState(CanonicalPaths paths)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
            {
                return new TelegramSendState
                {
                    Classification = "TELEGRAM_IMPLEMENTED_AND_READY",
                    TypeThrottles = new Dictionary<string, string>()
                };
            }
            var statePath = Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json");
            lock (this.stateSync)
            {
                return this.store.ReadJson(statePath, new TelegramSendState
                {
                    Classification = "TELEGRAM_IMPLEMENTED_AND_READY",
                    TypeThrottles = new Dictionary<string, string>()
                });
            }
        }

        private void SaveSendState(CanonicalPaths paths, TelegramSendState state)
        {
            if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot) || state == null)
            {
                return;
            }
            var statePath = Path.Combine(paths.RuntimeLiveRoot, "telegram_send_state.json");
            lock (this.stateSync)
            {
                PreserveFreshCommandWorkerState(statePath, state);
                ApplyTelegramWatchdogState(state);
                NormalizeTelegramTradeDeliveryIdentity(state);
                ApplyOpenProofCachedReplyOverrides(paths, state);
                SanitizeSendStateCachedReplies(state);
                TrimTelegramDeliveredMessages(state);
                TelegramViewComposer.NormalizeOwnerTruth(state);
                TelegramViewComposer.ApplyTransparencyAudit(state);
                state.RefreshedAtUtc = DateTime.UtcNow.ToString("O");
                state.RefreshedAtIsrael = IsraelNowString();
                state.LocalTimeZone = "Asia/Jerusalem";
                this.store.WriteJson(statePath, state);
            }
        }

        private static void RecordTelegramDeliveredMessage(TelegramSendState state, string messageType, string sessionId, string text, string outcome, string sendAttemptAtUtc = null, string deliveredMessageId = null)
        {
            if (state == null)
                return;
            if (state.RecentDeliveredMessages == null)
                state.RecentDeliveredMessages = new List<TelegramDeliveredMessageRecord>();
            string preview = string.IsNullOrWhiteSpace(text) ? "NONE" : text.Replace("\r", string.Empty);
            if (preview.Length > 900)
                preview = preview.Substring(0, 900);
            string deliveredAtUtc = DateTime.UtcNow.ToString("O");
            state.RecentDeliveredMessages.Add(new TelegramDeliveredMessageRecord
            {
                DeliveredAtUtc = deliveredAtUtc,
                MessageType = string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType,
                SessionId = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId,
                Outcome = string.IsNullOrWhiteSpace(outcome) ? "UNKNOWN" : outcome,
                Preview = SanitizeOperatorReply(preview)
            });
            RecordTelegramTradeDeliveryIndex(state, messageType, sessionId, ExtractTelegramTradePreviewSymbol(preview), outcome, deliveredAtUtc, sendAttemptAtUtc, deliveredMessageId, preview);
            TrimTelegramDeliveredMessages(state);
        }

        private static void RecordTelegramTradeDeliveryIndex(TelegramSendState state, string messageType, string sessionId, string symbol, string outcome)
        {
            RecordTelegramTradeDeliveryIndex(state, messageType, sessionId, symbol, outcome, DateTime.UtcNow.ToString("O"));
        }

        private static void RecordTelegramTradeDeliveryIndex(TelegramSendState state, string messageType, string sessionId, string symbol, string outcome, string deliveredAtUtc)
        {
            RecordTelegramTradeDeliveryIndex(state, messageType, sessionId, symbol, outcome, deliveredAtUtc, null, null, null);
        }

        private static void RecordTelegramTradeDeliveryIndex(TelegramSendState state, string messageType, string sessionId, string symbol, string outcome, string deliveredAtUtc, string sendAttemptAtUtc, string deliveredMessageId, string preview)
        {
            if (state == null)
                return;
            string expectedType = string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType.Trim();
            if (!string.Equals(expectedType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(expectedType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                return;
            string expectedOutcome = string.IsNullOrWhiteSpace(outcome) ? "UNKNOWN" : outcome.Trim();
            if (!string.Equals(expectedOutcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                return;
            string expectedSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim().ToUpperInvariant();
            if (!expectedSymbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return;
            string expectedSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            if (state.TradeDeliveryIndex == null)
                state.TradeDeliveryIndex = new List<TelegramTradeDeliveryIndexRecord>();
            string safeDeliveredUtc = string.IsNullOrWhiteSpace(deliveredAtUtc) ? DateTime.UtcNow.ToString("O") : deliveredAtUtc;
            string safeAttemptUtc = string.IsNullOrWhiteSpace(sendAttemptAtUtc) ? FirstNonEmpty(state.LastAttemptUtc, state.TelegramLastSendUtc, safeDeliveredUtc) : sendAttemptAtUtc;
            string exchangeEventUtc = ExtractTelegramTradePreviewEventUtc(preview);
            string runtimeEventUtc = string.Equals(exchangeEventUtc, "NONE", StringComparison.OrdinalIgnoreCase) ? safeAttemptUtc : exchangeEventUtc;
            long delaySeconds = BuildTelegramTradeDelaySeconds(exchangeEventUtc, safeAttemptUtc, safeDeliveredUtc);
            string delayVerdict = BuildTelegramTradeDelayVerdict(expectedType, expectedSession, exchangeEventUtc, safeAttemptUtc, delaySeconds);
            for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
            {
                var record = state.TradeDeliveryIndex[i];
                if (record == null)
                    continue;
                if (string.Equals(record.MessageType, expectedType, StringComparison.OrdinalIgnoreCase)
                    && TelegramTradeSessionMatches(record.SessionId, expectedSession)
                    && string.Equals(record.Symbol, expectedSymbol, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                    return;
            }
            state.TradeDeliveryIndex.Add(new TelegramTradeDeliveryIndexRecord
            {
                DeliveredAtUtc = safeDeliveredUtc,
                SendAttemptAtUtc = safeAttemptUtc,
                RuntimeEventAtUtc = runtimeEventUtc,
                ExchangeEventAtUtc = exchangeEventUtc,
                DeliveredMessageId = string.IsNullOrWhiteSpace(deliveredMessageId) ? "NONE" : deliveredMessageId,
                DelaySeconds = delaySeconds,
                DelayVerdict = delayVerdict,
                MessageType = expectedType,
                SessionId = expectedSession,
                Symbol = expectedSymbol,
                Outcome = expectedOutcome
            });
            while (state.TradeDeliveryIndex.Count > 240)
                state.TradeDeliveryIndex.RemoveAt(0);
        }

        private static long BuildTelegramTradeDelaySeconds(string exchangeEventAtUtc, string sendAttemptAtUtc, string deliveredAtUtc)
        {
            DateTime start;
            string startValue = string.Equals(string.IsNullOrWhiteSpace(exchangeEventAtUtc) ? "NONE" : exchangeEventAtUtc, "NONE", StringComparison.OrdinalIgnoreCase)
                ? sendAttemptAtUtc
                : exchangeEventAtUtc;
            if (!DateTime.TryParse(startValue, null, System.Globalization.DateTimeStyles.RoundtripKind, out start))
                return -1L;
            DateTime delivered;
            if (!DateTime.TryParse(deliveredAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out delivered))
                return -1L;
            long seconds = Convert.ToInt64(Math.Round((delivered.ToUniversalTime() - start.ToUniversalTime()).TotalSeconds, 0));
            return seconds < 0L ? 0L : seconds;
        }

        private static string BuildTelegramTradeDelayVerdict(string messageType, string sessionId, string exchangeEventAtUtc, string sendAttemptAtUtc, long delaySeconds)
        {
            if (delaySeconds < 0L)
                return "TG_TRADE_DELAY_UNKNOWN";
            if (IsHistoricalRecoveredTradeDelayRecord(messageType, sessionId, exchangeEventAtUtc, sendAttemptAtUtc, delaySeconds))
                return "TG_TRADE_DELAY_HISTORICAL_RECOVERY";
            if (delaySeconds <= 30L)
                return "TG_TRADE_DELAY_OK";
            if (delaySeconds <= 120L)
                return "TG_TRADE_DELAY_WATCH";
            return "TG_TRADE_DELAYED";
        }

        private static bool IsHistoricalRecoveredTradeDelayRecord(TelegramTradeDeliveryIndexRecord record)
        {
            if (record == null)
                return false;
            return IsHistoricalRecoveredTradeDelayRecord(record.MessageType, record.SessionId, record.ExchangeEventAtUtc, record.SendAttemptAtUtc, record.DelaySeconds);
        }

        private static bool IsHistoricalRecoveredTradeDelayRecord(string messageType, string sessionId, string exchangeEventAtUtc, string sendAttemptAtUtc, long delaySeconds)
        {
            if (!string.Equals(string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType.Trim(), "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (delaySeconds <= 120L)
                return false;
            string safeSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            if (IsRecoveredTradeCloseSession(safeSession))
                return true;
            long attemptLag = BuildTelegramTradeAttemptLagSeconds(exchangeEventAtUtc, sendAttemptAtUtc);
            return attemptLag > 600L;
        }

        private static long BuildTelegramTradeAttemptLagSeconds(string exchangeEventAtUtc, string sendAttemptAtUtc)
        {
            if (string.IsNullOrWhiteSpace(exchangeEventAtUtc) || string.Equals(exchangeEventAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                return -1L;
            if (string.IsNullOrWhiteSpace(sendAttemptAtUtc) || string.Equals(sendAttemptAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                return -1L;
            DateTime exchangeEvent;
            DateTime sendAttempt;
            if (!DateTime.TryParse(exchangeEventAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out exchangeEvent))
                return -1L;
            if (!DateTime.TryParse(sendAttemptAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out sendAttempt))
                return -1L;
            long seconds = Convert.ToInt64(Math.Round((sendAttempt.ToUniversalTime() - exchangeEvent.ToUniversalTime()).TotalSeconds, 0));
            return seconds < 0L ? 0L : seconds;
        }

        private static string ExtractTelegramTradePreviewEventUtc(string preview)
        {
            string safe = string.IsNullOrWhiteSpace(preview) ? string.Empty : preview;
            string marker = "-> ";
            int arrow = safe.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (arrow >= 0)
            {
                string candidate = ExtractTelegramIsoToken(safe.Substring(arrow + marker.Length));
                if (!string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return ExtractTelegramIsoToken(safe);
        }

        private static string ExtractTelegramIsoToken(string value)
        {
            string safe = string.IsNullOrWhiteSpace(value) ? string.Empty : value;
            for (int i = 0; i < safe.Length; i++)
            {
                if (i + 16 > safe.Length)
                    break;
                if (!char.IsDigit(safe[i]))
                    continue;
                int max = Math.Min(32, safe.Length - i);
                string tail = safe.Substring(i, max);
                int z = tail.IndexOf('Z');
                if (z > 0)
                    tail = tail.Substring(0, z + 1);
                DateTime parsed;
                if (DateTime.TryParse(tail, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                    return parsed.ToUniversalTime().ToString("O");
            }
            return "NONE";
        }


        private static int CountDeliveredTelegramMessages(TelegramSendState state, string messageType)
        {
            if (state == null)
                return 0;
            string expectedType = string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType.Trim();
            int count = 0;
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (state.RecentDeliveredMessages != null)
            {
                for (int i = 0; i < state.RecentDeliveredMessages.Count; i++)
                {
                    var record = state.RecentDeliveredMessages[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, expectedType, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string key = expectedType + "|" + (string.IsNullOrWhiteSpace(record.SessionId) ? "NONE" : record.SessionId.Trim()) + "|" + ExtractTelegramTradePreviewSymbol(record.Preview);
                    if (seen.ContainsKey(key))
                        continue;
                    seen[key] = true;
                    count++;
                }
            }
            if (state.TradeDeliveryIndex != null
                && (string.Equals(expectedType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(expectedType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase)))
            {
                for (int i = 0; i < state.TradeDeliveryIndex.Count; i++)
                {
                    var record = state.TradeDeliveryIndex[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, expectedType, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string key = expectedType + "|" + (string.IsNullOrWhiteSpace(record.SessionId) ? "NONE" : record.SessionId.Trim()) + "|" + (string.IsNullOrWhiteSpace(record.Symbol) ? "UNKNOWN" : record.Symbol.Trim());
                    if (seen.ContainsKey(key))
                        continue;
                    seen[key] = true;
                    count++;
                }
            }
            return count;
        }

        private static TelegramDeliveredMessageRecord FindLatestDeliveredTelegramMessage(TelegramSendState state, string messageType)
        {
            if (state == null || state.RecentDeliveredMessages == null)
                return null;
            string expectedType = string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType.Trim();
            for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                if (!string.Equals(record.MessageType, expectedType, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                    continue;
                return record;
            }
            return null;
        }

        private static string ExtractTelegramTradePreviewSymbol(string preview)
        {
            if (string.IsNullOrWhiteSpace(preview))
                return "UNKNOWN";
            string[] lines = preview.Replace("\r", string.Empty).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = string.IsNullOrWhiteSpace(lines[i]) ? string.Empty : lines[i].Trim();
                if (line.IndexOf("USDT", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string[] parts = line.Split(new[] { ' ', '|', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string token = parts[p].Trim().Trim(':', ',', ';');
                    // Strip any HTML tags that may wrap the symbol (e.g. <b>AAVEUSDT</b>)
                    while (token.IndexOf('<') >= 0 && token.IndexOf('>') >= 0)
                    {
                        int lt = token.IndexOf('<');
                        int gt = token.IndexOf('>', lt);
                        if (gt < 0) break;
                        token = token.Substring(0, lt) + token.Substring(gt + 1);
                    }
                    token = token.Trim();
                    if (token.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        return token.ToUpperInvariant();
                }
            }
            return "UNKNOWN";
        }

        private static bool HasDeliveredTradeOpenForClose(TelegramSendState state, string sessionId, string symbol)
        {
            if (state == null)
                return false;
            string expectedSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            string expectedSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim();
            if (state.RecentDeliveredMessages != null)
            {
                for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
                {
                    var record = state.RecentDeliveredMessages[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string preview = string.IsNullOrWhiteSpace(record.Preview) ? string.Empty : record.Preview;
                    if (preview.IndexOf(expectedSymbol, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            if (state.TradeDeliveryIndex != null)
            {
                for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
                {
                    var record = state.TradeDeliveryIndex[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(record.Symbol, expectedSymbol, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static bool HasDeliveredTradeOpenForLatestClose(TelegramSendState state, string closeSessionId)
        {
            var latestClose = FindLatestDeliveredTelegramMessage(state, "TRADE_CLOSE");
            string closeSymbol = latestClose == null ? "UNKNOWN" : ExtractTelegramTradePreviewSymbol(latestClose.Preview);
            return HasDeliveredTradeOpenForClose(state, closeSessionId, closeSymbol);
        }

        private static bool HasDeliveredTradeOpenForSession(TelegramSendState state, string sessionId)
        {
            if (state == null)
                return false;
            string expectedSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            if (state.RecentDeliveredMessages != null)
            {
                for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
                {
                    var record = state.RecentDeliveredMessages[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            if (state.TradeDeliveryIndex != null)
            {
                for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
                {
                    var record = state.TradeDeliveryIndex[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static bool HasDeliveredTradeCloseForSymbol(TelegramSendState state, string sessionId, string symbol)
        {
            if (state == null)
                return false;
            string expectedSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            string expectedSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim();
            if (state.RecentDeliveredMessages != null)
            {
                for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
                {
                    var record = state.RecentDeliveredMessages[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string preview = string.IsNullOrWhiteSpace(record.Preview) ? string.Empty : record.Preview;
                    if (preview.IndexOf(expectedSymbol, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            if (state.TradeDeliveryIndex != null)
            {
                for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
                {
                    var record = state.TradeDeliveryIndex[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!TelegramTradeSessionMatches(record.SessionId, expectedSession))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(record.Symbol, expectedSymbol, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static string FindDeliveredTradeOpenSessionIdForSymbol(TelegramSendState state, string symbol)
        {
            if (state == null)
                return "NONE";
            string expectedSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim();
            if (state.RecentDeliveredMessages != null)
            {
                for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
                {
                    var record = state.RecentDeliveredMessages[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string preview = string.IsNullOrWhiteSpace(record.Preview) ? string.Empty : record.Preview;
                    if (preview.IndexOf(expectedSymbol, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    return string.IsNullOrWhiteSpace(record.SessionId) ? "NONE" : record.SessionId.Trim();
                }
            }
            if (state.TradeDeliveryIndex != null)
            {
                for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
                {
                    var record = state.TradeDeliveryIndex[i];
                    if (record == null)
                        continue;
                    if (!string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(record.Outcome, "DELIVERED", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(record.Symbol, expectedSymbol, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return string.IsNullOrWhiteSpace(record.SessionId) ? "NONE" : record.SessionId.Trim();
                }
            }
            return "NONE";
        }

        private static bool TelegramTradeSessionMatches(string deliveredSessionId, string expectedSessionId)
        {
            string delivered = string.IsNullOrWhiteSpace(deliveredSessionId) ? "NONE" : deliveredSessionId.Trim();
            string expected = string.IsNullOrWhiteSpace(expectedSessionId) ? "NONE" : expectedSessionId.Trim();
            if (string.Equals(delivered, expected, StringComparison.OrdinalIgnoreCase))
                return true;
            int colon = expected.IndexOf(':');
            if (colon > 0)
            {
                string expectedBase = expected.Substring(0, colon);
                if (string.Equals(delivered, expectedBase, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            int deliveredColon = delivered.IndexOf(':');
            if (deliveredColon > 0)
            {
                string deliveredBase = delivered.Substring(0, deliveredColon);
                if (string.Equals(deliveredBase, expected, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void TrimTelegramDeliveredMessages(TelegramSendState state)
        {
            if (state == null)
                return;
            HydrateTelegramTradeDeliveryIndexFromRecent(state);
            if (state.RecentDeliveredMessages == null)
            {
                state.RecentDeliveredMessages = new List<TelegramDeliveredMessageRecord>();
                return;
            }
            for (int i = state.RecentDeliveredMessages.Count - 1; i >= 0; i--)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                string sessionId = string.IsNullOrWhiteSpace(record.SessionId) ? string.Empty : record.SessionId.Trim();
                string preview = string.IsNullOrWhiteSpace(record.Preview) ? string.Empty : record.Preview;
                bool recoveredClose = string.Equals(record.MessageType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase)
                    && (sessionId.StartsWith("RECOVERED-CLOSE-", StringComparison.OrdinalIgnoreCase)
                        || preview.IndexOf("#RECOVERE", StringComparison.OrdinalIgnoreCase) >= 0);
                string previewSymbol = ExtractTelegramTradePreviewSymbol(preview);
                bool orphanClose = string.Equals(record.MessageType, "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase)
                    && !HasDeliveredTradeOpenForClose(state, sessionId, previewSymbol);
                bool recoveredOpen = string.Equals(record.MessageType, "TRADE_OPEN", StringComparison.OrdinalIgnoreCase)
                    && preview.IndexOf("POSITION_RECOVERED", StringComparison.OrdinalIgnoreCase) >= 0;
                if (recoveredClose || orphanClose || recoveredOpen)
                {
                    if (recoveredOpen && string.Equals(SafeField(state.LastTradeOpenSessionId), sessionId, StringComparison.OrdinalIgnoreCase))
                    {
                        state.LastTradeOpenSessionId = "NONE";
                        state.LastTradeOpenDeliveredUtc = "NONE";
                        state.LastTradeOpenOutcome = "RECOVERED_OPEN_SUPPRESSED_FROM_OPERATOR_HISTORY";
                    }
                    state.RecentDeliveredMessages.RemoveAt(i);
                }
            }
            while (state.RecentDeliveredMessages.Count > 60)
                state.RecentDeliveredMessages.RemoveAt(0);
            if (state.TradeDeliveryIndex != null)
            {
                while (state.TradeDeliveryIndex.Count > 240)
                    state.TradeDeliveryIndex.RemoveAt(0);
            }
        }

        private static void HydrateTelegramTradeDeliveryIndexFromRecent(TelegramSendState state)
        {
            if (state == null || state.RecentDeliveredMessages == null)
                return;
            for (int i = 0; i < state.RecentDeliveredMessages.Count; i++)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                string preview = string.IsNullOrWhiteSpace(record.Preview) ? string.Empty : record.Preview;
                RecordTelegramTradeDeliveryIndex(state, record.MessageType, record.SessionId, ExtractTelegramTradePreviewSymbol(preview), record.Outcome, record.DeliveredAtUtc);
            }
        }

        private static void NormalizeTelegramTradeDeliveryIdentity(TelegramSendState state)
        {
            if (state == null)
                return;
            HydrateTelegramTradeDeliveryIndexFromRecent(state);
            NormalizeSuppressedTelegramTradeDeliveryCounters(state);
            if (state.TradeOpenDelivered > 0 && string.IsNullOrWhiteSpace(state.LastTradeOpenSessionId))
                state.LastTradeOpenSessionId = BuildTelegramTradeSessionId(state.LastTradeOpenSessionId, state.LastDeliveredOwner);
            if (state.TradeOpenDelivered > 0 && string.IsNullOrWhiteSpace(state.LastTradeOpenDeliveredUtc))
                state.LastTradeOpenDeliveredUtc = FirstNonEmpty(state.TelegramLastSendUtc, state.LastSentUtc, DateTime.UtcNow.ToString("O"));
            if (state.TradeOpenDelivered > 0 && string.IsNullOrWhiteSpace(state.LastTradeOpenOutcome))
                state.LastTradeOpenOutcome = "DELIVERED_RECOVERED";
            /*
            if (IsRecoveredTradeCloseSession(state.LastTradeCloseSessionId))
            {
                string recoveredSession = CanonicalRecoveredTradeCloseSessionId(state.LastTradeCloseSessionId);
                state.LastTradeCloseSessionId = "NONE";
                state.LastTradeCloseDeliveredUtc = "NONE";
                state.LastTradeCloseOutcome = "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION";
                bool newRecoveredSuppression = !string.Equals(SafeField(state.LastTradeCloseSuppressionReason), "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(SafeField(state.LastTradeCloseSuppressedSessionId), recoveredSession, StringComparison.OrdinalIgnoreCase);
                if (newRecoveredSuppression)
                {
                    state.TradeCloseSuppressed++;
                    state.RecoveredCloseSuppressed++;
                }
                state.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                state.LastTradeCloseSuppressedSessionId = recoveredSession;
                state.LastTradeCloseSuppressionReason = "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION";
                state.LastRecoveredCloseAudit = "recovered_close:session=" + recoveredSession
                    + ",symbol=ORDER_ONLY"
                    + ",reason=REQUIRES_EXACT_SESSION_AND_DELIVERED_OPEN";
                if (string.Equals(SafeField(state.TelegramLastError), "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SafeField(state.TelegramSendVerdict), "TELEGRAM_RECOVERED_CLOSE_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                    state.TelegramSendVerdict = "TELEGRAM_SEND_OK";
            }
            else if (!string.IsNullOrWhiteSpace(state.LastTradeCloseSessionId)
                && !string.Equals(state.LastTradeCloseSessionId, "NONE", StringComparison.OrdinalIgnoreCase)
                && !HasDeliveredTradeOpenForLatestClose(state, state.LastTradeCloseSessionId))
            {
                state.LastTradeCloseDeliveredUtc = "NONE";
                state.LastTradeCloseOutcome = "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN";
                string orphanSession = SafeField(state.LastTradeCloseSessionId);
                if (!string.Equals(SafeField(state.LastTradeCloseSuppressionReason), "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(SafeField(state.LastTradeCloseSuppressedSessionId), orphanSession, StringComparison.OrdinalIgnoreCase))
                    state.TradeCloseSuppressed++;
                state.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                state.LastTradeCloseSuppressedSessionId = orphanSession;
                state.LastTradeCloseSuppressionReason = "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN";
                state.TelegramSendVerdict = "TELEGRAM_ORPHAN_CLOSE_SUPPRESSED";
            }
            */
        }

        private static void NormalizeSuppressedTelegramTradeDeliveryCounters(TelegramSendState state)
        {
            if (state == null)
                return;

            string openOutcome = SafeField(state.LastTradeOpenOutcome);
            bool openSuppressed = openOutcome.IndexOf("SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0;
            bool openMissingIdentity = string.IsNullOrWhiteSpace(state.LastTradeOpenSessionId)
                || string.Equals(state.LastTradeOpenSessionId, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(state.LastTradeOpenDeliveredUtc)
                || string.Equals(state.LastTradeOpenDeliveredUtc, "NONE", StringComparison.OrdinalIgnoreCase);
            int deliveredOpenRecords = CountDeliveredTelegramMessages(state, "TRADE_OPEN");
            if (deliveredOpenRecords > 0)
            {
                if (state.TradeOpenAttempts < deliveredOpenRecords)
                    state.TradeOpenAttempts = deliveredOpenRecords;
                if (state.TradeOpenDelivered < deliveredOpenRecords)
                    state.TradeOpenDelivered = deliveredOpenRecords;
                var latestOpen = FindLatestDeliveredTelegramMessage(state, "TRADE_OPEN");
                if (latestOpen != null && openMissingIdentity)
                {
                    state.LastTradeOpenSessionId = string.IsNullOrWhiteSpace(latestOpen.SessionId) ? "NONE" : latestOpen.SessionId;
                    state.LastTradeOpenDeliveredUtc = string.IsNullOrWhiteSpace(latestOpen.DeliveredAtUtc) ? FirstNonEmpty(state.TelegramLastSendUtc, state.LastSentUtc, DateTime.UtcNow.ToString("O")) : latestOpen.DeliveredAtUtc;
                    state.LastTradeOpenOutcome = "DELIVERED";
                    openMissingIdentity = false;
                }
            }
            if (openSuppressed && openMissingIdentity)
            {
                state.TradeOpenDelivered = 0;
                state.LastTradeOpenSessionId = "NONE";
                state.LastTradeOpenDeliveredUtc = "NONE";
            }

            string closeOutcome = SafeField(state.LastTradeCloseOutcome);
            bool closeSuppressed = closeOutcome.IndexOf("SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0;
            bool closeMissingIdentity = string.IsNullOrWhiteSpace(state.LastTradeCloseSessionId)
                || string.Equals(state.LastTradeCloseSessionId, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(state.LastTradeCloseDeliveredUtc)
                || string.Equals(state.LastTradeCloseDeliveredUtc, "NONE", StringComparison.OrdinalIgnoreCase);
            int deliveredCloseRecords = CountDeliveredTelegramMessages(state, "TRADE_CLOSE");
            if (deliveredCloseRecords > 0)
            {
                if (state.TradeCloseAttempts < deliveredCloseRecords)
                    state.TradeCloseAttempts = deliveredCloseRecords;
                if (state.TradeCloseDelivered < deliveredCloseRecords)
                    state.TradeCloseDelivered = deliveredCloseRecords;
                var latestClose = FindLatestDeliveredTelegramMessage(state, "TRADE_CLOSE");
                if (latestClose != null && closeMissingIdentity)
                {
                    state.LastTradeCloseSessionId = string.IsNullOrWhiteSpace(latestClose.SessionId) ? "NONE" : latestClose.SessionId;
                    state.LastTradeCloseDeliveredUtc = string.IsNullOrWhiteSpace(latestClose.DeliveredAtUtc) ? FirstNonEmpty(state.TelegramLastSendUtc, state.LastSentUtc, DateTime.UtcNow.ToString("O")) : latestClose.DeliveredAtUtc;
                    state.LastTradeCloseOutcome = "DELIVERED";
                    closeMissingIdentity = false;
                }
            }
            if (closeSuppressed && closeMissingIdentity)
            {
                state.TradeCloseDelivered = 0;
                state.LastTradeCloseSessionId = "NONE";
                state.LastTradeCloseDeliveredUtc = "NONE";
            }
        }

        private static string BuildTelegramTradeSessionId(string sessionId, string symbol)
        {
            string owner = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                string safeSession = sessionId.Trim();
                if (IsRecoveredTradeCloseSession(safeSession))
                    return CanonicalRecoveredTradeCloseSessionId(safeSession);
                if (!string.Equals(owner, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && safeSession.IndexOf(owner, StringComparison.OrdinalIgnoreCase) < 0)
                    return safeSession + ":" + owner;
                return safeSession;
            }
            return "RECOVERED-" + owner + "-" + DateTime.UtcNow.Ticks.ToString("X");
        }

        private static string FirstNonEmpty(params string[] values)
        {
            if (values == null)
                return string.Empty;
            for (int i = 0; i < values.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(values[i]))
                    return values[i];
            }
            return string.Empty;
        }

        private static TimeZoneInfo GetIsraelTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time");
            }
            catch
            {
                return TimeZoneInfo.Utc;
            }
        }

        private static string ToIsraelTimeString(DateTime utc)
        {
            var israel = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), GetIsraelTimeZone());
            return israel.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture) + " Asia/Jerusalem";
        }

        private static string IsraelNowString()
        {
            return ToIsraelTimeString(DateTime.UtcNow);
        }

        private void ApplyOpenProofCachedReplyOverrides(CanonicalPaths paths, TelegramSendState state)
        {
            try
            {
                if (paths == null || state == null)
                    return;
                state.CachedStatusReply = BuildReadOnlyHelpText();
                state.CachedTradeReply = BuildReadOnlyHelpText();
                state.CachedEdgeReply = BuildReadOnlyHelpText();
                state.CachedAllReply = BuildReadOnlyHelpText();
                state.CachedOpsReply = BuildReadOnlyHelpText();
                state.CachedRiskReply = BuildReadOnlyHelpText();
                state.CachedProofReply = BuildReadOnlyHelpText();
                state.CachedPortfolioReply = BuildReadOnlyHelpText();
                state.LastCommandReplyPreview = BuildReadOnlyHelpText();
                return;
            }
            catch { }
        }

        private static void SanitizeSendStateCachedReplies(TelegramSendState state)
        {
            if (state == null)
                return;
            state.LastCommandReplyPreview = SanitizeOperatorReply(state.LastCommandReplyPreview);
            state.CachedStatusReply = SanitizeOperatorReply(state.CachedStatusReply);
            state.CachedProofReply = SanitizeOperatorReply(state.CachedProofReply);
            state.CachedTierReply = SanitizeOperatorReply(state.CachedTierReply);
            state.CachedEdgeReply = SanitizeOperatorReply(state.CachedEdgeReply);
            state.CachedWorkersReply = SanitizeOperatorReply(state.CachedWorkersReply);
            state.CachedEventsReply = SanitizeOperatorReply(state.CachedEventsReply);
            state.CachedRouterReply = SanitizeOperatorReply(state.CachedRouterReply);
            state.CachedHealthReply = SanitizeOperatorReply(state.CachedHealthReply);
            state.CachedRegimeReply = SanitizeOperatorReply(state.CachedRegimeReply);
            state.CachedFactoryReply = SanitizeOperatorReply(state.CachedFactoryReply);
            state.CachedShadowReply = SanitizeOperatorReply(state.CachedShadowReply);
            state.CachedQualityReply = SanitizeOperatorReply(state.CachedQualityReply);
            state.CachedWatchReplyPage1 = SanitizeOperatorReply(state.CachedWatchReplyPage1);
            state.CachedWatchReplyPage2 = SanitizeOperatorReply(state.CachedWatchReplyPage2);
            state.CachedAllReply = SanitizeOperatorReply(state.CachedAllReply);
            state.CachedStrongReply = SanitizeOperatorReply(state.CachedStrongReply);
            state.CachedHistoryReply = SanitizeOperatorReply(state.CachedHistoryReply);
            state.CachedHorizonReply = SanitizeOperatorReply(state.CachedHorizonReply);
            state.CachedSetupReply = SanitizeOperatorReply(state.CachedSetupReply);
            state.CachedSidesReply = SanitizeOperatorReply(state.CachedSidesReply);
            state.CachedValidationReply = SanitizeOperatorReply(state.CachedValidationReply);
            state.CachedDistortionReply = SanitizeOperatorReply(state.CachedDistortionReply);
            state.CachedOpsReply = SanitizeOperatorReply(state.CachedOpsReply);
            state.CachedTradeReply = SanitizeOperatorReply(state.CachedTradeReply);
            state.CachedPortfolioReply = SanitizeOperatorReply(state.CachedPortfolioReply);
            state.CachedRiskReply = SanitizeOperatorReply(state.CachedRiskReply);
            state.CachedMainnetReply = SanitizeOperatorReply(state.CachedMainnetReply);
            TelegramViewComposer.RetireLegacyCaches(state);
            TelegramViewComposer.ApplyTransparencyAudit(state);
        }

        private void PreserveFreshCommandWorkerState(string statePath, TelegramSendState state)
        {
            try
            {
                if (state == null || string.IsNullOrWhiteSpace(statePath) || !File.Exists(statePath))
                    return;
                var latest = this.store.ReadJson(statePath, new TelegramSendState());
                if (latest == null)
                    return;
                bool latestPollFresh = IsNewerUtc(latest.LastCommandPolledUtc, state.LastCommandPolledUtc);
                bool latestReplyFresh = IsNewerUtc(latest.LastCommandReplyUtc, state.LastCommandReplyUtc);
                if (!latestPollFresh && !latestReplyFresh)
                    return;
                state.LastCommandUpdateId = Math.Max(state.LastCommandUpdateId, latest.LastCommandUpdateId);
                state.LastCommandPolledUtc = latest.LastCommandPolledUtc;
                state.CommandPollVerdict = latest.CommandPollVerdict;
                state.CommandReplyAttempts = Math.Max(state.CommandReplyAttempts, latest.CommandReplyAttempts);
                state.CommandReplyDelivered = Math.Max(state.CommandReplyDelivered, latest.CommandReplyDelivered);
                state.CommandReplyFailed = Math.Max(state.CommandReplyFailed, latest.CommandReplyFailed);
                state.LastCommand = latest.LastCommand;
                state.LastCommandReplyUtc = latest.LastCommandReplyUtc;
                state.LastCommandReplyPreview = latest.LastCommandReplyPreview;
                state.CommandGeneratedAtUtc = latest.CommandGeneratedAtUtc;
                state.TelegramLastSendUtc = latest.TelegramLastSendUtc;
                state.TelegramBotApiLatencyMs = latest.TelegramBotApiLatencyMs;
                state.TelegramRetryCount = latest.TelegramRetryCount;
                state.TelegramLastError = latest.TelegramLastError;
                state.TelegramBackoffState = latest.TelegramBackoffState;
                state.TgResponseStatus = latest.TgResponseStatus;
                state.TgQueueDepth = latest.TgQueueDepth;
                state.TgPollMs = latest.TgPollMs;
                state.TgCommandLatencyMs = latest.TgCommandLatencyMs;
                state.TgLastCommand = latest.TgLastCommand;
                state.CachedStatusReply = latest.CachedStatusReply;
                state.CachedTradeReply = latest.CachedTradeReply;
                state.CachedEdgeReply = latest.CachedEdgeReply;
                state.CachedHealthReply = latest.CachedHealthReply;
                state.CachedOpsReply = latest.CachedOpsReply;
                if (latest.RecentDeliveredMessages != null && latest.RecentDeliveredMessages.Count > 0)
                    state.RecentDeliveredMessages = latest.RecentDeliveredMessages;
                if (latest.TradeDeliveryIndex != null && latest.TradeDeliveryIndex.Count > 0)
                    state.TradeDeliveryIndex = latest.TradeDeliveryIndex;
            }
            catch
            {
            }
        }

        private static bool IsNewerUtc(string candidateUtc, string currentUtc)
        {
            DateTime candidate;
            if (!DateTime.TryParse(candidateUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out candidate))
                return false;
            DateTime current;
            if (!DateTime.TryParse(currentUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out current))
                return true;
            return candidate.ToUniversalTime() > current.ToUniversalTime();
        }

        private static void ApplyTelegramWatchdogState(TelegramSendState state)
        {
            TelegramViewComposer.ApplyTelegramWatchdogState(state);
        }

    }
}
