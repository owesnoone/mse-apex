using System;
using System.Collections.Generic;
using System.Globalization;
using Apex.Contracts;
using Apex.Domains.ExecutionSafety;

namespace Apex.Domains.DecisionKernel
{
    public static class RuntimeCompatibilityProjection
    {
        [System.ThreadStatic]
        private static string lastCardText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastCardDict;

        [System.ThreadStatic]
        private static string lastCostText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastCostDict;

        [System.ThreadStatic]
        private static string lastAdaptiveText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastAdaptiveDict;

        [System.ThreadStatic]
        private static string lastEvText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastEvDict;

        [System.ThreadStatic]
        private static string lastMtcText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastMtcDict;

        [System.ThreadStatic]
        private static string lastReadbackText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastReadbackDict;

        [System.ThreadStatic]
        private static string lastExistingText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastExistingDict;

        [System.ThreadStatic]
        private static string lastMicroText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastMicroDict;

        [System.ThreadStatic]
        private static string lastRejectsText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastRejectsDict;

        [System.ThreadStatic]
        private static string lastGapText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastGapDict;

        [System.ThreadStatic]
        private static string lastDryText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastDryDict;

        [System.ThreadStatic]
        private static string lastHydrationText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastHydrationDict;

        [System.ThreadStatic]
        private static string lastLiquidityText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastLiquidityDict;

        [System.ThreadStatic]
        private static string lastEventText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastEventDict;

        public static List<CandidateSnapshot> BuildCandidateSnapshots(ExecutionSessionState session, string existingTruth)
        {
            return CandidateUniverseBuilder.Build(session, existingTruth);
        }

