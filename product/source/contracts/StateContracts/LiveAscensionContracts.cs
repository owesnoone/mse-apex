using System;

namespace Apex.Contracts
{
    // LIVE ECONOMIC ASCENSION WAVE — 16 cockpit phases (0-15) + LiveAscensionBundle
    // Phase 0:  Live Economic Baseline Freeze
    // Phase 1:  Live Ascension Proof Engine
    // Phase 2:  Fresh Post-Ideality Cohort Analytics
    // Phase 3:  Policy-Floor Live Cross Engine
    // Phase 4:  CI95 Positive-Zone Reconquest Engine
    // Phase 5:  HTE Live Dominance Eradication Engine
    // Phase 6:  Exit / Hold / Capture Perfection Engine
    // Phase 7:  Delayed-Loss Zeroing Court
    // Phase 8:  Owner-Symbol Concentration + Multi-Symbol Monetization Court
    // Phase 9:  Exploit-Grade Runtime Monetization Engine
    // Phase 10: Live Runtime Eradication Wave
    // Phase 11: Operator / Telegram Action Surfaces Final
    // Phase 12: Demo Money-Printer Ideal Court
    // Phase 13: Mainnet Switch Dry Court (Ascension)
    // Phase 14: Wide Anti-Regression Wall
    // Phase 15: Canonical Publication / Preservation Law

