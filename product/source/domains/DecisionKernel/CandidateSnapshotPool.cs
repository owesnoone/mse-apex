using System;
using System.Collections.Generic;

namespace Apex.Domains.DecisionKernel
{
    public static class CandidateSnapshotPool
    {
        [System.ThreadStatic]
        private static Stack<CandidateSnapshot> tl_pool;

        private static Stack<CandidateSnapshot> GetPool()
        {
            if (tl_pool == null)
            {
                tl_pool = new Stack<CandidateSnapshot>();
            }
            return tl_pool;
        }

        public static CandidateSnapshot Rent()
        {
            var p = GetPool();
            if (p.Count > 0)
            {
                var item = p.Pop();
                Reset(item);
                return item;
            }
            return new CandidateSnapshot();
        }

        public static void Return(CandidateSnapshot item)
        {
            if (item == null) return;
            GetPool().Push(item);
        }

        public static void ReturnAll(List<CandidateSnapshot> items)
        {
            if (items == null || items.Count == 0) return;
            var p = GetPool();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                {
                    p.Push(items[i]);
                }
            }
        }

        private static void Reset(CandidateSnapshot item)
        {
            item.Id = "NONE";
            item.Symbol = "NONE";
            item.IdeaSide = "NO_TRADE";
            item.ExecutableSide = "NO_TRADE";
            item.Horizon = "NONE";
            item.Route = "USDT_MAKER";
            item.Style = "MAKER_POST_ONLY";
            item.TriggerSource = "UNKNOWN";
            item.TriggerReason = "UNKNOWN";
            item.FirstSeenUtc = DateTime.MinValue;
            item.LastEvaluatedUtc = DateTime.MinValue;
            item.PriceReference = 0m;
            item.BookSnapshotUtc = DateTime.MinValue;
            item.BookBidPrice = 0m;
            item.BookAskPrice = 0m;
            item.EntryLimitPrice = 0m;
            item.Quantity = 0m;
            item.SizeUsdt = 0m;
            item.Leverage = 0;
            item.MinNotional = 0m;
            item.StepSize = 0m;
            item.TickSize = 0m;
            item.QuantityPrecision = 0;
            item.PricePrecision = 0;
            item.MaxRiskUsdt = 0m;
            item.SlotNotionalUsdt = 0m;
            item.RiskSizingVerdict = "RISK_SIZE_NOT_EVALUATED";
            item.RiskSizingBlocker = "NONE";
            item.SizingSource = "UNKNOWN";
            item.ExpectedMoveBps = 0m;
            item.TotalCostBps = 0m;
            item.ExpectedNetBps = 0m;
            item.ExpectedNetPerHour = 0m;
            item.MoveToCostRatio = 0m;
            item.CostGapBps = 0m;
            item.MakerFillAdmission = 0m;
            item.MakerFillAdmissionGap = 0m;
            item.MinMakerFillAdmissionRequired = 0.8500m;
            item.MainnetState = "LOCKED_NO_PROOF";
            item.MakerFillRepairLadder = "NONE";
            item.MakerFillRepairUrgency = "NONE";
            item.SideStability = 0m;
            item.LevelQuality = 0m;
            item.LiquidityQuality = 0m;
            item.StalePenaltyBps = 0m;
            item.ExchangeFilterStatus = "EXCHANGE_FILTERS_UNKNOWN";
            item.ExchangeFilterRepairAction = "HYDRATE_TESTNET_FILTERS";
            item.UnitFilterVerdict = "UNKNOWN";
            item.BookFilterVerdict = "UNKNOWN";
            item.PolicyVerdict = "UNKNOWN";
            item.ExposureVerdict = "UNKNOWN";
            item.CurrentBlocker = "NONE";
            item.GateBlocker = "NONE";
            item.NextAction = "WAIT_NEXT_KERNEL_CYCLE";
            item.SubmitAllowed = false;
            item.IsPolicyApplied = false;
            item.DataSource = "UNKNOWN";
            item.EconomicsSource = "UNKNOWN";
            item.IsCompatibilityFallback = false;
            item.IsPlaceholder = false;
            item.CachedFirstFailGate = null;
            item.CachedFirstFailGateIndex = -1;
            item.CachedBrief = null;
            item.CachedFanoutScore = decimal.MinValue;
            item.CachedHunterScore = decimal.MinValue;
            item.CachedOpportunityScore = decimal.MinValue;
            item.OrderBookImbalance = 0m;
            item.CumulativeVolumeDelta = 0m;
            item.Family = "NONE";
            item.EntryLevel = 0m;
            item.InvalidationLevel = 0m;
            item.TargetLevel = 0m;
            item.LiquidityZone = "NONE";
            item.Confidence = 0m;
            item.SlotStatus = "NONE";
            item.CorrelationStatus = "NONE";
            item.Rank = 0;
        }
    }
}
