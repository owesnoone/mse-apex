using System;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    public static class TakerFallbackPolicy
    {
        public static bool AllowTakerFallback(ExecutionSessionState session, UnifiedExchangeClient client, string symbol, decimal qty, decimal originalEntryPrice, string side)
        {
            if (session == null || client == null)
                return false;

            if (session.SideConfidence < 0.95m)
                return false;

            BinanceBookTickerResult ticker = client.GetBookTicker(symbol);
            if (ticker == null || !ticker.Success)
                return false;

            decimal ask = ticker.AskPrice;
            decimal bid = ticker.BidPrice;
            if (bid <= 0m || ask <= bid)
                return false;

            decimal spreadBps = ((ask - bid) / bid) * 10000m;
            if (spreadBps > 15.0m)
                return false;

            string sideUpper = (side ?? "NONE").ToUpperInvariant();
            decimal newEntryPrice = (sideUpper == "BUY" || sideUpper == "LONG") ? ask : bid;
            decimal priceDiff = Math.Abs(newEntryPrice - originalEntryPrice);

            decimal sizeUsdt = qty * newEntryPrice;
            decimal extraFeeUsdt = sizeUsdt * 0.0002m;

            decimal costIncreaseUsdt = (qty * priceDiff) + extraFeeUsdt;
            decimal newExpectedNetUsdt = session.ExpectedFullyLoadedPnlUsdt - costIncreaseUsdt;

            return newExpectedNetUsdt > 0m;
        }

        public static BinanceOrderResult ExecuteTakerFallback(UnifiedExchangeClient client, string symbol, string side, decimal qty, string clientOrderId)
        {
            return client.PlaceMarketOrder(symbol, side, qty, clientOrderId);
        }
    }
}
