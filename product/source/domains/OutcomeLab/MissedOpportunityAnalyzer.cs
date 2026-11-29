namespace Apex.Domains.OutcomeLab
{
    public static class MissedOpportunityAnalyzer
    {
        public static string Classify(decimal expectedNetBps, bool makerWouldFill)
        {
            if (expectedNetBps > 0m && makerWouldFill)
                return "MISSED_POSITIVE_MAKER_WINDOW";
            if (expectedNetBps > 0m)
                return "MISSED_POSITIVE_SHADOW_WINDOW";
            return "NO_MISSED_EDGE";
        }
    }
}
