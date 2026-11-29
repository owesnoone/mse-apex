namespace Apex.Domains.MakerExecution
{
    public sealed class ReduceOnlyExitManager
    {
        public string Status { get; set; }
        public string Blocker { get; set; }

        public ReduceOnlyExitManager()
        {
            Status = "NO_REDUCE_ONLY_EXIT_ACTIVE";
            Blocker = "NONE";
        }
    }
}
