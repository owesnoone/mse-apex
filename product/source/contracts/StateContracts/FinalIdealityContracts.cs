namespace Apex.Contracts
{
    // =========================================================================
    // ABSOLUTE FINAL IDEALITY WAVE
    //
    // Evaluates every sub-system at the ABSOLUTE tier under live evidence.
    // All 20 phase verdicts use a unified scale:
    //   ABSOLUTE > STRONG > USEFUL > WEAK > BLOCKED_BY_ONE_EXACT_OWNER
    //
    // Written to: runtime/live/final_ideality_state.json every cycle.
    // =========================================================================

    /// <summary>
    /// Complete final ideality state — produced by FinalIdealityService.
    /// Covers all 20 phases of the Absolute Final Ideality Wave.
    /// </summary>
    public sealed class FinalIdealityState
    {
        public string GeneratedAtUtc { get; set; }
        public string WaveLabel { get; set; }

        // ── Phase verdicts (0-19) ─────────────────────────────────────────────

        /// <summary>BASELINE_CONFIRMED | BASELINE_CONFIRMED_WITH_CONSTRAINTS | BASELINE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string BaselineVerdict { get; set; }

        /// <summary>MATURITY_ENGINE_ABSOLUTE | MATURITY_ENGINE_STRONG | MATURITY_ENGINE_USEFUL | MATURITY_ENGINE_WEAK | MATURITY_ENGINE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string MaturityEngineAbsoluteVerdict { get; set; }

        /// <summary>LIVE_EVIDENCE_TRACKER_ABSOLUTE | LIVE_EVIDENCE_TRACKER_STRONG | LIVE_EVIDENCE_TRACKER_USEFUL | LIVE_EVIDENCE_TRACKER_WEAK | LIVE_EVIDENCE_TRACKER_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string LiveEvidenceTrackerAbsoluteVerdict { get; set; }

        /// <summary>POLICY_AGING_ABSOLUTE | POLICY_AGING_STRONG | POLICY_AGING_USEFUL | POLICY_AGING_WEAK | POLICY_AGING_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string PolicyAgingAbsoluteVerdict { get; set; }

        /// <summary>SELF_CORRECTION_ABSOLUTE | SELF_CORRECTION_STRONG | SELF_CORRECTION_USEFUL | SELF_CORRECTION_WEAK | SELF_CORRECTION_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string SelfCorrectionAbsoluteVerdict { get; set; }

        /// <summary>CAPITAL_INTELLIGENCE_ABSOLUTE | CAPITAL_INTELLIGENCE_STRONG | CAPITAL_INTELLIGENCE_USEFUL | CAPITAL_INTELLIGENCE_WEAK | CAPITAL_INTELLIGENCE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string CapitalIntelligenceAbsoluteVerdict { get; set; }

        /// <summary>LIVE_ACCOUNTABILITY_ABSOLUTE | LIVE_ACCOUNTABILITY_STRONG | LIVE_ACCOUNTABILITY_USEFUL | LIVE_ACCOUNTABILITY_WEAK | LIVE_ACCOUNTABILITY_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string LiveAccountabilityAbsoluteVerdict { get; set; }

        /// <summary>EVR_LIVE_ABSOLUTE | EVR_LIVE_STRONG | EVR_LIVE_USEFUL | EVR_LIVE_WEAK | EVR_LIVE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string EvrLiveAbsoluteVerdict { get; set; }

        /// <summary>HTE_LIVE_ABSOLUTE | HTE_LIVE_STRONG | HTE_LIVE_USEFUL | HTE_LIVE_WEAK | HTE_LIVE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string HteLiveAbsoluteVerdict { get; set; }

        /// <summary>CONCENTRATION_LIVE_ABSOLUTE | CONCENTRATION_LIVE_STRONG | CONCENTRATION_LIVE_USEFUL | CONCENTRATION_LIVE_WEAK | CONCENTRATION_LIVE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string ConcentrationLiveAbsoluteVerdict { get; set; }

        /// <summary>SPARSE_RUNTIME_ABSOLUTE | SPARSE_RUNTIME_STRONG | SPARSE_RUNTIME_USEFUL | SPARSE_RUNTIME_WEAK | SPARSE_RUNTIME_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string SparseRuntimeAbsoluteVerdict { get; set; }

        /// <summary>DISCOVERY_POLICY_ABSOLUTE | DISCOVERY_POLICY_STRONG | DISCOVERY_POLICY_USEFUL | DISCOVERY_POLICY_WEAK | DISCOVERY_POLICY_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string DiscoveryPolicyAbsoluteVerdict { get; set; }

        /// <summary>ECONOMIC_RERUN_ABSOLUTE | ECONOMIC_RERUN_STRONG | ECONOMIC_RERUN_USEFUL | ECONOMIC_RERUN_WEAK | ECONOMIC_RERUN_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string EconomicRerunAbsoluteVerdict { get; set; }

        /// <summary>ACCOUNT_OBSERVER_ABSOLUTE | ACCOUNT_OBSERVER_STRONG | ACCOUNT_OBSERVER_USEFUL | ACCOUNT_OBSERVER_WEAK | ACCOUNT_OBSERVER_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string AccountObserverAbsoluteVerdict { get; set; }

        /// <summary>TELEGRAM_RECHECK_ABSOLUTE | TELEGRAM_RECHECK_STRONG | TELEGRAM_RECHECK_USEFUL | TELEGRAM_RECHECK_WEAK | TELEGRAM_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string TelegramRecheckAbsoluteVerdict { get; set; }

        /// <summary>RAW_ANALYTICS_RECHECK_ABSOLUTE | RAW_ANALYTICS_RECHECK_STRONG | RAW_ANALYTICS_RECHECK_USEFUL | RAW_ANALYTICS_RECHECK_WEAK | RAW_ANALYTICS_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string RawAnalyticsRecheckAbsoluteVerdict { get; set; }

        /// <summary>TOTAL_ERADICATION_ABSOLUTE | TOTAL_ERADICATION_STRONG | TOTAL_ERADICATION_USEFUL | TOTAL_ERADICATION_WEAK | TOTAL_ERADICATION_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string TotalEradicationAbsoluteVerdict { get; set; }

        /// <summary>DEMO_MONEY_PRINTER_IDEAL | DEMO_STRONG | DEMO_NEAR_IDEAL | DEMO_NOT_IDEAL | DEMO_STATE_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string DemoLawfulStateVerdict { get; set; }

        /// <summary>MAINNET_SWITCH_FORBIDDEN | MAINNET_SWITCH_NOT_EARNED | MAINNET_SWITCH_NEAR_EARNED | MAINNET_SWITCH_EARNED_BUT_NOT_EXECUTED</summary>
        public string MainnetSwitchVerdict { get; set; }

        /// <summary>TOTAL_WALL_ABSOLUTE | TOTAL_WALL_STRONG | TOTAL_WALL_USEFUL | TOTAL_WALL_WEAK | TOTAL_WALL_BLOCKED_BY_ONE_EXACT_OWNER</summary>
        public string AntiRegressionVerdict { get; set; }

        // ── Master verdict ────────────────────────────────────────────────────

        /// <summary>FINAL_IDEALITY_ABSOLUTE | FINAL_IDEALITY_STRONG | FINAL_IDEALITY_IN_PROGRESS | FINAL_IDEALITY_COLD_START</summary>
        public string TotalFinalIdealityVerdict { get; set; }

        // ── Key context fields ────────────────────────────────────────────────

        /// <summary>Exact top blocker preventing next maturity tier.</summary>
        public string ExactTopBlocker { get; set; }

        /// <summary>Exact top positive economic owner.</summary>
        public string ExactTopPositiveOwner { get; set; }

        /// <summary>Total live trade count in the primary ledger.</summary>
        public int LiveTradeCount { get; set; }

        /// <summary>Post-activation trade count (proxy: same as live trade count).</summary>
        public int PostActivationTradeCount { get; set; }

        /// <summary>Estimated blended expectancy (avg fully-loaded PnL per trade).</summary>
        public double EstimatedBlendedExpectancy { get; set; }
    }
}
