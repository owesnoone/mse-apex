namespace Apex.Contracts
{
    // =========================================================================
    // ABSOLUTE FINAL MONEY PROOF WAVE
    //
    // SINGLE ECONOMIC TRUTH / UNIFIED EDGE COURT / LATENCY TRUTH / MAINNET EARNED
    //
    // 16 phases force the machine from "structurally strong" to
    // "one exact economic truth + honest mainnet-earned verdict".
    //
    // Written to: runtime/live/money_proof_state.json every cycle.
    //
    // Phase verdicts use unified scale:
    //   *_ABSOLUTE > *_STRONG > *_USEFUL > *_WEAK > *_BLOCKED_BY_ONE_EXACT_OWNER
    // =========================================================================

    /// <summary>
    /// Contradiction record — one pair of conflicting claims.
    /// </summary>
    public sealed class ContradictionRecord
    {
        public string ContradictionId { get; set; }
        public string SourceA         { get; set; }
        public string SourceB         { get; set; }
        public string ConflictField   { get; set; }
        public string CanonicalWinner { get; set; }
        public string ExactLoser      { get; set; }
        public string WhyConflictExists { get; set; }
        public string RuntimeImpact   { get; set; }
        public string FixPath         { get; set; }
    }

    /// <summary>
    /// Delay record — lifecycle timing attribution for one trade event.
    /// </summary>
    public sealed class DelayRecord
    {
        public string TradeId               { get; set; }
        public string EventType             { get; set; }   // TRADE_OPEN | TRADE_CLOSE
        public string ExchangeEventTs       { get; set; }
        public string FillLockTs            { get; set; }
        public string RuntimeEventCreatedTs { get; set; }
        public long   ExchangeToRuntimeLagMs { get; set; }
        public long   RuntimeToQueueLagMs   { get; set; }
        public long   QueueToTelegramLagMs  { get; set; }
        public long   TotalLifecycleLagMs   { get; set; }
        public string ExactDelayOwner       { get; set; }
    }

    /// <summary>
    /// Mainnet blocker record — one exact remaining blocker.
    /// </summary>
    public sealed class MainnetBlockerRecord
    {
        public string BlockerId    { get; set; }
        public string Description  { get; set; }
        public bool   IsActive     { get; set; }
        public string SuggestedFix { get; set; }
    }

    /// <summary>
    /// Full Money Proof state — produced by MoneyProofService.
    /// Covers all 16 phases of the Absolute Final Money Proof Wave.
    /// </summary>
    public sealed class MoneyProofState
    {
        public string GeneratedAtUtc { get; set; }
        public string WaveLabel      { get; set; }

        // ── Phase 0: Hostile Final-Money Baseline ─────────────────────────────

        /// <summary>BASELINE_CONFIRMED | BASELINE_CONFIRMED_WITH_CONSTRAINTS | BASELINE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string BaselineVerdict { get; set; }

        public double GrossExpectancy        { get; set; }
        public double NetExpectancy          { get; set; }
        public double FullyLoadedExpectancy  { get; set; }
        public double BlendedExpectancy      { get; set; }
        public double PolicyFloor            { get; set; }
        public double FloorGap               { get; set; }
        public double CanonicalCI95Low       { get; set; }
        public double CI95NotPositiveLow     { get; set; }
        public double CanonicalCI95High      { get; set; }
        public int    TotalTrades            { get; set; }
        public int    PostActivationTrades   { get; set; }

        public string TopLaneOwner           { get; set; }
        public string TopSymbolOwner         { get; set; }
        public string TopExitOwner           { get; set; }
        public string TopHoldOwner           { get; set; }
        public string TopConcentrationOwner  { get; set; }
        public string TopMaturityOwner       { get; set; }
        public string TopLiveBlocker         { get; set; }

        // ── Phase 1: Contradiction Court ─────────────────────────────────────

        /// <summary>CONTRADICTION_COURT_ABSOLUTE | CONTRADICTION_COURT_STRONG | CONTRADICTION_COURT_USEFUL | CONTRADICTION_COURT_WEAK | CONTRADICTION_COURT_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string ContradictionCourtVerdict { get; set; }
        public int    ContradictionsFound       { get; set; }
        public int    ContradictionsResolved    { get; set; }

        // ── Phase 2: Delay-Truth Court ───────────────────────────────────────

        /// <summary>DELAY_TRUTH_ABSOLUTE | DELAY_TRUTH_STRONG | DELAY_TRUTH_USEFUL | DELAY_TRUTH_WEAK | DELAY_TRUTH_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string DelayTruthVerdict          { get; set; }
        public int    DelayRecordsAnalyzed       { get; set; }
        public int    DelayRecordsAttributed     { get; set; }
        public string MostFrequentDelayOwner     { get; set; }

        // ── Phase 3: Unified Edge Architecture Court ──────────────────────────

        /// <summary>KEEP_PRIMARY_SECONDARY | MOVE_TO_DOMINANT_PLUS_CHALLENGERS | MOVE_TO_UNIFIED_EDGE_POOL | BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string UnifiedEdgeCourtVerdict       { get; set; }
        public string UnifiedEdgeCourtRationale     { get; set; }

        // ── Phase 4: Policy Maturity Absolute Recheck ────────────────────────

        /// <summary>MATURITY_RECHECK_ABSOLUTE | MATURITY_RECHECK_STRONG | MATURITY_RECHECK_USEFUL | MATURITY_RECHECK_WEAK | MATURITY_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string MaturityRecheckVerdict { get; set; }
        public int    MaturePoliciesCount    { get; set; }
        public int    DegradedPoliciesCount  { get; set; }
        public int    ExperimentalPoliciesCount { get; set; }

        // ── Phase 5: Self-Correction Absolute Recheck ────────────────────────

        /// <summary>SELF_CORRECTION_RECHECK_ABSOLUTE | SELF_CORRECTION_RECHECK_STRONG | SELF_CORRECTION_RECHECK_USEFUL | SELF_CORRECTION_RECHECK_WEAK | SELF_CORRECTION_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string SelfCorrectionRecheckVerdict { get; set; }
        public int    ActionableImplicationsCount  { get; set; }

        // ── Phase 6: Capital Intelligence Absolute Recheck ───────────────────

        /// <summary>CAPITAL_RECHECK_ABSOLUTE | CAPITAL_RECHECK_STRONG | CAPITAL_RECHECK_USEFUL | CAPITAL_RECHECK_WEAK | CAPITAL_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string CapitalRecheckVerdict      { get; set; }
        public double CapitalSliceRecommended    { get; set; }
        public double CapitalSliceLawful         { get; set; }
        public double ExpectedRegretIfFlatSized  { get; set; }

        // ── Phase 7: HTE + Invalidation Absolute Court ───────────────────────

        /// <summary>HTE_INVALIDATION_ABSOLUTE | HTE_INVALIDATION_STRONG | HTE_INVALIDATION_USEFUL | HTE_INVALIDATION_WEAK | HTE_INVALIDATION_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string HteInvalidationVerdict   { get; set; }
        public double HteNegativeRatio         { get; set; }
        public int    HteTradeCount            { get; set; }
        public int    InvalidationTradeCount   { get; set; }
        public bool   InvalidationSuperior     { get; set; }

        // ── Phase 8: Live Accountability Absolute Court ──────────────────────

        /// <summary>LIVE_ACCOUNTABILITY_ABSOLUTE | LIVE_ACCOUNTABILITY_STRONG | LIVE_ACCOUNTABILITY_USEFUL | LIVE_ACCOUNTABILITY_WEAK | LIVE_ACCOUNTABILITY_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string LiveAccountabilityVerdict { get; set; }
        public int    DistinctSymbolsAccountable { get; set; }
        public int    DistinctLanesAccountable   { get; set; }

        // ── Phase 9: Economic One-Truth Court ────────────────────────────────

        /// <summary>ECONOMIC_ONE_TRUTH_ABSOLUTE | ECONOMIC_ONE_TRUTH_STRONG | ECONOMIC_ONE_TRUTH_USEFUL | ECONOMIC_ONE_TRUTH_WEAK | ECONOMIC_ONE_TRUTH_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string EconomicOneTruthVerdict      { get; set; }
        public string CanonicalPopulationId        { get; set; }
        public int    CanonicalPopulationCount     { get; set; }
        public string DominantDestroyerOwner       { get; set; }
        public string DominantPositiveOwner        { get; set; }
        public string ExpectedTimeToFloorCross     { get; set; }

        // ── Phase 10: Mainnet Earned Contract Court ───────────────────────────

        /// <summary>MAINNET_SWITCH_FORBIDDEN | MAINNET_SWITCH_NOT_EARNED | MAINNET_SWITCH_NEAR_EARNED | MAINNET_SWITCH_EARNED_BUT_NOT_EXECUTED</summary>
        public string MainnetEarnedContractVerdict { get; set; }
        public int    ActiveMainnetBlockerCount    { get; set; }
        public bool   CI95NotPositive              { get; set; }
        public bool   FloorNotCrossed              { get; set; }
        public bool   SampleNotSufficient          { get; set; }
        public bool   HteNotClosed                 { get; set; }
        public bool   ConcentrationNotResolved     { get; set; }
        public bool   PolicyMaturityNotStrongEnough { get; set; }
        public bool   LiveEvidenceNotStrongEnough  { get; set; }

        // ── Phase 11: Account Consequence Absolute Court ─────────────────────

        /// <summary>ACCOUNT_CONTEXT_ABSOLUTE | ACCOUNT_CONTEXT_STRONG | ACCOUNT_CONTEXT_USEFUL | ACCOUNT_CONTEXT_WEAK | ACCOUNT_CONTEXT_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string AccountContextVerdict     { get; set; }
        public double EstimatedRealizedPnlToday { get; set; }
        public string ConcentrationState        { get; set; }

        // ── Phase 12: Telegram + Observer Forensic Recheck ───────────────────

        /// <summary>OBSERVER_RECHECK_ABSOLUTE | OBSERVER_RECHECK_STRONG | OBSERVER_RECHECK_USEFUL | OBSERVER_RECHECK_WEAK | OBSERVER_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string ObserverRecheckVerdict { get; set; }
        public bool   NoBnbInDemo            { get; set; }
        public bool   ObserverFieldsClean    { get; set; }

        // ── Phase 13: Total Runtime Eradication ──────────────────────────────

        /// <summary>TOTAL_ERADICATION_ABSOLUTE | TOTAL_ERADICATION_STRONG | TOTAL_ERADICATION_USEFUL | TOTAL_ERADICATION_WEAK | TOTAL_ERADICATION_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string TotalEradicationVerdict { get; set; }
        public int    KillNowCount            { get; set; }
        public int    SuppressHardCount       { get; set; }
        public int    ProvenNotMaterialCount  { get; set; }

        // ── Phase 14: Demo Hostile Adjudication ──────────────────────────────

        /// <summary>DEMO_MONEY_PRINTER_IDEAL | DEMO_PREDATORY | DEMO_STRONG | DEMO_NEAR_IDEAL | DEMO_NOT_IDEAL | DEMO_STATE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string DemoLawfulStateVerdict { get; set; }

        // ── Phase 15: Wide Anti-Regression Wall ──────────────────────────────

        /// <summary>TOTAL_WALL_ABSOLUTE | TOTAL_WALL_STRONG | TOTAL_WALL_USEFUL | TOTAL_WALL_WEAK | TOTAL_WALL_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string AntiRegressionVerdict { get; set; }

        // ── Master verdict ────────────────────────────────────────────────────

        /// <summary>MONEY_PROOF_ABSOLUTE | MONEY_PROOF_STRONG | MONEY_PROOF_IN_PROGRESS | MONEY_PROOF_COLD_START</summary>
        public string TotalMoneyProofVerdict { get; set; }

        // ── Lawful state + next action ────────────────────────────────────────

        /// <summary>DEMO_MONEY_PRINTER_IDEAL | DEMO_STRONG | DEMO_NEAR_IDEAL | DEMO_NOT_IDEAL | LIVE_MONEY_PRINTER_FINAL | LIVE_MONEY_PRINTER_FINAL_WITH_CONSTRAINTS</summary>
        public string LawfulState  { get; set; }

        /// <summary>Next recommended operator action.</summary>
        public string NextAction   { get; set; }

        // ── Summary ───────────────────────────────────────────────────────────

        public string ExactTopBlocker       { get; set; }
        public string ExactTopPositiveOwner { get; set; }
        public int    StrongPhaseCount      { get; set; }
    }
}
