using System;

namespace Apex.Domains.ExchangeClient
{
    public sealed class MakerCostRepairInput
    {
        public decimal CostGap { get; set; }
        public string CostBlockerComponent { get; set; }
        public bool MakerPossible { get; set; }
        public decimal MakerExpectedNet { get; set; }
        public decimal TakerExpectedNet { get; set; }
        public decimal MakerFillProbability { get; set; }
        public decimal MakerWaitRisk { get; set; }
        public decimal MinMakerFillProbability { get; set; }
        public decimal BestCostGross { get; set; }
        public decimal MaxExpectedCostToGrossRatio { get; set; }
        public decimal HistoricalAverageMove { get; set; }
        public decimal OutOfSampleExpectancy { get; set; }
    }

    public sealed class MakerCostRepairPolicy
    {
        public string BuildRepairAction(MakerCostRepairInput input)
        {
            if (input == null)
                return "REBUILD_SCOPED_COST_TRUTH";
            if (input.CostGap <= 0m)
                return "NONE";
            if (BuildMakerRepairAllowed(input))
                return "RUN_MAKER_POST_ONLY_REPRICE_CHECK";

            string component = Normalize(input.CostBlockerComponent);
            if (IsSpreadComponent(component))
                return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
            if (IsDepthOrSlippageComponent(component))
                return "WAIT_DEPTH_RECOVERY_OR_ROTATE_SYMBOL";
            if (IsMoveOrFeeComponent(component))
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (IsIncompleteOrStaleComponent(component))
                return "REBUILD_SCOPED_COST_TRUTH";
            if (input.BestCostGross > input.MaxExpectedCostToGrossRatio)
                return "ROTATE_TO_LOWER_COST_SYMBOL";
            if (input.HistoricalAverageMove <= 0m || input.OutOfSampleExpectancy <= 0m)
                return "REFRESH_SIGNAL_OR_ROTATE_SYMBOL";
            return "TERMINALIZE_COST_DEAD_AND_ROTATE";
        }

        public string BuildMakerVsTakerVerdict(MakerCostRepairInput input)
        {
            if (input == null)
                return "REBUILD_SCOPED_COST_TRUTH";
            if (input.MakerPossible && input.MakerExpectedNet > input.TakerExpectedNet)
                return "MAKER_PREFERRED";
            if (input.CostGap <= 0m && input.TakerExpectedNet > 0m)
                return "MAKER_ROUTE_REQUIRED_TAKER_DIAGNOSTIC_ONLY";
            if (IsSpreadComponent(Normalize(input.CostBlockerComponent)))
                return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
            if (input.MakerFillProbability < input.MinMakerFillProbability)
                return "MAKER_NOT_POSSIBLE";
            return "TERMINALIZE_COST_DEAD_AND_ROTATE";
        }

        public bool BuildMakerRepairAllowed(MakerCostRepairInput input)
        {
            if (input == null)
                return false;
            if (!input.MakerPossible)
                return false;
            if (input.MakerFillProbability < input.MinMakerFillProbability)
                return false;
            if (input.MakerWaitRisk > 0.35m)
                return false;
            return input.MakerExpectedNet > input.TakerExpectedNet;
        }

        public string BuildMakerRepairBlocker(MakerCostRepairInput input)
        {
            if (input == null)
                return "NO_CANDIDATE";
            if (input.MakerFillProbability < input.MinMakerFillProbability)
                return "MAKER_FILL_PROBABILITY_TOO_LOW";
            if (input.MakerExpectedNet <= 0m)
                return "MAKER_EXPECTED_NET_NOT_POSITIVE";
            if (input.MakerWaitRisk > 0.35m)
                return "MAKER_WAIT_RISK_TOO_HIGH";
            if (input.MakerExpectedNet <= input.TakerExpectedNet)
                return "MAKER_NOT_BETTER_THAN_DIAGNOSTIC_TAKER";
            if (!input.MakerPossible)
                return "MAKER_NOT_POSSIBLE";
            return "NONE";
        }

        private static bool IsSpreadComponent(string component)
        {
            string safe = Normalize(component);
            return string.Equals(safe, "SPREAD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_TOO_WIDE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SPREAD_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDepthOrSlippageComponent(string component)
        {
            string safe = Normalize(component);
            return string.Equals(safe, "DEPTH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "DEPTH_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SYMBOL_LIQUIDITY_TOO_LOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_TOO_HIGH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "SLIPPAGE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FILL_RISK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXIT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMoveOrFeeComponent(string component)
        {
            string safe = Normalize(component);
            return string.Equals(safe, "EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXPECTED_MOVE_TOO_SMALL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_THRESHOLD", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_TOO_HIGH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FEE_COST_GROSS_BLOCK", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsIncompleteOrStaleComponent(string component)
        {
            string safe = Normalize(component);
            return string.Equals(safe, "COST_DATA_MISSING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "COST_OBJECT_INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "STALE_COST_SOURCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNIT_COST_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "UNKNOWN" : value.Trim();
        }
    }
}
