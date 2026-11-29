using System;
using System.Collections.Generic;
using System.Globalization;

namespace Apex.Domains.DecisionKernel
{
    internal static class KernelText
    {
        [System.ThreadStatic]
        private static string[] CachedTexts;
        [System.ThreadStatic]
        private static Dictionary<string, string>[] CachedDicts;
        [System.ThreadStatic]
        private static int cacheIndex;

        public static void ClearCache()
        {
        }

        internal static Dictionary<string, string> ParseDelimited(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (CachedTexts == null)
            {
                CachedTexts = new string[16];
                CachedDicts = new Dictionary<string, string>[16];
            }

            for (int i = 0; i < 16; i++)
            {
                if (CachedTexts[i] != null && ((object)CachedTexts[i] == (object)value || string.Equals(CachedTexts[i], value, StringComparison.Ordinal)))
                {
                    return CachedDicts[i];
                }
            }

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            char delimiter = value.IndexOf("~", StringComparison.Ordinal) >= 0 ? '~' : (value.IndexOf("|", StringComparison.Ordinal) >= 0 ? '|' : ';');
            string[] parts = value.Split(new[] { delimiter }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                int eq = part.IndexOf('=');
                int colon = part.IndexOf(':');
                int split = eq >= 0 && (colon < 0 || eq < colon) ? eq : colon;
                if (split <= 0)
                    continue;
                string key = part.Substring(0, split).Trim();
                string item = part.Substring(split + 1).Trim();
                if (!result.ContainsKey(key))
                    result[key] = item;
            }

            CachedTexts[cacheIndex] = value;
            CachedDicts[cacheIndex] = result;
            cacheIndex = (cacheIndex + 1) % 16;

            return result;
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
            if (value == 0m) return "0.0000";
            if (value == 1m) return "1.0000";
            return value.ToString("F4", CultureInfo.InvariantCulture);
        }

        internal static CandidateSnapshot CloneCandidate(CandidateSnapshot source)
        {
            var candidate = CandidateSnapshotPool.Rent();
            if (source == null)
                return candidate;
            source.CopyTo(candidate);
            return candidate;
        }

