using System;

namespace Apex.Contracts
{
    // ABSOLUTE TOTAL RUNTIME TRUTH / CLEAN REPO / FRESH ANALYTICS / ZERO-NOISE TELEGRAM / EXPECTATION PRECISION WAVE
    // 20 cockpit phases (Phases 0-19)

    // PHASE 0 — RUNTIME-TRUTH BASELINE FREEZE
    public sealed class TRTBaselineCockpit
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
        public string TopExpectationGapOwner { get; set; }
        public string TopHTEOwner { get; set; }
        public string TopExitOwner { get; set; }
        public string OwnerSymbol { get; set; }
        public string BlockerBundle { get; set; }
        public string MainnetSwitchDryVerdict { get; set; }
        public string BaselineEventEmitted { get; set; }
        public string BaselineClassification { get; set; }
    }

    // PHASE 1 — CLEAN-REPO ENFORCEMENT LAYER
    public sealed class TRTCleanRepoCockpit
    {
        public bool NoDirtyTrackedFilesPreRelease { get; set; }
        public bool NoDirtyTrackedFilesPostRelease { get; set; }
        public bool NoUntrackedJunkUnderSource { get; set; }
        public bool NoStaleTempOrScratchFiles { get; set; }
        public bool NoDuplicateGeneratedContracts { get; set; }
        public bool NoOrphanedCompositionRefs { get; set; }
        public bool ReleaseBuildDoesNotMutateSource { get; set; }
        public bool RepoRootCleanlinessPublished { get; set; }
        public string ExactDirtyOwner { get; set; }
        public string CleanRepoVerdict { get; set; }
    }

    // PHASE 2 — ANALYTICS FRESHNESS ENFORCEMENT LAYER
    public sealed class TRTAnalyticsFreshnessCockpit
    {
        public DateTime SourceGeneratedUtc { get; set; }
        public DateTime SurfaceGeneratedUtc { get; set; }
        public double FreshnessAgeSec { get; set; }
        public double FreshnessSlaSec { get; set; }
        public bool IsFresh { get; set; }
        public string FreshnessPrimaryOwner { get; set; }
        public string FreshnessSecondaryOwner { get; set; }
        public string ExactStalePath { get; set; }
        public string OverviewFreshness { get; set; }
        public string EVRFreshness { get; set; }
        public string EconomicsFreshness { get; set; }
        public string QueueFreshness { get; set; }
        public string DiscoveryFreshness { get; set; }
        public string BalanceFreshness { get; set; }
        public string TelegramInputFreshness { get; set; }
        public string FreshnessVerdict { get; set; }
    }

    // PHASE 3 — EXPECTATION PRECISION ENGINE
    public sealed class TRTExpectationPrecisionCockpit
    {
        public double ExpectedMoveBias { get; set; }
        public double ExpectedHoldBias { get; set; }
        public double ExpectedExitBias { get; set; }
        public double ExpectedCaptureBias { get; set; }
        public double ExpectedCostBias { get; set; }
        public double ExpectedContextBias { get; set; }
        public double ExpectedRegimeBias { get; set; }
        public double ExpectedSizingBias { get; set; }
        public double ExpectedAllocatorBias { get; set; }
        public double ExpectedFailureModeBias { get; set; }
        public string CalibratedExpectationFields { get; set; }
        public double CalibrationDelta { get; set; }
        public double EVGainIfCalibrated { get; set; }
        public double CI95GainIfCalibrated { get; set; }
        public string ExpectationPrecisionVerdict { get; set; }
    }

    // PHASE 4 — INVALIDATION-FIRST RUNTIME COURT
    public sealed class TRTInvalidationCourtCockpit
    {
        public double GenericTimeoutExpectancy { get; set; }
        public double InvalidationFirstExpectancy { get; set; }
        public double SignalFirstExpectancy { get; set; }
        public double HybridExpectancy { get; set; }
        public double NoTimeoutPremiumExpectancy { get; set; }
        public double SymbolSpecificExpectancy { get; set; }
        public double EdgeSpecificExpectancy { get; set; }
        public double RegimeSpecificExpectancy { get; set; }
        public double PortfolioAwareExpectancy { get; set; }
        public string BestPolicy { get; set; }
        public double BestPolicyCaptureRatio { get; set; }
        public double BestPolicyCloseExactRate { get; set; }
        public double BestPolicyCI95Contribution { get; set; }
        public string OwnersCreated { get; set; }
        public string OwnersRemoved { get; set; }
        public string InvalidationCourtVerdict { get; set; }
    }

    // PHASE 5 — HTE WEAK-CONTEXT KILL COURT
    public sealed class TRTHTEWeakContextCockpit
    {
        public int WeakSignalCount { get; set; }
        public double WeakSignalExpectancy { get; set; }
        public int RangingRegimeCount { get; set; }
        public double RangingRegimeExpectancy { get; set; }
        public int OffPeakSessionCount { get; set; }
        public double OffPeakSessionExpectancy { get; set; }
        public int LowLiquidityCount { get; set; }
        public double LowLiquidityExpectancy { get; set; }
        public int LowMoveToCostCount { get; set; }
        public double LowMoveToCostExpectancy { get; set; }
        public int LowConfidenceCount { get; set; }
        public double LowConfidenceExpectancy { get; set; }
        public int EdgeFragileCount { get; set; }
        public int AllocatorFragileCount { get; set; }
        public string ExactKillBundle { get; set; }
        public string ExactSuppressBundle { get; set; }
        public string ExactRestrictBundle { get; set; }
        public string ExactReplaceBundle { get; set; }
        public string ExactRuntimePath { get; set; }
        public string HTEWeakContextVerdict { get; set; }
    }

    // PHASE 6 — EXIT / HOLD / CAPTURE PERFECTION ENGINE
    public sealed class TRTRealizationPerfectionCockpit
    {
        public double CloseExactRate { get; set; }
        public double CloseTooEarlyRate { get; set; }
        public double CloseTooLateRate { get; set; }
        public double CloseWrongReasonRate { get; set; }
        public double AvailableMove { get; set; }
        public double RealizedMove { get; set; }
        public double CaptureRatio { get; set; }
        public double MissedCapture { get; set; }
        public double MissedProfit { get; set; }
        public double DelayedLossRate { get; set; }
        public double HTEShare { get; set; }
        public double InvalidationQuality { get; set; }
        public double FallbackQuality { get; set; }
        public string TopHoldOwner { get; set; }
        public string TopExitOwner { get; set; }
        public string TopCaptureOwner { get; set; }
        public string ExactBestReplacementPath { get; set; }
        public string RealizationVerdict { get; set; }
    }

    // PHASE 7 — TELEGRAM ALLOWED-MESSAGE POLICY LAYER
    public sealed class TRTTelegramPolicyCockpit
    {
        public string AllowedFamilies { get; set; }
        public string DeniedFamilies { get; set; }
        public bool SystemStartupAllowed { get; set; }
        public bool TradeOpenAllowed { get; set; }
        public bool TradeCloseAllowed { get; set; }
        public bool StatusDenied { get; set; }
        public bool AnalyticsDenied { get; set; }
        public bool BlockerDenied { get; set; }
        public bool IncidentDenied { get; set; }
        public bool PortfolioDenied { get; set; }
        public bool SummaryDenied { get; set; }
        public bool HelpDenied { get; set; }
        public bool AnomalyDenied { get; set; }
        public bool NextActionDenied { get; set; }
        public bool LossOwnerDenied { get; set; }
        public bool MoneyLeakDenied { get; set; }
        public bool MissedProfitDenied { get; set; }
        public bool WhatToStrengthenDenied { get; set; }
        public bool ApexStatusDenied { get; set; }
        public bool UncategorizedDenied { get; set; }
        public string TelegramPolicyVerdict { get; set; }
    }

    // PHASE 8 — TELEGRAM PAYLOAD TRUTH LAYER
    public sealed class TRTTelegramPayloadTruthCockpit
    {
        public int StartupFieldMismatchCount { get; set; }
        public int TradeOpenFieldMismatchCount { get; set; }
        public int TradeCloseFieldMismatchCount { get; set; }
        public int PayloadStaleFieldCount { get; set; }
        public int PayloadMissingFieldCount { get; set; }
        public int PayloadContradictoryFieldCount { get; set; }
        public bool StartupMachineStateExact { get; set; }
        public bool StartupTimestampExact { get; set; }
        public bool StartupRuntimeModeExact { get; set; }
        public bool TradeOpenSymbolExact { get; set; }
        public bool TradeOpenSideExact { get; set; }
        public bool TradeOpenQtyExact { get; set; }
        public bool TradeOpenNotionalExact { get; set; }
        public bool TradeOpenEntryPriceExact { get; set; }
        public bool TradeOpenTimestampExact { get; set; }
        public bool TradeOpenReasonExact { get; set; }
        public bool TradeCloseSymbolExact { get; set; }
        public bool TradeCloseSideExact { get; set; }
        public bool TradeCloseQtyExact { get; set; }
        public bool TradeCloseExitPriceExact { get; set; }
        public bool TradeCloseRealizedPnlExact { get; set; }
        public bool TradeCloseFullyLoadedPnlExact { get; set; }
        public bool TradeCloseHoldDurationExact { get; set; }
        public bool TradeCloseCloseReasonExact { get; set; }
        public bool TradeCloseTimestampExact { get; set; }
        public bool TradeIdLinkageExact { get; set; }
        public string ExactPayloadOwnerIfFail { get; set; }
        public string PayloadTruthVerdict { get; set; }
    }

    // PHASE 9 — TELEGRAM STARTUP / OPEN / CLOSE COMPOSER LAYER
    public sealed class TRTTelegramComposerCockpit
    {
        public string SystemStartupTemplate { get; set; }
        public string TradeOpenTemplate { get; set; }
        public string TradeCloseTemplate { get; set; }
        public bool TemplatesCompact { get; set; }
        public bool TemplatesDeterministic { get; set; }
        public bool TemplatesCausal { get; set; }
        public bool NoExtraCommentary { get; set; }
        public bool SingleSourceOfTruth { get; set; }
        public bool IdempotentDuplicateSuppression { get; set; }
        public bool FormatStabilityUnderRetries { get; set; }
        public string ComposerVerdict { get; set; }
    }

    // PHASE 10 — NO-EXTRA-MESSAGE ENFORCEMENT LAYER
    public sealed class TRTTelegramZeroNoiseCockpit
    {
        public bool ForbiddenFamiliesBlocked { get; set; }
        public bool UncategorizedEmitPathBlocked { get; set; }
        public bool FallbackStatusMessageBlocked { get; set; }
        public bool DebugTextBlocked { get; set; }
        public bool DuplicateStatusChatterBlocked { get; set; }
        public bool AnalyticsSpilloverBlocked { get; set; }
        public bool ExceptionTextBlocked { get; set; }
        public int TotalMessagesEmitted { get; set; }
        public int AllowedFamilyMessagesCount { get; set; }
        public int DisallowedFamilyMessagesCount { get; set; }
        public string ZeroNoiseVerdict { get; set; }
    }

    // PHASE 11 — FLOOR-CROSS RUNTIME ENGINE
    public sealed class TRTFloorCrossCockpit
    {
        public double CurrentBlendedExpectancy { get; set; }
        public double FloorTarget { get; set; }
        public double FloorGap { get; set; }
        public string GapByOwner { get; set; }
        public string GapBySymbol { get; set; }
        public string GapByEdge { get; set; }
        public string GapByFamily { get; set; }
        public string GapByRegime { get; set; }
        public string MinimalCleanUpliftBundle { get; set; }
        public string SafestUpliftBundle { get; set; }
        public string FastestUpliftBundle { get; set; }
        public string NoBreadthUpliftBundle { get; set; }
        public string HTEOnlyUpliftBundle { get; set; }
        public string InvalidationFirstUpliftBundle { get; set; }
        public string FloorRuntimeVerdict { get; set; }
    }

    // PHASE 12 — CI95 RUNTIME RECONQUEST ENGINE
    public sealed class TRTCI95ReconquestCockpit
    {
        public double CurrentCI95Low { get; set; }
        public double CurrentCI95High { get; set; }
        public double GapToZeroLow { get; set; }
        public double GapToZeroHigh { get; set; }
        public string ExactBlockerBundleLow { get; set; }
        public string ExactBlockerBundleHigh { get; set; }
        public double HTERelatedDrag { get; set; }
        public double HoldRelatedDrag { get; set; }
        public double ExitRelatedDrag { get; set; }
        public double CostRelatedDrag { get; set; }
        public double ConcentrationRelatedDrag { get; set; }
        public string ExactPostFixPath { get; set; }
        public int EstimatedRunsNeededUnderBestBundle { get; set; }
        public string CI95RuntimeVerdict { get; set; }
    }

    // PHASE 13 — RUNTIME DECISION COMMANDER
    public sealed class TRTRuntimeCommanderCockpit
    {
        public string BestTradeNow { get; set; }
        public string BestNoTradeNow { get; set; }
        public string BestSymbolNow { get; set; }
        public string BestEdgeNow { get; set; }
        public string BestSizeNow { get; set; }
        public string BestHoldRuleNow { get; set; }
        public string BestExitRuleNow { get; set; }
        public string BestFallbackRuleNow { get; set; }
        public string BestAllocatorSetNow { get; set; }
        public string BestSuppressNowOwner { get; set; }
        public string BestKillNowOwner { get; set; }
        public string BestScaleNowOwner { get; set; }
        public double TopRankedEVGain { get; set; }
        public double TopRankedCI95Gain { get; set; }
        public double TopRankedCostGain { get; set; }
        public double TopRankedFloorGapReduction { get; set; }
        public double TopRankedConfidence { get; set; }
        public string RuntimeCommanderVerdict { get; set; }
    }

    // PHASE 14 — RUNTIME ERADICATION WAVE
    public sealed class TRTRuntimeEradicationCockpit
    {
        public string ExpectationBlindOwnersKilled { get; set; }
        public string HTEOwnersKilled { get; set; }
        public string WeakContextOwnersKilled { get; set; }
        public string HoldDestroyersKilled { get; set; }
        public string ExitDestroyersKilled { get; set; }
        public string CaptureDestroyersKilled { get; set; }
        public string StaleAnalyticsOwnersKilled { get; set; }
        public string TelegramNoiseOwnersKilled { get; set; }
        public string TelegramPayloadMismatchOwnersKilled { get; set; }
        public string AllocatorBlindOwnersKilled { get; set; }
        public string CostStackDestroyersKilled { get; set; }
        public string CI95DestroyersKilled { get; set; }
        public string FloorDestroyersKilled { get; set; }
        public int TotalKillCount { get; set; }
        public int TotalSuppressCount { get; set; }
        public int TotalRestrictCount { get; set; }
        public int TotalReplaceCount { get; set; }
        public int TotalProvenNotMaterialCount { get; set; }
        public string EradicationVerdict { get; set; }
    }

    // PHASE 15 — DEMO MONEY-PRINTER IDEAL RUNTIME COURT
    public sealed class TRTDemoIdealCourtCockpit
    {
        public bool CleanRepoReal { get; set; }
        public bool AnalyticsFreshnessReal { get; set; }
        public bool ExpectationPrecisionReal { get; set; }
        public bool InvalidationFirstReal { get; set; }
        public bool HTEWeakContextControlled { get; set; }
        public bool RealizationQualityReal { get; set; }
        public bool TelegramPolicyExact { get; set; }
        public bool TelegramPayloadTruthExact { get; set; }
        public bool ZeroNoiseEnforcementExact { get; set; }
        public bool FloorCrossPathExact { get; set; }
        public bool CI95PathExact { get; set; }
        public bool RuntimeBlindSpotsNotHarmful { get; set; }
        public bool MonetizationBlockersFullyVisible { get; set; }
        public string DemoBlocker { get; set; }
        public string DemoNextAction { get; set; }
        public string DemoVerdict { get; set; }
    }

    // PHASE 16 — MAINNET SWITCH DRY COURT
    public sealed class TRTMainnetSwitchDryCockpit
    {
        public bool CleanRepoGuaranteed { get; set; }
        public bool AnalyticsFreshnessGuaranteed { get; set; }
        public bool ExpectationCalibratedEnough { get; set; }
        public bool PolicyFloorCrossed { get; set; }
        public bool CI95Positive { get; set; }
        public bool HTEClosed { get; set; }
        public bool TelegramPolicyExact { get; set; }
        public bool TelegramPayloadExact { get; set; }
        public string TopBlocker { get; set; }
        public string ExactBlockerBundle { get; set; }
        public string MainnetSwitchDryVerdict { get; set; }
    }

    // PHASE 17 — WIDE ANTI-REGRESSION WALL
    public sealed class TRTAntiRegressionWallCockpit
    {
        public bool NoNewRuntimeArtifactFamilies { get; set; }
        public bool NoHiddenThresholds { get; set; }
        public bool NoStaleCompactSurfaces { get; set; }
        public bool NoStaleDeepSurfaces { get; set; }
        public bool NoSilentWeakeningEVRFields { get; set; }
        public bool NoSilentWeakeningExpectationPrecision { get; set; }
        public bool NoSilentWeakeningTelegramPolicy { get; set; }
        public bool NoSilentWeakeningTelegramPayloadTruth { get; set; }
        public bool NoSilentWeakeningZeroNoise { get; set; }
        public bool NoSilentWeakeningSwitchDryLaw { get; set; }
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public string WallVerdict { get; set; }
    }

    // PHASE 18 — CANONICAL PUBLICATION / PRESERVATION LAW
    public sealed class TRTPreservationCockpit
    {
        public bool CleanRuntimeLawPreserved { get; set; }
        public bool StateReportConvergencePreserved { get; set; }
        public bool NoArtifactSprawl { get; set; }
        public bool NoSideChannelTruth { get; set; }
        public bool NoStaleBlockerLineage { get; set; }
        public bool NoFakeNextAction { get; set; }
        public bool NoFakeLawfulState { get; set; }
        public bool NoFakeSwitchVerdict { get; set; }
        public string PreservationVerdict { get; set; }
    }

    // PHASE 19 — FINAL VALIDATION GATE
    public sealed class TRTFinalValidationGateCockpit
    {
        public int ValidationPassed { get; set; }
        public int ValidationTotal { get; set; }
        public bool AllBaselineTestsPass { get; set; }
        public bool AllCleanRepoTestsPass { get; set; }
        public bool AllAnalyticsFreshnessTestsPass { get; set; }
        public bool AllExpectationPrecisionTestsPass { get; set; }
        public bool AllInvalidationCourtTestsPass { get; set; }
        public bool AllHTEWeakContextTestsPass { get; set; }
        public bool AllRealizationTestsPass { get; set; }
        public bool AllTelegramPolicyTestsPass { get; set; }
        public bool AllTelegramPayloadTruthTestsPass { get; set; }
        public bool AllTelegramComposerTestsPass { get; set; }
        public bool AllTelegramZeroNoiseTestsPass { get; set; }
        public bool AllFloorCrossTestsPass { get; set; }
        public bool AllCI95ReconquestTestsPass { get; set; }
        public bool AllRuntimeCommanderTestsPass { get; set; }
        public bool AllRuntimeEradicationTestsPass { get; set; }
        public bool AllDemoIdealTestsPass { get; set; }
        public bool AllMainnetSwitchDryTestsPass { get; set; }
        public bool AllAntiRegressionTestsPass { get; set; }
        public bool AllPreservationTestsPass { get; set; }
        public string FinalValidationVerdict { get; set; }
    }

    // MASTER BUNDLE
    public sealed class TotalRuntimeTruthBundle
    {
        public TRTBaselineCockpit Baseline { get; set; }
        public TRTCleanRepoCockpit CleanRepo { get; set; }
        public TRTAnalyticsFreshnessCockpit AnalyticsFreshness { get; set; }
        public TRTExpectationPrecisionCockpit ExpectationPrecision { get; set; }
        public TRTInvalidationCourtCockpit InvalidationCourt { get; set; }
        public TRTHTEWeakContextCockpit HTEWeakContext { get; set; }
        public TRTRealizationPerfectionCockpit RealizationPerfection { get; set; }
        public TRTTelegramPolicyCockpit TelegramPolicy { get; set; }
        public TRTTelegramPayloadTruthCockpit TelegramPayloadTruth { get; set; }
        public TRTTelegramComposerCockpit TelegramComposer { get; set; }
        public TRTTelegramZeroNoiseCockpit TelegramZeroNoise { get; set; }
        public TRTFloorCrossCockpit FloorCross { get; set; }
        public TRTCI95ReconquestCockpit CI95Reconquest { get; set; }
        public TRTRuntimeCommanderCockpit RuntimeCommander { get; set; }
        public TRTRuntimeEradicationCockpit RuntimeEradication { get; set; }
        public TRTDemoIdealCourtCockpit DemoIdealCourt { get; set; }
        public TRTMainnetSwitchDryCockpit MainnetSwitchDry { get; set; }
        public TRTAntiRegressionWallCockpit AntiRegressionWall { get; set; }
        public TRTPreservationCockpit Preservation { get; set; }
        public TRTFinalValidationGateCockpit FinalValidationGate { get; set; }
        public string TotalRuntimeTruthMasterVerdict { get; set; }
    }
}
