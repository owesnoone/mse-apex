namespace Apex.Domains.OutcomeLab
{
    public static class LearningPolicyUpdater
    {
        public static string NextPolicyAction(string sampleClass)
        {
            if (string.Equals(sampleClass, "EXCHANGE_PROOF_SAMPLE", System.StringComparison.OrdinalIgnoreCase))
                return "UPDATE_CLEAN_PROOF_SCOREBOARD";
            if (string.Equals(sampleClass, "ROUTE_MEMORY_SAMPLE", System.StringComparison.OrdinalIgnoreCase))
                return "UPDATE_ROUTE_MEMORY";
            return "UPDATE_SHADOW_OUTCOME_LEDGER";
        }
    }
}
