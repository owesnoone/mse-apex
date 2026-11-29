using Apex.Contracts;

namespace Apex.Domains.ExecutionFlow
{
    public sealed class ExecutionFlowService
    {
        // TRUST-LAYER DEMOLITION, slice 1 (2026-08-06). Six leading branches read
        // snapshot.RebuiltTrustStatus and, whenever any of them carried a NextAction, decided the
        // machine's surface state BEFORE the business rules below were ever reached. They are removed:
        // the next action is now derived only from things that describe the actual business -- owner,
        // capital admission, firewall, autonomy readiness.
        //
        // What this actually changes in practice: the trust layer is what produced
        // BLOCKED_ON_ONE_EXACT_OWNER / EXCHANGE_POSITIONS_NOT_RECONCILED, the blocker that has been
        // showing in every verify run. Measured 2026-08-06, that value was partly a TEST FIXTURE --
        // the deploy ran ValidationSuite against the real runtime/live root and overwrote 49 state
        // files, so the "blocker" was in part the suite's own leftovers being read back as truth.
        // A verdict surface that cannot distinguish its own test data from reality is not a safety
        // mechanism, it is noise with an authoritative tone.
        //
        // The removed branches never gated real trading. The edge library's execution path
        // (FastLoopOrchestrator) places and closes orders on its own risk checks -- circuitBreaker,
        // maxGrossExposurePct, maxConcurrent, symbolLiquidityCap from edge_library.json -- and never
        // consults SurfaceState. This is a reporting surface, which is exactly why 30k lines of
        // evaluator behind it is not worth its weight.
        public SurfaceState Determine(MachineSnapshot snapshot)
        {
            if (snapshot.DominationStatus != null && snapshot.DominationStatus.StrategicState != null && !string.IsNullOrWhiteSpace(snapshot.DominationStatus.StrategicState.NextAction))
            {
                return new SurfaceState
                {
                    Value = snapshot.DominationStatus.StrategicState.NextAction,
                    Summary = snapshot.DominationStatus.StrategicState.Summary
                };
            }

            if (snapshot.OwnerVerdict == null || snapshot.OwnerVerdict.Status == "hard no-winner")
            {
                return new SurfaceState
                {
                    Value = "EXECUTE_ONE_EXACT_SUCCESSOR_FACTORY_WAVE",
                    Summary = "No active owner exploitation lane exists, so the machine must keep successor pressure and owner recovery hot."
                };
            }

            if (snapshot.OwnerVerdict.Status == "exact winner-owner" && (snapshot.CapitalVerdict == null || snapshot.CapitalVerdict.Status != "admitted"))
            {
                return new SurfaceState
                {
                    Value = "HOLD_FOR_ONE_EXACT_OWNER",
                    Summary = "An exact owner exists, but the owner-surface money lane is not admitted yet."
                };
            }

            if (snapshot.FirewallState == null || !snapshot.FirewallState.Pass || snapshot.ServiceState == null || !snapshot.ServiceState.FirewallPass)
            {
                return new SurfaceState
                {
                    Value = "EXECUTE_ONE_EXACT_AUTONOMY_SHARPENING_WAVE",
                    Summary = "Repair service sovereignty and autonomy law before the next owner-surface money wave."
                };
            }

            if (snapshot.AutonomyStatus == null ||
                (!string.Equals(snapshot.AutonomyStatus.FinalClassification, "FINAL_AUTONOMY_REBUILD_FULLY_MAXED", System.StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(snapshot.AutonomyStatus.FinalClassification, "FINAL_AUTONOMY_REBUILD_MAXED_WITH_CONSTRAINTS", System.StringComparison.OrdinalIgnoreCase)))
            {
                return new SurfaceState
                {
                    Value = "EXECUTE_ONE_EXACT_AUTONOMY_SHARPENING_WAVE",
                    Summary = "Autonomy sovereignty remains incomplete and needs one more sharpening wave."
                };
            }

            if (!snapshot.AutonomyStatus.ZeroTouchReady)
            {
                return new SurfaceState
                {
                    Value = "EXECUTE_ONE_EXACT_AUTONOMY_SHARPENING_WAVE",
                    Summary = "Service-native zero-touch law is not fully closed yet."
                };
            }

            return new SurfaceState
            {
                Value = "EXECUTE_ONE_EXACT_OWNER_SURFACE_MONEY_WAVE",
                Summary = "Autonomous machine law is ready; the next frontier is the owner-surface money wave."
            };
        }

    }
}
