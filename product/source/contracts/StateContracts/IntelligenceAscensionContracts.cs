using System;
using System.Collections.Generic;

namespace Apex.Contracts
{
    // ─────────────────────────────────────────────────────────────────────────
    // INTELLIGENCE ASCENSION WAVE — Self-learning + edge quality introspection
    // Phases: TrailingCapture, InvalidationFirst, RegimeAwareHold, EdgeQuality,
    //         SelfLearning, EntryIntelligence, HoldIntelligence
    // Written to: runtime/proofs/intelligence_ascension_proof.json
    // NO SEPARATE VERDICT FILES — all verdicts in IDE assistant chat response only.
    // ─────────────────────────────────────────────────────────────────────────

    // Per-trade learning record: what happened, why, and what the law would prescribe
    // COGNITIVE OVERHAUL: enriched with Phase 1+2 self-learning + introspection omega fields
    public sealed class TradeLearningRecord
    {
        // Identity
        public string SessionId { get; set; }
        public string Symbol { get; set; }
        public string ClosedAtUtc { get; set; }

        // Outcome
        public double RealizedPnlUsdt { get; set; }
        public string CloseReason { get; set; }
        public string CloseDecisionQuality { get; set; }

        // Entry intelligence
        public double EntryRegimeFamilyFit { get; set; }
        public double EntryVolatilityFit { get; set; }
        public double EntryIntelligenceScore { get; set; }   // rfFit * vfFit
        public string EntryIntelligenceClass { get; set; }  // WEAK / MODERATE / STRONG

        // Hold behavior
        public double PeakFavorableUnrealizedPct { get; set; }  // best unrealized % during hold
        public double FinalUnrealizedPct { get; set; }          // unrealized % at close
        public double GivebackPct { get; set; }                 // peak - final (>0 = gave back profit)

        // Counterfactual improvement
        public string PrimaryLearningOwner { get; set; }   // TRAILING_CAPTURE | INVALIDATION_FIRST | REGIME_AWARE_HOLD | NONE
        public double CounterfactualGainUsdt { get; set; } // estimated gain if learning applied
        public string LearningClass { get; set; }          // LAWFUL | IMPROVEMENT_AVAILABLE | COUNTERFACTUAL_OPPORTUNITY

        // ── Phase 1: Self-Learning Engine Omega ──────────────────────────────
        public string PrimaryFailureOwner { get; set; }   // ENTRY_QUALITY | HOLD_DURATION | EXIT_TIMING | INVALIDATION_MISS | TRAILING_MISS | NONE
        public string PrimarySuccessOwner { get; set; }   // ENTRY_QUALITY | TRAILING_CAPTURE | INVALIDATION_FIRST | DYNAMIC_EXIT | NONE
        public string ExactImprovementCandidate { get; set; }  // human-readable improvement description
        public bool LawfulForFutureUse { get; set; }      // can this learning be applied ex-ante?
        public bool CounterfactualOnly { get; set; }      // only knowable ex-post?
        public string ConfidenceOfLearning { get; set; }  // LOW | MEDIUM | HIGH
        public double ReusabilityScore { get; set; }      // 0.0-1.0 (how often this context recurs)

        // ── Phase 2: Post-Trade Introspection Omega ───────────────────────────
        public string WhyOpened { get; set; }             // entry context that triggered this trade
        public string WhySurvived { get; set; }           // hold logic that kept it alive
        public string WhyClosed { get; set; }             // what actually drove the close
        public bool CloseReasonOptimal { get; set; }      // was actual close reason the best possible?
        public bool InvalidationShouldHaveWon { get; set; }  // would invalidation exit have been better?
        public bool TrailingShouldHaveWon { get; set; }   // would trailing stop have been better?
        public string ExactPolicyImplication { get; set; }   // what exact policy change this trade implies
        public string IntrospectionVerdict { get; set; }  // INTROSPECTION_WEAK | USEFUL | STRONG | ABSOLUTE
    }

    // Per-symbol surgery verdict — COGNITIVE OVERHAUL Phase 10/12
    public sealed class SymbolSurgeryRecord
    {
        public string Symbol { get; set; }
        public int TradeCount { get; set; }
        public double GrossExpectancy { get; set; }     // avg PnL per trade
        public double HteSharePct { get; set; }         // % of trades closed by HTE (0-100)
        public double WinRate { get; set; }             // % trades with positive PnL (0-100)
        public double CaptureRatio { get; set; }        // avg realized / peak favorable (0 if no peaks)
        public string Verdict { get; set; }             // PREDATORY | VIABLE | FRAGILE | DRAG | FORBIDDEN_NOW
        public string ExactReason { get; set; }         // why this verdict was assigned
        public string ExpectedImpactIfKilled { get; set; }  // estimated impact if this symbol is removed
    }

    // Aggregate self-learning summary across all live trades
    // COGNITIVE OVERHAUL: enriched with Phase 1+2 aggregate omega fields
    public sealed class SelfLearningSummary
    {
        public int TotalTrades { get; set; }
        public int LawfulTrades { get; set; }              // no improvement available
        public int ImprovementAvailableTrades { get; set; }
        public int CounterfactualOpportunityTrades { get; set; }
        public double TotalCounterfactualGainUsdt { get; set; }
        public double AvgCounterfactualGainPerTrade { get; set; }

