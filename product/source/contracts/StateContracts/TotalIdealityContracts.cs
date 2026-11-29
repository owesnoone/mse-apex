using System;

namespace Apex.Contracts
{
    // TOTAL IDEALITY ENDGAME WAVE — 17 cockpit phases (0-16) + TotalIdealityBundle
    // Phase 0:  Total Ideality Baseline Freeze
    // Phase 1:  HTE Dominance Court
    // Phase 2:  Hold Fallback Surgery Court
    // Phase 3:  Signal + Invalidation Exit Perfection Court
    // Phase 4:  Delayed-Loss Eradication Court
    // Phase 5:  Close-Quality Perfection Engine
    // Phase 6:  Capture Maximization Engine
    // Phase 7:  Policy-Floor Gap Closure Engine
    // Phase 8:  CI95 Reconquest Engine
    // Phase 9:  Multi-Symbol Liberation Court
    // Phase 10: Exploit-Grade Monetization Engine
    // Phase 11: Runtime Eradication Wave
    // Phase 12: Operator/Telegram Action Surfaces Ideal
    // Phase 13: Demo Ideality Court
    // Phase 14: Mainnet Switch Dry Court
    // Phase 15: Wide Anti-Regression Wall
    // Phase 16: Canonical Preservation Law

    // -------------------------------------------------------------------------
    // PHASE 0 — TOTAL IDEALITY BASELINE FREEZE
    // -------------------------------------------------------------------------
    public sealed class TotalIdealityBaselineCockpit
    {
        public string LawfulState { get; set; }
        public string NextAction { get; set; }
        public string MachineVerdict { get; set; }
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public double BlendedExpectancy { get; set; }
        public double PolicyFloor { get; set; }
        public double PolicyFloorGap { get; set; }
        public double CI95Low { get; set; }
        public double CI95High { get; set; }
        public double CostBurdenPct { get; set; }
        public string TopMoneyLeak { get; set; }
        public string TopMissedProfitOwner { get; set; }
        public string TopHoldOwner { get; set; }
        public string TopExitOwner { get; set; }
        public string OwnerSymbol { get; set; }
        public string BlockerBundle { get; set; }
        public string MainnetSwitchDryVerdict { get; set; }
        public string BaselineEventEmitted { get; set; }
        public string BaselineClassification { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 1 — HTE DOMINANCE COURT
    // -------------------------------------------------------------------------
    public sealed class HTEDominanceCockpit
    {
        public int HTETradeCount { get; set; }
        public int HTELossCount { get; set; }
        public int HTEGainCount { get; set; }
        public double HTECloseSharePct { get; set; }
        public double HTELossSharePct { get; set; }
        public double HTEEvDrag { get; set; }
        public double HTELossSum { get; set; }
        public double HTEAvgLoss { get; set; }
        public double HTEAvgGain { get; set; }
        public double HTEWinRate { get; set; }
        public double HTELossRate { get; set; }
        public double HTEAvgPctReturn { get; set; }
        public double HTELossAvgPctReturn { get; set; }
        public double HTEGainAvgPctReturn { get; set; }
        public string PrimaryHTEOwner { get; set; }
        public string SecondaryHTEOwner { get; set; }
        public string HTERuntimeFixPath { get; set; }
        public string HTECourtVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 2 — HOLD FALLBACK SURGERY COURT
    // -------------------------------------------------------------------------
    public sealed class HoldFallbackSurgeryCockpit
    {
        public bool CurrentFallbackLawful { get; set; }
        public bool CurrentFallbackIsMainDrag { get; set; }
        public bool ShouldFallbackBeContextRestricted { get; set; }
        public bool ShouldInvalidationReplaceTimeout { get; set; }
        public string CurrentFallbackPolicy { get; set; }
        public string RecommendedFallbackPolicy { get; set; }
        public double CurrentFallbackExpectancy { get; set; }
        public double ImprovedFallbackExpectancy { get; set; }
        public double FallbackExpectancyGain { get; set; }
        public double CaptureRatioCurrent { get; set; }
        public double CaptureRatioImproved { get; set; }
        public double DelayedLossRateCurrent { get; set; }
        public double MissedProfitCurrent { get; set; }
        public string HoldSurgeryVerdict { get; set; }
        public string TopFallbackFailureOwner { get; set; }
        public string ExactFixPath { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 3 — SIGNAL + INVALIDATION EXIT PERFECTION COURT
    // -------------------------------------------------------------------------
    public sealed class ExitPerfectionCockpit
    {
        public string DominantExitArchitecture { get; set; }
        public double SignalExitExpectancy { get; set; }
        public double TimeoutExitExpectancy { get; set; }
        public double SignalExitCount { get; set; }
        public double TimeoutExitCount { get; set; }
        public double SignalExitWinRate { get; set; }
        public double TimeoutExitWinRate { get; set; }
        public double CloseExactRateSignal { get; set; }
        public double CloseExactRateTimeout { get; set; }
        public double CaptureRatioSignal { get; set; }
        public double CaptureRatioTimeout { get; set; }
        public double MissedProfitByTimeout { get; set; }
        public double DelayedLossRateTimeout { get; set; }
        public string RecommendedExitArchitecture { get; set; }
        public string TopExitDestroyerOwner { get; set; }
        public string ExitPerfectionVerdict { get; set; }
        public string ExactFixPath { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 4 — DELAYED-LOSS ERADICATION COURT
    // -------------------------------------------------------------------------
    public sealed class DelayedLossEradicationCockpit
    {
        public int DelayedLossCount { get; set; }
        public double DelayedLossShare { get; set; }
        public double DelayedLossAvgPct { get; set; }
        public double DelayedLossTotal { get; set; }
        public double NetEvEffectOfDelay { get; set; }
        public bool DelayedLossIsDominant { get; set; }
        public string PrimaryDelayedLossOwner { get; set; }
        public string SecondaryDelayedLossOwner { get; set; }
        public string RuntimeKillPath { get; set; }
        public string DelayedLossEradicationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 5 — CLOSE-QUALITY PERFECTION ENGINE
    // -------------------------------------------------------------------------
    public sealed class CloseQualityPerfectionCockpit
    {
        public int TotalCloseCount { get; set; }
        public int CloseExactCount { get; set; }
        public int CloseTooEarlyCount { get; set; }
        public int CloseTooLateCount { get; set; }
        public int CloseWrongReasonCount { get; set; }
        public double CloseExactRate { get; set; }
        public double CloseTooEarlyRate { get; set; }
        public double CloseTooLateRate { get; set; }
        public double CloseWrongReasonRate { get; set; }
        public double CloseExactBySignal { get; set; }
        public double CloseExactByTimeout { get; set; }
        public double EvGainFromCloseExactLift { get; set; }
        public string TopCloseQualityDestroyer { get; set; }
        public string TopCloseQualityImprover { get; set; }
        public string ExactBundleByCloseExactnessLift { get; set; }
        public string CloseQualityVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 6 — CAPTURE MAXIMIZATION ENGINE
    // -------------------------------------------------------------------------
    public sealed class CaptureMaximizationCockpit
    {
        public double AvgCaptureRatio { get; set; }
        public double AvgMissedCapturePct { get; set; }
        public double TotalMissedProfit { get; set; }
        public double CaptureRatioBySignal { get; set; }
        public double CaptureRatioByTimeout { get; set; }
        public double AvgRealizedPct { get; set; }
        public double AvgAvailableMoveEstimate { get; set; }
        public string TopCaptureFailureOwner { get; set; }
        public string TopBetterExitAlternative { get; set; }
        public string TopBetterHoldAlternative { get; set; }
        public string ExactFixPath { get; set; }
        public string CaptureMaxVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 7 — POLICY-FLOOR GAP CLOSURE ENGINE
    // -------------------------------------------------------------------------
    public sealed class PolicyFloorGapClosureCockpit
    {
        public double CurrentExpectancy { get; set; }
        public double PolicyFloor { get; set; }
        public double TotalGap { get; set; }
        public double HTEDragContribution { get; set; }
        public double ExitQualityDragContribution { get; set; }
        public double DelayedLossDragContribution { get; set; }
        public double CaptureFailureContribution { get; set; }
        public double CostStackContribution { get; set; }
        public double ConcentrationContribution { get; set; }
        public double MinimalCleanUpliftBundle { get; set; }
        public double SafestUpliftBundle { get; set; }
        public double AggressiveUpliftBundle { get; set; }
        public string TopGapOwner { get; set; }
        public string TopGapClosurePath { get; set; }
        public string MinimalCleanUpliftPath { get; set; }
        public string FloorClosureVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 8 — CI95 RECONQUEST ENGINE
    // -------------------------------------------------------------------------
    public sealed class CI95ReconquestEngineCockpit
    {
        public double CI95Low { get; set; }
        public double CI95High { get; set; }
        public double GapToZeroCI95High { get; set; }
        public double GapToZeroCI95Low { get; set; }
        public double HTERelatedCI95Damage { get; set; }
        public double ExitRelatedCI95Damage { get; set; }
        public double HoldRelatedCI95Damage { get; set; }
        public double CostRelatedCI95Damage { get; set; }
        public int RunsNeededForCI95HighZero { get; set; }
        public int RunsNeededForCI95LowZero { get; set; }
        public string TopCI95BlockerOwner { get; set; }
        public string PostFixReconquestPath { get; set; }
        public string CI95ReconquestVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 9 — MULTI-SYMBOL LIBERATION COURT
    // -------------------------------------------------------------------------
    public sealed class MultiSymbolLiberationCockpit
    {
        public string ActiveOwnerSymbol { get; set; }
        public double ActiveOwnerDominanceRatioPct { get; set; }
        public bool ActiveOwnerConcentrationLawful { get; set; }
        public bool ActiveOwnerConcentrationHarmful { get; set; }
        public int DormantSymbolCount { get; set; }
        public int ActivatableSymbolCount { get; set; }
        public int BlockedByConfidenceCount { get; set; }
        public int BlockedByCostCount { get; set; }
        public int BlockedByEdgeQualityCount { get; set; }
        public string TopDormantSymbol { get; set; }
        public string TopDormantSymbolBlocker { get; set; }
        public string TopDormantSymbolActivationCondition { get; set; }
        public string MultiSymbolLiberationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 10 — EXPLOIT-GRADE MONETIZATION ENGINE
    // -------------------------------------------------------------------------
    public sealed class ExploitGradeMonetizationCockpit
    {
        public string CurrentMonetizationMode { get; set; }
        public string TopMonetizationBlocker { get; set; }
        public string TopMonetizationDestroyer { get; set; }
        public string TopMonetizationImprover { get; set; }
        public double GapFromThrottleToNearExploit { get; set; }
        public double GapFromNearExploitToFloorCrossed { get; set; }
        public string TopFixByMonetizationGain { get; set; }
        public string TopFixByPolicyFloorGain { get; set; }
        public string TopFixByCI95Gain { get; set; }
        public string TopFixByExitQualityGain { get; set; }
        public string TopKillNowOwner { get; set; }
        public string TopSuppressNowOwner { get; set; }
        public string TopScaleNowOwner { get; set; }
        public string MonetizationEngineVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 11 — RUNTIME ERADICATION WAVE
    // -------------------------------------------------------------------------
    public sealed class IdealRuntimeEradicationCockpit
    {
        public bool HTEDragRuntimeAction { get; set; }
        public bool DelayedLossRuntimeAction { get; set; }
        public bool CostStackRuntimeAction { get; set; }
        public bool CloseQualityRuntimeAction { get; set; }
        public string KillNowOwners { get; set; }
        public string SuppressHardOwners { get; set; }
        public string RestrictByContextOwners { get; set; }
        public string ReplaceBySuperiourLogicOwners { get; set; }
        public string ProvenNotMaterialOwners { get; set; }
        public string IdealRuntimeEradicationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 12 — OPERATOR / TELEGRAM ACTION SURFACES IDEAL
    // -------------------------------------------------------------------------
    public sealed class IdealActionSurfacesCockpit
    {
        public string ExactLawfulState { get; set; }
        public string ExactNextAction { get; set; }
        public string TopBlocker { get; set; }
        public string TopMoneyLeak { get; set; }
        public string TopMissedProfit { get; set; }
        public string TopHTEOwner { get; set; }
        public string TopDelayedLossOwner { get; set; }
        public string TopExitDestroyer { get; set; }
        public string TopHoldDestroyer { get; set; }
        public string TopDormantSymbolBlocker { get; set; }
        public string WhatToStrengthenNow { get; set; }
        public string IdealActionSurfacesVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 13 — DEMO IDEALITY COURT
    // -------------------------------------------------------------------------
    public sealed class DemoIdealityCourtCockpit
    {
        public bool PostKillBlockersVisible { get; set; }
        public bool PostKillBlockersMateriallyReduced { get; set; }
        public bool HTEDominanceMateriallyReduced { get; set; }
        public bool SignalExitLawExact { get; set; }
        public bool HoldFallbackTruthExact { get; set; }
        public bool DelayedLossPathExact { get; set; }
        public bool CapturePathExact { get; set; }
        public bool MultiSymbolPathExact { get; set; }
        public bool CI95BlockersFullyActionable { get; set; }
        public bool MonetizationBlockersFullyActionable { get; set; }
        public string DemoIdealityVerdict { get; set; }
        public string DemoBlocker { get; set; }
        public string DemoNextAction { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 14 — MAINNET SWITCH DRY COURT
    // -------------------------------------------------------------------------
    public sealed class IdealMainnetSwitchDryCourtCockpit
    {
        public bool PolicyFloorCrossed { get; set; }
        public bool CI95LowPositive { get; set; }
        public bool CI95HighPositive { get; set; }
        public bool ExitQualityStrong { get; set; }
        public bool HoldTruthClosed { get; set; }
        public bool DelayedLossClosed { get; set; }
        public bool MultiSymbolPathResolved { get; set; }
        public string TopBlocker { get; set; }
        public string ExactBlockerBundle { get; set; }
        public string MainnetSwitchDryVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 15 — WIDE ANTI-REGRESSION WALL
    // -------------------------------------------------------------------------
    public sealed class WideAntiRegressionWallCockpit
    {
        public bool KilledStopLossPathsStillDead { get; set; }
        public bool SignalDominantExitNotWeakened { get; set; }
        public bool HoldFallbackTruthNotWeakened { get; set; }
        public bool DelayedLossDetectionNotWeakened { get; set; }
        public bool PostKillActionSurfacesNotWeakened { get; set; }
        public bool MonetizationEngineNotWeakened { get; set; }
        public bool TelegramUtilityLawHeld { get; set; }
        public bool SwitchDryLawHeld { get; set; }
        public bool NoNewArtifactFamilies { get; set; }
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public string WideAntiRegressionVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 16 — CANONICAL PRESERVATION LAW
    // -------------------------------------------------------------------------
    public sealed class CanonicalPreservationCockpit
    {
        public bool CleanRuntimeLawPreserved { get; set; }
        public bool StateSingularityPreserved { get; set; }
        public bool NoArtifactSprawl { get; set; }
        public bool NoSideChannelTruth { get; set; }
        public bool NoStaleBLockerLineage { get; set; }
        public bool NoFakeNextAction { get; set; }
        public bool NoFakeLawfulState { get; set; }
        public bool NoFakeSwitchVerdict { get; set; }
        public string PreservationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // BUNDLE CONTAINER
    // -------------------------------------------------------------------------
    public sealed class TotalIdealityBundle
    {
        public TotalIdealityBaselineCockpit Baseline { get; set; }
        public HTEDominanceCockpit HTEDominance { get; set; }
        public HoldFallbackSurgeryCockpit HoldFallbackSurgery { get; set; }
        public ExitPerfectionCockpit ExitPerfection { get; set; }
        public DelayedLossEradicationCockpit DelayedLossEradication { get; set; }
        public CloseQualityPerfectionCockpit CloseQualityPerfection { get; set; }
        public CaptureMaximizationCockpit CaptureMaximization { get; set; }
        public PolicyFloorGapClosureCockpit PolicyFloorGapClosure { get; set; }
        public CI95ReconquestEngineCockpit CI95Reconquest { get; set; }
        public MultiSymbolLiberationCockpit MultiSymbolLiberation { get; set; }
        public ExploitGradeMonetizationCockpit ExploitGradeMonetization { get; set; }
        public IdealRuntimeEradicationCockpit IdealRuntimeEradication { get; set; }
        public IdealActionSurfacesCockpit IdealActionSurfaces { get; set; }
        public DemoIdealityCourtCockpit DemoIdealityCourt { get; set; }
        public IdealMainnetSwitchDryCourtCockpit MainnetSwitchDryCourt { get; set; }
        public WideAntiRegressionWallCockpit WideAntiRegressionWall { get; set; }
        public CanonicalPreservationCockpit CanonicalPreservation { get; set; }
        public string TotalIdealityMasterVerdict { get; set; }
    }
}