    // -------------------------------------------------------------------------
    // PHASE 0 — LIVE ECONOMIC BASELINE FREEZE
    // -------------------------------------------------------------------------
    public sealed class LiveAscensionBaselineCockpit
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
        public string TopHTEOwner { get; set; }
        public string TopExitOwner { get; set; }
        public string OwnerSymbol { get; set; }
        public string BlockerBundle { get; set; }
        public string MainnetSwitchDryVerdict { get; set; }
        public string BaselineEventEmitted { get; set; }
        public string BaselineClassification { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 1 — LIVE ASCENSION PROOF ENGINE
    // -------------------------------------------------------------------------
    public sealed class LiveAscensionProofCockpit
    {
        public double PreWaveBlendedExpectancy { get; set; }
        public double PostWaveBlendedExpectancy { get; set; }
        public double ExpectancyDelta { get; set; }
        public double PreWaveCI95High { get; set; }
        public double PostWaveCI95High { get; set; }
        public double CI95HighDelta { get; set; }
        public bool IsRuntimeImproving { get; set; }
        public bool IsRuntimeStuckInThrottle { get; set; }
        public string ExactAscensionBlocker { get; set; }
        public string FastestCurveFixOwner { get; set; }
        public string AscensionProofVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 2 — FRESH POST-IDEALITY COHORT ANALYTICS
    // -------------------------------------------------------------------------
    public sealed class PostIdealityCohortCockpit
    {
        public int Cohort3Count { get; set; }
        public double Cohort3GrossExpectancy { get; set; }
        public double Cohort3NetExpectancy { get; set; }
        public double Cohort3FullyLoadedExpectancy { get; set; }
        public int Cohort5Count { get; set; }
        public double Cohort5GrossExpectancy { get; set; }
        public double Cohort5NetExpectancy { get; set; }
        public double Cohort5FullyLoadedExpectancy { get; set; }
        public int Cohort10Count { get; set; }
        public double Cohort10GrossExpectancy { get; set; }
        public double Cohort10NetExpectancy { get; set; }
        public double Cohort10FullyLoadedExpectancy { get; set; }
        public int Cohort20Count { get; set; }
        public double Cohort20GrossExpectancy { get; set; }
        public double Cohort20NetExpectancy { get; set; }
        public double Cohort20FullyLoadedExpectancy { get; set; }
        public string TopFailureOwner { get; set; }
        public string TopRecoveryOwner { get; set; }
        public double ExactDeltaVsPreviousBaseline { get; set; }
        public string PostIdealityCohortsVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 3 — POLICY-FLOOR LIVE CROSS ENGINE
    // -------------------------------------------------------------------------
    public sealed class PolicyFloorLiveCrossCockpit
    {
        public double CurrentBlendedExpectancy { get; set; }
        public double FloorTarget { get; set; }
        public double FloorGap { get; set; }
        public string LeadingGapOwner { get; set; }
        public string LeadingGapSymbol { get; set; }
        public double MinimalCleanUpliftExpectancyGain { get; set; }
        public double SafestUpliftExpectancyGain { get; set; }
        public double FastestUpliftExpectancyGain { get; set; }
        public string MinimalCleanUpliftPath { get; set; }
        public string SafestUpliftPath { get; set; }
        public string FastestUpliftPath { get; set; }
        public string LiveFloorVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 4 — CI95 POSITIVE-ZONE RECONQUEST ENGINE
    // -------------------------------------------------------------------------
    public sealed class CI95PositiveZoneCockpit
    {
        public double CurrentCI95Low { get; set; }
        public double CurrentCI95High { get; set; }
        public double GapToZeroCI95Low { get; set; }
        public double GapToZeroCI95High { get; set; }
        public string TopCI95BlockerOwner { get; set; }
        public double HTERelatedCI95Drag { get; set; }
        public double ExitRelatedCI95Drag { get; set; }
        public double HoldRelatedCI95Drag { get; set; }
        public double CostRelatedCI95Drag { get; set; }
        public int RunsNeededForCI95HighZero { get; set; }
        public int RunsNeededForCI95LowZero { get; set; }
        public string PostFixReconquestPath { get; set; }
        public string CI95LiveVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 5 — HTE LIVE DOMINANCE ERADICATION ENGINE
    // -------------------------------------------------------------------------
    public sealed class HTELiveDominanceCockpit
    {
        public double HTECloseSharePct { get; set; }
        public double HTELossSharePct { get; set; }
        public double HTEEvDrag { get; set; }
        public double HTECostDrag { get; set; }
        public double HTEDelayedLossSharePct { get; set; }
        public string PrimaryHTEOwner { get; set; }
        public string SecondaryHTEOwner { get; set; }
        public string HTEReductionBundle { get; set; }
        public string HTEReplacementBundle { get; set; }
        public string HTEContextRestrictionBundle { get; set; }
        public string HTEInvalidationReplacementBundle { get; set; }
        public string HTELiveVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 6 — EXIT / HOLD / CAPTURE PERFECTION ENGINE
    // -------------------------------------------------------------------------
    public sealed class ExitHoldCapturePerfectionCockpit
    {
        public double CloseExactRate { get; set; }
        public double CloseTooEarlyRate { get; set; }
        public double CloseTooLateRate { get; set; }
        public double CloseWrongReasonRate { get; set; }
        public double AvgCaptureRatioPct { get; set; }
        public double TotalMissedProfitUsdt { get; set; }
        public double DelayedLossRate { get; set; }
        public string TopCaptureFailureOwner { get; set; }
        public string BetterExitAlternative { get; set; }
        public string BetterHoldAlternative { get; set; }
        public string ExactFixBundleBySymbol { get; set; }
        public string ExactFixBundleByEdge { get; set; }
        public string RealizationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 7 — DELAYED-LOSS ZEROING COURT
    // -------------------------------------------------------------------------
    public sealed class DelayedLossZeroingCockpit
    {
        public int DelayedLossCount { get; set; }
        public double DelayedLossSharePct { get; set; }
        public double DelayedLossTotalUsdt { get; set; }
        public string PrimaryDelayedLossOwner { get; set; }
        public string SecondaryDelayedLossOwner { get; set; }
        public double AvgExtraHoldTimeScore { get; set; }
        public double AvgAdditionalLossOnLosers { get; set; }
        public double NetEvEffectOfDelay { get; set; }
        public string ExactZeroingPath { get; set; }
        public string DelayedLossClassification { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 8 — OWNER-SYMBOL CONCENTRATION + MULTI-SYMBOL MONETIZATION COURT
    // -------------------------------------------------------------------------
    public sealed class MultiSymbolMonetizationCourtCockpit
    {
        public string OwnerSymbol { get; set; }
        public double DominanceRatioPct { get; set; }
        public bool IsConcentrationLawful { get; set; }
        public bool IsConcentrationHarmful { get; set; }
        public int DormantSymbolCount { get; set; }
        public int ActivatableSymbolCount { get; set; }
        public string TopDormantSymbol { get; set; }
        public string TopDormantSymbolBlocker { get; set; }
        public string TopDormantSymbolActivationCondition { get; set; }
        public string MultiSymbolMonetizationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 9 — EXPLOIT-GRADE RUNTIME MONETIZATION ENGINE
    // -------------------------------------------------------------------------
    public sealed class ExploitGradeRuntimeMonetizationCockpit
    {
        public string CurrentMonetizationMode { get; set; }
        public string TopMonetizationBlocker { get; set; }
        public string TopMonetizationDestroyer { get; set; }
        public string TopMonetizationImprover { get; set; }
        public string PathThrottleToNearExploit { get; set; }
        public string PathNearExploitToFloorCrossed { get; set; }
        public string PathFloorCrossedToStrong { get; set; }
        public string PathStrongToExploitGrade { get; set; }
        public string TopKillNowOwner { get; set; }
        public string TopSuppressNowOwner { get; set; }
        public string TopScaleNowOwner { get; set; }
        public string ExploitMonetizationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 10 — LIVE RUNTIME ERADICATION WAVE
    // -------------------------------------------------------------------------
    public sealed class LiveRuntimeEradicationWaveCockpit
    {
        public string KillNowOwners { get; set; }
        public string SuppressHardOwners { get; set; }
        public string RestrictByContextOwners { get; set; }
        public string ReplaceBySuperiourLogicOwners { get; set; }
        public string ProvenNotMaterialOwners { get; set; }
        public bool HTEDragActionActive { get; set; }
        public bool DelayedLossActionActive { get; set; }
        public bool ExitDestroyerActionActive { get; set; }
        public bool CostStackActionActive { get; set; }
        public bool DormantSymbolActionActive { get; set; }
        public string LiveEradicationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 11 — OPERATOR / TELEGRAM ACTION SURFACES FINAL
    // -------------------------------------------------------------------------
    public sealed class FinalActionSurfacesCockpit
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
        public string FinalActionSurfacesVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 12 — DEMO MONEY-PRINTER IDEAL COURT
    // -------------------------------------------------------------------------
    public sealed class DemoMoneyPrinterIdealCockpit
    {
        public bool BlockerOwnersVisible { get; set; }
        public bool BlockerOwnersMateriallyReduced { get; set; }
        public bool HTEDominanceMateriallyReduced { get; set; }
        public bool PolicyFloorCrossPathExact { get; set; }
        public bool CI95BlockersFullyActionable { get; set; }
        public bool MonetizationBlockersFullyActionable { get; set; }
        public string DemoBlocker { get; set; }
        public string DemoNextAction { get; set; }
        public string DemoMoneyPrinterVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 13 — MAINNET SWITCH DRY COURT (ASCENSION)
    // -------------------------------------------------------------------------
    public sealed class AscensionMainnetSwitchDryCockpit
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
        public string AscensionMainnetSwitchDryVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 14 — WIDE ANTI-REGRESSION WALL
    // -------------------------------------------------------------------------
    public sealed class AscensionAntiRegressionWallCockpit
    {
        public bool KilledStopLossPathsStillDead { get; set; }
        public bool SignalDominantExitNotWeakened { get; set; }
        public bool HoldFallbackTruthNotWeakened { get; set; }
        public bool DelayedLossDetectionNotWeakened { get; set; }
        public bool ExploitMonetizationEngineNotWeakened { get; set; }
        public bool TelegramUtilityLawCompliant { get; set; }
        public bool SwitchDryLawHeld { get; set; }
        public bool NoNewArtifactFamilies { get; set; }
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public string AscensionAntiRegressionVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // PHASE 15 — CANONICAL PUBLICATION / PRESERVATION LAW
    // -------------------------------------------------------------------------
    public sealed class AscensionCanonicalPreservationCockpit
    {
        public bool CleanRuntimeLawPreserved { get; set; }
        public bool StateSingularityPreserved { get; set; }
        public bool NoArtifactSprawl { get; set; }
        public bool NoSideChannelTruth { get; set; }
        public bool NoStaleBlockerLineage { get; set; }
        public bool NoFakeNextAction { get; set; }
        public bool NoFakeLawfulState { get; set; }
        public bool NoFakeSwitchVerdict { get; set; }
        public string AscensionPreservationVerdict { get; set; }
    }

    // -------------------------------------------------------------------------
    // LIVE ASCENSION BUNDLE — container for all 16 phases (0-15)
    // -------------------------------------------------------------------------
    public sealed class LiveAscensionBundle
    {
        public LiveAscensionBaselineCockpit Baseline { get; set; }
        public LiveAscensionProofCockpit AscensionProof { get; set; }
        public PostIdealityCohortCockpit PostIdealityCohorts { get; set; }
        public PolicyFloorLiveCrossCockpit PolicyFloorLiveCross { get; set; }
        public CI95PositiveZoneCockpit CI95PositiveZone { get; set; }
        public HTELiveDominanceCockpit HTELiveDominance { get; set; }
        public ExitHoldCapturePerfectionCockpit ExitHoldCapturePerfection { get; set; }
        public DelayedLossZeroingCockpit DelayedLossZeroing { get; set; }
        public MultiSymbolMonetizationCourtCockpit MultiSymbolMonetization { get; set; }
        public ExploitGradeRuntimeMonetizationCockpit ExploitGradeRuntimeMonetization { get; set; }
        public LiveRuntimeEradicationWaveCockpit LiveRuntimeEradication { get; set; }
        public FinalActionSurfacesCockpit FinalActionSurfaces { get; set; }
        public DemoMoneyPrinterIdealCockpit DemoMoneyPrinterIdeal { get; set; }
        public AscensionMainnetSwitchDryCockpit AscensionMainnetSwitchDry { get; set; }
        public AscensionAntiRegressionWallCockpit AscensionAntiRegressionWall { get; set; }
        public AscensionCanonicalPreservationCockpit AscensionCanonicalPreservation { get; set; }
        public string LiveAscensionMasterVerdict { get; set; }
    }
}
