namespace Apex.Domains.ProofEngine
{
    public static class ProofTruthPublisher
    {
        public static string Project(ExchangeProofLifecycle proof)
        {
            if (proof == null)
                return "proof=NONE|status=NO_ACTIVE_PROOF|verdict=NONE";
            return "proof=" + Safe(proof.ProofId) + "|status=" + Safe(proof.Status) + "|verdict=" + Safe(proof.Verdict);
        }

        private static string Safe(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "NONE";
            return value.Replace("|", "_").Replace(";", "_").Replace("~", "_");
        }
    }
}
