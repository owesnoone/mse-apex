using System;



namespace Apex.Domains.DecisionKernel

{

    public static class MicrostructureFilters

    {

        // Sweep tick/intensity state is mutated WHILE a simulation replays trade history (not
        // fixed config), so under the calibration tournament's Parallel.ForEach, concurrent
        // candidates racing on these shared fields let one cell's simulated market events leak
        // into another cell's sweep-detection logic mid-run -- a real source of the calibration
        // tournament picking different "optimal" parameters across two runs of the identical
        // frozen input. Mirrors the ThreadStatic-when-APEX_BENCHMARK_RUNNING pattern already used
        // throughout LocalL2BookMirror.cs: isolated per benchmark worker thread, shared (as before)
        // for live trading where all workers should see the same market-wide BTC/ETH sweep state.
        private static bool IsBenchmarkRunning()
        {
            return string.Equals(System.Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase);
        }

        private static long btcLastSweepTicksUpShared;
        private static long btcSweepIntensityScaledUpShared;
        private static long btcLastSweepTicksDownShared;
        private static long btcSweepIntensityScaledDownShared;
        private static long ethLastSweepTicksUpShared;
        private static long ethSweepIntensityScaledUpShared;
        private static long ethLastSweepTicksDownShared;
        private static long ethSweepIntensityScaledDownShared;

        [ThreadStatic] private static long btcLastSweepTicksUpThreadLocal;
        [ThreadStatic] private static long btcSweepIntensityScaledUpThreadLocal;
        [ThreadStatic] private static long btcLastSweepTicksDownThreadLocal;
        [ThreadStatic] private static long btcSweepIntensityScaledDownThreadLocal;
        [ThreadStatic] private static long ethLastSweepTicksUpThreadLocal;
        [ThreadStatic] private static long ethSweepIntensityScaledUpThreadLocal;
        [ThreadStatic] private static long ethLastSweepTicksDownThreadLocal;
        [ThreadStatic] private static long ethSweepIntensityScaledDownThreadLocal;

        // ThreadStatic isolates candidates running on DIFFERENT threads from each other, but a
        // thread pool thread that runs candidate A and then candidate B (both within the same
        // Parallel.ForEach stage) still carries A's warm sweep state into B's simulation unless
        // explicitly reset -- and which candidates land on which thread, in which order, is itself
        // non-deterministic between runs. Must be called at the very start of every RunSimulation.
        public static void ResetBenchmarkSweepState()
        {
            if (!IsBenchmarkRunning()) return;
            btcLastSweepTicksUpThreadLocal = 0L;
            btcSweepIntensityScaledUpThreadLocal = 0L;
            btcLastSweepTicksDownThreadLocal = 0L;
            btcSweepIntensityScaledDownThreadLocal = 0L;
            ethLastSweepTicksUpThreadLocal = 0L;
            ethSweepIntensityScaledUpThreadLocal = 0L;
            ethLastSweepTicksDownThreadLocal = 0L;
            ethSweepIntensityScaledDownThreadLocal = 0L;
            sweepDecayHalfLifeSecThreadLocal = null;
            sweepBlockThresholdThreadLocal = null;
        }

        private static long ExchangeSweepField(ref long threadLocalField, ref long sharedField, long value)
        {
            return IsBenchmarkRunning()
                ? System.Threading.Interlocked.Exchange(ref threadLocalField, value)
                : System.Threading.Interlocked.Exchange(ref sharedField, value);
        }

        private static long ReadSweepField(ref long threadLocalField, ref long sharedField)
        {
            return IsBenchmarkRunning()
                ? System.Threading.Interlocked.Read(ref threadLocalField)
                : System.Threading.Interlocked.Read(ref sharedField);
        }

        [ThreadStatic] private static double? sweepDecayHalfLifeSecThreadLocal;
        private static double sweepDecayHalfLifeSecShared = 1.0;
        public static double SweepDecayHalfLifeSec
        {
            get { return IsBenchmarkRunning() ? (sweepDecayHalfLifeSecThreadLocal ?? sweepDecayHalfLifeSecShared) : sweepDecayHalfLifeSecShared; }
            set { if (IsBenchmarkRunning()) sweepDecayHalfLifeSecThreadLocal = value; else sweepDecayHalfLifeSecShared = value; }
        }

