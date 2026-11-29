using System.Collections.Generic;

namespace Apex.Contracts
{
    // ==========================================================================
    // POST-KILL RECOVERY MASTER TZ CONTRACTS
    // Kill Wave Signal-Dominant Exit / Hold-Fallback Truth / Multi-Symbol Recovery
    // 18 cockpit phases: Phases 0-17 + PostKillBundle container
    // ==========================================================================

    // --- Phase 0: Post-Kill Baseline Freeze ---
    public sealed class PostKillBaselineCockpit
    {
        public int TotalTradeCount { get; set; }
        public int DESTradeCount { get; set; }
        public int DESLossCount { get; set; }
        public decimal DESLossTotal { get; set; }
        public decimal DESLossAvg { get; set; }
        public int DESGainCount { get; set; }
        public decimal DESGainTotal { get; set; }
        public int HTETradeCount { get; set; }
        public decimal TotalRealizedPnl { get; set; }
        public string BaselineVerdict { get; set; }
    }

    // --- Phase 1: Post-Kill Proof Engine ---
    public sealed class PostKillProofCockpit
    {
        public bool KillPathConfirmed { get; set; }
        public int PostKillDESLossCount { get; set; }
        public int PostKillDESGainCount { get; set; }
        public bool PostKillDESOnlyGains { get; set; }
        public int PostKillTradeCount { get; set; }
        public string ProofVerdict { get; set; }
    }

    // --- Phase 2: Post-Kill Cohort Analytics ---
    public sealed class PostKillCohortCockpit
    {
        public int PreKillTradeCount { get; set; }
        public int PostKillTradeCount { get; set; }
        public decimal PreKillPnlSum { get; set; }
        public decimal PostKillPnlSum { get; set; }
        public decimal PreKillAvgPnl { get; set; }
        public decimal PostKillAvgPnl { get; set; }
        public decimal CohortPnlShift { get; set; }
        public string CohortVerdict { get; set; }
    }

    // --- Phase 3: Post-Kill Trade Forensics ---
    public sealed class PostKillForensicsCockpit
    {
        public int HTELossCount { get; set; }
        public decimal HTELossSum { get; set; }
        public decimal HTEAvgLoss { get; set; }
        public int HTEGainCount { get; set; }
        public decimal HTEGainSum { get; set; }
        public decimal HTEWinRate { get; set; }
        public int DESLossCount { get; set; }
        public int DESGainCount { get; set; }
        public decimal DESAvgGain { get; set; }
        public string ForensicsVerdict { get; set; }
    }

    // --- Phase 4: Signal-Dominant Exit Court ---
    public sealed class SignalDominantExitCockpit
    {
        public string DominantExitClass { get; set; }
        public int DominantExitCount { get; set; }
        public decimal DominantExitPnlShare { get; set; }
        public bool HTEDominant { get; set; }
        public bool DESDominant { get; set; }
        public int TotalExitClasses { get; set; }
        public string ExitCourtVerdict { get; set; }
    }

    // --- Phase 5: Hold-Fallback Truth ---
    public sealed class HoldFallbackTruthCockpit
    {
        public int HTEAsHoldFallbackCount { get; set; }
        public decimal HTELossTotal { get; set; }
        public decimal HTEFallbackAvgPnl { get; set; }
        public decimal HTEWinRate { get; set; }
        public decimal HTELossRate { get; set; }
        public string HoldFallbackVerdict { get; set; }
    }

    // --- Phase 6: Delayed-Loss Detection ---
    public sealed class DelayedLossDetectionCockpit
    {
        public int DelayedLossCount { get; set; }
        public decimal DelayedLossShare { get; set; }
        public decimal DelayedLossAvgSize { get; set; }
        public decimal DelayedLossTotal { get; set; }
        public int TotalTrades { get; set; }
        public string DelayedLossVerdict { get; set; }
    }

    // --- Phase 7: Monetization Recovery ---
    public sealed class PostKillMonetizationRecoveryCockpit
    {
        public string MonetizationMode { get; set; }
        public decimal LiveRealizedPnl { get; set; }
        public decimal DESLossEliminatedTotal { get; set; }
        public decimal ProjectedPostKillAvgPnl { get; set; }
        public decimal RecoveryGainPerTrade { get; set; }
        public string MonetizationRecoveryVerdict { get; set; }
    }

    // --- Phase 8: Post-Kill Policy-Floor Gap ---
    public sealed class PostKillPolicyFloorGapCockpit
    {
        public decimal PolicyFloor { get; set; }
        public decimal BlendedExpectancy { get; set; }
        public decimal GapToFloor { get; set; }
        public decimal HTEDragPerTrade { get; set; }
        public string LeadingGapDriver { get; set; }
        public string FloorGapVerdict { get; set; }
    }

