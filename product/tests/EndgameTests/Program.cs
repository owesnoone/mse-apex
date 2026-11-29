using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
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
        // PERFORMANCE (2026-08-12). Both this method and CachedReadAllText below are called by dozens
        // of tests across the suite -- PermanentAutonomySourceStringTests.cs alone calls
        // ReadSplitSource 22 times for "FastLoopOrchestrator*.cs" (24 files, 76,964 lines) and
        // CachedReadAllText 33 times, several of them on MachineTruthService.cs (9,594 lines). Neither
        // cached anything despite the name -- ReadSplitSource re-globbed the directory and
        // re-concatenated the full text every call, and CachedReadAllText (see below) was a bare
        // File.ReadAllText. Same class of problem hunt.py's own docstring already measured and fixed
        // in the Python research tooling tonight (loading dominated screening time by ~130x); the C#
        // test suite had the identical shape and had never been fixed. This is why
        // PermanentAutonomyTZBatch alone took 41.7s in the last standalone run.
        private static readonly Dictionary<string, string> s_splitSourceCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // THE LIVE EXECUTION SOURCE, wherever it lives. Until 2026-08-18 every source contract in this
        // suite spelled this as the glob "FastLoopOrchestrator*.cs", which silently equated "the live
        // execution path" with "files whose name starts with FastLoopOrchestrator". When the money path
        // was lifted into EdgeLibraryDecisionRuntime.cs, twenty assertions stopped seeing the code they
        // exist to guard -- and two of them failed loudly, which is the only reason this was noticed
        // rather than quietly becoming twenty tests that assert nothing.
        //
        // A source contract must name the PROPERTY it guards, not the filename that happened to hold it.
        // Anything added to the live execution path belongs in this list on the day it is added; a new
        // file that escapes it is a guard that has stopped guarding while still reporting PASS.
        // IT FINDS THE FILES, IT DOES NOT LIST THEM -- AND THAT IS THE FOURTH ATTEMPT AT THIS.
        //
        // First it was the glob "FastLoopOrchestrator*.cs", which stopped seeing the money path the day
        // it moved to EdgeLibraryDecisionRuntime.cs. Then it was a hand-maintained list, which was
        // forgotten when CandidateClassificationRuntime appeared, lost in a revert, and forgotten again
        // for the four runtimes after that. A list that must be remembered is a list that will be
        // forgotten, and the failure mode is the dangerous one: an assertion that no longer sees the
        // code it names still prints PASS.
        //
        // So it is discovered. Every lifted runtime is a NESTED class of FastLoopOrchestrator, so its
        // file necessarily declares `class FastLoopOrchestrator` -- and so does every partial. One
        // sibling class predates that convention and is named explicitly; anything nested arrives on
        // its own.
        private static readonly string[] LiveExecutionSiblingFiles = new[]
        {
            "EdgeLibraryDecisionRuntime.cs",
        };

        // THE JOINED RESULT IS CACHED, AND THE FIRST VERSION OF THIS WAS NOT.
        //
        // CachedReadAllText caches each FILE, which is why this looked free. It is not: the join builds
        // a ~4 MB string, this is called 25 times across the suite, and every assertion then runs
        // IndexOf over the whole of it. Measured: PermanentAutonomyTZBatch went 46,983 ms -> 103,238 ms
        // when the hand-maintained list was replaced by this directory scan, and the scan was not the
        // cost -- the re-joining was. ReadSplitSource has had s_splitSourceCache for exactly this
        // reason and the lesson did not travel with the rewrite.
        private static string s_liveExecutionSource;
        private static string s_liveExecutionKey;

        private static string ReadLiveExecutionSource(Composition composition)
        {
            string dir = Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient");
            var files = Directory.GetFiles(dir, "*.cs").OrderBy(p => p, StringComparer.Ordinal).ToArray();

            // Key on every candidate file's identity AND its stamp, so an edit mid-run invalidates.
            var key = new System.Text.StringBuilder(dir);
            foreach (string path in files)
            {
                var info = new FileInfo(path);
                key.Append('|').Append(path).Append(':')
                   .Append(info.LastWriteTimeUtc.Ticks).Append(':').Append(info.Length);
            }

            string keyText = key.ToString();
            if (s_liveExecutionKey == keyText && s_liveExecutionSource != null)
            {
                return s_liveExecutionSource;
            }

            var parts = new List<string>();
            foreach (string path in files)
            {
                string text = CachedReadAllText(path);
                string name = Path.GetFileName(path);
                if (text.IndexOf("class FastLoopOrchestrator", StringComparison.Ordinal) >= 0
                    || LiveExecutionSiblingFiles.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    parts.Add(text);
                }
            }

            Assert(parts.Count >= 30,
                "ReadLiveExecutionSource found only " + parts.Count + " files of live execution source. "
                + "Every source contract in this suite reads through it, so an under-count here does not "
                + "fail those assertions -- it makes them pass while seeing nothing.");

            s_liveExecutionSource = string.Join(Environment.NewLine, parts.ToArray());
            s_liveExecutionKey = keyText;
            return s_liveExecutionSource;
        }

        private static string ReadSplitSource(Composition composition, string rootSegment, string domainSegment, string pattern)
        {
            string directory = Path.Combine(composition.Paths.SourceRoot, rootSegment, domainSegment);
            string cacheKey = directory + "|" + pattern;
            string cached;
            if (s_splitSourceCache.TryGetValue(cacheKey, out cached))
                return cached;
            string result = string.Join(Environment.NewLine, Directory.GetFiles(directory, pattern).OrderBy(path => path).Select(path => CachedReadAllText(path)).ToArray());
            s_splitSourceCache[cacheKey] = result;
            return result;
        }

        // Extracts one method's full text (signature through its matching closing brace) out of a
        // concatenated multi-file source blob, so order-sensitive checks can be scoped to a single
        // method body instead of the whole blob. This makes the check immune to which physical file
        // (and therefore where in Directory.GetFiles' sort order) the method ends up living in --
        // splitting FastLoopOrchestrator.cs into domain files must never require touching these checks.
        // Braces inside string/char literals and comments are skipped so embedded JSON/text with { }
        // doesn't desync the depth count.
        private static string ExtractMethodBody(string source, string signaturePrefix)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(signaturePrefix))
                return string.Empty;
            int start = source.IndexOf(signaturePrefix, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return string.Empty;
            int braceStart = source.IndexOf('{', start);
            if (braceStart < 0)
                return string.Empty;

            int depth = 0;
            int i = braceStart;
            int n = source.Length;
            while (i < n)
            {
                char c = source[i];
                if (c == '/' && i + 1 < n && source[i + 1] == '/')
                {
                    int nl = source.IndexOf('\n', i);
                    i = nl < 0 ? n : nl + 1;
                    continue;
                }
                if (c == '/' && i + 1 < n && source[i + 1] == '*')
                {
                    int close = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 ? n : close + 2;
                    continue;
                }
                if (c == '@' && i + 1 < n && source[i + 1] == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (source[i] == '"')
                        {
                            if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    while (i < n)
                    {
                        if (source[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (source[i] == '"') { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n)
                    {
                        if (source[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (source[i] == '\'') { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(start, i - start + 1);
                }
                i++;
            }
            return source.Substring(start);
        }

        internal static string CategoryFilter = null;
        internal static string NameFilter = null;
        internal static bool FastMode = false;

        private static int Main(string[] args)
        {
            try
            {
                System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
            }
            catch { }

            Environment.SetEnvironmentVariable("APEX_VALIDATION", "1");
            Environment.SetEnvironmentVariable("APEX_MOCK_EXCHANGE", "true");
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--category", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        CategoryFilter = args[++i];
                    }
                    else if (string.Equals(args[i], "--filter", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        NameFilter = args[++i];
                    }
                    else if (string.Equals(args[i], "--fast", StringComparison.OrdinalIgnoreCase))
                    {
                        FastMode = true;
                    }
                }
            }

            var composition = BuildComposition();
            var snapshot = CaptureRuntimeSnapshot(composition);

            string ledgerPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl");
            string ledgerSecPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "live_economic_consequence_ledger.secondary.jsonl");
            string totalStrenPath = Path.Combine(composition.Paths.RuntimeProofsRoot, "total_strengthening_analytics.json");
            string brutalPath = Path.Combine(composition.Paths.RuntimeProofsRoot, "brutal_economic_analytics.json");

            string originalLedger = File.Exists(ledgerPath) ? File.ReadAllText(ledgerPath) : null;
            string originalSecLedger = File.Exists(ledgerSecPath) ? File.ReadAllText(ledgerSecPath) : null;
            string originalTotalStren = File.Exists(totalStrenPath) ? File.ReadAllText(totalStrenPath) : null;
            string originalBrutal = File.Exists(brutalPath) ? File.ReadAllText(brutalPath) : null;

            try
            {
                string mockData = "{\"SessionId\":\"mock-btc-1\",\"WaveId\":\"wave-20260625-2000\",\"OwnerSymbol\":\"BTCUSDT\",\"EntryPrice\":60000.0,\"ExitPrice\":60100.0,\"EntryQty\":0.1,\"ExitQty\":0.1,\"RealizedPnlUsdt\":10.0,\"RealizedPnlPct\":0.0016,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"ClosedAtUtc\":\"2026-06-25T20:05:00.0000000Z\",\"RecordedAtUtc\":\"2026-06-25T20:05:00.0000000Z\"}\n" +
                                  "{\"SessionId\":\"mock-eth-1\",\"WaveId\":\"wave-20260625-2000\",\"OwnerSymbol\":\"ETHUSDT\",\"EntryPrice\":3500.0,\"ExitPrice\":3510.0,\"EntryQty\":1.0,\"ExitQty\":1.0,\"RealizedPnlUsdt\":10.0,\"RealizedPnlPct\":0.0028,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"ClosedAtUtc\":\"2026-06-25T20:10:00.0000000Z\",\"RecordedAtUtc\":\"2026-06-25T20:10:00.0000000Z\"}\n" +
                                  "{\"SessionId\":\"mock-sol-1\",\"WaveId\":\"wave-20260625-2000\",\"OwnerSymbol\":\"SOLUSDT\",\"EntryPrice\":150.0,\"ExitPrice\":151.0,\"EntryQty\":10.0,\"ExitQty\":10.0,\"RealizedPnlUsdt\":10.0,\"RealizedPnlPct\":0.0066,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"ClosedAtUtc\":\"2026-06-25T20:15:00.0000000Z\",\"RecordedAtUtc\":\"2026-06-25T20:15:00.0000000Z\"}\n" +
                                  "{\"SessionId\":\"mock-btc-2\",\"WaveId\":\"wave-20260625-2000\",\"OwnerSymbol\":\"BTCUSDT\",\"EntryPrice\":60000.0,\"ExitPrice\":59900.0,\"EntryQty\":0.1,\"ExitQty\":0.1,\"RealizedPnlUsdt\":-10.0,\"RealizedPnlPct\":-0.0016,\"CloseReason\":\"STOP_LOSS\",\"ClosedAtUtc\":\"2026-06-25T20:20:00.0000000Z\",\"RecordedAtUtc\":\"2026-06-25T20:20:00.0000000Z\"}\n" +
                                  "{\"SessionId\":\"mock-eth-2\",\"WaveId\":\"wave-20260625-2000\",\"OwnerSymbol\":\"ETHUSDT\",\"EntryPrice\":3500.0,\"ExitPrice\":3520.0,\"EntryQty\":1.0,\"ExitQty\":1.0,\"RealizedPnlUsdt\":20.0,\"RealizedPnlPct\":0.0057,\"CloseReason\":\"TAKE_PROFIT\",\"ClosedAtUtc\":\"2026-06-25T20:25:00.0000000Z\",\"RecordedAtUtc\":\"2026-06-25T20:25:00.0000000Z\"}\n";

                string dir = Path.GetDirectoryName(ledgerPath);
                if (dir != null && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(ledgerPath, mockData);

                if (File.Exists(ledgerSecPath))
                {
                    File.Delete(ledgerSecPath);
                }

                var cases = new List<ValidationCaseResult>();

                cases.Add(RunCase("Path", "hint-based root resolution works", () => TestHintResolution(composition)));
                cases.Add(RunCase("Path", "production root resolution rejects missing hint", () => TestProductionRejectsMissingHint(composition)));
                cases.Add(RunCase("Path", "publish root never becomes repo root", () => TestPublishRootRejected(composition)));
                cases.Add(RunCase("Path", "runtime root never becomes publish root", () => TestRuntimeRootRejected(composition)));
                cases.Add(RunCase("Path", "secret root env override works outside the repo body", () => TestSecretsRootOverride(composition)));
                cases.Add(RunCase("Path", "secret root is rejected under product body", () => TestSecretsRootUnderProductRejected(composition)));
                cases.Add(RunCase("Service", "service topology truth is published honestly", () => TestServiceTopologyTruth(composition)));
                cases.Add(RunCase("Service", "service identity canon rejects duplicates", () => TestDuplicateServiceNamesRejected(composition)));
                cases.Add(RunCase("Publish", "clean publish has hashes and no nested directories", () => TestPublishState(composition)));
                cases.Add(RunCase("Disk", "allowlist enforcement works", () => TestAllowlistEnforcement(composition)));
                cases.Add(RunCase("Disk", "proofs/reports/discovery roots are mode-scoped", () => TestProofsReportsDiscoveryAreModeScoped(composition)));
                cases.Add(RunCase("OneKernel", "aggressive clean architecture modules are present and safety-bound", () => TestAggressiveOneKernelCleanArchitecture(composition)));
                cases.Add(RunCase("External", "secret templates stay placeholder-only", () => TestSecretTemplates(composition)));
                cases.Add(RunCase("External", "external integration report never prints secret values", () => TestExternalIntegrationMasking(composition)));








                // AbsoluteOmegaAllCriteriaFinalDominionClosureTZ / ...FinalTotalAscensionTZ removed
                // 2026-07-30 alongside their phase tests (ExitLifecycleTests.cs) -- see that removal's
                // comment for why.




























                // -- EXECUTION RUNTIME DOMINATION TEST WALL ----------------------
                cases.Add(RunCase("ExecutionRuntime", "ExecutionRuntime total batch check", () => TestExecutionRuntimeBatch(composition)));

                // -- MULTI-EDGE PRODUCT DOMINATION TEST WALL ----------------------

                // Total Strengthening Analytics validation





                cases.Add(RunCase("EdgeDiscovery", "EdgeDiscovery total batch check", () => TestEdgeDiscoveryBatch(composition)));

                cases.Add(RunCase("IntelligenceAscension", "IntelligenceAscension total batch check", () => TestIntelligenceAscensionBatch(composition)));


                // -- Runtime Policy Activation tests ------------------------------
                cases.Add(RunCase("RuntimePolicyActivation", "RuntimePolicyActivation total batch check", () => TestRuntimePolicyActivationBatch(composition)));

                // WAVE 8 TESTS (C103-C110)

                // CHANGE 116 - Wave 116 Maximal Analytics Upgrade






                cases.Add(RunCase("AbsoluteIdealEverywhereTZ", "AbsoluteIdealEverywhereTZ total batch check", () => TestAbsoluteIdealEverywhereTZBatch(composition)));

                cases.Add(RunCase("AbsoluteEndgameIdealityTZ", "AbsoluteEndgameIdealityTZ total batch check", () => TestAbsoluteEndgameIdealityTZBatch(composition)));

                cases.Add(RunCase("AbsoluteFinalTotalIdealityTZ", "AbsoluteFinalTotalIdealityTZ total batch check", () => TestAbsoluteFinalTotalIdealityTZBatch(composition)));

                cases.Add(RunCase("AbsolutePostKillRecoveryTZ", "AbsolutePostKillRecoveryTZ total batch check", () => TestAbsolutePostKillRecoveryTZBatch(composition)));

                // -- AbsoluteMaximumPostKillAscensionTZ (C39-C43) -------------------------
                cases.Add(RunCase("AbsoluteMaximumPostKillAscensionTZ", "AbsoluteMaximumPostKillAscensionTZ total batch check", () => TestAbsoluteMaximumPostKillAscensionTZBatch(composition)));

                cases.Add(RunCase("AbsoluteTotalIdealityTZ", "AbsoluteTotalIdealityTZ total batch check", () => TestAbsoluteTotalIdealityTZBatch(composition)));

                cases.Add(RunCase("AbsoluteHteReductionTZ", "AbsoluteHteReductionTZ total batch check", () => TestAbsoluteHteReductionTZBatch(composition)));

                cases.Add(RunCase("AbsoluteEntryGateTZ", "AbsoluteEntryGateTZ total batch check", () => TestAbsoluteEntryGateTZBatch(composition)));

                cases.Add(RunCase("AbsoluteMoneyCoreTZ", "AbsoluteMoneyCoreTZ total batch check", () => TestAbsoluteMoneyCoreTZBatch(composition)));

                // -- EdgeQuality10AscensionTZ - Phase 18 invariant validation -------------

                cases.Add(RunCase("PermanentAutonomyTZBatch", "PermanentAutonomyTZBatch total batch check", () => TestPermanentAutonomyTZBatch(composition)));
                cases.Add(RunCase("EdgeLibraryFundingHarvestTZ", "EdgeLibraryFundingHarvestTZ total batch check", () => TestEdgeLibraryFundingHarvestBatch(composition)));
                cases.Add(RunCase("EdgeLibraryCashAndCarryTZ", "EdgeLibraryCashAndCarryTZ total batch check", () => TestEdgeLibraryCashAndCarryBatch(composition)));
                cases.Add(RunCase("EdgeLedgerLifecycleTZ", "EdgeLedgerLifecycleTZ total batch check", () => TestEdgeLedgerLifecycleBatch(composition)));
                cases.Add(RunCase("ExecutionIntentTZ", "ExecutionIntentTZ total batch check", () => TestExecutionIntentBatch(composition)));
                cases.Add(RunCase("EdgeLibraryRiskEngineTZ", "EdgeLibraryRiskEngineTZ total batch check", () => TestEdgeLibraryRiskEngineTZBatch(composition)));
                cases.Add(RunCase("MoneyPathCycleTZ", "MoneyPathCycleTZ total batch check", () => TestMoneyPathCycleTZBatch(composition)));
                cases.Add(RunCase("ClosedFillReplay", "offline confirmed-exit replay survives restart", () => TestOfflineClosedFillReplay(composition)));
                cases.Add(RunCase("RuntimeBoundaryTZ", "RuntimeBoundaryTZ total batch check", () => TestRuntimeBoundaryTZBatch(composition)));

                // STAGE H (2026-07-25): these two batches were defined but never registered here --
                // dead test code, silently not running. Found during tonight's legacy teardown when a
                // change that should have tripped TestMassiveDiscoveryBranchAndTierPools didn't.
                // Re-registered so they actually execute; TestMassiveDiscoveryBranchAndTierPools was
                // updated in the same pass to assert the post-retirement reality instead of the
                // pre-retirement "600+ legacy branches" expectation.
                cases.Add(RunCase("WaveDecisionKernelDiscoveryFactory", "WaveDecisionKernelDiscoveryFactory total batch check", () => TestWaveDecisionKernelDiscoveryFactoryBatch(composition)));

                var summary = new ValidationSummary { Cases = cases };
                new ValidationService(composition.Store).Persist(composition.Paths, summary);
                foreach (var validationCase in summary.Cases)
                {
                    Console.WriteLine(string.Format("[{0}] {1}: {2}", validationCase.Category, validationCase.Name, validationCase.Passed ? validationCase.Details : "FAIL"));
                    if (!validationCase.Passed)
                    {
                        Console.WriteLine(validationCase.Details);
                    }
                }

                return summary.Passed ? 0 : 1;
            }
            finally
            {
                if (originalLedger != null)
                {
                    File.WriteAllText(ledgerPath, originalLedger);
                }
                else if (File.Exists(ledgerPath))
                {
                    File.Delete(ledgerPath);
                }

                if (originalSecLedger != null)
                {
                    File.WriteAllText(ledgerSecPath, originalSecLedger);
                }
                else if (File.Exists(ledgerSecPath))
                {
                    File.Delete(ledgerSecPath);
                }

                if (originalTotalStren != null)
                {
                    File.WriteAllText(totalStrenPath, originalTotalStren);
                }
                else if (File.Exists(totalStrenPath))
                {
                    File.Delete(totalStrenPath);
                }

                if (originalBrutal != null)
                {
                    File.WriteAllText(brutalPath, originalBrutal);
                }
                else if (File.Exists(brutalPath))
                {
                    File.Delete(brutalPath);
                }

                RestoreRuntimeSnapshot(snapshot);
            }
        }

        private static Composition BuildComposition()
        {
            var json = new SafeJson();
            var store = new JsonFileStore(json);
            var layout = new CanonicalLayoutService();
            var resolver = new RootResolver(layout);
            var paths = resolver.Resolve(AppDomain.CurrentDomain.BaseDirectory, false);
            layout.EnsureNamedSkeleton(paths);

            return new Composition
            {
                Paths = paths,
                Layout = layout,
                Store = store,
                RootResolver = resolver,
                Allowlist = layout.BuildAllowlist(paths)
            };
        }



















        private static void TestRuntimePolicyActivationBatch(Composition composition)
        {
            TestRuntimePolicyEntryKillListBlocks(composition);
            TestRuntimePolicyEntryEisGateLow(composition);
            TestRuntimePolicyEntryEisGatePass(composition);
            TestRuntimePolicyConcentrationCapBlocks(composition);
            TestRuntimePolicyConcentrationCapAllows(composition);
            TestRuntimePolicyActivationMapClassifiesAll(composition);
            TestRuntimePolicyKillListFromDragSymbol(composition);
            TestRuntimePolicyScaleListFromPredatory(composition);
            TestRuntimePolicySuppressListFromFragile(composition);
            TestRuntimePolicySelfLearningPolicyVerdict(composition);
            TestRuntimePolicyIntrospectionVerdict(composition);
            TestRuntimePolicyInvalidationThresholdTuned(composition);
            TestRuntimePolicyActivationMapKillListActive(composition);
            TestRuntimePolicyStateWrittenToJson(composition);
            TestRuntimePolicyEntryAdmitCleanSymbol(composition);
            TestRuntimePolicyTotalVerdictPopulated(composition);
            TestRuntimePolicySuppressedSymbolDenied(composition);
            TestRuntimePolicyColdStartNoCrash(composition);
            TestRuntimePolicyForbiddenNowAlwaysActive(composition);
            TestRuntimePolicyConcentrationCapThreshold(composition);
            TestC98KillListClearsOwnerContinuity(composition);
            TestC98SuppressListEvictsTierState(composition);
            TestC99MultiEdgeSplit6040(composition);
            TestC100TgCloseShowsLongForBuy(composition);
            TestC100TgCloseShowsShortForSell(composition);
            TestC100PendingEventSideFieldSet(composition);
            TestC101EntryGateActivatesAtMatureEvidence(composition);
            TestC102ActiveAnchorNotForbiddenNow(composition);
            TestC103SecondEdgeProbationActiveVerdict(composition);
            TestC103SecondEdgeSuppressVerdict(composition);
            TestC104WhyLongField(composition);
            TestC104SideDecisionChain(composition);
            TestC104EntryEisClassStrong(composition);
            TestC104EntryEisClassModerate(composition);
            TestC105CaptureEfficiencyZeroPeak(composition);
            TestC105CaptureEfficiencyNegativePnl(composition);
            TestC105TrailingArmStatusNotArmed(composition);
            TestC105TrailingArmStatusArmed(composition);
            TestC107LastOpenSymbolStored(composition);
            TestC107NoMismatchWhenSymbolsMatch(composition);
            TestC107TerminalLedgerOwnerUsesLastOpenSymbol(composition);
            TestC107ActiveLedgerOwnerIgnoresStaleLastOpenSymbol(composition);
            TestC107TerminalCanonicalEdgeClearsStalePilotNext(composition);
            TestC107TerminalProofMemoryBeatsNextCandidateOwner(composition);
            TestC107ActiveProofRootCauseAndModeAreExplicit(composition);
            TestC108TrailingArmedFalse(composition);
            TestC108TrailingArmedTrue(composition);
            TestC109SuppressEscapeMetricsPopulated(composition);
            TestC110SuppressContinuityClear(composition);
            TestC111SplitReform1000SecondaryBlocked(composition);
            TestC111SplitReform1000Allocations(composition);
            TestC113WeakPrimaryExitGate60s(composition);
            TestC113NonWeakPrimaryExitGate120s(composition);
        }



        private static void TestAbsoluteMoneyCoreTZBatch(Composition composition)
        {
            TestMoneyChange63SecondEdgeTruth(composition);
            TestMoneyChange64WeakEntryEradication(composition);
            TestMoneyChange65HteReductionExecution(composition);
            TestMoneyChange66CaptureRecovery(composition);
            TestMoneyChange67EvrConvergenceChain(composition);
            TestMoneyChange68BtcusdtCourt(composition);
            TestMoneyChange69SolReadiness(composition);
            TestMoneyChange70DiscoveryAllocator(composition);
            TestMoneyChange71LocalOperatorFlow(composition);
            TestMoneyChange72TrailingCaptureReality(composition);
            TestMoneyChange73TrailingCaptureResurrection(composition);
            TestMoneyChange74ConcentrationKillResolved(composition);
            TestMoneyChange75SparseHighEvSurgery(composition);
            TestMoneyChange78TrailingGiveback65(composition);
            TestMoneyChange79ThirdEdgeDedup(composition);
            TestMoneyChange80IntelligenceCeiling(composition);
            TestMoneyChange81EntryGateAcknowledgment(composition);
            TestMoneyChange82HoldEnforcementStrong(composition);
            TestMoneyChange83EdgeQualityPoolInclusion(composition);
            TestMoneyChange84RuntimeExplanationKilledExclusion(composition);
            TestMoneyChange85DiscoveryStrong(composition);
            TestMoneyChange86KillPromoteKilledExclusion(composition);
            TestMoneyChange87FragilePositiveEvToHoldList(composition);
            TestMoneyChange88EntryGateStandaloneTrigger(composition);
            TestMoneyChange89InvalidationUsefulActivation(composition);
            TestMoneyChange90TrailingStop75(composition);
        }





        // TestAbsoluteOmegaAllCriteriaFinalDominionClosureTZBatch / ...FinalTotalAscensionTZBatch removed
        // 2026-07-30 -- see the registration-site removal above for why.











        private static void TestExecutionRuntimeBatch(Composition composition)
        {
            string root = Path.Combine(Path.GetTempPath(), "apex_execution_runtime_" + Guid.NewGuid().ToString("N"));
            try
            {
                var paths = BuildSandboxPaths(root);
                paths.SourceRoot = composition.Paths.SourceRoot;
                paths.SecretsRoot = Path.Combine(root, "secrets");
                var sandbox = new Composition { Paths = paths, Store = composition.Store };

                TestExecTestnetGuardRejectsMainnet(sandbox);
                TestExecTestnetGuardAcceptsTestnet(sandbox);
                TestExecClientStateExists(sandbox);
                TestExecSessionStateExists(sandbox);
                TestExecSessionClassificationLawful(sandbox);
                TestExecSessionStatusLawful(sandbox);
                TestExecDoctorStatusExists(sandbox);
                TestExecPnlTruthNoCollision(sandbox);
                TestExecNoFakePnl(sandbox);
                TestExecNoFakePosition(sandbox);
                TestExecBlockerTextExact(sandbox);
                TestExecCanonicalFileOwnership(sandbox);
                TestExecEconomicLedgerPreClose(sandbox);
                TestExecSessionIdentityPopulated(sandbox);
                TestExecClientTestnetGuardMatchesSecret(sandbox);
                TestExecNoMainnetSecretUsed(sandbox);
                TestMainnetReadOnlyClientStaticContract(sandbox);
                TestMainnetReadOnlyCannotRouteExecution(sandbox);
            }
            finally
            {
                RobustDelete(root);
            }
        }

        private static void TestEdgeDiscoveryBatch(Composition composition)
        {
            TestDiscoveryContextScoreOrdering(composition);
            TestPredatorCourtFitMatrixScoring(composition);
            TestEdgeClusterRanking(composition);
            TestNarrowLoopDetection(composition);
            TestCandidateEmitterGating(composition);
            TestExpectationVsRealityGapClassification(composition);
            TestFeedbackLoopNarrowLoopAndVerdict(composition);
            TestExpectationEntryRecordFields(composition);
            TestClusterGradeOrdering(composition);
            TestNarrowLoopAbsoluteVerdict(composition);
        }

        private static void TestIntelligenceAscensionBatch(Composition composition)
        {
            TestIntelligenceAscensionEmptyLedger(composition);
            TestIntelligenceAscensionTrailingStopCloseExact(composition);
            TestIntelligenceAscensionSelfLearningLawfulCount(composition);
            TestIntelligenceAscensionEntryIntelligenceClass(composition);
            TestIntelligenceAscensionPhaseVerdicts(composition);
        }











        private static void TestWaveDecisionKernelDiscoveryFactoryBatch(Composition composition)
        {
            TestMassiveDiscoveryDynamicSymbols(composition);
            TestMassiveDiscoveryFamilies(composition);
            TestMassiveDiscoveryBranchAndTierPools(composition);
            TestMassiveDiscoveryClassifierBundleContracts(composition);
            TestMassiveAccelerationContracts(composition);
        }



        private static void TestAbsoluteIdealEverywhereTZBatch(Composition composition)
        {
            TestAbsoluteIEEisGateColdStartDeniesWeak(composition);
            TestAbsoluteIEEisGateColdStartAdmitsStrong(composition);
            TestAbsoluteIEContextFloorDeniesWeakFit(composition);
            TestAbsoluteIEInvalidationDefaultsTightened(composition);
            TestAbsoluteIEPrimaryMidpointCutLawful(composition);
        }

        private static void TestAbsoluteEndgameIdealityTZBatch(Composition composition)
        {
            TestAbsoluteEndgameChange22MidpointCutThreshold(composition);
            TestAbsoluteEndgameChange23SecondaryWeakEarlyExit(composition);
            TestAbsoluteEndgameChange24PolicyMaturityProven(composition);
            TestAbsoluteEndgameChange24PolicyMaturityEmbryonic(composition);
            TestAbsoluteEndgameChange25EthusdtSuppressed(composition);
            TestAbsoluteEndgameChange26WorstDragSymbolPopulated(composition);
        }

        private static void TestAbsoluteFinalTotalIdealityTZBatch(Composition composition)
        {
            TestAbsoluteFinalTotalIdealityChange27EisSuppressPenalty(composition);
            TestAbsoluteFinalTotalIdealityChange28ConcentrationKillOverride(composition);
            TestAbsoluteFinalTotalIdealityChange29HoldTimeSec(composition);
            TestAbsoluteFinalTotalIdealityChange30SecondaryHoldTimeSec(composition);
            TestAbsoluteFinalTotalIdealityChange31SelfLearningEconomicFields(composition);
            TestAbsoluteFinalTotalIdealityChange32ProfitTruthOverride(composition);
            TestAbsoluteFinalTotalIdealityChange33BreadthDominion(composition);
        }

        private static void TestAbsolutePostKillRecoveryTZBatch(Composition composition)
        {
            TestAbsolutePostKillChange34DeniedSessionNoAnchor(composition);
            TestAbsolutePostKillChange35KillListCandidateFilter(composition);
            TestAbsolutePostKillChange36TierGovernanceMargin(composition);
            TestAbsolutePostKillChange37OwnerPolicyThresholds(composition);
            TestAbsolutePostKillChange38DiscoveryUniverseExpansion(composition);
        }

        private static void TestAbsoluteMaximumPostKillAscensionTZBatch(Composition composition)
        {
            TestAscensionChange39KillListExclusionFromSelfLearning(composition);
            TestAscensionSymbolExpectancyMap(composition);
            TestAscensionBtcusdtProofVerdict(composition);
            TestAscensionEdgeReadinessFromTierState(composition);
            TestAscensionDynamicCapitalFraction(composition);
            TestAscensionChange91InferredKillList(composition);
            TestAscensionChange92ConcentrationKillExclusion(composition);
            TestChange93SecondaryDragThresholdRaised();
        }

        private static void TestAbsoluteTotalIdealityTZBatch(Composition composition)
        {
            TestTotalIdealityOwnerReconciliation(composition);
            TestTotalIdealityHteDeathIntelligence(composition);
            TestTotalIdealityUnifiedEdgePoolAndSecondEdgeActivation(composition);
            TestTotalIdealityEvrConvergence(composition);
            TestTotalIdealityHteExitFamilyClassification(composition);
            TestTotalIdealityExpectedMoveAdequacy(composition);
            TestTotalIdealityCaptureLeakage(composition);
            TestTotalIdealityDiscoveryBreadthAndSlots(composition);
        }

        private static void TestAbsoluteHteReductionTZBatch(Composition composition)
        {
            TestHteReductionHteEnforcementVeto(composition);
            TestHteReductionInvalidationDominance(composition);
            TestHteReductionProfitableExitDominance(composition);
            TestHteReductionEvrConvergencePath(composition);
            TestHteReductionBtcusdtEvidenceCourt(composition);
            TestHteReductionSecondEdgeLiveEvidence(composition);
            TestHteReductionSolReadiness(composition);
            TestHteReductionEntryGatingHardening(composition);
        }

        private static void TestAbsoluteEntryGateTZBatch(Composition composition)
        {
            TestEntryGateChange60Enforcement(composition);
            TestEntryGateChange61InvalidationThreshold(composition);
            TestEntryGateChange62LiveEvrRecovery(composition);
        }







        private static void TestEdgeLibraryFundingHarvestBatch(Composition composition)
        {
            // 1. Parse an inline config and verify the funding_harvest edge fields.
            string json = "{ \"edges\": [ { \"name\": \"funding_harvest\", \"type\": \"FundingHarvest\", "
                + "\"enabled\": true, \"thresholdBps\": 5, \"holdIntervals\": 6, \"catastropheStopBps\": 300, "
                + "\"riskPerTradePct\": 5, \"maxConcurrent\": 20 } ] }";
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(json);
            Assert(lib.Edges.Count == 1, "EdgeLibrary should parse exactly one edge.");
            var e = lib.Edges[0];
            Assert(e.Name == "funding_harvest" && e.Type == "FundingHarvest" && e.Enabled, "Edge identity/enabled parsed wrong.");
            Assert(e.ThresholdBps == 5m && e.HoldIntervals == 6 && e.CatastropheStopBps == 300m && e.RiskPerTradePct == 5m && e.MaxConcurrent == 20,
                "Edge params parsed wrong.");

            // 2. Router: collect the funding by taking the opposite of the paying (crowded) side.
            //    Positive funding -> SHORT; negative -> LONG; |rate| below threshold -> sit out.
            var snapshot = new Dictionary<string, decimal>
            {
                { "BTCUSDT", 0.0006m },   // +6 bps -> SHORT
                { "ETHUSDT", -0.0007m },  // -7 bps -> LONG
                { "SOLUSDT", 0.0003m },   // +3 bps -> below 5bps threshold -> excluded
                { "DOGEUSDT", -0.0009m }  // -9 bps -> LONG
            };
            var decisions = lib.Route(snapshot);
            Assert(decisions.Count == 3, "Router should emit exactly 3 decisions (SOL below threshold excluded). Got " + decisions.Count);
            var byS = decisions.ToDictionary(x => x.Symbol, x => x);
            Assert(!byS.ContainsKey("SOLUSDT"), "Sub-threshold SOL must be excluded.");
            Assert(byS["BTCUSDT"].Side == "SHORT", "Positive funding must collect via SHORT.");
            Assert(byS["ETHUSDT"].Side == "LONG" && byS["DOGEUSDT"].Side == "LONG", "Negative funding must collect via LONG.");
            Assert(byS["BTCUSDT"].RiskPerTradePct == 5m && byS["BTCUSDT"].CatastropheStopBps == 300m && byS["BTCUSDT"].HoldIntervals == 6,
                "Decision must carry the edge's sizing/stop/hold params.");

            // 3. MaxConcurrent cap keeps the highest-|funding| candidates only.
            string capped = "{ \"edges\": [ { \"name\": \"fh\", \"type\": \"FundingHarvest\", \"enabled\": true, "
                + "\"thresholdBps\": 5, \"maxConcurrent\": 2 } ] }";
            var lib2 = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(capped);
            var d2 = lib2.Route(snapshot);
            Assert(d2.Count == 2, "MaxConcurrent=2 must cap to 2 decisions. Got " + d2.Count);
            var syms = new HashSet<string>(d2.Select(x => x.Symbol));
            Assert(syms.Contains("DOGEUSDT") && syms.Contains("ETHUSDT"),
                "Cap must keep the two highest |funding| (DOGE 9bps, ETH 7bps).");

            // 4. A disabled edge routes nothing (sit out).
            var libOff = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(json.Replace("\"enabled\": true", "\"enabled\": false"));
            Assert(libOff.Route(snapshot).Count == 0, "A disabled edge must emit no decisions.");

            // 5. All-below-threshold => empty (sitting out is a valid decision).
            Assert(lib.Route(new Dictionary<string, decimal> { { "XRPUSDT", 0.0001m } }).Count == 0,
                "No qualifying signal must yield an empty decision set (sit out).");

            // 6. The shipped default config exists and parses to an enabled funding_harvest edge.
            string cfg = Path.Combine(composition.Paths.SourceRoot, "..", "configuration", "defaults", "edge_library.json");
            if (File.Exists(cfg))
            {
                var shipped = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfg);
                // The FundingHarvest edges were DISABLED 2026-08-05 after the corrected 1h-resolution
                // bench measured them significantly negative (-60.0 bps/trade, t=-3.77). So "must be
                // enabled" is no longer the invariant worth guarding -- the useful one is that the
                // definition still exists and parses, and that nobody can flip an edge off (or back on)
                // SILENTLY. A deliberate, documented decision is fine; an undocumented one is the
                // regression this now catches.
                var fhEdge = shipped.Edges.FirstOrDefault(x => x.Type == "FundingHarvest");
                Assert(fhEdge != null, "Shipped edge_library.json must still contain a FundingHarvest edge definition.");
                if (!fhEdge.Enabled)
                {
                    string rawCfg = File.ReadAllText(cfg);
                    Assert(rawCfg.IndexOf("_disabledReason", StringComparison.OrdinalIgnoreCase) >= 0,
                        "A disabled edge must carry a _disabledReason in edge_library.json -- an edge may only " +
                        "be switched off deliberately and on the record, never silently.");
                }
            }

            // 7. Portfolio risk sizing: fractional risk, per-name cap, gross-exposure ceiling, concurrency.
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            {
                MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 20
            };
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 100000m, riskCfg);
            Assert(sized.Count == 3, "Sizer should size all 3 in-cap decisions. Got " + sized.Count);
            var sBTC = sized.First(x => x.Symbol == "BTCUSDT");
            Assert(sBTC.NotionalUsd == 5000m, "5% of $100k capital => $5000 notional. Got " + sBTC.NotionalUsd);
            Assert(sBTC.CapitalAtRiskUsd == 150m, "Capital-at-risk = notional*300bps = $150 (0.15% of capital). Got " + sBTC.CapitalAtRiskUsd);

            // Gross-exposure ceiling binds: 20 names x 5% = 100% target > 70% cap => scaled to exactly 70%.
            var many = new Dictionary<string, decimal>();
            for (int i = 0; i < 20; i++) many["SYM" + i + "USDT"] = 0.0006m + i * 0.00001m;
            var manyDecs = lib.Route(many);
            var manySized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(manyDecs, 100000m, riskCfg);
            decimal totalGross = manySized.Sum(x => x.NotionalUsd);
            Assert(Math.Abs(totalGross - 70000m) < 1m, "Gross exposure must be capped at 70% ($70k). Got " + totalGross);

            // Per-name cap: a decision requesting 25% is clamped to MaxSingleNotionalPct (10%).
            var bigRisk = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                new Apex.Domains.DecisionKernel.EdgeDecision { EdgeName="fh", Symbol="BTCUSDT", Side="SHORT", RiskPerTradePct=25m, CatastropheStopBps=300m, HoldIntervals=6, SignalValue=0.001m }
            };
            var bigSized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(bigRisk, 100000m, riskCfg);
            Assert(bigSized[0].NotionalUsd == 10000m, "Per-name cap must clamp 25% -> 10% ($10k). Got " + bigSized[0].NotionalUsd);

            // 7b. Config-driven risk block: SizePortfolio caps come from the "risk" block, not hardcode.
            string riskJson = "{ \"risk\": { \"maxGrossExposurePct\": 40, \"maxSingleNotionalPct\": 8, \"maxConcurrent\": 12 }, "
                + "\"edges\": [ { \"name\": \"fh\", \"type\": \"FundingHarvest\", \"enabled\": true, \"thresholdBps\": 5 } ] }";
            var libRisk = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(riskJson);
            Assert(libRisk.Risk.MaxGrossExposurePct == 40m && libRisk.Risk.MaxSingleNotionalPct == 8m && libRisk.Risk.MaxConcurrent == 12,
                "Risk block must parse from config.");
            // Absent risk block -> built-in defaults (70/10/20).
            var libNoRisk = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(json);
            Assert(libNoRisk.Risk.MaxGrossExposurePct == 70m && libNoRisk.Risk.MaxConcurrent == 20,
                "Absent risk block must fall back to defaults.");

            // 8. excludeSymbols: a symbol on the exclude list is never routed even with qualifying funding.
            string exJson = "{ \"edges\": [ { \"name\": \"fh\", \"type\": \"FundingHarvest\", \"enabled\": true, "
                + "\"thresholdBps\": 5, \"maxConcurrent\": 20, \"excludeSymbols\": [\"XAUUSDT\", \"BTCUSDT\"] } ] }";
            var libEx = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(exJson);
            Assert(libEx.Edges[0].ExcludeSymbols != null && libEx.Edges[0].ExcludeSymbols.Contains("XAUUSDT"),
                "excludeSymbols must parse.");
            var exSnap = new Dictionary<string, decimal> { { "XAUUSDT", 0.0008m }, { "BTCUSDT", 0.0009m }, { "ETHUSDT", -0.0007m } };
            var exDec = libEx.Route(exSnap);
            Assert(exDec.Count == 1 && exDec[0].Symbol == "ETHUSDT",
                "Excluded symbols (XAU, BTC) must not route; only ETH remains. Got " + exDec.Count);

            // 9. includeSymbols: an edge with a whitelist trades ONLY those symbols, even if others qualify.
            string incJson = "{ \"edges\": [ { \"name\": \"stock_sleeve\", \"type\": \"FundingHarvest\", \"enabled\": true, "
                + "\"thresholdBps\": 5, \"maxConcurrent\": 20, \"includeSymbols\": [\"MSTRUSDT\", \"QQQUSDT\"] } ] }";
            var libInc = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(incJson);
            Assert(libInc.Edges[0].IncludeSymbols != null && libInc.Edges[0].IncludeSymbols.Contains("MSTRUSDT"),
                "includeSymbols must parse.");
            var incSnap = new Dictionary<string, decimal> { { "MSTRUSDT", 0.0008m }, { "QQQUSDT", -0.0009m }, { "BTCUSDT", 0.0009m } };
            var incDec = libInc.Route(incSnap);
            Assert(incDec.Count == 2 && incDec.All(d => d.Symbol == "MSTRUSDT" || d.Symbol == "QQQUSDT"),
                "Whitelisted edge must trade only its included symbols (BTC excluded despite qualifying). Got " + incDec.Count);

            // 10. Multi-edge library: two sleeves with DIFFERENT calibration both route, each carrying its
            // own params -- this is the regime/asset-class stratification the funding edge now uses.
            string multiJson = "{ \"edges\": ["
                + " { \"name\": \"crypto\", \"type\": \"FundingHarvest\", \"enabled\": true, \"thresholdBps\": 5, "
                + "   \"holdIntervals\": 6, \"riskPerTradePct\": 5, \"maxConcurrent\": 20, \"excludeSymbols\": [\"MSTRUSDT\"] },"
                + " { \"name\": \"stock\", \"type\": \"FundingHarvest\", \"enabled\": true, \"thresholdBps\": 5, "
                + "   \"holdIntervals\": 9, \"riskPerTradePct\": 3, \"maxConcurrent\": 10, \"includeSymbols\": [\"MSTRUSDT\"] }"
                + " ] }";
            var libMulti = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(multiJson);
            Assert(libMulti.Edges.Count == 2, "Multi-edge config must parse both sleeves.");
            var multiSnap = new Dictionary<string, decimal> { { "BTCUSDT", 0.0007m }, { "MSTRUSDT", -0.0008m } };
            var multiDec = libMulti.Route(multiSnap);
            Assert(multiDec.Count == 2, "Both sleeves must route their own symbol. Got " + multiDec.Count);
            var btcDec = multiDec.First(d => d.Symbol == "BTCUSDT");
            var mstrDec = multiDec.First(d => d.Symbol == "MSTRUSDT");
            Assert(btcDec.EdgeName == "crypto" && btcDec.HoldIntervals == 6 && btcDec.RiskPerTradePct == 5m,
                "BTC must route through the crypto sleeve with its own params.");
            Assert(mstrDec.EdgeName == "stock" && mstrDec.HoldIntervals == 9 && mstrDec.RiskPerTradePct == 3m,
                "MSTR must route through the stock sleeve with its OWN (different) hold/risk params.");
        }

        private static void TestEdgeLibraryCashAndCarryBatch(Composition composition)
        {
            // 1. Parse an inline CashAndCarry config and verify the new fields.
            string json = "{ \"edges\": [ { \"name\": \"cnc\", \"type\": \"CashAndCarry\", "
                + "\"enabled\": true, \"thresholdBps\": 30, \"entryDaysToExpiry\": 90, \"catastropheStopBps\": 500, "
                + "\"riskPerTradePct\": 15, \"maxConcurrent\": 2, \"includeSymbols\": [\"BTCUSDT\", \"ETHUSDT\"] } ] }";
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(json);
            Assert(lib.Edges.Count == 1, "EdgeLibrary should parse exactly one CashAndCarry edge.");
            var e = lib.Edges[0];
            Assert(e.Name == "cnc" && e.Type == "CashAndCarry" && e.Enabled, "CashAndCarry edge identity/enabled parsed wrong.");
            Assert(e.ThresholdBps == 30m && e.EntryDaysToExpiry == 90 && e.CatastropheStopBps == 500m
                && e.RiskPerTradePct == 15m && e.MaxConcurrent == 2, "CashAndCarry edge params parsed wrong.");

            // 2. Universe: the hard BTC/ETH ceiling is enforced IN CODE, not just by config.
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Count == 2
                && Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Contains("BTCUSDT")
                && Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Contains("ETHUSDT"),
                "CashAndCarryUniverse must be exactly {BTCUSDT, ETHUSDT}.");

            DateTime now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            Func<string, string, int, decimal, decimal, Apex.Domains.DecisionKernel.CashAndCarryContractState> mk =
                (baseSym, qSym, daysToExpiry, spot, quarterly) => new Apex.Domains.DecisionKernel.CashAndCarryContractState
                {
                    Symbol = baseSym, QuarterlySymbol = qSym, ExpiryUtc = now.AddDays(daysToExpiry),
                    SpotPrice = spot, QuarterlyPrice = quarterly, AsOfUtc = now
                };

            var state = new List<Apex.Domains.DecisionKernel.CashAndCarryContractState>
            {
                mk("BTCUSDT", "BTCUSDT_260925", 85, 100000m, 100500m),   // 50bps premium, inside 90d window -> qualifies
                mk("ETHUSDT", "ETHUSDT_260925", 60, 3000m, 3015m),       // 50bps premium, inside window -> qualifies
                mk("BTCUSDT", "BTCUSDT_261225", 150, 100000m, 101000m),  // 100bps premium but 150d > 90d window -> excluded
                mk("BTCUSDT", "BTCUSDT_260626", 30, 100000m, 100010m),   // 1bps premium, below 30bps threshold -> excluded
                mk("SOLUSDT", "SOLUSDT_260925", 30, 150m, 152m),         // not in the hard universe -> excluded even though it qualifies otherwise
            };

            // 3. Router: only the two genuinely qualifying dated contracts route, ranked by |premium|.
            var decisions = lib.Route(new Dictionary<string, decimal>(), state);
            Assert(decisions.Count == 2, "CashAndCarry router should emit exactly 2 decisions (out-of-window/below-threshold/off-universe excluded). Got " + decisions.Count);
            var bySym = decisions.ToDictionary(x => x.Symbol, x => x);
            Assert(bySym.ContainsKey("BTCUSDT_260925") && bySym.ContainsKey("ETHUSDT_260925"),
                "Only the two in-window, cost-net-positive, in-universe contracts must route.");
            Assert(!bySym.ContainsKey("BTCUSDT_261225") && !bySym.ContainsKey("BTCUSDT_260626") && !bySym.ContainsKey("SOLUSDT_260925"),
                "Out-of-window, sub-threshold, and off-universe contracts must never route.");
            Assert(bySym["BTCUSDT_260925"].Side == "SHORT" && bySym["ETHUSDT_260925"].Side == "SHORT",
                "CashAndCarry always shorts the dated future (spot leg is implied LONG).");
            Assert(bySym["BTCUSDT_260925"].RiskPerTradePct == 15m && bySym["BTCUSDT_260925"].CatastropheStopBps == 500m,
                "CashAndCarry decision must carry the edge's sizing/stop params.");
            Assert(bySym["BTCUSDT_260925"].HoldDays == 85, "HoldDays must reflect the contract's real days-to-expiry at decision time. Got " + bySym["BTCUSDT_260925"].HoldDays);

            // 4. MaxConcurrent caps to the highest-premium candidates only.
            string capped = "{ \"edges\": [ { \"name\": \"cnc2\", \"type\": \"CashAndCarry\", \"enabled\": true, "
                + "\"thresholdBps\": 5, \"entryDaysToExpiry\": 90, \"maxConcurrent\": 1 } ] }";
            var libCapped = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(capped);
            var dCapped = libCapped.Route(new Dictionary<string, decimal>(), state);
            Assert(dCapped.Count == 1 && dCapped[0].Symbol == "BTCUSDT_260925",
                "MaxConcurrent=1 must keep only the higher-premium candidate (BTC 50bps == ETH 50bps -> stable order, BTC first). Got " + dCapped.Count);

            // 5. A disabled edge routes nothing; empty/null carryState routes nothing (sit out is valid).
            var libOff = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(json.Replace("\"enabled\": true", "\"enabled\": false"));
            Assert(libOff.Route(new Dictionary<string, decimal>(), state).Count == 0, "A disabled CashAndCarry edge must emit no decisions.");
            Assert(lib.Route(new Dictionary<string, decimal>(), null).Count == 0, "Null carryState must yield an empty decision set (sit out).");
            Assert(lib.Route(new Dictionary<string, decimal>(), new List<Apex.Domains.DecisionKernel.CashAndCarryContractState>()).Count == 0,
                "Empty carryState must yield an empty decision set (sit out).");

            // 6. The original 1-argument Route(fundingRates) overload must still compile and behave
            // byte-identically for FundingHarvest-only callers (regression safety for every existing call site).
            string fhJson = "{ \"edges\": [ { \"name\": \"fh\", \"type\": \"FundingHarvest\", \"enabled\": true, \"thresholdBps\": 5 } ] }";
            var libFh = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString(fhJson);
            var fhSnap = new Dictionary<string, decimal> { { "BTCUSDT", 0.0006m } };
            Assert(libFh.Route(fhSnap).Count == 1, "1-argument Route(fundingRates) overload must still work unchanged.");

            // 7. Portfolio risk sizing works unchanged for CashAndCarry decisions (reuses SizePortfolio).
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 20m, MaxConcurrent = 20 };
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 100000m, riskCfg);
            Assert(sized.Count == 2, "Sizer should size both in-cap CashAndCarry decisions. Got " + sized.Count);
            var sBTC = sized.First(x => x.Symbol == "BTCUSDT_260925");
            Assert(sBTC.NotionalUsd == 15000m, "15% of $100k capital => $15000 notional. Got " + sBTC.NotionalUsd);
            Assert(sBTC.HoldDays == 85, "SizedPosition must carry HoldDays through from the decision. Got " + sBTC.HoldDays);

            // 8. The shipped default config exists and parses to an enabled CashAndCarry edge restricted
            // to exactly BTC/ETH.
            string cfg = Path.Combine(composition.Paths.SourceRoot, "..", "configuration", "defaults", "edge_library.json");
            if (File.Exists(cfg))
            {
                var shipped = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfg);
                // Disabled 2026-08-05 (never executable -- no spot leg exists -- and its proof came from
                // the superseded 8h-sampled engine). Same reasoning as the FundingHarvest guard above:
                // assert the definition survives and its PROVEN parameters are intact, so that whenever
                // it is revisited it is revisited on the right terms, and require a documented reason
                // rather than a silent flip.
                var ccEdge = shipped.Edges.FirstOrDefault(x => x.Type == "CashAndCarry");
                Assert(ccEdge != null, "Shipped edge_library.json must still contain a CashAndCarry edge definition.");
                if (!ccEdge.Enabled)
                {
                    string rawCfgCc = File.ReadAllText(cfg);
                    Assert(rawCfgCc.IndexOf("_disabledReason", StringComparison.OrdinalIgnoreCase) >= 0,
                        "A disabled edge must carry a _disabledReason in edge_library.json.");
                }
                Assert(ccEdge.EntryDaysToExpiry == 90, "Shipped CashAndCarry edge must use the proven 90-day entry parameter. Got " + ccEdge.EntryDaysToExpiry);
                Assert(ccEdge.IncludeSymbols != null && ccEdge.IncludeSymbols.Count == 2
                    && ccEdge.IncludeSymbols.Contains("BTCUSDT") && ccEdge.IncludeSymbols.Contains("ETHUSDT"),
                    "Shipped CashAndCarry edge's includeSymbols must be exactly BTCUSDT/ETHUSDT.");
            }
        }

        private static void TestExecutionIntentBatch(Composition composition)
        {
            // Lot-step rounding: round DOWN, never over-size.
            Assert(Apex.Domains.DecisionKernel.ExecutionIntent.RoundToStep(1.237m, 0.01m) == 1.23m, "RoundToStep 1.237/0.01 -> 1.23");
            Assert(Apex.Domains.DecisionKernel.ExecutionIntent.RoundToStep(1.239m, 0.001m) == 1.239m, "RoundToStep exact step");
            Assert(Apex.Domains.DecisionKernel.ExecutionIntent.RoundToStep(5.9m, 1m) == 5m, "RoundToStep 5.9/1 -> 5");

            // Entry intent: LONG -> BUY MARKET, qty from notional/mark rounded to step.
            var e = Apex.Domains.DecisionKernel.ExecutionIntent.BuildEntry("BTCUSDT", "LONG", 5000m, 100m, 0.001m, 0.001m, 5m);
            Assert(e.Valid && e.Side == "BUY" && e.OrderType == "MARKET" && !e.ReduceOnly, "LONG entry -> BUY MARKET, not reduce-only.");
            Assert(e.Qty == 50m, "5000/100 = 50 qty. Got " + e.Qty);
            Assert(e.EstNotionalUsd == 5000m, "Est notional 5000. Got " + e.EstNotionalUsd);

            // SHORT entry -> SELL.
            var s = Apex.Domains.DecisionKernel.ExecutionIntent.BuildEntry("ETHUSDT", "SHORT", 3000m, 60m, 0.01m, 0.01m, 5m);
            Assert(s.Valid && s.Side == "SELL" && s.Qty == 50m, "SHORT entry -> SELL, qty 50. Got " + s.Side + "/" + s.Qty);

            // Below-minNotional rejection.
            var r = Apex.Domains.DecisionKernel.ExecutionIntent.BuildEntry("XRPUSDT", "LONG", 3m, 0.5m, 0.1m, 0.1m, 5m);
            Assert(!r.Valid && r.RejectReason == "below minNotional", "Tiny notional must reject. Got valid=" + r.Valid + " reason=" + r.RejectReason);

            // Below-minQty rejection (notional ok but qty under min).
            var q = Apex.Domains.DecisionKernel.ExecutionIntent.BuildEntry("SYM", "LONG", 100m, 1000m, 1m, 1m, 5m);
            Assert(!q.Valid && q.RejectReason == "below minQty", "0.1 qty under minQty 1 must reject. Got valid=" + q.Valid);

            // Exit intent: opposite side, reduce-only, full qty.
            var x = Apex.Domains.DecisionKernel.ExecutionIntent.BuildExit("BTCUSDT", "SHORT", 50m, 98m);
            Assert(x.Valid && x.Side == "BUY" && x.ReduceOnly && x.Qty == 50m, "SHORT exit -> BUY reduce-only qty 50.");

            // Testnet safety gate: ONLY testnet/mock URLs may receive orders; mainnet/ambiguous -> false.
            Assert(Apex.Domains.DecisionKernel.ExecutionIntent.IsTestnetSafe("https://testnet.binancefuture.com"), "testnet URL must be safe.");
            Assert(Apex.Domains.DecisionKernel.ExecutionIntent.IsTestnetSafe("http://localhost/mock"), "mock URL must be safe.");
            Assert(!Apex.Domains.DecisionKernel.ExecutionIntent.IsTestnetSafe("https://fapi.binance.com"), "MAINNET URL must be refused.");
            Assert(!Apex.Domains.DecisionKernel.ExecutionIntent.IsTestnetSafe(""), "empty URL must be refused.");
            Assert(!Apex.Domains.DecisionKernel.ExecutionIntent.IsTestnetSafe(null), "null URL must be refused.");
        }

        private static void TestEdgeLedgerLifecycleBatch(Composition composition)
        {
            long H8 = Apex.Domains.DecisionKernel.EdgeLedger.H8;
            // SHORT $10k notional at price 100, funding +6bps, 300bps stop, hold 6 intervals.
            var pos = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "BTCUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0.0006m,
                Notional = 10000m, StopBps = 300m, HoldIntervals = 6
            };

            // Carry accrual FALLBACK (never ticked): SHORT collects +funding. After 3 intervals: 0.0006*3 = 18 bps.
            decimal carry3 = Apex.Domains.DecisionKernel.EdgeLedger.AccruedCarryBpsFallback(pos, 3 * H8);
            Assert(Math.Abs(carry3 - 18m) < 0.001m, "SHORT carry after 3 intervals should be +18 bps. Got " + carry3);

            // Not closed mid-hold when price is flat.
            bool stopped;
            Assert(!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(pos, 100m, 2 * H8, out stopped), "Flat mid-hold must not close.");

            // Catastrophe stop: SHORT and price rises 3% (to 103) => adverse 300bps => close, stopped.
            Assert(Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(pos, 103m, 2 * H8, out stopped) && stopped, "SHORT +3% adverse must trip the stop.");
            decimal stopPnl = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsd(pos, 103m, 2 * H8, 11m, true);
            // price leg capped -300bps + carry(2 int=12bps) - cost 11 = -299 bps on $10k = -$299.
            Assert(Math.Abs(stopPnl - (-299m)) < 0.5m, "Stopped SHORT PnL should be ~-$299. Got " + stopPnl);

            // A LATCHED STOP SURVIVES A RETRACE (2026-08-21). Same position, price back at 100 -- flat, well
            // inside the 300 bps stop, and only 2 of 6 intervals elapsed, so every ordinary reason to close
            // is absent. The FIRST assertion above already proved this exact call returns false unlatched.
            //
            // It has to close anyway, because the stop fired earlier and the position is on its way out.
            // Live evidence for why: the reprice loop cancels a stale exit (ExitPending=false) and falls
            // through to `if (!ShouldClose(...)) continue;`, so a stop whose post-only exit was rejected
            // -5022 and whose price then retraced had its exit WITHDRAWN. RVNUSDT reached maxAdverseBps
            // 1812.8 against a 1600 stop and closed 48.2h later at hold-expiry after twelve rejections.
            var latched = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "BTCUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0.0006m,
                Notional = 10000m, StopBps = 300m, HoldIntervals = 6, StopLatched = true
            };
            bool latchedStopped;
            Assert(Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(latched, 100m, 2 * H8, out latchedStopped),
                "A position whose stop already fired must keep closing after the price retraces inside the stop. "
                + "Unlatched, this same call returns false -- which is how a fired stop gets silently cancelled by "
                + "the reprice loop and the position runs on with no exit.");
            Assert(latchedStopped,
                "A latched close must report stopped=true, not a quiet hold-expiry: ExitReason is set from this "
                + "bool, and StopExitTakerFallbackPolicy refuses to escalate anything that is not a confirmed stop.");

            // Hold expiry close: after 6 intervals at price 98 (SHORT +2% = +200bps) + carry 36bps - 11 = +225bps -> +$225.
            Assert(Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(pos, 98m, 6 * H8, out stopped) && !stopped, "Hold expiry must close (not stopped).");
            decimal winPnl = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsd(pos, 98m, 6 * H8, 11m, false);
            Assert(Math.Abs(winPnl - 225m) < 0.5m, "Winning SHORT close should be ~+$225. Got " + winPnl);

            // LONG collects negative funding: EntryRate -7bps, after 6 intervals carry = 0.0007*6 = +42 bps (fallback).
            var lp = new Apex.Domains.DecisionKernel.EdgePosition { Symbol = "ETHUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 50m, EntryRate = -0.0007m, Notional = 5000m, StopBps = 300m, HoldIntervals = 6 };
            decimal lc = Apex.Domains.DecisionKernel.EdgeLedger.AccruedCarryBpsFallback(lp, 6 * H8);
            Assert(Math.Abs(lc - 42m) < 0.001m, "LONG collecting -7bps funding over 6 intervals should be +42 bps. Got " + lc);

            // --- Tick-accrued REAL carry (the fix): rate REVERTS after entry -- fallback would overstate. ---
            var tp = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "SOLUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0.0010m, // 10bps at entry
                Notional = 10000m, StopBps = 300m, HoldIntervals = 6
            };
            // Tick 1 (t=1*H8): rate has reverted to +1bps (not the entry 10bps).
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(tp, 0.0001m, 1 * H8);
            Assert(tp.CarryUpdatedThroughMs == 1 * H8, "First tick must advance CarryUpdatedThroughMs by one interval.");
            Assert(Math.Abs(tp.AccruedCarryBps - 1m) < 0.001m, "Tick 1 (SHORT, +1bps real rate) should accrue +1bps, not the stale 10bps entry rate. Got " + tp.AccruedCarryBps);
            // Tick 2 (t=2*H8): rate now flat (0bps) -- no further accrual.
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(tp, 0.0000m, 2 * H8);
            Assert(Math.Abs(tp.AccruedCarryBps - 1m) < 0.001m, "Flat-rate tick must not add carry. Got " + tp.AccruedCarryBps);
            // A same-tick re-call (no new interval elapsed) must be a no-op, not double-accrue.
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(tp, 0.0005m, 2 * H8);
            Assert(Math.Abs(tp.AccruedCarryBps - 1m) < 0.001m, "Re-ticking the same timestamp must not double-accrue. Got " + tp.AccruedCarryBps);
            // EffectiveAccruedCarryBps must use the TICKED value (1bps), not the fallback extrapolation
            // (which would give 0.0010*2*10000=20bps -- 20x too high, exactly the overstatement bug).
            decimal eff = Apex.Domains.DecisionKernel.EdgeLedger.EffectiveAccruedCarryBps(tp, 2 * H8);
            Assert(Math.Abs(eff - 1m) < 0.001m, "EffectiveAccruedCarryBps must prefer the real ticked carry (1bps) over the stale-rate fallback (20bps). Got " + eff);

            // A position NEVER ticked (CarryUpdatedThroughMs still 0 <= EntryMs=0) must fall back correctly.
            var untouched = new Apex.Domains.DecisionKernel.EdgePosition { Symbol = "X", Side = "SHORT", EntryMs = 0, EntryPrice = 1m, EntryRate = 0.0006m, Notional = 1000m, StopBps = 300m, HoldIntervals = 6 };
            decimal effUntouched = Apex.Domains.DecisionKernel.EdgeLedger.EffectiveAccruedCarryBps(untouched, 3 * H8);
            Assert(Math.Abs(effUntouched - 18m) < 0.001m, "Never-ticked position must fall back to entry-rate extrapolation (18bps). Got " + effUntouched);

            // Ledger equity + persistence round-trip.
            string tmp = Path.Combine(Path.GetTempPath(), "apex_paper_ledger_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var st = new Apex.Domains.DecisionKernel.EdgeLedgerState { Capital0 = 100000m, Realized = 250m };
                st.Open.Add(pos);
                var marks = new Dictionary<string, decimal> { { "BTCUSDT", 98m } };
                decimal eq = st.Equity(marks, 6 * H8); // 100000 + 250 + unrealized(SHORT@98,carry36) = +236bps*...
                // unrealized = (200 + 36)bps on $10k = $236 -> equity 100486
                Assert(Math.Abs(eq - 100486m) < 1m, "Equity should be ~100486. Got " + eq);

                Apex.Domains.DecisionKernel.EdgeLedger.Save(tmp, st);
                var re = Apex.Domains.DecisionKernel.EdgeLedger.Load(tmp, 100000m);
                Assert(re.Realized == 250m && re.Open.Count == 1 && re.Open[0].Symbol == "BTCUSDT" && re.Open[0].Side == "SHORT",
                    "Ledger must round-trip through save/load.");
                Assert(re.Open[0].Notional == 10000m && re.Open[0].EntryRate == 0.0006m, "Position fields must round-trip.");

                // The tick-accrued carry fields must also round-trip (this is the fix's persistence path).
                var tickedPos = new Apex.Domains.DecisionKernel.EdgePosition
                { Symbol = "ADAUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 2m, EntryRate = -0.0006m, Notional = 3000m, StopBps = 300m, HoldIntervals = 6 };
                Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(tickedPos, -0.0003m, 1 * H8);
                var st2 = new Apex.Domains.DecisionKernel.EdgeLedgerState { Capital0 = 50000m };
                st2.Open.Add(tickedPos);
                string tmp2 = Path.Combine(Path.GetTempPath(), "apex_paper_ledger_test2_" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(tmp2, st2);
                    var re2 = Apex.Domains.DecisionKernel.EdgeLedger.Load(tmp2, 50000m);
                    Assert(re2.Open.Count == 1 && re2.Open[0].CarryUpdatedThroughMs == 1 * H8,
                        "CarryUpdatedThroughMs must round-trip. Got " + (re2.Open.Count > 0 ? re2.Open[0].CarryUpdatedThroughMs.ToString() : "no position"));
                    Assert(Math.Abs(re2.Open[0].AccruedCarryBps - 3m) < 0.001m, "AccruedCarryBps must round-trip (LONG collecting -3bps = +3bps). Got " + re2.Open[0].AccruedCarryBps);
                }
                finally { try { if (File.Exists(tmp2)) File.Delete(tmp2); } catch { } }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

            // --- Trailing MFE giveback (2026-07-28): the first real consumer of trailingMfeTriggerBps/
            // trailingMfeGivebackPct -- these config fields existed since 2026-07-27 but nothing ever read
            // them. ---
            {
                // LONG, trigger=100bps, giveback=25%. Entry 100.
                var mfePos = new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = "MFEUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                    Notional = 10000m, StopBps = 300m, HoldIntervals = 6,
                    TrailingMfeTriggerBps = 100m, TrailingMfeGivebackPct = 25m
                };
                bool stoppedM, trailingM;

                // Below the arm threshold (+50bps): must not trail-exit even though price has pulled back
                // from its own small peak (25% of 50bps giveback would be 12.5bps, but the feature is not
                // armed yet since MaxFavorableBps never reached TrailingMfeTriggerBps).
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(mfePos, 100.5m); // +50bps peak
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(mfePos, 100.4m); // pull back to +40bps
                Assert(!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(mfePos, 100.4m, 1 * H8, out stoppedM, out trailingM),
                    "Unarmed trailing (MFE below trigger) must not close.");
                Assert(!trailingM, "Unarmed trailing must report trailingExit=false.");

                // Reaches +150bps (arms the trail: MaxFavorableBps=150 >= trigger=100), then pulls back
                // to +120bps -- giveback so far is 30bps < 25%*150=37.5bps threshold: still must NOT close.
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(mfePos, 101.5m); // +150bps peak, arms it
                Assert(mfePos.MaxFavorableBps >= 150m - 0.01m, "MaxFavorableBps must track the peak (150bps). Got " + mfePos.MaxFavorableBps);
                Assert(!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(mfePos, 101.2m, 1 * H8, out stoppedM, out trailingM),
                    "Armed trailing with giveback under the threshold must not close yet.");

                // Gives back to +110bps: giveback = 150-110=40bps >= 37.5bps threshold -> trailing exit fires.
                Assert(Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(mfePos, 101.1m, 1 * H8, out stoppedM, out trailingM) && trailingM && !stoppedM,
                    "Armed trailing giving back >=25% of its 150bps peak must close via trailingExit, not stopped.");

                // The catastrophe stop must still win over trailing MFE regardless of how good the peak was
                // -- a SHORT position deep in profit that then blows through its stop distance closes as
                // "stopped", never masked by an armed trail.
                var mfeStopPos = new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = "MFESTOPUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                    Notional = 10000m, StopBps = 300m, HoldIntervals = 6,
                    TrailingMfeTriggerBps = 50m, TrailingMfeGivebackPct = 25m
                };
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(mfeStopPos, 99m); // +100bps peak (SHORT, price down = favorable), arms it
                bool stoppedM2, trailingM2;
                Assert(Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(mfeStopPos, 103.1m, 1 * H8, out stoppedM2, out trailingM2) && stoppedM2 && !trailingM2,
                    "Catastrophe stop must take priority over an armed trailing exit.");

                // A position with the feature off (TrailingMfeTriggerBps=0, the default for every position
                // opened before this existed) must behave byte-identical to the old 4-arg ShouldClose: no
                // trailing exit ever, regardless of how far price pulls back from its peak.
                var offPos = new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = "OFFUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                    Notional = 10000m, StopBps = 300m, HoldIntervals = 6
                };
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(offPos, 105m); // would be +500bps if armed
                Assert(!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(offPos, 100.1m, 1 * H8, out stoppedM, out trailingM),
                    "Feature-off position (TrailingMfeTriggerBps=0) must never trailing-exit.");
                Assert(offPos.MaxFavorableBps == 0m, "UpdateMfe must no-op when TrailingMfeTriggerBps<=0 (feature off).");

                // Persistence round-trip for the new fields.
                string tmp3 = Path.Combine(Path.GetTempPath(), "apex_paper_ledger_test3_" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    var st3 = new Apex.Domains.DecisionKernel.EdgeLedgerState { Capital0 = 20000m };
                    mfePos.ExitReason = "trailing-mfe";
                    st3.Open.Add(mfePos);
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(tmp3, st3);
                    var re3 = Apex.Domains.DecisionKernel.EdgeLedger.Load(tmp3, 20000m);
                    Assert(re3.Open.Count == 1
                        && re3.Open[0].TrailingMfeTriggerBps == 100m
                        && re3.Open[0].TrailingMfeGivebackPct == 25m
                        && Math.Abs(re3.Open[0].MaxFavorableBps - mfePos.MaxFavorableBps) < 0.001m
                        && re3.Open[0].ExitReason == "trailing-mfe",
                        "Trailing-MFE fields (trigger/giveback/peak/exitReason) must round-trip through save/load.");
                }
                finally { try { if (File.Exists(tmp3)) File.Delete(tmp3); } catch { } }
            }

            // --- MAE tracking (2026-07-30): UpdateMfe now also tracks MaxAdverseBps, unconditionally --
            // unlike MaxFavorableBps this is pure analytics, not gated behind TrailingMfeTriggerBps. ---
            {
                var maePos = new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = "MAEUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                    Notional = 10000m, StopBps = 300m, HoldIntervals = 6
                    // TrailingMfeTriggerBps left at its 0 default -- feature OFF, MAE must still track.
                };
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(maePos, 99m);   // -100bps (adverse for LONG)
                Assert(Math.Abs(maePos.MaxAdverseBps - 100m) < 0.01m, "MaxAdverseBps must track the trough even with the trailing-MFE feature off. Got " + maePos.MaxAdverseBps);
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(maePos, 99.5m); // recovers to -50bps: MAE must NOT shrink back
                Assert(Math.Abs(maePos.MaxAdverseBps - 100m) < 0.01m, "MaxAdverseBps must be monotonic (a partial recovery must not erase the recorded trough). Got " + maePos.MaxAdverseBps);
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(maePos, 98m);   // new trough -200bps
                Assert(Math.Abs(maePos.MaxAdverseBps - 200m) < 0.01m, "MaxAdverseBps must extend to a deeper trough. Got " + maePos.MaxAdverseBps);
                Assert(maePos.MaxFavorableBps == 0m, "Feature-off position must still never arm MaxFavorableBps regardless of MAE tracking.");

                // Persistence round-trip for MaxAdverseBps and ExitRepriceCount.
                maePos.ExitRepriceCount = 2;
                string tmp4 = Path.Combine(Path.GetTempPath(), "apex_paper_ledger_test4_" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    var st4 = new Apex.Domains.DecisionKernel.EdgeLedgerState { Capital0 = 20000m };
                    st4.Open.Add(maePos);
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(tmp4, st4);
                    var re4 = Apex.Domains.DecisionKernel.EdgeLedger.Load(tmp4, 20000m);
                    Assert(re4.Open.Count == 1
                        && Math.Abs(re4.Open[0].MaxAdverseBps - 200m) < 0.001m
                        && re4.Open[0].ExitRepriceCount == 2,
                        "MaxAdverseBps and ExitRepriceCount must round-trip through save/load.");
                }
                finally { try { if (File.Exists(tmp4)) File.Delete(tmp4); } catch { } }
            }

            // --- ClosedTrade MFE/MAE enrichment fields must round-trip through closed_trades.jsonl AND
            // must NOT be part of the tamper-evident hash digest -- they were added 2026-07-30, after the
            // chain was already live with real trades, so folding them into ClosedTradeDigestPayload would
            // break HASH_MISMATCH verification for every record written before this change. ---
            {
                string dir = Path.Combine(Path.GetTempPath(), "apex_closed_trade_test_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(dir);
                    var t1 = new Apex.Domains.DecisionKernel.ClosedTrade
                    {
                        Symbol = "MAEUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                        ExitMs = 1000, ExitPrice = 101m, ExitRate = 0m, Notional = 10000m, RealizedPnl = 100m,
                        CloseReason = "hold-expiry", HoldActualSec = 1.0, MaxAdverseBps = 200m, MaxFavorableBps = 150m
                    };
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, t1);
                    var t2 = new Apex.Domains.DecisionKernel.ClosedTrade
                    {
                        Symbol = "MAEUSDT", Side = "SHORT", EntryMs = 2000, EntryPrice = 100m, EntryRate = 0m,
                        ExitMs = 3000, ExitPrice = 99m, ExitRate = 0m, Notional = 5000m, RealizedPnl = 50m,
                        CloseReason = "trailing-mfe", HoldActualSec = 1.0, MaxAdverseBps = 30m, MaxFavorableBps = 80m
                    };
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, t2);

                    var readBack = Apex.Domains.DecisionKernel.EdgeLedger.ReadClosedTrades(dir);
                    Assert(readBack.Count == 2, "Both closed trades must read back. Got " + readBack.Count);
                    Assert(Math.Abs(readBack[0].MaxAdverseBps - 200m) < 0.001m && Math.Abs(readBack[0].MaxFavorableBps - 150m) < 0.001m,
                        "First closed trade's MaxAdverseBps/MaxFavorableBps must round-trip through closed_trades.jsonl.");
                    Assert(Math.Abs(readBack[1].MaxAdverseBps - 30m) < 0.001m && Math.Abs(readBack[1].MaxFavorableBps - 80m) < 0.001m,
                        "Second closed trade's MaxAdverseBps/MaxFavorableBps must round-trip through closed_trades.jsonl.");

                    var chain = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                    Assert(chain.Verified, "Adding MaxAdverseBps/MaxFavorableBps as unhashed enrichment fields must not break tamper-evident chain verification. Detail: " + chain.Detail);
                    Assert(chain.ChainedLines == 2, "Both appended records must be part of the verified chain. Got " + chain.ChainedLines);
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            }

            // --- Notional/Realized precision round-trip (2026-07-30): found live -- ACEUSDT, a genuine
            // dust remainder adopted from a pre-existing exchange balance (real notional a fraction of a
            // cent), got its Notional permanently rounded to an exact 0.00 by Save()'s old :F2 format on its
            // very first save/load cycle. After that exitQty was always 0 and the position could never place
            // a real exit order again (fixed separately with the DEGENERATE-NOTIONAL EVICTION handling in
            // ExecuteEdgeLibraryOrders). This proves the root cause itself is fixed: a sub-cent Notional must
            // now survive a save/load round trip exactly, the same way EntryPrice/AccruedCarryBps already do. ---
            {
                var dustPos = new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = "DUSTUSDT", Side = "LONG", EntryMs = 0, EntryPrice = 0.08259m, EntryRate = 0m,
                    Notional = 0.0016518m, StopBps = 150m, HoldIntervals = 6
                };
                string tmp5 = Path.Combine(Path.GetTempPath(), "apex_paper_ledger_test5_" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    var st5 = new Apex.Domains.DecisionKernel.EdgeLedgerState { Capital0 = 20000m, Realized = 0.0016518m };
                    st5.Open.Add(dustPos);
                    Apex.Domains.DecisionKernel.EdgeLedger.Save(tmp5, st5);
                    var re5 = Apex.Domains.DecisionKernel.EdgeLedger.Load(tmp5, 20000m);
                    Assert(re5.Open.Count == 1 && re5.Open[0].Notional > 0m,
                        "A sub-cent Notional must survive save/load as a nonzero value, not round to exactly 0 (the ACEUSDT stuck-forever bug). Got " + (re5.Open.Count > 0 ? re5.Open[0].Notional.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no position"));
                    Assert(Math.Abs(re5.Open[0].Notional - 0.0016518m) < 0.0000001m,
                        "Notional must round-trip at full precision, not just 'nonzero'. Got " + re5.Open[0].Notional);
                    Assert(re5.Realized > 0m, "Realized must also survive save/load as a nonzero sub-cent value, not silently round to 0 every save. Got " + re5.Realized);
                }
                finally { try { if (File.Exists(tmp5)) File.Delete(tmp5); } catch { } }
            }
        }

        private static void TestPermanentAutonomyTZBatch(Composition composition)
        {
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyStaleExitRepairContracts");
            TestPermanentAutonomyStaleExitRepairContracts(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyOrderIdentityContracts");
            TestPermanentAutonomyOrderIdentityContracts(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyActiveProofProjection");
            TestPermanentAutonomyActiveProofProjection(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestAccountWideOpenPositionsBlockExecution");
            TestAccountWideOpenPositionsBlockExecution(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyMonitorAndEntryRootCause");
            TestPermanentAutonomyMonitorAndEntryRootCause(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestTakerFallbackPolicyMarketOrderIsGuardedAndVisible");
            TestTakerFallbackPolicyMarketOrderIsGuardedAndVisible(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestStopExitTakerFallbackPolicyMarketOrderIsGuardedAndVisible");
            TestStopExitTakerFallbackPolicyMarketOrderIsGuardedAndVisible(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestKlineBackfillHasForwardIncrementalFetch");
            TestKlineBackfillHasForwardIncrementalFetch(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestFillEventsLogIsOnRetentionAllowlist");
            TestFillEventsLogIsOnRetentionAllowlist(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestManagedOverCapCancellerExcludesEdgeLibraryOwnedOrders");
            TestManagedOverCapCancellerExcludesEdgeLibraryOwnedOrders(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestOrderPlacingPathsUseCapacityAndLiquidityCappedSizing");
            TestOrderPlacingPathsUseCapacityAndLiquidityCappedSizing(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestEdgeLibraryIsTheOnlyEntryPathToTheExchange");
            TestEdgeLibraryIsTheOnlyEntryPathToTheExchange(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestMainnetBurnInIsArmedAndSizeCapped");
            TestMainnetBurnInIsArmedAndSizeCapped(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestLegacyHorizonEntryRetirementIsUnconditional");
            TestLegacyHorizonEntryRetirementIsUnconditional(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestEdgeLibraryEntryOrderWriteAheadDurability");
            TestEdgeLibraryEntryOrderWriteAheadDurability(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestLegacySessionRestoreExcludesEdgeLibraryOwnedOrders");
            TestLegacySessionRestoreExcludesEdgeLibraryOwnedOrders(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyTelegramOwnerNormalization");
            TestPermanentAutonomyTelegramOwnerNormalization(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestCanonicalExecutionCandidateAlignsHorizonBoardsAndCard");
            TestCanonicalExecutionCandidateAlignsHorizonBoardsAndCard(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyExchangePositionPriceDominatesLocalProof");
            TestPermanentAutonomyExchangePositionPriceDominatesLocalProof(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyEconomicLedgerUsesProofEvidenceFallback");
            TestPermanentAutonomyEconomicLedgerUsesProofEvidenceFallback(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestPermanentAutonomyMoneyPrinterP0Guards");
            TestPermanentAutonomyMoneyPrinterP0Guards(composition);
            Console.WriteLine("DEBUG: [" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] Running TestAPEXEnhancements");
            TestAPEXEnhancements(composition);
        }


        // PERFORMANCE (2026-08-12). Called 69 times across the suite despite the name doing no
        // caching (bare File.ReadAllText) -- several sites hit MachineTruthService.cs (9,594 lines)
        // or FastLoopOrchestrator*.cs repeatedly. A blind path-keyed cache is NOT safe here: at least
        // two call sites (MainnetSafetyTests.cs TestC110OwnerContinuityClearedOnSuppress,
        // RuntimeHygieneTests.cs TestC98KillListClearsOwnerContinuity) write a file, read it, write
        // it again, then read it a second time expecting the NEW content -- verified by reading both
        // call sites before adding this cache.
        //
        // CORRECTED same day: mtime alone is NOT enough. TestC98KillListClearsOwnerContinuity started
        // failing intermittently ("Expected: <empty> Actual: AAVEUSDT") once other changes shortened
        // the wall-clock gap between its write-read-write-read sequence -- two back-to-back
        // File.WriteAllText calls on Windows can land on the SAME GetLastWriteTimeUtc tick (the OS
        // does not guarantee sub-tick resolution actually changes between two rapid writes), so the
        // mtime-only key saw no change and served the stale pre-write content. Length is added to the
        // key as a second, independent-ish signal -- cheap, and it happens to catch every real case in
        // this suite (every write-then-rewrite here changes content length: "AAVEUSDT" (8) -> "" (0),
        // same shape in the C110 test). This is still not a mathematically complete fix (a same-length
        // edit landing on the same tick would still collide) but it closes the actual failure observed
        // and is a meaningfully smaller residual risk than mtime alone.
        private static readonly Dictionary<string, CachedFileEntry> s_fileTextCache = new Dictionary<string, CachedFileEntry>(StringComparer.OrdinalIgnoreCase);

        private struct CachedFileEntry
        {
            public DateTime WriteTimeUtc;
            public long Length;
            public string Text;
        }

        private static string CachedReadAllText(string path)
        {
            string fullPath = Path.GetFullPath(path);
            var info = new FileInfo(fullPath);
            DateTime writeTimeUtc = info.LastWriteTimeUtc;
            long length = info.Length;
            CachedFileEntry cached;
            if (s_fileTextCache.TryGetValue(fullPath, out cached)
                && cached.WriteTimeUtc == writeTimeUtc && cached.Length == length)
                return cached.Text;
            string text = System.IO.File.ReadAllText(fullPath);
            s_fileTextCache[fullPath] = new CachedFileEntry { WriteTimeUtc = writeTimeUtc, Length = length, Text = text };
            return text;
        }
}
}
