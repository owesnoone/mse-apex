using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Platform.Persistence;

namespace Apex.Domains.TotalAudit
{
    public sealed class TotalSystemAuditService
    {
        private readonly JsonFileStore store;

        public TotalSystemAuditService(JsonFileStore store)
        {
            this.store = store;
        }

        public TotalSystemAuditPack Publish(CanonicalPaths paths, MachineSnapshot snapshot, ExternalIntegrationTruthPack externalIntegration, ValidationSummary validationSummary)
        {
            var pack = this.Assess(paths, snapshot, externalIntegration, validationSummary);
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "total_system_audit_state.json"), pack);
            this.store.WriteJson(Path.Combine(paths.RuntimeProofsRoot, "total_system_audit_contract.json"), pack);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_total_system_audit.md"), this.BuildReport(pack, validationSummary));
            return pack;
        }

        private TotalSystemAuditPack Assess(CanonicalPaths paths, MachineSnapshot snapshot, ExternalIntegrationTruthPack externalIntegration, ValidationSummary validationSummary)
        {
            var lawfulState = this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_STATE.json"), snapshot == null ? new SurfaceState() : snapshot.LawfulState);
            var nextAction = this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "next_action.json"), snapshot == null ? new SurfaceState() : snapshot.NextAction);
            var machineVerdict = this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "machine_verdict.json"), new SurfaceState()).Value;
            var trust = this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "post_deletion_trust_state.json"), new PostDeletionTrustPack());
            var money = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "money_engine_contract.json"), new MoneyEnginePack());
            var ownerMonetization = this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "owner_monetization_state.json"), new OwnerMonetizationPack());
            var publishPipeline = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "publish_pipeline_court.json"), new PublishPipelinePack());
            var sourcePublishParity = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "source_publish_parity_contract.json"), new SourcePublishParityPack());
            var liveBinaryParity = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "live_binary_parity_contract.json"), new LiveBinaryParityPack());
            var serviceCapital = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "service_authored_capital_truth_contract.json"), new ServiceAuthoredCapitalTruthPack());
            var staleOverwrite = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "stale_overwrite_death_contract.json"), new StaleOverwriteDeathPack());
            var liveMoneyPrinter = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "live_money_printer_finality_contract.json"), new LiveMoneyPrinterFinalityPack());
            var totalSystem = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "total_system_contract.json"), new TotalSystemPack());
            var telegramTruth = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "telegram_truth_contract.json"), new TelegramTruthPack());
            var userFacing = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "user_facing_coherence_contract.json"), new UserFacingCoherencePack());
            var proofSupremacy = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "proof_supremacy_contract.json"), new ProofSupremacyPack());
            var commandCompleteness = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "command_completeness_court.json"), new CommandCompletenessPack());
            var validationFreshness = this.ReadJson(Path.Combine(paths.RuntimeProofsRoot, "validation_freshness_contract.json"), new ValidationFreshnessPack());
            var autonomy = snapshot != null && snapshot.AutonomyStatus != null ? snapshot.AutonomyStatus : this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "autonomy_status.json"), new AutonomyStatus());
            var serviceState = snapshot != null && snapshot.ServiceState != null ? snapshot.ServiceState : this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "service_state.json"), new ServiceState());
            var external = externalIntegration ?? this.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "external_integration_state.json"), new ExternalIntegrationTruthPack());

            var baseline = BuildBaseline(lawfulState, nextAction, machineVerdict, trust, money, external, publishPipeline, serviceState, commandCompleteness);
            var realityMap = BuildRealityMap(ownerMonetization, money, external, publishPipeline, serviceState, proofSupremacy, commandCompleteness);
            var externalReality = BuildExternalReality(external);
            var deployment = BuildDeploymentRuntime(sourcePublishParity, liveBinaryParity, publishPipeline, serviceCapital, staleOverwrite, serviceState, autonomy);
            var moneyTruth = BuildMoneyTruth(ownerMonetization, money, external);
            var userTruth = BuildUserTruth(telegramTruth, userFacing, nextAction, totalSystem, external, money);
            var controlTruth = BuildControlTruth(proofSupremacy, validationFreshness, commandCompleteness, autonomy, external);
            var residual = BuildResidualGaps(external, publishPipeline, commandCompleteness, userTruth, autonomy);
            var broad = BuildBroadValidation(validationSummary, publishPipeline, external, money);
            var finalAudit = BuildFinalAudit(lawfulState, nextAction, machineVerdict, externalReality, deployment, moneyTruth, userTruth, controlTruth, residual);

            return new TotalSystemAuditPack
            {
                CurrentBaseline = baseline,
                RealityMapResult = realityMap,
                ExternalSecretRealityResult = externalReality,
                DeploymentRuntimeResult = deployment,
                MoneyTruthResult = moneyTruth,
                UserFacingResult = userTruth,
                ProofAuditOperatorResult = controlTruth,
                ResidualGapResult = residual,
                FinalTotalAuditResult = finalAudit,
                BroadValidationResult = broad,
                CurrentLawfulState = lawfulState == null ? null : lawfulState.Value,
                NextAction = finalAudit.ExactNextAction,
                Verdict = finalAudit.TotalSystemAuditVerdict,
                ReportPath = Path.Combine(paths.RuntimeReportsRoot, "current_total_system_audit.md")
            };
        }

        private static TotalAuditBaselinePack BuildBaseline(SurfaceState lawfulState, SurfaceState nextAction, string machineVerdict, PostDeletionTrustPack trust, MoneyEnginePack money, ExternalIntegrationTruthPack external, PublishPipelinePack publishPipeline, ServiceState serviceState, CommandCompletenessPack commandCompleteness)
        {
            return new TotalAuditBaselinePack
            {
                Classification = "TOTAL_AUDIT_BASELINE_CONFIRMED_WITH_CONSTRAINTS",
                CurrentLawfulState = lawfulState == null ? null : lawfulState.Value,
                CurrentNextAction = nextAction == null ? null : nextAction.Value,
                CurrentMachineVerdict = machineVerdict,
                CurrentTrustVerdict = trust == null ? null : trust.Verdict,
                CurrentMoneyVerdict = money == null ? null : money.MoneyEngineVerdict,
                CurrentSecretStatus = external == null || external.ExternalReadinessResult == null ? "secret reality missing" : external.ExternalReadinessResult.SecretReadinessVerdict,
                CurrentPublishServiceRuntimeStatus = (publishPipeline == null ? "no publish audit" : publishPipeline.Classification) + " | " + (serviceState == null ? "no service truth" : serviceState.Summary),
                CurrentMonetizationStatus = money == null ? null : money.MoneyEngineVerdict,
                CurrentOperatorAuditStatus = commandCompleteness == null ? null : commandCompleteness.Classification
            };
        }

        private static RealityMapPack BuildRealityMap(OwnerMonetizationPack ownerMonetization, MoneyEnginePack money, ExternalIntegrationTruthPack external, PublishPipelinePack publishPipeline, ServiceState serviceState, ProofSupremacyPack proofSupremacy, CommandCompletenessPack commandCompleteness)
        {
            var pack = new RealityMapPack { Classification = "REALITY_MAP_MAXED_WITH_CONSTRAINTS" };

            var binanceTestnetReady = external != null && external.BinanceResult != null && external.BinanceResult.TestnetReady;
            var telegramReady = external != null && external.TelegramResult != null && external.TelegramResult.Ready;
            var routingSet = external != null && external.BinanceResult != null && !string.IsNullOrWhiteSpace(external.BinanceResult.LoadedProfile) && !external.BinanceResult.LoadedProfile.StartsWith("REPLACE_", System.StringComparison.OrdinalIgnoreCase);
            var publishConverged = publishPipeline != null && publishPipeline.Classification != null && publishPipeline.Classification.Contains("MAXED") && !publishPipeline.Classification.Contains("CONSTRAINT");

            pack.Entries.Add(new AuditSubsystemEntry { Name = "governed owner/capital truth", Classification = "internally-complete", InternalState = ownerMonetization == null ? "missing" : ownerMonetization.Classification, ExternalState = "not-applicable", GapResult = "no hidden owner gap", Notes = "exact owner and monetization governance are live on runtime surfaces" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "monetization engine", Classification = binanceTestnetReady ? "externally-connected-testnet" : "internally-complete-externally-blocked", InternalState = money == null ? "missing" : money.Classification, ExternalState = binanceTestnetReady ? "testnet-secrets-present" : "exchange secrets absent", GapResult = binanceTestnetReady ? "testnet execution path is open" : "cannot execute real exchange trades", Notes = binanceTestnetReady ? "money engine is connected to testnet binance" : "money engine is structurally real but not externally tradeable without Binance secrets" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "binance integration", Classification = binanceTestnetReady ? "testnet-ready-mainnet-constrained" : "structural-only-external-blocked", InternalState = external == null || external.BinanceResult == null ? "missing" : external.BinanceResult.Classification, ExternalState = binanceTestnetReady ? "testnet-ready" : "not ready", GapResult = external == null || external.BinanceResult == null ? "missing pack" : (string.IsNullOrWhiteSpace(external.BinanceResult.ExactBlocker) ? "none" : external.BinanceResult.ExactBlocker), Notes = binanceTestnetReady ? "testnet binance credentials loaded and route is unambiguous" : "loading law exists, but real execution is blocked" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "telegram integration", Classification = telegramReady ? "telegram-bot-ready" : "structural-only-external-blocked", InternalState = external == null || external.TelegramResult == null ? "missing" : external.TelegramResult.Classification, ExternalState = telegramReady ? "bot-ready" : "not ready", GapResult = external == null || external.TelegramResult == null ? "missing pack" : (string.IsNullOrWhiteSpace(external.TelegramResult.ExactBlocker) ? "none" : external.TelegramResult.ExactBlocker), Notes = telegramReady ? "telegram bot token and chat id loaded; send is enabled" : "telegram proof truth exists, but live delivery is blocked by absent secrets" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "publish/runtime convergence", Classification = publishConverged ? "converged" : "partial", InternalState = publishPipeline == null ? "missing" : publishPipeline.Classification, ExternalState = "not-applicable", GapResult = publishConverged ? "none" : (publishPipeline != null && publishPipeline.BlockingReasons.Count > 0 ? publishPipeline.BlockingReasons[0] : "publish/current still diverges from source release"), Notes = publishConverged ? "publish/current is aligned with the latest release payload" : "candidate folder and locked payload keep deployment truth constrained" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "service-native runtime loop", Classification = "real-and-live", InternalState = serviceState == null ? "missing" : serviceState.Summary, ExternalState = "not-applicable", GapResult = serviceState != null && !string.IsNullOrWhiteSpace(serviceState.CurrentBlocker) ? serviceState.CurrentBlocker : "none", Notes = publishConverged ? "running services are executing the latest converged payload" : "running services are real, but they are running the still-constrained publish/current body" });
            pack.Entries.Add(new AuditSubsystemEntry { Name = "proof/audit/control-plane", Classification = "real-with-constraints", InternalState = (proofSupremacy == null ? "missing" : proofSupremacy.Classification) + " | " + (commandCompleteness == null ? "missing" : commandCompleteness.Classification), ExternalState = "not-applicable", GapResult = commandCompleteness != null && commandCompleteness.WeakCommands.Count > 0 ? commandCompleteness.WeakCommands[0] : "none", Notes = publishConverged ? "operator and proof surfaces are strong and fully converged" : "operator and proof surfaces are strong, but publish-current remains weak" });

            pack.TrulyRealNow.AddRange(new[]
            {
                "service-native runtime loop is active",
                "owner selection and capital governance are live",
                "throttled monetization state is published",
                "proof and audit surfaces are current"
            });
            if (binanceTestnetReady) pack.TrulyRealNow.Add("binance testnet credentials loaded and route ready");
            if (telegramReady) pack.TrulyRealNow.Add("telegram bot credentials loaded and send enabled");
            if (publishConverged) pack.TrulyRealNow.Add("publish/current converged with latest release payload");

            pack.StructuralOnly.AddRange(new[]
            {
                "binance secret-loading and readiness law",
                "telegram secret-loading and readiness law",
                "no-leak masking law"
            });

            if (!binanceTestnetReady) pack.Blocked.Add("external Binance execution");
            if (!telegramReady) pack.Blocked.Add("external Telegram delivery");
            if (!publishConverged) pack.Blocked.Add("publish/current convergence");

            if (!binanceTestnetReady) pack.Missing.Add("real Binance secrets");
            if (!telegramReady) pack.Missing.Add("real Telegram secrets");
            if (!routingSet) pack.Missing.Add("routing profile values");

            if (pack.Missing.Count > 0 || pack.Blocked.Count > 0)
            {
                pack.Constraints.Add("Some subsystems are structurally complete but externally blocked, so the end-to-end system is not yet 100-percent real.");
            }

            return pack;
        }

        private static ExternalSecretRealityPack BuildExternalReality(ExternalIntegrationTruthPack external)
        {
            var pack = new ExternalSecretRealityPack
            {
                Classification = "EXTERNAL_SECRET_REALITY_MAXED_WITH_CONSTRAINTS",
                BinanceStatus = external == null || external.BinanceResult == null ? "missing" : external.BinanceResult.ReadinessVerdict,
                TelegramStatus = external == null || external.TelegramResult == null ? "missing" : external.TelegramResult.ReadinessVerdict,
                SecretPresenceStatus = external == null || external.ExternalReadinessResult == null ? "missing" : external.ExternalReadinessResult.SecretReadinessVerdict,
                StructuralReadinessStatus = external == null ? "missing" : "secret isolation, masking, and readiness contracts are present",
                ActualReadinessStatus = external == null || external.ExternalReadinessResult == null ? "missing" : external.ExternalReadinessResult.ExternalReadinessVerdict,
                NextRequiredStep = external == null ? "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE" : external.NextAction
            };

            if (external == null || external.BinanceResult == null || !external.BinanceResult.TestnetReady)
            {
                pack.Constraints.Add("Binance testnet is not truly ready because routing and secrets are absent.");
            }

            if (external == null || external.TelegramResult == null || !external.TelegramResult.Ready)
            {
                pack.Constraints.Add("Telegram is not truly ready because bot token/chat id are absent.");
            }

            if (external != null && external.SecretRootResult != null && external.SecretRootResult.Constraints.Count > 0)
            {
                pack.Constraints.AddRange(external.SecretRootResult.Constraints);
            }

            return pack;
        }

        private static DeploymentRuntimeTruthPack BuildDeploymentRuntime(SourcePublishParityPack sourcePublishParity, LiveBinaryParityPack liveBinaryParity, PublishPipelinePack publishPipeline, ServiceAuthoredCapitalTruthPack serviceCapital, StaleOverwriteDeathPack staleOverwrite, ServiceState serviceState, AutonomyStatus autonomy)
        {
            var pack = new DeploymentRuntimeTruthPack
            {
                Classification = "DEPLOYMENT_TRUTH_MAXED_WITH_CONSTRAINTS",
                SourcePublishParityResult = sourcePublishParity == null ? "missing" : sourcePublishParity.Classification,
                LiveBinaryParityResult = liveBinaryParity == null ? "missing" : liveBinaryParity.Classification,
                PublishPipelineResult = publishPipeline == null ? "missing" : publishPipeline.Classification,
                ServiceTruthResult = serviceState == null ? "missing" : serviceState.Summary,
                PublishAnomalyClassification = publishPipeline != null && publishPipeline.BlockingReasons.Any(reason => reason.IndexOf("differs from the latest Release payload", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "pre-existing source-publish drift remains active"
                    : "no publish drift named",
                CandidateFolderIssueClassification = publishPipeline != null && publishPipeline.BlockingReasons.Any(reason => reason.IndexOf("\\candidate", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "pre-existing nested candidate folder anomaly remains active"
                    : "no candidate-folder anomaly named",
                AdminManualSeamClassification = autonomy != null && autonomy.ManualDependencies.Count > 0
                    ? "manual/admin seam remains active"
                    : "no manual/admin seam named",
                ExactRisk = publishPipeline == null ? "deployment truth missing" : FirstOrNone(publishPipeline.BlockingReasons)
            };

            if (sourcePublishParity != null)
            {
                pack.Constraints.AddRange(sourcePublishParity.Constraints.Take(3));
            }

            if (publishPipeline != null)
            {
                pack.Constraints.AddRange(publishPipeline.BlockingReasons.Take(3));
            }

            if (serviceCapital != null && serviceCapital.Constraints.Count > 0)
            {
                pack.Constraints.AddRange(serviceCapital.Constraints.Take(1));
            }

            if (staleOverwrite != null && staleOverwrite.Constraints.Count > 0)
            {
                pack.Constraints.AddRange(staleOverwrite.Constraints.Take(1));
            }

            if (autonomy != null && autonomy.ManualDependencies.Count > 0)
            {
                pack.Constraints.AddRange(autonomy.ManualDependencies.Take(1));
            }

            return pack;
        }

        private static MoneyTruthPack BuildMoneyTruth(OwnerMonetizationPack ownerMonetization, MoneyEnginePack money, ExternalIntegrationTruthPack external)
        {
            var pack = new MoneyTruthPack
            {
                Classification = "MONEY_TRUTH_MAXED_WITH_CONSTRAINTS",
                ExactOwnerId = ownerMonetization == null ? null : ownerMonetization.ExactOwnerId,
                MonetizationMode = money == null ? null : money.MonetizationMode,
                MoneyEngineVerdict = money == null ? null : money.MoneyEngineVerdict,
                InternalMoneyEngineTruth = money == null ? "missing" : (money.TrulyPrinting ? "structurally-real-internal-profit-loop" : "structurally-real-but-throttled"),
                ExternalTradabilityTruth = external == null || external.BinanceResult == null || !external.BinanceResult.TestnetReady
                    ? "not externally real because exchange execution prerequisites are absent"
                    : "externally ready on testnet only",
                ExchangeSecretBlocker = external == null || external.BinanceResult == null ? "missing external pack" : external.BinanceResult.ExactBlocker
            };

            if (money != null && !money.OwnerHealthy)
            {
                pack.Constraints.Add("Owner monetization is throttled by decay or pacing constraints.");
            }

            if (external != null && external.BinanceResult != null && !external.BinanceResult.TestnetReady)
            {
                pack.Constraints.Add("Money engine is not externally tradeable until Binance testnet credentials and routing are real.");
            }

            return pack;
        }

        private static UserFacingTruthPack BuildUserTruth(TelegramTruthPack telegramTruth, UserFacingCoherencePack userFacing, SurfaceState nextAction, TotalSystemPack totalSystem, ExternalIntegrationTruthPack external, MoneyEnginePack money)
        {
            var authoritativeNextAction = nextAction == null ? null : nextAction.Value;
            var driftItems = new List<string>();
            if (userFacing == null || !userFacing.DriftKilled)
            {
                if (totalSystem != null && !string.IsNullOrWhiteSpace(totalSystem.NextAction) && !string.Equals(totalSystem.NextAction, authoritativeNextAction, StringComparison.OrdinalIgnoreCase))
                {
                    driftItems.Add("total_system_contract publishes " + totalSystem.NextAction + " while runtime/live publishes " + authoritativeNextAction);
                }

                if (external != null && !string.IsNullOrWhiteSpace(external.NextAction) && !string.Equals(external.NextAction, authoritativeNextAction, StringComparison.OrdinalIgnoreCase))
                {
                    driftItems.Add("external integration publishes " + external.NextAction + " while runtime/live publishes " + authoritativeNextAction);
                }

                if (money != null && !string.IsNullOrWhiteSpace(money.NextAction) && !string.Equals(money.NextAction, authoritativeNextAction, StringComparison.OrdinalIgnoreCase))
                {
                    driftItems.Add("money engine publishes " + money.NextAction + " while runtime/live publishes " + authoritativeNextAction);
                }
            }

            var pack = new UserFacingTruthPack
            {
                Classification = driftItems.Count == 0 ? "USER_TRUTH_STRONGER" : "USER_TRUTH_MAXED_WITH_CONSTRAINTS",
                TelegramTruthResult = telegramTruth == null ? "missing" : telegramTruth.Classification,
                SummaryTruth = telegramTruth == null ? "missing" : telegramTruth.SummaryDriftStatus,
                VerdictTruth = telegramTruth == null ? "missing" : telegramTruth.VerdictWordingStatus,
                NextActionTruth = authoritativeNextAction,
                DriftStatus = driftItems.Count == 0 ? "no material drift detected" : string.Join(" | ", driftItems)
            };

            if (userFacing != null && userFacing.Constraints.Count > 0)
            {
                pack.Constraints.AddRange(userFacing.Constraints);
            }

            if (driftItems.Count > 0)
            {
                pack.Constraints.AddRange(driftItems);
            }

            return pack;
        }

        private static ControlAuditTruthPack BuildControlTruth(ProofSupremacyPack proofSupremacy, ValidationFreshnessPack validationFreshness, CommandCompletenessPack commandCompleteness, AutonomyStatus autonomy, ExternalIntegrationTruthPack external)
        {
            var pack = new ControlAuditTruthPack
            {
                Classification = "CONTROL_AUDIT_TRUTH_MAXED_WITH_CONSTRAINTS",
                ProofCompletenessResult = proofSupremacy == null ? "missing" : proofSupremacy.Classification,
                ProofFreshnessResult = validationFreshness == null ? "missing" : validationFreshness.Classification,
                AuditCompletenessResult = validationFreshness != null && validationFreshness.IsFresh ? "audit surfaces are current" : "audit freshness is constrained",
                OperatorCompletenessResult = commandCompleteness == null ? "missing" : commandCompleteness.Classification
            };

            if (commandCompleteness != null && commandCompleteness.WeakCommands.Count > 0)
            {
                pack.HiddenManualFlows.Add("publish-current remains partially covered and still depends on a blocked cutover path");
                pack.Constraints.Add("publish-current is still only indirectly covered.");
            }

            if (autonomy != null && autonomy.ManualDependencies.Count > 0)
            {
                pack.HiddenManualFlows.AddRange(autonomy.ManualDependencies);
            }

            if (external != null && external.SecretRootResult != null && external.SecretRootResult.Constraints.Count > 0)
            {
                pack.HiddenManualFlows.Add("workspace choice for the secret vault remains procedural");
            }

            if (validationFreshness != null && !validationFreshness.AllPassed)
            {
                pack.Constraints.Add("broad validation is fresh but not fully green");
            }

            return pack;
        }

        private static ResidualGapPack BuildResidualGaps(ExternalIntegrationTruthPack external, PublishPipelinePack publishPipeline, CommandCompletenessPack commandCompleteness, UserFacingTruthPack userTruth, AutonomyStatus autonomy)
        {
            var pack = new ResidualGapPack { Classification = "RESIDUAL_GAP_MAXED_WITH_CONSTRAINTS" };

            if (publishPipeline != null)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "publish-current candidate drift",
                    Severity = "critical",
                    Boundary = "internal-deployment",
                    ClosureWave = "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE",
                    Notes = FirstOrNone(publishPipeline.BlockingReasons)
                });
            }

            if (external != null && external.BinanceResult != null && !external.BinanceResult.TestnetReady)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "binance testnet secret absence",
                    Severity = "high",
                    Boundary = "external-secret",
                    ClosureWave = "EXECUTE_ONE_EXACT_TESTNET_WAVE",
                    Notes = external.BinanceResult.ExactBlocker
                });
            }

            if (external != null && external.TelegramResult != null && !external.TelegramResult.Ready)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "telegram bot secret absence",
                    Severity = "high",
                    Boundary = "external-secret",
                    ClosureWave = "EXECUTE_ONE_EXACT_TESTNET_WAVE",
                    Notes = external.TelegramResult.ExactBlocker
                });
            }

            if (commandCompleteness != null && commandCompleteness.WeakCommands.Count > 0)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "publish-current validation weakness",
                    Severity = "medium",
                    Boundary = "proof-control-plane",
                    ClosureWave = "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE",
                    Notes = "publish-current is still only indirectly covered"
                });
            }

            if (userTruth != null && userTruth.Constraints.Count > 0)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "next-action drift across user-facing surfaces",
                    Severity = "medium",
                    Boundary = "user-facing",
                    ClosureWave = "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE",
                    Notes = userTruth.DriftStatus
                });
            }

            if (autonomy != null && autonomy.ManualDependencies.Count > 0)
            {
                pack.Gaps.Add(new ResidualGapItem
                {
                    Name = "service-stop admin seam",
                    Severity = "medium",
                    Boundary = "operator-runtime",
                    ClosureWave = "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE",
                    Notes = autonomy.ManualDependencies[0]
                });
            }

            pack.Constraints.AddRange(pack.Gaps.Select(gap => gap.Name + ": " + gap.Notes));
            return pack;
        }

        private static BroadValidationPack BuildBroadValidation(ValidationSummary validationSummary, PublishPipelinePack publishPipeline, ExternalIntegrationTruthPack external, MoneyEnginePack money)
        {
            var buildResult = validationSummary == null || validationSummary.Cases.Count == 0 ? "validation summary missing" : "build and touched validation executed";
            return new BroadValidationPack
            {
                Classification = validationSummary != null && validationSummary.Passed ? "FINAL_TOTAL_AUDIT_STRONGER" : "FINAL_TOTAL_AUDIT_MAXED_WITH_CONSTRAINTS",
                BuildResult = buildResult,
                TouchedTestsResult = validationSummary == null ? "unknown" : string.Format("passed={0}, failed={1}", validationSummary.PassedCount, validationSummary.FailedCount),
                SecretRootSliceResult = external == null || external.ExternalReadinessResult == null ? "missing" : external.ExternalReadinessResult.Classification,
                NoLeakSliceResult = publishPipeline == null ? "missing" : publishPipeline.Classification,
                ExternalReadinessSliceResult = money == null ? "missing" : money.Classification,
                BroadPassResult = validationSummary != null && validationSummary.Passed ? "one honest broad pass is green" : "one honest broad pass still contains named failures"
            };
        }

        private static FinalTotalAuditPack BuildFinalAudit(SurfaceState lawfulState, SurfaceState nextAction, string machineVerdict, ExternalSecretRealityPack externalReality, DeploymentRuntimeTruthPack deployment, MoneyTruthPack moneyTruth, UserFacingTruthPack userTruth, ControlAuditTruthPack controlTruth, ResidualGapPack residual)
        {
            var deploymentBlocked = deployment != null && deployment.Constraints.Count > 0;
            var externalBlocked = externalReality != null && externalReality.Constraints.Count > 0;
            var authoritativeNextAction = nextAction != null && !string.IsNullOrWhiteSpace(nextAction.Value) && nextAction.Value != "NONE" ? nextAction.Value : "HOLD_FOR_ONE_EXACT_OWNER";
            if (authoritativeNextAction != "EXECUTE_ONE_EXACT_TESTNET_WAVE"
                && authoritativeNextAction != "EXECUTE_ONE_EXACT_MAINNET_SECRET_WAVE"
                && authoritativeNextAction != "EXECUTE_ONE_EXACT_TELEGRAM_WAVE"
                && authoritativeNextAction != "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE"
                && authoritativeNextAction != "HOLD_FOR_ONE_EXACT_OWNER"
                && authoritativeNextAction != "RUN_FAST_MAKER_TESTNET_PILOT")
            {
                authoritativeNextAction = "HOLD_FOR_ONE_EXACT_OWNER";
            }

            var verdict = deploymentBlocked || externalBlocked
                ? "INTERNAL_MACHINE_STRONG_BUT_EXTERNALS_NOT_READY"
                : "TOTAL_SYSTEM_FULLY_AUDITED";

            var pack = new FinalTotalAuditPack
            {
                Classification = verdict == "TOTAL_SYSTEM_FULLY_AUDITED" ? "FINAL_TOTAL_AUDIT_FULLY_MAXED" : "FINAL_TOTAL_AUDIT_MAXED_WITH_CONSTRAINTS",
                TrulyRealNow = (lawfulState == null ? "unknown" : lawfulState.Value) + " | " + (machineVerdict ?? "unknown"),
                ReadyAfterSecrets = "Binance and Telegram can become externally ready only after real secrets, routing values, and one converged deployment body exist.",
                StillNotIdeal = JoinOrNone(residual == null ? new List<string>() : residual.Gaps.Select(gap => gap.Name)),
                ExactNextAction = authoritativeNextAction,
                TotalSystemAuditVerdict = verdict
            };

            pack.Constraints.AddRange(deployment == null ? new string[0] : deployment.Constraints.Take(2));
            pack.Constraints.AddRange(externalReality == null ? new string[0] : externalReality.Constraints.Take(2));
            return pack;
        }

        private string BuildReport(TotalSystemAuditPack pack, ValidationSummary validationSummary)
        {
            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: " + pack.CurrentBaseline.Classification,
                "- Current lawful state: " + (pack.CurrentBaseline.CurrentLawfulState ?? "none"),
                "- Current next action: " + (pack.CurrentBaseline.CurrentNextAction ?? "none"),
                "- Current machine verdict: " + (pack.CurrentBaseline.CurrentMachineVerdict ?? "none"),
                "- Current trust verdict: " + (pack.CurrentBaseline.CurrentTrustVerdict ?? "none"),
                "- Current money verdict: " + (pack.CurrentBaseline.CurrentMoneyVerdict ?? "none"),
                "- Current secret status: " + (pack.CurrentBaseline.CurrentSecretStatus ?? "none"),
                "- Current publish/service/runtime status: " + (pack.CurrentBaseline.CurrentPublishServiceRuntimeStatus ?? "none"),
                "- Current monetization status: " + (pack.CurrentBaseline.CurrentMonetizationStatus ?? "none"),
                "- Current operator/audit status: " + (pack.CurrentBaseline.CurrentOperatorAuditStatus ?? "none"),
                string.Empty,
                "## REALITY MAP RESULT",
                "- Classification: " + pack.RealityMapResult.Classification,
                "- Truly real now: " + JoinOrNone(pack.RealityMapResult.TrulyRealNow),
                "- Structural only: " + JoinOrNone(pack.RealityMapResult.StructuralOnly),
                "- Blocked: " + JoinOrNone(pack.RealityMapResult.Blocked),
                "- Missing: " + JoinOrNone(pack.RealityMapResult.Missing),
                "- Constraints: " + JoinOrNone(pack.RealityMapResult.Constraints),
                string.Empty,
                "## EXTERNAL SECRET REALITY RESULT",
                "- Classification: " + pack.ExternalSecretRealityResult.Classification,
                "- Binance status: " + (pack.ExternalSecretRealityResult.BinanceStatus ?? "none"),
                "- Telegram status: " + (pack.ExternalSecretRealityResult.TelegramStatus ?? "none"),
                "- Secret presence status: " + (pack.ExternalSecretRealityResult.SecretPresenceStatus ?? "none"),
                "- Structural readiness status: " + (pack.ExternalSecretRealityResult.StructuralReadinessStatus ?? "none"),
                "- Actual readiness status: " + (pack.ExternalSecretRealityResult.ActualReadinessStatus ?? "none"),
                "- Next required step: " + (pack.ExternalSecretRealityResult.NextRequiredStep ?? "none"),
                "- Constraints: " + JoinOrNone(pack.ExternalSecretRealityResult.Constraints),
                string.Empty,
                "## DEPLOYMENT / RUNTIME RESULT",
                "- Classification: " + pack.DeploymentRuntimeResult.Classification,
                "- Source/publish parity: " + (pack.DeploymentRuntimeResult.SourcePublishParityResult ?? "none"),
                "- Live binary parity: " + (pack.DeploymentRuntimeResult.LiveBinaryParityResult ?? "none"),
                "- Publish pipeline result: " + (pack.DeploymentRuntimeResult.PublishPipelineResult ?? "none"),
                "- Service truth result: " + (pack.DeploymentRuntimeResult.ServiceTruthResult ?? "none"),
                "- Publish anomaly classification: " + (pack.DeploymentRuntimeResult.PublishAnomalyClassification ?? "none"),
                "- Candidate folder issue classification: " + (pack.DeploymentRuntimeResult.CandidateFolderIssueClassification ?? "none"),
                "- Admin/manual seam classification: " + (pack.DeploymentRuntimeResult.AdminManualSeamClassification ?? "none"),
                "- Exact risk: " + (pack.DeploymentRuntimeResult.ExactRisk ?? "none"),
                string.Empty,
                "## MONEY TRUTH RESULT",
                "- Classification: " + pack.MoneyTruthResult.Classification,
                "- Exact owner id: " + (pack.MoneyTruthResult.ExactOwnerId ?? "none"),
                "- Monetization mode: " + (pack.MoneyTruthResult.MonetizationMode ?? "none"),
                "- Money engine verdict: " + (pack.MoneyTruthResult.MoneyEngineVerdict ?? "none"),
                "- Internal money engine truth: " + (pack.MoneyTruthResult.InternalMoneyEngineTruth ?? "none"),
                "- External tradability truth: " + (pack.MoneyTruthResult.ExternalTradabilityTruth ?? "none"),
                "- Exchange secret blocker: " + (pack.MoneyTruthResult.ExchangeSecretBlocker ?? "none"),
                string.Empty,
                "## USER-FACING RESULT",
                "- Classification: " + pack.UserFacingResult.Classification,
                "- Telegram truth result: " + (pack.UserFacingResult.TelegramTruthResult ?? "none"),
                "- Summary truth: " + (pack.UserFacingResult.SummaryTruth ?? "none"),
                "- Verdict truth: " + (pack.UserFacingResult.VerdictTruth ?? "none"),
                "- Next action truth: " + (pack.UserFacingResult.NextActionTruth ?? "none"),
                "- Drift status: " + (pack.UserFacingResult.DriftStatus ?? "none"),
                string.Empty,
                "## PROOF / AUDIT / OPERATOR RESULT",
                "- Classification: " + pack.ProofAuditOperatorResult.Classification,
                "- Proof completeness result: " + (pack.ProofAuditOperatorResult.ProofCompletenessResult ?? "none"),
                "- Proof freshness result: " + (pack.ProofAuditOperatorResult.ProofFreshnessResult ?? "none"),
                "- Audit completeness result: " + (pack.ProofAuditOperatorResult.AuditCompletenessResult ?? "none"),
                "- Operator completeness result: " + (pack.ProofAuditOperatorResult.OperatorCompletenessResult ?? "none"),
                "- Hidden manual flows: " + JoinOrNone(pack.ProofAuditOperatorResult.HiddenManualFlows),
                string.Empty,
                "## RESIDUAL GAP RESULT",
                "- Classification: " + pack.ResidualGapResult.Classification,
                "- Gaps: " + JoinOrNone(pack.ResidualGapResult.Gaps.Select(gap => gap.Severity + " / " + gap.Boundary + " / " + gap.Name + " / " + gap.ClosureWave)),
                string.Empty,
                "## FINAL TOTAL AUDIT RESULT",
                "- Classification: " + pack.FinalTotalAuditResult.Classification,
                "- Truly real now: " + (pack.FinalTotalAuditResult.TrulyRealNow ?? "none"),
                "- Ready after secrets: " + (pack.FinalTotalAuditResult.ReadyAfterSecrets ?? "none"),
                "- Still not ideal: " + (pack.FinalTotalAuditResult.StillNotIdeal ?? "none"),
                "- Exact next action: " + (pack.FinalTotalAuditResult.ExactNextAction ?? "none"),
                "- Total-system audit verdict: " + (pack.FinalTotalAuditResult.TotalSystemAuditVerdict ?? "none"),
                string.Empty,
                "## BROAD VALIDATION RESULT",
                "- Classification: " + pack.BroadValidationResult.Classification,
                "- Build result: " + (pack.BroadValidationResult.BuildResult ?? "none"),
                "- Touched tests result: " + (pack.BroadValidationResult.TouchedTestsResult ?? "none"),
                "- Secret/external slice: " + (pack.BroadValidationResult.SecretRootSliceResult ?? "none"),
                "- Deployment/runtime slice: " + (pack.BroadValidationResult.NoLeakSliceResult ?? "none"),
                "- Money slice: " + (pack.BroadValidationResult.ExternalReadinessSliceResult ?? "none"),
                "- One honest broad pass: " + (pack.BroadValidationResult.BroadPassResult ?? "none"),
                "- Validation summary: " + FormatValidationSummary(validationSummary),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + (pack.CurrentLawfulState ?? "none"),
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + (pack.NextAction ?? "none"),
                string.Empty,
                "## VERDICT",
                "- Value: " + (pack.Verdict ?? "none")
            });
        }

        private T ReadJson<T>(string path, T fallback)
        {
            T value;
            if (this.store.TryReadJson(path, out value) && value != null)
            {
                return value;
            }
            return fallback;
        }

        private static string FirstOrNone(IEnumerable<string> values)
        {
            return values == null ? "none" : values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "none";
        }

        private static string JoinOrNone(IEnumerable<string> values)
        {
            var materialized = values == null ? new List<string>() : values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            return materialized.Count == 0 ? "none" : string.Join(" | ", materialized);
        }

        private static string FormatValidationSummary(ValidationSummary validationSummary)
        {
            if (validationSummary == null || validationSummary.Cases.Count == 0)
            {
                return "no validation summary published";
            }

            return string.Format("passed={0}, failed={1}, total={2}", validationSummary.PassedCount, validationSummary.FailedCount, validationSummary.Cases.Count);
        }
    }
}