    // --- Phase 9: Multi-Symbol Re-Court ---
    public sealed class MultiSymbolReCourtCockpit
    {
        public bool SingleSymbolActive { get; set; }
        public string ActiveSymbol { get; set; }
        public bool MultiSymbolAdmitted { get; set; }
        public string BlockerReason { get; set; }
        public string MultiSymbolVerdict { get; set; }
    }

    // --- Phase 10: What Matters Now Post-Kill ---
    public sealed class WhatMattersNowPostKillCockpit
    {
        public string TopPriority { get; set; }
        public string TopPriorityAction { get; set; }
        public string SecondPriority { get; set; }
        public string SecondPriorityAction { get; set; }
        public string ThirdPriority { get; set; }
        public string ThirdPriorityAction { get; set; }
        public string WhatMattersNowVerdict { get; set; }
    }

    // --- Phase 11: Runtime Eradication ---
    public sealed class PostKillRuntimeEradicationCockpit
    {
        public int StopLossPathsKilled { get; set; }
        public bool PrimaryDESStopLossKilled { get; set; }
        public bool SecondaryDESStopLossKilled { get; set; }
        public int PostKillDESLossCount { get; set; }
        public string EradicationVerdict { get; set; }
    }

    // --- Phase 12: Operator Action Surfaces ---
    public sealed class PostKillActionSurfacesCockpit
    {
        public bool TelegramAlertRecommended { get; set; }
        public string NextWaveAction { get; set; }
        public bool RuntimeUpdateRequired { get; set; }
        public string TelegramActionSummary { get; set; }
        public string ActionSurfaceVerdict { get; set; }
    }

    // --- Phase 13: CI95 Monetization Reconquest ---
    public sealed class CI95MonetizationReconquestCockpit
    {
        public decimal CI95Low { get; set; }
        public decimal CI95High { get; set; }
        public bool CI95BothBoundsNegative { get; set; }
        public int TradesNeededForReconquest { get; set; }
        public decimal ReconquestGapToPositive { get; set; }
        public string ReconquestVerdict { get; set; }
        public string CI95MethodologyLabel { get; set; }
        public int CI95PopulationCount { get; set; }
    }

    // --- Phase 14: Demo Lawful State Court ---
    public sealed class DemoLawfulStateCourtCockpit
    {
        public string DemoMachineVerdict { get; set; }
        public string DemoLawfulState { get; set; }
        public string DemoNextAction { get; set; }
        public string DemoBlocker { get; set; }
        public string DemoCourtVerdict { get; set; }
    }

    // --- Phase 15: Mainnet Switch Dry Court ---
    public sealed class MainnetSwitchDryCourtCockpit
    {
        public decimal MainnetCI95High { get; set; }
        public decimal MainnetGapToReadiness { get; set; }
        public string MainnetBlocker { get; set; }
        public bool DryRunReadiness { get; set; }
        public string MainnetSwitchVerdict { get; set; }
    }

    // --- Phase 16: Anti-Regression ---
    public sealed class PostKillAntiRegressionCockpit
    {
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public bool AllTestsPassed { get; set; }
        public bool KillWaveNoRegression { get; set; }
        public string RegressionVerdict { get; set; }
    }

    // --- Phase 17: Preservation Law ---
    public sealed class PostKillPreservationCockpit
    {
        public bool CleanRuntimeLawPreserved { get; set; }
        public bool KillRollbackRisk { get; set; }
        public string ExecutionIntegrityVerdict { get; set; }
        public string PreservationVerdict { get; set; }
    }

    // ==========================================================================
    // POST-KILL BUNDLE — Container for all 18 cockpits
    // ==========================================================================
    public sealed class PostKillBundle
    {
        public PostKillBaselineCockpit Baseline { get; set; }
        public PostKillProofCockpit Proof { get; set; }
        public PostKillCohortCockpit Cohort { get; set; }
        public PostKillForensicsCockpit Forensics { get; set; }
        public SignalDominantExitCockpit SignalDominantExit { get; set; }
        public HoldFallbackTruthCockpit HoldFallbackTruth { get; set; }
        public DelayedLossDetectionCockpit DelayedLossDetection { get; set; }
        public PostKillMonetizationRecoveryCockpit MonetizationRecovery { get; set; }
        public PostKillPolicyFloorGapCockpit PolicyFloorGap { get; set; }
        public MultiSymbolReCourtCockpit MultiSymbolReCourt { get; set; }
        public WhatMattersNowPostKillCockpit WhatMattersNow { get; set; }
        public PostKillRuntimeEradicationCockpit RuntimeEradication { get; set; }
        public PostKillActionSurfacesCockpit ActionSurfaces { get; set; }
        public CI95MonetizationReconquestCockpit CI95Reconquest { get; set; }
        public DemoLawfulStateCourtCockpit DemoLawfulState { get; set; }
        public MainnetSwitchDryCourtCockpit MainnetSwitchDry { get; set; }
        public PostKillAntiRegressionCockpit AntiRegression { get; set; }
        public PostKillPreservationCockpit Preservation { get; set; }
        public string PostKillMasterVerdict { get; set; }
    }
}
