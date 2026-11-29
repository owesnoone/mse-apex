using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// The EdgeLibrary decision cycle -- the only path in this system that can put an order on an
    /// exchange -- as a class instead of a region of a 78,144-line one.
    ///
    /// WHAT IS HERE, AND WHY IT IS NOT THE WHOLE OF MultiEdgePoolRuntime. The extraction plan called
    /// for lifting that file: 5,275 lines, "one instance dependency". Measured, 117 of its 163 members
    /// are called from other partials of <c>FastLoopOrchestrator</c>. Lifting the file would have
    /// produced a class with 117 public entry points -- the same god object with a new name. The file
    /// was never the seam; it was a folder.
    ///
    /// The seam is the fixed point: the largest set of members nothing outside calls, given one
    /// permitted entry. That is these -- two instance methods and the statics only they use. Everything
    /// else in that file was shared infrastructure that merely happened to be filed next to the money
    /// path.
    ///
    /// ONE INSTANCE DEPENDENCY, AND IT IS REAL. <c>store</c>, taken through the constructor, used once
    /// (the decision-state write). Verified two ways, because <c>this.</c> is optional in C# and a grep
    /// for it cannot see a bare field read: one <c>this.</c> reference in the source, and zero bare
    /// identifiers in any member body resolving to an instance field of the old class.
    ///
    /// WHAT IT STILL CALLS BACK. Two names, seventeen call sites: <c>SafeText</c> and
    /// <c>CeilToStep</c>, both in <c>FastLoopOrchestrator.SharedHelpers.cs</c>. <c>CeilToStep</c> is
    /// not decoration -- it sets the QUANTITY of real entry and exit orders under
    /// <c>realMoneyMode</c>. It stays behind because the rest of the orchestrator uses it too, and
    /// under C# 5 there is no <c>using static</c> to make a shared utility free.
    ///
    /// WHY THIS IS THE PRIZE. The decision cycle can now be constructed with a store and called. Until
    /// today the only way to exercise the live order path was to start the whole orchestrator, which is
    /// why <c>PermanentAutonomyTZBatch</c> takes 95 seconds and has a history of hanging.
    /// </summary>
    public sealed class EdgeLibraryDecisionRuntime
    {
        private readonly JsonFileStore store;

        /// <summary>
        /// The money path's entire external state, in one parameter. If this constructor ever grows a
        /// second one, the seam measured on 2026-08-18 has moved and the survey should be re-run
        /// before anyone accepts the change.
        /// </summary>
        public EdgeLibraryDecisionRuntime(JsonFileStore store)
        {
            if (store == null)
            {
                throw new ArgumentNullException("store");
            }

            this.store = store;
        }

        // ---------------------------------------------------------------------
        // EdgeLibrary wiring (horizon-removal teardown step 2 -- see
        // architecture design docs). This is the plug-in
        // point for the config-driven funding-edge engine as the live decision source:
        // every cycle, it reads real funding rates (read-only client, same feed the
        // proven paper-track/dry-run runner uses) and real account equity, runs them
        // through EdgeLibrary.Route -> SizePortfolio, and publishes the result as an
        // authoritative truth artifact under runtime/live.
        //
        // Step 3 (2026-07-15, plan_v6 task #9 / manifest "prove the executor live"):
        // sized positions are now CONSUMED by ExecuteEdgeLibraryOrders below, which
        // places REAL simulated fills through UnifiedExchangeClient.PlaceLimitMakerOrder
        // (post-only GTX, never a taker market order -- see runtime execution law) --
        // the same simulated-exchange engine (repository guidelines "Paper Trading on Mainnet": mainnet
        // telemetry + simulated execution, no real order routing) the legacy horizon path's
        // own paper trades use. This is no longer purely additive logging: it is a second,
        // independent real order-placement path running side by side with the legacy
        // horizon-vector path (manifest steps 4-6, killing that legacy path, are separate
        // and still pending). Symbol-level collision with the legacy single-slot session is
        // guarded explicitly (see ExecuteEdgeLibraryOrders).
        private const string EdgeLibraryDecisionStateFile = "edge_library_decision_state.json";

        private const string EdgeLibraryExecutionLedgerFile = "edge_library_execution_state.json";

        // EXECUTION COST, FEES ONLY (2026-08-13). This was a flat `11m` commented "matches
        // edgelib-paper-track's cost estimate" -- a fees PLUS slippage figure calibrated for the
        // SIMULATOR, where the price leg is the idealised stop width and slippage has nowhere else
        // to land. The live path books the REAL exit fill price (EdgeLedger.RealizedUsdAtFill, since
        // 2026-08-07), so slippage is already inside that price. Subtracting an allowance for it
        // again double-counted it on every single close. RealizedUsd's own comment says the quiet
        // part out loud: the bench "prices the slippage separately in its own cost model".
        //
        // Measured across all 433 live closes before this change: the flat 11 bps charged $4.00 on
        // $3,639 of notional and booked 15 genuinely profitable trades as losses. It also feeds
        // CompoundGrowthPolicy, so an overstated cost understates realized PnL and quietly
        // undersizes every subsequent Kelly-scaled entry.
        //
        // Answerable to the account's own fee schedule instead of another hardcoded number, so a
        // lapsed BNB discount or a VIP tier change flows through rather than going silently stale.
        // Entry is always post-only maker (runtime execution law). The exit is maker too, EXCEPT on
        // a stop, where StopExitTakerFallbackPolicy may escalate to a taker fill -- charged at the
        // taker rate there, because erring HIGH on cost understates PnL, and that is the safe
        // direction for a number that drives position sizing.
        private static decimal EdgeLibraryExecutionCostBpsFor(string symbol, bool stopped)
        {
            decimal makerBps = ExchangeFeeModelService.GetMakerFeeRate(symbol) * 10000m;
            decimal exitBps = stopped
                ? ExchangeFeeModelService.GetTakerFeeRate(symbol) * 10000m
                : makerBps;
            return Math.Round(makerBps + exitBps, 4);
        }

        // Safety-net backstop for a PendingEntry that never resolves to FILLED/CANCELED/REJECTED/EXPIRED
        // via QueryOrder. The normal path is the TTL reconciliation sweep
        // (CancelExpiredApexEntryOpenOrdersForManagedTtl) cancelling a stale unfilled maker order roughly
        // ExecutionParams.GetPassiveMakerMaxPendingAgeSec() (~25s) to ~65s after placement, which this
        // ledger then observes as CANCELED on its next cycle and drops. 10 minutes is far beyond that
        // normal window -- this only fires if the reconciliation sweep is somehow not running at all, so
        // a pending entry can never accumulate forever if something else is wrong.
        private const long PendingEntryMaxAgeMs = 600000L;

        // How long a WRITE-AHEAD intent whose placement response was never observed stays journalled
        // before it is treated as an order that never came into existence. This window is answering one
        // question only: "has the exchange had every reasonable chance to reveal this clientOrderId?"
        // 120s is far past any real indexing delay, yet stays well inside PendingEntryMaxAgeMs so a
        // confirmed-but-unfilled order still resolves through the normal TTL path rather than this one.
        // Erring long is the safe direction: dropping the intent early is what recreates the very orphan
        // the write-ahead exists to prevent, while holding it too long only reserves one symbol slot.
        private const long WriteAheadUnconfirmedGraceMs = 120000L;

        // A reduce-only maker exit that has rested unfilled this long is cancelled and re-placed closer to
        // the market on the next cycle, so a close always eventually completes instead of the position
        // hanging open forever behind a stale limit. Same spirit as the entry TTL; deliberately short
        // because an unclosed position keeps accruing real risk.
        private const long ExitRepriceAgeMs = 120000L;

        // NOTE (2026-07-30): considered adding an emergency-taker (market order) escalation here for a
        // stop-triggered exit that keeps failing to fill as maker. Reverted -- PermanentAutonomySourceString
        // Tests.TestTakerFallbackPolicyMarketOrderIsGuardedAndVisible enforces a deliberate, tested law that
        // FastLoopOrchestrator*.cs must contain zero PlaceMarketOrder calls; the only sanctioned taker
        // fallback in the whole runtime is TakerFallbackPolicy.cs, gated on legacy-predictive-signal fields
        // (session.SideConfidence, session.ExpectedFullyLoadedPnlUsdt) that EdgeLibrary positions do not
        // have and should not fake. Do not re-add a market order call here without first getting an explicit
        // operator decision to relax this law and updating that test deliberately -- see edge-registry.md.
        //
        // SMARTER MAKER (2026-07-30, implemented instead per that decision -- "мейкер тока умнее делать"):
        // each time an exit goes stale (ExitRepriceAgeMs) without filling, EdgePosition.ExitRepriceCount
        // increments and the NEXT placement's aggression escalates by this step, converging toward (but by
        // AggressiveMakerPrice's own 0.95 cap, never reaching) the far touch. A stop-triggered exit that
        // keeps missing gets progressively more competitive on each retry instead of resting at the same
        // passive price forever -- still strictly post-only GTX, zero taker risk, no law change needed.
        private const decimal ExitRepriceEscalationStep = 0.15m;

        public void RunEdgeLibraryDecisionCycle(CanonicalPaths paths, ITradingGateway client, IMarketDataSource mainnetReadOnlyClient, ExecutionSessionState session,
            RoutingProfile routing = null, TelegramBotProfile botProfile = null, Apex.Domains.ExternalIntegration.TelegramSendService telegramSend = null)
        {
            var state = new EdgeLibraryDecisionState { ComputedAtUtc = DateTime.UtcNow.ToString("O") };
            try
            {
                if (paths == null)
                {
                    state.Blocker = "NO_PATHS";
                    return;
                }

                string cfgPath = Path.Combine(paths.SourceRoot, "..", "configuration", "defaults", "edge_library.json");
                string controlCfgPath = Path.Combine(paths.RuntimeRoot, "control", "edge_library.json");
                if (File.Exists(controlCfgPath))
                {
                    cfgPath = controlCfgPath;
                }
                if (!File.Exists(cfgPath))
                {
                    state.Blocker = "NO_EDGE_LIBRARY_CONFIG";
                    return;
                }

                var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfgPath);
                state.EnabledEdgeCount = lib.Edges.Count(e => e.Enabled);
                // NOTE: deliberately NO early return when zero edges are enabled. Disabling every edge
                // is the correct way to stop OPENING positions, but it must never stop MANAGING the
                // ones already open -- they still need stop-loss checks, hold-expiry exits, pending
                // entry resolution and phantom reconciliation. Returning here would strand every real
                // position with no stop, which is exactly the incident of 2026-07-28 (a Binance -1003
                // rate-limit ban hit the sibling NO_FUNDING_DATA early return and left 21 real
                // positions unmonitored for hours). Same fix as that one: fall through, route nothing,
                // and let ExecuteEdgeLibraryOrders run its exit-management pass on an empty candidate
                // list. The blocker is still reported for observability.
                if (state.EnabledEdgeCount <= 0)
                    state.Blocker = "NO_ENABLED_EDGES";

                if (mainnetReadOnlyClient == null)
                {
                    state.Blocker = "NO_READONLY_CLIENT";
                    return;
                }

                Dictionary<string, decimal> fundingRates;
                string fundingFetchFailure = null;
                try
                {
                    fundingRates = mainnetReadOnlyClient.GetAllFundingRates();
                }
                catch (Exception fundingEx)
                {
                    fundingRates = null;
                    fundingFetchFailure = "FUNDING_FETCH_FAILED: " + SecretMasking.MaskText(fundingEx.Message);
                }
                state.FundingSymbolCount = fundingRates == null ? 0 : fundingRates.Count;
                if (fundingRates == null || fundingRates.Count == 0)
                {
                    // FIXED 2026-07-28 (found live: real Binance IP-ban -1003 during a rate-limit episode
                    // left 21 real open positions with ZERO stop-loss/hold-time monitoring for hours,
                    // because this used to `return` here -- before EVER reaching ExecuteEdgeLibraryOrders'
                    // exit-management loop below, which only needs GetAllMarkPrices (a DIFFERENT endpoint)
                    // and per-position price/time, not fundingRates. New-entry ROUTING genuinely needs
                    // funding data and correctly stays skipped (sized stays empty), but exit-monitoring for
                    // ALREADY-OPEN positions must never depend on being able to fetch fresh entry signals --
                    // that coupling was the bug, not a missing feature. See edge-registry.md.
                    state.Blocker = fundingFetchFailure ?? "NO_FUNDING_DATA";
                    try
                    {
                        ExecuteEdgeLibraryOrders(paths, client, mainnetReadOnlyClient, session, lib,
                            fundingRates ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase),
                            new List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition>(), state, 0m, routing, botProfile, telegramSend);
                    }
                    catch { /* exit-management must never let a funding-data outage compound into a crash */ }
                    return;
                }

                Dictionary<string, decimal> velocityRates;
                try { velocityRates = mainnetReadOnlyClient.GetFundingVelocity(fundingRates); }
                catch { velocityRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase); }

                // CASH-AND-CARRY LIVE WIRING (2026-07-30): carryState used to be permanently null here, so
                // Route() could never emit a CashAndCarry decision on mainnet no matter how the config was
                // set -- the edge was proven (edgelib-cashcarry-backtest/-paper) but structurally dormant in
                // the live loop. Built the same way RunEdgeLibCashCarryPaperCommand does: only when a
                // CashAndCarry edge is actually enabled (skip the extra calls otherwise), over the fixed
                // 2-symbol CashAndCarryUniverse, using GetActiveQuarterlyContracts (now cached 60s, see
                // GetExchangeInfoBodyCached) for the dated contract list and GetCurrentPrice (already backed
                // by the all-tickers cache) for both legs' prices. Any failure leaves carryState null, which
                // Route() already treats as "no CashAndCarry candidates this cycle" -- same safe behavior as
                // before this existed.
                List<Apex.Domains.DecisionKernel.CashAndCarryContractState> carryState = null;
                bool cashAndCarryEnabled = lib.Edges.Any(e => e.Enabled && string.Equals(e.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase));
                if (cashAndCarryEnabled)
                {
                    try
                    {
                        carryState = new List<Apex.Domains.DecisionKernel.CashAndCarryContractState>();
                        DateTime nowUtc = DateTime.UtcNow;
                        foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse)
                        {
                            var contracts = mainnetReadOnlyClient.GetActiveQuarterlyContracts(baseSymbol);
                            var spotProxy = mainnetReadOnlyClient.GetCurrentPrice(baseSymbol);
                            if (!spotProxy.Success || spotProxy.Price <= 0m) continue;
                            foreach (var c in contracts.Where(x => x.Success))
                            {
                                var qp = mainnetReadOnlyClient.GetCurrentPrice(c.Symbol);
                                if (!qp.Success || qp.Price <= 0m) continue;
                                DateTime expiryUtc = c.DeliveryDateMs > 0
                                    ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(c.DeliveryDateMs)
                                    : DateTime.MaxValue;
                                carryState.Add(new Apex.Domains.DecisionKernel.CashAndCarryContractState
                                {
                                    Symbol = baseSymbol,
                                    QuarterlySymbol = c.Symbol,
                                    ExpiryUtc = expiryUtc,
                                    QuarterlyPrice = qp.Price,
                                    SpotPrice = spotProxy.Price,
                                    AsOfUtc = nowUtc
                                });
                            }
                        }
                    }
                    catch { carryState = null; /* Route() treats null exactly like "nothing qualified this cycle" */ }
                }

                var decisions = lib.Route(fundingRates, carryState, velocityRates);
                state.RoutedDecisionCount = decisions.Count;

                // Equity is read BEFORE the no-candidates branch, not after (moved 2026-08-05). It is
                // needed by two things that are live regardless of whether we are opening anything:
                // the exit pass's gross-exposure gate, and the EquityUsd telemetry that monitoring and
                // the Telegram snapshot read. Leaving the read below the branch made the state file
                // report equity=0.00 the moment every edge was disabled -- an alarming figure for an
                // account that was perfectly healthy, and exactly the kind of false signal that wastes
                // an operator's attention during an incident.
                decimal equityUsd = 0m;
                try
                {
                    string balErrEarly;
                    var balancesEarly = client != null ? client.GetAccountBalances(out balErrEarly) : null;
                    var usdtEarly = balancesEarly != null
                        ? balancesEarly.FirstOrDefault(bx => string.Equals(bx.Asset, "USDT", StringComparison.OrdinalIgnoreCase))
                        : null;
                    if (usdtEarly != null) equityUsd = usdtEarly.MarginBalance;
                }
                catch { equityUsd = 0m; }
                state.EquityUsd = equityUsd;

                if (decisions.Count == 0)
                {
                    // Sitting out is a valid decision for NEW entries -- but open positions still need
                    // managing. This used to `return` outright, which meant a cycle with no qualifying
                    // signal (or, since 2026-08-05, every edge deliberately disabled) skipped stop
                    // checks, hold-expiry exits and pending-entry resolution entirely. Same hazard and
                    // same fix as the NO_FUNDING_DATA and NO_ENABLED_EDGES paths: run the exit pass
                    // with an empty candidate list, carrying the REAL equity read just above so the
                    // exit pass sees the same account state a normal cycle would.
                    state.Blocker = state.EnabledEdgeCount <= 0 ? "NO_ENABLED_EDGES" : "NONE";
                    state.Ok = true;
                    try
                    {
                        ExecuteEdgeLibraryOrders(paths, client, mainnetReadOnlyClient, session, lib, fundingRates,
                            new List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition>(), state, equityUsd,
                            routing, botProfile, telegramSend);
                    }
                    catch { /* exit management must never break the cycle -- mirrors the sibling paths */ }
                    return;
                }

                // equityUsd is read further up, before the no-candidates branch, so both paths report it.
                // MarginBalance (not Free) is deliberate -- FIXED 2026-07-29 after the circuit breaker
                // false-tripped at 15.09% "drawdown" on a flat account: Free is the balance NOT locked
                // into positions, so it mechanically shrinks every time the edge legitimately opens more
                // of them, which the breaker cannot distinguish from a real loss. MarginBalance is the
                // account's true total value including locked margin and unrealised PnL.
                if (equityUsd <= 0m)
                {
                    state.Blocker = "NO_EQUITY_READBACK";
                    return;
                }

                // Portfolio circuit breaker (plan v7 section 1.1 #1) -- added 2026-07-18: this live
                // decision cycle never evaluated it despite edge_library.json's circuitBreaker.enabled=
                // true. Uses its OWN dedicated state file, NOT the one the scheduled edgelib-paper-track
                // command uses -- FIXED 2026-07-18 (self-audit caught this the same day it was added):
                // sharing one file between this live mainnet_paper track and the separately-capitalized
                // funding-harvest scheduled ledger would let either portfolio's drawdown spuriously trip
                // the OTHER's unrelated entries, since CircuitBreakerLatch's "Tripped" flag is a single
                // shared bool with no notion of which portfolio tripped it. CircuitBreakerLatch.Evaluate
                // itself was ALSO fixed today to persist an honestly-growing high-water-mark on every
                // call (previously only on the instant of a first trip), so passing this tick's raw
                // equity as both current and high-water-mark-so-far now correctly builds a real running
                // peak in THIS file over time, instead of trivially reporting 0% drawdown forever.
                // MODE-SCOPED state path (fixed 2026-07-22, found LIVE the moment real mainnet started):
                // a SINGLE shared file leaked the high-water-mark ACROSS capital bases. The mainnet_paper
                // track ran a simulated ~$10k account and persisted HWM=$10,000 here; the instant the
                // operator switched to real mainnet, the breaker read that same file, compared the real
                // ~$311 account against the paper $10k peak, computed a 96.88% drawdown and tripped --
                // halting all real entries on a peak that never belonged to the real account. Each mode
                // now keeps its OWN breaker baseline, so real-money drawdown is measured only against the
                // real account's own peak. The breaker doing its job (halting rather than trading through
                // an apparent 97% drawdown) is exactly right; the baseline it used was the bug.
                string cbMode;
                try { cbMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null); }
                catch { cbMode = "unknown"; }
                if (string.IsNullOrEmpty(cbMode)) cbMode = "unknown";
                string storageRoot = ResolveStorageRoot(paths);
                string LiveEdgeLibraryCircuitBreakerStatePath = Path.Combine(
                    Path.Combine(storageRoot, "risk_monitor"),
                    "circuit_breaker_state_live_edgelib_" + cbMode + ".json");
                var cbResult = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(LiveEdgeLibraryCircuitBreakerStatePath, equityUsd, equityUsd, lib.CircuitBreaker);
                // Gate logic lives in CircuitBreakerLatch.ApplyGate so it can be tested by BEHAVIOUR.
                // It used to be written out here, unreachable from any test -- what "covered" it was a
                // test that grepped this file for the strings "Halted" and "new List<EdgeDecision>()"
                // near each other, which passes on a logic change that keeps the strings.
                var cbGate = Apex.Domains.DecisionKernel.CircuitBreakerLatch.ApplyGate(cbResult.Halted, decisions);
                if (cbGate.EntriesHalted)
                {
                    decisions = cbGate.Decisions;
                    state.RoutedDecisionCount = cbGate.RoutedDecisionCount;
                    state.Blocker = cbGate.Blocker;
                    state.Ok = true;
                    try { ExecuteEdgeLibraryOrders(paths, client, mainnetReadOnlyClient, session, lib, fundingRates, new List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition>(), state, equityUsd, routing, botProfile, telegramSend); } catch { }
                    return;
                }

                // Per-symbol liquidity cap (2026-07-17 capacity-blindness fix) + capacity-decay-aware
                // sizing (plan v7 section 1.1 #3) -- added 2026-07-18 alongside the breaker above, same
                // reason: this live decision cycle never wired either through despite both being enabled
                // in config, so live simulated paper positions here had no protection against an
                // unrealistic, non-executable notional on a thin symbol.
                var liquidityUsdForLiveCycle = Apex.Domains.DecisionKernel.EdgeLibrary.LoadSymbolLiquidityUsd(
                    Path.Combine(storageRoot, "kline_cache"), decisions.Select(d => d.Symbol), lib.SymbolLiquidityCap.AdvLookbackDays);
                // Per-edge market-neutrality limits, threaded from config so the live path enforces the
                // same structure the bench validated. Without this the momentum edge would run
                // directionally (+153.3 bps post-spike) instead of neutral (+248.1) -- i.e. we would be
                // trading a materially different, weaker strategy than the one that passed the bar.
                var neutralityLimits = lib.Edges
                    .Where(e => e.Enabled && e.MaxNetExposurePctOfGross > 0m)
                    .ToDictionary(e => e.Name, e => e.MaxNetExposurePctOfGross, StringComparer.OrdinalIgnoreCase);
                var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, equityUsd, lib.Risk, lib.CapacityDecay, liquidityUsdForLiveCycle, lib.SymbolLiquidityCap, neutralityLimits);
                foreach (var p in sized)
                {
                    state.SizedPositions.Add(new EdgeLibraryDecisionRecord
                    {
                        Symbol = p.Symbol,
                        Side = p.Side,
                        EdgeName = p.EdgeName,
                        NotionalUsd = p.NotionalUsd,
                        CapitalAtRiskUsd = p.CapitalAtRiskUsd,
                        CatastropheStopBps = p.CatastropheStopBps,
                        HoldIntervals = p.HoldIntervals
                    });
                }
                state.Ok = true;
                state.Blocker = "NONE";

                try
                {
                    ExecuteEdgeLibraryOrders(paths, client, mainnetReadOnlyClient, session, lib, fundingRates, sized, state, equityUsd, routing, botProfile, telegramSend);
                }
                catch (Exception execEx)
                {
                    // Never let real order-placement bookkeeping break the decision-cycle telemetry --
                    // record it as a visible blocker rather than swallowing it silently.
                    state.ExecutionMode = "EXECUTION_CYCLE_EXCEPTION: " + SecretMasking.MaskText(execEx.Message);
                }
            }
            catch (Exception ex)
            {
                state.Blocker = "EDGE_LIBRARY_CYCLE_EXCEPTION: " + SecretMasking.MaskText(ex.Message);
            }
            finally
            {
                try
                {
                    this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, EdgeLibraryDecisionStateFile), state);
                }
                catch (Exception writeEx)
                {
                    // Never let telemetry persistence break the live cycle -- but a fully silent swallow
                    // here (2026-08-01: found live, this file went transiently missing for a couple of
                    // cycles after a service restart with zero trace of why) means a real, persistent
                    // failure would look identical to a benign one-off. WriteJson/WriteText already retries
                    // 8x with backoff before throwing, so anything reaching here is a genuine, non-transient
                    // problem worth a durable trace -- append-only, best-effort, must never itself throw.
                    try
                    {
                        File.AppendAllText(Path.Combine(paths.RuntimeLiveRoot, "decision_state_write_failures.log"),
                            DateTime.UtcNow.ToString("O") + " " + writeEx.GetType().Name + ": " + writeEx.Message + Environment.NewLine);
                    }
                    catch { }
                }
            }
        }

        // Consumes the sized EdgeLibrary decisions and turns them into REAL simulated fills --
        // this is the manifest's "prove the executor live" step, done in paper mode (never
        // testnet/mainnet -- see the hard mode gate below). Bookkeeping reuses the already-proven
        // EdgeLedger/EdgePosition math (event-driven exit: catastrophe stop or hold-expiry, real
        // per-tick funding carry -- the same math edgelib-paper-track uses) but persists to its OWN
        // ledger file (runtime/live/edge_library_execution_state.json). This deliberately never
        // reads or writes storage/paper_edgelib/ledger.json -- that isolated read-only paper-track
        // is a separate honest backtest-vs-live comparator and must keep accumulating undisturbed
        // regardless of this path's existence.
        // Places a maker limit a configurable fraction INTO the spread from the passive touch toward the
        // far touch (aggressionPct 0 = passive bid/ask like before; clamped to 0.95 so it rests strictly
        // inside the book as a post-only maker and never crosses -> no taker, no execution-law violation).
        // BUY moves up from bid toward ask; SELL moves down from ask toward bid. Falls back to the mark
        // price on a degenerate book. This is the fix for the 0% passive-entry fill rate (2026-07-20): a
        // limit nearer the market is touched far more often within the TTL, at a few bps of entry price the
        // 48h carry edge's ~185-270bps/trade cushion easily absorbs. See ExecutionParams.elEntryAggressionPct.
        private static decimal AggressiveMakerPrice(string side, decimal bid, decimal ask, decimal fallback, decimal aggressionPct)
        {
            if (bid <= 0m || ask <= 0m || ask <= bid) return fallback;
            decimal a = aggressionPct < 0m ? 0m : (aggressionPct > 0.95m ? 0.95m : aggressionPct);
            decimal spread = ask - bid;
            return string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase) ? bid + a * spread : ask - a * spread;
        }

        // POST-ONLY SAFETY CLAMP (2026-08-04). AggressiveMakerPrice's 0.95 fraction-of-spread cap is
        // scale-blind: on a 1-2 tick book it lands the order essentially ON the far touch, so any book
        // movement during the quote->place round trip makes it marketable and Binance rejects it with
        // -5022. Measured live: 68 of 138 real entry attempts (58%) rejected that way in 24h -- and the
        // survivors are biased toward books that moved AWAY from us, i.e. adverse selection on every fill.
        // Enforcing the buffer in TICKS instead is what makes it correct at both extremes: a wide-spread
        // symbol still gets an aggressive placement, while a 1-tick book falls back to the passive touch,
        // which is unconditionally a lawful maker. Never loosens a price -- it can only ever move the
        // order further from the far touch, so it cannot introduce a taker fill or violate the execution
        // law. Returns desiredPrice unchanged when the book/tick data needed to reason about it is absent.
        private static decimal ClampMakerPriceForPostOnly(string side, decimal bid, decimal ask, decimal tickSize, decimal desiredPrice, int safetyTicks)
        {
            if (bid <= 0m || ask <= 0m || ask <= bid || tickSize <= 0m || safetyTicks <= 0) return desiredPrice;
            decimal margin = safetyTicks * tickSize;
            if (string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase))
            {
                decimal ceilingPrice = ask - margin;
                // Spread too tight to honour the margin -> rest at the passive touch (always a maker).
                if (ceilingPrice < bid) return bid;
                return desiredPrice > ceilingPrice ? ceilingPrice : desiredPrice;
            }
            decimal floorPrice = bid + margin;
            if (floorPrice > ask) return ask;
            return desiredPrice < floorPrice ? floorPrice : desiredPrice;
        }

        // Binance rejects any clientOrderId >= 36 chars (error -4015). "EL_ENTRY_"/"EL_EXIT_" + symbol +
        // "_" + a ms-epoch timestamp overflows that limit on longer tickers (e.g. BROCCOLIF3BUSDT is 15
        // chars -> 38 total) -- found 2026-07-28 from live el_fill_events.jsonl (5 real PLACE_FAILED
        // AUTH_FAILUREs). The timestamp is load-bearing for write-ahead reconciliation uniqueness (never
        // truncate it); only the symbol portion is shortened, and only when it would overflow. Nothing
        // downstream parses the symbol back out of this string (it always carries its own Symbol field
        // separately) so a truncated symbol here is safe.
        private static string BuildElClientOrderId(string prefix, string symbol, long nowMs)
        {
            string ts = nowMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int budget = 35 - prefix.Length - 1 - ts.Length;
            string sym = (budget > 0 && symbol.Length > budget) ? symbol.Substring(0, budget) : symbol;
            return prefix + sym + "_" + ts;
        }

        // MAINNET BURN-IN ARMING (2026-07-21). Deliberately a hand-created runtime ARTIFACT, not a config
        // field and not a code constant, because each of those would put the decision in the wrong hands.
        // A config field is edited by whoever edits configs and drifts silently between deploys -- the
        // exact failure removed in teardown stage 1. A code constant would mean the operator needs a build
        // and a deploy to start or stop their own burn-in, which makes it the engineer's switch, not
        // theirs. A file they create, and can delete instantly to stop all real-money entries at the next
        // cycle, is the only form where "should real money be at risk right now" stays their decision.
        //
        // Presence is not enough: the file must contain the exact acknowledgement token. A stray, copied
        // or half-written file must never arm real trading, and the token makes arming a deliberate,
        // legible act rather than a side effect of a file existing.
        private const string MainnetBurnInArmFileName = "MAINNET_BURN_IN_ARMED.json";

        private const string RuntimeSymbolBlacklistFileName = "runtime_symbol_blacklist.json";

        private static readonly object _runtimeBlacklistLock = new object();
        private static string _runtimeBlacklistRoot = null;
        private static HashSet<string> _runtimeBlacklistCache = null;

        private static string ResolveStorageRoot(CanonicalPaths paths)
        {
            if (paths != null && !string.IsNullOrEmpty(paths.CanonicalRoot))
                return Path.Combine(paths.CanonicalRoot, "storage");
            return @"C:\APEX\storage";
        }

        private static HashSet<string> LoadRuntimeBlacklistedSymbols(string runtimeLiveRoot)
        {
            lock (_runtimeBlacklistLock)
            {
                if (_runtimeBlacklistCache != null
                    && string.Equals(_runtimeBlacklistRoot, runtimeLiveRoot ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    return new HashSet<string>(_runtimeBlacklistCache, StringComparer.OrdinalIgnoreCase);
                }

                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(runtimeLiveRoot))
                {
                    string path = Path.Combine(runtimeLiveRoot, RuntimeSymbolBlacklistFileName);
                    if (File.Exists(path))
                    {
                        try
                        {
                            string raw = File.ReadAllText(path);
                            var matches = System.Text.RegularExpressions.Regex.Matches(raw, "\"([A-Z0-9_-]+)\"");
                            for (int i = 0; i < matches.Count; i++)
                            {
                                string sym = matches[i].Groups[1].Value;
                                if (!string.IsNullOrEmpty(sym)) set.Add(sym);
                            }
                        }
                        catch { /* unreadable blacklist never halts exits */ }
                    }
                }
                _runtimeBlacklistRoot = runtimeLiveRoot ?? string.Empty;
                _runtimeBlacklistCache = set;
                return new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
            }
        }

        private static void RecordRuntimeBlacklistSymbol(string runtimeLiveRoot, string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            lock (_runtimeBlacklistLock)
            {
                var set = LoadRuntimeBlacklistedSymbols(runtimeLiveRoot);
                if (!set.Add(symbol)) return;
                _runtimeBlacklistCache = new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
                _runtimeBlacklistRoot = runtimeLiveRoot ?? string.Empty;
                if (string.IsNullOrEmpty(runtimeLiveRoot)) return;
                try
                {
                    Directory.CreateDirectory(runtimeLiveRoot);
                    var ordered = set.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
                    var sb = new System.Text.StringBuilder();
                    sb.Append("[");
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        if (i > 0) sb.Append(",");
                        sb.Append("\"").Append(ordered[i]).Append("\"");
                    }
                    sb.Append("]");
                    File.WriteAllText(Path.Combine(runtimeLiveRoot, RuntimeSymbolBlacklistFileName), sb.ToString());
                }
                catch { /* best-effort persistence; in-memory set remains active */ }
            }
        }

        private static bool IsTradFiPermissionRejection(string errorDetail)
        {
            if (string.IsNullOrEmpty(errorDetail)) return false;
            return errorDetail.IndexOf("-4411", StringComparison.OrdinalIgnoreCase) >= 0
                || errorDetail.IndexOf("TradFi-Perps", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private const string MainnetBurnInArmToken = "I_ACCEPT_REAL_MONEY_RISK";

        // Hard per-position notional ceiling for the burn-in, in code and therefore NOT raisable by the
        // arming file or by config. The burn-in exists to measure the paper-vs-real gap -- real fills,
        // real slippage, real fees, real latency -- and that measurement does not get better with size.
        // Raising this is a code change that goes through the build and the suite, which is the correct
        // cost for increasing money at risk.
        private const decimal MainnetBurnInMaxNotionalUsd = 25m;

        // CORRELATION-AWARE SIZING (added 2026-08-01, plan v7 section 1.1 #2 promoted from informational
        // to actionable). CorrelationMonitor.cs already computed real pairwise price-return correlation
        // across open positions, but only ever LOGGED a concentration flag via the read-only
        // "edgelib-risk-monitor" command -- nothing in the live entry path ever acted on it, so a cohort
        // of highly-correlated alts (e.g. everything quietly co-moving on a BTC event) could all be sized
        // and stopped out together with no defense beyond MaxGrossExposurePct. This caches the loaded
        // return series in-process (LoadReturns re-reads every symbol's whole kline_cache CSV -- cheap
        // once, wasteful every fast-loop tick) and refreshes it on the interval below; a stale-by-a-few-
        // minutes correlation read is fine since the underlying kline bars themselves only update once
        // per KlineInterval anyway (default 4h).
        private const int CorrReturnsCacheRefreshMs = 900000; // 15 min

        private static Dictionary<string, decimal[]> _corrReturnsCache = null;

        private static long _corrReturnsCacheAtMs = 0L;

        // Floor so a candidate correlated with many held positions still gets a small order rather than
        // an ever-shrinking one -- matches the "monotone decay with a floor" shape CapacityDecayConfig
        // already uses elsewhere in this file for the same reason (see MinScaleFloor there).
        private const decimal CorrelationSizingMinScale = 0.25m;

        // Returns true only when the operator has explicitly armed a real-money burn-in for THIS mode's
        // runtime root. Any failure to read, parse or match is treated as NOT armed: with real money the
        // safe default is refusal, and an unreadable arming file is not evidence of intent.
        private static bool IsMainnetBurnInArmed(CanonicalPaths paths, out string blocker)
        {
            blocker = "MAINNET_BURN_IN_NOT_ARMED";
            if (paths == null || string.IsNullOrEmpty(paths.RuntimeLiveRoot))
                return false;
            string armPath = Path.Combine(paths.RuntimeLiveRoot, MainnetBurnInArmFileName);
            string body;
            try
            {
                if (!File.Exists(armPath))
                {
                    blocker = "MAINNET_BURN_IN_NOT_ARMED: create " + MainnetBurnInArmFileName
                        + " containing " + MainnetBurnInArmToken + " to arm a real-money burn-in";
                    return false;
                }
                body = File.ReadAllText(armPath);
            }
            catch
            {
                blocker = "MAINNET_BURN_IN_ARM_FILE_UNREADABLE";
                return false;
            }
            if (string.IsNullOrEmpty(body) || body.IndexOf(MainnetBurnInArmToken, StringComparison.Ordinal) < 0)
            {
                blocker = "MAINNET_BURN_IN_ARM_TOKEN_MISSING";
                return false;
            }
            blocker = "NONE";
            return true;
        }

        // Guards the once-per-process orphan sweep. Deliberately NOT persisted: its whole purpose is to
        // run exactly once against the exchange state a fresh process inherits, and a restart is the only
        // event that can produce the condition it looks for.
        private static bool edgeLibraryOrphanSweepDone;

        // Guards the once-per-process real-money POSITION reconciliation (see AdoptRealPositionsIntoLedger).
        private static bool edgeLibraryPositionsReconciled;

        // REAL POSITION-OWNERSHIP ATTRIBUTION (2026-08-04). The legacy horizon reconciliation decides
        // whether an account position is "its own" from the client-order-id trail attached to that
        // position's evidence (EL_ENTRY_/EL_EXIT_ substrings -- see the three 2026-07-19 order-adoption
        // fixes and their position-level sibling in TryApplyKnownApexOpenPositionContractStatic). That
        // string filter has a structural hole documented at the time and deliberately deferred:
        // BinanceFuturesPosition carries no owner tag, so the filter only works while the originating
        // EL_ENTRY_ order is still discoverable in the exchange's order-history window. This edge holds
        // positions ~48h -- well past that window -- after which the marker disappears, the position
        // reads as unowned, and the legacy session adopts it (confirmed live 2026-08-04:
        // execution_session_state.json had OwnerSymbol=KORUUSDT, an EdgeLibrary tokenized-stock position,
        // which subsequently became one of the stuck phantoms). The prescribed fix, from that same note,
        // is real ownership attribution rather than a string heuristic: EdgeLibrary publishes the symbols
        // its own ledger currently holds, and the legacy adoption path consults that instead of guessing.
        // Refreshed every EdgeLibrary cycle from the freshly-loaded ledger; a null/empty snapshot means
        // "no information yet" and callers fall back to the previous string-filter behaviour unchanged,
        // so this can only ever remove false adoptions, never create new ones.
        private static HashSet<string> edgeLibraryOwnedSymbols;

        private static void PublishEdgeLibraryOwnedSymbols(Apex.Domains.DecisionKernel.EdgeLedgerState st)
        {
            if (st == null) return;
            var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (st.Open != null)
                foreach (var o in st.Open)
                    if (o != null && !string.IsNullOrEmpty(o.Symbol)) owned.Add(o.Symbol);
            if (st.Pending != null)
                foreach (var pe in st.Pending)
                    if (pe != null && !string.IsNullOrEmpty(pe.Symbol)) owned.Add(pe.Symbol);
            edgeLibraryOwnedSymbols = owned;
        }

        // True when EdgeLibrary's own ledger currently holds this symbol -- i.e. the legacy horizon
        // session must not adopt it as its own identity, regardless of what the order-history trail
        // does or does not still show. Returns false when no snapshot has been published yet.
        internal static bool IsEdgeLibraryOwnedSymbol(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return false;
            var snapshot = edgeLibraryOwnedSymbols;
            return snapshot != null && snapshot.Contains(symbol);
        }

        // Funding-harvest default risk terms used when re-adopting a real position whose ledger record was
        // lost (deploy wipe / restart). These are the edge's own catastrophe-stop and hold horizon, so an
        // adopted position is managed on the SAME terms a freshly-opened one would be.
        private const decimal ReconcileDefaultStopBps = 150m;

        private const int ReconcileDefaultHoldIntervals = 6;

        // STARTUP POSITION RECONCILIATION (real money only). The ledger's open positions do NOT survive a
        // runtime/live wipe (every deploy does one), but the real exchange positions DO -- so after a
        // restart the ledger can be empty while the account holds live positions, which then read as
        // UNATTRIBUTABLE and sit unmanaged with no stop. This is the §F durability gate: on the first cycle
        // of a fresh process, read the real futures positions and adopt every one this ledger is not
        // already tracking into st.Open, so the normal close path (stop / hold-expiry / confirmed exit)
        // manages it from here on.
        //
        // Why adoption is SAFE here (unlike the order-level sweep, which cancels rather than adopts):
        // EdgeLibrary is the SOLE entry path on mainnet -- legacy horizon new-entries are retired
        // unconditionally -- so EVERY real position on this account is EL's own funding_harvest position.
        // There is no other owner to mis-adopt from. The catastrophe stop is measured from the REAL entry
        // price read back from the exchange, so it protects correctly immediately; the hold horizon is
        // measured from adoption time (we cannot know the real open time), which only ever holds LONGER,
        // never cuts a position short -- the conservative direction.
        // Returns whether the exchange query itself succeeded (regardless of how many positions it found) --
        // NOT whether anything was adopted. GetFuturesPositions can never distinguish "confirmed zero real
        // positions" from "the query failed" by its list alone: on EVERY failure path (auth, testnet guard,
        // transport exception, HTTP error) it returns an EMPTY list with `error` set, never null. Collapsing
        // that into a single early-return (as this used to) meant a single transient API failure right after
        // a restart looked identical to "nothing to adopt" -- and since the caller marks reconciliation done
        // BEFORE calling this method, that false "done" was permanent for the rest of the process's life,
        // silently leaving real positions unmanaged. Found 2026-07-24: the very next restart after this
        // method first shipped hit exactly this path (empty result, no `error` even inspected) and left 7
        // real positions un-adopted -- the entry loop then proposed fresh entries on top of them, caught only
        // by an unrelated precision bug before any duplicate real order actually filled. The caller now only
        // latches "reconciled" on a confirmed successful query, so a transient failure retries next cycle.
        private static bool AdoptRealPositionsIntoLedger(ITradingGateway client,
            Apex.Domains.DecisionKernel.EdgeLedgerState st, string statePath, string runtimeLiveRoot,
            string legacyOwnedSymbol, long nowMs)
        {
            if (client == null || st == null) return false;
            List<BinanceFuturesPosition> positions;
            string error;
            try { positions = client.GetFuturesPositions(out error); }
            catch (Exception ex) { positions = null; error = ex.Message; }
            if (positions == null || error != null)
            {
                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = string.Empty, Side = string.Empty, ClientOrderId = string.Empty,
                        PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "RECONCILE_QUERY_FAILED",
                        FillPrice = 0m, NotionalUsd = 0m, AgeSec = 0.0, Detail = FastLoopOrchestrator.SafeText(error, "NULL_RESULT")
                    });
                }
                catch { /* telemetry must never break the trading path */ }
                return false;
            }
            var tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (st.Open != null) foreach (var o in st.Open) if (o != null && !string.IsNullOrEmpty(o.Symbol)) tracked.Add(o.Symbol);
            if (st.Pending != null) foreach (var pe in st.Pending) if (pe != null && !string.IsNullOrEmpty(pe.Symbol)) tracked.Add(pe.Symbol);
            if (!string.IsNullOrEmpty(legacyOwnedSymbol)) tracked.Add(legacyOwnedSymbol);

            bool changed = false;

            // PHANTOM POSITION EVICTION (2026-08-04, found live: 5 real positions -- TLMUSDT/ACEUSDT/
            // ZILUSDT/KORUUSDT/CFXUSDT -- silently stuck in st.Open for 25-74+ hours, each with a stop
            // or hold-expiry that could never place a working reduce-only exit, because the REAL
            // exchange position had already reached zero (closed by some earlier event this ledger
            // never recorded) while the ledger still believed it was open. Binance correctly rejected
            // every reduceOnly attempt (-2022 "ReduceOnly Order is rejected") since there was nothing
            // left to reduce -- but with no failure telemetry on the exit path (fixed alongside this
            // same real-money finding), that rejection was invisible for days and the reprice loop
            // retried forever, wasting a portfolio slot and a real API call every single cycle. This is
            // the mirror image of the ADOPT loop above (real position, ledger doesn't know) using the
            // SAME already-fetched, already-trusted `positions` query: a ledger-open symbol with no
            // matching nonzero real PositionAmt is evicted honestly -- RealizedPnl=0 (genuinely unknown:
            // we cannot know what price or when the real close actually happened), closeReason
            // "phantom-position-evicted", the same "we don't know but we know it's not real" pattern the
            // degenerate-notional eviction already uses in the exit-management loop. Deliberately runs
            // only in this once-per-process reconciliation pass (never mid-cycle) so a position that
            // simply filled moments ago cannot race this check.
            var realAmt = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var pos in positions)
                if (pos != null && !string.IsNullOrEmpty(pos.Symbol))
                    realAmt[pos.Symbol] = pos.PositionAmt;
            if (st.Open != null)
            {
                for (int oi = st.Open.Count - 1; oi >= 0; oi--)
                {
                    var op = st.Open[oi];
                    if (op == null || string.IsNullOrEmpty(op.Symbol)) continue;
                    decimal realPositionAmt;
                    bool realExists = realAmt.TryGetValue(op.Symbol, out realPositionAmt) && Math.Abs(realPositionAmt) > 0m;
                    if (realExists) continue;

                    // RECONCILE BEFORE ZEROING (2026-08-10). Audited live: every phantom evicted since the
                    // 08-04 fix above (8/8, ZILUSDT x2/FIDAUSDT x2/QNTXUSDT/BRKBUSDT/TSTUSDT/HFTUSDT) had
                    // actually been closed by a real fill on the exchange 2 minutes to 4.8 hours BEFORE this
                    // pass evicted it with RealizedPnl=0 -- the eviction pass was simply outrunning the
                    // exit-fill-confirmation write, not observing a genuinely unexplained loss of ownership.
                    // GetUserTrades is read-only and must never block the eviction it used to perform
                    // unconditionally: any query failure falls straight through to the original PnL=0 path.
                    // On Binance a trade that opens or adds to a position always reports RealizedPnl == 0;
                    // only a trade that reduces or closes one carries a nonzero value, so the first such
                    // trade timestamped after our own entry is this position's real close (a single closing
                    // fill covered every audited case; a genuine partial-close sequence still resolves to
                    // the first reducing fill, which is closer to the truth than an assumed zero).
                    decimal reconciledExitPrice = op.EntryPrice;
                    long reconciledExitMs = nowMs;
                    decimal reconciledRealizedPnl = 0m;
                    string reconciledCloseReason = "phantom-position-evicted";
                    try
                    {
                        string tradesError;
                        var recentTrades = client.GetUserTrades(op.Symbol, 20, out tradesError);
                        if (tradesError == null && recentTrades != null)
                        {
                            BinanceUserTradeResult closeTrade = null;
                            foreach (var t in recentTrades)
                            {
                                if (t == null || t.TimeMs <= op.EntryMs || t.RealizedPnl == 0m) continue;
                                if (closeTrade == null || t.TimeMs < closeTrade.TimeMs) closeTrade = t;
                            }
                            if (closeTrade != null)
                            {
                                reconciledExitPrice = closeTrade.Price;
                                reconciledExitMs = closeTrade.TimeMs;
                                reconciledRealizedPnl = closeTrade.RealizedPnl;
                                reconciledCloseReason = "phantom-position-evicted-reconciled";
                            }
                        }
                    }
                    catch { /* reconciliation query must never block eviction -- falls back to PnL=0 below */ }

                    try
                    {
                        Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(runtimeLiveRoot, new Apex.Domains.DecisionKernel.ClosedTrade
                        {
                            Symbol = op.Symbol, Side = op.Side, EntryMs = op.EntryMs, EntryPrice = op.EntryPrice,
                            EntryRate = op.EntryRate, ExitMs = reconciledExitMs, ExitPrice = reconciledExitPrice, ExitRate = 0m,
                            Notional = op.Notional, RealizedPnl = reconciledRealizedPnl, CloseReason = reconciledCloseReason,
                            HoldActualSec = (double)(reconciledExitMs - op.EntryMs) / 1000.0,
                            MaxAdverseBps = op.MaxAdverseBps, MaxFavorableBps = op.MaxFavorableBps,
                            EdgeName = op.EdgeName, HoldIntervals = op.HoldIntervals, StopBps = op.StopBps, AccruedCarryBps = op.AccruedCarryBps
                        });
                    }
                    catch { /* trade-log telemetry must never break the trading path */ }
                    try
                    {
                        Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                        {
                            Symbol = op.Symbol, Side = op.Side, ClientOrderId = string.Empty,
                            PlacedMs = nowMs, ResolvedMs = nowMs,
                            Outcome = reconciledCloseReason == "phantom-position-evicted-reconciled" ? "PHANTOM_POSITION_RECONCILED" : "PHANTOM_POSITION_EVICTED",
                            FillPrice = reconciledExitPrice, NotionalUsd = op.Notional, AgeSec = 0.0,
                            Detail = "exitRepriceCount=" + op.ExitRepriceCount + ";realizedPnl=" + reconciledRealizedPnl.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        });
                    }
                    catch { /* telemetry must never break the trading path */ }
                    st.Open.RemoveAt(oi);
                    tracked.Remove(op.Symbol);
                    changed = true;
                }
            }

            if (positions.Count == 0) return true; // confirmed: exchange has no real positions right now (adopt loop below is then a no-op)
            foreach (var pos in positions)
            {
                if (pos == null || pos.PositionAmt == 0m) continue;
                string sym = FastLoopOrchestrator.SafeText(pos.Symbol, string.Empty);
                if (sym.Length == 0 || tracked.Contains(sym)) continue;

                decimal entryPx = pos.EntryPrice > 0m ? pos.EntryPrice : pos.MarkPrice;
                if (entryPx <= 0m) continue; // cannot manage a stop without a real reference price
                decimal amt = pos.PositionAmt;
                st.Open.Add(new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = sym,
                    Side = amt > 0m ? "LONG" : "SHORT",
                    EntryMs = nowMs,               // real open time unknown -> hold measured from adoption (holds longer, never shorter)
                    EntryPrice = entryPx,
                    EntryRate = 0m,
                    Notional = Math.Abs(amt) * entryPx,
                    StopBps = ReconcileDefaultStopBps,
                    HoldIntervals = ReconcileDefaultHoldIntervals,
                    AccruedCarryBps = 0m,
                    CarryUpdatedThroughMs = 0L
                });
                tracked.Add(sym);
                changed = true;
                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = sym, Side = amt > 0m ? "LONG" : "SHORT", ClientOrderId = string.Empty,
                        PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "ADOPTED_ON_RECONCILE",
                        FillPrice = entryPx, NotionalUsd = Math.Abs(amt) * entryPx, AgeSec = 0.0
                    });
                }
                catch { /* telemetry must never break the trading path */ }
            }
            if (changed)
            {
                st.LastUpdateMs = nowMs;
                Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
            }
            return true;
        }

        // Cancels live EL_ENTRY_ orders that this ledger has no journalled intent for. See the call site
        // for why cancelling -- rather than adopting -- is the honest resolution.
        //
        // ORDER-ID BUG CLASS (memory: edgelibrary_legacy_horizon_order_id_bugclass): this is the first
        // place EdgeLibrary reads the account-wide open-order list, which until now it structurally never
        // did -- that structural separation was what made it impossible for EdgeLibrary to touch a legacy
        // horizon order. That guarantee is now enforced by the EL_ENTRY_ clientOrderId namespace instead
        // of by not looking. The prefix test below is therefore load-bearing and must stay STRICT
        // (StartsWith, ordinal): every other site in this codebase already treats EL_ENTRY_ as belonging
        // exclusively to EdgeLibrary, so a legacy order can never carry it. This is a CANCEL of an
        // unmanageable order, never an identity adoption -- nothing here is written into st.Open or
        // st.Pending, so no order can ever become this ledger's position by being observed.
        // Returns whether the exchange query itself succeeded -- same reasoning as
        // AdoptRealPositionsIntoLedger's return value (see its doc comment). GetAllOpenOrders has the
        // identical shape: it NEVER returns null, and returns an EMPTY list with `error` set on every
        // failure path (auth, testnet guard, transport exception, HTTP error), indistinguishable from
        // "confirmed zero open orders" by the list alone. The caller latches edgeLibraryOrphanSweepDone
        // BEFORE calling this, so a bare early-return on failure would (like the sibling bug found
        // 2026-07-24) permanently skip orphan-order cancellation for the rest of the process's life after
        // a single transient query failure -- leaving any genuinely orphaned EL_ENTRY_ order unmanaged
        // forever, not just until the next cycle.
        private static bool CancelUnmanageableEdgeLibraryEntryOrphans(
            ITradingGateway client,
            Apex.Domains.DecisionKernel.EdgeLedgerState st,
            string runtimeLiveRoot,
            long nowMs)
        {
            if (client == null || st == null)
                return false;

            List<BinanceOrderResult> liveOrders;
            string error;
            try { liveOrders = client.GetAllOpenOrders(out error); }
            catch (Exception ex) { liveOrders = null; error = ex.Message; }
            if (liveOrders == null || error != null)
            {
                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = string.Empty, Side = string.Empty, ClientOrderId = string.Empty,
                        PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "ORPHAN_SWEEP_QUERY_FAILED",
                        FillPrice = 0m, NotionalUsd = 0m, AgeSec = 0.0, Detail = FastLoopOrchestrator.SafeText(error, "NULL_RESULT")
                    });
                }
                catch { /* telemetry must never break the trading path */ }
                return false;
            }
            if (liveOrders.Count == 0) return true; // confirmed: exchange has no open orders right now

            var journalled = new HashSet<string>(StringComparer.Ordinal);
            if (st.Pending != null)
            {
                foreach (var pe in st.Pending)
                {
                    if (pe != null && !string.IsNullOrEmpty(pe.ClientOrderId))
                        journalled.Add(pe.ClientOrderId);
                }
            }

            foreach (var order in liveOrders)
            {
                if (order == null || order.OrderId <= 0L)
                    continue;
                string cid = FastLoopOrchestrator.SafeText(order.ClientOrderId, string.Empty);
                if (!cid.StartsWith("EL_ENTRY_", StringComparison.Ordinal))
                    continue;
                if (journalled.Contains(cid))
                    continue;

                bool canceled;
                try
                {
                    var res = client.CancelOrder(FastLoopOrchestrator.SafeText(order.Symbol, string.Empty), order.OrderId);
                    canceled = res != null && res.Success;
                }
                catch { canceled = false; }

                // Journal the sweep either way -- a FAILED cancel is the more important of the two to
                // leave evidence of, since it means an unmanageable order is still resting.
                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = FastLoopOrchestrator.SafeText(order.Symbol, string.Empty),
                        Side = FastLoopOrchestrator.SafeText(order.Side, string.Empty),
                        ClientOrderId = cid,
                        PlacedMs = order.TimeMs,
                        ResolvedMs = nowMs,
                        Outcome = canceled ? "ORPHAN_CANCELED" : "ORPHAN_CANCEL_FAILED",
                        FillPrice = 0m,
                        NotionalUsd = order.OrigQty * order.Price,
                        AgeSec = order.TimeMs > 0L ? (double)(nowMs - order.TimeMs) / 1000.0 : 0.0
                    });
                }
                catch { /* telemetry must never break the trading path */ }
            }
            return true;
        }

        // POSITION-LEVEL ATTRIBUTION GATE. Returns true when the exchange reports an open position that
        // neither this ledger nor the legacy horizon session can account for.
        //
        // Why this halts instead of recovering: an open POSITION carries no clientOrderId. That is the
        // whole reason the position level was left as a known gap by the 2026-07-19 order-ID work -- at the
        // order level the EL_ENTRY_ namespace proves ownership, and at the position level nothing does.
        // Claiming such a position by symbol match is precisely the identity-adoption bug class (memory
        // edgelibrary_legacy_horizon_order_id_bugclass), and inventing a stop and hold horizon for it
        // would fabricate trade terms the system never chose. Both "recoveries" are dishonest, so neither
        // is offered.
        //
        // With write-ahead in place the ordinary crash path cannot produce this: the intent reaches disk
        // before the order exists, so a filled order is still resolvable by clientOrderId. What is left is
        // the case where the ledger itself was lost -- and an unexplained live position is exactly the
        // condition under which opening MORE exposure is least defensible. Halting new entries while
        // leaving accrual, stops and exits running is the conservative reading: the gate must never
        // prevent the system from CLOSING what it already holds.
        private static bool HasUnattributableEdgeLibraryPosition(
            ITradingGateway client,
            Apex.Domains.DecisionKernel.EdgeLedgerState st,
            string legacyOwnedSymbol,
            string runtimeLiveRoot,
            long nowMs)
        {
            if (client == null || st == null)
                return false;

            List<BinanceFuturesPosition> positions;
            string error;
            try { positions = client.GetFuturesPositions(out error); }
            catch { positions = null; }
            // A failed positions read is NOT evidence of a clean account. It is also not evidence of a
            // dirty one, and halting the track on every transient API failure would be its own outage.
            // Treat it as "nothing observed" -- the next cycle asks again.
            if (positions == null || positions.Count == 0)
                return false;

            var attributed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (st.Open != null)
            {
                foreach (var o in st.Open)
                {
                    if (o != null && !string.IsNullOrEmpty(o.Symbol))
                        attributed.Add(o.Symbol);
                }
            }
            if (st.Pending != null)
            {
                foreach (var pe in st.Pending)
                {
                    if (pe != null && !string.IsNullOrEmpty(pe.Symbol))
                        attributed.Add(pe.Symbol);
                }
            }
            if (!string.IsNullOrEmpty(legacyOwnedSymbol))
                attributed.Add(legacyOwnedSymbol);

            bool unattributable = false;
            foreach (var p in positions)
            {
                if (p == null || p.PositionAmt == 0m)
                    continue;
                string sym = FastLoopOrchestrator.SafeText(p.Symbol, string.Empty);
                if (sym.Length == 0 || attributed.Contains(sym))
                    continue;

                // DUST TOLERANCE (2026-07-30, found live: ACEUSDT). The degenerate-notional eviction in
                // section B above intentionally stops tracking a position once its ledger notional has
                // collapsed to ~0 (usually a residual dust balance ADOPTED_ON_RECONCILE from before this
                // ledger existed, too small for the exchange to even accept a reduce-only order against --
                // see the DEGENERATE-NOTIONAL EVICTION comment there). That eviction and THIS gate were not
                // written with each other in mind: the instant a position is evicted, it becomes exactly the
                // "position on the exchange with nothing in our ledger" case this gate exists to catch, and
                // permanently halts ALL new entries -- confirmed live: ACEUSDT ($0.0014 notional) tripped
                // this within the same deploy cycle that evicted it. A position this small cannot be
                // "unmanaged risk" in any sense this gate is meant to guard against, so it is not evidence of
                // anything dangerous -- skip it, same dust floor either mechanism would need anyway.
                const decimal DustNotionalUsd = 1.00m;
                decimal notionalUsd = Math.Abs(p.PositionAmt) * (p.MarkPrice > 0m ? p.MarkPrice : p.EntryPrice);
                if (notionalUsd < DustNotionalUsd)
                    continue;

                unattributable = true;
                bool firstSighting;
                lock (unattributablePositionsJournalled)
                {
                    firstSighting = unattributablePositionsJournalled.Add(sym);
                }
                if (!firstSighting)
                    continue;

                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(runtimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = sym,
                        Side = p.PositionAmt > 0m ? "LONG" : "SHORT",
                        ClientOrderId = string.Empty,   // a position has none -- that is the entire problem
                        PlacedMs = 0L,
                        ResolvedMs = nowMs,
                        Outcome = "UNATTRIBUTABLE_POSITION",
                        FillPrice = p.EntryPrice,
                        NotionalUsd = Math.Abs(p.PositionAmt) * (p.MarkPrice > 0m ? p.MarkPrice : p.EntryPrice),
                        AgeSec = 0.0
                    });
                }
                catch { /* telemetry must never break the trading path */ }
            }
            return unattributable;
        }

        private void ExecuteEdgeLibraryOrders(
            CanonicalPaths paths,
            ITradingGateway client,
            IMarketDataSource mainnetReadOnlyClient,
            ExecutionSessionState session,
            Apex.Domains.DecisionKernel.EdgeLibrary lib,
            Dictionary<string, decimal> fundingRates,
            List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition> sized,
            EdgeLibraryDecisionState state,
            decimal realEquityUsd,
            RoutingProfile routing = null,
            TelegramBotProfile botProfile = null,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend = null)
        {
            if (paths == null || client == null || mainnetReadOnlyClient == null || lib == null || state == null)
            {
                // The last bare return in this path, and it is bare for a reason: `state` is one of
                // the things that may be null, so there is not always anywhere to write. When there
                // IS, say so -- a null collaborator here means the cycle was wired wrong and every
                // open position went unmanaged, which is exactly the failure the mark-price branch
                // below was found hiding.
                if (state != null) state.Blocker = "MONEY_PATH_COLLABORATOR_NULL";
                return;
            }

            // Hard mode gate: only ever place orders when the active mode is mainnet_paper (the
            // simulated exchange -- repository guidelines "Paper Trading on Mainnet"). This mirrors
            // UnifiedExchangeClient's own private IsPaperTrading() check so this path stays
            // completely inert (no order calls at all) on testnet or real mainnet.
            string activeMode;
            try { activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null); }
            catch { activeMode = null; }
            bool paperMode = string.Equals(activeMode, "mainnet_paper", StringComparison.OrdinalIgnoreCase);
            bool realMoneyMode = string.Equals(activeMode, "mainnet", StringComparison.OrdinalIgnoreCase);
            if (!paperMode && !realMoneyMode)
            {
                state.ExecutionMode = "OBSERVE_ONLY_NOT_PAPER_MODE";
                return;
            }
            bool mainnetNotArmed = false;
            if (realMoneyMode)
            {
                // MAINNET BURN-IN (added 2026-07-21; exit-safety fix): removing the arming file halts
                // ALL new real-money entries immediately, while continuing to execute catastrophe stops,
                // hold-expiry closes, and pending-order resolution for any already-open positions.
                string armBlocker;
                if (!IsMainnetBurnInArmed(paths, out armBlocker))
                {
                    mainnetNotArmed = true;
                    state.ExecutionMode = "OBSERVE_ONLY_MAINNET_NOT_ARMED";
                    state.Blocker = armBlocker;
                }
            }
            if (!mainnetNotArmed)
                state.ExecutionMode = paperMode ? "MAINNET_PAPER_LIVE_SIMULATED_ORDERS" : "MAINNET_BURN_IN_REAL_MONEY";

            Dictionary<string, decimal> marks;
            try { marks = mainnetReadOnlyClient.GetAllMarkPrices(); }
            catch { marks = null; }
            if (marks == null || marks.Count == 0)
            {
                // A MARK-PRICE OUTAGE IS NOT ALLOWED TO BE SILENT (2026-08-20).
                //
                // This branch returned bare. Every line above it had already run, including the one
                // setting ExecutionMode to MAINNET_BURN_IN_REAL_MONEY -- so from outside, a cycle that
                // managed nothing at all was indistinguishable from a normal armed cycle. No stop
                // checks, no hold-expiry exits, no pending-entry resolution, and nothing said so.
                //
                // This is the same shape as the 2026-07-28 incident: GetAllFundingRates failed, the
                // branch returned, and 21 real positions ran for hours with no stop-loss and no
                // hold-expiry monitoring. That was fixed for FUNDING by routing the exit pass around
                // it. The identical hazard on MARKS survived one branch away, because unlike funding
                // there is nothing sensible to do without marks -- a stop cannot be evaluated against
                // a price that was not fetched. Returning is correct. Returning QUIETLY is not.
                //
                // Telemetry only: it still returns, and it still manages nothing. What changes is that
                // the decision state now says so, so an operator and every downstream reader can tell
                // "no positions needed managing" from "the price feed was down and this cycle was
                // blind". Found by a test that seeded a book and got an empty one back.
                state.Blocker = "NO_MARK_PRICES_EXIT_MANAGEMENT_SKIPPED";
                return;
            }

            string statePath = Path.Combine(paths.RuntimeLiveRoot, EdgeLibraryExecutionLedgerFile);
            var st = Apex.Domains.DecisionKernel.EdgeLedger.Load(statePath, 10000m);

            // REFUSE TO TRADE ON A BOOK WE COULD NOT READ (2026-08-07).
            //
            // Load() returns an empty state both for a ledger that does not exist and -- before this
            // -- for one that could not be read. Those must not be treated alike. The capital0IfNew
            // above is 10000m, so an unreadable ledger would have said: no open positions, on a
            // $10,000 account. This engine would then have sized entries at 6% of $10,000 (~$600)
            // against the ~$17 the real $283 account should place, while twelve genuinely open
            // positions went unmanaged because nothing on this side believed they existed.
            //
            // Skipping the cycle is the conservative action and a deliberate trade-off: it also means
            // exits are not processed this cycle. That is correct -- we cannot manage positions we
            // cannot enumerate, and acting on a fabricated empty book is strictly worse than acting a
            // cycle later. Read failures here are expected to be transient (a sharing violation while
            // APEX-Backup copies runtime/), so the next cycle normally recovers on its own. A
            // PERSISTENT failure surfaces through the Blocker and through the daily check rather than
            // being silently ridden out.
            if (st != null && st.LoadFailed)
            {
                state.Blocker = "EDGE_LEDGER_UNREADABLE";
                state.ExecutionMode = "HALTED_LEDGER_UNREADABLE";
                return;
            }
            if (mainnetNotArmed && (st == null || (st.Open.Count == 0 && st.Pending.Count == 0)))
                return;

            long nowMs = UnifiedExchangeClient.CurrentTimeMs;
            PublishEdgeLibraryOwnedSymbols(st);

            // 0. STARTUP RECONCILIATION (once per process, before anything else reads st.Pending).
            // Sweeps EdgeLibrary entry orders that are LIVE on the exchange but have no journalled
            // intent in this ledger. With write-ahead in place (step 3 below) the normal crash path no
            // longer produces these: the intent reaches disk BEFORE the order can exist, so recovery is
            // "intent present, orderId unknown -> resolve by clientOrderId" (step 2). What remains here
            // is the residual case where the ledger itself was lost or never written -- a deploy wipe of
            // runtime/live, a failed ledger write, a rolled-back file. Such an order is UNMANAGEABLE:
            // nothing on disk records its stop distance or hold horizon, so nothing will ever close it.
            // Reconstructing those parameters from config defaults would be fabricating trade terms the
            // system never actually chose, so the honest action is to cancel it, not to adopt it.
            if (!edgeLibraryOrphanSweepDone)
            {
                // Only latch "done" on a CONFIRMED successful exchange query -- a transient failure must
                // retry next cycle, not silently give up on orphan cancellation forever (see method doc).
                if (CancelUnmanageableEdgeLibraryEntryOrphans(client, st, paths.RuntimeLiveRoot, nowMs))
                    edgeLibraryOrphanSweepDone = true;
            }

            // The legacy horizon path currently holds at most one symbol at a time
            // (session.OwnerSymbol). Never let this path trade the same symbol concurrently --
            // both would otherwise contend for the SAME UnifiedExchangeClient simulated position
            // record, corrupting each other's fill/PnL bookkeeping.
            string legacyOwnedSymbol = session != null ? FastLoopOrchestrator.SafeText(session.OwnerSymbol, string.Empty) : string.Empty;

            // 0b. STARTUP POSITION RECONCILIATION (real money, once per process). Re-adopt real exchange
            // positions the ledger lost to a wipe/restart so they are managed, not orphaned. See method doc.
            if (realMoneyMode && !edgeLibraryPositionsReconciled)
            {
                // Only latch "done" on a CONFIRMED successful exchange query -- see the method doc for why a
                // transient query failure must retry next cycle instead of silently giving up forever.
                if (AdoptRealPositionsIntoLedger(client, st, statePath, paths.RuntimeLiveRoot, legacyOwnedSymbol, nowMs))
                    edgeLibraryPositionsReconciled = true;
            }

            // 1. Accrue real per-tick funding carry; close matured/stopped positions with a REAL
            // opposite-side simulated market order (reduceOnly) so the exchange's own simulated
            // position/PnL bookkeeping (UnifiedExchangeClient.simPositions) reflects the exit too.
            for (int i = st.Open.Count - 1; i >= 0; i--)
            {
                var p = st.Open[i];
                decimal currentRate;
                if (fundingRates != null && fundingRates.TryGetValue(p.Symbol, out currentRate))
                    Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, currentRate, nowMs);

                decimal px;
                if (!marks.TryGetValue(p.Symbol, out px) || px <= 0m)
                    continue;

                // Track this position's Maximum Favorable Excursion every cycle (before any exit decision
                // below), even while an exit is already pending, so the peak used by the trailing-MFE check
                // in section B never misses a cycle. No-op unless this position opted in
                // (TrailingMfeTriggerBps>0) -- see EdgeLedger.UpdateMfe.
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(p, px);

                // EXIT CONFIRMATION (fixed 2026-07-23, found by real mainnet). Previously this booked a
                // "closed" trade the instant it ATTEMPTED a maker exit, whether or not the reduce-only
                // order actually filled -- fine for the paper simulator (exits fill instantly) but on real
                // money the maker exit rests unfilled or is rejected, leaving the position OPEN on the
                // exchange while this ledger recorded it closed: a real, unmanaged position with a fictional
                // realized PnL. Now a position stays managed (in st.Open) until its exit CONFIRMS filled,
                // exactly mirroring the entry write-ahead below.

                // A. Resolve a pending exit before deciding anything else.
                if (p.ExitPending)
                {
                    BinanceOrderResult xord;
                    try
                    {
                        xord = p.ExitOrderId > 0L
                            ? client.QueryOrder(p.Symbol, p.ExitOrderId)
                            : client.QueryOrderByClientOrderId(p.Symbol, p.ExitClientOrderId);
                    }
                    catch { xord = null; }

                    if (xord != null && string.Equals(xord.Status, "FILLED", StringComparison.OrdinalIgnoreCase))
                    {
                        // CONFIRMED close -- book PnL at the REAL exit fill price, not a mark-price guess.
                        decimal exitPx = xord.Price > 0m ? xord.Price : px;
                        long exitMs = xord.UpdateTimeMs > 0L ? xord.UpdateTimeMs : nowMs;
                        // Book the ACTUAL fill, not the modelled stop width. exitPx here is
                        // xord.Price off the confirmed exit order -- a real measurement that the old
                        // call discarded, which is why the ledger drifted ~12.7 bps per trade above
                        // the exchange balance. See EdgeLedger.RealizedUsdAtFill.
                        decimal executionCostBps = EdgeLibraryExecutionCostBpsFor(p.Symbol, p.ExitStopped);
                        decimal pnl = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsdAtFill(p, exitPx, nowMs, executionCostBps);
                        st.Realized += pnl;
                        st.ClosedCount++;
                        string confirmedCloseReason = !string.IsNullOrEmpty(p.ExitReason) ? p.ExitReason : (p.ExitStopped ? "stop" : "hold-expiry");
                        // ANTI-WHIPSAW COOLDOWN (2026-08-01): record only STOP closes -- see
                        // EdgeLedgerState.RecentStops doc comment for why (re-entering after a clean
                        // hold-expiry/trailing-mfe close is not the pattern this defends against).
                        if (string.Equals(confirmedCloseReason, "stop", StringComparison.OrdinalIgnoreCase))
                            Apex.Domains.DecisionKernel.EdgeLedger.RecordStop(st, p.Symbol, exitMs);
                        try
                        {
                            decimal exitRate = 0m;
                            if (fundingRates != null) fundingRates.TryGetValue(p.Symbol, out exitRate);
                            Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.ClosedTrade
                            {
                                Symbol = p.Symbol, Side = p.Side, EntryMs = p.EntryMs, EntryPrice = p.EntryPrice,
                                EntryRate = p.EntryRate, ExitMs = exitMs, ExitPrice = exitPx, ExitRate = exitRate,
                                Notional = p.Notional, RealizedPnl = pnl,
                                CloseReason = confirmedCloseReason,
                                HoldActualSec = (double)(exitMs - p.EntryMs) / 1000.0,
                                MaxAdverseBps = p.MaxAdverseBps, MaxFavorableBps = p.MaxFavorableBps,
                                EdgeName = p.EdgeName, HoldIntervals = p.HoldIntervals, StopBps = p.StopBps,
                                // Record the carry that was actually BOOKED, not the raw tick field (2026-08-13).
                                // RealizedUsdAtFill above uses EffectiveAccruedCarryBps, which falls back to the
                                // EntryRate extrapolation for a position that was never ticked -- but this record
                                // stored the raw p.AccruedCarryBps, which is 0 in exactly that case. The result:
                                // 127 closed trades held longer than a funding interval show accruedCarryBps=0 in
                                // the ledger while their PnL had carry in it, so the field cannot be used to answer
                                // "what did carry cost this trade" -- the question it exists for. Telemetry only:
                                // nothing on the trading path reads ClosedTrade.AccruedCarryBps (verified by
                                // call-graph: written here and at the two eviction sites, serialized in
                                // EdgeLedger.AppendClosedTrade, read back only by the ledger reader).
                                AccruedCarryBps = Apex.Domains.DecisionKernel.EdgeLedger.EffectiveAccruedCarryBps(p, nowMs)
                            });
                        }
                        catch { /* trade-log telemetry must never break the trading path */ }
                        // TELEGRAM TRADE ALERT (2026-07-30): see the matching SendTradeOpen comment above --
                        // sessionId MUST equal the EntryClientOrderId passed to that SendTradeOpen call or
                        // TelegramSendService suppresses this as an orphan close. A position opened before
                        // this fix has an empty EntryClientOrderId, which safely fails to match anything (no
                        // send) rather than misattributing a close to the wrong open.
                        if (telegramSend != null && botProfile != null && !string.IsNullOrEmpty(p.EntryClientOrderId))
                        {
                            try
                            {
                                string exitOrderSide = string.Equals(p.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
                                string closeReasonForAlert = !string.IsNullOrEmpty(p.ExitReason) ? p.ExitReason : (p.ExitStopped ? "stop" : "hold-expiry");
                                decimal pnlPctForAlert = p.Notional > 0m ? (pnl / p.Notional) * 100m : 0m;
                                decimal feeUsd = p.Notional * executionCostBps / 10000m;
                                string holdDurationStr = ((exitMs - p.EntryMs) / 3600000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "h";
                                telegramSend.SendTradeClose(paths, routing, botProfile, p.Symbol, exitOrderSide,
                                    p.EntryPrice, exitPx, pnlPctForAlert, pnl, closeReasonForAlert, p.EntryClientOrderId,
                                    new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(p.EntryMs).ToString("O"),
                                    new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(exitMs).ToString("O"),
                                    holdDurationStr, p.MaxFavorableBps, null, null, "mainnet",
                                    slippage: 0m, fee: feeUsd, mfe: p.MaxFavorableBps, mae: 0m, proofVerdict: null);
                            }
                            catch { /* Telegram delivery must never break the trading path */ }
                        }
                        st.Open.RemoveAt(i);
                        st.LastUpdateMs = nowMs;
                        Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                        continue;
                    }

                    bool exitDead = xord != null && (
                        string.Equals(xord.Status, "CANCELED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(xord.Status, "REJECTED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(xord.Status, "EXPIRED", StringComparison.OrdinalIgnoreCase));
                    bool exitStale = nowMs - p.ExitPlacedMs > ExitRepriceAgeMs;
                    if (exitDead || exitStale)
                    {
                        // Exit never filled -- cancel any resting remnant and clear the flag so a fresh exit
                        // is placed below (closer to market). The position stays managed the whole time.
                        if (exitStale && p.ExitOrderId > 0L)
                        {
                            try { client.CancelOrder(p.Symbol, p.ExitOrderId); } catch { }
                        }
                        // SMARTER MAKER (2026-07-30): every stale/dead reprice escalates the aggression used
                        // when this exit is re-placed below, converging toward the spread on repeated
                        // misses instead of retrying at the same passive price forever. See
                        // ExitRepriceEscalationStep and the exitLimitPrice computation in section B.
                        p.ExitRepriceCount++;
                        p.ExitPending = false;
                        p.ExitClientOrderId = null;
                        p.ExitOrderId = 0L;
                        st.LastUpdateMs = nowMs;
                        Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                        // fall through to re-place a fresh exit this cycle
                    }
                    else
                    {
                        // Still resting (NEW) and within the reprice window -- keep waiting; do NOT book.
                        continue;
                    }
                }

                // B. Decide whether to place an exit (only if not already pending one).
                bool stopped, trailingExit;
                if (!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(p, px, nowMs, out stopped, out trailingExit))
                    continue;
                // Recorded now (persisted below with the rest of this cycle's Save) so section A reads back
                // the SAME reason a later cycle confirms the fill -- mirrors how ExitStopped is set here and
                // consumed there.
                p.ExitReason = stopped ? "stop" : (trailingExit ? "trailing-mfe" : "hold-expiry");

                decimal exitQty = p.EntryPrice > 0m ? p.Notional / p.EntryPrice : 0m;
                if (exitQty <= 0m)
                {
                    // DEGENERATE-NOTIONAL EVICTION (2026-07-30, found live: ACEUSDT permanently stuck at
                    // notional=0.00, occupying 1 of 30 portfolio slots forever). Root cause: Save() used to
                    // format Notional with :F2, so a genuinely tiny position (a dust remainder ADOPTED_ON_
                    // RECONCILE from a pre-existing exchange balance, not opened by EdgeLibrary itself, real
                    // notional a fraction of a cent) got permanently rounded to an exact 0m on its first
                    // save/load round trip -- after that, exitQty is always 0 and this branch always hit
                    // `continue`, so ShouldClose kept deciding "close" forever while a real order for it
                    // could never even be attempted. Fixed the root cause below (Notional no longer loses
                    // precision on save), but a position already corrupted to exactly 0.00 in a live ledger
                    // needs an explicit way out: there is no valid qty to place a reduce-only order for
                    // (Binance would reject anything at or near true zero on LOT_SIZE/MIN_NOTIONAL anyway),
                    // so continuing to hold it "open" and re-deciding to close it every cycle forever serves
                    // no purpose except wasting a MaxConcurrent slot. Evict it from the managed ledger with
                    // an honest (not fabricated) zero PnL -- the real economic value here is sub-cent and,
                    // for a position this degenerate, unrecoverable from what the ledger retained.
                    try
                    {
                        Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.ClosedTrade
                        {
                            Symbol = p.Symbol, Side = p.Side, EntryMs = p.EntryMs, EntryPrice = p.EntryPrice,
                            EntryRate = p.EntryRate, ExitMs = nowMs, ExitPrice = px, ExitRate = 0m,
                            Notional = p.Notional, RealizedPnl = 0m, CloseReason = "degenerate-notional-evicted",
                            HoldActualSec = (double)(nowMs - p.EntryMs) / 1000.0,
                            MaxAdverseBps = p.MaxAdverseBps, MaxFavorableBps = p.MaxFavorableBps,
                            EdgeName = p.EdgeName, HoldIntervals = p.HoldIntervals, StopBps = p.StopBps, AccruedCarryBps = p.AccruedCarryBps
                        });
                    }
                    catch { /* trade-log telemetry must never break the trading path */ }
                    st.Open.RemoveAt(i);
                    st.LastUpdateMs = nowMs;
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                    continue;
                }

                string exitSide = string.Equals(p.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "BUY" : "SELL";
                string exitClientOrderId = BuildElClientOrderId("EL_EXIT_", p.Symbol, nowMs);
                // Post-only LIMIT GTX reduce-only exit -- must stay maker per the runtime execution law.
                // Aggression escalates with ExitRepriceCount (see the SMARTER MAKER note near
                // ExitRepriceEscalationStep above): 0 on first placement (identical to pre-2026-07-30
                // behavior), then a step closer to the spread each time a prior attempt went stale.
                decimal exitAggressionPct = Apex.Domains.DecisionKernel.ExecutionParams.GetElEntryAggressionPct()
                    + p.ExitRepriceCount * ExitRepriceEscalationStep;
                decimal exitLimitPrice = px;
                BinanceBookTickerResult exitBt = null;
                try
                {
                    exitBt = client.GetBookTicker(p.Symbol);
                    if (exitBt != null && exitBt.BidPrice > 0m && exitBt.AskPrice > 0m)
                        exitLimitPrice = AggressiveMakerPrice(exitSide, exitBt.BidPrice, exitBt.AskPrice, px, exitAggressionPct);
                }
                catch { /* keep mark-price fallback */ }

                // STOP-EXIT TAKER FALLBACK (2026-08-04) -- see StopExitTakerFallbackPolicy.cs for the full
                // rationale and guard conditions. Only ever considered for a CONFIRMED stop (`stopped`,
                // the exact bool ShouldClose returned this cycle -- never hold-expiry/trailing-mfe) that
                // has already gone through at least 2 stale maker reprice cycles (~4 real minutes of
                // patient maker attempts) with a sane live spread. Deliberately kept out of
                // FastLoopOrchestrator*.cs's own market-order call -- routed through the dedicated policy
                // class so the existing "zero PlaceMarketOrder ( calls in this file" test stays meaningful.
                bool useTakerFallback = realMoneyMode && exitBt != null
                    && StopExitTakerFallbackPolicy.ShouldEscalateToTaker(stopped, p.ExitRepriceCount, exitBt.BidPrice, exitBt.AskPrice);

                // EXCHANGE-FILTER ROUNDING (added 2026-07-24, same class of bug as the entry-side fix earlier
                // tonight -- found by inspection, not yet observed live, but the code shape is identical: an
                // unrounded qty/price reaching PlaceLimitMakerOrder gets rejected on precision (-1111/-4014).
                // On the EXIT path this is more dangerous than on entry: an entry that fails to place just
                // never opens, but an exit that fails to place on every retry (the reprice loop above re-runs
                // this same unrounded computation each cycle) would leave a REAL position that hit its stop
                // or hold-expiry stuck open forever with no working exit. reduceOnly means rounding qty UP
                // slightly can never overshoot the real position size (the exchange caps a reduce-only order
                // at the actual position), so CeilToStep is safe here exactly as it is for entries.
                if (realMoneyMode)
                {
                    BinanceLotSizeFilter exitLot = null;
                    try { exitLot = mainnetReadOnlyClient.GetLotSizeFilter(p.Symbol); } catch { exitLot = null; }
                    if (exitLot != null && exitLot.Found && exitLot.StepSize > 0m)
                    {
                        exitQty = FastLoopOrchestrator.CeilToStep(exitQty, exitLot.StepSize);
                        if (exitLot.MinQty > 0m && exitQty < exitLot.MinQty)
                            exitQty = FastLoopOrchestrator.CeilToStep(exitLot.MinQty, exitLot.StepSize);
                        if (exitLot.TickSize > 0m)
                        {
                            // Same post-only safety clamp the entry path uses (see
                            // ClampMakerPriceForPostOnly): the maker EXIT races the book identically, and a
                            // -5022 rejection here is strictly worse than on entry -- a rejected entry just
                            // never opens, a rejected exit leaves a stopped position running.
                            if (exitBt != null)
                                exitLimitPrice = ClampMakerPriceForPostOnly(exitSide, exitBt.BidPrice, exitBt.AskPrice,
                                    exitLot.TickSize, exitLimitPrice, Apex.Domains.DecisionKernel.ExecutionParams.GetElMakerSafetyTicks());
                            exitLimitPrice = string.Equals(exitSide, "SELL", StringComparison.OrdinalIgnoreCase)
                                ? Math.Ceiling(exitLimitPrice / exitLot.TickSize) * exitLot.TickSize
                                : Math.Floor(exitLimitPrice / exitLot.TickSize) * exitLot.TickSize;
                        }
                    }
                }

                BinanceOrderResult exitPlacement;
                string exitPlaceException = null;
                if (useTakerFallback)
                {
                    try { exitPlacement = StopExitTakerFallbackPolicy.ExecuteTakerFallback(client, p.Symbol, exitSide, exitQty, exitClientOrderId); }
                    catch (Exception tex) { exitPlacement = null; exitPlaceException = tex.Message; }
                }
                else
                {
                    try { exitPlacement = client.PlaceLimitMakerOrder(p.Symbol, exitSide, exitQty, exitLimitPrice, exitClientOrderId, true); }
                    catch (Exception mex) { exitPlacement = null; exitPlaceException = mex.Message; }
                }
                // EXIT-PLACEMENT OBSERVABILITY (2026-08-04, found live: 5 real positions -- TLMUSDT/
                // ACEUSDT/ZILUSDT/KORUUSDT/CFXUSDT -- silently stuck repricing an exit that never once
                // succeeded, for anywhere from 25 to 74+ hours, with ZERO telemetry explaining why (unlike
                // the entry path, which has always logged PLACE_FAILED with the exchange's real rejection
                // reason). Log every exit attempt's outcome, success or failure, so a stuck exit is
                // diagnosable on the NEXT cycle instead of invisible for days.
                try
                {
                    bool exitOk = exitPlacement != null && exitPlacement.Success && exitPlacement.OrderId > 0L;
                    string exitOutcome = useTakerFallback
                        ? (exitOk ? "STOP_EXIT_TAKER_FALLBACK_PLACED" : "STOP_EXIT_TAKER_FALLBACK_FAILED")
                        : (exitOk ? "EXIT_PLACED" : "EXIT_PLACE_FAILED");
                    if (!exitOk)
                    {
                        string exitErrDetail = exitPlaceException != null
                            ? "EXCEPTION:" + exitPlaceException
                            : (exitPlacement == null ? "NULL_RESULT"
                                : (FastLoopOrchestrator.SafeText(exitPlacement.ErrorClass, string.Empty) + ":" + FastLoopOrchestrator.SafeText(exitPlacement.Error, "unconfirmed")));
                        // CONTINUOUS PHANTOM DETECTION (2026-08-04). -2022 "ReduceOnly Order is rejected"
                        // is the exchange stating plainly that there is nothing left to reduce -- i.e. this
                        // ledger position no longer exists on the account. The startup reconciliation pass
                        // already knows how to verify and evict such positions, but it latches "done" once
                        // per process, so a phantom formed AFTER it ran (observed live the same day this
                        // shipped: ZILUSDT, 73 rejected exits in 6h) would spin until the next restart.
                        // Rather than duplicate the eviction logic or query positions every cycle, just
                        // un-latch the reconciliation so it re-runs next cycle -- one query, on the error
                        // path only, reusing the exact code path already proven on the first 6 phantoms.
                        if (exitErrDetail.IndexOf("-2022", StringComparison.OrdinalIgnoreCase) >= 0
                            || exitErrDetail.IndexOf("ReduceOnly Order is rejected", StringComparison.OrdinalIgnoreCase) >= 0)
                            edgeLibraryPositionsReconciled = false;
                        Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                        {
                            Symbol = p.Symbol, Side = exitSide, ClientOrderId = exitClientOrderId,
                            PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = exitOutcome,
                            FillPrice = exitLimitPrice, NotionalUsd = exitQty * exitLimitPrice, AgeSec = 0.0,
                            Detail = "repriceCount=" + p.ExitRepriceCount + " qty=" + exitQty + " " + exitErrDetail
                        });
                    }
                    else if (useTakerFallback)
                    {
                        Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                        {
                            Symbol = p.Symbol, Side = exitSide, ClientOrderId = exitClientOrderId,
                            PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = exitOutcome,
                            FillPrice = exitLimitPrice, NotionalUsd = exitQty * exitLimitPrice, AgeSec = 0.0,
                            Detail = "repriceCount=" + p.ExitRepriceCount
                        });
                    }
                }
                catch { /* telemetry must never break the trading path */ }

                // Mark the position exit-pending and PERSIST -- but do NOT book the close. It is booked only
                // when section A above confirms the exit FILLED. If the placement response was lost, the
                // orderId stays 0 and section A resolves by clientOrderId, exactly like the entry path.
                p.ExitPending = true;
                p.ExitClientOrderId = exitClientOrderId;
                p.ExitOrderId = (exitPlacement != null && exitPlacement.Success) ? exitPlacement.OrderId : 0L;
                p.ExitPlacedMs = nowMs;
                p.ExitStopped = stopped;
                // Latch it the first time a stop places an exit, so a later cycle cannot decide the stop
                // never happened. Set here rather than inside ShouldClose because ShouldClose is a
                // predicate several tools call for inspection; the latch is a consequence of ACTING on it.
                if (stopped) p.StopLatched = true;
                st.LastUpdateMs = nowMs;
                Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
            }

            // 2. Resolve entry orders PLACED on a prior cycle (tracked in st.Pending, never in st.Open
            // until this step confirms them). This is the root fix for the "records a position the
            // instant an order is accepted" bug (repository guidelines, "Fixed 2026-07-19"): PlaceLimitMakerOrder's
            // return value only ever proves the exchange ACCEPTED the order (Success=true, Status="NEW")
            // -- never that it filled. A position is only ever promoted into st.Open (PnL-bearing paper
            // track history) once QueryOrder -- which internally calls UnifiedExchangeClient's own honest
            // fill-simulation, UpdateSimulatedOrders() -- reports the order genuinely FILLED.
            for (int i = st.Pending.Count - 1; i >= 0; i--)
            {
                var pe = st.Pending[i];
                BinanceOrderResult ord;
                // OrderId <= 0 means this is a WRITE-AHEAD intent whose placement response was never
                // observed (crash, timeout, or a rejection -- from here they are indistinguishable). The
                // exchange-assigned orderId is unknown by construction, so the only handle that exists is
                // the clientOrderId chosen before the send. That is exactly what makes the write-ahead
                // journal recoverable rather than decorative.
                try
                {
                    ord = pe.OrderId > 0L
                        ? client.QueryOrder(pe.Symbol, pe.OrderId)
                        : client.QueryOrderByClientOrderId(pe.Symbol, pe.ClientOrderId);
                }
                catch { ord = null; }

                if (pe.OrderId <= 0L)
                {
                    if (ord != null && ord.Success && ord.OrderId > 0L)
                    {
                        // The order DOES exist: the send reached the exchange even though this process
                        // never saw the response. Bind the real orderId into the journal and let the
                        // normal status handling below resolve it like any other pending entry.
                        pe.OrderId = ord.OrderId;
                        st.LastUpdateMs = nowMs;
                        Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                    }
                    else if (nowMs - pe.PlacedMs > WriteAheadUnconfirmedGraceMs)
                    {
                        // Still not findable well past any plausible exchange-side indexing delay: the
                        // order never came into existence (rejected, or the send never left). Drop the
                        // intent so the symbol is released. Deliberately NOT dropped on the first miss --
                        // a single failed query must never be read as "no order exists", which is the
                        // error that would leave a real order resting with no journal entry.
                        st.Pending.RemoveAt(i);
                        st.LastUpdateMs = nowMs;
                        Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                        continue;
                    }
                    else
                    {
                        // Unresolved but still inside the grace window: keep the intent on disk and try
                        // again next cycle. Must NOT fall through to the handling below, whose "no record
                        // of this order" branch drops immediately -- that is correct for an order this
                        // process is known to have placed, and wrong for one whose existence is still
                        // undetermined.
                        continue;
                    }
                }

                if (ord == null)
                {
                    // The simulator has no record of this order at all (e.g. simulated_exchange.json was
                    // reset by a process restart before this entry ever resolved -- see repository guidelines
                    // "retention prune was deleting simulated_exchange.json every cycle"). There is no
                    // honest way to know whether it filled before the reset, so drop it rather than
                    // fabricate a position from nothing.
                    st.Pending.RemoveAt(i);
                    continue;
                }

                if (string.Equals(ord.Status, "FILLED", StringComparison.OrdinalIgnoreCase))
                {
                    // UpdateSimulatedOrders overwrites Price in place with the realized (slipped) fill
                    // price at the moment it flips an order to FILLED -- this is a REAL fill price, never
                    // the originally-requested limit price. UpdateTimeMs is the real fill time (when the
                    // simulator actually matched the order), which is a more honest EntryMs than the
                    // placement time recorded in PlacedMs.
                    decimal rate = 0m;
                    if (fundingRates != null)
                        fundingRates.TryGetValue(pe.Symbol, out rate);
                    st.Open.Add(new Apex.Domains.DecisionKernel.EdgePosition
                    {
                        Symbol = pe.Symbol,
                        Side = pe.Side,
                        EntryMs = ord.UpdateTimeMs > 0L ? ord.UpdateTimeMs : nowMs,
                        EntryPrice = ord.Price > 0m ? ord.Price : 0m,
                        EntryRate = rate,
                        Notional = pe.NotionalUsd,
                        StopBps = pe.StopBps,
                        HoldIntervals = pe.HoldIntervals,
                        TrailingMfeTriggerBps = pe.TrailingMfeTriggerBps,
                        TrailingMfeGivebackPct = pe.TrailingMfeGivebackPct,
                        EntryClientOrderId = pe.ClientOrderId,
                        EdgeName = pe.EdgeName
                    });
                    // TELEGRAM TRADE ALERT (2026-07-30): SendTradeOpen/SendTradeClose previously were ONLY
                    // called by the retired legacy horizon system -- EdgeLibrary (the sole real trading path
                    // since 2026-07-21) never triggered a single Telegram trade alert despite 50+ real
                    // fills. The message renderer already has a clean EdgeLibrary fallback path (renders
                    // "Route: EdgeLibrary..." when the legacy-only fields are left at their defaults), so
                    // this passes only real data + defaults, not fabricated legacy-microstructure numbers.
                    // sessionId = pe.ClientOrderId is the SAME id persisted as EntryClientOrderId above, so
                    // the later SendTradeClose for this exact position is not suppressed as an orphan.
                    if (telegramSend != null && botProfile != null)
                    {
                        try
                        {
                            string entryOrderSide = string.Equals(pe.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY";
                            telegramSend.SendTradeOpen(paths, routing, botProfile, pe.Symbol, entryOrderSide,
                                ord.Price > 0m ? ord.Price : 0m, Math.Abs(ord.ExecutedQty) > 0m ? Math.Abs(ord.ExecutedQty) : (pe.NotionalUsd / Math.Max(ord.Price, 0.00000001m)),
                                pe.NotionalUsd, 0.0, 0.0, "EdgeLibrary funding-harvest entry", "mainnet", pe.ClientOrderId);
                        }
                        catch { /* Telegram delivery must never break the trading path */ }
                    }
                    long fillMs = ord.UpdateTimeMs > 0L ? ord.UpdateTimeMs : nowMs;
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = pe.Symbol, Side = pe.Side, ClientOrderId = pe.ClientOrderId, PlacedMs = pe.PlacedMs,
                        ResolvedMs = fillMs, Outcome = "FILLED", FillPrice = ord.Price > 0m ? ord.Price : 0m,
                        NotionalUsd = pe.NotionalUsd, AgeSec = (double)(fillMs - pe.PlacedMs) / 1000.0
                    });
                    st.Pending.RemoveAt(i);
                    continue;
                }

                if (string.Equals(ord.Status, "CANCELED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ord.Status, "REJECTED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ord.Status, "EXPIRED", StringComparison.OrdinalIgnoreCase))
                {
                    // Never filled -- most commonly cancelled by the TTL reconciliation sweep once the
                    // 300s EL patience elapses without the market ever trading through the resting maker
                    // price. This was never a real position: no PnL, no ledger entry, nothing accrues.
                    // Record the outcome so fill rate has an honest denominator (see AppendFillEvent).
                    long cancelMs = ord.UpdateTimeMs > 0L ? ord.UpdateTimeMs : nowMs;
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                    {
                        Symbol = pe.Symbol, Side = pe.Side, ClientOrderId = pe.ClientOrderId, PlacedMs = pe.PlacedMs,
                        ResolvedMs = cancelMs, Outcome = (ord.Status ?? "CANCELED").ToUpperInvariant(), FillPrice = 0m,
                        NotionalUsd = pe.NotionalUsd, AgeSec = (double)(cancelMs - pe.PlacedMs) / 1000.0
                    });
                    st.Pending.RemoveAt(i);
                    continue;
                }

                // Still NEW (or, in principle, PARTIALLY_FILLED -- UpdateSimulatedOrders never actually
                // produces that status today; a touched order goes straight to FILLED with ExecutedQty
                // == OrigQty in one step, so this is a forward-compatible safety net, not a live
                // scenario). Keep waiting for a subsequent cycle to resolve it, unless it has sat
                // unresolved far longer than the TTL reconciliation sweep should ever allow (~25-65s) --
                // PendingEntryMaxAgeMs is a generous backstop in case that sweep is ever not running.
                if (nowMs - pe.PlacedMs > PendingEntryMaxAgeMs)
                {
                    st.Pending.RemoveAt(i);
                }
            }

            // 3. Open new positions for sized decisions not already held by this ledger (open or
            // pending) or the legacy single-slot session.
            var held = new HashSet<string>(st.Open.Select(o => o.Symbol), StringComparer.OrdinalIgnoreCase);
            held.UnionWith(st.Pending.Select(pe => pe.Symbol));
            decimal openNotional = st.Open.Sum(o => o.Notional) + st.Pending.Sum(pe => pe.NotionalUsd);
            // GROSS-EXPOSURE EQUITY SOURCE (fixed 2026-07-30, found live: real mainnet held 33 open
            // positions / $286.65 notional against a $297.51 real account -- 96% gross exposure against
            // a configured 70% cap that never fired). Root cause: st.Equity() computes Capital0 + Realized,
            // and Capital0 is whatever EdgeLedger.Load's capital0IfNew default was on this ledger file's
            // FIRST creation -- 10000m, a paper-trading constant (see the call site) that was never
            // Binance-account-aware and is never revisited once a ledger file exists on disk. On the real
            // mainnet ledger this silently made the 70% gross-exposure gate check against ~$10,000 instead
            // of the real ~$300 account, i.e. an effective ~$7,000 cap that could never bind. Position
            // SIZING was never affected (SizePortfolio already takes the real Binance-sourced equityUsd,
            // computed above in the caller) -- only this specific safety gate was silently checking the
            // wrong number. Use the real, live account equity passed in from the caller instead of the
            // ledger's own (correct-for-ROI%-reporting-elsewhere, wrong-for-this) Capital0-based figure.
            decimal equity = realEquityUsd > 0m ? realEquityUsd : st.Equity(marks, nowMs);

            // 2b. Position-level attribution gate. Deliberately placed AFTER step 1 (accrual, stops,
            // hold-expiry exits) and BEFORE step 3 (new entries): an unexplained position is a reason to
            // stop adding exposure, never a reason to stop managing what is already open.
            bool haltNewEntries = HasUnattributableEdgeLibraryPosition(client, st, legacyOwnedSymbol, paths.RuntimeLiveRoot, nowMs);
            if (haltNewEntries)
                state.ExecutionMode = "HALTED_UNATTRIBUTABLE_POSITION";
            if (mainnetNotArmed)
                haltNewEntries = true;

            // Correlation-aware sizing: load/refresh the cached return series once per cycle (not once
            // per candidate) covering everything currently held plus everything this cycle might enter.
            var corrCfg = lib.CorrelationMonitor;
            Dictionary<string, decimal[]> corrReturns = null;
            if (corrCfg != null && corrCfg.Enabled && sized != null && !haltNewEntries)
            {
                if (_corrReturnsCache == null || nowMs - _corrReturnsCacheAtMs > CorrReturnsCacheRefreshMs)
                {
                    var corrSymbols = new HashSet<string>(held, StringComparer.OrdinalIgnoreCase);
                    foreach (var sp0 in sized)
                        if (sp0 != null && !string.IsNullOrEmpty(sp0.Symbol)) corrSymbols.Add(sp0.Symbol);
                    _corrReturnsCache = Apex.Domains.DecisionKernel.CorrelationMonitor.LoadReturns(
                        Path.Combine(ResolveStorageRoot(paths), "kline_cache"), corrSymbols, corrCfg.KlineInterval, corrCfg.LookbackBars);
                    _corrReturnsCacheAtMs = nowMs;
                }
                corrReturns = _corrReturnsCache;
            }
            var openSymbolsForCorr = corrReturns != null
                ? st.Open.Select(o => o.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : null;

            var runtimeBlacklisted = realMoneyMode ? LoadRuntimeBlacklistedSymbols(paths.RuntimeLiveRoot) : null;
            if (sized != null && !haltNewEntries)
            {
                foreach (var sp in sized)
                {
                    if (sp == null || string.IsNullOrEmpty(sp.Symbol) || held.Contains(sp.Symbol))
                        continue;
                    if (runtimeBlacklisted != null && runtimeBlacklisted.Contains(sp.Symbol))
                    {
                        try
                        {
                            Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                            {
                                Symbol = sp.Symbol, Side = sp.Side, ClientOrderId = "EL_SKIP_" + sp.Symbol,
                                PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "PLACE_SKIPPED_RUNTIME_BLACKLISTED",
                                FillPrice = 0m, NotionalUsd = sp.NotionalUsd, AgeSec = 0.0
                            });
                        }
                        catch { }
                        continue;
                    }
                    // CASH-AND-CARRY HARD BLOCK (2026-08-01): dated_futures_cash_and_carry is a proven
                    // TWO-LEG strategy (short the dated future + hold the spot leg) -- see edge-registry.md
                    // "no spot leg exists anywhere". This entry loop can only ever place the FUTURES leg;
                    // there is no spot execution path in this codebase. Until now that was only true "in
                    // practice" (every real attempt has incidentally failed the exchange lot-size/filter
                    // check for the quarterly BTCUSDT_YYMMDD/ETHUSDT_YYMMDD symbols -- confirmed zero closed
                    // trades for either symbol across the full mainnet history to date), never an EXPLICIT
                    // guarantee -- if that incidental filter ever started succeeding, this would silently
                    // take on a REAL naked directional short with no hedge, which is not the proven edge at
                    // all. Hard-block by edge type so the safety does not depend on an exchange-API quirk.
                    var candidateEdgeDef = lib.Edges != null ? lib.Edges.FirstOrDefault(e => string.Equals(e.Name, sp.EdgeName, StringComparison.OrdinalIgnoreCase)) : null;
                    if (candidateEdgeDef != null && string.Equals(candidateEdgeDef.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrEmpty(legacyOwnedSymbol) && string.Equals(legacyOwnedSymbol, sp.Symbol, StringComparison.OrdinalIgnoreCase))
                        continue;
                    // ANTI-WHIPSAW COOLDOWN (2026-08-01): block re-entry into a symbol that stopped out
                    // recently -- see EdgeLedgerState.RecentStops / PortfolioRiskConfig.AntiWhipsawCooldownHours
                    // doc comments for the live data and backtest proof behind this. `continue` (not
                    // `break`): this candidate specifically is blocked, but later candidates in this same
                    // cycle for OTHER symbols must still be considered.
                    if (lib.Risk != null && lib.Risk.AntiWhipsawCooldownHours > 0m
                        && Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, sp.Symbol, nowMs, (long)(lib.Risk.AntiWhipsawCooldownHours * 3600000m)))
                        continue;
                    // PORTFOLIO CONCURRENCY vs PENDING (fixed 2026-07-30, found live alongside the equity
                    // bug above): this used st.Open.Count alone, which never includes write-ahead PendingEntry
                    // rows (a real entry stays Pending, not Open, until a LATER cycle confirms the exchange
                    // fill -- see the write-ahead comment near where PendingEntry gets appended below). A
                    // single decision cycle proposing many candidates could place all of them as new pending
                    // intents in one pass without this counter ever moving, since it only reads Open. Count
                    // both -- Pending reserves capacity exactly as much as a confirmed Open position does.
                    if (lib.Risk != null && lib.Risk.MaxConcurrent > 0 && (st.Open.Count + st.Pending.Count) >= lib.Risk.MaxConcurrent)
                        break;
                    // PER-EDGE CONCURRENCY (fixed 2026-07-30, found live: funding_harvest_crypto held 24-30
                    // real positions against its own configured MaxConcurrent=20 in edge_library.json, with
                    // nothing enforcing it -- Route()'s per-edge MaxConcurrent check (EdgeLibrary.cs
                    // DecideFundingHarvest etc.) only caps how many NEW candidates it proposes WITHIN one
                    // cycle's local list, never against positions already held from earlier cycles. This is
                    // the live counterpart: count already-held (Open + Pending) positions whose EdgeName
                    // matches this candidate's edge, using the SAME lib.Edges[].MaxConcurrent each edge is
                    // already configured with. A position with no EdgeName (adopted/reconciled, or opened
                    // before this field existed) is deliberately not counted against any specific edge's cap
                    // -- its true origin is unknown, and it already counts toward the portfolio-wide cap
                    // above.
                    var thisEdgeDef = lib.Edges != null ? lib.Edges.FirstOrDefault(e => string.Equals(e.Name, sp.EdgeName, StringComparison.OrdinalIgnoreCase)) : null;
                    if (thisEdgeDef != null && thisEdgeDef.MaxConcurrent > 0)
                    {
                        int heldForThisEdge =
                            st.Open.Count(o => string.Equals(o.EdgeName, sp.EdgeName, StringComparison.OrdinalIgnoreCase)) +
                            st.Pending.Count(pe => string.Equals(pe.EdgeName, sp.EdgeName, StringComparison.OrdinalIgnoreCase));
                        if (heldForThisEdge >= thisEdgeDef.MaxConcurrent)
                            continue;
                    }
                    if (lib.Risk != null && equity > 0m && openNotional + sp.NotionalUsd > equity * lib.Risk.MaxGrossExposurePct / 100m)
                        continue;

                    decimal px;
                    if (!marks.TryGetValue(sp.Symbol, out px) || px <= 0m)
                        continue;

                    // Burn-in size ceiling, applied HERE rather than at sizing time on purpose: this is
                    // the last point before an order reaches the exchange, so no later change to sizing,
                    // risk config or edge parameters can route around it. The clamp is one-directional --
                    // it can only ever reduce what the sizer asked for.
                    decimal entryNotional = sp.NotionalUsd;

                    // Cohort-stop defense: shrink size when this candidate is highly correlated with
                    // positions ALREADY OPEN (not Pending -- Pending has no fill/price history yet to
                    // correlate against). Each additional correlated open position halves-and-decays the
                    // size further (1 -> 50%, 2 -> 33%, 3 -> 25%...), floored so it never goes to zero.
                    // Deliberately checked here rather than as a hard reject: a correlated entry is still
                    // a valid signal, just one that should carry proportionally less of the correlated
                    // cluster's shared cohort-stop risk. Note this can be partly re-floored back up by the
                    // exchange MIN_NOTIONAL clamp below on very small accounts -- honest and expected, see
                    // the "self-deactivating at scale" reasoning on MainnetBurnInMaxNotionalUsd above.
                    if (corrReturns != null && openSymbolsForCorr != null && openSymbolsForCorr.Count > 0)
                    {
                        decimal[] candReturns;
                        if (corrReturns.TryGetValue(sp.Symbol, out candReturns))
                        {
                            int correlatedCount = 0;
                            foreach (var heldSymbol in openSymbolsForCorr)
                            {
                                if (string.Equals(heldSymbol, sp.Symbol, StringComparison.OrdinalIgnoreCase)) continue;
                                decimal[] heldReturns;
                                if (!corrReturns.TryGetValue(heldSymbol, out heldReturns)) continue;
                                if (Math.Abs(Apex.Domains.DecisionKernel.CorrelationMonitor.PearsonCorrelation(candReturns, heldReturns)) >= corrCfg.PairwiseCorrThreshold)
                                    correlatedCount++;
                            }
                            if (correlatedCount > 0)
                            {
                                decimal corrScale = 1m / (1m + correlatedCount);
                                if (corrScale < CorrelationSizingMinScale) corrScale = CorrelationSizingMinScale;
                                entryNotional *= corrScale;
                            }
                        }
                    }

                    if (realMoneyMode && entryNotional > MainnetBurnInMaxNotionalUsd)
                        entryNotional = MainnetBurnInMaxNotionalUsd;

                    decimal qty = 0m;
                    // Hoisted out of the realMoneyMode block below so its TickSize can also round
                    // entryLimitPrice further down -- both qty and price must respect the SAME exchange
                    // filter, and fetching it twice would be wasteful and could observe a race (filter
                    // refreshed between calls).
                    BinanceLotSizeFilter lot = null;
                    if (realMoneyMode)
                    {
                        // REAL-MONEY EXCHANGE-FILTER SIZING (added 2026-07-23, found live on the mainnet
                        // burn-in). Binance rejects any order that misses the symbol's LOT_SIZE (step),
                        // MIN_QTY or MIN_NOTIONAL filters. On a $311 account the sizer produced ~$10.90
                        // orders with an un-stepped qty -- below the notional minimum AND wrong precision --
                        // so PlaceLimitMakerOrder failed silently and the loop churned for 13 hours with
                        // zero fills. Size against the REAL filters here:
                        //   - floor the notional UP to the exchange minimum. This is SELF-DEACTIVATING: at
                        //     larger capital the sized amount already clears the minimum, so the floor never
                        //     binds -- the $311 burn-in and a later $2k run execute identical logic, which
                        //     is exactly what keeps the burn-in statistics continuous across a top-up;
                        //   - round qty UP to the step size and MIN_QTY so precision is always lawful;
                        //   - keep MainnetBurnInMaxNotionalUsd a HARD ceiling: if the smallest lawful order
                        //     for this symbol would exceed the cap, the symbol is simply unaffordable in the
                        //     burn-in and is skipped, never placed above the cap.
                        try { lot = mainnetReadOnlyClient.GetLotSizeFilter(sp.Symbol); } catch { lot = null; }
                        string skipReason = null;
                        if (lot == null || !lot.Found || lot.StepSize <= 0m)
                        {
                            skipReason = "FILTERS_NOT_READY";
                        }
                        else
                        {
                            decimal targetNotional = entryNotional;
                            if (lot.MinNotional > 0m && lot.MinNotional > targetNotional)
                            {
                                if (lib.Risk != null && lib.Risk.RefuseBelowMinNotional)
                                    skipReason = "BELOW_MIN_NOTIONAL";
                                else
                                    targetNotional = lot.MinNotional;
                            }
                            if (skipReason == null)
                            {
                                qty = FastLoopOrchestrator.CeilToStep(targetNotional / px, lot.StepSize);
                                if (lot.MinQty > 0m && qty < lot.MinQty)
                                    qty = FastLoopOrchestrator.CeilToStep(lot.MinQty, lot.StepSize);
                                entryNotional = qty * px;   // journal/reserve the ACTUAL order notional
                                if (entryNotional > MainnetBurnInMaxNotionalUsd)
                                    skipReason = "MIN_NOTIONAL_ABOVE_BURNIN_CAP";
                            }
                        }
                        if (skipReason != null)
                        {
                            try
                            {
                                Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                                {
                                    Symbol = sp.Symbol, Side = sp.Side, ClientOrderId = "EL_SKIP_" + sp.Symbol,
                                    PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "PLACE_SKIPPED_" + skipReason,
                                    FillPrice = px, NotionalUsd = entryNotional, AgeSec = 0.0
                                });
                            }
                            catch { }
                            continue;
                        }
                    }
                    else
                    {
                        qty = entryNotional / px;
                    }
                    if (qty <= 0m)
                        continue;

                    string entrySide = string.Equals(sp.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY";
                    string entryClientOrderId = BuildElClientOrderId("EL_ENTRY_", sp.Symbol, nowMs);
                    // Post-only LIMIT GTX, not a taker market order -- normal entry must stay maker per
                    // the runtime execution law. Join the passive side of the book (bid for a BUY entry,
                    // ask for a SELL entry); fall back to mark price if book-ticker data is unavailable.
                    decimal entryLimitPrice = px;
                    BinanceBookTickerResult entryBt = null;
                    try
                    {
                        entryBt = client.GetBookTicker(sp.Symbol);
                        if (entryBt != null && entryBt.BidPrice > 0m && entryBt.AskPrice > 0m)
                            entryLimitPrice = AggressiveMakerPrice(entrySide, entryBt.BidPrice, entryBt.AskPrice, px,
                                Apex.Domains.DecisionKernel.ExecutionParams.GetElEntryAggressionPct());
                    }
                    catch { /* keep mark-price fallback */ }
                    // POST-ONLY SAFETY CLAMP -- see ClampMakerPriceForPostOnly for the live -5022 finding
                    // this exists for. Applied BEFORE tick rounding below, which then only ever moves the
                    // price further from the far touch (floor for BUY / ceiling for SELL), so the two are
                    // additive in the safe direction and can never re-introduce a marketable price.
                    if (entryBt != null && lot != null && lot.Found && lot.TickSize > 0m)
                        entryLimitPrice = ClampMakerPriceForPostOnly(entrySide, entryBt.BidPrice, entryBt.AskPrice,
                            lot.TickSize, entryLimitPrice, Apex.Domains.DecisionKernel.ExecutionParams.GetElMakerSafetyTicks());
                    // TICK-SIZE ROUNDING (added 2026-07-24, found live via the newly-captured PLACE_FAILED
                    // Detail field: "-1111 Precision is over the maximum defined for this asset" on most
                    // real entry attempts). AggressiveMakerPrice does arithmetic on raw bid/ask -- it has no
                    // reason to land on the symbol's actual PRICE_FILTER tick size, and PlaceLimitMakerOrder's
                    // own price formatting (NormalizePriceString, single-arg) does not know the tick size
                    // either, so an over-precise price reached the exchange and was rejected outright. `lot`
                    // (fetched above for qty sizing) already carries TickSize -- round to it here, in the
                    // PASSIVE direction per side so rounding can only make the order more conservative, never
                    // cross the book: floor for a BUY (bid can only get lower/safer), ceiling for a SELL (ask
                    // can only get higher/safer). Paper mode has no `lot` (only populated under
                    // realMoneyMode above) and the simulator doesn't reject on precision, so this is a no-op
                    // there -- real-money-only, matching every other exchange-filter fix this week.
                    if (lot != null && lot.Found && lot.TickSize > 0m)
                    {
                        entryLimitPrice = string.Equals(entrySide, "SELL", StringComparison.OrdinalIgnoreCase)
                            ? Math.Ceiling(entryLimitPrice / lot.TickSize) * lot.TickSize
                            : Math.Floor(entryLimitPrice / lot.TickSize) * lot.TickSize;
                    }
                    // WRITE-AHEAD: journal the INTENT, with the deterministic clientOrderId and the trade
                    // terms this cycle actually chose, and get it to disk BEFORE the order can possibly
                    // exist on the exchange. Ordering is the entire point: persisting after placement --
                    // however tightly -- leaves a window in which the exchange holds an order that no
                    // durable record describes. Writing first inverts the failure mode. The worst case
                    // becomes a journal entry for an order that was never accepted, which step 2 resolves
                    // by clientOrderId and drops; the worst case of writing second is a live, unmanaged
                    // position with no stop. A harmless surplus record beats an invisible real order.
                    var intent = new Apex.Domains.DecisionKernel.PendingEntry
                    {
                        Symbol = sp.Symbol,
                        Side = sp.Side,
                        OrderId = 0L,   // unknown until the exchange answers -- see step 2's OrderId<=0 branch
                        ClientOrderId = entryClientOrderId,
                        PlacedMs = nowMs,
                        NotionalUsd = entryNotional,
                        StopBps = sp.CatastropheStopBps,
                        HoldIntervals = sp.HoldIntervals,
                        TrailingMfeTriggerBps = sp.TrailingMfeTriggerBps,
                        TrailingMfeGivebackPct = sp.TrailingMfeGivebackPct,
                        EdgeName = sp.EdgeName
                    };
                    st.Pending.Add(intent);
                    held.Add(sp.Symbol);
                    openNotional += entryNotional;
                    st.LastUpdateMs = nowMs;
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);

                    BinanceOrderResult placement;
                    string placeException = null;
                    try { placement = client.PlaceLimitMakerOrder(sp.Symbol, entrySide, qty, entryLimitPrice, entryClientOrderId); }
                    catch (Exception pex) { placement = null; placeException = pex.Message; }
                    // Success/Status=="NEW" here means the exchange ACCEPTED the order -- nothing more.
                    // Do NOT record a paper position yet (see repository guidelines "Fixed 2026-07-19"). It stays
                    // pending; step 2 above promotes it to st.Open on a later cycle only once the order
                    // query confirms a real FILLED status.
                    if (placement == null || !placement.Success || placement.OrderId <= 0L)
                    {
                        // OBSERVABILITY (added 2026-07-23, real-money burn-in): the placement failed or was
                        // not confirmed. Previously this branch just `continue`d, discarding the exchange's
                        // reason -- so on real mainnet the loop churned for hours placing intents that never
                        // confirmed, with the actual Binance rejection (min-notional, precision, symbol not
                        // tradeable, margin) silently thrown away. A burn-in cannot be run blind to why real
                        // orders don't place. Record the reason as a fill-event outcome so it lands in the
                        // append-only, allowlisted el_fill_events.jsonl. This is pure telemetry -- the
                        // write-ahead intent still stays journalled with OrderId=0 and is resolved/dropped
                        // by step 2 exactly as before; nothing about the durability behaviour changes.
                        string placeErr = placeException != null
                            ? "EXCEPTION:" + placeException
                            : (placement == null ? "NULL_RESULT"
                                : (FastLoopOrchestrator.SafeText(placement.ErrorClass, string.Empty) + ":" + FastLoopOrchestrator.SafeText(placement.Error, "unconfirmed")));
                        try
                        {
                            Apex.Domains.DecisionKernel.EdgeLedger.AppendFillEvent(paths.RuntimeLiveRoot, new Apex.Domains.DecisionKernel.FillEvent
                            {
                                Symbol = sp.Symbol, Side = sp.Side, ClientOrderId = entryClientOrderId,
                                PlacedMs = nowMs, ResolvedMs = nowMs, Outcome = "PLACE_FAILED",
                                FillPrice = entryLimitPrice, NotionalUsd = entryNotional,
                                AgeSec = 0.0, Detail = placeErr
                            });
                        }
                        catch { /* telemetry must never break the trading path */ }

                        if (realMoneyMode && IsTradFiPermissionRejection(placeErr))
                        {
                            RecordRuntimeBlacklistSymbol(paths.RuntimeLiveRoot, sp.Symbol);
                            if (runtimeBlacklisted != null) runtimeBlacklisted.Add(sp.Symbol);
                        }

                        // The placement is NOT known to have failed for good -- a thrown transport exception
                        // or a lost response looks identical to a rejection from here, and the exchange may
                        // well be holding the order. Leaving the intent journalled with OrderId=0 is the
                        // conservative reading: step 2 asks the exchange by clientOrderId, adopts the real
                        // orderId if it exists, and only drops the intent once the exchange has had ample
                        // time to reveal it. The capacity reserved above stays reserved until then.
                        continue;
                    }

                    // Bind the exchange-assigned orderId onto the already-journalled intent and persist
                    // again. This second write is now an OPTIMISATION, not the durability guarantee: it
                    // lets step 2 resolve by the cheaper orderId path instead of by clientOrderId. If the
                    // process dies before it lands, nothing is lost -- the intent is already on disk and
                    // recovery falls back to the clientOrderId query. Found 2026-07-20 by the crash-recovery
                    // audit; closed 2026-07-21 by the write-ahead above.
                    st.LastUpdateMs = nowMs;
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);
                }
            }

            st.LastUpdateMs = nowMs;
            Apex.Domains.DecisionKernel.EdgeLedger.Save(statePath, st);

            state.ExecutionOpenCount = st.Open.Count;
            state.ExecutionClosedCount = st.ClosedCount;
            state.ExecutionRealizedUsd = st.Realized;
            state.ExecutionPendingCount = st.Pending.Count;

            // BOOK-LEVEL NEUTRALITY IS MEASURED HERE BECAUSE NOTHING ELSE MEASURES IT (2026-08-20).
            //
            // MaxNetExposurePctOfGross is enforced in SizePortfolio, on the entry BASKET. Nothing
            // constrains or even reads the BOOK that results once baskets from six rebalances overlap
            // and exit asymmetrically -- portfolio_sim recorded exactly this on 2026-08-15 ("nothing
            // balances the BOOK") and the live side never grew an equivalent.
            //
            // What makes it urgent rather than tidy: neutrality is reached by SCALING THE HEAVY SIDE
            // DOWN, and at this account size that side lands on the exchange's minimum notional. The
            // entry path then CLAMPS IT BACK UP (`lot.MinNotional > targetNotional` a few hundred
            // lines below), so the book ends up more tilted the heavy way than the declared limit
            // intends. Modelled on the corrected bench: 20% of gross declared, 34.6% actual at the
            // live setting, rising to 41.3% at 24 slots. The edge was validated neutral (+248.1 bps,
            // t=4.43) and is much weaker directional (+153.3, t=3.37), so the gap between declared and
            // actual is a gap between the strategy that was measured and the one being run.
            //
            // CORRECTED 2026-08-20, SAME DAY. This comment first said the sub-floor side is REFUSED
            // ("ExecutionIntent.cs:45") and that the book therefore goes fully directional 43.8% of
            // the time. That line exists but this path never reaches it -- it clamps first. Every
            // number derived from the refusal model is withdrawn; see measured-surface.md. The clamp
            // is why SmallestOpenNotionalUsd is worth recording: today it reads $5.0046 against a $5
            // floor, which says the neutrality mechanism is already fully saturated on this account
            // and cannot express anything smaller.
            //
            // TELEMETRY ONLY, DELIBERATELY. This does not gate, halt or resize anything. Turning a
            // measurement into a blocker is a trading-path decision and belongs to the operator; the
            // defect being closed here is that the number was not visible at all.
            decimal bookLong = 0m;
            decimal bookShort = 0m;
            decimal smallestOpen = 0m;
            for (int bi = 0; bi < st.Open.Count; bi++)
            {
                var bp = st.Open[bi];
                if (bp == null || bp.Notional <= 0m) continue;
                if (string.Equals(bp.Side, "SHORT", StringComparison.OrdinalIgnoreCase)) bookShort += bp.Notional;
                else bookLong += bp.Notional;
                if (smallestOpen <= 0m || bp.Notional < smallestOpen) smallestOpen = bp.Notional;
            }
            decimal bookGross = bookLong + bookShort;
            state.BookGrossUsd = Math.Round(bookGross, 4);
            state.BookNetUsd = Math.Round(bookLong - bookShort, 4);
            state.SmallestOpenNotionalUsd = Math.Round(smallestOpen, 4);
            state.BookNetPctOfGross = bookGross > 0m
                ? Math.Round(Math.Abs(bookLong - bookShort) * 100m / bookGross, 2)
                : 0m;

            // The limit is read from the edges that actually declare one, exactly as SizePortfolio
            // reads it. When several enabled edges declare different limits the TIGHTEST is the honest
            // one to report a breach against -- a book inside the loosest limit can still be outside
            // the limit its own edge was validated under.
            decimal declaredLimit = 0m;
            if (lib.Edges != null)
            {
                for (int ei = 0; ei < lib.Edges.Count; ei++)
                {
                    var ed = lib.Edges[ei];
                    if (ed == null || !ed.Enabled || ed.MaxNetExposurePctOfGross <= 0m) continue;
                    if (declaredLimit <= 0m || ed.MaxNetExposurePctOfGross < declaredLimit)
                        declaredLimit = ed.MaxNetExposurePctOfGross;
                }
            }
            state.BookNetLimitPct = declaredLimit;
            state.BookNeutralityBreached = declaredLimit > 0m
                && bookGross > 0m
                && state.BookNetPctOfGross > declaredLimit;
        }

        // Moved with the money path: the decision-state record is written by
        // RunEdgeLibraryDecisionCycle and read by nothing else in the orchestrator.
        public sealed class EdgeLibraryDecisionState
        {
            public EdgeLibraryDecisionState()
            {
                Source = "EDGE_LIBRARY_LIVE_WIRING";
                Blocker = "NONE";
                SizedPositions = new List<EdgeLibraryDecisionRecord>();
            }

            public string ComputedAtUtc { get; set; }
            public string Source { get; set; }
            public bool Ok { get; set; }
            public string Blocker { get; set; }
            public int EnabledEdgeCount { get; set; }
            public int FundingSymbolCount { get; set; }
            public int RoutedDecisionCount { get; set; }
            public decimal EquityUsd { get; set; }
            public List<EdgeLibraryDecisionRecord> SizedPositions { get; set; }
            public string ExecutionMode { get; set; }
            public int ExecutionOpenCount { get; set; }
            public int ExecutionClosedCount { get; set; }
            public decimal ExecutionRealizedUsd { get; set; }
            // Entry orders placed but not yet confirmed FILLED -- see EdgeLedgerState.Pending /
            // repository guidelines "Fixed 2026-07-19: EL_ENTRY orders recorded as open paper positions on mere
            // placement". A nonzero, persistently-growing value here would itself be a symptom worth
            // investigating (e.g. the TTL reconciliation sweep not running).
            public int ExecutionPendingCount { get; set; }

            // BOOK-LEVEL NEUTRALITY (2026-08-20). Measured on the OPEN book, not the entry basket --
            // SizePortfolio enforces MaxNetExposurePctOfGross on the basket and nothing looked at what
            // the overlapping baskets add up to. See the projection site for why this is not cosmetic:
            // the minority side is the one that falls under the exchange minimum, so neutrality does
            // not decay, it drops. SmallestOpenNotionalUsd is the distance to that cliff.
            public decimal BookGrossUsd { get; set; }
            public decimal BookNetUsd { get; set; }
            public decimal BookNetPctOfGross { get; set; }
            public decimal BookNetLimitPct { get; set; }
            public bool BookNeutralityBreached { get; set; }
            public decimal SmallestOpenNotionalUsd { get; set; }
        }


        public sealed class EdgeLibraryDecisionRecord
        {
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string EdgeName { get; set; }
            public decimal NotionalUsd { get; set; }
            public decimal CapitalAtRiskUsd { get; set; }
            public decimal CatastropheStopBps { get; set; }
            public int HoldIntervals { get; set; }
        }


        // Symbols already journalled as unattributable, so a persistent condition reports once per process
        // instead of appending an event every cycle. Detection itself re-runs every cycle -- only the
        // telemetry is deduplicated.
        private static readonly HashSet<string> unattributablePositionsJournalled =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    }
}
