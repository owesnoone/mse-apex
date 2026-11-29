namespace Apex.Domains.MakerExecution
{
    public static class MakerOrderExecutor
    {
        public static string ValidateIntent(MakerTradeIntent intent)
        {
            if (intent == null)
                return "INTENT_MISSING";

            bool isTakerFallbackEmergency = string.Equals(intent.Style, "TAKER_FALLBACK_EMERGENCY", System.StringComparison.OrdinalIgnoreCase);

            if (isTakerFallbackEmergency)
            {
                if (!string.Equals(intent.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(intent.Route, "USDT_TAKER", System.StringComparison.OrdinalIgnoreCase))
                    return "ROUTE_NOT_USDT_MAKER";
            }
            else
            {
                if (!string.Equals(intent.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase))
                    return "ROUTE_NOT_USDT_MAKER";
            }

            if (!string.Equals(intent.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(intent.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase))
                return "SIDE_NOT_EXECUTABLE";

            if (isTakerFallbackEmergency)
            {
                if (!string.Equals(intent.OrderType, "MARKET", System.StringComparison.OrdinalIgnoreCase))
                    return "ORDER_TYPE_NOT_MARKET";
            }
            else
            {
                if (!string.Equals(intent.OrderType, "LIMIT", System.StringComparison.OrdinalIgnoreCase))
                    return "ORDER_TYPE_NOT_LIMIT";
                if (!string.Equals(intent.TimeInForce, "GTX", System.StringComparison.OrdinalIgnoreCase))
                    return "TIME_IN_FORCE_NOT_GTX";
                if (!string.Equals(intent.Style, "MAKER_POST_ONLY", System.StringComparison.OrdinalIgnoreCase))
                    return "STYLE_NOT_MAKER_POST_ONLY";
            }

            if (intent.ReduceOnly)
                return "ENTRY_INTENT_REDUCE_ONLY_FORBIDDEN";

            if (isTakerFallbackEmergency)
            {
                if (intent.Quantity <= 0m || intent.SizeUsdt <= 0m || intent.Leverage <= 0)
                    return "INTENT_SIZE_OR_PRICE_MISSING";
            }
            else
            {
                if (intent.EntryLimitPrice <= 0m || intent.Quantity <= 0m || intent.SizeUsdt <= 0m || intent.Leverage <= 0)
                    return "INTENT_SIZE_OR_PRICE_MISSING";
            }

            return "INTENT_VALID";
        }
    }
}
