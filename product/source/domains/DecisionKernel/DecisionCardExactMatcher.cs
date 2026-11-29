using System.Collections.Generic;
using Apex.Domains.MakerExecution;

namespace Apex.Domains.DecisionKernel
{
    public sealed class DecisionCardExactMatchResult
    {
        public bool Passed { get; set; }
        public string Verdict { get; set; }
        public string FieldDiffs { get; set; }

        public DecisionCardExactMatchResult()
        {
            Verdict = "CARD_EXACT_MISMATCH";
            FieldDiffs = "UNKNOWN";
        }
    }

    public static class DecisionCardExactMatcher
    {
        public static DecisionCardExactMatchResult Match(DecisionCard card, MakerTradeIntent intent)
        {
            var result = new DecisionCardExactMatchResult();
            var diffs = new List<string>();
            if (card == null || intent == null)
            {
                result.FieldDiffs = "CARD_OR_INTENT_MISSING";
                return result;
            }
            if (!string.Equals(card.Completeness, "CARD_COMPLETE", System.StringComparison.OrdinalIgnoreCase))
            {
                result.Passed = false;
                result.Verdict = "CARD_INCOMPLETE_NON_EXECUTABLE";
                result.FieldDiffs = card.MissingGroup;
                return result;
            }
            if (!card.MakerPrecheckPass)
            {
                result.Passed = false;
                result.Verdict = "CARD_PRECHECK_FAILED";
                result.FieldDiffs = "MakerPrecheckPass";
                return result;
            }
            AddDiff(diffs, "symbol", card.Symbol, intent.Symbol);
            AddDiff(diffs, "side", card.ExecutableSide, intent.ExecutableSide);
            AddDiff(diffs, "horizon", card.Horizon, intent.Horizon);
            AddDiff(diffs, "route", card.Route, intent.Route);
            AddDiff(diffs, "style", card.Style, intent.Style);
            AddDiff(diffs, "entry_price", card.EntryLimitPrice, intent.EntryLimitPrice);
            AddDiff(diffs, "qty", card.Quantity, intent.Quantity);
            AddDiff(diffs, "size_usdt", card.SizeUsdt, intent.SizeUsdt);
            AddDiff(diffs, "leverage", card.Leverage, intent.Leverage);
            result.Passed = diffs.Count == 0;
            result.Verdict = result.Passed ? "CARD_EXACT_MATCH" : "CARD_EXACT_MISMATCH";
            result.FieldDiffs = result.Passed ? "NONE" : string.Join(",", diffs.ToArray());
            return result;
        }

        private static void AddDiff(List<string> diffs, string field, string left, string right)
        {
            if (!string.Equals(left, right, System.StringComparison.OrdinalIgnoreCase))
                diffs.Add(field);
        }

        private static void AddDiff(List<string> diffs, string field, decimal left, decimal right)
        {
            if (left != right)
                diffs.Add(field);
        }

        private static void AddDiff(List<string> diffs, string field, int left, int right)
        {
            if (left != right)
                diffs.Add(field);
        }
    }
}
