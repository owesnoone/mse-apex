using System;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.MakerExecution
{
    public static class AdaptiveMakerChaser
    {
        [ThreadStatic]
        private static char[] tl_chaseIdBuffer;

        public static bool TryChase(ExecutionSessionState session, UnifiedExchangeClient client, BinanceOrderResult order, string symbol, int ageSec)
        {
            if (session == null || client == null || order == null)
                return false;



            decimal mirroredVpin = 0m;
            decimal mirroredDecay = 0m;
            if (LocalL2BookMirror.Instance.TryGetVpinAndDecay(symbol, out mirroredVpin, out mirroredDecay))
            {
                decimal vpinThreshold = 0.70m;
                decimal decayThreshold = 0.40m;
                LocalL2BookMirror.Instance.GetDynamicVpinAndDecayThresholds(symbol, out vpinThreshold, out decayThreshold);

                bool isVpinToxic = mirroredVpin > vpinThreshold;
                bool isDecayToxic = mirroredDecay > decayThreshold;

                if (isVpinToxic || isDecayToxic)
                {
                    client.CancelOrder(symbol, order.OrderId);

                    if (isVpinToxic)
                    {
                        Console.WriteLine("CHASER_RETREAT_VPIN_HIGH");
                    }
                    else
                    {
                        Console.WriteLine("CHASER_RETREAT_DECAY_HIGH");
                    }

                    session.SessionStatus = "CLOSED";
                    session.CloseReason = isVpinToxic ? "CHASER_RETREAT_VPIN_HIGH" : "CHASER_RETREAT_DECAY_HIGH";
                    session.SessionClosedAtUtc = DateTime.UtcNow.ToString("o");
                    session.ExactBlocker = isVpinToxic ? "CHASER_RETREAT_VPIN_HIGH" : "CHASER_RETREAT_DECAY_HIGH";

                    session.BuyOrderId = 0;
                    session.BuyClientOrderId = string.Empty;
                    session.BuyStatus = "CANCELED";
                    session.BuyExecutedQty = 0m;
                    session.BuyAvgPrice = 0m;
                    session.BuyQuoteQty = 0m;
                    session.BuyPlacedAtUtc = string.Empty;
                    session.BuyFilledAtUtc = string.Empty;

                    session.EntryOrderId = 0;
                    session.EntryClientOrderId = string.Empty;

                    return true;
                }
            }

            if (session.SideConfidence < 0.90m)
                return false;

            decimal bid, ask;
            if (!LocalL2BookMirror.Instance.TryGetBook(symbol, out bid, out ask) || bid <= 0m || ask <= 0m)
                return false;

            decimal mid = (bid + ask) / 2m;
            decimal volBps = VolatilityEngine.Instance.GetAtrBps(symbol, mid);
            if (volBps <= 0m)
            {
                volBps = VolatilityEngine.Instance.GetStandardDeviationBps(symbol, mid);
            }

            decimal priceDeviation = System.Math.Abs(order.Price - mid);
            decimal atrLimit = 1.5m * mid * (volBps / 10000m);
            if (priceDeviation < atrLimit && ageSec < 5) return false;

            string side = "NONE";
            if (order.Side != null)
            {
                if (string.Equals(order.Side, "BUY", StringComparison.Ordinal) ||
                    string.Equals(order.Side, "buy", StringComparison.Ordinal) ||
                    string.Equals(order.Side, "LONG", StringComparison.Ordinal) ||
                    string.Equals(order.Side, "long", StringComparison.Ordinal))
                {
                    side = "BUY";
                }
                else if (string.Equals(order.Side, "SELL", StringComparison.Ordinal) ||
                         string.Equals(order.Side, "sell", StringComparison.Ordinal) ||
                         string.Equals(order.Side, "SHORT", StringComparison.Ordinal) ||
                         string.Equals(order.Side, "short", StringComparison.Ordinal))
                {
                    side = "SELL";
                }
            }

            decimal tickSize = 0.0001m;
            BinanceFuturesSymbolInfo info = client.GetFuturesSymbolInfo(symbol);
            if (info != null && info.Success && info.TickSize > 0m)
            {
                tickSize = info.TickSize;
            }

            // Mainnet Queue Seniority simulation setup
            decimal initialMainnetQueue = LocalL2BookMirror.Instance.GetVolumeAhead(symbol, side, side == "BUY" ? order.Price - tickSize : order.Price + tickSize);
            if (initialMainnetQueue <= 0m)
            {
                initialMainnetQueue = LocalL2BookMirror.Instance.GetRollingQueueDepth(symbol, order.Price);
                if (initialMainnetQueue <= 0m)
                {
                    initialMainnetQueue = order.OrigQty * 10m;
                }
            }

            if (session.MainnetInitialQueueQty <= 0m || session.EntryOrderId != order.OrderId)
            {
                session.MainnetInitialQueueQty = initialMainnetQueue;
            }

            decimal volAhead = LocalL2BookMirror.Instance.GetVolumeAhead(symbol, side, order.Price);
            decimal decay = 0m;
            if (session.MainnetInitialQueueQty > 0m)
            {
                decay = (session.MainnetInitialQueueQty - volAhead) / session.MainnetInitialQueueQty;
            }

            int requiredDelaySec = Apex.Domains.DecisionKernel.ExecutionParams.GetMakerRouteProofFastSampleCadenceSec();
            decimal volAheadThreshold = 500.0m / Math.Max(0.001m, order.Price);
            bool bypassAgeGate = (decay >= 0.50m || volAhead < volAheadThreshold);
            if (ageSec < requiredDelaySec && !bypassAgeGate)
                return false;

            // Maker Queue Seniority check
            // Estimate queue depth ahead of us when placed. A typical depth is estimated as 10x our order quantity.
            decimal estimatedInitialQueue = session.MainnetInitialQueueQty;
            if (estimatedInitialQueue <= 0m)
            {
                estimatedInitialQueue = LocalL2BookMirror.Instance.GetRollingQueueDepth(symbol, order.Price);
                if (estimatedInitialQueue <= 0m)
                {
                    estimatedInitialQueue = order.OrigQty * 10m;
                }
            }
            decimal tradedVol = LocalL2BookMirror.Instance.GetTradedVolumeAtPrice(symbol, order.Price, ageSec);
            double seniority = 0.0;
            if (estimatedInitialQueue > 0m)
            {
                seniority = (double)System.Math.Min(100m, System.Math.Max(0m, (tradedVol / estimatedInitialQueue) * 100m));
            }
            session.MakerQueueSeniorityPct = seniority;

            double mainnetSeniority = 0.0;
            if (session.MainnetInitialQueueQty > 0m)
            {
                mainnetSeniority = (double)System.Math.Min(100m, System.Math.Max(0m, (tradedVol / session.MainnetInitialQueueQty) * 100m));
            }
            session.EstimatedMainnetQueueSeniorityPct = mainnetSeniority;

            if (seniority > 50.0 || mainnetSeniority > 50.0)
            {
                return false;
            }

            // If the volume traded at our price since placement is >= 90% of the initial queue, we are in the top 10% of the queue.
            if (tradedVol >= 0.90m * estimatedInitialQueue)
            {
                return false; // Skip repricing/cancelling to maintain queue priority
            }

            decimal currentPrice = order.Price;
            decimal qty = order.OrigQty;
            if (qty <= 0m)
                qty = session.BuyExecutedQty > 0m ? session.BuyExecutedQty : 1m;

            decimal expectedNet = session.ExpectedFullyLoadedPnlUsdt;
            if (expectedNet <= 0m)
                return false;

            decimal newPrice = currentPrice;

            // Volatility-Adjusted Target Price calculation


            decimal targetNewPrice = (side == "BUY") ? bid : ask;
            if (volBps > 0m && mid > 0m)
            {
                // PNL-OPT PHASE2: Synchronize AdaptiveMakerChaser with CandidateUniverseBuilder
                // Use smooth linear ATR multiplier instead of 3-step cliff
                decimal multiplier = 0.2m;
                if (volBps > 0m)
                {
                    if (volBps <= 5.0m)
                        multiplier = 0.2m;
                    else if (volBps >= 25.0m)
                        multiplier = 0.8m;
                    else
                        multiplier = 0.2m + (volBps - 5.0m) / (25.0m - 5.0m) * (0.8m - 0.2m);

                    decimal stdDev = VolatilityEngine.Instance.GetStandardDeviationBps(symbol, mid);
                    decimal volScale = stdDev / volBps;
                    if (volScale < 2.5m)
                    {
                        multiplier = multiplier * 0.5m;
                    }
                }

                // Regime-dynamic multiplier overrides
                string regime = MarketRegimeDetector.Instance.Detect(symbol, bid, ask, session.Horizon);
                if (regime == MarketRegimeDetector.RegimeTrendingUp || regime == MarketRegimeDetector.RegimeTrendingDown ||
                    regime == MarketRegimeDetector.RegimeViolentSqueezeUp || regime == MarketRegimeDetector.RegimeViolentSqueezeDown)
                {
                    multiplier = multiplier * 0.40m;
                }
                else if (regime == MarketRegimeDetector.RegimeRanging || regime == MarketRegimeDetector.RegimeChoppy)
                {
                    multiplier = multiplier * 0.25m;
                }

                decimal spreadAbs = System.Math.Abs(ask - bid);
                decimal spreadBps = bid > 0m ? (spreadAbs / bid * 10000m) : 0m;
                decimal spreadScale = Math.Min(1.0m, spreadBps / 5.0m);
                decimal offset = mid * (volBps / 10000m) * multiplier * spreadScale;

                decimal atrOffsetFloor = mid * (volBps / 10000m) * ExecutionParams.GetAtrOffsetScale();
                if (offset < atrOffsetFloor)
                {
                    offset = atrOffsetFloor;
                }
                if (offset < spreadAbs * 0.20m)
                {
                    offset = spreadAbs * 0.20m;
                }
                decimal maxOffsetAllowed = mid * 0.02m;
                if (offset > maxOffsetAllowed)
                {
                    offset = maxOffsetAllowed;
                }
                if (side == "BUY")
                {
                    targetNewPrice = mid - offset;
                    if (tickSize > 0m)
                    {
                        targetNewPrice = Math.Floor(targetNewPrice / tickSize) * tickSize;
                    }
                    if (targetNewPrice > bid)
                    {
                        targetNewPrice = bid;
                    }
                }
                else if (side == "SELL")
                {
                    targetNewPrice = mid + offset;
                    if (tickSize > 0m)
                    {
                        targetNewPrice = Math.Ceiling(targetNewPrice / tickSize) * tickSize;
                    }
                    if (targetNewPrice < ask)
                    {
                        targetNewPrice = ask;
                    }
                }
            }

            decimal anchorPrice = currentPrice;
            if (session.SignalPrice > 0m && System.Math.Abs(session.SignalPrice - currentPrice) <= currentPrice * 0.10m)
            {
                anchorPrice = session.SignalPrice;
            }

            decimal obi = 0m, cvd = 0m;
            LocalL2BookMirror.Instance.TryGetMicrostructure(symbol, out obi, out cvd);
            decimal obiFactor = (side == "BUY") ? obi : -obi;

            string currentRegime = MarketRegimeDetector.Instance.Detect(symbol, bid, ask, session.Horizon);
            decimal givebackMultiplier = 0.50m;

            if (obiFactor > 0.50m) givebackMultiplier += 0.20m;
            else if (obiFactor < -0.50m) givebackMultiplier -= 0.20m;

            if (currentRegime == MarketRegimeDetector.RegimeViolentSqueezeUp || currentRegime == MarketRegimeDetector.RegimeViolentSqueezeDown)
            {
                givebackMultiplier += 0.30m;
            }
            else if (currentRegime == MarketRegimeDetector.RegimeChoppy || currentRegime == MarketRegimeDetector.RegimeRanging)
            {
                givebackMultiplier -= 0.30m;
            }

            if (givebackMultiplier < 0.05m) givebackMultiplier = 0.05m;
            if (givebackMultiplier > 0.95m) givebackMultiplier = 0.95m;
            decimal maxGiveback = (expectedNet / qty) * givebackMultiplier; // Dynamic regime-aware giveback

            if (side == "BUY")
            {
                decimal maxPrice = anchorPrice + maxGiveback;

                if (targetNewPrice < currentPrice)
                {
                    newPrice = targetNewPrice;
                }
                else if (targetNewPrice > currentPrice)
                {
                    if (targetNewPrice <= maxPrice)
                    {
                        newPrice = targetNewPrice;
                    }
                    else
                    {
                        newPrice = maxPrice - tickSize;
                    }
                }
            }
            else if (side == "SELL")
            {
                decimal minPrice = anchorPrice - maxGiveback;

                if (targetNewPrice > currentPrice)
                {
                    newPrice = targetNewPrice;
                }
                else if (targetNewPrice < currentPrice)
                {
                    if (targetNewPrice >= minPrice)
                    {
                        newPrice = targetNewPrice;
                    }
                    else
                    {
                        newPrice = minPrice + tickSize;
                    }
                }
            }

            decimal atr = mid * (volBps / 10000m);
            if (!bypassAgeGate && ageSec < 5 && Math.Abs(newPrice - currentPrice) < 1.5m * atr)
            {
                return false;
            }

            if (Math.Abs(newPrice - currentPrice) < tickSize)
                return false;

            BinanceOrderResult cancel = client.CancelOrder(symbol, order.OrderId);
            if (cancel == null || !cancel.Success)
                return false;

            string newClientOrderId = FastBuildChaseId(DateTime.UtcNow.Ticks, order.OrderId);
            BinanceOrderResult newOrder = client.PlaceLimitMakerOrder(symbol, order.Side, order.OrigQty, newPrice, newClientOrderId);
            if (newOrder != null && newOrder.Success && newOrder.OrderId > 0L)
            {
                session.BuyOrderId = newOrder.OrderId;
                session.EntryOrderId = newOrder.OrderId;
                session.TradeProofOpenOrderId = newOrder.OrderId;
                session.BuyClientOrderId = newClientOrderId;
                session.EntryLimitPrice = newPrice;
                session.RepriceCount = session.RepriceCount + 1;
                session.RepriceReason = "ADAPTIVE_CHASE_SPREAD";
                return true;
            }

            return false;
        }

        private static string FastBuildChaseId(long ticks, long orderId)
        {
            if (tl_chaseIdBuffer == null)
            {
                tl_chaseIdBuffer = new char[64];
            }
            char[] chars = tl_chaseIdBuffer;
            chars[0] = 'c';
            chars[1] = 'h';
            chars[2] = 'a';
            chars[3] = 's';
            chars[4] = 'e';
            chars[5] = '_';

            int pos = 6;
            pos = WriteLongToBuffer(chars, pos, ticks);
            chars[pos++] = '_';
            pos = WriteLongToBuffer(chars, pos, orderId);

            return new string(chars, 0, pos);
        }

        private static int WriteLongToBuffer(char[] buffer, int start, long val)
        {
            if (val == 0)
            {
                buffer[start] = '0';
                return start + 1;
            }

            bool neg = val < 0;
            if (neg)
            {
                buffer[start++] = '-';
                val = -val;
            }

            long temp = val;
            int len = 0;
            while (temp > 0)
            {
                len++;
                temp /= 10;
            }

            int end = start + len;
            int idx = end - 1;
            while (val > 0)
            {
                buffer[idx--] = (char)('0' + (val % 10));
                val /= 10;
            }

            return end;
        }
    }
}
