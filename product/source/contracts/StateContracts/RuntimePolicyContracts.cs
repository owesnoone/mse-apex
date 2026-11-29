using System.Collections.Generic;

namespace Apex.Contracts
{
    // ══════════════════════════════════════════════════════════════════════════
    // RUNTIME INTELLIGENCE ACTIVATION WAVE
    // Contracts for live-executable policy derived from IntelligenceAscension.
    //
    // These are NOT analytics read-outs. They ARE runtime law.
    // Every field here either gates execution or alters behavior.
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Activation status for a single intelligence surface.
    /// ACTIVE_RUNTIME_POLICY  = gates or alters live execution right now
    /// SHADOW_POLICY          = computed, enforced in shadow, not yet live-gating
    /// READ_ONLY_ANALYTIC     = computed, not yet enforced, with exact reason
    /// FORBIDDEN_TO_ACTIVATE  = must never be activated (anti-hindsight, anti-fraud)
    /// </summary>
    public class IntelligenceActivationStatus
    {
        public string SurfaceName { get; set; }
        public string ActivationClass { get; set; }    // ACTIVE_RUNTIME_POLICY|SHADOW_POLICY|READ_ONLY_ANALYTIC|FORBIDDEN_TO_ACTIVATE
        public string ExactReasonIfNotActive { get; set; }
        public string EvidenceThresholdNeeded { get; set; }
        public string ExactOwnerPreventingActivation { get; set; }
    }

    /// <summary>
    /// Live entry policy verdict for a single candidate entry.
    /// Computed at the moment of entry consideration. Either ADMIT or DENY.
    /// </summary>
    public class EntryPolicyVerdict
    {
        public string Symbol { get; set; }
        public string Verdict { get; set; }             // ADMIT|DENY_KILL_LIST|DENY_FRAGILE|DENY_CONCENTRATION|DENY_SUPPRESSED
        public string ExactBlocker { get; set; }        // exact reason for denial
        public double EntryFragilityScore { get; set; }
        public double EntryIntelligenceScore { get; set; }
        public double ConcentrationPenalty { get; set; } // 0=none, 1=full block
        public bool SymbolKilled { get; set; }
        public bool SymbolSuppressed { get; set; }
        public bool ConcentrationCapped { get; set; }
        public double MinEisThreshold { get; set; }
        public string PolicySource { get; set; }        // proof version/timestamp used
    }

    /// <summary>
    /// Self-learning pattern that can become future runtime policy.
    /// LawfulForFutureUse=true means it can safely influence policy after threshold met.
    /// </summary>
    public class LearningPolicyPattern
    {
        public string LearningPatternId { get; set; }
        public int TradeCountSupport { get; set; }
        public string PrimaryFailureOwner { get; set; }
        public string PrimarySuccessOwner { get; set; }
        public double ReusabilityScore { get; set; }
        public string ConfidenceOfLearning { get; set; }
        public bool LawfulForFutureUse { get; set; }
        public string FuturePolicyTarget { get; set; }  // ENTRY_SUPPRESS|EXIT_PREFER|HOLD_PREFER|INVALIDATION_ADJUST|LANE_SUPPRESS
        public double ExpectedEvGainIfActivated { get; set; }
        public string ExactRiskIfActivatedTooEarly { get; set; }
    }

    /// <summary>
    /// The full runtime policy state — what the system is currently enforcing
    /// versus what it has computed but not yet activated.
    /// Written to runtime/live/runtime_policy_state.json every cycle.
    /// </summary>
    public class RuntimePolicyState
    {
        public string GeneratedAtUtc { get; set; }
        public string PolicyWaveLabel { get; set; }

        // ── Symbol surgery runtime enforcement ────────────────────────────
        public List<string> ActiveKillList { get; set; }       // Entry DENIED for these
        public List<string> ActiveSuppressList { get; set; }   // Entry SUPPRESSED (reduced weight or EIS+1 required)
        public List<string> ActiveHoldList { get; set; }       // No change to allocation, hold current
        public List<string> ActiveScaleList { get; set; }      // Allocation can promote (future use)
        public List<string> ActiveForbiddenNowList { get; set; } // Insufficient data — treat as suppressed

