using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionSafety
{
    public static class ExecutionSafetyGate
    {
        public static string Check(CandidateSnapshot candidate)
        {
            MakerPrecheckResult result = MakerPrecheck.Evaluate(candidate);
            return result.Passed ? "EXECUTION_SAFETY_PASS" : result.Blocker;
        }
    }
}
