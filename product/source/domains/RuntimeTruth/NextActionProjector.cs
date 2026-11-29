namespace Apex.Domains.RuntimeTruth
{
    public static class NextActionProjector
    {
        public static string Project(RuntimeTruthModel truth)
        {
            if (truth == null || string.IsNullOrWhiteSpace(truth.NextAction))
                return "WAIT_NEXT_KERNEL_CYCLE";
            return truth.NextAction;
        }
    }
}
