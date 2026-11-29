using System.Collections.Generic;



namespace Apex.Domains.DecisionKernel

{

    public static class GlobalOpportunitySelector

    {

        public static CandidateSnapshot SelectBest(IList<CandidateSnapshot> candidates, string activeProofEdges = null)

        {

            if (candidates == null || candidates.Count == 0)

                return null;



            List<string> activeSymbols = null;

            if (!string.IsNullOrEmpty(activeProofEdges))

            {

                activeSymbols = ParseActiveSymbols(activeProofEdges);

            }



            CandidateSnapshot best = null;

            decimal bestScore = decimal.MinValue;

            int utcHour = System.DateTime.UtcNow.Hour;



            for (int i = 0; i < candidates.Count; i++)

            {

                CandidateSnapshot candidate = candidates[i];

                if (candidate == null || candidate.IsCompatibilityFallback)

                    continue;



                decimal score = Score(candidate, utcHour);



                if (!IsNone(candidate.Symbol) && activeSymbols != null && activeSymbols.Count > 0)

                {

                    double maxCorrelation = 0.0;

                    for (int j = 0; j < activeSymbols.Count; j++)

                    {

                        string activeSym = activeSymbols[j];

                        double correlation = Apex.Domains.ExchangeClient.CorrelationCache.GetCachedCorrelation(candidate.Symbol, activeSym);

                        if (correlation > maxCorrelation) maxCorrelation = correlation;

                    }

                    if (maxCorrelation > 0.50)

                    {

                        score -= (decimal)((maxCorrelation - 0.50) * 100.0);

                    }

                }

                if (best == null || IsBetter(candidate, score, best, bestScore))

                {

                    best = candidate;

                    bestScore = score;

                }

            }



            return best;

        }



        private static List<string> ParseActiveSymbols(string activeEdges)

        {

            var symbols = new List<string>();

            if (string.IsNullOrWhiteSpace(activeEdges) || string.Equals(activeEdges, "NONE", System.StringComparison.OrdinalIgnoreCase))

                return symbols;



            string[] tokens = activeEdges.Split(new[] { ',', '|', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < tokens.Length; i++)

            {

                string token = tokens[i].Trim();

                if (string.IsNullOrWhiteSpace(token) || string.Equals(token, "NONE", System.StringComparison.OrdinalIgnoreCase))

                    continue;



                int underIdx = token.IndexOf('_');

                string sym = underIdx > 0 ? token.Substring(0, underIdx) : token;

                sym = sym.Trim().ToUpperInvariant();

                if (sym.Length >= 6 && !symbols.Contains(sym))

                {

                    symbols.Add(sym);

                }

            }

            return symbols;

        }





        private static bool IsNone(string value)

        {

            if (string.IsNullOrWhiteSpace(value))

                return true;

            string trimmed = value.Trim();

            return trimmed.Length == 0 || string.Equals(trimmed, "NONE", System.StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "UNKNOWN", System.StringComparison.OrdinalIgnoreCase);

        }



        public static CandidateSnapshot SelectBestMakerFillSuccessor(IList<CandidateSnapshot> candidates, CandidateSnapshot current)

        {

            return SelectBestMakerFillSuccessor(candidates, current, System.DateTime.UtcNow.Hour);

        }



        public static CandidateSnapshot SelectBestMakerFillSuccessor(IList<CandidateSnapshot> candidates, CandidateSnapshot current, int utcHour)

        {

            if (candidates == null || current == null)

                return null;

            CandidateSnapshot best = null;

            decimal bestScore = decimal.MinValue;

            for (int i = 0; i < candidates.Count; i++)

            {

                CandidateSnapshot candidate = candidates[i];

                if (candidate == null)

                    continue;

                if (string.Equals(candidate.Id, current.Id, System.StringComparison.OrdinalIgnoreCase))

                    continue;

                if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)

                    continue;

                if (!MakerFillRepairPolicy.EarlierGatesPassForRepair(candidate))

                    continue;

                MakerFillRepairResult repair = MakerFillRepairPolicy.Evaluate(candidate);

                if (!string.Equals(repair.Result, "MAKER_FILL_ALREADY_ADMITTED", System.StringComparison.OrdinalIgnoreCase)

                    && !string.Equals(repair.Result, "PASSIVE_PRICE_REPAIR_APPLIED", System.StringComparison.OrdinalIgnoreCase))

                    continue;

                decimal score = Score(candidate, utcHour) + repair.AfterAdmission * 100m;

                if (best == null || score > bestScore)

                {

                    best = candidate;

                    bestScore = score;

                }

            }

            return best;

        }



