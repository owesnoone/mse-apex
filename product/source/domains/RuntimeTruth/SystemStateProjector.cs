using Apex.Domains.DecisionKernel;

namespace Apex.Domains.RuntimeTruth
{
    public static class SystemStateProjector
    {
        public static RuntimeTruthModel FromDecisionKernel(BestLegalNowResult result, string mainnetState)
        {
            var truth = new RuntimeTruthModel();
            truth.MainnetState = string.IsNullOrWhiteSpace(mainnetState) ? "LOCKED_NO_PROOF" : mainnetState;
            truth.BestLegalNowResult = result;
            if (result != null)
            {
                truth.Candidates = result.Candidates;
                truth.Traces = result.Traces;
                truth.BestCandidate = result.BestCandidate;
                truth.DecisionCard = result.DecisionCard;
                truth.MakerPrecheck = result.MakerPrecheck;
                truth.TradeIntent = result.TradeIntent;
                truth.FinalBlocker = result.FinalBlocker;
                truth.GateBlocker = result.GateBlocker;
                truth.NextAction = result.NextAction;
                if (result.BestCandidate != null)
                    truth.CurrentOwner = result.BestCandidate.Id;
            }
            return truth;
        }
    }
}
