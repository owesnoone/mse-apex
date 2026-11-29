using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        /// <summary>
        /// BuildExecutionTruthDtoFromSessionRuntime: 9 members, 763 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class BuildExecutionTruthDtoFromSessionRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal BuildExecutionTruthDtoFromSessionRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal static ExecutionTruthDto BuildExecutionTruthDtoFromSession(ExecutionSessionState session)
            {
                string readback = session == null ? string.Empty : SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                if (session != null && IsTerminalEvaluatedProof(session, false))
                    readback = BuildTerminalEvaluatedTruthReadback(session, readback);
                if (session != null)
                {
                    ApplyCanonicalDecisionCardBlockerProjection(session);
                    readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                }
                string canonicalEdgeRow = ResolveCanonicalCurrentEdgeRow(readback);
                string target = FirstNonNone(BuildTargetFromEdgeRow(canonicalEdgeRow), ExtractDelimitedValue(readback, ReadbackKeys.Target), "NONE");
                string[] targetParts = string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? new string[0]
                    : target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string candidateSymbol = targetParts.Length > 0 ? targetParts[0] : "NONE";
                string candidateSide = targetParts.Length > 1 ? targetParts[1] : "NONE";
                string candidateHorizon = targetParts.Length > 2 ? targetParts[2] : "NONE";
                string canonicalStatus = ExtractEdgeRowValue(canonicalEdgeRow, "status");
                string canonicalMtc = ExtractEdgeRowValue(canonicalEdgeRow, "mtc");
                string canonicalEdge = ExtractEdgeRowValue(canonicalEdgeRow, "edge");
                string canonicalRisk = ExtractEdgeRowValue(canonicalEdgeRow, "risk");
                string canonicalNet = ExtractEdgeRowValue(canonicalEdgeRow, "net");
                string canonicalOos = ExtractEdgeRowValue(canonicalEdgeRow, "oos");
                string canonicalOosFinality = ExtractEdgeRowValue(canonicalEdgeRow, "oos_finality");
                string canonicalBlocker = ExtractEdgeRowValue(canonicalEdgeRow, "blocker");
                string projectedPublicBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker), canonicalBlocker, "NONE");
                string projectedExecutionBlocker = !string.Equals(projectedPublicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? projectedPublicBlocker
                    : FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasibilityBlocker), canonicalBlocker, "NONE");
                string projectedPublicNextAction = string.Equals(projectedPublicBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction), "RUN_FAST_MAKER_TESTNET_PILOT")
                    : BuildCanonicalDecisionCardBlockerNextAction(
                        projectedPublicBlocker,
                        FirstNonNone(candidateHorizon, ExtractDelimitedValue(readback, ReadbackKeys.SelectedHorizon), ExtractDelimitedValue(readback, ReadbackKeys.Horizon), "NONE"));
                var cost = new CostDiagnosticsDto
                {
                    FeeModelVersion = ExchangeFeeModelService.FeeModelVersion,
                    FeeSource = ExchangeFeeModelService.FeeSource,
                    MakerFeeRate = ExchangeFeeModelService.GetMakerFeeRate(candidateSymbol),
                    TakerFeeRate = ExchangeFeeModelService.GetTakerFeeRate(candidateSymbol),
                    RoundTripTakerFeeBps = ExchangeFeeModelService.GetRoundTripTakerFeeBps(candidateSymbol),
                    FeeBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FeeBps), 0m),
                    SpreadBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SpreadBps), 0m),
                    SlippageBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SlippageBps), 0m),
                    FundingBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FundingBps), 0m),
                    TotalCostBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TotalCostBps), 0m),
                    ExpectedMoveBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveBps), 0m),
                    MoveToCostRatio = ParseDecimal(FirstNonNone(canonicalMtc, ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), "0"), 0m),
                    MoveToCostRequired = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRequired), 0m),
                    MoveToCostMargin = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostMargin), 0m),
                    CostPassMargin = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CostPassMargin), 0m),
                    MtcTier = ExtractDelimitedValue(readback, ReadbackKeys.MtcTier),
                    PriorityCandidate = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PriorityCandidate), "true", StringComparison.OrdinalIgnoreCase),
                    EliteCandidate = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.EliteCandidate), "true", StringComparison.OrdinalIgnoreCase),
                    CostBlockerComponent = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent), canonicalBlocker, "NONE"),
                    CostRepairAction = ExtractDelimitedValue(readback, ReadbackKeys.CostRepairAction),
                    MakerPossible = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.MakerPossible), "true", StringComparison.OrdinalIgnoreCase),
                    MakerExpectedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                    TakerExpectedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TakerExpectedNet), 0m),
                    MakerFillProbability = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerFillProbability), 0m),
                    MakerWaitRisk = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerWaitRisk), 0m),
                    MakerVsTakerVerdict = ExtractDelimitedValue(readback, ReadbackKeys.MakerVsTakerVerdict),
                    MakerRepairAllowed = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.MakerRepairAllowed), "true", StringComparison.OrdinalIgnoreCase),
                    MakerRepairBlocker = ExtractDelimitedValue(readback, ReadbackKeys.MakerRepairBlocker),
                    CurrentHorizon = ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                    MutatedHorizon = ExtractDelimitedValue(readback, ReadbackKeys.MutatedHorizon),
                    CurrentMtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CurrentMtc), 0m),
                    MutatedMtc = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MutatedMtc), 0m),
                    HorizonMutationResult = ExtractDelimitedValue(readback, ReadbackKeys.HorizonMutationResult),
                    LowCostSymbolRank = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.LowCostSymbolRank)),
                    LiquidityRank = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.LiquidityRank)),
                    SpreadRank = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.SpreadRank)),
                    SlippageRank = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.SlippageRank)),
                    DepthScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.DepthScore), 0m),
                    VolatilityScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.VolatilityScore), 0m),
                    BestOverallHorizon = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.BestOverallHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.BestHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.CanonicalBestHorizon),
                        "NONE"),
                    BestHorizonReason = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.BestHorizonReason),
                        ExtractDelimitedValue(readback, ReadbackKeys.HorizonMutationResult),
                        "NONE"),
                    Best15m = ExtractDelimitedValue(readback, ReadbackKeys.Best15m),
                    Best30m = ExtractDelimitedValue(readback, ReadbackKeys.Best30m),
                    Best1h = ExtractDelimitedValue(readback, ReadbackKeys.Best1h),
                    Best4h = ExtractDelimitedValue(readback, ReadbackKeys.Best4h),
                    Best12h = ExtractDelimitedValue(readback, ReadbackKeys.Best12h),
                    Best24h = ExtractDelimitedValue(readback, ReadbackKeys.Best24h),
                    Best48h = ExtractDelimitedValue(readback, ReadbackKeys.Best48h),
                    ExpectedMoveByHorizon = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.ExpectedMoveByHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.ExpectedGrossByHorizon),
                        "NONE"),
                    CostByHorizon = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.CostByHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.CostGrossByHorizon),
                        "NONE"),
                    MtcByHorizon = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.MtcByHorizon),
                        ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostByHorizon),
                        "NONE"),
                    MarketCostDeadProof = FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.MarketCostDeadProof),
                        ExtractDelimitedValue(readback, ReadbackKeys.CostDeadProof),
                        "NONE"),
                    Top10ByMtc = "SIDECAR_COMPACTED",
                    Top10ByFullyLoadedNet = "SIDECAR_COMPACTED",
                    Top10LowestCost = "SIDECAR_COMPACTED",
                    Top10ClosestToEdge = "SIDECAR_COMPACTED",
                    Top10LowestRisk = "SIDECAR_COMPACTED",
                    Top10BestGrowth = "SIDECAR_COMPACTED",
                    BestByHorizon = CompactHotBoard(ExtractDelimitedValue(readback, ReadbackKeys.BestByHorizon), 2),
                    BestBySide = CompactHotBoard(ExtractDelimitedValue(readback, ReadbackKeys.BestBySide), 2),
                    BestOverallEdge = CompactHotBoard(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge), 1),
                    FullMarketSelectorState = ExtractDelimitedValue(readback, ReadbackKeys.FullMarketSelectorState)
                };
                return new ExecutionTruthDto
                {
                    TruthState = "FRESH",
                    PublicBlocker = projectedPublicBlocker,
                    PublicNextAction = projectedPublicNextAction,
                    ActiveCandidate = new EdgeCandidateDto
                    {
                        Symbol = candidateSymbol,
                        Side = candidateSide,
                        Horizon = candidateHorizon,
                        PublicClass = FirstNonNone(canonicalStatus, ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Candidate"),
                        EdgePowerScore = ParseDecimal(FirstNonNone(canonicalEdge, ExtractDelimitedValue(readback, ReadbackKeys.EdgePowerScore), "0"), 0m),
                        MoveToCostRatio = cost.MoveToCostRatio,
                        FullyLoadedNet = ParseDecimal(FirstNonNone(canonicalNet, ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), "0"), 0m),
                        ExecutionFeasible = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible), "true", StringComparison.OrdinalIgnoreCase),
                        ExecutionFeasibilityBlocker = projectedExecutionBlocker,
                        Cost = cost,
                        Oos = new OosDiagnosticsDto
                        {
                            OosStatus = FirstNonNone(canonicalOos, ExtractDelimitedValue(readback, ReadbackKeys.OosStatus), ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent), "OOS_NOT_VALIDATED"),
                            OosSubtype = FirstNonNone(canonicalOos, ExtractDelimitedValue(readback, ReadbackKeys.OosSubtype), "NONE"),
                            TrainEdge = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TrainEdge), 0m),
                            ValidationEdge = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ValidationEdge), 0m),
                            OosEdge = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.OosEdge), 0m),
                            RecentEdge = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RecentEdge), 0m),
                            RegimeEdge = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RegimeEdge), 0m),
                            CrossWindowConsistency = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CrossWindowConsistency), 0m),
                            OosPassMargin = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.OosPassMargin), 0m),
                            OverfitRisk = ExtractDelimitedValue(readback, ReadbackKeys.OverfitRisk),
                            SideStability = ExtractDelimitedValue(readback, ReadbackKeys.OosSideStability),
                            RequiredMoreDataIfLimited = ExtractDelimitedValue(readback, ReadbackKeys.RequiredMoreDataIfLimited),
                            HistoricalSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosHistoricalSamples)),
                            TrainSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosTrainSamples)),
                            ValidationSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosValidationSamples)),
                            OosSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosSamples)),
                            RecentSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosRecentSamples)),
                            RegimeSamples = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosRegimeSamples)),
                            DataReady = string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.OosDataReady), "true", StringComparison.OrdinalIgnoreCase),
                            EstimatedCyclesToReady = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OosEtaCycles)),
                            ExactMissingReason = ExtractDelimitedValue(readback, ReadbackKeys.OosExactMissingReason),
                            OosFinality = FirstNonNone(canonicalOosFinality, ExtractDelimitedValue(readback, ReadbackKeys.OosFinality), "NOT_FINAL"),
                            RescueVerdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosRescueVerdict), "NONE"),
                            FailureReason = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosFailureReason), "NONE"),
                            FamilyCooldownStatus = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosFamilyCooldownStatus), "NONE"),
                            NextOosAction = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.NextOosAction), "RUN_PRIORITY_OOS")
                        },
                        SideCourt = BuildExecutionTruthDtoSideCourt(readback)
                    },
                    NoEdgeExplainer = new NoEdgeExplainerDto
                    {
                        CandidateCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.CandidateCount)),
                        BlockedByCost = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount)),
                        BlockedByOos = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByOosCount)),
                        BlockedByDecay = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByDecayCount)),
                        BlockedByExecution = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByExecutionCount)),
                        BlockedByThin = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByThinTradeCount)),
                        BlockedByDataLimited = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.DataLimitedCount)),
                        BlockedByInvalidTarget = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByInvalidTargetCount)),
                        BlockedByLegacy = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.BlockedByLegacyCount)),
                        BestNearPassCandidate = ExtractDelimitedValue(readback, ReadbackKeys.BestNearPassCandidate),
                        BestDirectionalCandidate = ExtractDelimitedValue(readback, ReadbackKeys.BestDirectionalCandidate),
                        BestLongCandidate = ExtractDelimitedValue(readback, ReadbackKeys.BestLongCandidate),
                        BestShortCandidate = ExtractDelimitedValue(readback, ReadbackKeys.BestShortCandidate),
                        DirectionalRepairCourt = ExtractDelimitedValue(readback, ReadbackKeys.DirectionalRepairCourt),
                        BestLowCostCandidate = ExtractDelimitedValue(readback, ReadbackKeys.BestLowCostCandidate),
                        BestRepairAction = ExtractDelimitedValue(readback, ReadbackKeys.BestRepairAction),
                        NextRotationTarget = ExtractDelimitedValue(readback, ReadbackKeys.NextRotationTarget)
                    },
                    ActiveOrder = new OrderDto
                    {
                        OrderSubmitResult = ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitResult),
                        OrderId = ExtractDelimitedValue(readback, ReadbackKeys.OrderId),
                        EntryOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.EntryOrderId), 0L),
                        EntryClientOrderId = ExtractDelimitedValue(readback, ReadbackKeys.EntryClientOrderId),
                        ProofOwnerEntryOrderId = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryOrderId),
                        Route = ExtractDelimitedValue(readback, ReadbackKeys.Route),
                        CandidateSymbol = candidateSymbol,
                        CandidateSide = candidateSide,
                        CandidateHorizon = candidateHorizon,
                        Symbol = BuildExecutionTruthDtoOrderSymbol(ExtractDelimitedValue(readback, ReadbackKeys.Symbol), candidateSymbol),
                        Side = BuildExecutionTruthDtoOrderSide(ExtractDelimitedValue(readback, ReadbackKeys.Side), candidateSide),
                        RouteState = ExtractDelimitedValue(readback, ReadbackKeys.TestnetState),
                        AttemptState = ExtractDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState),
                        ApiRejectCode = ExtractDelimitedValue(readback, ReadbackKeys.ApiErrorIfAny),
                        Quantity = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Qty), 0m),
                        Notional = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Notional), 0m),
                        MinNotional = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MinNotional), 0m),
                        SubmitTimeUtc = ExtractDelimitedValue(readback, ReadbackKeys.SubmitTimeUtc),
                        ExactBlocker = projectedExecutionBlocker,
                        ExchangeOrderStatus = ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOrderStatus),
                        ExchangeFillPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeFillPrice), 0m),
                        ExchangeFilledQty = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeFilledQty), 0m),
                        ExchangeCommission = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeCommission), 0m),
                        ExchangePositionAmt = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt), 0m),
                        ExchangeEntryPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeEntryPrice), 0m),
                        ExchangeMarkPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeMarkPrice), 0m),
                        EntryQualityVerdict = ExtractDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict),
                        ReconciliationState = ExtractDelimitedValue(readback, ReadbackKeys.ReconciliationState),
                        ActiveProofEdgeId = ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId),
                        ExitLifecycleState = ExtractDelimitedValue(readback, ReadbackKeys.ExitLifecycleState),
                        ProofOwnerEdgeId = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId),
                        ProofOwnerSymbol = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol),
                        ProofOwnerSide = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSide),
                        ProofOwnerHorizon = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon),
                        ProofOwnerOrderId = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId),
                        ProofOwnerPositionAmt = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerPositionAmt), 0m),
                        ProofOwnerEntryPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice), 0m),
                        ProofOwnerMarkPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice), 0m),
                        ProofOwnerStatus = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus),
                        PromotionOosVerdict = ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict),
                        SignalPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SignalPrice), 0m),
                        FinalGatePrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FinalGatePrice), 0m),
                        FillPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FillPrice), 0m),
                        SpreadAtSubmitBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps), 0m),
                        MaxAllowedSpreadBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedSpreadBps), 0m),
                        EntryDriftBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryDriftBps), 0m),
                        ExpectedNetAtPromotion = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtPromotion), 0m),
                        ExpectedNetAtSubmit = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit), 0m),
                        CurrentUnrealizedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CurrentUnrealizedNet), 0m),
                        RealizedVsExpected = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RealizedVsExpected), 0m),
                        ProofMonitorState = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorState),
                        ProofMonitorOwner = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner),
                        ProofMonitorApiCode = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode),
                        ProofMonitorErrorClass = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass),
                        ProofMonitorApiMessage = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage),
                        ProofMonitorLastSuccessUtc = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessUtc),
                        ProofMonitorLastSuccessAgeSec = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessAgeSec)),
                        ProofMonitorRetryAfterUtc = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc),
                        ProofMonitorPositionSafety = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety),
                        SellOrderClassification = ExtractDelimitedValue(readback, ReadbackKeys.SellOrderClassification),
                        ProofHealthState = ExtractDelimitedValue(readback, ReadbackKeys.ProofHealthState),
                        ProofMonitorQueryHealth = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorQueryHealth),
                        ProofLifecycleHealth = ExtractDelimitedValue(readback, ReadbackKeys.ProofLifecycleHealth),
                        StaleExitOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.StaleExitOrderId), 0L),
                        ActiveExitOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId), 0L),
                        ActiveExitClientOrderId = ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitClientOrderId),
                        ActiveExitOrderStatus = ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus),
                        ExitRepairAttemptCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairAttemptCount)),
                        ExitRepairLastAttemptUtc = ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairLastAttemptUtc),
                        ExitRepairBlocker = ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairBlocker),
                        ExitEligibilityState = ExtractDelimitedValue(readback, ReadbackKeys.ExitEligibilityState),
                        OpenProofOrderCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OpenProofOrderCount)),
                        ExchangeQueryError = ExtractDelimitedValue(readback, ReadbackKeys.ExchangeQueryError),
                        EntryRootCause = ExtractDelimitedValue(readback, ReadbackKeys.EntryRootCause),
                        ExchangeOpenOrderCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount)),
                        OpenOrderIds = ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderIds),
                        OpenOrderReconciliationState = ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState),
                        OrphanOrderAction = ExtractDelimitedValue(readback, ReadbackKeys.OrphanOrderAction),
                        ExchangePositionState = ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionState),
                        ProofHydrationState = ExtractDelimitedValue(readback, ReadbackKeys.ProofHydrationState),
                        ExchangeOpenPositionCount = PreferFreshReadbackInt(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount),
                        ExchangeOpenPositionsSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary), session.ExchangeOpenPositionsSummary, "NONE"),
                        ExchangePositionReconciliationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState), session.ExchangePositionReconciliationState, "NONE"),
                        ExchangeHistoryHydrationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState), session.ExchangeHistoryHydrationState, "NONE"),
                        ExchangeHistoryLookbackUtc = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc), session.ExchangeHistoryLookbackUtc, "NONE"),
                        ExchangeHistoryBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker), session.ExchangeHistoryBlocker, "NONE"),
                        ExchangeAccountOpenOrderSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary), session.ExchangeAccountOpenOrderSummary, "NONE"),
                        ProofScoreDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScoreDelta), 0m),
                        ConfidenceDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceDelta), 0m),
                        RiskDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskDelta), 0m),
                        FamilyStatus = ExtractDelimitedValue(readback, ReadbackKeys.FamilyStatus),
                        NextFamilyAction = ExtractDelimitedValue(readback, ReadbackKeys.NextFamilyAction),
                        AllocationChange = ExtractDelimitedValue(readback, ReadbackKeys.AllocationChange)
                    },
                    Proof = new ProofDto
                    {
                        ProofState = ExtractDelimitedValue(readback, ReadbackKeys.ProofState),
                        ExpectedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), 0m),
                        RealizedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RealizedNet), 0m),
                        Fees = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Fee), 0m),
                        Spread = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Spread), 0m),
                        Slippage = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Slippage), 0m),
                        EntryQuality = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryQuality), 0m),
                        ExitQuality = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExitQuality), 0m),
                        Mfe = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Mfe), 0m),
                        Mae = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.Mae), 0m),
                        CloseReason = ExtractDelimitedValue(readback, ReadbackKeys.CloseReason),
                        RealizedVsExpectedRatio = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RealizedVsExpected), 0m),
                        ProofScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScore), 0m),
                        ProofVerdict = ExtractDelimitedValue(readback, ReadbackKeys.ProofVerdict),
                        FamilyFeedback = ExtractDelimitedValue(readback, ReadbackKeys.ProofFamilyFeedback),
                        ExchangeOrderStatus = ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOrderStatus),
                        ExchangeFillPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeFillPrice), 0m),
                        ExchangeFilledQty = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeFilledQty), 0m),
                        ExchangeCommission = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeCommission), 0m),
                        ExchangePositionAmt = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionAmt), 0m),
                        ExchangeEntryPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeEntryPrice), 0m),
                        ExchangeMarkPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeMarkPrice), 0m),
                        EntryQualityVerdict = ExtractDelimitedValue(readback, ReadbackKeys.EntryQualityVerdict),
                        ReconciliationState = ExtractDelimitedValue(readback, ReadbackKeys.ReconciliationState),
                        HoldingSeconds = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.HoldingSeconds), 0m),
                        ActiveProofEdgeId = ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofEdgeId),
                        ExitLifecycleState = ExtractDelimitedValue(readback, ReadbackKeys.ExitLifecycleState),
                        ProofOwnerEdgeId = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEdgeId),
                        ProofOwnerSymbol = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol),
                        ProofOwnerSide = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSide),
                        ProofOwnerHorizon = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon),
                        ProofOwnerOrderId = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerOrderId),
                        ProofOwnerPositionAmt = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerPositionAmt), 0m),
                        ProofOwnerEntryPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerEntryPrice), 0m),
                        ProofOwnerMarkPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerMarkPrice), 0m),
                        ProofOwnerStatus = ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerStatus),
                        PromotionOosVerdict = ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict),
                        SignalPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SignalPrice), 0m),
                        FinalGatePrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FinalGatePrice), 0m),
                        FillPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FillPrice), 0m),
                        SpreadAtSubmitBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SpreadAtSubmitBps), 0m),
                        MaxAllowedSpreadBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedSpreadBps), 0m),
                        EntryDriftBps = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EntryDriftBps), 0m),
                        ExpectedNetAtPromotion = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtPromotion), 0m),
                        ExpectedNetAtSubmit = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit), 0m),
                        CurrentUnrealizedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CurrentUnrealizedNet), 0m),
                        RealizedVsExpected = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RealizedVsExpected), 0m),
                        ProofMonitorState = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorState),
                        ProofMonitorOwner = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorOwner),
                        ProofMonitorApiCode = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorApiCode),
                        ProofMonitorErrorClass = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorErrorClass),
                        ProofMonitorApiMessage = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorApiMessage),
                        ProofMonitorLastSuccessUtc = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessUtc),
                        ProofMonitorLastSuccessAgeSec = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorLastSuccessAgeSec)),
                        ProofMonitorRetryAfterUtc = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorRetryAfterUtc),
                        ProofMonitorPositionSafety = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorPositionSafety),
                        SellOrderClassification = ExtractDelimitedValue(readback, ReadbackKeys.SellOrderClassification),
                        ProofHealthState = ExtractDelimitedValue(readback, ReadbackKeys.ProofHealthState),
                        ProofMonitorQueryHealth = ExtractDelimitedValue(readback, ReadbackKeys.ProofMonitorQueryHealth),
                        ProofLifecycleHealth = ExtractDelimitedValue(readback, ReadbackKeys.ProofLifecycleHealth),
                        StaleExitOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.StaleExitOrderId), 0L),
                        ActiveExitOrderId = ParseLong(ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderId), 0L),
                        ActiveExitClientOrderId = ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitClientOrderId),
                        ActiveExitOrderStatus = ExtractDelimitedValue(readback, ReadbackKeys.ActiveExitOrderStatus),
                        ExitRepairAttemptCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairAttemptCount)),
                        ExitRepairLastAttemptUtc = ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairLastAttemptUtc),
                        ExitRepairBlocker = ExtractDelimitedValue(readback, ReadbackKeys.ExitRepairBlocker),
                        ExitEligibilityState = ExtractDelimitedValue(readback, ReadbackKeys.ExitEligibilityState),
                        OpenProofOrderCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.OpenProofOrderCount)),
                        ExchangeQueryError = ExtractDelimitedValue(readback, ReadbackKeys.ExchangeQueryError),
                        EntryRootCause = ExtractDelimitedValue(readback, ReadbackKeys.EntryRootCause),
                        ExchangeOpenOrderCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount)),
                        OpenOrderIds = ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderIds),
                        OpenOrderReconciliationState = ExtractDelimitedValue(readback, ReadbackKeys.OpenOrderReconciliationState),
                        OrphanOrderAction = ExtractDelimitedValue(readback, ReadbackKeys.OrphanOrderAction),
                        ExchangePositionState = ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionState),
                        ProofHydrationState = ExtractDelimitedValue(readback, ReadbackKeys.ProofHydrationState),
                        ExchangeOpenPositionCount = PreferFreshReadbackInt(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount),
                        ExchangeOpenPositionsSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary), session.ExchangeOpenPositionsSummary, "NONE"),
                        ExchangePositionReconciliationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState), session.ExchangePositionReconciliationState, "NONE"),
                        ExchangeHistoryHydrationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState), session.ExchangeHistoryHydrationState, "NONE"),
                        ExchangeHistoryLookbackUtc = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc), session.ExchangeHistoryLookbackUtc, "NONE"),
                        ExchangeHistoryBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker), session.ExchangeHistoryBlocker, "NONE"),
                        ExchangeAccountOpenOrderSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary), session.ExchangeAccountOpenOrderSummary, "NONE"),
                        ProofScoreDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScoreDelta), 0m),
                        ConfidenceDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceDelta), 0m),
                        RiskDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskDelta), 0m),
                        FamilyStatus = ExtractDelimitedValue(readback, ReadbackKeys.FamilyStatus),
                        NextFamilyAction = ExtractDelimitedValue(readback, ReadbackKeys.NextFamilyAction),
                        AllocationChange = ExtractDelimitedValue(readback, ReadbackKeys.AllocationChange)
                    },
                    ExchangeAccountTruth = new ExchangeAccountTruthDto
                    {
                        OpenPositionCount = PreferFreshReadbackInt(readback, ReadbackKeys.ExchangeOpenPositionCount, session.ExchangeOpenPositionCount),
                        OpenPositionsSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenPositionsSummary), session.ExchangeOpenPositionsSummary, "NONE"),
                        PositionReconciliationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangePositionReconciliationState), session.ExchangePositionReconciliationState, "NONE"),
                        HistoryHydrationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryHydrationState), session.ExchangeHistoryHydrationState, "NONE"),
                        HistoryLookbackUtc = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryLookbackUtc), session.ExchangeHistoryLookbackUtc, "NONE"),
                        HistoryBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeHistoryBlocker), session.ExchangeHistoryBlocker, "NONE"),
                        OpenOrderSummary = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeAccountOpenOrderSummary), session.ExchangeAccountOpenOrderSummary, "NONE"),
                        OpenOrderCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ExchangeOpenOrderCount))
                    },
                    MainnetState = new MainnetStateDto { State = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState), Target = ExtractDelimitedValue(readback, ReadbackKeys.MainnetEdgeTarget), OwnerArmed = false, ExactBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker) },
                    MainnetAutonomyPolicy = BuildExecutionTruthDtoMainnetAutonomyPolicy(readback),
                    CapitalGrowthGovernor = ExchangeFeeModelService.BuildCapitalGrowthGovernor(
                        ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker),
                        ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction),
                        ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.ReadyTestnetEdgeCount)),
                        ExtractDelimitedValue(readback, ReadbackKeys.ExecutionFeasible),
                        ExtractDelimitedValue(readback, ReadbackKeys.MainnetState),
                        candidateSymbol + " " + candidateSide + " " + candidateHorizon,
                        cost.MoveToCostRatio,
                        cost.MoveToCostRequired,
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedWeeklyGrowthPct), 0m),
                        cost.MakerFillProbability,
                        ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedSamples)),
                        ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteRequiredSamples), "10"))),
                    PermanentAutonomy = new PermanentAutonomyDto
                    {
                        State = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyState),
                        Blocker = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyBlocker),
                        NextAction = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyNextAction),
                        LastHealthyAtUtc = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyLastHealthyAtUtc),
                        RecoveryOwner = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomyRecoveryOwner),
                        SafetySummary = ExtractDelimitedValue(readback, ReadbackKeys.PermanentAutonomySafetySummary)
                    },
                    PriceFeed = new PriceFeedDto
                    {
                        Verdict = ExtractDelimitedValue(readback, ReadbackKeys.PriceFeedVerdict),
                        TickerPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TickerPrice), 0m),
                        MarkPrice = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MarkPrice), 0m),
                        ExchangeInfoStatus = ExtractDelimitedValue(readback, ReadbackKeys.ExchangeInfoStatus),
                        Endpoint = ExtractDelimitedValue(readback, ReadbackKeys.PriceFeedEndpoint),
                        PermissionStatus = ExtractDelimitedValue(readback, ReadbackKeys.PriceFeedPermission),
                        CacheAgeSec = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.PriceFeedCacheAgeSec)),
                        ExactBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PriceFeedBlocker)
                    },
                    Sizing = new SizingDto
                    {
                        Verdict = ExtractDelimitedValue(readback, ReadbackKeys.SizingVerdict),
                        Symbol = candidateSymbol,
                        Side = candidateSide,
                        TickSize = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.TickSize), 0m),
                        StepSize = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.StepSize), 0m),
                        MinNotional = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MinNotional), 0m),
                        BalanceAvailable = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.BalanceAvailable), 0m),
                        PositionRiskStatus = ExtractDelimitedValue(readback, ReadbackKeys.PositionRiskStatus),
                        TradabilityStatus = ExtractDelimitedValue(readback, ReadbackKeys.TradabilityStatus),
                        ExactBlocker = ExtractDelimitedValue(readback, ReadbackKeys.SizingExactBlocker)
                    },
                    Risk = new RiskDto
                    {
                        EdgeScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.EdgePowerScore), 0m),
                        RiskScore = ParseDecimal(FirstNonNone(canonicalRisk, ExtractDelimitedValue(readback, ReadbackKeys.RiskScore), "0"), 0m),
                        ConfidenceScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceScore), 0m),
                        ProofScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScore), 0m),
                        ExecutionRisk = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionRisk), 0m),
                        LiquidityScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LiquidityScore), 0m),
                        SlippageRisk = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SlippageRisk), 0m),
                        VolatilityRisk = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.VolatilityRisk), 0m),
                        CostDragScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.CostDragScore), 0m),
                        RiskReason = ExtractDelimitedValue(readback, ReadbackKeys.RiskReason)
                    },
                    Leverage = new LeverageDto
                    {
                        RecommendedPositionSize = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RecommendedPositionSize), 0m),
                        MaxAllowedPositionSize = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedPositionSize), 0m),
                        RecommendedLeverage = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RecommendedLeverage), 0m),
                        MaxAllowedLeverage = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MaxAllowedLeverage), 0m),
                        LiquidationBuffer = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LiquidationBuffer), 0m),
                        StopDistance = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.StopDistance), 0m),
                        SizeReason = ExtractDelimitedValue(readback, ReadbackKeys.SizeReason),
                        LeverageReason = ExtractDelimitedValue(readback, ReadbackKeys.LeverageReason)
                    },
                    Scheduler = new SchedulerStateDto
                    {
                        State = ExtractDelimitedValue(readback, ReadbackKeys.DynamicSchedulerState),
                        WorkersTotal = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.WorkersTotal)),
                        WorkersActive = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.WorkersActive)),
                        WorkersByLane = ExtractDelimitedValue(readback, ReadbackKeys.WorkersByLane),
                        SlowestLane = ExtractDelimitedValue(readback, ReadbackKeys.SlowestLane),
                        RateLimitHits = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.RateLimitHits)),
                        NextResourceShift = ExtractDelimitedValue(readback, ReadbackKeys.NextResourceShift)
                    },
                    CleanupStatus = new CleanupStatusDto { PublicVocabularyState = "PUBLIC_VOCABULARY_CLEANUP_ACTIVE", DtoReadbackState = "DTO_READBACK_PRIMARY_STARTED", RestrictionClassificationState = ExtractDelimitedValue(readback, ReadbackKeys.RestrictionClassification), LegacyRecheckState = ExtractDelimitedValue(readback, ReadbackKeys.LegacyDamageRecheck) },
                    MultiEdgePool = BuildExecutionTruthDtoMultiEdgePool(readback, cost),
                    LastProofEdge = BuildExecutionTruthDtoLastProofEdge(readback)
                };
            }

            private static int PreferFreshReadbackInt(string readback, string key, int sessionValue)
            {
                string fresh = ExtractDelimitedValue(SafeText(readback, string.Empty), key);
                if (!string.IsNullOrWhiteSpace(fresh)
                    && !string.Equals(fresh, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(fresh, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(fresh, "FIELD_MISSING", StringComparison.OrdinalIgnoreCase))
                    return ParseInt(fresh);
                return sessionValue;
            }

            private static LastProofEdgeDto BuildExecutionTruthDtoLastProofEdge(string readback)

            {

                string edgeId = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofEdge), ExtractDelimitedValue(readback, ReadbackKeys.LastProofEdgeId), "NONE");

                string[] parts = string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase) ? new string[0] : edgeId.Split('_');

                return new LastProofEdgeDto

                {

                    EdgeId = edgeId,

                    Symbol = parts.Length > 0 ? parts[0] : "NONE",

                    Side = parts.Length > 1 ? parts[1] : "NONE",

                    Horizon = parts.Length > 2 ? parts[2] : "NONE",

                    OrderId = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofOrderId), "NONE"),

                    CloseOrderId = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofCloseOrderId), "NONE"),

                    ProofVerdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofVerdict), "NONE"),

                    RealizedNet = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofRealizedNet), 0m),

                    RealizedVsExpected = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LastProofRealizedVsExpected), 0m),

                    ProofScoreDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ProofScoreDelta), 0m),

                    ConfidenceDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ConfidenceDelta), 0m),

                    RiskDelta = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.RiskDelta), 0m),

                    FamilyStatus = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofFamilyStatus), ExtractDelimitedValue(readback, ReadbackKeys.FamilyStatus), "NONE"),

                    NextFamilyAction = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.NextFamilyAction), "NONE"),

                    AllocationChange = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LastProofAllocationChange), ExtractDelimitedValue(readback, ReadbackKeys.AllocationChange), "NONE")

                };

            }

            private static MainnetAutonomyPolicyDto BuildExecutionTruthDtoMainnetAutonomyPolicy(string readback)

            {

                return new MainnetAutonomyPolicyDto

                {

                    State = "FUTURE_POLICY_ONLY_MAINNET_LOCKED",

                    ExactBlocker = "MAINNET_LOCKED_NO_PROOF_POLICY",

                    NextAction = "HOLD_MAINNET_LOCKED",

                    RiskCaps = new MainnetRiskCapsDto

                    {

                        MaxPositionNotional = 0m,

                        MaxDailyLoss = 0m,

                        MaxCorrelationExposure = 0m,

                        MinLiquidationBuffer = 0.0500m,

                        KillSwitchRequired = true,

                        AutoPauseRequired = true

                    },

                    ProofThreshold = new MainnetProofThresholdDto

                    {

                        RequiredProofPasses = 10,

                        MinRealizedVsExpectedRatio = 0.9000m,

                        MaxRiskScore = 0.3500m,

                        MinConfidenceScore = 0.7000m,

                        RequiredCostState = "COST_PASS_STABLE",

                        RequiredOosState = "OOS_PASS_STABLE"

                    }

                };

            }

            private static MultiEdgePoolDto BuildExecutionTruthDtoMultiEdgePool(string readback, CostDiagnosticsDto cost)

            {

                string best = cost == null ? "NONE" : SafeText(cost.BestOverallEdge, "NONE");

                string canonicalCurrentEdge = ResolveCanonicalCurrentEdgeRow(readback);

                string canonicalCurrentEdgeId = BuildEdgeIdFromEdgeRow(canonicalCurrentEdge);

                int activeProofCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofCount), "0"));

                int evaluatedProofCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.EvaluatedProofCount), "0"));

                string proofState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ProofState), "NONE");

                string hydrationState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ProofHydrationState), "NONE");

                bool terminalEvaluated = activeProofCount == 0

                    && (string.Equals(proofState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)

                        || string.Equals(hydrationState, "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase));

                if (terminalEvaluated && evaluatedProofCount <= 0)

                    evaluatedProofCount = 1;

                int parallelCapacity = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofCapacityRemaining), "0"));

                if (terminalEvaluated && parallelCapacity <= 0)

                    parallelCapacity = 3;

                string parallelBlocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker), "NONE");

                if (terminalEvaluated && string.Equals(parallelBlocker, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED", StringComparison.OrdinalIgnoreCase))

                    parallelBlocker = "NONE";

                return new MultiEdgePoolDto

                {

                    State = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolState), "MULTI_EDGE_POOL_ACTIVE"),

                    CandidateCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolCandidates), ExtractDelimitedValue(readback, ReadbackKeys.CandidateCount), "0")),

                    BestEdgeId = FirstNonNone(canonicalCurrentEdgeId, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBest), best, "NONE"),

                    BestEdgeSummary = FirstNonNone(canonicalCurrentEdge, best, "NONE"),

                    TopCandidates = CompactHotBoard(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopCandidates), cost == null ? null : cost.Top10ByMtc, "NONE"), 10),

                    TopOosEligibleEdge = CompactHotBoard(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge), "NONE"), 1),

                    TopOosPassEdge = CompactHotBoard(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge), "NONE"), 1),

                    BestLong = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBestLong), "NONE"),

                    BestShort = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBestShort), "NONE"),

                    BlockedByOosCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBlockedByOosCount), ExtractDelimitedValue(readback, ReadbackKeys.BlockedByOosCount), "0")),

                    BlockedByCostCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBlockedByCostCount), ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount), "0")),

                    BlockedByExecutionCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBlockedByExecutionCount), ExtractDelimitedValue(readback, ReadbackKeys.BlockedByExecutionCount), "0")),

                    BlockedByDecayCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBlockedByDecayCount), ExtractDelimitedValue(readback, ReadbackKeys.BlockedByDecayCount), "0")),

                    BlockedBySizingCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBlockedBySizingCount), ExtractDelimitedValue(readback, ReadbackKeys.BlockedBySizingCount), "0")),

                    CooldownFamilyCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolCooldownFamilyCount), "0")),

                    FailedFamilyCount = ParseInt(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolFailedFamilyCount), "0")),

                    RotationTarget = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolRotationTarget), ExtractDelimitedValue(readback, ReadbackKeys.NextRotationTarget), "NONE"),

                    DeduplicationVerdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolDedupe), "FAMILY_REPRESENTATIVE_ACTIVE"),

                    DiversityVerdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolDiversity), "SYMBOL_SIDE_HORIZON_DIVERSITY_ACTIVE"),

                    ExactBlocker = ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker),

                    NextAction = ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction),

                    ActiveProofCount = activeProofCount,

                    ActiveProofEdges = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ActiveProofEdges), "NONE"),

                    EvaluatedProofCount = evaluatedProofCount,

                    ParallelProofCapacityRemaining = parallelCapacity,

                    ParallelProofBlocker = parallelBlocker,

                    NextParallelEdge = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge), "NONE"),

                    CorrelationCapState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CorrelationCapState), "NOT_EVALUATED"),

                    FamilyCapState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FamilyCapState), "NOT_EVALUATED"),

                    Edges = new List<EdgeDto>()

                };

            }

            private static string BuildExecutionTruthDtoOrderSide(string explicitOrderSide, string candidateSide)

            {

                string side = SafeText(explicitOrderSide, "NONE");

                if (IsExecutionTruthDtoDirectionalSide(side))

                    return side.ToUpperInvariant();

                string candidate = SafeText(candidateSide, "NONE");

                return IsExecutionTruthDtoDirectionalSide(candidate) ? candidate.ToUpperInvariant() : "NOT_ORDERABLE";

            }

            private static string BuildExecutionTruthDtoOrderSymbol(string explicitOrderSymbol, string candidateSymbol)

            {

                string symbol = SafeText(explicitOrderSymbol, "NONE");

                if (!string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))

                    return symbol;

                string candidate = SafeText(candidateSymbol, "NONE");

                return string.Equals(candidate, "NONE", StringComparison.OrdinalIgnoreCase) ? "NOT_ORDERABLE" : candidate;

            }

            private static SideCourtDto BuildExecutionTruthDtoSideCourt(string readback)

            {

                return new SideCourtDto

                {

                    SideCourtVerdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SideCourtVerdict), "SIDE_COURT_NOT_REQUIRED"),

                    LongOosScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LongOosScore), 0m),

                    ShortOosScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ShortOosScore), 0m),

                    NoTradeScore = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.NoTradeScore), 0m),

                    LongStability = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LongStability), 0m),

                    ShortStability = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ShortStability), 0m),

                    SideFlipCount = ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.SideFlipCount)),

                    SideConfidence = ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SideConfidence), 0m),

                    BestStableSide = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.BestStableSide), "NONE"),

                    BestStableHorizon = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.BestStableHorizon), "NONE"),

                    SideInstabilityReason = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SideInstabilityReason), "NONE"),

                    NextSideAction = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.NextSideAction), "NONE")

                };

            }

            private static bool IsExecutionTruthDtoDirectionalSide(string side)

            {

                return string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase);

            }
        }
    }
}
