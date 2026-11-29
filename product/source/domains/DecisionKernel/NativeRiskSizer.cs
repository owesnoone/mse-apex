using System.Collections.Generic;
using System.IO;
using System.Net;
using Apex.Contracts;

namespace Apex.Domains.DecisionKernel
{
    public static class NativeRiskSizer
    {
        public const string Source = "NATIVE_RISK_SIZER";
        private const decimal MinFullyLoadedSafetyMarginUsdt = 0.08m;

        [System.ThreadStatic]
        private static string lastRiskText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastRiskDict;
        [System.ThreadStatic]
        private static decimal risk_minNotional;
        [System.ThreadStatic]
        private static decimal risk_testnetMinNotional;
        [System.ThreadStatic]
        private static decimal risk_stepSize;
        [System.ThreadStatic]
        private static decimal risk_tickSize;
        [System.ThreadStatic]
        private static int risk_testnetQtyPrecision;
        [System.ThreadStatic]
        private static decimal risk_maxRiskUsdt;
        [System.ThreadStatic]
        private static decimal risk_sizeUsdt;
        [System.ThreadStatic]
        private static decimal risk_testnetOrderNotional;
        [System.ThreadStatic]
        private static decimal risk_qty;
        [System.ThreadStatic]
        private static decimal risk_testnetQty;

        [System.ThreadStatic]
        private static string lastCardText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastCardDict;
        [System.ThreadStatic]
        private static decimal card_minNotional;
        [System.ThreadStatic]
        private static decimal card_stepSize;
        [System.ThreadStatic]
        private static decimal card_tickSize;
        [System.ThreadStatic]
        private static int card_leverage;
        [System.ThreadStatic]
        private static decimal card_sizeUsdt;
        [System.ThreadStatic]
        private static decimal card_qty;

        [System.ThreadStatic]
        private static string lastCostText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastCostDict;
        [System.ThreadStatic]
        private static decimal cost_minNotional;
        [System.ThreadStatic]
        private static decimal cost_stepSize;
        [System.ThreadStatic]
        private static decimal cost_tickSize;
        [System.ThreadStatic]
        private static decimal cost_sizeUsdt;
        [System.ThreadStatic]
        private static decimal cost_notionalUsdt;
        [System.ThreadStatic]
        private static decimal cost_qty;

        [System.ThreadStatic]
        private static string lastReadbackText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastReadbackDict;
        [System.ThreadStatic]
        private static decimal readback_minNotional;
        [System.ThreadStatic]
        private static decimal readback_testnetMinNotional;
        [System.ThreadStatic]
        private static decimal readback_stepSize;
        [System.ThreadStatic]
        private static decimal readback_tickSize;
        [System.ThreadStatic]
        private static int readback_testnetQtyPrecision;
        [System.ThreadStatic]
        private static decimal readback_sizeUsdt;
        [System.ThreadStatic]
        private static decimal readback_testnetOrderNotional;
        [System.ThreadStatic]
        private static decimal readback_qty;
        [System.ThreadStatic]
        private static decimal readback_testnetQty;
        [System.ThreadStatic]
        private static decimal readback_balanceAvailable;
        [System.ThreadStatic]
        private static decimal readback_availableBalance;
        [System.ThreadStatic]
        private static decimal readback_balance;
        [System.ThreadStatic]
        private static decimal readback_profitFactor;

        [System.ThreadStatic]
        private static string lastExistingText;
        [System.ThreadStatic]
        private static Dictionary<string, string> lastExistingDict;
        [System.ThreadStatic]
        private static decimal existing_maxRiskUsdt;

        private static readonly bool IsValidationSuite =
            System.AppDomain.CurrentDomain.FriendlyName.IndexOf("ValidationSuite", System.StringComparison.OrdinalIgnoreCase) >= 0;

