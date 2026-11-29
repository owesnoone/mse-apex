using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.CandidateFactory
{
    public sealed class BranchFactoryService
    {
        // LEGACY TEARDOWN, STAGE 2 (2026-07-25). Single upstream chokepoint of the legacy Court/Owner/Tier
        // pipeline: cascades an empty candidate queue through PredatorCourtService.Score,
        // TierGovernanceService.Reduce, and OwnerCourtService.Select's non-safety-net branch, all of which
        // already handle zero candidates as an existing, previously-occurring state (cold start / no
        // candidate survives filtering) -- this is not a new code path, just making it the permanent one.
        // OwnerCourtService.Select's activeExecutionOwner synthetic-anchor branch (the legacy exit
        // safety-net, mirroring AccountReconciliation.cs's preserved exit handling) does not depend on
        // real candidates and is untouched by this change. DominationAssessmentService.Assess already
        // null-coalesces its candidate-list parameters and, being fed empty-not-null lists here, exercises
        // the same "no governed candidates" path it already exercises today on a genuinely candidate-free
        // cycle -- see court_owner_tier_removal_manifest.md section C for the full trace and why
        // DominationAssessmentService itself was NOT independently gutted (30+ nested-field dereferences in
        // TrustFinalityEvaluator.cs, out of scope). CandidateFactory/CandidateCourt/TierGovernance were
        // chosen for this cascading retirement specifically because none of the three has a safety-net
        // branch of their own -- confirmed by reading each service body in full before this change.
        public List<BranchCandidate> Generate(DiscoveryState discoveryState, FactoryPolicy policy)
        {
            discoveryState.CandidateQueue = new List<BranchCandidate>();
            return discoveryState.CandidateQueue;
        }

    }
}
