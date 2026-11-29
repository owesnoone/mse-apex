using System;
using System.Collections.Generic;
using System.IO;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExecutionRuntime;
using Apex.Platform.Persistence;
using Apex.Platform.Serialization;

namespace ValidationSuite
{
    // STEP 4 OF orchestrator-extraction-plan.md, AND THE POINT OF THE WHOLE EXTRACTION.
    //
    // Until 2026-08-18 the only way to exercise the live decision path was to start the orchestrator
    // and let it run -- which is why PermanentAutonomyTZBatch takes between 95 and 213 seconds
    // depending on the day, and has a recorded history of hanging outright. A path that expensive to
    // exercise gets exercised rarely, and the two behaviours asserted below are the ones that were
    // never covered at all despite each having a real incident behind it.
    //
    // The cycle is now a class with one constructor parameter and two narrow collaborator interfaces,
    // so it can be constructed here, driven with fakes, and asked what it did -- in milliseconds, with
    // no services, no sockets, and no possibility of an order reaching an exchange.
    internal static partial class Program
    {
        // ---------------------------------------------------------------------------------------
        // Fakes. Deliberately dumb: they record what was asked of them and return the minimum that
        // lets the cycle proceed. A fake that simulates Binance would be a second implementation to
        // trust; these only have to be honest about whether they were called.
        // ---------------------------------------------------------------------------------------

        private sealed class RecordingMarketData : IMarketDataSource
        {
            private readonly Dictionary<string, decimal> funding;

            public RecordingMarketData(Dictionary<string, decimal> fundingRates)
            {
                this.funding = fundingRates;
                this.MarkPricesRequested = 0;
                this.FundingRequested = 0;
            }

            public int MarkPricesRequested { get; private set; }
            public int FundingRequested { get; private set; }

            public Dictionary<string, decimal> GetAllFundingRates()
            {
                this.FundingRequested++;
                return this.funding;
            }

            public Dictionary<string, decimal> GetFundingVelocity(Dictionary<string, decimal> currentRates)
            {
                return new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            }

            // MARKS MATTER MORE THAN THEY LOOK. An empty mark dictionary makes the exit-management
            // pass return before it loads the ledger at all, so every test using this fake was
            // exercising a cycle that manages nothing. Settable, and empty by default only where a
            // test deliberately wants the outage.
            public Dictionary<string, decimal> Marks { get; set; }

            public Dictionary<string, decimal> GetAllMarkPrices()
            {
                this.MarkPricesRequested++;
                return this.Marks != null ? this.Marks : new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            }

            public BinancePriceResult GetCurrentPrice(string symbol)
            {
                return new BinancePriceResult();
            }

            public BinanceLotSizeFilter GetLotSizeFilter(string symbol)
            {
                return new BinanceLotSizeFilter();
            }

            public List<BinanceFuturesSymbolInfo> GetActiveQuarterlyContracts(string baseSymbol)
            {
                return new List<BinanceFuturesSymbolInfo>();
            }
        }

        // Every method that could move money throws. If the cycle ever reaches a placement under test
        // conditions, this test fails loudly instead of quietly proving the wrong thing.
        private sealed class RefusingTradingGateway : ITradingGateway
        {
            public RefusingTradingGateway()
            {
                this.Positions = new List<BinanceFuturesPosition>();
            }

            public int PlacementAttempts { get; private set; }

            // A seeded ledger book is evicted as PHANTOM unless the exchange agrees it exists, so a
            // test about the shape of the open book has to let the fake exchange confirm it. Empty by
            // default, which is every existing test's behaviour unchanged.
            public List<BinanceFuturesPosition> Positions { get; set; }

            // A REAL BALANCE, BECAUSE ZERO EQUITY IS ITS OWN CODE PATH. Returning an empty list made
            // every sandbox cycle read equityUsd = 0, which is the NO_EQUITY_READBACK branch -- so the
            // tests below were exercising an account the cycle believes is empty, not a working one.
            // MarginBalance is the field the cycle reads (Free was a 2026-07-29 breaker false-trip).
            public decimal MarginBalanceUsdt { get; set; }

