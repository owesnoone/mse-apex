using System;
using System.Collections.Generic;
using System.Linq;

namespace Apex.Domains.ExchangeClient
{
    public sealed class SideCourtInput
    {
        public string EdgeId { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal EdgeScore { get; set; }
        public decimal FullyLoadedNet { get; set; }
        public decimal OosEdge { get; set; }
        public decimal RecentEdge { get; set; }
        public decimal RegimeEdge { get; set; }
        public decimal CrossWindowConsistency { get; set; }
        public decimal OosPassMargin { get; set; }
        public string OosStatus { get; set; }
        public string SideStability { get; set; }
        public string CurrentBlocker { get; set; }
        public bool ExecutionFeasible { get; set; }
    }

    public sealed class SideCourtResult
    {
        public string SideCourtVerdict { get; set; }
        public decimal LongOosScore { get; set; }
        public decimal ShortOosScore { get; set; }
        public decimal NoTradeScore { get; set; }
        public decimal LongStability { get; set; }
        public decimal ShortStability { get; set; }
        public int SideFlipCount { get; set; }
        public decimal SideConfidence { get; set; }
        public string BestStableSide { get; set; }
        public string BestStableHorizon { get; set; }
        public string SideInstabilityReason { get; set; }
        public string NextSideAction { get; set; }
    }

    public sealed class SideStabilityCourtService
    {
        private const decimal StableScore = 3.0000m;
        private const decimal StableMargin = 0.2500m;

        public SideCourtResult Evaluate(SideCourtInput current, IEnumerable<SideCourtInput> peerEdges)
        {
            var peers = peerEdges == null ? new List<SideCourtInput>() : peerEdges.Where(p => p != null).ToList();
            if (current != null && !peers.Any(p => SameText(p.EdgeId, current.EdgeId)))
                peers.Add(current);

            string symbol = Normalize(current == null ? null : current.Symbol, "NONE");
            var sameSymbol = peers.Where(p => SameText(p.Symbol, symbol)).ToList();
            SideCourtInput bestLong = BestBySide(sameSymbol, "LONG");
            SideCourtInput bestShort = BestBySide(sameSymbol, "SHORT");
            SideCourtInput bestOverall = BestOverall(sameSymbol);
            decimal longScore = Score(bestLong);
            decimal shortScore = Score(bestShort);
            decimal longStability = Stability(bestLong);
            decimal shortStability = Stability(bestShort);
            int flips = CountSideFlips(sameSymbol);
            decimal noTradeScore = Math.Round(Math.Max(0m, 1.0000m - Math.Max(longStability, shortStability)) + (flips > 2 ? 1.0000m : 0m), 4);
            string bestSide = longScore >= shortScore ? "LONG" : "SHORT";
            decimal bestScore = Math.Max(longScore, shortScore);
            decimal otherScore = Math.Min(longScore, shortScore);
            SideCourtInput bestSideEdge = SameText(bestSide, "LONG") ? bestLong : bestShort;
            decimal confidence = Math.Round(Math.Max(0m, Math.Min(1m, (bestScore - otherScore + Math.Max(longStability, shortStability)) / 2m)), 4);

            var result = new SideCourtResult();
            result.LongOosScore = longScore;
            result.ShortOosScore = shortScore;
            result.NoTradeScore = noTradeScore;
            result.LongStability = longStability;
            result.ShortStability = shortStability;
            result.SideFlipCount = flips;
            result.SideConfidence = confidence;
            result.BestStableSide = bestSide;
            result.BestStableHorizon = Normalize(bestSideEdge == null ? null : bestSideEdge.Horizon, Normalize(current == null ? null : current.Horizon, "NONE"));
            result.SideInstabilityReason = BuildReason(current, bestLong, bestShort, flips);

            if (current == null || sameSymbol.Count == 0)
            {
                result.SideCourtVerdict = "NO_TRADE_PROTECTION";
                result.BestStableSide = "NO_TRADE";
                result.BestStableHorizon = "NONE";
                result.NextSideAction = "ROTATE_TO_NEXT_EDGE";
                return result;
            }

            if (noTradeScore >= 1.5000m && bestScore < StableScore)
            {
                result.SideCourtVerdict = "NO_TRADE_PROTECTION";
                result.BestStableSide = "NO_TRADE";
                result.NextSideAction = "ROTATE_TO_NEXT_EDGE";
                return result;
            }

            if (bestOverall != null
                && !SameText(bestOverall.Horizon, current.Horizon)
                && Score(bestOverall) >= bestScore + StableMargin)
            {
                result.SideCourtVerdict = "SIDE_UNSTABLE_ROTATE_HORIZON";
                result.BestStableSide = Normalize(bestOverall.Side, bestSide);
                result.BestStableHorizon = Normalize(bestOverall.Horizon, result.BestStableHorizon);
                result.NextSideAction = "ROTATE_TO_NEXT_EDGE";
                return result;
            }

            if (bestScore >= StableScore && bestScore >= otherScore + StableMargin && confidence >= 0.2500m)
            {
                result.SideCourtVerdict = SameText(bestSide, "LONG") ? "SIDE_STABLE_LONG" : "SIDE_STABLE_SHORT";
                result.NextSideAction = "RUN_PRIORITY_OOS";
                return result;
            }

            if (bestScore < 1.0000m)
            {
                result.SideCourtVerdict = HasOtherTradableSymbol(peers, symbol) ? "SIDE_UNSTABLE_ROTATE_SYMBOL" : "SIDE_TRUE_FAIL";
                result.NextSideAction = "ROTATE_TO_NEXT_EDGE";
                return result;
            }

            result.SideCourtVerdict = "SIDE_UNSTABLE_RETEST";
            result.NextSideAction = "RUN_SIDE_STABILITY_COURT";
            return result;
        }

