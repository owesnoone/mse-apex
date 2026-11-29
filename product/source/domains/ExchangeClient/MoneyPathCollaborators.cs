using System.Collections.Generic;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    /// <summary>
    /// Everything the EdgeLibrary decision cycle reads from the market, and nothing else.
    ///
    /// WHY THIS EXISTS. Step 4 of orchestrator-extraction-plan.md: make the decision cycle callable
    /// from a test without starting services. Lifting the money path into its own class (step 3) made
    /// it constructible; it did not make it drivable, because the cycle's second gate is
    /// <c>mainnetReadOnlyClient == null -&gt; NO_READONLY_CLIENT</c> and the only thing that satisfied
    /// it was a sealed class that opens sockets to Binance.
    ///
    /// WHY IT IS THIS NARROW. Measured, not guessed: the money path calls exactly these six methods on
    /// the read-only client, and reads no property or field of it. A wider interface would be a wider
    /// claim about what the money path depends on than the code supports.
    ///
    /// This is a read-only surface by construction. Nothing here can move money.
    /// </summary>
    public interface IMarketDataSource
    {
        Dictionary<string, decimal> GetAllFundingRates();

        Dictionary<string, decimal> GetFundingVelocity(Dictionary<string, decimal> currentRates);

        Dictionary<string, decimal> GetAllMarkPrices();

        BinancePriceResult GetCurrentPrice(string symbol);

        BinanceLotSizeFilter GetLotSizeFilter(string symbol);

        List<BinanceFuturesSymbolInfo> GetActiveQuarterlyContracts(string baseSymbol);
    }

    /// <summary>
    /// Everything the EdgeLibrary decision cycle does to an account, and nothing else.
    ///
    /// The nine methods the money path actually calls on <see cref="UnifiedExchangeClient"/>, measured
    /// the same way: no property or field of it is read anywhere in the cycle.
    ///
    /// A NOTE ON THE ORDER-PLACEMENT INVARIANT. `EdgeLibrary is the only way into a position` is
    /// asserted as a source-level census of `client.PlaceLimitMakerOrder(` call sites
    /// (TestEdgeLibraryIsTheOnlyEntryPathToTheExchange), which counts text and is unaffected by whether
    /// the receiver's static type is a class or an interface. This interface widens what can RECEIVE a
    /// placement in a test; it does not widen what can place one in production, where the only
    /// implementation is UnifiedExchangeClient and the only construction site is the orchestrator.
    /// </summary>
    public interface ITradingGateway
    {
        List<BinanceAccountBalance> GetAccountBalances(out string error);

        List<BinanceFuturesPosition> GetFuturesPositions(out string error);

        List<BinanceOrderResult> GetAllOpenOrders(out string error);

        List<BinanceUserTradeResult> GetUserTrades(string symbol, int limit, out string error);

        BinanceBookTickerResult GetBookTicker(string symbol);

        BinanceOrderResult QueryOrder(string symbol, long orderId);

        BinanceOrderResult QueryOrderByClientOrderId(string symbol, string clientOrderId);

        BinanceOrderResult CancelOrder(string symbol, long orderId);

        BinanceOrderResult PlaceLimitMakerOrder(string symbol, string side, decimal qty, decimal price, string clientOrderId);

        BinanceOrderResult PlaceLimitMakerOrder(string symbol, string side, decimal qty, decimal price, string clientOrderId, bool reduceOnly);

        // FOUND BY THE COMPILER, NOT BY THE SURVEY. The collaborator surface was measured as direct
        // `client.X(` calls inside the money path's own file, which reported nine methods and no market
        // order. It missed this one, because the money path reaches it INDIRECTLY:
        // StopExitTakerFallbackPolicy.ExecuteTakerFallback(client, ...) -> client.PlaceMarketOrder(...).
        // A stop exit the maker book will not fill escalates to a taker market order through that
        // helper, so the money path can and does place market orders.
        //
        // Exactly the shape of blindness the order-placement census had until 2026-08-18 -- counting
        // where the text appears rather than what the path can reach. Recorded here rather than
        // quietly patched, because the next narrow interface drawn over this code will be measured the
        // same wrong way unless the lesson is written where it will be read.
        BinanceOrderResult PlaceMarketOrder(string symbol, string side, decimal qty, string clientOrderId, bool reduceOnly);
    }
}
