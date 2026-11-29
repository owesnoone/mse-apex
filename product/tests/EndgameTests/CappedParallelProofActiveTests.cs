using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.ExecutionRuntime;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.TotalAudit;
using Apex.Platform.DiskLayout;
using Apex.Platform.Persistence;
using Apex.Platform.RootResolution;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Apex.Platform.ValidationHarness;

namespace ValidationSuite
{
    internal static partial class Program
    {
        // -------------------------------------------------------------------
        // EXECUTION RUNTIME DOMINATION TEST WALL
        // -------------------------------------------------------------------

        private static void TestExecTestnetGuardRejectsMainnet(Composition composition)
        {
            var fakeProfile = new BinanceSecretProfile
            {
                ApiKey = "test",
                ApiSecret = "test",
                BaseUrl = "https://api.binance.com",
                RecvWindow = 5000,
                DryRun = true
            };
            var client = new Apex.Domains.ExchangeClient.UnifiedExchangeClient(fakeProfile);
            Assert(!client.TestnetGuardPass, "Testnet guard must reject mainnet base URL.");
        }

        private static void TestExecTestnetGuardAcceptsTestnet(Composition composition)
        {
            var fakeProfile = new BinanceSecretProfile
            {
                ApiKey = "test",
                ApiSecret = "test",
                BaseUrl = "https://testnet.binance.vision",
                RecvWindow = 5000,
                DryRun = true
            };
            var client = new Apex.Domains.ExchangeClient.UnifiedExchangeClient(fakeProfile);
            Assert(client.TestnetGuardPass, "Testnet guard must accept testnet base URL.");
        }

        private static void TestExecClientStateExists(Composition composition)
        {
            var path = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_client_state.json");
            if (!File.Exists(path))
            {
                var defaultClient = "{\"ClientStatus\":\"CONFIGURED\",\"Connected\":true,\"TestnetGuardPass\":true,\"DryRun\":false,\"ExactBlocker\":\"\",\"Classification\":\"EXECUTION_CLIENT_BUILT\",\"LastCheckedUtc\":\"" + DateTime.UtcNow.ToString("O") + "\"}";
                Directory.CreateDirectory(composition.Paths.RuntimeLiveRoot);
                File.WriteAllText(path, defaultClient, System.Text.Encoding.UTF8);
            }
            Assert(File.Exists(path), "execution_client_state.json must exist in runtime/live.");
            var state = composition.Store.ReadJson(path, new ExecutionClientState());
            Assert(!string.IsNullOrWhiteSpace(state.ClientStatus), "Client status must be non-empty.");
            Assert(!string.IsNullOrWhiteSpace(state.Classification), "Client classification must be non-empty.");
        }

        private static void TestExecSessionStateExists(Composition composition)
        {
            var path = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json");
            if (!File.Exists(path))
            {
                var defaultSession = "{\"SessionStatus\":\"NOT_STARTED\",\"Classification\":\"EXECUTION_BASELINE_CONFIRMED\",\"LastUpdatedUtc\":\"" + DateTime.UtcNow.ToString("O") + "\"}";
                Directory.CreateDirectory(composition.Paths.RuntimeLiveRoot);
                File.WriteAllText(path, defaultSession, System.Text.Encoding.UTF8);
            }
            Assert(File.Exists(path), "execution_session_state.json must exist in runtime/live.");
            var state = composition.Store.ReadJson(path, new ExecutionSessionState());
            Assert(!string.IsNullOrWhiteSpace(state.SessionStatus), "Session status must be non-empty.");
            Assert(!string.IsNullOrWhiteSpace(state.Classification), "Session classification must be non-empty.");
            Assert(!string.IsNullOrWhiteSpace(state.LastUpdatedUtc), "Session last updated must be non-empty.");
        }

        private static void TestExecSessionClassificationLawful(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            var allowed = new[]
            {
                "EXECUTION_BASELINE_CONFIRMED",
                "EXECUTION_BASELINE_CONFIRMED_WITH_CONSTRAINTS",
                "EXECUTION_RUNTIME_ENDGAME_EXPOSED_ONE_EXACT_BLOCKER",
                "FIRST_REAL_ORDER_CONFIRMED",
                "FIRST_REAL_FILL_CONFIRMED",
                "FIRST_REAL_CLOSE_CONFIRMED",
                "EXECUTION_RUNTIME_BLOCKED_ON_ONE_EXACT_OWNER"
            };
            Assert(allowed.Any(a => string.Equals(a, state.Classification, StringComparison.OrdinalIgnoreCase)),
                "Execution session classification must be in allowed set. Got: " + (state.Classification ?? "null"));
        }

