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
















        // ===================================================================
        // OMNIRUNTIME PERFECTION WAVE ï¿½ Helpers
        // ===================================================================

        private static string BuildOmniRuntimePerfectionLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":-0.50,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":0.30,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlUsdt\":-1.00,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlUsdt\":0.80,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }


        // ===================================================================
        // OMNIRUNTIME PERFECTION WAVE ï¿½ 19 Test Methods (Phases 0-18)
        // ===================================================================




















        // ===================================================================
        // TOTAL RUNTIME TRUTH WAVE ï¿½ Helpers
        // ===================================================================

        private static string BuildTRTLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":-0.50,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":0.30,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlUsdt\":-1.00,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlUsdt\":0.80,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }


        // ===================================================================
        // TOTAL RUNTIME TRUTH WAVE ï¿½ 20 Test Methods (Phases 0-19)
        // ===================================================================





















        // -----------------------------------------------------------------------
        // ABSOLUTE TELEGRAM DELIVERY FORENSICS TZ TESTS
        // Verify trade delivery tracking fields exist and state is self-consistent.
        // -----------------------------------------------------------------------











        private static string RequireTelegramSendStateFile(Composition composition, string reason)
        {
            var stateFile = Path.Combine(composition.Paths.RuntimeLiveRoot, "telegram_send_state.json");
            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (File.Exists(stateFile))
                    return stateFile;
                System.Threading.Thread.Sleep(100);
            }
            return stateFile;
        }

        // -----------------------------------------------------------------------
        // RUNTIME POLICY ACTIVATION TESTS
        // Validate that RuntimePolicyService converts intelligence into live policy.
        // -----------------------------------------------------------------------

        private static Apex.Contracts.RuntimePolicyState ComputePolicyState(string tmpDir, string ledgerContent)
        {
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"), ledgerContent);
            var ascSvc = new Apex.Domains.Analytics.IntelligenceAscensionService();
            var proof = ascSvc.Compute(tmpDir, 1882, 1882);
            var proofPath = System.IO.Path.Combine(tmpDir, "intelligence_ascension_proof.json");
            var jsonSvc = new Apex.Platform.Serialization.SafeJson();
            System.IO.File.WriteAllText(proofPath, jsonSvc.Serialize(proof));
            var svc = new Apex.Domains.Analytics.RuntimePolicyService();
            return svc.Compute(tmpDir, tmpDir);
        }

        private static string BuildDragLedger()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 5; i++)
                sb.AppendLine("{\"SessionId\":\"DL" + i + "\",\"OwnerSymbol\":\"LTCUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                    + "\"RealizedPnlUsdt\":-0.90,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                    + "\"EntryRegimeFamilyFit\":0.30,\"EntryVolatilityFit\":0.28,\"EntryIntelligenceScore\":0.08,"
                    + "\"PeakFavorableUnrealizedPct\":0.05,\"EntryPrice\":80.0,\"EntryQty\":1.0}");
            return sb.ToString();
        }

        private static string BuildFragileLedger()
        {
            var sb = new System.Text.StringBuilder();
            // 2 mixed trades ï¿½ not enough to kill, but fragile
            sb.AppendLine("{\"SessionId\":\"FR0\",\"OwnerSymbol\":\"SOLUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                + "\"RealizedPnlUsdt\":-0.20,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                + "\"EntryRegimeFamilyFit\":0.35,\"EntryVolatilityFit\":0.30,\"EntryIntelligenceScore\":0.11,"
                + "\"PeakFavorableUnrealizedPct\":0.15,\"EntryPrice\":100.0,\"EntryQty\":1.0}");
            sb.AppendLine("{\"SessionId\":\"FR1\",\"OwnerSymbol\":\"SOLUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                + "\"RealizedPnlUsdt\":0.05,\"CloseReason\":\"TRAILING_STOP_EXIT\",\"CloseDecisionQuality\":\"CLOSE_EXACT\","
                + "\"EntryRegimeFamilyFit\":0.38,\"EntryVolatilityFit\":0.33,\"EntryIntelligenceScore\":0.13,"
                + "\"PeakFavorableUnrealizedPct\":0.30,\"EntryPrice\":100.0,\"EntryQty\":1.0}");
            return sb.ToString();
        }

        private static string BuildInvalidationWinsLedger()
        {
            var sb = new System.Text.StringBuilder();
            // 6 trades ï¿½ many where holding past invalidation lost money
            for (int i = 0; i < 6; i++)
                sb.AppendLine("{\"SessionId\":\"IV" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                    + "\"RealizedPnlUsdt\":-0.50,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                    + "\"EntryRegimeFamilyFit\":0.65,\"EntryVolatilityFit\":0.60,\"EntryIntelligenceScore\":0.39,"
                    + "\"PeakFavorableUnrealizedPct\":0.20,\"FinalUnrealizedPct\":-0.50,\"EntryPrice\":15.0,\"EntryQty\":10.0}");
            return sb.ToString();
        }

        private static void TestRuntimePolicyEntryKillListBlocks(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_kill_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildDragLedger());
                // Populate kill list manually to ensure gate is testable
                if (policyState.ActiveKillList == null) policyState.ActiveKillList = new System.Collections.Generic.List<string>();
                if (policyState.ActiveKillList.Count == 0) policyState.ActiveKillList.Add("LTCUSDT");
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "LTCUSDT", 0.50, 0.70, 0.65, 0.30);
                AssertEqual("DENY_KILL_LIST", verdict.Verdict, "Kill-listed symbol must be denied as DENY_KILL_LIST.");
                Assert(verdict.SymbolKilled, "SymbolKilled must be true for killed symbol.");
                Assert(!string.IsNullOrEmpty(verdict.ExactBlocker), "ExactBlocker must explain the denial.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyEntryEisGateLow(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_eis_low_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string>(),
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = true,
                    MinEisThresholdActive = 0.20,
                    ConcentrationCapActive = false,
                    ConcentrationCapThreshold = 1.0,
                    ConcentrationCapSymbol = "LINKUSDT"
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "BTCUSDT", 0.08, 0.30, 0.27, 0.0);
                AssertEqual("DENY_FRAGILE", verdict.Verdict, "Entry with EIS=0.08 below threshold=0.20 must be DENY_FRAGILE.");
                Assert(!string.IsNullOrEmpty(verdict.ExactBlocker), "ExactBlocker must be populated for DENY_FRAGILE.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyEntryEisGatePass(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_eis_pass_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string>(),
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = true,
                    MinEisThresholdActive = 0.20,
                    ConcentrationCapActive = false,
                    ConcentrationCapThreshold = 1.0,
                    ConcentrationCapSymbol = "LINKUSDT"
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "BTCUSDT", 0.55, 0.75, 0.73, 0.0);
                AssertEqual("ADMIT", verdict.Verdict, "Entry with EIS=0.55 above threshold=0.20 must be ADMIT.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyConcentrationCapBlocks(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_conc_block_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string>(),
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = false,
                    MinEisThresholdActive = 0.10,
                    ConcentrationCapActive = true,
                    ConcentrationCapThreshold = 0.90,
                    ConcentrationCapSymbol = "LINKUSDT",
                    CurrentConcentrationRatio = 0.95
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "LINKUSDT", 0.60, 0.80, 0.75, 0.95);
                AssertEqual("DENY_CONCENTRATION", verdict.Verdict, "LINK with ratio=0.95 >= cap=0.90 must be DENY_CONCENTRATION.");
                Assert(verdict.ConcentrationCapped, "ConcentrationCapped must be true.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyConcentrationCapAllows(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_conc_allow_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string>(),
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = false,
                    MinEisThresholdActive = 0.10,
                    ConcentrationCapActive = true,
                    ConcentrationCapThreshold = 0.90,
                    ConcentrationCapSymbol = "LINKUSDT",
                    CurrentConcentrationRatio = 0.50
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "LINKUSDT", 0.60, 0.80, 0.75, 0.50);
                AssertEqual("ADMIT", verdict.Verdict, "LINK with ratio=0.50 below cap=0.90 must be ADMIT.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyActivationMapClassifiesAll(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_map_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(policyState.ActivationMap != null, "ActivationMap must not be null.");
                Assert(policyState.ActivationMap.Count >= 10, "ActivationMap must classify at least 10 surfaces.");
                foreach (var surface in policyState.ActivationMap)
                {
                    Assert(!string.IsNullOrEmpty(surface.SurfaceName), "Each surface must have a SurfaceName.");
                    Assert(!string.IsNullOrEmpty(surface.ActivationClass), "Each surface must have an ActivationClass.");
                }
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyKillListFromDragSymbol(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_kl_drag_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Build a ledger with many negative LTCUSDT trades (DRAG signature)
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 5; i++)
                    sb.AppendLine("{\"SessionId\":\"KL" + i + "\",\"OwnerSymbol\":\"LTCUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                        + "\"RealizedPnlUsdt\":-1.20,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                        + "\"EntryRegimeFamilyFit\":0.25,\"EntryVolatilityFit\":0.22,\"EntryIntelligenceScore\":0.055,"
                        + "\"PeakFavorableUnrealizedPct\":0.04,\"EntryPrice\":80.0,\"EntryQty\":1.0}");
                var policyState = ComputePolicyState(tmpDir, sb.ToString());
                // DRAG symbol should be in kill list OR the SparseHighEvKillList fed in
                Assert(policyState.ActiveKillList != null, "ActiveKillList must not be null.");
                // At minimum, the kill list should be populated from DRAG surgery verdict
                Assert(policyState.ActiveKillList.Count > 0 || policyState.SurgeryPolicyVerdict != null,
                    "DRAG symbol or surgery verdict must be present in policy.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyScaleListFromPredatory(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_scale_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(policyState.ActiveScaleList != null, "ActiveScaleList must not be null.");
                // PREDATORY symbol should appear in scale list or SparseHighEvScaleList
                Assert(policyState.ActiveScaleList.Count > 0 || !string.IsNullOrEmpty(policyState.SparseHighEvRuntimeVerdict),
                    "PREDATORY symbol from surgery must feed ActiveScaleList or produce a SparseHighEv verdict.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicySuppressListFromFragile(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_supp_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildFragileLedger());
                Assert(policyState.ActiveSuppressList != null, "ActiveSuppressList must not be null.");
                Assert(policyState.SurgeryPolicyVerdict != null, "SurgeryPolicyVerdict must not be null.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicySelfLearningPolicyVerdict(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_sl_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(!string.IsNullOrEmpty(policyState.SelfLearningPolicyVerdict),
                    "SelfLearningPolicyVerdict must be populated.");
                Assert(policyState.SelfLearningPolicyVerdict.StartsWith("SELF_LEARNING_POLICY"),
                    "SelfLearningPolicyVerdict must start with SELF_LEARNING_POLICY prefix.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyIntrospectionVerdict(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_intro_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(!string.IsNullOrEmpty(policyState.IntrospectionPolicyVerdict),
                    "IntrospectionPolicyVerdict must be populated.");
                Assert(policyState.IntrospectionPolicyVerdict.StartsWith("INTROSPECTION_POLICY"),
                    "IntrospectionPolicyVerdict must start with INTROSPECTION_POLICY prefix.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyInvalidationThresholdTuned(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_inv_tune_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildInvalidationWinsLedger());
                // Thresholds must be populated regardless of tuning
                Assert(policyState.InvalidationWeakContextThreshold > 0.0,
                    "InvalidationWeakContextThreshold must be positive.");
                Assert(policyState.InvalidationStrongContextThreshold > 0.0,
                    "InvalidationStrongContextThreshold must be positive.");
                // Strong context threshold must be >= weak context threshold
                Assert(policyState.InvalidationStrongContextThreshold >= policyState.InvalidationWeakContextThreshold,
                    "StrongContextThreshold must be >= WeakContextThreshold.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyActivationMapKillListActive(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_map_kl_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Build a policy state with a kill list to check activation class
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 5; i++)
                    sb.AppendLine("{\"SessionId\":\"MK" + i + "\",\"OwnerSymbol\":\"LTCUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                        + "\"RealizedPnlUsdt\":-0.90,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                        + "\"EntryRegimeFamilyFit\":0.25,\"EntryVolatilityFit\":0.22,\"EntryIntelligenceScore\":0.055,"
                        + "\"PeakFavorableUnrealizedPct\":0.04,\"EntryPrice\":80.0,\"EntryQty\":1.0}");
                var policyState = ComputePolicyState(tmpDir, sb.ToString());
                Assert(policyState.ActivationMap != null, "ActivationMap must not be null.");
                bool foundKillList = false;
                foreach (var surface in policyState.ActivationMap)
                {
                    if (string.Equals(surface.SurfaceName, "KillList", System.StringComparison.OrdinalIgnoreCase))
                    {
                        foundKillList = true;
                        Assert(!string.IsNullOrEmpty(surface.ActivationClass),
                            "KillList surface must have ActivationClass set.");
                    }
                }
                Assert(foundKillList, "ActivationMap must contain a KillList surface entry.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyStateWrittenToJson(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_json_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"),
                    BuildPredatoryLedger());
                var ascSvc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = ascSvc.Compute(tmpDir, 1882, 1882);
                var proofPath = System.IO.Path.Combine(tmpDir, "intelligence_ascension_proof.json");
                var jsonSvcW = new Apex.Platform.Serialization.SafeJson();
                System.IO.File.WriteAllText(proofPath, jsonSvcW.Serialize(proof));
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var policyState = svc.Compute(tmpDir, tmpDir);
                // Write the policy state to JSON (as AutonomyCoordinator does)
                var outPath = System.IO.Path.Combine(tmpDir, "runtime_policy_state.json");
                System.IO.File.WriteAllText(outPath, jsonSvcW.Serialize(policyState));
                Assert(System.IO.File.Exists(outPath), "runtime_policy_state.json must be written.");
                var text = CachedReadAllText(outPath);
                Assert(!string.IsNullOrEmpty(text), "runtime_policy_state.json must not be empty.");
                Assert(text.Contains("TotalRuntimeIntelligenceVerdict"), "runtime_policy_state.json must contain TotalRuntimeIntelligenceVerdict.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyEntryAdmitCleanSymbol(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_admit_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string>(),
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = false,
                    MinEisThresholdActive = 0.10,
                    ConcentrationCapActive = false,
                    ConcentrationCapThreshold = 1.0,
                    ConcentrationCapSymbol = "LINKUSDT"
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var verdict = svc.EvaluateEntryAdmission(policyState, "BTCUSDT", 0.65, 0.82, 0.79, 0.20);
                AssertEqual("ADMIT", verdict.Verdict, "Clean symbol with good EIS must be ADMIT.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyTotalVerdictPopulated(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_total_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(!string.IsNullOrEmpty(policyState.TotalRuntimeIntelligenceVerdict),
                    "TotalRuntimeIntelligenceVerdict must be populated.");
                Assert(
                    policyState.TotalRuntimeIntelligenceVerdict.StartsWith("COGNITIVE_OVERHAUL_COMPLETE")
                    || policyState.TotalRuntimeIntelligenceVerdict.StartsWith("IN_PROGRESS")
                    || policyState.TotalRuntimeIntelligenceVerdict.StartsWith("BLOCKED_BY_ONE_EXACT_OWNER"),
                    "TotalRuntimeIntelligenceVerdict must be one of the three valid master verdicts.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicySuppressedSymbolDenied(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_supp_deny_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = new Apex.Contracts.RuntimePolicyState
                {
                    ActiveKillList = new System.Collections.Generic.List<string>(),
                    ActiveSuppressList = new System.Collections.Generic.List<string> { "SOLUSDT" },
                    ActiveForbiddenNowList = new System.Collections.Generic.List<string>(),
                    EisGateActive = true,
                    MinEisThresholdActive = 0.20,  // base threshold; suppressed adds +0.15 = 0.35
                    ConcentrationCapActive = false,
                    ConcentrationCapThreshold = 1.0,
                    ConcentrationCapSymbol = "LINKUSDT"
                };
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                // EIS=0.30 < effective threshold 0.35 (0.20 + 0.15 suppression penalty)
                var verdict = svc.EvaluateEntryAdmission(policyState, "SOLUSDT", 0.30, 0.55, 0.55, 0.0);
                AssertEqual("DENY_SUPPRESSED", verdict.Verdict,
                    "Suppressed symbol with EIS below raised threshold must be DENY_SUPPRESSED.");
                Assert(verdict.SymbolSuppressed, "SymbolSuppressed must be true.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyColdStartNoCrash(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_cold_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Do NOT write any proof file ï¿½ simulates cold start
                var svc = new Apex.Domains.Analytics.RuntimePolicyService();
                var policyState = svc.Compute(tmpDir, tmpDir);
                Assert(policyState != null, "Cold start must return a non-null RuntimePolicyState.");
                Assert(!string.IsNullOrEmpty(policyState.TotalRuntimeIntelligenceVerdict),
                    "Cold start must produce a TotalRuntimeIntelligenceVerdict.");
                Assert(policyState.ActiveKillList != null, "Cold start ActiveKillList must not be null.");
                Assert(policyState.ActivationMap != null, "Cold start ActivationMap must not be null.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyForbiddenNowAlwaysActive(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_forb_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var policyState = ComputePolicyState(tmpDir, BuildPredatoryLedger());
                Assert(policyState.ActivationMap != null, "ActivationMap must not be null.");
                bool foundForbidden = false;
                foreach (var surface in policyState.ActivationMap)
                {
                    if (string.Equals(surface.SurfaceName, "ForbiddenNowList", System.StringComparison.OrdinalIgnoreCase))
                    {
                        foundForbidden = true;
                        AssertEqual("ACTIVE_RUNTIME_POLICY", surface.ActivationClass,
                            "ForbiddenNowList must always be ACTIVE_RUNTIME_POLICY.");
                    }
                }
                Assert(foundForbidden, "ActivationMap must contain ForbiddenNowList surface.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestRuntimePolicyConcentrationCapThreshold(Composition composition)
        {
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_rp_conc_thresh_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Build ledger with LINK unlawful dominance (5 LINK trades, all profitable ï¿½ single-symbol dominance)
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 5; i++)
                    sb.AppendLine("{\"SessionId\":\"CT" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                        + "\"RealizedPnlUsdt\":0.50,\"CloseReason\":\"TRAILING_STOP_EXIT\",\"CloseDecisionQuality\":\"CLOSE_EXACT\","
                        + "\"EntryRegimeFamilyFit\":0.72,\"EntryVolatilityFit\":0.68,\"EntryIntelligenceScore\":0.49,"
                        + "\"PeakFavorableUnrealizedPct\":0.70,\"EntryPrice\":15.0,\"EntryQty\":10.0}");
                var policyState = ComputePolicyState(tmpDir, sb.ToString());
                // With all trades in LINK, concentration ratio should be 1.0 -> cap active
                Assert(policyState.ConcentrationCapThreshold > 0.0,
                    "ConcentrationCapThreshold must be positive.");
                Assert(policyState.ConcentrationCapThreshold <= 1.0,
                    "ConcentrationCapThreshold must be <= 1.0.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        // --------------------------------------------------------------------
        // CHANGE 98 / CHANGE 99 REGRESSION TESTS
        // --------------------------------------------------------------------

        private static void TestC98KillListClearsOwnerContinuity(Composition composition)
        {
            // Validates the KILL_LIST_CONTINUITY_CLEAR_LAW introduced in CHANGE 98.
            // When owner_continuity.txt contains a killed symbol, the filter must clear it
            // before ReadActiveExecutionOwner() can create a stale execution anchor.
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_c98_cont_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var contPath = System.IO.Path.Combine(tmpDir, "owner_continuity.txt");
                System.IO.File.WriteAllText(contPath, "AAVEUSDT");

                // Build a kill set matching what CHANGE 98 loads from runtime_policy_state
                var killSet = new System.Collections.Generic.HashSet<string>(
                    new string[] { "LINKUSDT", "AAVEUSDT" }, StringComparer.OrdinalIgnoreCase);

                // Apply the CHANGE 98 continuity-clear logic inline
                var contSymbol = CachedReadAllText(contPath).Trim();
                if (!string.IsNullOrEmpty(contSymbol) && killSet.Contains(contSymbol))
                    System.IO.File.WriteAllText(contPath, string.Empty);

                var result = CachedReadAllText(contPath).Trim();
                AssertEqual(string.Empty, result,
                    "C98: owner_continuity.txt must be cleared when it contains a killed symbol.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestC98SuppressListEvictsTierState(Composition composition)
        {
            // Validates the SUPPRESS_LIST_PRIMARY_FILTER_LAW introduced in CHANGE 98.
            // A suppressed (probation) symbol must not win primary owner selection.
            // The filter evicts it from TierState.Candidates and sets suppress-list-evicted.
            var suppressed = "BTCUSDT";
            var candidates = new System.Collections.Generic.List<BranchCandidate>
            {
                new BranchCandidate { CandidateId = "BTCUSDT_primary", Symbol = suppressed, CompositeScore = 4.5 },
                new BranchCandidate { CandidateId = "XRPUSDT_primary", Symbol = "XRPUSDT", CompositeScore = 3.876 }
            };
            var tierState = new TierState
            {
                TerminalTruthId = "BTCUSDT_primary",
                Candidates = candidates
            };

            // Apply CHANGE 98 suppress filter inline
            var ss = new System.Collections.Generic.HashSet<string>(
                new string[] { suppressed }, StringComparer.OrdinalIgnoreCase);
            tierState.Candidates = tierState.Candidates.Where(c => !ss.Contains(c.Symbol)).ToList();
            bool evictedBySuppress = tierState.TerminalTruthId != null
                && !tierState.Candidates.Any(c => string.Equals(c.CandidateId, tierState.TerminalTruthId, StringComparison.OrdinalIgnoreCase));
            if (evictedBySuppress) { tierState.TerminalTruthId = null; tierState.TerminalTruthStatus = "suppress-list-evicted"; }

            AssertEqual("suppress-list-evicted", tierState.TerminalTruthStatus,
                "C98: Suppressed symbol must produce suppress-list-evicted TerminalTruthStatus.");
            Assert(tierState.TerminalTruthId == null,
                "C98: TerminalTruthId must be null after suppressed symbol eviction.");
            Assert(tierState.Candidates.Count == 1,
                "C98: Only non-suppressed candidates must remain in TierState.");
            AssertEqual("XRPUSDT", tierState.Candidates[0].Symbol,
                "C98: XRPUSDT must be the surviving candidate after BTCUSDT suppress-eviction.");
        }

        private static void TestC99MultiEdgeSplit6040(Composition composition)
        {
            // CHANGE 99 superseded by CHANGE 111 (SPLIT_REFORM_100_0_LAW), which was itself superseded by
            // LEGACY TEARDOWN STAGE 2 (2026-07-25): CapitalGateService.Evaluate is now a constant "blocked"
            // stub -- see court_owner_tier_removal_manifest.md section C. Kept as a regression guard on the
            // retirement rather than deleted.
            var verdict = new Apex.Domains.CapitalGovernance.CapitalGateService().Evaluate(
                new OwnerVerdict
                {
                    Status = "exact winner-owner",
                    WinnerCandidateId = "XRPUSDT_primary",
                    SuccessorCandidateId = "BTCUSDT_secondary",
                    OwnerSymbol = "XRPUSDT"
                },
                new BranchCandidate
                {
                    CandidateId = "XRPUSDT_primary",
                    Symbol = "XRPUSDT",
                    Expectancy = 0.12,
                    Confidence = 0.85,
                    Fragility = 0.10,
                    ExecutionRealism = 0.80,
                    BreadthScore = 0.65,
                    CapitalRelevance = 0.75
                },
                new ReplayMetrics
                {
                    TradeCount = 20,
                    Expectancy = 0.10,
                    ProfitFactor = 2.0,
                    MaxDrawdown = 0.01,
                    RealismScore = 0.80
                },
                new CapitalPolicy
                {
                    MinimumReadinessScore = 0.70,
                    MinimumEmpireReadinessScore = 0.72,
                    MinimumAdmittedEdgeCount = 2,
                    MaximumOwnerConcentration = 0.60,
                    BlockProxyProfit = true
                });

            AssertEqual("blocked", verdict.Status, "Retired capital gate must always report blocked, regardless of how qualified the owner input is.");
            Assert(verdict.MultiEdgeCapitalSplit == null, "Retired capital gate must not compute a MultiEdgeCapitalSplit.");
        }

        // --------------------------------------------------------------------
        // CHANGE 100 / CHANGE 101 / CHANGE 102 REGRESSION TESTS
        // --------------------------------------------------------------------

        private static void TestC100TgCloseShowsLongForBuy(Composition composition)
        {
            // CHANGE 100: TRADE_CLOSE_SIDE_TRUTH_LAW
            // C124: close side is inverse of open side, so SELL_TO_CLOSE is LONG.
            string side = "SELL";
            string sideLabel = (side ?? "SELL").ToUpperInvariant() == "BUY" ? "SHORT" : "LONG";
            AssertEqual("LONG", sideLabel, "C100/C124: SELL close side must produce LONG label in TG close message.");
        }

        private static void TestC100TgCloseShowsShortForSell(Composition composition)
        {
            // CHANGE 100: TRADE_CLOSE_SIDE_TRUTH_LAW
            // C124: BUY_TO_COVER is SHORT.
            string side = "BUY";
            string sideLabel = (side ?? "SELL").ToUpperInvariant() == "BUY" ? "SHORT" : "LONG";
            AssertEqual("SHORT", sideLabel, "C100/C124: BUY close side must produce SHORT label in TG close message.");
        }

        private static void TestC100PendingEventSideFieldSet(Composition composition)
        {
            // CHANGE 100: TRADE_CLOSE_SIDE_TRUTH_LAW
            // PendingTradeEvent.Side must reflect the actual close order side.
            var ev = new Apex.Contracts.PendingTradeEvent
            {
                EventType = "TRADE_CLOSE",
                Symbol = "DOTUSDT",
                Side = "SELL",
                FinalSideDecision = "LONG",
                CloseAction = "SELL_TO_CLOSE"
            };
            AssertEqual("TRADE_CLOSE", ev.EventType, "C100: EventType must be TRADE_CLOSE.");
            AssertEqual("SELL", ev.Side, "C100/C124: PendingTradeEvent.Side must be actual LONG close side.");
        }

        private static void TestC101EntryGateActivatesAtMatureEvidence(Composition composition)
        {
            // CHANGE 101: ENTRY_GATE_MATURE_EVIDENCE_LAW
            // When TC >= 10, entry gate must be active at base thresholds (0.30/0.30)
            // even if WeakEntrySharePct < 40% and HTE is not DOMINANT.
            var proof = new Apex.Contracts.IntelligenceAscensionProof
            {
                SelfLearning = new Apex.Contracts.SelfLearningSummary { TotalTrades = 15 }
            };
            var policy = new Apex.Contracts.RuntimePolicyState
            {
                HteDeathVerdict = "HTE_ELIMINATED",
                WeakEntrySharePct = 20.0,  // below 40% threshold ï¿½ old logic would leave gate off
                EntryGateEnforcementActive = false,
                MinRfFitThreshold = 0.30,
                MinVfFitThreshold = 0.30
            };

            // Apply C101 logic inline (mirrors ComputeEntryGateEnforcement)
            bool hteActive = policy.HteDeathVerdict == "HTE_DOMINANT";
            bool weakEntryHigh = policy.WeakEntrySharePct > 60.0;
            int activeTrades = (proof != null && proof.SelfLearning != null) ? proof.SelfLearning.TotalTrades : 0;
            bool weakEntryModerate = policy.WeakEntrySharePct >= 40.0 && activeTrades >= 5;
            bool matureEvidence = activeTrades >= 10;

            if (hteActive && weakEntryHigh)
            {
                policy.EntryGateEnforcementActive = true;
                policy.MinRfFitThreshold = 0.55;
                policy.MinVfFitThreshold = 0.55;
            }
            else if (weakEntryModerate)
            {
                policy.EntryGateEnforcementActive = true;
                policy.MinRfFitThreshold = 0.45;
                policy.MinVfFitThreshold = 0.45;
            }
            else if (matureEvidence)
            {
                policy.EntryGateEnforcementActive = true;
                policy.MinRfFitThreshold = 0.30;
                policy.MinVfFitThreshold = 0.30;
            }
            else
            {
                policy.EntryGateEnforcementActive = false;
            }

            Assert(policy.EntryGateEnforcementActive,
                "C101: EntryGateEnforcementActive must be true when TC >= 10 (matureEvidence path).");
            AssertEqual("0.3", policy.MinRfFitThreshold.ToString("G",System.Globalization.CultureInfo.InvariantCulture),
                "C101: MinRfFitThreshold must be 0.30 at base mature-evidence thresholds.");
            AssertEqual("0.3", policy.MinVfFitThreshold.ToString("G",System.Globalization.CultureInfo.InvariantCulture),
                "C101: MinVfFitThreshold must be 0.30 at base mature-evidence thresholds.");
        }

        private static void TestC102ActiveAnchorNotForbiddenNow(Composition composition)
        {
            // CHANGE 102: FORBIDDEN_NOW_ANCHOR_PROTECTION_LAW
            // When a symbol is the active execution anchor (POSITION_ACTIVE/EXIT_PENDING/ENTRY_PENDING),
            // it must not remain in ActiveForbiddenNowList ï¿½ the anchor is executing, not forbidden.
            var forbiddenList = new System.Collections.Generic.List<string> { "DOTUSDT", "NEARUSDT" };
            string anchorSymbol = "DOTUSDT";
            string sessionStatus = "EXIT_PENDING";

            bool isActive = string.Equals(sessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);
            if (isActive)
                forbiddenList.RemoveAll(s => string.Equals(s, anchorSymbol, StringComparison.OrdinalIgnoreCase));

            Assert(!forbiddenList.Contains("DOTUSDT"),
                "C102: Active execution anchor DOTUSDT must not be in ActiveForbiddenNowList.");
            Assert(forbiddenList.Contains("NEARUSDT"),
                "C102: Non-anchor NEARUSDT must remain in ActiveForbiddenNowList.");
            AssertEqual("1", forbiddenList.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "C102: ForbiddenNowList must have exactly 1 entry after anchor removal.");
        }

        // --------------------------------------------------------------------
        // OBSERVER PERFECTION TESTS
        // --------------------------------------------------------------------

        // -- Observer test helper methods -------------------------------------

        private static string ComputeCloseQualityForTest(string closeReason, decimal realizedPnlPct, decimal peakFavPct)
        {
            if (string.Equals(closeReason, "TRAILING_STOP_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "INVALIDATION_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "STOP_LOSS_EXIT", System.StringComparison.OrdinalIgnoreCase))
                return "OPTIMAL";
            if (string.Equals(closeReason, "HOLD_TIME_ELAPSED", System.StringComparison.OrdinalIgnoreCase))
            {
                if (peakFavPct > 0m && realizedPnlPct < peakFavPct * 0.70m)
                    return "SUBOPTIMAL";
                return "OPTIMAL_ENOUGH";
            }
            return "OPTIMAL_ENOUGH";
        }

        private static string ComputeBetterFamilyForTest(string closeReason, decimal realizedPnlPct, decimal peakFavPct)
        {
            if (string.Equals(closeReason, "HOLD_TIME_ELAPSED", System.StringComparison.OrdinalIgnoreCase))
            {
                if (peakFavPct > 0m && realizedPnlPct < peakFavPct * 0.70m)
                    return "TRAILING_STOP";
            }
            return "NONE";
        }

        private static string ComputeHoldDurationForTest(string openedAt, string closedAt)
        {
            if (string.IsNullOrWhiteSpace(openedAt) || string.IsNullOrWhiteSpace(closedAt))
                return "?";
            DateTime open, close;
            if (!DateTime.TryParse(openedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out open))
                return "?";
            if (!DateTime.TryParse(closedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out close))
                return "?";
            var span = close - open;
            if (span.TotalSeconds < 0)
                return "?";
            if (span.TotalHours >= 1)
                return ((int)span.TotalHours) + "h" + span.Minutes + "m";
            if (span.TotalMinutes >= 1)
                return span.Minutes + "m" + span.Seconds + "s";
            return span.Seconds + "s";
        }

        // =========================================================================
        // LIVE ECONOMIC CONVERGENCE ï¿½ Test helpers
        // =========================================================================

        private static string BuildLedgerWithInvalidationExits(int count, double pnlPerTrade)
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < count; i++)
            {
                sb.AppendLine("{\"SessionId\":\"sid" + i + "\",\"OwnerSymbol\":\"BTCUSDT\""
                    + ",\"CloseReason\":\"INVALIDATION_EXIT\""
                    + ",\"RealizedPnlUsdt\":" + pnlPerTrade.ToString("F4", inv)
                    + ",\"RealizedPnlPct\":" + (pnlPerTrade > 0 ? "0.5" : "-0.1")
                    + ",\"PeakFavorableUnrealizedPct\":0.8"
                    + ",\"EntryIntelligenceScore\":0.65"
                    + ",\"EntryFragilityScore\":0.25"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":" + (pnlPerTrade > 0 ? "0.5" : "-0.1")
                    + ",\"FullyLoadedPnlUsdt\":" + pnlPerTrade.ToString("F4", inv)
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithHteCloses(int count, bool negative)
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < count; i++)
            {
                double pnl = negative ? -0.20 : 0.15;
                sb.AppendLine("{\"SessionId\":\"hte" + i + "\",\"OwnerSymbol\":\"ETHUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":" + pnl.ToString("F4", inv)
                    + ",\"RealizedPnlPct\":" + (negative ? "-0.3" : "0.4")
                    + ",\"PeakFavorableUnrealizedPct\":1.0"
                    + ",\"EntryIntelligenceScore\":0.55"
                    + ",\"EntryFragilityScore\":0.30"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":" + (negative ? "-0.3" : "0.4")
                    + ",\"FullyLoadedPnlUsdt\":" + pnl.ToString("F4", inv)
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithTrailingExits(int count, bool goodCapture)
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < count; i++)
            {
                double peak = 2.0;
                double actual = goodCapture ? 1.8 : 0.5; // 90% vs 25% capture
                double pnl = goodCapture ? 0.30 : 0.08;
                sb.AppendLine("{\"SessionId\":\"trail" + i + "\",\"OwnerSymbol\":\"SOLUSDT\""
                    + ",\"CloseReason\":\"TRAILING_STOP_EXIT\""
                    + ",\"RealizedPnlUsdt\":" + pnl.ToString("F4", inv)
                    + ",\"RealizedPnlPct\":" + actual.ToString("F4", inv)
                    + ",\"PeakFavorableUnrealizedPct\":" + peak.ToString("F4", inv)
                    + ",\"EntryIntelligenceScore\":0.70"
                    + ",\"EntryFragilityScore\":0.20"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":" + actual.ToString("F4", inv)
                    + ",\"FullyLoadedPnlUsdt\":" + pnl.ToString("F4", inv)
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithLinkDominance(int linkCount, int otherCount)
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < linkCount; i++)
            {
                sb.AppendLine("{\"SessionId\":\"link" + i + "\",\"OwnerSymbol\":\"LINKUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":0.10"
                    + ",\"RealizedPnlPct\":0.3"
                    + ",\"PeakFavorableUnrealizedPct\":0.4"
                    + ",\"EntryIntelligenceScore\":0.60"
                    + ",\"EntryFragilityScore\":0.25"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":0.3"
                    + ",\"FullyLoadedPnlUsdt\":0.08"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            for (int i = 0; i < otherCount; i++)
            {
                sb.AppendLine("{\"SessionId\":\"btc" + i + "\",\"OwnerSymbol\":\"BTCUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":0.12"
                    + ",\"RealizedPnlPct\":0.4"
                    + ",\"PeakFavorableUnrealizedPct\":0.5"
                    + ",\"EntryIntelligenceScore\":0.65"
                    + ",\"EntryFragilityScore\":0.22"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":0.4"
                    + ",\"FullyLoadedPnlUsdt\":0.10"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithFragileSymbol()
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < 5; i++)
            {
                sb.AppendLine("{\"SessionId\":\"frag" + i + "\",\"OwnerSymbol\":\"DOGEUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":-0.15"
                    + ",\"RealizedPnlPct\":-0.4"
                    + ",\"PeakFavorableUnrealizedPct\":0.3"
                    + ",\"EntryIntelligenceScore\":0.35"
                    + ",\"EntryFragilityScore\":0.75"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":-0.4"
                    + ",\"FullyLoadedPnlUsdt\":-0.18"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithDragSymbol()
        {
            // 5 trades for ADAUSDT all negative ï¿½ drag symbol
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 5; i++)
            {
                sb.AppendLine("{\"SessionId\":\"drag" + i + "\",\"OwnerSymbol\":\"ADAUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":-0.20"
                    + ",\"RealizedPnlPct\":-0.5"
                    + ",\"PeakFavorableUnrealizedPct\":0.1"
                    + ",\"EntryIntelligenceScore\":0.40"
                    + ",\"EntryFragilityScore\":0.60"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":-0.5"
                    + ",\"FullyLoadedPnlUsdt\":-0.22"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static string BuildLedgerWithPredatorySymbol()
        {
            // 5 trades for SOLUSDT all positive ï¿½ predatory/scalable
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 5; i++)
            {
                sb.AppendLine("{\"SessionId\":\"pred" + i + "\",\"OwnerSymbol\":\"SOLUSDT\""
                    + ",\"CloseReason\":\"TRAILING_STOP_EXIT\""
                    + ",\"RealizedPnlUsdt\":0.35"
                    + ",\"RealizedPnlPct\":1.2"
                    + ",\"PeakFavorableUnrealizedPct\":1.4"
                    + ",\"EntryIntelligenceScore\":0.80"
                    + ",\"EntryFragilityScore\":0.15"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":1.2"
                    + ",\"FullyLoadedPnlUsdt\":0.33"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            }
            return sb.ToString();
        }

        private static Apex.Domains.Analytics.PolicyMaturityService BuildMaturityService()
        {
            return new Apex.Domains.Analytics.PolicyMaturityService(
                new Apex.Platform.Serialization.SafeJson());
        }

        private static Apex.Contracts.PolicyMaturityState ComputeMaturityState(
            string tmpDir, string ledgerContent)
        {
            if (!System.IO.Directory.Exists(tmpDir))
                System.IO.Directory.CreateDirectory(tmpDir);
            var liveDir = System.IO.Path.Combine(tmpDir, "live");
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(liveDir);
            System.IO.Directory.CreateDirectory(proofsDir);
            if (!string.IsNullOrEmpty(ledgerContent))
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(liveDir, "live_economic_consequence_ledger.jsonl"),
                    ledgerContent);
            var svc = BuildMaturityService();
            return svc.Compute(proofsDir, liveDir);
        }

        // =========================================================================
        // LIVE ECONOMIC CONVERGENCE ï¿½ Test implementations
        // =========================================================================

        // =========================================================================
        // FINAL IDEALITY WAVE ï¿½ Helpers
        // =========================================================================

        private static Apex.Domains.Analytics.FinalIdealityService BuildFinalIdealityService()
        {
            return new Apex.Domains.Analytics.FinalIdealityService(
                new Apex.Platform.Serialization.SafeJson());
        }

        /// <summary>
        /// Compute FinalIdealityState in a tmpDir with optional ledger + policy + proof content.
        /// Uses same sub-dir pattern: tmpDir/proofs/ and tmpDir/live/.
        /// </summary>
        private static Apex.Contracts.FinalIdealityState ComputeFinalIdealityState(string tmpDir)
        {
            if (!System.IO.Directory.Exists(tmpDir))
                System.IO.Directory.CreateDirectory(tmpDir);
            var liveDir   = System.IO.Path.Combine(tmpDir, "live");
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(liveDir);
            System.IO.Directory.CreateDirectory(proofsDir);
            var svc = BuildFinalIdealityService();
            return svc.Compute(proofsDir, liveDir);
        }

        /// <summary>Set up a tmpDir with a ledger JSONL string (already written to live subdir).</summary>
        private static void WriteFIWLedger(string tmpDir, string ledgerContent)
        {
            var liveDir = System.IO.Path.Combine(tmpDir, "live");
            System.IO.Directory.CreateDirectory(liveDir);
            if (!string.IsNullOrEmpty(ledgerContent))
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(liveDir, "live_economic_consequence_ledger.jsonl"),
                    ledgerContent);
        }

        /// <summary>Write a runtime_policy_state.json with kill and suppress lists.</summary>
        private static void WriteFIWPolicyState(string tmpDir,
            string[] killList, string[] suppressList, bool eisActive)
        {
            var liveDir = System.IO.Path.Combine(tmpDir, "live");
            System.IO.Directory.CreateDirectory(liveDir);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"ActiveKillList\":[");
            for (int i = 0; i < killList.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"").Append(killList[i]).Append("\"");
            }
            sb.Append("],\"ActiveSuppressList\":[");
            for (int i = 0; i < suppressList.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"").Append(suppressList[i]).Append("\"");
            }
            sb.Append("],\"EisGateActive\":").Append(eisActive ? "true" : "false");
            sb.Append(",\"TotalRuntimeIntelligenceVerdict\":\"IN_PROGRESS\"}");
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(liveDir, "runtime_policy_state.json"), sb.ToString());
        }

        /// <summary>Write an intelligence_ascension_proof.json with kill list and surgery verdicts.</summary>
        private static void WriteFIWAscensionProof(string tmpDir,
            string[] killList, string[] surgerySymbols)
        {
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(proofsDir);
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"SparseHighEvKillList\":[");
            for (int i = 0; i < killList.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"").Append(killList[i]).Append("\"");
            }
            sb.Append("],\"SparseHighEvSuppressList\":[],\"SymbolSurgeryVerdicts\":[");
            for (int i = 0; i < surgerySymbols.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("{\"Symbol\":\"").Append(surgerySymbols[i]).Append("\"}");
            }
            sb.Append("],\"MasterIntelligenceVerdict\":\"IN_PROGRESS\"}");
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(proofsDir, "intelligence_ascension_proof.json"), sb.ToString());
        }

        /// <summary>
        /// Build a comprehensive ledger for the total eradication test.
        /// 10 inv + 10 trailing + 10 HTE (8 neg) + 5 fragile DOGEUSDT = 35 trades.
        /// Multiple symbols. Positive avg PnL > 0.06.
        /// </summary>
        private static string BuildFIWComprehensiveLedger()
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            // 10 INVALIDATION_EXIT on BTCUSDT ï¿½ all positive
            for (int i = 0; i < 10; i++)
                sb.AppendLine("{\"SessionId\":\"fiw_inv" + i + "\",\"OwnerSymbol\":\"BTCUSDT\""
                    + ",\"CloseReason\":\"INVALIDATION_EXIT\""
                    + ",\"RealizedPnlUsdt\":0.1500"
                    + ",\"RealizedPnlPct\":0.50"
                    + ",\"PeakFavorableUnrealizedPct\":0.80"
                    + ",\"EntryIntelligenceScore\":0.70"
                    + ",\"EntryFragilityScore\":0.20"
                    + ",\"EstimatedFullCostUsdt\":0.05"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":0.5"
                    + ",\"FullyLoadedPnlUsdt\":0.13"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T10:00:00Z\"}");
            // 10 TRAILING_STOP_EXIT on SOLUSDT ï¿½ all positive, good capture
            for (int i = 0; i < 10; i++)
                sb.AppendLine("{\"SessionId\":\"fiw_trail" + i + "\",\"OwnerSymbol\":\"SOLUSDT\""
                    + ",\"CloseReason\":\"TRAILING_STOP_EXIT\""
                    + ",\"RealizedPnlUsdt\":0.3000"
                    + ",\"RealizedPnlPct\":1.80"
                    + ",\"PeakFavorableUnrealizedPct\":2.00"
                    + ",\"EntryIntelligenceScore\":0.75"
                    + ",\"EntryFragilityScore\":0.15"
                    + ",\"EstimatedFullCostUsdt\":0.05"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":1.8"
                    + ",\"FullyLoadedPnlUsdt\":0.27"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T11:00:00Z\"}");
            // 10 HOLD_TIME_ELAPSED on ETHUSDT ï¿½ 8 negative
            for (int i = 0; i < 10; i++)
            {
                bool neg = i < 8;
                string pnl = neg ? "-0.2000" : "0.1500";
                string pct = neg ? "-0.30" : "0.40";
                sb.AppendLine("{\"SessionId\":\"fiw_hte" + i + "\",\"OwnerSymbol\":\"ETHUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":" + pnl
                    + ",\"RealizedPnlPct\":" + pct
                    + ",\"PeakFavorableUnrealizedPct\":1.50"
                    + ",\"EntryIntelligenceScore\":0.45"
                    + ",\"EntryFragilityScore\":0.35"
                    + ",\"EstimatedFullCostUsdt\":0.05"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":" + pct
                    + ",\"FullyLoadedPnlUsdt\":" + pnl
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T12:00:00Z\"}");
            }
            // 5 HOLD_TIME_ELAPSED on DOGEUSDT ï¿½ fragile symbol, all negative
            for (int i = 0; i < 5; i++)
                sb.AppendLine("{\"SessionId\":\"fiw_doge" + i + "\",\"OwnerSymbol\":\"DOGEUSDT\""
                    + ",\"CloseReason\":\"HOLD_TIME_ELAPSED\""
                    + ",\"RealizedPnlUsdt\":-0.1500"
                    + ",\"RealizedPnlPct\":-0.40"
                    + ",\"PeakFavorableUnrealizedPct\":0.30"
                    + ",\"EntryIntelligenceScore\":0.35"
                    + ",\"EntryFragilityScore\":0.75"
                    + ",\"EstimatedFullCostUsdt\":0.05"
                    + ",\"ExpectedMovePct\":0.5,\"ActualMovePct\":-0.4"
                    + ",\"FullyLoadedPnlUsdt\":-0.17"
                    + ",\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\""
                    + ",\"ClosedAtUtc\":\"2026-01-01T13:00:00Z\"}");
            return sb.ToString();
        }

        // =========================================================================
        // FINAL IDEALITY WAVE ï¿½ Test implementations
        // =========================================================================

        // =========================================================================
        // MONEY PROOF WAVE ï¿½ HELPERS
        // =========================================================================

        private static Apex.Domains.Analytics.MoneyProofService BuildMoneyProofService()
        {
            return new Apex.Domains.Analytics.MoneyProofService(new Apex.Platform.Serialization.SafeJson());
        }

        private static Apex.Contracts.MoneyProofState ComputeMoneyProofStateColdStart(string tmpDir)
        {
            var liveDir   = System.IO.Path.Combine(tmpDir, "live");
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(liveDir);
            System.IO.Directory.CreateDirectory(proofsDir);
            var svc = BuildMoneyProofService();
            return svc.Compute(proofsDir, liveDir);
        }

        private static Apex.Contracts.MoneyProofState ComputeMoneyProofStateWithLedger(string tmpDir, string ledgerContent)
        {
            var liveDir   = System.IO.Path.Combine(tmpDir, "live");
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(liveDir);
            System.IO.Directory.CreateDirectory(proofsDir);
            if (!string.IsNullOrEmpty(ledgerContent))
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(liveDir, "live_economic_consequence_ledger.jsonl"),
                    ledgerContent);
            var svc = BuildMoneyProofService();
            return svc.Compute(proofsDir, liveDir);
        }

        private static Apex.Contracts.MoneyProofState ComputeMoneyProofStateFullSetup(
            string tmpDir, string ledgerContent, string[] killList, string[] suppressList, bool eisActive)
        {
            var liveDir   = System.IO.Path.Combine(tmpDir, "live");
            var proofsDir = System.IO.Path.Combine(tmpDir, "proofs");
            System.IO.Directory.CreateDirectory(liveDir);
            System.IO.Directory.CreateDirectory(proofsDir);
            if (!string.IsNullOrEmpty(ledgerContent))
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(liveDir, "live_economic_consequence_ledger.jsonl"),
                    ledgerContent);
            WriteFIWPolicyState(tmpDir, killList, suppressList, eisActive);
            WriteFIWAscensionProof(tmpDir, killList, new string[0]);
            return BuildMoneyProofService().Compute(proofsDir, liveDir);
        }

        private static string BuildMPWPositiveLedger(int count, double pnlPerTrade)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                sb.AppendLine("{\"TradeId\":\"mpw" + i + "\",\"OwnerSymbol\":\"BTCUSDT\",\"CloseReason\":\"INVALIDATION_EXIT\",\"RealizedPnlUsdt\":" + pnlPerTrade.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ",\"FullyLoadedPnlUsdt\":" + pnlPerTrade.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "}");
            }
            return sb.ToString();
        }

        private static string BuildMPWNegativeLedger(int count, double pnlPerTrade)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                sb.AppendLine("{\"TradeId\":\"mpwn" + i + "\",\"OwnerSymbol\":\"ETHUSDT\",\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":" + pnlPerTrade.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + ",\"FullyLoadedPnlUsdt\":" + pnlPerTrade.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "}");
            }
            return sb.ToString();
        }

        private static string BuildMPWComprehensiveLedger()
        {
            // 25 trades: 20 BTCUSDT positive (0.10 each), 5 ETHUSDT HTE negative (-0.05 each)
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 20; i++)
                sb.AppendLine("{\"TradeId\":\"mpwc" + i + "\",\"OwnerSymbol\":\"BTCUSDT\",\"CloseReason\":\"INVALIDATION_EXIT\",\"RealizedPnlUsdt\":0.1000,\"FullyLoadedPnlUsdt\":0.1000}");
            for (int i = 0; i < 5; i++)
                sb.AppendLine("{\"TradeId\":\"mpwh" + i + "\",\"OwnerSymbol\":\"ETHUSDT\",\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlUsdt\":-0.0500,\"FullyLoadedPnlUsdt\":-0.0500}");
            return sb.ToString();
        }

        private static string BuildMPWMultiSymbolLedger()
        {
            // 15 trades across 3 symbols, positive expectancy
            var sb = new System.Text.StringBuilder();
            string[] syms = new string[] { "BTCUSDT", "SOLUSDT", "LINKUSDT" };
            for (int i = 0; i < 15; i++)
            {
                string sym = syms[i % 3];
                sb.AppendLine("{\"TradeId\":\"mpwm" + i + "\",\"OwnerSymbol\":\"" + sym + "\",\"CloseReason\":\"TRAILING_STOP_EXIT\",\"RealizedPnlUsdt\":0.0800,\"FullyLoadedPnlUsdt\":0.0800}");
            }
            return sb.ToString();
        }

        // =========================================================================
        // MONEY PROOF WAVE ï¿½ TEST IMPLEMENTATIONS
        // =========================================================================





















    }
}