        // ── Concentration enforcement ─────────────────────────────────────
        public double ConcentrationCapThreshold { get; set; }  // 0.0-1.0: if ratio exceeds this, block
        public bool ConcentrationCapActive { get; set; }
        public string ConcentrationCapSymbol { get; set; }     // which symbol is capped
        public double CurrentConcentrationRatio { get; set; }

        // ── Entry fragility gate ──────────────────────────────────────────
        public double MinEisThresholdActive { get; set; }      // live minimum EIS; 0=no gate
        public bool EisGateActive { get; set; }
        public string EisGateSource { get; set; }              // learning pattern or static

        // ── Invalidation threshold tuning ─────────────────────────────────
        public double InvalidationWeakContextThreshold { get; set; }  // loss % for weak entry
        public double InvalidationStrongContextThreshold { get; set; } // loss % for strong entry
        public bool InvalidationThresholdTuned { get; set; }

        // ── Intelligence activation map ───────────────────────────────────
        public List<IntelligenceActivationStatus> ActivationMap { get; set; }

        // ── Omega verdicts ────────────────────────────────────────────────
        public string IntelligenceActivationMapVerdict { get; set; }  // WEAK|USEFUL|STRONG|ABSOLUTE
        public string SelfLearningPolicyVerdict { get; set; }
        public string IntrospectionPolicyVerdict { get; set; }
        public string EntryRuntimeIntelligenceVerdict { get; set; }
        public string ExitRuntimeIntelligenceVerdict { get; set; }
        public string HoldRuntimeIntelligenceVerdict { get; set; }
        public string InvalidationRuntimeOmegaVerdict { get; set; }
        public string EdgePolicyVerdict { get; set; }
        public string SurgeryPolicyVerdict { get; set; }
        public string ConcentrationRoutingVerdict { get; set; }
        public string SparseHighEvRuntimeVerdict { get; set; }
        public string TotalRuntimeIntelligenceVerdict { get; set; }   // COGNITIVE_OVERHAUL_COMPLETE|IN_PROGRESS|BLOCKED_BY_ONE_EXACT_OWNER

        // CHANGE 24: POLICY_MATURITY_LAW — tracks when policy has enough evidence to be fully trusted
        public int PolicyMaturityTradeCount { get; set; }       // trades observed under current policy epoch
        public string PolicyMaturityVerdict { get; set; }        // EMBRYONIC(<10)|ADOLESCENT(10-30)|MATURE(30-100)|PROVEN(100+)

        // CHANGE 33: BREADTH_DOMINION_LAW — measures portfolio breadth and symbol concentration
        public double ConcentrationDiversificationScore { get; set; }  // 0.0=single symbol, 1.0=full breadth
        public string PolicyBreadthVerdict { get; set; }               // CONCENTRATION_LOCK|BREADTH_EMERGING|BREADTH_HEALTHY

        // CHANGE 41: BTCUSDT_PROOF_COURT — per-symbol live proof verdicts
        public string BtcusdtProofVerdict { get; set; }          // BTCUSDT_UNPROVEN|BTCUSDT_PROBATION|BTCUSDT_LIVE|BTCUSDT_STRONG
        public int BtcusdtLiveTradeCount { get; set; }           // BTCUSDT trades in live ledger
        public double BtcusdtLiveExpectancy { get; set; }        // BTCUSDT avg PnL per trade

        // CHANGE 42: SECOND_EDGE_READINESS + THIRD_EDGE_SHADOW — edge pipeline tracking
        public string SecondEdgeCandidate { get; set; }          // best secondary candidate symbol
        public string SecondEdgeCandidateVerdict { get; set; }   // SECOND_EDGE_NOT_FOUND|SHADOW_ONLY|LIVE_READY
        public string ThirdEdgeShadowCandidate { get; set; }     // 3rd best non-killed candidate
        public string ThirdEdgeShadowVerdict { get; set; }       // THIRD_EDGE_NOT_FOUND|SHADOW_READY|PROBATION_READY

        // CHANGE 43: DYNAMIC_CAPITAL_ALLOCATION_LAW — evidence-based capital fraction
        public decimal RecommendedCapitalFractionPct { get; set; }  // recommended primary capital % (default=15)
        public string CapitalAllocationRationale { get; set; }      // why this fraction was chosen

