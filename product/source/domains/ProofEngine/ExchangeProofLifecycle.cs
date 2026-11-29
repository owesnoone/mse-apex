namespace Apex.Domains.ProofEngine
{
    public sealed class ExchangeProofLifecycle
    {
        public string ProofId { get; set; }
        public string ExchangeOrderId { get; set; }
        public string Status { get; set; }
        public string Verdict { get; set; }

        public ExchangeProofLifecycle()
        {
            ProofId = "NONE";
            ExchangeOrderId = "NONE";
            Status = "NO_ACTIVE_PROOF";
            Verdict = "NONE";
        }

        public bool HasRealProof()
        {
            return !string.IsNullOrWhiteSpace(ExchangeOrderId)
                && !string.Equals(ExchangeOrderId, "NONE", System.StringComparison.OrdinalIgnoreCase);
        }

        public static ExchangeProofLifecycle FromAcceptedOrder(string proofId, string orderId)
        {
            var lifecycle = new ExchangeProofLifecycle();
            lifecycle.ProofId = string.IsNullOrWhiteSpace(proofId) ? "NONE" : proofId;
            lifecycle.ExchangeOrderId = string.IsNullOrWhiteSpace(orderId) ? "NONE" : orderId;
            lifecycle.Status = lifecycle.HasRealProof() ? "ENTRY_ORDER_ACCEPTED" : "NO_ACTIVE_PROOF";
            lifecycle.Verdict = "NONE";
            return lifecycle;
        }

        public void MarkEntryFilled()
        {
            if (!HasRealProof())
            {
                Status = "NO_ACTIVE_PROOF";
                Verdict = "PROOF_FAIL_ENTRY";
                return;
            }
            Status = "ACTIVE_PROOF_ENTRY_FILLED";
            Verdict = "NONE";
        }

        public void MarkMissedMakerOrder()
        {
            Status = "ROUTE_MEMORY_MAKER_MISSED";
            Verdict = "NONE";
        }

        public void MarkCloseEvaluated(string verdict)
        {
            Status = "PROOF_EVALUATED";
            Verdict = string.IsNullOrWhiteSpace(verdict) ? "PROOF_FAIL_EXIT" : verdict;
        }

        public bool IsActiveProof()
        {
            return HasRealProof()
                && !string.Equals(Status, "PROOF_EVALUATED", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Status, "ROUTE_MEMORY_MAKER_MISSED", System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