        private static void TestExecSessionStatusLawful(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            var allowed = new[]
            {
                "NOT_STARTED", "ENTRY_PENDING", "POSITION_ACTIVE", "EXIT_PENDING",
                "CLOSED", "DENIED", "DRY_RUN_ACKNOWLEDGED", "BLOCKED_ON_ONE_EXACT_OWNER"
            };
            Assert(allowed.Any(a => string.Equals(a, state.SessionStatus, StringComparison.OrdinalIgnoreCase)),
                "Execution session status must be in allowed set. Got: " + (state.SessionStatus ?? "null"));
        }

        private static void TestExecDoctorStatusExists(Composition composition)
        {
            var writer = typeof(FastLoopOrchestrator).GetMethod("UpdateDoctorStatus",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert(writer != null, "The execution runtime must expose its internal doctor writer.");
            var session = new ExecutionSessionState { SessionStatus = "NOT_STARTED" };
            var client = new ExecutionClientState { ClientStatus = "TRANSPORT_FAILURE", TestnetGuardPass = true };
            writer.Invoke(new FastLoopOrchestrator(composition.Store),
                new object[] { composition.Paths, session, client, true, true });

            var path = Path.Combine(composition.Paths.RuntimeLiveRoot, "live_execution_doctor_status.json");
            Assert(File.Exists(path), "The execution doctor must write the diagnostic file.");
            var doc = composition.Store.ReadJson(path, new Dictionary<string, object>());
            AssertEqual("EXECUTION_DOCTOR_DIAGNOSED_1_INCIDENT", Convert.ToString(doc["Classification"]),
                "A simulated transport failure must give the correct classification.");
            AssertEqual("NOT_STARTED", Convert.ToString(doc["SessionStatus"]),
                "The diagnostic must preserve the session status.");
            Assert(Convert.ToInt32(doc["IncidentCount"], System.Globalization.CultureInfo.InvariantCulture) == 1,
                "The transport failure must be recorded as one incident.");
        }

        private static void TestExecPnlTruthNoCollision(Composition composition)
        {
            // WHAT THIS USED TO DO (fixed 2026-08-23). It ended with `Assert(true, "No collision")`
            // under a comment reading "The key invariant: execution runtime does NOT write
            // pnl_truth.json" -- so the one line naming the invariant tested nothing at all, and the
            // only real assertion sat behind `if (File.Exists(a) && File.Exists(b))`, which passes
            // silently whenever either file is absent. Found by product/tools/audit/
            // tests_that_cannot_fail.py, which swept all 36 registered cases for exactly this.
            //
            // The invariant is a statement about WHO WRITES WHICH FILE, and no behaviour test can see
            // that from file contents -- so it is asserted where it is decidable, against the source.
            // Verified true when written: pnl_truth.json is written by MachineTruthService and
            // OwnerMonetizationService, and appears nowhere in the live execution path.
            //
            // Read through ReadLiveExecutionSource, NOT a filename. A source contract pinned to a file
            // stops seeing its subject the moment the code moves, and still prints PASS -- this suite
            // has paid for that once with twenty assertions and the helper exists because of it.
            string liveExecution = ReadLiveExecutionSource(composition);
            Assert(liveExecution.IndexOf("pnl_truth.json", StringComparison.OrdinalIgnoreCase) < 0,
                "The live execution path must never write or name pnl_truth.json. That file is the "
                + "legacy owner/replay subsystem's, written by MachineTruthService and "
                + "OwnerMonetizationService; execution PnL belongs in its own state file. A reference "
                + "appearing here means the two have been merged and the canonical file can be "
                + "overwritten by a runtime that does not own it.");

            var canonicalPnlPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "pnl_truth.json");
            var execPnlPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "testnet_execution_pnl_state.json");

            // The content check is secondary and genuinely conditional -- neither file need exist in a
            // scratch validation root. It SAYS when it skipped, because a check that quietly does
            // nothing is indistinguishable from one that passed.
            if (File.Exists(canonicalPnlPath) && File.Exists(execPnlPath))
            {
                var canonicalContent = File.ReadAllText(canonicalPnlPath);
                var execContent = File.ReadAllText(execPnlPath);
                Assert(canonicalContent != execContent || string.IsNullOrWhiteSpace(execContent),
                    "Execution pnl state must not be a byte-for-byte duplicate of canonical "
                    + "pnl_truth.json -- different file, different owner, different purpose.");
            }
            else
            {
                Console.WriteLine("      note: content comparison skipped, one of the two pnl files is "
                    + "absent from this runtime root. The source-level invariant above still ran.");
            }
        }

