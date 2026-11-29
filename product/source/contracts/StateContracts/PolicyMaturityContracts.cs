using System.Collections.Generic;

namespace Apex.Contracts
{
    // =========================================================================
    // LIVE ECONOMIC CONVERGENCE WAVE
    // Policy Maturity Engine — explicit state machine for every runtime policy.
    //
    // States (lowest → highest confidence):
    //   EXPERIMENTAL     : cold start, no live evidence yet
    //   SHADOW_PROVEN    : replay/backtest evidence only, no live trades yet
    //   LIVE_PROVISIONAL : 1-4 live trades, EV direction unclear
    //   LIVE_MATURE      : ≥5 live trades, EV positive
    //   LIVE_DOMINANT    : ≥10 live trades, EV strong, replaces competing policies
    //   DEGRADED         : was mature, fresh evidence is negative → watch/demote
    //   FORBIDDEN        : demoted from DEGRADED, actively harmful
    //
    // Aging verdicts: PROMOTE | KEEP | WATCH | DEMOTE_TO_SHADOW | FORBID_NOW
    // =========================================================================

    /// <summary>
    /// Maturity record for a single runtime policy.
    /// </summary>
    public sealed class PolicyMaturityRecord
    {
        /// <summary>Unique policy id, e.g. "invalidation-first", "hte-fallback", "trailing-stop".</summary>
        public string PolicyId { get; set; }

        /// <summary>EXIT_POLICY | ENTRY_POLICY | ROUTING_POLICY | HOLD_POLICY</summary>
        public string PolicyClass { get; set; }

        /// <summary>
        /// EXPERIMENTAL | SHADOW_PROVEN | LIVE_PROVISIONAL | LIVE_MATURE |
        /// LIVE_DOMINANT | DEGRADED | FORBIDDEN
        /// </summary>
        public string MaturityState { get; set; }

        /// <summary>Total evidence count (live + replay combined).</summary>
        public int EvidenceCount { get; set; }

        /// <summary>Live-only evidence count (from primary ledger).</summary>
        public int LiveEvidenceCount { get; set; }

        /// <summary>Replay / shadow evidence count.</summary>
        public int ReplayEvidenceCount { get; set; }

        /// <summary>Trades where this policy produced positive expected value.</summary>
        public int PositiveEVCount { get; set; }

        /// <summary>Trades where this policy produced negative expected value.</summary>
        public int NegativeEVCount { get; set; }

        /// <summary>95% confidence-interval contribution to net EV (negative = harmful).</summary>
        public double CI95Contribution { get; set; }

        /// <summary>Expected EV loss if this policy is kept despite evidence.</summary>
        public double ExpectedRegretIfKept { get; set; }

        /// <summary>Expected EV loss if this policy is demoted too early.</summary>
        public double ExpectedRegretIfDemoted { get; set; }

        /// <summary>What condition would trigger promotion to next state.</summary>
        public string PromotionCondition { get; set; }

        /// <summary>What condition would trigger demotion.</summary>
        public string DemotionCondition { get; set; }

        /// <summary>If not yet at LIVE_MATURE, who is blocking (exact owner).</summary>
        public string ExactOwnerIfImmature { get; set; }

        /// <summary>PROMOTE | KEEP | WATCH | DEMOTE_TO_SHADOW | FORBID_NOW</summary>
        public string AgingVerdict { get; set; }
    }

    /// <summary>
    /// Attribution record for a single closed trade.
    /// Attributes success or failure to the dominant policy at close time.
    /// </summary>
    public sealed class LiveEvidenceRecord
    {
        public string SessionId { get; set; }
        public string Symbol { get; set; }
        public string CloseReason { get; set; }

        /// <summary>Signed EV contribution in USDT from this close.</summary>
        public double EVContribution { get; set; }

        /// <summary>Peak-to-close capture ratio (0..1). 1.0 = closed at peak.</summary>
        public double CaptureContribution { get; set; }

        /// <summary>
        /// Fraction of hold period that HTE governed this trade.
        /// 0 = never triggered, 1 = always limited by HTE.
        /// </summary>
        public double HTEContribution { get; set; }

        /// <summary>Which policy governed the close (TRAILING_STOP | INVALIDATION | HTE | HOLD_TIME | UNKNOWN).</summary>
        public string DominantPolicyAtClose { get; set; }

        /// <summary>Which policy was available but not used and would have been better (or NONE).</summary>
        public string FailedPolicyAtClose { get; set; }

        /// <summary>HIGH | MEDIUM | LOW — confidence in this attribution.</summary>
        public string ConfidenceOfAttribution { get; set; }

        /// <summary>Was this close classified as SUBOPTIMAL (peak >> realized)?</summary>
        public bool WasSuboptimal { get; set; }

        /// <summary>
        /// Which policy family would have done better.
        /// TRAILING_STOP | INVALIDATION | NONE
        /// </summary>
        public string BetterPolicyFamily { get; set; }
    }

    /// <summary>
    /// Self-correction implication derived from a fresh close.
    /// Maps a concrete trade outcome to a future policy adjustment.
    /// </summary>
    public sealed class SelfCorrectionImplication
    {
        public string SessionId { get; set; }
        public string Symbol { get; set; }

        /// <summary>Realized pnl minus what was expected (positive = beat expectation, negative = fell short).</summary>
        public double ExpectationVsRealityDelta { get; set; }

        /// <summary>Exact owner of primary failure (close reason / policy family).</summary>
        public string PrimaryFailureOwner { get; set; }

