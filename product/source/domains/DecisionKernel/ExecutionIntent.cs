using System;

namespace Apex.Domains.DecisionKernel
{
    // The executor's decision->order layer, DRY (no submission). Translates a SizedPosition into a
    // concrete, exchange-legal order intent: quantity rounded to the symbol's lot step, validated
    // against min-qty and min-notional. A real executor would submit these; the dry-run executor only
    // logs them. This exists so the full pipeline (edge -> route -> size -> ORDER) can be built and
    // proven without ever placing an order — the one place a bug would cost real money.

    public sealed class OrderIntent
    {
        public string Symbol { get; set; }
        public string Side { get; set; }            // BUY (open LONG / close SHORT) or SELL
        public decimal Qty { get; set; }
        public string OrderType { get; set; }        // "MARKET" (taker entry, matches the proven model)
        public bool ReduceOnly { get; set; }
        public decimal RefPrice { get; set; }        // mark price used to size
        public decimal EstNotionalUsd { get; set; }
        public bool Valid { get; set; }
        public string RejectReason { get; set; }
    }

    public static class ExecutionIntent
    {
        // Position side ("LONG"/"SHORT") -> exchange order side for an ENTRY. Funding harvest enters as
        // a taker MARKET order (the proven model fills at the mark; maker limits adverse-select).
        public static OrderIntent BuildEntry(string symbol, string positionSide, decimal notionalUsd,
            decimal markPrice, decimal stepSize, decimal minQty, decimal minNotional)
        {
            var oi = new OrderIntent
            {
                Symbol = symbol,
                Side = string.Equals(positionSide, "LONG", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL",
                OrderType = "MARKET",
                ReduceOnly = false,
                RefPrice = markPrice
            };
            if (markPrice <= 0m) { oi.Valid = false; oi.RejectReason = "no mark price"; return oi; }
            decimal raw = notionalUsd / markPrice;
            decimal qty = RoundToStep(raw, stepSize);
            oi.Qty = qty;
            oi.EstNotionalUsd = qty * markPrice;
            if (qty < minQty || qty <= 0m) { oi.Valid = false; oi.RejectReason = "below minQty"; return oi; }
            if (minNotional > 0m && oi.EstNotionalUsd < minNotional) { oi.Valid = false; oi.RejectReason = "below minNotional"; return oi; }
            oi.Valid = true;
            return oi;
        }

        // Close an open position: opposite side, reduce-only, full quantity.
        public static OrderIntent BuildExit(string symbol, string positionSide, decimal qty, decimal markPrice)
        {
            return new OrderIntent
            {
                Symbol = symbol,
                Side = string.Equals(positionSide, "LONG", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY",
                OrderType = "MARKET",
                ReduceOnly = true,
                RefPrice = markPrice,
                Qty = qty,
                EstNotionalUsd = qty * markPrice,
                Valid = qty > 0m,
                RejectReason = qty > 0m ? null : "zero qty"
            };
        }

        // HARD safety gate for any real submission path: only a base URL that is explicitly Binance
        // TESTNET (or a mock) may ever receive orders from the funding executor. Any mainnet/ambiguous
        // URL returns false -> the caller MUST abort. This is the guardrail that makes an accidental
        // mainnet order structurally impossible in the executor's submit path.
        public static bool IsTestnetSafe(string baseUrl)
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) return false;
            bool isTestnet = baseUrl.IndexOf("testnet", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isMock = baseUrl.IndexOf("mock", StringComparison.OrdinalIgnoreCase) >= 0;
            bool looksMainnet = baseUrl.IndexOf("fapi.binance.com", StringComparison.OrdinalIgnoreCase) >= 0;
            return (isTestnet || isMock) && !looksMainnet;
        }

        // Round DOWN to the lot step (never over-size). stepSize<=0 -> pass through.
        public static decimal RoundToStep(decimal qty, decimal stepSize)
        {
            if (stepSize <= 0m) return qty;
            return Math.Floor(qty / stepSize) * stepSize;
        }
    }
}
