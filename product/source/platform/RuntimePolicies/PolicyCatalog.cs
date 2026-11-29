using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Apex.Contracts;
using Apex.Platform.Persistence;

namespace Apex.Platform.RuntimePolicies
{
    public sealed class PolicyCatalog
    {
        private readonly JsonFileStore store;

        public PolicyCatalog(JsonFileStore store)
        {
            this.store = store;
        }

        public PolicyBundle LoadOrCreate(CanonicalPaths paths, AllowlistPolicy allowlist)
        {
            var bundle = new PolicyBundle
            {
                Allowlist = allowlist,
                LongRun = new LongRunPolicy { Mode = "continuous", LoopSeconds = 300 },
                Runtime = new RuntimePolicy
                {
                    ProductionMode = false,
                    MaxLogBytes = 262144,
                    MaxProofFiles = 16,
                    MaxReportFiles = 12,
                    MaxDiscoveryBranches = 24,
                    TruthRefreshSeconds = 300,
                    AuditRefreshSeconds = 900,
                    RetentionRefreshSeconds = 900,
                    StaleSurfaceSeconds = 1200,
                    SelfHealRetrySeconds = 90,
                    AutoRefreshTruth = true,
                    AutoRunAudit = true,
                    AutoRunRetention = true,
                    AutoRestartOnRecoverableFailure = true,
                    AutoVerifyPublish = true,
                    MinMakerFillAdmissionRequired = 0.8500m,
                    MoneyPrinterPolicyFloor = 0.0600m,
                    MinFullyLoadedMoveToCostRatio = 3.0000m
                },
                Service = new ServicePolicy
                {
                    ProductionServiceName = "APEX-PROD",
                    LiveServiceName = "APEX-LIVE",
                    WindowsServiceEnabled = true,
                    RequirePublishedBinaryOnly = true,
                    AllowInteractiveConsoleHost = true,
                    StateOwnership = "services-own-the-live-loop",
                    CanonicalStartOrder = new List<string> { "APEX-PROD", "APEX-LIVE" },
                    CanonicalStopOrder = new List<string> { "APEX-LIVE", "APEX-PROD" }
                },
                Discovery = new DiscoveryPolicy
                {
                    MarketRotationSize = 8,
                    SymbolsPerSession = 8,
                    Symbols = new List<string> { "BTCUSDT", "ETHUSDT", "SOLUSDT", "XRPUSDT", "BNBUSDT", "ADAUSDT", "DOGEUSDT", "LINKUSDT", "AVAXUSDT", "DOTUSDT", "MATICUSDT", "LTCUSDT", "NEARUSDT", "AAVEUSDT" },
                    Sessions = new List<string> { "asia", "europe", "us" },
                    Regimes = new List<string> { "trend", "range", "shock", "reversal" },
                    Families = new List<string> { "breakout", "mean-reversion", "carry", "micro-structure", "momentum" },
                    HoldingBehaviors = new List<string> { "scalp", "intraday", "swing" },
                    StructuralMotifs = new List<string> { "breakout-continuation", "reversion-reclaim", "carry-trend", "liquidity-sweep", "momentum-cascade" },
                    VolatilityStates = new List<string> { "compressed", "expanding", "dislocated" }
                },
                Factory = new FactoryPolicy { FamilyBudget = 8, NoveltyQuota = 16, MaxBranchesPerFamily = 3, MaxBranchesPerSymbol = 2, SuccessorBuffer = 3 },
                Owner = new OwnerPolicy
                {
                    MinimumExpectancy = 0.08,
                    MinimumConfidence = 0.68,
                    MaximumFragility = 0.45,
                    MinimumDominanceMargin = 0.03,
                    MinimumBreadthScore = 0.52,
                    MinimumCapitalRelevance = 0.58
                },
                Capital = new CapitalPolicy
                {
                    MinimumReadinessScore = 0.70,
                    MinimumEmpireReadinessScore = 0.72,
                    MinimumAdmittedEdgeCount = 2,
                    MaximumOwnerConcentration = 0.60,
                    BlockProxyProfit = true
                },
                Retention = new RetentionPolicy { MaxLogFilesPerChannel = 3, MaxProofFiles = 16, MaxReportFiles = 8, MaxReplaySnapshots = 2, MaxDiscoverySnapshots = 7, MaxTmpEntries = 16 },
                Update = new UpdatePolicy { ExplicitApprovalRequired = true, VerifyHashesBeforeCutover = true, RejectBadPublish = true, AllowRollback = true }
            };

            bundle.LongRun = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "long_run.json"), bundle.LongRun), bundle.LongRun);
            bundle.Service = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "service_policy.json"), bundle.Service), bundle.Service);
            bundle.Runtime = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "runtime_policy.json"), bundle.Runtime), bundle.Runtime);
            bundle.Discovery = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "discovery_policy.json"), bundle.Discovery), bundle.Discovery);
            bundle.Factory = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "factory_policy.json"), bundle.Factory), bundle.Factory);
            bundle.Owner = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "owner_policy.json"), bundle.Owner), bundle.Owner);
            bundle.Capital = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "capital_policy.json"), bundle.Capital), bundle.Capital);
            bundle.Retention = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "retention_policy.json"), bundle.Retention), bundle.Retention);
            bundle.Allowlist = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "disk_allowlist_policy.json"), bundle.Allowlist), bundle.Allowlist);
            bundle.Update = this.Normalize(this.ReadOrWrite(Path.Combine(paths.RuntimeControlRoot, "update_policy.json"), bundle.Update), bundle.Update);

            return bundle;
        }

        private T ReadOrWrite<T>(string path, T defaults)
        {
            if (File.Exists(path))
            {
                return this.store.ReadJson(path, defaults);
            }

            this.store.WriteJson(path, defaults);
            return defaults;
        }

        private LongRunPolicy Normalize(LongRunPolicy value, LongRunPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (string.IsNullOrWhiteSpace(value.Mode))
            {
                value.Mode = defaults.Mode;
            }

            if (value.LoopSeconds <= 0)
            {
                value.LoopSeconds = defaults.LoopSeconds;
            }

            return value;
        }

        private RuntimePolicy Normalize(RuntimePolicy value, RuntimePolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.MaxLogBytes <= 0) value.MaxLogBytes = defaults.MaxLogBytes;
            if (value.MaxProofFiles <= 0) value.MaxProofFiles = defaults.MaxProofFiles;
            if (value.MaxReportFiles <= 0) value.MaxReportFiles = defaults.MaxReportFiles;
            if (value.MaxDiscoveryBranches <= 0) value.MaxDiscoveryBranches = defaults.MaxDiscoveryBranches;
            if (value.TruthRefreshSeconds <= 0) value.TruthRefreshSeconds = defaults.TruthRefreshSeconds;
            if (value.AuditRefreshSeconds <= 0) value.AuditRefreshSeconds = defaults.AuditRefreshSeconds;
            if (value.RetentionRefreshSeconds <= 0) value.RetentionRefreshSeconds = defaults.RetentionRefreshSeconds;
            if (value.StaleSurfaceSeconds <= 0) value.StaleSurfaceSeconds = defaults.StaleSurfaceSeconds;
            if (value.SelfHealRetrySeconds <= 0) value.SelfHealRetrySeconds = defaults.SelfHealRetrySeconds;
            if (!value.AutoRefreshTruth) value.AutoRefreshTruth = defaults.AutoRefreshTruth;
            if (!value.AutoRunAudit) value.AutoRunAudit = defaults.AutoRunAudit;
            if (!value.AutoRunRetention) value.AutoRunRetention = defaults.AutoRunRetention;
            if (!value.AutoRestartOnRecoverableFailure) value.AutoRestartOnRecoverableFailure = defaults.AutoRestartOnRecoverableFailure;
            if (!value.AutoVerifyPublish) value.AutoVerifyPublish = defaults.AutoVerifyPublish;
            if (value.MinMakerFillAdmissionRequired <= 0m) value.MinMakerFillAdmissionRequired = defaults.MinMakerFillAdmissionRequired;
            if (value.MoneyPrinterPolicyFloor < 0m) value.MoneyPrinterPolicyFloor = defaults.MoneyPrinterPolicyFloor;
            if (value.MinFullyLoadedMoveToCostRatio < 0m) value.MinFullyLoadedMoveToCostRatio = defaults.MinFullyLoadedMoveToCostRatio;
            return value;
        }

        private ServicePolicy Normalize(ServicePolicy value, ServicePolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (string.IsNullOrWhiteSpace(value.ProductionServiceName)) value.ProductionServiceName = defaults.ProductionServiceName;
            if (string.IsNullOrWhiteSpace(value.LiveServiceName)) value.LiveServiceName = defaults.LiveServiceName;
            if (value.CanonicalStartOrder == null || value.CanonicalStartOrder.Count == 0) value.CanonicalStartOrder = defaults.CanonicalStartOrder;
            if (value.CanonicalStopOrder == null || value.CanonicalStopOrder.Count == 0) value.CanonicalStopOrder = defaults.CanonicalStopOrder;
            if (string.IsNullOrWhiteSpace(value.StateOwnership)) value.StateOwnership = defaults.StateOwnership;
            if (!value.WindowsServiceEnabled) value.WindowsServiceEnabled = defaults.WindowsServiceEnabled;
            if (!value.RequirePublishedBinaryOnly) value.RequirePublishedBinaryOnly = defaults.RequirePublishedBinaryOnly;
            if (!value.AllowInteractiveConsoleHost) value.AllowInteractiveConsoleHost = defaults.AllowInteractiveConsoleHost;
            return value;
        }

        private DiscoveryPolicy Normalize(DiscoveryPolicy value, DiscoveryPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.SyncSymbolsWithBenchmark)
            {
                string benchConfigPath = @"C:\APEX\storage\configuration\benchmark_config.json";
                if (File.Exists(benchConfigPath))
                {
                    try
                    {
                        string content = File.ReadAllText(benchConfigPath);
                        int symStart = content.IndexOf("\"Symbols\":");
                        if (symStart >= 0)
                        {
                            int arrayStart = content.IndexOf('[', symStart);
                            int arrayEnd = content.IndexOf(']', arrayStart);
                            if (arrayStart >= 0 && arrayEnd > arrayStart)
                            {
                                string arrayContent = content.Substring(arrayStart + 1, arrayEnd - arrayStart - 1);
                                var parts = arrayContent.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                                var symList = new List<string>();
                                foreach (var p in parts)
                                {
                                    string s = p.Trim().Replace("\"", "").Replace("'", "");
                                    if (!string.IsNullOrEmpty(s))
                                    {
                                        symList.Add(s);
                                    }
                                }
                                if (symList.Count > 0)
                                {
                                    value.Symbols = symList;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            if (value.MarketRotationSize <= 0) value.MarketRotationSize = defaults.MarketRotationSize;
            if (value.SymbolsPerSession <= 0) value.SymbolsPerSession = defaults.SymbolsPerSession;
            if (value.Symbols == null || value.Symbols.Count == 0) value.Symbols = defaults.Symbols;
            if (value.Sessions == null || value.Sessions.Count == 0) value.Sessions = defaults.Sessions;
            if (value.Regimes == null || value.Regimes.Count == 0) value.Regimes = defaults.Regimes;
            if (value.Families == null || value.Families.Count == 0) value.Families = defaults.Families;
            if (value.HoldingBehaviors == null || value.HoldingBehaviors.Count == 0) value.HoldingBehaviors = defaults.HoldingBehaviors;
            if (value.StructuralMotifs == null || value.StructuralMotifs.Count == 0) value.StructuralMotifs = defaults.StructuralMotifs;
            if (value.VolatilityStates == null || value.VolatilityStates.Count == 0) value.VolatilityStates = defaults.VolatilityStates;
            return value;
        }

        private FactoryPolicy Normalize(FactoryPolicy value, FactoryPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.FamilyBudget <= 0) value.FamilyBudget = defaults.FamilyBudget;
            if (value.NoveltyQuota <= 0) value.NoveltyQuota = defaults.NoveltyQuota;
            if (value.MaxBranchesPerFamily <= 0) value.MaxBranchesPerFamily = defaults.MaxBranchesPerFamily;
            if (value.MaxBranchesPerSymbol <= 0) value.MaxBranchesPerSymbol = defaults.MaxBranchesPerSymbol;
            if (value.SuccessorBuffer <= 0) value.SuccessorBuffer = defaults.SuccessorBuffer;
            return value;
        }

        private OwnerPolicy Normalize(OwnerPolicy value, OwnerPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.MinimumExpectancy <= 0) value.MinimumExpectancy = defaults.MinimumExpectancy;
            if (value.MinimumConfidence <= 0) value.MinimumConfidence = defaults.MinimumConfidence;
            if (value.MaximumFragility <= 0) value.MaximumFragility = defaults.MaximumFragility;
            if (value.MinimumDominanceMargin <= 0) value.MinimumDominanceMargin = defaults.MinimumDominanceMargin;
            if (value.MinimumBreadthScore <= 0) value.MinimumBreadthScore = defaults.MinimumBreadthScore;
            if (value.MinimumCapitalRelevance <= 0) value.MinimumCapitalRelevance = defaults.MinimumCapitalRelevance;
            return value;
        }

        private CapitalPolicy Normalize(CapitalPolicy value, CapitalPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.MinimumReadinessScore <= 0) value.MinimumReadinessScore = defaults.MinimumReadinessScore;
            if (value.MinimumEmpireReadinessScore <= 0) value.MinimumEmpireReadinessScore = defaults.MinimumEmpireReadinessScore;
            if (value.MinimumAdmittedEdgeCount <= 0) value.MinimumAdmittedEdgeCount = defaults.MinimumAdmittedEdgeCount;
            if (value.MaximumOwnerConcentration <= 0) value.MaximumOwnerConcentration = defaults.MaximumOwnerConcentration;
            if (!value.BlockProxyProfit) value.BlockProxyProfit = defaults.BlockProxyProfit;
            return value;
        }

        private RetentionPolicy Normalize(RetentionPolicy value, RetentionPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (value.MaxLogFilesPerChannel <= 0) value.MaxLogFilesPerChannel = defaults.MaxLogFilesPerChannel;
            if (value.MaxProofFiles <= 0) value.MaxProofFiles = defaults.MaxProofFiles;
            if (value.MaxReportFiles <= 0) value.MaxReportFiles = defaults.MaxReportFiles;
            if (value.MaxReplaySnapshots <= 0) value.MaxReplaySnapshots = defaults.MaxReplaySnapshots;
            if (value.MaxDiscoverySnapshots <= 0) value.MaxDiscoverySnapshots = defaults.MaxDiscoverySnapshots;
            if (value.MaxTmpEntries <= 0) value.MaxTmpEntries = defaults.MaxTmpEntries;
            return value;
        }

        private AllowlistPolicy Normalize(AllowlistPolicy value, AllowlistPolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            value.AllowedRoots = MergeDistinct(value.AllowedRoots, defaults.AllowedRoots);
            value.ForbiddenRootNames = MergeDistinct(value.ForbiddenRootNames, defaults.ForbiddenRootNames);
            value.SuspiciousTokens = MergeDistinct(value.SuspiciousTokens, defaults.SuspiciousTokens);
            return value;
        }

        private static List<string> MergeDistinct(List<string> current, List<string> defaults)
        {
            return (current ?? new List<string>())
                .Concat(defaults ?? new List<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(System.StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private UpdatePolicy Normalize(UpdatePolicy value, UpdatePolicy defaults)
        {
            if (value == null)
            {
                return defaults;
            }

            if (!value.ExplicitApprovalRequired) value.ExplicitApprovalRequired = defaults.ExplicitApprovalRequired;
            if (!value.VerifyHashesBeforeCutover) value.VerifyHashesBeforeCutover = defaults.VerifyHashesBeforeCutover;
            if (!value.RejectBadPublish) value.RejectBadPublish = defaults.RejectBadPublish;
            if (!value.AllowRollback) value.AllowRollback = defaults.AllowRollback;
            return value;
        }
    }
}