            public List<BinanceAccountBalance> GetAccountBalances(out string error)
            {
                error = "";
                var list = new List<BinanceAccountBalance>();
                if (this.MarginBalanceUsdt > 0m)
                {
                    var b = new BinanceAccountBalance();
                    b.Asset = "USDT";
                    b.MarginBalance = this.MarginBalanceUsdt;
                    list.Add(b);
                }
                return list;
            }

            public List<BinanceFuturesPosition> GetFuturesPositions(out string error)
            {
                error = "";
                return this.Positions;
            }

            public List<BinanceOrderResult> GetAllOpenOrders(out string error)
            {
                error = "";
                return new List<BinanceOrderResult>();
            }

            public List<BinanceUserTradeResult> GetUserTrades(string symbol, int limit, out string error)
            {
                error = "";
                return new List<BinanceUserTradeResult>();
            }

            public BinanceBookTickerResult GetBookTicker(string symbol)
            {
                return new BinanceBookTickerResult();
            }

            public Func<string, long, BinanceOrderResult> ReadOrder { get; set; }

            public BinanceOrderResult QueryOrder(string symbol, long orderId)
            {
                return this.ReadOrder == null ? new BinanceOrderResult() : this.ReadOrder(symbol, orderId);
            }

            public BinanceOrderResult QueryOrderByClientOrderId(string symbol, string clientOrderId)
            {
                return new BinanceOrderResult();
            }

            public BinanceOrderResult CancelOrder(string symbol, long orderId)
            {
                return new BinanceOrderResult();
            }

            public BinanceOrderResult PlaceLimitMakerOrder(string symbol, string side, decimal qty, decimal price, string clientOrderId)
            {
                this.PlacementAttempts++;
                throw new InvalidOperationException("A test must never place an order.");
            }

            public BinanceOrderResult PlaceLimitMakerOrder(string symbol, string side, decimal qty, decimal price, string clientOrderId, bool reduceOnly)
            {
                this.PlacementAttempts++;
                throw new InvalidOperationException("A test must never place an order.");
            }

            public BinanceOrderResult PlaceMarketOrder(string symbol, string side, decimal qty, string clientOrderId, bool reduceOnly)
            {
                this.PlacementAttempts++;
                throw new InvalidOperationException("A test must never place an order.");
            }
        }

        // ---------------------------------------------------------------------------------------

        private static CanonicalPaths BuildSandboxPaths(string root)
        {
            var paths = new CanonicalPaths();
            paths.CanonicalRoot = root;
            paths.ProductRoot = Path.Combine(root, "product");
            paths.SourceRoot = Path.Combine(root, "product", "source");
            paths.ConfigurationRoot = Path.Combine(root, "product", "configuration");
            paths.RuntimeRoot = Path.Combine(root, "runtime");
            paths.RuntimeLiveRoot = Path.Combine(root, "runtime", "live");
            paths.RuntimeControlRoot = Path.Combine(root, "runtime", "control");
            paths.RuntimeLogsRoot = Path.Combine(root, "runtime", "logs");
            paths.RuntimeTmpRoot = Path.Combine(root, "runtime", "tmp");
            Directory.CreateDirectory(paths.RuntimeLiveRoot);
            Directory.CreateDirectory(paths.RuntimeControlRoot);
            Directory.CreateDirectory(paths.RuntimeLogsRoot);
            Directory.CreateDirectory(paths.RuntimeTmpRoot);
            return paths;
        }

        // Writes the REAL default edge library into the sandbox's control override, optionally with
        // every edge disabled. Using the shipped config rather than a hand-written stub is deliberate:
        // a stub would let the test keep passing after the real config's shape changed.
        private static void WriteSandboxEdgeLibrary(Composition composition, CanonicalPaths sandbox, bool disableEveryEdge)
        {
            string real = Path.Combine(composition.Paths.ProductRoot, "configuration", "defaults", "edge_library.json");
            Assert(File.Exists(real), "The shipped edge_library.json must exist at " + real + "; this test builds its fixture from the real config on purpose.");
            string text = File.ReadAllText(real);
            if (disableEveryEdge)
            {
                text = text.Replace("\"enabled\": true", "\"enabled\": false").Replace("\"enabled\":true", "\"enabled\":false");
                Assert(text.IndexOf("\"enabled\": true", StringComparison.Ordinal) < 0
                    && text.IndexOf("\"enabled\":true", StringComparison.Ordinal) < 0,
                    "The all-edges-disabled fixture still contains an enabled edge; the replacement did not match the config's formatting, and the test would be asserting nothing.");
            }
            File.WriteAllText(Path.Combine(sandbox.RuntimeControlRoot, "edge_library.json"), text);
        }

