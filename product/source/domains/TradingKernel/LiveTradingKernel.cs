using Apex.Contracts;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.TradingKernel
{
    public static class LiveTradingKernel
    {
        public static BestLegalNowResult Decide(ExecutionSessionState session, string existingTruth)
        {
            return CandidateDecisionKernel.Decide(session, existingTruth);
        }

        public static BestLegalNowResult RunDecisionCycle(ExecutionSessionState session, string existingTruth)
        {
            return CandidateDecisionKernel.Decide(session, existingTruth);
        }
    }
}
