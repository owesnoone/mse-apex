namespace Apex.Domains.OutcomeLab
{
    public static class OutcomeSampleWriter
    {
        public static string ClassifySample(string source, bool realExchangeProof)
        {
            if (realExchangeProof)
                return "EXCHANGE_PROOF_SAMPLE";
            if (string.Equals(source, "MISSED_MAKER_ORDER", System.StringComparison.OrdinalIgnoreCase))
                return "ROUTE_MEMORY_SAMPLE";
            return "SHADOW_LEARNING_SAMPLE";
        }
    }
}