        public static CandidateSnapshot SelectBestPositiveEconomicsSuccessor(IList<CandidateSnapshot> candidates, CandidateSnapshot current)

        {

            return SelectBestPositiveEconomicsSuccessor(candidates, current, System.DateTime.UtcNow.Hour);

        }



        public static CandidateSnapshot SelectBestPositiveEconomicsSuccessor(IList<CandidateSnapshot> candidates, CandidateSnapshot current, int utcHour)

        {

            if (candidates == null || current == null)

                return null;

            CandidateSnapshot best = null;

            decimal bestScore = decimal.MinValue;

            for (int i = 0; i < candidates.Count; i++)

            {

                CandidateSnapshot candidate = candidates[i];

                if (candidate == null)

                    continue;

                if (string.Equals(candidate.Id, current.Id, System.StringComparison.OrdinalIgnoreCase))

                    continue;

                if (candidate.IsCompatibilityFallback || candidate.IsPlaceholder)

                    continue;

                if (!string.Equals(candidate.DataSource, CandidateUniverseBuilder.Owner, System.StringComparison.OrdinalIgnoreCase))

                    continue;



                if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)

                    continue;

                if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)

                    continue;

                if (candidate.ExpectedNetBps <= 0m || candidate.MoveToCostRatio < CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio || candidate.CostGapBps > 0m)

                    continue;

                decimal score = Score(candidate, utcHour);

                if (best == null || score > bestScore)

                {

                    best = candidate;

                    bestScore = score;

                }

            }