        // ARMING THE SANDBOX IS DELIBERATE, AND IT IS SAFE. IsMainnetBurnInArmed reads the arm file
        // strictly from paths.RuntimeLiveRoot, which here is a GUID temp directory deleted on the way
        // out -- it cannot arm the real account, whose arm file lives under the canonical runtime root.
        // Without it the cycle stops at OBSERVE_ONLY_MAINNET_NOT_ARMED and the test would prove only
        // that the arming gate works, which is already covered. With it, the exit-management pass runs
        // for real, and RefusingTradingGateway makes an order physically impossible either way.
        private static string RunSandboxCycle(Composition composition, Dictionary<string, decimal> fundingRates,
            bool disableEveryEdge, out RecordingMarketData market, out RefusingTradingGateway gateway)
        {
            return RunSandboxCycle(composition, fundingRates, disableEveryEdge, null, out market, out gateway);
        }

        // The ledger as it stood when the cycle finished. Diagnostic only: an assertion about the book
        // that fails with an empty book cannot say WHY, and "the ledger was evicted" and "the ledger was
        // never read" are different bugs that look identical from the decision state.
        private static string LastSandboxLedger = "";

        // One seeded open position. Only the three fields the book projection reads.
        private sealed class SeededPosition
        {
            public string Symbol { get; set; }
            public string Side { get; set; }
            public decimal Notional { get; set; }
        }

        // Writes an edge ledger holding exactly the given book. Hand-built JSON rather than a call into
        // EdgeLedger.Save on purpose: a test that constructs its fixture with the same code that reads
        // it back cannot fail when the format changes underneath both.
        private static void WriteSeededLedger(CanonicalPaths paths, List<SeededPosition> book)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{ \"capital0\": 300.0, \"realized\": 0.0, \"closedCount\": 0, \"lastUpdateMs\": 1,");
            sb.Append(" \"pending\": [ ], \"open\": [");
            long entryMs = 1000L;
            for (int i = 0; i < book.Count; i++)
            {
                var b = book[i];
                if (i > 0) sb.Append(",");
                sb.Append("{ \"symbol\": \"" + b.Symbol + "\", \"side\": \"" + b.Side + "\", \"entryMs\": " + entryMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"entryPrice\": 1.0, \"entryRate\": 0.0, \"notional\": " + b.Notional.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"stopBps\": 1600, \"holdIntervals\": 6, \"accruedCarryBps\": 0, \"carryUpdatedThroughMs\": " + entryMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(", \"exitPending\": 0, \"exitClientOrderId\": \"\", \"exitOrderId\": 0, \"exitPlacedMs\": 0, \"exitStopped\": 0");
                sb.Append(", \"exitReason\": \"\", \"trailingMfeTriggerBps\": 0, \"trailingMfeGivebackPct\": 0, \"maxFavorableBps\": 0");
                sb.Append(", \"entryClientOrderId\": \"EL_ENTRY_" + b.Symbol + "_1\", \"maxAdverseBps\": 0, \"exitRepriceCount\": 0");
                sb.Append(", \"edgeName\": \"funding_momentum_neutral\" }");
            }
            sb.Append(" ] }");
            File.WriteAllText(Path.Combine(paths.RuntimeLiveRoot, "edge_library_execution_state.json"), sb.ToString());
        }

        private static string RunSandboxCycle(Composition composition, Dictionary<string, decimal> fundingRates,
            bool disableEveryEdge, List<SeededPosition> seededBook,
            out RecordingMarketData market, out RefusingTradingGateway gateway)
        {
            return RunSandboxCycle(composition, fundingRates, disableEveryEdge, seededBook, false, out market, out gateway);
        }