        // CHANGE 44: OWNER_RECONCILIATION_LAW — resolve anchor vs kill-list contradiction
        public string OwnerReconciliationVerdict { get; set; }   // OWNER_LIVE_AND_LAWFUL|OWNER_PROBATION_AND_LAWFUL|OWNER_SHADOW_ONLY|OWNER_KILL|OWNER_CONTRADICTION_BLOCKED_BY_ONE_EXACT_OWNER
        public string OwnerReconciliationClass { get; set; }     // WEAK|USEFUL|STRONG|ABSOLUTE
        public string OwnerReconciliationPath { get; set; }      // exact reconciliation description

        // CHANGE 45: HTE_DEATH_INTELLIGENCE — runtime HTE enforcement state
        public double HteShareOfRecentTrades { get; set; }   // HTE% from latest proof (0-100)
        public string HteDeathVerdict { get; set; }          // HTE_DOMINANT|HTE_CONTROLLED|HTE_ELIMINATED
        public bool HteDeathEnforced { get; set; }           // true when HTE_DOMINANT: invalidation tightened

        // CHANGE 46: UNIFIED_EDGE_POOL_LAW — canonical ranked edge registry
        public List<UnifiedEdgeEntry> UnifiedEdgePool { get; set; }
        public string UnifiedEdgePoolVerdict { get; set; }       // EDGE_POOL_WEAK|EDGE_POOL_USEFUL|EDGE_POOL_STRONG|EDGE_POOL_ABSOLUTE
        public string SecondEdgeActivationVerdict { get; set; }  // SECOND_EDGE_ACTIVATED|SECOND_EDGE_BLOCKED_PRIMARY_KILL|SECOND_EDGE_LIVE_READY_STANDBY|SECOND_EDGE_NOT_YET
        public bool SecondEdgeActivationEnabled { get; set; }
        public string SecondEdgeActivationSymbol { get; set; }    // symbol actually activated for second edge (empty when disabled)
        public string SecondEdgeActivationSymbolStatus { get; set; } // ACTIVE|SUPPRESS|KILL|MISSING
        public bool SecondEdgeKillListContradiction { get; set; } // true if activated symbol is kill/suppress listed
        public string SecondEdgeCanonicalTruthVerdict { get; set; } // SECOND_EDGE_CANONICAL_OK|SECOND_EDGE_CANONICAL_BLOCKED
        public string SecondEdgeCanonicalTruthBlocker { get; set; } // exact blocker when canonical reconciliation fails
        public string SecondEdgeCanonicalSymbol { get; set; }       // candidate or activated symbol for one exact second-edge truth
        public string SecondEdgeCanonicalSymbolStatus { get; set; } // ACTIVE|SUPPRESS|KILL|MISSING
        public string SecondEdgeOwnerTruthAlignmentVerdict { get; set; } // SECOND_EDGE_OWNER_TRUTH_ALIGNED|SECOND_EDGE_OWNER_TRUTH_RECONCILIATION_REQUIRED
        public string SecondEdgeCanonicalGateOwner { get; set; }    // PRIMARY_KILL|SECOND_EDGE_TRUTH|OWNER_RECONCILIATION|NONE

        // CHANGE 47: EVR_CONVERGENCE_LAW — expectation vs reality tracking
        public string EvrConvergenceVerdict { get; set; }    // EVR_MISS_INVALIDATION_FIRST|EVR_MISS_TRAILING_CAPTURE|EVR_CONVERGED
        public double EvrGainIfFixed { get; set; }           // USDT gain if dominant miss is corrected
        public string EvrDominantMissOwner { get; set; }     // INVALIDATION_FIRST|TRAILING_CAPTURE|NONE

        // CHANGE 48: HTE_EXIT_FAMILY_CLASSIFICATION_LAW — define when HTE is allowed vs forbidden
        // HTE is emergency fallback only: CIRCUIT_BREAKER → DEAD_THESIS_CLEANUP → LAST_FALLBACK
        // Canonical exit family order: INVALIDATION_FIRST > DYNAMIC_EXIT > TRAIL > MIDPOINT > HTE
        public string HteAllowedContext { get; set; }        // CIRCUIT_BREAKER|DEAD_THESIS_CLEANUP|LAST_FALLBACK|EMERGENCY_ONLY
        public string HteExitFamilyOrder { get; set; }       // INVALIDATION_FIRST>DYNAMIC_EXIT>TRAIL>MIDPOINT>HTE
        public double HteBurdenUsdt { get; set; }            // estimated USDT drag from HTE vs ideal exit (from InvalidationFirstEstimatedGain)
        public double HteFallbackTargetPct { get; set; }     // target HTE% to converge to (20%)
        public int HteReductionPathTrades { get; set; }      // approx new clean trades needed to reach 60% from current