        public static List<CandidateSnapshot> BuildCompatibilitySurfaceSeeds(ExecutionSessionState session, string existingTruth)
        {
            var candidates = new List<CandidateSnapshot>();
            if (session == null)
                return candidates;

            if ((object)session.DecisionCardTruth != (object)lastCardText || lastCardDict == null)
            {
                lastCardText = session.DecisionCardTruth;
                lastCardDict = ParseDelimited(lastCardText);
            }
            Dictionary<string, string> card = lastCardDict;

            if ((object)session.CostForensicTruth != (object)lastCostText || lastCostDict == null)
            {
                lastCostText = session.CostForensicTruth;
                lastCostDict = ParseDelimited(lastCostText);
            }
            Dictionary<string, string> cost = lastCostDict;

            if ((object)session.AdaptiveHorizonBoard != (object)lastAdaptiveText || lastAdaptiveDict == null)
            {
                lastAdaptiveText = session.AdaptiveHorizonBoard;
                lastAdaptiveDict = ParseDelimited(lastAdaptiveText);
            }
            Dictionary<string, string> adaptive = lastAdaptiveDict;

            if ((object)session.EvRankingBoard != (object)lastEvText || lastEvDict == null)
            {
                lastEvText = session.EvRankingBoard;
                lastEvDict = ParseDelimited(lastEvText);
            }
            Dictionary<string, string> ev = lastEvDict;

            if ((object)session.OosPassMtcProximityBoard != (object)lastMtcText || lastMtcDict == null)
            {
                lastMtcText = session.OosPassMtcProximityBoard;
                lastMtcDict = ParseDelimited(lastMtcText);
            }
            Dictionary<string, string> mtc = lastMtcDict;

            if ((object)session.SurvivorProductReadbackBundle != (object)lastReadbackText || lastReadbackDict == null)
            {
                lastReadbackText = session.SurvivorProductReadbackBundle;
                lastReadbackDict = ParseDelimited(lastReadbackText);
            }
            Dictionary<string, string> readback = lastReadbackDict;

            if ((object)existingTruth != (object)lastExistingText || lastExistingDict == null)
            {
                lastExistingText = existingTruth;
                lastExistingDict = ParseDelimited(lastExistingText);
            }
            Dictionary<string, string> existing = lastExistingDict;

            if ((object)session.MicrostructureTruth != (object)lastMicroText || lastMicroDict == null)
            {
                lastMicroText = session.MicrostructureTruth;
                lastMicroDict = ParseDelimited(lastMicroText);
            }
            Dictionary<string, string> micro = lastMicroDict;

            var candidate = CandidateSnapshotPool.Rent();
            candidate.Symbol = FirstNonNone(
                Get(cost, "symbol"),
                Get(cost, "current_symbol"),
                Get(card, "symbol"),
                Get(adaptive, "current_symbol"),
                Get(ev, "symbol"),
                session.OwnerSymbol,
                "NONE").ToUpperInvariant();
            candidate.IdeaSide = NormalizeSide(FirstNonNone(
                Get(cost, "side"),
                Get(cost, "current_side"),
                Get(card, "idea_side"),
                Get(card, "side"),
                Get(adaptive, "current_side"),
                Get(ev, "side"),
                session.FinalSideDecision,
                "NO_TRADE"));
            candidate.ExecutableSide = NormalizeSide(FirstNonNone(
                Get(card, "executable_side"),
                candidate.IdeaSide,
                "NO_TRADE"));
            candidate.Horizon = NormalizeHorizon(FirstNonNone(
                Get(cost, "horizon"),
                Get(cost, "current_horizon"),
                Get(card, "horizon"),
                Get(adaptive, "selected_horizon"),
                Get(adaptive, "current_horizon"),
                Get(ev, "horizon"),
                "NONE"));
            candidate.Id = BuildKey(candidate.Symbol, candidate.ExecutableSide, candidate.Horizon);
            candidate.Route = FirstNonNone(Get(card, "route"), "USDT_MAKER");
            candidate.Style = FirstNonNone(Get(card, "style"), "MAKER_POST_ONLY");
            candidate.TriggerSource = FirstNonNone(Get(adaptive, "oos_pass_source"), Get(existing, "source"), "RUNTIME_COMPATIBILITY_PROJECTION");
            candidate.TriggerReason = FirstNonNone(Get(adaptive, "oos_pass_drop_reason"), Get(card, "reason_tree"), "ONE_KERNEL_COMPATIBILITY");
            candidate.LastEvaluatedUtc = DateTime.UtcNow;
            candidate.FirstSeenUtc = ParseDate(Get(card, "created_utc"), candidate.LastEvaluatedUtc);
            candidate.BookBidPrice = FirstNonZero(ParseDecimal(Get(card, "book_bid_price")), ParseDecimal(Get(cost, "book_bid_price")), session.BookBidPrice);
            candidate.BookAskPrice = FirstNonZero(ParseDecimal(Get(card, "book_ask_price")), ParseDecimal(Get(cost, "book_ask_price")), session.BookAskPrice);
            candidate.PriceReference = FirstNonZero(ParseDecimal(Get(card, "price_reference")), ParseDecimal(Get(cost, "price_reference")), session.EntryReferencePrice);
            if (candidate.PriceReference <= 0m)
                candidate.PriceReference = FirstNonZero(session.EntryLimitPrice, candidate.BookBidPrice, candidate.BookAskPrice);
            if (candidate.BookBidPrice > 0m || candidate.BookAskPrice > 0m)
                candidate.BookSnapshotUtc = DateTime.UtcNow;
            candidate.EntryLimitPrice = FirstNonZero(ParseDecimal(Get(card, "entry_limit_price")), ParseDecimal(Get(cost, "entry_price")), session.EntryLimitPrice);
            candidate.Quantity = FirstNonZero(ParseDecimal(Get(card, "qty")), ParseDecimal(Get(cost, "qty")));
            candidate.SizeUsdt = FirstNonZero(ParseDecimal(Get(card, "size_usdt")), ParseDecimal(Get(cost, "size_usdt")));
            if (candidate.Quantity <= 0m && candidate.SizeUsdt > 0m && candidate.EntryLimitPrice > 0m)
                candidate.Quantity = Math.Round(candidate.SizeUsdt / candidate.EntryLimitPrice, 8);
            if (candidate.SizeUsdt <= 0m && candidate.Quantity > 0m && candidate.EntryLimitPrice > 0m)
                candidate.SizeUsdt = Math.Round(candidate.EntryLimitPrice * candidate.Quantity, 4);
            candidate.Leverage = FirstNonZeroInt(ParseInt(FirstNonNone(Get(card, "leverage"), Get(card, "recommended_leverage"), "0")), session.ExchangeLeverage);
            NativeRiskSizer.Apply(candidate, session, existingTruth);
            candidate.ExpectedMoveBps = FirstNonZero(ParseDecimal(Get(cost, "expected_move_bps")), ParseDecimal(Get(card, "expected_move_bps")), ParseDecimal(Get(adaptive, "expected_move_bps")));
            candidate.TotalCostBps = FirstNonZero(ParseDecimal(Get(cost, "total_cost_bps")), ParseDecimal(Get(card, "total_cost_bps")));
            candidate.ExpectedNetBps = FirstNonZero(ParseDecimal(Get(cost, "expected_net_bps")), ParseDecimal(Get(card, "expected_net_bps")), ParseDecimal(Get(ev, "expected_net_bps")), ParseDecimal(Get(mtc, "expected_net_bps")));
            candidate.MoveToCostRatio = FirstNonZero(ParseDecimal(Get(cost, "mtc")), ParseDecimal(Get(cost, "move_to_cost_ratio")), ParseDecimal(Get(card, "mtc")), ParseDecimal(Get(ev, "mtc")), ParseDecimal(Get(mtc, "mtc")));
            candidate.CostGapBps = FirstNumber(ParseNullableDecimal(Get(cost, "cost_gap_bps")), ParseNullableDecimal(Get(card, "cost_gap_bps")), ParseNullableDecimal(Get(adaptive, "cost_gap_bps")), ParseNullableDecimal(Get(ev, "cost_gap_bps")), 999999m);
            candidate.MakerFillAdmission = FirstNonZero(ParseDecimal(Get(card, "maker_fill_probability")), ParseDecimal(Get(readback, "maker_fill_probability")), ParseDecimal(Get(micro, "maker_fill_probability")));
            if (candidate.MakerFillAdmission <= 0m)
                candidate.MakerFillAdmission = 0.5000m;
            candidate.SideStability = FirstNonZero(ParseDecimal(Get(card, "side_stability")), ParseDecimal(Get(adaptive, "side_stability")), ParseDecimal(Get(ev, "side_stability")), 0.5000m);
            candidate.LevelQuality = FirstNonZero(ParseDecimal(Get(card, "level_quality")), ParseDecimal(Get(adaptive, "level_quality")), ParseDecimal(Get(ev, "level_quality")));

            candidate.UnitFilterVerdict = FirstNonNone(Get(card, "unit_verdict"), Get(adaptive, "unit_verdict"), "UNKNOWN");
            candidate.BookFilterVerdict = FirstNonNone(Get(card, "book_filter_verdict"), Get(adaptive, "book_filter_verdict"), "UNKNOWN");
            candidate.PolicyVerdict = FirstNonNone(Get(card, "policy_verdict"), Get(adaptive, "policy_verdict"), "UNKNOWN");
            candidate.ExposureVerdict = ExchangeReadbackGuard.ClassifyExposure(session);
            candidate.CurrentBlocker = FirstNonNone(session.ExactBlocker, Get(card, "final_blocker"), Get(cost, "final_blocker"), Get(adaptive, "final_blocker"), Get(ev, "final_blocker"), "NONE");
            candidate.NextAction = FirstNonNone(session.ExactNextAction, Get(card, "final_next_action"), Get(cost, "final_next_action"), Get(adaptive, "final_next_action"), Get(ev, "final_next_action"), "WAIT_NEXT_KERNEL_CYCLE");
            candidate.DataSource = "COMPATIBILITY_SURFACE_PROJECTION";
            candidate.EconomicsSource = "COMPATIBILITY_SCOPED_SURFACE";
            candidate.IsCompatibilityFallback = true;
            candidate.GateBlocker = BuildGateBlocker(candidate);
            candidate.SubmitAllowed = string.Equals(candidate.CurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.GateBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            candidate.IsPolicyApplied = true;
            if (!AddCandidate(candidates, candidate))
            {
                CandidateSnapshotPool.Return(candidate);
            }
            AddCandidatesFromFields(candidates, candidate, card, "DecisionCardTruth");
            AddCandidatesFromFields(candidates, candidate, cost, "CostForensicTruth");
            AddCandidatesFromFields(candidates, candidate, adaptive, "AdaptiveHorizonBoard");
            AddCandidatesFromFields(candidates, candidate, ev, "EvRankingBoard");
            AddCandidatesFromFields(candidates, candidate, mtc, "OosPassMtcProximityBoard");
            if ((object)session.NoLegalSlotRankedRejects != (object)lastRejectsText || lastRejectsDict == null)
            {
                lastRejectsText = session.NoLegalSlotRankedRejects;
                lastRejectsDict = ParseDelimited(lastRejectsText);
            }
            Dictionary<string, string> rejects = lastRejectsDict;

            if ((object)session.OosPassGapBoard != (object)lastGapText || lastGapDict == null)
            {
                lastGapText = session.OosPassGapBoard;
                lastGapDict = ParseDelimited(lastGapText);
            }
            Dictionary<string, string> gap = lastGapDict;

            if ((object)session.OosPassDryGateBoard != (object)lastDryText || lastDryDict == null)
            {
                lastDryText = session.OosPassDryGateBoard;
                lastDryDict = ParseDelimited(lastDryText);
            }
            Dictionary<string, string> dry = lastDryDict;

            if ((object)session.OosPassCardHydrationBoard != (object)lastHydrationText || lastHydrationDict == null)
            {
                lastHydrationText = session.OosPassCardHydrationBoard;
                lastHydrationDict = ParseDelimited(lastHydrationText);
            }
            Dictionary<string, string> hydration = lastHydrationDict;

            if ((object)session.LiquidityFirstOosMinerBoard != (object)lastLiquidityText || lastLiquidityDict == null)
            {
                lastLiquidityText = session.LiquidityFirstOosMinerBoard;
                lastLiquidityDict = ParseDelimited(lastLiquidityText);
            }
            Dictionary<string, string> liquidity = lastLiquidityDict;

            if ((object)session.EventStrengthQueueBoard != (object)lastEventText || lastEventDict == null)
            {
                lastEventText = session.EventStrengthQueueBoard;
                lastEventDict = ParseDelimited(lastEventText);
            }
            Dictionary<string, string> eventBoard = lastEventDict;

            AddCandidatesFromFields(candidates, candidate, rejects, "NoLegalSlotRankedRejects");
            AddCandidatesFromFields(candidates, candidate, gap, "OosPassGapBoard");
            AddCandidatesFromFields(candidates, candidate, dry, "OosPassDryGateBoard");
            AddCandidatesFromFields(candidates, candidate, hydration, "OosPassCardHydrationBoard");
            AddCandidatesFromFields(candidates, candidate, liquidity, "LiquidityFirstOosMinerBoard");
            AddCandidatesFromFields(candidates, candidate, eventBoard, "EventStrengthQueueBoard");
            return candidates;
        }

        private static void AddCandidatesFromFields(List<CandidateSnapshot> candidates, CandidateSnapshot basis, Dictionary<string, string> fields, string source)
        {
            if (fields == null || fields.Count == 0)
                return;
            foreach (KeyValuePair<string, string> pair in fields)
            {
                string key = pair.Key == null ? string.Empty : pair.Key.Trim().ToLowerInvariant();
                if (key.Length == 0)
                    continue;
                if (key == "current_target"
                    || key == "target"
                    || key == "best"
                    || key == "top"
                    || key == "candidate"
                    || key.StartsWith("rank", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith("r", StringComparison.OrdinalIgnoreCase))
                {
                    CandidateSnapshot candidate = BuildCandidateFromToken(basis, pair.Value, source);
                    if (candidate != null)
                    {
                        if (!AddCandidate(candidates, candidate))
                        {
                            CandidateSnapshotPool.Return(candidate);
                        }
                    }
                }
            }
        }

        private static CandidateSnapshot BuildCandidateFromToken(CandidateSnapshot basis, string token, string source)
        {
            string symbol;
            string side;
            string horizon;
            if (!TryParseCandidateToken(token, out symbol, out side, out horizon))
                return null;
            CandidateSnapshot candidate = CloneCandidate(basis);
            candidate.Symbol = symbol;
            candidate.IdeaSide = side;
            candidate.ExecutableSide = side;
            candidate.Horizon = horizon;
            candidate.Id = BuildKey(candidate.Symbol, candidate.ExecutableSide, candidate.Horizon);
            candidate.TriggerSource = FirstNonNone(source, candidate.TriggerSource, "RUNTIME_COMPATIBILITY_PROJECTION");
            candidate.TriggerReason = "SURFACE_TOKEN_" + source;
            candidate.LastEvaluatedUtc = DateTime.UtcNow;
            candidate.DataSource = source;
            candidate.IsCompatibilityFallback = true;
            if (basis == null || !string.Equals(candidate.Id, basis.Id, StringComparison.OrdinalIgnoreCase))
                ResetUnscopedCandidateEconomics(candidate);
            candidate.GateBlocker = BuildGateBlocker(candidate);
            candidate.SubmitAllowed = string.Equals(candidate.CurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.GateBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            candidate.IsPolicyApplied = true;
            return candidate;
        }

        private static void ResetUnscopedCandidateEconomics(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return;
            candidate.PriceReference = 0m;
            candidate.BookSnapshotUtc = DateTime.MinValue;
            candidate.BookBidPrice = 0m;
            candidate.BookAskPrice = 0m;
            candidate.EntryLimitPrice = 0m;
            candidate.Quantity = 0m;
            candidate.SizeUsdt = 0m;
            candidate.MinNotional = 0m;
            candidate.StepSize = 0m;
            candidate.TickSize = 0m;
            candidate.QuantityPrecision = 0;
            candidate.PricePrecision = 0;
            candidate.MaxRiskUsdt = 0m;
            candidate.SlotNotionalUsdt = 0m;
            candidate.RiskSizingVerdict = "RISK_SIZE_NOT_EVALUATED";
            candidate.RiskSizingBlocker = "SIZE";
            candidate.SizingSource = "UNSCOPED_COMPATIBILITY_TOKEN_REQUIRES_NATIVE_ECONOMICS";
            candidate.ExchangeFilterStatus = "EXCHANGE_FILTERS_UNKNOWN";
            candidate.ExchangeFilterRepairAction = "HYDRATE_TESTNET_FILTERS";
            candidate.ExpectedMoveBps = 0m;
            candidate.TotalCostBps = 0m;
            candidate.ExpectedNetBps = 0m;
            candidate.MoveToCostRatio = 0m;
            candidate.CostGapBps = 999999m;
            candidate.MakerFillAdmission = 0.5000m;
            candidate.CurrentBlocker = "HORIZON_TYPED_ECONOMICS_MISSING";
            candidate.GateBlocker = "HORIZON_TYPED_ECONOMICS_MISSING";
            candidate.NextAction = "HYDRATE_HORIZON_TYPED_ECONOMICS";
            candidate.EconomicsSource = "UNSCOPED_COMPATIBILITY_TOKEN_REQUIRES_NATIVE_ECONOMICS";
            candidate.IsPlaceholder = true;
            candidate.SubmitAllowed = false;
        }

        internal static CandidateSnapshot CloneCandidate(CandidateSnapshot source)
        {
            var candidate = CandidateSnapshotPool.Rent();
            if (source == null)
                return candidate;
            source.CopyTo(candidate);
            return candidate;
        }

        private static bool AddCandidate(List<CandidateSnapshot> candidates, CandidateSnapshot candidate)
        {
            if (candidates == null || candidate == null)
                return false;
            if (string.Equals(candidate.Id, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].Id, candidate.Id, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            candidates.Add(candidate);
            return true;
        }

        private static bool TryParseCandidateToken(string token, out string symbol, out string side, out string horizon)
        {
            symbol = "NONE";
            side = "NO_TRADE";
            horizon = "NONE";
            string safe = FirstNonNone(token, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            int openParen = safe.IndexOf('(');
            if (openParen >= 0)
            {
                int closeParen = safe.IndexOf(')', openParen);
                if (closeParen > openParen)
                {
                    safe = safe.Remove(openParen, closeParen - openParen + 1);
                }
                else
                {
                    safe = safe.Substring(0, openParen);
                }
            }
            int pipe = safe.IndexOf('|');
            if (pipe > 0)
                safe = safe.Substring(0, pipe);
            int colon = safe.IndexOf(':');
            if (colon > 0)
                safe = safe.Substring(0, colon);
            int eq = safe.IndexOf('=');
            if (eq >= 0 && eq + 1 < safe.Length)
                safe = safe.Substring(eq + 1);
            safe = safe.Trim().ToUpperInvariant();
            string[] parts = safe.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                return false;
            symbol = parts[0].Trim().ToUpperInvariant();
            side = NormalizeSide(parts[1]);
            horizon = NormalizeHorizon(parts[2]);
            return !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase);
        }

        public static CandidateTrace BuildTrace(CandidateSnapshot candidate)
        {
            var trace = new CandidateTrace();
            if (candidate == null)
                return trace;
            trace.CandidateId = candidate.Id;
            trace.TriggerSource = candidate.TriggerSource;
            trace.TriggerReason = candidate.TriggerReason;
            trace.FirstSeenUtc = candidate.FirstSeenUtc;
            trace.LastEvaluatedUtc = candidate.LastEvaluatedUtc;
            AddStep(trace, 1, "trigger", candidate.TriggerSource, "PASS", "NONE", "FORWARD_TO_POLICY");
            AddStep(trace, 2, "policy", candidate.PolicyVerdict, "PASS", "NONE", "FORWARD_TO_RISK_SIZING");
            AddStep(trace, 4, "risk_sizing", "source=" + Safe(candidate.SizingSource) + "|qty=" + Format(candidate.Quantity) + "|size=" + Format(candidate.SizeUsdt) + "|lev=" + candidate.Leverage.ToString(CultureInfo.InvariantCulture), IsRiskSizingPass(candidate) ? "PASS" : "FAIL", IsRiskSizingPass(candidate) ? "NONE" : "RISK_SIZE_NOT_DERIVABLE", "HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE");
            AddStep(trace, 5, "card_fields", "entry=" + Format(candidate.EntryLimitPrice) + "|qty=" + Format(candidate.Quantity) + "|size=" + Format(candidate.SizeUsdt), IsCardFieldsPass(candidate) ? "PASS" : "FAIL", IsCardFieldsPass(candidate) ? "NONE" : "CARD_INCOMPLETE_NON_EXECUTABLE", "BUILD_COMPLETE_DECISION_CARD_PROJECTION");
            AddStep(trace, 6, "book_post_only", "bid=" + Format(candidate.BookBidPrice) + "|ask=" + Format(candidate.BookAskPrice) + "|entry=" + Format(candidate.EntryLimitPrice), IsBookPostOnlyPass(candidate) ? "PASS" : "FAIL", IsBookPostOnlyPass(candidate) ? "NONE" : "BOOK_OR_POST_ONLY_BLOCKED", "HYDRATE_PRICE_REFERENCE");
            AddStep(trace, 7, "economics", "net=" + Format(candidate.ExpectedNetBps) + "|mtc=" + Format(candidate.MoveToCostRatio) + "|gap=" + Format(candidate.CostGapBps), IsEconomicsPass(candidate) ? "PASS" : "FAIL", IsEconomicsPass(candidate) ? "NONE" : "ECONOMICS_NOT_PASS", "SELECT_BEST_GLOBAL_HORIZON_OR_ROTATE");
            AddStep(trace, 8, "maker_precheck", "maker_fill=" + Format(candidate.MakerFillAdmission), (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired) ? "PASS" : "FAIL", (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired) ? "NONE" : "MAKER_FILL_ADMISSION_TOO_LOW", "REFRESH_BOOK_DEPTH_OR_ROTATE");
            AddStep(trace, 9, "exact_card_match", candidate.CurrentBlocker, string.Equals(candidate.CurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL", candidate.CurrentBlocker, candidate.NextAction);
            return trace;
        }

        internal static string BuildGateBlocker(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return "NO_CANDIDATE";
            if (candidate.IsPlaceholder
                || string.Equals(candidate.CurrentBlocker, "HORIZON_TYPED_ECONOMICS_MISSING", StringComparison.OrdinalIgnoreCase))
                return "HORIZON_TYPED_ECONOMICS_MISSING";
            if (!string.Equals(candidate.ExposureVerdict, "FLAT_OR_NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.ExposureVerdict, "KNOWN_OWN_MANAGED", StringComparison.OrdinalIgnoreCase))
                return "EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN";
            // OOS validation removed per operator
            if (string.Equals(candidate.RiskSizingVerdict, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase))
                return "RISK_SIZE_NOT_DERIVABLE";
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)
                return "CARD_INCOMPLETE_NON_EXECUTABLE";
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return "BOOK_SNAPSHOT_MISSING";
            System.DateTime now = CandidateUniverseBuilder.CurrentTimeUtc;
            if (now == System.DateTime.MinValue)
                now = System.DateTime.UtcNow;
            if (candidate.BookSnapshotUtc != System.DateTime.MinValue
                && (now - candidate.BookSnapshotUtc).TotalSeconds > 15.0)
                return "BOOK_TICKER_STALE";
            if (string.Equals(candidate.ExecutableSide, "LONG", StringComparison.OrdinalIgnoreCase)
                && candidate.EntryLimitPrice >= candidate.BookAskPrice)
                return "POST_ONLY_PRICE_WOULD_CROSS_SPREAD";
            if (string.Equals(candidate.ExecutableSide, "SHORT", StringComparison.OrdinalIgnoreCase)
                && candidate.EntryLimitPrice <= candidate.BookBidPrice)
                return "POST_ONLY_PRICE_WOULD_CROSS_SPREAD";
            if (candidate.ExpectedNetBps <= 0m)
                return "EXPECTED_NET_NOT_POSITIVE";
            if (candidate.MoveToCostRatio < CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio)
                return "MTC_BELOW_PRIORITY";
            if (candidate.CostGapBps > 0m)
                return "COST_GAP_POSITIVE";
            if (candidate.MakerFillAdmission < candidate.MinMakerFillAdmissionRequired)
                return "MAKER_FILL_ADMISSION_TOO_LOW";
            return "NONE";
        }

        internal static Dictionary<string, string> ParseDelimited(string value)
        {
            return KernelText.ParseDelimited(value);
        }

        internal static string Get(Dictionary<string, string> fields, string key)
        {
            string value;
            if (fields != null && fields.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value))
                return value;
            return "NONE";
        }

        internal static string FirstNonNone(params string[] values)
        {
            if (values == null)
                return "NONE";
            for (int i = 0; i < values.Length; i++)
            {
                string value = values[i];
                if (string.IsNullOrWhiteSpace(value))
                    continue;
                string trimmed = value.Trim();
                if (string.Equals(trimmed, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    continue;
                return trimmed;
            }
            return "NONE";
        }

        internal static decimal FirstNonZero(params decimal[] values)
        {
            if (values == null)
                return 0m;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] != 0m)
                    return values[i];
            }
            return 0m;
        }

        internal static int FirstNonZeroInt(params int[] values)
        {
            if (values == null)
                return 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] != 0)
                    return values[i];
            }
            return 0;
        }

        internal static decimal FirstNumber(decimal? first, decimal? second, decimal? third, decimal? fourth, decimal fallback)
        {
            if (first.HasValue)
                return first.Value;
            if (second.HasValue)
                return second.Value;
            if (third.HasValue)
                return third.Value;
            if (fourth.HasValue)
                return fourth.Value;
            return fallback;
        }

        internal static decimal ParseDecimal(string value)
        {
            decimal parsed;
            if (decimal.TryParse(FirstNonNone(value, "0"), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return 0m;
        }

        internal static decimal? ParseNullableDecimal(string value)
        {
            decimal parsed;
            if (decimal.TryParse(FirstNonNone(value, "NONE"), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return null;
        }

        internal static string NormalizeSide(string side)
        {
            string safe = FirstNonNone(side, "NO_TRADE").ToUpperInvariant();
            if (string.Equals(safe, "BUY", StringComparison.OrdinalIgnoreCase))
                return "LONG";
            if (string.Equals(safe, "SELL", StringComparison.OrdinalIgnoreCase))
                return "SHORT";
            return safe;
        }

        internal static string NormalizeHorizon(string horizon)
        {
            string safe = FirstNonNone(horizon, "NONE").ToLowerInvariant();
            if (safe.EndsWith("m", StringComparison.OrdinalIgnoreCase) || safe.EndsWith("h", StringComparison.OrdinalIgnoreCase))
                return safe;
            return "NONE";
        }

        internal static string BuildKey(string symbol, string side, string horizon)
        {
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return symbol + "_" + side + "_" + horizon;
        }



        internal static string Safe(string value)
        {
            return FirstNonNone(value, "NONE").Replace("|", "_").Replace(";", "_").Replace("~", "_").Replace("\r", " ").Replace("\n", " ");
        }

        internal static string Format(decimal value)
        {
            return value.ToString("F4", CultureInfo.InvariantCulture);
        }

        private static bool IsEconomicsPass(CandidateSnapshot candidate)
        {
            return candidate != null && candidate.ExpectedNetBps > 0m && candidate.MoveToCostRatio >= CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio && candidate.CostGapBps <= 0m;
        }

        private static bool IsCardFieldsPass(CandidateSnapshot candidate)
        {
            return candidate != null && candidate.EntryLimitPrice > 0m && candidate.Quantity > 0m && candidate.SizeUsdt > 0m && candidate.Leverage > 0;
        }

        private static bool IsRiskSizingPass(CandidateSnapshot candidate)
        {
            return candidate != null
                && !string.Equals(candidate.RiskSizingVerdict, "RISK_SIZE_NOT_DERIVABLE", StringComparison.OrdinalIgnoreCase)
                && candidate.Quantity > 0m
                && candidate.SizeUsdt > 0m
                && candidate.Leverage > 0;
        }

        private static bool IsBookPostOnlyPass(CandidateSnapshot candidate)
        {
            if (candidate == null || candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m || candidate.EntryLimitPrice <= 0m)
                return false;
            if (string.Equals(candidate.ExecutableSide, "LONG", StringComparison.OrdinalIgnoreCase))
                return candidate.EntryLimitPrice < candidate.BookAskPrice;
            if (string.Equals(candidate.ExecutableSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                return candidate.EntryLimitPrice > candidate.BookBidPrice;
            return false;
        }

        private static DateTime ParseDate(string value, DateTime fallback)
        {
            DateTime parsed;
            if (DateTime.TryParse(FirstNonNone(value, "NONE"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed))
                return parsed.ToUniversalTime();
            return fallback;
        }

        private static int ParseInt(string value)
        {
            int parsed;
            if (int.TryParse(FirstNonNone(value, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return 0;
        }

        private static void AddStep(CandidateTrace trace, int index, string gate, string input, string verdict, string blocker, string repair)
        {
            var step = new CandidateTraceStep();
            step.StepIndex = index;
            step.GateName = gate;
            step.StartedUtc = trace.LastEvaluatedUtc;
            step.FinishedUtc = trace.LastEvaluatedUtc;
            step.DurationMs = 0;
            step.InputSummary = input;
            step.Verdict = verdict;
            step.Blocker = blocker;
            step.RepairAction = repair;
            step.EvidenceSource = FirstNonNone(trace.TriggerSource, "RuntimeCompatibilityProjection");
            trace.Steps.Add(step);
        }
    }
}