        /// <summary>Exact owner of primary success.</summary>
        public string PrimarySuccessOwner { get; set; }

        /// <summary>
        /// Future policy adjustment implied by this close.
        /// e.g. "TIGHTEN_EIS_GATE" | "WIDEN_INVALIDATION" | "KILL_SYMBOL" | "KEEP_CURRENT_POLICY"
        /// </summary>
        public string FuturePolicyImplication { get; set; }

        /// <summary>
        /// Threshold of evidence needed before this implication becomes a lawful policy change.
        /// e.g. "3_CLOSES_SAME_DIRECTION" | "IMMEDIATE"
        /// </summary>
        public string LawfulActivationThreshold { get; set; }

        /// <summary>Which policy id this implication targets.</summary>
        public string AffectedPolicyId { get; set; }

        /// <summary>
        /// True when the ex-ante decision (entry) and ex-post result (close) were evaluated
        /// with the same information set — no leakage from future knowledge.
        /// </summary>
        public bool ExAnteExPostSeparationClean { get; set; }
    }

    /// <summary>
    /// Capital intelligence recommendation for a single symbol.
    /// Translates policy maturity and live evidence into size/deployment guidance.
    /// </summary>
    public sealed class CapitalIntelligenceRecord
    {
        public string Symbol { get; set; }

        /// <summary>
        /// Maturity weight [0..1] to multiply by base position size.
        /// 1.0 = full size allowed, 0.5 = half size until more evidence, 0.0 = no capital.
        /// </summary>
        public double SymbolMaturityWeight { get; set; }

        /// <summary>Penalty applied when recent fragility score is high (reduces weight).</summary>
        public double FragilityPenalty { get; set; }

        /// <summary>Penalty applied when symbol is near concentration cap.</summary>
        public double ConcentrationPenalty { get; set; }

        /// <summary>Penalty applied when live CI95 is in negative zone.</summary>
        public double LiveCI95Penalty { get; set; }

        /// <summary>Recommended capital slice as fraction of account balance.</summary>
        public double CapitalSliceRecommended { get; set; }

        /// <summary>Lawful capital slice ceiling based on current evidence.</summary>
        public double CapitalSliceLawful { get; set; }

        /// <summary>Can this symbol receive scale-up allocation?</summary>
        public bool ScalePromotionAllowed { get; set; }

        /// <summary>If ScalePromotionAllowed is false, exact reason.</summary>
        public string ScalePromotionBlockedBy { get; set; }
    }

    /// <summary>
    /// Complete policy maturity state — written to runtime/live/policy_maturity_state.json
    /// every analytics cycle.
    /// </summary>
    public sealed class PolicyMaturityState
    {
        public string GeneratedAtUtc { get; set; }
        public string PolicyWaveLabel { get; set; }

        // ── Per-policy maturity records ───────────────────────────────────────
        public List<PolicyMaturityRecord> Policies { get; set; }

        // ── Per-close live evidence ───────────────────────────────────────────
        public List<LiveEvidenceRecord> RecentLiveEvidence { get; set; }

        // ── Self-correction implications ──────────────────────────────────────
        public List<SelfCorrectionImplication> SelfCorrectionImplications { get; set; }

        // ── Capital intelligence per symbol ───────────────────────────────────
        public List<CapitalIntelligenceRecord> CapitalIntelligence { get; set; }

        // ── Phase verdicts ────────────────────────────────────────────────────

        /// <summary>MATURITY_ENGINE_COLD | MATURITY_ENGINE_WARMING | MATURITY_ENGINE_ACTIVE</summary>
        public string MaturityEngineVerdict { get; set; }

        /// <summary>LIVE_EVIDENCE_ABSENT | LIVE_EVIDENCE_THIN | LIVE_EVIDENCE_SUFFICIENT</summary>
        public string LiveEvidenceTrackerVerdict { get; set; }

        /// <summary>POLICY_AGING_COLD | POLICY_AGING_STABLE | POLICY_AGING_ACTIVE_DEMOTION</summary>
        public string PolicyAgingVerdict { get; set; }

        /// <summary>SELF_CORRECTION_NONE | SELF_CORRECTION_IMPLICATIONS_LOGGED | SELF_CORRECTION_APPLIED</summary>
        public string SelfCorrectionVerdict { get; set; }

        /// <summary>CAPITAL_INTELLIGENCE_COLD | CAPITAL_INTELLIGENCE_WEIGHTED | CAPITAL_INTELLIGENCE_OPTIMAL</summary>
        public string CapitalIntelligenceVerdict { get; set; }

        /// <summary>LIVE_ACCOUNTABILITY_COLD | LIVE_ACCOUNTABILITY_ACTIVE</summary>
        public string LiveAccountabilityVerdict { get; set; }

        /// <summary>HTE_LIVE_COLD | HTE_LIVE_WATCH | HTE_LIVE_RESTRICT | HTE_LIVE_KILL</summary>
        public string HteLiveVerdict { get; set; }

        /// <summary>CONCENTRATION_LIVE_COLD | CONCENTRATION_LIVE_DOMINANT | CONCENTRATION_LIVE_HARMFUL</summary>
        public string ConcentrationLiveVerdict { get; set; }

        /// <summary>SPARSE_TIGHTENING_COLD | SPARSE_TIGHTENING_CLASSIFYING | SPARSE_TIGHTENING_ENFORCED</summary>
        public string SparseTighteningVerdict { get; set; }

        /// <summary>Master omega verdict for the entire maturity wave.</summary>
        public string TotalPolicyMaturityVerdict { get; set; }
    }
}