        private static string RunSandboxCycle(Composition composition, Dictionary<string, decimal> fundingRates,
            bool disableEveryEdge, List<SeededPosition> seededBook, bool simulateMarkOutage,
            out RecordingMarketData market, out RefusingTradingGateway gateway)
        {
            string root = Path.Combine(Path.GetTempPath(), "apex_money_path_cycle_" + Guid.NewGuid().ToString("N"));
            try
            {
                var paths = BuildSandboxPaths(root);
                WriteSandboxEdgeLibrary(composition, paths, disableEveryEdge);
                File.WriteAllText(Path.Combine(paths.RuntimeLiveRoot, "MAINNET_BURN_IN_ARMED.json"),
                    "{\"token\":\"I_ACCEPT_REAL_MONEY_RISK\"}");

                market = new RecordingMarketData(fundingRates);
                gateway = new RefusingTradingGateway();
                gateway.MarginBalanceUsdt = 300m;
                if (seededBook != null && seededBook.Count > 0)
                {
                    WriteSeededLedger(paths, seededBook);
                    market.Marks = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < seededBook.Count; i++)
                    {
                        var sp = seededBook[i];
                        market.Marks[sp.Symbol] = 1.0m;
                        var xp = new BinanceFuturesPosition();
                        xp.Symbol = sp.Symbol;
                        xp.PositionAmt = string.Equals(sp.Side, "SHORT", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                        xp.EntryPrice = sp.Notional;
                        xp.MarkPrice = sp.Notional;
                        xp.HasOpenPosition = true;
                        gateway.Positions.Add(xp);
                    }
                    if (simulateMarkOutage) market.Marks = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                }

                // THE WHOLE POINT: one constructor parameter, and the live decision path runs.
                // The production mode resolver caches a process-wide value. Set it from this
                // test's disposable routing profile so the fake gateway receives the mainnet
                // branch even on clean Windows runners whose default mode is testnet.
                string routingDirectory = Path.Combine(root, "secrets", "routing");
                Directory.CreateDirectory(routingDirectory);
                File.WriteAllText(Path.Combine(routingDirectory, "routing.profiles.json"),
                    "{\"executionMode\":\"mainnet\"}");
                Apex.Platform.RootResolution.ActiveModeResolver.ClearCache();
                try
                {
                    AssertEqual("mainnet", Apex.Platform.RootResolution.ActiveModeResolver.Resolve(Path.Combine(root, "secrets")),
                        "The isolated profile must select the expected mode.");
                    var runtime = new EdgeLibraryDecisionRuntime(new JsonFileStore(new SafeJson()));
                    runtime.RunEdgeLibraryDecisionCycle(paths, gateway, market, new ExecutionSessionState());
                }
                finally
                {
                    Apex.Platform.RootResolution.ActiveModeResolver.ClearCache();
                    Apex.Platform.RootResolution.ActiveModeResolver.Resolve(composition.Paths.SecretsRoot);
                }

                string ledgerAfter = Path.Combine(paths.RuntimeLiveRoot, "edge_library_execution_state.json");
                LastSandboxLedger = File.Exists(ledgerAfter) ? File.ReadAllText(ledgerAfter) : "(no ledger file)";
                string statePath = Path.Combine(paths.RuntimeLiveRoot, "edge_library_decision_state.json");
                Assert(File.Exists(statePath),
                    "The decision cycle must always write its decision-state file -- it is written in a finally block precisely so every early return still reports. Nothing at " + statePath + ".");
                return File.ReadAllText(statePath);
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { /* a leaked temp dir must not fail a passing test */ }
            }
        }

        // GATE FOR STEP 4. Not a behaviour assertion -- an assertion that the behaviour is reachable.
        // If this stops compiling or stops passing, the decision cycle has re-acquired a dependency on
        // something only a running service can provide, and every test below it dies with it.
        private static void TestDecisionCycleIsCallableWithoutServices(Composition composition)
        {
            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            funding["BTCUSDT"] = 0.0001m;

            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition, funding, false, out market, out gateway);

            Assert(market.FundingRequested >= 1,
                "The cycle must have asked the market-data source for funding rates. If it did not, it returned before reaching the signal at all and the tests below are measuring an empty run.");
            Assert(gateway.PlacementAttempts == 0,
                "The decision cycle attempted to PLACE AN ORDER against a sandbox with no arming artifact. Every placement path must stay behind the arming gate; this fake throws on placement so that a regression here can never be silent.");
            Assert(!string.IsNullOrEmpty(state),
                "The decision-state file must not be empty.");
        }