        private static SideCourtInput BestBySide(List<SideCourtInput> peers, string side)
        {
            return peers == null ? null : peers.Where(p => SameText(p.Side, side)).OrderByDescending(Score).FirstOrDefault();
        }

        private static SideCourtInput BestOverall(List<SideCourtInput> peers)
        {
            return peers == null ? null : peers.OrderByDescending(Score).FirstOrDefault();
        }

        private static decimal Score(SideCourtInput input)
        {
            if (input == null)
                return 0m;
            decimal execution = input.ExecutionFeasible ? 0.5000m : -1.0000m;
            decimal oosComponent = Math.Max(-1m, Math.Min(1m, input.OosEdge * 1000m));
            decimal recentComponent = Math.Max(-1m, Math.Min(1m, input.RecentEdge * 1000m));
            decimal regimeComponent = Math.Max(-1m, Math.Min(1m, input.RegimeEdge));
            decimal blockerPenalty = IsHardFail(input.CurrentBlocker) || IsHardFail(input.OosStatus) ? 2.0000m : 0m;
            decimal raw = input.EdgeScore
                + input.MoveToCostRatio
                + Math.Max(0m, input.FullyLoadedNet) / 10m
                + oosComponent
                + recentComponent
                + regimeComponent
                + input.CrossWindowConsistency
                + execution
                - blockerPenalty;
            return Math.Round(Math.Max(0m, raw), 4);
        }

        private static decimal Stability(SideCourtInput input)
        {
            if (input == null)
                return 0m;
            if (SameText(input.SideStability, "STABLE") || SameText(input.SideStability, "SIDE_STABLE"))
                return 1.0000m;
            if (SameText(input.OosStatus, "OOS_PASS"))
                return 0.9000m;
            if (SameText(input.OosStatus, "OOS_NEAR_PASS"))
                return 0.6500m;
            if (SameText(input.OosStatus, "OOS_SIDE_INSTABILITY"))
                return 0.2000m;
            return Math.Max(0m, Math.Min(1m, input.CrossWindowConsistency));
        }

        private static int CountSideFlips(List<SideCourtInput> peers)
        {
            if (peers == null || peers.Count == 0)
                return 0;
            string lastSide = null;
            int flips = 0;
            foreach (var edge in peers.OrderBy(p => HorizonOrder(p.Horizon)).ThenByDescending(Score))
            {
                string side = Normalize(edge.Side, "NO_TRADE");
                if (SameText(side, "NO_TRADE"))
                    continue;
                if (lastSide != null && !SameText(lastSide, side))
                    flips++;
                lastSide = side;
            }
            return flips;
        }

        private static bool HasOtherTradableSymbol(List<SideCourtInput> peers, string symbol)
        {
            if (peers == null)
                return false;
            return peers.Any(p => p != null
                && !SameText(p.Symbol, symbol)
                && p.ExecutionFeasible
                && Score(p) >= 1.0000m);
        }

        private static string BuildReason(SideCourtInput current, SideCourtInput bestLong, SideCourtInput bestShort, int flips)
        {
            string currentSide = Normalize(current == null ? null : current.Side, "NO_TRADE");
            string currentHorizon = Normalize(current == null ? null : current.Horizon, "NONE");
            return "current=" + currentSide + "_" + currentHorizon
                + "/long_score=" + Score(bestLong).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "/short_score=" + Score(bestShort).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + "/side_flips=" + flips.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool IsHardFail(string value)
        {
            return SameText(value, "OOS_TRUE_FAIL")
                || SameText(value, "OOS_OVERFIT_FAIL")
                || SameText(value, "NO_TRADE")
                || SameText(value, "NONE");
        }

        private static int HorizonOrder(string horizon)
        {
            string safe = Normalize(horizon, "NONE").ToLowerInvariant();
            string[] canonical = Apex.Domains.DecisionKernel.ExecutionParams.GetHorizonMenu();
            for (int i = 0; i < canonical.Length; i++)
            {
                if (string.Equals(canonical[i], safe, StringComparison.OrdinalIgnoreCase))
                {
                    return i + 1;
                }
            }
            return 99;
        }

        private static bool SameText(string left, string right)
        {
            return string.Equals(Normalize(left, "NONE"), Normalize(right, "NONE"), StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}