        // CHANGE 49: EXPECTED_MOVE_ADEQUACY_LAW — thin-trade rejection gate
        public string ExpectedMoveAdequacyVerdict { get; set; }   // MOVE_ADEQUATE|MOVE_THIN|MOVE_UNKNOWN
        public bool ThinTradeBlockEnabled { get; set; }           // true when HTE_DOMINANT: raises EIS gate by extra multiplier
        public double ThinTradeEisMultiplier { get; set; }        // EIS multiplier when ThinTradeBlock active (1.5 = 50% stricter)

        // CHANGE 50: CAPTURE_LEAKAGE_ANALYTICS_LAW — total capture leakage across all exit families
        public string CaptureLeakageVerdict { get; set; }         // LEAKAGE_CRITICAL|LEAKAGE_MODERATE|LEAKAGE_LOW|LEAKAGE_NONE
        public double EstimatedCaptureLeakageUsdt { get; set; }   // total USDT left on table (=EvrGainIfFixed)
        public string CaptureLeakageOwner { get; set; }           // INVALIDATION_FIRST|TRAILING_CAPTURE|DYNAMIC_EXIT|NONE

        // CHANGE 51: DISCOVERY_BREADTH + EXECUTION_SLOTS_VERDICT — pool-aware slot governance
        public int DiscoveryActiveCandidateCount { get; set; }    // count of ACTIVE (non-killed, non-suppressed) pool entries
        public string DiscoveryBreadthVerdict { get; set; }        // BREADTH_STRONG(≥5)|BREADTH_MODERATE(3-4)|BREADTH_WEAK(<3)
        public string ExecutionSlotsVerdict { get; set; }          // SLOTS_OPEN|SLOTS_ONE_ONLY|SLOTS_BLOCKED

        // CHANGE 52: HTE_ENFORCEMENT_VETO_LAW — classify forbidden HTE share and veto strength
        public string HteVetoVerdict { get; set; }                 // VETO_STRONG|VETO_USEFUL|VETO_WEAK|VETO_NOT_NEEDED
        public double HteForbiddenShare { get; set; }              // HTE% above 20% target (forbidden excess)
        public string HteTopForbiddenContext { get; set; }         // WEAK_ENTRY_CONTEXT|DRIFT_HOLD_CONTEXT|THIN_MOVE_CONTEXT
        public double HteExpectedReductionPer10Trades { get; set; } // HTE% drop per 10 new clean (non-HTE) trades

        // CHANGE 53: INVALIDATION_FIRST_DOMINANCE_LAW — measure invalidation-first coverage and regret
        public string InvalidationDominanceVerdict { get; set; }   // INVALIDATION_ABSOLUTE|STRONG|USEFUL|WEAK
        public double InvalidationFirstShareInWeakTrades { get; set; } // InvalidationFirstImprovementCount / TotalTrades * 100
        public double InvalidationFirstRegretIfSkipped { get; set; }   // avg USDT regret per trade when invalidation not fired
        public double InvalidationFirstGainPerTrade { get; set; }      // counterfactual gain / improvement count (per trade avg)

        // CHANGE 54: PROFITABLE_EXIT_DOMINANCE_LAW — measure profitable exit quality vs HTE leakage
        public string ProfitableExitVerdict { get; set; }          // PROFITABLE_EXIT_ABSOLUTE|STRONG|USEFUL|WEAK
        public double RealizedCapturePct { get; set; }             // (1 - AvgGivebackPct) * 100 — how much of excursion is captured
        public double GivebackAfterPeakUsdt { get; set; }          // estimated USDT given back from peak before close
        public string BestProfitableExitFamily { get; set; }       // TopSuccessOwner from proof (e.g. DYNAMIC_EXIT)
        public string ProfitableExitLeakageOwner { get; set; }     // HTE when HTE dominant and better exits exist

