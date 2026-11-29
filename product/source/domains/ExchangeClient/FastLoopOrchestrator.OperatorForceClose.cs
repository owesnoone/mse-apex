using System;
using System.Collections.Generic;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        // One-time operator-authorized cutover utility (2026-07-15, horizon-removal teardown,
        // manifest step "retire legacy engine" -- see architecture design docs).
        // The operator explicitly chose to force-close any still-open legacy horizon-engine paper
        // position rather than let it wind down naturally, since EdgeLibrary is now the sole live
        // decision source for new entries (see ExecutionParams.GetLegacyHorizonEntryRetired and the
        // gates in HandleNotStarted / HandleSecondaryNotStarted / TrySubmitReadyTestnetOrder).
        //
        // This reuses the SAME proven primitives the codebase already composes for its own urgent
        // exits -- UnifiedExchangeClient's taker order call (reduceOnly:true) + ApplySellFill -- exactly
        // the pattern already used by the existing EMERGENCY_TAKER_EXIT path in HandlePositionActive
        // (FastLoopOrchestrator.SessionStateMachine.cs). It is NOT a new close mechanism: it is the
        // same fill-then-bookkeep composition, invoked immediately instead of waiting for the normal
        // invalidation-breach condition. CloseReason is distinct so it is never confused with a
        // natural exit in the ledger/history. This never reads or writes storage/paper_edgelib/* --
        // that isolated paper-track is untouched.
        public sealed class ForceCloseRecord
        {
            public ForceCloseRecord()
            {
                this.Blocker = "NONE";
                this.Symbol = "NONE";
                this.Side = "NONE";
                this.PreCloseSessionStatus = "NONE";
                this.PostCloseSessionStatus = "NONE";
            }

            public string Slot { get; set; }
            public bool WasOpen { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal ExitPrice { get; set; }
            public decimal Qty { get; set; }
            public decimal RealizedPnlUsdt { get; set; }
            public string PreCloseSessionStatus { get; set; }
            public string PostCloseSessionStatus { get; set; }
            public string Blocker { get; set; }
        }

        public List<ForceCloseRecord> ForceCloseAllOpenLegacyPositions(
            CanonicalPaths paths,
            UnifiedExchangeClient client,
            string writerService,
            string writerRole)
        {
            const string reason = "OPERATOR_FORCED_CUTOVER_CLOSE_2026_07_15";
            var results = new List<ForceCloseRecord>();

            var primary = this.LoadSessionState(paths);
            var primaryRecord = this.ForceCloseOne("PRIMARY", primary, client, reason, paths);
            if (primaryRecord.WasOpen)
            {
                this.SaveSessionState(paths, primary, writerService, writerRole);
                if (string.Equals(primary.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))
                {
                    try { this.PersistLastClosedSession(paths, primary, LastClosedPrimaryFile); } catch { }
                    try { this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, primary); } catch { }
                }
            }
            results.Add(primaryRecord);

            var secondary = this.LoadSecondarySessionState(paths);
            var secondaryRecord = this.ForceCloseOne("SECONDARY", secondary, client, reason, paths);
            if (secondaryRecord.WasOpen)
            {
                this.SaveSecondarySessionState(paths, secondary);
                if (string.Equals(secondary.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))
                {
                    try { this.PersistLastClosedSession(paths, secondary, LastClosedSecondaryFile); } catch { }
                    try { this.appendEconomicLedgerRuntime.AppendEconomicLedger(paths, secondary); } catch { }
                }
            }
            results.Add(secondaryRecord);

            return results;
        }

        private ForceCloseRecord ForceCloseOne(
            string slot,
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string reason,
            CanonicalPaths paths)
        {
            var record = new ForceCloseRecord { Slot = slot, PreCloseSessionStatus = session != null ? session.SessionStatus : "NONE" };

            bool eligible = session != null
                && client != null
                && session.BuyOrderId > 0L
                && session.SellOrderId <= 0L
                && (string.Equals(session.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase));
            record.WasOpen = eligible;
            if (!eligible)
                return record;

            string symbol = FirstNonNone(session.ProofOwnerSymbol, session.OwnerSymbol, "NONE");
            bool shortDirection = IsShortDirection(session);
            record.Symbol = symbol;
            record.Side = shortDirection ? "SHORT" : "LONG";
            record.EntryPrice = session.BuyAvgPrice;
            record.Qty = session.BuyExecutedQty > 0m ? session.BuyExecutedQty : ComputeDynamicPrimaryTradeQty(client, symbol);

            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase) || record.Qty <= 0m)
            {
                record.Blocker = "FORCE_CLOSE_MISSING_SYMBOL_OR_QTY";
                return record;
            }

            string closeSide = shortDirection ? "BUY" : "SELL";
            string clientOrderId = "apex-forceclose-" + symbol + "-" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            BinanceOrderResult fill = null;
            // This is a deliberate, one-time, operator-authorized forced exit -- the same class of
            // exception as the existing EMERGENCY_TAKER_EXIT path (FastLoopOrchestrator.SessionStateMachine.cs),
            // which needs a guaranteed immediate fill rather than a passive post-only GTX order that
            // could sit unfilled. Matches that precedent's exact classification, not the normal
            // entry/exit/repair-exit path the runtime execution law targets.
            try { fill = client.PlaceMarketOrder (symbol, closeSide, record.Qty, clientOrderId, true); }
            catch (Exception ex) { record.Blocker = "FORCE_CLOSE_ORDER_EXCEPTION: " + ex.Message; }

            if (fill == null || !fill.Success)
            {
                record.Blocker = string.Equals(record.Blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? "FORCE_CLOSE_ORDER_FAILED: " + (fill != null ? fill.Error : "null result")
                    : record.Blocker;
                return record;
            }

            // Simulated PlaceMarketOrder does not populate CummulativeQuoteQty (only real
            // testnet REST responses do) -- normalize it here so ApplySellFill's realized-PnL
            // math is correct, without touching ApplySellFill or PlaceMarketOrder themselves.
            if (fill.CummulativeQuoteQty <= 0m && fill.ExecutedQty > 0m && fill.Price > 0m)
                fill.CummulativeQuoteQty = fill.Price * fill.ExecutedQty;

            session.CloseReason = reason;
            session.SellOrderId = fill.OrderId;
            session.SellClientOrderId = fill.ClientOrderId;
            session.SellStatus = fill.Status ?? "FILLED";
            session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");

            if (IsFilledStatus(fill.Status))
            {
                ApplySellFill(session, fill);
                session.SessionStatus = "CLOSED";
                try { this.EmitTradeClose(session, reason, paths, null, null, null); } catch { }
            }
            else
            {
                session.SessionStatus = "EXIT_PENDING";
            }

            record.ExitPrice = session.SellAvgPrice;
            record.RealizedPnlUsdt = session.RealizedPnlUsdt;
            record.PostCloseSessionStatus = session.SessionStatus;
            record.Blocker = "NONE";
            return record;
        }
    }
}