        // By improvement owner
        public int TrailingCaptureImprovementCount { get; set; }
        public double TrailingCaptureEstimatedGain { get; set; }
        public int InvalidationFirstImprovementCount { get; set; }
        public double InvalidationFirstEstimatedGain { get; set; }
        public int RegimeAwareHoldImprovementCount { get; set; }
        public double RegimeAwareHoldEstimatedGain { get; set; }

        // Entry intelligence breakdown
        public int WeakEntryCount { get; set; }       // EntryIntelligenceScore < 0.30
        public int ModerateEntryCount { get; set; }   // 0.30 <= score < 0.60
        public int StrongEntryCount { get; set; }     // score >= 0.60
        public double WeakEntryAvgPnl { get; set; }
        public double StrongEntryAvgPnl { get; set; }

        // Trailing capture analytics
        public double AvgPeakFavorablePct { get; set; }
        public double AvgGivebackPct { get; set; }
        public int TrailingStopFiredCount { get; set; }
        public double TrailingStopAvgPnl { get; set; }

        // ── Phase 1: Self-Learning Omega aggregate ───────────────────────────
        public string SelfLearningVerdict { get; set; }     // SELF_LEARNING_WEAK | USEFUL | STRONG | ABSOLUTE
        public string TopFailureOwner { get; set; }         // most common PrimaryFailureOwner
        public string TopSuccessOwner { get; set; }         // most common PrimarySuccessOwner
        public int InvalidationShouldHaveWonCount { get; set; }  // trades where invalidation would have been better
        public int TrailingShouldHaveWonCount { get; set; }      // trades where trailing stop would have been better
        public int CloseReasonOptimalCount { get; set; }         // trades where actual close was optimal
        public double AvgReusabilityScore { get; set; }          // average reusability of learning records

        // ── Phase 2: Introspection Omega aggregate ───────────────────────────
        public string IntrospectionVerdict { get; set; }    // INTROSPECTION_WEAK | USEFUL | STRONG | ABSOLUTE

        // CHANGE 31: PROFIT_CAUSALITY_INTELLIGENCE_LAW — economic truth fields
        // Previously absent: SelfLearning was purely structural (reusability, lawfulness).
        // Adding profitability fields enables ProfitTruth override in verdict computation.
        public double Expectancy { get; set; }       // avg PnL per trade (USDT)
        public double WinRate { get; set; }          // % trades with positive PnL (0-100)
        public double ProfitFactor { get; set; }     // grossWin / |grossLoss|
        public double MaxDrawdown { get; set; }      // maximum peak-to-trough drawdown (USDT)
        public double TotalPnlUsdt { get; set; }     // total realized PnL (USDT)
        // CHANGE 39: KILL_LIST_EXCLUSION_LAW — track killed-symbol exclusion
        public int KilledSymbolTradeCount { get; set; }  // trades excluded from SelfLearning (killed symbols)
        public int ActiveSymbolTradeCount { get; set; }  // trades used for SelfLearning (active symbols only)
        // CHANGE 45: HTE_DEATH_INTELLIGENCE — HTE burden in active trades
        public int HteTradeCount { get; set; }    // HTE closes in active ledger (killed symbols excluded)
        public double HteSharePct { get; set; }   // HTE% of all active trades (0-100)
    }

    // CHANGE 40: SYMBOL_EXPECTANCY_MAP_LAW — per-symbol live economic truth
    public sealed class SymbolExpectancySummary
    {
        public int TradeCount { get; set; }
        public double Expectancy { get; set; }      // avg realized PnL per trade (USDT)
        public double WinRate { get; set; }         // % trades with positive PnL (0-100)
        public double ProfitFactor { get; set; }    // grossWin / |grossLoss| (0=no wins)
        public double TotalPnlUsdt { get; set; }    // total realized PnL (USDT)
        public string Maturity { get; set; }        // UNPROVEN(<5)|PROBATION(5-19)|LIVE(20-49)|PROVEN(50+)
        public bool IsKilled { get; set; }          // symbol is in active kill list
    }

    // Phase-by-phase verdict
    public sealed class IntelligenceAscensionPhaseVerdict
    {
        public string PhaseName { get; set; }
        public string Verdict { get; set; }      // PASS | FAIL | INSUFFICIENT_DATA
        public string Evidence { get; set; }
        public string ImpactEstimate { get; set; }
    }

    // Master proof bundle — COGNITIVE OVERHAUL: full omega intelligence verdict surface
    public sealed class IntelligenceAscensionProof
    {
        public string GeneratedAtUtc { get; set; }
        public string WaveLabel { get; set; }  // "INTELLIGENCE_ASCENSION_WAVE"

        // Core stats
        public SelfLearningSummary SelfLearning { get; set; }