        // INCIDENT 2026-07-28, ASSERTED FOR THE FIRST TIME. A Binance -1003 rate-limit ban made
        // GetAllFundingRates fail, this branch used to `return`, and 21 real open positions went with
        // no stop-loss and no hold-expiry monitoring for hours. New-entry routing genuinely needs
        // funding data; EXIT management needs a different endpoint entirely and must not be coupled to
        // it. The fix has carried a long comment since; it has never had a test.
        private static void TestFundingOutageStillReachesExitManagement(Composition composition)
        {
            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition,
                new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase), false, out market, out gateway);

            Assert(state.IndexOf("\"FundingSymbolCount\":0", StringComparison.OrdinalIgnoreCase) >= 0,
                "The fixture must actually produce a funding outage, or this test asserts nothing. State was: " + Truncate(state));

            // THE OBSERVABLE IS THE EXIT PASS ITSELF. GetAllMarkPrices is called at the top of
            // ExecuteEdgeLibraryOrders, after the mode and arming gates, and from nowhere else in the
            // cycle -- it is a DIFFERENT endpoint from the funding one, which is exactly the point: the
            // 2026-07-28 fix was to stop coupling exit monitoring to the ability to fetch entry signals.
            //
            // Not asserted on the Blocker string: ExecuteEdgeLibraryOrders overwrites state.Blocker with
            // its own gate reasons, so NO_FUNDING_DATA survives only when nothing later replaces it.
            // Asserting it would make this test pass or fail on a field's last writer instead of on
            // whether exit management ran.
            Assert(market.MarkPricesRequested >= 1,
                "A funding-data outage stopped exit management. Mark prices -- the exit pass's first act, on a DIFFERENT endpoint from funding -- were never requested, so the cycle returned before managing open positions. That is exactly the 2026-07-28 incident, where a Binance -1003 rate-limit ban left 21 real positions with no stop-loss and no hold-expiry monitoring for hours. State was: " + Truncate(state));
            Assert(gateway.PlacementAttempts == 0,
                "The cycle attempted to place an order during a funding outage. Routing must stay skipped when the entry signal is unavailable; only exit management may proceed.");
        }

        // THE SAME COUPLING FROM THE OTHER DIRECTION. Disabling every edge is the correct way to stop
        // OPENING positions. It must never stop MANAGING the ones already open -- those still need
        // stop-loss checks, hold-expiry exits and pending-entry resolution. Returning on zero enabled
        // edges would strand every real position with no exit.
        private static void TestZeroEnabledEdgesStillReachesExitManagement(Composition composition)
        {
            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            funding["BTCUSDT"] = 0.0001m;

            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition, funding, true, out market, out gateway);

            Assert(state.IndexOf("\"EnabledEdgeCount\":0", StringComparison.OrdinalIgnoreCase) >= 0,
                "The fixture must actually disable every edge, or this test asserts nothing. State was: " + Truncate(state));
            Assert(market.MarkPricesRequested >= 1,
                "Disabling every edge stopped the exit-management pass. Open positions would keep their entries and lose their stops -- strictly worse than not trading, and the reason this branch sets a blocker instead of returning. State was: " + Truncate(state));
            Assert(gateway.PlacementAttempts == 0,
                "A library with every edge disabled attempted to place an order.");
        }

        private static string Truncate(string text)
        {
            if (string.IsNullOrEmpty(text)) return "(empty)";
            return text.Length <= 400 ? text : text.Substring(0, 400) + " ...";
        }

        // BOOK-LEVEL NEUTRALITY, ASSERTED ON A BOOK BUILT TO BREACH IT (2026-08-20).
        //
        // MaxNetExposurePctOfGross was enforced on the entry BASKET and nothing measured the BOOK the
        // overlapping baskets add up to. That matters more than it sounds: neutrality is reached by
        // scaling the HEAVY side down, that side lands on the exchange minimum at this account size,
        // and the entry path clamps it back up -- so the book runs more tilted than the limit intends.
        // Modelled: 20% of gross declared, 34.6% actual. (An earlier version of this comment said the
        // sub-floor side is REFUSED and quoted 43.8% fully-directional; that was withdrawn the same
        // day -- the live path clamps, and the account's smallest position is $5.0046.)
        //
        // The numbers below are hand-computed into the comment rather than recomputed in the assertion.
        // A test that derives its expectation with the same expression it tests cannot fail -- two
        // Kelly tests did exactly that and blessed a formula that staked the ceiling on PF=0.42.
        private static void TestLopsidedBookIsReportedAsBreachingNeutrality(Composition composition)
        {
            // 3 SHORT x $15.00 = $45.00 short, 1 LONG x $5.00 = $5.00 long.
            //   gross = 45.00 + 5.00          = 50.00
            //   net   = 5.00 - 45.00          = -40.00
            //   |net| / gross = 40.00 / 50.00 = 80.00%
            // The shipped limit for funding_momentum_neutral is 20, so 80.00 > 20 must read as breached,
            // and the smallest open notional -- the distance to the exchange floor -- must be 5.00.
            var book = new List<SeededPosition>();
            book.Add(new SeededPosition { Symbol = "AAAUSDT", Side = "SHORT", Notional = 15.0m });
            book.Add(new SeededPosition { Symbol = "BBBUSDT", Side = "SHORT", Notional = 15.0m });
            book.Add(new SeededPosition { Symbol = "CCCUSDT", Side = "SHORT", Notional = 15.0m });
            book.Add(new SeededPosition { Symbol = "DDDUSDT", Side = "LONG", Notional = 5.0m });

            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            funding["BTCUSDT"] = 0.0001m;
            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition, funding, false, book, out market, out gateway);

            AssertStateNumber(state, "BookGrossUsd", 50.0, "the seeded book is 3x$15 short plus 1x$5 long");
            AssertStateNumber(state, "BookNetUsd", -40.0, "long 5.00 minus short 45.00");
            AssertStateNumber(state, "BookNetPctOfGross", 80.0, "40.00 of 50.00 gross, hand-computed");
            AssertStateNumber(state, "SmallestOpenNotionalUsd", 5.0, "the $5 long is the position nearest the exchange floor");
            AssertStateFlag(state, "BookNeutralityBreached", true,
                "A book at 80% net against a declared 20% limit must be reported as breaching neutrality. "
                + "This is the state nothing could see before this projection existed, and the edge is validated "
                + "neutral (+248.1 bps, t=4.43) against directional (+153.3, t=3.37).");
        }

        private static void TestBalancedBookIsNotReportedAsBreaching(Composition composition)
        {
            // 2 SHORT x $10 = $20 short, 2 LONG x $10 = $20 long. gross 40.00, net 0.00, 0.00% -- inside
            // any positive limit. Present so the assertion above cannot pass by always saying "breached".
            var book = new List<SeededPosition>();
            book.Add(new SeededPosition { Symbol = "AAAUSDT", Side = "SHORT", Notional = 10.0m });
            book.Add(new SeededPosition { Symbol = "BBBUSDT", Side = "SHORT", Notional = 10.0m });
            book.Add(new SeededPosition { Symbol = "CCCUSDT", Side = "LONG", Notional = 10.0m });
            book.Add(new SeededPosition { Symbol = "DDDUSDT", Side = "LONG", Notional = 10.0m });

            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            funding["BTCUSDT"] = 0.0001m;
            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition, funding, false, book, out market, out gateway);

            AssertStateNumber(state, "BookGrossUsd", 40.0, "four $10 positions");
            AssertStateNumber(state, "BookNetPctOfGross", 0.0, "two a side at equal size is exactly neutral");
            AssertStateFlag(state, "BookNeutralityBreached", false,
                "A perfectly balanced book was reported as breaching its neutrality limit.");
        }

        // Reads one value out of the decision-state JSON by name. Deliberately a text scan: the point is
        // to assert what a READER of that file sees, and a reader is what every consumer of it is.
        private static string ReadStateRaw(string state, string field)
        {
            int at = state.IndexOf("\"" + field + "\"", StringComparison.OrdinalIgnoreCase);
            Assert(at >= 0, "The decision state must carry " + field + ". State was: " + Truncate(state));
            int colon = state.IndexOf(':', at);
            Assert(colon > 0, "Malformed decision state around " + field + ": " + Truncate(state));
            int end = colon + 1;
            while (end < state.Length && state[end] != ',' && state[end] != '}') end++;
            return state.Substring(colon + 1, end - colon - 1).Trim().Trim('"');
        }

        private static void AssertStateNumber(string state, string field, double expected, string why)
        {
            string raw = ReadStateRaw(state, field);
            double got;
            Assert(double.TryParse(raw, System.Globalization.NumberStyles.Any,
                       System.Globalization.CultureInfo.InvariantCulture, out got),
                field + " is not a number in the decision state: '" + raw + "'. State was: " + Truncate(state));
            Assert(Math.Abs(got - expected) < 0.01,
                field + " must be " + expected.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " (" + why + ") but the cycle wrote " + raw + ". State was: " + Truncate(state)
                + "  LEDGER AFTER THE CYCLE: " + Truncate(LastSandboxLedger));
        }

        private static void AssertStateFlag(string state, string field, bool expected, string why)
        {
            string raw = ReadStateRaw(state, field);
            Assert(string.Equals(raw, expected ? "true" : "false", StringComparison.OrdinalIgnoreCase),
                field + " must be " + (expected ? "true" : "false") + " but the cycle wrote '" + raw + "'. "
                + why + " State was: " + Truncate(state));
        }

        // A MARK-PRICE OUTAGE MUST SAY SO (2026-08-20, found while building the test above).
        //
        // The exit-management pass returns the moment GetAllMarkPrices comes back empty -- before it
        // loads the ledger, before any stop is checked, before any hold-expiry exit is placed and
        // before any pending entry is resolved. That return was bare, and ExecutionMode had already
        // been set to MAINNET_BURN_IN_REAL_MONEY several lines earlier, so a cycle that managed
        // nothing looked exactly like a healthy one from the outside.
        //
        // This is the 2026-07-28 incident's shape: a failed upstream call, a bare return, and 21 real
        // positions running for hours with no stop-loss and no hold-expiry monitoring. That was fixed
        // for FUNDING. The identical hazard on MARKS sat one branch away and was found only because
        // this suite seeded a four-position book and got an empty one back.
        //
        // Returning is the right behaviour -- a stop cannot be evaluated against a price nobody
        // fetched. The assertion is only that it is no longer silent.
        private static void TestMarkPriceOutageIsReportedNotSilent(Composition composition)
        {
            var book = new List<SeededPosition>();
            book.Add(new SeededPosition { Symbol = "AAAUSDT", Side = "SHORT", Notional = 15.0m });
            book.Add(new SeededPosition { Symbol = "DDDUSDT", Side = "LONG", Notional = 5.0m });

            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            funding["BTCUSDT"] = 0.0001m;
            RecordingMarketData market;
            RefusingTradingGateway gateway;
            string state = RunSandboxCycle(composition, funding, false, book, true, out market, out gateway);

            Assert(market.MarkPricesRequested >= 1,
                "The cycle must have asked for mark prices at all; if it did not, this test proves nothing about the outage path.");
            Assert(state.IndexOf("NO_MARK_PRICES_EXIT_MANAGEMENT_SKIPPED", StringComparison.Ordinal) >= 0,
                "A cycle that skipped exit management because the mark-price feed returned nothing must SAY so in its "
                + "decision state. Without it, a blind cycle is indistinguishable from a quiet one, which is exactly "
                + "how 21 real positions once ran for hours unmanaged. State was: " + Truncate(state));
            Assert(gateway.PlacementAttempts == 0,
                "No order may be attempted on the mark-outage path.");
        }

        private static void TestMoneyPathCycleTZBatch(Composition composition)
        {
            TestDecisionCycleIsCallableWithoutServices(composition);
            TestFundingOutageStillReachesExitManagement(composition);
            TestZeroEnabledEdgesStillReachesExitManagement(composition);
            TestLopsidedBookIsReportedAsBreachingNeutrality(composition);
            TestBalancedBookIsNotReportedAsBreaching(composition);
            TestMarkPriceOutageIsReportedNotSilent(composition);
        }
    }
}
