using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExternalIntegration
{
    public sealed class ExternalIntegrationReadinessService
    {
        private readonly JsonFileStore store;

        public ExternalIntegrationReadinessService(JsonFileStore store)
        {
            this.store = store;
        }

        public ExternalIntegrationTruthPack Publish(CanonicalPaths paths, MachineSnapshot snapshot, ValidationSummary validationSummary)
        {
            var aggregate = this.Assess(paths, snapshot, validationSummary);
            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, "external_integration_state.json"), aggregate);
            this.store.WriteJson(Path.Combine(paths.RuntimeProofsRoot, "external_integration_contract.json"), aggregate);
            this.store.WriteJson(Path.Combine(paths.RuntimeProofsRoot, "no_leak_contract.json"), aggregate.NoLeakResult);
            this.store.WriteText(Path.Combine(paths.RuntimeReportsRoot, "current_external_integration.md"), this.BuildReport(aggregate, snapshot, validationSummary));
            return aggregate;
        }

        private ExternalIntegrationTruthPack Assess(CanonicalPaths paths, MachineSnapshot snapshot, ValidationSummary validationSummary)
        {
            var secretRoot = this.BuildSecretRootPack(paths);
            var templatePack = this.BuildTemplatePack(paths);
            var routing = this.ReadRoutingProfile(paths) ?? new RoutingProfile();
            var overrides = this.ReadOptionalJson(Path.Combine(paths.SecretsRoot, "local", "overrides.json"), new LocalOverridesProfile()) ?? new LocalOverridesProfile();
            var mainnet = this.ReadOptionalJson(Path.Combine(paths.SecretsRoot, "binance", "mainnet.json"), new BinanceSecretProfile()) ?? new BinanceSecretProfile();
            var testnet = this.ReadOptionalJson(Path.Combine(paths.SecretsRoot, "binance", "testnet.json"), new BinanceSecretProfile()) ?? new BinanceSecretProfile();
            var telegram = this.ReadOptionalJson(Path.Combine(paths.SecretsRoot, "telegram", "bot.json"), new TelegramBotProfile()) ?? new TelegramBotProfile();

            var binancePack = this.BuildBinancePack(paths, routing, overrides, mainnet, testnet);
            var telegramPack = this.BuildTelegramPack(paths, routing, overrides, telegram);
            var noLeakPack = this.BuildNoLeakPack(paths, mainnet, testnet, telegram);
            var userInputSafety = this.BuildUserInputSafetyPack(paths);
            var readiness = this.BuildExternalReadinessPack(secretRoot, templatePack, binancePack, telegramPack, noLeakPack);
            var nextAction = snapshot != null && snapshot.NextAction != null && !string.IsNullOrWhiteSpace(snapshot.NextAction.Value) && snapshot.NextAction.Value != "NONE" ? snapshot.NextAction.Value : "HOLD_FOR_ONE_EXACT_OWNER";
            if (nextAction != "EXECUTE_ONE_EXACT_TESTNET_WAVE"
                && nextAction != "EXECUTE_ONE_EXACT_MAINNET_SECRET_WAVE"
                && nextAction != "EXECUTE_ONE_EXACT_TELEGRAM_WAVE"
                && nextAction != "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE"
                && nextAction != "HOLD_FOR_ONE_EXACT_OWNER")
            {
                nextAction = "HOLD_FOR_ONE_EXACT_OWNER";
            }
            var verdict = DetermineVerdict(readiness, noLeakPack, secretRoot);
            var finalTruth = this.BuildFinalTruthPack(readiness, noLeakPack, nextAction, verdict);
            var broadValidation = this.BuildBroadValidationPack(validationSummary, secretRoot, noLeakPack, readiness);

            return new ExternalIntegrationTruthPack
            {
                SecretRootResult = secretRoot,
                TemplateValueResult = templatePack,
                BinanceResult = binancePack,
                TelegramResult = telegramPack,
                NoLeakResult = noLeakPack,
                UserInputSafetyResult = userInputSafety,
                ExternalReadinessResult = readiness,
                FinalTruthResult = finalTruth,
                BroadValidationResult = broadValidation,
                CurrentLawfulState = finalTruth.CanUseRealSecretsSafely
                    ? "externally ready secret-isolated machine"
                    : "internally strong machine with external-secret constraints",
                NextAction = nextAction,
                Verdict = verdict,
                ReportPath = Path.Combine(paths.RuntimeReportsRoot, "current_external_integration.md")
            };
        }

        private SecretRootPack BuildSecretRootPack(CanonicalPaths paths)
        {
            var pack = new SecretRootPack
            {
                CanonicalRoot = Path.Combine(paths.CanonicalRoot, "secrets"),
                EffectiveRoot = paths.SecretsRoot,
                EnvVarLaw = "APEX_SECRETS_ROOT may override the vault root, but only to a path outside product/, source/, tests/, tools/, docs/, publish/, and runtime/.",
                RecommendedWorkspace = paths.ProductRoot,
                WorkspaceIsolationRule = "Open C:\\APEX\\product as the developer workspace; do not open C:\\APEX when editing code beside real secrets.",
                WorkspaceBoundaryRisk = "The vault is outside product/, but workspace-isolation still depends on the editor opening product/ instead of the canonical root."
            };

            pack.ForbiddenLocations.AddRange(new[]
            {
                paths.ProductRoot,
                paths.SourceRoot,
                paths.TestsRoot,
                paths.ToolsRoot,
                paths.DocsRoot,
                paths.PublishRoot,
                paths.RuntimeRoot
            });

            if (!Directory.Exists(paths.SecretsRoot))
            {
                pack.Constraints.Add("Secrets root does not exist yet.");
            }

            if (!string.Equals(paths.SecretsRoot, pack.CanonicalRoot, StringComparison.OrdinalIgnoreCase))
            {
                pack.Constraints.Add("APEX_SECRETS_ROOT override is active; keep it outside the repo body and outside the opened workspace.");
            }

            pack.Constraints.Add("The current law cannot prove which VS Code workspace the owner opened; workspace-isolation remains procedural.");
            pack.Classification = pack.Constraints.Count == 1
                ? "SECRET_ROOT_MAXED_WITH_CONSTRAINTS"
                : pack.Constraints.Count == 0
                    ? "SECRET_ROOT_FULLY_MAXED"
                    : "SECRET_ROOT_STRONGER";
            return pack;
        }

        private TemplateSeparationPack BuildTemplatePack(CanonicalPaths paths)
        {
            var templateRoot = Path.Combine(paths.ConfigurationRoot, "templates");
            var schemaRoot = Path.Combine(paths.ConfigurationRoot, "schemas");
            var pack = new TemplateSeparationPack
            {
                PlaceholderLaw = "Repo templates may contain placeholders only; runtime may publish presence and validity, never secret values.",
                CommitSafetyLaw = "Real secret files live only under the vault root and are ignored by source control.",
                LeakagePreventionLaw = "Templates and schemas stay under product/configuration; real values stay under the external vault."
            };

            pack.TemplateFiles.AddRange(new[]
            {
                Path.Combine(templateRoot, "binance.mainnet.template.json"),
                Path.Combine(templateRoot, "binance.testnet.template.json"),
                Path.Combine(templateRoot, "telegram.bot.template.json"),
                Path.Combine(templateRoot, "routing.profiles.template.json")
            });
            pack.SchemaFiles.AddRange(new[]
            {
                Path.Combine(schemaRoot, "binance_profile.schema.json"),
                Path.Combine(schemaRoot, "telegram_bot.schema.json"),
                Path.Combine(schemaRoot, "routing_profiles.schema.json"),
                Path.Combine(schemaRoot, "local_overrides.schema.json")
            });
            pack.RealSecretFiles.AddRange(new[]
            {
                Path.Combine(paths.SecretsRoot, "binance", "mainnet.json"),
                Path.Combine(paths.SecretsRoot, "binance", "testnet.json"),
                Path.Combine(paths.SecretsRoot, "telegram", "bot.json"),
                Path.Combine(paths.SecretsRoot, "routing", "routing.profiles.json"),
                Path.Combine(paths.SecretsRoot, "local", "overrides.json")
            });

            foreach (var template in pack.TemplateFiles)
            {
                if (!File.Exists(template))
                {
                    pack.Constraints.Add("Missing template: " + template);
                    continue;
                }

                var content = File.ReadAllText(template);
                if (content.IndexOf("REPLACE_", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    pack.Constraints.Add("Template does not advertise placeholder-only semantics: " + template);
                }
            }

            foreach (var schema in pack.SchemaFiles.Where(schema => !File.Exists(schema)))
            {
                pack.Constraints.Add("Missing schema: " + schema);
            }

            pack.Classification = pack.Constraints.Count == 0
                ? "TEMPLATE_SEPARATION_FULLY_MAXED"
                : "TEMPLATE_SEPARATION_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private BinanceSecretPack BuildBinancePack(CanonicalPaths paths, RoutingProfile routing, LocalOverridesProfile overrides, BinanceSecretProfile mainnet, BinanceSecretProfile testnet)
        {
            var effectiveProfile = NormalizeProfile(!string.IsNullOrWhiteSpace(overrides.BinanceProfile) ? overrides.BinanceProfile : routing.BinanceProfile);
            var executionMode = NormalizeExecutionMode(!string.IsNullOrWhiteSpace(overrides.ExecutionMode) ? overrides.ExecutionMode : routing.ExecutionMode);
            var activeProfile = string.Equals(effectiveProfile, "mainnet", StringComparison.OrdinalIgnoreCase) ? mainnet : testnet;
            var pack = new BinanceSecretPack
            {
                MainnetSecretPresent = File.Exists(Path.Combine(paths.SecretsRoot, "binance", "mainnet.json")),
                TestnetSecretPresent = File.Exists(Path.Combine(paths.SecretsRoot, "binance", "testnet.json")),
                MainnetProfileValid = IsValidBinanceProfile(mainnet),
                TestnetProfileValid = IsValidBinanceProfile(testnet),
                LoadedProfile = effectiveProfile,
                ExecutionMode = executionMode,
                DryRun = activeProfile != null && activeProfile.DryRun,
                MainnetReady = IsValidBinanceProfile(mainnet) && string.Equals(mainnet.BaseUrl ?? string.Empty, "https://api.binance.com", StringComparison.OrdinalIgnoreCase),
                TestnetReady = IsValidBinanceProfile(testnet) && (testnet.BaseUrl ?? string.Empty).IndexOf("testnet", StringComparison.OrdinalIgnoreCase) >= 0
            };

            if (string.IsNullOrWhiteSpace(effectiveProfile))
            {
                pack.Constraints.Add("Routing profile does not select mainnet or testnet.");
            }

            if (string.IsNullOrWhiteSpace(executionMode))
            {
                pack.Constraints.Add("Routing profile does not declare dry-run, testnet, or mainnet execution mode.");
            }

            if (!pack.TestnetProfileValid)
            {
                pack.Constraints.Add("Binance testnet credentials are missing or placeholder-only.");
            }

            if (!pack.MainnetProfileValid)
            {
                pack.Constraints.Add("Binance mainnet credentials are missing or placeholder-only.");
            }

            pack.ExactBlocker = pack.Constraints.FirstOrDefault();
            pack.ReadinessVerdict = pack.MainnetReady && pack.TestnetReady
                ? "both binance profiles load lawfully"
                : pack.TestnetReady
                    ? "testnet can load; mainnet still blocked"
                    : "binance credentials are not externally ready";
            pack.Classification = pack.MainnetReady && pack.TestnetReady
                ? "BINANCE_LOADING_FULLY_MAXED"
                : "BINANCE_LOADING_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private TelegramSecretPack BuildTelegramPack(CanonicalPaths paths, RoutingProfile routing, LocalOverridesProfile overrides, TelegramBotProfile telegram)
        {
            var sendEnabled = overrides.TelegramSendEnabled.HasValue
                ? overrides.TelegramSendEnabled.Value
                : routing.TelegramSendEnabled;
            var pack = new TelegramSecretPack
            {
                TokenPresent = File.Exists(Path.Combine(paths.SecretsRoot, "telegram", "bot.json")) && !SecretMasking.IsPlaceholder(telegram.BotToken),
                ChatIdPresent = File.Exists(Path.Combine(paths.SecretsRoot, "telegram", "bot.json")) && !SecretMasking.IsPlaceholder(telegram.ChatId),
                ProfileValid = IsValidTelegramProfile(telegram),
                SendEnabled = sendEnabled && telegram.SendEnabled,
                Ready = IsValidTelegramProfile(telegram) && sendEnabled && telegram.SendEnabled
            };

            if (!pack.ProfileValid)
            {
                pack.Constraints.Add("Telegram bot token or chat id is missing or placeholder-only.");
            }

            if (!pack.SendEnabled)
            {
                pack.Constraints.Add("Telegram send is disabled by routing or bot profile law.");
            }

            pack.ExactBlocker = pack.Constraints.FirstOrDefault();
            pack.ReadinessVerdict = pack.Ready ? "telegram bot can send once the owner executes a lawful connectivity wave" : "telegram delivery is not externally ready";
            pack.Classification = pack.Ready ? "TELEGRAM_LOADING_FULLY_MAXED" : "TELEGRAM_LOADING_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private NoLeakPack BuildNoLeakPack(CanonicalPaths paths, BinanceSecretProfile mainnet, BinanceSecretProfile testnet, TelegramBotProfile telegram)
        {
            var sensitiveValues = new[]
            {
                mainnet == null ? null : mainnet.ApiKey,
                mainnet == null ? null : mainnet.ApiSecret,
                testnet == null ? null : testnet.ApiKey,
                testnet == null ? null : testnet.ApiSecret,
                telegram == null ? null : telegram.BotToken,
                telegram == null ? null : telegram.ChatId
            }.Where(value => !SecretMasking.IsPlaceholder(value)).ToList();

            var pack = new NoLeakPack
            {
                SafeExceptionLaw = "Exceptions are masked before they enter bounded logs.",
                SafeLoggingLaw = "Bounded logs redact known secret field names and token-like patterns.",
                ProofReportSafetyLaw = "Proofs, reports, live surfaces, and exports publish presence/validity only."
            };

            pack.LeakPathsKilled.AddRange(new[]
            {
                "product/source",
                "product/tests",
                "product/tools",
                "product/docs",
                "product/publish",
                "runtime/live",
                "runtime/proofs",
                "runtime/reports",
                "runtime/exports",
                "runtime/logs"
            });
            pack.MaskedSurfaces.AddRange(new[]
            {
                Path.Combine(paths.RuntimeLogsRoot, "launcher", "current.log"),
                Path.Combine(paths.RuntimeLogsRoot, "launcher", "error.log"),
                Path.Combine(paths.RuntimeLogsRoot, "services", "current.log"),
                Path.Combine(paths.RuntimeReportsRoot, "current_external_integration.md"),
                Path.Combine(paths.RuntimeProofsRoot, "external_integration_contract.json")
            });

            foreach (var root in EnumerateLeakRoots(paths))
            {
                foreach (var leak in FindLeaks(root, sensitiveValues))
                {
                    pack.DetectedLeaks.Add(leak);
                }
            }

            pack.ZeroLeakLawTrue = pack.DetectedLeaks.Count == 0;
            if (!pack.ZeroLeakLawTrue)
            {
                pack.Constraints.Add("One or more forbidden surfaces still contain secret values.");
            }

            pack.Classification = pack.ZeroLeakLawTrue ? "NO_LEAK_FULLY_MAXED" : "NO_LEAK_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private UserInputSafetyPack BuildUserInputSafetyPack(CanonicalPaths paths)
        {
            var pack = new UserInputSafetyPack
            {
                WhereToPaste = string.Join(" | ", new[]
                {
                    Path.Combine(paths.SecretsRoot, "binance", "testnet.json"),
                    Path.Combine(paths.SecretsRoot, "binance", "mainnet.json"),
                    Path.Combine(paths.SecretsRoot, "telegram", "bot.json"),
                    Path.Combine(paths.SecretsRoot, "routing", "routing.profiles.json"),
                    Path.Combine(paths.SecretsRoot, "local", "overrides.json")
                }),
                HowToEdit = "Close any C:\\APEX workspace, open C:\\APEX\\product only, then edit the vault files with a plain editor such as Notepad.",
                SecretWorkspaceGuidance = "Keep secrets outside product/ and do not open C:\\APEX as the workspace root while secrets are present.",
                AclGuidance = "Grant access only to the owning Windows account and Administrators; inheritance should be reviewed before first live secret entry.",
                RotationPath = "Replace the vault file, rerun validation, then rerun the external readiness wave.",
                RevocationPath = "Revoke the Binance key or Telegram bot token at the provider, then replace the vault file locally."
            };

            pack.Constraints.Add("ACL enforcement is documented but not auto-mutated by the machine.");
            pack.Classification = "USER_INPUT_SAFETY_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private ExternalReadinessPack BuildExternalReadinessPack(SecretRootPack secretRoot, TemplateSeparationPack templatePack, BinanceSecretPack binancePack, TelegramSecretPack telegramPack, NoLeakPack noLeakPack)
        {
            var pack = new ExternalReadinessPack
            {
                BinanceMainnetReady = binancePack.MainnetReady,
                BinanceTestnetReady = binancePack.TestnetReady,
                TelegramReady = telegramPack.Ready,
                SecretReadinessVerdict = binancePack.MainnetProfileValid || binancePack.TestnetProfileValid || telegramPack.ProfileValid
                    ? "one or more secret profiles are present"
                    : "real secrets have not been entered yet"
            };

            pack.Constraints.AddRange(binancePack.Constraints);
            pack.Constraints.AddRange(telegramPack.Constraints);
            pack.Constraints.AddRange(noLeakPack.Constraints);
            pack.Constraints.AddRange(templatePack.Constraints);
            pack.Constraints.AddRange(secretRoot.Constraints);
            pack.ExactBlocker = pack.Constraints.FirstOrDefault();

            pack.ExternalReadinessVerdict = pack.BinanceMainnetReady && pack.BinanceTestnetReady && pack.TelegramReady && noLeakPack.ZeroLeakLawTrue
                ? "external integrations can be exercised lawfully"
                : "external integrations remain constrained";
            pack.Classification = pack.BinanceMainnetReady && pack.BinanceTestnetReady && pack.TelegramReady && noLeakPack.ZeroLeakLawTrue
                ? "EXTERNAL_READINESS_FULLY_MAXED"
                : "EXTERNAL_READINESS_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private FinalSecretTruthPack BuildFinalTruthPack(ExternalReadinessPack readiness, NoLeakPack noLeakPack, string nextAction, string verdict)
        {
            var pack = new FinalSecretTruthPack
            {
                CanUseRealSecretsSafely = noLeakPack.ZeroLeakLawTrue && readiness.ExactBlocker == null,
                LiveReadiness = readiness.ExternalReadinessVerdict,
                MachineVerdict = verdict,
                ExactNextAction = nextAction
            };

            if (!pack.CanUseRealSecretsSafely)
            {
                pack.Constraints.Add(readiness.ExactBlocker ?? "External readiness is still constrained.");
            }

            pack.Classification = pack.CanUseRealSecretsSafely
                ? "FINAL_SECRET_REBUILD_FULLY_MAXED"
                : "FINAL_SECRET_REBUILD_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private BroadValidationPack BuildBroadValidationPack(ValidationSummary validationSummary, SecretRootPack secretRoot, NoLeakPack noLeakPack, ExternalReadinessPack readiness)
        {
            var hasSummary = validationSummary != null && validationSummary.Cases != null && validationSummary.Cases.Count > 0;
            return new BroadValidationPack
            {
                Classification = hasSummary && validationSummary.Passed ? "FINAL_SECRET_REBUILD_STRONGER" : "FINAL_SECRET_REBUILD_MAXED_WITH_CONSTRAINTS",
                BuildResult = hasSummary ? "validation summary published" : "validation summary missing",
                TouchedTestsResult = hasSummary ? string.Format("passed={0}, failed={1}", validationSummary.PassedCount, validationSummary.FailedCount) : "touched tests were not published",
                SecretRootSliceResult = secretRoot.Classification,
                NoLeakSliceResult = noLeakPack.Classification,
                ExternalReadinessSliceResult = readiness.Classification,
                BroadPassResult = hasSummary && validationSummary.Passed ? "one honest broad pass is green" : "broad validation remains constrained"
            };
        }

        private string BuildReport(ExternalIntegrationTruthPack aggregate, MachineSnapshot snapshot, ValidationSummary validationSummary)
        {
            var root = aggregate.SecretRootResult;
            var template = aggregate.TemplateValueResult;
            var binance = aggregate.BinanceResult;
            var telegram = aggregate.TelegramResult;
            var noLeak = aggregate.NoLeakResult;
            var safety = aggregate.UserInputSafetyResult;
            var readiness = aggregate.ExternalReadinessResult;
            var finalTruth = aggregate.FinalTruthResult;
            var validation = aggregate.BroadValidationResult;
            var baselineState = snapshot == null || snapshot.LawfulState == null ? "unknown" : snapshot.LawfulState.Value;
            var baselineAction = snapshot == null || snapshot.NextAction == null ? "unknown" : snapshot.NextAction.Value;
            var machineVerdict = snapshot == null ? "unknown" : snapshot.MachineVerdict;

            return string.Join(Environment.NewLine, new[]
            {
                "## CURRENT BASELINE",
                "- Classification: SECRET_BASELINE_CONFIRMED_WITH_CONSTRAINTS",
                "- Current lawful state: " + baselineState,
                "- Current next action: " + baselineAction,
                "- Current internal money-printer status: " + machineVerdict,
                "- Current secret root status: " + root.Classification,
                "- Current external readiness status: " + readiness.Classification,
                "- Current leak risk: " + (noLeak.ZeroLeakLawTrue ? "no active leak detected" : "active leak detected"),
                "- Current workspace risk: " + root.WorkspaceBoundaryRisk,
                string.Empty,
                "## SECRET ROOT RESULT",
                "- Classification: " + root.Classification,
                "- Canonical root: " + root.CanonicalRoot,
                "- Effective root: " + root.EffectiveRoot,
                "- Env var law: " + root.EnvVarLaw,
                "- Recommended workspace: " + root.RecommendedWorkspace,
                "- Workspace isolation rule: " + root.WorkspaceIsolationRule,
                "- Forbidden locations: " + JoinOrNone(root.ForbiddenLocations),
                "- Constraints: " + JoinOrNone(root.Constraints),
                string.Empty,
                "## TEMPLATE / VALUE RESULT",
                "- Classification: " + template.Classification,
                "- Template files: " + JoinOrNone(template.TemplateFiles),
                "- Schema files: " + JoinOrNone(template.SchemaFiles),
                "- Real secret files: " + JoinOrNone(template.RealSecretFiles),
                "- Placeholder law: " + template.PlaceholderLaw,
                "- Commit safety law: " + template.CommitSafetyLaw,
                "- Leakage prevention law: " + template.LeakagePreventionLaw,
                "- Constraints: " + JoinOrNone(template.Constraints),
                string.Empty,
                "## BINANCE RESULT",
                "- Classification: " + binance.Classification,
                "- Mainnet secret present: " + binance.MainnetSecretPresent,
                "- Mainnet profile valid: " + binance.MainnetProfileValid,
                "- Testnet secret present: " + binance.TestnetSecretPresent,
                "- Testnet profile valid: " + binance.TestnetProfileValid,
                "- Loaded profile: " + (binance.LoadedProfile ?? "none"),
                "- Execution mode: " + (binance.ExecutionMode ?? "none"),
                "- Mainnet readiness: " + binance.MainnetReady,
                "- Testnet readiness: " + binance.TestnetReady,
                "- Exact blocker: " + (binance.ExactBlocker ?? "none"),
                "- Readiness verdict: " + binance.ReadinessVerdict,
                string.Empty,
                "## TELEGRAM RESULT",
                "- Classification: " + telegram.Classification,
                "- Token present: " + telegram.TokenPresent,
                "- Chat id present: " + telegram.ChatIdPresent,
                "- Profile valid: " + telegram.ProfileValid,
                "- Send enabled: " + telegram.SendEnabled,
                "- Ready: " + telegram.Ready,
                "- Exact blocker: " + (telegram.ExactBlocker ?? "none"),
                "- Readiness verdict: " + telegram.ReadinessVerdict,
                string.Empty,
                "## NO-LEAK RESULT",
                "- Classification: " + noLeak.Classification,
                "- Zero-leak law true: " + noLeak.ZeroLeakLawTrue,
                "- Safe exception law: " + noLeak.SafeExceptionLaw,
                "- Safe logging law: " + noLeak.SafeLoggingLaw,
                "- Proof/report safety law: " + noLeak.ProofReportSafetyLaw,
                "- Leak paths killed: " + JoinOrNone(noLeak.LeakPathsKilled),
                "- Detected leaks: " + JoinOrNone(noLeak.DetectedLeaks),
                string.Empty,
                "## USER INPUT SAFETY RESULT",
                "- Classification: " + safety.Classification,
                "- Where to paste: " + safety.WhereToPaste,
                "- How to edit: " + safety.HowToEdit,
                "- Secret workspace isolation guidance: " + safety.SecretWorkspaceGuidance,
                "- ACL guidance: " + safety.AclGuidance,
                "- Rotation path: " + safety.RotationPath,
                "- Revocation path: " + safety.RevocationPath,
                string.Empty,
                "## EXTERNAL READINESS RESULT",
                "- Classification: " + readiness.Classification,
                "- Binance mainnet ready: " + readiness.BinanceMainnetReady,
                "- Binance testnet ready: " + readiness.BinanceTestnetReady,
                "- Telegram ready: " + readiness.TelegramReady,
                "- Exact blocker: " + (readiness.ExactBlocker ?? "none"),
                "- Secret readiness verdict: " + readiness.SecretReadinessVerdict,
                "- External readiness verdict: " + readiness.ExternalReadinessVerdict,
                string.Empty,
                "## FINAL TRUTH RESULT",
                "- Classification: " + finalTruth.Classification,
                "- Can the machine now use real secrets safely: " + finalTruth.CanUseRealSecretsSafely,
                "- Live readiness: " + finalTruth.LiveReadiness,
                "- Exact next action: " + finalTruth.ExactNextAction,
                "- Machine verdict: " + finalTruth.MachineVerdict,
                string.Empty,
                "## BROAD VALIDATION RESULT",
                "- Classification: " + validation.Classification,
                "- Build result: " + validation.BuildResult,
                "- Touched tests result: " + validation.TouchedTestsResult,
                "- Secret-root slice: " + validation.SecretRootSliceResult,
                "- No-leak slice: " + validation.NoLeakSliceResult,
                "- External-readiness slice: " + validation.ExternalReadinessSliceResult,
                "- One honest broad pass: " + validation.BroadPassResult,
                "- Validation summary: " + FormatValidationSummary(validationSummary),
                string.Empty,
                "## CURRENT LAWFUL STATE",
                "- Value: " + aggregate.CurrentLawfulState,
                string.Empty,
                "## NEXT ACTION",
                "- Value: " + aggregate.NextAction,
                string.Empty,
                "## VERDICT",
                "- Value: " + aggregate.Verdict
            });
        }

        private static IEnumerable<string> EnumerateLeakRoots(CanonicalPaths paths)
        {
            return new[]
            {
                paths.SourceRoot,
                paths.TestsRoot,
                paths.ToolsRoot,
                paths.DocsRoot,
                paths.PublishRoot,
                paths.RuntimeLiveRoot,
                paths.RuntimeProofsRoot,
                paths.RuntimeReportsRoot,
                paths.RuntimeExportsRoot,
                paths.RuntimeLogsRoot
            };
        }

        private static IEnumerable<string> FindLeaks(string root, IList<string> sensitiveValues)
        {
            if (!Directory.Exists(root) || sensitiveValues == null || sensitiveValues.Count == 0)
            {
                yield break;
            }

            List<string> files = new List<string>();
            SafeGetFilesRecursively(root, files);

            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file)) continue;
                var ext = Path.GetExtension(file);
                if (string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".pdb", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".user", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".suo", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (FileContainsSensitiveValue(file, sensitiveValues))
                {
                    yield return file;
                }
            }
        }

        private static bool FileContainsSensitiveValue(string file, IList<string> sensitiveValues)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 1024 * 1024) // 1MB limit to avoid OOM or high latency
                {
                    return false;
                }

                string content = File.ReadAllText(file);
                return sensitiveValues.Any(value => !string.IsNullOrWhiteSpace(value) && content.IndexOf(value, StringComparison.Ordinal) >= 0);
            }
            catch
            {
                return false;
            }
        }

        private static void SafeGetFilesRecursively(string dir, List<string> result)
        {
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SafeGetFilesRecursivelyInternal(dir, result, visited);
        }

        private static void SafeGetFilesRecursivelyInternal(string dir, List<string> result, HashSet<string> visited)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;

            try
            {
                string fullPath = Path.GetFullPath(dir);
                if (visited.Contains(fullPath))
                {
                    return;
                }
                visited.Add(fullPath);

                var di = new DirectoryInfo(fullPath);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return;
                }
            }
            catch
            {
                return;
            }

            try
            {
                var name = Path.GetFileName(dir);
                if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, ".vs", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "packages", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            catch { return; }

            try
            {
                string[] files = Directory.GetFiles(dir);
                if (files != null)
                {
                    result.AddRange(files);
                }
            }
            catch {}

            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                if (subDirs != null)
                {
                    foreach (var sub in subDirs)
                    {
                        SafeGetFilesRecursivelyInternal(sub, result, visited);
                    }
                }
            }
            catch {}
        }

        private T ReadOptionalJson<T>(string path, T fallback)
        {
            T value;
            if (this.store.TryReadJson(path, out value) && value != null)
            {
                return value;
            }
            return fallback;
        }

        private static bool IsValidBinanceProfile(BinanceSecretProfile profile)
        {
            return profile != null &&
                   !SecretMasking.IsPlaceholder(profile.ApiKey) &&
                   !SecretMasking.IsPlaceholder(profile.ApiSecret) &&
                   !string.IsNullOrWhiteSpace(profile.BaseUrl) &&
                   profile.RecvWindow > 0;
        }

        private static bool IsValidTelegramProfile(TelegramBotProfile profile)
        {
            return profile != null &&
                   !SecretMasking.IsPlaceholder(profile.BotToken) &&
                   !SecretMasking.IsPlaceholder(profile.ChatId);
        }

        private static string NormalizeProfile(string value)
        {
            if (string.Equals(value, "mainnet", StringComparison.OrdinalIgnoreCase))
            {
                return "mainnet";
            }

            if (string.Equals(value, "testnet", StringComparison.OrdinalIgnoreCase))
            {
                return "testnet";
            }

            return null;
        }

        private static string NormalizeExecutionMode(string value)
        {
            if (string.Equals(value, "dry-run", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "testnet", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "mainnet", StringComparison.OrdinalIgnoreCase))
            {
                return value.ToLowerInvariant();
            }

            return null;
        }

        private RoutingProfile ReadRoutingProfile(CanonicalPaths paths)
        {
            var canonicalPath = Path.Combine(paths.SecretsRoot, "routing", "routing.profiles.json");
            if (File.Exists(canonicalPath))
            {
                return this.ReadOptionalJson(canonicalPath, new RoutingProfile());
            }

            var legacyPath = Path.Combine(paths.SecretsRoot, "routing", "profiles.json");
            return this.ReadOptionalJson(legacyPath, new RoutingProfile());
        }

        private static string DetermineNextAction(BinanceSecretPack binancePack, TelegramSecretPack telegramPack, ExternalReadinessPack readiness)
        {
            if (binancePack.TestnetReady && telegramPack.Ready && !binancePack.MainnetReady)
            {
                return "EXECUTE_ONE_EXACT_MAINNET_SECRET_WAVE";
            }

            if (!binancePack.TestnetReady || !telegramPack.Ready || readiness.ExactBlocker != null)
            {
                return "EXECUTE_ONE_EXACT_TOTAL_AUDIT_CLOSURE_WAVE";
            }

            return "HOLD_FOR_ONE_EXACT_OWNER";
        }

        private static string DetermineVerdict(ExternalReadinessPack readiness, NoLeakPack noLeakPack, SecretRootPack secretRoot)
        {
            if (readiness.BinanceMainnetReady && readiness.BinanceTestnetReady && readiness.TelegramReady && noLeakPack.ZeroLeakLawTrue && secretRoot.Constraints.Count == 1)
            {
                return "EXTERNAL_INTEGRATION_READY_WITH_CONSTRAINTS";
            }

            if (readiness.BinanceMainnetReady && readiness.BinanceTestnetReady && readiness.TelegramReady && noLeakPack.ZeroLeakLawTrue && secretRoot.Constraints.Count == 0)
            {
                return "EXTERNAL_INTEGRATION_READY";
            }

            return readiness.ExactBlocker == null ? "INTERNAL_MACHINE_STRONG_BUT_EXTERNALS_NOT_READY" : "BLOCKED_ON_ONE_EXACT_OWNER";
        }

        private static string JoinOrNone(IEnumerable<string> values)
        {
            var materialized = values == null ? new List<string>() : values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            return materialized.Count == 0 ? "none" : string.Join(" | ", materialized);
        }

        private static string FormatValidationSummary(ValidationSummary validationSummary)
        {
            if (validationSummary == null || validationSummary.Cases == null || validationSummary.Cases.Count == 0)
            {
                return "no validation summary published";
            }

            return string.Format("passed={0}, failed={1}, total={2}", validationSummary.PassedCount, validationSummary.FailedCount, validationSummary.Cases.Count);
        }
    }
}
