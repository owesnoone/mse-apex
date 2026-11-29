using System;
using System.Collections.Generic;
using Apex.Contracts;

namespace Apex.Domains.CapitalGovernance
{
    public sealed class CapitalGateService
    {
        // LEGACY TEARDOWN, STAGE 2 (2026-07-25). This service's output (CapitalVerdict.Status/
        // ReadinessScore/MultiEdgeCapitalSplit) was exhaustively traced this session: real order placement
        // (FastLoopOrchestrator.MultiEdgePoolRuntime.cs, the sole real-money path) has zero references to
        // CapitalVerdict. The one live consumer of "capitalAdmitted" derived from this verdict
        // (FastLoopOrchestrator.cs -> TrySubmitLiveParallelSlotsFromManagedProof -> TrySubmitAdditionalParallelSlots)
        // terminates at TrySubmitReadyTestnetOrder, itself already retired in a prior session (2026-07-21,
        // same LEGACY TEARDOWN STAGE 2 marker) to unconditionally refuse. MultiEdgeCapitalSplit.Eligible was
        // already hardcoded false in every branch below (CHANGE 112, SPLIT_REFORM_100_0_LAW, operator-approved)
        // before this change, so no split was ever actually being granted. Downstream reporting consumers
        // (RebuiltTrustAssessmentService.Assess, DominationAssessmentService.Assess) already null-coalesce a
        // missing CapitalVerdict to exactly this neutral shape -- this makes the real function agree with
        // what its own callers already assume as the safe default, rather than computing a real assessment
        // nothing acts on. See architecture design docs section C.
        public CapitalVerdict Evaluate(OwnerVerdict ownerVerdict, BranchCandidate winningCandidate, ReplayMetrics replayMetrics, CapitalPolicy policy)
        {
            return new CapitalVerdict
            {
                Status = "blocked",
                Reasons = new List<string> { "LEGACY_CAPITAL_GATE_RETIRED: EdgeLibrary is the sole live decision source for real capital deployment." }
            };
        }

    }
}
