using System;

namespace Apex.Domains.ExchangeClient
{
    public sealed class CappedParallelProofInput
    {
        public string CandidateEdgeId { get; set; }
        public string CandidateSymbol { get; set; }
        public string CandidateSide { get; set; }
        public string CandidateHorizon { get; set; }
        public string CandidateFamilyKey { get; set; }
        public string CandidateCorrelationKey { get; set; }
        public int ActiveProofCount { get; set; }
        public string ActiveProofEdges { get; set; }
        public decimal ActiveProofNotional { get; set; }
        public decimal CandidateNotional { get; set; }
        public decimal MaxTotalNotional { get; set; }
        public bool OppositeSideConflict { get; set; }
        public bool DuplicateHorizonClone { get; set; }
        public bool TotalNotionalCapPass { get; set; }
        public bool ActiveProofExitResolved { get; set; }
        public int MaxOpenProofs { get; set; }
        public bool ProofTruthClean { get; set; }
        public bool RiskBudgetPositive { get; set; }
        public bool RouteReady { get; set; }
        public bool EntryGatePass { get; set; }
    }

    public sealed class CappedParallelProofResult
    {
        public bool Allowed { get; set; }
        public string Blocker { get; set; }
        public int CapacityRemaining { get; set; }
        public string CorrelationCapState { get; set; }
        public string FamilyCapState { get; set; }
    }

    public sealed class CappedParallelProofService
    {
        private sealed class ActiveEdgeDetail
        {
            public string Symbol { get; set; }
            public string Side { get; set; }
            public string Horizon { get; set; }
            public string Family { get; set; }
            public string CorrelationKey { get; set; }
        }