        [ThreadStatic] private static double? sweepBlockThresholdThreadLocal;
        private static double sweepBlockThresholdShared = 0.15;
        public static double SweepBlockThreshold
        {
            get { return IsBenchmarkRunning() ? (sweepBlockThresholdThreadLocal ?? sweepBlockThresholdShared) : sweepBlockThresholdShared; }
            set { if (IsBenchmarkRunning()) sweepBlockThresholdThreadLocal = value; else sweepBlockThresholdShared = value; }
        }



        public static void UpdateBtcEthSweeps(string symbol, decimal obi, decimal cvd)
        {

            if (string.IsNullOrEmpty(symbol)) return;
            if (string.Equals(symbol, "BTCUSDT", StringComparison.OrdinalIgnoreCase))
            {
                if (obi >= 0.95m || cvd >= 95.0m)
                {
                    decimal I0 = Math.Max(obi / 0.95m, cvd / 95.0m);
                    long scaledIntensity = (long)(I0 * 10000m);
                    ExchangeSweepField(ref btcLastSweepTicksUpThreadLocal, ref btcLastSweepTicksUpShared, DateTime.UtcNow.Ticks);
                    ExchangeSweepField(ref btcSweepIntensityScaledUpThreadLocal, ref btcSweepIntensityScaledUpShared, scaledIntensity);
                }
                if (obi <= -0.95m || cvd <= -95.0m)
                {
                    decimal I0 = Math.Max(Math.Abs(obi) / 0.95m, Math.Abs(cvd) / 95.0m);
                    long scaledIntensity = (long)(I0 * 10000m);
                    ExchangeSweepField(ref btcLastSweepTicksDownThreadLocal, ref btcLastSweepTicksDownShared, DateTime.UtcNow.Ticks);
                    ExchangeSweepField(ref btcSweepIntensityScaledDownThreadLocal, ref btcSweepIntensityScaledDownShared, scaledIntensity);
                }
            }
            else if (string.Equals(symbol, "ETHUSDT", StringComparison.OrdinalIgnoreCase))
            {
                if (obi >= 0.95m || cvd >= 95.0m)
                {
                    decimal I0 = Math.Max(obi / 0.95m, cvd / 95.0m);
                    long scaledIntensity = (long)(I0 * 10000m);
                    ExchangeSweepField(ref ethLastSweepTicksUpThreadLocal, ref ethLastSweepTicksUpShared, DateTime.UtcNow.Ticks);
                    ExchangeSweepField(ref ethSweepIntensityScaledUpThreadLocal, ref ethSweepIntensityScaledUpShared, scaledIntensity);
                }
                if (obi <= -0.95m || cvd <= -95.0m)
                {
                    decimal I0 = Math.Max(Math.Abs(obi) / 0.95m, Math.Abs(cvd) / 95.0m);
                    long scaledIntensity = (long)(I0 * 10000m);
                    ExchangeSweepField(ref ethLastSweepTicksDownThreadLocal, ref ethLastSweepTicksDownShared, DateTime.UtcNow.Ticks);
                    ExchangeSweepField(ref ethSweepIntensityScaledDownThreadLocal, ref ethSweepIntensityScaledDownShared, scaledIntensity);
                }
            }
        }

        public static void SetMockBtcEthSweep(string symbol, long ticks)
        {
            if (string.IsNullOrEmpty(symbol)) return;
            if (string.Equals(symbol, "BTCUSDT", StringComparison.OrdinalIgnoreCase))
            {
                ExchangeSweepField(ref btcLastSweepTicksUpThreadLocal, ref btcLastSweepTicksUpShared, ticks);
                ExchangeSweepField(ref btcSweepIntensityScaledUpThreadLocal, ref btcSweepIntensityScaledUpShared, ticks > 0 ? 10000L : 0L);
                ExchangeSweepField(ref btcLastSweepTicksDownThreadLocal, ref btcLastSweepTicksDownShared, ticks);
                ExchangeSweepField(ref btcSweepIntensityScaledDownThreadLocal, ref btcSweepIntensityScaledDownShared, ticks > 0 ? 10000L : 0L);
            }
            else if (string.Equals(symbol, "ETHUSDT", StringComparison.OrdinalIgnoreCase))
            {
                ExchangeSweepField(ref ethLastSweepTicksUpThreadLocal, ref ethLastSweepTicksUpShared, ticks);
                ExchangeSweepField(ref ethSweepIntensityScaledUpThreadLocal, ref ethSweepIntensityScaledUpShared, ticks > 0 ? 10000L : 0L);
                ExchangeSweepField(ref ethLastSweepTicksDownThreadLocal, ref ethLastSweepTicksDownShared, ticks);
                ExchangeSweepField(ref ethSweepIntensityScaledDownThreadLocal, ref ethSweepIntensityScaledDownShared, ticks > 0 ? 10000L : 0L);
            }
        }



