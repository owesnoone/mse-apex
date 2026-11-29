using System;

namespace Apex.Domains.DecisionKernel
{
    public sealed class DecisionCard
    {
        public string Id { get; set; }
        public string Symbol { get; set; }
        public string IdeaSide { get; set; }
        public string ExecutableSide { get; set; }
        public string Horizon { get; set; }
        public string Route { get; set; }
        public string Style { get; set; }
        public decimal EntryLimitPrice { get; set; }
        public decimal Quantity { get; set; }
        public decimal SizeUsdt { get; set; }
        public int Leverage { get; set; }
        public int TtlSeconds { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public decimal ExpectedMoveBps { get; set; }
        public decimal TotalCostBps { get; set; }
        public decimal ExpectedNetBps { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal CostGapBps { get; set; }
        public string MissingGroup { get; set; }
        public string Completeness { get; set; }
        public bool MakerPrecheckPass { get; set; }

        public DecisionCard()
        {
            Id = "NONE";
            Symbol = "NONE";
            IdeaSide = "NO_TRADE";
            ExecutableSide = "NO_TRADE";
            Horizon = "NONE";
            Route = "USDT_MAKER";
            Style = "MAKER_POST_ONLY";
            MissingGroup = "UNKNOWN";
            Completeness = "CARD_INCOMPLETE_NON_EXECUTABLE";
            MakerPrecheckPass = false;
        }
    }
}
