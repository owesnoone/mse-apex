namespace Apex.Domains.DecisionKernel
{
    public sealed class BestLegalNowResult
    {
        public System.Collections.Generic.List<CandidateSnapshot> Candidates { get; set; }

        private System.Collections.Generic.List<CandidateTrace> _traces;
        public System.Collections.Generic.List<CandidateTrace> Traces
        {
            get
            {
                if (_traces == null)
                {
                    _traces = new System.Collections.Generic.List<CandidateTrace>();
                    if (BestTrace != null)
                    {
                        _traces.Add(BestTrace);
                    }
                }
                return _traces;
            }
            set
            {
                _traces = value;
            }
        }

        public CandidateSnapshot BestCandidate { get; set; }

        private CandidateTrace _bestTrace;
        public CandidateTrace BestTrace
        {
            get
            {
                if (_bestTrace == null && BestCandidate != null)
                {
                    _bestTrace = Apex.Domains.DecisionKernel.KernelText.BuildTrace(BestCandidate);
                }
                return _bestTrace;
            }
            set
            {
                _bestTrace = value;
            }
        }
        public CanonicalCostModel CanonicalCost { get; set; }
        public DecisionCard DecisionCard { get; set; }
        public Apex.Domains.ExecutionSafety.MakerPrecheckResult MakerPrecheck { get; set; }
        public Apex.Domains.MakerExecution.MakerTradeIntent TradeIntent { get; set; }
        public DecisionCardExactMatchResult ExactMatch { get; set; }
        public MakerFillRepairResult MakerFillRepair { get; set; }
        public string State { get; set; }
        public string SelectionMode { get; set; }
        public string HorizonPolicy { get; set; }
        public string FinalBlocker { get; set; }
        public string GateBlocker { get; set; }
        public string NextAction { get; set; }
        public string GateFunnel { get; set; }
        public string FirstFailGate { get; set; }
        public int CandidateCount { get; set; }
        public int TypedEconomicsCount { get; set; }
        public int ActiveTypedUniverseCount { get; set; }
        public string TypedEconomicsBreadthState { get; set; }
        public int HotLaneCount { get; set; }
        public int NearTradeLaneCount { get; set; }
        public string NearTradeTopCandidates { get; set; }
        public int PositiveNetHunterCount { get; set; }
        public string PositiveNetHunterBestCandidateId { get; set; }
        public string PositiveNetHunterTopCandidates { get; set; }
        public string PositiveNetHunterNextAction { get; set; }
        public string ClosestToTradeCandidateId { get; set; }
        public string ClosestToTradeBlocker { get; set; }
        public string ClosestToTradeNextAction { get; set; }
        public string GateLatencySummary { get; set; }
        public int FilterHydrationLaneCount { get; set; }
        public int MakerFillLaneCount { get; set; }
        public string BestRepairCandidateId { get; set; }
        public string BestFilterHydrationCandidateId { get; set; }
        public string BestFilterHydrationNextAction { get; set; }
        public string BestSuccessorCandidateId { get; set; }
        public string BestSuccessorBlocker { get; set; }
        public string BestSuccessorNextAction { get; set; }
        public decimal BestSuccessorMakerFillAdmission { get; set; }
        public decimal BestSuccessorScore { get; set; }
        public string BestPositiveNetCandidateId { get; set; }
        public string BestPositiveNetNextAction { get; set; }
        public string BestHydrationCandidateId { get; set; }
        public string BestHydrationNextAction { get; set; }
        public int FanoutCandidateCount { get; set; }
        public string FanoutTopCandidates { get; set; }
        public string FanoutNextWork { get; set; }
        public string FanoutNextCandidateId { get; set; }
        public string FanoutNextAction { get; set; }
        public string FanoutReason { get; set; }
        public int BatchHydrationCandidateCount { get; set; }
        public string BatchHydrationTopCandidates { get; set; }
        public string BatchHydrationNextAction { get; set; }
        public string BestHorizonByNet { get; set; }
        public string BestHorizonByMtc { get; set; }
        public string BestHorizonByMakerFill { get; set; }
        public string SelectedHorizonReason { get; set; }
        public decimal MakerFillAdmissionGap { get; set; }
        public string MakerFillRepairLadder { get; set; }
        public string MakerFillRepairUrgency { get; set; }
        public decimal MakerFillCurrentEntryPrice { get; set; }
        public decimal MakerFillBestLegalEntryPrice { get; set; }
        public bool MakerFillPriceRepairApplied { get; set; }
        public decimal Score { get; set; }
        public bool SubmitAllowed { get; set; }

        public BestLegalNowResult()
        {
            Candidates = new System.Collections.Generic.List<CandidateSnapshot>();
            State = "NO_LEGAL_NOW";
            SelectionMode = "GLOBAL_BEST_LEGAL_NOW";
            HorizonPolicy = "VECTOR_ALL_HORIZONS_IMMEDIATE";
            FinalBlocker = "NONE";
            GateBlocker = "NONE";
            NextAction = "WAIT_NEXT_KERNEL_CYCLE";
            GateFunnel = "started=0";
            FirstFailGate = "NONE";
            TypedEconomicsBreadthState = "NONE";
            NearTradeTopCandidates = "NONE";
            PositiveNetHunterBestCandidateId = "NONE";
            PositiveNetHunterTopCandidates = "NONE";
            PositiveNetHunterNextAction = "NONE";
            ClosestToTradeCandidateId = "NONE";
            ClosestToTradeBlocker = "NONE";
            ClosestToTradeNextAction = "NONE";
            GateLatencySummary = "exact_latency=NOT_RECORDED";
            BestRepairCandidateId = "NONE";
            BestFilterHydrationCandidateId = "NONE";
            BestFilterHydrationNextAction = "NONE";
            BestSuccessorCandidateId = "NONE";
            BestSuccessorBlocker = "NONE";
            BestSuccessorNextAction = "NONE";
            BestPositiveNetCandidateId = "NONE";
            BestPositiveNetNextAction = "NONE";
            BestHydrationCandidateId = "NONE";
            BestHydrationNextAction = "NONE";
            FanoutTopCandidates = "NONE";
            FanoutNextWork = "NONE";
            FanoutNextCandidateId = "NONE";
            FanoutNextAction = "NONE";
            FanoutReason = "NONE";
            BatchHydrationTopCandidates = "NONE";
            BatchHydrationNextAction = "NONE";
            BestHorizonByNet = "NONE";
            BestHorizonByMtc = "NONE";
            BestHorizonByMakerFill = "NONE";
            SelectedHorizonReason = "NONE";
            MakerFillRepairLadder = "NONE";
            MakerFillRepairUrgency = "NONE";
        }

        public void Clear()
        {
            if (Candidates != null)
            {
                Candidates.Clear();
            }
            else
            {
                Candidates = new System.Collections.Generic.List<CandidateSnapshot>();
            }

            _traces = null;
            _bestTrace = null;
            BestCandidate = null;
            CanonicalCost = null;
            DecisionCard = null;
            MakerPrecheck = null;
            TradeIntent = null;
            ExactMatch = null;
            MakerFillRepair = null;

            State = "NO_LEGAL_NOW";
            SelectionMode = "GLOBAL_BEST_LEGAL_NOW";
            HorizonPolicy = "VECTOR_ALL_HORIZONS_IMMEDIATE";
            FinalBlocker = "NONE";
            GateBlocker = "NONE";
            NextAction = "WAIT_NEXT_KERNEL_CYCLE";
            GateFunnel = "started=0";
            FirstFailGate = "NONE";
            CandidateCount = 0;
            TypedEconomicsCount = 0;
            ActiveTypedUniverseCount = 0;
            TypedEconomicsBreadthState = "NONE";
            HotLaneCount = 0;
            NearTradeLaneCount = 0;
            NearTradeTopCandidates = "NONE";
            PositiveNetHunterCount = 0;
            PositiveNetHunterBestCandidateId = "NONE";
            PositiveNetHunterTopCandidates = "NONE";
            PositiveNetHunterNextAction = "NONE";
            ClosestToTradeCandidateId = "NONE";
            ClosestToTradeBlocker = "NONE";
            ClosestToTradeNextAction = "NONE";
            GateLatencySummary = "exact_latency=NOT_RECORDED";
            FilterHydrationLaneCount = 0;
            MakerFillLaneCount = 0;
            BestRepairCandidateId = "NONE";
            BestFilterHydrationCandidateId = "NONE";
            BestFilterHydrationNextAction = "NONE";
            BestSuccessorCandidateId = "NONE";
            BestSuccessorBlocker = "NONE";
            BestSuccessorNextAction = "NONE";
            BestSuccessorMakerFillAdmission = 0m;
            BestSuccessorScore = 0m;
            BestPositiveNetCandidateId = "NONE";
            BestPositiveNetNextAction = "NONE";
            BestHydrationCandidateId = "NONE";
            BestHydrationNextAction = "NONE";
            FanoutCandidateCount = 0;
            FanoutTopCandidates = "NONE";
            FanoutNextWork = "NONE";
            FanoutNextCandidateId = "NONE";
            FanoutNextAction = "NONE";
            FanoutReason = "NONE";
            BatchHydrationCandidateCount = 0;
            BatchHydrationTopCandidates = "NONE";
            BatchHydrationNextAction = "NONE";
            BestHorizonByNet = "NONE";
            BestHorizonByMtc = "NONE";
            BestHorizonByMakerFill = "NONE";
            SelectedHorizonReason = "NONE";
            MakerFillAdmissionGap = 0m;
            MakerFillRepairLadder = "NONE";
            MakerFillRepairUrgency = "NONE";
            MakerFillCurrentEntryPrice = 0m;
            MakerFillBestLegalEntryPrice = 0m;
            MakerFillPriceRepairApplied = false;
            Score = 0m;
            SubmitAllowed = false;
        }
    }
}
