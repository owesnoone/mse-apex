using System;
using System.Globalization;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    public static class ExchangeFeeModelService
    {
        public const string FeeModelVersion = "BINANCE_FUTURES_ACCOUNT_FEE_V1";
        public const string FeeSource = "ACCOUNT_FEE_TIER_REGULAR_USER_BNB_10_OFF";
        private static readonly string[] KnownMainnetUsdcPerpetualSymbols = new[]
        {
            "1000BONKUSDC", "1000PEPEUSDC", "1000SHIBUSDC", "AAVEUSDC", "ADAUSDC", "ARBUSDC",
            "AVAXUSDC", "BCHUSDC", "BIOUSDC", "BNBUSDC", "BOMEUSDC", "BTCUSDC", "CRVUSDC",
            "DOGEUSDC", "ENAUSDC", "ETHFIUSDC", "ETHUSDC", "FILUSDC", "HBARUSDC", "IPUSDC",
            "KAITOUSDC", "LINKUSDC", "LTCUSDC", "NEARUSDC", "NEOUSDC", "ORDIUSDC", "PENGUUSDC",
            "PNUTUSDC", "SOLUSDC", "SUIUSDC", "TIAUSDC", "TRUMPUSDC", "UNIUSDC", "WIFUSDC",
            "WLDUSDC", "WLFIUSDC", "XRPUSDC", "ZECUSDC"
        };

        public static bool IsMainnet { get; set; }

        private static readonly object cacheLock = new object();
        private static readonly System.Collections.Generic.Dictionary<string, Tuple<decimal, decimal>> feeCache =
            new System.Collections.Generic.Dictionary<string, Tuple<decimal, decimal>>(StringComparer.OrdinalIgnoreCase);

        public static void UpdateDynamicFees(string symbol, decimal makerRate, decimal takerRate)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return;
            string key = symbol.Trim().ToUpperInvariant();
            lock (cacheLock)
            {
                feeCache[key] = Tuple.Create(makerRate, takerRate);
            }
        }

        public static decimal GetTakerFeeRate(string symbol)
        {
            if (!string.IsNullOrWhiteSpace(symbol))
            {
                string key = symbol.Trim().ToUpperInvariant();
                lock (cacheLock)
                {
                    Tuple<decimal, decimal> rates;
                    if (feeCache.TryGetValue(key, out rates))
                    {
                        return rates.Item2;
                    }
                }
            }

            return IsUsdcSymbol(symbol) ? 0.00036m : 0.00045m;
        }

        public static decimal GetMakerFeeRate(string symbol)
        {
            if (!string.IsNullOrWhiteSpace(symbol))
            {
                string key = symbol.Trim().ToUpperInvariant();
                lock (cacheLock)
                {
                    Tuple<decimal, decimal> rates;
                    if (feeCache.TryGetValue(key, out rates))
                    {
                        return rates.Item1;
                    }
                }
            }

            // Binance USDT-M Futures regular user maker fee (0.0200%) with 10% BNB discount = 0.0180% = 1.8 bps.
            return 0.00018m;
        }

        public static decimal GetSingleLegTakerFeeRate(string symbol)
        {
            return GetTakerFeeRate(symbol);
        }

        public static decimal GetRoundTripTakerFeeRate(string symbol)
        {
            return GetTakerFeeRate(symbol) * 2m;
        }

        public static decimal GetRoundTripMakerFeeRate(string symbol)
        {
            return GetMakerFeeRate(symbol) * 2m;
        }

        public static decimal GetSingleLegTakerFeeBps(string symbol)
        {
            return Math.Round(GetSingleLegTakerFeeRate(symbol) * 10000m, 4);
        }

        public static decimal GetRoundTripTakerFeeBps(string symbol)
        {
            return Math.Round(GetRoundTripTakerFeeRate(symbol) * 10000m, 4);
        }

        public static decimal GetRoundTripMakerFeeBps(string symbol)
        {
            return Math.Round(GetRoundTripMakerFeeRate(symbol) * 10000m, 4);
        }

        public static decimal EstimateTakerFeeCostUsdt(decimal notional, string symbol, bool roundTrip)
        {
            if (notional <= 0m)
                return 0m;
            decimal rate = roundTrip ? GetRoundTripTakerFeeRate(symbol) : GetSingleLegTakerFeeRate(symbol);
            return Math.Round(notional * rate, 4);
        }

        public static string BuildFeeModelProof(string symbol)
        {
            var inv = CultureInfo.InvariantCulture;
            string safeSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim().ToUpperInvariant();
            FeeRouteOptimization route = BuildFeeRouteOptimization(safeSymbol, 0m, 0m);
            return "fee_model_version=" + FeeModelVersion
                + ";fee_source=" + FeeSource
                + ";fee_symbol=" + safeSymbol
                + ";maker_fee_rate=" + GetMakerFeeRate(safeSymbol).ToString("F6", inv)
                + ";taker_fee_rate=" + GetTakerFeeRate(safeSymbol).ToString("F6", inv)
                + ";bnb_fee_discount_pct=10.0000"
                + ";round_trip_taker_fee_bps=" + GetRoundTripTakerFeeBps(safeSymbol).ToString("F4", inv)
                + ";best_fee_route=" + route.Route
                + ";best_fee_route_symbol=" + route.Symbol
                + ";best_fee_route_style=" + route.Style
                + ";best_fee_route_round_trip_fee_bps=" + route.RoundTripFeeBps.ToString("F4", inv)
                + ";native_taker_round_trip_fee_bps=" + route.NativeTakerRoundTripFeeBps.ToString("F4", inv)
                + ";fee_route_savings_bps=" + route.SavingsBps.ToString("F4", inv)
                + ";fee_route_projection_state=" + route.ProjectionState
                + ";fee_route_blocker=" + route.Blocker
                + ";execution_policy=" + route.ExecutionPolicy
                + ";quote_route_universe=" + route.QuoteRouteUniverse
                + ";best_execution_route=" + route.Route
                + ";best_execution_symbol=" + route.Symbol
                + ";best_execution_quote=" + route.Quote
                + ";best_execution_order_style=" + route.Style
                + ";maker_expected_net=" + route.MakerExpectedNet.ToString("F4", inv)
                + ";taker_expected_net=" + route.TakerExpectedNet.ToString("F4", inv)
                + ";maker_fill_probability=" + route.MakerFillProbability
                + ";maker_route_proof_state=" + route.MakerRouteProofState
                + ";maker_route_observed_samples=" + route.MakerRouteObservedSamples.ToString(inv)
                + ";maker_route_required_samples=" + route.MakerRouteRequiredSamples.ToString(inv)
                + ";maker_route_proof_blocker=" + route.MakerRouteProofBlocker
                + ";maker_route_next_action=" + route.MakerRouteNextAction
                + ";taker_fallback_allowed=" + route.TakerFallbackAllowed
                + ";taker_fallback_reason=" + route.TakerFallbackReason
                + ";route_selection_state=" + route.ProjectionState
                + ";route_selection_action=" + route.SelectionAction
                + ";route_selection_blocker=" + route.Blocker
                + ";analysis_market=MAINNET_PUBLIC_DATA"
                + ";execution_market=TESTNET_ONLY_MAINNET_LOCKED";
        }

        public static CapitalGrowthGovernorDto BuildCapitalGrowthGovernor(
            string blocker,
            string nextAction,
            int readyEdges,
            string executionFeasible,
            string mainnetState,
            string candidate,
            decimal moveToCostRatio,
            decimal moveToCostRequired,
            decimal candidateWeeklyGrowthPct,
            decimal makerFillProbability,
            int makerRouteObservedSamples,
            int makerRouteRequiredSamples)
        {
            bool feasible = string.Equals(executionFeasible, "true", StringComparison.OrdinalIgnoreCase);
            bool mainnetLocked = string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
            FeeRouteOptimization route = BuildFeeRouteOptimization(ExtractCandidateSymbol(candidate), moveToCostRatio, moveToCostRequired, makerFillProbability, makerRouteObservedSamples, makerRouteRequiredSamples, mainnetState);
            string effectiveBlocker = NormalizeGrowthInputBlocker(blocker, route.Blocker, moveToCostRatio, moveToCostRequired);
            string growthBlocker = BuildGrowthBlocker(effectiveBlocker, readyEdges, feasible, mainnetLocked, moveToCostRatio, moveToCostRequired);
            if (string.Equals(growthBlocker, "EXECUTION_GATES_NOT_READY", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(route.Blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                growthBlocker = route.Blocker;
            string growthNextAction = BuildGrowthNextAction(growthBlocker, nextAction);
            string state = string.Equals(growthBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                ? "CAPITAL_GROWTH_TARGET_READY_TESTNET_ONLY"
                : "CAPITAL_GROWTH_TARGET_BLOCKED_BY_" + growthBlocker;
            decimal weeklyGap = Math.Round(5.0000m - Math.Max(0m, candidateWeeklyGrowthPct), 4);
            if (weeklyGap < 0m)
                weeklyGap = 0m;
            return new CapitalGrowthGovernorDto
            {
                State = state,
                WeeklyTargetPct = 5.0000m,
                DailyTargetPct = 0.6975m,
                MonthlyProjectedPct = 23.5650m,
                FeeModelVersion = FeeModelVersion,
                FeeSource = FeeSource,
                BnbFeeDiscountPct = 10.0000m,
                AnalysisMarket = "MAINNET_PUBLIC_DATA",
                ExecutionMarket = "TESTNET_ONLY_MAINNET_LOCKED",
                CurrentBlocker = string.IsNullOrWhiteSpace(blocker) ? "NONE" : blocker,
                NextAction = string.IsNullOrWhiteSpace(nextAction) ? "FIX_EXACT_BLOCKER" : nextAction,
                RequiredState = "PROVE_EDGE_AFTER_MAINNET_FEES_BEFORE_ANY_SCALE",
                MainnetSwitchVerdict = "LOCKED_NO_PROOF",
                GrowthBlocker = growthBlocker,
                GrowthNextAction = growthNextAction,
                Candidate = string.IsNullOrWhiteSpace(candidate) ? "NONE" : candidate,
                CandidateMoveToCostRatio = Math.Round(moveToCostRatio, 4),
                CandidateMoveToCostRequired = Math.Round(moveToCostRequired, 4),
                CandidateWeeklyGrowthPct = Math.Round(candidateWeeklyGrowthPct, 4),
                WeeklyTargetGapPct = weeklyGap,
                BestFeeRoute = route.Route,
                BestFeeRouteSymbol = route.Symbol,
                BestFeeRouteStyle = route.Style,
                BestFeeRouteRoundTripFeeBps = route.RoundTripFeeBps,
                NativeTakerRoundTripFeeBps = route.NativeTakerRoundTripFeeBps,
                FeeRouteSavingsBps = route.SavingsBps,
                FeeRouteProjectionState = route.ProjectionState,
                FeeRouteBlocker = route.Blocker,
                ExecutionPolicy = route.ExecutionPolicy,
                QuoteRouteUniverse = route.QuoteRouteUniverse,
                BestExecutionRoute = route.Route,
                BestExecutionSymbol = route.Symbol,
                BestExecutionQuote = route.Quote,
                BestExecutionOrderStyle = route.Style,
                MakerExpectedNet = route.MakerExpectedNet,
                TakerExpectedNet = route.TakerExpectedNet,
                MakerFillProbability = route.MakerFillProbability,
                MakerRouteProofState = route.MakerRouteProofState,
                MakerRouteObservedSamples = route.MakerRouteObservedSamples,
                MakerRouteRequiredSamples = route.MakerRouteRequiredSamples,
                MakerRouteProofBlocker = route.MakerRouteProofBlocker,
                MakerRouteNextAction = route.MakerRouteNextAction,
                TakerFallbackAllowed = route.TakerFallbackAllowed,
                TakerFallbackReason = route.TakerFallbackReason,
                RouteSelectionState = route.ProjectionState,
                RouteSelectionAction = route.SelectionAction,
                RouteSelectionBlocker = route.Blocker
            };
        }

        private static string NormalizeGrowthInputBlocker(string blocker, string routeBlocker, decimal moveToCostRatio, decimal moveToCostRequired)
        {
            string exact = string.IsNullOrWhiteSpace(blocker) ? "NONE" : blocker.Trim().ToUpperInvariant();
            decimal required = moveToCostRequired <= 0m ? Apex.Domains.DecisionKernel.CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio : moveToCostRequired;
            bool mtcPass = moveToCostRatio >= required;
            if (mtcPass && string.Equals(exact, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(routeBlocker) && !string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return routeBlocker;
                return "NONE";
            }
            return exact;
        }

        private sealed class FeeRouteOptimization
        {
            public string Route { get; set; }
            public string Symbol { get; set; }
            public string Style { get; set; }
            public decimal RoundTripFeeBps { get; set; }
            public decimal NativeTakerRoundTripFeeBps { get; set; }
            public decimal SavingsBps { get; set; }
            public string ProjectionState { get; set; }
            public string SelectionAction { get; set; }
            public string Blocker { get; set; }
            public string ExecutionPolicy { get; set; }
            public string QuoteRouteUniverse { get; set; }
            public string Quote { get; set; }
            public decimal MakerExpectedNet { get; set; }
            public decimal TakerExpectedNet { get; set; }
            public string MakerFillProbability { get; set; }
            public string MakerRouteProofState { get; set; }
            public int MakerRouteObservedSamples { get; set; }
            public int MakerRouteRequiredSamples { get; set; }
            public string MakerRouteProofBlocker { get; set; }
            public string MakerRouteNextAction { get; set; }
            public string TakerFallbackAllowed { get; set; }
            public string TakerFallbackReason { get; set; }
        }

        private static FeeRouteOptimization BuildFeeRouteOptimization(string symbol, decimal moveToCostRatio, decimal moveToCostRequired)
        {
            return BuildFeeRouteOptimization(symbol, moveToCostRatio, moveToCostRequired, 0m, 0, 10, "LOCKED_NO_PROOF");
        }

        private static FeeRouteOptimization BuildFeeRouteOptimization(string symbol, decimal moveToCostRatio, decimal moveToCostRequired, decimal makerFillProbability)
        {
            return BuildFeeRouteOptimization(symbol, moveToCostRatio, moveToCostRequired, makerFillProbability, 0, 10, "LOCKED_NO_PROOF");
        }

        private static FeeRouteOptimization BuildFeeRouteOptimization(string symbol, decimal moveToCostRatio, decimal moveToCostRequired, decimal makerFillProbability, int makerRouteObservedSamples, int makerRouteRequiredSamples)
        {
            return BuildFeeRouteOptimization(symbol, moveToCostRatio, moveToCostRequired, makerFillProbability, makerRouteObservedSamples, makerRouteRequiredSamples, "LOCKED_NO_PROOF");
        }

        private static FeeRouteOptimization BuildFeeRouteOptimization(string symbol, decimal moveToCostRatio, decimal moveToCostRequired, decimal makerFillProbability, int makerRouteObservedSamples, int makerRouteRequiredSamples, string mainnetState)
        {
            var inv = CultureInfo.InvariantCulture;
            string safeSymbol = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim().ToUpperInvariant();
            if (!IsRoutablePerpetualSymbol(safeSymbol))
                return BuildNoFeeRoute("NO_VALID_EXECUTION_SYMBOL");
            string usdtSymbol = ToQuoteSymbol(safeSymbol, "USDT");
            string usdcSymbol = ToQuoteSymbol(safeSymbol, "USDC");
            bool usdcRouteAvailable = IsKnownMainnetUsdcPerpetual(usdcSymbol);
            decimal nativeTaker = GetRoundTripTakerFeeBps(safeSymbol);
            decimal nativeMaker = GetRoundTripMakerFeeRate(safeSymbol) * 10000m;
            decimal usdcMaker = GetRoundTripMakerFeeRate(usdcSymbol) * 10000m;
            if (safeSymbol.EndsWith("USDC", StringComparison.OrdinalIgnoreCase))
                return BuildNoFeeRoute("USDC_ROUTE_FROZEN_BY_OPERATOR");

            string route = "USDT_MAKER";
            string routeSymbol = usdtSymbol;
            string quote = "USDT";
            string style = "MAKER_POST_ONLY";
            decimal routeBps = nativeMaker;
            string blocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";

            decimal savings = Math.Max(0m, nativeTaker - routeBps);
            string projectionState = "MAKER_FIRST_ROUTE_SELECTED_REQUIRES_LIVE_ROUTE_PROOF";
            string action = "SELECT_BEST_EXECUTION_ROUTE";
            decimal boundedMakerFill = Math.Max(0m, Math.Min(1m, makerFillProbability));
            string routeProofState = "MAKER_ROUTE_PROOF_REQUIRED";
            string routeProofBlocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
            string routeProofNextAction = "COLLECT_MAKER_ROUTE_PROOF";
            int requiredSamples = makerRouteRequiredSamples <= 0 ? 10 : makerRouteRequiredSamples;
            int observedSamples = Math.Max(0, Math.Min(requiredSamples, makerRouteObservedSamples));
            bool enoughRouteProof = observedSamples >= requiredSamples;
            if (!enoughRouteProof && observedSamples > 0)
            {
                routeProofState = "MAKER_ROUTE_PROOF_COLLECTING";
                routeProofBlocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
            }
            if (enoughRouteProof && boundedMakerFill >= Apex.Domains.DecisionKernel.CandidateUniverseBuilder.GetMinMakerFillAdmission())
            {
                blocker = "NONE";
                projectionState = "MAKER_FIRST_ROUTE_PROVEN";
                action = "USE_MAKER_FIRST_ROUTE_SELECTION";
                routeProofState = "MAKER_ROUTE_PROOF_ADMITTED";
                routeProofBlocker = "NONE";
                routeProofNextAction = "USE_MAKER_FIRST_ROUTE_SELECTION";
            }
            else if (enoughRouteProof)
            {
                blocker = "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE";
                projectionState = "MAKER_FIRST_ROUTE_PARTIAL_FILL_PROOF";
                routeProofState = "MAKER_ROUTE_PARTIAL_PROOF_BELOW_ADMISSION";
                routeProofBlocker = blocker;
                routeProofNextAction = "ROTATE_TO_BETTER_MAKER_SYMBOL";
                action = "ROTATE_TO_BETTER_MAKER_SYMBOL";
            }
            else if (!enoughRouteProof)
            {
                blocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
                projectionState = observedSamples > 0
                    ? "MAKER_FIRST_ROUTE_PROOF_COLLECTING"
                    : "MAKER_FIRST_ROUTE_SELECTED_REQUIRES_LIVE_ROUTE_PROOF";
            }
            if (moveToCostRequired > 0m && moveToCostRatio > 0m && moveToCostRatio < moveToCostRequired)
            {
                decimal gap = moveToCostRequired - moveToCostRatio;
                if (gap <= 0.0100m && savings > 0m)
                {
                    projectionState = "MTC_NEAR_PASS_MAKER_FIRST_ROUTE_CAN_PASS_IF_FILL_PROVEN";
                    action = "USE_MAKER_FIRST_ROUTE_SELECTION";
                }
            }


            return new FeeRouteOptimization
            {
                Route = route,
                Symbol = routeSymbol,
                Style = style,
                RoundTripFeeBps = Math.Round(routeBps, 4),
                NativeTakerRoundTripFeeBps = Math.Round(nativeTaker, 4),
                SavingsBps = Math.Round(savings, 4),
                ProjectionState = projectionState,
                SelectionAction = action,
                Blocker = blocker,
                ExecutionPolicy = "POST_ONLY_MAKER_FIRST",
                QuoteRouteUniverse = "USDT_ONLY_USDC_FROZEN",
                Quote = quote,
                MakerExpectedNet = Math.Round(savings, 4),
                TakerExpectedNet = Math.Round(0m - nativeTaker, 4),
                MakerFillProbability = boundedMakerFill > 0m ? boundedMakerFill.ToString("F4", inv) : "UNPROVEN",
                MakerRouteProofState = routeProofState,
                MakerRouteObservedSamples = observedSamples,
                MakerRouteRequiredSamples = requiredSamples,
                MakerRouteProofBlocker = routeProofBlocker,
                MakerRouteNextAction = routeProofNextAction,
                TakerFallbackAllowed = "FALSE",
                TakerFallbackReason = "TAKER_REQUIRES_POSITIVE_NET_AND_URGENCY_PROOF"
            };
        }

        private static string ExtractCandidateSymbol(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return "UNKNOWN";
            string[] parts = candidate.Trim().Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "UNKNOWN" : parts[0].Trim().ToUpperInvariant();
        }

        private static string ToQuoteSymbol(string symbol, string quote)
        {
            string safe = string.IsNullOrWhiteSpace(symbol) ? "UNKNOWN" : symbol.Trim().ToUpperInvariant();
            string safeQuote = string.IsNullOrWhiteSpace(quote) ? "USDT" : quote.Trim().ToUpperInvariant();
            if (safe.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return safe.Substring(0, safe.Length - 4) + safeQuote;
            if (safe.EndsWith("USDC", StringComparison.OrdinalIgnoreCase))
                return safe.Substring(0, safe.Length - 4) + safeQuote;
            return safe;
        }

        private static FeeRouteOptimization BuildNoFeeRoute(string blocker)
        {
            return new FeeRouteOptimization
            {
                Route = "NONE",
                Symbol = "NONE",
                Style = "NONE",
                RoundTripFeeBps = 0m,
                NativeTakerRoundTripFeeBps = 0m,
                SavingsBps = 0m,
                ProjectionState = "NO_EXECUTION_ROUTE_WITHOUT_VALID_SYMBOL",
                SelectionAction = "WAIT_FOR_VALID_EXECUTION_SYMBOL",
                Blocker = string.IsNullOrWhiteSpace(blocker) ? "NO_VALID_EXECUTION_SYMBOL" : blocker,
                ExecutionPolicy = "POST_ONLY_MAKER_FIRST",
                QuoteRouteUniverse = "USDT_ONLY_USDC_FROZEN",
                Quote = "NONE",
                MakerExpectedNet = 0m,
                TakerExpectedNet = 0m,
                MakerFillProbability = "UNPROVEN",
                MakerRouteProofState = "MAKER_ROUTE_PROOF_BLOCKED",
                MakerRouteObservedSamples = 0,
                MakerRouteRequiredSamples = 10,
                MakerRouteProofBlocker = string.IsNullOrWhiteSpace(blocker) ? "NO_VALID_EXECUTION_SYMBOL" : blocker,
                MakerRouteNextAction = "WAIT_FOR_VALID_EXECUTION_SYMBOL",
                TakerFallbackAllowed = "FALSE",
                TakerFallbackReason = "TAKER_REQUIRES_POSITIVE_NET_AND_URGENCY_PROOF"
            };
        }

        private static bool IsRoutablePerpetualSymbol(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return false;
            string safe = symbol.Trim().ToUpperInvariant();
            if (safe.Length <= 4)
                return false;
            return safe.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)
                || safe.EndsWith("USDC", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsKnownMainnetUsdcPerpetual(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return false;
            string safe = symbol.Trim().ToUpperInvariant();
            for (int i = 0; i < KnownMainnetUsdcPerpetualSymbols.Length; i++)
            {
                if (string.Equals(KnownMainnetUsdcPerpetualSymbols[i], safe, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string BuildGrowthBlocker(string blocker, int readyEdges, bool feasible, bool mainnetLocked, decimal moveToCostRatio, decimal moveToCostRequired)
        {
            string exact = string.IsNullOrWhiteSpace(blocker) ? "NONE" : blocker.Trim().ToUpperInvariant();
            if (!mainnetLocked)
                return "MAINNET_NOT_LOCKED";
            if (readyEdges <= 0)
            {
                if (!string.Equals(exact, "NONE", StringComparison.OrdinalIgnoreCase))
                    return exact;
                if (moveToCostRequired > 0m && moveToCostRatio < moveToCostRequired)
                    return "MTC_BELOW_PRIORITY";
                if (!feasible)
                    return "EXECUTION_GATES_NOT_READY";
                return "NO_EXECUTABLE_TESTNET_EDGE";
            }
            if (!feasible)
                return "EXECUTION_GATES_NOT_READY";
            if (!string.Equals(exact, "NONE", StringComparison.OrdinalIgnoreCase))
                return exact;
            return "NONE";
        }

        private static string BuildGrowthNextAction(string growthBlocker, string fallbackNextAction)
        {
            if (string.Equals(growthBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_CAPPED_PARALLEL_PROOF";
            if (growthBlocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0)
                return "REPAIR_MTC_PRIORITY_EDGE";
            if (growthBlocker.IndexOf("OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "FINALIZE_OOS_NEAR_PASS";
            if (growthBlocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "RUN_PRIORITY_OOS";
            if (string.Equals(growthBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_TO_BETTER_MAKER_SYMBOL";
            if (growthBlocker.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0
                || growthBlocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || growthBlocker.IndexOf("SIGNAL", StringComparison.OrdinalIgnoreCase) >= 0
                || growthBlocker.IndexOf("EXPECTED_NET", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SELECT_BEST_EXECUTION_ROUTE";
            if (!string.IsNullOrWhiteSpace(fallbackNextAction) && !string.Equals(fallbackNextAction, "NONE", StringComparison.OrdinalIgnoreCase))
                return fallbackNextAction;
            return "FIX_EXACT_BLOCKER";
        }

        private static bool IsUsdcSymbol(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return false;
            string s = symbol.Trim().ToUpperInvariant();
            return s.EndsWith("USDC", StringComparison.OrdinalIgnoreCase);
        }
    }
}
