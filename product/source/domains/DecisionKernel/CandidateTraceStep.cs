using System;

namespace Apex.Domains.DecisionKernel
{
    public sealed class CandidateTraceStep
    {
        public int StepIndex { get; set; }
        public string GateName { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime FinishedUtc { get; set; }
        public long DurationMs { get; set; }
        public string InputSummary { get; set; }
        public string Verdict { get; set; }
        public string Blocker { get; set; }
        public string RepairAction { get; set; }
        public string EvidenceSource { get; set; }

        public CandidateTraceStep()
        {
            GateName = "UNKNOWN";
            StartedUtc = DateTime.MinValue;
            FinishedUtc = DateTime.MinValue;
            InputSummary = "NONE";
            Verdict = "UNKNOWN";
            Blocker = "NONE";
            RepairAction = "NONE";
            EvidenceSource = "UNKNOWN";
        }
    }
}
