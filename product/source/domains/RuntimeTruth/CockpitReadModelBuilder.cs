namespace Apex.Domains.RuntimeTruth
{
    public static class CockpitReadModelBuilder
    {
        public static string ProjectCompact(RuntimeTruthModel truth)
        {
            if (truth == null)
                return "runtime_truth=NONE|blocker=NO_RUNTIME_TRUTH|next_action=WAIT_NEXT_KERNEL_CYCLE";
            return "runtime_truth=ONE_KERNEL"
                + "|owner=" + Safe(truth.CurrentOwner)
                + "|candidate_count=" + (truth.Candidates == null ? "0" : truth.Candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|trace_count=" + (truth.Traces == null ? "0" : truth.Traces.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|best=" + Safe(truth.BestCandidate == null ? "NONE" : truth.BestCandidate.Id)
                + "|blocker=" + Safe(truth.FinalBlocker)
                + "|gate_blocker=" + Safe(truth.GateBlocker)
                + "|next_action=" + Safe(truth.NextAction)
                + "|card=" + Safe(truth.DecisionCard == null ? "NONE" : truth.DecisionCard.Completeness)
                + "|card_missing=" + Safe(truth.DecisionCard == null ? "NONE" : truth.DecisionCard.MissingGroup)
                + "|precheck=" + Safe(truth.MakerPrecheck == null ? "NONE" : truth.MakerPrecheck.Verdict)
                + "|precheck_blocker=" + Safe(truth.MakerPrecheck == null ? "NONE" : truth.MakerPrecheck.Blocker)
                + "|intent=" + Safe(Apex.Domains.MakerExecution.MakerOrderExecutor.ValidateIntent(truth.TradeIntent))
                + "|mainnet_state=" + Safe(truth.MainnetState);
        }

        private static string Safe(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "NONE";
            return value.Replace("|", "_").Replace(";", "_").Replace("~", "_");
        }
    }
}
