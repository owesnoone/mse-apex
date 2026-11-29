using System;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    // TAKER FALLBACK FOR STOP-TRIGGERED EXITS ONLY (2026-08-04, real-money finding). Every exit in this
    // runtime is deliberately post-only maker (see the "no market orders" law FastLoopOrchestrator*.cs
    // enforces and TakerFallbackPolicy.cs's own comment) -- correct for normal entries and hold-expiry
    // exits, where the trade has no urgency and paying the spread away is a pure cost with no offsetting
    // benefit. A CATASTROPHE STOP is economically different: the position has already breached its risk
    // limit, and every cycle spent waiting for a passive fill while price keeps moving adversely is
    // realized as EXTRA loss, not saved spread. Found live 2026-08-04: real stop exits averaged
    // -114.7bps against a configured -75bps stop (n=245) -- a ~40bps gap from the zero-slippage backtest,
    // caused by the reprice-escalation ladder (ExitRepriceEscalationStep) asymptotically approaching but,
    // by AggressiveMakerPrice's own 0.95 cap, NEVER reaching a spread-crossing price. Re-testing the
    // honest backtest engine with this real gap applied as a flat per-stop haircut confirmed the stop
    // WIDTH itself is not the problem (75bps still wins over 100/125/150bps even under the haircut) --
    // the execution MECHANISM is. This is a narrow, deliberately guarded carve-out in that law, not a
    // repeal of it: kept in its OWN file (never in FastLoopOrchestrator*.cs, which a hard test asserts
    // contains zero market-order calls for entry, normal exit, or repair exit) with its own visible
    // guard conditions, mirroring exactly how TakerFallbackPolicy.cs already carves out the one
    // sanctioned entry-side exception. See edge-registry.md for the full investigation trail.
    public static class StopExitTakerFallbackPolicy
    {
        // A stop is urgent, but not so urgent that the very FIRST exit attempt should skip the maker
        // economics the rest of this runtime is built around -- require the maker to have already gone
        // stale and been re-priced at least this many times (each cycle is ExitRepriceAgeMs=120s, so 2
        // reprices means the maker had a genuine ~4 minutes to fill on its own) before ever considering
        // taker. This bounds the WORST case (a fast, sustained adverse move) without changing behavior
        // for the common case (a maker fill within the first attempt or two).
        public const int MinRepriceCountBeforeTakerFallback = 2;

        // Refuse when the live spread is too wide -- a wide spread means the taker fill itself would be
        // far worse than the mark price the stop was evaluated against, defeating the point of
        // escalating. Same 15bps ceiling TakerFallbackPolicy already uses for the entry-side fallback.
        public const decimal MaxSpreadBpsForTakerFallback = 15.0m;

        // isConfirmedStop must be the EXACT boolean ShouldClose returned this cycle (`stopped`), never
        // p.ExitStopped read back later -- see ExecuteEdgeLibraryOrders section B, which sets ExitReason
        // from the same local before this policy is ever consulted. Hold-expiry and trailing-mfe exits
        // must NEVER reach this path; there is no urgency argument for them.
        public static bool ShouldEscalateToTaker(bool isConfirmedStop, int exitRepriceCount, decimal bidPrice, decimal askPrice)
        {
            if (!isConfirmedStop) return false;
            if (exitRepriceCount < MinRepriceCountBeforeTakerFallback) return false;
            if (bidPrice <= 0m || askPrice <= bidPrice) return false;
            decimal spreadBps = (askPrice - bidPrice) / bidPrice * 10000m;
            return spreadBps <= MaxSpreadBpsForTakerFallback;
        }

        // reduceOnly is HARD true, not a caller-supplied flag -- this policy exists to close a position
        // that already breached its risk limit; it must never be capable of opening or flipping one.
        public static BinanceOrderResult ExecuteTakerFallback(ITradingGateway client, string symbol, string side, decimal qty, string clientOrderId)
        {
            return client.PlaceMarketOrder(symbol, side, qty, clientOrderId, true);
        }
    }
}
