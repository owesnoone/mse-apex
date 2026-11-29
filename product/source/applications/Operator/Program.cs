using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CapitalGovernance;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.FeedbackLoop;
using Apex.Domains.MachineState;
using Apex.Domains.MarketDiscovery;
using Apex.Domains.PortfolioGovernance;
using Apex.Domains.ReplayEvaluation;
using Apex.Domains.SafetyGovernance;
using Apex.Domains.ExchangeClient;
using Apex.Platform.DiskLayout;
using Apex.Platform.Logging;
using Apex.Platform.Persistence;
using Apex.Platform.PublishPipeline;
using Apex.Platform.RootResolution;
using Apex.Platform.RuntimePolicies;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Doctor;
using Maintenance;
using ServiceHost;

namespace OperatorCli
{
    public static class Program
    {
        // One-shot latch for the SimulateEdgeLib deprecation banner -- see that method's header.
        private static bool s_simulateEdgeLibDeprecationWarned;

        public static int ExecuteInProcess(string[] args, out string output)
        {
            var oldOut = Console.Out;
            var oldError = Console.Error;
            using (var sw = new System.IO.StringWriter())
            {
                Console.SetOut(sw);
                Console.SetError(sw);
                try
                {
                    int code = Main(args);
                    output = sw.ToString();
                    return code;
                }
                finally
                {
                    Console.SetOut(oldOut);
                    Console.SetError(oldError);
                }
            }
        }

        static void Log(string m) {
            Console.WriteLine(m);
        }
        public static int Main(string[] args)
        {
            Log("[DEBUG-Operator] Main entry. Args: " + (args != null ? string.Join(" ", args) : "null"));
            try
            {
                Log("[DEBUG-Operator] Building composition...");
                var composition = BuildComposition();
                var command = args.Length == 0 ? "rebuild-machine-truth" : args[0].Trim().ToLowerInvariant();
                var execute = args.Any(arg => string.Equals(arg, "--execute", StringComparison.OrdinalIgnoreCase));
                Log("[DEBUG-Operator] Loading state...");
                var state = LoadState(composition);
                Log("[DEBUG-Operator] State loaded. Command: " + command);
                PublishResult publishResult = null;
                OperationReport operationReport = null;
                WaveDeltaSnapshot beforeWaveSnapshot = null;

                if (command == "run-service-firewall")
                {
                    beforeWaveSnapshot = ReadWaveDeltaSnapshot(composition);
                }

                switch (command)
                {
                    case "rebuild-machine-truth":
                        EnsurePipelineState(composition, state);
                        break;
                    case "rebuild-disk-truth":
                    case "run-service-firewall":
                        break;
                    case "run-rotated-search":
                        Log("[DEBUG-Operator] Running MarketDiscovery..."); state.Discovery = composition.MarketDiscovery.Run(composition.Policies.Discovery, DateTime.UtcNow); Log("[DEBUG-Operator] MarketDiscovery done.");
                        state.FactoryCandidates = new List<BranchCandidate>();
                        state.CourtCandidates = new List<BranchCandidate>();
                        state.TierState = new TierState { TerminalTruthStatus = "zero-terminal-truth" };
                        state.OwnerVerdict = new OwnerVerdict { Status = "hard no-winner", Reasons = new List<string> { "Discovery wave reset owner state." } };
                        state.CapitalVerdict = new CapitalVerdict { Status = "blocked", Reasons = new List<string> { "Owner not yet selected." } };
                        break;
                    case "run-branch-factory":
                        if (state.Discovery.Universe.Count == 0)
                        {
                            Log("[DEBUG-Operator] Running MarketDiscovery..."); state.Discovery = composition.MarketDiscovery.Run(composition.Policies.Discovery, DateTime.UtcNow); Log("[DEBUG-Operator] MarketDiscovery done.");
                        }

                        state.FactoryCandidates = composition.BranchFactory.Generate(state.Discovery, composition.Policies.Factory);
                        break;
                    case "run-predator-court":
                        if (state.FactoryCandidates.Count == 0)
                        {
                            if (state.Discovery.Universe.Count == 0)
                            {
                                Log("[DEBUG-Operator] Running MarketDiscovery..."); state.Discovery = composition.MarketDiscovery.Run(composition.Policies.Discovery, DateTime.UtcNow); Log("[DEBUG-Operator] MarketDiscovery done.");
                            }

                            state.FactoryCandidates = composition.BranchFactory.Generate(state.Discovery, composition.Policies.Factory);
                        }

                        state.CourtCandidates = new List<BranchCandidate>();
                        break;
                    case "run-tier-reduction":
                        if (state.CourtCandidates.Count == 0)
                        {
                            if (state.FactoryCandidates.Count == 0)
                            {
                                state.FactoryCandidates = composition.BranchFactory.Generate(state.Discovery.Universe.Count == 0 ? composition.MarketDiscovery.Run(composition.Policies.Discovery, DateTime.UtcNow) : state.Discovery, composition.Policies.Factory);
                            }

                            state.CourtCandidates = new List<BranchCandidate>();
                        }

                        state.TierState = new TierState { TerminalTruthStatus = "zero-terminal-truth", Candidates = new List<BranchCandidate>() };
                        break;
                    case "run-owner-court":
                        if (state.TierState.Candidates.Count == 0)
                        {
                            EnsureTierState(composition, state);
                        }

                        state.OwnerVerdict = new OwnerVerdict { Status = "hard-no-winner" };
                        break;
                    case "run-capital-gate":
                        if (string.IsNullOrWhiteSpace(state.OwnerVerdict.Status))
                        {
                            EnsureTierState(composition, state);
                            state.OwnerVerdict = new OwnerVerdict { Status = "hard-no-winner" };
                        }

                        state.ReplayMetrics = composition.ReplayEvaluation.Evaluate(composition.Paths, FindWinner(state));
                        state.CapitalVerdict = composition.CapitalGate.Evaluate(state.OwnerVerdict, FindWinner(state), state.ReplayMetrics, composition.Policies.Capital);
                        break;
                    case "run-true-domination":
                        EnsurePipelineState(composition, state);
                        break;
                    case "run-exact-winner-owner-emergence":
                        EnsurePipelineState(composition, state);
                        state.ReplayMetrics = composition.ReplayEvaluation.Evaluate(composition.Paths, FindWinner(state));
                        state.CapitalVerdict = composition.CapitalGate.Evaluate(state.OwnerVerdict, FindWinner(state), state.ReplayMetrics, composition.Policies.Capital);
                        break;
                    case "successor-factory-through-truth-refresh":
                        EnsurePipelineState(composition, state);
                        break;
                    case "delete-forbidden-roots":
                        operationReport = composition.MaintenanceWorkflow.DeleteForbiddenRoots(composition.Paths, composition.Policies.Allowlist, execute);
                        break;
                    case "publish-current":
                        publishResult = composition.PublishService.PublishCurrent(composition.Paths, "Release");
                        break;
                    case "install-live-services":
                        operationReport = composition.ServiceLaw.InstallServices(composition.Paths, composition.Policies.Service, execute);
                        break;
                    case "start-live-services":
                        operationReport = composition.ServiceLaw.StartServices(composition.Paths, composition.Policies.Service, execute);
                        break;
                    case "stop-live-services":
                        operationReport = composition.ServiceLaw.StopServices(composition.Paths, composition.Policies.Service, execute);
                        break;
                    case "uninstall-live-services":
                        operationReport = composition.ServiceLaw.UninstallServices(composition.Paths, composition.Policies.Service, execute);
                        break;
                    case "show-current-state":
                    case "show-next-action":
                    case "show-owner-verdict":
                        break;
                    case "close-all-positions":
                        RunCloseAllPositionsCommand(composition);
                        return 0;
                    case "force-close-legacy":
                        RunForceCloseLegacyCommand(composition);
                        return 0;
                    case "verify-mainnet-readback":
                        RunVerifyMainnetReadbackCommand(composition);
                        return 0;
                    case "doctor":
                        RunDoctorCommand(composition);
                        return 0;
                    case "replay":
                        RunReplayCommand(composition, args);
                        return 0;
                    case "bench":
                        RunBenchCommand(composition, args);
                        return 0;
                    case "backfill-funding":
                        RunBackfillFundingCommand(args);
                        break;
                    case "edgelib-backtest":
                        RunEdgeLibBacktestCommand(args);
                        break;
                    case "edgelib-backtest-trades":
                        RunEdgeLibBacktestTradesCommand(args);
                        break;
                    case "edgelib-paper":
                        RunEdgeLibPaperCommand(args);
                        break;
                    case "edgelib-paper-track":
                        RunEdgeLibPaperTrackCommand(args);
                        break;
                    case "edgelib-paper-report":
                        RunEdgeLibPaperReportCommand(args);
                        return 0; // read-only report -- return cleanly instead of falling through to the
                                  // machine-truth refresh + PruneRuntime (a report must have no side effects,
                                  // and its output must not be buried under the service-check debug stream)
                    case "edgelib-fill-report":
                        RunEdgeLibFillReportCommand(args);
                        return 0; // read-only report (same no-side-effect reasoning as edgelib-paper-report)
                    case "edgelib-closed-trade-report":
                        RunEdgeLibClosedTradeReportCommand(args);
                        return 0; // read-only report (same no-side-effect reasoning as edgelib-paper-report)
                    case "verify-trade-log":
                        return RunVerifyTradeLogCommand(args); // read-only; exit code is the audit verdict
                    case "income-report":
                        RunIncomeReportCommand(composition, args);
                        return 0; // read-only report (same no-side-effect reasoning as edgelib-paper-report)
                    case "edgelib-executor-dryrun":
                        RunEdgeLibExecutorDryRunCommand(args);
                        break;
                    case "edgelib-risk-monitor":
                        RunEdgeLibRiskMonitorCommand(args);
                        break;
                    case "edgelib-cashcarry-backtest":
                        RunEdgeLibCashCarryBacktestCommand(args);
                        break;
                    case "edgelib-cashcarry-paper":
                        RunEdgeLibCashCarryPaperCommand(args);
                        break;
                    case "edgelib-cashcarry-perphedge-backtest":
                        RunEdgeLibCashCarryPerpHedgeBacktestCommand(args);
                        break;
                    case "edgelib-exit-strategy-bench":
                        RunEdgeLibExitStrategyBenchCommand(args);
                        return 0; // read-only report -- no side effects, same contract as edgelib-paper-report
                    case "edgelib-param-sweep":
                        RunEdgeLibParamSweepCommand(args);
                        return 0;
                    case "telegram-snapshot":
                        RunTelegramSnapshotCommand(composition, args);
                        return 0;
                    case "backfill-klines":
                        RunBackfillKlinesCommand(args);
                        return 0;
                    case "backfill-spot-klines":
                        RunBackfillSpotKlinesCommand(args);
                        return 0;
                    case "backfill-quarterly-klines":
                        RunBackfillQuarterlyKlinesCommand(args);
                        return 0;
                    case "backfill-liquidations":
                        RunBackfillLiquidationsCommand(args);
                        return 0;
                    case "tardis-liquidations":
                        RunTardisLiquidationsCommand(args);
                        return 0;
                    case "liquidation-collector":
                        RunLiquidationCollectorCommand(args);
                        return 0;
                    case "converge":
                        RunConvergeCommand(composition, args);
                        return 0;
                    default:
                        Console.Error.WriteLine("Unknown command: " + command);
                        return 1;
                }

                                if (operationReport != null)
                {
                    PersistOperationReport(composition, command, operationReport);
                }

                Log("[DEBUG-Operator] Calling PruneRuntime...");
                composition.MaintenanceWorkflow.PruneRuntime(composition.Paths);
                Log("[DEBUG-Operator] PruneRuntime done.");

                Log("[DEBUG-Operator] Calling RefreshMachineTruth...");
                var snapshot = RefreshMachineTruth(composition, state, publishResult);
                Log("[DEBUG-Operator] RefreshMachineTruth done.");
                WaveDeltaStatus waveDeltaStatus = null;
                var strictWaveDeltaFailure = false;
                if (command == "run-service-firewall")
                {
                    waveDeltaStatus = BuildWaveDeltaStatus(beforeWaveSnapshot, ReadWaveDeltaSnapshot(composition));
                    strictWaveDeltaFailure = waveDeltaStatus != null
                        && string.Equals(waveDeltaStatus.Classification, "STALLED_NO_REAL_WAVE_DELTA", StringComparison.OrdinalIgnoreCase);
                }

                if (command == "show-current-state")
                {
                    Log(composition.Store.ReadText(Path.Combine(composition.Paths.RuntimeLiveRoot, "SYSTEM_STATE.json"), "{}"));
                }
                else if (command == "show-next-action")
                {
                    Log(composition.Store.ReadText(Path.Combine(composition.Paths.RuntimeLiveRoot, "next_action.json"), "{}"));
                }
                else if (command == "show-owner-verdict")
                {
                    Log(composition.Store.ReadText(Path.Combine(composition.Paths.RuntimeLiveRoot, "current_owner.json"), "{}"));
                }
                else
                {
                    if (operationReport != null)
                    {
                        Log(operationReport.Summary);
                        foreach (var step in operationReport.Steps)
                        {
                            Log(step);
                        }

                        foreach (var violation in operationReport.Violations)
                        {
                            Log("VIOLATION: " + violation);
                        }
                    }

                    if (publishResult != null)
                    {
                        Log(publishResult.Success ? "publish PASS" : "publish FAIL");
                        if (!publishResult.Success)
                        {
                            Log("Publish Blocked By: " + (publishResult.ExactBlocker ?? "None"));
                            foreach (var v in publishResult.Violations)
                            {
                                Log("Publish Violation: " + v);
                            }
                            foreach (var r in publishResult.BlockingReasons)
                            {
                                Log("Publish Blocking Reason: " + r);
                            }
                        }
                    }

                    if (waveDeltaStatus != null)
                    {
                        Log(
                            waveDeltaStatus.Classification
                            + " trades=" + waveDeltaStatus.BeforeTrades.ToString("0.####", CultureInfo.InvariantCulture) + "->" + waveDeltaStatus.AfterTrades.ToString("0.####", CultureInfo.InvariantCulture)
                            + "; expectancy=" + waveDeltaStatus.BeforeExpectancy.ToString("0.########", CultureInfo.InvariantCulture) + "->" + waveDeltaStatus.AfterExpectancy.ToString("0.########", CultureInfo.InvariantCulture)
                            + "; ci95Low=" + waveDeltaStatus.BeforeCI95Low.ToString("0.########", CultureInfo.InvariantCulture) + "->" + waveDeltaStatus.AfterCI95Low.ToString("0.########", CultureInfo.InvariantCulture)
                            + "; fillQuality=" + waveDeltaStatus.BeforeFillQualityScore.ToString("0.####", CultureInfo.InvariantCulture) + "->" + waveDeltaStatus.AfterFillQualityScore.ToString("0.####", CultureInfo.InvariantCulture)
                            + "; execCostDragPct=" + waveDeltaStatus.BeforeExecutionCostDragPct.ToString("0.####", CultureInfo.InvariantCulture) + "->" + waveDeltaStatus.AfterExecutionCostDragPct.ToString("0.####", CultureInfo.InvariantCulture)
                            + "; closeMix=" + (waveDeltaStatus.AfterCloseReasonMixSummary ?? "NONE")
                            + "; leakTop=" + (waveDeltaStatus.AfterLeakStackSummary ?? "NONE")
                            + "; lifecycle=" + (waveDeltaStatus.LifecycleDeltaObserved ? "CHANGED" : "UNCHANGED"));
                    }

                    Log(snapshot.MachineVerdict);
                }

                if (strictWaveDeltaFailure)
                {
                    return 1;
                }

                return operationReport != null && !operationReport.Success || publishResult != null && !publishResult.Success ? 1 : 0;
            }
            catch (Exception ex)
            {
                Log(ex.ToString()); Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                Apex.Platform.Persistence.JsonFileStore.WaitForQueueToDrain();
            }
        }

        private static Composition BuildComposition()
        {
            var json = new SafeJson();
            var store = new JsonFileStore(json);
            var layout = new CanonicalLayoutService();
            var paths = new RootResolver(layout).Resolve(AppDomain.CurrentDomain.BaseDirectory, AppDomain.CurrentDomain.BaseDirectory.IndexOf("\\publish\\current", StringComparison.OrdinalIgnoreCase) >= 0);
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths.SecretsRoot);
                paths.RuntimeLiveRoot = Path.Combine(paths.RuntimeRoot, "tmp", "validation_live", activeMode);
            }
            layout.EnsureNamedSkeleton(paths);
            var policies = new PolicyCatalog(store).LoadOrCreate(paths, layout.BuildAllowlist(paths));

