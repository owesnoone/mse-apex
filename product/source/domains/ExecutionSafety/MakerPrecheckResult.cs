namespace Apex.Domains.ExecutionSafety
{
    public sealed class MakerPrecheckResult
    {
        public bool Passed { get; set; }
        public string Verdict { get; set; }
        public string Blocker { get; set; }
        public string Detail { get; set; }

        public MakerPrecheckResult()
        {
            Verdict = "FAST_MAKER_PRECHECK_NOT_EVALUATED";
            Blocker = "NONE";
            Detail = "NONE";
        }
    }
}
