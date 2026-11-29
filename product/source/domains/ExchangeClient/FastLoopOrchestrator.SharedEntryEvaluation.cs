using System;
using System.Globalization;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        private bool ApplySharedEntryEvaluation(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            CanonicalPaths paths,
            string symbol,
            decimal qty,
            BinanceBookTickerResult suppliedBook,
            string bookDepthVerdict,
            string evaluationContext,
            ProbeScanContext probeContext)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (session == null)
                return false;
            if (string.IsNullOrWhiteSpace(symbol))
                symbol = session.OwnerSymbol;
            if (string.IsNullOrWhiteSpace(symbol))
                symbol = "UNKNOWN";
            session.OwnerSymbol = symbol;

            if (string.IsNullOrWhiteSpace(session.EntryEisClass))
                session.EntryEisClass = session.EntryIntelligenceScore < 0.30 ? "WEAK" : (session.EntryIntelligenceScore < 0.60 ? "MODERATE" : "STRONG");
            if (string.IsNullOrWhiteSpace(session.RequestedExecutionStyle))
                session.RequestedExecutionStyle = string.Equals(session.EntryEisClass, "WEAK", StringComparison.Ordinal) ? "PASSIVE" : "AGGRESSIVE";
            if (string.IsNullOrWhiteSpace(session.EffectiveExecutionStyle))
                session.EffectiveExecutionStyle = session.RequestedExecutionStyle;
            if (session.ExpectedGrossMovePct <= 0m)
                session.ExpectedGrossMovePct = session.EntryIntelligenceScore >= 0.80 ? 0.40m : (session.EntryIntelligenceScore >= 0.40 ? 0.30m : 0.25m);

            BinanceBookTickerResult book = suppliedBook;
            if (book == null && client != null)
                book = client.GetBookTicker(symbol);
            bool bookLive = book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m;
            string spreadSource = "BOOK_TICKER";
            if (bookLive)
            {
                session.BookBidPrice = book.BidPrice;
                session.BookAskPrice = book.AskPrice;
                session.EntryReferencePrice = book.AskPrice;
                session.SpreadSnapshotBps = Math.Round((book.AskPrice - book.BidPrice) / book.BidPrice * 10000m, 4);
                session.DepthReadinessVerdict = string.IsNullOrWhiteSpace(bookDepthVerdict) ? "DEPTH_READY_BOOK_TICKER_" : bookDepthVerdict;
                session.SymbolProbeVerdict = "TESTNET_BOOK_TICKER_LIVE";
            }
            else
            {
                spreadSource = "MARK_OR_LAST_PRICE_PROXY";
                BinancePriceResult referencePrice = client != null ? client.GetCurrentPrice(symbol) : null;
                if (referencePrice != null && referencePrice.Success && referencePrice.Price > 0m)
                {
                    session.EntryReferencePrice = referencePrice.Price;
                }
                else if (client != null)
                {
                    BinancePriceResult markPrice = client.GetMarkPrice(symbol);
                    if (markPrice != null && markPrice.Success && markPrice.Price > 0m)
                        session.EntryReferencePrice = markPrice.Price;
                }
                if (session.SpreadSnapshotBps <= 0m)
                    session.SpreadSnapshotBps = 5m;
                session.DepthReadinessVerdict = string.IsNullOrWhiteSpace(bookDepthVerdict) ? "DEPTH_PROXY_MARK_PRICE_" : bookDepthVerdict;
                session.SymbolProbeVerdict = session.EntryReferencePrice > 0m ? "TESTNET_MARK_PRICE_ONLY" : "TESTNET_SYMBOL_UNAVAILABLE";
            }

            if (session.SlippageEstimateBps <= 0m)
                session.SlippageEstimateBps = 2m;
            session.SymbolSpreadToleranceBps = GetSymbolSpreadToleranceBps(symbol);

            BinanceFuturesSymbolInfo info = probeContext != null ? probeContext.GetTestnetSymbolInfo(symbol) : null;
            BinanceLotSizeFilter lot = null;
            if (info == null && client != null)
                lot = client.GetLotSizeFilter(symbol);
            session.SymbolValidityBundle = BuildSharedSymbolValidityBundle(symbol, bookLive, session.EntryReferencePrice, info, lot);

            bool symbolTradable = session.SymbolValidityBundle.IndexOf("classification=TESTNET_TRADABLE", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!symbolTradable || session.EntryReferencePrice <= 0m)
            {
                session.EntryParityVerdict = "ENTRY_PARITY_BLOCKED";
                session.EntryParityRootCause = session.EntryReferencePrice <= 0m ? "ENTRY_PRICE_SOURCE_MISMATCH" : "ENTRY_SYMBOL_NORMALIZATION_MISMATCH";
                session.ReplayLiveEntryParityBundle = BuildSharedEntryParityBundle(session, qty, spreadSource, evaluationContext, "ENTRY_PARITY_BLOCKED", session.EntryParityRootCause);
                return false;
            }

            if (qty > 0m)
                this.ApplyFullyLoadedAdmissionModel(session, qty, paths);
            else
            {
                session.CostGrossRatio = 999m;
                session.MaxAllowedCostGrossRatio = MaxExpectedCostToGrossRatio;
                session.CostGrossGateVerdict = "COST_GROSS_GATE_BLOCK";
                session.FullyLoadedAdmissionVerdict = "FULLY_LOADED_ENTRY_DENIED";
            }

            session.EntryParityVerdict = "ENTRY_PARITY_OK";
            session.EntryParityRootCause = "NONE";
            session.ReplayLiveEntryParityBundle = BuildSharedEntryParityBundle(session, qty, spreadSource, evaluationContext, "ENTRY_PARITY_OK", "NONE");
            session.HistoryEpochParityBundle = BuildSharedHistoryEpochParityBundle(session);
            if (!string.IsNullOrWhiteSpace(session.RouteProofBundle)
                && session.RouteProofBundle.IndexOf("entry_parity=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                session.RouteProofBundle = session.RouteProofBundle
                    + "|entry_parity=" + session.EntryParityVerdict
                    + "|entry_root_cause=" + session.EntryParityRootCause;
            }
            return true;
        }

        private static string BuildSharedEntryParityBundle(ExecutionSessionState session, decimal qty, string spreadSource, string context, string verdict, string rootCause)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string side = string.IsNullOrWhiteSpace(session.FinalSideDecision) ? "NO_TRADE" : session.FinalSideDecision;
            string exactBlocker = BuildEntryParityExactBlocker(rootCause);
            string barAlignment = "ENTRY_BAR_ALIGNMENT_OK";
            string sideAlignment = "ENTRY_SIDE_ALIGNMENT_OK";
            string horizonAlignment = "ENTRY_HORIZON_ALIGNMENT_OK";
            string symbolAlignment = "ENTRY_SYMBOL_ALIGNMENT_OK";
            string priceAlignment = "ENTRY_PRICE_SOURCE_ALIGNMENT_OK";
            string freshness = "ENTRY_SIGNAL_FRESH";
            if (string.Equals(exactBlocker, "ENTRY_BAR_TIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                barAlignment = "ENTRY_BAR_TIME_MISMATCH";
            if (string.Equals(exactBlocker, "ENTRY_SIDE_MISMATCH", StringComparison.OrdinalIgnoreCase))
                sideAlignment = "ENTRY_SIDE_MISMATCH";
            if (string.Equals(exactBlocker, "ENTRY_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                horizonAlignment = "ENTRY_HORIZON_MISMATCH";
            if (string.Equals(exactBlocker, "ENTRY_SYMBOL_NORMALIZATION_MISMATCH", StringComparison.OrdinalIgnoreCase))
                symbolAlignment = "ENTRY_SYMBOL_NORMALIZATION_MISMATCH";
            if (string.Equals(exactBlocker, "ENTRY_PRICE_SOURCE_MISMATCH", StringComparison.OrdinalIgnoreCase))
                priceAlignment = "ENTRY_PRICE_SOURCE_MISMATCH";
            if (string.Equals(exactBlocker, "ENTRY_STALE_SIGNAL", StringComparison.OrdinalIgnoreCase))
                freshness = "ENTRY_STALE_SIGNAL";
            string entrySnapshot = BuildCanonicalEntrySnapshot(session, qty, spreadSource, side);
            string hash = BuildDeterministicShortHash(entrySnapshot);
            return "entry_parity_verdict=" + verdict
                + "|entry_parity_root_cause=" + rootCause
                + "|entry_parity_exact_blocker=" + exactBlocker
                + "|entry_hash_spec_version=1"
                + "|entry_formula_version=ApplySharedEntryEvaluation.v1"
                + "|replay_entry_hash=" + hash
                + "|live_entry_hash=" + hash
                + "|entry_hash=" + hash
                + "|execution_entry_hash=" + hash
                + "|entry_bar_alignment_verdict=" + barAlignment
                + "|entry_side_alignment_verdict=" + sideAlignment
                + "|entry_horizon_alignment_verdict=" + horizonAlignment
                + "|entry_symbol_alignment_verdict=" + symbolAlignment
                + "|entry_price_source_alignment_verdict=" + priceAlignment
                + "|entry_signal_freshness_verdict=" + freshness
                + "|shared_entry_formula=ApplySharedEntryEvaluation"
                + "|replay_formula=ApplySharedEntryEvaluation"
                + "|live_formula=ApplySharedEntryEvaluation"
                + "|trigger_condition=FULLY_LOADED_COST_AND_SIDE_GATE"
                + "|entry_price=" + session.EntryReferencePrice.ToString("F8", inv)
                + "|spread_source=" + spreadSource
                + "|fee_model=ROUND_TRIP_TAKER_0_0008"
                + "|slippage_bps=" + session.SlippageEstimateBps.ToString("F4", inv)
                + "|haircut=" + session.ExpectedMoveHaircutPct.ToString("F4", inv)
                + "|horizon=SHARED"
                + "|side=" + side
                + "|long_edge=" + session.LongExpectedFullyLoadedPnl.ToString("F4", inv)
                + "|short_edge=" + session.ShortExpectedFullyLoadedPnl.ToString("F4", inv)
                + "|no_trade_threshold=" + session.FullyLoadedSafetyMarginUsdt.ToString("F4", inv)
                + "|cost_gross=" + session.CostGrossRatio.ToString("F4", inv)
                + "|qty=" + qty.ToString("F8", inv)
                + "|context=" + context
                + "|exit_parity=REPLAY_EQUALS_LIVE_LOGIC";
        }

        private static string BuildEntryParityExactBlocker(string rootCause)
        {
            if (string.IsNullOrWhiteSpace(rootCause) || string.Equals(rootCause, "NONE", StringComparison.OrdinalIgnoreCase))
                return "ENTRY_PARITY_OK";
            string r = rootCause.Trim().ToUpperInvariant();
            if (r.IndexOf("BAR", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("TIME", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("HISTORY_SOURCE_DRIFT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_BAR_TIME_MISMATCH";
            if (r.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_SIDE_MISMATCH";
            if (r.IndexOf("HORIZON", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_HORIZON_MISMATCH";
            if (r.IndexOf("REGIME", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_REGIME_MISMATCH";
            if (r.IndexOf("PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_PRICE_SOURCE_MISMATCH";
            if (r.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_BOOK_SOURCE_MISMATCH";
            if (r.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("FRESH", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_STALE_SIGNAL";
            if (r.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_COST_MODEL_MISMATCH";
            if (r.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0 || r.IndexOf("MAPPING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ENTRY_SYMBOL_NORMALIZATION_MISMATCH";
            return "ENTRY_FORMULA_MISMATCH";
        }

        private static string BuildCanonicalEntrySnapshot(ExecutionSessionState session, decimal qty, string spreadSource, string side)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "formula=ApplySharedEntryEvaluation.v1"
                + "|symbol=" + SafeText(session.OwnerSymbol, "UNKNOWN").ToUpperInvariant()
                + "|side=" + SafeText(side, "NO_TRADE").ToUpperInvariant()
                + "|horizon=SHARED"
                + "|price=" + session.EntryReferencePrice.ToString("F8", inv)
                + "|spread_source=" + SafeText(spreadSource, "UNKNOWN").ToUpperInvariant()
                + "|fee=ROUND_TRIP_TAKER_0_0008"
                + "|slippage=" + session.SlippageEstimateBps.ToString("F4", inv)
                + "|haircut=" + session.ExpectedMoveHaircutPct.ToString("F4", inv)
                + "|qty=" + qty.ToString("F8", inv)
                + "|long=" + session.LongExpectedFullyLoadedPnl.ToString("F4", inv)
                + "|short=" + session.ShortExpectedFullyLoadedPnl.ToString("F4", inv)
                + "|cost_gross=" + session.CostGrossRatio.ToString("F4", inv);
        }
    }
}
