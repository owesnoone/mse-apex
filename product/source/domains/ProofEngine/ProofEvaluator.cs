namespace Apex.Domains.ProofEngine
{
    public static class ProofEvaluator
    {
        public static string Classify(bool hasEntryFill, bool hasCloseFill, decimal realizedNet)
        {
            if (!hasEntryFill)
                return "PROOF_FAIL_ENTRY";
            if (!hasCloseFill)
                return "PROOF_FAIL_EXIT";
            if (realizedNet <= 0m)
                return "PROOF_FAIL_COST";
            return "PROOF_PASS";
        }

        public static string ClassifyExtended(
            bool hasEntryFill,
            bool hasCloseFill,
            decimal realizedNet,
            string expectedSide,
            string actualSide,
            decimal entrySlippageBps,
            decimal maxEntrySlippageBps,
            decimal holdMinutes,
            decimal expectedHoldMinutes)
        {
            if (!hasEntryFill)
                return "PROOF_FAIL_ENTRY";
            if (!hasCloseFill)
                return "PROOF_FAIL_EXIT";
            if (!string.IsNullOrEmpty(expectedSide) && !string.IsNullOrEmpty(actualSide)
                && !string.Equals(expectedSide, actualSide, System.StringComparison.OrdinalIgnoreCase))
                return "PROOF_FAIL_DIRECTION";
            if (maxEntrySlippageBps > 0m && entrySlippageBps > maxEntrySlippageBps)
                return "PROOF_FAIL_EXECUTION";
            if (expectedHoldMinutes > 0m && holdMinutes < expectedHoldMinutes * 0.10m)
                return "PROOF_FAIL_HOLD_TIME";
            if (realizedNet <= 0m)
                return "PROOF_FAIL_COST";
            return "PROOF_PASS";
        }
    }
}
