using Apex.Contracts;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.TradingKernel
{
    public sealed class LiveCycleOrchestrator
    {
        public string Pipeline { get; private set; }

        public LiveCycleOrchestrator()
        {
            Pipeline = "MarketReadback->CandidateSnapshot[]->CandidateTrace[]->GlobalOpportunitySelector->BestLegalNowResult->DecisionCard->MakerPrecheck->MakerTradeIntent->MakerOrderExecutor->ExchangeProofLifecycle->OutcomeLab->RuntimeTruthPublisher->OperatorCockpit";
        }

        public BestLegalNowResult RunDecisionCycle(ExecutionSessionState session, string existingTruth)
        {
            return LiveTradingKernel.Decide(session, existingTruth);
        }
    }
}
