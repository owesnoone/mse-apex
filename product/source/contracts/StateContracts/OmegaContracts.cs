using System.Collections.Generic;

namespace Apex.Contracts
{
    // ==========================================================================
    // OMEGA WAVE CONTRACTS
    // Policy-Floor-Cross / Exit-Surgery / Hold-Blind-Eradication
    // Analytics-to-Action / Runtime Eradication / Mainnet Dry Court
    // ==========================================================================

    // --- Phase 1: Monetization Blocker Court ---
    public sealed class MonetizationBlockerCourt
    {
        public List<MonetizationBlocker> Blockers { get; set; }
        public double TotalEVDamage { get; set; }
        public string PrimaryBlocker { get; set; }
        public string CourtVerdict { get; set; }

        public MonetizationBlockerCourt()
        {
            Blockers = new List<MonetizationBlocker>();
        }
    }

    public sealed class MonetizationBlocker
    {
        public string Name { get; set; }
        public double EVDamage { get; set; }
        public double CostDamage { get; set; }
        public int Recurrence { get; set; }
        public string ExactSource { get; set; }
        public string ExactFixPath { get; set; }
        public string Urgency { get; set; }
    }

    // --- Phase 2: Policy Floor Gap Decomposition ---
    public sealed class PolicyFloorGapDecomposition
    {
        public double TotalGap { get; set; }
        public List<PolicyFloorGapComponent> Components { get; set; }
        public string LeadingComponent { get; set; }
        public string DecompVerdict { get; set; }

        public PolicyFloorGapDecomposition()
        {
            Components = new List<PolicyFloorGapComponent>();
        }
    }

    public sealed class PolicyFloorGapComponent
    {
        public string Name { get; set; }
        public double GapContribution { get; set; }
        public double EVGainIfFixed { get; set; }
        public double CI95GainIfFixed { get; set; }
        public string ExactOwner { get; set; }
        public string ExactClosurePath { get; set; }
    }

    // --- Phase 3: Exit Surgery Cockpit ---
    public sealed class ExitSurgeryCockpit
    {
        public List<ExitOwnerRecord> ExitOwners { get; set; }
        public double TotalExitEVDamage { get; set; }
        public double CloseExactRate { get; set; }
        public double CloseTooEarlyRate { get; set; }
        public double CloseTooLateRate { get; set; }
        public double CloseWrongReasonRate { get; set; }
        public string TopKillTarget { get; set; }
        public string ExitSurgeryVerdict { get; set; }

        public ExitSurgeryCockpit()
        {
            ExitOwners = new List<ExitOwnerRecord>();
        }
    }

    public sealed class ExitOwnerRecord
    {
        public string ExitClass { get; set; }
        public int Count { get; set; }
        public double Rate { get; set; }
        public double EVDamage { get; set; }
        public double MissedProfit { get; set; }
        public double AvoidedLoss { get; set; }
        public double CloseExactRateDamage { get; set; }
        public string ExactFixPath { get; set; }
    }

    // --- Phase 4: Hold Surgery Cockpit ---
    public sealed class HoldSurgeryCockpit
    {
        public List<HoldOwnerRecord> HoldOwners { get; set; }
        public double TotalHoldEVDamage { get; set; }
        public int HoldBlindCount { get; set; }
        public double HoldBlindRate { get; set; }
        public double AvgExpectedMovePct { get; set; }
        public double AvgActualMovePct { get; set; }
        public string HoldSurgeryVerdict { get; set; }

        public HoldSurgeryCockpit()
        {
            HoldOwners = new List<HoldOwnerRecord>();
        }
    }

    public sealed class HoldOwnerRecord
    {
        public string HoldClass { get; set; }
        public int Count { get; set; }
        public double Rate { get; set; }
        public double EVDamage { get; set; }
        public double CI95Damage { get; set; }
        public double MissedProfit { get; set; }
        public string ExactFixPath { get; set; }
    }

    // --- Phase 5: Close Exactness Cockpit ---
    public sealed class CloseExactnessCockpit
    {
        public int TotalQualifiedTrades { get; set; }
        public double CloseExactRate { get; set; }
        public double CloseTooEarlyRate { get; set; }
        public double CloseTooLateRate { get; set; }
        public double CloseWrongReasonRate { get; set; }
        public Dictionary<string, CloseQualityStats> ByCloseReason { get; set; }
        public string TopDestroyerOwner { get; set; }
        public string TopImproverAction { get; set; }
        public string CloseExactnessVerdict { get; set; }