        internal static string BuildGateBlocker(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return "NO_CANDIDATE";
            if (candidate.IsPlaceholder
                || candidate.CurrentBlocker == "HORIZON_TYPED_ECONOMICS_MISSING")
                return "HORIZON_TYPED_ECONOMICS_MISSING";
            if (candidate.ExposureVerdict != "FLAT_OR_NONE"
                && candidate.ExposureVerdict != "KNOWN_OWN_MANAGED")
                return "EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN";
            // OOS Validation logic removed per operator instruction
            if (candidate.RiskSizingVerdict == "RISK_SIZE_NOT_DERIVABLE")
                return "RISK_SIZE_NOT_DERIVABLE";
            if (candidate.ExchangeFilterStatus != "EXCHANGE_FILTERS_READY")
                return "EXCHANGE_FILTERS_NOT_READY";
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
            if (candidate.ExecutableSide == "LONG"
                && candidate.EntryLimitPrice >= candidate.BookAskPrice)
                return "POST_ONLY_PRICE_WOULD_CROSS_SPREAD";
            if (candidate.ExecutableSide == "SHORT"
                && candidate.EntryLimitPrice <= candidate.BookBidPrice)
                return "POST_ONLY_PRICE_WOULD_CROSS_SPREAD";
            if (candidate.ExpectedNetBps <= 0m)
                return "EXPECTED_NET_NOT_POSITIVE";
            // Per-horizon Expected Move floor from CandidateVectorPolicy (loaded from discovery_policy.json)
            decimal expectedMoveFloor = CandidateVectorPolicy.GetExpectedMoveFloor(candidate.Horizon ?? "");
            if (candidate.ExpectedMoveBps < expectedMoveFloor)
                return "EXPECTED_MOVE_TOO_SMALL";
            decimal effectiveMinMtc = CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio;
            decimal effectiveMinMakerFill = candidate.MinMakerFillAdmissionRequired;

            // Compute isLowVol and isTrending
            decimal blockerMidPrice = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            decimal blockerAtrVal = 0m;
            {
                blockerAtrVal = blockerMidPrice > 0m ? VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, blockerMidPrice) : 0m;
                if (blockerAtrVal <= 0m && blockerMidPrice > 0m)
                {
                    blockerAtrVal = VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, blockerMidPrice);
                }
            }
            bool blockerIsLowVol = blockerAtrVal < 15.0m;
            string regime = (candidate.Symbol != null && candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)
                ? MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon)
                : "UNKNOWN";
            // Choppy/Ranging regime confidence block removed per operator instruction
            bool isTrending = string.Equals(regime, "TRENDING_UP", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, "TRENDING_DOWN", System.StringComparison.OrdinalIgnoreCase);

            bool blockerIsTestnetOrProbation = string.Equals(candidate.MainnetState, "LOCKED_NO_PROOF", System.StringComparison.OrdinalIgnoreCase);

            if (candidate.MoveToCostRatio < effectiveMinMtc)
                return "MTC_BELOW_PRIORITY";

            if (candidate.CostGapBps > 0m)
                return "COST_GAP_POSITIVE";

            if (candidate.MakerFillAdmission < effectiveMinMakerFill)
                return "MAKER_FILL_ADMISSION_TOO_LOW";

            string microBlocker = MicrostructureFilters.Evaluate(candidate);
            if (microBlocker != "NONE")
                return microBlocker;

            return "NONE";
        }

        internal static CandidateTrace BuildTrace(CandidateSnapshot candidate)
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
            AddStep(trace, 3, "risk_sizing", "source=" + Safe(candidate.SizingSource) + "|qty=" + Format(candidate.Quantity) + "|size=" + Format(candidate.SizeUsdt) + "|lev=" + candidate.Leverage.ToString(CultureInfo.InvariantCulture), IsRiskSizingPass(candidate) ? "PASS" : "FAIL", IsRiskSizingPass(candidate) ? "NONE" : "RISK_SIZE_NOT_DERIVABLE", "HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE");
            AddStep(trace, 4, "exchange_filters", "status=" + Safe(candidate.ExchangeFilterStatus) + "|step=" + Format(candidate.StepSize) + "|tick=" + Format(candidate.TickSize) + "|min_notional=" + Format(candidate.MinNotional), IsExchangeFiltersPass(candidate) ? "PASS" : "FAIL", IsExchangeFiltersPass(candidate) ? "NONE" : "EXCHANGE_FILTERS_NOT_READY", "HYDRATE_TESTNET_FILTERS");
            AddStep(trace, 5, "card_fields", "entry=" + Format(candidate.EntryLimitPrice) + "|qty=" + Format(candidate.Quantity) + "|size=" + Format(candidate.SizeUsdt), IsCardFieldsPass(candidate) ? "PASS" : "FAIL", IsCardFieldsPass(candidate) ? "NONE" : "CARD_INCOMPLETE_NON_EXECUTABLE", "BUILD_COMPLETE_DECISION_CARD_PROJECTION");
            AddStep(trace, 6, "book_post_only", "bid=" + Format(candidate.BookBidPrice) + "|ask=" + Format(candidate.BookAskPrice) + "|entry=" + Format(candidate.EntryLimitPrice), IsBookPostOnlyPass(candidate) ? "PASS" : "FAIL", IsBookPostOnlyPass(candidate) ? "NONE" : "BOOK_OR_POST_ONLY_BLOCKED", "HYDRATE_PRICE_REFERENCE");
            AddStep(trace, 7, "economics", "net=" + Format(candidate.ExpectedNetBps) + "|mtc=" + Format(candidate.MoveToCostRatio) + "|gap=" + Format(candidate.CostGapBps), IsEconomicsPass(candidate) ? "PASS" : "FAIL", IsEconomicsPass(candidate) ? "NONE" : "ECONOMICS_NOT_PASS", "SELECT_BEST_GLOBAL_HORIZON_OR_ROTATE");
            AddStep(trace, 8, "maker_precheck", "maker_fill=" + Format(candidate.MakerFillAdmission), (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired) ? "PASS" : "FAIL", (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired) ? "NONE" : "MAKER_FILL_ADMISSION_TOO_LOW", "REFRESH_BOOK_DEPTH_OR_ROTATE");
            string microBlocker = MicrostructureFilters.Evaluate(candidate);
            bool microPassed = string.Equals(microBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            AddStep(trace, 9, "microstructure", "obi=" + Format(candidate.OrderBookImbalance) + "|cvd=" + Format(candidate.CumulativeVolumeDelta), microPassed ? "PASS" : "FAIL", microBlocker, microPassed ? "NONE" : "CANCEL_OR_BLOCK_TOXIC_PRESSURE");
            AddStep(trace, 10, "exact_card_match", candidate.CurrentBlocker, string.Equals(candidate.CurrentBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL", candidate.CurrentBlocker, candidate.NextAction);
            return trace;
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

        private static bool IsExchangeFiltersPass(CandidateSnapshot candidate)
        {
            return candidate != null
                && string.Equals(candidate.ExchangeFilterStatus, "EXCHANGE_FILTERS_READY", StringComparison.OrdinalIgnoreCase);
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
            step.EvidenceSource = FirstNonNone(trace.TriggerSource, "KernelText");
            trace.Steps.Add(step);
        }

        private static readonly Dictionary<string, string> MakerRouteSymbolCache = new Dictionary<string, string>();
        private static readonly object MakerRouteSymbolCacheLock = new object();

        public static string NormalizeMakerRouteSymbol(string symbol)
        {
            if (symbol == null)
            {
                return "NONE";
            }
            string cached;
            lock (MakerRouteSymbolCacheLock)
            {
                if (MakerRouteSymbolCache.TryGetValue(symbol, out cached))
                {
                    return cached;
                }
            }

            string safe = symbol.Trim().ToUpperInvariant();
            int equals = safe.IndexOf('=');
            if (equals >= 0 && equals + 1 < safe.Length)
                safe = safe.Substring(equals + 1).Trim().ToUpperInvariant();
            int colon = safe.IndexOf(':');
            if (colon > 0)
                safe = safe.Substring(0, colon).Trim().ToUpperInvariant();
            safe = safe.Replace(' ', '_');
            string[] parts = safe.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && parts[0].EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                safe = parts[0];

            lock (MakerRouteSymbolCacheLock)
            {
                MakerRouteSymbolCache[symbol] = safe;
            }
            return safe;
        }
    }
}
