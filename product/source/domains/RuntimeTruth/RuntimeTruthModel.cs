using Apex.Domains.DecisionKernel;
using Apex.Domains.ExecutionSafety;
using Apex.Domains.MakerExecution;
using Apex.Domains.ProofEngine;

namespace Apex.Domains.RuntimeTruth
{
    public sealed class RuntimeTruthModel
    {
        public string CurrentOwner { get; set; }
        public System.Collections.Generic.List<CandidateSnapshot> Candidates { get; set; }
        public System.Collections.Generic.List<CandidateTrace> Traces { get; set; }
        public CandidateSnapshot BestCandidate { get; set; }
        public BestLegalNowResult BestLegalNowResult { get; set; }
        public DecisionCard DecisionCard { get; set; }
        public MakerPrecheckResult MakerPrecheck { get; set; }
        public MakerTradeIntent TradeIntent { get; set; }
        public ParallelProofSlotGate ProofSlots { get; set; }
        public ExchangeProofLifecycle ActiveProof { get; set; }
        public string FinalBlocker { get; set; }
        public string GateBlocker { get; set; }
        public string NextAction { get; set; }
        public string MainnetState { get; set; }

        public RuntimeTruthModel()
        {
            CurrentOwner = "NONE";
            Candidates = new System.Collections.Generic.List<CandidateSnapshot>();
            Traces = new System.Collections.Generic.List<CandidateTrace>();
            FinalBlocker = "NONE";
            GateBlocker = "NONE";
            NextAction = "WAIT_NEXT_KERNEL_CYCLE";
            MainnetState = "LOCKED_NO_PROOF";
        }
    }
}
