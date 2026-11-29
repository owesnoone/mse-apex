using System;

namespace Apex.Domains.DecisionKernel
{
    public sealed class CandidateSnapshot
    {
        public string Id { get; set; }
        public string Symbol { get; set; }
        public string IdeaSide { get; set; }
        public string ExecutableSide { get; set; }
        public string Horizon { get; set; }
        public string Route { get; set; }
        public string Style { get; set; }
        public string TriggerSource { get; set; }
        public string TriggerReason { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public DateTime LastEvaluatedUtc { get; set; }
        public decimal PriceReference { get; set; }
        public DateTime BookSnapshotUtc { get; set; }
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
        public string RiskSizingVerdict { get; set; }
        public string RiskSizingBlocker { get; set; }
        public string SizingSource { get; set; }
        public decimal ExpectedMoveBps { get; set; }
        public decimal TotalCostBps { get; set; }
        public decimal ExpectedNetBps { get; set; }
        public decimal ExpectedNetPerHour { get; set; }
        public decimal MoveToCostRatio { get; set; }
        public decimal CostGapBps { get; set; }
        public decimal MakerFillAdmission { get; set; }
        public decimal MakerFillAdmissionGap { get; set; }
        public decimal MinMakerFillAdmissionRequired { get; set; }
        public string MainnetState { get; set; }
        public string MakerFillRepairLadder { get; set; }
        public string MakerFillRepairUrgency { get; set; }
        public decimal SideStability { get; set; }
        public decimal LevelQuality { get; set; }
        public decimal LiquidityQuality { get; set; }
        public decimal StalePenaltyBps { get; set; }
        public string ExchangeFilterStatus { get; set; }
        public string ExchangeFilterRepairAction { get; set; }
        public string UnitFilterVerdict { get; set; }
        public string BookFilterVerdict { get; set; }
        public string PolicyVerdict { get; set; }
        public string ExposureVerdict { get; set; }
        public string CurrentBlocker { get; set; }
        public string GateBlocker { get; set; }
        public string NextAction { get; set; }
        public bool SubmitAllowed { get; set; }
        public bool IsPolicyApplied { get; set; }
        public string DataSource { get; set; }
        public string EconomicsSource { get; set; }
        public bool IsCompatibilityFallback { get; set; }
        public bool IsPlaceholder { get; set; }
        public string CachedFirstFailGate { get; set; }
        public int CachedFirstFailGateIndex { get; set; }
        public string CachedBrief { get; set; }
        public decimal CachedFanoutScore { get; set; }
        public decimal CachedHunterScore { get; set; }
        public decimal CachedOpportunityScore { get; set; }

        public decimal OrderBookImbalance { get; set; }
        public decimal CumulativeVolumeDelta { get; set; }
        public decimal CumulativeVolumeDeltaVelocity { get; set; }

        public string Family { get; set; }
        public decimal EntryLevel { get; set; }
        public decimal InvalidationLevel { get; set; }
        public decimal TargetLevel { get; set; }
        public string LiquidityZone { get; set; }
        public decimal Confidence { get; set; }
        public string SlotStatus { get; set; }
        public string CorrelationStatus { get; set; }
        public int Rank { get; set; }

        public CandidateSnapshot()
        {
            Id = "NONE";
            Symbol = "NONE";
            IdeaSide = "NO_TRADE";
            ExecutableSide = "NO_TRADE";
            Horizon = "NONE";
            Route = "USDT_MAKER";
            Style = "MAKER_POST_ONLY";
            TriggerSource = "UNKNOWN";
            TriggerReason = "UNKNOWN";
            FirstSeenUtc = DateTime.MinValue;
            LastEvaluatedUtc = DateTime.MinValue;
            UnitFilterVerdict = "UNKNOWN";
            BookFilterVerdict = "UNKNOWN";
            PolicyVerdict = "UNKNOWN";
            ExposureVerdict = "UNKNOWN";
            CurrentBlocker = "NONE";
            GateBlocker = "NONE";
            NextAction = "WAIT_NEXT_KERNEL_CYCLE";
            DataSource = "UNKNOWN";
            EconomicsSource = "UNKNOWN";
            RiskSizingVerdict = "RISK_SIZE_NOT_EVALUATED";
            RiskSizingBlocker = "NONE";
            SizingSource = "UNKNOWN";
            MakerFillRepairLadder = "NONE";
            MakerFillRepairUrgency = "NONE";
            ExchangeFilterStatus = "EXCHANGE_FILTERS_UNKNOWN";
            ExchangeFilterRepairAction = "HYDRATE_TESTNET_FILTERS";
            MinMakerFillAdmissionRequired = 0.8500m;
            MainnetState = "LOCKED_NO_PROOF";
            OrderBookImbalance = 0m;
            CumulativeVolumeDelta = 0m;
            CumulativeVolumeDeltaVelocity = 0m;
            Family = "NONE";
            EntryLevel = 0m;
            InvalidationLevel = 0m;
            TargetLevel = 0m;
            LiquidityZone = "NONE";
            Confidence = 0m;
            SlotStatus = "NONE";
            CorrelationStatus = "NONE";
            Rank = 0;
            CachedFirstFailGate = null;
            CachedFirstFailGateIndex = -1;
            CachedBrief = null;
            CachedFanoutScore = decimal.MinValue;
            CachedHunterScore = decimal.MinValue;
            CachedOpportunityScore = decimal.MinValue;
        }

        public void CopyTo(CandidateSnapshot target)
        {
            if (target == null) return;
            target.Id = Id;
            target.Symbol = Symbol;
            target.IdeaSide = IdeaSide;
            target.ExecutableSide = ExecutableSide;
            target.Horizon = Horizon;
            target.Route = Route;
            target.Style = Style;
            target.TriggerSource = TriggerSource;
            target.TriggerReason = TriggerReason;
            target.FirstSeenUtc = FirstSeenUtc;
            target.LastEvaluatedUtc = LastEvaluatedUtc;
            target.PriceReference = PriceReference;
            target.BookSnapshotUtc = BookSnapshotUtc;
            target.BookBidPrice = BookBidPrice;
            target.BookAskPrice = BookAskPrice;
            target.EntryLimitPrice = EntryLimitPrice;
            target.Quantity = Quantity;
            target.SizeUsdt = SizeUsdt;
            target.Leverage = Leverage;
            target.MinNotional = MinNotional;
            target.StepSize = StepSize;
            target.TickSize = TickSize;
            target.QuantityPrecision = QuantityPrecision;
            target.PricePrecision = PricePrecision;
            target.MaxRiskUsdt = MaxRiskUsdt;
            target.SlotNotionalUsdt = SlotNotionalUsdt;
            target.RiskSizingVerdict = RiskSizingVerdict;
            target.RiskSizingBlocker = RiskSizingBlocker;
            target.SizingSource = SizingSource;
            target.ExpectedMoveBps = ExpectedMoveBps;
            target.TotalCostBps = TotalCostBps;
            target.ExpectedNetBps = ExpectedNetBps;
            target.ExpectedNetPerHour = ExpectedNetPerHour;
            target.MoveToCostRatio = MoveToCostRatio;
            target.CostGapBps = CostGapBps;
            target.MakerFillAdmission = MakerFillAdmission;
            target.MakerFillAdmissionGap = MakerFillAdmissionGap;
            target.MinMakerFillAdmissionRequired = MinMakerFillAdmissionRequired;
            target.MainnetState = MainnetState;
            target.MakerFillRepairLadder = MakerFillRepairLadder;
            target.MakerFillRepairUrgency = MakerFillRepairUrgency;
            target.SideStability = SideStability;
            target.LevelQuality = LevelQuality;
            target.LiquidityQuality = LiquidityQuality;
            target.StalePenaltyBps = StalePenaltyBps;
            target.ExchangeFilterStatus = ExchangeFilterStatus;
            target.ExchangeFilterRepairAction = ExchangeFilterRepairAction;
            target.UnitFilterVerdict = UnitFilterVerdict;
            target.BookFilterVerdict = BookFilterVerdict;
            target.PolicyVerdict = PolicyVerdict;
            target.ExposureVerdict = ExposureVerdict;
            target.CurrentBlocker = CurrentBlocker;
            target.GateBlocker = GateBlocker;
            target.NextAction = NextAction;
            target.SubmitAllowed = SubmitAllowed;
            target.IsPolicyApplied = IsPolicyApplied;
            target.DataSource = DataSource;
            target.EconomicsSource = EconomicsSource;
            target.IsCompatibilityFallback = IsCompatibilityFallback;
            target.IsPlaceholder = IsPlaceholder;
            target.CachedFirstFailGate = CachedFirstFailGate;
            target.CachedFirstFailGateIndex = CachedFirstFailGateIndex;
            target.CachedBrief = CachedBrief;
            target.CachedFanoutScore = CachedFanoutScore;
            target.CachedHunterScore = CachedHunterScore;
            target.CachedOpportunityScore = CachedOpportunityScore;
            target.OrderBookImbalance = OrderBookImbalance;
            target.CumulativeVolumeDelta = CumulativeVolumeDelta;
            target.CumulativeVolumeDeltaVelocity = CumulativeVolumeDeltaVelocity;
            target.Family = Family;
            target.EntryLevel = EntryLevel;
            target.InvalidationLevel = InvalidationLevel;
            target.TargetLevel = TargetLevel;
            target.LiquidityZone = LiquidityZone;
            target.Confidence = Confidence;
            target.SlotStatus = SlotStatus;
            target.CorrelationStatus = CorrelationStatus;
            target.Rank = Rank;
        }
    }
}
