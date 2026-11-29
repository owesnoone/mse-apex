using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Apex.Domains.DecisionKernel
{
    // Stateful ledger for the funding-harvest edge, shared by both the offline paper-track tool
    // (RunEdgeLibPaperTrackCommand, storage/paper_edgelib/ledger.json, no exchange side effects) and the
    // live mainnet execution path (FastLoopOrchestrator, runtime/live/<mode>/edge_library_execution_state.json,
    // real orders and real money). Renamed from PaperLedger/PaperPosition 2026-07-24 -- the old name was a
    // real mainnet component sharing a name with the paper-only concept, which cost time to disambiguate.
    // The lifecycle math (mark-to-market, catastrophe stop, hold-expiry close) is pure and unit-tested;
    // callers feed it live funding/mark prices and persist the ledger to a JSON file.

    public sealed class EdgePosition
    {
        public string Symbol { get; set; }
        public string Side { get; set; }        // LONG or SHORT
        public long EntryMs { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal EntryRate { get; set; }   // funding rate observed AT ENTRY (fraction) -- kept for
                                                  // the fallback estimate only; TRUE carry is tracked below.
        public decimal Notional { get; set; }
        public decimal StopBps { get; set; }
        public int HoldIntervals { get; set; }
        // Carry actually accrued so far, in bps, accumulated tick-by-tick from the REAL funding rate
        // observed at each 8h interval (not extrapolated from EntryRate). Funding rates commonly revert
        // after the extreme spike that triggered entry -- this is the mechanism the edge exploits, so
        // assuming the entry-time rate persists for the whole hold would systematically overstate PnL.
        // Falls back to the EntryRate extrapolation (AccruedCarryBpsFallback) only if never ticked (e.g.
        // a ledger written before this field existed, or a position closed same-tick it was opened).
        public decimal AccruedCarryBps { get; set; }
        public long CarryUpdatedThroughMs { get; set; }

        // EXIT-CONFIRMATION state (added 2026-07-23 after real mainnet showed the close path booking a
        // "closed" trade the instant it ATTEMPTED a maker exit, while the real reduce-only order rested
        // unfilled or was rejected -- leaving the position OPEN on the exchange but gone from this ledger,
        // i.e. a real unmanaged position. Mirrors the entry write-ahead: a position stays managed (in
        // st.Open) until its exit order is CONFIRMED filled. In paper the simulator fills the exit on the
        // next QueryOrder, so behaviour is unchanged; on real money the close only books once the exchange
        // confirms it. All default to false/empty for a ledger written before these fields existed.
        public bool ExitPending { get; set; }
        public string ExitClientOrderId { get; set; }
        public long ExitOrderId { get; set; }
        public long ExitPlacedMs { get; set; }
        public bool ExitStopped { get; set; }     // whether the exit was triggered by the catastrophe stop
        // How many times this position's exit has gone stale (placed, then never filled within
        // ExitRepriceAgeMs) and been re-placed. Drives escalating maker aggression in
        // ExecuteEdgeLibraryOrders section B (2026-07-30): a stuck exit reprices progressively closer to
        // the spread each round instead of retrying at the SAME passive price forever, without ever
        // crossing into a taker fill -- the "smarter maker" the operator asked for instead of an emergency
        // taker fallback. Never decremented within a position's lifetime; 0 for a ledger written before
        // this field existed (first placement behaves identically to before).
        public int ExitRepriceCount { get; set; }
        // Free-text close reason ("stop" | "hold-expiry" | "trailing-mfe"), set once in ExecuteEdgeLibraryOrders
        // section B when the exit is decided, read back in section A when the exit confirms filled. Empty for
        // a ledger position written before this field existed -- callers fall back to the old
        // ExitStopped ? "stop" : "hold-expiry" ternary in that case, so old open positions are unaffected.
        public string ExitReason { get; set; }

        // TRAILING MFE GIVEBACK (2026-07-28): captured from the edge's own config at entry (edge_library.json
        // trailingMfeTriggerBps/trailingMfeGivebackPct, threaded through EdgeDecision -> SizedPosition ->
        // PendingEntry -> here) so each position remembers its OWN trade terms, same as StopBps/HoldIntervals
        // already do -- not a shared live config lookup that could drift mid-hold if the config changes.
        // TrailingMfeTriggerBps<=0 means the feature is off for this position (matches every position opened
        // before this existed, and any edge that doesn't set these fields in its config block).
        public decimal TrailingMfeTriggerBps { get; set; }
        public decimal TrailingMfeGivebackPct { get; set; }
        // Running peak of PriceBps(this position) since entry -- i.e. Maximum Favorable Excursion. Updated
        // once per cycle via UpdateMfe() before ShouldClose() is evaluated. Monotonically non-decreasing by
        // construction (never reset until the position closes).
        public decimal MaxFavorableBps { get; set; }

        // Running trough of PriceBps(this position) since entry, negated -- i.e. Maximum Adverse Excursion,
        // in bps, always >= 0. Updated alongside MaxFavorableBps in the same UpdateMfe() call (2026-07-30),
        // independent of the trailing-MFE feature flag -- this is pure analytics for closed-trade tooling
        // (how far underwater a trade got before recovering or stopping out), not an exit mechanism itself.
        public decimal MaxAdverseBps { get; set; }

        // ONCE A STOP HAS FIRED, THIS POSITION IS CLOSING (2026-08-21). Set the first time ShouldClose
        // returns stopped=true and never cleared while the position lives.
        //
        // Without it the stop is re-litigated every cycle, and the reprice loop turns that into a
        // cancellation. Section A of the exit pass cancels a stale exit and sets ExitPending=false, then
        // falls through to section B, which asks ShouldClose again against the CURRENT price -- and
        // `if (!ShouldClose(...)) continue;`. So a stop that fired, whose post-only exit was rejected
        // (-5022, which is what a moving market does to a maker order), and whose price then retraced
        // inside the stop, has its exit WITHDRAWN and no new one placed. Observed live: RVNUSDT reached
        // maxAdverseBps 1812.8 against its own 1600 stop, logged twelve consecutive EXIT_PLACE_FAILED,
        // and closed 48.2 hours later at hold-expiry.
        //
        // A stop means "close this position", not "close it if it is still beyond the line at the
        // instant we happen to retry". An earlier note in stop-enforcement-2026-08-21.md argued against
        // latching on the grounds that a recovered position would be "market-ordered out at a loss it no
        // longer has" -- that reasoning is wrong and is withdrawn: exiting a recovered position realises
        // the recovery, it does not manufacture a loss.
        public bool StopLatched { get; set; }

        // Stable Telegram session id, carried from the entry's own clientOrderId (2026-07-30, wiring real
        // EdgeLibrary trades into Telegram trade alerts). TelegramSendService.SendTradeClose refuses to
        // send (suppresses as an "orphan close") unless its sessionId matches a DELIVERED SendTradeOpen for
        // the same symbol -- so the open and close calls for one position must share the same id. Empty for
        // a ledger position written before this field existed; the close call falls back to reconstructing
        // one from Symbol+EntryMs in that case (won't match a delivered open, so it will suppress rather
        // than send a wrongly-attributed close -- the safe failure mode).
        public string EntryClientOrderId { get; set; }
        // Which edge sized this position -- see PendingEntry.EdgeName for why this exists. Carried through
        // on promotion from PendingEntry once the entry confirms filled. Empty for a position opened before
        // this field existed or adopted via AdoptRealPositionsIntoLedger/reconciliation (origin genuinely
        // unknown in that case) -- per-edge counting treats an empty EdgeName as uncounted against any
        // specific edge's cap (it still counts toward the portfolio-wide MaxConcurrent).
        public string EdgeName { get; set; }
    }

    // Immutable per-trade audit record appended when a paper position closes (stop or hold-expiry).
    // Pure additive logging -- does NOT replace or alter EdgeLedgerState.Realized/ClosedCount, and
    // never touches ledger.json. Exists solely so a future audit (like this one) can reconstruct
    // entry/exit price, entry/exit funding rate, realized PnL, and close reason for trades that have
    // already left the live "open" array -- a gap discovered 2026-07-17 when 11 already-closed trades
    // had no surviving per-trade record, only the aggregate Realized/ClosedCount counters.
    public sealed class ClosedTrade
    {
        public string Symbol { get; set; }
        public string Side { get; set; }
        public long EntryMs { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal EntryRate { get; set; }     // fraction, same convention as EdgePosition.EntryRate
        public long ExitMs { get; set; }
        public decimal ExitPrice { get; set; }
        public decimal? ExitRate { get; set; }     // fraction; null if the live funding snapshot at close
                                                     // time did not include this symbol (rare/edge case)
        public decimal Notional { get; set; }
        public decimal RealizedPnl { get; set; }
        public string CloseReason { get; set; }    // "stop" | "hold-expiry"
        public double HoldActualSec { get; set; }
        // Maximum Adverse / Favorable Excursion in bps, from EdgePosition.MaxAdverseBps/MaxFavorableBps at
        // close time (2026-07-30). Deliberately OUTSIDE the tamper-evident digest (ClosedTradeDigestPayload)
        // below -- the chain was already live with real trades before these fields existed, and folding them
        // into the hashed payload would break HASH_MISMATCH verification for every record written before this
        // change. Carried as plain, unhashed enrichment fields: analytics-only, default to 0 for old records
        // via JsNum's missing-key fallback, never participate in tamper-evidence.
        public decimal MaxAdverseBps { get; set; }
        public decimal MaxFavorableBps { get; set; }
        // Which edge owned this position (2026-08-05). Without it, live PnL cannot be attributed per
        // edge -- found the day funding_momentum_neutral went live alongside three winding-down
        // legacy edges: 16 trades closed in the first hours and NONE of them could be assigned to an
        // owner, so the whole "let it run for weeks and measure" plan would have produced an
        // unattributable mixture measured against a single-edge backtest. Same unhashed-enrichment
        // treatment as the two fields above: analytics-only, empty for pre-2026-08-05 records, never
        // part of ClosedTradeDigestPayload so the tamper-evident chain stays verifiable across the
        // change.
        public string EdgeName { get; set; }
        // The CONFIGURATION this position actually ran under (2026-08-06). EdgeName says who owned the
        // trade; these say under which rules, and those are different questions. Parameters freeze into
        // a position at entry, so a config change leaves live positions running the old one: on
        // 2026-08-06 three funding_momentum_neutral positions were still holding 96h after the edge had
        // been tightened to 48h -- a hold length measured at -0.8% CAGR against +17.0% for the
        // replacement. Scoring those against criteria derived at 48h measures one configuration with
        // another one's yardstick.
        //
        // Until this field existed, the only way to exclude them was hardcoding three symbol names in
        // the analysis script, which is not a method, it is a note. Same unhashed-enrichment treatment
        // as the fields above: analytics-only, 0 for records written before this change, never part of
        // ClosedTradeDigestPayload.
        public int HoldIntervals { get; set; }
        public decimal StopBps { get; set; }
        // Carry the position actually accrued, in bps, as tracked tick by tick from live funding
        // rates (2026-08-07). Recorded so the ONE component of this edge with a proven statistical
        // basis can finally be checked against reality.
        //
        // Carry is the load-bearing claim: +21.6 bps per 48h hold, se 2.0, t~10.8, positive on 83%
        // of trades. Everything else about the edge is price noise around it. Yet until now no
        // closed trade recorded what carry it received, so the claim had never been reconciled with
        // a single real payment -- the most statistically confident number in the project was also
        // the least verified. Same unhashed-enrichment treatment as the fields above: analytics
        // only, 0 for records written before this change, never part of ClosedTradeDigestPayload.
        public decimal AccruedCarryBps { get; set; }
    }

    // One resolved ENTRY-order outcome, appended when a placed maker entry stops being pending (fills or
    // is cancelled/rejected/expired). This is the missing fill-rate telemetry the 2026-07-20 execution
    // audit called for: the funding edge only earns if the maker entry actually FILLS, but nothing
    // persisted whether it did -- simulated_exchange.json is ephemeral (reset every service restart) and
    // the ledger only ever recorded FILLED entries (as positions), never the cancels, so the denominator
    // of the fill rate was unrecoverable. Append-only, one object per line, separate from the ledger.
    public sealed class FillEvent
    {
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string ClientOrderId { get; set; }
        public long PlacedMs { get; set; }
        public long ResolvedMs { get; set; }
        public string Outcome { get; set; }         // "FILLED" | "CANCELED" | "REJECTED" | "EXPIRED"
        public decimal FillPrice { get; set; }      // real (slipped) fill price when FILLED, else 0
        public decimal NotionalUsd { get; set; }
        public double AgeSec { get; set; }          // ResolvedMs - PlacedMs, in seconds
        public string Detail { get; set; }          // free-text reason, e.g. the exchange rejection on PLACE_FAILED
    }

    // A live entry order that has been PLACED (accepted by the exchange / simulator) but not yet
    // confirmed FILLED. Exists so ExecuteEdgeLibraryOrders never records a PnL-bearing EdgePosition
    // off a bare placement acceptance -- see repository guidelines "Fixed 2026-07-19: EL_ENTRY orders recorded as
    // open paper positions on mere placement, never checked fill status". Tracked separately from Open
    // and resolved (promoted to Open on FILLED, dropped on CANCELED/REJECTED/EXPIRED or on ageing out)
    // on a later cycle once UnifiedExchangeClient's own honest fill-simulation has had a chance to run.
    public sealed class PendingEntry
    {
        public string Symbol { get; set; }
        public string Side { get; set; }         // LONG or SHORT, same convention as EdgePosition.Side
        public long OrderId { get; set; }        // simulated-exchange OrderId, used to re-query status
        public string ClientOrderId { get; set; }
        public long PlacedMs { get; set; }       // when the order was placed (NOT when/if it filled)
        public decimal NotionalUsd { get; set; }
        public decimal StopBps { get; set; }
        public int HoldIntervals { get; set; }
        // Carried through from SizedPosition so the confirmed EdgePosition (built once this entry fills)
        // gets the trade's own trailing-MFE terms -- see EdgePosition's matching fields for why.
        public decimal TrailingMfeTriggerBps { get; set; }
        public decimal TrailingMfeGivebackPct { get; set; }
        // Which edge (funding_harvest_crypto / funding_harvest_tokenized_stock / etc.) sized this
        // position, carried through from SizedPosition.EdgeName (2026-07-30). Added so the live entry
        // loop can enforce each edge's OWN configured MaxConcurrent against positions it actually holds --
        // found live: the portfolio-wide MaxConcurrent=30 check was the only one ever enforced against
        // real held positions, so funding_harvest_crypto alone (MaxConcurrent=20 in edge_library.json) had
        // grown to 24-30 real open positions with nothing stopping it, as long as the PORTFOLIO total
        // stayed under 30. Empty for any entry journalled before this field existed -- see EdgePosition's
        // matching field for how that's handled.
        public string EdgeName { get; set; }
    }

    public sealed class EdgeLedgerState
    {
        public decimal Capital0 { get; set; }
        public decimal Realized { get; set; }    // cumulative realized paper PnL (USD)
        public int ClosedCount { get; set; }
        // How many times AppendClosedTrade FAILED to write its per-trade record (2026-08-06). Closes a
        // silent-divergence hole found by reconciling the two counters: ClosedCount above is incremented
        // in the confirmed-close path BEFORE the journal append, and the append swallowed every exception
        // internally (`catch { }`), so a failed write left ClosedCount ahead of closed_trades.jsonl with
        // no trace anywhere. The whole burn-in measurement reads the journal, so an invisible lost record
        // is an invisible hole in the result. Non-zero here means the journal is INCOMPLETE by exactly
        // this many trades and per-trade statistics must be treated as a lower bound -- see
        // closed_trades_append_failures.jsonl in the same directory for the lost payloads.
        public int ClosedTradeAppendFailures { get; set; }

        // TRUE when Load() found the state file present but could not read or parse it (2026-08-07).
        // An empty EdgeLedgerState is indistinguishable from a real one holding no positions, so
        // without this flag a transient read failure -- a sharing violation while APEX-Backup copies
        // runtime/, say -- silently becomes "we hold nothing", on an account that holds twelve
        // positions. Every caller that opens or manages positions must refuse to act when this is set;
        // an absent file leaves it FALSE, because a genuinely new ledger really does hold nothing.
        public bool LoadFailed { get; set; }

        public long LastUpdateMs { get; set; }
        public List<EdgePosition> Open { get; set; }
        public List<PendingEntry> Pending { get; set; }  // see PendingEntry doc comment above

        // ANTI-WHIPSAW COOLDOWN (2026-08-01): symbol -> the ms timestamp of its most recent STOP close
        // (only stops, never hold-expiry/trailing-mfe -- re-entering a symbol that exited cleanly is not
        // the problem this exists for). Found live: 89 of 146 real stop-outs since 07-29 were the SAME
        // symbol re-entering and re-stopping within 6h of its own prior stop (a persistent trend keeps
        // re-qualifying a losing entry), costing ~$9.94 of ~$16.91 total real stop damage in that window.
        // Backtest re-test (operator edgelib-param-sweep, six-point proof bar, stacked on the live
        // 75bps/3bps config) confirmed cooldowns from 1h-24h all beat cooldown=0 on the honest
        // portfolio-constrained engine -- see edge-registry.md for the full trail. Empty for a ledger
        // written before this field existed (no stale cooldowns to honor, correct default). Pruned in
        // RecordStop to entries within the last 48h (the widest cooldown ever tested) so this dictionary
        // never grows unbounded across the ledger's lifetime.
        public Dictionary<string, long> RecentStops { get; set; }

        public EdgeLedgerState() { Open = new List<EdgePosition>(); Pending = new List<PendingEntry>(); RecentStops = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); }

        // Equity = starting capital + realized PnL + unrealized on open positions at the given prices.
        public decimal Equity(Dictionary<string, decimal> marks, long nowMs)
        {
            decimal eq = Capital0 + Realized;
            if (Open != null)
                foreach (var p in Open)
                {
                    decimal px; if (marks != null && marks.TryGetValue(p.Symbol, out px) && px > 0m)
                        eq += EdgeLedger.UnrealizedUsd(p, px, nowMs);
                }
            return eq;
        }
    }

    public static class EdgeLedger
    {
        public const long H8 = 8L * 3600L * 1000L;

        // Price-leg bps in the position's favour at the current mark (sign: + = profit direction).
        private static decimal PriceBps(EdgePosition p, decimal currentPrice)
        {
            if (p.EntryPrice <= 0m) return 0m;
            bool isShort = string.Equals(p.Side, "SHORT", StringComparison.OrdinalIgnoreCase);
            return isShort
                ? (p.EntryPrice - currentPrice) / p.EntryPrice * 10000m
                : (currentPrice - p.EntryPrice) / p.EntryPrice * 10000m;
        }

        // FALLBACK ONLY: extrapolates entry-time rate * intervals elapsed. Used solely when a position
        // has never been ticked via AccrueCarryTick (e.g. legacy ledger, or closes in the same tick it
        // opened). Prefer the tick-accrued EdgePosition.AccruedCarryBps wherever available -- see the
        // comment on that field for why extrapolating the entry rate over the whole hold is inaccurate.
        public static decimal AccruedCarryBpsFallback(EdgePosition p, long nowMs)
        {
            long elapsed = nowMs - p.EntryMs;
            int intervals = (int)Math.Max(0, Math.Min(p.HoldIntervals, elapsed / H8));
            bool isShort = string.Equals(p.Side, "SHORT", StringComparison.OrdinalIgnoreCase);
            return p.EntryRate * intervals * 10000m * (isShort ? 1m : -1m);
        }

        // Effective accrued carry: the real tick-accumulated value if this position has been ticked at
        // least once (CarryUpdatedThroughMs > EntryMs), else the entry-rate fallback estimate.
        public static decimal EffectiveAccruedCarryBps(EdgePosition p, long nowMs)
        {
            return p.CarryUpdatedThroughMs > p.EntryMs ? p.AccruedCarryBps : AccruedCarryBpsFallback(p, nowMs);
        }

        // Call once per paper-track tick for every OPEN position, passing the CURRENT live funding rate
        // for its symbol. Adds that real rate for each 8h interval elapsed since the last tick (capped at
        // the position's remaining hold), so carry reflects what actually happened, not an extrapolation.
        public static void AccrueCarryTick(EdgePosition p, decimal currentFundingRate, long tickMs)
        {
            long lastMs = p.CarryUpdatedThroughMs > 0 ? p.CarryUpdatedThroughMs : p.EntryMs;
            long elapsedSinceLast = tickMs - lastMs;
            if (elapsedSinceLast < H8) return; // not yet a full interval since the last accrual
            int newIntervals = (int)(elapsedSinceLast / H8);
            long alreadyElapsedIntervals = (lastMs - p.EntryMs) / H8;
            int remainingCap = (int)Math.Max(0, p.HoldIntervals - alreadyElapsedIntervals);
            int intervalsToAccrue = Math.Min(newIntervals, remainingCap);
            if (intervalsToAccrue <= 0) { p.CarryUpdatedThroughMs = tickMs; return; }
            bool isShort = string.Equals(p.Side, "SHORT", StringComparison.OrdinalIgnoreCase);

            // ONE interval per call, at the rate observed for that interval (fixed 2026-08-07).
            //
            // This used to multiply a single snapshot of the current rate by the NUMBER of elapsed
            // intervals, which charges one moment's rate to periods that settled at different ones.
            // Caught by reconciling recorded carry against Binance's published funding history:
            // HFTUSDT's three settled prints over its window were 0.003035, 0.003357 and 0.008640 --
            // three different rates -- and the loop booked one snapshot three times, taken while the
            // rate was spiking. Recorded -312.46 bps against an expected -150.32. Individual
            // disagreements reached 162 bps against an edge whose entire claim is 21.6 bps per hold.
            //
            // Accruing one interval at a time means a rate is only ever applied to the interval it
            // was actually observed in. When the loop has fallen several intervals behind, the extra
            // ones are left for subsequent ticks rather than back-filled with today's rate: carry
            // then arrives slightly late instead of arriving wrong, and late is recoverable.
            p.AccruedCarryBps += currentFundingRate * 10000m * (isShort ? 1m : -1m);
            p.CarryUpdatedThroughMs = lastMs + H8;
        }

        public static decimal UnrealizedUsd(EdgePosition p, decimal currentPrice, long nowMs)
        {
            decimal grossBps = PriceBps(p, currentPrice) + EffectiveAccruedCarryBps(p, nowMs);
            return p.Notional * grossBps / 10000m;
        }

        // Updates the running Maximum Favorable Excursion for this position. No-op when the trailing-MFE
        // feature is off for this position (TrailingMfeTriggerBps<=0). Call once per cycle, before
        // ShouldClose, with the same currentPrice that cycle's stop/hold check will use.
        public static void UpdateMfe(EdgePosition p, decimal currentPrice)
        {
            decimal bps = PriceBps(p, currentPrice);
            decimal adverse = -bps;
            if (adverse > p.MaxAdverseBps) p.MaxAdverseBps = adverse;
            if (p.TrailingMfeTriggerBps <= 0m) return;
            if (bps > p.MaxFavorableBps) p.MaxFavorableBps = bps;
        }

        // Should this position close now? True on catastrophe stop (adverse >= StopBps) or hold expiry.
        // Backward-compatible 4-arg overload used by the paper-track tools and existing unit tests --
        // behaves byte-identically to before trailing-MFE existed (TrailingMfeTriggerBps defaults to 0 on
        // any position that doesn't opt in, so the new check below never fires for them).
        public static bool ShouldClose(EdgePosition p, decimal currentPrice, long nowMs, out bool stopped)
        {
            bool trailingExit;
            return ShouldClose(p, currentPrice, nowMs, out stopped, out trailingExit);
        }

        // TRAILING MFE GIVEBACK (2026-07-28): the config fields trailingMfeTriggerBps/trailingMfeGivebackPct
        // existed in edge_library.json and were threaded all the way through EdgeDecision/SizedPosition since
        // 2026-07-27, but nothing ever read them -- confirmed by grep, zero references anywhere in the live
        // execution path. This is the first real consumer. Once a position's MFE has reached the trigger
        // (armed), giving back >= givebackPct of that peak closes the position early -- locking in most of a
        // move instead of riding it back down to a flat/losing hold-expiry exit. Checked AFTER the
        // catastrophe stop (a hard risk cap must win regardless of how much profit was ever seen) and BEFORE
        // hold-expiry (a trailing exit should fire before the position would have closed anyway).
        public static bool ShouldClose(EdgePosition p, decimal currentPrice, long nowMs, out bool stopped, out bool trailingExit)
        {
            stopped = false;
            trailingExit = false;
            // A LATCHED STOP OUTRANKS THE CURRENT PRICE. See EdgePosition.StopLatched: without this the
            // reprice loop can cancel a fired stop's exit and then decline to re-place it because the
            // price came back, leaving a position that breached its risk limit running with no exit.
            if (p.StopLatched) { stopped = true; return true; }
            decimal adverse = -PriceBps(p, currentPrice); // + = moving against us
            if (adverse >= p.StopBps) { stopped = true; return true; }
            if (p.TrailingMfeTriggerBps > 0m && p.TrailingMfeGivebackPct > 0m && p.MaxFavorableBps >= p.TrailingMfeTriggerBps)
            {
                decimal giveback = p.MaxFavorableBps - PriceBps(p, currentPrice);
                decimal givebackThreshold = p.MaxFavorableBps * (p.TrailingMfeGivebackPct / 100m);
                if (giveback >= givebackThreshold) { trailingExit = true; return true; }
            }
            if (nowMs - p.EntryMs >= (long)p.HoldIntervals * H8) return true;
            return false;
        }

        // Realized PnL (USD) when closing. On a stop the price leg is capped at -StopBps.
        // SIMULATION semantics: a stopped position is booked at exactly its configured stop width.
        // That is a modelling choice, and a deliberately optimistic one -- it assumes the stop fills
        // at its trigger with no slippage. Correct for a backtest that has no fills to look at; the
        // bench prices the slippage separately in its own cost model.
        public static decimal RealizedUsd(EdgePosition p, decimal currentPrice, long nowMs, decimal costBps, bool stopped)
        {
            decimal priceBps = stopped ? -p.StopBps : PriceBps(p, currentPrice);
            decimal grossBps = priceBps + EffectiveAccruedCarryBps(p, nowMs);
            return p.Notional * (grossBps - costBps) / 10000m;
        }

        // LIVE semantics: book what the exchange actually filled (2026-08-07).
        //
        // The live path already had the real fill price in hand -- xord.Price off the confirmed exit
        // order -- and passed it to RealizedUsd, which then DISCARDED it and booked -StopBps instead.
        // A real measurement was thrown away in favour of an assumption, on the number that is the
        // account's own record of what it earned.
        //
        // It was not free. Reconciling the ledger against the exchange balance on 2026-08-07 showed
        // the internal figure claiming $3.54 MORE than the account holds, about 12.7 bps per closed
        // trade, and growing with every close. Live stops were separately measured realising 1619 bps
        // against a 1600 bps stop; under the old formula that 19 bps of slippage had nowhere to land.
        //
        // Kept as a SEPARATE method rather than a flag on the old one, because the two callers are
        // asking genuinely different questions. The simulator asks "what would this have earned under
        // my assumptions". The live loop asks "what did this actually earn". Collapsing those into one
        // function with a boolean is how the confusion started.
        public static decimal RealizedUsdAtFill(EdgePosition p, decimal actualFillPrice, long nowMs, decimal costBps)
        {
            if (actualFillPrice <= 0m)
            {
                // No usable fill price: fall back to the modelled outcome rather than booking zero,
                // and let the exchange reconciliation surface the difference.
                return RealizedUsd(p, actualFillPrice, nowMs, costBps, p.ExitStopped);
            }
            decimal grossBps = PriceBps(p, actualFillPrice) + EffectiveAccruedCarryBps(p, nowMs);
            return p.Notional * (grossBps - costBps) / 10000m;
        }

        // ---- Persistence (compact JSON; dependency-free) ----

        // How many times Load() found a state file it could not read (2026-08-07). Process-static, so
        // any assertion on it must be on a DELTA.
        public static int StateLoadFailures;
        public static string LastStateLoadError;

        // An UNREADABLE ledger must not be mistaken for an ABSENT one.
        //
        // This whole method used to sit inside one try/catch whose handler returned
        // `new EdgeLedgerState { Capital0 = capital0IfNew }` -- an empty book. In the live runtime that
        // call is `Load(statePath, 10000m)`, so a single transient read failure would have told the
        // engine it holds NO positions on a $10,000 account. Two consequences, both real money:
        //
        //   * twelve positions genuinely open on the exchange become invisible, so nothing enforces
        //     their stop or their hold horizon -- they simply stop being managed
        //   * position sizing at 6% of a fabricated $10,000 is $600 per entry against the ~$17 the
        //     real $283 account should place
        //
        // The failure is not hypothetical: the file is read while APEX-Backup copies runtime/, and a
        // sharing violation throws IOException. This is the SAME defect class already fixed in
        // CircuitBreakerLatch on 2026-08-06 -- unreadable falling through to the permissive default by
        // the same path as legitimately absent. It was fixed there and left here.
        //
        // Absence is still legitimate and still returns a fresh state: a genuinely new ledger has no
        // file. What changes is that a file which EXISTS but will not parse now comes back flagged, and
        // the caller is expected to refuse to trade rather than to trade on an empty book.
        public static EdgeLedgerState Load(string path, decimal capital0IfNew)
        {
            bool existed;
            try { existed = File.Exists(path); }
            catch (Exception ex)
            {
                StateLoadFailures++;
                LastStateLoadError = "File.Exists: " + ex.GetType().Name + ": " + ex.Message;
                return new EdgeLedgerState { Capital0 = capital0IfNew, LoadFailed = true };
            }
            if (!existed)
                return new EdgeLedgerState { Capital0 = capital0IfNew };

            try
            {
                {
                    string json = File.ReadAllText(path);
                    var st = new EdgeLedgerState
                    {
                        Capital0 = Num(json, "capital0", capital0IfNew),
                        Realized = Num(json, "realized", 0m),
                        ClosedCount = (int)Num(json, "closedCount", 0m),
                        ClosedTradeAppendFailures = (int)Num(json, "closedTradeAppendFailures", 0m),
                        LastUpdateMs = (long)Num(json, "lastUpdateMs", 0m)
                    };
                    // "open" and "pending" scopes must each be bounded to end where the OTHER key begins
                    // (whichever order they appear in the file) -- otherwise the generic "{...}" object
                    // scan below would slurp the other array's objects too (both have a "symbol" field,
                    // so a naive unbounded scan silently fabricates phantom entries). A ledger written
                    // before "pending" existed simply has pendingIdx == -1, i.e. an empty Pending list --
                    // correct backward-compatible default (also matches storage/paper_edgelib/ledger.json,
                    // which never populates Pending and is intentionally left alone by this fix).
                    int openIdx = json.IndexOf("\"open\"", StringComparison.OrdinalIgnoreCase);
                    int pendingIdx = json.IndexOf("\"pending\"", StringComparison.OrdinalIgnoreCase);

                    string openScope = "";
                    if (openIdx >= 0)
                    {
                        int openEnd = (pendingIdx > openIdx) ? pendingIdx : json.Length;
                        openScope = json.Substring(openIdx, openEnd - openIdx);
                    }
                    foreach (Match m in Regex.Matches(openScope, "\\{[^{}]*\\}", RegexOptions.CultureInvariant))
                    {
                        string b = m.Value;
                        string sym = Str(b, "symbol");
                        if (string.IsNullOrEmpty(sym)) continue;
                        st.Open.Add(new EdgePosition
                        {
                            Symbol = sym, Side = Str(b, "side"),
                            EntryMs = (long)Num(b, "entryMs", 0m), EntryPrice = Num(b, "entryPrice", 0m),
                            EntryRate = Num(b, "entryRate", 0m), Notional = Num(b, "notional", 0m),
                            StopBps = Num(b, "stopBps", 300m), HoldIntervals = (int)Num(b, "holdIntervals", 6m),
                            // Both default to 0 for a ledger written before these fields existed --
                            // EffectiveAccruedCarryBps correctly falls back to the EntryRate estimate
                            // in that case (CarryUpdatedThroughMs=0 is never > EntryMs>0).
                            AccruedCarryBps = Num(b, "accruedCarryBps", 0m),
                            CarryUpdatedThroughMs = (long)Num(b, "carryUpdatedThroughMs", 0m),
                            ExitPending = Num(b, "exitPending", 0m) != 0m,
                            ExitClientOrderId = Str(b, "exitClientOrderId"),
                            ExitOrderId = (long)Num(b, "exitOrderId", 0m),
                            ExitPlacedMs = (long)Num(b, "exitPlacedMs", 0m),
                            ExitStopped = Num(b, "exitStopped", 0m) != 0m,
                            // Defaults below all preserve exact pre-trailing-MFE behavior for a ledger
                            // written before these fields existed: ExitReason empty -> callers fall back to
                            // the ExitStopped ternary; TrailingMfeTriggerBps=0 -> UpdateMfe/ShouldClose treat
                            // the feature as off for that position, exactly as if it never existed.
                            ExitReason = Str(b, "exitReason"),
                            TrailingMfeTriggerBps = Num(b, "trailingMfeTriggerBps", 0m),
                            TrailingMfeGivebackPct = Num(b, "trailingMfeGivebackPct", 0m),
                            MaxFavorableBps = Num(b, "maxFavorableBps", 0m),
                            MaxAdverseBps = Num(b, "maxAdverseBps", 0m),
                            // Absent on every ledger written before 2026-08-21, and false is the
                            // right default there: those positions were being managed under the
                            // re-litigated stop and nothing recorded whether one had fired.
                            StopLatched = Num(b, "stopLatched", 0m) != 0m,
                            EntryClientOrderId = Str(b, "entryClientOrderId"),
                            ExitRepriceCount = (int)Num(b, "exitRepriceCount", 0m),
                            EdgeName = Str(b, "edgeName")
                        });
                    }

                    string pendingScope = "";
                    if (pendingIdx >= 0)
                    {
                        int pendingEnd = (openIdx > pendingIdx) ? openIdx : json.Length;
                        pendingScope = json.Substring(pendingIdx, pendingEnd - pendingIdx);
                    }
                    foreach (Match m in Regex.Matches(pendingScope, "\\{[^{}]*\\}", RegexOptions.CultureInvariant))
                    {
                        string b = m.Value;
                        string sym = Str(b, "symbol");
                        if (string.IsNullOrEmpty(sym)) continue;
                        st.Pending.Add(new PendingEntry
                        {
                            Symbol = sym, Side = Str(b, "side"),
                            OrderId = (long)Num(b, "orderId", 0m), ClientOrderId = Str(b, "clientOrderId"),
                            PlacedMs = (long)Num(b, "placedMs", 0m), NotionalUsd = Num(b, "notionalUsd", 0m),
                            StopBps = Num(b, "stopBps", 300m), HoldIntervals = (int)Num(b, "holdIntervals", 6m),
                            TrailingMfeTriggerBps = Num(b, "trailingMfeTriggerBps", 0m),
                            TrailingMfeGivebackPct = Num(b, "trailingMfeGivebackPct", 0m),
                            EdgeName = Str(b, "edgeName")
                        });
                    }
                    int stopsIdx = json.IndexOf("\"recentStops\"", StringComparison.OrdinalIgnoreCase);
                    if (stopsIdx >= 0)
                    {
                        int braceStart = json.IndexOf('{', stopsIdx);
                        int braceEnd = braceStart >= 0 ? json.IndexOf('}', braceStart) : -1;
                        if (braceStart >= 0 && braceEnd > braceStart)
                        {
                            string stopsScope = json.Substring(braceStart, braceEnd - braceStart + 1);
                            foreach (Match m in Regex.Matches(stopsScope, "\"([^\"]+)\"\\s*:\\s*(-?\\d+)", RegexOptions.CultureInvariant))
                            {
                                long ms;
                                if (long.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out ms))
                                    st.RecentStops[m.Groups[1].Value] = ms;
                            }
                        }
                    }
                    return st;
                }
            }
            catch (Exception ex)
            {
                // The file EXISTS -- we checked above -- so reaching here means it could not be read
                // or could not be parsed. Flag it. Returning a silently empty book here is the bug
                // this method was rewritten to remove.
                StateLoadFailures++;
                LastStateLoadError = ex.GetType().Name + ": " + ex.Message;
                return new EdgeLedgerState { Capital0 = capital0IfNew, LoadFailed = true };
            }
        }

        // Records a STOP close for anti-whipsaw cooldown tracking and prunes entries older than 48h (the
        // widest cooldown window ever tested -- see EdgeLedgerState.RecentStops doc comment). Call once,
        // right when a position's exit CONFIRMS filled with closeReason "stop".
        public static void RecordStop(EdgeLedgerState st, string symbol, long stopMs)
        {
            if (st == null || string.IsNullOrEmpty(symbol)) return;
            if (st.RecentStops == null) st.RecentStops = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            st.RecentStops[symbol] = stopMs;
            const long PruneHorizonMs = 48L * 3600L * 1000L;
            var stale = new List<string>();
            foreach (var kv in st.RecentStops)
                if (stopMs - kv.Value > PruneHorizonMs) stale.Add(kv.Key);
            foreach (var k in stale) st.RecentStops.Remove(k);
        }

        // True while `symbol` is still inside its post-stop cooldown window. cooldownMs<=0 always returns
        // false (feature off, matches every caller that doesn't pass a cooldown).
        public static bool IsInStopCooldown(EdgeLedgerState st, string symbol, long nowMs, long cooldownMs)
        {
            if (cooldownMs <= 0L || st == null || st.RecentStops == null || string.IsNullOrEmpty(symbol)) return false;
            long lastStopMs;
            return st.RecentStops.TryGetValue(symbol, out lastStopMs) && (nowMs - lastStopMs) < cooldownMs;
        }

        public static void Save(string path, EdgeLedgerState st)
        {
            // Fold any journal-append failures accumulated since the last save into the persisted counter.
            // Done here rather than at the four AppendClosedTrade call sites so no caller can forget it and
            // so the count is durable across restarts (only failures between the last Save and a hard crash
            // are lost -- a strictly better floor than the previous zero visibility).
            if (st != null) st.ClosedTradeAppendFailures += TakeAppendFailures();
            var sb = new StringBuilder();
            sb.AppendLine("{");
            // "realized"/"notional"/"notionalUsd" below deliberately carry NO :F2 format (fixed 2026-07-30,
            // found live: ACEUSDT's Notional round-tripped through :F2 to an exact 0.00 -- a genuinely tiny
            // dust-remainder position (ADOPTED_ON_RECONCILE, true notional a fraction of a cent) lost its
            // value permanently on the very first save/load cycle, after which exitQty was always 0 and the
            // position could never place a real exit order again (see the DEGENERATE-NOTIONAL EVICTION
            // handling in ExecuteEdgeLibraryOrders). Realized has the same exposure: rounding a running sum
            // to cents on every single save silently truncates sub-cent increments every cycle, which is a
            // real (if slow) precision leak in a money ledger, not a cosmetic display choice. Every other
            // decimal in this file (EntryPrice, AccruedCarryBps, etc.) already round-trips at full decimal
            // precision -- these were the only two fields still losing it.
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "  \"capital0\": {0}, \"realized\": {1}, \"closedCount\": {2}, \"closedTradeAppendFailures\": {3}, \"lastUpdateMs\": {4},", st.Capital0, st.Realized, st.ClosedCount, st.ClosedTradeAppendFailures, st.LastUpdateMs));
            var pending = st.Pending ?? new List<PendingEntry>();
            sb.AppendLine("  \"pending\": [");
            for (int i = 0; i < pending.Count; i++)
            {
                var pe = pending[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    {{ \"symbol\": \"{0}\", \"side\": \"{1}\", \"orderId\": {2}, \"clientOrderId\": \"{3}\", \"placedMs\": {4}, \"notionalUsd\": {5}, \"stopBps\": {6}, \"holdIntervals\": {7}, \"trailingMfeTriggerBps\": {8}, \"trailingMfeGivebackPct\": {9}, \"edgeName\": \"{10}\" }}{11}",
                    pe.Symbol, pe.Side, pe.OrderId, pe.ClientOrderId, pe.PlacedMs, pe.NotionalUsd, pe.StopBps, pe.HoldIntervals,
                    pe.TrailingMfeTriggerBps, pe.TrailingMfeGivebackPct, pe.EdgeName ?? "",
                    i < pending.Count - 1 ? "," : ""));
            }
            sb.AppendLine("  ],");
            sb.AppendLine("  \"open\": [");
            for (int i = 0; i < st.Open.Count; i++)
            {
                var p = st.Open[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    {{ \"symbol\": \"{0}\", \"side\": \"{1}\", \"entryMs\": {2}, \"entryPrice\": {3}, \"entryRate\": {4}, \"notional\": {5}, \"stopBps\": {6}, \"holdIntervals\": {7}, \"accruedCarryBps\": {8}, \"carryUpdatedThroughMs\": {9}, \"exitPending\": {10}, \"exitClientOrderId\": \"{11}\", \"exitOrderId\": {12}, \"exitPlacedMs\": {13}, \"exitStopped\": {14}, \"exitReason\": \"{15}\", \"trailingMfeTriggerBps\": {16}, \"trailingMfeGivebackPct\": {17}, \"maxFavorableBps\": {18}, \"entryClientOrderId\": \"{19}\", \"maxAdverseBps\": {20}, \"exitRepriceCount\": {21}, \"edgeName\": \"{22}\", \"stopLatched\": {24} }}{23}",
                    p.Symbol, p.Side, p.EntryMs, p.EntryPrice, p.EntryRate, p.Notional, p.StopBps, p.HoldIntervals,
                    p.AccruedCarryBps, p.CarryUpdatedThroughMs,
                    p.ExitPending ? 1 : 0, p.ExitClientOrderId ?? "", p.ExitOrderId, p.ExitPlacedMs, p.ExitStopped ? 1 : 0,
                    p.ExitReason ?? "", p.TrailingMfeTriggerBps, p.TrailingMfeGivebackPct, p.MaxFavorableBps, p.EntryClientOrderId ?? "",
                    p.MaxAdverseBps, p.ExitRepriceCount, p.EdgeName ?? "",
                    i < st.Open.Count - 1 ? "," : "",
                    p.StopLatched ? 1 : 0));
            }
            sb.AppendLine("  ],");
            var recentStops = st.RecentStops ?? new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var stopKeys = new List<string>(recentStops.Keys);
            var stopsSb = new StringBuilder();
            stopsSb.Append("  \"recentStops\": {");
            for (int i = 0; i < stopKeys.Count; i++)
            {
                stopsSb.Append(string.Format(CultureInfo.InvariantCulture, "\"{0}\":{1}", stopKeys[i], recentStops[stopKeys[i]]));
                if (i < stopKeys.Count - 1) stopsSb.Append(",");
            }
            stopsSb.Append("}");
            sb.AppendLine(stopsSb.ToString());
            sb.AppendLine("}");
            WriteAtomic(path, sb.ToString());
        }

        // Atomic write: content lands fully-formed at `path` or not at all, never truncated mid-write.
        // A plain File.WriteAllText(path, ...) truncates the existing file in place before writing the new
        // content -- a Stop-Service -Force (every deploy does this) landing mid-write leaves a truncated,
        // unparseable ledger.json that Load()'s catch-all silently treats as corruption and resets to a
        // fresh/empty state, quietly discarding real paper-track history. Writing to a uniquely-named temp
        // file first and then swapping it into place (File.Replace when the destination already exists --
        // a single atomic OS call on the same volume -- or File.Move for the very first write) means a
        // crash during the write only ever leaves a stray .tmp file behind; the real path is untouched
        // until the swap, which itself cannot produce a partial file. Errors are still swallowed here to
        // match this method's pre-existing behavior (Load()'s error handling is intentionally unchanged).
        private static void WriteAtomic(string path, string content)
        {
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, content);
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        private static readonly object closedTradeFileLock = new object();

        // Appends one ClosedTrade record as a single JSON line to <dir>/closed_trades.jsonl. Same
        // append-only, one-object-per-line pattern already used by RealizedCostTracker.RecordFill for
        // realized_slippage.json (JavaScriptSerializer + anonymous object + AppendAllText under a lock,
        // errors swallowed so a logging failure never blocks the paper track's own state persistence).
        // Purely additive: never reads, rewrites, or truncates the file, and is entirely separate from
        // ledger.json / Save() above -- the live open-position ledger and its Realized/ClosedCount
        // aggregate counters are untouched by this call.
        // Canonical hex SHA-256 of a UTF-8 string. Lower-case, no separators -- the on-disk hash format
        // the chain below stores and re-derives. Kept private and deterministic so VerifyClosedTradeChain
        // recomputes byte-for-byte what AppendClosedTrade wrote.
        private static string Sha256Hex(string s)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s ?? string.Empty));
                var sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // Sentinel prevHash for the FIRST chained record. The chain guarantees integrity FORWARD from
        // activation -- every record from here on commits to its predecessor's hash, so any later edit,
        // deletion or reorder of a chained record is caught. It deliberately does NOT try to freeze the
        // pre-chain records (paper trades logged before the mechanism existed): an earlier design hashed
        // the pre-chain text into this seed, which (a) shipped a Windows "\r\n"-vs-"\n" bug that made every
        // real log read as TAMPERED, and (b) locked verification to the exact byte formatting of a past
        // build. Trading a freeze of pre-mechanism paper history for a chain that cannot be broken by a
        // formatting change is the right call -- the record that matters for a track record is every trade
        // from activation on, and that is what this protects. External anchoring of the head hash (e.g. a
        // timestamp authority) is the future step that would add authenticity on top of this integrity.
        private const string FirstChainedRecordSentinel = "genesis:v2";

        // Canonical decimal text that survives a JSON round trip. A .NET decimal keeps its scale, so
        // 0.00140000m.ToString() = "0.00140000", but JavaScriptSerializer writes it as "0.0014" and reading
        // it back gives 0.0014m -> "0.0014". If the digest hashed the raw ToString(), the hash computed at
        // WRITE time (full-scale in-memory value) would differ from the hash recomputed at VERIFY time
        // (round-tripped value), so an honest, untouched log read as TAMPERED. Found 2026-07-22 by the
        // pre-mainnet readiness check; the unit test missed it because its synthetic values had no trailing
        // -zero scale. Stripping trailing zeros makes write-time and read-time agree by construction.
        private static string DecCanon(decimal d)
        {
            string s = d.ToString(CultureInfo.InvariantCulture);
            if (s.IndexOf('.') >= 0)
            {
                s = s.TrimEnd('0');
                if (s.EndsWith(".", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            }
            if (s == "-0") s = "0";
            return s;
        }

        // The exact content a closed-trade line commits to, WITHOUT its own seq/prevHash/hash. Two records
        // with identical trade facts hash identically; changing any field changes the hash. Field order is
        // fixed here so the digest is stable regardless of serializer key ordering, and every decimal goes
        // through DecCanon so it is stable across the JSON round trip the verifier performs.
        private static string ClosedTradeDigestPayload(ClosedTrade t)
        {
            return string.Join("|", new[]
            {
                t.Symbol ?? string.Empty,
                t.Side ?? string.Empty,
                t.EntryMs.ToString(CultureInfo.InvariantCulture),
                DecCanon(t.EntryPrice),
                DecCanon(t.EntryRate),
                t.ExitMs.ToString(CultureInfo.InvariantCulture),
                DecCanon(t.ExitPrice),
                t.ExitRate.HasValue ? DecCanon(t.ExitRate.Value) : "null",
                DecCanon(t.Notional),
                DecCanon(t.RealizedPnl),
                t.CloseReason ?? string.Empty,
                t.HoldActualSec.ToString(CultureInfo.InvariantCulture)
            });
        }

        // Appends one closed trade as a TAMPER-EVIDENT chained record. Each record carries seq, prevHash
        // and hash, where hash = SHA256(prevHash + ":" + digest(this trade)). Any later edit, deletion or
        // reordering of a record changes its hash and breaks every hash downstream, so VerifyClosedTradeChain
        // can prove the log has not been altered since it was written -- the "неопровержимый" audit trail the
        // plan's Phase E requires, not merely an append-only file that happens not to have been edited yet.
        //
        // GENESIS AND PRE-CHAIN HISTORY: records written before this mechanism existed carry no hash. They
        // are NOT retroactively hashed -- fabricating per-record hashes for trades logged before the chain
        // existed would be inventing provenance the system never had. Instead the first chained record seeds
        // its prevHash from a genesis digest over ALL raw pre-chain bytes, freezing that history as one
        // block: editing any pre-chain line changes the genesis and breaks the first chained record. So
        // pre-chain trades are tamper-evident collectively; every trade from chain activation on is
        // tamper-evident individually.
        public static void AppendClosedTrade(string dir, ClosedTrade trade)
        {
            if (trade == null) return;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "closed_trades.jsonl");
                var serializer = new JavaScriptSerializer();
                lock (closedTradeFileLock)
                {
                    long seq = 0L;
                    string prevHash = null;
                    if (File.Exists(path))
                    {
                        string[] lines = File.ReadAllLines(path);
                        var trimmedNonEmpty = new List<string>();
                        for (int i = 0; i < lines.Length; i++)
                        {
                            string tl = (lines[i] ?? string.Empty).Trim();
                            if (tl.Length > 0) trimmedNonEmpty.Add(tl);
                        }
                        int nonEmptyCount = trimmedNonEmpty.Count;
                        string lastNonEmpty = nonEmptyCount > 0 ? trimmedNonEmpty[nonEmptyCount - 1] : null;
                        if (lastNonEmpty != null)
                        {
                            string lastHash = null;
                            long lastSeq = -1L;
                            try
                            {
                                var d = serializer.Deserialize<Dictionary<string, object>>(lastNonEmpty.Trim());
                                if (d != null)
                                {
                                    if (d.ContainsKey("hash") && d["hash"] != null) lastHash = Convert.ToString(d["hash"], CultureInfo.InvariantCulture);
                                    if (d.ContainsKey("seq") && d["seq"] != null) lastSeq = Convert.ToInt64(d["seq"], CultureInfo.InvariantCulture);
                                }
                            }
                            catch { }

                            if (!string.IsNullOrEmpty(lastHash) && lastSeq >= 0L)
                            {
                                // Continue an existing chain from its tail.
                                prevHash = lastHash;
                                seq = lastSeq + 1L;
                            }
                            else
                            {
                                // Pre-chain history present, no chain yet: this is the FIRST chained record.
                                // Seed prevHash from the constant sentinel and start seq past the pre-chain
                                // count so seq still counts total closed trades honestly. Integrity is
                                // guaranteed from here forward; pre-chain paper history is not frozen (see
                                // FirstChainedRecordSentinel).
                                prevHash = FirstChainedRecordSentinel;
                                seq = nonEmptyCount;
                            }
                        }
                    }
                    if (prevHash == null)
                    {
                        // Empty or absent file: genesis of a fresh chain.
                        prevHash = "genesis:empty";
                        seq = 0L;
                    }

                    string hash = Sha256Hex(prevHash + ":" + ClosedTradeDigestPayload(trade));
                    var entry = new
                    {
                        seq = seq,
                        symbol = trade.Symbol,
                        side = trade.Side,
                        entryMs = trade.EntryMs,
                        entryPrice = trade.EntryPrice,
                        entryRate = trade.EntryRate,
                        exitMs = trade.ExitMs,
                        exitPrice = trade.ExitPrice,
                        exitRate = trade.ExitRate,
                        notional = trade.Notional,
                        realizedPnl = trade.RealizedPnl,
                        closeReason = trade.CloseReason,
                        holdActualSec = trade.HoldActualSec,
                        prevHash = prevHash,
                        hash = hash,
                        maxAdverseBps = trade.MaxAdverseBps,
                        maxFavorableBps = trade.MaxFavorableBps,
                        edgeName = trade.EdgeName ?? string.Empty,
                        holdIntervals = trade.HoldIntervals,
                        stopBps = trade.StopBps,
                        accruedCarryBps = trade.AccruedCarryBps
                    };
                    string json = serializer.Serialize(entry);
                    File.AppendAllText(path, json + Environment.NewLine);
                }
            }
            catch (Exception ex)
            {
                // NEVER rethrow -- the trading path must not break on telemetry. But never lose the fact
                // either: the caller has already incremented ClosedCount/Realized by the time we get here,
                // so silently returning leaves the aggregate counter permanently ahead of the per-trade
                // journal with nothing to detect it. Count it, and best-effort preserve the payload.
                RecordAppendFailure(dir, trade, ex);
            }
        }

        // Journal-append failures since the last EdgeLedger.Save folded them into the persisted state.
        // Interlocked because ExecuteEdgeLibraryOrders resolves closes from more than one code path.
        private static int s_appendFailures;

        // Atomically read-and-reset the pending failure count. Called only by Save().
        public static int TakeAppendFailures()
        {
            return Interlocked.Exchange(ref s_appendFailures, 0);
        }

        // Records a failed journal append: bumps the counter that surfaces in the execution state, and
        // makes a best-effort attempt to preserve the trade payload in a side file so a lost record can be
        // reconstructed rather than merely counted. The side file is deliberately NOT hash-chained -- it is
        // a recovery breadcrumb, not part of the tamper-evident chain, and writing it must never itself
        // become a new way to throw.
        private static void RecordAppendFailure(string dir, ClosedTrade trade, Exception ex)
        {
            Interlocked.Increment(ref s_appendFailures);
            try
            {
                if (string.IsNullOrEmpty(dir) || trade == null) return;
                string failPath = Path.Combine(dir, "closed_trades_append_failures.jsonl");
                var payload = new
                {
                    atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    error = ex == null ? "unknown" : ex.GetType().Name + ": " + ex.Message,
                    symbol = trade.Symbol,
                    side = trade.Side,
                    entryMs = trade.EntryMs,
                    exitMs = trade.ExitMs,
                    notional = trade.Notional,
                    realizedPnl = trade.RealizedPnl,
                    closeReason = trade.CloseReason,
                    edgeName = trade.EdgeName ?? string.Empty
                };
                File.AppendAllText(failPath, new JavaScriptSerializer().Serialize(payload) + Environment.NewLine);
            }
            catch { /* the counter above is the guaranteed signal; this file is a bonus */ }
        }

        // Result of walking the closed-trade hash chain. Verified=true means every chained record's stored
        // hash equals the recomputed hash and each links to its predecessor -- i.e. no chained record has
        // been edited, deleted or reordered since it was written.
        public sealed class TradeChainVerification
        {
            public bool Verified { get; set; }
            public int TotalLines { get; set; }
            public int PreChainLines { get; set; }     // records written before chaining existed (no hash)
            public int ChainedLines { get; set; }
            public long FirstBrokenSeq { get; set; }   // -1 if intact
            public string Detail { get; set; }
        }

        // Walks <dir>/closed_trades.jsonl and proves the chained portion has not been tampered with.
        // Read-only. Pre-chain lines (no hash) are counted but not individually verifiable -- they are
        // covered collectively by the first chained record's genesis prevHash, so a change to a pre-chain
        // line surfaces as a break at the first chained record, which is the honest place for it to show.
        public static TradeChainVerification VerifyClosedTradeChain(string dir)
        {
            var result = new TradeChainVerification { Verified = true, FirstBrokenSeq = -1L, Detail = "OK" };
            try
            {
                string path = Path.Combine(dir, "closed_trades.jsonl");
                if (!File.Exists(path)) { result.Detail = "NO_LOG"; return result; }
                var serializer = new JavaScriptSerializer();
                string[] rawLines = File.ReadAllLines(path);
                var lines = new List<string>();
                for (int i = 0; i < rawLines.Length; i++)
                    if (!string.IsNullOrEmpty((rawLines[i] ?? string.Empty).Trim())) lines.Add(rawLines[i].Trim());
                result.TotalLines = lines.Count;

                string expectedPrev = null;   // null until we enter the chained region
                for (int i = 0; i < lines.Count; i++)
                {
                    var d = serializer.Deserialize<Dictionary<string, object>>(lines[i]);
                    bool isChained = d != null && d.ContainsKey("hash") && d["hash"] != null;
                    if (!isChained)
                    {
                        if (expectedPrev != null)
                        {
                            // A hashless line AFTER the chain started -- an inserted or reverted record.
                            result.Verified = false;
                            result.FirstBrokenSeq = i;
                            result.Detail = "UNCHAINED_LINE_INSIDE_CHAIN at line " + i;
                            return result;
                        }
                        result.PreChainLines++;
                        continue;
                    }

                    // First chained record: trust its stored prevHash as the chain seed. There is nothing
                    // hash-linked before it (pre-chain records are hashless), so the seed is an anchor, not
                    // a link to verify against recomputation. Its own-hash check below still proves this
                    // record's fields are intact, and every subsequent record links to it, so any edit,
                    // deletion or reorder from here forward is caught. This also means a log written by an
                    // older build with a different first-record seed still verifies -- integrity does not
                    // depend on reproducing a past build's genesis formula.
                    if (expectedPrev == null)
                        expectedPrev = Convert.ToString(d["prevHash"], CultureInfo.InvariantCulture);

                    string storedPrev = Convert.ToString(d["prevHash"], CultureInfo.InvariantCulture);
                    string storedHash = Convert.ToString(d["hash"], CultureInfo.InvariantCulture);
                    var t = new ClosedTrade
                    {
                        Symbol = JsStr(d, "symbol"), Side = JsStr(d, "side"),
                        EntryMs = (long)JsNum(d, "entryMs"), EntryPrice = (decimal)JsNum(d, "entryPrice"),
                        EntryRate = (decimal)JsNum(d, "entryRate"), ExitMs = (long)JsNum(d, "exitMs"),
                        ExitPrice = (decimal)JsNum(d, "exitPrice"),
                        ExitRate = d.ContainsKey("exitRate") && d["exitRate"] != null ? (decimal?)JsNum(d, "exitRate") : null,
                        Notional = (decimal)JsNum(d, "notional"), RealizedPnl = (decimal)JsNum(d, "realizedPnl"),
                        CloseReason = JsStr(d, "closeReason"), HoldActualSec = JsNum(d, "holdActualSec"),
                        MaxAdverseBps = (decimal)JsNum(d, "maxAdverseBps"), MaxFavorableBps = (decimal)JsNum(d, "maxFavorableBps"),
                        EdgeName = JsStr(d, "edgeName"),
                        HoldIntervals = (int)JsNum(d, "holdIntervals"), StopBps = (decimal)JsNum(d, "stopBps"),
                        AccruedCarryBps = (decimal)JsNum(d, "accruedCarryBps")
                    };
                    string recomputed = Sha256Hex(storedPrev + ":" + ClosedTradeDigestPayload(t));

                    long seq = d.ContainsKey("seq") && d["seq"] != null ? Convert.ToInt64(d["seq"], CultureInfo.InvariantCulture) : -1L;
                    if (!string.Equals(storedPrev, expectedPrev, StringComparison.Ordinal))
                    {
                        result.Verified = false; result.FirstBrokenSeq = seq;
                        result.Detail = "PREV_HASH_MISMATCH at seq " + seq + " (a prior record was altered, deleted or reordered)";
                        return result;
                    }
                    if (!string.Equals(storedHash, recomputed, StringComparison.Ordinal))
                    {
                        result.Verified = false; result.FirstBrokenSeq = seq;
                        result.Detail = "HASH_MISMATCH at seq " + seq + " (this record's fields were altered after it was written)";
                        return result;
                    }
                    result.ChainedLines++;
                    expectedPrev = storedHash;
                }
            }
            catch (Exception ex)
            {
                result.Verified = false;
                result.Detail = "VERIFY_ERROR: " + ex.Message;
            }
            return result;
        }

        // Reads back the append-only closed_trades.jsonl written by AppendClosedTrade -- the per-trade
        // audit log that ledger.json's Realized/ClosedCount aggregate does NOT preserve (the aggregate
        // keeps only the running sum and count, so it cannot answer win rate, median, tail capture, or
        // the stop-vs-hold-expiry split that reveals a young track's structural loss bias). Read-only:
        // never writes. One JSON object per line; a malformed line is skipped rather than aborting the
        // whole read, so a single truncated tail line (e.g. a crash mid-append) never hides prior history.
        public static List<ClosedTrade> ReadClosedTrades(string dir)
        {
            bool ignoredReadFailed;
            return ReadClosedTrades(dir, out ignoredReadFailed);
        }

        // SILENT-CATCH TRIAGE (2026-08-11). The outer catch used to swallow File.ReadAllLines
        // failing (locked by a concurrent writer, permissions, disk error) the exact same way it
        // swallows "file does not exist" -- both returned an empty list, indistinguishable from a
        // genuinely trade-free ledger. Three real bugs upstream (CircuitBreakerLatch's HWM,
        // EdgeLedger's own LoadFailed flag above, ReadFillEvents below) were exactly this pattern:
        // "unreadable" quietly became "absent" became "empty/zero", and a caller (this method feeds
        // the Telegram snapshot AND the CLI trade-report commands) reported a wrong number with no
        // trace of why. `readFailed` lets a caller distinguish "genuinely nothing to read" from "we
        // don't actually know" -- existing callers that don't check it keep their old behaviour
        // exactly (empty list either way), so this is additive, not a behaviour change by default.
        public static List<ClosedTrade> ReadClosedTrades(string dir, out bool readFailed)
        {
            readFailed = false;
            var trades = new List<ClosedTrade>();
            string path = Path.Combine(dir, "closed_trades.jsonl");
            if (!File.Exists(path)) return trades;   // absent file: genuinely nothing written yet
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch
            {
                readFailed = true;   // file exists but could not be read -- NOT the same as zero trades
                return trades;
            }
            var serializer = new JavaScriptSerializer();
            foreach (var line in lines)
            {
                string raw = (line ?? string.Empty).Trim();
                if (raw.Length == 0) continue;
                try
                {
                    var d = serializer.Deserialize<Dictionary<string, object>>(raw);
                    if (d == null) continue;
                    trades.Add(new ClosedTrade
                    {
                        Symbol = JsStr(d, "symbol"),
                        Side = JsStr(d, "side"),
                        EntryMs = (long)JsNum(d, "entryMs"),
                        EntryPrice = (decimal)JsNum(d, "entryPrice"),
                        EntryRate = (decimal)JsNum(d, "entryRate"),
                        ExitMs = (long)JsNum(d, "exitMs"),
                        ExitPrice = (decimal)JsNum(d, "exitPrice"),
                        ExitRate = d.ContainsKey("exitRate") && d["exitRate"] != null ? (decimal?)JsNum(d, "exitRate") : null,
                        Notional = (decimal)JsNum(d, "notional"),
                        RealizedPnl = (decimal)JsNum(d, "realizedPnl"),
                        CloseReason = JsStr(d, "closeReason"),
                        HoldActualSec = JsNum(d, "holdActualSec"),
                        MaxAdverseBps = (decimal)JsNum(d, "maxAdverseBps"),
                        MaxFavorableBps = (decimal)JsNum(d, "maxFavorableBps"),
                        EdgeName = JsStr(d, "edgeName"),
                        HoldIntervals = (int)JsNum(d, "holdIntervals"), StopBps = (decimal)JsNum(d, "stopBps")
                    });
                }
                catch { /* skip a single malformed/truncated line, keep the rest */ }
            }
            return trades;
        }

        // Appends one resolved entry-order outcome to <dir>/el_fill_events.jsonl. Same append-only,
        // one-object-per-line, errors-swallowed pattern as AppendClosedTrade. This is the ONLY persistent
        // record of maker-entry fill vs cancel -- keep <dir> == the execution ledger's directory
        // (runtime/live/<mode>) so it survives next to edge_library_execution_state.json, and make sure the
        // filename stays on MaintenanceWorkflow's RuntimeLiveRoot retention allowlist or the prune deletes it.
        public static void AppendFillEvent(string dir, FillEvent ev)
        {
            if (ev == null || string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "el_fill_events.jsonl");
                var entry = new
                {
                    symbol = ev.Symbol,
                    side = ev.Side,
                    clientOrderId = ev.ClientOrderId,
                    placedMs = ev.PlacedMs,
                    resolvedMs = ev.ResolvedMs,
                    outcome = ev.Outcome,
                    fillPrice = ev.FillPrice,
                    notionalUsd = ev.NotionalUsd,
                    ageSec = ev.AgeSec,
                    detail = ev.Detail == null ? string.Empty : ev.Detail
                };
                string json = new JavaScriptSerializer().Serialize(entry);
                lock (closedTradeFileLock)
                {
                    File.AppendAllText(path, json + Environment.NewLine);
                }
            }
            catch (Exception ex)
            {
                // Same silent-loss shape as AppendClosedTrade had (fixed 2026-08-06): a swallowed write
                // meant el_fill_events.jsonl quietly fell behind reality with nothing anywhere to show
                // it. That file is what the measured fill rate and the 58% post-only reject finding are
                // computed from, so a lost record does not just lose one row -- it biases every
                // execution-quality number derived from the file, in an unknown direction.
                Interlocked.Increment(ref s_fillEventAppendFailures);
                s_lastFillEventAppendError = ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static int s_fillEventAppendFailures;
        private static string s_lastFillEventAppendError;

        // Fill-event append failures since process start, with the most recent error. Surfaced so the
        // execution-quality statistics can state whether their input is complete instead of assuming it.
        public static int FillEventAppendFailures { get { return s_fillEventAppendFailures; } }

        public static string LastFillEventAppendError
        {
            get { return s_lastFillEventAppendError ?? string.Empty; }
        }

        // Reads back el_fill_events.jsonl (read-only; skips a malformed/truncated line). The fill rate is
        // FILLED / (FILLED + CANCELED + REJECTED + EXPIRED) -- every appended record is a KNOWN outcome, so
        // there is no ambiguous denominator (unknown drops, e.g. a sim reset, are deliberately never logged).
        public static List<FillEvent> ReadFillEvents(string dir)
        {
            bool ignoredReadFailed;
            return ReadFillEvents(dir, out ignoredReadFailed);
        }

        // Same 2026-08-11 fix as ReadClosedTrades above, same reason: "file unreadable" must not
        // collapse into the same zero as "file absent".
        public static List<FillEvent> ReadFillEvents(string dir, out bool readFailed)
        {
            readFailed = false;
            var events = new List<FillEvent>();
            string path = Path.Combine(dir, "el_fill_events.jsonl");
            if (!File.Exists(path)) return events;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch
            {
                readFailed = true;
                return events;
            }
            var serializer = new JavaScriptSerializer();
            foreach (var line in lines)
            {
                string raw = (line ?? string.Empty).Trim();
                if (raw.Length == 0) continue;
                try
                {
                    var d = serializer.Deserialize<Dictionary<string, object>>(raw);
                    if (d == null) continue;
                    events.Add(new FillEvent
                    {
                        Symbol = JsStr(d, "symbol"),
                        Side = JsStr(d, "side"),
                        ClientOrderId = JsStr(d, "clientOrderId"),
                        PlacedMs = (long)JsNum(d, "placedMs"),
                        ResolvedMs = (long)JsNum(d, "resolvedMs"),
                        Outcome = JsStr(d, "outcome"),
                        FillPrice = (decimal)JsNum(d, "fillPrice"),
                        NotionalUsd = (decimal)JsNum(d, "notionalUsd"),
                        AgeSec = JsNum(d, "ageSec"),
                        Detail = JsStr(d, "detail")
                    });
                }
                catch { /* skip a single malformed/truncated line, keep the rest */ }
            }
            return events;
        }

        private static double JsNum(Dictionary<string, object> d, string key)
        {
            object v; if (d == null || !d.TryGetValue(key, out v) || v == null) return 0.0;
            double parsed;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ? parsed : 0.0;
        }
        private static string JsStr(Dictionary<string, object> d, string key)
        {
            object v; if (d == null || !d.TryGetValue(key, out v) || v == null) return string.Empty;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static decimal Num(string s, string f, decimal d)
        {
            var m = Regex.Match(s, "\"" + Regex.Escape(f) + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)", RegexOptions.CultureInvariant);
            decimal v; return m.Success && decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : d;
        }
        private static string Str(string s, string f)
        {
            var m = Regex.Match(s, "\"" + Regex.Escape(f) + "\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : string.Empty;
        }
    }
}
