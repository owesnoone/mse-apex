using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExecutionRuntime;
using Apex.Platform.RootResolution;

namespace ValidationSuite
{
    internal static partial class Program
    {
        private sealed class ClosedFillFixture
        {
            public string Symbol { get; set; }
            public long EntryMs { get; set; }
            public long ExitMs { get; set; }
            public long OrderId { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal MarkPrice { get; set; }
            public decimal FillPrice { get; set; }
            public decimal Notional { get; set; }
            public decimal ExpectedRealizedUsd { get; set; }
        }

        private static void TestOfflineClosedFillReplay(Composition composition)
        {
            string fixturePath = Path.Combine(composition.Paths.ProductRoot, "tests", "fixtures", "closed-fill-replay.json");
            var fixture = composition.Store.ReadJson<ClosedFillFixture>(fixturePath, null);
            Assert(fixture != null, "Synthetic closed-fill replay fixture must be readable.");
            string first = ReplayClosedFill(composition, fixture);
            string second = ReplayClosedFill(composition, fixture);
            AssertEqual(first, second, "Independent replays must produce matching journal hashes.");
            Console.WriteLine("Closed-fill replay SHA-256: " + first);
        }

        private static string ReplayClosedFill(Composition composition, ClosedFillFixture fixture)
        {
            string root = Path.Combine(Path.GetTempPath(), "apex_closed_fill_replay_" + Guid.NewGuid().ToString("N"));
            try
            {
                var paths = BuildSandboxPaths(root);
                WriteSandboxEdgeLibrary(composition, paths, true);

                string profileRoot = Path.Combine(root, "secrets");
                Directory.CreateDirectory(Path.Combine(profileRoot, "routing"));
                File.WriteAllText(Path.Combine(profileRoot, "routing", "routing.profiles.json"), "{\"executionMode\":\"mainnet_paper\"}");

                string ledgerPath = Path.Combine(paths.RuntimeLiveRoot, "edge_library_execution_state.json");
                var ledger = new EdgeLedgerState { Capital0 = 300m, LastUpdateMs = fixture.EntryMs };
                ledger.Open.Add(new EdgePosition
                {
                    Symbol = fixture.Symbol,
                    Side = "LONG",
                    EntryMs = fixture.EntryMs,
                    EntryPrice = fixture.EntryPrice,
                    Notional = fixture.Notional,
                    HoldIntervals = 6,
                    StopBps = 1600m,
                    ExitPending = true,
                    ExitOrderId = fixture.OrderId,
                    ExitPlacedMs = fixture.ExitMs,
                    ExitReason = "hold-expiry",
                    EdgeName = "funding_momentum_neutral"
                });
                EdgeLedger.Save(ledgerPath, ledger);

                var market = new RecordingMarketData(new Dictionary<string, decimal>());
                market.Marks = new Dictionary<string, decimal> { { fixture.Symbol, fixture.MarkPrice } };
                var firstGateway = new RefusingTradingGateway { MarginBalanceUsdt = 300m };
                int confirmedReads = 0;
                firstGateway.ReadOrder = (symbol, orderId) =>
                {
                    AssertEqual(fixture.Symbol, symbol, "Replay queried an unexpected symbol.");
                    Assert(orderId == fixture.OrderId, "Replay queried an unexpected order.");
                    confirmedReads++;
                    return new BinanceOrderResult
                    {
                        Success = true, Status = "FILLED", Price = fixture.FillPrice, UpdateTimeMs = fixture.ExitMs
                    };
                };

                ActiveModeResolver.ClearCache();
                try
                {
                    AssertEqual("mainnet_paper", ActiveModeResolver.Resolve(profileRoot), "Isolated mock routing branch did not activate.");
                    new EdgeLibraryDecisionRuntime(composition.Store).RunEdgeLibraryDecisionCycle(paths, firstGateway, market, new ExecutionSessionState());
                    Assert(confirmedReads == 1, "The confirmed exit must be read once.");
                    Assert(firstGateway.PlacementAttempts == 0, "The confirmed exit must never trigger a new order.");
                    Assert(market.FundingRequested == 1 && market.MarkPricesRequested >= 1,
                        "Exit reconciliation must reach mark prices when funding is absent.");
                    AssertReplayLedger(paths.RuntimeLiveRoot, ledgerPath, fixture);
                    string journalPath = Path.Combine(paths.RuntimeLiveRoot, "closed_trades.jsonl");
                    string firstHash = ReplayJournalHash(journalPath);

                    ActiveModeResolver.ClearCache();
                    ActiveModeResolver.Resolve(profileRoot);
                    var restartedGateway = new RefusingTradingGateway { MarginBalanceUsdt = 300m };
                    int restartedReads = 0;
                    restartedGateway.ReadOrder = (symbol, orderId) =>
                    {
                        restartedReads++;
                        return new BinanceOrderResult();
                    };
                    new EdgeLibraryDecisionRuntime(composition.Store).RunEdgeLibraryDecisionCycle(paths, restartedGateway, market, new ExecutionSessionState());
                    Assert(restartedGateway.PlacementAttempts == 0 && restartedReads == 0,
                        "Restart must not query or place the already settled order.");
                    AssertReplayLedger(paths.RuntimeLiveRoot, ledgerPath, fixture);
                    AssertEqual(firstHash, ReplayJournalHash(journalPath), "Restart must leave the settled journal unchanged.");
                    return firstHash;
                }
                finally
                {
                    ActiveModeResolver.ClearCache();
                    ActiveModeResolver.Resolve(composition.Paths.SecretsRoot);
                }
            }
            finally
            {
                RobustDelete(root);
            }
        }

        private static void AssertReplayLedger(string runtimeRoot, string ledgerPath, ClosedFillFixture fixture)
        {
            var ledger = EdgeLedger.Load(ledgerPath, 0m);
            Assert(!ledger.LoadFailed && ledger.ClosedCount == 1 && ledger.Open.Count == 0,
                "Replay must settle exactly one open position.");
            Assert(ledger.Realized == fixture.ExpectedRealizedUsd, "Ledger PnL must use the confirmed fill and round-trip maker fees.");
            var trades = EdgeLedger.ReadClosedTrades(runtimeRoot);
            Assert(trades.Count == 1 && trades[0].ExitMs == fixture.ExitMs && trades[0].ExitPrice == fixture.FillPrice
                && trades[0].RealizedPnl == fixture.ExpectedRealizedUsd, "Replay journal must record the single expected fill.");
            var chain = EdgeLedger.VerifyClosedTradeChain(runtimeRoot);
            Assert(chain.Verified && chain.TotalLines == 1, "The closed-trade journal chain must verify.");
        }

        private static string ReplayJournalHash(string path)
        {
            using (var hash = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