        // CHANGE 55: EVR_CONVERGENCE_PATH_LAW — estimate EVR gap reduction via known fixes
        public double EvrAfterHteReductionEstimate { get; set; }   // EVR gain achievable by reducing HTE to 20% target
        public double EvrAfterInvalidationFirstEstimate { get; set; } // EVR gain if all invalidation-first misses corrected
        public string EvrConvergencePathVerdict { get; set; }      // EVR_CONVERGENCE_ACHIEVABLE|PARTIAL|BLOCKED
        public double EvrExpectedResidualGap { get; set; }         // EVR gap remaining after all identified fixes applied

        // CHANGE 56: BTCUSDT_EVIDENCE_COURT — classify BTCUSDT on hard evidence
        public string BtcusdtExactPath { get; set; }               // BTCUSDT_KILL|SUPPRESS|PROBATION|LIVE|STRONG|PREDATORY
        public string BtcusdtEvidenceClass { get; set; }           // THIN_SAMPLE|WEAK_SAMPLE|GROWING|PROVEN
        public string BtcusdtCaptureQualityVerdict { get; set; }   // CAPTURE_UNKNOWN|CAPTURE_WEAK|CAPTURE_USEFUL|CAPTURE_STRONG

        // CHANGE 57: SECOND_EDGE_LIVE_EVIDENCE_LAW — live evidence court for current second edge candidate
        public string SecondEdgeLiveEvidenceVerdict { get; set; }  // SECOND_EDGE_DECORATIVE|PROBATION|LIVE|STRONG
        public double SecondEdgePromotionReadiness { get; set; }   // pool PromotionReadiness for second edge candidate
        public string SecondEdgeExactBlocker { get; set; }         // exact blocker preventing second edge live promotion

        // CHANGE 58: SOLUSDT_READINESS_LAW — third edge readiness path
        public string SolReadinessVerdict { get; set; }            // SOLUSDT_NOT_READY|SHADOW_READY|PROBATION_READY|LIVE_READY
        public double SolPromotionReadiness { get; set; }          // pool PromotionReadiness for SOLUSDT
        public string SolExactBlocker { get; set; }                // exact blocker preventing SOLUSDT promotion

        // CHANGE 59: ENTRY_GATING_HARDENING_LAW — entry quality enforcement classification
        public string EntryGatingVerdict { get; set; }             // ENTRY_GATING_ABSOLUTE|STRONG|USEFUL|WEAK
        public double WeakEntrySharePct { get; set; }              // WeakEntryCount / TotalTrades * 100
        public string EntryGatingTopBlocker { get; set; }          // TOP_BLOCKER_WEAK_CONTEXT|EIS_TOO_LOW|THIN_MOVE

        // CHANGE 60: ENTRY_GATE_ENFORCEMENT_LAW — activate hard thresholds when weak entry dominant
        public bool EntryGateEnforcementActive { get; set; }       // true when HTE_DOMINANT and WeakEntrySharePct>60%
        public double MinRfFitThreshold { get; set; }              // enforced RfFit minimum (0.55 when active, 0.30 permissive)
        public double MinVfFitThreshold { get; set; }              // enforced VfFit minimum (0.55 when active, 0.30 permissive)
        public int EntryGateBlockedCount { get; set; }             // entries blocked by enforcement (0 until live tracking added)
        public string EntryGateEnforcementVerdict { get; set; }    // GATE_BLOCKING_WEAK_ENTRIES|GATE_ACTIVE|GATE_WEAK

        // CHANGE 61: INVALIDATION_THRESHOLD_ENFORCEMENT_LAW — tighten invalidation thresholds based on dominance
        public bool InvalidationFirstEnforcementActive { get; set; }      // true when INVALIDATION_ABSOLUTE or STRONG
        public double InvalidationEnforcedWeakThreshold { get; set; }     // enforced weak invalidation threshold
        public double InvalidationEnforcedStrongThreshold { get; set; }   // enforced strong invalidation threshold
        public int InvalidationFirstBlockedByHteCount { get; set; }       // HTE trade count (proxy: trades that bypassed invalidation)

        // CHANGE 62: LIVE_EVR_RECOVERY_TRACKING_LAW — track how much EVR gap can be recovered given current enforcement
        public double LiveEvrRecoveryEstimate { get; set; }        // recoverable EVR USDT with current entry quality
        public string LiveEvrRecoveryVerdict { get; set; }         // EVR_RECOVERY_ACTIVE|EVR_RECOVERY_PENDING|EVR_RECOVERY_NONE
        public double EvrRecoveredPercentage { get; set; }         // LiveEvrRecoveryEstimate / EvrGainIfFixed * 100