        public CloseExactnessCockpit()
        {
            ByCloseReason = new Dictionary<string, CloseQualityStats>();
        }
    }

    public sealed class CloseQualityStats
    {
        public int Count { get; set; }
        public int CloseExactCount { get; set; }
        public double CloseExactRate { get; set; }
        public double AvgPnl { get; set; }
        public double TotalPnl { get; set; }
    }

    // --- Phase 6: Capture Engine Cockpit ---
    public sealed class CaptureEngineCockpit
    {
        public int TotalTrades { get; set; }
        public int QualifiedTrades { get; set; }
        public double AvgExpectedMovePct { get; set; }
        public double AvgActualMovePct { get; set; }
        public double AvgCaptureRatioPct { get; set; }
        public double TotalMissedProfitUsdt { get; set; }
        public string TopCaptureFailureOwner { get; set; }
        public string TopCaptureFixPath { get; set; }
        public Dictionary<string, CaptureStats> ByCloseDecision { get; set; }
        public string CaptureVerdict { get; set; }

        public CaptureEngineCockpit()
        {
            ByCloseDecision = new Dictionary<string, CaptureStats>();
        }
    }

    public sealed class CaptureStats
    {
        public int Count { get; set; }
        public double AvgPnl { get; set; }
        public double AvgActualMovePct { get; set; }
        public double AvgExpectedMovePct { get; set; }
        public double AvgCaptureRatioPct { get; set; }
        public string TopImprovementAction { get; set; }
    }

    // --- Phase 7: Owner Symbol Court ---
    public sealed class OwnerSymbolCourtCockpit
    {
        public string OwnerSymbol { get; set; }
        public int OwnerTradeCount { get; set; }
        public double OwnerTotalPnl { get; set; }
        public double OwnerAvgPnl { get; set; }
        public string ConcentrationRisk { get; set; }
        public double DiversificationGainUsdt { get; set; }
        public List<string> AlternateCandidates { get; set; }
        public bool IsConcentrationCorrect { get; set; }
        public string ExactActivationBlockers { get; set; }
        public string CourtVerdict { get; set; }

        public OwnerSymbolCourtCockpit()
        {
            AlternateCandidates = new List<string>();
        }
    }

    // --- Phase 8: Policy Floor Ranking Cockpit ---
    public sealed class PolicyFloorRankingCockpit
    {
        public List<PolicyContributor> TopCloseReasonsByGain { get; set; }
        public List<PolicyContributor> TopKillNow { get; set; }
        public List<PolicyContributor> TopSuppressNow { get; set; }
        public string RankingVerdict { get; set; }

        public PolicyFloorRankingCockpit()
        {
            TopCloseReasonsByGain = new List<PolicyContributor>();
            TopKillNow = new List<PolicyContributor>();
            TopSuppressNow = new List<PolicyContributor>();
        }
    }

    public sealed class PolicyContributor
    {
        public string Name { get; set; }
        public double CurrentContribution { get; set; }
        public double ProjectedContribution { get; set; }
        public double EVGain { get; set; }
        public double CI95Gain { get; set; }
        public string ExactFixPath { get; set; }
    }

    // --- Phase 9: Cost Surgery Cockpit ---
    public sealed class CostSurgeryCockpit
    {
        public double TotalCostUsdt { get; set; }
        public double CostPerTrade { get; set; }
        public double FeeEstimateUsdt { get; set; }
        public double SpreadEstimateUsdt { get; set; }
        public int CostKilledCount { get; set; }
        public double CostKilledRate { get; set; }
        public double BadExitCostAmplification { get; set; }
        public List<string> TopCostDestroyers { get; set; }
        public double EVGainIfBNBEnabled { get; set; }
        public double PolicyFloorGapReductionIfBNBEnabled { get; set; }
        // NO_BNB_DEMO_LAW: BNB fee optimization is excluded from demo/testnet.
        public string DemoBnbPolicy { get; set; }         // Always "DISABLED" in demo/testnet
        public string MainnetBnbFeatureFlag { get; set; } // Default "OFF" — optional post-earned mainnet optimization
        public string CostSurgeryVerdict { get; set; }

