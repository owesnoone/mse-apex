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










        // -- TotalProfitMaxMasterTZ Tests --------------------------------------



























































































































































































        private static void TestDiscoveryContextScoreOrdering(Composition composition)
        {
            var svc = new Apex.Domains.MarketDiscovery.MarketDiscoveryService();
            var discovery = svc.Run(new PolicyBundleDefaults().Discovery, DateTime.UtcNow);
            Assert(discovery.Universe.Count > 0, "Discovery must return a non-empty universe.");
            Assert(discovery.Universe.All(s => !string.IsNullOrWhiteSpace(s.Session)), "Every discovery slice must have a session.");
            Assert(discovery.Universe.All(s => !string.IsNullOrWhiteSpace(s.Regime)), "Every discovery slice must have a regime.");
        }

        private static void TestPredatorCourtFitMatrixScoring(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(defaults.Discovery, DateTime.UtcNow);
            var candidates = new BranchFactoryService().Generate(discovery, defaults.Factory);
            var scored = candidates;
            Assert(scored.All(c => c.RegimeFamilyFitScore >= 0 && c.RegimeFamilyFitScore <= 1.0),
                "RegimeFamilyFitScore must be in [0, 1] for all scored candidates.");
            Assert(scored.All(c => c.MotifSessionFitScore >= 0 && c.MotifSessionFitScore <= 1.0),
                "MotifSessionFitScore must be in [0, 1] for all scored candidates.");
            Assert(scored.All(c => c.VolatilityFamilyFitScore >= 0 && c.VolatilityFamilyFitScore <= 1.0),
                "VolatilityFamilyFitScore must be in [0, 1] for all scored candidates.");
            Assert(scored.All(c => !string.IsNullOrWhiteSpace(c.ExpectedContext)),
                "ExpectedContext must be populated for all scored candidates.");
        }

        private static void TestEdgeClusterRanking(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(defaults.Discovery, DateTime.UtcNow);
            var candidates = new BranchFactoryService().Generate(discovery, defaults.Factory);
            var scored = candidates;
            var alive = scored.Where(c => c.Alive).ToList();
            var svc = new Apex.Domains.EdgeDiscovery.EdgeClusterRankingService();
            var clusters = svc.Rank(alive);
            Assert(clusters != null, "EdgeClusterRankingService must return a result.");
            var validGrades = new HashSet<string>
            {
                "DOMINATION_CLUSTER", "PREDATORY_CLUSTER", "STRONG_CLUSTER",
                "VIABLE_CLUSTER", "DRAG_CLUSTER", "FRAGILE_CLUSTER", "FORBIDDEN_CLUSTER"
            };
            Assert(clusters.All(cl => validGrades.Contains(cl.ClusterGrade)),
                "All clusters must have a valid grade.");
        }

        private static void TestNarrowLoopDetection(Composition composition)
        {
            // Create a synthetic queue dominated by one family
            var dominated = new List<BranchCandidate>();
            for (int i = 0; i < 8; i++)
            {
                dominated.Add(new BranchCandidate
                {
                    CandidateId = "c" + i, Family = "breakout", StructuralMotif = "breakout-continuation",
                    Regime = "trend", Session = "us", Alive = true
                });
            }
            dominated.Add(new BranchCandidate
            {
                CandidateId = "c8", Family = "momentum", StructuralMotif = "momentum-cascade",
                Regime = "trend", Session = "us", Alive = true
            });

            var svc = new Apex.Domains.EdgeDiscovery.NarrowLoopService();
            var state = svc.Analyze(dominated, new List<BranchCandidate>(), 0);
            Assert(state.NarrowLoopScore > 0, "NarrowLoopScore must be positive when one family dominates.");
            Assert(state.RecycledFamilies.Count > 0, "RecycledFamilies must be non-empty under dominated queue.");
        }

        private static void TestCandidateEmitterGating(Composition composition)
        {
            var clusters = new List<EdgeCluster>
            {
                new EdgeCluster { ClusterId = "c1", ClusterGrade = "VIABLE_CLUSTER", Stability = 0.5,
                    Family = "mean-reversion", Motif = "reversion-reclaim", Regime = "range", Session = "asia",
                    GrossExpectancy = 0.06, NetExpectancy = 0.02, FullyLoadedExpectancy = 0.015,
                    FailureModes = new List<string> { "none-identified" } },
                new EdgeCluster { ClusterId = "c2", ClusterGrade = "STRONG_CLUSTER", Stability = 0.7,
                    Family = "breakout", Motif = "breakout-continuation", Regime = "trend", Session = "us",
                    GrossExpectancy = 0.10, NetExpectancy = 0.06, FullyLoadedExpectancy = 0.055,
                    FailureModes = new List<string> { "none-identified" } },
                new EdgeCluster { ClusterId = "c3", ClusterGrade = "DOMINATION_CLUSTER", Stability = 0.85,
                    Family = "momentum", Motif = "momentum-cascade", Regime = "trend", Session = "us",
                    GrossExpectancy = 0.15, NetExpectancy = 0.11, FullyLoadedExpectancy = 0.10,
                    FailureModes = new List<string> { "none-identified" } }
            };

            var emitter = new Apex.Domains.EdgeDiscovery.CandidateEmitterService();
            var emitted = emitter.Emit(clusters, DateTime.UtcNow);

            AssertEqual("2", emitted.Count.ToString(), "Emitter must emit only STRONG and DOMINATION clusters (not VIABLE).");
            Assert(emitted.All(r => !string.IsNullOrWhiteSpace(r.ExpectedWhyThisShouldWin)),
                "All emitted records must have an ExpectedWhyThisShouldWin reason.");
        }

        private static void TestExpectationVsRealityGapClassification(Composition composition)
        {
            var entry = new ExpectationEntryRecord
            {
                CandidateId = "test-c1", Symbol = "BTCUSDT", Family = "breakout",
                Motif = "breakout-continuation", Regime = "trend", Session = "us",
                ExpectedGrossPnl = 0.09, ExpectedNetPnl = 0.05, ExpectedFullyLoadedPnl = 0.045,
                ExpectedCaptureRatio = 0.7, ExpectedMoveToCostRatio = 2.25, ExpectedConfidence = 0.72,
                ExpectedExitReason = "DYNAMIC_EXIT_SIGNAL", ExpectedContext = "family=breakout regime=trend",
                ExpectedFailureModes = "none-identified",
                ExpectedWhyThisTradeExists = "breakout/trend cluster strong",
                ExpectedWhyThisShouldWin = "Strong-grade: passes all economic gates",
                EntryTimestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
            };

            var svc = new Apex.Domains.EdgeDiscovery.ExpectationVsRealityService();
            var gap = svc.Analyze(entry, -0.02, -0.06, "STOP_LOSS");
            Assert(gap != null, "Analyze must return a gap record.");
            Assert(gap.GapClassification != "EXPECTATION_ACCURATE",
                "Gap must not be ACCURATE when actual net is deeply negative vs expected.");
            Assert(!string.IsNullOrWhiteSpace(gap.PrimaryGapOwner),
                "PrimaryGapOwner must be populated.");
            Assert(!string.IsNullOrWhiteSpace(gap.FeedbackAction),
                "FeedbackAction must be populated.");
        }

        private static void TestFeedbackLoopNarrowLoopAndVerdict(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(defaults.Discovery, DateTime.UtcNow);
            var candidates = new BranchFactoryService().Generate(discovery, defaults.Factory);
            var scored = candidates;
            var tierState = new TierState { TerminalTruthStatus = "zero-terminal-truth", Candidates = scored };

            var feedback = new Apex.Domains.FeedbackLoop.FeedbackLoopService().Build(
                tierState,
                new OwnerVerdict { Status = "hard no-winner" },
                new CapitalVerdict { Status = "denied" },
                new ReplayMetrics { Expectancy = 0.04, ProfitFactor = 1.3 },
                "portfolio-pressure-test",
                null,
                null);

            Assert(!string.IsNullOrWhiteSpace(feedback.ExpectancyDecayState),
                "FeedbackLoop must publish an ExpectancyDecayState.");
            Assert(!string.IsNullOrWhiteSpace(feedback.DiscoveryStrengthVerdict),
                "FeedbackLoop must publish a DiscoveryStrengthVerdict.");
            Assert(feedback.Notes.Count > 0,
                "FeedbackLoop must populate at least one note.");
        }

        private static void TestExpectationEntryRecordFields(Composition composition)
        {
            var clusters = new List<EdgeCluster>
            {
                new EdgeCluster
                {
                    ClusterId = "field-test-cluster", ClusterGrade = "PREDATORY_CLUSTER",
                    Stability = 0.72, Family = "mean-reversion", Motif = "reversion-reclaim",
                    Regime = "range", Session = "asia",
                    GrossExpectancy = 0.08, NetExpectancy = 0.04, FullyLoadedExpectancy = 0.035,
                    FailureModes = new List<string> { "none-identified" }
                }
            };
            var emitter = new Apex.Domains.EdgeDiscovery.CandidateEmitterService();
            var records = emitter.Emit(clusters, DateTime.UtcNow);
            Assert(records.Count == 1, "Emitter must emit exactly one PREDATORY cluster.");
            var r = records[0];
            Assert(!string.IsNullOrWhiteSpace(r.EntryTimestamp), "EntryTimestamp must be populated.");
            Assert(!string.IsNullOrWhiteSpace(r.ExpectedContext), "ExpectedContext must be populated.");
            Assert(!string.IsNullOrWhiteSpace(r.ExpectedExitReason), "ExpectedExitReason must be populated.");
            Assert(r.ExpectedCaptureRatio > 0, "ExpectedCaptureRatio must be positive.");
            Assert(r.ExpectedConfidence > 0, "ExpectedConfidence must be positive.");
        }

        private static void TestClusterGradeOrdering(Composition composition)
        {
            var alive = new List<BranchCandidate>
            {
                new BranchCandidate { CandidateId = "a1", Family = "breakout", StructuralMotif = "breakout-continuation",
                    Regime = "trend", Session = "us", Alive = true, Expectancy = 0.12, Fragility = 0.15,
                    BreadthScore = 0.7, RegimeFamilyFitScore = 0.92, MotifSessionFitScore = 0.90,
                    VolatilityFamilyFitScore = 0.80 },
                new BranchCandidate { CandidateId = "b1", Family = "carry", StructuralMotif = "carry-trend",
                    Regime = "trend", Session = "us", Alive = true, Expectancy = 0.05, Fragility = 0.35,
                    BreadthScore = 0.4, RegimeFamilyFitScore = 0.55, MotifSessionFitScore = 0.55,
                    VolatilityFamilyFitScore = 0.55 }
            };

            var svc = new Apex.Domains.EdgeDiscovery.EdgeClusterRankingService();
            var clusters = svc.Rank(alive);
            Assert(clusters.Count >= 1, "Ranking must return at least one cluster.");
            // The breakout/trend cluster should rank first
            if (clusters.Count >= 2)
            {
                Assert(string.Compare(clusters[0].ClusterGrade, clusters[1].ClusterGrade, StringComparison.Ordinal) >= 0 ||
                       clusters[0].FullyLoadedExpectancy >= clusters[1].FullyLoadedExpectancy,
                    "Higher-scoring cluster must rank first.");
            }
        }

        private static void TestNarrowLoopAbsoluteVerdict(Composition composition)
        {
            // 100% same family = absolute narrow loop
            var dominated = Enumerable.Range(0, 10).Select(i => new BranchCandidate
            {
                CandidateId = "nd" + i, Family = "mean-reversion",
                StructuralMotif = "reversion-reclaim", Regime = "range",
                Session = "asia", Alive = true
            }).ToList();

            var svc = new Apex.Domains.EdgeDiscovery.NarrowLoopService();
            var state = svc.Analyze(dominated, new List<BranchCandidate>(), 5);
            AssertEqual("NARROW_LOOP_ABSOLUTE", state.NarrowLoopVerdict,
                "Verdict must be NARROW_LOOP_ABSOLUTE when 100% same family.");
        }

        // -----------------------------------------------------------------------
        // ANALYTICS TESTS
        // -----------------------------------------------------------------------












        // -----------------------------------------------------------------------
        // INTELLIGENCE ASCENSION WAVE TESTS
        // -----------------------------------------------------------------------

        private static void TestIntelligenceAscensionEmptyLedger(Composition composition)
        {
            // Service must not throw and must return a non-null proof when ledger is absent
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_ascension_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = svc.Compute(tmpDir, 1868, 1868);
                Assert(proof != null, "IntelligenceAscensionProof must not be null even when ledger is absent.");
                Assert(!string.IsNullOrEmpty(proof.WaveLabel), "WaveLabel must be set.");
                Assert(proof.SelfLearning != null, "SelfLearning summary must not be null.");
                Assert(proof.PhaseVerdicts != null, "PhaseVerdicts must not be null.");
                Assert(proof.PhaseVerdicts.Count >= 5, "At least 5 phase verdicts must be present.");
                AssertEqual("INTELLIGENCE_ASCENSION_WAVE", proof.WaveLabel, "WaveLabel must be INTELLIGENCE_ASCENSION_WAVE.");
                Assert(proof.ValidationPassedCount == 1868, "ValidationPassedCount must match.");
                Assert(proof.RecentTradeLearning != null, "RecentTradeLearning must not be null.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestIntelligenceAscensionTrailingStopCloseExact(Composition composition)
        {
            // TRAILING_STOP_EXIT + positive PnL must be classified as CLOSE_EXACT
            // This validates Change 3 (EnrichLedgerEntryForensics) indirectly via ledger reading
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_ascension_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Write a ledger with 3 TRAILING_STOP_EXIT (profit), 2 HOLD_TIME_ELAPSED (loss)
                var ledger = new System.Text.StringBuilder();
                for (int i = 0; i < 3; i++)
                    ledger.AppendLine("{\"SessionId\":\"S" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":0.35,\"CloseReason\":\"TRAILING_STOP_EXIT\",\"CloseDecisionQuality\":\"CLOSE_EXACT\",\"EntryRegimeFamilyFit\":0.72,\"EntryVolatilityFit\":0.68,\"EntryIntelligenceScore\":0.49,\"PeakFavorableUnrealizedPct\":0.48,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-01T00:00:00Z\"}");
                for (int i = 0; i < 2; i++)
                    ledger.AppendLine("{\"SessionId\":\"H" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":-0.58,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\",\"EntryRegimeFamilyFit\":0.45,\"EntryVolatilityFit\":0.40,\"EntryIntelligenceScore\":0.18,\"PeakFavorableUnrealizedPct\":0.0,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-02T00:00:00Z\"}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"), ledger.ToString());

                var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = svc.Compute(tmpDir, 1868, 1868);
                Assert(proof != null, "Proof must not be null.");
                Assert(proof.SelfLearning != null, "SelfLearning must not be null.");
                Assert(proof.SelfLearning.TotalTrades == 5, "TotalTrades must be 5. Got: " + proof.SelfLearning.TotalTrades);
                // Trailing stops fired
                Assert(proof.SelfLearning.TrailingStopFiredCount == 3, "TrailingStopFiredCount must be 3. Got: " + proof.SelfLearning.TrailingStopFiredCount);
                Assert(proof.SelfLearning.TrailingStopAvgPnl > 0, "TrailingStop avg PnL must be positive.");
                // Weak entries (HTE losses with weak context) should be counted
                Assert(proof.SelfLearning.WeakEntryCount >= 2, "WeakEntryCount must include the weak-context HTE losses.");
                // Law status should show trailing stop fired
                Assert(proof.TrailingStopLawStatus.Contains("ACTIVE") || proof.TrailingStopLawStatus.Contains("FIRED"),
                    "TrailingStopLawStatus must show ACTIVE when trailing stop has fired: " + proof.TrailingStopLawStatus);
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestIntelligenceAscensionSelfLearningLawfulCount(Composition composition)
        {
            // Trades with TRAILING_STOP_EXIT + profit AND no giveback are LAWFUL (no counterfactual improvement)
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_ascension_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Write ledger with only CLOSE_EXACT trailing stop trades (lawful)
                var ledger = new System.Text.StringBuilder();
                for (int i = 0; i < 4; i++)
                    ledger.AppendLine("{\"SessionId\":\"T" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":0.40,\"CloseReason\":\"TRAILING_STOP_EXIT\",\"CloseDecisionQuality\":\"CLOSE_EXACT\",\"EntryRegimeFamilyFit\":0.72,\"EntryVolatilityFit\":0.68,\"EntryIntelligenceScore\":0.49,\"PeakFavorableUnrealizedPct\":0.35,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-01T00:00:00Z\"}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"), ledger.ToString());

                var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = svc.Compute(tmpDir, 1868, 1868);
                Assert(proof != null, "Proof must not be null.");
                Assert(proof.SelfLearning.TotalTrades == 4, "TotalTrades must be 4. Got: " + proof.SelfLearning.TotalTrades);
                // All trailing stop + profit = lawful (CLOSE_EXACT = no improvement available)
                Assert(proof.SelfLearning.CounterfactualOpportunityTrades == 0,
                    "No counterfactual opportunity when all trades are TRAILING_STOP_EXIT CLOSE_EXACT.");
                Assert(proof.AllLawsLawful, "AllLawsLawful must be true when no counterfactual opportunity exists.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestIntelligenceAscensionEntryIntelligenceClass(Composition composition)
        {
            // EntryIntelligenceScore = rfFit * vfFit: WEAK(<0.30), MODERATE(0.30-0.60), STRONG(>=0.60)
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_ascension_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                // Write 3 trades: one weak (0.40*0.45=0.18), one moderate (0.65*0.55=0.36), one strong (0.80*0.80=0.64)
                var ledger = new System.Text.StringBuilder();
                ledger.AppendLine("{\"SessionId\":\"W1\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":-0.45,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\",\"EntryRegimeFamilyFit\":0.40,\"EntryVolatilityFit\":0.45,\"EntryIntelligenceScore\":0.18,\"PeakFavorableUnrealizedPct\":0.0,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-01T00:00:00Z\"}");
                ledger.AppendLine("{\"SessionId\":\"M1\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":0.05,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_EXACT\",\"EntryRegimeFamilyFit\":0.65,\"EntryVolatilityFit\":0.55,\"EntryIntelligenceScore\":0.36,\"PeakFavorableUnrealizedPct\":0.0,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-01T00:00:00Z\"}");
                ledger.AppendLine("{\"SessionId\":\"S1\",\"OwnerSymbol\":\"LINKUSDT\",\"RealizedPnlUsdt\":0.55,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"CloseDecisionQuality\":\"CLOSE_EXACT\",\"EntryRegimeFamilyFit\":0.80,\"EntryVolatilityFit\":0.80,\"EntryIntelligenceScore\":0.64,\"PeakFavorableUnrealizedPct\":0.30,\"EntryPrice\":12.50,\"EntryQty\":4.0,\"ClosedAtUtc\":\"2024-01-01T00:00:00Z\"}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"), ledger.ToString());

                var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = svc.Compute(tmpDir, 1868, 1868);
                Assert(proof != null, "Proof must not be null.");
                Assert(proof.SelfLearning.WeakEntryCount == 1, "WeakEntryCount must be 1 (score=0.18). Got: " + proof.SelfLearning.WeakEntryCount);
                Assert(proof.SelfLearning.ModerateEntryCount == 1, "ModerateEntryCount must be 1 (score=0.36). Got: " + proof.SelfLearning.ModerateEntryCount);
                Assert(proof.SelfLearning.StrongEntryCount == 1, "StrongEntryCount must be 1 (score=0.64). Got: " + proof.SelfLearning.StrongEntryCount);
                Assert(proof.SelfLearning.StrongEntryAvgPnl > proof.SelfLearning.WeakEntryAvgPnl,
                    "StrongEntry avg PnL must exceed WeakEntry avg PnL. Strong=" + proof.SelfLearning.StrongEntryAvgPnl + " Weak=" + proof.SelfLearning.WeakEntryAvgPnl);
                // Recent trade learning should have 3 records
                Assert(proof.RecentTradeLearning != null && proof.RecentTradeLearning.Count == 3,
                    "RecentTradeLearning must contain 3 records.");
                var weakRecord = proof.RecentTradeLearning.Find(r => r.SessionId == "W1");
                Assert(weakRecord != null, "Weak trade learning record must exist.");
                AssertEqual("WEAK", weakRecord.EntryIntelligenceClass, "EntryIntelligenceClass for weak entry must be WEAK.");
                var strongRecord = proof.RecentTradeLearning.Find(r => r.SessionId == "S1");
                Assert(strongRecord != null, "Strong trade learning record must exist.");
                AssertEqual("STRONG", strongRecord.EntryIntelligenceClass, "EntryIntelligenceClass for strong entry must be STRONG.");
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }

        private static void TestIntelligenceAscensionPhaseVerdicts(Composition composition)
        {
            // All phase verdicts must be populated with non-empty PhaseName, Verdict, Evidence
            var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "apex_ascension_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
                var proof = svc.Compute(tmpDir, 1868, 1868);
                Assert(proof.PhaseVerdicts != null, "PhaseVerdicts must not be null.");
                Assert(proof.PhaseVerdicts.Count >= 5, "Must have at least 5 phase verdicts. Got: " + proof.PhaseVerdicts.Count);
                foreach (var verdict in proof.PhaseVerdicts)
                {
                    Assert(!string.IsNullOrEmpty(verdict.PhaseName), "Each phase verdict must have a PhaseName.");
                    Assert(!string.IsNullOrEmpty(verdict.Verdict), "Each phase verdict must have a Verdict.");
                    Assert(!string.IsNullOrEmpty(verdict.Evidence), "Each phase verdict must have Evidence.");
                    Assert(verdict.Verdict == "PASS" || verdict.Verdict == "FAIL" || verdict.Verdict == "INSUFFICIENT_DATA" || verdict.Verdict == "MONITORING",
                        "Verdict must be PASS/FAIL/INSUFFICIENT_DATA/MONITORING, was: " + verdict.Verdict + " for phase: " + verdict.PhaseName);
                }
            }
            finally { try { System.IO.Directory.Delete(tmpDir, true); } catch { } }
        }


        // -----------------------------------------------------------------------
        // COGNITIVE OVERHAUL TESTS
        // -----------------------------------------------------------------------

        private static string BuildCognitiveOverhaulLedger()
        {
            var sb = new System.Text.StringBuilder();
            // DRAG symbol: 5 LINKUSDT trades, all negative, HTE close
            for (int i = 0; i < 5; i++)
                sb.AppendLine("{\"SessionId\":\"D" + i + "\",\"OwnerSymbol\":\"LINKUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                    + "\"RealizedPnlUsdt\":-0.80,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\","
                    + "\"EntryRegimeFamilyFit\":0.40,\"EntryVolatilityFit\":0.35,\"EntryIntelligenceScore\":0.14,"
                    + "\"PeakFavorableUnrealizedPct\":0.10,\"EntryPrice\":15.0,\"EntryQty\":10.0}");
            return sb.ToString();
        }

        private static string BuildPredatoryLedger()
        {
            var sb = new System.Text.StringBuilder();
            // PREDATORY symbol: 5 BTCUSDT trades, all profitable, invalidation/trailing exits
            for (int i = 0; i < 5; i++)
                sb.AppendLine("{\"SessionId\":\"P" + i + "\",\"OwnerSymbol\":\"BTCUSDT\",\"ClosedAtUtc\":\"2025-01-01T00:00:00Z\","
                    + "\"RealizedPnlUsdt\":1.20,\"CloseReason\":\"TRAILING_STOP_EXIT\",\"CloseDecisionQuality\":\"CLOSE_EXACT\","
                    + "\"EntryRegimeFamilyFit\":0.82,\"EntryVolatilityFit\":0.75,\"EntryIntelligenceScore\":0.62,"
                    + "\"PeakFavorableUnrealizedPct\":0.80,\"EntryPrice\":50000.0,\"EntryQty\":0.002}");
            return sb.ToString();
        }

        private static Apex.Contracts.IntelligenceAscensionProof ComputeAscensionProof(string tmpDir, string ledgerContent)
        {
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(tmpDir, "live_economic_consequence_ledger.jsonl"),
                ledgerContent);
            var svc = new Apex.Domains.Analytics.IntelligenceAscensionService();
            return svc.Compute(tmpDir, 1882, 1882);
        }

















        // -----------------------------------------------------------------------
        // OMEGA WAVE TESTS
        // -----------------------------------------------------------------------

        private static string BuildOmegaLedger(int wrongReasonCount, int tooLateCount, int exactCount)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < wrongReasonCount; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.60,\"EstimatedFullCostUsdt\":0.25,\"FullyLoadedPnlUsdt\":-0.85,\"ExpectedMovePct\":0.55,\"ActualMovePct\":0.18,\"ExpectationRealityGapClass\":\"EXPECTATION_HOLD_BLIND\",\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"CloseDecisionQuality\":\"CLOSE_WRONG_REASON\",\"CostResistanceClass\":\"COST_KILLED\",\"UnderperformancePrimaryOwner\":\"UNDERPERFORMANCE_BAD_EXIT\",\"OpenDecisionQuality\":\"OPEN_EXACT\",\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < tooLateCount; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.42,\"EstimatedFullCostUsdt\":0.20,\"FullyLoadedPnlUsdt\":0.22,\"ExpectedMovePct\":0.55,\"ActualMovePct\":0.60,\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\",\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"CloseDecisionQuality\":\"CLOSE_TOO_LATE\",\"CostResistanceClass\":\"COST_STRONG\",\"UnderperformancePrimaryOwner\":\"NONE\",\"OpenDecisionQuality\":\"OPEN_EXACT\",\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < exactCount; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.01,\"EstimatedFullCostUsdt\":0.21,\"FullyLoadedPnlUsdt\":-0.22,\"ExpectedMovePct\":0.55,\"ActualMovePct\":0.52,\"ExpectationRealityGapClass\":\"EXPECTATION_ACCURATE\",\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"CloseDecisionQuality\":\"CLOSE_EXACT\",\"CostResistanceClass\":\"COST_NEUTRAL\",\"UnderperformancePrimaryOwner\":\"NONE\",\"OpenDecisionQuality\":\"OPEN_EXACT\",\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }






































        // =====================================================================
        // POST-KILL RECOVERY MASTER TZ — 18 Test Methods (Phases 0-17)
        // =====================================================================

        private static string BuildPostKillLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.50,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":-0.0080,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-1.00,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":-0.0150,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.30,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":0.0050,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.80,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":0.0120,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }




















        // =====================================================================
        // TOTAL IDEALITY ENDGAME WAVE — Phase 0-16 helpers + test methods
        // =====================================================================

        private static string BuildTotalIdealityLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.50,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":-0.0080,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-1.00,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":-0.0150,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.30,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":0.0050,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.80,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":0.0120,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }



















        private static string BuildLiveAscensionLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.50,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":-0.0080,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-1.00,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":-0.0150,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.30,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":0.0050,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.80,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":0.0120,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }


















        // =====================================================================
        // HTE ERADICATION WAVE — helpers
        // =====================================================================

        private static string BuildHTEEradicationLedger(int hteLoss, int hteGain, int desLoss, int desGain)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < hteLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-0.50,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":-0.0080,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desLoss; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":-1.00,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":-0.0150,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < hteGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.30,\"CloseReason\":\"HOLD_TIME_ELAPSED\",\"RealizedPnlPct\":0.0050,\"Symbol\":\"LINKUSDT\"}");
            for (int i = 0; i < desGain; i++)
                sb.AppendLine("{\"RealizedPnlUsdt\":0.80,\"CloseReason\":\"DYNAMIC_EXIT_SIGNAL\",\"RealizedPnlPct\":0.0120,\"Symbol\":\"LINKUSDT\"}");
            return sb.ToString();
        }


        // =====================================================================
        // HTE ERADICATION WAVE — 17 test methods (Phases 0-16)
        // =====================================================================


















        // =====================================================================
        // OMNISCIENT ANALYTICS WAVE — HELPERS
        // =====================================================================

        private static string BuildOmniscientLedger(int hteLoss, int hteGain, int desLoss, int desGain)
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


        // =====================================================================
        // OMNISCIENT ANALYTICS WAVE — 22 TEST METHODS (Phases 0-21)
        // =====================================================================







    }
}