        [System.ThreadStatic]

        private static System.Collections.Generic.Dictionary<string, decimal> volCache;



        public static void ClearCache()

        {

            if (volCache != null)

            {

                volCache.Clear();

            }

        }



        public static string Evaluate(CandidateSnapshot candidate)

        {

            if (candidate == null)

                return "NONE";

            decimal midPrice = 0m;
            if (candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)
            {
                midPrice = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            }
            decimal sizeUsdt = candidate.SizeUsdt;
            if (sizeUsdt <= 0m)
            {
                decimal price = candidate.EntryLimitPrice > 0m ? candidate.EntryLimitPrice : (candidate.PriceReference > 0m ? candidate.PriceReference : midPrice);
                sizeUsdt = candidate.Quantity * price;
            }



            string side = candidate.ExecutableSide;
            if (side == null)
                side = "NONE";

            bool isLongMove = string.Equals(side, "BUY", System.StringComparison.OrdinalIgnoreCase)
                              || string.Equals(side, "LONG", System.StringComparison.OrdinalIgnoreCase);
            bool isShortMove = string.Equals(side, "SELL", System.StringComparison.OrdinalIgnoreCase)
                               || string.Equals(side, "SHORT", System.StringComparison.OrdinalIgnoreCase);

            bool isAligned = (isLongMove && candidate.OrderBookImbalance > 0.15m)
                             || (isShortMove && candidate.OrderBookImbalance < -0.15m);

            if (isAligned)
            {
                candidate.ExpectedMoveBps = candidate.ExpectedMoveBps * 1.25m;
            }
            else
            {
                candidate.ExpectedMoveBps = candidate.ExpectedMoveBps * 0.80m;
            }

            string sym = candidate.Symbol ?? "NONE";
            if (!string.Equals(sym, "BTCUSDT", StringComparison.OrdinalIgnoreCase) && !string.Equals(sym, "ETHUSDT", StringComparison.OrdinalIgnoreCase))
            {
                string regime = (candidate.Symbol != null && candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)
                    ? MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon)
                    : "UNKNOWN";

                double dynamicHalfLife = SweepDecayHalfLifeSec;
                double dynamicThreshold = SweepBlockThreshold;

                if (string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeUp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeDown, StringComparison.OrdinalIgnoreCase))
                {
                    dynamicHalfLife = 2.0;
                    dynamicThreshold = 0.15;
                }
                else if (string.Equals(regime, MarketRegimeDetector.RegimeTrendingUp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(regime, MarketRegimeDetector.RegimeTrendingDown, StringComparison.OrdinalIgnoreCase))
                {
                    dynamicHalfLife = 1.0;
                    dynamicThreshold = 0.20;
                }
                else if (string.Equals(regime, MarketRegimeDetector.RegimeChoppy, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(regime, MarketRegimeDetector.RegimeRanging, StringComparison.OrdinalIgnoreCase))
                {
                    dynamicHalfLife = 0.2;
                    dynamicThreshold = 0.40;
                }

                long currentTicks = DateTime.UtcNow.Ticks;
                long btcTicks = 0;
                long ethTicks = 0;
                long btcIntensityScaled = 0;
                long ethIntensityScaled = 0;

                bool isLong = string.Equals(side, "BUY", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase);
                bool isShort = string.Equals(side, "SELL", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase);

                if (isLong)
                {
                    // For LONG trades, we are vulnerable to DOWN sweeps
                    btcTicks = ReadSweepField(ref btcLastSweepTicksDownThreadLocal, ref btcLastSweepTicksDownShared);
                    ethTicks = ReadSweepField(ref ethLastSweepTicksDownThreadLocal, ref ethLastSweepTicksDownShared);
                    btcIntensityScaled = ReadSweepField(ref btcSweepIntensityScaledDownThreadLocal, ref btcSweepIntensityScaledDownShared);
                    ethIntensityScaled = ReadSweepField(ref ethSweepIntensityScaledDownThreadLocal, ref ethSweepIntensityScaledDownShared);
                }
                else if (isShort)
                {
                    // For SHORT trades, we are vulnerable to UP sweeps
                    btcTicks = ReadSweepField(ref btcLastSweepTicksUpThreadLocal, ref btcLastSweepTicksUpShared);
                    ethTicks = ReadSweepField(ref ethLastSweepTicksUpThreadLocal, ref ethLastSweepTicksUpShared);
                    btcIntensityScaled = ReadSweepField(ref btcSweepIntensityScaledUpThreadLocal, ref btcSweepIntensityScaledUpShared);
                    ethIntensityScaled = ReadSweepField(ref ethSweepIntensityScaledUpThreadLocal, ref ethSweepIntensityScaledUpShared);
                }
                else
                {
                    // Symmetrical fallback: if side is unknown, check both directions
                    long btcTicksUp = ReadSweepField(ref btcLastSweepTicksUpThreadLocal, ref btcLastSweepTicksUpShared);
                    long btcTicksDown = ReadSweepField(ref btcLastSweepTicksDownThreadLocal, ref btcLastSweepTicksDownShared);
                    long ethTicksUp = ReadSweepField(ref ethLastSweepTicksUpThreadLocal, ref ethLastSweepTicksUpShared);
                    long ethTicksDown = ReadSweepField(ref ethLastSweepTicksDownThreadLocal, ref ethLastSweepTicksDownShared);

                    long btcIntUp = ReadSweepField(ref btcSweepIntensityScaledUpThreadLocal, ref btcSweepIntensityScaledUpShared);
                    long btcIntDown = ReadSweepField(ref btcSweepIntensityScaledDownThreadLocal, ref btcSweepIntensityScaledDownShared);
                    long ethIntUp = ReadSweepField(ref ethSweepIntensityScaledUpThreadLocal, ref ethSweepIntensityScaledUpShared);
                    long ethIntDown = ReadSweepField(ref ethSweepIntensityScaledDownThreadLocal, ref ethSweepIntensityScaledDownShared);

                    double btcDecayedUp = CalculateDecay(currentTicks, btcTicksUp, btcIntUp, dynamicHalfLife);
                    double btcDecayedDown = CalculateDecay(currentTicks, btcTicksDown, btcIntDown, dynamicHalfLife);
                    double ethDecayedUp = CalculateDecay(currentTicks, ethTicksUp, ethIntUp, dynamicHalfLife);
                    double ethDecayedDown = CalculateDecay(currentTicks, ethTicksDown, ethIntDown, dynamicHalfLife);

                    if (dynamicThreshold < 10.0 && (Math.Max(btcDecayedUp, btcDecayedDown) > dynamicThreshold || Math.Max(ethDecayedUp, ethDecayedDown) > dynamicThreshold))
                    {
                        return "LEAD_LAG_SWEEP_BLOCKED";
                    }
                    btcTicks = 0; // Skip single direction log
                }

                if (btcTicks > 0 || ethTicks > 0)
                {
                    double btcDecayed = CalculateDecay(currentTicks, btcTicks, btcIntensityScaled, dynamicHalfLife);
                    double ethDecayed = CalculateDecay(currentTicks, ethTicks, ethIntensityScaled, dynamicHalfLife);

                    if (dynamicThreshold < 10.0 && (btcDecayed > dynamicThreshold || ethDecayed > dynamicThreshold))
                    {

                        return "LEAD_LAG_SWEEP_BLOCKED";
                    }
                }
            }



            decimal vpin = 0m;
            decimal decay = 0m;
            if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetVpinAndDecay(sym, out vpin, out decay))
            {
                decimal vpinThreshold = 0.70m;
                decimal decayThreshold = 0.40m;
                Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.GetDynamicVpinAndDecayThresholds(sym, out vpinThreshold, out decayThreshold);

                if (sizeUsdt < 10.0m)
                {
                    vpinThreshold = vpinThreshold * 1.25m;
                    decayThreshold = decayThreshold * 1.25m;
                }

                if (vpin > vpinThreshold)
                {
                    return "TOXIC_VPIN_HIGH";
                }
                if (decay > decayThreshold)
                {
                    return "TOXIC_SPOOFING_DECAY_BLOCKED";
                }
            }