        // Phase verdicts
        public List<IntelligenceAscensionPhaseVerdict> PhaseVerdicts { get; set; }

        // Law enforcement status
        public string TrailingStopLawStatus { get; set; }     // ACTIVE | ARMED | NOT_YET_FIRED
        public string InvalidationFirstLawStatus { get; set; } // ACTIVE | ACTIVE_BOTH_CONTEXTS
        public string RegimeAwareHoldLawStatus { get; set; }   // ACTIVE | PENDING
        public string EntryIntelligenceStatus { get; set; }    // SCORING | CAPTURING

        // Recommendations
        public string TopLearningAction { get; set; }
        public string ExpectedEvImprovement { get; set; }

        // Anti-regression
        public int ValidationPassedCount { get; set; }
        public int ValidationTotalCount { get; set; }
        public bool AllLawsLawful { get; set; }  // true = no counterfactual leakage

        // Per-trade records (last 20 trades)
        public List<TradeLearningRecord> RecentTradeLearning { get; set; }

        // ── COGNITIVE OVERHAUL: Phase 1-2 omega verdicts ─────────────────────
        public string SelfLearningOmegaVerdict { get; set; }   // SELF_LEARNING_WEAK/USEFUL/STRONG/ABSOLUTE
        public string IntrospectionOmegaVerdict { get; set; }  // INTROSPECTION_WEAK/USEFUL/STRONG/ABSOLUTE

        // ── COGNITIVE OVERHAUL: Phase 3-9 intelligence verdicts ──────────────
        public string EntryIntelligenceVerdict { get; set; }     // ENTRY_INTELLIGENCE_WEAK/USEFUL/STRONG/ABSOLUTE
        public string ExitIntelligenceVerdict { get; set; }      // EXIT_INTELLIGENCE_WEAK/USEFUL/STRONG/ABSOLUTE
        public string HoldIntelligenceVerdict { get; set; }      // HOLD_INTELLIGENCE_WEAK/USEFUL/STRONG/ABSOLUTE
        public string InvalidationSupremacyVerdict { get; set; } // INVALIDATION_OMEGA_WEAK/USEFUL/STRONG/ABSOLUTE
        public string EdgeQualityVerdict { get; set; }           // EDGE_QUALITY_WEAK/USEFUL/STRONG/ABSOLUTE
        public string RuntimeExplanationVerdict { get; set; }    // RUNTIME_EXPLANATION_WEAK/USEFUL/STRONG/ABSOLUTE

        // ── COGNITIVE OVERHAUL: Phase 10-12 surgery + concentration + sparse ─
        public string SurgeryIntelligenceVerdict { get; set; }  // SURGERY_INTELLIGENCE_WEAK/USEFUL/STRONG/ABSOLUTE
        public string ConcentrationTruthVerdict { get; set; }   // CONCENTRATION_TRUTH_WEAK/USEFUL/STRONG/ABSOLUTE
        public string SparseHighEvVerdict { get; set; }         // SPARSE_HIGH_EV_WEAK/USEFUL/STRONG/ABSOLUTE
        public List<SymbolSurgeryRecord> SymbolSurgeryVerdicts { get; set; }  // per-symbol surgery classification

        // Concentration truth
        public double LinkConcentrationDominanceRatio { get; set; }  // fraction of trades = LINK (0.0-1.0)
        public bool LinkConcentrationLawful { get; set; }            // is LINK dominance economically justified?
        public string LinkConcentrationExactReason { get; set; }     // why lawful or harmful

        // Sparse high-EV classification lists
        public List<string> SparseHighEvKillList { get; set; }          // KILL_NOW
        public List<string> SparseHighEvSuppressList { get; set; }      // SUPPRESS_HARD
        public List<string> SparseHighEvHoldList { get; set; }          // hold and monitor
        public List<string> SparseHighEvScaleList { get; set; }         // scale up
        public List<string> SparseHighEvForbiddenNowList { get; set; }  // FORBIDDEN_NOW
        // CHANGE 26: DISCOVERY_SYMBOL_EXPANSION_LAW — worst drag symbol tracked for suppression
        public string WorstDragSymbol { get; set; }              // symbol with lowest GrossExpectancy among DRAG verdicts
        public double WorstDragSymbolExpectancy { get; set; }    // that symbol's GrossExpectancy

        // CHANGE 40: SYMBOL_EXPECTANCY_MAP_LAW — per-symbol live economic breakdown
        public Dictionary<string, SymbolExpectancySummary> SymbolExpectancyMap { get; set; }

        // Top destroyers across dimensions
        public string TopEntryDestroyer { get; set; }   // what is hurting entry quality most
        public string TopExitDestroyer { get; set; }    // what is hurting exit quality most
        public string TopHoldDestroyer { get; set; }    // what is hurting hold quality most
        public string TopEdgeDestroyer { get; set; }    // what is hurting edge quality most

        // Master omega verdict
        public string MasterIntelligenceVerdict { get; set; }  // COGNITIVE_OVERHAUL_COMPLETE | IN_PROGRESS | BLOCKED_BY_ONE_EXACT_OWNER
    }
}
