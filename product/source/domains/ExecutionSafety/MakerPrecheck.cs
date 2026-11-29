using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionSafety
{
    public static class MakerPrecheck
    {
        private const decimal MinMoveToCost = 1.0000m;
        // private const decimal MinMakerFill = 0.3500m;

        public static MakerPrecheckResult Evaluate(CandidateSnapshot candidate)
        {
            var result = new MakerPrecheckResult();
            if (candidate == null)
                return Blocked("NO_CANDIDATE", "CandidateSnapshot missing.");

            bool isTakerFallbackEmergency = string.Equals(candidate.Style, "TAKER_FALLBACK_EMERGENCY", System.StringComparison.OrdinalIgnoreCase)
                && (string.Equals(candidate.Route, "USDT_TAKER", System.StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase))
                && candidate.ExpectedMoveBps > 50.0m;

            if (isTakerFallbackEmergency)
            {
                // Accept route and style
            }
            else
            {
                if (!string.Equals(candidate.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase))
                    return Blocked("ROUTE_NOT_USDT_MAKER", candidate.Route);
                if (!string.Equals(candidate.Style, "MAKER_POST_ONLY", System.StringComparison.OrdinalIgnoreCase))
                    return Blocked("STYLE_NOT_MAKER_POST_ONLY", candidate.Style);
            }

            if (!string.Equals(candidate.ExposureVerdict, "FLAT_OR_NONE", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.ExposureVerdict, "KNOWN_OWN_MANAGED", System.StringComparison.OrdinalIgnoreCase))
                return Blocked("EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN", candidate.ExposureVerdict);
            if (string.Equals(candidate.RiskSizingVerdict, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase))
                return Blocked("RISK_SIZE_NOT_DERIVABLE", candidate.RiskSizingBlocker);
            if (!string.Equals(candidate.ExchangeFilterStatus, "EXCHANGE_FILTERS_READY", System.StringComparison.OrdinalIgnoreCase))
                return Blocked("EXCHANGE_FILTERS_NOT_READY", candidate.ExchangeFilterStatus);
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)
                return Blocked("CARD_INCOMPLETE_NON_EXECUTABLE", "ENTRY_PRICE_OR_SIZE_MISSING");
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return Blocked("BOOK_SNAPSHOT_MISSING", "BID_ASK_REQUIRED");

            if (!isTakerFallbackEmergency)
            {
                if (string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase)
                    && candidate.EntryLimitPrice >= candidate.BookAskPrice)
                    return Blocked("POST_ONLY_PRICE_WOULD_CROSS_SPREAD", "LONG_ENTRY_AT_OR_ABOVE_ASK");
                if (string.Equals(candidate.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase)
                    && candidate.EntryLimitPrice <= candidate.BookBidPrice)
                    return Blocked("POST_ONLY_PRICE_WOULD_CROSS_SPREAD", "SHORT_ENTRY_AT_OR_BELOW_BID");
            }

            if (candidate.ExpectedNetBps <= 0m)
                return Blocked("EXPECTED_NET_NOT_POSITIVE", candidate.ExpectedNetBps.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (candidate.MoveToCostRatio < MinMoveToCost)
                return Blocked("MTC_BELOW_PRIORITY", candidate.MoveToCostRatio.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (candidate.CostGapBps > 0m)
                return Blocked("COST_GAP_POSITIVE", candidate.CostGapBps.ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (!isTakerFallbackEmergency)
            {
                bool isAligned = (string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase) && candidate.OrderBookImbalance > 0.15m)
                    || (string.Equals(candidate.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase) && candidate.OrderBookImbalance < -0.15m);
                candidate.MakerFillAdmission = 0.5m + (isAligned ? 0.15m : -0.15m);

                /*
                decimal requiredFill = candidate.MinMakerFillAdmissionRequired > 0m ? candidate.MinMakerFillAdmissionRequired : MinMakerFill;
                if (candidate.MakerFillAdmission < requiredFill && candidate.MakerFillAdmission > 0m)
                    return Blocked("MAKER_FILL_ADMISSION_TOO_LOW", candidate.MakerFillAdmission.ToString(System.Globalization.CultureInfo.InvariantCulture));
                */
            }
            result.Passed = true;
            result.Verdict = "FAST_MAKER_PRECHECK_PASS";
            result.Blocker = "NONE";
            result.Detail = "READY";
            return result;
        }

        private static MakerPrecheckResult Blocked(string blocker, string detail)
        {
            var result = new MakerPrecheckResult();
            result.Passed = false;
            result.Verdict = "FAST_MAKER_PRECHECK_BLOCKED";
            result.Blocker = blocker;
            result.Detail = detail;
            return result;
        }
    }
}