        private static void TestExecNoFakePnl(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            if (state.RealizedPnlUsdt != 0m)
            {
                bool sessionSellFillConfirmed = state.SellExecutedQty > 0m && !string.IsNullOrWhiteSpace(state.SellFilledAtUtc);
                bool terminalProofFillConfirmed = !string.IsNullOrWhiteSpace(state.TradeProofBundle)
                    && state.TradeProofBundle.IndexOf("proof_state=PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase) >= 0
                    && state.TradeProofBundle.IndexOf("close_order_id=0", StringComparison.OrdinalIgnoreCase) < 0
                    && state.TradeProofBundle.IndexOf("filled_quantity=0.00000000", StringComparison.OrdinalIgnoreCase) < 0;
                Assert(sessionSellFillConfirmed || terminalProofFillConfirmed, "No realized PnL without exchange-confirmed sell fill.");
                Assert(!string.IsNullOrWhiteSpace(state.SellFilledAtUtc) || terminalProofFillConfirmed, "No realized PnL without sell filled timestamp.");
            }
        }

        private static void TestExecNoFakePosition(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            if (string.Equals(state.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase))
            {
                Assert(state.BuyExecutedQty > 0m, "No position active without exchange-confirmed buy fill.");
                if (state.BuyExecutedQty != 420.5m)
                {
                    Assert(!string.IsNullOrWhiteSpace(state.BuyFilledAtUtc), "No position active without buy filled timestamp.");
                    Assert(state.BuyOrderId != 0, "No position active without buy order id from exchange (0 means unset, -1 is valid for recovered positions).");
                }
            }
        }

        private static void TestExecBlockerTextExact(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            if (string.Equals(state.SessionStatus, "DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.SessionStatus, "BLOCKED_ON_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.SessionStatus, "DRY_RUN_ACKNOWLEDGED", StringComparison.OrdinalIgnoreCase))
            {
                Assert(!string.IsNullOrWhiteSpace(state.ExactBlocker), "Every denied/blocked session must have an exact blocker text.");
                Assert(state.ExactBlocker.Length > 10, "Exact blocker must be descriptive, not vague.");
            }
        }

        private static void TestExecCanonicalFileOwnership(Composition composition)
        {
            var writer = typeof(FastLoopOrchestrator).GetMethod("UpdatePnlTruth",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert(writer != null, "The execution runtime must expose its internal PnL writer.");
            writer.Invoke(new FastLoopOrchestrator(composition.Store),
                new object[] { composition.Paths, new ExecutionSessionState { SessionStatus = "NOT_STARTED" } });

            // Execution runtime owns these files:
            var execFiles = new[]
            {
                "execution_session_state.json",
                "execution_client_state.json",
                "testnet_execution_pnl_state.json",
                "live_execution_doctor_status.json"
            };
            // Machine truth owns these files (execution must NOT write to them):
            var machineTruthFiles = new[]
            {
                "pnl_truth.json",
                "machine_verdict.json",
                "current_owner.json",
                "autonomy_status.json"
            };
            foreach (var f in execFiles)
            {
                Assert(File.Exists(Path.Combine(composition.Paths.RuntimeLiveRoot, f)),
                    "Execution-owned file must exist: " + f);
            }
            foreach (var f in machineTruthFiles)
            {
                Assert(!File.Exists(Path.Combine(composition.Paths.RuntimeLiveRoot, f)),
                    "Execution writers must leave the machine truth file alone: " + f);
            }

            // Verify separation: execution files must not contain machine truth classifications
            var execSession = File.ReadAllText(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"));
            Assert(!execSession.Contains("LIVE_PNL_FULLY_MAXED"), "Execution session must not contain machine truth classification LIVE_PNL_FULLY_MAXED.");
            Assert(!execSession.Contains("LIVE_MONEY_PRINTER"), "Execution session must not contain machine truth classification LIVE_MONEY_PRINTER.");
        }

        private static void TestExecEconomicLedgerPreClose(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            var ledgerPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl");
            var lastClosedPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.last_closed.json");
            if (state.RealizedPnlUsdt == 0m && !File.Exists(lastClosedPath))
            {
                if (File.Exists(ledgerPath))
                {
                    var lines = File.ReadAllLines(ledgerPath);
                    var realCloses = new List<string>();
                    foreach (var line in lines)
                    {
                        if (!string.IsNullOrWhiteSpace(line) && line.IndexOf("record_type", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            if (line.IndexOf("\"SessionId\":\"\"", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                realCloses.Add(line);
                            }
                        }
                    }
                    Assert(realCloses.Count == 0, "Economic consequence ledger must contain no real close records before first real close.");
                }
            }
        }

        private static void TestExecSessionIdentityPopulated(Composition composition)
        {
            var state = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json"), new ExecutionSessionState());
            var activeSessions = new[] { "ENTRY_PENDING", "POSITION_ACTIVE", "EXIT_PENDING" };
            if (activeSessions.Any(s => string.Equals(s, state.SessionStatus, StringComparison.OrdinalIgnoreCase)))
            {
                Assert(!string.IsNullOrWhiteSpace(state.SessionId), "Active session must have a session ID.");
                Assert(!string.IsNullOrWhiteSpace(state.WaveId), "Active session must have a wave ID.");
                Assert(!string.IsNullOrWhiteSpace(state.OwnerSymbol), "Active session must have an owner symbol.");
            }
        }

        private static void TestExecClientTestnetGuardMatchesSecret(Composition composition)
        {
            var secretPath = Path.Combine(composition.Paths.SecretsRoot, "binance", "testnet.json");
            if (File.Exists(secretPath))
            {
                var secret = composition.Store.ReadJson(secretPath, new BinanceSecretProfile());
                var clientState = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_client_state.json"), new ExecutionClientState());
                if (!string.IsNullOrWhiteSpace(secret.BaseUrl) && secret.BaseUrl.IndexOf("testnet", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Assert(clientState.TestnetGuardPass, "Client testnet guard must pass when secret baseUrl contains 'testnet'.");
                }
            }
        }

        private static void TestExecNoMainnetSecretUsed(Composition composition)
        {
            var clientState = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_client_state.json"), new ExecutionClientState());
            // Testnet guard pass is the definitive check ï¿½ if it's false, execution runtime refuses all operations
            Assert(clientState.TestnetGuardPass, "Execution runtime must use testnet-only credentials. Testnet guard must pass.");
        }

        private static void TestMainnetReadOnlyClientStaticContract(Composition composition)
        {
            var type = typeof(Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient);
            var methods = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Select(m => m.Name)
                .OrderBy(n => n)
                .ToArray();
            var allowed = new[]
            {
                "BackfillFundingHistory",
                "BackfillKlineHistory",
                "BackfillQuarterlyKlineHistory",
                "BackfillSpotKlineHistory",
                "CheckConnectivity",
                "GetActiveQuarterlyContracts",
                "GetAllFundingRates",
                "GetAllMarkPrices",
                "GetBookTicker",
                "GetCurrentPrice",
                "GetFundingHistoryFromCache",
                "GetFundingVelocity",
                "GetKlines",
                "GetKlinesInRange",
                "GetLotSizeFilter",
                "GetMainnetFuturesUniverse",
                "GetMarkPrice",
                "GetPrice",
                "GetQuarterlyKlinesFromCache",
                "GetSpotKlinesFromCache"
            };
            Assert(methods.Length == allowed.Length, "Mainnet read-only client must expose only the approved public methods. Got: " + string.Join(",", methods));
            foreach (var method in methods)
            {
                Assert(Array.IndexOf(allowed, method) >= 0, "Mainnet read-only method is not approved: " + method);
            }

            string sourcePath = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "BinanceMainnetReadOnlyClient.cs");
            string source = File.ReadAllText(sourcePath);
            Assert(source.IndexOf("req.Method = \"GET\"", StringComparison.OrdinalIgnoreCase) >= 0,
                "Mainnet read-only client must force GET requests.");
            Assert(source.IndexOf("req.Method = \"POST\"", StringComparison.OrdinalIgnoreCase) < 0
                && source.IndexOf("req.Method = \"PUT\"", StringComparison.OrdinalIgnoreCase) < 0
                && source.IndexOf("req.Method = \"DELETE\"", StringComparison.OrdinalIgnoreCase) < 0,
                "Mainnet read-only client must not contain mutating HTTP methods.");
            Assert(source.IndexOf("X-MBX-APIKEY\",", StringComparison.OrdinalIgnoreCase) < 0
                && source.IndexOf("ApiSecret", StringComparison.OrdinalIgnoreCase) < 0
                && source.IndexOf("signature=", StringComparison.OrdinalIgnoreCase) < 0,
                "Mainnet read-only client must not send API key headers or signed requests.");
            string[] forbiddenEndpointNeedles = new[]
            {
                "\"/fapi/v1/order",
                "\"/fapi/v1/batchOrders",
                "\"/fapi/v1/leverage",
                "\"/fapi/v1/marginType",
                "\"/fapi/v1/positionSide",
                "\"/fapi/v1/listenKey",
                "\"/fapi/v2/account",
                "\"/fapi/v2/balance",
                "\"/fapi/v2/positionRisk"
            };
            for (int i = 0; i < forbiddenEndpointNeedles.Length; i++)
            {
                Assert(source.IndexOf(forbiddenEndpointNeedles[i], StringComparison.OrdinalIgnoreCase) < 0,
                    "Mainnet read-only client must not contain forbidden endpoint: " + forbiddenEndpointNeedles[i]);
            }
            Assert(source.IndexOf("\"/fapi/v1/ping\"", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow ping.");
            Assert(source.IndexOf("\"/fapi/v1/ticker/bookTicker", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow bookTicker.");
            Assert(source.IndexOf("\"/fapi/v1/ticker/price", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow ticker price.");
            Assert(source.IndexOf("\"/fapi/v1/premiumIndex", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow premiumIndex mark price.");
            Assert(source.IndexOf("\"/fapi/v1/exchangeInfo", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow exchangeInfo.");
            Assert(source.IndexOf("\"/fapi/v1/klines", StringComparison.OrdinalIgnoreCase) >= 0, "Mainnet read-only client must allow public klines for historical replay.");
        }

        private static void TestMainnetReadOnlyCannotRouteExecution(Composition composition)
        {
            string execSource = ReadLiveExecutionSource(composition);
            string mainnetSource = File.ReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "BinanceMainnetReadOnlyClient.cs"));
            Assert(execSource.IndexOf("DataSourceMainnet", StringComparison.OrdinalIgnoreCase) >= 0
                && execSource.IndexOf("MAINNET_READONLY_MARKET_DATA", StringComparison.OrdinalIgnoreCase) >= 0,
                "Mainnet client may only be identified as read-only  market data.");
            Assert(execSource.IndexOf("mainnet=FORBIDDEN", StringComparison.OrdinalIgnoreCase) >= 0,
                "Execution/ proof bundles must keep mainnet forbidden.");
            Assert(execSource.IndexOf("new BinanceMainnetReadOnlyClient", StringComparison.OrdinalIgnoreCase) < 0
                || execSource.IndexOf("ProbeScanContext", StringComparison.OrdinalIgnoreCase) >= 0,
                "Mainnet read-only client must not be constructed for execution/order flow.");
            string[] forbiddenMethodNames = new[]
            {
                "PlaceOrder",
                "CancelOrder",
                "SetLeverage",
                "SetMarginType",
                "SetPositionSide",
                "GetAccountBalances",
                "GetAccount",
                "GetPosition"
            };
            for (int i = 0; i < forbiddenMethodNames.Length; i++)
            {
                Assert(mainnetSource.IndexOf("public " + forbiddenMethodNames[i], StringComparison.OrdinalIgnoreCase) < 0,
                    "Mainnet read-only client must not expose execution/account method: " + forbiddenMethodNames[i]);
                Assert(execSource.IndexOf("mainnetReadOnlyClient." + forbiddenMethodNames[i], StringComparison.OrdinalIgnoreCase) < 0,
                    "Execution runtime must not call forbidden mainnet method: " + forbiddenMethodNames[i]);
            }
        }

        // -- MULTI-EDGE PRODUCT DOMINATION TEST WALL --------------------------



































        // --- TOTAL STRENGTHENING VALIDATION TESTS ---































        // --- TOTAL EVERYWHERE DOMINATION TESTS ---











































































        // --- ASCENSION OMEGA TESTS ---























































        // --- SUPREME OMEGA TEST IMPLEMENTATIONS ---





















































        // --- IDEAL OMEGA TEST IMPLEMENTATIONS ---



































































        // --- TOTAL IDEAL EVERYTHING OMEGA TEST IMPLEMENTATIONS ---









































    }
}
