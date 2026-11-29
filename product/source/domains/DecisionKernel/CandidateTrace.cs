using System;
using System.Collections.Generic;

namespace Apex.Domains.DecisionKernel
{
    public sealed class CandidateTrace
    {
        public string CandidateId { get; set; }
        public string TriggerSource { get; set; }
        public string TriggerReason { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public DateTime LastEvaluatedUtc { get; set; }
        public List<CandidateTraceStep> Steps { get; private set; }

        public CandidateTrace()
        {
            CandidateId = "NONE";
            TriggerSource = "UNKNOWN";
            TriggerReason = "UNKNOWN";
            FirstSeenUtc = DateTime.MinValue;
            LastEvaluatedUtc = DateTime.MinValue;
            Steps = new List<CandidateTraceStep>();
        }
    }
}