            return best;

        }



        public static decimal Score(CandidateSnapshot candidate)

        {

            return Score(candidate, System.DateTime.UtcNow.Hour);

        }



        public static decimal Score(CandidateSnapshot candidate, int utcHour)

        {

            if (candidate == null)

                return decimal.MinValue;

            if (candidate.CachedOpportunityScore != decimal.MinValue)

                return candidate.CachedOpportunityScore;

            // PNL-OPT S1: reduced from ×100 to ×30 to prevent short-horizon dominance

            decimal score = (candidate.ExpectedNetBps > 0m ? candidate.ExpectedNetPerHour : candidate.ExpectedNetBps) * 30m;

            score += candidate.MoveToCostRatio * 2m;

            score += candidate.MakerFillAdmission * 80m;

            score += candidate.SideStability * 10m;

            score += candidate.LevelQuality * 8m;



            if (candidate.ExposureVerdict == "FLAT_OR_NONE"

                || candidate.ExposureVerdict == "KNOWN_OWN_MANAGED")

                score += 10m;

            score += candidate.LiquidityQuality * 5m;

            if (candidate.CostGapBps > 0m)

                score -= candidate.CostGapBps * 4m;

            score -= candidate.StalePenaltyBps;

            // PNL-OPT S2+S3: removed hardcoded BTC/ETH and EU-session bonuses.

            // Edge quality and economics should drive selection, not symbol name or timezone.



            // PNL-OPT PHASE2: Market Regime Injection

            if (score > 0m)

            {

                string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon);

                string side = candidate.ExecutableSide ?? "NONE";

                bool isLong = string.Equals(side, "BUY", System.StringComparison.OrdinalIgnoreCase) || string.Equals(side, "LONG", System.StringComparison.OrdinalIgnoreCase);

                bool isShort = string.Equals(side, "SELL", System.StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT", System.StringComparison.OrdinalIgnoreCase);



                decimal mid = (candidate.BookBidPrice + candidate.BookAskPrice) * 0.5m;

                decimal atrBps = VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, mid);

                if (atrBps <= 0m) atrBps = 15m;



                // Scale regime multipliers by ATR/Confidence

                decimal trendBoost = 1.25m + (atrBps > 30m ? 0.25m : 0m) + (candidate.Confidence > 3m ? 0.25m : 0m);

                decimal squeezeBoost = 1.50m + (atrBps > 50m ? 0.50m : 0m) + (candidate.Confidence > 4m ? 0.50m : 0m);



                if (regime == MarketRegimeDetector.RegimeViolentSqueezeUp)

                {

                    if (isLong) { score *= squeezeBoost; score += candidate.SideStability * 20m; }

                    else if (isShort) score *= 0.50m;

                }

                else if (regime == MarketRegimeDetector.RegimeViolentSqueezeDown)

                {

                    if (isShort) { score *= squeezeBoost; score += candidate.SideStability * 20m; }

                    else if (isLong) score *= 0.50m;

                }

                else if (regime == MarketRegimeDetector.RegimeTrendingUp)

                {

                    if (isLong) { score *= trendBoost; score += candidate.SideStability * 10m; }

                    else if (isShort) score *= 0.75m;

                }

                else if (regime == MarketRegimeDetector.RegimeTrendingDown)

                {

                    if (isShort) { score *= trendBoost; score += candidate.SideStability * 10m; }

                    else if (isLong) score *= 0.75m;

                }

                else if (regime == MarketRegimeDetector.RegimeChoppy || regime == MarketRegimeDetector.RegimeRanging)

                {

                    score *= 0.80m;

                    if (candidate.CostGapBps > 0m) score -= candidate.CostGapBps * 10m;

                }

            }



            // PNL-OPT: Static horizon penalties/boosts are removed.
            // Under Pure Meritocracy Law, candidate selection must be driven solely by expected net hourly velocity and edge quality.

            decimal finalScore = System.Math.Round(score, 4);

            candidate.CachedOpportunityScore = finalScore;

            return finalScore;

        }



        private static bool IsBetter(CandidateSnapshot candidate, decimal score, CandidateSnapshot best, decimal bestScore)

        {

            int tier = CandidateVectorPolicy.LawfulTier(candidate);

            int bestTier = CandidateVectorPolicy.LawfulTier(best);

            if (tier != bestTier)

                return tier > bestTier;

            if (candidate != null && best != null)

            {

                bool candIsWeak = candidate.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON"
                    || candidate.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                    || candidate.EconomicsSource == "FALLBACK_HYDRATED_ECONOMICS";

                bool bestIsWeak = best.EconomicsSource == "NATIVE_CONSERVATIVE_SAME_SYMBOL_HORIZON"
                    || best.EconomicsSource == "PLACEHOLDER_REQUIRES_NATIVE_ECONOMICS"
                    || best.EconomicsSource == "FALLBACK_HYDRATED_ECONOMICS";

                if (candIsWeak != bestIsWeak)

                    return !candIsWeak;



                if (tier == 80 && candidate.MakerFillAdmission != best.MakerFillAdmission)

                    return candidate.MakerFillAdmission > best.MakerFillAdmission;

                if (candidate.CostGapBps != best.CostGapBps)

                    return candidate.CostGapBps < best.CostGapBps;

                if (candidate.MoveToCostRatio != best.MoveToCostRatio)

                    return candidate.MoveToCostRatio > best.MoveToCostRatio;

                if (candidate.ExpectedNetBps > 0m && best.ExpectedNetBps > 0m)

                {

                    if (candidate.ExpectedNetPerHour != best.ExpectedNetPerHour)

                        return candidate.ExpectedNetPerHour > best.ExpectedNetPerHour;

                }

                if (candidate.ExpectedNetBps != best.ExpectedNetBps)

                    return candidate.ExpectedNetBps > best.ExpectedNetBps;

                if (candidate.MakerFillAdmission != best.MakerFillAdmission)

                    return candidate.MakerFillAdmission > best.MakerFillAdmission;

            }

            return score > bestScore;

        }

    }

}