            return new Composition
            {
                Paths = paths,
                Policies = policies,
                Store = store,
                Layout = layout,
                LogService = new BoundedLogService(),
                MarketDiscovery = new MarketDiscoveryService(),
                BranchFactory = new BranchFactoryService(),
                CapitalGate = new CapitalGateService(),
                ReplayEvaluation = new ReplayEvaluationService(store),
                ExecutionFlow = new ExecutionFlowService(),
                PortfolioGovernance = new PortfolioGovernanceService(),
                FeedbackLoop = new FeedbackLoopService(),
                MachineTruth = new MachineTruthService(store),
                ServiceLaw = new ServiceLawService(layout),
                SafetyGovernance = new SafetyGovernanceService(layout),
                DiskAudit = new DiskAuditWorkflow(layout, store),
                DoctorWorkflow = new DoctorWorkflow(),
                MaintenanceWorkflow = new MaintenanceWorkflow(layout),
                PublishService = new PublishService(store)
            };
        }

        private static OperationalState LoadState(Composition composition)
        {
            Log("[DEBUG-Operator] LoadState start...");
            DiscoveryState discovery = null;
            try
            {
                discovery = new DiscoveryState
                {
                    Universe = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "universe.json"), new List<DiscoverySlice>()),
                    CandidateQueue = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "candidate_queue.json"), new List<BranchCandidate>())
                };
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading discovery (universe.json or candidate_queue.json): " + ex.ToString());
                throw;
            }

            List<BranchCandidate> factoryCandidates = null;
            try
            {
                factoryCandidates = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "branch_factory_state.json"), new List<BranchCandidate>());
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading branch_factory_state.json: " + ex.ToString());
                throw;
            }

            List<BranchCandidate> courtCandidates = null;
            try
            {
                courtCandidates = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "predator_court.json"), new List<BranchCandidate>());
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading predator_court.json: " + ex.ToString());
                throw;
            }

            TierState tierState = null;
            try
            {
                tierState = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "current_tier_state.json"), new TierState { TerminalTruthStatus = "zero-terminal-truth" });
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading current_tier_state.json: " + ex.ToString());
                throw;
            }

            OwnerVerdict ownerVerdict = null;
            try
            {
                ownerVerdict = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "current_owner.json"), new OwnerVerdict { Status = "hard no-winner", Reasons = new List<string> { "No owner verdict has been published yet." } });
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading current_owner.json: " + ex.ToString());
                throw;
            }

            CapitalVerdict capitalVerdict = null;
            try
            {
                capitalVerdict = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_gate_proof.json"), new CapitalVerdict { Status = "blocked", Reasons = new List<string> { "Capital gate has not run yet." } });
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading capital_gate_proof.json: " + ex.ToString());
                throw;
            }

            ReplayMetrics replayMetrics = null;
            try
            {
                replayMetrics = composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeReplayRoot, "current", "metrics.json"), new ReplayMetrics());
            }
            catch (Exception ex)
            {
                Log("[DEBUG-Operator] Error loading metrics.json: " + ex.ToString());
                throw;
            }

            return new OperationalState
            {
                Discovery = discovery,
                FactoryCandidates = factoryCandidates,
                CourtCandidates = courtCandidates,
                TierState = tierState,
                OwnerVerdict = ownerVerdict,
                CapitalVerdict = capitalVerdict,
                ReplayMetrics = replayMetrics
            };
        }

                private static void EnsureTierState(Composition composition, OperationalState state)
        {
            Log("[DEBUG-Operator] EnsureTierState check early exit...");
            if (state != null
                && state.TierState != null
                && !string.IsNullOrWhiteSpace(state.TierState.TerminalTruthId)
                && state.TierState.Candidates != null
                && state.TierState.Candidates.Count > 0)
            {
                Log("[DEBUG-Operator] EnsureTierState exiting early.");
                return;
            }

            Log("[DEBUG-Operator] EnsureTierState checking Discovery...");
            if (state.Discovery.Universe.Count == 0)
            {
                Log("[DEBUG-Operator] Running MarketDiscovery..."); state.Discovery = composition.MarketDiscovery.Run(composition.Policies.Discovery, DateTime.UtcNow); Log("[DEBUG-Operator] MarketDiscovery done.");
            }

            Log("[DEBUG-Operator] EnsureTierState checking FactoryCandidates...");
            if (state.FactoryCandidates.Count == 0)
            {
                Log("[DEBUG-Operator] Running BranchFactory.Generate...");
                state.FactoryCandidates = composition.BranchFactory.Generate(state.Discovery, composition.Policies.Factory);
                Log("[DEBUG-Operator] BranchFactory.Generate done. Count: " + state.FactoryCandidates.Count);
            }

            Log("[DEBUG-Operator] EnsureTierState checking CourtCandidates...");
            if (state.CourtCandidates.Count == 0)
            {
                Log("[DEBUG-Operator] Running PredatorCourt.Score...");
                state.CourtCandidates = new List<BranchCandidate>();
                Log("[DEBUG-Operator] PredatorCourt.Score done. Count: " + state.CourtCandidates.Count);
            }

            Log("[DEBUG-Operator] Running TierGovernance.Reduce...");
            state.TierState = new TierState { TerminalTruthStatus = "zero-terminal-truth", Candidates = new List<BranchCandidate>() };
            Log("[DEBUG-Operator] TierGovernance.Reduce done.");
        }

        private static void EnsurePipelineState(Composition composition, OperationalState state)
        {
            Log("[DEBUG-Operator] EnsurePipelineState start...");
            EnsureTierState(composition, state);
            Log("[DEBUG-Operator] Running ReadActiveExecutionOwner...");
            var owner = ReadActiveExecutionOwner(composition);
            Log("[DEBUG-Operator] ReadActiveExecutionOwner done. Owner: " + (owner ?? "null"));
            Log("[DEBUG-Operator] Running OwnerCourt.Select...");
            state.OwnerVerdict = new OwnerVerdict { Status = "hard-no-winner" };
            Log("[DEBUG-Operator] OwnerCourt.Select done.");
        }

        private static string ReadActiveExecutionOwner(Composition composition)
        {
            try
            {
                var path = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json");
                if (!File.Exists(path)) return null;
                var state = composition.Store.ReadJson(path, new ExecutionSessionState());
                if (state.SessionStatus == "POSITION_ACTIVE" || state.SessionStatus == "ENTRY_PENDING" || state.SessionStatus == "EXIT_PENDING")
                    return state.OwnerSymbol;
                if ((state.SessionStatus == "CLOSED" || state.SessionStatus == "NOT_STARTED") && !string.IsNullOrWhiteSpace(state.OwnerSymbol))
                {
                    bool hasActiveExposure = state.PositionSideTruth == "LONG_POSITION" || state.PositionSideTruth == "SHORT_POSITION"
                        || (state.OpenOrderSide != "NONE" && !string.IsNullOrEmpty(state.OpenOrderSide))
                        || (state.CloseOrderSide != "NONE" && !string.IsNullOrEmpty(state.CloseOrderSide));

                    if (!hasActiveExposure)
                    {
                        try
                        {
                            var contPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "owner_continuity.txt");
                            if (File.Exists(contPath)) File.WriteAllText(contPath, string.Empty);
                        }
                        catch { }
                        return null;
                    }
                    return state.OwnerSymbol;
                }
            }
            catch { }
            try
            {
                var continuityPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "owner_continuity.txt");
                if (File.Exists(continuityPath))
                {
                    var sym = File.ReadAllText(continuityPath).Trim();
                    if (sym.Length > 0) return sym;
                }
            }
            catch { }
            return null;
        }

        private static BranchCandidate FindWinner(OperationalState state)
        {
            return state.TierState.Candidates.FirstOrDefault(candidate => candidate.CandidateId == state.OwnerVerdict.WinnerCandidateId);
        }

        private static MachineSnapshot RefreshMachineTruth(Composition composition, OperationalState state, PublishResult publishResult)
        {
            Log("[DEBUG-Operator] RefreshMachineTruth -> PersistOperationalState...");
            PersistOperationalState(composition, state, publishResult);
            var launchDirectory = AppDomain.CurrentDomain.BaseDirectory;
            var productionMode = launchDirectory.IndexOf("\\\\publish\\\\current", StringComparison.OrdinalIgnoreCase) >= 0;
            Log("[DEBUG-Operator] RefreshMachineTruth -> AutonomyCoordinator init...");
            using (var coordinator = new AutonomyCoordinator(launchDirectory, productionMode))
            {
                Log("[DEBUG-Operator] RefreshMachineTruth -> coordinator.ExecuteCycle...");
                var snapshot = coordinator.ExecuteCycle("operator", "control-plane", false);
                Log("[DEBUG-Operator] RefreshMachineTruth -> coordinator.ExecuteCycle done.");
                return snapshot;
            }
        }

        private static void PersistOperationalState(Composition composition, OperationalState state, PublishResult publishResult)
        {
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "universe.json"), state.Discovery == null ? new List<DiscoverySlice>() : state.Discovery.Universe);
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "candidate_queue.json"), state.Discovery == null ? new List<BranchCandidate>() : state.Discovery.CandidateQueue);
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "branch_factory_state.json"), state.FactoryCandidates ?? new List<BranchCandidate>());
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "predator_court.json"), state.CourtCandidates ?? new List<BranchCandidate>());
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "current_tier_state.json"), state.TierState ?? new TierState { TerminalTruthStatus = "zero-terminal-truth" });
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "current_owner.json"), state.OwnerVerdict ?? new OwnerVerdict { Status = "hard no-winner" });
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_gate_proof.json"), state.CapitalVerdict ?? new CapitalVerdict { Status = "blocked" });
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeReplayRoot, "current", "metrics.json"), state.ReplayMetrics ?? new ReplayMetrics());

            if (publishResult != null)
            {
                composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "last_publish_result.json"), publishResult);
            }
        }

        private static void PersistOperationReport(Composition composition, string command, OperationReport operationReport)
        {
            composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "last_operation_report.json"), operationReport);
            composition.Store.WriteText(Path.Combine(composition.Paths.RuntimeReportsRoot, "current_operation_report.md"), BuildOperationReport(command, operationReport));

            var commandArtifactName = MapOperationArtifactName(command);
            if (!string.IsNullOrWhiteSpace(commandArtifactName))
            {
                composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, commandArtifactName + ".json"), operationReport);
                composition.Store.WriteText(Path.Combine(composition.Paths.RuntimeReportsRoot, "current_" + commandArtifactName + ".md"), BuildOperationReport(command, operationReport));
            }

            if (command.IndexOf("service", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                composition.Store.WriteJson(Path.Combine(composition.Paths.RuntimeLiveRoot, "last_service_operation.json"), operationReport);
                composition.Store.WriteText(Path.Combine(composition.Paths.RuntimeReportsRoot, "current_service_operation.md"), BuildOperationReport(command, operationReport));
            }
        }



        private static string MapOperationArtifactName(string command)
        {
            switch (command)
            {
                case "install-live-services":
                    return "install_service_operation";
                case "start-live-services":
                    return "start_service_operation";
                case "stop-live-services":
                    return "stop_service_operation";
                case "uninstall-live-services":
                    return "uninstall_service_operation";
                default:
                    return null;
            }
        }

        private static string BuildOperationReport(string command, OperationReport operationReport)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "# Current Operation Report",
                string.Empty,
                "- Command: " + command,
                "- Success: " + operationReport.Success,
                "- Summary: " + operationReport.Summary,
                "- Steps: " + (operationReport.Steps.Count == 0 ? "none" : string.Join(" | ", operationReport.Steps)),
                "- Violations: " + (operationReport.Violations.Count == 0 ? "none" : string.Join(" | ", operationReport.Violations))
            });
        }

        private static WaveDeltaSnapshot ReadWaveDeltaSnapshot(Composition composition)
        {
            var ascensionPath = Path.Combine(composition.Paths.RuntimeProofsRoot, "intelligence_ascension_proof.json");
            if (!File.Exists(ascensionPath))
            {
                return null;
            }

            var ascensionJson = composition.Store.ReadText(ascensionPath, "");
            if (string.IsNullOrWhiteSpace(ascensionJson))
            {
                return null;
            }

            var totalTrades = ExtractNumber(ascensionJson, "TotalTrades");
            var expectancy = ExtractNumber(ascensionJson, "Expectancy");
            if (!totalTrades.HasValue || !expectancy.HasValue)
            {
                return null;
            }

            var strengtheningPath = Path.Combine(composition.Paths.RuntimeProofsRoot, "total_strengthening_analytics.json");
            var strengtheningJson = File.Exists(strengtheningPath)
                ? composition.Store.ReadText(strengtheningPath, "")
                : string.Empty;

            var ci95Low = ExtractNumberWithFallback(strengtheningJson, new[]
            {
                "ApexCI95Low",
                "MasterCI95Low",
                "OmegaCI95Low",
                "HardCI95Low",
                "SuperCI95Low"
            }) ?? 0.0;

            var ci95High = ExtractNumberWithFallback(strengtheningJson, new[]
            {
                "ApexCI95High",
                "MasterCI95High",
                "OmegaCI95High",
                "HardCI95High",
                "SuperCI95High"
            }) ?? 0.0;

            var fillQualityScore = ExtractNumberWithFallback(strengtheningJson, new[]
            {
                "ExecutionFillQualityScore",
                "FillRate"
            }) ?? 0.0;

            var executionCostDragPct = ExtractNumberWithFallback(strengtheningJson, new[]
            {
                "ApexCostDragPct",
                "MasterCostDragPct",
                "OmegaCostDragPct",
                "HardCostDragPct",
                "SuperCostDragPct"
            }) ?? 0.0;

            var fillQualityVerdict = ExtractStringWithFallback(strengtheningJson, new[]
            {
                "ExecutionFillQualityVerdict",
                "NoGimmicksExecutionCostVerdict"
            }) ?? "UNKNOWN";

            var closeReasonMixSummary = ExtractLiteralWithFallback(strengtheningJson, new[]
            {
                "CostStackByCloseReason",
                "ExecutionCostAttributionByCloseReason"
            }) ?? "NONE";

            var leakOwner1 = ExtractStringWithFallback(strengtheningJson, new[] { "MoneyLeakTop1Owner", "TTTopMoneyLeak", "NoGimmicksTopMoneyLeak" }) ?? "NONE";
            var leakOwner2 = ExtractString(strengtheningJson, "MoneyLeakTop2Owner") ?? "NONE";
            var leakOwner3 = ExtractString(strengtheningJson, "MoneyLeakTop3Owner") ?? "NONE";
            var leakFix1 = ExtractString(strengtheningJson, "MoneyLeakTop1FixPath") ?? "NONE";

            var lastClosedPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.last_closed.json");
            var lastClosed = File.Exists(lastClosedPath)
                ? composition.Store.ReadJson(lastClosedPath, new ExecutionSessionState())
                : new ExecutionSessionState();

            var sessionCost = lastClosed.RealizedExecutionCostUsdt;
            if (sessionCost == 0m)
            {
                var execPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json");
                var exec = File.Exists(execPath)
                    ? composition.Store.ReadJson(execPath, new ExecutionSessionState())
                    : new ExecutionSessionState();
                sessionCost = exec.RealizedExecutionCostUsdt;
            }

            return new WaveDeltaSnapshot
            {
                TotalTrades = totalTrades.Value,
                Expectancy = expectancy.Value,
                CI95Low = ci95Low,
                CI95High = ci95High,
                FillQualityScore = fillQualityScore,
                FillQualityVerdict = fillQualityVerdict,
                ExecutionCostDragPct = executionCostDragPct,
                CloseReasonMixSummary = Truncate(closeReasonMixSummary, 240),
                LeakStackSummary = Truncate(leakOwner1 + "," + leakOwner2 + "," + leakOwner3 + "|fix=" + leakFix1, 240),
                LastClosedSessionId = lastClosed.SessionId ?? string.Empty,
                LastClosedAtUtc = lastClosed.SessionClosedAtUtc ?? string.Empty,
                LastClosedReason = lastClosed.CloseReason ?? string.Empty,
                LastExecutionCostUsdt = (double)sessionCost
            };
        }

        private static WaveDeltaStatus BuildWaveDeltaStatus(WaveDeltaSnapshot before, WaveDeltaSnapshot after)
        {
            if (before == null || after == null)
            {
                return null;
            }

            var lifecycleChanged = !string.Equals(before.LastClosedSessionId ?? string.Empty, after.LastClosedSessionId ?? string.Empty, StringComparison.Ordinal)
                || !string.Equals(before.LastClosedAtUtc ?? string.Empty, after.LastClosedAtUtc ?? string.Empty, StringComparison.Ordinal)
                || !string.Equals(before.LastClosedReason ?? string.Empty, after.LastClosedReason ?? string.Empty, StringComparison.Ordinal);
            var stalled = Math.Abs(after.TotalTrades - before.TotalTrades) < 0.0001
                && Math.Abs(after.Expectancy - before.Expectancy) < 0.00000001
                && Math.Abs(after.CI95Low - before.CI95Low) < 0.00000001
                && Math.Abs(after.FillQualityScore - before.FillQualityScore) < 0.0001
                && Math.Abs(after.ExecutionCostDragPct - before.ExecutionCostDragPct) < 0.0001
                && !lifecycleChanged;
            return new WaveDeltaStatus
            {
                Classification = stalled ? "STALLED_NO_REAL_WAVE_DELTA" : "ONE_WAVE_DELTA_OK",
                BeforeTrades = before.TotalTrades,
                AfterTrades = after.TotalTrades,
                BeforeExpectancy = before.Expectancy,
                AfterExpectancy = after.Expectancy,
                BeforeCI95Low = before.CI95Low,
                AfterCI95Low = after.CI95Low,
                BeforeFillQualityScore = before.FillQualityScore,
                AfterFillQualityScore = after.FillQualityScore,
                BeforeExecutionCostDragPct = before.ExecutionCostDragPct,
                AfterExecutionCostDragPct = after.ExecutionCostDragPct,
                AfterCloseReasonMixSummary = after.CloseReasonMixSummary,
                AfterLeakStackSummary = after.LeakStackSummary,
                LifecycleDeltaObserved = lifecycleChanged
            };
        }

        private static double? ExtractNumber(string json, string key)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key)) return null;
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(?<v>-?[0-9]+(?:\\.[0-9]+)?)", RegexOptions.IgnoreCase);
            double v;
            if (!m.Success || !double.TryParse(m.Groups["v"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return null;
            return v;
        }

        private static double? ExtractNumberWithFallback(string json, IEnumerable<string> keys)
        {
            if (keys == null) return null;
            foreach (var k in keys)
            {
                var v = ExtractNumber(json, k);
                if (v.HasValue) return v;
            }
            return null;
        }

        private static string ExtractString(string json, string key)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key)) return null;
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"(?<v>(?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            return m.Groups["v"].Value;
        }

        private static string ExtractStringWithFallback(string json, IEnumerable<string> keys)
        {
            if (keys == null) return null;
            foreach (var k in keys)
            {
                var v = ExtractString(json, k);
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return null;
        }

        private static string ExtractLiteralWithFallback(string json, IEnumerable<string> keys)
        {
            if (string.IsNullOrWhiteSpace(json) || keys == null) return null;
            foreach (var k in keys)
            {
                var m = Regex.Match(json, "\"" + Regex.Escape(k) + "\"\\s*:\\s*(?<v>(\\[[^\\]]*\\]|\\{[^\\}]*\\}))", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (m.Success)
                    return Regex.Replace(m.Groups["v"].Value, "\\s+", " ").Trim();
            }
            return null;
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return value;
            if (max <= 0 || value.Length <= max) return value;
            return value.Substring(0, max);
        }

        private sealed class Composition
        {
            public CanonicalPaths Paths { get; set; }
            public PolicyBundle Policies { get; set; }
            public JsonFileStore Store { get; set; }
            public CanonicalLayoutService Layout { get; set; }
            public BoundedLogService LogService { get; set; }
            public MarketDiscoveryService MarketDiscovery { get; set; }
            public BranchFactoryService BranchFactory { get; set; }
            public CapitalGateService CapitalGate { get; set; }
            public ReplayEvaluationService ReplayEvaluation { get; set; }
            public ExecutionFlowService ExecutionFlow { get; set; }
            public PortfolioGovernanceService PortfolioGovernance { get; set; }
            public FeedbackLoopService FeedbackLoop { get; set; }
            public MachineTruthService MachineTruth { get; set; }
            public ServiceLawService ServiceLaw { get; set; }
            public SafetyGovernanceService SafetyGovernance { get; set; }
            public DiskAuditWorkflow DiskAudit { get; set; }
            public DoctorWorkflow DoctorWorkflow { get; set; }
            public MaintenanceWorkflow MaintenanceWorkflow { get; set; }
            public PublishService PublishService { get; set; }
        }

        private sealed class OperationalState
        {
            public DiscoveryState Discovery { get; set; }
            public List<BranchCandidate> FactoryCandidates { get; set; }
            public List<BranchCandidate> CourtCandidates { get; set; }
            public TierState TierState { get; set; }
            public OwnerVerdict OwnerVerdict { get; set; }
            public CapitalVerdict CapitalVerdict { get; set; }
            public ReplayMetrics ReplayMetrics { get; set; }
        }

        private sealed class WaveDeltaSnapshot
        {
            public double TotalTrades { get; set; }
            public double Expectancy { get; set; }
            public double CI95Low { get; set; }
            public double CI95High { get; set; }
            public double FillQualityScore { get; set; }
            public string FillQualityVerdict { get; set; }
            public double ExecutionCostDragPct { get; set; }
            public string CloseReasonMixSummary { get; set; }
            public string LeakStackSummary { get; set; }
            public string LastClosedSessionId { get; set; }
            public string LastClosedAtUtc { get; set; }
            public string LastClosedReason { get; set; }
            public double LastExecutionCostUsdt { get; set; }
        }

        private sealed class WaveDeltaStatus
        {
            public string Classification { get; set; }
            public double BeforeTrades { get; set; }
            public double AfterTrades { get; set; }
            public double BeforeExpectancy { get; set; }
            public double AfterExpectancy { get; set; }
            public double BeforeCI95Low { get; set; }
            public double AfterCI95Low { get; set; }
            public double BeforeFillQualityScore { get; set; }
            public double AfterFillQualityScore { get; set; }
            public double BeforeExecutionCostDragPct { get; set; }
            public double AfterExecutionCostDragPct { get; set; }
            public string AfterCloseReasonMixSummary { get; set; }
            public string AfterLeakStackSummary { get; set; }
            public bool LifecycleDeltaObserved { get; set; }
        }

        private static void RunCloseAllPositionsCommand(Composition composition)
        {
            Log("===============================================================================");
            Log("                       APEX CLOSE ALL TESTNET TRADES COMMAND                   ");
            Log("===============================================================================");
            
            try
            {
                string secretPath = Path.Combine(composition.Paths.SecretsRoot, "binance", "testnet.json");
                if (!File.Exists(secretPath))
                {
                    Log("[ERROR] testnet.json credentials file not found!");
                    return;
                }
                
                var profile = composition.Store.ReadJson(secretPath, new BinanceSecretProfile());
                var client = new UnifiedExchangeClient(profile);
                
                Log("Fetching all open orders on Binance Testnet...");
                string err;
                var openOrders = client.GetAllOpenOrders(out err);
                if (!string.IsNullOrEmpty(err))
                {
                    Log("[ERROR] Failed to fetch open orders: " + err);
                }
                else if (openOrders != null && openOrders.Count > 0)
                {
                    Log(string.Format("Found {0} open orders. Cancelling all...", openOrders.Count));
                    foreach (var order in openOrders)
                    {
                        var res = client.CancelOrder(order.Symbol, order.OrderId);
                        Log(string.Format("  Cancelled order {0} for {1}: {2}", order.OrderId, order.Symbol, res.Success ? "SUCCESS" : "FAILED"));
                    }
                }
                else
                {
                    Log("No open orders found.");
                }
                
                Log("Fetching all futures positions on Binance Testnet...");
                var positions = client.GetFuturesPositions(out err);
                if (!string.IsNullOrEmpty(err))
                {
                    Log("[ERROR] Failed to fetch positions: " + err);
                }
                else if (positions != null && positions.Count > 0)
                {
                    var openPositions = positions.Where(p => Math.Abs(p.PositionAmt) > 0m).ToList();
                    if (openPositions.Count > 0)
                    {
                        Log(string.Format("Found {0} open positions. Closing all via Market Reduce-Only orders...", openPositions.Count));
                        foreach (var pos in openPositions)
                        {
                            string closeSide = pos.PositionAmt > 0m ? "SELL" : "BUY";
                            decimal closeQty = Math.Abs(pos.PositionAmt);
                            Log(string.Format("  Closing {0} position for {1} (Amt: {2}) with market {3} order...", 
                                pos.PositionAmt > 0m ? "LONG" : "SHORT", pos.Symbol, pos.PositionAmt, closeSide));
                            
                            var res = client.PlaceMarketOrder(pos.Symbol, closeSide, closeQty, "apex-cleanup-" + DateTime.UtcNow.Ticks, true);
                            Log(string.Format("    Result: {0}", res.Success ? "SUCCESS" : "FAILED (" + res.Error + ")"));
                        }
                    }
                    else
                    {
                        Log("No open positions found.");
                    }
                }
                else
                {
                    Log("No positions found.");
                }
                
                Log("Account cleanup completed successfully.");
            }
            catch (Exception ex)
            {
                Log("[FATAL ERROR] Cleanup failed: " + ex.ToString());
            }
        }

        // One-time operator-authorized cutover command (2026-07-15, horizon-removal teardown).
        // Force-closes any currently-open legacy horizon-engine paper position (primary and/or
        // secondary slot) via FastLoopOrchestrator.ForceCloseAllOpenLegacyPositions, which reuses
        // the same UnifiedExchangeClient.PlaceMarketOrder(reduceOnly:true) + ApplySellFill
        // primitives already used by the codebase's own EMERGENCY_TAKER_EXIT path. Uses the exact
        // same routing-driven client construction as FastLoopOrchestrator.RunCycle (routing profile
        // -> secrets/binance/{profile}.json, falling back to testnet.json) so it operates against
        // the same exchange client the live engine itself would build -- no separate/mocked path.
        // Read-only, no mutation, ever. Independently verifies real Binance MAINNET account state
        // (open orders + open positions) directly against secrets/binance/mainnet.json, regardless of
        // what routing.profiles.json currently resolves to. Added 2026-07-15 after a near-miss where a
        // force-close CLI run inherited APEX_MOCK_EXCHANGE=true from the shell and (combined with
        // mainnet_paper's TestnetGuardPass) nearly routed a signed reduce-only order to real mainnet.
        // READ-ONLY per-trade cost measurement against the exchange's own income ledger (2026-08-13).
        //
        // WHY. The live-vs-bench reconciliation reports a gap between the internal ledger
        // (capital0 + realized) and the exchange (margin - unrealized). That gap CANNOT be decomposed
        // from local files: closed_trades.jsonl records fill prices and an ESTIMATED carry, and
        // el_fill_events.jsonl records no commission at all -- so fees and actual funding are simply
        // not observable on this side. The gap was nearly mis-diagnosed as an accelerating per-trade
        // booking bug; measuring it twice 20 minutes apart with zero closes showed it moving $0.047
        // on mark-to-market alone, because its exchange side is margin-minus-unrealized over live
        // positions. Only /fapi/v1/income carries the truth: REALIZED_PNL + COMMISSION + FUNDING_FEE.
        //
        // Deliberately a command and not a Python script: research tooling in this repo never holds
        // credentials -- the service makes signed calls and writes evidence to disk (live_vs_bench.py
        // reads balance_debug.txt for exactly this reason). This keeps that boundary intact.
        //
        // Read-only, no mutation, ever. Same client the live engine builds, same mainnet.json.
        private static void RunIncomeReportCommand(Composition composition, string[] args)
        {
            string mode = args.Length > 1 ? args[1] : "mainnet";
            int delayMs = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 500;

            // SYMBOL CAP, added 2026-08-13 after this command earned a real Binance IP ban.
            // /fapi/v1/income is a SIGNED endpoint and this account has traded 138 distinct symbols,
            // so one full sweep is 138 weighted calls. Running it three times inside half an hour --
            // twice only to re-verify a formatting bug in this very method -- tripped -1003 and got
            // the IP banned for ~12 minutes WHILE 16 positions were open. Nothing was lost (websocket
            // kept feeding the live loop, no forced closes, breaker untouched) but the live service
            // could not read its balance over REST for the duration. That is not an acceptable cost
            // for re-checking a print statement.
            //
            // The universe is therefore capped by default. A full sweep is still available but must
            // be asked for explicitly, so it is a decision rather than an accident.
            int maxSymbols = 25;
            bool fullSweep = false;
            if (args.Length > 3)
            {
                if (string.Equals(args[3], "all", StringComparison.OrdinalIgnoreCase)) fullSweep = true;
                else maxSymbols = int.Parse(args[3], CultureInfo.InvariantCulture);
            }

            Log("===============================================================================");
            Log("        APEX EXCHANGE INCOME REPORT (read-only, no mutation)                   ");
            Log("===============================================================================");

            string journalDir = Path.Combine(@"C:\APEX\runtime\live", mode);
            string journalPath = Path.Combine(journalDir, "closed_trades.jsonl");
            if (!File.Exists(journalPath))
            {
                Log("[ERROR] closed_trades.jsonl not found at " + journalPath);
                return;
            }

            // Distinct symbols we actually traded, in first-seen order. Income is a per-symbol
            // endpoint, so the universe is defined by our own journal rather than the exchange's
            // full listing -- asking about symbols we never touched would be pure API cost.
            var symbols = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bookedBySymbol = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            decimal bookedTotal = 0m;
            decimal notionalTotal = 0m;
            int journalRows = 0;
            long earliestEntryMs = 0L;
            decimal bookedQueried = 0m;
            foreach (string rawLine in File.ReadAllLines(journalPath))
            {
                string line = rawLine == null ? string.Empty : rawLine.Trim();
                if (line.Length == 0) continue;
                string sym = ExtractJsonString(line, "symbol");
                if (string.IsNullOrEmpty(sym)) continue;
                journalRows++;
                decimal booked = ExtractJsonDecimal(line, "realizedPnl");
                bookedTotal += booked;
                // Notional is carried so a fee measurement can be turned into bps by whoever reads
                // this. Without it the commission total is an absolute USD figure with nothing to
                // divide by, and bench.py's fee calibration correctly refuses to guess a denominator.
                notionalTotal += ExtractJsonDecimal(line, "notional");
                // The earliest ENTRY in the journal is the only honest lower bound for the exchange
                // query: income earned by a position opened then can be stamped at any moment during
                // its life. Anything later silently truncates the comparison, which is the defect this
                // now exists to prevent.
                decimal entryMsDec = ExtractJsonDecimal(line, "entryMs");
                if (entryMsDec > 0m)
                {
                    long em = (long)entryMsDec;
                    if (earliestEntryMs == 0L || em < earliestEntryMs) earliestEntryMs = em;
                }
                if (bookedBySymbol.ContainsKey(sym)) bookedBySymbol[sym] = bookedBySymbol[sym] + booked;
                else bookedBySymbol[sym] = booked;
                if (seen.Add(sym)) symbols.Add(sym);
            }
            Log(string.Format(CultureInfo.InvariantCulture,
                "journal: {0} closed rows across {1} distinct symbols   booked realized total = {2:F4} USD",
                journalRows, symbols.Count, bookedTotal));

            // A day of margin before the first entry: income can be stamped fractionally earlier than
            // the fill that caused it, and over-reaching costs nothing while under-reaching silently
            // drops rows -- the asymmetry that produced this whole defect.
            long incomeStartMs = earliestEntryMs > 0L ? earliestEntryMs - 86400000L : 0L;
            Log(string.Format(CultureInfo.InvariantCulture,
                "income window: startTime={0} ({1:yyyy-MM-dd HH:mm} UTC). Unbounded would return only the recent 7 DAYS.",
                incomeStartMs,
                incomeStartMs > 0L ? DateTimeOffset.FromUnixTimeMilliseconds(incomeStartMs).UtcDateTime : DateTime.MinValue));

            string binanceProfilePath = Path.Combine(composition.Paths.SecretsRoot, "binance", "mainnet.json");
            if (!File.Exists(binanceProfilePath))
            {
                Log("[ERROR] mainnet.json credentials file not found at " + binanceProfilePath);
                return;
            }
            var profile = composition.Store.ReadJson(binanceProfilePath, new BinanceSecretProfile());
            var client = new UnifiedExchangeClient(profile);

            decimal totRealized = 0m, totCommission = 0m, totFunding = 0m, totOther = 0m;
            int okSymbols = 0, failedSymbols = 0;
            var perSymbol = new List<string>();
            var nonUsdtByAsset = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var otherByType = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            int queryCount = fullSweep ? symbols.Count : Math.Min(maxSymbols, symbols.Count);
            if (queryCount < symbols.Count)
            {
                Log(string.Format(CultureInfo.InvariantCulture,
                    "SYMBOL CAP: querying {0} of {1} symbols (delay {2}ms). Totals below are a PARTIAL universe,",
                    queryCount, symbols.Count, delayMs));
                Log("            not the account total. Pass 'all' as the 4th argument for a full sweep --");
                Log("            that is 1 signed call per symbol and has caused a -1003 IP ban before.");
            }

            for (int i = 0; i < queryCount; i++)
            {
                string symbol = symbols[i];
                string err;
                // BOUND THE WINDOW TO THE LEDGER'S OWN SPAN. Without startTime the endpoint returns
                // only the recent 7 days, so this report was comparing 23 days of booked trades
                // against 7 days of exchange income and calling the shortfall "drift". A symbol last
                // traded eight days ago answered "success, zero rows", which reads identically to
                // "this symbol earned nothing" -- and those were exactly the symbols carrying the gap.
                var rows = client.GetIncomeHistory(symbol, 1000, incomeStartMs, out err);
                if (!string.IsNullOrEmpty(err))
                {
                    failedSymbols++;
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0}: [ERROR] {1}", symbol, err));
                    System.Threading.Thread.Sleep(delayMs);
                    continue;
                }
                okSymbols++;
                decimal r = 0m, c = 0m, f = 0m, o = 0m;
                for (int j = 0; j < rows.Count; j++)
                {
                    var row = rows[j];
                    string t = row.IncomeType == null ? string.Empty : row.IncomeType.ToUpperInvariant();
                    string asset = row.Asset == null ? string.Empty : row.Asset.ToUpperInvariant();

                    // UNIT DISCIPLINE (added after the first run drew a conclusion without it).
                    // /fapi/v1/income mixes assets in one stream: realized PnL and funding settle in
                    // USDT, but COMMISSION settles in BNB whenever the BNB fee discount is active --
                    // and this account pays fees in BNB, so its USDT commission is ~0 while real fees
                    // are leaving the BNB balance. Summing Income across assets silently adds BNB
                    // units to a USD total. Non-USDT rows are therefore tallied SEPARATELY and never
                    // folded into the USD figures; converting them would need a price and this report
                    // deliberately does not guess one.
                    if (asset != "USDT")
                    {
                        if (!nonUsdtByAsset.ContainsKey(asset)) nonUsdtByAsset[asset] = 0m;
                        nonUsdtByAsset[asset] = nonUsdtByAsset[asset] + row.Income;
                        continue;
                    }

                    if (t == "REALIZED_PNL") r += row.Income;
                    else if (t == "COMMISSION") c += row.Income;
                    else if (t == "FUNDING_FEE") f += row.Income;
                    else
                    {
                        // Name the residual instead of lumping it. The first full sweep produced an
                        // 'other' bucket of +1.1369 USDT with no way to tell what it was, which left
                        // the headline diff ambiguous by more than a dollar; a 25-symbol probe then
                        // showed 'other' empty, proving it lives in symbols the probe never reached.
                        // Carrying the TYPE means one full sweep answers this instead of two.
                        o += row.Income;
                        string typeKey = t.Length == 0 ? "(blank)" : t;
                        if (!otherByType.ContainsKey(typeKey)) otherByType[typeKey] = 0m;
                        otherByType[typeKey] = otherByType[typeKey] + row.Income;
                    }
                }
                totRealized += r; totCommission += c; totFunding += f; totOther += o;
                decimal bookedSym = bookedBySymbol.ContainsKey(symbol) ? bookedBySymbol[symbol] : 0m;
                bookedQueried += bookedSym;
                // NOTE: the closing brace is appended separately on purpose. Written inline as
                // "...{7:F8}}}" the .NET formatter swallows it into the format specifier ("F8}"),
                // which silently emits "-F8" instead of the number and produces invalid JSON --
                // caught on the first real run, after the totals (logged separately) were already
                // correct, so the corruption was only in the per-symbol detail.
                perSymbol.Add(string.Format(CultureInfo.InvariantCulture,
                    "{{\"symbol\":\"{0}\",\"realized\":{1:F8},\"commission\":{2:F8},\"funding\":{3:F8},\"other\":{4:F8},\"exchange_net\":{5:F8},\"booked\":{6:F8},\"diff\":{7:F8}",
                    symbol, r, c, f, o, r + c + f + o, bookedSym, bookedSym - (r + c + f + o)) + "}");
                System.Threading.Thread.Sleep(delayMs);
            }

            decimal exchangeNet = totRealized + totCommission + totFunding + totOther;
            Log("-------------------------------------------------------------------------------");
            Log(string.Format(CultureInfo.InvariantCulture, "symbols queried OK: {0}   failed: {1}", okSymbols, failedSymbols));
            Log(string.Format(CultureInfo.InvariantCulture, "  REALIZED_PNL   {0,12:F4} USD", totRealized));
            Log(string.Format(CultureInfo.InvariantCulture, "  COMMISSION     {0,12:F4} USD", totCommission));
            Log(string.Format(CultureInfo.InvariantCulture, "  FUNDING_FEE    {0,12:F4} USD", totFunding));
            Log(string.Format(CultureInfo.InvariantCulture, "  other          {0,12:F4} USD", totOther));
            Log(string.Format(CultureInfo.InvariantCulture, "  EXCHANGE NET   {0,12:F4} USD", exchangeNet));
            // COMPARE THE SAME UNIVERSE ON BOTH SIDES (fixed 2026-08-15).
            //
            // The headline used bookedTotal -- the ledger across ALL 145 symbols -- against an exchange
            // figure covering only the symbols actually queried. Under the 25-symbol cap that is 145
            // symbols of ledger minus 25 symbols of exchange, and the "DIFF" it produced was not a
            // reconciliation of anything. It nevertheless looked plausible for days ($7.93, then $9.30)
            // and was alerted on daily.
            //
            // Both sides are now summed over the SAME queried set. The all-symbol total is still shown,
            // labelled as what it is, because it is the right number once a full sweep is run.
            Log(string.Format(CultureInfo.InvariantCulture,
                "  BOOKED (ledger, {0} queried symbols){1,12:F4} USD", okSymbols, bookedQueried));
            Log(string.Format(CultureInfo.InvariantCulture,
                "  DIFF (booked - exchange, same universe) {0,12:F4} USD", bookedQueried - exchangeNet));
            if (queryCount < symbols.Count)
            {
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  (ledger across ALL {0} symbols is {1:F4} USD -- not comparable to a capped sweep)",
                    symbols.Count, bookedTotal));
            }
            if (otherByType.Count > 0)
            {
                Log("  -- 'other' USDT income broken out by type (what the residual actually is):");
                foreach (var kv in otherByType)
                    Log(string.Format(CultureInfo.InvariantCulture, "     {0,-28} {1,12:F8}", kv.Key, kv.Value));
            }
            if (nonUsdtByAsset.Count > 0)
            {
                Log("  -- non-USDT income, NOT included in the USD totals above (no price is guessed):");
                foreach (var kv in nonUsdtByAsset)
                    Log(string.Format(CultureInfo.InvariantCulture, "     {0,-8} {1,14:F8}", kv.Key, kv.Value));
            }
            if (failedSymbols > 0)
                Log("NOTE: some symbols failed; treat the totals as a LOWER bound, not a complete measurement.");
            Log("===============================================================================");

            try
            {
                string outPath = Path.Combine(@"C:\APEX\storage\research", "exchange_income.json");
                var sb = new System.Text.StringBuilder();
                sb.Append("{\"generated_utc\":\"").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append("\",");
                sb.Append("\"mode\":\"").Append(mode).Append("\",");
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "\"symbols_ok\":{0},\"symbols_failed\":{1},\"symbols_in_journal\":{9},\"full_sweep\":{10},\"measured_notional_usd\":{11:F4},\"realized_pnl\":{2:F8},\"commission\":{3:F8},\"funding_fee\":{4:F8},\"other\":{5:F8},\"exchange_net\":{6:F8},\"booked_total\":{7:F8},\"diff_booked_minus_exchange\":{8:F8},",
                    okSymbols, failedSymbols, totRealized, totCommission, totFunding, totOther, exchangeNet, bookedTotal, bookedTotal - exchangeNet,
                    symbols.Count, (queryCount >= symbols.Count) ? "true" : "false", notionalTotal));
                // Emitted so a consumer can SEE that the USD commission is not the whole cost.
                // bench.py refuses to adopt a fee model while this is non-empty, rather than believe
                // a ~0 USD commission means trading is free.
                var nonUsdtParts = new List<string>();
                foreach (var kv in nonUsdtByAsset)
                    nonUsdtParts.Add(string.Format(CultureInfo.InvariantCulture, "\"{0}\":{1:F8}", kv.Key, kv.Value));
                sb.Append("\"non_usdt_income\":{").Append(string.Join(",", nonUsdtParts.ToArray())).Append("},");
                sb.Append("\"per_symbol\":[").Append(string.Join(",", perSymbol.ToArray())).Append("]}");
                File.WriteAllText(outPath, sb.ToString());
                Log("written: " + outPath);
            }
            catch (Exception ex)
            {
                Log("[WARN] could not write exchange_income.json: " + ex.Message);
            }
        }

        // Minimal field readers for the compact JSONL the ledger writes. Deliberately not a full JSON
        // parser: closed_trades.jsonl is written by this repo in a known flat shape, and pulling in a
        // serializer here would be more surface than the two fields this report needs.
        private static string ExtractJsonString(string line, string key)
        {
            string needle = "\"" + key + "\":\"";
            int i = line.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            i += needle.Length;
            int j = line.IndexOf('"', i);
            return j > i ? line.Substring(i, j - i) : null;
        }

        private static decimal ExtractJsonDecimal(string line, string key)
        {
            string needle = "\"" + key + "\":";
            int i = line.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return 0m;
            i += needle.Length;
            int j = i;
            while (j < line.Length && (char.IsDigit(line[j]) || line[j] == '-' || line[j] == '+' || line[j] == '.' || line[j] == 'e' || line[j] == 'E')) j++;
            decimal parsed;
            string slice = line.Substring(i, j - i);
            return decimal.TryParse(slice, System.Globalization.NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ? parsed : 0m;
        }

        private static void RunVerifyMainnetReadbackCommand(Composition composition)
        {
            Log("===============================================================================");
            Log("            APEX READ-ONLY MAINNET ACCOUNT VERIFICATION (no mutation)          ");
            Log("===============================================================================");
            try
            {
                var binanceProfilePath = Path.Combine(composition.Paths.SecretsRoot, "binance", "mainnet.json");
                if (!File.Exists(binanceProfilePath))
                {
                    Log("[ERROR] mainnet.json credentials file not found at " + binanceProfilePath);
                    return;
                }
                var profile = composition.Store.ReadJson(binanceProfilePath, new BinanceSecretProfile());
                var client = new UnifiedExchangeClient(profile);

                Log("Binance profile: mainnet (" + binanceProfilePath + ")");

                string err;
                Log("Fetching ALL open orders on real Binance MAINNET (read-only)...");
                var openOrders = client.GetAllOpenOrders(out err);
                if (!string.IsNullOrEmpty(err)) { Log("[ERROR] " + err); }
                else if (openOrders == null || openOrders.Count == 0) { Log("RESULT: 0 open orders."); }
                else
                {
                    Log(string.Format("RESULT: {0} open orders found:", openOrders.Count));
                    foreach (var o in openOrders)
                        Log(string.Format("  {0} {1} orderId={2}", o.Symbol, o.Side, o.OrderId));
                }

                Log("Fetching ALL futures positions on real Binance MAINNET (read-only)...");
                var positions = client.GetFuturesPositions(out err);
                if (!string.IsNullOrEmpty(err)) { Log("[ERROR] " + err); }
                else
                {
                    var openPositions = (positions ?? new List<BinanceFuturesPosition>()).Where(p => Math.Abs(p.PositionAmt) > 0m).ToList();
                    if (openPositions.Count == 0) { Log("RESULT: 0 open positions."); }
                    else
                    {
                        Log(string.Format("RESULT: {0} open positions found:", openPositions.Count));
                        foreach (var p in openPositions)
                            Log(string.Format("  {0} {1} amt={2}", p.Symbol, p.PositionAmt > 0m ? "LONG" : "SHORT", p.PositionAmt));
                    }
                }
                Log("Verification complete.");
            }
            catch (Exception ex)
            {
                Log("[FATAL ERROR] verify-mainnet-readback failed: " + ex.ToString());
            }
        }

        private static void RunForceCloseLegacyCommand(Composition composition)
        {
            Log("===============================================================================");
            Log("        APEX OPERATOR FORCE-CLOSE LEGACY HORIZON POSITIONS (ONE-TIME CUTOVER)   ");
            Log("===============================================================================");

            try
            {
                var routing = composition.Store.ReadJson(
                    Path.Combine(composition.Paths.SecretsRoot, "routing", "routing.profiles.json"),
                    new RoutingProfile());
                string binanceProfileName = routing != null && !string.IsNullOrWhiteSpace(routing.BinanceProfile)
                    ? routing.BinanceProfile
                    : "testnet";
                var binanceProfilePath = Path.Combine(composition.Paths.SecretsRoot, "binance", binanceProfileName + ".json");
                if (!File.Exists(binanceProfilePath))
                {
                    binanceProfilePath = Path.Combine(composition.Paths.SecretsRoot, "binance", "testnet.json");
                }

                var profile = composition.Store.ReadJson(binanceProfilePath, new BinanceSecretProfile());
                var client = new UnifiedExchangeClient(profile);

                Log("Runtime live root: " + composition.Paths.RuntimeLiveRoot);
                Log("Binance profile:   " + binanceProfileName + " (" + binanceProfilePath + ")");

                var orchestrator = new Apex.Domains.ExecutionRuntime.FastLoopOrchestrator(composition.Store);
                var results = orchestrator.ForceCloseAllOpenLegacyPositions(
                    composition.Paths, client, "operator-cli", "FORCE_CLOSE_LEGACY_CUTOVER");

                foreach (var r in results)
                {
                    Log("--- Slot: " + r.Slot + " ---");
                    Log("  WasOpen:     " + r.WasOpen);
                    Log("  PreStatus:   " + r.PreCloseSessionStatus);
                    Log("  PostStatus:  " + r.PostCloseSessionStatus);
                    Log("  Symbol/Side: " + r.Symbol + " / " + r.Side);
                    Log("  EntryPrice:  " + r.EntryPrice.ToString("0.########", CultureInfo.InvariantCulture));
                    Log("  ExitPrice:   " + r.ExitPrice.ToString("0.########", CultureInfo.InvariantCulture));
                    Log("  Qty:         " + r.Qty.ToString("0.########", CultureInfo.InvariantCulture));
                    Log("  RealizedPnl: " + r.RealizedPnlUsdt.ToString("0.########", CultureInfo.InvariantCulture));
                    Log("  Blocker:     " + r.Blocker);
                }

                Log("Force-close-legacy command completed.");
            }
            catch (Exception ex)
            {
                Log("[FATAL ERROR] force-close-legacy failed: " + ex.ToString());
            }
        }

        private static void RunDoctorCommand(Composition composition)
        {
            string liveRoot = composition.Paths.RuntimeLiveRoot;
            string systemStatePath = Path.Combine(liveRoot, "SYSTEM_STATE.json");
            string incidentsPath = Path.Combine(liveRoot, "SYSTEM_INCIDENTS.json");

            Log("===============================================================================");
            Log("                       APEX SYSTEM DOCTOR HEALTH DASHBOARD                     ");
            Log("===============================================================================");

            Log("--- SERVICE HOSTS (SCM) ---");
            var processes = Process.GetProcessesByName("APEX");
            if (processes.Length == 0)
            {
                Log("  APEX Services: STOPPED (0 processes running)");
            }
            else
            {
                Log("  Running APEX processes: " + processes.Length);
                for (int i = 0; i < processes.Length; i++)
                {
                    var p = processes[i];
                    try
                    {
                        Log("    PID: " + p.Id + " | Started: " + p.StartTime.ToString("yyyy-MM-dd HH:mm:ss") + " | Threads: " + p.Threads.Count);
                    }
                    catch
                    {
                        Log("    PID: " + p.Id + " (Access Denied / System Process)");
                    }
                }
            }

            if (File.Exists(systemStatePath))
            {
                var stateObj = composition.Store.ReadJson(systemStatePath, new Dictionary<string, object>());
                Log("\n--- CORE RUNTIME STATE ---");
                Log("  Lawful State:  " + GetVal(stateObj, "current_lawful_state"));
                Log("  Final Blocker: " + GetVal(stateObj, "final_blocker"));
                Log("  Next Action:   " + GetVal(stateObj, "current_next_action"));
                Log("  Target:        " + GetVal(stateObj, "target"));
                Log("  Mainnet State: " + GetVal(stateObj, "mainnet_state"));
                Log("  Active Proofs: " + GetVal(stateObj, "active_proof_count"));
                Log("  Time Basis:    " + GetVal(stateObj, "refreshed_at_utc"));

                if (stateObj.ContainsKey("external_owner_truth"))
                {
                    Log("\n--- CONNECTIVITY & INTEGRATION ---");
                    var extObj = stateObj["external_owner_truth"] as Dictionary<string, object>;
                    if (extObj != null)
                    {
                        Log("  Binance Testnet Key: " + (GetVal(extObj, "binance_testnet_present") == "True" ? "OK" : "MISSING"));
                        Log("  Telegram Bot Secret: " + (GetVal(extObj, "telegram_present") == "True" ? "OK" : "MISSING"));
                        Log("  Routing Configuration: " + (GetVal(extObj, "routing_present") == "True" ? "OK" : "MISSING"));
                    }
                }
            }

            if (File.Exists(incidentsPath))
            {
                var incidentsObj = composition.Store.ReadJson(incidentsPath, new Dictionary<string, object>());
                Log("\n--- ACTIVE INCIDENTS ---");
                if (incidentsObj.ContainsKey("active_incidents"))
                {
                    var active = incidentsObj["active_incidents"] as System.Collections.IEnumerable;
                    if (active != null)
                    {
                        int incCount = 0;
                        var enumerator = active.GetEnumerator();
                        while (enumerator.MoveNext())
                        {
                            var inc = enumerator.Current;
                            if (inc != null)
                            {
                                Log("  [INCIDENT] " + inc.ToString());
                                incCount++;
                            }
                        }
                        if (incCount == 0)
                        {
                            Log("  No active incidents.");
                        }
                    }
                    else
                    {
                        Log("  No active incidents.");
                    }
                }
                else
                {
                    Log("  No active incidents.");
                }
            }

            Log("===============================================================================");
        }

        private static void RunReplayCommand(Composition composition, string[] args)
        {
            string sessionPath = Path.Combine(composition.Paths.RuntimeLiveRoot, "execution_session_state.json");
            string statePath = Path.Combine(composition.Paths.RuntimeLiveRoot, "SYSTEM_STATE.json");

            if (args.Length > 1 && !args[1].StartsWith("-"))
            {
                sessionPath = args[1];
            }
            if (args.Length > 2 && !args[2].StartsWith("-"))
            {
                statePath = args[2];
            }

            if (!File.Exists(sessionPath))
            {
                Console.Error.WriteLine("Session file not found: " + sessionPath);
                return;
            }
            if (!File.Exists(statePath))
            {
                Console.Error.WriteLine("State file not found: " + statePath);
                return;
            }

            var session = composition.Store.ReadJson(sessionPath, new ExecutionSessionState());
            var stateText = File.ReadAllText(statePath);

            Log("===============================================================================");
            Log("                         APEX OFFLINE KERNEL REPLAY                            ");
            Log("===============================================================================");
            Log("Loading Session: " + sessionPath);
            Log("Loading State:   " + statePath);

            var result = Apex.Domains.DecisionKernel.CandidateDecisionKernel.Decide(session, stateText);

            Log("\n--- DECISION RESULT ---");
            Log("  Decision State: " + result.State);
            Log("  Selection Mode: " + result.SelectionMode);
            Log("  Final Blocker:  " + result.FinalBlocker);
            Log("  Gate Blocker:   " + result.GateBlocker);
            Log("  Next Action:    " + result.NextAction);
            Log("  Submit Allowed: " + result.SubmitAllowed);

            if (result.BestCandidate != null)
            {
                Log("\n--- BEST CANDIDATE DETAIL ---");
                Log("  Symbol:         " + result.BestCandidate.Symbol);
                Log("  Side:           " + result.BestCandidate.IdeaSide);
                Log("  Horizon:        " + result.BestCandidate.Horizon);
                Log("  Route:          " + result.BestCandidate.Route);
                Log("  Score / Rank:   " + result.Score.ToString("0.####", CultureInfo.InvariantCulture));
                Log("  Expected Net:   " + result.BestCandidate.ExpectedNetBps.ToString("0.####", CultureInfo.InvariantCulture) + " bps");
                Log("  MTC:            " + result.BestCandidate.MoveToCostRatio.ToString("0.####", CultureInfo.InvariantCulture));
                Log("  Size USDT:      " + result.BestCandidate.SizeUsdt.ToString("0.####", CultureInfo.InvariantCulture));
                Log("  Entry Price:    " + result.BestCandidate.EntryLimitPrice.ToString("0.########", CultureInfo.InvariantCulture));
                Log("  Current Blocker:" + result.BestCandidate.CurrentBlocker);
                Log("  Gate Blocker:   " + result.BestCandidate.GateBlocker);
            }

            Log("\n--- ALL CANDIDATES EVALUATED (Top 10) ---");
            var candidates = result.Candidates ?? new List<Apex.Domains.DecisionKernel.CandidateSnapshot>();
            var sorted = candidates.OrderByDescending(c => Apex.Domains.DecisionKernel.GlobalOpportunitySelector.Score(c)).Take(10).ToList();
            Log("  Rank | Symbol         | Side  | Horizon | Expected Net | Blocker");
            Log("  -----------------------------------------------------------------");
            for (int i = 0; i < sorted.Count; i++)
            {
                var c = sorted[i];
                string rank = (i + 1).ToString().PadRight(4);
                string symbol = (c.Symbol ?? "NONE").PadRight(14);
                string side = (c.IdeaSide ?? "NONE").PadRight(5);
                string horizon = (c.Horizon ?? "NONE").PadRight(7);
                string net = c.ExpectedNetBps.ToString("0.##", CultureInfo.InvariantCulture).PadRight(12);
                string blocker = c.CurrentBlocker ?? "NONE";
                if (blocker == "NONE" && c.GateBlocker != "NONE" && c.GateBlocker != null)
                    blocker = c.GateBlocker;

                Log("  " + rank + " | " + symbol + " | " + side + " | " + horizon + " | " + net + " | " + blocker);
            }
            Log("===============================================================================");
        }

        private static void RunConvergeCommand(Composition composition, string[] args)
        {
            var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(composition.Paths.SecretsRoot);
            string realizedSlippagePath = Path.Combine(composition.Paths.RuntimeLiveRoot, "realized_slippage.json");
            string benchmarkReportPath = @"C:\APEX\storage\csharp_benchmark_report.md";
            string outputPath = @"C:\APEX\storage\convergence_report.md";

            if (args.Length > 1 && !args[1].StartsWith("-")) realizedSlippagePath = args[1];
            if (args.Length > 2 && !args[2].StartsWith("-")) benchmarkReportPath = args[2];
            if (args.Length > 3 && !args[3].StartsWith("-")) outputPath = args[3];

            Log("===============================================================================");
            Log("                      APEX CONVERGENCE REPORT                                 ");
            Log("===============================================================================");
            Log("Active mode:      " + activeMode);
            Log("Paper ledger:     " + realizedSlippagePath);
            Log("Benchmark report: " + benchmarkReportPath);
            Log("Writing report:   " + outputPath);

            try
            {
                string report = Apex.Domains.Analytics.ConvergenceReportService.Run(realizedSlippagePath, benchmarkReportPath);
                File.WriteAllText(outputPath, report, System.Text.Encoding.UTF8);
                Log("\n--- CONVERGENCE REPORT ---");
                foreach (var line in report.Split(new[] { '\n' }, StringSplitOptions.None))
                {
                    Log(line.TrimEnd('\r'));
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Convergence report failed: " + ex.ToString());
            }
            Log("===============================================================================");
        }

        private static void RunBenchCommand(Composition composition, string[] args)
        {
            System.Environment.SetEnvironmentVariable("APEX_BENCHMARK_RUNNING", "true");
            // Default to market mode "week" for real kline-based simulation across all symbols and horizons
            string ledgerPath = "week";
            string reportPath = @"C:\APEX\storage\csharp_benchmark_report.md";
            var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(composition.Paths.SecretsRoot);
            string policyPath = Path.Combine(composition.Paths.RuntimeRoot, "tmp", "validation_live", activeMode, "ml_calibration", "discovery_policy.json");

            if (args.Length > 1 && !args[1].StartsWith("-"))
            {
                ledgerPath = args[1];
            }
            if (args.Length > 2 && !args[2].StartsWith("-"))
            {
                reportPath = args[2];
            }

            System.DateTime? frozenFromUtc = null;
            System.DateTime? frozenToUtc = null;
            System.DateTime? oosFromUtc = null;
            System.DateTime? oosToUtc = null;
            foreach (var arg in args)
            {
                if (arg.StartsWith("-from=", StringComparison.OrdinalIgnoreCase))
                {
                    System.DateTime parsed;
                    if (System.DateTime.TryParse(arg.Substring("-from=".Length), CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsed))
                    {
                        frozenFromUtc = System.DateTime.SpecifyKind(parsed.Date, System.DateTimeKind.Utc);
                    }
                }
                else if (arg.StartsWith("-to=", StringComparison.OrdinalIgnoreCase))
                {
                    System.DateTime parsed;
                    if (System.DateTime.TryParse(arg.Substring("-to=".Length), CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsed))
                    {
                        frozenToUtc = System.DateTime.SpecifyKind(parsed.Date.AddDays(1).AddMilliseconds(-1), System.DateTimeKind.Utc);
                    }
                }
                else if (arg.StartsWith("-oos-from=", StringComparison.OrdinalIgnoreCase))
                {
                    System.DateTime parsed;
                    if (System.DateTime.TryParse(arg.Substring("-oos-from=".Length), CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsed))
                    {
                        oosFromUtc = System.DateTime.SpecifyKind(parsed.Date, System.DateTimeKind.Utc);
                    }
                }
                else if (arg.StartsWith("-oos-to=", StringComparison.OrdinalIgnoreCase))
                {
                    System.DateTime parsed;
                    if (System.DateTime.TryParse(arg.Substring("-oos-to=".Length), CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsed))
                    {
                        oosToUtc = System.DateTime.SpecifyKind(parsed.Date.AddDays(1).AddMilliseconds(-1), System.DateTimeKind.Utc);
                    }
                }
                else if (arg.Equals("-fast", StringComparison.OrdinalIgnoreCase) || arg.Equals("-screen", StringComparison.OrdinalIgnoreCase))
                {
                    Apex.Domains.DecisionKernel.BenchmarkEngine.SetFastScreenMode(true);
                }
                else if (arg.Equals("-bigmove", StringComparison.OrdinalIgnoreCase) || arg.Equals("-convex", StringComparison.OrdinalIgnoreCase))
                {
                    Apex.Domains.DecisionKernel.BenchmarkEngine.SetConvexBigMoveMode(true);
                }
                else if (arg.Equals("-edge", StringComparison.OrdinalIgnoreCase) || arg.Equals("-fadebreakout", StringComparison.OrdinalIgnoreCase))
                {
                    Apex.Domains.DecisionKernel.BenchmarkEngine.SetEdgeFadeBreakoutMode(true);
                }
                else if (arg.Equals("-funding", StringComparison.OrdinalIgnoreCase) || arg.Equals("-fundingharvest", StringComparison.OrdinalIgnoreCase))
                {
                    Apex.Domains.DecisionKernel.BenchmarkEngine.SetFundingHarvestMode(true);
                }
            }

            Log("===============================================================================");
            Log("                      APEX NATIVE C# KERNEL BENCHMARK                         ");
            Log("===============================================================================");
            Log("Loading Ledger:  " + ledgerPath);
            Log("Writing Report:  " + reportPath);
            Log("Writing Policy:  " + policyPath);
            if (frozenFromUtc.HasValue && frozenToUtc.HasValue)
            {
                Log("Frozen Range:    " + frozenFromUtc.Value.ToString("yyyy-MM-dd") + " to " + frozenToUtc.Value.ToString("yyyy-MM-dd"));
            }
            if (oosFromUtc.HasValue && oosToUtc.HasValue)
            {
                Log("Walk-Forward OOS:" + oosFromUtc.Value.ToString("yyyy-MM-dd") + " to " + oosToUtc.Value.ToString("yyyy-MM-dd"));
            }
            bool fastScreen = System.Array.Exists(args, a => a.Equals("-fast", StringComparison.OrdinalIgnoreCase) || a.Equals("-screen", StringComparison.OrdinalIgnoreCase));
            if (fastScreen)
            {
                Log("Mode:            FAST SCREEN (parallel tournament, non-deterministic -- screening only, NOT for committed numbers)");
            }

            try
            {
                Apex.Domains.DecisionKernel.BenchmarkEngine.Run(ledgerPath, reportPath, policyPath, frozenFromUtc, frozenToUtc, oosFromUtc, oosToUtc);
                Log("Benchmark execution completed successfully.");
                if (File.Exists(reportPath))
                {
                    try
                    {
                        string archiveDir = @"C:\APEX\storage\archive\benchmarks";
                        if (!Directory.Exists(archiveDir))
                        {
                            Directory.CreateDirectory(archiveDir);
                        }
                        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        string archivePath = Path.Combine(archiveDir, string.Format("csharp_benchmark_report_{0}.md", timestamp));
                        File.Copy(reportPath, archivePath, true);
                        Log("Archived copy saved to: " + archivePath);
                    }
                    catch (Exception ex)
                    {
                        Log("Failed to archive report: " + ex.Message);
                    }

                    Log("\n--- BENCHMARK REPORT SUMMARY ---");
                    var lines = File.ReadLines(reportPath);
                    foreach (var line in lines)
                    {
                        Log(line);
                    }
                    Log("...");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Benchmark failed: " + ex.ToString());
            }
            Log("===============================================================================");
        }

        // Extends kline_cache/*_<interval>.csv further into the past for one symbol, walking
        // backward via Binance's public (read-only) klines endpoint. Usage:
        //   backfill-klines <symbol|all|s1,s2,...> <interval> <targetFromDate yyyy-MM-dd> [maxRequests=10] [delayMs=300]
        // Read-only market data only -- no orders, no account/auth endpoints touched.
        // "all" targets the full storage/funding_cache symbol universe (not just the symbols kline_cache
        // already has -- that's the point: back-fills the gap for symbols with funding history but no
        // kline_cache liquidity data at all, e.g. RAVEUSDT/LIGHTUSDT, added 2026-07-17 to source real
        // per-symbol ADV for EdgeLibrary's SymbolLiquidityCap). Same "all" convention as
        // backfill-funding/backfill-spot-klines. BackfillKlineHistory itself is a cheap no-op for a
        // symbol whose cache already covers targetFromDate, so re-running "all" periodically is safe.
        private static void RunBackfillKlinesCommand(string[] args)
        {
            if (args.Length < 4)
            {
                Console.Error.WriteLine("Usage: backfill-klines <symbol|all|s1,s2,...> <interval> <targetFromDate yyyy-MM-dd> [maxRequests=10] [delayMs=300]");
                return;
            }
            string target = args[1];
            string interval = args[2];
            System.DateTime targetFrom;
            if (!System.DateTime.TryParse(args[3], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out targetFrom))
            {
                Console.Error.WriteLine("Invalid targetFromDate: " + args[3]);
                return;
            }
            targetFrom = System.DateTime.SpecifyKind(targetFrom.Date, System.DateTimeKind.Utc);
            int maxRequests = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 10;
            int delayMs = args.Length > 5 ? int.Parse(args[5], CultureInfo.InvariantCulture) : 300;

            var symbols = new System.Collections.Generic.List<string>();
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
                        symbols.Add(System.IO.Path.GetFileNameWithoutExtension(f));
                }
                catch { }
            }
            else
            {
                foreach (var s in target.Split(','))
                    if (!string.IsNullOrWhiteSpace(s)) symbols.Add(s.Trim().ToUpperInvariant());
            }

            Log(string.Format("Backfilling {0} kline(s) for {1} symbol(s) back to {2:yyyy-MM-dd} (maxRequests={3}, delayMs={4})...", interval, symbols.Count, targetFrom, maxRequests, delayMs));
            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            int totalNew = 0;
            foreach (var symbol in symbols)
            {
                int added = client.BackfillKlineHistory(symbol, interval, targetFrom, maxRequests, delayMs);
                totalNew += added;
                Log(string.Format("  {0}: {1} new candles.", symbol, added));
            }
            Log(string.Format("Backfill complete: {0} new candles written across {1} symbol(s) ({2}).", totalNew, symbols.Count, interval));
        }

        // backfill-funding <symbol|all> [targetFromDate yyyy-MM-dd=2024-07-01] [maxRequests=20] [delayMs=150]
        // Read-only public funding-rate history -> storage/funding_cache. Powers the funding-harvest edge.
        private static void RunBackfillFundingCommand(string[] args)
        {
            string target = args.Length > 1 ? args[1] : "all";
            System.DateTime targetFrom;
            if (args.Length <= 2 || !System.DateTime.TryParse(args[2], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out targetFrom))
                targetFrom = new System.DateTime(2024, 7, 1);
            targetFrom = System.DateTime.SpecifyKind(targetFrom.Date, System.DateTimeKind.Utc);
            int maxRequests = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 20;
            int delayMs = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 150;

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var symbols = new System.Collections.Generic.List<string>();
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                // The funding-harvest edge routes on the FULL funding_cache universe (298 symbols passing
                // the >=90d gate). Deriving the backfill universe from "*_15m.csv" only ever covered the
                // ~82 symbols the legacy horizon system keeps short-interval klines for -- so the scheduled
                // 8h refresh silently froze the funding history of ~216 symbols (incl. majors like XRP/LINK/
                // DOT/NEAR that have no 15m kline), leaving them days stale despite the task running Result 0.
                // 1d klines exist for all 298 funding-cache symbols (verified: zero funding_cache symbols
                // lack a *_1d.csv), so this is the correct full-coverage universe. Found 2026-07-20 by the
                // data-health audit; live entries were unaffected (they use live GetAllFundingRates, not the
                // cache) but backtests and the gate's recency ran on stale history for those symbols.
                //
                // THE UNIVERSE NOW COMES FROM THE EXCHANGE (2026-08-14), and the reason is that every
                // version of it above was SELF-REFERENTIAL. Deriving the backfill set from a cache
                // directory means a symbol can only be backfilled if it is already there: a newly listed
                // perp has no *_1d.csv, so it is never backfilled, so it never gets a funding file, so it
                // never gets a kline file. The 2026-07-20 fix widened the seed set (*_15m -> *_1d) but
                // kept the loop closed, so the defect survived it.
                //
                // Measured cost 2026-08-14: funding_cache held 605 symbols while live routed off 819.
                // 28% of real entries -- 18 of 65 -- were in perps listed within the previous week, with
                // NO history in the cache at all, invisible to every backtest. Those trades carried the
                // entire positive live result. See measurement-integrity-2026-08-14.md section 3d.
                //
                // GetAllFundingRates is the same public premiumIndex call the live entry path uses to
                // build its own universe, so the backfill set is now BY CONSTRUCTION the set live trades.
                // Cache-derived symbols are still unioned in: a delisted symbol keeps its history rather
                // than being silently dropped from research the day it stops trading.
                try
                {
                    foreach (var kv in client.GetAllFundingRates())
                        if (!symbols.Contains(kv.Key)) symbols.Add(kv.Key);
                }
                catch { }
                try
                {
                    foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
                    {
                        string name = System.IO.Path.GetFileNameWithoutExtension(f);
                        if (!string.IsNullOrEmpty(name) && !symbols.Contains(name)) symbols.Add(name);
                    }
                }
                catch { }
                if (symbols.Count == 0)
                {
                    // Never fall through to "0 symbols, complete". A backfill that enumerates nothing and
                    // reports success is exactly how the caches froze in the first place.
                    Console.Error.WriteLine("backfill-funding: universe enumeration produced ZERO symbols "
                        + "(exchange call and funding_cache both empty) -- refusing to report a no-op as done.");
                    return;
                }
            }
            else symbols.Add(target);

            Log(string.Format("Backfilling funding for {0} symbol(s) from {1:yyyy-MM-dd} (maxRequests={2}, delayMs={3})...", symbols.Count, targetFrom, maxRequests, delayMs));
            int totalNew = 0;
            foreach (var s in symbols)
            {
                int added = client.BackfillFundingHistory(s, targetFrom, maxRequests, delayMs);
                totalNew += added;
                Log(string.Format("  {0}: {1} new funding rows.", s, added));
            }
            Log(string.Format("Funding backfill complete: {0} new rows across {1} symbol(s).", totalNew, symbols.Count));
        }

        // backfill-spot-klines <symbol|all> <interval> [targetFromDate yyyy-MM-dd=2024-07-01] [maxRequests=20] [delayMs=250]
        // Read-only public Binance SPOT market klines (https://api.binance.com/api/v3/klines) ->
        // storage/spot_kline_cache. Powers the perp-spot BASIS edge hypothesis (Edge #2 candidate):
        // basis = perp_close - spot_close. "all" backfills the validated funding-harvest CRYPTO sleeve
        // universe only (edge_library.json "funding_harvest_crypto".excludeSymbols applied against the
        // full kline_cache symbol set) -- we never fetch spot data for a symbol we would not also route
        // the funding edge on. No account/auth endpoints touched, no orders placed.
        private static void RunBackfillSpotKlinesCommand(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: backfill-spot-klines <symbol|all> <interval> [targetFromDate yyyy-MM-dd=2024-07-01] [maxRequests=20] [delayMs=250]");
                return;
            }
            string target = args[1];
            string interval = args.Length > 2 ? args[2] : "4h";
            System.DateTime targetFrom;
            if (args.Length <= 3 || !System.DateTime.TryParse(args[3], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out targetFrom))
                targetFrom = new System.DateTime(2024, 7, 1);
            targetFrom = System.DateTime.SpecifyKind(targetFrom.Date, System.DateTimeKind.Utc);
            int maxRequests = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 20;
            int delayMs = args.Length > 5 ? int.Parse(args[5], CultureInfo.InvariantCulture) : 250;

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var symbols = new System.Collections.Generic.List<string>();
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
                var cryptoEdge = lib.Edges.FirstOrDefault(e => string.Equals(e.Name, "funding_harvest_crypto", StringComparison.OrdinalIgnoreCase));
                var exclude = cryptoEdge != null && cryptoEdge.ExcludeSymbols != null ? cryptoEdge.ExcludeSymbols : new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\kline_cache", "*_1d.csv"))
                    {
                        string name = System.IO.Path.GetFileName(f);
                        int u = name.IndexOf("_1d.csv", StringComparison.OrdinalIgnoreCase);
                        if (u > 0)
                        {
                            string sym = name.Substring(0, u);
                            if (!exclude.Contains(sym)) symbols.Add(sym);
                        }
                    }
                }
                catch { }
            }
            else
            {
                foreach (var s in target.Split(','))
                {
                    if (!string.IsNullOrWhiteSpace(s)) symbols.Add(s.Trim().ToUpperInvariant());
                }
            }

            Log(string.Format("Backfilling SPOT klines ({0}) for {1} symbol(s) from {2:yyyy-MM-dd} (maxRequests={3}, delayMs={4})...", interval, symbols.Count, targetFrom, maxRequests, delayMs));
            int totalNew = 0;
            foreach (var s in symbols)
            {
                int added = client.BackfillSpotKlineHistory(s, interval, targetFrom, maxRequests, delayMs);
                totalNew += added;
                Log(string.Format("  {0}: {1} new spot candles.", s, added));
            }
            Log(string.Format("Spot kline backfill complete: {0} new candles across {1} symbol(s).", totalNew, symbols.Count));
        }

        // backfill-quarterly-klines [interval=1d] [fromExpiryYyyyMMdd=2021-03-26] [maxRequests=5] [delayMs=250]
        // Read-only public FUTURES klines (https://fapi.binance.com/fapi/v1/klines) for every historical
        // Binance quarterly (dated) contract of BTCUSDT/ETHUSDT -> storage/quarterly_kline_cache. Powers
        // the cash-and-carry edge (EdgeLibrary "CashAndCarry" type, edge_library.json
        // "dated_futures_cash_and_carry"). Universe is hardcoded to EdgeLibrary.CashAndCarryUniverse
        // (BTC/ETH only -- a real exchange-listing ceiling, not a placeholder). Only backfills EXPIRED
        // (fully historical, settled) contracts by default -- an in-flight CURRENT_QUARTER/NEXT_QUARTER
        // contract's life isn't over yet, so a backtest has nothing honest to measure on it. 2021-03-26
        // is this venue's earliest usable quarterly expiry for USDT-margined contracts (older symbols
        // 400 -- see BinanceMainnetReadOnlyClient's quarterly-futures section comment). Idempotent/cheap
        // to re-run: BackfillQuarterlyKlineHistory is a no-op once a contract's cache already covers its
        // full trading life.
        private static void RunBackfillQuarterlyKlinesCommand(string[] args)
        {
            string interval = args.Length > 1 ? args[1] : "1d";
            DateTime fromExpiry;
            if (args.Length <= 2 || !DateTime.TryParse(args[2], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out fromExpiry))
                fromExpiry = new DateTime(2021, 3, 26);
            fromExpiry = DateTime.SpecifyKind(fromExpiry.Date, DateTimeKind.Utc);
            int maxRequests = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 5;
            int delayMs = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 250;

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            DateTime nowUtc = DateTime.UtcNow;
            var expiries = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.GetQuarterlyExpiriesInRange(fromExpiry, nowUtc.AddDays(180))
                .ToList();

            Log(string.Format(CultureInfo.InvariantCulture, "Backfilling quarterly {0} klines for {1} expired expiries x {2} symbol(s) from {3:yyyy-MM-dd}...",
                interval, expiries.Count, Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Count, fromExpiry));
            int totalNew = 0, totalContracts = 0;
            foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var expiry in expiries)
                {
                    string qSym = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BuildQuarterlyContractSymbol(baseSymbol, expiry);
                    // A contract's listing window starts at the PREVIOUS quarter's expiry -- fetch from
                    // a little before that (7d slack) so the very first candles of its life aren't cut.
                    DateTime listingFloor = expiry.AddDays(-200);
                    int added = client.BackfillQuarterlyKlineHistory(qSym, interval, listingFloor, maxRequests, delayMs);
                    totalContracts++;
                    totalNew += added;
                    if (added > 0) Log(string.Format("  {0}: {1} new candles.", qSym, added));
                }
            }
            Log(string.Format(CultureInfo.InvariantCulture, "Quarterly kline backfill complete: {0} new candles across {1} contract(s) ({2}).", totalNew, totalContracts, interval));
        }

        // edgelib-backtest [capitalUsd=100000] [costBps=11]
        // Drives the config-driven EdgeLibrary engine (Route -> SizePortfolio) over the cached funding
        // history and reports the resulting equity curve. This proves the ENGINE reproduces the proven
        // funding-harvest economics end-to-end (not just the hardcoded -funding evaluator). Read-only.
        private sealed class BtMetrics
        {
            public decimal FinalEquity;
            public double Cagr, Sharpe, MaxDDpct, WorstMonthPct;
            public int CircuitBreakerHaltedTicks; // ticks where the (optional) circuit breaker blocked new entries
        }

        // Runs the config-driven engine over the funding history at one gross-exposure setting and
        // returns risk/return metrics. Deterministic; the equity path is sampled daily for Sharpe/DD.
        // Each open position carries its OWN hold/stop (from whichever edge opened it) -- required now
        // that the library holds multiple FundingHarvest sleeves (crypto/stock) with different calibration.
        // Which exit rule SimulateEdgeLib evaluates every tick for every open position (2026-07-30,
        // exit-strategy-bench). Timer = the original "hold exactly HoldIntervals, only a catastrophe
        // stop can end it early" behavior -- byte-identical to every number this engine reported before
        // this enum existed. TrailingMfe = the mechanism live since 2026-07-28 (price-based giveback).
        // SignalDecay = NEW: funding-rate-based -- exit early if the rate that justified entry has
        // decayed/reversed before the scheduled hold ends, or EXTEND the hold (up to a cap) if the rate
        // is still strong when the original hold would have ended. Proposed because the trailing-MFE
        // backtest proved this edge earns MORE from carry that keeps accruing (hold-expiry avg 1112bps)
        // than from protecting price gains early (trailing-exit avg 718bps) -- a price-based rule fights
        // this edge's own economics; a carry-signal-based rule works with them.
        private enum ExitStrategyKind { Timer, TrailingMfe, SignalDecay }

        // Runs the config-driven engine over the funding history at one gross-exposure setting and
        // returns risk/return metrics. Deterministic; the equity path is sampled daily for Sharpe/DD.
        // Each open position carries its OWN hold/stop (from whichever edge opened it) -- required now
        // that the library holds multiple FundingHarvest sleeves (crypto/stock) with different calibration.
        private sealed class OpenPos
        {
            public string Symbol, Side; public long ExitTimeMs; public decimal Notional, EntryPrice, StopBps; public int HoldIntervals;
            public string EdgeName; public long EntryTimeMs;
            // Carried from SizedPosition at open time (2026-07-30, trailing-MFE backtest honesty check) --
            // 0/0 for every call site that doesn't populate them, so this is a pure opt-in with zero effect
            // unless the ExitStrategyKind passed to SimulateEdgeLib actually uses them.
            public decimal TrailingMfeTriggerBps, TrailingMfeGivebackPct;
            // The funding rate observed AT ENTRY (captured directly from the same snapshot Route() saw --
            // see the open.Add call site below), used by SignalDecay to judge whether the edge that
            // justified this trade is still present. Bench-scenario-level parameters (not per-edge config
            // like the trailing fields above), since this is an unproven exploration, not yet a decision.
            public decimal EntryRate;
            public decimal SignalDecayContinuationFraction;
            public int SignalDecayMaxExtensionIntervals;
        }

        // Read-only per-trade audit record for statistical analysis (e.g. bootstrap-resampling against
        // the isolated paper track, or the exit-strategy-bench's close-reason/quarter breakdowns).
        // Purely additive -- collected only when a caller passes a non-null list into SimulateEdgeLib;
        // every existing call site passes null (default) and sees zero change in behavior or output.
        private sealed class BtTradeRecord
        {
            public string Symbol, Side, EdgeName;
            public long EntryTimeMs, ExitTimeMs;
            public decimal NotionalUsd, NetBps;
            // "stop" | "hold-expiry" | "trailing-mfe" | "signal-decay" | "extension-cap" (2026-07-30 --
            // replaced the old Stopped/TrailingExit bool pair now that there are more than two reasons).
            public string CloseReason;
        }

        // ██████████████████████████████████████████████████████████████████████████████████████████
        // ██  DEPRECATED 2026-08-06 -- THIS ENGINE'S NUMBERS ARE NOT VALID EVIDENCE. DO NOT DECIDE  ██
        // ██  ANYTHING ON THEM. USE product/research/ (bench.py, bench2.py, portfolio_sim.py).      ██
        // ██████████████████████████████████████████████████████████████████████████████████████████
        //
        // WHY: the resolve loop evaluates the catastrophe stop ONLY at 8-hour funding-print boundaries
        // (`fm.TryGetValue(entryT + k * H8)`) because it has no intra-interval price series. Measured
        // against 293 real mainnet stops on 2026-08-04: real median time-to-stop is 1.69h and 78.5% of
        // real stops happen BEFORE this engine's first check. A position that breaches its stop at hour
        // 1 and recovers by hour 8 is recorded here as having survived. That inflates the hold-expiry
        // share and everything derived from it -- Sharpe 10.79, CAGR 1259%, +238.5 bps/trade, the 27.7%
        // win rate, and every stop-width/threshold decision ever justified against those figures.
        //
        // WHAT IT COST: funding_harvest_crypto was "proven" on this engine 2026-07-14 and traded with
        // real money. Re-measured at honest 1h stop resolution it is -60.0 bps/trade (t=-3.77), negative
        // at EVERY stop width, and the real account agrees (-$28.61). The engine did not have a bug in
        // the ordinary sense -- it produced plausible, internally consistent, confidently wrong numbers.
        // That is exactly why this banner exists instead of a quiet note: nothing about the output looks
        // suspect, so the only defence is refusing to read it.
        //
        // WHY IT STILL EXISTS: as a REGRESSION GUARD only. Its reference constants are deliberately
        // frozen, inflated values -- they detect an unintended change in this code path, they are not a
        // target reality should reach and not a claim about any edge. Keep it for that and nothing else.
        //
        // See memory bench_stop_sampling_artifact / funding_harvest_directional_disproven, and
        // product/docs/architecture/edge-registry.md.
        //
        // circuitBreakerCfg is OPTIONAL (null = no-op, current default behavior unchanged). When
        // supplied and enabled, this uses EdgeLibrary's PURE stateless EvaluateCircuitBreaker (not the
        // sticky CircuitBreakerLatch the live commands use) -- deliberately: a historical simulation has
        // no operator to "manually review and reset" mid-run, so the honest backtest treatment is the
        // idealized instantaneous rule (halted exactly while drawdown >= cap, un-halted the moment
        // equity recovers). This is a simplification worth stating plainly, not hiding.
        private static BtMetrics SimulateEdgeLib(
            Dictionary<string, Dictionary<long, decimal[]>> fund, List<long> timeline,
            Apex.Domains.DecisionKernel.EdgeLibrary lib, int overallMaxConcurrent, long H8,
            decimal capital0, decimal costBps, decimal grossCapPct, decimal perNamePct,
            Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig circuitBreakerCfg = null,
            Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig capacityCfg = null,
            List<BtTradeRecord> tradeLog = null,
            Apex.Domains.DecisionKernel.EdgeLibrary.SymbolLiquidityCapConfig liquidityCapCfg = null,
            Dictionary<string, Apex.Domains.DecisionKernel.EdgeLibrary.LiquiditySeries> liquiditySeries = null,
            // EXIT-STRATEGY BENCH (2026-07-30): every existing call site omits this (defaults to Timer),
            // so every Sharpe/CAGR/maxDD number this engine has ever reported -- including the headline
            // funding_harvest_crypto Sharpe 8.58 in edge-registry.md -- was computed with the plain fixed-
            // duration timer, not the trailing-MFE giveback exit that went live 2026-07-28. Both TrailingMfe
            // and SignalDecay are honestly run through the actual real portfolio-constrained engine this
            // codebase treats as the source of truth, same data/config/timeline as the Timer baseline.
            // Granularity note: this can only evaluate exit conditions at the same H8 funding-print
            // resolution the stop-check already uses (this engine has no finer-grained intra-interval
            // price series) -- coarser than the live loop's per-cycle (much more frequent) checks, so this
            // is a lower bound on how quickly/precisely a real mechanism could react, not an overstatement.
            ExitStrategyKind exitStrategy = ExitStrategyKind.Timer,
            decimal signalDecayContinuationFraction = 0m,
            int signalDecayMaxExtensionIntervals = 0,
            // BENCH-OWNED TrailingMfe PARAMETERS (2026-07-30, found live: after edge_library.json's
            // trailingMfeTriggerBps/GivebackPct were disabled -- see edge-registry.md -- a bench run's
            // "trailing-mfe" scenario silently started reading those now-zeroed CONFIG values via
            // SizedPosition instead of using its own fixed reference parameters, making it produce
            // IDENTICAL numbers to the timer scenario: not "trailing-mfe does nothing" as a finding, but
            // the scenario measuring nothing at all, silently. Defaults to the exact 400/25 the mechanism
            // ran live under 2026-07-28..07-30 -- the bench must be able to reproduce "what WAS live"
            // regardless of what edge_library.json says today, the same reason the regression guard's
            // reference numbers are hardcoded constants and not re-derived from mutable state.
            decimal trailingMfeTriggerBpsOverride = 400m,
            decimal trailingMfeGivebackPctOverride = 25m,
            // ANTI-WHIPSAW COOLDOWN (2026-08-01): found live -- 89 of 146 real stop-outs since 07-29 were
            // the SAME symbol re-entering and re-stopping within 6h of its own prior stop (funding keeps
            // re-qualifying a candidate whose price is in a real sustained trend against the position),
            // costing ~$9.94 of the ~$16.91 total real stop-loss damage in that window. A blanket post-stop
            // cooldown was tested and REJECTED 2026-07-21 -- but that test ran under the OLD 150bps stop;
            // stop is now 75bps and threshold is now 3bps (both changed 2026-08-01), both of which change
            // re-entry frequency and whipsaw dynamics enough that the old verdict cannot be assumed to
            // still hold. 0 = off (every existing call site omits this, so every historical bench number
            // is unaffected). When > 0, a symbol that closes via "stop" is blocked from re-entering (any
            // edge) until this many ms have elapsed since that stop.
            long antiWhipsawCooldownMs = 0L)
        {
            // Stamp the deprecation into the OUTPUT, not just the source -- a future reader meets these
            // numbers in a console log or a pasted report, never at this declaration. Once per process so
            // parameter sweeps (hundreds of calls) do not drown their own results.
            if (!s_simulateEdgeLibDeprecationWarned)
            {
                s_simulateEdgeLibDeprecationWarned = true;
                Log("WARNING: SimulateEdgeLib is DEPRECATED (2026-08-06) -- it samples the catastrophe stop only every 8h");
                Log("         and is blind to 78.5% of real stops (real median 1.69h). Its Sharpe/CAGR/win-rate are");
                Log("         INFLATED ARTIFACTS, valid only as a regression guard. For any edge decision use");
                Log("         product/research/ (portfolio_sim.py). See bench_stop_sampling_artifact.");
            }
            const long DAY = 86400000L;
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = grossCapPct, MaxSingleNotionalPct = perNamePct, MaxConcurrent = overallMaxConcurrent };
            decimal equity = capital0;
            decimal hwm = capital0;
            int haltedTicks = 0;
            var open = new List<OpenPos>();
            var dailyEquity = new SortedDictionary<long, decimal>();
            var lastStopMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            foreach (long t in timeline)
            {
                for (int i = open.Count - 1; i >= 0; i--)
                {
                    var o = open[i];
                    // RESTORED 2026-07-30: the incremental every-tick walk tried earlier tonight introduced
                    // an unexplained +64% trade-throughput bug (verified via a real side-by-side rebuild of
                    // the pre-restructure code: 3775 trades/Sharpe 8.58/CAGR 854.8% vs 6176 trades/Sharpe
                    // 10.56/CAGR 3030.9% on IDENTICAL data) that could not be root-caused after extensive
                    // investigation. Reverted to this exact ORIGINAL batch-resolve shape for Timer/TrailingMfe
                    // -- byte-identical to every number this engine has ever reported -- and gave SignalDecay
                    // its own single-shot lookahead within the SAME resolve call instead, using the k-loop's
                    // existing "the whole future is already cached, just index further into it" trick (this
                    // is a backtest; nothing here needs to be discovered tick-by-tick). Zero risk to
                    // Timer/TrailingMfe: their code path below is untouched.
                    if (o.ExitTimeMs > t) continue;
                    bool isShort = o.Side == "SHORT";
                    long entryT = o.EntryTimeMs;
                    decimal carry = 0m, priceBps = 0m;
                    bool stopped = false, trailingExit = false, signalDecayExit = false, extensionCapExit = false;
                    decimal maxFavorableBps = 0m;
                    bool trailingEnabled = exitStrategy == ExitStrategyKind.TrailingMfe && o.TrailingMfeTriggerBps > 0m && o.TrailingMfeGivebackPct > 0m;
                    bool signalDecayEnabled = exitStrategy == ExitStrategyKind.SignalDecay && o.SignalDecayContinuationFraction > 0m;
                    // kMax == o.HoldIntervals for Timer/TrailingMfe (identical bound to the original loop);
                    // extended for SignalDecay so the SAME single call can look as far as MaxExtensionIntervals
                    // past the normal schedule if the signal that justified entry is still strong there.
                    int kMax = signalDecayEnabled ? (o.HoldIntervals + o.SignalDecayMaxExtensionIntervals) : o.HoldIntervals;
                    int closedAtK = 0;
                    Dictionary<long, decimal[]> fm; fund.TryGetValue(o.Symbol, out fm);
                    for (int k = 1; k <= kMax; k++)
                    {
                        decimal[] pt; if (fm == null || !fm.TryGetValue(entryT + k * H8, out pt)) continue;
                        carry += pt[0] * (isShort ? 1m : -1m);
                        decimal px = pt[1]; if (px <= 0m) continue;
                        decimal adv = isShort ? (px - o.EntryPrice) / o.EntryPrice * 10000m : (o.EntryPrice - px) / o.EntryPrice * 10000m;
                        if (adv >= o.StopBps) { priceBps = -o.StopBps; stopped = true; closedAtK = k; break; }
                        decimal favorableBps = -adv;
                        if (favorableBps > maxFavorableBps) maxFavorableBps = favorableBps;
                        if (trailingEnabled && maxFavorableBps >= o.TrailingMfeTriggerBps)
                        {
                            decimal giveback = maxFavorableBps - favorableBps;
                            decimal givebackThreshold = maxFavorableBps * (o.TrailingMfeGivebackPct / 100m);
                            if (giveback >= givebackThreshold) { priceBps = favorableBps; trailingExit = true; closedAtK = k; break; }
                        }
                        else if (signalDecayEnabled)
                        {
                            decimal currentRate = pt[0];
                            bool sameSign = o.EntryRate != 0m && Math.Sign(currentRate) == Math.Sign(o.EntryRate);
                            bool stillStrong = sameSign && Math.Abs(currentRate) >= Math.Abs(o.EntryRate) * o.SignalDecayContinuationFraction;
                            if (k < o.HoldIntervals)
                            {
                                if (!stillStrong) { priceBps = favorableBps; signalDecayExit = true; closedAtK = k; break; }
                            }
                            else
                            {
                                if (!stillStrong) { priceBps = favorableBps; signalDecayExit = true; closedAtK = k; break; }
                                if (k >= kMax) { priceBps = favorableBps; extensionCapExit = true; closedAtK = k; break; }
                                // else: still strong, k<kMax -- keep extending past the original schedule.
                            }
                        }
                    }
                    bool closedEarly = stopped || trailingExit || signalDecayExit || extensionCapExit;
                    string closeReason;
                    if (!closedEarly)
                    {
                        // Natural fallthrough -- only reachable by Timer/TrailingMfe (SignalDecay's k>=kMax
                        // branch above always explicitly breaks, so it never falls through). Byte-identical
                        // to the original post-loop settlement.
                        decimal[] ep; decimal exitPx = (fm != null && fm.TryGetValue(o.EntryTimeMs + (long)kMax * H8, out ep)) ? ep[1] : o.EntryPrice;
                        priceBps = isShort ? (o.EntryPrice - exitPx) / o.EntryPrice * 10000m : (exitPx - o.EntryPrice) / o.EntryPrice * 10000m;
                        closeReason = "hold-expiry";
                        closedAtK = kMax;
                    }
                    else
                    {
                        closeReason = stopped ? "stop" : (trailingExit ? "trailing-mfe" : (extensionCapExit ? "extension-cap" : "signal-decay"));
                    }
                    decimal netBps = priceBps + carry * 10000m - costBps;
                    equity += o.Notional * netBps / 10000m;
                    if (stopped) lastStopMs[o.Symbol] = o.EntryTimeMs + (long)closedAtK * H8;
                    if (tradeLog != null)
                        tradeLog.Add(new BtTradeRecord
                        {
                            Symbol = o.Symbol, Side = o.Side, EdgeName = o.EdgeName,
                            EntryTimeMs = o.EntryTimeMs, ExitTimeMs = o.EntryTimeMs + (long)closedAtK * H8,
                            NotionalUsd = o.Notional, NetBps = netBps, CloseReason = closeReason
                        });
                    open.RemoveAt(i);
                }
                if (equity <= 0m) { equity = 0m; dailyEquity[t / DAY] = 0m; break; }
                dailyEquity[t / DAY] = equity;

                var snapshot = new Dictionary<string, decimal>();
                foreach (var kv in fund) { decimal[] pt; if (kv.Value.TryGetValue(t, out pt) && pt[1] > 0m) snapshot[kv.Key] = pt[0]; }
                if (snapshot.Count == 0) continue;
                // Historical funding velocity (delta vs the prior H8 print), computed from the SAME
                // cached fund[] series already loaded for this backtest -- so any edge conditioned on
                // velocityThresholdBps (see EdgeLibrary.DecideFundingHarvest) is actually exercised here,
                // not silently no-op'd. Previously this backtest called lib.Route(snapshot) with no
                // velocity argument at all, so a live velocity filter could never be honestly validated
                // by this engine -- see repository guidelines "Funding Velocity / Delta-Funding -- RE-AUDITED, REJECTED".
                var velocitySnapshot = new Dictionary<string, decimal>();
                foreach (var kv in snapshot)
                {
                    decimal[] prevPt;
                    Dictionary<long, decimal[]> fm2;
                    if (fund.TryGetValue(kv.Key, out fm2) && fm2.TryGetValue(t - H8, out prevPt))
                        velocitySnapshot[kv.Key] = kv.Value - prevPt[0];
                }
                var held = new HashSet<string>(open.Select(o => o.Symbol));
                var cbCheck = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(equity, hwm, circuitBreakerCfg);
                hwm = cbCheck.HighWaterMark;
                if (cbCheck.Halted) haltedTicks++;
                Func<string, bool> passesWhipsawCooldown = symbol =>
                {
                    if (antiWhipsawCooldownMs <= 0L) return true;
                    long lsm;
                    return !lastStopMs.TryGetValue(symbol, out lsm) || (t - lsm) >= antiWhipsawCooldownMs;
                };
                var decisions = cbCheck.Halted
                    ? new List<Apex.Domains.DecisionKernel.EdgeDecision>()
                    : lib.Route(snapshot, null, velocitySnapshot).Where(dz => !held.Contains(dz.Symbol) && passesWhipsawCooldown(dz.Symbol)).ToList();
                decimal openNotional = open.Sum(o => o.Notional);
                // No-lookahead per-tick liquidity snapshot: for each candidate symbol, the trailing ADV
                // AS OF this tick's own timestamp `t` (see EdgeLibrary.LookupTrailingAdv) -- never a
                // later/'current' value. Built fresh each tick from the small `decisions` candidate list
                // only (not all ~300 cached symbols), so this stays cheap across the full timeline walk.
                Dictionary<string, decimal> liqNow = null;
                if (liquiditySeries != null && liquiditySeries.Count > 0 && decisions.Count > 0)
                {
                    liqNow = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                    foreach (var dz in decisions)
                    {
                        if (liqNow.ContainsKey(dz.Symbol)) continue;
                        Apex.Domains.DecisionKernel.EdgeLibrary.LiquiditySeries ser;
                        if (!liquiditySeries.TryGetValue(dz.Symbol, out ser)) continue;
                        var v = Apex.Domains.DecisionKernel.EdgeLibrary.LookupTrailingAdv(ser, t);
                        if (v.HasValue) liqNow[dz.Symbol] = v.Value;
                    }
                }
                var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, equity, riskCfg, capacityCfg, liqNow, liquidityCapCfg);
                foreach (var sp in sized)
                {
                    if (overallMaxConcurrent > 0 && open.Count >= overallMaxConcurrent) break;
                    if (openNotional + sp.NotionalUsd > equity * grossCapPct / 100m) continue;
                    decimal[] pt; if (!fund[sp.Symbol].TryGetValue(t, out pt) || pt[1] <= 0m) continue;
                    decimal entryRate;
                    snapshot.TryGetValue(sp.Symbol, out entryRate);
                    // ExitTimeMs is the OUTER gate ("if (o.ExitTimeMs > t) continue;") that decides when this
                    // position is even considered for resolution -- for Timer/TrailingMfe it's the exact
                    // schedule (unchanged from the original engine). For SignalDecay it must be the WORST-CASE
                    // latest possible resolve tick (schedule + max extension), since the single-shot resolve
                    // call needs the full extension window already cached and available to look ahead into.
                    // Known, documented limitation (not a hidden bug): a SignalDecay position that actually
                    // decays and closes EARLY still blocks its symbol slot/gross-notional until this worst-case
                    // tick -- capacity-recycling timing is not modeled honestly for early SignalDecay exits,
                    // only the trade's own economics (bps) are. Accepted for now in exchange for zero risk to
                    // the proven Timer/TrailingMfe path (see the note at the top of the resolve loop above).
                    int extensionIntervals = exitStrategy == ExitStrategyKind.SignalDecay ? signalDecayMaxExtensionIntervals : 0;
                    open.Add(new OpenPos
                    {
                        Symbol = sp.Symbol, Side = sp.Side, ExitTimeMs = t + (long)(sp.HoldIntervals + extensionIntervals) * H8,
                        Notional = sp.NotionalUsd, EntryPrice = pt[1], StopBps = sp.CatastropheStopBps, HoldIntervals = sp.HoldIntervals,
                        EdgeName = sp.EdgeName, EntryTimeMs = t,
                        // Bench-owned override, NOT sp.TrailingMfeTriggerBps/GivebackPct (live edge_library.json
                        // config) -- see the trailingMfeTriggerBpsOverride param comment above.
                        TrailingMfeTriggerBps = trailingMfeTriggerBpsOverride, TrailingMfeGivebackPct = trailingMfeGivebackPctOverride,
                        EntryRate = entryRate,
                        SignalDecayContinuationFraction = signalDecayContinuationFraction,
                        SignalDecayMaxExtensionIntervals = signalDecayMaxExtensionIntervals
                    });
                    openNotional += sp.NotionalUsd;
                }
            }

            // Metrics from the daily equity path.
            var eq = dailyEquity.Values.ToList();
            var days = dailyEquity.Keys.ToList();
            double years = days.Count > 1 ? (days[days.Count - 1] - days[0]) / 365.25 : 1.0;
            double cagr = equity > 0m && years > 0 ? (Math.Pow((double)(equity / capital0), 1.0 / years) - 1.0) * 100.0 : -100.0;
            double peak = 0, maxdd = 0;
            var rets = new List<double>();
            for (int i = 0; i < eq.Count; i++)
            {
                double e = (double)eq[i];
                if (e > peak) peak = e;
                if (peak > 0) maxdd = Math.Max(maxdd, (peak - e) / peak);
                if (i > 0 && eq[i - 1] > 0m) rets.Add((double)(eq[i] / eq[i - 1]) - 1.0);
            }
            double mean = rets.Count > 0 ? rets.Average() : 0;
            double sd = rets.Count > 1 ? Math.Sqrt(rets.Sum(r => (r - mean) * (r - mean)) / (rets.Count - 1)) : 0;
            double sharpe = sd > 0 ? mean / sd * Math.Sqrt(365.25) : 0;
            // Worst calendar-month return.
            double worstMonth = 0;
            var byMonth = new SortedDictionary<long, decimal>();
            foreach (var kv in dailyEquity) byMonth[kv.Key / 30] = kv.Value; // ~monthly buckets, last equity
            var mv = byMonth.Values.ToList();
            for (int i = 1; i < mv.Count; i++)
                if (mv[i - 1] > 0m) worstMonth = Math.Min(worstMonth, (double)(mv[i] / mv[i - 1]) - 1.0);

            return new BtMetrics { FinalEquity = equity, Cagr = cagr, Sharpe = sharpe, MaxDDpct = maxdd * 100.0, WorstMonthPct = worstMonth * 100.0, CircuitBreakerHaltedTicks = haltedTicks };
        }

        // Shared funding-cache loader for edgelib-backtest AND edgelib-exit-strategy-bench (2026-07-30) --
        // both commands need byte-identical data (same H8-snapping, same history floor, same universe) to
        // make any comparison between them honest. Previously only edgelib-backtest had this logic; a
        // second hand-copy for the bench would have been exactly the kind of drift risk this refactor
        // exists to remove. Returns false (already logged) if there's no enabled FundingHarvest edge or no
        // cached history to backtest against.
        private static bool LoadFundingBacktestData(out Apex.Domains.DecisionKernel.EdgeLibrary lib,
            out Dictionary<string, Dictionary<long, decimal[]>> fund, out List<long> timeline,
            out int overallMaxConcurrent, out long H8, out List<Apex.Domains.DecisionKernel.EdgeDefinition> fundingEdges)
        {
            H8 = 8L * 3600L * 1000L;
            fund = new Dictionary<string, Dictionary<long, decimal[]>>(StringComparer.OrdinalIgnoreCase);
            timeline = new List<long>();
            overallMaxConcurrent = 0;
            fundingEdges = null;
            lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
            fundingEdges = lib.Edges.Where(e => e.Enabled && string.Equals(e.Type, "FundingHarvest", StringComparison.OrdinalIgnoreCase)).ToList();
            if (fundingEdges.Count == 0) { Log("No enabled FundingHarvest edge in config."); return false; }
            overallMaxConcurrent = lib.Risk != null && lib.Risk.MaxConcurrent > 0 ? lib.Risk.MaxConcurrent : fundingEdges.Sum(e => e.MaxConcurrent);
            int minHistoryRows = fundingEdges.Min(e => e.HoldIntervals) + 2; // generic per-symbol history floor across all sleeves

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var allTimes = new SortedSet<long>();
            long h8 = H8;
            foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
            {
                string sym = System.IO.Path.GetFileNameWithoutExtension(f);
                var rows = client.GetFundingHistoryFromCache(sym);
                if (rows == null || rows.Count < minHistoryRows) continue;
                var m = new Dictionary<long, decimal[]>();
                // Real Binance funding-print timestamps are not always an exact multiple of H8 from
                // epoch (observed jitter of a few ms in storage/funding_cache/*.csv). SimulateEdgeLib's
                // stop/exit checks look up entries by exact-ms key, so an un-snapped raw timestamp
                // silently misses the dictionary -- discovered 2026-07-17 investigating the
                // tail-concentration data-quality question: 45.7% of trades had this exit-lookup miss.
                // Snap onto the H8 grid here (tiny, sub-second-to-few-ms real jitter) so every lookup by
                // construction lands on the same key the entry/exit arithmetic uses. The 5-minute guard
                // rejects any row whose raw timestamp is not simple grid jitter.
                foreach (var p in rows)
                {
                    long snapped = (long)Math.Round(p.FundingTimeMs / (double)h8) * h8;
                    if (Math.Abs(p.FundingTimeMs - snapped) > 5 * 60 * 1000L) continue;
                    m[snapped] = new[] { p.FundingRate, p.MarkPrice };
                    allTimes.Add(snapped);
                }
                fund[sym] = m;
            }
            timeline = allTimes.ToList();
            if (timeline.Count == 0) { Log("No funding history found. Run backfill-funding first."); return false; }
            return true;
        }

        private static void RunEdgeLibBacktestCommand(string[] args)
        {
            decimal capital0 = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            decimal costBps = args.Length > 2 ? decimal.Parse(args[2], CultureInfo.InvariantCulture) : 11m;

            Apex.Domains.DecisionKernel.EdgeLibrary lib; Dictionary<string, Dictionary<long, decimal[]>> fund;
            List<long> timeline; int overallMaxConcurrent; long H8; List<Apex.Domains.DecisionKernel.EdgeDefinition> fundingEdges;
            if (!LoadFundingBacktestData(out lib, out fund, out timeline, out overallMaxConcurrent, out H8, out fundingEdges)) return;

            Log("============ EDGELIB RISK FRONTIER (config-driven engine, 2y) ============");
            foreach (var e in fundingEdges)
                Log(string.Format(CultureInfo.InvariantCulture, "sleeve={0}  thr={1}bps  hold={2}  stop={3}bps  riskPct={4}  maxConc={5}  symbols={6}",
                    e.Name, e.ThresholdBps, e.HoldIntervals, e.CatastropheStopBps, e.RiskPerTradePct, e.MaxConcurrent,
                    e.IncludeSymbols != null && e.IncludeSymbols.Count > 0 ? e.IncludeSymbols.Count.ToString(CultureInfo.InvariantCulture) : "all-minus-exclude"));
            Log(string.Format(CultureInfo.InvariantCulture, "cost={0}bps  capital ${1:N0}  overallMaxConcurrent={2}", costBps, capital0, overallMaxConcurrent));
            Log("  the risk DIAL: raising the gross-exposure cap lifts return AND drawdown.");
            Log("");
            Log(string.Format("  {0,-12} | {1,10} | {2,7} | {3,7} | {4,7} | {5,10}", "grossCap", "finalEq$", "CAGR%", "Sharpe", "maxDD%", "worstMo%"));
            Log(string.Format("  {0}", new string('-', 66)));
            foreach (decimal gc in new[] { 30m, 50m, 70m, 100m, 150m, 200m })
            {
                var mm = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, gc, 10m);
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-12} | {1,10:N0} | {2,7:F1} | {3,7:F2} | {4,7:F1} | {5,10:F1}",
                    gc.ToString("F0") + "%", mm.FinalEquity, mm.Cagr, mm.Sharpe, mm.MaxDDpct, mm.WorstMonthPct));
            }
            Log("==========================================================================");
            Log("  Sharpe is the honest headline (return per unit risk); pick the gross cap");
            Log("  whose maxDD/worstMonth you can stomach. Beyond ~1x gross you add leverage.");
            Log("");

            // ── Circuit breaker demonstration (plan v7 section 1.1 #1) ──────────────────────────────
            // Honest before/after at the default 70% gross cap: this simulates the CONFIGURED breaker
            // (edge_library.json "circuitBreaker") regardless of its enabled flag, so the operator can
            // see the historical effect before deciding to turn it on. Uses the pure stateless check
            // (not the sticky live latch) -- see SimulateEdgeLib's comment for why that split is honest.
            var cbCfgForDemo = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig
            { Enabled = true, MaxDrawdownPct = lib.CircuitBreaker.MaxDrawdownPct };
            var withoutCb = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, 70m, 10m, null);
            var withCb = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, 70m, 10m, cbCfgForDemo);
            Log(string.Format(CultureInfo.InvariantCulture,
                "CIRCUIT BREAKER demo (grossCap=70%, cap={0}% drawdown from HWM halts NEW entries only, configured in edge_library.json, currently enabled={1}):",
                lib.CircuitBreaker.MaxDrawdownPct, lib.CircuitBreaker.Enabled));
            Log(string.Format(CultureInfo.InvariantCulture, "  without breaker: finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%  worstMo {4:F1}%",
                withoutCb.FinalEquity, withoutCb.Cagr, withoutCb.Sharpe, withoutCb.MaxDDpct, withoutCb.WorstMonthPct));
            Log(string.Format(CultureInfo.InvariantCulture, "  with breaker:    finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%  worstMo {4:F1}%  (halted {5} of {6} ticks, {7:F1}%)",
                withCb.FinalEquity, withCb.Cagr, withCb.Sharpe, withCb.MaxDDpct, withCb.WorstMonthPct,
                withCb.CircuitBreakerHaltedTicks, timeline.Count, timeline.Count > 0 ? withCb.CircuitBreakerHaltedTicks * 100.0 / timeline.Count : 0.0));
            Log("  NOTE: this bootstrap-history simulation reshuffles nothing worse than what actually");
            Log("  happened -- it cannot prove the breaker helps against a shock absent from history. Its");
            Log("  real job is the untested tail: a real-time backstop for a correlated shock this 2y");
            Log("  window never contained, not a number this backtest can validate either way.");
            Log("");

            // ── Capacity-decay demonstration (plan v7 section 1.1 #3) ───────────────────────────────
            // The configured decay (edge_library.json "capacityDecay") is a no-op at the default
            // $100k backtest capital -- it only bites once AUM passes aumSoftCapUsd. To actually show
            // its effect this runs a SEPARATE simulation starting well past the configured hard cap, so
            // the operator can see the mechanical before/after regardless of today's tiny AUM.
            var capacityCfgForDemo = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig
            {
                Enabled = true, AumSoftCapUsd = lib.CapacityDecay.AumSoftCapUsd, AumHardCapUsd = lib.CapacityDecay.AumHardCapUsd,
                MinScaleFloor = lib.CapacityDecay.MinScaleFloor, LiquidityRefDailyVolumeUsd = 0m // no per-symbol liquidity data in this demo -- AUM-only decay
            };
            decimal demoAum = lib.CapacityDecay.AumHardCapUsd * 2m;
            var withoutDecay = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, demoAum, costBps, 70m, 10m, null, null);
            var withDecay = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, demoAum, costBps, 70m, 10m, null, capacityCfgForDemo);
            Log(string.Format(CultureInfo.InvariantCulture,
                "CAPACITY DECAY demo (simulated AUM ${0:N0} = 2x the configured hard cap, so decay is fully floored at minScaleFloor={1}; configured in edge_library.json, currently enabled={2}):",
                demoAum, lib.CapacityDecay.MinScaleFloor, lib.CapacityDecay.Enabled));
            Log(string.Format(CultureInfo.InvariantCulture, "  without decay: finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%",
                withoutDecay.FinalEquity, withoutDecay.Cagr, withoutDecay.Sharpe, withoutDecay.MaxDDpct));
            Log(string.Format(CultureInfo.InvariantCulture, "  with decay:    finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%",
                withDecay.FinalEquity, withDecay.Cagr, withDecay.Sharpe, withDecay.MaxDDpct));
            Log("  NOTE: this demo only exercises the AUM-only half of the curve (no per-symbol liquidity");
            Log("  data plumbed through the backtest's funding-cache-only universe) -- it mechanically");
            Log("  shrinks every position's target pct uniformly at high AUM, which is a conservative");
            Log("  stand-in, not a real market-impact model this repo has the data to calibrate honestly.");
            Log("==========================================================================");

            // ── Trailing-MFE exit demonstration (2026-07-30) ─────────────────────────────────────────
            // Every number in the risk-frontier table and every demo above this one was computed with
            // useTrailingMfeExit=false (the default) -- i.e. WITHOUT the trailing-MFE giveback exit that
            // went live 2026-07-28 and is now the deployed exit logic for every position whose config sets
            // trailingMfeTriggerBps/trailingMfeGivebackPct (funding_harvest_crypto's default since then).
            // This is the first time that mechanism has been run through the real portfolio-constrained
            // engine instead of just unit tests -- same funding data, same timeline, same config, same
            // 70% gross cap, ONLY the exit rule differs. This is the honest answer to "does it help or hurt".
            var withoutTrailingLog = new List<BtTradeRecord>();
            var withTrailingLog = new List<BtTradeRecord>();
            var withoutTrailing = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, 70m, 10m,
                null, null, withoutTrailingLog, null, null, ExitStrategyKind.Timer);
            var withTrailing = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, 70m, 10m,
                null, null, withTrailingLog, null, null, ExitStrategyKind.TrailingMfe);
            Log("TRAILING-MFE EXIT demo (grossCap=70%, same data/config/timeline, exit rule is the ONLY difference):");
            Log(string.Format(CultureInfo.InvariantCulture, "  without trailing-MFE (current reported baseline): finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%  worstMo {4:F1}%  trades {5}",
                withoutTrailing.FinalEquity, withoutTrailing.Cagr, withoutTrailing.Sharpe, withoutTrailing.MaxDDpct, withoutTrailing.WorstMonthPct, withoutTrailingLog.Count));
            Log(string.Format(CultureInfo.InvariantCulture, "  with trailing-MFE (deployed since 2026-07-28):      finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%  worstMo {4:F1}%  trades {5}",
                withTrailing.FinalEquity, withTrailing.Cagr, withTrailing.Sharpe, withTrailing.MaxDDpct, withTrailing.WorstMonthPct, withTrailingLog.Count));
            Log(string.Format(CultureInfo.InvariantCulture, "  DELTA: finalEq {0}${1:N0}  CAGR {2}{3:F1}pp  Sharpe {4}{5:F2}  maxDD {6}{7:F1}pp",
                withTrailing.FinalEquity >= withoutTrailing.FinalEquity ? "+" : "", withTrailing.FinalEquity - withoutTrailing.FinalEquity,
                withTrailing.Cagr >= withoutTrailing.Cagr ? "+" : "", withTrailing.Cagr - withoutTrailing.Cagr,
                withTrailing.Sharpe >= withoutTrailing.Sharpe ? "+" : "", withTrailing.Sharpe - withoutTrailing.Sharpe,
                withTrailing.MaxDDpct >= withoutTrailing.MaxDDpct ? "+" : "", withTrailing.MaxDDpct - withoutTrailing.MaxDDpct));
            Log("");
            if (withTrailingLog.Count > 0)
            {
                int trailingClosedCount = withTrailingLog.Count(r => r.CloseReason == "trailing-mfe");
                int stoppedCount = withTrailingLog.Count(r => r.CloseReason == "stop");
                int holdExpiryCount = withTrailingLog.Count(r => r.CloseReason == "hold-expiry");
                double avgBpsAll = (double)withTrailingLog.Average(r => r.NetBps);
                double avgBpsTrailing = trailingClosedCount > 0 ? (double)withTrailingLog.Where(r => r.CloseReason == "trailing-mfe").Average(r => r.NetBps) : 0.0;
                double avgBpsHoldExpiry = holdExpiryCount > 0 ? (double)withTrailingLog.Where(r => r.CloseReason == "hold-expiry").Average(r => r.NetBps) : 0.0;
                double avgBpsBaseline = (double)withoutTrailingLog.Average(r => r.NetBps);
                Log(string.Format(CultureInfo.InvariantCulture, "  close-reason split (with trailing-MFE): stop={0} ({1:F1}%)  trailing-mfe={2} ({3:F1}%)  hold-expiry={4} ({5:F1}%)",
                    stoppedCount, stoppedCount * 100.0 / withTrailingLog.Count, trailingClosedCount, trailingClosedCount * 100.0 / withTrailingLog.Count,
                    holdExpiryCount, holdExpiryCount * 100.0 / withTrailingLog.Count));
                Log(string.Format(CultureInfo.InvariantCulture, "  avg net bps/trade: baseline(no trailing)={0:F1}  with-trailing(all)={1:F1}  trailing-exits-only={2:F1}  hold-expiry-only={3:F1}",
                    avgBpsBaseline, avgBpsAll, avgBpsTrailing, avgBpsHoldExpiry));
            }
            Log("  Granularity caveat: this backtest can only evaluate the trailing condition at the same");
            Log("  H8 funding-print resolution the stop-check already uses (no finer intra-interval price");
            Log("  series exists in the funding cache) -- coarser than the live loop's much more frequent");
            Log("  per-cycle checks, so this is a LOWER BOUND on the mechanism's real responsiveness.");
            Log("==========================================================================");
        }

        // One row of the exit-strategy bench matrix (2026-07-30). Deliberately a flat data class, not a
        // config-file schema -- these are EXPLORATION parameters for not-yet-proven ideas (SignalDecay),
        // kept separate from edge_library.json so a bench run can never be confused with, or accidentally
        // leak into, live-configured behavior. Add a field here (and to the two call sites below) the day
        // a new axis (circuit breaker, capacity decay, universe, cost sweep, IS/OOS window) earns its own
        // row instead of being a one-off hand-edit -- SimulateEdgeLib already accepts all of these as
        // parameters, so wiring a new axis into the matrix is additive, not a redesign.
        private sealed class BenchScenario
        {
            public string Name;
            public ExitStrategyKind ExitStrategy;
            public decimal GrossCapPct;
            public decimal CostBps;
            public decimal SignalDecayContinuationFraction;
            public int SignalDecayMaxExtensionIntervals;
            // Stage-6 axes (2026-07-30): circuit breaker and capacity decay were already SimulateEdgeLib
            // parameters (used by the standalone demos in RunEdgeLibBacktestCommand) -- wiring them as
            // scenario-matrix booleans here is what makes them a one-line addition instead of a bespoke
            // demo each time, per the proof-bar's own extensibility goal.
            public bool CircuitBreakerOn;
            public bool CapacityDecayOn;
            // Validated-universe filter: restricts `fund` to symbols with >=90d of cached history, the
            // same floor edgelib-paper already applies live. The plain risk-frontier commands intentionally
            // do NOT apply this (an 8-row floor lets brand-new/exotic listings in, which is where the
            // extreme-tail trades investigated during tonight's incident come from) -- this scenario lets
            // the bench show, on request, how much of a strategy's edge depends on that thin tail.
            public bool ValidatedUniverseOnly;
        }

        private static string QuarterKey(long epochMs)
        {
            var dt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(epochMs);
            return dt.Year.ToString(CultureInfo.InvariantCulture) + "Q" + ((dt.Month - 1) / 3 + 1);
        }

        // edgelib-exit-strategy-bench [capitalUsd=100000] [costBps=11]
        // READ-ONLY, no orders, no ledger writes. The permanent replacement for hand-rolling a fresh
        // before/after comparison every time a new exit idea shows up (as the TRAILING-MFE EXIT demo
        // above did) -- one matrix of scenarios, run through the SAME real portfolio-constrained engine
        // (SimulateEdgeLib) on IDENTICAL funding data/timeline/config, so every row is directly
        // comparable. Reports the full proof-bar-relevant picture per scenario: headline metrics,
        // close-reason breakdown, avg bps by reason, quarter-by-quarter stability, and an n<100 warning --
        // not just a single aggregate number. Exports the comparison table to CSV so a run's results
        // persist as an artifact instead of living only in console scrollback.
        private static void RunEdgeLibExitStrategyBenchCommand(string[] args)
        {
            decimal capital0 = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            decimal costBps = args.Length > 2 ? decimal.Parse(args[2], CultureInfo.InvariantCulture) : 11m;

            Apex.Domains.DecisionKernel.EdgeLibrary lib; Dictionary<string, Dictionary<long, decimal[]>> fund;
            List<long> timeline; int overallMaxConcurrent; long H8; List<Apex.Domains.DecisionKernel.EdgeDefinition> fundingEdges;
            if (!LoadFundingBacktestData(out lib, out fund, out timeline, out overallMaxConcurrent, out H8, out fundingEdges)) return;

            var timerScenario = new BenchScenario { Name = "timer (dumb, current baseline)", ExitStrategy = ExitStrategyKind.Timer, GrossCapPct = 70m, CostBps = costBps };
            var scenarios = new List<BenchScenario>
            {
                timerScenario,
                new BenchScenario { Name = "trailing-mfe (live since 07-28)", ExitStrategy = ExitStrategyKind.TrailingMfe, GrossCapPct = 70m, CostBps = costBps },
                new BenchScenario { Name = "signal-decay 40%/+6", ExitStrategy = ExitStrategyKind.SignalDecay, GrossCapPct = 70m, CostBps = costBps, SignalDecayContinuationFraction = 0.4m, SignalDecayMaxExtensionIntervals = 6 },
                new BenchScenario { Name = "signal-decay 25%/+12", ExitStrategy = ExitStrategyKind.SignalDecay, GrossCapPct = 70m, CostBps = costBps, SignalDecayContinuationFraction = 0.25m, SignalDecayMaxExtensionIntervals = 12 },
                new BenchScenario { Name = "signal-decay 60%/+3", ExitStrategy = ExitStrategyKind.SignalDecay, GrossCapPct = 70m, CostBps = costBps, SignalDecayContinuationFraction = 0.6m, SignalDecayMaxExtensionIntervals = 3 },
                // Cost-sensitivity check on the timer baseline -- proves the cost axis is a one-line
                // addition to this list, not a separate command (Stage 6: remaining axes).
                new BenchScenario { Name = "timer, cost=15bps (sensitivity)", ExitStrategy = ExitStrategyKind.Timer, GrossCapPct = 70m, CostBps = 15m },
                // Remaining Stage-6 axes: circuit breaker, capacity decay, validated-universe -- all
                // one-line additions given SimulateEdgeLib already accepted these as parameters.
                new BenchScenario { Name = "timer + circuit breaker", ExitStrategy = ExitStrategyKind.Timer, GrossCapPct = 70m, CostBps = costBps, CircuitBreakerOn = true },
                new BenchScenario { Name = "timer + capacity decay", ExitStrategy = ExitStrategyKind.Timer, GrossCapPct = 70m, CostBps = costBps, CapacityDecayOn = true },
                new BenchScenario { Name = "timer, validated universe only (>=90d)", ExitStrategy = ExitStrategyKind.Timer, GrossCapPct = 70m, CostBps = costBps, ValidatedUniverseOnly = true },
            };

            // REGRESSION GUARD (2026-07-30, added after a real incident): a first attempt at restructuring
            // this engine silently produced 64% more trades and a wildly inflated Sharpe/CAGR without any
            // exception or visible error -- it LOOKED like a normal, plausible result and was only caught by
            // manually rebuilding the pre-restructure code from git and diffing side by side. That manual
            // check must never again be the only thing standing between a broken engine and a number this
            // gets reported as. Before printing a single scenario, run the timer baseline (only default args
            // omitted -- this must stay reachable via the exact same call every other command already makes)
            // and hard-compare it against the known-good reference values below, captured from the real,
            // independently-rebuilt pre-restructure engine. Any of these built-in ONLY from historical cached
            // data (deterministic, does not change unless storage/funding_cache/*.csv itself changes) -- if
            // this ever legitimately needs updating (e.g. funding_cache is refreshed with new history), that
            // is itself worth noticing and re-confirming by hand, not silently drifting.
            // UPDATED 2026-08-01: reference moved to the new live baseline (catastropheStopBps 150->75,
            // see edge-registry.md) -- same reasoning as edgelib-param-sweep's identical update, this file.
            const decimal ReferenceFinalEquity = 13142658m;
            const double ReferenceCagr = 976.0;
            const double ReferenceSharpe = 9.18;
            const int ReferenceTrades = 3545;
            var guardLog = new List<BtTradeRecord>();
            var guardMetrics = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, timerScenario.CostBps, timerScenario.GrossCapPct, 10m,
                null, null, guardLog, null, null, timerScenario.ExitStrategy, 0m, 0);
            bool guardOk = Math.Abs(guardMetrics.FinalEquity - ReferenceFinalEquity) / ReferenceFinalEquity < 0.01m
                && Math.Abs(guardMetrics.Cagr - ReferenceCagr) < 5.0
                && Math.Abs(guardMetrics.Sharpe - ReferenceSharpe) < 0.1
                && guardLog.Count == ReferenceTrades;
            if (!guardOk)
            {
                Log("================= EDGELIB EXIT-STRATEGY BENCH: REGRESSION GUARD FAILED =================");
                Log("The timer baseline no longer reproduces the known-good reference. REFUSING to print any");
                Log("scenario -- a mismatched engine produces numbers that look plausible but are not real.");
                Log(string.Format(CultureInfo.InvariantCulture, "  expected: finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  trades {3}", ReferenceFinalEquity, ReferenceCagr, ReferenceSharpe, ReferenceTrades));
                Log(string.Format(CultureInfo.InvariantCulture, "  got:      finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  trades {3}", guardMetrics.FinalEquity, guardMetrics.Cagr, guardMetrics.Sharpe, guardLog.Count));
                Log("Do not trust any SimulateEdgeLib-based result until this is root-caused and fixed.");
                Log("==========================================================================================");
                return;
            }

            Log("================= EDGELIB EXIT-STRATEGY BENCH (read-only, same engine+data per row) =================");
            Log("regression guard: PASS (timer baseline matches known-good reference)");
            Log(string.Format(CultureInfo.InvariantCulture, "capital0=${0:N0}  timeline spans {1} funding-print ticks", capital0, timeline.Count));
            Log(string.Format("  {0,-34} | {1,10} | {2,7} | {3,7} | {4,7} | {5,6}", "scenario", "finalEq$", "CAGR%", "Sharpe", "maxDD%", "trades"));
            Log(string.Format("  {0}", new string('-', 84)));

            var results = new List<Tuple<BenchScenario, BtMetrics, List<BtTradeRecord>>>();
            results.Add(Tuple.Create(timerScenario, guardMetrics, guardLog));
            Log(string.Format(CultureInfo.InvariantCulture, "  {0,-34} | {1,10:N0} | {2,7:F1} | {3,7:F2} | {4,7:F1} | {5,6}",
                timerScenario.Name, guardMetrics.FinalEquity, guardMetrics.Cagr, guardMetrics.Sharpe, guardMetrics.MaxDDpct, guardLog.Count));
            Dictionary<string, Dictionary<long, decimal[]>> validatedFund = null;
            foreach (var sc in scenarios.Skip(1))
            {
                var log = new List<BtTradeRecord>();
                Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig cbCfg = null;
                if (sc.CircuitBreakerOn)
                    cbCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig { Enabled = true, MaxDrawdownPct = lib.CircuitBreaker.MaxDrawdownPct };
                Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig cdCfg = null;
                if (sc.CapacityDecayOn)
                    cdCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig
                    { Enabled = true, AumSoftCapUsd = lib.CapacityDecay.AumSoftCapUsd, AumHardCapUsd = lib.CapacityDecay.AumHardCapUsd, MinScaleFloor = lib.CapacityDecay.MinScaleFloor, LiquidityRefDailyVolumeUsd = 0m };
                var fundForRun = fund;
                if (sc.ValidatedUniverseOnly)
                {
                    if (validatedFund == null)
                    {
                        // >=90d cached span, matching the SAME floor edgelib-paper already applies live
                        // (MIN_HISTORY_MS elsewhere in this file) -- derived from the already-loaded `fund`
                        // dict directly, no re-fetch needed.
                        const long minHistoryMs = 90L * 86400000L;
                        validatedFund = new Dictionary<string, Dictionary<long, decimal[]>>(StringComparer.OrdinalIgnoreCase);
                        foreach (var kv in fund)
                        {
                            if (kv.Value.Count < 30) continue;
                            long minT = long.MaxValue, maxT = long.MinValue;
                            foreach (var t in kv.Value.Keys) { if (t < minT) minT = t; if (t > maxT) maxT = t; }
                            if (maxT - minT >= minHistoryMs) validatedFund[kv.Key] = kv.Value;
                        }
                    }
                    fundForRun = validatedFund;
                }
                var m = SimulateEdgeLib(fundForRun, timeline, lib, overallMaxConcurrent, H8, capital0, sc.CostBps, sc.GrossCapPct, 10m,
                    cbCfg, cdCfg, log, null, null, sc.ExitStrategy, sc.SignalDecayContinuationFraction, sc.SignalDecayMaxExtensionIntervals);
                results.Add(Tuple.Create(sc, m, log));
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-34} | {1,10:N0} | {2,7:F1} | {3,7:F2} | {4,7:F1} | {5,6}",
                    sc.Name, m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, log.Count));
            }
            Log(string.Format("  {0}", new string('-', 84)));
            var baselineResult = results[0];
            foreach (var r in results.Skip(1))
            {
                Log(string.Format(CultureInfo.InvariantCulture, "  DELTA vs baseline [{0}]: finalEq {1}${2:N0}  CAGR {3}{4:F1}pp  Sharpe {5}{6:F2}  maxDD {7}{8:F1}pp",
                    r.Item1.Name,
                    r.Item2.FinalEquity >= baselineResult.Item2.FinalEquity ? "+" : "", r.Item2.FinalEquity - baselineResult.Item2.FinalEquity,
                    r.Item2.Cagr >= baselineResult.Item2.Cagr ? "+" : "", r.Item2.Cagr - baselineResult.Item2.Cagr,
                    r.Item2.Sharpe >= baselineResult.Item2.Sharpe ? "+" : "", r.Item2.Sharpe - baselineResult.Item2.Sharpe,
                    r.Item2.MaxDDpct >= baselineResult.Item2.MaxDDpct ? "+" : "", r.Item2.MaxDDpct - baselineResult.Item2.MaxDDpct));
            }
            Log("==================================================================================================");
            Log("");

            foreach (var r in results)
            {
                var sc = r.Item1; var log = r.Item3;
                if (log.Count == 0) { Log(string.Format("-- {0}: 0 trades --", sc.Name)); continue; }
                Log(string.Format("-- {0} --", sc.Name));
                if (log.Count < 100)
                    Log(string.Format(CultureInfo.InvariantCulture, "  SAMPLE SMALL (n={0}) -- per the proof-bar, treat as directional only, not conclusive.", log.Count));
                var byReason = log.GroupBy(t => t.CloseReason ?? "(unknown)")
                    .Select(g => new { Reason = g.Key, Count = g.Count(), AvgBps = (double)g.Average(t => t.NetBps) })
                    .OrderByDescending(x => x.Count);
                foreach (var g in byReason)
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0,-16} n={1,-6} avgBps={2:F1}", g.Reason, g.Count, g.AvgBps));
                Log("");
            }

            // Per-edge breakdown + winner (2026-07-30): funding_harvest_crypto and funding_harvest_tokenized_
            // stock are both routed and sized together in one shared-capital simulation (exactly how they
            // compete for the SAME MaxConcurrent/gross-cap budget live) -- SimulateEdgeLib does not (yet)
            // support a different exit rule per edge within one run, so "best exit per edge" here means:
            // for each edge, which of these portfolio-level scenarios gave IT the best average bps. If every
            // edge agrees on the same winning scenario, that scenario is unambiguously the one to deploy; if
            // they disagree, deploying it would require per-edge exit-strategy config (not built yet -- see
            // edge-registry.md) and should not be silently forced onto the disagreeing edge.
            Log("-- per-edge avg bps/trade by scenario, and each edge's best scenario --");
            var allEdgeNames = results.SelectMany(r => r.Item3.Select(t => t.EdgeName ?? "unknown")).Distinct().OrderBy(x => x).ToList();
            foreach (var edgeName in allEdgeNames)
            {
                Log(string.Format("  {0}:", edgeName));
                string bestScenario = null; double bestAvg = double.NegativeInfinity; int bestN = 0;
                foreach (var r in results)
                {
                    var edgeTrades = r.Item3.Where(t => (t.EdgeName ?? "unknown") == edgeName).ToList();
                    if (edgeTrades.Count == 0) continue;
                    double avg = edgeTrades.Average(t => (double)t.NetBps);
                    Log(string.Format(CultureInfo.InvariantCulture, "    {0,-34} avgBps={1,8:F1}  n={2}", r.Item1.Name, avg, edgeTrades.Count));
                    if (avg > bestAvg) { bestAvg = avg; bestScenario = r.Item1.Name; bestN = edgeTrades.Count; }
                }
                bool profitable = bestAvg > 0;
                Log(string.Format(CultureInfo.InvariantCulture, "    BEST FOR {0}: \"{1}\"  avgBps={2:F1}  n={3}  {4}",
                    edgeName, bestScenario, bestAvg, bestN, profitable ? "(profitable)" : "(NOT profitable -- do not deploy any of these for this edge)"));
                Log("");
            }
            Log("  NOTE: dated_futures_cash_and_carry is not evaluated here -- it is a convergence edge (Type");
            Log("  CashAndCarry, not FundingHarvest), held structurally to contract expiry/settlement, not by");
            Log("  a stop/timer/trailing/decay choice this bench's exit-strategy axis applies to. Its own");
            Log("  backtest is edgelib-cashcarry-backtest.");
            Log("");

            // IS/OOS 67/33 walk-forward split (proof-bar item 2), computed post-hoc from each scenario's
            // already-collected trade log (chronological by EntryTimeMs) rather than a fresh re-simulation
            // per half -- cheap, and answers the proof-bar's "both legs reported" requirement without
            // doubling the run count.
            Log("-- IS (first 67%) / OOS (last 33%) walk-forward split, mean net bps/trade --");
            foreach (var r in results)
            {
                var sc = r.Item1; var log = r.Item3;
                if (log.Count == 0) continue;
                var ordered = log.OrderBy(t => t.EntryTimeMs).ToList();
                int isCount = (int)(ordered.Count * 0.67);
                var isTrades = ordered.Take(isCount).ToList();
                var oosTrades = ordered.Skip(isCount).ToList();
                double isAvg = isTrades.Count > 0 ? isTrades.Average(t => (double)t.NetBps) : 0.0;
                double oosAvg = oosTrades.Count > 0 ? oosTrades.Average(t => (double)t.NetBps) : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-34} IS: {1:F1}bps(n={2})   OOS: {3:F1}bps(n={4})",
                    sc.Name, isAvg, isTrades.Count, oosAvg, oosTrades.Count));
            }
            Log("");

            Log("-- quarter-by-quarter mean net bps/trade, by entry quarter (proof-bar stability check) --");
            foreach (var r in results)
            {
                var sc = r.Item1; var log = r.Item3;
                if (log.Count == 0) continue;
                var byQuarter = log.GroupBy(t => QuarterKey(t.EntryTimeMs)).OrderBy(g => g.Key);
                string parts = string.Join("  ", byQuarter.Select(g => string.Format(CultureInfo.InvariantCulture, "{0}:{1:F0}bps(n={2})", g.Key, g.Average(t => (double)t.NetBps), g.Count())));
                Log(string.Format("  {0,-34} {1}", sc.Name, parts));
            }
            Log("");
            Log("Granularity caveat: every scenario here evaluates its exit condition only at the H8 funding-");
            Log("print resolution the stop-check already uses (no finer intra-interval price series exists in");
            Log("the funding cache) -- coarser than the live loop's much more frequent per-cycle checks, so all");
            Log("of the above is a LOWER BOUND on how quickly/precisely a real mechanism could react.");
            Log("==================================================================================================");

            try
            {
                string dir = @"C:\APEX\storage\exit_strategy_bench";
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "bench_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("scenario,exitStrategy,grossCapPct,costBps,finalEquity,cagrPct,sharpe,maxDDPct,worstMonthPct,trades");
                foreach (var r in results)
                {
                    var sc = r.Item1; var m = r.Item2; var log = r.Item3;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F2},{5:F2},{6:F4},{7:F2},{8:F2},{9}",
                        sc.Name.Replace(",", ";"), sc.ExitStrategy, sc.GrossCapPct, sc.CostBps, m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, m.WorstMonthPct, log.Count));
                }
                System.IO.File.WriteAllText(path, sb.ToString());
                Log("scenario comparison exported -> " + path);
            }
            catch { /* CSV export is a convenience -- must never break the bench itself */ }
        }

        // edgelib-param-sweep [costBps=11]
        // Direct answer to "how do we raise win rate without breaking the edge": sweeps
        // CatastropheStopBps and ThresholdBps -- the two config knobs that actually shape the
        // stop/hold-expiry mix -- through the SAME honest engine (SimulateEdgeLib, Timer exit,
        // regression-guarded) the rest of this bench trusts. Both funding-harvest sleeves
        // (crypto/tokenized-stock) share identical values today (threshold=5bps, stop=150bps) --
        // swept together, matching how they're actually configured. NOT a promise either axis
        // improves anything: a wider stop mechanically raises the hold-expiry fraction (win rate)
        // by definition, the open question is only whether the resulting bigger average stop loss
        // costs more than that buys, which only the honest engine can answer.
        private static void RunEdgeLibParamSweepCommand(string[] args)
        {
            decimal costBps = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 11m;

            // REGRESSION GUARD: reload the live config unmodified and confirm the engine still
            // reproduces the known-good reference before trusting any swept variant -- same discipline
            // as edgelib-exit-strategy-bench, same reference constants (identical baseline: Timer exit,
            // 70% gross, current config).
            Apex.Domains.DecisionKernel.EdgeLibrary baselineLib; Dictionary<string, Dictionary<long, decimal[]>> fund;
            List<long> timeline; int overallMaxConcurrent; long H8; List<Apex.Domains.DecisionKernel.EdgeDefinition> fundingEdges;
            if (!LoadFundingBacktestData(out baselineLib, out fund, out timeline, out overallMaxConcurrent, out H8, out fundingEdges)) return;

            // UPDATED 2026-08-01 (second update, same day): reference moved again, this time NOT from a
            // config change -- config is unchanged since the last update (still live 75bps/3bps) -- but
            // from ~a day's worth of additional real funding_cache/kline_cache history accumulating on
            // disk while the mainnet services kept running (this backtest reads that same live-growing
            // cache). Guard correctly refused to run (got finalEq $20,346,844/CAGR 1231.2%/Sharpe
            // 10.79/4632 trades against the stale reference below) -- confirmed plausible before trusting
            // it: CAGR/Sharpe/trade-count all moved together in the same direction with no degenerate
            // blowup, consistent with "more history, same shape" rather than a bug. Prior reference:
            // finalEq $13,142,658 / CAGR 976.0% / Sharpe 9.18 / 3545 trades.
            // UPDATED 2026-08-04 (third update, same pattern each time -- see the two comments above):
            // config unchanged since last update; funding_cache backfilled forward to cover through
            // 2026-08-01 (was stalled at 2026-07-21) while investigating the real-vs-backtest stop
            // slippage gap. Plausibility check before trusting: CAGR/Sharpe/trades all moved together
            // in the same small direction (1231.2->1259.0 / 10.79->10.74 / 4632->4719), no degenerate
            // blowup -- consistent with "~10 more days of real history", not a bug.
            const decimal ReferenceFinalEquity = 22965233m;
            const double ReferenceCagr = 1259.0;
            const double ReferenceSharpe = 10.74;
            const int ReferenceTrades = 4719;
            var guardLog = new List<BtTradeRecord>();
            var guardMetrics = SimulateEdgeLib(fund, timeline, baselineLib, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                null, null, guardLog, null, null, ExitStrategyKind.Timer, 0m, 0);
            bool guardOk = Math.Abs(guardMetrics.FinalEquity - ReferenceFinalEquity) / ReferenceFinalEquity < 0.01m
                && Math.Abs(guardMetrics.Cagr - ReferenceCagr) < 5.0
                && Math.Abs(guardMetrics.Sharpe - ReferenceSharpe) < 0.1
                && guardLog.Count == ReferenceTrades;
            if (!guardOk)
            {
                Log("================= EDGELIB PARAM SWEEP: REGRESSION GUARD FAILED =================");
                Log("Baseline (unmodified config) does not reproduce the known-good reference. Refusing to sweep.");
                Log(string.Format(CultureInfo.InvariantCulture, "  expected: finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  trades {3}", ReferenceFinalEquity, ReferenceCagr, ReferenceSharpe, ReferenceTrades));
                Log(string.Format(CultureInfo.InvariantCulture, "  got:      finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  trades {3}", guardMetrics.FinalEquity, guardMetrics.Cagr, guardMetrics.Sharpe, guardLog.Count));
                return;
            }
            Log("regression guard: PASS (unmodified baseline matches known-good reference)");
            Log("");

            // Helper: fresh lib clone with CatastropheStopBps and/or ThresholdBps overridden on every
            // enabled FundingHarvest edge (both sleeves share the same values today, overridden together).
            Func<decimal, decimal, Apex.Domains.DecisionKernel.EdgeLibrary> buildLib = (stopBps, thresholdBps) =>
            {
                var l = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
                foreach (var e in l.Edges)
                {
                    if (e.Enabled && string.Equals(e.Type, "FundingHarvest", StringComparison.OrdinalIgnoreCase))
                    {
                        if (stopBps > 0m) e.CatastropheStopBps = stopBps;
                        if (thresholdBps > 0m) e.ThresholdBps = thresholdBps;
                    }
                }
                return l;
            };

            Action<string, decimal, decimal> runRow = (label, stopBps, thresholdBps) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                var log = new List<BtTradeRecord>();
                var m = SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                int stops = log.Count(t => t.CloseReason == "stop");
                int holdExpiry = log.Count(t => t.CloseReason == "hold-expiry");
                double winRatePct = log.Count > 0 ? 100.0 * holdExpiry / log.Count : 0.0;
                double avgBps = log.Count > 0 ? (double)log.Average(t => t.NetBps) : 0.0;
                double stopAvgBps = stops > 0 ? log.Where(t => t.CloseReason == "stop").Average(t => (double)t.NetBps) : 0.0;
                double heAvgBps = holdExpiry > 0 ? log.Where(t => t.CloseReason == "hold-expiry").Average(t => (double)t.NetBps) : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-22} | {1,10:N0} | {2,7:F1} | {3,7:F2} | {4,7:F1} | {5,6} | {6,7:F1}% | {7,8:F1} | {8,9:F1} | {9,9:F1}",
                    label, m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, log.Count, winRatePct, avgBps, stopAvgBps, heAvgBps));
            };

            Log("================= EDGELIB PARAM SWEEP (stop-width x entry-threshold, honest engine) =================");
            Log(string.Format("  {0,-22} | {1,10} | {2,7} | {3,7} | {4,7} | {5,6} | {6,8} | {7,8} | {8,9} | {9,9}",
                "scenario", "finalEq$", "CAGR%", "Sharpe", "maxDD%", "trades", "winRate", "avgBps", "stopAvgBps", "heAvgBps"));
            Log(string.Format("  {0}", new string('-', 118)));

            Log("-- stop-width sweep (threshold held at config default = 5bps) --");
            foreach (var stopBps in new[] { 75m, 100m, 125m, 150m, 175m, 200m, 250m, 300m })
                runRow(string.Format(CultureInfo.InvariantCulture, "stop={0}bps{1}", stopBps, stopBps == 150m ? " (current)" : ""), stopBps, 0m);

            Log("");
            Log("-- entry-threshold sweep (stop held at config default = 150bps) --");
            foreach (var thresholdBps in new[] { 3m, 5m, 8m, 10m, 15m, 20m, 25m })
                runRow(string.Format(CultureInfo.InvariantCulture, "threshold={0}bps{1}", thresholdBps, thresholdBps == 5m ? " (current)" : ""), 0m, thresholdBps);

            Log("");
            Log("-- stop-width sweep STACKED ON LIVE THRESHOLD (3bps) -- 2026-08-04 real-slippage re-check --");
            Log("-- real live data (245 stops, 23 hold-expiry since go-live) showed stop avgBps=-114.7 vs this");
            Log("-- engine's zero-slippage -74.2 at stop=75 -- a ~40.5bps real execution gap. Applying that as a");
            Log("-- flat per-stop haircut (weighted by each width's own stop-fraction) to see if 75bps still wins.");
            var stopSweepAtLiveThr = new List<Tuple<decimal, double, double, int, int>>(); // stopBps, stopAvgBps, heAvgBps, stopCount, heCount
            foreach (var stopBps in new[] { 75m, 100m, 125m, 150m, 175m, 200m, 250m, 300m })
            {
                var l = buildLib(stopBps, 3m);
                var log = new List<BtTradeRecord>();
                var m = SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                int stops = log.Count(t => t.CloseReason == "stop");
                int holdExpiry = log.Count(t => t.CloseReason == "hold-expiry");
                double stopAvgBps = stops > 0 ? log.Where(t => t.CloseReason == "stop").Average(t => (double)t.NetBps) : 0.0;
                double heAvgBps = holdExpiry > 0 ? log.Where(t => t.CloseReason == "hold-expiry").Average(t => (double)t.NetBps) : 0.0;
                double winRatePct = log.Count > 0 ? 100.0 * holdExpiry / log.Count : 0.0;
                double avgBps = log.Count > 0 ? (double)log.Average(t => t.NetBps) : 0.0;
                stopSweepAtLiveThr.Add(Tuple.Create(stopBps, stopAvgBps, heAvgBps, stops, holdExpiry));
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  stop={0,4}bps{1,-10} | {2,10:N0} | {3,7:F1} | {4,7:F2} | {5,7:F1} | {6,6} | {7,7:F1}% | {8,8:F1} | {9,9:F1} | {10,9:F1}",
                    stopBps, stopBps == 75m ? " (current)" : "", m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, log.Count, winRatePct, avgBps, stopAvgBps, heAvgBps));
            }
            Log("");
            Log("-- REAL-SLIPPAGE-ADJUSTED ranking (flat -40.5bps haircut on every stop-close, all widths) --");
            const double RealStopHaircutBps = -40.5;
            foreach (var row in stopSweepAtLiveThr)
            {
                decimal stopBps = row.Item1; double stopAvg = row.Item2; double heAvg = row.Item3; int stopN = row.Item4; int heN = row.Item5;
                int total = stopN + heN;
                double adjustedStopAvg = stopAvg + RealStopHaircutBps;
                double adjustedOverall = total > 0 ? (adjustedStopAvg * stopN + heAvg * heN) / total : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  stop={0,4}bps  adjustedStopAvg={1,8:F1}  adjustedOverallAvg={2,8:F1}bps/trade  (stopFrac={3:F1}%)",
                    stopBps, adjustedStopAvg, adjustedOverall, 100.0 * stopN / total));
            }

            Log("");
            Log("-- combined grid on the strongest single-axis candidates (interaction check) --");
            runRow("stop=75,thr=5", 75m, 5m);
            runRow("stop=150,thr=3", 150m, 3m);
            runRow("stop=75,thr=3", 75m, 3m);

            // ROBUSTNESS CHECK: single-axis winners can be an artifact of one lucky historical draw.
            // IS/OOS (67/33 by entry date, same convention as every other backtest in this file) on the
            // candidates that looked best above -- a real improvement should hold up in BOTH halves, not
            // just in aggregate.
            Log("");
            Log("-- IS/OOS robustness check (67% first / 33% most recent, by entry date) --");
            Action<string, decimal, decimal> runRowSplit = (label, stopBps, thresholdBps) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                var byEntry = log.OrderBy(t => t.EntryTimeMs).ToList();
                int oosStart = (int)(byEntry.Count * 0.67);
                var isT = byEntry.Take(oosStart).ToList();
                var oosT = byEntry.Skip(oosStart).ToList();
                double isBps = isT.Count > 0 ? (double)isT.Average(t => t.NetBps) : 0.0;
                double oosBps = oosT.Count > 0 ? (double)oosT.Average(t => t.NetBps) : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-22} | IS: {1,7:F1}bps (n={2,4}) | OOS: {3,7:F1}bps (n={4,4})",
                    label, isBps, isT.Count, oosBps, oosT.Count));
            };
            runRowSplit("stop=150,thr=5 (current)", 150m, 5m);
            runRowSplit("stop=75,thr=5", 75m, 5m);
            runRowSplit("stop=150,thr=3", 150m, 3m);
            runRowSplit("stop=75,thr=3", 75m, 3m);

            // PROOF-BAR STAGE A: quarter-by-quarter stability + bootstrap confidence interval, for the
            // ROBUST single-axis candidate only (stop=75, threshold unchanged) -- the threshold=3 result's
            // gain comes from a ~30% trade-count increase this backtest cannot capacity-check, so it is
            // deliberately NOT put through the same "is this reliable" proof here; that would lend it
            // false credibility. Same six-point proof bar this file's own header requires for any NEW
            // edge, applied here to a proposed CHANGE to an existing live risk parameter.
            Log("");
            Log("-- proof-bar stage A: quarter-by-quarter stability (stop=75bps vs current 150bps) --");
            Action<string, decimal, decimal> runQuarters = (label, stopBps, thresholdBps) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var byQuarter = log.GroupBy(t =>
                {
                    var d = epoch.AddMilliseconds(t.EntryTimeMs);
                    return new { d.Year, Q = (d.Month - 1) / 3 + 1 };
                }).OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Q);
                int losingQuarters = 0, totalQuarters = 0;
                var sb2 = new System.Text.StringBuilder();
                foreach (var g in byQuarter)
                {
                    totalQuarters++;
                    double sumBps = (double)g.Sum(t => t.NetBps);
                    if (sumBps < 0) losingQuarters++;
                    sb2.Append(string.Format(CultureInfo.InvariantCulture, "{0}Q{1}:{2:F0}bps(n={3}) ", g.Key.Year, g.Key.Q, sumBps, g.Count()));
                }
                Log(string.Format(CultureInfo.InvariantCulture, "  {0} (losing {1}/{2} quarters):", label, losingQuarters, totalQuarters));
                Log("    " + sb2.ToString());
            };
            runQuarters("stop=150,thr=5 (current)", 150m, 5m);
            runQuarters("stop=75,thr=5", 75m, 5m);

            Log("");
            Log("-- proof-bar stage A: bootstrap confidence interval on mean bps/trade (2000 resamples) --");
            Action<string, decimal, decimal> runBootstrap = (label, stopBps, thresholdBps) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                var bps = log.Select(t => (double)t.NetBps).ToArray();
                int n = bps.Length;
                const int Iterations = 2000;
                var rng = new Random(20260731); // fixed seed -- reproducible, not cherry-picked per run
                var means = new double[Iterations];
                for (int it = 0; it < Iterations; it++)
                {
                    double sum = 0;
                    for (int j = 0; j < n; j++) sum += bps[rng.Next(n)];
                    means[it] = sum / n;
                }
                Array.Sort(means);
                double p5 = means[(int)(Iterations * 0.05)];
                double p50 = means[(int)(Iterations * 0.50)];
                double p95 = means[(int)(Iterations * 0.95)];
                int belowZero = means.Count(m => m <= 0.0);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-22} | n={1,4} | mean bps/trade: P5={2,7:F1}  P50={3,7:F1}  P95={4,7:F1} | P(mean<=0)={5:F2}%",
                    label, n, p5, p50, p95, 100.0 * belowZero / Iterations));
            };
            runBootstrap("stop=150,thr=5 (current)", 150m, 5m);
            runBootstrap("stop=75,thr=5", 75m, 5m);

            // PROOF-BAR STAGE A, point 6/6: confound check -- does the effect hold within EACH edge
            // separately, or is the pooled improvement entirely carried by whichever edge dominates trade
            // count (funding_harvest_crypto is ~90% of trades)? An aggregate-only win that is secretly a
            // loss for the smaller edge would be exactly the kind of confound this bar exists to catch.
            Log("");
            Log("-- proof-bar stage A, point 6/6: confound check (per-edge, not just pooled) --");
            Action<string, decimal, decimal> runPerEdge = (label, stopBps, thresholdBps) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                foreach (var g in log.GroupBy(t => t.EdgeName).OrderBy(g => g.Key))
                {
                    double avg = (double)g.Average(t => t.NetBps);
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0,-22} | {1,-30} n={2,4} | avg={3,7:F1}bps/trade", label, g.Key, g.Count(), avg));
                }
            };
            runPerEdge("stop=150,thr=5 (current)", 150m, 5m);
            runPerEdge("stop=75,thr=5", 75m, 5m);

            // THRESHOLD=3bps CAPACITY CHECK: its gain was flagged as throughput-driven (more trades, not
            // better trades) and therefore untested against capacity/liquidity limits. capacityDecay only
            // starts binding once equity exceeds edge_library.json's own configured aumSoftCapUsd -- at
            // TODAY's real account size (~$300) this is irrelevant either way (nowhere near the cap), the
            // question this answers is purely about the LONG-RUN compounding trajectory this backtest
            // simulates from $100k capital0, not a blocker for using threshold=3 right now.
            Log("");
            Log("-- threshold=3bps under capacity decay (long-run scaling check, not relevant at current account size) --");
            Action<string, decimal, decimal, bool> runRowCap = (label, stopBps, thresholdBps, capOn) =>
            {
                var l = buildLib(stopBps, thresholdBps);
                Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig cdCfg = null;
                if (capOn)
                    cdCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig
                    { Enabled = true, AumSoftCapUsd = l.CapacityDecay.AumSoftCapUsd, AumHardCapUsd = l.CapacityDecay.AumHardCapUsd, MinScaleFloor = l.CapacityDecay.MinScaleFloor, LiquidityRefDailyVolumeUsd = 0m };
                var log = new List<BtTradeRecord>();
                var m = SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, cdCfg, log, null, null, ExitStrategyKind.Timer, 0m, 0);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-28} | finalEq ${1,12:N0} | CAGR {2,7:F1}% | Sharpe {3,6:F2} | maxDD {4,5:F1}% | trades {5}",
                    label, m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, log.Count));
            };
            runRowCap("thr=5 (current), no cap", 150m, 5m, false);
            runRowCap("thr=5 (current), WITH cap", 150m, 5m, true);
            runRowCap("thr=3, no cap", 150m, 3m, false);
            runRowCap("thr=3, WITH cap", 150m, 3m, true);

            // Capacity check passed -- threshold=3 survives the concern it was flagged for. Put it through
            // the SAME full proof bar the stop-width change got, stacked on the NOW-LIVE 75bps stop
            // (stopBps=0m below means "leave whatever the loaded config already says", which is 75 post
            // deploy) -- this tests the actual next proposed state, not a stale 150bps combination.
            Log("");
            Log("-- threshold=3 full proof bar, stacked on the now-live 75bps stop --");
            runRowSplit("stop=<live>,thr=3", 0m, 3m);
            runQuarters("stop=<live>,thr=3", 0m, 3m);
            runBootstrap("stop=<live>,thr=3", 0m, 3m);
            runPerEdge("stop=<live>,thr=3", 0m, 3m);

            // ANTI-WHIPSAW COOLDOWN SWEEP (2026-08-01): real mainnet data found 89/146 stop-outs since
            // 07-29 were the SAME symbol re-entering and re-stopping within 6h of its own prior stop,
            // costing ~$9.94 of ~$16.91 total real stop damage in that window -- see edge-registry.md. A
            // blanket post-stop cooldown was tested and REJECTED 2026-07-21, but under the OLD 150bps
            // stop; stop/threshold have both moved since (now 75/3bps, both live). Re-testing under
            // TODAY's actual live config (buildLib(0m,0m) below = whatever edge_library.json says right
            // now) with the SAME six-point proof bar this file already applies to every other risk-
            // parameter change.
            Log("");
            Log("================= ANTI-WHIPSAW COOLDOWN SWEEP (stacked on live stop/threshold) =================");
            Log(string.Format("  {0,-22} | {1,10} | {2,7} | {3,7} | {4,7} | {5,6} | {6,8} | {7,8} | {8,9} | {9,9}",
                "scenario", "finalEq$", "CAGR%", "Sharpe", "maxDD%", "trades", "winRate", "avgBps", "stopAvgBps", "heAvgBps"));
            Log(string.Format("  {0}", new string('-', 118)));
            Action<string, long> runRowWhipsaw = (label, cooldownMs) =>
            {
                var l = buildLib(0m, 0m);
                var log = new List<BtTradeRecord>();
                var m = SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0, 400m, 25m, cooldownMs);
                int stops = log.Count(t => t.CloseReason == "stop");
                int holdExpiry = log.Count(t => t.CloseReason == "hold-expiry");
                double winRatePct = log.Count > 0 ? 100.0 * holdExpiry / log.Count : 0.0;
                double avgBps = log.Count > 0 ? (double)log.Average(t => t.NetBps) : 0.0;
                double stopAvgBps = stops > 0 ? log.Where(t => t.CloseReason == "stop").Average(t => (double)t.NetBps) : 0.0;
                double heAvgBps = holdExpiry > 0 ? log.Where(t => t.CloseReason == "hold-expiry").Average(t => (double)t.NetBps) : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-22} | {1,10:N0} | {2,7:F1} | {3,7:F2} | {4,7:F1} | {5,6} | {6,7:F1}% | {7,8:F1} | {8,9:F1} | {9,9:F1}",
                    label, m.FinalEquity, m.Cagr, m.Sharpe, m.MaxDDpct, log.Count, winRatePct, avgBps, stopAvgBps, heAvgBps));
            };
            const long HOUR = 3600000L;
            runRowWhipsaw("cooldown=0 (current)", 0L);
            runRowWhipsaw("cooldown=1h", 1L * HOUR);
            runRowWhipsaw("cooldown=3h", 3L * HOUR);
            runRowWhipsaw("cooldown=6h", 6L * HOUR);
            runRowWhipsaw("cooldown=12h", 12L * HOUR);
            runRowWhipsaw("cooldown=24h", 24L * HOUR);
            runRowWhipsaw("cooldown=48h", 48L * HOUR);

            Log("");
            Log("-- anti-whipsaw IS/OOS robustness check --");
            Action<string, long> runRowSplitWhipsaw = (label, cooldownMs) =>
            {
                var l = buildLib(0m, 0m);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0, 400m, 25m, cooldownMs);
                var byEntry = log.OrderBy(t => t.EntryTimeMs).ToList();
                int oosStart = (int)(byEntry.Count * 0.67);
                var isT = byEntry.Take(oosStart).ToList();
                var oosT = byEntry.Skip(oosStart).ToList();
                double isBps = isT.Count > 0 ? (double)isT.Average(t => t.NetBps) : 0.0;
                double oosBps = oosT.Count > 0 ? (double)oosT.Average(t => t.NetBps) : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-22} | IS: {1,7:F1}bps (n={2,4}) | OOS: {3,7:F1}bps (n={4,4})",
                    label, isBps, isT.Count, oosBps, oosT.Count));
            };

            Log("");
            Log("-- anti-whipsaw quarter-by-quarter stability --");
            Action<string, long> runQuartersWhipsaw = (label, cooldownMs) =>
            {
                var l = buildLib(0m, 0m);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0, 400m, 25m, cooldownMs);
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var byQuarter = log.GroupBy(t =>
                {
                    var d = epoch.AddMilliseconds(t.EntryTimeMs);
                    return new { d.Year, Q = (d.Month - 1) / 3 + 1 };
                }).OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Q);
                int losingQuarters = 0, totalQuarters = 0;
                var sb3 = new System.Text.StringBuilder();
                foreach (var g in byQuarter)
                {
                    totalQuarters++;
                    double sumBps = (double)g.Sum(t => t.NetBps);
                    if (sumBps < 0) losingQuarters++;
                    sb3.Append(string.Format(CultureInfo.InvariantCulture, "{0}Q{1}:{2:F0}bps(n={3}) ", g.Key.Year, g.Key.Q, sumBps, g.Count()));
                }
                Log(string.Format(CultureInfo.InvariantCulture, "  {0} (losing {1}/{2} quarters):", label, losingQuarters, totalQuarters));
                Log("    " + sb3.ToString());
            };

            Log("");
            Log("-- anti-whipsaw bootstrap confidence interval (2000 resamples) --");
            Action<string, long> runBootstrapWhipsaw = (label, cooldownMs) =>
            {
                var l = buildLib(0m, 0m);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0, 400m, 25m, cooldownMs);
                var bps = log.Select(t => (double)t.NetBps).ToArray();
                int n = bps.Length;
                const int Iterations = 2000;
                var rng = new Random(20260801);
                var means = new double[Iterations];
                for (int it = 0; it < Iterations; it++)
                {
                    double sum = 0;
                    for (int j = 0; j < n; j++) sum += bps[rng.Next(n)];
                    means[it] = sum / n;
                }
                Array.Sort(means);
                double p5 = means[(int)(Iterations * 0.05)];
                double p50 = means[(int)(Iterations * 0.50)];
                double p95 = means[(int)(Iterations * 0.95)];
                int belowZero = means.Count(m => m <= 0.0);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-22} | n={1,4} | mean bps/trade: P5={2,7:F1}  P50={3,7:F1}  P95={4,7:F1} | P(mean<=0)={5:F2}%",
                    label, n, p5, p50, p95, 100.0 * belowZero / Iterations));
            };

            Log("");
            Log("-- anti-whipsaw confound check (per-edge) --");
            Action<string, long> runPerEdgeWhipsaw = (label, cooldownMs) =>
            {
                var l = buildLib(0m, 0m);
                var log = new List<BtTradeRecord>();
                SimulateEdgeLib(fund, timeline, l, overallMaxConcurrent, H8, 100000m, costBps, 70m, 10m,
                    null, null, log, null, null, ExitStrategyKind.Timer, 0m, 0, 400m, 25m, cooldownMs);
                foreach (var g in log.GroupBy(t => t.EdgeName).OrderBy(g => g.Key))
                {
                    double avg = (double)g.Average(t => t.NetBps);
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0,-22} | {1,-30} n={2,4} | avg={3,7:F1}bps/trade", label, g.Key, g.Count(), avg));
                }
            };

            // Full proof bar on cooldown=0 (baseline) and cooldown=6h (the window matching the real live
            // pattern this sweep exists to test) -- if 6h isn't the eventual sweep winner above, re-run
            // this pair manually against whichever window does win before adopting it live.
            runRowSplitWhipsaw("cooldown=0 (current)", 0L);
            runRowSplitWhipsaw("cooldown=6h", 6L * HOUR);
            runQuartersWhipsaw("cooldown=0 (current)", 0L);
            runQuartersWhipsaw("cooldown=6h", 6L * HOUR);
            runBootstrapWhipsaw("cooldown=0 (current)", 0L);
            runBootstrapWhipsaw("cooldown=6h", 6L * HOUR);
            runPerEdgeWhipsaw("cooldown=0 (current)", 0L);
            runPerEdgeWhipsaw("cooldown=6h", 6L * HOUR);

            Log("=======================================================================================================");
            Log("winRate = hold-expiry fraction of closed trades (the actual 'wins' this edge is built around).");
            Log("avgBps = mean net bps/trade across ALL close reasons; stopAvgBps/heAvgBps break that down by reason.");
            Log("A row with higher winRate but lower finalEq/Sharpe than the current baseline means the wider stop is");
            Log("buying more 'wins' at a cost that outweighs them -- the honest answer, not the wished-for one.");
        }

        // edgelib-backtest-trades [capitalUsd=100000] [costBps=11]
        // READ-ONLY diagnostic: runs the SAME config-driven engine as edgelib-backtest, but at the
        // engine's actual LIVE-configured gross-exposure cap (edge_library.json risk.maxGrossExposurePct
        // -- the setting edgelib-paper-track itself uses via lib.Risk), and dumps the full per-trade net
        // bps distribution to CSV plus a console summary. Exists to give a statistical comparison against
        // the isolated paper track (storage/paper_edgelib/ledger.json) something real to bootstrap-resample
        // against, instead of a fresh hand-rolled replica -- see repository guidelines "Honest-measurement discipline".
        // Writes only to storage/edgelib_backtest_trades/ (a new, dedicated, non-live directory); never
        // touches storage/paper_edgelib/ or any other runtime/live state. No behavior change to any other
        // command -- SimulateEdgeLib's new tradeLog parameter defaults to null everywhere else.
        private static void RunEdgeLibBacktestTradesCommand(string[] args)
        {
            decimal capital0 = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            decimal costBps = args.Length > 2 ? decimal.Parse(args[2], CultureInfo.InvariantCulture) : 11m;

            string cfgPath = @"C:\APEX\product\configuration\defaults\edge_library.json";
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfgPath);
            var fundingEdges = lib.Edges.Where(e => e.Enabled && string.Equals(e.Type, "FundingHarvest", StringComparison.OrdinalIgnoreCase)).ToList();
            if (fundingEdges.Count == 0) { Log("No enabled FundingHarvest edge in config."); return; }
            long H8 = 8L * 3600L * 1000L;
            int overallMaxConcurrent = lib.Risk != null && lib.Risk.MaxConcurrent > 0 ? lib.Risk.MaxConcurrent : fundingEdges.Sum(e => e.MaxConcurrent);
            int minHistoryRows = fundingEdges.Min(e => e.HoldIntervals) + 2;
            decimal liveGrossCapPct = lib.Risk != null && lib.Risk.MaxGrossExposurePct > 0 ? lib.Risk.MaxGrossExposurePct : 70m;
            decimal perNamePct = lib.Risk != null && lib.Risk.MaxSingleNotionalPct > 0 ? lib.Risk.MaxSingleNotionalPct : 10m;

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var fund = new Dictionary<string, Dictionary<long, decimal[]>>(StringComparer.OrdinalIgnoreCase);
            var allTimes = new SortedSet<long>();
            foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
            {
                string sym = System.IO.Path.GetFileNameWithoutExtension(f);
                var rows = client.GetFundingHistoryFromCache(sym);
                if (rows == null || rows.Count < minHistoryRows) continue;
                var m = new Dictionary<long, decimal[]>();
                // Real Binance funding-print timestamps are not always an exact multiple of H8 from
                // epoch (observed jitter of a few ms in storage/funding_cache/*.csv). SimulateEdgeLib's
                // stop/exit checks look up entries by exact-ms key (entryT + k*H8 / o.ExitTimeMs), so an
                // un-snapped raw timestamp silently misses the dictionary and falls back to "no price
                // move" (see SimulateEdgeLib's exitPx fallback to o.EntryPrice) -- discovered 2026-07-17
                // investigating the tail-concentration data-quality question: 45.7% of trades had this
                // exit-lookup miss. Snap onto the H8 grid here (tiny, sub-second-to-few-ms real jitter)
                // so every lookup by construction lands on the same key the entry/exit arithmetic uses.
                // The 5-minute guard rejects any row whose raw timestamp is not simple grid jitter.
                foreach (var p in rows)
                {
                    long snapped = (long)Math.Round(p.FundingTimeMs / (double)H8) * H8;
                    if (Math.Abs(p.FundingTimeMs - snapped) > 5 * 60 * 1000L) continue;
                    m[snapped] = new[] { p.FundingRate, p.MarkPrice };
                    allTimes.Add(snapped);
                }
                fund[sym] = m;
            }
            var timeline = allTimes.ToList();
            if (timeline.Count == 0) { Log("No funding history found. Run backfill-funding first."); return; }

            // Real per-symbol liquidity TIME SERIES (trailing average daily USD volume from kline_cache
            // 1d bars, one value per day, computed only from that day and days strictly before it) for
            // the SymbolLiquidityCap feature -- see EdgeLibrary.LoadSymbolLiquidityUsdSeries and repository guidelines
            // "Data-quality investigation resolved (2026-07-17)". A single "current" ADV snapshot applied
            // uniformly across this 2yr backtest was tried first and rejected as a lookahead bug: e.g.
            // RAVEUSDT's ADV measured today (~$32M/day) is inflated by the very +50-220% pump this cap
            // exists to constrain, and would have retroactively "legitimized" oversized notionals on
            // trades entered a year earlier when the coin was still genuinely illiquid. SimulateEdgeLib
            // looks up each candidate's ADV AS OF each tick's own timestamp, never a later value.
            var symbolLiquiditySeries = Apex.Domains.DecisionKernel.EdgeLibrary.LoadSymbolLiquidityUsdSeries(
                @"C:\APEX\storage\kline_cache", fund.Keys, lib.SymbolLiquidityCap.AdvLookbackDays);

            var tradeLog = new List<BtTradeRecord>();
            var mm = SimulateEdgeLib(fund, timeline, lib, overallMaxConcurrent, H8, capital0, costBps, liveGrossCapPct, perNamePct,
                null, null, tradeLog, lib.SymbolLiquidityCap, symbolLiquiditySeries);

            string dir = @"C:\APEX\storage\edgelib_backtest_trades";
            try { if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir); } catch { }
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string file = System.IO.Path.Combine(dir, "trades_" + stamp + ".csv");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("symbol,side,edgeName,entryTimeMs,exitTimeMs,notionalUsd,netBps,closeReason");
            foreach (var tr in tradeLog)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6},{7}",
                    tr.Symbol, tr.Side, tr.EdgeName, tr.EntryTimeMs, tr.ExitTimeMs, tr.NotionalUsd, tr.NetBps, tr.CloseReason));
            try { System.IO.File.WriteAllText(file, sb.ToString()); } catch { }

            Log("============ EDGELIB BACKTEST TRADES (per-trade net bps, read-only) ============");
            Log(string.Format(CultureInfo.InvariantCulture, "engine gross cap (live config): {0}%  cost={1}bps  capital ${2:N0}",
                liveGrossCapPct, costBps, capital0));
            Log(string.Format(CultureInfo.InvariantCulture,
                "symbol liquidity cap: {0}  (maxAdvFractionPct={1}%, advLookbackDays={2}, real time-varying ADV series for {3}/{4} symbols in this run's universe, no-lookahead lookup per trade entry)",
                lib.SymbolLiquidityCap.Enabled ? "enabled" : "disabled", lib.SymbolLiquidityCap.MaxAdvFractionPct,
                lib.SymbolLiquidityCap.AdvLookbackDays, symbolLiquiditySeries.Count, fund.Keys.Count));
            Log(string.Format(CultureInfo.InvariantCulture, "aggregate check: finalEq ${0:N0}  CAGR {1:F1}%  Sharpe {2:F2}  maxDD {3:F1}%",
                mm.FinalEquity, mm.Cagr, mm.Sharpe, mm.MaxDDpct));
            Log(string.Format(CultureInfo.InvariantCulture, "total trades: {0}", tradeLog.Count));

            Action<string, List<BtTradeRecord>> summarize = (label, list) =>
            {
                if (list.Count == 0) { Log(string.Format("  {0}: 0 trades", label)); return; }
                var bps = list.Select(t => (double)t.NetBps).OrderBy(x => x).ToList();
                double mean = bps.Average();
                double median = bps.Count % 2 == 1 ? bps[bps.Count / 2] : (bps[bps.Count / 2 - 1] + bps[bps.Count / 2]) / 2.0;
                double sd = bps.Count > 1 ? Math.Sqrt(bps.Sum(x => (x - mean) * (x - mean)) / (bps.Count - 1)) : 0.0;
                int wins = list.Count(t => t.NetBps > 0m);
                double winRate = list.Count > 0 ? wins * 100.0 / list.Count : 0.0;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "  {0}: n={1}  mean={2:F1}bps  median={3:F1}bps  sd={4:F1}bps  winRate={5:F1}%  worst={6:F1}bps  best={7:F1}bps",
                    label, list.Count, mean, median, sd, winRate, bps[0], bps[bps.Count - 1]));
            };
            summarize("ALL", tradeLog);
            foreach (var grp in tradeLog.GroupBy(t => t.EdgeName ?? "unknown"))
                summarize(grp.Key, grp.ToList());
            Log("trades CSV -> " + file);
            Log("==================================================================================");
        }

        // edgelib-paper [capitalUsd=100000]
        // ONE-SHOT hypothetical snapshot: "if I had $capitalUsd starting completely fresh right now, what
        // would the edge open?" -- does NOT read any existing paper-ledger state (no held-symbol
        // exclusion, no headroom accounting), by design; it is a clean signal-only view, distinct from
        // `edgelib-paper-track` (stateful, accumulates real ledger + equity curve, excludes held symbols)
        // and `edgelib-executor-dryrun` (current-state-aware: excludes held, respects headroom, shows
        // exits too). Use paper-track/dryrun for anything that should reflect actual open positions.
        // Places NO orders and never touches the live FastLoopOrchestrator.
        private static void RunEdgeLibPaperCommand(string[] args)
        {
            decimal capital = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
            if (!lib.Edges.Any(e => e.Enabled)) { Log("No enabled edges in edge_library.json."); return; }

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var fundingAll = client.GetAllFundingRates();
            if (fundingAll.Count == 0) { Log("Could not fetch live funding (read-only). Aborting paper snapshot."); return; }

            // VALIDATED-UNIVERSE GATE: the edge was proven only on the ~82 established, liquid symbols in
            // funding_cache. The live universe (~800 symbols) includes brand-new/exotic/illiquid listings
            // whose extreme funding reflects genuine risk (no liquidity, delisting), NOT a harvestable
            // premium. Trading only the validated universe is the honest, safe restriction until the edge
            // is re-proven on a wider set with a real liquidity filter.
            // Require enough funding history to be "validated" — a symbol listed only weeks ago has not
            // been through the walk-forward and could be an illiquid/exotic new listing. 90-day floor.
            const long MIN_HISTORY_MS = 90L * 86400000L;
            var validated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
                {
                    string sym = System.IO.Path.GetFileNameWithoutExtension(f);
                    var h = client.GetFundingHistoryFromCache(sym);
                    if (h != null && h.Count >= 30 && (h[h.Count - 1].FundingTimeMs - h[0].FundingTimeMs) >= MIN_HISTORY_MS)
                        validated.Add(sym);
                }
            }
            catch { }
            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in fundingAll) if (validated.Contains(kv.Key)) funding[kv.Key] = kv.Value;
            Log(string.Format("Universe: {0} live symbols -> {1} in validated universe (funding_cache).", fundingAll.Count, funding.Count));
            if (funding.Count == 0) { Log("No live symbols intersect the validated universe. Aborting."); return; }

            var velocityRatesSnap = client.GetFundingVelocity(funding);
            var decisions = lib.Route(funding, null, velocityRatesSnap);
            var riskCfg = lib.Risk; // config-driven portfolio caps (edge_library.json "risk" block)
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capital, riskCfg);

            string dir = @"C:\APEX\storage\paper_edgelib";
            try { if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir); } catch { }
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string file = System.IO.Path.Combine(dir, "snapshot_" + stamp + ".json");

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",");
            sb.AppendLine("  \"mode\": \"PAPER_READONLY_NO_ORDERS\",");
            sb.AppendLine("  \"capitalUsd\": " + capital.ToString(CultureInfo.InvariantCulture) + ",");
            sb.AppendLine("  \"symbolsScanned\": " + funding.Count + ",");
            sb.AppendLine("  \"positions\": [");
            decimal gross = 0m, atRisk = 0m;
            for (int i = 0; i < sized.Count; i++)
            {
                var p = sized[i]; gross += p.NotionalUsd; atRisk += p.CapitalAtRiskUsd;
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    {{ \"symbol\": \"{0}\", \"side\": \"{1}\", \"notionalUsd\": {2:F2}, \"capitalAtRiskUsd\": {3:F2}, \"holdIntervals\": {4}, \"stopBps\": {5} }}{6}",
                    p.Symbol, p.Side, p.NotionalUsd, p.CapitalAtRiskUsd, p.HoldIntervals, p.CatastropheStopBps, i < sized.Count - 1 ? "," : ""));
            }
            sb.AppendLine("  ],");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  \"grossExposureUsd\": {0:F2}, \"grossExposurePct\": {1:F1}, \"totalCapitalAtRiskUsd\": {2:F2}, \"totalCapitalAtRiskPct\": {3:F2}",
                gross, capital > 0 ? gross / capital * 100m : 0m, atRisk, capital > 0 ? atRisk / capital * 100m : 0m));
            sb.AppendLine("}");
            try { System.IO.File.WriteAllText(file, sb.ToString()); } catch { }

            Log("================= EDGELIB PAPER (read-only, no orders) =================");
            Log(string.Format(CultureInfo.InvariantCulture, "scanned {0} symbols  |  edge wants {1} positions  |  gross {2:F1}% of capital  |  at-risk {3:F2}%",
                funding.Count, sized.Count, capital > 0 ? gross / capital * 100m : 0m, capital > 0 ? atRisk / capital * 100m : 0m));
            foreach (var p in sized.Take(12))
                Log(string.Format(CultureInfo.InvariantCulture, "   {0,-14} {1,-5} ${2,10:N0}  (risk ${3:N0})", p.Symbol, p.Side, p.NotionalUsd, p.CapitalAtRiskUsd));
            if (sized.Count > 12) Log("   ... and " + (sized.Count - 12) + " more");
            Log("snapshot -> " + file);
            Log("=======================================================================");
        }

        // edgelib-paper-track [capitalUsd=100000]
        // Stateful PAPER ledger: on each run, marks open paper positions to live mark price, closes any
        // that hit the catastrophe stop or reached hold-expiry (realizing paper PnL), then opens new
        // positions from the config engine. Persists a running paper equity to
        // storage/paper_edgelib/ledger.json. NO real orders, no exchange side effects, never touches the
        // live FastLoopOrchestrator. Run it periodically (e.g. every 8h) to accumulate a real paper track.
        private static void RunEdgeLibPaperTrackCommand(string[] args)
        {
            decimal capital0 = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            string dir = @"C:\APEX\storage\paper_edgelib";
            try { if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir); } catch { }
            string ledgerPath = System.IO.Path.Combine(dir, "ledger.json");

            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
            var edge = lib.Edges.FirstOrDefault(e => e.Enabled && string.Equals(e.Type, "FundingHarvest", StringComparison.OrdinalIgnoreCase));
            if (edge == null) { Log("No enabled FundingHarvest edge."); return; }

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var funding = client.GetAllFundingRates();
            var marks = client.GetAllMarkPrices();
            if (funding.Count == 0 || marks.Count == 0) { Log("Could not fetch live funding/marks (read-only). Aborting."); return; }

            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            var st = Apex.Domains.DecisionKernel.EdgeLedger.Load(ledgerPath, capital0);

            // 1. Accrue REAL carry for every open position from the funding rate observed THIS tick (not
            // an extrapolation of the entry-time rate -- funding commonly reverts after the spike that
            // triggered entry, so extrapolating would overstate PnL). Then close matured/stopped ones.
            int closedNow = 0; decimal realizedNow = 0m;
            for (int i = st.Open.Count - 1; i >= 0; i--)
            {
                var p = st.Open[i];
                decimal currentRate;
                bool hasCurrentRate = funding.TryGetValue(p.Symbol, out currentRate);
                if (hasCurrentRate)
                    Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, currentRate, now);
                decimal px; if (!marks.TryGetValue(p.Symbol, out px) || px <= 0m) continue;
                Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(p, px);
                bool stopped, trailingExit;
                if (Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(p, px, now, out stopped, out trailingExit))
                {
                    decimal pnl = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsd(p, px, now, 11m, stopped);
                    st.Realized += pnl; realizedNow += pnl; st.ClosedCount++; closedNow++;
                    // Additive per-trade audit log (does not alter Realized/ClosedCount above or
                    // ledger.json's schema) -- see EdgeLedger.ClosedTrade / AppendClosedTrade.
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, new Apex.Domains.DecisionKernel.ClosedTrade
                    {
                        Symbol = p.Symbol, Side = p.Side, EntryMs = p.EntryMs, EntryPrice = p.EntryPrice, EntryRate = p.EntryRate,
                        ExitMs = now, ExitPrice = px, ExitRate = hasCurrentRate ? currentRate : (decimal?)null,
                        Notional = p.Notional, RealizedPnl = pnl, CloseReason = stopped ? "stop" : (trailingExit ? "trailing-mfe" : "hold-expiry"),
                        HoldActualSec = (double)(now - p.EntryMs) / 1000.0,
                        MaxAdverseBps = p.MaxAdverseBps, MaxFavorableBps = p.MaxFavorableBps
                    });
                    st.Open.RemoveAt(i);
                }
            }

            // 2. Validated universe (>=90d history), then Route + Size on current paper equity.
            const long MIN_HISTORY_MS = 90L * 86400000L;
            var validated = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in System.IO.Directory.GetFiles(dir.Replace("paper_edgelib", "funding_cache"), "*.csv"))
                {
                    string sym = System.IO.Path.GetFileNameWithoutExtension(f);
                    if (!funding.ContainsKey(sym)) continue;
                    var h = client.GetFundingHistoryFromCache(sym);
                    if (h != null && h.Count >= 30 && (h[h.Count - 1].FundingTimeMs - h[0].FundingTimeMs) >= MIN_HISTORY_MS)
                        validated[sym] = funding[sym];
                }
            }
            catch { }

            decimal equity = st.Equity(marks, now);

            // Portfolio circuit breaker (plan v7 section 1.1 #1): halts NEW entries only when cumulative
            // drawdown from the equity high-water mark breaches the configured cap. Exits above (closing
            // stopped/expired positions) are NEVER gated by this. Same read-only high-water-mark-from-
            // equity-curve pattern as RunEdgeLibExecutorDryRunCommand -- added 2026-07-18: this command
            // (the only one that persists the real, accumulating funding-harvest ledger) was silently
            // never calling this at all, despite edge_library.json's circuitBreaker.enabled=true.
            // circuit_breaker_state.json below is scoped to THIS funding-harvest portfolio specifically
            // (shared only with the dry-run/risk-monitor diagnostics for the SAME portfolio) --
            // FastLoopOrchestrator.MultiEdgePoolRuntime.cs's live mainnet_paper track uses its own
            // separate state file (circuit_breaker_state_live_edgelib.json), since it is a structurally
            // independent, separately-capitalized portfolio and sharing one file would let either
            // portfolio's drawdown spuriously halt the other's unrelated entries.
            decimal cbHwm = equity;
            string equityCurvePathForCb = System.IO.Path.Combine(dir, "equity_curve.csv");
            if (System.IO.File.Exists(equityCurvePathForCb))
            {
                foreach (var lineCb in System.IO.File.ReadAllLines(equityCurvePathForCb).Skip(1))
                {
                    var partsCb = lineCb.Split(',');
                    decimal eqv;
                    if (partsCb.Length > 1 && decimal.TryParse(partsCb[1], NumberStyles.Any, CultureInfo.InvariantCulture, out eqv))
                        cbHwm = Math.Max(cbHwm, eqv);
                }
            }
            const string CircuitBreakerStatePath = @"C:\APEX\storage\risk_monitor\circuit_breaker_state.json";
            var cbResult = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(CircuitBreakerStatePath, equity, cbHwm, lib.CircuitBreaker);
            if (cbResult.Halted)
                Log(string.Format(CultureInfo.InvariantCulture, "CIRCUIT BREAKER TRIPPED -- new entries halted (equity=${0:N2} hwm=${1:N2} drawdown={2:F2}% cap={3}%)",
                    equity, cbResult.HighWaterMark, cbResult.DrawdownPct, lib.CircuitBreaker.MaxDrawdownPct));

            var held = new HashSet<string>(st.Open.Select(o => o.Symbol));
            var velocityRatesTrack = client.GetFundingVelocity(validated);
            var decisions = cbResult.Halted
                ? new List<Apex.Domains.DecisionKernel.EdgeDecision>()
                : lib.Route(validated, null, velocityRatesTrack).Where(dz => !held.Contains(dz.Symbol)).ToList();
            var riskCfg = lib.Risk; // config-driven portfolio caps (edge_library.json "risk" block)

            // Capacity-decay-aware sizing + per-symbol liquidity cap (plan v7 section 1.1 #3, and the
            // 2026-07-17 capacity-blindness fix) -- added 2026-07-18 alongside the circuit breaker above,
            // same reason: this command never wired these through despite both being enabled in config.
            var liquidityUsdForPaperTrack = Apex.Domains.DecisionKernel.EdgeLibrary.LoadSymbolLiquidityUsd(
                @"C:\APEX\storage\kline_cache", decisions.Select(d => d.Symbol), lib.SymbolLiquidityCap.AdvLookbackDays);
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, equity, riskCfg, lib.CapacityDecay, liquidityUsdForPaperTrack, lib.SymbolLiquidityCap);
            decimal openNotional = st.Open.Sum(o => o.Notional);
            int openedNow = 0;
            foreach (var sp in sized)
            {
                if (riskCfg.MaxConcurrent > 0 && st.Open.Count >= riskCfg.MaxConcurrent) break;
                if (openNotional + sp.NotionalUsd > equity * riskCfg.MaxGrossExposurePct / 100m) continue;
                decimal px; if (!marks.TryGetValue(sp.Symbol, out px) || px <= 0m) continue;
                decimal rate; validated.TryGetValue(sp.Symbol, out rate);
                st.Open.Add(new Apex.Domains.DecisionKernel.EdgePosition
                {
                    Symbol = sp.Symbol, Side = sp.Side, EntryMs = now, EntryPrice = px, EntryRate = rate,
                    Notional = sp.NotionalUsd, StopBps = sp.CatastropheStopBps, HoldIntervals = sp.HoldIntervals,
                    TrailingMfeTriggerBps = sp.TrailingMfeTriggerBps, TrailingMfeGivebackPct = sp.TrailingMfeGivebackPct
                });
                openNotional += sp.NotionalUsd; openedNow++;
            }

            st.LastUpdateMs = now;
            Apex.Domains.DecisionKernel.EdgeLedger.Save(ledgerPath, st);

            decimal eqNow = st.Equity(marks, now);

            // Append an equity-curve row so periodic runs accumulate a plottable paper time series.
            try
            {
                string curve = System.IO.Path.Combine(dir, "equity_curve.csv");
                if (!System.IO.File.Exists(curve))
                    System.IO.File.AppendAllText(curve, "utcIso,equity,realized,openPositions,unrealized\n");
                decimal unreal = eqNow - st.Capital0 - st.Realized;
                System.IO.File.AppendAllText(curve, string.Format(CultureInfo.InvariantCulture,
                    "{0},{1:F2},{2:F2},{3},{4:F2}\n", DateTime.UtcNow.ToString("o"), eqNow, st.Realized, st.Open.Count, unreal));
            }
            catch { }

            double retPct = capital0 > 0 ? (double)((eqNow - st.Capital0) / st.Capital0) * 100.0 : 0.0;
            Log("================= EDGELIB PAPER TRACK (stateful, read-only, no orders) =================");
            Log(string.Format(CultureInfo.InvariantCulture, "circuit breaker: {0}  (equity=${1:N2} hwm=${2:N2} drawdown={3:F2}% cap={4}%)",
                !lib.CircuitBreaker.Enabled ? "disabled" : (cbResult.Halted ? "TRIPPED -- NEW ENTRIES HALTED" : "armed, OK"),
                equity, cbResult.HighWaterMark, cbResult.DrawdownPct, lib.CircuitBreaker.MaxDrawdownPct));
            Log(string.Format(CultureInfo.InvariantCulture, "capacity decay: {0}  |  symbol liquidity cap: {1}  (maxAdvFractionPct={2}%)",
                !lib.CapacityDecay.Enabled ? "disabled" : "enabled", !lib.SymbolLiquidityCap.Enabled ? "disabled" : "enabled", lib.SymbolLiquidityCap.MaxAdvFractionPct));
            Log(string.Format(CultureInfo.InvariantCulture, "this tick: closed {0} (realized ${1:N2})  opened {2}  |  open now {3}", closedNow, realizedNow, openedNow, st.Open.Count));
            Log(string.Format(CultureInfo.InvariantCulture, "cumulative: realized ${0:N2}  closedTotal {1}  |  paper equity ${2:N2}  ({3:+0.0;-0.0}% vs start)", st.Realized, st.ClosedCount, eqNow, retPct));
            Log("ledger -> " + ledgerPath);
            Log("=======================================================================================");
        }

        // edgelib-executor-dryrun [capitalUsd=100000]
        // DRY RUN. Runs the full pipeline (funding -> Route -> SizePortfolio -> ORDER INTENTS with
        // lot-step rounding + min-notional validation) and LOGS the exact orders a real executor would
        // submit — but submits NOTHING. This is the cutover foundation: it proves the decision->order
        // layer end-to-end with zero risk of a real order. Placing real orders is a separate, staged,
        // operator-authorized step (testnet -> dry-run -> micro mainnet).
        private static void RunEdgeLibExecutorDryRunCommand(string[] args)
        {
            decimal capital = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
            if (!lib.Edges.Any(e => e.Enabled)) { Log("No enabled edges."); return; }

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            var fundingAll = client.GetAllFundingRates();
            var marks = client.GetAllMarkPrices();
            if (fundingAll.Count == 0 || marks.Count == 0) { Log("Could not fetch live funding/marks. Aborting."); return; }

            // Validated universe (>=90d history), same gate as the paper runner.
            const long MIN_HISTORY_MS = 90L * 86400000L;
            var funding = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in System.IO.Directory.GetFiles(@"C:\APEX\storage\funding_cache", "*.csv"))
                {
                    string sym = System.IO.Path.GetFileNameWithoutExtension(f);
                    if (!fundingAll.ContainsKey(sym)) continue;
                    var h = client.GetFundingHistoryFromCache(sym);
                    if (h != null && h.Count >= 30 && (h[h.Count - 1].FundingTimeMs - h[0].FundingTimeMs) >= MIN_HISTORY_MS)
                        funding[sym] = fundingAll[sym];
                }
            }
            catch { }

            // Read the LIVE paper ledger first: a real executor must know what's already open before
            // deciding what's new. Two real bugs this fixes vs. a naive re-route: (1) without excluding
            // already-held symbols, the entry section below would propose OPENING A SECOND position on a
            // symbol you already hold -- verified live: all 7 "WOULD SUBMIT" symbols in an earlier run
            // were already open in the ledger. (2) sizing must respect the gross-exposure headroom
            // actually remaining, not size fresh against the full input capital as if nothing were open.
            string paperLedgerPath = @"C:\APEX\storage\paper_edgelib\ledger.json";
            var paperSt = Apex.Domains.DecisionKernel.EdgeLedger.Load(paperLedgerPath, 0m);
            long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            var heldSymbols = new HashSet<string>(paperSt.Open.Select(o => o.Symbol), StringComparer.OrdinalIgnoreCase);
            decimal alreadyOpenNotional = paperSt.Open.Sum(o => o.Notional);

            // Portfolio circuit breaker (plan v7 section 1.1 #1): halts NEW entries only when cumulative
            // drawdown from the equity high-water mark breaches the configured cap. Exits below (closing
            // stopped/expired positions) are NEVER gated by this -- force-closing on a breach is a
            // separate, riskier operator decision this feature deliberately does not make automatically.
            // High-water mark is read-only from the paper equity curve (same safe read pattern as the
            // rest of this command); default config has the breaker disabled (informational OK message).
            decimal cbEquity = paperSt.Equity(marks, nowMs);
            decimal cbHwm = cbEquity;
            string equityCurvePath = @"C:\APEX\storage\paper_edgelib\equity_curve.csv";
            if (System.IO.File.Exists(equityCurvePath))
            {
                foreach (var line in System.IO.File.ReadAllLines(equityCurvePath).Skip(1))
                {
                    var parts = line.Split(',');
                    decimal eqv;
                    if (parts.Length > 1 && decimal.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out eqv))
                        cbHwm = Math.Max(cbHwm, eqv);
                }
            }
            const string CircuitBreakerStatePath = @"C:\APEX\storage\risk_monitor\circuit_breaker_state.json";
            var cbResult = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(CircuitBreakerStatePath, cbEquity, cbHwm, lib.CircuitBreaker);

            var velocityRatesDryRun = client.GetFundingVelocity(funding);
            var decisions = cbResult.Halted
                ? new List<Apex.Domains.DecisionKernel.EdgeDecision>()
                : lib.Route(funding, null, velocityRatesDryRun).Where(d => !heldSymbols.Contains(d.Symbol)).ToList();

            // Capacity-decay-aware sizing (plan v7 section 1.1 #3): AUM = this run's capital, same value
            // already used for the gross-cap math below. Liquidity proxy loaded once, read-only, over
            // just the candidate symbols (cheap: at most a few dozen files, not the whole cache).
            var liquidityUsd = Apex.Domains.DecisionKernel.EdgeLibrary.LoadSymbolLiquidityUsd(
                @"C:\APEX\storage\kline_cache", decisions.Select(d => d.Symbol), lib.SymbolLiquidityCap.AdvLookbackDays);
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capital, lib.Risk, lib.CapacityDecay, liquidityUsd, lib.SymbolLiquidityCap);
            decimal grossCapUsd = capital * lib.Risk.MaxGrossExposurePct / 100m;
            decimal headroomUsd = Math.Max(0m, grossCapUsd - alreadyOpenNotional);

            Log("============ EDGELIB EXECUTOR — DRY RUN (no orders submitted) ============");
            Log(string.Format(CultureInfo.InvariantCulture, "circuit breaker: {0}  (equity=${1:N2} hwm=${2:N2} drawdown={3:F2}% cap={4}% enabled={5})",
                !lib.CircuitBreaker.Enabled ? "disabled" : (cbResult.Halted ? "TRIPPED -- NEW ENTRIES HALTED (exits below unaffected; sticky, delete " + CircuitBreakerStatePath + " to reset)" : "armed, OK"),
                cbEquity, cbResult.HighWaterMark, cbResult.DrawdownPct, lib.CircuitBreaker.MaxDrawdownPct, lib.CircuitBreaker.Enabled));
            Log(string.Format(CultureInfo.InvariantCulture, "capacity decay: {0}  (AUM=${1:N0} vs soft cap ${2:N0} / hard cap ${3:N0}, floor={4})",
                !lib.CapacityDecay.Enabled ? "disabled" : "enabled",
                capital, lib.CapacityDecay.AumSoftCapUsd, lib.CapacityDecay.AumHardCapUsd, lib.CapacityDecay.MinScaleFloor));
            Log(string.Format(CultureInfo.InvariantCulture, "symbol liquidity cap: {0}  (maxAdvFractionPct={1}%, advLookbackDays={2}, real ADV data for {3}/{4} candidate symbols)",
                !lib.SymbolLiquidityCap.Enabled ? "disabled" : "enabled",
                lib.SymbolLiquidityCap.MaxAdvFractionPct, lib.SymbolLiquidityCap.AdvLookbackDays, liquidityUsd.Count, decisions.Select(d => d.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count()));
            if (heldSymbols.Count > 0)
                Log(string.Format(CultureInfo.InvariantCulture, "{0} symbol(s) already open in the paper ledger (${1:N0} committed) -- excluded from new entries; gross-cap headroom remaining: ${2:N0}",
                    heldSymbols.Count, alreadyOpenNotional, headroomUsd));
            int exitValid = 0, exitRejected = 0; decimal grossExitIntent = 0m;
            if (paperSt.Open.Count > 0)
            {
                Log(string.Format(CultureInfo.InvariantCulture, "checking {0} open paper position(s) for exit...", paperSt.Open.Count));
                foreach (var p in paperSt.Open)
                {
                    decimal mark; if (!marks.TryGetValue(p.Symbol, out mark) || mark <= 0m) continue;
                    Apex.Domains.DecisionKernel.EdgeLedger.UpdateMfe(p, mark);
                    bool stopped, trailingExit;
                    if (!Apex.Domains.DecisionKernel.EdgeLedger.ShouldClose(p, mark, nowMs, out stopped, out trailingExit)) continue;
                    decimal qty = p.EntryPrice > 0m ? p.Notional / p.EntryPrice : 0m;
                    var ex = Apex.Domains.DecisionKernel.ExecutionIntent.BuildExit(p.Symbol, p.Side, qty, mark);
                    if (ex.Valid)
                    {
                        exitValid++; grossExitIntent += ex.EstNotionalUsd;
                        Log(string.Format(CultureInfo.InvariantCulture, "   WOULD CLOSE:  {0,-14} {1,-4} {2,-6} qty={3} @~{4}  (~${5:N0})  reason={6}",
                            ex.Symbol, ex.Side, ex.OrderType, ex.Qty, ex.RefPrice, ex.EstNotionalUsd, stopped ? "catastrophe-stop" : (trailingExit ? "trailing-mfe" : "hold-expiry")));
                    }
                    else { exitRejected++; }
                }
                Log(string.Format(CultureInfo.InvariantCulture, "exit intents: {0} valid, {1} rejected  |  gross exit ${2:N0}  |  SUBMITTED: 0 (dry run)",
                    exitValid, exitRejected, grossExitIntent));
                Log("");
            }

            Log(string.Format(CultureInfo.InvariantCulture, "capital ${0:N0}  |  {1} candidate new positions (already-held excluded)  |  building exchange-legal order intents...", capital, sized.Count));
            int valid = 0, rejected = 0; decimal grossIntent = 0m; decimal headroomLeft = headroomUsd;
            foreach (var sp in sized)
            {
                if (sp.NotionalUsd > headroomLeft)
                {
                    rejected++;
                    Log(string.Format(CultureInfo.InvariantCulture, "   skip {0,-14} (gross-exposure headroom exhausted -- ${1:N0} left, needs ${2:N0})", sp.Symbol, headroomLeft, sp.NotionalUsd));
                    continue;
                }
                decimal mark; if (!marks.TryGetValue(sp.Symbol, out mark) || mark <= 0m) continue;
                var lot = client.GetLotSizeFilter(sp.Symbol);
                decimal step = lot != null && lot.Found ? lot.StepSize : 0m;
                decimal minQty = lot != null && lot.Found ? lot.MinQty : 0m;
                decimal minNotional = lot != null && lot.Found ? lot.MinNotional : 0m;
                var oi = Apex.Domains.DecisionKernel.ExecutionIntent.BuildEntry(sp.Symbol, sp.Side, sp.NotionalUsd, mark, step, minQty, minNotional);
                if (oi.Valid)
                {
                    valid++; grossIntent += oi.EstNotionalUsd; headroomLeft -= oi.EstNotionalUsd;
                    Log(string.Format(CultureInfo.InvariantCulture, "   WOULD SUBMIT: {0,-14} {1,-4} {2,-6} qty={3} @~{4}  (~${5:N0})",
                        oi.Symbol, oi.Side, oi.OrderType, oi.Qty, oi.RefPrice, oi.EstNotionalUsd));
                }
                else
                {
                    rejected++;
                    Log(string.Format(CultureInfo.InvariantCulture, "   skip {0,-14} ({1})", sp.Symbol, oi.RejectReason));
                }
            }
            Log(string.Format(CultureInfo.InvariantCulture, "intents: {0} valid, {1} rejected  |  gross intent ${2:N0} ({3:F1}% of capital)  |  SUBMITTED: 0 (dry run)",
                valid, rejected, grossIntent, capital > 0 ? grossIntent / capital * 100m : 0m));
            Log("=========================================================================");
        }

        // edgelib-paper-report
        // Read-only summary of the accumulating paper track (storage/paper_edgelib/). Reports what has
        // ACTUALLY happened on live prices so far (realized PnL, closed trades, elapsed time) against what
        // the backtest expects -- this is the honest adjudicator of real-execution slippage the backtest
        // cannot model. No orders, no state mutation; safe to run anytime.
        private static void RunEdgeLibPaperReportCommand(string[] args)
        {
            string dir = @"C:\APEX\storage\paper_edgelib";
            string ledgerPath = System.IO.Path.Combine(dir, "ledger.json");
            string curvePath = System.IO.Path.Combine(dir, "equity_curve.csv");
            if (!System.IO.File.Exists(ledgerPath)) { Log("No paper ledger yet -- run edgelib-paper-track first."); return; }

            var st = Apex.Domains.DecisionKernel.EdgeLedger.Load(ledgerPath, 0m);
            var lines = System.IO.File.Exists(curvePath) ? System.IO.File.ReadAllLines(curvePath) : new string[0];
            int ticks = Math.Max(0, lines.Length - 1); // minus header

            DateTime firstUtc = DateTime.MinValue, lastUtc = DateTime.MinValue;
            if (lines.Length > 1)
            {
                var first = lines[1].Split(','); var last = lines[lines.Length - 1].Split(',');
                DateTime.TryParse(first[0], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out firstUtc);
                DateTime.TryParse(last[0], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out lastUtc);
            }
            double elapsedHours = firstUtc != DateTime.MinValue ? (lastUtc - firstUtc).TotalHours : 0;

            decimal avgUsdPerClosedTrade = st.ClosedCount > 0 ? st.Realized / st.ClosedCount : 0m;
            decimal retPct = st.Capital0 > 0 ? (st.Realized / st.Capital0) * 100m : 0m;
            double annualizedPctSoFar = elapsedHours > 0 ? (double)retPct / elapsedHours * 24.0 * 365.25 : 0.0;

            Log("================= EDGELIB PAPER TRACK — REPORT (read-only) =================");
            Log(string.Format(CultureInfo.InvariantCulture, "ticks recorded: {0}   elapsed: {1:F1}h ({2:F1}d)   since: {3}",
                ticks, elapsedHours, elapsedHours / 24.0, firstUtc == DateTime.MinValue ? "n/a" : firstUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
            Log(string.Format(CultureInfo.InvariantCulture, "closed trades: {0}   realized PnL: ${1:N2}   avg/closed trade: ${2:N2}",
                st.ClosedCount, st.Realized, avgUsdPerClosedTrade));
            Log(string.Format(CultureInfo.InvariantCulture, "open positions: {0}   starting capital: ${1:N0}   realized return so far: {2:+0.00;-0.00}%",
                st.Open.Count, st.Capital0, retPct));
            if (elapsedHours > 0)
                Log(string.Format(CultureInfo.InvariantCulture, "naive annualized-so-far (realized only, tiny sample -- NOT a forecast): {0:+0.0;-0.0}%/yr", annualizedPctSoFar));
            Log("");

            // ---- Distribution analytics from the per-trade audit log (closed_trades.jsonl) ----
            // ledger.json keeps only the running Realized sum + ClosedCount aggregate; it cannot answer
            // win rate, median, tail capture, or the stop-vs-hold-expiry split. Those come from the
            // append-only per-trade log. This is the honest Phase-A gauge (see product/docs/history/plans/engineering-roadmap.md): judge
            // the edge by DISTRIBUTION SHAPE vs backtest, not by the running P&L line.
            bool readFailedDist;
            var trades = Apex.Domains.DecisionKernel.EdgeLedger.ReadClosedTrades(dir, out readFailedDist);
            if (readFailedDist)
            {
                Log("closed_trades.jsonl EXISTS but could not be read this pass (locked/permissions/disk) -- do NOT read the count below as zero.");
                Log("==============================================================================");
                return;
            }
            if (trades.Count == 0)
            {
                Log("no per-trade audit log yet (closed_trades.jsonl empty) -- distribution analytics unavailable until the first close.");
                Log("==============================================================================");
                return;
            }

            int nStop = trades.Count(t => string.Equals(t.CloseReason, "stop", StringComparison.OrdinalIgnoreCase));
            int nExpiry = trades.Count(t => string.Equals(t.CloseReason, "hold-expiry", StringComparison.OrdinalIgnoreCase));
            double expiryFraction = trades.Count > 0 ? (double)nExpiry / trades.Count : 0.0;
            int nWins = trades.Count(t => t.RealizedPnl > 0m);
            double winRate = (double)nWins / trades.Count * 100.0;

            var bpsList = trades.Select(t => t.Notional > 0m ? (double)(t.RealizedPnl / t.Notional * 10000m) : 0.0).OrderBy(x => x).ToList();
            var usdList = trades.Select(t => (double)t.RealizedPnl).OrderBy(x => x).ToList();
            double meanBps = bpsList.Average();
            double medianBps = bpsList[bpsList.Count / 2];
            double meanUsd = usdList.Average();
            double medianUsd = usdList[usdList.Count / 2];

            // Tail capture: share of TOTAL GROSS POSITIVE PnL contributed by the top-decile winners.
            // The funding edge is fat-tailed (mean >> median): most of the profit is meant to come from a
            // few large winners. If tail capture is high AND those winners exist, the shape matches; a
            // near-zero-winner sample (young track) simply has no right tail sampled yet.
            var winnersDesc = trades.Where(t => t.RealizedPnl > 0m).Select(t => (double)t.RealizedPnl).OrderByDescending(x => x).ToList();
            double grossPositive = winnersDesc.Sum();
            int topDecileCount = Math.Max(1, (int)Math.Ceiling(winnersDesc.Count * 0.10));
            double tailCapture = grossPositive > 0 ? winnersDesc.Take(topDecileCount).Sum() / grossPositive * 100.0 : 0.0;

            // Max drawdown from the equity curve (peak-to-trough on realized+unrealized equity samples).
            decimal peak = decimal.MinValue, maxDdPct = 0m;
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(',');
                decimal eq;
                if (parts.Length > 1 && decimal.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out eq))
                {
                    if (eq > peak) peak = eq;
                    if (peak > 0m) { decimal dd = (peak - eq) / peak * 100m; if (dd > maxDdPct) maxDdPct = dd; }
                }
            }

            Log("---- distribution (from per-trade audit log) ----");
            Log(string.Format(CultureInfo.InvariantCulture, "closes by reason:  stop {0}  |  hold-expiry {1}  (expiry fraction {2:P0})", nStop, nExpiry, expiryFraction));
            Log(string.Format(CultureInfo.InvariantCulture, "win rate: {0:F1}%  ({1}/{2})   |   max drawdown (equity curve): {3:F2}%", winRate, nWins, trades.Count, maxDdPct));
            Log(string.Format(CultureInfo.InvariantCulture, "per-trade PnL:  mean {0:+0;-0}bps (${1:+0.00;-0.00})   median {2:+0;-0}bps (${3:+0.00;-0.00})", meanBps, meanUsd, medianBps, medianUsd));
            Log(string.Format(CultureInfo.InvariantCulture, "tail capture: top-decile winners = {0:F0}% of gross positive PnL  (fat-tailed edge: most profit should come from few large winners)", tailCapture));
            Log("");

            // Young-track structural-bias guard (see product/docs/history/plans/engineering-roadmap.md Phase A). Until positions have had
            // time to reach hold-expiry, the ONLY way to close is a stop -- so realized PnL is guaranteed
            // to look bad and the sample is systematically biased toward the loss tail. Refuse to let the
            // report imply the edge is judged until the right tail is even reachable.
            if (nExpiry == 0)
            {
                Log("*** YOUNG-TRACK BIAS: zero hold-expiry closes so far -- every close is a fast stop, none of the");
                Log("*** carry-collecting winners (which need the full hold to close) has been sampled yet. Realized PnL");
                Log("*** is STRUCTURALLY biased to the loss side right now. This is NOT an edge verdict. Do not judge the");
                Log("*** edge until hold-expiry closes appear and their fraction stabilizes near the backtest level.");
            }
            else if (trades.Count < 30)
                Log(string.Format(CultureInfo.InvariantCulture, "SAMPLE STILL SMALL ({0} closed, {1} via hold-expiry) -- shape is forming but underpowered. Backtest reference: crypto sleeve ~+185bps/trade net, positive every quarter. Need ~90 for a t>2 verdict.", trades.Count, nExpiry));
            else
                Log(string.Format(CultureInfo.InvariantCulture, "{0} closed ({1} hold-expiry). Compare mean {2:+0;-0}bps/trade to the backtest's ~+185-270bps/trade. A large persistent shortfall = real slippage/fill loss the backtest does not model.", trades.Count, nExpiry, meanBps));
            Log("==============================================================================");
        }

        // edgelib-fill-report [mode=mainnet_paper]
        // READ-ONLY. Reads runtime/live/<mode>/el_fill_events.jsonl (the persistent maker-entry outcome
        // log appended by ExecuteEdgeLibraryOrders) and reports the honest fill rate: FILLED /
        // (FILLED + CANCELED + REJECTED + EXPIRED). The funding edge only earns if the maker entry FILLS;
        // simulated_exchange.json cannot answer this over time because it is wiped on every service
        // restart. Writes nothing.
        // verify-trade-log [dir=storage\paper_edgelib]
        // Read-only audit command: walks the closed-trade hash chain and PROVES the log has not been
        // altered since it was written. Returns exit code 0 only if the chain verifies -- so an investor
        // (or a CI check) can trust the trade record without trusting the operator, which is the entire
        // point of the Phase E tamper-evident trail. Prints a one-line verdict and the counts.
        private static int RunVerifyTradeLogCommand(string[] args)
        {
            string dir = args.Length > 1 ? args[1] : @"C:\APEX\storage\paper_edgelib";
            var v = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
            Log("============ TRADE LOG INTEGRITY (closed_trades.jsonl hash chain) ============");
            Log(string.Format(CultureInfo.InvariantCulture, "  dir: {0}", dir));
            Log(string.Format(CultureInfo.InvariantCulture, "  total lines: {0}   pre-chain: {1}   chained: {2}",
                v.TotalLines, v.PreChainLines, v.ChainedLines));
            if (v.Verified)
            {
                Log("  VERDICT: VERIFIED -- the chained portion is intact (no edit, deletion or reorder).");
                if (v.PreChainLines > 0)
                    Log("  NOTE: integrity is guaranteed from chain activation forward; the " + v.PreChainLines +
                        " pre-chain paper records predate the mechanism and are not individually protected.");
                return 0;
            }
            Log(string.Format(CultureInfo.InvariantCulture, "  VERDICT: TAMPERED -- {0}", v.Detail));
            return 1;
        }

        private static void RunEdgeLibFillReportCommand(string[] args)
        {
            string mode = args.Length > 1 ? args[1] : "mainnet_paper";
            string dir = System.IO.Path.Combine(@"C:\APEX\runtime\live", mode);
            bool readFailedFill;
            var events = Apex.Domains.DecisionKernel.EdgeLedger.ReadFillEvents(dir, out readFailedFill);

            Log("================= EDGELIB MAKER-ENTRY FILL REPORT (read-only) =================");
            Log("source -> " + System.IO.Path.Combine(dir, "el_fill_events.jsonl"));
            if (readFailedFill)
            {
                Log("file EXISTS but could not be read this pass (locked/permissions/disk) -- do NOT read the count below as zero.");
                Log("==============================================================================");
                return;
            }
            if (events.Count == 0)
            {
                Log("no fill events logged yet. This file only begins accumulating once the (fixed) live");
                Log("service runs with the fill-rate telemetry deployed -- it does NOT backfill history.");
                Log("==============================================================================");
                return;
            }

            int filled = events.Count(e => string.Equals(e.Outcome, "FILLED", StringComparison.OrdinalIgnoreCase));
            int resolved = events.Count; // every logged event is a known outcome (unknown drops are never logged)
            double fillRate = resolved > 0 ? (double)filled / resolved * 100.0 : 0.0;
            var fillAges = events.Where(e => string.Equals(e.Outcome, "FILLED", StringComparison.OrdinalIgnoreCase)).Select(e => e.AgeSec).OrderBy(x => x).ToList();
            var cancelAges = events.Where(e => !string.Equals(e.Outcome, "FILLED", StringComparison.OrdinalIgnoreCase)).Select(e => e.AgeSec).OrderBy(x => x).ToList();

            long firstMs = events.Min(e => e.PlacedMs > 0 ? e.PlacedMs : long.MaxValue);
            long lastMs = events.Max(e => e.ResolvedMs);
            double spanH = (firstMs > 0 && firstMs != long.MaxValue && lastMs > firstMs) ? (lastMs - firstMs) / 3600000.0 : 0.0;

            Log(string.Format(CultureInfo.InvariantCulture, "resolved entries: {0}  over ~{1:F1}h", resolved, spanH));
            Log(string.Format(CultureInfo.InvariantCulture, "FILL RATE: {0:F1}%   (filled {1} / resolved {2})", fillRate, filled, resolved));
            if (fillAges.Count > 0)
                Log(string.Format(CultureInfo.InvariantCulture, "fill latency sec: median={0:F0} min={1:F0} max={2:F0}", fillAges[fillAges.Count / 2], fillAges[0], fillAges[fillAges.Count - 1]));
            if (cancelAges.Count > 0)
                Log(string.Format(CultureInfo.InvariantCulture, "cancel age sec:   median={0:F0} min={1:F0} max={2:F0}  (near the 300s EL TTL = never touched)", cancelAges[cancelAges.Count / 2], cancelAges[0], cancelAges[cancelAges.Count - 1]));
            Log("");
            if (resolved < 30)
                Log(string.Format(CultureInfo.InvariantCulture, "SAMPLE SMALL ({0} resolved) -- fill rate not yet reliable. But if it stays near zero, the edge is not being CAPTURED regardless of how good it looks on the analytical $100k track (which assumes 100% fills). That gap is the whole point of this report.", resolved));
            else if (fillRate < 20.0)
                Log(string.Format(CultureInfo.InvariantCulture, "LOW FILL RATE ({0:F1}%): passive maker entries mostly never get touched within the TTL. For a 48h carry edge, fill CERTAINTY dominates a few bps of entry price -- this is the execution-model decision to make (chase / light spread-cross / hybrid).", fillRate));
            else
                Log(string.Format(CultureInfo.InvariantCulture, "fill rate {0:F1}% -- capture is happening; compare realized edge on filled entries against the analytical track to size the paper-vs-real gap.", fillRate));
            Log("==============================================================================");
        }

        // edgelib-closed-trade-report
        // Read-only analytics over <dir>/closed_trades.jsonl (2026-07-30) -- the per-trade audit log that
        // ledger.json's Realized/ClosedCount aggregate cannot answer: win rate, avg bps/trade, close-reason
        // split, and MFE/MAE capture (how much of the peak favorable move a trade banked before closing, and
        // how far underwater it went before recovering or stopping out). Read-only: never writes anything,
        // same no-side-effect contract as edgelib-paper-report / edgelib-fill-report.
        private static void RunEdgeLibClosedTradeReportCommand(string[] args)
        {
            string mode = args.Length > 1 ? args[1] : "mainnet_paper";
            string dir = System.IO.Path.Combine(@"C:\APEX\runtime\live", mode);
            bool readFailedReport;
            var trades = Apex.Domains.DecisionKernel.EdgeLedger.ReadClosedTrades(dir, out readFailedReport);

            Log("================= EDGELIB CLOSED-TRADE ANALYTICS (read-only) =================");
            Log("source -> " + System.IO.Path.Combine(dir, "closed_trades.jsonl"));
            if (readFailedReport)
            {
                Log("file EXISTS but could not be read this pass (locked/permissions/disk) -- do NOT read the count below as zero.");
                Log("==============================================================================");
                return;
            }
            if (trades.Count == 0)
            {
                Log("no closed trades logged yet.");
                Log("==============================================================================");
                return;
            }

            int n = trades.Count;
            int wins = trades.Count(t => t.RealizedPnl > 0m);
            double winRate = (double)wins / n * 100.0;
            var bpsPerTrade = trades.Select(t => t.Notional > 0m ? (double)(t.RealizedPnl / t.Notional * 10000m) : 0.0).ToList();
            double avgBps = bpsPerTrade.Average();
            decimal totalPnl = trades.Sum(t => t.RealizedPnl);
            double avgHoldH = trades.Average(t => t.HoldActualSec) / 3600.0;

            var byReason = trades.GroupBy(t => string.IsNullOrEmpty(t.CloseReason) ? "(unknown)" : t.CloseReason)
                .Select(g => new { Reason = g.Key, Count = g.Count(), WinRate = (double)g.Count(t => t.RealizedPnl > 0m) / g.Count() * 100.0, AvgBps = g.Select(t => t.Notional > 0m ? (double)(t.RealizedPnl / t.Notional * 10000m) : 0.0).Average() })
                .OrderByDescending(x => x.Count);

            var withExcursion = trades.Where(t => t.MaxFavorableBps > 0m || t.MaxAdverseBps > 0m).ToList();

            Log(string.Format(CultureInfo.InvariantCulture, "trades: {0}   winRate: {1:F1}%   totalPnl: ${2:N2}   avgHold: {3:F1}h", n, winRate, totalPnl, avgHoldH));
            Log(string.Format(CultureInfo.InvariantCulture, "avg bps/trade: {0:F1}   median bps/trade: {1:F1}", avgBps, bpsPerTrade.OrderBy(x => x).ElementAt(bpsPerTrade.Count / 2)));
            Log("");
            Log("close-reason breakdown:");
            foreach (var r in byReason)
                Log(string.Format(CultureInfo.InvariantCulture, "  {0,-14} count={1,-5} winRate={2:F1}%   avgBps={3:F1}", r.Reason, r.Count, r.WinRate, r.AvgBps));
            Log("");
            if (withExcursion.Count > 0)
            {
                double avgMfe = withExcursion.Average(t => (double)t.MaxFavorableBps);
                double avgMae = withExcursion.Average(t => (double)t.MaxAdverseBps);
                Log(string.Format(CultureInfo.InvariantCulture, "excursion (n={0}, trades logged since MFE/MAE tracking went live -- older rows read as 0 and are excluded here):", withExcursion.Count));
                Log(string.Format(CultureInfo.InvariantCulture, "  avg MaxFavorableBps={0:F1}   avg MaxAdverseBps={1:F1}", avgMfe, avgMae));
            }
            else
            {
                Log("excursion: no trades with MFE/MAE data yet (all closed trades predate 2026-07-30 tracking).");
            }
            Log("");
            if (n < 30)
                Log(string.Format(CultureInfo.InvariantCulture, "SAMPLE SMALL ({0} trades) -- none of the above is statistically reliable yet. Treat as a live sanity check, not a verdict.", n));
            Log("");
            // Real-vs-bench comparison (2026-07-30): the exit-strategy-bench's timer-baseline close-reason
            // averages, as constants -- so a real burn-in sample can be checked directly against the same
            // reference the regression guard uses, without re-running a fresh backtest every time. These are
            // the SAME funding_harvest_crypto timer-baseline numbers from operator edgelib-exit-strategy-bench
            // (@ 70% gross cap, 2y cached data) -- if funding_cache accumulates enough new history to move
            // them meaningfully, re-run the bench and update these by hand (deliberately not auto-derived, so
            // a drift is a noticed decision, not silent).
            Log("-- real vs backtest reference (funding_harvest_crypto timer baseline, operator edgelib-exit-strategy-bench) --");
            var benchRef = new[] {
                new { Reason = "stop", AvgBps = -143.5 },
                new { Reason = "hold-expiry", AvgBps = 1122.2 }
            };
            foreach (var b in benchRef)
            {
                var real = byReason.FirstOrDefault(r => string.Equals(r.Reason, b.Reason, StringComparison.OrdinalIgnoreCase));
                if (real == null)
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0,-14} backtest={1,8:F1}bps   real: no trades with this reason yet", b.Reason, b.AvgBps));
                else
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0,-14} backtest={1,8:F1}bps   real={2,8:F1}bps (n={3})   delta={4:F1}bps",
                        b.Reason, b.AvgBps, real.AvgBps, real.Count, real.AvgBps - b.AvgBps));
            }
            Log("  A real sample under ~30 trades per reason will scatter widely around the backtest number");
            Log("  by chance alone -- treat agreement or disagreement here as a sanity check, not a verdict,");
            Log("  until each reason's own n clears that floor.");
            Log("==============================================================================");
        }

        // edgelib-risk-monitor
        // Read-only real-time risk monitor (plan v7 section 1.1 -- the honest gap the Monte Carlo
        // Risk-of-Ruin bootstrap cannot close: it can only reshuffle real historical trade PnLs, never
        // manufacture a worse-than-historical CORRELATED shock). Reads the paper ledger and equity curve
        // READ-ONLY -- the exact same safe pattern edgelib-executor-dryrun already uses to know what is
        // held without ever calling EdgeLedger.Save(). Places NO orders, writes NOTHING into
        // storage/paper_edgelib/ (the protected, live-accumulating ledger) -- its own informational
        // output goes to the separate storage/risk_monitor/ directory so it can never collide with or be
        // mistaken for ledger.json or the live edge_library_decision_state.json.
        private static void RunEdgeLibRiskMonitorCommand(string[] args)
        {
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");

            string ledgerDir = @"C:\APEX\storage\paper_edgelib";
            string ledgerPath = System.IO.Path.Combine(ledgerDir, "ledger.json");
            string curvePath = System.IO.Path.Combine(ledgerDir, "equity_curve.csv");

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            Dictionary<string, decimal> marks;
            try { marks = client.GetAllMarkPrices(); } catch { marks = new Dictionary<string, decimal>(); }
            long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

            // Read-only load -- this command NEVER calls EdgeLedger.Save().
            var st = Apex.Domains.DecisionKernel.EdgeLedger.Load(ledgerPath, 0m);
            decimal currentEquity = st.Equity(marks, nowMs);

            // High-water mark: the max of every historical equity-curve sample (read-only file scan)
            // and current equity. The circuit breaker only ever cares about the peak-to-now drawdown.
            decimal hwm = currentEquity;
            if (System.IO.File.Exists(curvePath))
            {
                foreach (var line in System.IO.File.ReadAllLines(curvePath).Skip(1))
                {
                    var parts = line.Split(',');
                    decimal eq;
                    if (parts.Length > 1 && decimal.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out eq))
                        hwm = Math.Max(hwm, eq);
                }
            }

            const string CircuitBreakerStatePath = @"C:\APEX\storage\risk_monitor\circuit_breaker_state.json";
            var cb = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(CircuitBreakerStatePath, currentEquity, hwm, lib.CircuitBreaker);

            Log("================= EDGELIB RISK MONITOR (read-only, no orders, no ledger writes) =================");
            Log(string.Format(CultureInfo.InvariantCulture, "circuit breaker: {0}  (config enabled={1}, maxDrawdownPct={2})",
                !lib.CircuitBreaker.Enabled ? "disabled (informational only)" : (cb.Halted ? "TRIPPED -- new entries would be halted (sticky, delete " + CircuitBreakerStatePath + " to reset)" : "armed, OK"),
                lib.CircuitBreaker.Enabled, lib.CircuitBreaker.MaxDrawdownPct));
            Log(string.Format(CultureInfo.InvariantCulture, "  openPositions={0}  currentEquity=${1:N2}  highWaterMark=${2:N2}  drawdown={3:F2}%",
                st.Open.Count, currentEquity, cb.HighWaterMark, cb.DrawdownPct));

            // Live correlation monitor (plan v7 section 1.1 #2): real pairwise price-return correlation
            // across CURRENTLY OPEN positions, from the read-only paper ledger above -- informational
            // only, never resizes or closes anything. See CorrelationMonitor.cs for the proxy reasoning.
            var openForCorr = st.Open
                .GroupBy(p => p.Symbol, StringComparer.OrdinalIgnoreCase)
                .Select(g => new Apex.Domains.DecisionKernel.CorrelationMonitor.OpenPosition { Symbol = g.Key, NotionalUsd = g.Sum(p => p.Notional) })
                .ToList();
            var corrCfg = lib.CorrelationMonitor;
            var returns = Apex.Domains.DecisionKernel.CorrelationMonitor.LoadReturns(
                @"C:\APEX\storage\kline_cache", openForCorr.Select(p => p.Symbol), corrCfg.KlineInterval, corrCfg.LookbackBars);
            var corrResult = Apex.Domains.DecisionKernel.CorrelationMonitor.Evaluate(openForCorr, returns, corrCfg.PairwiseCorrThreshold, corrCfg.ConcentrationWarnPct);

            Log(string.Format(CultureInfo.InvariantCulture, "correlation monitor: {0}  (config enabled={1}, {2}-bar {3} return corr, |corr|>={4} joins a cluster, warn>={5}% of gross)",
                !corrCfg.Enabled ? "disabled" : (!corrResult.DataSufficient ? "INSUFFICIENT DATA (" + corrResult.Reason + ")" : (corrResult.Flagged ? "FLAGGED -- concentrated" : "OK")),
                corrCfg.Enabled, corrCfg.LookbackBars, corrCfg.KlineInterval, corrCfg.PairwiseCorrThreshold, corrCfg.ConcentrationWarnPct));
            if (corrCfg.Enabled && corrResult.DataSufficient && openForCorr.Count > 0)
                Log(string.Format(CultureInfo.InvariantCulture, "  largest correlated cluster: {0}  ${1:N0} of ${2:N0} gross ({3:F1}%)",
                    corrResult.MaxClusterSymbols.Count > 0 ? string.Join(",", corrResult.MaxClusterSymbols) : "(none)",
                    corrResult.MaxClusterNotionalUsd, corrResult.TotalGrossNotionalUsd, corrResult.MaxClusterConcentrationPct));

            // Capacity decay (plan v7 section 1.1 #3): report the AUM-only scale that would currently
            // apply (uses current equity as the AUM proxy) -- informational, this command never resizes
            // anything; the actual scale is applied where entries are sized (edgelib-executor-dryrun).
            var capacityDecayScaleNow = Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(currentEquity, null, lib.CapacityDecay);
            Log(string.Format(CultureInfo.InvariantCulture, "capacity decay: {0}  (AUM=${1:N0} vs soft cap ${2:N0} / hard cap ${3:N0} -> current AUM-only scale {4:P0})",
                !lib.CapacityDecay.Enabled ? "disabled" : "enabled", currentEquity, lib.CapacityDecay.AumSoftCapUsd, lib.CapacityDecay.AumHardCapUsd, capacityDecayScaleNow));

            string outDir = @"C:\APEX\storage\risk_monitor";
            try { if (!System.IO.Directory.Exists(outDir)) System.IO.Directory.CreateDirectory(outDir); } catch { }
            string outPath = System.IO.Path.Combine(outDir, "state.json");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",");
            sb.AppendLine("  \"mode\": \"RISK_MONITOR_READONLY_NO_ORDERS\",");
            sb.AppendLine("  \"circuitBreaker\": {");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    \"enabled\": {0}, \"halted\": {1}, \"maxDrawdownPct\": {2}, \"currentEquityUsd\": {3:F2}, \"highWaterMarkUsd\": {4:F2}, \"drawdownPct\": {5:F2}",
                lib.CircuitBreaker.Enabled ? "true" : "false", cb.Halted ? "true" : "false", lib.CircuitBreaker.MaxDrawdownPct, currentEquity, cb.HighWaterMark, cb.DrawdownPct));
            sb.AppendLine("  },");
            sb.AppendLine("  \"correlationMonitor\": {");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    \"enabled\": {0}, \"dataSufficient\": {1}, \"flagged\": {2}, \"pairwiseCorrThreshold\": {3}, \"concentrationWarnPct\": {4}, \"maxClusterConcentrationPct\": {5:F2}, \"maxClusterNotionalUsd\": {6:F2}, \"totalGrossNotionalUsd\": {7:F2}, \"maxClusterSymbols\": \"{8}\"",
                corrCfg.Enabled ? "true" : "false", corrResult.DataSufficient ? "true" : "false", corrResult.Flagged ? "true" : "false",
                corrCfg.PairwiseCorrThreshold, corrCfg.ConcentrationWarnPct, corrResult.MaxClusterConcentrationPct, corrResult.MaxClusterNotionalUsd,
                corrResult.TotalGrossNotionalUsd, string.Join(",", corrResult.MaxClusterSymbols)));
            sb.AppendLine("  },");
            sb.AppendLine("  \"capacityDecay\": {");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    \"enabled\": {0}, \"aumUsd\": {1:F2}, \"aumSoftCapUsd\": {2}, \"aumHardCapUsd\": {3}, \"minScaleFloor\": {4}, \"currentAumOnlyScale\": {5:F4}",
                lib.CapacityDecay.Enabled ? "true" : "false", currentEquity, lib.CapacityDecay.AumSoftCapUsd, lib.CapacityDecay.AumHardCapUsd,
                lib.CapacityDecay.MinScaleFloor, capacityDecayScaleNow));
            sb.AppendLine("  }");
            sb.AppendLine("}");
            try { System.IO.File.WriteAllText(outPath, sb.ToString()); } catch { }
            Log("state -> " + outPath);
            Log("===================================================================================================");
        }

        // ── Cash-and-carry (dated quarterly futures) ──────────────────────────────────────────────
        // Small satellite/diversifier, wired into the SAME config-driven EdgeLibrary engine as
        // FundingHarvest above -- see edge_library.json "dated_futures_cash_and_carry" and repository guidelines
        // "Dated-futures (quarterly) cash-and-carry" for the full proof. Backtest/paper-track wiring
        // only (no PlaceOrder anywhere in this file) -- same stage FundingHarvest was at before mainnet
        // execution was ever considered for it.

        private sealed class CcTrade
        {
            public string Symbol, QuarterlySymbol;
            public DateTime EntryDate, ExitDate, ExpiryDate;
            public decimal EntryPremiumBps, ExitPremiumBps, NetBps;
            public bool Stopped;
            public int HoldDays;
        }

        private static DateTime DateFromOpenTimeMs(long openTimeMs)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(openTimeMs).Date;
        }

        private static Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle NearestBar(
            List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> candles, DateTime targetDate, int toleranceDays)
        {
            Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle best = null;
            double bestDiff = double.MaxValue;
            foreach (var c in candles)
            {
                DateTime d = DateFromOpenTimeMs(c.OpenTimeMs);
                double diff = Math.Abs((d - targetDate).TotalDays);
                if (diff < bestDiff) { bestDiff = diff; best = c; }
            }
            return bestDiff <= toleranceDays ? best : null;
        }

        private static void LogCcWindow(string label, List<CcTrade> trades)
        {
            if (trades.Count == 0) { Log(string.Format("{0}: 0 trades.", label)); return; }
            double mean = (double)trades.Average(t => t.NetBps);
            double sd = trades.Count > 1 ? Math.Sqrt(trades.Sum(t => Math.Pow((double)t.NetBps - mean, 2)) / (trades.Count - 1)) : 0;
            double tstat = trades.Count > 1 && sd > 0 ? mean / (sd / Math.Sqrt(trades.Count)) : 0;
            int wins = trades.Count(t => t.NetBps > 0);
            int stops = trades.Count(t => t.Stopped);
            // Quarter-level bucketing (by expiry quarter) for a "how many quarters were net-positive"
            // check comparable to repository guidelines's "only 1 losing quarter of 21" framing.
            var byQuarter = trades.GroupBy(t => new { t.ExpiryDate.Year, Q = (t.ExpiryDate.Month - 1) / 3 })
                .Select(g => g.Sum(t => t.NetBps)).ToList();
            int losingQuarters = byQuarter.Count(q => q < 0);
            Log(string.Format(CultureInfo.InvariantCulture,
                "{0}: n={1}  mean={2:F1}bps/trade  t={3:F2}  winRate={4:F0}%  stopped={5}  quarters={6} (losing={7})",
                label, trades.Count, mean, tstat, trades.Count > 0 ? 100.0 * wins / trades.Count : 0.0, stops, byQuarter.Count, losingQuarters));
        }

        // edgelib-cashcarry-backtest [costBps=20]
        // READ-ONLY reproduction of the cash-and-carry edge's proven walk-forward numbers (see repository guidelines
        // "Dated-futures (quarterly) cash-and-carry": 90d entry IS +166.4bps/trade t=4.03, OOS
        // +207.4bps/trade t=5.63, portfolio Sharpe 2.17, only 1 losing quarter of 21) using the SAME
        // config-driven engine (edge_library.json "dated_futures_cash_and_carry", EdgeLibrary type
        // "CashAndCarry") a live paper/executor path would use -- the wiring-verification step
        // Honest-measurement discipline requires: does the ENGINE, not a hand-rolled replica, reproduce
        // numbers in the same ballpark. Reads storage/quarterly_kline_cache (run
        // backfill-quarterly-klines first) and storage/spot_kline_cache (run "backfill-spot-klines
        // BTCUSDT,ETHUSDT 1d 2021-01-01" first). Walks every EXPIRED (fully-settled) historical quarterly
        // contract in EdgeLibrary.CashAndCarryUniverse, enters at the proven ~90d-to-expiry point (the
        // available daily bar closest to that point), and marks to expiry (or an early catastrophe-stop
        // exit) using the exact 2-leg (short future + long spot) $ P&L on $1-notional-per-leg:
        // pctReturn = exitSpot/entrySpot - exitFuture/entryFuture (at expiry exitFuture==exitSpot by
        // convergence, so this collapses to ~the entry premium captured). costBps is a single documented
        // round-trip estimate across BOTH legs' open+close (4 fills total) -- independently chosen, not
        // fit to match the repository guidelines reference numbers; this run's job is confirming the same sign/order
        // of magnitude, not re-deriving the proof.
        private static void RunEdgeLibCashCarryBacktestCommand(string[] args)
        {
            decimal costBps = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 20m;

            string cfgPath = @"C:\APEX\product\configuration\defaults\edge_library.json";
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfgPath);
            var carryEdges = lib.Edges.Where(e => e.Enabled && string.Equals(e.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase)).ToList();
            if (carryEdges.Count == 0) { Log("No enabled CashAndCarry edge in config."); return; }
            var edge = carryEdges[0];

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            DateTime nowUtc = DateTime.UtcNow;
            DateTime earliestExpiry = new DateTime(2021, 3, 26, 8, 0, 0, DateTimeKind.Utc);
            var expiries = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.GetQuarterlyExpiriesInRange(earliestExpiry, nowUtc)
                .Where(exp => exp <= nowUtc).ToList();

            var trades = new List<CcTrade>();
            int skippedNoData = 0, skippedBelowThreshold = 0;
            foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                if (edge.IncludeSymbols != null && edge.IncludeSymbols.Count > 0 && !edge.IncludeSymbols.Contains(baseSymbol)) continue;
                if (edge.ExcludeSymbols != null && edge.ExcludeSymbols.Contains(baseSymbol)) continue;

                var spotCandles = client.GetSpotKlinesFromCache(baseSymbol, "1d");
                if (spotCandles == null || spotCandles.Count == 0)
                {
                    Log("  " + baseSymbol + ": no spot 1d cache -- run \"backfill-spot-klines " + baseSymbol + " 1d 2021-01-01\" first.");
                    continue;
                }
                var spotByDate = new Dictionary<DateTime, decimal>();
                foreach (var c in spotCandles) spotByDate[DateFromOpenTimeMs(c.OpenTimeMs)] = c.Close;

                foreach (var expiry in expiries)
                {
                    string qSym = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BuildQuarterlyContractSymbol(baseSymbol, expiry);
                    var qCandles = client.GetQuarterlyKlinesFromCache(qSym, "1d");
                    if (qCandles == null || qCandles.Count == 0) { skippedNoData++; continue; }
                    // Zero-volume bars are flat filler (Binance emits these both before a dated contract's
                    // real listing and, more importantly, for weeks after its real settlement, frozen at
                    // the last traded price -- see the forward-walk loop's comment below). Drop them here
                    // so entry-bar selection can never accidentally land on filler either.
                    qCandles = qCandles.Where(c => c.Volume > 0m).OrderBy(c => c.OpenTimeMs).ToList();
                    if (qCandles.Count == 0) { skippedNoData++; continue; }

                    DateTime entryTarget = expiry.AddDays(-edge.EntryDaysToExpiry).Date;
                    var entryBar = NearestBar(qCandles, entryTarget, 5);
                    if (entryBar == null) { skippedNoData++; continue; }
                    DateTime entryDate = DateFromOpenTimeMs(entryBar.OpenTimeMs);
                    decimal entrySpot;
                    if (!spotByDate.TryGetValue(entryDate, out entrySpot) || entrySpot <= 0m) { skippedNoData++; continue; }
                    decimal entryFuture = entryBar.Close;
                    if (entryFuture <= 0m) { skippedNoData++; continue; }

                    decimal entryPremiumBps = (entryFuture - entrySpot) / entrySpot * 10000m;
                    if (entryPremiumBps < edge.ThresholdBps) { skippedBelowThreshold++; continue; }

                    // Walk forward day-by-day from entry to expiry checking the catastrophe stop; exit at
                    // expiry (last available bar) otherwise. Bounded to bar.OpenTimeMs <= expiry AND
                    // Volume > 0: Binance's dated-contract kline history includes FLAT, ZERO-VOLUME filler
                    // candles both before a contract's real listing and (more importantly here) AFTER its
                    // real settlement -- frozen at the last traded price indefinitely (confirmed on real
                    // data, e.g. BTCUSDT_230929 keeps emitting zero-volume 27108.4 bars for weeks past its
                    // real 2023-09-29 expiry). Without this guard the walk-forward loop would compare a
                    // stale, weeks-old frozen "future" price against a live-moving spot price and either
                    // manufacture a fake catastrophe-stop trigger or push the recorded exit date past the
                    // contract's actual delivery date -- neither is honest.
                    bool stopped = false;
                    DateTime exitDate = entryDate; decimal exitFuture = entryFuture, exitSpot = entrySpot;
                    DateTime expiryDateOnly = expiry.Date;
                    foreach (var bar in qCandles.Where(c => c.OpenTimeMs > entryBar.OpenTimeMs && c.Volume > 0m))
                    {
                        DateTime d = DateFromOpenTimeMs(bar.OpenTimeMs);
                        if (d > expiryDateOnly) break; // never walk past this contract's real settlement date
                        decimal spotPx;
                        if (!spotByDate.TryGetValue(d, out spotPx) || spotPx <= 0m || bar.Close <= 0m) continue;
                        decimal curPremiumBps = (bar.Close - spotPx) / spotPx * 10000m;
                        exitDate = d; exitFuture = bar.Close; exitSpot = spotPx;
                        if (curPremiumBps - entryPremiumBps >= edge.CatastropheStopBps) { stopped = true; break; }
                    }

                    decimal pctReturn = exitSpot / entrySpot - exitFuture / entryFuture; // exact 2-leg $ P&L on $1/leg
                    decimal netBps = pctReturn * 10000m - costBps;
                    trades.Add(new CcTrade
                    {
                        Symbol = baseSymbol,
                        QuarterlySymbol = qSym,
                        EntryDate = entryDate,
                        ExitDate = exitDate,
                        ExpiryDate = expiry,
                        EntryPremiumBps = entryPremiumBps,
                        ExitPremiumBps = exitSpot > 0m ? (exitFuture - exitSpot) / exitSpot * 10000m : 0m,
                        NetBps = netBps,
                        Stopped = stopped,
                        HoldDays = (exitDate - entryDate).Days
                    });
                }
            }

            if (trades.Count == 0)
            {
                Log("No cash-and-carry trades produced.");
                Log("Have you run backfill-quarterly-klines and \"backfill-spot-klines BTCUSDT,ETHUSDT 1d 2021-01-01\" ?");
                Log(string.Format(CultureInfo.InvariantCulture, "  (skippedNoData={0}, skippedBelowThreshold={1})", skippedNoData, skippedBelowThreshold));
                return;
            }

            string dir = @"C:\APEX\storage\edgelib_backtest_trades";
            try { if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir); } catch { }
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string file = System.IO.Path.Combine(dir, "cashcarry_trades_" + stamp + ".csv");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("symbol,quarterlySymbol,entryDate,exitDate,expiryDate,entryPremiumBps,exitPremiumBps,netBps,stopped,holdDays");
            foreach (var t in trades)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:yyyy-MM-dd},{3:yyyy-MM-dd},{4:yyyy-MM-dd},{5:F2},{6:F2},{7:F2},{8},{9}",
                    t.Symbol, t.QuarterlySymbol, t.EntryDate, t.ExitDate, t.ExpiryDate, t.EntryPremiumBps, t.ExitPremiumBps, t.NetBps, t.Stopped, t.HoldDays));
            try { System.IO.File.WriteAllText(file, sb.ToString()); } catch { }

            // IS/OOS split matching the repository guidelines walk-forward convention: OOS = the most recent ~1/3 by
            // entry date. Not a re-derivation of the proof -- just enough of a split to sanity-check the
            // wiring reproduces the same SIGN and order of magnitude across both windows, not just in
            // aggregate.
            var byEntry = trades.OrderBy(t => t.EntryDate).ToList();
            int oosStart = (int)(byEntry.Count * 0.67);
            var isTrades = byEntry.Take(oosStart).ToList();
            var oosTrades = byEntry.Skip(oosStart).ToList();

            Log("============ EDGELIB CASH-AND-CARRY BACKTEST (config-driven engine, real quarterly+spot data) ============");
            Log(string.Format(CultureInfo.InvariantCulture, "edge={0}  entryDaysToExpiry={1}  thresholdBps={2}  catastropheStopBps={3}  costBps={4} (assumed, 4 fills across both legs)",
                edge.Name, edge.EntryDaysToExpiry, edge.ThresholdBps, edge.CatastropheStopBps, costBps));
            Log(string.Format(CultureInfo.InvariantCulture, "candidate quarterly-symbol x expiry checks: {0}  skipped (no cached data)={1}  skipped (below threshold)={2}  trades taken={3}",
                Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Count * expiries.Count, skippedNoData, skippedBelowThreshold, trades.Count));
            Log("");
            LogCcWindow("ALL", trades);
            LogCcWindow("IS (first 67% by entry date)", isTrades);
            LogCcWindow("OOS (most recent 33% by entry date)", oosTrades);
            Log("");
            Log("repository guidelines proven reference (90d entry, do not re-derive): IS +166.4bps/trade t=4.03, OOS +207.4bps/trade");
            Log("t=5.63, portfolio Sharpe 2.17, 1 losing quarter of 21.");
            Log("This run's job is WIRING verification (same ballpark, same sign, high t-stat), not re-proving the edge --");
            Log("cost/threshold assumptions here are independently chosen and documented, not fit to match the reference numbers.");
            Log("KNOWN GRANULARITY CAVEAT: this reproduction uses 1d bars for both legs (only data cached in this repo);");
            Log("the future stops trading at exactly 08:00 UTC on expiry day but the spot leg's daily CLOSE reflects the");
            Log("full 24h, so the residual basis captured here is noisier than an intraday/at-settlement measurement would");
            Log("give (visible in individual trades' exitPremiumBps not fully collapsing to ~0bps) -- a real, honestly");
            Log("documented limitation of this backtest's data granularity, not a rounding choice or a bug.");
            Log(string.Format(CultureInfo.InvariantCulture, "trades CSV -> {0}", file));
            Log("=============================================================================================================");
        }

        // edgelib-cashcarry-perphedge-backtest [costBps=20]
        // FUTURES-ONLY variant of the proven spot-hedged cash-and-carry edge (2026-07-30). This repo has
        // ZERO real spot-trading capability (no credentials, no order placement, no balance tracking --
        // see edge-registry.md engineering debt), so the proven edge above cannot go live without building
        // that infrastructure from scratch. This asks a different, honest question: does the SAME basis
        // capture still work if the LONG leg is the perpetual instead of spot -- an instrument this
        // codebase can already trade for real, today? Structurally identical (SHORT the dated quarterly +
        // LONG the hedge leg, mark to expiry or catastrophe stop), with exactly ONE new variable the spot
        // version never had: a perpetual position accrues funding every 8h. Positive funding means being
        // LONG pays -- a real, ongoing cost the spot leg never bears -- so this is NOT the same proven
        // edge with a substituted instrument, it needs its own honest proof. Reads the same
        // storage/quarterly_kline_cache the spot version uses, plus storage/kline_cache (perp OHLC, NOT
        // storage/spot_kline_cache) and storage/funding_cache (8h funding prints) for the new cost term.
        private static void RunEdgeLibCashCarryPerpHedgeBacktestCommand(string[] args)
        {
            decimal costBps = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 20m;

            string cfgPath = @"C:\APEX\product\configuration\defaults\edge_library.json";
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfgPath);
            var carryEdges = lib.Edges.Where(e => e.Enabled && string.Equals(e.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase)).ToList();
            if (carryEdges.Count == 0) { Log("No enabled CashAndCarry edge in config."); return; }
            var edge = carryEdges[0];

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            DateTime nowUtc = DateTime.UtcNow;
            DateTime earliestExpiry = new DateTime(2021, 3, 26, 8, 0, 0, DateTimeKind.Utc);
            var expiries = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.GetQuarterlyExpiriesInRange(earliestExpiry, nowUtc)
                .Where(exp => exp <= nowUtc).ToList();

            var trades = new List<CcTrade>();
            int skippedNoData = 0, skippedBelowThreshold = 0;
            foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                if (edge.IncludeSymbols != null && edge.IncludeSymbols.Count > 0 && !edge.IncludeSymbols.Contains(baseSymbol)) continue;
                if (edge.ExcludeSymbols != null && edge.ExcludeSymbols.Contains(baseSymbol)) continue;

                var perpCandles = LoadPerpDailyKlinesFromCache(baseSymbol);
                if (perpCandles == null || perpCandles.Count == 0)
                {
                    Log("  " + baseSymbol + ": no perp 1d kline_cache -- run \"backfill-klines " + baseSymbol + " 1d\" first.");
                    continue;
                }
                var perpByDate = new Dictionary<DateTime, decimal>();
                foreach (var c in perpCandles) perpByDate[DateFromOpenTimeMs(c.OpenTimeMs)] = c.Close;

                var fundingRows = client.GetFundingHistoryFromCache(baseSymbol);
                var fundingByTimeMs = new SortedList<long, decimal>();
                if (fundingRows != null)
                    foreach (var p in fundingRows)
                        fundingByTimeMs[p.FundingTimeMs] = p.FundingRate;

                foreach (var expiry in expiries)
                {
                    string qSym = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BuildQuarterlyContractSymbol(baseSymbol, expiry);
                    var qCandles = client.GetQuarterlyKlinesFromCache(qSym, "1d");
                    if (qCandles == null || qCandles.Count == 0) { skippedNoData++; continue; }
                    qCandles = qCandles.Where(c => c.Volume > 0m).OrderBy(c => c.OpenTimeMs).ToList();
                    if (qCandles.Count == 0) { skippedNoData++; continue; }

                    DateTime entryTarget = expiry.AddDays(-edge.EntryDaysToExpiry).Date;
                    var entryBar = NearestBar(qCandles, entryTarget, 5);
                    if (entryBar == null) { skippedNoData++; continue; }
                    DateTime entryDate = DateFromOpenTimeMs(entryBar.OpenTimeMs);
                    decimal entryPerp;
                    if (!perpByDate.TryGetValue(entryDate, out entryPerp) || entryPerp <= 0m) { skippedNoData++; continue; }
                    decimal entryFuture = entryBar.Close;
                    if (entryFuture <= 0m) { skippedNoData++; continue; }

                    decimal entryPremiumBps = (entryFuture - entryPerp) / entryPerp * 10000m;
                    if (entryPremiumBps < edge.ThresholdBps) { skippedBelowThreshold++; continue; }

                    long entryMs = new DateTimeOffset(entryDate, TimeSpan.Zero).ToUnixTimeMilliseconds();
                    bool stopped = false;
                    DateTime exitDate = entryDate; decimal exitFuture = entryFuture, exitPerp = entryPerp;
                    long exitMs = entryMs;
                    DateTime expiryDateOnly = expiry.Date;
                    foreach (var bar in qCandles.Where(c => c.OpenTimeMs > entryBar.OpenTimeMs && c.Volume > 0m))
                    {
                        DateTime d = DateFromOpenTimeMs(bar.OpenTimeMs);
                        if (d > expiryDateOnly) break;
                        decimal perpPx;
                        if (!perpByDate.TryGetValue(d, out perpPx) || perpPx <= 0m || bar.Close <= 0m) continue;
                        decimal curPremiumBps = (bar.Close - perpPx) / perpPx * 10000m;
                        exitDate = d; exitFuture = bar.Close; exitPerp = perpPx;
                        exitMs = new DateTimeOffset(d, TimeSpan.Zero).ToUnixTimeMilliseconds();
                        if (curPremiumBps - entryPremiumBps >= edge.CatastropheStopBps) { stopped = true; break; }
                    }

                    // THE NEW TERM vs the spot version: sum every 8h funding print strictly inside
                    // (entryMs, exitMs] on the LONG perp leg. Positive fundingRate = longs pay shorts, a
                    // real cost against our LONG position -- subtracted below exactly like the spot
                    // version's implicit zero-cost carry, just honestly nonzero here.
                    decimal fundingCostFraction = 0m;
                    foreach (var kv in fundingByTimeMs)
                    {
                        if (kv.Key > entryMs && kv.Key <= exitMs) fundingCostFraction += kv.Value;
                    }

                    decimal pctReturn = exitPerp / entryPerp - exitFuture / entryFuture - fundingCostFraction;
                    decimal netBps = pctReturn * 10000m - costBps;
                    trades.Add(new CcTrade
                    {
                        Symbol = baseSymbol,
                        QuarterlySymbol = qSym,
                        EntryDate = entryDate,
                        ExitDate = exitDate,
                        ExpiryDate = expiry,
                        EntryPremiumBps = entryPremiumBps,
                        ExitPremiumBps = exitPerp > 0m ? (exitFuture - exitPerp) / exitPerp * 10000m : 0m,
                        NetBps = netBps,
                        Stopped = stopped,
                        HoldDays = (exitDate - entryDate).Days
                    });
                }
            }

            if (trades.Count == 0)
            {
                Log("No perp-hedge cash-and-carry trades produced.");
                Log(string.Format(CultureInfo.InvariantCulture, "  (skippedNoData={0}, skippedBelowThreshold={1})", skippedNoData, skippedBelowThreshold));
                return;
            }

            var byEntry = trades.OrderBy(t => t.EntryDate).ToList();
            int oosStart = (int)(byEntry.Count * 0.67);
            var isTrades = byEntry.Take(oosStart).ToList();
            var oosTrades = byEntry.Skip(oosStart).ToList();

            Log("============ EDGELIB CASH-AND-CARRY, PERP-HEDGED (futures-only, no spot leg) ============");
            Log(string.Format(CultureInfo.InvariantCulture, "edge={0}  entryDaysToExpiry={1}  thresholdBps={2}  catastropheStopBps={3}  costBps={4} (assumed, 4 fills)",
                edge.Name, edge.EntryDaysToExpiry, edge.ThresholdBps, edge.CatastropheStopBps, costBps));
            Log(string.Format(CultureInfo.InvariantCulture, "candidate quarterly-symbol x expiry checks: {0}  skipped (no cached data)={1}  skipped (below threshold)={2}  trades taken={3}",
                Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.Count * expiries.Count, skippedNoData, skippedBelowThreshold, trades.Count));
            Log("");
            LogCcWindow("ALL", trades);
            LogCcWindow("IS (first 67% by entry date)", isTrades);
            LogCcWindow("OOS (most recent 33% by entry date)", oosTrades);
            Log("");
            Log(string.Format(CultureInfo.InvariantCulture, "vs proven spot-hedged reference: IS +166.4bps t=4.03, OOS +207.4bps t=5.63 (zero funding-cost term).",
                CultureInfo.InvariantCulture));
            Log("This is NOT a reproduction check -- the funding-cost term is a genuinely new economic variable");
            Log("the spot version never had. A materially worse number here than the spot reference is not a bug,");
            Log("it is funding cost eating the basis the spot leg captured for free.");
            Log("==========================================================================================");
            Log("");

            // LAST-30-DAYS SNAPSHOT (explicit ask: what does this look like RIGHT NOW, not just across all
            // history). Not a new trade sample -- entries only happen ~90d before expiry and this edge's
            // hold spans months, so nothing NEW both opens and closes inside a 30-day window. This instead
            // marks-to-now whatever contract is currently trading: premium level today vs 30d ago, and the
            // actual funding accrued over those 30 days on the LONG perp leg.
            Log("---- LAST 30 DAYS (mark-to-now snapshot, not a new closed-trade sample) ----");
            DateTime windowStart = nowUtc.AddDays(-30).Date;
            foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                var perpCandles = LoadPerpDailyKlinesFromCache(baseSymbol);
                if (perpCandles == null || perpCandles.Count == 0) continue;
                var perpByDate = new Dictionary<DateTime, decimal>();
                foreach (var c in perpCandles) perpByDate[DateFromOpenTimeMs(c.OpenTimeMs)] = c.Close;

                // Currently-live contract = nearest expiry still in the future with real (Volume>0) recent data.
                var futureExpiries = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient
                    .GetQuarterlyExpiriesInRange(nowUtc, nowUtc.AddDays(200)).OrderBy(e => e).ToList();
                foreach (var expiry in futureExpiries)
                {
                    string qSym = Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BuildQuarterlyContractSymbol(baseSymbol, expiry);
                    var qCandles = client.GetQuarterlyKlinesFromCache(qSym, "1d");
                    if (qCandles == null) continue;
                    var recentQ = qCandles.Where(c => c.Volume > 0m && DateFromOpenTimeMs(c.OpenTimeMs) >= windowStart)
                        .OrderBy(c => c.OpenTimeMs).ToList();
                    if (recentQ.Count < 2) continue;

                    var startBar = recentQ.First();
                    var endBar = recentQ.Last();
                    DateTime startDate = DateFromOpenTimeMs(startBar.OpenTimeMs);
                    DateTime endDate = DateFromOpenTimeMs(endBar.OpenTimeMs);
                    decimal startPerp, endPerp;
                    if (!perpByDate.TryGetValue(startDate, out startPerp) || startPerp <= 0m) continue;
                    if (!perpByDate.TryGetValue(endDate, out endPerp) || endPerp <= 0m) continue;

                    decimal startPremiumBps = (startBar.Close - startPerp) / startPerp * 10000m;
                    decimal endPremiumBps = (endBar.Close - endPerp) / endPerp * 10000m;

                    var fundingRows = client.GetFundingHistoryFromCache(baseSymbol);
                    long startMs = new DateTimeOffset(startDate, TimeSpan.Zero).ToUnixTimeMilliseconds();
                    long endMs = new DateTimeOffset(endDate, TimeSpan.Zero).ToUnixTimeMilliseconds();
                    decimal windowFundingSum = fundingRows == null ? 0m
                        : fundingRows.Where(p => p.FundingTimeMs > startMs && p.FundingTimeMs <= endMs).Sum(p => p.FundingRate);

                    Log(string.Format(CultureInfo.InvariantCulture,
                        "  {0} ({1}, {2:yyyy-MM-dd}): premium {3:F1}bps -> {4:F1}bps over {5} days | 30d funding accrued (long perp) = {6:F2}bps | days-to-expiry now = {7:F0}",
                        baseSymbol, qSym, expiry, startPremiumBps, endPremiumBps, (endDate - startDate).Days,
                        windowFundingSum * 10000m, (expiry - nowUtc).TotalDays));
                    break; // one currently-live contract per base symbol is enough for the snapshot
                }
            }
            Log("-----------------------------------------------------------------------------");
        }

        // Reads storage/kline_cache/{symbol}_1d.csv (the live perpetual-futures kline cache used by the
        // funding-harvest edge and benchmark) -- deliberately NOT storage/spot_kline_cache, since this
        // command's whole point is the perp-as-hedge substitution. Same 7-column schema as spot/quarterly
        // (openTimeMs,closeTimeMs,open,high,low,close,volume); no existing shared reader for this specific
        // directory, so parsed inline the same way EdgeLibrary.LoadSymbolLiquidityUsd already does.
        private static List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle> LoadPerpDailyKlinesFromCache(string symbol)
        {
            var result = new List<Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle>();
            string path = System.IO.Path.Combine(@"C:\APEX\storage\kline_cache", symbol.ToUpperInvariant() + "_1d.csv");
            if (!System.IO.File.Exists(path)) return result;
            try
            {
                foreach (var line in System.IO.File.ReadLines(path))
                {
                    var parts = line.Split(',');
                    if (parts.Length < 7) continue;
                    long openMs, closeMs; decimal open, high, low, close, vol;
                    if (!long.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out openMs)) continue;
                    if (!long.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out closeMs)) continue;
                    if (!decimal.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out open)) continue;
                    if (!decimal.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out high)) continue;
                    if (!decimal.TryParse(parts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out low)) continue;
                    if (!decimal.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out close)) continue;
                    if (!decimal.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out vol)) continue;
                    result.Add(new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient.BinanceKlineCandle
                    {
                        OpenTimeMs = openMs, CloseTimeMs = closeMs, Open = open, High = high, Low = low, Close = close, Volume = vol
                    });
                }
            }
            catch { }
            return result;
        }

        // edgelib-cashcarry-paper [capitalUsd=100000]
        // READ-ONLY, no orders, no ledger writes -- reports what the CashAndCarry edge would decide RIGHT
        // NOW using live prices, mirroring edgelib-paper's read-only pattern for FundingHarvest. Uses
        // GetActiveQuarterlyContracts (live exchangeInfo) for the currently-listed dated contracts and
        // GetCurrentPrice for both the dated contract's price and the BASE PERP price as the live spot
        // proxy -- this repo has no live spot-ticker method yet, only cached spot klines via
        // backfill-spot-klines/GetSpotKlinesFromCache, which is what the HONEST-MEASUREMENT backtest
        // above uses for the real spot leg. Perp-vs-spot is typically a few bps apart -- an acceptable
        // simplification for this informational-only live snapshot, NOT for the backtest. No PlaceOrder
        // call anywhere in this file.
        private static void RunEdgeLibCashCarryPaperCommand(string[] args)
        {
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(@"C:\APEX\product\configuration\defaults\edge_library.json");
            var carryEdges = lib.Edges.Where(e => e.Enabled && string.Equals(e.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase)).ToList();
            if (carryEdges.Count == 0) { Log("No enabled CashAndCarry edge in config."); return; }

            var client = new Apex.Domains.ExchangeClient.BinanceMainnetReadOnlyClient();
            DateTime nowUtc = DateTime.UtcNow;
            var carryState = new List<Apex.Domains.DecisionKernel.CashAndCarryContractState>();

            Log("================= EDGELIB CASH-AND-CARRY PAPER (read-only, no orders) =================");
            foreach (var baseSymbol in Apex.Domains.DecisionKernel.EdgeLibrary.CashAndCarryUniverse.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                var contracts = client.GetActiveQuarterlyContracts(baseSymbol);
                var spotProxy = client.GetCurrentPrice(baseSymbol); // live perp price used as spot proxy -- see comment above
                if (!spotProxy.Success || spotProxy.Price <= 0m) { Log(string.Format("  {0}: could not fetch live price -- skipping.", baseSymbol)); continue; }

                foreach (var c in contracts.Where(x => x.Success))
                {
                    var qp = client.GetCurrentPrice(c.Symbol);
                    if (!qp.Success || qp.Price <= 0m) { Log(string.Format("  {0}: could not fetch live price -- skipping.", c.Symbol)); continue; }
                    DateTime expiryUtc = c.DeliveryDateMs > 0
                        ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(c.DeliveryDateMs)
                        : DateTime.MaxValue;
                    decimal premiumBps = (qp.Price - spotProxy.Price) / spotProxy.Price * 10000m;
                    double daysToExpiry = expiryUtc == DateTime.MaxValue ? double.NaN : (expiryUtc - nowUtc).TotalDays;
                    Log(string.Format(CultureInfo.InvariantCulture, "  {0} ({1}): quarterlyPx={2}  spotProxyPx={3}  premium={4:F1}bps  daysToExpiry={5:F0}",
                        c.Symbol, c.ContractType, qp.Price, spotProxy.Price, premiumBps, daysToExpiry));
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

            var decisions = lib.Route(new Dictionary<string, decimal>(), carryState);
            List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition> sized = null;
            if (decisions.Count == 0)
            {
                Log("No qualifying entry right now (either no contract inside the entryDaysToExpiry window, or premium below thresholdBps).");
            }
            else
            {
                var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
                { MaxGrossExposurePct = lib.Risk.MaxGrossExposurePct, MaxSingleNotionalPct = lib.Risk.MaxSingleNotionalPct, MaxConcurrent = lib.Risk.MaxConcurrent };
                decimal capital = args.Length > 1 ? decimal.Parse(args[1], CultureInfo.InvariantCulture) : 100000m;
                sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capital, riskCfg);
                foreach (var s in sized)
                    Log(string.Format(CultureInfo.InvariantCulture, "  WOULD ENTER: SHORT {0} + LONG {1} spot, notional ${2:N0} (informational only -- no order placed)",
                        s.Symbol, s.Symbol.Split('_')[0], s.NotionalUsd));
            }
            Log("=========================================================================================");
            AppendCashCarrySignalSnapshot(carryState, sized);
        }

        // Lightweight, append-only forward-evidence trail for the CashAndCarry satellite edge, which
        // (deliberately, per repository guidelines) has no full stateful paper ledger -- its convergence claim is
        // structural (guaranteed by exchange settlement), not statistical, so a full open/closed
        // position tracker was judged low value for ~4 trades/year. This just records what the edge
        // saw and would have done each time this command runs, so a "did the premium actually converge
        // as predicted by settlement" spot-check is possible later without having captured nothing at
        // all. Purely additive -- does not touch ledger.json or any FundingHarvest state.
        private static void AppendCashCarrySignalSnapshot(List<Apex.Domains.DecisionKernel.CashAndCarryContractState> carryState, List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition> sized)
        {
            try
            {
                string dir = @"C:\APEX\storage\paper_edgelib";
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "cashcarry_signal_log.jsonl");
                var sb = new System.Text.StringBuilder();
                sb.Append("{\"asOfUtc\":\"").Append(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)).Append("\",\"contracts\":[");
                var list = carryState ?? new List<Apex.Domains.DecisionKernel.CashAndCarryContractState>();
                for (int i = 0; i < list.Count; i++)
                {
                    var c = list[i];
                    decimal premiumBps = c.SpotPrice > 0m ? (c.QuarterlyPrice - c.SpotPrice) / c.SpotPrice * 10000m : 0m;
                    string daysToExpiryStr = ((c.ExpiryUtc - c.AsOfUtc).TotalDays).ToString("F2", CultureInfo.InvariantCulture);
                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        "{{\"symbol\":\"{0}\",\"quarterlySymbol\":\"{1}\",\"expiryUtc\":\"{2}\",\"quarterlyPrice\":{3},\"spotPrice\":{4},\"premiumBps\":{5},\"daysToExpiry\":{6}}}",
                        c.Symbol, c.QuarterlySymbol, c.ExpiryUtc.ToString("o", CultureInfo.InvariantCulture), c.QuarterlyPrice, c.SpotPrice, premiumBps, daysToExpiryStr));
                    if (i < list.Count - 1) sb.Append(",");
                }
                sb.Append("],\"wouldEnter\":[");
                var sizedList = sized ?? new List<Apex.Domains.DecisionKernel.EdgeLibrary.SizedPosition>();
                for (int i = 0; i < sizedList.Count; i++)
                {
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "{{\"symbol\":\"{0}\",\"notionalUsd\":{1}}}", sizedList[i].Symbol, sizedList[i].NotionalUsd));
                    if (i < sizedList.Count - 1) sb.Append(",");
                }
                sb.Append("]}");
                System.IO.File.AppendAllText(path, sb.ToString() + Environment.NewLine);
            }
            catch { }
        }

        // telegram-snapshot
        // Read-only: builds one small, plain JSON file describing the CURRENT EdgeLibrary system
        // (funding-harvest paper track, cash-and-carry satellite's latest signal, an honest
        // backtest-vs-paper reference panel, and the real mainnet lock state) for the Telegram Mini App
        // to fetch. See EdgeLibraryTelegramSnapshotBuilder.cs for the exact shape. Reads only already-
        // written files under storage/paper_edgelib, storage/edgelib_backtest_trades, and
        // runtime/live/<mode>/SYSTEM_STATE.json; writes exactly one new file
        // (runtime/live/<mode>/telegram_snapshot.json). No orders, no ledger writes, no state mutation
        // of anything the trading system itself owns.
        private static void RunTelegramSnapshotCommand(Composition composition, string[] args)
        {
            string paperLedgerDir = @"C:\APEX\storage\paper_edgelib";
            string backtestTradesDir = @"C:\APEX\storage\edgelib_backtest_trades";
            string runtimeLiveRoot = composition.Paths.RuntimeLiveRoot;
            string outputPath = System.IO.Path.Combine(runtimeLiveRoot, "telegram_snapshot.json");

            var result = Apex.Domains.ExternalIntegration.EdgeLibraryTelegramSnapshotBuilder.BuildAndWrite(
                paperLedgerDir, backtestTradesDir, runtimeLiveRoot, outputPath);

            if (result.Success)
                Log("TELEGRAM SNAPSHOT written: " + result.OutputPath + " (" + result.Summary + ")");
            else
                Log("TELEGRAM SNAPSHOT FAILED: " + result.Error);
        }

        private static string GetVal(Dictionary<string, object> dict, string key)
        {
            if (dict != null && dict.ContainsKey(key))
            {
                var val = dict[key];
                return val != null ? val.ToString() : "null";
            }
            return "UNKNOWN";
        }


        // operator backfill-liquidations [symbol|all] [fromDate=2022-01-01]
        // Загружает daily агрегаты Coinalyze по ВСЕМ числам без API-ключа.
        private static void RunBackfillLiquidationsCommand(string[] args)
        {
            string target = args.Length > 1 ? args[1] : "all";
            string fromDateStr = args.Length > 2 ? args[2] : "2022-01-01";

            Log("backfill-liquidations: Starting Python Coinalyze free all-days backfiller...");
            string scriptPath = @"C:\APEX\scratch\liquidation_coinalyze_free_all.py";
            if (!System.IO.File.Exists(scriptPath))
            {
                Log("ERROR: Python script not found at " + scriptPath);
                return;
            }

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName  = @"C:\Users\tanki\AppData\Local\Python\pythoncore-3.14-64\python.exe",
                    Arguments = string.Format("\"{0}\" --symbol {1} --from-date {2}", scriptPath, target, fromDateStr),
                    UseShellExecute = false,
                };
                var proc = System.Diagnostics.Process.Start(psi);
                proc.WaitForExit();
                Log("backfill-liquidations: Completed with exit code " + proc.ExitCode);
            }
            catch (Exception ex)
            {
                Log("backfill-liquidations: Failed to run Python: " + ex.Message);
            }
        }

        // operator tardis-liquidations [symbol|all] [years=2024,2025]
        // Скачивает бесплатную HFT-историю ликвидаций за 1-е числа месяцев с Tardis.dev.
        // Не требует API-ключей.
        private static void RunTardisLiquidationsCommand(string[] args)
        {
            string target = args.Length > 1 ? args[1] : "all";
            string years = args.Length > 2 ? args[2] : "2024,2025";

            Log("tardis-liquidations: Starting Python Tardis downloader...");
            string scriptPath = @"C:\APEX\scratch\liquidation_tardis_downloader.py";
            if (!System.IO.File.Exists(scriptPath))
            {
                Log("ERROR: Python script not found at " + scriptPath);
                return;
            }

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName  = @"C:\Users\tanki\AppData\Local\Python\pythoncore-3.14-64\python.exe",
                    Arguments = string.Format("\"{0}\" --symbols {1} --years {2}", scriptPath, target, years),
                    UseShellExecute = false,
                };
                var proc = System.Diagnostics.Process.Start(psi);
                proc.WaitForExit();
                Log("tardis-liquidations: Completed with exit code " + proc.ExitCode);
            }
            catch (Exception ex)
            {
                Log("tardis-liquidations: Failed to run Python: " + ex.Message);
            }
        }

        // operator liquidation-collector
        // Запускает live WebSocket сборщик ликвидаций в фоновом Python-процессе.
        private static void RunLiquidationCollectorCommand(string[] args)
        {
            Log("liquidation-collector: Starting Python WebSocket collector subprocess...");
            string scriptPath = @"C:\APEX\scratch\liquidation_ws_collector.py";
            if (!System.IO.File.Exists(scriptPath))
            {
                Log("ERROR: Python script not found at " + scriptPath);
                return;
            }

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName  = @"C:\Users\tanki\AppData\Local\Python\pythoncore-3.14-64\python.exe",
                    Arguments = @"C:\APEX\scratch\liquidation_ws_collector.py",
                    UseShellExecute = true,
                };
                var proc = System.Diagnostics.Process.Start(psi);
                Log("liquidation-collector: Subprocess started successfully (PID " + proc.Id + "). Logs -> C:\\APEX\\scratch\\liquidation_collector.log");
            }
            catch (Exception ex)
            {
                Log("liquidation-collector: Failed to launch Python: " + ex.Message);
            }
        }

    }
}