        private static string GetBaseAssetFamily(string symbol)
        {
            if (string.IsNullOrEmpty(symbol) || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string upper = symbol.Trim().ToUpperInvariant();
            if (upper.EndsWith("USDT"))
                upper = upper.Substring(0, upper.Length - 4);
            else if (upper.EndsWith("BUSD"))
                upper = upper.Substring(0, upper.Length - 4);

            int i = 0;
            while (i < upper.Length && char.IsDigit(upper[i]))
            {
                i++;
            }
            if (i > 0 && i < upper.Length)
                upper = upper.Substring(i);

            if (string.Equals(upper, "B2", StringComparison.OrdinalIgnoreCase) || string.Equals(upper, "BTC", StringComparison.OrdinalIgnoreCase))
                return "BTC";
            if (string.Equals(upper, "E2", StringComparison.OrdinalIgnoreCase) || string.Equals(upper, "ETH", StringComparison.OrdinalIgnoreCase))
                return "ETH";

            return upper;
        }

        private static ActiveEdgeDetail ParseActiveEdge(string edgeId)
        {
            ActiveEdgeDetail detail = new ActiveEdgeDetail();
            detail.Symbol = "NONE";
            detail.Side = "NONE";
            detail.Horizon = "NONE";
            detail.Family = "NONE";
            detail.CorrelationKey = "NONE";

            if (string.IsNullOrEmpty(edgeId))
                return detail;

            string[] parts = edgeId.Split('_');
            if (parts.Length >= 2)
            {
                detail.Symbol = parts[0];
                detail.Side = parts[1];
                if (parts.Length >= 3)
                    detail.Horizon = parts[2];
                detail.Family = GetBaseAssetFamily(detail.Symbol);
                detail.CorrelationKey = detail.Family;
            }
            else
            {
                detail.Symbol = edgeId;
                detail.Family = GetBaseAssetFamily(edgeId);
                detail.CorrelationKey = detail.Family;
            }
            return detail;
        }

        public CappedParallelProofResult Evaluate(CappedParallelProofInput input)
        {
            var result = new CappedParallelProofResult();
            int max = input == null || input.MaxOpenProofs <= 0 ? 3 : input.MaxOpenProofs;
            int active = input == null ? 0 : Math.Max(0, input.ActiveProofCount);
            result.CapacityRemaining = Math.Max(0, max - active);
            result.CorrelationCapState = "NO_ACTIVE_PROOF_CORRELATION_CAP_AVAILABLE";
            result.FamilyCapState = "NO_ACTIVE_PROOF_FAMILY_CAP_AVAILABLE";

            if (input == null)
                return Block(result, "RISK_BUDGET_BLOCKED");
            if (active > 0 && !input.ActiveProofExitResolved)
                return Block(result, "ACTIVE_PROOF_EXIT_REPAIR_REQUIRED");
            if (!input.ProofTruthClean)
                return Block(result, "LOCAL_PROOF_STATE_NOT_RECONCILED");
            if (active >= max)
                return Block(result, "MAX_PARALLEL_PROOFS_REACHED");

            string candidateSymbol = Normalize(input.CandidateSymbol);
            string candidateSide = Normalize(input.CandidateSide);
            string candidateHorizon = Normalize(input.CandidateHorizon);
            string candidateFamily = Normalize(input.CandidateFamilyKey);
            if (IsNone(candidateFamily) && !IsNone(candidateSymbol))
            {
                candidateFamily = GetBaseAssetFamily(candidateSymbol);
            }
            else if (!IsNone(candidateFamily))
            {
                candidateFamily = GetBaseAssetFamily(candidateFamily);
            }
            string candidateCorrelation = Normalize(input.CandidateCorrelationKey);
            if (IsNone(candidateCorrelation) && !IsNone(candidateSymbol))
            {
                candidateCorrelation = candidateFamily;
            }
            else if (!IsNone(candidateCorrelation))
            {
                candidateCorrelation = GetBaseAssetFamily(candidateCorrelation);
            }
            string activeEdges = Normalize(input.ActiveProofEdges);

            var activeEdgeDetails = new System.Collections.Generic.List<ActiveEdgeDetail>();
            if (!IsNone(activeEdges))
            {
                string[] parts = activeEdges.Split(new char[] { '|', ';', ',', '~', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (string.Equals(part, "NONE", StringComparison.OrdinalIgnoreCase) || part.Length == 0)
                        continue;
                    activeEdgeDetails.Add(ParseActiveEdge(part));
                }
            }

            if (input.OppositeSideConflict)
            {
                result.CorrelationCapState = "OPPOSITE_SIDE_CONFLICT";
                return Block(result, "CORRELATION_CAP_BLOCKED");
            }
            foreach (var activeEdge in activeEdgeDetails)
            {
                if (string.Equals(activeEdge.Symbol, candidateSymbol, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(activeEdge.Side, candidateSide, StringComparison.OrdinalIgnoreCase))
                {
                    result.CorrelationCapState = "OPPOSITE_SIDE_CONFLICT";
                    return Block(result, "CORRELATION_CAP_BLOCKED");
                }
            }

            if (input.DuplicateHorizonClone)
            {
                result.CorrelationCapState = "DUPLICATE_HORIZON_CLONE";
                return Block(result, "CORRELATION_CAP_BLOCKED");
            }
            foreach (var activeEdge in activeEdgeDetails)
            {
                if (string.Equals(activeEdge.Symbol, candidateSymbol, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(activeEdge.Horizon, candidateHorizon, StringComparison.OrdinalIgnoreCase))
                {
                    result.CorrelationCapState = "DUPLICATE_HORIZON_CLONE";
                    return Block(result, "CORRELATION_CAP_BLOCKED");
                }
            }

            foreach (var activeEdge in activeEdgeDetails)
            {
                if (string.Equals(activeEdge.Symbol, candidateSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    return Block(result, "SYMBOL_PROOF_ALREADY_OPEN");
                }
            }

            if (!IsNone(candidateFamily))
            {
                foreach (var activeEdge in activeEdgeDetails)
                {
                    if (string.Equals(activeEdge.Family, candidateFamily, StringComparison.OrdinalIgnoreCase))
                    {
                        result.FamilyCapState = "FAMILY_PROOF_ALREADY_OPEN";
                        return Block(result, "FAMILY_PROOF_ALREADY_OPEN");
                    }
                }
            }

            if (!IsNone(candidateCorrelation))
            {
                foreach (var activeEdge in activeEdgeDetails)
                {
                    if (string.Equals(activeEdge.CorrelationKey, candidateCorrelation, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(activeEdge.Family, candidateCorrelation, StringComparison.OrdinalIgnoreCase))
                    {
                        result.CorrelationCapState = "CORRELATION_CAP_BLOCKED";
                        return Block(result, "CORRELATION_CAP_BLOCKED");
                    }
                }
            }

            if (!input.RiskBudgetPositive)
                return Block(result, "RISK_BUDGET_BLOCKED");
            if (!input.TotalNotionalCapPass && input.MaxTotalNotional > 0m)
                return Block(result, "RISK_BUDGET_BLOCKED");
            if (input.MaxTotalNotional > 0m && input.ActiveProofNotional + input.CandidateNotional > input.MaxTotalNotional)
                return Block(result, "RISK_BUDGET_BLOCKED");
            if (!input.EntryGatePass)
                return Block(result, "ENTRY_QUALITY_BLOCKED");
            if (!input.RouteReady)
                return Block(result, "ROUTE_DISABLED");

            result.Allowed = true;
            result.Blocker = "NONE";
            return result;
        }

        private static CappedParallelProofResult Block(CappedParallelProofResult result, string blocker)
        {
            result.Allowed = false;
            result.Blocker = string.IsNullOrWhiteSpace(blocker) ? "RISK_BUDGET_BLOCKED" : blocker;
            return result;
        }

        private static bool IsNone(string value)
        {
            string safe = Normalize(value);
            return safe.Length == 0 || string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "NONE" : value.Trim();
        }
    }
}