        // CHANGE 63: SECOND_EDGE_TRUTH_LAW — reconcile second-edge candidate vs suppress/activation contradiction
        public string SecondEdgeTruthVerdict { get; set; }         // SECOND_EDGE_LIVE_AND_LAWFUL|PROBATION_AND_LAWFUL|SHADOW_ONLY|SUPPRESS|BLOCKED
        public string SecondEdgeTruthBlocker { get; set; }         // exact blocker string (e.g. THIN_SAMPLE_TC=2)
        public double SecondEdgePersistenceRegret { get; set; }    // estimated USDT regret if wrong second edge persists

        // CHANGE 64: WEAK_ENTRY_ERADICATION_LAW — compute expected reduction path from current enforcement
        public string WeakEntryEradicationVerdict { get; set; }    // WEAK_ENTRY_ABSOLUTE|STRONG|USEFUL|WEAK
        public string TopWeakEntryOwner { get; set; }              // context producing most weak entries
        public double ExpectedWeakEntryShareAfterGate { get; set; } // estimated weak entry share after gate enforcement
        public double WeakEntryExpectancyGainEstimate { get; set; } // expected expectancy improvement from eradication

        // CHANGE 65: HTE_REDUCTION_EXECUTION_LAW — compute expected HTE share after each enforcement layer
        public string HteReductionVerdict { get; set; }            // HTE_REDUCTION_ABSOLUTE|STRONG|USEFUL|WEAK
        public double HteExpectedShareAfterEntryGate { get; set; } // HTE% expected after entry gate execution
        public double HteExpectedShareAfterExitRouting { get; set; } // HTE% expected after proper exit routing
        public string HteReductionBlocker { get; set; }            // exact blocker preventing HTE reduction

        // CHANGE 66: CAPTURE_RECOVERY_LAW — identify most recoverable leakage path
        public string CaptureRecoveryVerdict { get; set; }         // CAPTURE_RECOVERY_ABSOLUTE|STRONG|USEFUL|WEAK
        public string MostRecoverableLeakagePath { get; set; }     // exact path with highest recovery potential
        public double CaptureExpectedGainIfFixed { get; set; }     // USDT gain if top leakage path is fixed

        // CHANGE 67: EVR_CONVERGENCE_CHAIN_LAW — EVR gain chain across all enforcement layers
        public double EvrAfterWeakEntryCutEstimate { get; set; }   // EVR gain achievable via weak-entry gate alone
        public double EvrAfterCombinedFixEstimate { get; set; }    // EVR gain if all active fixes applied
        public string EvrConvergenceChainVerdict { get; set; }     // EVR_ABSOLUTE|STRONG|USEFUL|WEAK

        // CHANGE 68: BTCUSDT_COURT_HARDENING_LAW — explicit court verdict with win rate and burden
        public string BtcusdtCourtVerdict { get; set; }            // BTCUSDT_KILL|SUPPRESS|PROBATION|LIVE|STRONG|PREDATORY
        public double BtcusdtWinRatePct { get; set; }              // BTCUSDT win rate % from live evidence
        public double BtcusdtHteBurdenEstimate { get; set; }       // estimated total burden from negative BTCUSDT trades

        // CHANGE 69: SOLUSDT_READINESS_COURT_LAW — third-edge readiness score and compatibility
        public double SolReadinessScore { get; set; }              // 0.0-1.0 readiness score
        public string SolCompatibilityVerdict { get; set; }        // COMPATIBLE|CONDITIONAL|INCOMPATIBLE
        public double SolAdditivityEstimate { get; set; }          // expected diversification improvement (0-1)

        // CHANGE 70: DISCOVERY_ALLOCATOR_LAW — breadth-to-money conversion verdict
        public string DiscoveryAllocatorVerdict { get; set; }      // DISCOVERY_ALLOCATOR_ABSOLUTE|STRONG|USEFUL|WEAK
        public string BreadthToMoneyVerdict { get; set; }          // BREADTH_PRODUCING|BREADTH_PARTIAL|BREADTH_DECORATIVE
        public string AllocationTightnessVerdict { get; set; }     // TOO_TIGHT|CORRECT|TOO_LOOSE
        public string DiscoveryAllocatorBlocker { get; set; }      // exact blocker preventing breadth-to-money

