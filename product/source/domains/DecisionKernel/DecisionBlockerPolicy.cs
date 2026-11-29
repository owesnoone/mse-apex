namespace Apex.Domains.DecisionKernel
{
    public static class DecisionBlockerPolicy
    {
        public static string NextAction(string blocker, string gateBlocker, string fallback)
        {
            if (string.Equals(blocker, "EXPECTED_NET_NOT_POSITIVE", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_POSITIVE_NET_TYPED_BREADTH";
            if (IsCostBlocked(blocker))
                return "PROMOTE_OR_ROTATE_HORIZON";
            if (string.Equals(blocker, "OOS_NOT_VALIDATED", System.StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (string.Equals(blocker, "NO_OOS_PASS_EVIDENCE", System.StringComparison.OrdinalIgnoreCase))
                return "RUN_EVENT_TIME_OOS_PRIORITY_BATCH";
            if (string.Equals(blocker, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase))
                return "REFRESH_BOOK_DEPTH_OR_ROTATE";
            if (string.Equals(blocker, "BOOK_SNAPSHOT_MISSING", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_PRICE_REFERENCE";
            if (string.Equals(blocker, "POST_ONLY_PRICE_WOULD_CROSS_SPREAD", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_PRICE_REFERENCE";
            if (string.Equals(blocker, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_TESTNET_FILTERS_AND_RISK_SIZE";
            if (string.Equals(blocker, "EXCHANGE_FILTERS_NOT_READY", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_TESTNET_FILTERS";
            if (string.Equals(blocker, "CARD_INCOMPLETE_NON_EXECUTABLE", System.StringComparison.OrdinalIgnoreCase))
                return "BUILD_COMPLETE_DECISION_CARD_PROJECTION";
            if (string.Equals(blocker, "COST_OBJECT_INCOMPLETE", System.StringComparison.OrdinalIgnoreCase))
                return "BUILD_COMPLETE_DECISION_CARD_PROJECTION";
            if (string.Equals(blocker, "HORIZON_TYPED_ECONOMICS_MISSING", System.StringComparison.OrdinalIgnoreCase))
                return "HYDRATE_HORIZON_TYPED_ECONOMICS";
            if (string.Equals(blocker, "EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN", System.StringComparison.OrdinalIgnoreCase))
                return "MONITOR_KNOWN_OWN_OR_BLOCK_UNKNOWN_EXPOSURE";
            if (!string.Equals(gateBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                && (string.Equals(blocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "NO_LEGAL_EXECUTABLE_CANDIDATE", System.StringComparison.OrdinalIgnoreCase)))
                return NextAction(gateBlocker, "NONE", fallback);
            return KernelText.FirstNonNone(fallback, "WAIT_NEXT_KERNEL_CYCLE");
        }

        private static bool IsCostBlocked(string blocker)
        {
            return string.Equals(blocker, "EXPECTED_NET_NOT_POSITIVE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "MTC_BELOW_PRIORITY", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "COST_GAP_POSITIVE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(blocker, "OOS_PASS_EDGE_RACE_DROPPED_BY_COST", System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
