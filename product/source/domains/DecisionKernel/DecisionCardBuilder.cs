namespace Apex.Domains.DecisionKernel
{
    public static class DecisionCardBuilder
    {
        public static DecisionCard Build(CandidateSnapshot candidate, CanonicalCostModel cost)
        {
            var card = new DecisionCard();
            if (candidate == null || cost == null)
                return card;
            card.Id = candidate.Id;
            card.Symbol = candidate.Symbol;
            card.IdeaSide = candidate.IdeaSide;
            card.ExecutableSide = candidate.ExecutableSide;
            card.Horizon = candidate.Horizon;
            card.Route = candidate.Route;
            card.Style = candidate.Style;
            card.EntryLimitPrice = cost.EntryLimitPrice;
            card.Quantity = cost.Quantity;
            card.SizeUsdt = cost.SizeUsdt;
            card.Leverage = cost.Leverage;
            card.ExpectedMoveBps = cost.ExpectedMoveBps;
            card.TotalCostBps = cost.TotalCostBps;
            card.ExpectedNetBps = cost.ExpectedNetBps;
            card.MoveToCostRatio = cost.MoveToCostRatio;
            card.CostGapBps = cost.CostGapBps;
            card.MakerPrecheckPass = Apex.Domains.ExecutionSafety.MakerPrecheck.Evaluate(candidate).Passed;
            card.MissingGroup = BuildMissingGroup(card, cost);
            card.Completeness = string.Equals(card.MissingGroup, "NONE", System.StringComparison.OrdinalIgnoreCase) ? "CARD_COMPLETE" : "CARD_INCOMPLETE_NON_EXECUTABLE";
            return card;
        }

        private static string BuildMissingGroup(DecisionCard card, CanonicalCostModel cost)
        {
            if (card == null)
                return "CARD";
            var missing = new System.Collections.Generic.List<string>();
            if (string.Equals(card.Symbol, "NONE", System.StringComparison.OrdinalIgnoreCase))
                missing.Add("SYMBOL");
            if (string.Equals(card.ExecutableSide, "NO_TRADE", System.StringComparison.OrdinalIgnoreCase))
                missing.Add("SIDE");
            if (string.Equals(card.Horizon, "NONE", System.StringComparison.OrdinalIgnoreCase))
                missing.Add("HORIZON");
            if (!string.Equals(card.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase)
                || !string.Equals(card.Style, "MAKER_POST_ONLY", System.StringComparison.OrdinalIgnoreCase))
                missing.Add("ROUTE_STYLE");
            if (card.EntryLimitPrice <= 0m)
                missing.Add("ENTRY_PRICE");
            if (card.Quantity <= 0m || card.SizeUsdt <= 0m || card.Leverage <= 0)
                missing.Add("SIZE");
            if (cost == null || !string.Equals(cost.CostStatus, "SCOPED_COST_READY", System.StringComparison.OrdinalIgnoreCase))
                missing.Add("COST");
            if (cost == null || cost.BookBidPrice <= 0m || cost.BookAskPrice <= 0m)
                missing.Add("BOOK");
            if (card.ExpectedMoveBps <= 0m || card.TotalCostBps <= 0m || card.MoveToCostRatio <= 0m)
                missing.Add("ECONOMICS");
            if (missing.Count == 0)
                return "NONE";
            return string.Join(",", missing.ToArray());
        }
    }
}