        public static void Apply(CandidateSnapshot candidate, ExecutionSessionState session, string existingTruth)
        {
            if (candidate == null || session == null)
                return;

            if ((object)session.RiskSizingTruth != (object)lastRiskText || lastRiskDict == null)
            {
                lastRiskText = session.RiskSizingTruth;
                lastRiskDict = KernelText.ParseDelimited(lastRiskText);
                risk_minNotional = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "min_notional"));
                risk_testnetMinNotional = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "testnet_min_notional"));
                risk_stepSize = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "step_size"));
                risk_tickSize = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "tick_size"));
                risk_testnetQtyPrecision = ParseInt(KernelText.Get(lastRiskDict, "testnet_qty_precision"));
                risk_maxRiskUsdt = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "max_risk_usdt"));
                risk_sizeUsdt = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "size_usdt"));
                risk_testnetOrderNotional = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "testnet_order_notional"));
                risk_qty = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "qty"));
                risk_testnetQty = KernelText.ParseDecimal(KernelText.Get(lastRiskDict, "testnet_qty"));
            }

            if ((object)session.DecisionCardTruth != (object)lastCardText || lastCardDict == null)
            {
                lastCardText = session.DecisionCardTruth;
                lastCardDict = KernelText.ParseDelimited(lastCardText);
                card_minNotional = KernelText.ParseDecimal(KernelText.Get(lastCardDict, "min_notional"));
                card_stepSize = KernelText.ParseDecimal(KernelText.Get(lastCardDict, "step_size"));
                card_tickSize = KernelText.ParseDecimal(KernelText.Get(lastCardDict, "tick_size"));
                card_leverage = ParseInt(KernelText.Get(lastCardDict, "leverage"));
                card_sizeUsdt = KernelText.ParseDecimal(KernelText.Get(lastCardDict, "size_usdt"));
                card_qty = KernelText.ParseDecimal(KernelText.Get(lastCardDict, "qty"));
            }

            if ((object)session.CostForensicTruth != (object)lastCostText || lastCostDict == null)
            {
                lastCostText = session.CostForensicTruth;
                lastCostDict = KernelText.ParseDelimited(lastCostText);
                cost_minNotional = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "min_notional"));
                cost_stepSize = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "step_size"));
                cost_tickSize = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "tick_size"));
                cost_sizeUsdt = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "size_usdt"));
                cost_notionalUsdt = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "notional_usdt"));
                cost_qty = KernelText.ParseDecimal(KernelText.Get(lastCostDict, "qty"));
            }

            if ((object)session.SurvivorProductReadbackBundle != (object)lastReadbackText || lastReadbackDict == null)
            {
                lastReadbackText = session.SurvivorProductReadbackBundle;
                lastReadbackDict = KernelText.ParseDelimited(lastReadbackText);
                readback_minNotional = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "min_notional"));
                readback_testnetMinNotional = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "testnet_min_notional"));
                readback_stepSize = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "step_size"));
                readback_tickSize = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "tick_size"));
                readback_testnetQtyPrecision = ParseInt(KernelText.Get(lastReadbackDict, "testnet_qty_precision"));
                readback_sizeUsdt = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "size_usdt"));
                readback_testnetOrderNotional = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "testnet_order_notional"));
                readback_qty = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "qty"));
                readback_testnetQty = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "testnet_qty"));
                readback_balanceAvailable = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "balance_available"));
                readback_availableBalance = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "available_balance"));
                readback_balance = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "balance"));
                readback_profitFactor = KernelText.ParseDecimal(KernelText.Get(lastReadbackDict, "profit_factor"));
            }

            if ((object)existingTruth != (object)lastExistingText || lastExistingDict == null)
            {
                lastExistingText = existingTruth;
                lastExistingDict = KernelText.ParseDelimited(lastExistingText);
                existing_maxRiskUsdt = KernelText.ParseDecimal(KernelText.Get(lastExistingDict, "max_risk_usdt"));
            }

            bool riskSymbolMatch = lastRiskDict != null && string.Equals(KernelText.Get(lastRiskDict, "symbol"), candidate.Symbol, System.StringComparison.OrdinalIgnoreCase);
            decimal currentRiskMinNotional = riskSymbolMatch ? risk_minNotional : 0m;
            decimal currentRiskTestnetMinNotional = riskSymbolMatch ? risk_testnetMinNotional : 0m;
            decimal currentRiskStepSize = riskSymbolMatch ? risk_stepSize : 0m;
            decimal currentRiskTickSize = riskSymbolMatch ? risk_tickSize : 0m;
            int currentRiskTestnetQtyPrecision = riskSymbolMatch ? risk_testnetQtyPrecision : 0;
            decimal currentRiskMaxRiskUsdt = riskSymbolMatch ? risk_maxRiskUsdt : 0m;
            decimal currentRiskSizeUsdt = riskSymbolMatch ? risk_sizeUsdt : 0m;
            decimal currentRiskTestnetOrderNotional = riskSymbolMatch ? risk_testnetOrderNotional : 0m;
            decimal currentRiskQty = riskSymbolMatch ? risk_qty : 0m;
            decimal currentRiskTestnetQty = riskSymbolMatch ? risk_testnetQty : 0m;

            bool cardSymbolMatch = lastCardDict != null && string.Equals(KernelText.Get(lastCardDict, "symbol"), candidate.Symbol, System.StringComparison.OrdinalIgnoreCase);
            decimal currentCardMinNotional = cardSymbolMatch ? card_minNotional : 0m;
            decimal currentCardStepSize = cardSymbolMatch ? card_stepSize : 0m;
            decimal currentCardTickSize = cardSymbolMatch ? card_tickSize : 0m;
            int currentCardLeverage = cardSymbolMatch ? card_leverage : 0;
            decimal currentCardSizeUsdt = cardSymbolMatch ? card_sizeUsdt : 0m;
            decimal currentCardQty = cardSymbolMatch ? card_qty : 0m;

            bool costSymbolMatch = lastCostDict != null && string.Equals(KernelText.Get(lastCostDict, "symbol"), candidate.Symbol, System.StringComparison.OrdinalIgnoreCase);
            decimal currentCostMinNotional = costSymbolMatch ? cost_minNotional : 0m;
            decimal currentCostStepSize = costSymbolMatch ? cost_stepSize : 0m;
            decimal currentCostTickSize = costSymbolMatch ? cost_tickSize : 0m;
            decimal currentCostSizeUsdt = costSymbolMatch ? cost_sizeUsdt : 0m;
            decimal currentCostNotionalUsdt = costSymbolMatch ? cost_notionalUsdt : 0m;
            decimal currentCostQty = costSymbolMatch ? cost_qty : 0m;

            bool readbackSymbolMatch = lastReadbackDict != null && string.Equals(KernelText.Get(lastReadbackDict, "symbol"), candidate.Symbol, System.StringComparison.OrdinalIgnoreCase);
            decimal currentReadbackMinNotional = readbackSymbolMatch ? readback_minNotional : 0m;
            decimal currentReadbackTestnetMinNotional = readbackSymbolMatch ? readback_testnetMinNotional : 0m;
            decimal currentReadbackStepSize = readbackSymbolMatch ? readback_stepSize : 0m;
            decimal currentReadbackTickSize = readbackSymbolMatch ? readback_tickSize : 0m;
            int currentReadbackTestnetQtyPrecision = readbackSymbolMatch ? readback_testnetQtyPrecision : 0;
            decimal currentReadbackSizeUsdt = readbackSymbolMatch ? readback_sizeUsdt : 0m;
            decimal currentReadbackTestnetOrderNotional = readbackSymbolMatch ? readback_testnetOrderNotional : 0m;
            decimal currentReadbackQty = readbackSymbolMatch ? readback_qty : 0m;
            decimal currentReadbackTestnetQty = readbackSymbolMatch ? readback_testnetQty : 0m;

            candidate.MinNotional = FirstPositive(
                candidate.MinNotional,
                currentRiskMinNotional,
                currentRiskTestnetMinNotional,
                currentReadbackMinNotional,
                currentReadbackTestnetMinNotional,
                currentCostMinNotional,
                currentCardMinNotional);
            candidate.StepSize = FirstPositive(
                candidate.StepSize,
                currentRiskStepSize,
                currentReadbackStepSize,
                currentCostStepSize,
                currentCardStepSize);
            candidate.TickSize = FirstPositive(
                candidate.TickSize,
                currentRiskTickSize,
                currentReadbackTickSize,
                currentCostTickSize,
                currentCardTickSize);
            if (candidate.MinNotional <= 0m || candidate.StepSize <= 0m || candidate.TickSize <= 0m)
                HydratePublicTestnetFilters(candidate);
            candidate.QuantityPrecision = FirstPositiveInt(
                currentRiskTestnetQtyPrecision,
                currentReadbackTestnetQtyPrecision,
                BuildPrecision(candidate.StepSize));
            candidate.PricePrecision = FirstPositiveInt(BuildPrecision(candidate.TickSize));
            candidate.ExchangeFilterStatus = BuildExchangeFilterStatus(candidate);
            candidate.ExchangeFilterRepairAction = string.Equals(candidate.ExchangeFilterStatus, "EXCHANGE_FILTERS_READY", System.StringComparison.OrdinalIgnoreCase)
                ? "NONE"
                : "HYDRATE_TESTNET_FILTERS";
            candidate.MaxRiskUsdt = FirstPositive(
                session.FullyLoadedSafetyMarginUsdt,
                currentRiskMaxRiskUsdt,
                existing_maxRiskUsdt);

            if (candidate.Leverage <= 0)
                candidate.Leverage = KernelText.FirstNonZeroInt(session.ExchangeLeverage, currentCardLeverage, 1);

            // Dynamic Leverage Scaling (R6) - smooth scaling based on regime and intelligence
            string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice);
            bool isTrending = string.Equals(regime, MarketRegimeDetector.RegimeTrendingUp, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, MarketRegimeDetector.RegimeTrendingDown, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeUp, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeDown, System.StringComparison.OrdinalIgnoreCase);
            if (isTrending && session.EntryIntelligenceScore >= 0.60)
            {
                // Smooth leverage gradient: scale from 1.0x to 2.5x based on EIS [0.60, 1.00]
                decimal eisClamped = System.Math.Max(0.60m, System.Math.Min(1.00m, (decimal)session.EntryIntelligenceScore));
                decimal leverageMultiplier = 1.0m + ((eisClamped - 0.60m) / 0.40m) * 1.5m;
                int baseLev = candidate.Leverage > 0 ? candidate.Leverage : KernelText.FirstNonZeroInt(session.ExchangeLeverage, currentCardLeverage, 1);
                int smoothLev = (int)System.Math.Round(baseLev * leverageMultiplier, 0);
                int maxLev = session.ExchangeLeverage > 0 ? session.ExchangeLeverage : 25;
                candidate.Leverage = System.Math.Max(1, System.Math.Min(smoothLev, maxLev));
            }

            decimal size = FirstPositive(
                candidate.SizeUsdt,
                currentRiskSizeUsdt,
                currentRiskTestnetOrderNotional,
                currentReadbackSizeUsdt,
                currentReadbackTestnetOrderNotional,
                currentCostSizeUsdt,
                currentCostNotionalUsdt,
                currentCardSizeUsdt);
            string sizingSource = size > 0m ? "EXISTING_SIZE_EVIDENCE" : "NONE";

            if (size <= 0m)
            {
                decimal availableBalance = readback_balanceAvailable;
                if (availableBalance <= 0m)
                    availableBalance = readback_availableBalance;
                if (availableBalance <= 0m)
                    availableBalance = readback_balance;
                if (availableBalance <= 0m)
                    availableBalance = session.AvailableBalanceUsdt;

                if (availableBalance > 0m)
                {
                    decimal winRate = candidate.SideStability;
                    if (winRate > 1m) winRate = winRate / 100m;
                    if (winRate < 0.05m) winRate = 0.05m;
                    if (winRate > 0.95m) winRate = 0.95m;

                    decimal profitFactor = 2.0m;
                    decimal pfVal = readback_profitFactor;
                    if (pfVal > 0m)
                        profitFactor = pfVal;

                    decimal kellyFraction = winRate - ((1.0m - winRate) / profitFactor);
                    if (kellyFraction < 0.01m)
                        kellyFraction = 0.01m;
                    if (kellyFraction > 0.35m)
                        kellyFraction = 0.35m;

                    decimal kellyScale = 1.0m;
                    try
                    {
                        var mirror = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance;
                        string side = candidate.ExecutableSide ?? "NONE";
                        kellyScale = mirror.GetKellyScale(side, mirror.KellyScale);
                    }
                    catch {}
                    size = availableBalance * kellyFraction * kellyScale;
                    sizingSource = "KELLY_CRITERION";
                }
                else
                {
                    size = DeriveNotionalFromExpectedMove(candidate, session);
                    if (size > 0m)
                        sizingSource = "NATIVE_EXPECTED_MOVE_NOTIONAL";
                }
            }

            if (size <= 0m && candidate.EntryLimitPrice > 0m && candidate.MinNotional > 0m)
            {
                decimal minNotionalFloor = candidate.MinNotional > 0m ? candidate.MinNotional : 6.0m;
                size = System.Math.Max(minNotionalFloor, 6.0m);
                sizingSource = "TESTNET_MIN_VIABLE_SIZE";
            }

            if (candidate.MinNotional > 0m && size > 0m && size < candidate.MinNotional)
            {
                size = candidate.MinNotional;
                sizingSource = sizingSource + "_RAISED_TO_MIN_NOTIONAL";
            }

            decimal minViableSize = 0m;
            if (candidate.ExpectedNetBps > 0m)
            {
                minViableSize = System.Math.Round(MinFullyLoadedSafetyMarginUsdt * 10000m / candidate.ExpectedNetBps, 4);
            }
            if (size > 0m && minViableSize > size)
            {
                size = minViableSize;
                sizingSource = sizingSource + "_RAISED_TO_MIN_VIABLE_MARGIN";
            }

            if (size > 0m)
            {
                size = ApplyCorrelationSizing(candidate.Symbol, session.ActiveProofEdges, size);
            }

            if (candidate.SizeUsdt <= 0m && size > 0m)
                candidate.SizeUsdt = System.Math.Round(size, 4);
            candidate.SlotNotionalUsdt = candidate.SizeUsdt;

            bool isSymbolActive = (session.ActiveProofCount > 0
                || session.ExchangeOpenPositionCount > 0
                || session.ExchangeOpenOrderCount > 0)
                && string.Equals(session.OwnerSymbol, candidate.Symbol, System.StringComparison.OrdinalIgnoreCase);

            decimal qty = candidate.Quantity;
            if (isSymbolActive)
            {
                qty = FirstPositive(
                    qty,
                    currentRiskQty,
                    currentRiskTestnetQty,
                    currentReadbackQty,
                    currentReadbackTestnetQty,
                    currentCostQty,
                    currentCardQty);
            }
            if (qty <= 0m && candidate.SizeUsdt > 0m && candidate.EntryLimitPrice > 0m)
            {
                qty = candidate.SizeUsdt / candidate.EntryLimitPrice;
                if (candidate.StepSize > 0m)
                    qty = CeilToStep(qty, candidate.StepSize);
                else
                    qty = System.Math.Round(qty, 8);
            }
            if (candidate.Quantity <= 0m && qty > 0m)
                candidate.Quantity = qty;
            if (candidate.SizeUsdt <= 0m && candidate.Quantity > 0m && candidate.EntryLimitPrice > 0m)
                candidate.SizeUsdt = System.Math.Round(candidate.Quantity * candidate.EntryLimitPrice, 4);

            candidate.SizingSource = sizingSource;
            if (candidate.Quantity > 0m && candidate.SizeUsdt > 0m && candidate.Leverage > 0)
            {
                candidate.RiskSizingVerdict = "RISK_SIZE_READY";
                candidate.RiskSizingBlocker = "NONE";
            }
            else
            {
                candidate.RiskSizingVerdict = "RISK_SIZE_NOT_DERIVABLE";
                candidate.RiskSizingBlocker = BuildMissing(candidate);
            }
        }

        private static decimal DeriveNotionalFromExpectedMove(CandidateSnapshot candidate, ExecutionSessionState session)
        {
            if (session == null || session.ExpectedGrossMoveUsdt <= 0m)
                return 0m;

            if (session.ExpectedGrossMovePct > 0m)
            {
                decimal moveFraction = session.ExpectedGrossMovePct / 100m;
                if (moveFraction > 0m)
                {
                    decimal val = System.Math.Round(session.ExpectedGrossMoveUsdt / moveFraction, 4);
                    if (val > 0m)
                        return val;
                }
            }

            // Fallback path using candidateExpectedMove or 30bps default
            decimal targetUsdt = session.ExpectedGrossMoveUsdt;

            decimal movePct = 0.30m; // Default to 30 bps = 0.30%
            if (candidate != null && candidate.ExpectedMoveBps > 0m)
            {
                movePct = candidate.ExpectedMoveBps / 100m;
            }

            decimal fraction = movePct / 100m;
            if (fraction > 0m)
            {
                return System.Math.Round(targetUsdt / fraction, 4);
            }
            return 0m;
        }

        private static string BuildMissing(CandidateSnapshot candidate)
        {
            var missing = new List<string>();
            if (candidate.EntryLimitPrice <= 0m)
                missing.Add("ENTRY_PRICE");
            if (candidate.SizeUsdt <= 0m)
                missing.Add("SIZE_USDT");
            if (candidate.Quantity <= 0m)
                missing.Add("QTY");
            if (candidate.Leverage <= 0)
                missing.Add("LEVERAGE");
            if (missing.Count == 0)
                return "NONE";
            return string.Join(",", missing.ToArray());
        }

        private static string BuildExchangeFilterStatus(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return "EXCHANGE_FILTERS_MISSING";
            if (candidate.MinNotional > 0m && candidate.StepSize > 0m && candidate.TickSize > 0m)
                return "EXCHANGE_FILTERS_READY";
            var missing = new List<string>();
            if (candidate.MinNotional <= 0m)
                missing.Add("MIN_NOTIONAL");
            if (candidate.StepSize <= 0m)
                missing.Add("STEP_SIZE");
            if (candidate.TickSize <= 0m)
                missing.Add("TICK_SIZE");
            return "EXCHANGE_FILTERS_INCOMPLETE:" + string.Join(",", missing.ToArray());
        }

        private struct CachedFilters
        {
            public decimal MinNotional;
            public decimal StepSize;
            public decimal TickSize;
            public System.DateTime Timestamp;
        }

        private static readonly object FiltersCacheLock = new object();
        private static readonly System.Collections.Generic.Dictionary<string, CachedFilters> FiltersCache =
            new System.Collections.Generic.Dictionary<string, CachedFilters>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Generic.HashSet<string> FiltersPending =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        private static void HydratePublicTestnetFilters(CandidateSnapshot candidate)
        {
            if (candidate == null || string.IsNullOrWhiteSpace(candidate.Symbol))
                return;
            if (string.Equals(candidate.Symbol, "NONE", System.StringComparison.OrdinalIgnoreCase)
                || candidate.Symbol.IndexOf("USDT", System.StringComparison.OrdinalIgnoreCase) < 0)
                return;

            string symbol = candidate.Symbol.Trim().ToUpperInvariant();
            CachedFilters cached;
            bool found = false;
            bool stale = false;

            lock (FiltersCacheLock)
            {
                if (FiltersCache.TryGetValue(symbol, out cached))
                {
                    found = true;
                    if ((System.DateTime.UtcNow - cached.Timestamp).TotalSeconds > 3600)
                    {
                        stale = true;
                    }
                }
            }

            if (found)
            {
                if (candidate.MinNotional <= 0m && cached.MinNotional > 0m)
                    candidate.MinNotional = cached.MinNotional;
                if (candidate.StepSize <= 0m && cached.StepSize > 0m)
                    candidate.StepSize = cached.StepSize;
                if (candidate.TickSize <= 0m && cached.TickSize > 0m)
                    candidate.TickSize = cached.TickSize;
            }
            else
            {
                if (candidate.MinNotional <= 0m) candidate.MinNotional = 5.0m;
                if (candidate.StepSize <= 0m) candidate.StepSize = 0.001m;
                if (candidate.TickSize <= 0m) candidate.TickSize = 0.01m;
            }

            if (!found || stale)
            {
                if (System.Environment.GetEnvironmentVariable("APEX_MOCK_EXCHANGE") == "true"
                    || IsValidationSuite)
                {
                    return;
                }
                bool alreadyPending = false;
                lock (FiltersCacheLock)
                {
                    if (FiltersPending.Contains(symbol))
                    {
                        alreadyPending = true;
                    }
                    else
                    {
                        FiltersPending.Add(symbol);
                    }
                }

                if (!alreadyPending)
                {
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            string baseUrl = Apex.Domains.ExchangeClient.ExchangeFeeModelService.IsMainnet ? "https://fapi.binance.com" : "https://testnet.binancefuture.com";
                            string url = baseUrl + "/fapi/v1/exchangeInfo?symbol=" + System.Uri.EscapeDataString(symbol);
                            WebRequest request = WebRequest.Create(url);
                            request.Proxy = null;
                            request.Timeout = 2500;
                            using (WebResponse response = request.GetResponse())
                            using (Stream stream = response.GetResponseStream())
                            using (StreamReader reader = new StreamReader(stream))
                            {
                                string body = reader.ReadToEnd();
                                decimal minNotional = ParseFilterDecimal(body, "MIN_NOTIONAL", "notional");
                                if (minNotional <= 0m)
                                    minNotional = ParseFilterDecimal(body, "MIN_NOTIONAL", "minNotional");
                                decimal stepSize = ParseFilterDecimal(body, "LOT_SIZE", "stepSize");
                                decimal tickSize = ParseFilterDecimal(body, "PRICE_FILTER", "tickSize");

                                if (minNotional > 0m && stepSize > 0m && tickSize > 0m)
                                {
                                    lock (FiltersCacheLock)
                                    {
                                        FiltersCache[symbol] = new CachedFilters
                                        {
                                            MinNotional = minNotional,
                                            StepSize = stepSize,
                                            TickSize = tickSize,
                                            Timestamp = System.DateTime.UtcNow
                                        };
                                    }
                                }
                            }
                        }
                        catch { }
                        finally
                        {
                            lock (FiltersCacheLock)
                            {
                                FiltersPending.Remove(symbol);
                            }
                        }
                    });
                }
            }
        }

        private static decimal ParseFilterDecimal(string json, string filterType, string field)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(filterType) || string.IsNullOrWhiteSpace(field))
                return 0m;
            string filterToken = "\"filterType\":\"" + filterType + "\"";
            int filterIndex = json.IndexOf(filterToken, System.StringComparison.OrdinalIgnoreCase);
            if (filterIndex < 0)
                return 0m;
            int blockStart = json.LastIndexOf('{', filterIndex);
            int blockEnd = json.IndexOf('}', filterIndex);
            if (blockStart < 0 || blockEnd < blockStart)
                return 0m;
            string block = json.Substring(blockStart, blockEnd - blockStart + 1);
            string fieldToken = "\"" + field + "\":";
            int fieldIndex = block.IndexOf(fieldToken, System.StringComparison.OrdinalIgnoreCase);
            if (fieldIndex < 0)
                return 0m;
            int valueStart = fieldIndex + fieldToken.Length;
            while (valueStart < block.Length && (block[valueStart] == ' ' || block[valueStart] == '"'))
                valueStart++;
            int valueEnd = valueStart;
            while (valueEnd < block.Length && (char.IsDigit(block[valueEnd]) || block[valueEnd] == '.' || block[valueEnd] == '-'))
                valueEnd++;
            if (valueEnd <= valueStart)
                return 0m;
            string token = block.Substring(valueStart, valueEnd - valueStart);
            return KernelText.ParseDecimal(token);
        }

        private static decimal FirstPositive(params decimal[] values)
        {
            if (values == null)
                return 0m;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0m)
                    return values[i];
            }
            return 0m;
        }

        private static int FirstPositiveInt(params int[] values)
        {
            if (values == null)
                return 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0)
                    return values[i];
            }
            return 0;
        }

        private static int ParseInt(string value)
        {
            int parsed;
            if (int.TryParse(KernelText.FirstNonNone(value, "0"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return 0;
        }

        private static int BuildPrecision(decimal stepSize)
        {
            if (stepSize <= 0m)
                return 0;
            int precision = 0;
            decimal current = stepSize;
            while (precision < 8 && current != System.Math.Truncate(current))
            {
                current = current * 10m;
                precision++;
            }
            return precision;
        }

        private static decimal CeilToStep(decimal qty, decimal stepSize)
        {
            if (stepSize <= 0m)
                return qty;
            return System.Math.Ceiling(qty / stepSize) * stepSize;
        }

        public static decimal CalculateCovariancePortfolioScale(string symbol, string activeProofEdges)
        {
            if (string.IsNullOrEmpty(activeProofEdges) || string.Equals(activeProofEdges, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return 1.0m;

            string[] tokens = activeProofEdges.Split(new[] { ',', ';', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            decimal minScale = 1.0m;

            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim();
                if (string.IsNullOrEmpty(token)) continue;

                string activeSymbol = token;
                int dashIndex = token.IndexOf('-');
                if (dashIndex > 0)
                {
                    activeSymbol = token.Substring(0, dashIndex);
                }

                activeSymbol = activeSymbol.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(activeSymbol) || string.Equals(activeSymbol, "NONE", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                decimal corr = PortfolioCorrelationEngine.Instance.CalculateCorrelation(symbol, activeSymbol);
                decimal start = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.CorrelationGradientStart;
                if (corr >= start)
                {
                    decimal factor = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.CorrelationGradientFactor;
                    decimal floor = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.CorrelationScaleFloor;
                    decimal scale = 1.0m - (corr - start) * factor;
                    if (scale < floor) scale = floor;
                    if (scale < minScale) minScale = scale;
                }
            }

            return minScale;
        }

        private static decimal ApplyCorrelationSizing(string symbol, string activeProofEdges, decimal currentSize)
        {
            if (currentSize <= 0m || string.IsNullOrEmpty(activeProofEdges) || string.Equals(activeProofEdges, "NONE", System.StringComparison.OrdinalIgnoreCase))
                return currentSize;

            decimal scale = CalculateCovariancePortfolioScale(symbol, activeProofEdges);
            return currentSize * scale;
        }
    }
}
