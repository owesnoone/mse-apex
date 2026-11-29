namespace Apex.Domains.DecisionKernel
{
    public static class CandidateVectorPolicy
    {
        public const string Name = "GLOBAL_TYPED_VECTOR_POLICY";
        public const string SelectionOrder = "safety>route_style>policy>oos>typed_economics>filters>expected_net>mtc>cost_gap>maker_admission>liquidity";
        public static decimal MinFullyLoadedMoveToCostRatio 
        {
            get { return Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MinFullyLoadedMoveToCostRatio; }
        }
        private static System.Collections.Generic.Dictionary<string, decimal> expectedMoveFloors = new System.Collections.Generic.Dictionary<string, decimal>(System.StringComparer.OrdinalIgnoreCase);
        private static System.Collections.Generic.Dictionary<string, decimal> horizonExpectedMoveFloors = new System.Collections.Generic.Dictionary<string, decimal>(System.StringComparer.OrdinalIgnoreCase);
        private static decimal defaultExpectedMoveFloor = 15.0m;

        public static decimal GetExpectedMoveFloor(string horizon)
        {
            if (string.IsNullOrEmpty(horizon)) return defaultExpectedMoveFloor;
            decimal floor;
            if (horizonExpectedMoveFloors.TryGetValue(horizon, out floor)) return floor;
            return defaultExpectedMoveFloor;
        }

        public static void SetExpectedMoveFloor(string horizon, decimal value)
        {
            horizonExpectedMoveFloors[horizon] = value;
        }

        [System.ThreadStatic]
        private static System.Collections.Generic.Dictionary<string, decimal> volCache;

        [System.ThreadStatic]
        public static string ActiveProofEdges;

        public static void ClearCache()
        {
            if (volCache != null)
            {
                volCache.Clear();
            }
            ActiveProofEdges = null;
        }

        public static void Apply(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return;

            if (!candidate.IsPolicyApplied)
            {
                candidate.Symbol = KernelText.FirstNonNone(candidate.Symbol, "NONE").ToUpperInvariant();
                candidate.IdeaSide = KernelText.NormalizeSide(candidate.IdeaSide);
                candidate.ExecutableSide = KernelText.NormalizeSide(candidate.ExecutableSide);
                candidate.Horizon = ExecutionParams.NormalizeHorizonLabel(candidate.Horizon);
                candidate.Route = KernelText.FirstNonNone(candidate.Route, "USDT_MAKER");
                candidate.Style = KernelText.FirstNonNone(candidate.Style, "MAKER_POST_ONLY");
                candidate.Id = KernelText.BuildKey(candidate.Symbol, candidate.ExecutableSide, candidate.Horizon);
                candidate.IsPolicyApplied = true;
            }

            candidate.GateBlocker = KernelText.BuildGateBlocker(candidate);

            // Parallel Slot conflict checks: Duplicate Symbol, Opposite Side, Correlation, Family conflicts
            if (!string.IsNullOrEmpty(ActiveProofEdges) && !string.Equals(ActiveProofEdges, "NONE", System.StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = ActiveProofEdges.Split(new char[] { '|', ';', ',', '~', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                var activeEdgeDetails = new System.Collections.Generic.List<ActiveEdgeDetail>();
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (string.Equals(part, "NONE", System.StringComparison.OrdinalIgnoreCase) || part.Length == 0)
                        continue;
                    activeEdgeDetails.Add(ParseActiveEdge(part));
                }

                string candidateSymbol = candidate.Symbol ?? "NONE";
                string candidateSide = candidate.ExecutableSide ?? "NONE";
                string candidateHorizon = candidate.Horizon ?? "NONE";
                string candidateFamily = GetBaseAssetFamily(candidateSymbol);
                string candidateCorrelation = candidateFamily;

                foreach (var activeEdge in activeEdgeDetails)
                {
                    // 1. Same symbol checks
                    if (string.Equals(activeEdge.Symbol, candidateSymbol, System.StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.Equals(activeEdge.Side, candidateSide, System.StringComparison.OrdinalIgnoreCase))
                        {
                            candidate.GateBlocker = "CORRELATION_CAP_BLOCKED";
                            break;
                        }
                        else
                        {
                            candidate.GateBlocker = "SYMBOL_PROOF_ALREADY_OPEN";
                            break;
                        }
                    }

                    // 2. Family conflict check
                    if (!string.Equals(activeEdge.Family, "NONE", System.StringComparison.OrdinalIgnoreCase)
                        && string.Equals(activeEdge.Family, candidateFamily, System.StringComparison.OrdinalIgnoreCase))
                    {
                        candidate.GateBlocker = "FAMILY_PROOF_ALREADY_OPEN";
                        break;
                    }

                    // 3. Correlation conflict check
                    if (!string.Equals(activeEdge.CorrelationKey, "NONE", System.StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(activeEdge.CorrelationKey, candidateCorrelation, System.StringComparison.OrdinalIgnoreCase)
                            || string.Equals(activeEdge.Family, candidateCorrelation, System.StringComparison.OrdinalIgnoreCase)))
                    {
                        candidate.GateBlocker = "CORRELATION_CAP_BLOCKED";
                        break;
                    }
                }
            }

            // 1. Inventory Skew Limit Protection
            if (string.Equals(candidate.GateBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(ActiveProofEdges) && !string.Equals(ActiveProofEdges, "NONE", System.StringComparison.OrdinalIgnoreCase))
            {
                string[] tokens = ActiveProofEdges.Split(new[] { ',', '|', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                int longCount = 0;
                int shortCount = 0;
                for (int i = 0; i < tokens.Length; i++)
                {
                    string t = tokens[i].ToUpperInvariant();
                    if (t.Contains("_LONG") || t.Contains("_BUY")) longCount++;
                    else if (t.Contains("_SHORT") || t.Contains("_SELL")) shortCount++;
                }
                int totalCount = longCount + shortCount;
                if (totalCount > 0)
                {
                    double skew = (double)(longCount - shortCount) / totalCount;
                    double skewLimit = (double)Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.InventorySkewLimit;

                    bool isBlocked = false;
                    string side = candidate.ExecutableSide ?? "NONE";
                    if (side == "LONG" || side == "BUY")
                    {
                        if (skew >= skewLimit) isBlocked = true;
                    }
                    else if (side == "SHORT" || side == "SELL")
                    {
                        if (skew <= -skewLimit) isBlocked = true;
                    }

                    if (isBlocked)
                    {
                        candidate.GateBlocker = "INVENTORY_SKEW_LIMIT_EXCEEDED";
                    }
                }
            }

            candidate.SubmitAllowed = string.Equals(candidate.CurrentBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.GateBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase);
        }

        public static int LawfulTier(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return 0;
            if (candidate.ExposureVerdict != "FLAT_OR_NONE"
                && candidate.ExposureVerdict != "KNOWN_OWN_MANAGED")
                return 10;
            if (candidate.Route != "USDT_MAKER")
                return 20;
            if (candidate.Style != "MAKER_POST_ONLY")
                return 30;
            bool oosPass = true;
            if (!oosPass)
                return 40;
            if (candidate.IsPlaceholder
                || candidate.CurrentBlocker == "HORIZON_TYPED_ECONOMICS_MISSING")
                return 44;
            if (candidate.RiskSizingVerdict == "RISK_SIZE_NOT_DERIVABLE")
                return 45;
            if (candidate.ExchangeFilterStatus != "EXCHANGE_FILTERS_READY")
                return 46;
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)
                return 47;
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return 48;
            if (candidate.ExpectedNetBps <= 0m)
                return 50;

            decimal policyMidPrice = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            decimal policyAtrVal = 0m;
            string policyCacheKey = candidate.Symbol ?? "NONE";
            if (volCache != null && volCache.TryGetValue(policyCacheKey, out policyAtrVal))
            {
                // Use cached
            }
            else
            {
                policyAtrVal = policyMidPrice > 0m ? VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, policyMidPrice) : 0m;
                if (policyAtrVal <= 0m && policyMidPrice > 0m)
                {
                    policyAtrVal = VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, policyMidPrice);
                }
                if (volCache == null)
                {
                    volCache = new System.Collections.Generic.Dictionary<string, decimal>(System.StringComparer.OrdinalIgnoreCase);
                }
                volCache[policyCacheKey] = policyAtrVal;
            }
            bool policyIsLowVol = policyAtrVal < 15.0m;

            string regime = (candidate.Symbol != null && candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)
                ? MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon)
                : "UNKNOWN";
            bool isTrending = string.Equals(regime, "TRENDING_UP", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, "TRENDING_DOWN", System.StringComparison.OrdinalIgnoreCase);

            decimal effectiveMinMtc = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MinFullyLoadedMoveToCostRatio;
            if (policyIsLowVol && isTrending)
            {
                effectiveMinMtc = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MinFullyLoadedMoveToCostRatio * 0.5m;
            }
            if (candidate.MoveToCostRatio < effectiveMinMtc)
                return 60;

            decimal effectiveCostGap = candidate.CostGapBps;
            if (policyIsLowVol && isTrending && candidate.ExpectedNetBps > 0m && candidate.MoveToCostRatio >= effectiveMinMtc)
            {
                effectiveCostGap = 0m;
            }
            if (effectiveCostGap > 0m)
                return 70;

            decimal effectiveMinMakerFill = candidate.MinMakerFillAdmissionRequired;
            if (policyIsLowVol && isTrending)
            {
                effectiveMinMakerFill = candidate.MinMakerFillAdmissionRequired * 0.8m;
            }
            if (candidate.MakerFillAdmission < effectiveMinMakerFill)
                return 80;
            if (candidate.CurrentBlocker != "NONE")
                return 90;
            return 100;
        }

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
            if (string.IsNullOrEmpty(symbol) || string.Equals(symbol, "NONE", System.StringComparison.OrdinalIgnoreCase))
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

            if (string.Equals(upper, "B2", System.StringComparison.OrdinalIgnoreCase) || string.Equals(upper, "BTC", System.StringComparison.OrdinalIgnoreCase))
                return "BTC";
            if (string.Equals(upper, "E2", System.StringComparison.OrdinalIgnoreCase) || string.Equals(upper, "ETH", System.StringComparison.OrdinalIgnoreCase))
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
    }
}