        public CostSurgeryCockpit()
        {
            TopCostDestroyers = new List<string>();
        }
    }

    // --- Phase 10: Exploit Grade Uplift Engine ---
    public sealed class ExploitGradeUpliftCockpit
    {
        public double CurrentExpectancy { get; set; }
        public double RequiredUplift { get; set; }
        public List<UpliftAction> MinimalCleanBundle { get; set; }
        public List<UpliftAction> AggressiveBundle { get; set; }
        public List<UpliftAction> SafestBundle { get; set; }
        public double TotalUpliftAvailable { get; set; }
        public string UpliftEngineVerdict { get; set; }

        public ExploitGradeUpliftCockpit()
        {
            MinimalCleanBundle = new List<UpliftAction>();
            AggressiveBundle = new List<UpliftAction>();
            SafestBundle = new List<UpliftAction>();
        }
    }

    public sealed class UpliftAction
    {
        public string ActionName { get; set; }
        public double ExpectancyGain { get; set; }
        public double CI95Gain { get; set; }
        public string ImpactClass { get; set; }
        public string ExactFixPath { get; set; }
    }

    // --- Phase 11: What Matters Now Omega ---
    public sealed class WhatMattersNowOmegaCockpit
    {
        public List<OmegaFix> TopFixesByMonetizationGain { get; set; }
        public List<OmegaFix> TopFixesByExitQualityGain { get; set; }
        public List<OmegaFix> TopFixesByHoldBlindReduction { get; set; }
        public List<OmegaFix> TopFixesByCostReduction { get; set; }
        public List<OmegaFix> TopKillNow { get; set; }
        public List<OmegaFix> TopSuppressNow { get; set; }
        public string OmegaVerdict { get; set; }

        public WhatMattersNowOmegaCockpit()
        {
            TopFixesByMonetizationGain = new List<OmegaFix>();
            TopFixesByExitQualityGain = new List<OmegaFix>();
            TopFixesByHoldBlindReduction = new List<OmegaFix>();
            TopFixesByCostReduction = new List<OmegaFix>();
            TopKillNow = new List<OmegaFix>();
            TopSuppressNow = new List<OmegaFix>();
        }
    }

    public sealed class OmegaFix
    {
        public string IssueName { get; set; }
        public string ExactOwner { get; set; }
        public string WhyItMatters { get; set; }
        public double EVGain { get; set; }
        public double CI95Gain { get; set; }
        public double CostGain { get; set; }
        public double PolicyFloorGapReduction { get; set; }
        public string ExactFixPath { get; set; }
        public string ExpectedTimeToImpact { get; set; }
    }

    // --- Phase 12: Runtime Eradication Cockpit ---
    public sealed class RuntimeEradicationCockpit
    {
        public List<EradicationVerdict> KillNowOwners { get; set; }
        public List<EradicationVerdict> SuppressHardOwners { get; set; }
        public List<EradicationVerdict> RestrictByContextOwners { get; set; }
        public List<EradicationVerdict> ProvenNotMaterialOwners { get; set; }
        public string EradicationVerdictSummary { get; set; }

        public RuntimeEradicationCockpit()
        {
            KillNowOwners = new List<EradicationVerdict>();
            SuppressHardOwners = new List<EradicationVerdict>();
            RestrictByContextOwners = new List<EradicationVerdict>();
            ProvenNotMaterialOwners = new List<EradicationVerdict>();
        }
    }

    public sealed class EradicationVerdict
    {
        public string Owner { get; set; }
        public string Verdict { get; set; }
        public double EVDamageIfKept { get; set; }
        public string ExactKillPath { get; set; }
    }

    // --- Phase 13: Action Surfaces Cockpit ---
    public sealed class ActionSurfacesCockpit
    {
        public string ExactLawfulState { get; set; }
        public string ExactNextAction { get; set; }
        public string TopBlocker { get; set; }
        public string TopMoneyLeak { get; set; }
        public string TopMissedProfit { get; set; }
        public string TopEVROwner { get; set; }
        public string TopExitQualityDestroyer { get; set; }
        public string TopHoldBlindOwner { get; set; }
        public string ExactWhatToStrengthenNow { get; set; }
        public string ActionSurfacesVerdict { get; set; }
    }