        // CHANGE 71: LOCAL_OPERATOR_FLOW_LAW — local operator readiness verdict
        public string LocalOperatorFlowVerdict { get; set; }       // LOCAL_OPERATOR_ABSOLUTE|STRONG|USEFUL|WEAK
        public string LocalOperatorFlowBlocker { get; set; }       // exact blocker if any

        // CHANGE 72: TRAILING_CAPTURE_REALITY_LAW — detect if trailing stops are actually firing
        public string TrailingCaptureRealityVerdict { get; set; }  // TRAILING_CAPTURE_DEAD|WEAK|USEFUL|STRONG
        public double TrailingCaptureFireRate { get; set; }        // TrailingStopFiredCount / TotalTrades * 100
        public string TrailingCaptureBlocker { get; set; }         // exact blocker: TRAILING_STOP_NEVER_FIRES etc

        // CHANGE 73: TRAILING_CAPTURE_RESURRECTION_LAW — improvement opportunity from peak tracking fix
        public string TrailingCaptureResurrectionVerdict { get; set; }  // RESURRECTION_HIGH_VALUE|ACTIVE|MINIMAL|PENDING_DATA

        // CHANGE 74: CONCENTRATION_TRUTH_KILL_RESOLVED_LAW — killed symbol resolves historical concentration
        public string ConcentrationKillResolvedVerdict { get; set; }    // RESOLVED|UNRESOLVED

        // CHANGE 75: SPARSE_HIGH_EV_SURGERY_VERDICT — surgery-derived high-EV verdict (no policy lag)
        public string SparseHighEvSurgeryVerdict { get; set; }          // SURGERY_DRIVEN_STRONG|SURGERY_DRIVEN_USEFUL|INSUFFICIENT_SURGERY

        // CHANGE 109: SUPPRESS_ESCAPE_CLARITY_LAW — per-suppressed-symbol escape path metrics
        // Tells operator exactly how many trades are needed and what EIS is required to escape suppress.
        public List<SuppressEscapeEntry> SuppressEscapeMetrics { get; set; }
    }

    // CHANGE 109: suppress escape path — one entry per suppressed symbol
    public class SuppressEscapeEntry
    {
        public string Symbol { get; set; }
        public int CurrentTC { get; set; }
        public int TradesNeededToEscape { get; set; }  // DefaultMinKillListTradesHard - CurrentTC (0 if already eligible)
        public double CurrentExpectancy { get; set; }
        public double EisNeededToPass { get; set; }    // MinEisThresholdActive + 0.15 suppress penalty
        public string EscapePathVerdict { get; set; }  // PROBATION_ACCUMULATE_EVIDENCE | DANGER_KILL_THRESHOLD_NEAR | PROBATION_UNKNOWN_TC
    }

    // CHANGE 46: unified edge registry entry — one record per distinct symbol from tier pool
    public class UnifiedEdgeEntry
    {
        public string Symbol { get; set; }
        public string EdgeId { get; set; }
        public double CompositeScore { get; set; }
        public double LiveExpectancy { get; set; }
        public double ReplayExpectancy { get; set; }
        public string Maturity { get; set; }    // UNPROVEN|PROBATION|LIVE|PROVEN
        public string Status { get; set; }      // ACTIVE|SUPPRESS|KILL|SHADOW
        public bool IsKilled { get; set; }
        public bool IsSuppressed { get; set; }
        public double PromotionReadiness { get; set; }   // 0.0-1.0
        public string DenialReason { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }
        public double ProbabilityUp { get; set; }
        public double ProbabilityDown { get; set; }
        public double ProbabilityNoTrade { get; set; }
        public double ExpectedMoveBps { get; set; }
        public double ExpectedNetBps { get; set; }
        public double Confidence { get; set; }
        public double Uncertainty { get; set; }
        public string CalibrationVerdict { get; set; }
        public string ShadowStatus { get; set; }
        public int CleanSampleCount { get; set; }
        public double AlphaHitRate { get; set; }
        public double NoTradeCorrectness { get; set; }
        public double MakerFillRate { get; set; }
        public string CalibrationBinVerdict { get; set; }
        public string HealthState { get; set; }
        public string ExecutableBlocker { get; set; }
    }
}