            decimal obiThreshold = 0.60m;

            decimal cvdThreshold = 60.0m;



            try
            {
                var mirror = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance;
                obiThreshold = mirror.GetObiThreshold(side);
                cvdThreshold = mirror.GetCvdThreshold(side);
            }
            catch {}

            bool isAltcoin = !string.Equals(sym, "BTCUSDT", System.StringComparison.OrdinalIgnoreCase) && 
                             !string.Equals(sym, "ETHUSDT", System.StringComparison.OrdinalIgnoreCase);
            if (isAltcoin)
            {
                decimal altScale = 0.70m;
                try { altScale = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.AltcoinObiCvdScale; } catch {}
                obiThreshold = obiThreshold * altScale;
                cvdThreshold = cvdThreshold * altScale;
            }



            decimal mid = 0m;

            if (candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)

            {

                mid = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;

            }



            if (mid > 0m)

            {

                decimal volBps = 0m;

                string cacheKey = candidate.Symbol ?? "NONE";

                if (volCache != null && volCache.TryGetValue(cacheKey, out volBps))

                {

                    // Use cached value

                }

                else

                {

                    volBps = VolatilityEngine.Instance.GetAtrBps(candidate.Symbol, mid);

                    if (volBps <= 0m)

                    {

                        volBps = VolatilityEngine.Instance.GetStandardDeviationBps(candidate.Symbol, mid);

                    }

                    if (volCache == null)

                    {

                        volCache = new System.Collections.Generic.Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

                    }

                    volCache[cacheKey] = volBps;

                }



                if (volBps > 0m)

                {

                    decimal spreadBps = 0m;

                    if (candidate.BookBidPrice > 0m && candidate.BookAskPrice > candidate.BookBidPrice)

                    {

                        spreadBps = (candidate.BookAskPrice - candidate.BookBidPrice) / candidate.BookBidPrice * 10000m;

                    }

                    if (spreadBps > 0m && volBps < spreadBps)
                    {
                        volBps = spreadBps + 1.0m;
                    }



                    if (volBps > 20.0m)

                    {

                        obiThreshold = Math.Min(0.85m, obiThreshold * 1.2m);

                        cvdThreshold = Math.Min(120.0m, cvdThreshold * 1.5m);

                    }

                    else if (volBps < 5.0m)

                    {

                        obiThreshold = Math.Max(0.40m, obiThreshold * 0.8m);

                        cvdThreshold = Math.Max(30.0m, cvdThreshold * 0.6m);

                    }



                    string regime = MarketRegimeDetector.Instance.Detect(candidate.Symbol, candidate.BookBidPrice, candidate.BookAskPrice, candidate.Horizon);



                    // PNL-OPT: Anti-Freight-Train Law

                    if (regime == MarketRegimeDetector.RegimeViolentSqueezeUp && (side == "SELL" || side == "SHORT"))

                    {

                        return "ANTI_FREIGHT_TRAIN_LAW_BLOCKED_SHORT_IN_UP_SQUEEZE";

                    }

                    if (regime == MarketRegimeDetector.RegimeViolentSqueezeDown && (side == "BUY" || side == "LONG"))

                    {

                        return "ANTI_FREIGHT_TRAIN_LAW_BLOCKED_LONG_IN_DOWN_SQUEEZE";

                    }

                    if (regime == MarketRegimeDetector.RegimeTrendingUp && (side == "SELL" || side == "SHORT") && candidate.OrderBookImbalance > obiThreshold * 0.8m)

                    {

                        return "ANTI_FREIGHT_TRAIN_LAW_BLOCKED_SHORT_IN_UP_TREND";

                    }

                    if (regime == MarketRegimeDetector.RegimeTrendingDown && (side == "BUY" || side == "LONG") && candidate.OrderBookImbalance < -obiThreshold * 0.8m)

                    {

                        return "ANTI_FREIGHT_TRAIN_LAW_BLOCKED_LONG_IN_DOWN_TREND";

                    }



                    bool isTrendingOrSqueeze = string.Equals(regime, MarketRegimeDetector.RegimeTrendingUp, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(regime, MarketRegimeDetector.RegimeTrendingDown, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeUp, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(regime, MarketRegimeDetector.RegimeViolentSqueezeDown, StringComparison.OrdinalIgnoreCase);

                    bool isChoppyOrRanging = string.Equals(regime, MarketRegimeDetector.RegimeChoppy, StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(regime, MarketRegimeDetector.RegimeRanging, StringComparison.OrdinalIgnoreCase);

                    if (isTrendingOrSqueeze)
                    {
                        obiThreshold = Math.Min(0.85m, obiThreshold * 1.35m);
                        cvdThreshold = Math.Min(180.0m, cvdThreshold * 1.50m);
                    }
                    else if (isChoppyOrRanging)
                    {
                        obiThreshold = Math.Max(0.40m, obiThreshold * 0.75m);
                        cvdThreshold = Math.Max(30.0m, cvdThreshold * 0.75m);
                    }

                }

            }



            var mirrorInstance = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance;
            bool isTelemetryLiberationActive = false;
            try
            {
                isTelemetryLiberationActive = mirrorInstance.EnableTelemetryLiberation && (sizeUsdt < mirrorInstance.TelemetryLiberationSizeFloorUsdt);
            }
            catch { }

            if (isTelemetryLiberationActive)
            {
                obiThreshold = 999.0m;
                cvdThreshold = 99999.0m;
            }
            else if (sizeUsdt > 0m && sizeUsdt < 10.0m)
            {
                decimal scaleMultiplier = 1.25m;
                obiThreshold = obiThreshold * scaleMultiplier;
                cvdThreshold = cvdThreshold * scaleMultiplier;
            }



            if (side == "BUY" || side == "LONG")
            {
                if (candidate.CumulativeVolumeDeltaVelocity <= -15.0m)
                {
                    return "TOXIC_CVD_VELOCITY_ACCELERATING_DOWN";
                }
                if (candidate.OrderBookImbalance < -obiThreshold)
                {
                    return "TOXIC_OBI_SELLING_PRESSURE";
                }
                if (candidate.CumulativeVolumeDelta < -cvdThreshold)
                {
                    if (candidate.CumulativeVolumeDeltaVelocity >= 15.0m)
                    {
                        // Deceleration in favor of trade, bypass TOXIC_CVD blocker
                    }
                    else
                    {
                        return "TOXIC_CVD_MARKET_DUMP";
                    }
                }
            }
            else if (side == "SELL" || side == "SHORT")
            {
                if (candidate.CumulativeVolumeDeltaVelocity >= 15.0m)
                {
                    return "TOXIC_CVD_VELOCITY_ACCELERATING_UP";
                }
                if (candidate.OrderBookImbalance > obiThreshold)
                {
                    return "TOXIC_OBI_BUYING_PRESSURE";
                }
                if (candidate.CumulativeVolumeDelta > cvdThreshold)
                {
                    if (candidate.CumulativeVolumeDeltaVelocity <= -15.0m)
                    {
                        // Deceleration in favor of trade, bypass TOXIC_CVD blocker
                    }
                    else
                    {
                        return "TOXIC_CVD_MARKET_PUMP";
                    }
                }
            }



            return "NONE";

        }

        private static double CalculateDecay(long currentTicks, long ticks, long intensityScaled, double halfLife)
        {
            if (ticks <= 0) return 0.0;
            double I0 = intensityScaled / 10000.0;
            if (intensityScaled == 0) I0 = 1.0;
            double ageSec = (double)(currentTicks - ticks) / TimeSpan.TicksPerSecond;
            if (ageSec < 0.0) ageSec = 0.0;
            return I0 * Math.Exp(-Math.Log(2.0) * ageSec / halfLife);
        }

    }

}