    // --- Phase 14: Monetization Reconquest Cockpit ---
    public sealed class MonetizationReconquestCockpit
    {
        public double CurrentCI95Low { get; set; }
        public double CurrentCI95High { get; set; }
        // CI95 methodology label — anti-drift law: every CI95 surface must declare its method.
        // This layer uses symmetric half-width approx (mean ± stdDev/√n) NOT a t-distribution over raw PnL.
        // Canonical CI95 (t-distribution, actual PnL data) is in PostKill.CI95Reconquest.
        public string CI95MethodologyLabel { get; set; }
        public string CI95CanonicalNote { get; set; }
        public double CurrentBlendedExpectancy { get; set; }
        public double PolicyFloorGap { get; set; }
        public List<string> BlockerBundle { get; set; }
        public string PostFixPathToFloor { get; set; }
        public string PostFixPathToDemoState { get; set; }
        public string PostFixPathToSwitchDry { get; set; }
        public string MonetizationVerdict { get; set; }

        public MonetizationReconquestCockpit()
        {
            BlockerBundle = new List<string>();
        }
    }

    // --- Phase 15: Demo Lawful State Court ---
    public sealed class DemoLawfulStateCockpit
    {
        public bool BlockerOwnersVisible { get; set; }
        public bool BlockerOwnersReduced { get; set; }
        public bool PolicyFloorCrossPathExact { get; set; }
        public bool ExitQualityPathExact { get; set; }
        public bool HoldTruthPathExact { get; set; }
        public bool CompactSurfacesAligned { get; set; }
        public string DemoVerdict { get; set; }
    }

    // --- Phase 16: Mainnet Switch Dry Court ---
    public sealed class MainnetSwitchDryCockpit
    {
        public bool PolicyFloorCrossed { get; set; }
        public bool CI95LowPositive { get; set; }
        public bool ExitQualityStrong { get; set; }
        public bool HoldTruthClosed { get; set; }
        public List<string> ExactBlockers { get; set; }
        public string SwitchVerdict { get; set; }

        public MainnetSwitchDryCockpit()
        {
            ExactBlockers = new List<string>();
        }
    }

    // --- Phase 17: Anti-Regression Wall ---
    public sealed class AntiRegressionCockpit
    {
        public bool EVRFieldsStrong { get; set; }
        public bool ExitQualityVisible { get; set; }
        public bool HoldBlindVisible { get; set; }
        public bool PolicyFloorTransparent { get; set; }
        public bool TelegramUtilityLawCompliant { get; set; }
        public bool SwitchDryLawCompliant { get; set; }
        public bool NoNewArtifactFamilies { get; set; }
        public string AntiRegressionVerdict { get; set; }
    }

    // --- Top-level Omega Bundle ---
    public sealed class OmegaBundle
    {
        public MonetizationBlockerCourt MonetizationBlockerCourt { get; set; }
        public PolicyFloorGapDecomposition PolicyFloorGap { get; set; }
        public ExitSurgeryCockpit ExitSurgery { get; set; }
        public HoldSurgeryCockpit HoldSurgery { get; set; }
        public CloseExactnessCockpit CloseExactness { get; set; }
        public CaptureEngineCockpit CaptureEngine { get; set; }
        public OwnerSymbolCourtCockpit OwnerSymbolCourt { get; set; }
        public PolicyFloorRankingCockpit PolicyFloorRanking { get; set; }
        public CostSurgeryCockpit CostSurgery { get; set; }
        public ExploitGradeUpliftCockpit ExploitGradeUplift { get; set; }
        public WhatMattersNowOmegaCockpit WhatMattersNowOmega { get; set; }
        public RuntimeEradicationCockpit RuntimeEradication { get; set; }
        public ActionSurfacesCockpit ActionSurfaces { get; set; }
        public MonetizationReconquestCockpit MonetizationReconquest { get; set; }
        public DemoLawfulStateCockpit DemoLawfulState { get; set; }
        public MainnetSwitchDryCockpit MainnetSwitchDry { get; set; }
        public AntiRegressionCockpit AntiRegression { get; set; }
    }
}
