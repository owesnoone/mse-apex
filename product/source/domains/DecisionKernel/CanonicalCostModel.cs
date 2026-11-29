namespace Apex.Domains.DecisionKernel
{
    public sealed class CanonicalCostModel
    {
        public string CandidateId { get; set; }
        public decimal ExpectedMoveBps { get; set; }
        public decimal TotalCostBps { get; set; }
        public decimal ExpectedNetBps { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal CostGapBps { get; set; }
        public decimal BookBidPrice { get; set; }
        public decimal BookAskPrice { get; set; }
        public decimal EntryLimitPrice { get; set; }
        public decimal Quantity { get; set; }
        public decimal SizeUsdt { get; set; }
        public int Leverage { get; set; }
        public decimal MinNotional { get; set; }
        public decimal StepSize { get; set; }
        public decimal TickSize { get; set; }
        public int QuantityPrecision { get; set; }
        public int PricePrecision { get; set; }
        public decimal MaxRiskUsdt { get; set; }
        public decimal SlotNotionalUsdt { get; set; }
        public decimal MakerFillAdmission { get; set; }
        public string RiskSizingVerdict { get; set; }
        public string RiskSizingBlocker { get; set; }
        public string SizingSource { get; set; }
        public string CostStatus { get; set; }
        public string MissingFields { get; set; }
        public string Source { get; set; }

        public CanonicalCostModel()
        {
            CandidateId = "NONE";
            CostStatus = "COST_OBJECT_INCOMPLETE";
            MissingFields = "UNKNOWN";
            Source = "UNKNOWN";
            RiskSizingVerdict = "RISK_SIZE_NOT_EVALUATED";
            RiskSizingBlocker = "NONE";
            SizingSource = "UNKNOWN";
        }

        public static CanonicalCostModel FromCandidate(CandidateSnapshot candidate)
        {
            var model = new CanonicalCostModel();
            if (candidate == null)
                return model;
            model.CandidateId = candidate.Id;
            model.ExpectedMoveBps = candidate.ExpectedMoveBps;
            model.TotalCostBps = candidate.TotalCostBps;
            model.ExpectedNetBps = candidate.ExpectedNetBps;
            model.MoveToCostRatio = candidate.MoveToCostRatio;
            model.CostGapBps = candidate.CostGapBps;
            model.BookBidPrice = candidate.BookBidPrice;
            model.BookAskPrice = candidate.BookAskPrice;
            model.EntryLimitPrice = candidate.EntryLimitPrice;
            model.Quantity = candidate.Quantity;
            model.SizeUsdt = candidate.SizeUsdt;
            model.Leverage = candidate.Leverage;
            model.MinNotional = candidate.MinNotional;
            model.StepSize = candidate.StepSize;
            model.TickSize = candidate.TickSize;
            model.QuantityPrecision = candidate.QuantityPrecision;
            model.PricePrecision = candidate.PricePrecision;
            model.MaxRiskUsdt = candidate.MaxRiskUsdt;
            model.SlotNotionalUsdt = candidate.SlotNotionalUsdt;
            model.MakerFillAdmission = candidate.MakerFillAdmission;
            model.RiskSizingVerdict = candidate.RiskSizingVerdict;
            model.RiskSizingBlocker = candidate.RiskSizingBlocker;
            model.SizingSource = candidate.SizingSource;
            model.Source = candidate.EconomicsSource;

            if (!string.IsNullOrEmpty(candidate.Symbol))
            {
                decimal mid = (model.BookBidPrice + model.BookAskPrice) / 2m;
                decimal avgSlippage = Apex.Domains.ExchangeClient.RealizedCostTracker.GetAverageSlippageBps(candidate.Symbol, 0m);
                if (avgSlippage <= 0m)
                {
                    avgSlippage = 1.5m;
                }
                decimal calculatedBase = model.BookAskPrice - model.BookBidPrice;
                decimal spreadBps = model.BookBidPrice > 0m && model.EntryLimitPrice > 0m ? System.Math.Round((calculatedBase / model.EntryLimitPrice) * 10000m, 4) : 0m;
                if (spreadBps <= 0m && model.BookBidPrice > 0m && model.BookAskPrice > 0m)
                {
                    if (mid > 0m)
                        spreadBps = System.Math.Round(System.Math.Abs(model.BookAskPrice - model.BookBidPrice) / mid * 10000m, 4);
                }
                decimal makerFeeBps = Apex.Domains.ExchangeClient.ExchangeFeeModelService.GetRoundTripMakerFeeBps(candidate.Symbol);
                if (makerFeeBps <= 0m)
                {
                    makerFeeBps = 3.6m;
                }
                // PNL-OPT F3: Override with realized fee data when available (closes expected→reality gap)
                decimal realizedFeeBps = Apex.Domains.ExchangeClient.RealizedCostTracker.GetAverageFeeBps(candidate.Symbol, 0m);
                if (realizedFeeBps > 0m)
                {
                    makerFeeBps = realizedFeeBps;
                }
                decimal entrySlippage = avgSlippage;
                decimal exitSlippageBps = 0.0m;
                if (string.Equals(candidate.Style, "MAKER_POST_ONLY", System.StringComparison.OrdinalIgnoreCase) || 
                    string.Equals(candidate.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase))
                {
                    entrySlippage = 0.1m;
                }
                decimal exitCostBps = (makerFeeBps / 2m) + exitSlippageBps;
                decimal fullyLoadedCost = (makerFeeBps / 2m) + entrySlippage + exitCostBps;

                if (model.TotalCostBps < fullyLoadedCost)
                {
                    model.TotalCostBps = fullyLoadedCost;
                    model.ExpectedNetBps = model.ExpectedMoveBps - model.TotalCostBps;
                    model.MoveToCostRatio = model.TotalCostBps > 0m ? System.Math.Round(model.ExpectedMoveBps / model.TotalCostBps, 4) : 0m;
                    decimal minMtc = Apex.Domains.DecisionKernel.CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio;
                    model.CostGapBps = model.ExpectedNetBps > 0m && model.MoveToCostRatio >= minMtc ? 0m : System.Math.Abs(model.ExpectedNetBps);
                }
            }

            model.MissingFields = BuildMissingFields(model);
            if (!string.Equals(model.MissingFields, "NONE", System.StringComparison.OrdinalIgnoreCase))
            {
                model.CostStatus = "COST_OBJECT_INCOMPLETE";
            }
            else
            {
                model.CostStatus = "SCOPED_COST_READY";
            }
            return model;
        }

        private static string BuildMissingFields(CanonicalCostModel candidate)
        {
            var missing = new System.Collections.Generic.List<string>();
            if (candidate.ExpectedMoveBps <= 0m)
                missing.Add("EXPECTED_MOVE");
            if (candidate.TotalCostBps <= 0m)
                missing.Add("TOTAL_COST");
            if (candidate.MoveToCostRatio <= 0m)
                missing.Add("MTC");
            if (candidate.EntryLimitPrice <= 0m)
                missing.Add("ENTRY_PRICE");
            if (candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m)
                missing.Add("SIZE");
            if (candidate.MakerFillAdmission <= 0m)
                missing.Add("MAKER_FILL");
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                missing.Add("BOOK");
            if (missing.Count == 0)
                return "NONE";
            return string.Join(",", missing.ToArray());
        }
    }
}
