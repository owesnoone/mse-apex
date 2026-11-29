using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.TotalAudit;
using Apex.Platform.DiskLayout;
using Apex.Platform.Persistence;
using Apex.Platform.RootResolution;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Apex.Platform.ValidationHarness;

namespace ValidationSuite
{
    internal static partial class Program
    {
        // ── EdgeLibraryRiskEngineTZ ──────────────────────────────────────────────────────────────
        // Closes the test-coverage gap flagged TWICE in the 2026-07-18 audit trail (repository guidelines "Audit
        // findings 2026-07-18 (remaining, lower-priority, no code change)" and referenced again in
        // "Fixed 2026-07-18: circuit breaker cross-contamination..."): zero automated coverage existed
        // for EdgeLibrary's core sizing/risk engine (SizePortfolio, EvaluateCircuitBreaker,
        // ComputeCapacityScale, CircuitBreakerLatch, LoadSymbolLiquidityUsd). That gap is exactly why
        // the "both real paper tracks silently skip circuit breaker/capacity-decay/liquidity-cap despite
        // enabled:true" bug went undetected -- nothing in the automated suite exercised the 6-arg
        // SizePortfolio overload at all. These tests exercise the ENGINE directly with synthetic,
        // deterministic inputs (not "doesn't throw" smoke checks).

        // 1a/1d. MaxConcurrent truncates the returned count, and the survivors are the highest-|SignalValue|
        // decisions -- weaker-conviction decisions are dropped first when a cap binds.
        private static void TestSizePortfolioMaxConcurrentRanksBySignalStrength(Composition composition)
        {
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                MakeDecision("AAAUSDT", 0.0001m), // weakest -- must be dropped
                MakeDecision("BBBUSDT", 0.0005m), // 3rd strongest -- kept
                MakeDecision("CCCUSDT", 0.0009m), // strongest -- kept
                MakeDecision("DDDUSDT", 0.0003m), // 2nd weakest -- must be dropped
                MakeDecision("EEEUSDT", 0.0007m)  // 2nd strongest -- kept
            };
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 3 };

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 100000m, cfg);

            Assert(sized.Count == 3, "MaxConcurrent=3 must truncate 5 candidate decisions down to exactly 3. Got " + sized.Count);
            var keptSymbols = new HashSet<string>(sized.Select(x => x.Symbol));
            Assert(keptSymbols.Contains("CCCUSDT") && keptSymbols.Contains("EEEUSDT") && keptSymbols.Contains("BBBUSDT"),
                "The 3 highest-|SignalValue| decisions (CCC 9bps, EEE 7bps, BBB 5bps) must survive the cap.");
            Assert(!keptSymbols.Contains("AAAUSDT") && !keptSymbols.Contains("DDDUSDT"),
                "The 2 weakest-|SignalValue| decisions (AAA 1bps, DDD 3bps) must be dropped, not kept arbitrarily -- " +
                "conviction ranking, not insertion order, decides who survives a MaxConcurrent cap.");
        }

        // 1b. MaxGrossExposurePct must cap the SUM of all returned notionals -- never let leverage exceed
        // the configured ceiling no matter how many decisions request full-sized positions.
        private static void TestSizePortfolioGrossExposureCapsTotalNotional(Composition composition)
        {
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>();
            for (int i = 0; i < 10; i++)
                decisions.Add(MakeDecision("SYM" + i + "USDT", 0.0009m - i * 0.00001m, riskPerTradePct: 10m));

            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 50m, MaxSingleNotionalPct = 10m, MaxConcurrent = 10 };
            decimal capitalUsd = 100000m;

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capitalUsd, cfg);

            Assert(sized.Count == 10, "All 10 decisions fit under MaxConcurrent=10, so all must be sized (just scaled down). Got " + sized.Count);
            decimal totalNotional = sized.Sum(x => x.NotionalUsd);
            decimal grossCap = capitalUsd * cfg.MaxGrossExposurePct / 100m; // $50,000
            Assert(totalNotional <= grossCap + 0.01m,
                "Sum of all returned notionals must never exceed capitalUsd * MaxGrossExposurePct / 100 ($50,000). Got " + totalNotional);
            // 10 decisions x 10% each = 100% target vs 50% cap => uniform scale-down to EXACTLY the cap
            // (not "close to" -- SizePortfolio scales down to fully USE the available gross budget, not waste it).
            Assert(Math.Abs(totalNotional - grossCap) < 0.01m,
                "10 uncapped-per-name decisions at 10% each request 100% gross vs a 50% ceiling -- the scale-down " +
                "must land exactly at the $50,000 cap, not under- or over-shoot it. Got " + totalNotional);
        }

        // 1c. MaxSingleNotionalPct must clamp any ONE position's notional regardless of how much risk pct
        // the decision itself requested (diversification floor: no single name can dominate the book).
        private static void TestSizePortfolioSingleNameCapClampsOnePosition(Composition composition)
        {
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                MakeDecision("BTCUSDT", 0.0009m, riskPerTradePct: 50m) // requests 50% of capital in one name
            };
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 90m, MaxSingleNotionalPct = 8m, MaxConcurrent = 5 };
            decimal capitalUsd = 100000m;

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capitalUsd, cfg);

            Assert(sized.Count == 1, "The single decision must still size (just clamped), not be dropped. Got " + sized.Count);
            Assert(sized[0].NotionalUsd == 8000m,
                "A 50%-of-capital request must be clamped to MaxSingleNotionalPct=8% ($8,000), never let one name dominate the book. Got " + sized[0].NotionalUsd);
        }

        // 1e. Degenerate inputs (non-positive equity, null decisions, empty decisions) must return an
        // empty list -- not throw. If SizePortfolio throws here, the exception propagates up through this
        // method, the batch runner, and RunCase's catch block turns the whole batch into a loud FAIL --
        // that IS the "without throwing" assertion; no try/catch needed around the calls themselves.
        private static void TestSizePortfolioDegenerateInputsReturnEmptyWithoutThrowing(Composition composition)
        {
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 20 };
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision> { MakeDecision("BTCUSDT", 0.0006m) };

            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(null, 100000m, cfg).Count == 0,
                "Null decisions list must yield an empty result, not throw.");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(new List<Apex.Domains.DecisionKernel.EdgeDecision>(), 100000m, cfg).Count == 0,
                "Empty decisions list must yield an empty result.");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 0m, cfg).Count == 0,
                "Zero equity must yield an empty result (nothing to size against).");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, -500m, cfg).Count == 0,
                "Negative equity must yield an empty result, not a negative-notional position.");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 100000m, null).Count == 0,
                "Null risk config must yield an empty result, not throw a NullReferenceException.");
        }

        // 2. THE regression class that caused bug #5 (repository guidelines "Fixed 2026-07-18: both real EdgeLibrary
        // paper tracks never applied circuit breaker / capacity decay / symbol liquidity cap"): both real
        // paper tracks called the bare 3-arg SizePortfolio(decisions, equity, riskCfg) overload, silently
        // never engaging CapacityDecay or SymbolLiquidityCap even though edge_library.json shipped both
        // enabled:true. This test makes the 3-arg-vs-6-arg distinction impossible to silently regress on:
        // it asserts the FULL 6-arg call actually reduces notional far below what bare risk-cap sizing
        // would produce, given a deliberately tiny synthetic ADV.
        private static void TestSizePortfolioSixArgFormAppliesCapacityAndLiquidityCaps(Composition composition)
        {
            decimal capitalUsd = 1000000m; // large AUM -- past AumSoftCapUsd, deep into the capacity-decay zone
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                MakeDecision("THINUSDT", 0.0009m, riskPerTradePct: 5m)
            };
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 20 };
            var capacityCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig
            { Enabled = true, AumSoftCapUsd = 250000m, AumHardCapUsd = 2000000m, MinScaleFloor = 0.35m, LiquidityRefDailyVolumeUsd = 5000000m };
            // MinAdvUsd deliberately 0 here: this test targets the per-symbol ADV *cap* (shrink), which is
            // a different mechanism from the ADV *floor* (refuse) added 2026-08-05. With the production
            // floor active a $10k-ADV symbol is refused outright and never reaches the cap, so leaving the
            // floor on would silently turn this into a test of the floor and stop guarding the cap -- the
            // exact regression (callers skipping the caps entirely) this test exists for. The floor has its
            // own test below.
            var liquidityCapCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.SymbolLiquidityCapConfig
            { Enabled = true, MaxAdvFractionPct = 2m, AdvLookbackDays = 30, MinAdvUsd = 0m };
            // Deliberately tiny synthetic ADV -- THINUSDT trades only $10k/day on average, a genuine microcap.
            var symbolLiquidityUsd = new Dictionary<string, decimal> { { "THINUSDT", 10000m } };

            // Bare risk-cap-only sizing, for comparison: pct=min(5,10)=5% of $1,000,000 = $50,000.
            var bareSized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capitalUsd, riskCfg);
            Assert(bareSized.Count == 1 && bareSized[0].NotionalUsd == 50000m,
                "Sanity check on the bare risk-cap math this test compares against: 5% of $1,000,000 = $50,000. Got " +
                (bareSized.Count == 1 ? bareSized[0].NotionalUsd.ToString() : "count=" + bareSized.Count));

            var fullSized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                decisions, capitalUsd, riskCfg, capacityCfg, symbolLiquidityUsd, liquidityCapCfg);

            Assert(fullSized.Count == 1, "The 6-arg form must still size the decision (capped, not dropped). Got " + fullSized.Count);
            // Per-symbol liquidity cap binds hardest here: advCap = $10,000 ADV * 2% = $200, far below even
            // the capacity-decay-scaled target -- this is the exact honesty fix the 2026-07-17 liquidity-cap
            // change and bug #5's rewiring exist to guarantee actually applies on the real code path.
            Assert(fullSized[0].NotionalUsd == 200m,
                "6-arg SizePortfolio against a $10k-ADV symbol must cap notional at 2% of ADV = $200. Got " + fullSized[0].NotionalUsd);
            Assert(fullSized[0].NotionalUsd < bareSized[0].NotionalUsd,
                "Full (6-arg) sizing must be materially SMALLER than bare (3-arg) risk-cap-only sizing for a thin " +
                "symbol -- if a future caller silently reverts to the 3-arg overload (bug #5's exact failure mode), " +
                "this assertion is the one that would catch it: notional would jump 250x from $200 back to $50,000.");
        }

        // MARKET-NEUTRALITY (2026-08-05). funding_momentum_neutral was validated as a NEUTRAL basket
        // (+248.1 bps post-spike, t=+4.43) and is materially weaker run directionally (+153.3, t=+3.37),
        // so cancelling the common market factor is part of the edge rather than a risk preference. If
        // this trimming silently stops working, the live system quietly trades a different and weaker
        // strategy than the one that passed the bar -- with no error and no alert. Hence this guard.
        private static void TestSizePortfolioEnforcesPerEdgeMarketNeutrality(Composition composition)
        {
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 500m, MaxSingleNotionalPct = 10m, MaxConcurrent = 50 };

            // 5 longs, 1 short -> net 4/6 = 66.7% of gross, far above a 20% limit.
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>();
            for (int i = 0; i < 5; i++)
            {
                var dz = MakeDecision("LONG" + i + "USDT", 0.0009m - i * 0.00001m, riskPerTradePct: 2m);
                dz.Side = "LONG"; dz.EdgeName = "mom"; decisions.Add(dz);
            }
            var sh = MakeDecision("SHORT0USDT", 0.0009m, riskPerTradePct: 2m);
            sh.Side = "SHORT"; sh.EdgeName = "mom"; decisions.Add(sh);

            var limits = new Dictionary<string, decimal> { { "mom", 20m } };
            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                decisions, 100000m, riskCfg, null, null, null, limits);

            // Neutrality is enforced on NOTIONAL, not on position count -- every candidate must survive,
            // with the heavy side scaled down. Counting-based trimming was the first implementation and
            // it collapsed 12 live candidates into 2, throwing away the within-side diversification the
            // backtest actually measured.
            Assert(sized.Count == 6,
                "Notional-balanced neutrality must KEEP every candidate, not drop legs. Got " + sized.Count + " of 6.");
            decimal longNotional = sized.Where(s => !string.Equals(s.Side, "SHORT", StringComparison.OrdinalIgnoreCase)).Sum(s => s.NotionalUsd);
            decimal shortNotional = sized.Where(s => string.Equals(s.Side, "SHORT", StringComparison.OrdinalIgnoreCase)).Sum(s => s.NotionalUsd);
            decimal grossN = longNotional + shortNotional;
            Assert(grossN > 0m, "Neutrality must not zero out a basket that has both sides.");
            decimal netPct = Math.Abs(longNotional - shortNotional) * 100m / grossN;
            Assert(netPct <= 20.01m,
                "Net NOTIONAL exposure must be within maxNetExposurePctOfGross. Got " + netPct + "% ("
                + longNotional + " long vs " + shortNotional + " short).");
            Assert(sized.Any(s => s.Symbol == "LONG0USDT") && sized.Any(s => s.Symbol == "LONG4USDT"),
                "Every long must survive notional balancing -- weakest legs are scaled, never dropped.");

            // A basket with only one side is not the tested strategy and must be dropped entirely.
            var oneSided = new List<Apex.Domains.DecisionKernel.EdgeDecision>();
            for (int i = 0; i < 3; i++)
            {
                var dz = MakeDecision("ONLY" + i + "USDT", 0.0009m, riskPerTradePct: 2m);
                dz.Side = "LONG"; dz.EdgeName = "mom"; oneSided.Add(dz);
            }
            var sizedOneSided = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                oneSided, 100000m, riskCfg, null, null, null, limits);
            Assert(sizedOneSided.Count == 0,
                "A one-sided basket cannot be market-neutral and must be refused outright. Got " + sizedOneSided.Count);

            // No limits supplied -> legacy behaviour, nothing trimmed.
            var legacy = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, 100000m, riskCfg);
            Assert(legacy.Count == 6, "Without neutrality limits every decision must still be sized. Got " + legacy.Count);
        }

        // ADV FLOOR (2026-08-05). Distinct from the per-symbol ADV cap tested above: the cap only SHRINKS a
        // position on a thin symbol, so the symbol still consumes a concurrency slot and still trades. The
        // floor REFUSES it. This matters because the corrected 1h-resolution bench decomposed the live
        // strategy by liquidity tier and found the entire measured loss lives in the thin/unknown tiers
        // (DEEP -15.6bps, MID +1.0, THIN -75.1, UNKNOWN -122.1, aggregate -60.0) -- shrinking those
        // positions was never going to be enough, they had to stop being taken at all.
        private static void TestSizePortfolioAdvFloorRefusesThinAndUnknownSymbols(Composition composition)
        {
            decimal capitalUsd = 100000m;
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 20 };
            var floorCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.SymbolLiquidityCapConfig
            { Enabled = true, MaxAdvFractionPct = 2m, AdvLookbackDays = 30, MinAdvUsd = 50000000m };

            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                MakeDecision("DEEPUSDT", 0.0009m, riskPerTradePct: 5m),   // $200M/day -- above the floor
                MakeDecision("THINUSDT", 0.0009m, riskPerTradePct: 5m),   // $10k/day  -- below the floor
                MakeDecision("NOADVUSDT", 0.0009m, riskPerTradePct: 5m)   // no ADV data at all
            };
            var adv = new Dictionary<string, decimal>
            {
                { "DEEPUSDT", 200000000m },
                { "THINUSDT", 10000m }
                // NOADVUSDT deliberately absent
            };

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                decisions, capitalUsd, riskCfg, null, adv, floorCfg);

            Assert(sized.Count == 1,
                "ADV floor must admit ONLY the symbol above MinAdvUsd. Expected 1 sized position, got " + sized.Count);
            Assert(sized[0].Symbol == "DEEPUSDT",
                "The surviving position must be the liquid one. Got " + sized[0].Symbol);

            // A symbol with NO ADV data must be refused, not admitted. Unknown liquidity is treated as
            // failing the floor because that population measured worst of all (-122.1 bps) -- assuming an
            // unmeasurable symbol is fine is the optimistic default that made the old bench dangerous.
            Assert(!sized.Any(s => s.Symbol == "NOADVUSDT"),
                "A symbol with no ADV data must be refused by the floor, never silently admitted.");

            // Floor disabled -> old behaviour, everything is sized (capped, not dropped).
            var noFloor = new Apex.Domains.DecisionKernel.EdgeLibrary.SymbolLiquidityCapConfig
            { Enabled = true, MaxAdvFractionPct = 2m, AdvLookbackDays = 30, MinAdvUsd = 0m };
            var sizedNoFloor = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                decisions, capitalUsd, riskCfg, null, adv, noFloor);
            Assert(sizedNoFloor.Count == 3,
                "MinAdvUsd=0 must disable the floor entirely and restore pre-2026-08-05 behaviour. Got " + sizedNoFloor.Count);
        }

        // Inverse of the above: the bare 3-arg SizePortfolio(decisions, equity, riskCfg) overload -- used by
        // any caller that has no capacity/liquidity data to hand -- must NOT apply capacity decay or the
        // symbol liquidity cap. This is not an oversight; it is documented, intentional overload behavior
        // (see EdgeLibrary.cs's comment on SizePortfolio: "every existing 3-argument call site... compiles
        // and behaves BYTE-IDENTICAL to before this was added"). This test pins that contract so a future
        // reader can trust the 3-arg/6-arg split is meaningful, not accidental.
        private static void TestSizePortfolioThreeArgFormIgnoresCapacityAndLiquidityCaps(Composition composition)
        {
            decimal capitalUsd = 1000000m;
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                MakeDecision("THINUSDT", 0.0009m, riskPerTradePct: 5m)
            };
            var riskCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 70m, MaxSingleNotionalPct = 10m, MaxConcurrent = 20 };

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(decisions, capitalUsd, riskCfg);

            Assert(sized.Count == 1 && sized[0].NotionalUsd == 50000m,
                "The bare 3-arg overload must size purely off risk caps (5% of $1,000,000 = $50,000) with zero " +
                "capacity-decay or liquidity-cap haircut applied, even though the symbol (THINUSDT) is exactly " +
                "the same thin, low-ADV name that the 6-arg form caps down to $200. Got " +
                (sized.Count == 1 ? sized[0].NotionalUsd.ToString() : "count=" + sized.Count));
        }

        // 3. EvaluateCircuitBreaker: known-input/known-output boundary check. equity=$85,000, hwm=$100,000,
        // maxDrawdownPct=15 -> drawdown is EXACTLY 15.00%, i.e. exactly at the configured boundary. The
        // source uses ddPct >= cfg.MaxDrawdownPct (not >), so exactly-at-boundary must halt.
        private static void TestEvaluateCircuitBreakerHaltsAtDrawdownBoundary(Composition composition)
        {
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig { Enabled = true, MaxDrawdownPct = 15m };

            var atBoundary = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(85000m, 100000m, cfg);
            Assert(atBoundary.DrawdownPct == 15m, "DrawdownPct for equity=85000/hwm=100000 must be exactly 15.00%. Got " + atBoundary.DrawdownPct);
            Assert(atBoundary.Halted, "Drawdown exactly AT the configured cap (15% == 15%) must halt -- source uses >=, not >.");

            var justAbove = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(84999.99m, 100000m, cfg);
            Assert(justAbove.Halted, "Drawdown fractionally past the cap (>15%) must halt.");

            var justBelow = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(85000.01m, 100000m, cfg);
            Assert(!justBelow.Halted, "Drawdown fractionally inside the cap (<15%) must NOT halt -- the boundary is exact, not fuzzy.");

            var disabled = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig { Enabled = false, MaxDrawdownPct = 15m };
            var whenDisabled = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(50000m, 100000m, disabled);
            Assert(!whenDisabled.Halted, "Enabled=false must never halt regardless of how deep the drawdown is (50% here).");

            // HighWaterMark reported back is Math.Max(highWaterMarkSoFar, currentEquity) -- a fresh peak
            // must be reflected even though this function itself is stateless (caller tracks HWM across calls).
            var newPeak = Apex.Domains.DecisionKernel.EdgeLibrary.EvaluateCircuitBreaker(110000m, 100000m, cfg);
            Assert(newPeak.HighWaterMark == 110000m, "A currentEquity above the prior HWM must raise the returned HighWaterMark. Got " + newPeak.HighWaterMark);
            Assert(!newPeak.Halted, "A new all-time-high equity reading must never halt (0% drawdown from itself).");
        }

        // 4. CircuitBreakerLatch: sticky latch + the exact HWM-persistence fix from repository guidelines "Fixed
        // 2026-07-18: circuit breaker cross-contamination between the two paper tracks". Before that fix,
        // Evaluate only persisted HighWaterMarkUsd at the instant of a first trip, so a caller passing the
        // current tick's raw equity as BOTH currentEquity and highWaterMarkSoFar (exactly what
        // FastLoopOrchestrator.MultiEdgePoolRuntime.cs's live decision cycle did) saw hwm==equity forever --
        // 0% drawdown, unable to ever detect its own real drawdown. This test drives real calls against a
        // real temp state file and checks both halves of that fix plus the pre-existing sticky-latch contract.
        private static void TestCircuitBreakerLatchStickyAndHighWaterMarkPersistence(Composition composition)
        {
            string statePath = Path.Combine(Path.GetTempPath(), "apex_circuit_breaker_latch_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig { Enabled = true, MaxDrawdownPct = 15m };

                // Call 1: baseline tick, equity == hwm, no drawdown. Establishes HWM=100,000 in the state file.
                var r1 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(statePath, 100000m, 100000m, cfg);
                Assert(!r1.Halted, "Baseline tick with 0% drawdown must not halt.");
                var s1 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(statePath);
                Assert(s1.HighWaterMarkUsd == 100000m, "First call must persist the initial HWM (100,000) to the state file. Got " + s1.HighWaterMarkUsd);

                // Call 2: equity rises to 120,000. THE FIX under test: HWM in the state file must grow on a
                // NORMAL (non-tripping) tick, not only at the instant of a trip.
                var r2 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(statePath, 120000m, 120000m, cfg);
                Assert(!r2.Halted, "Rising equity with 0% drawdown from its own new peak must not halt.");
                var s2 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(statePath);
                Assert(s2.HighWaterMarkUsd == 120000m,
                    "HWM persisted in the state file must grow across calls as equity rises (100,000 -> 120,000) on an " +
                    "ordinary tick, not just at the moment of a trip -- this is exactly the bug #6 HWM-persistence fix.");

                // Call 3: equity drops to 100,000 against the persisted 120,000 HWM -> drawdown = 20000/120000
                // = 16.67%, past the 15% cap. Must trip.
                var r3 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(statePath, 100000m, 100000m, cfg);
                Assert(r3.Halted, "Drawdown of ~16.67% from the persisted 120,000 HWM must trip the latch.");
                Assert(Math.Abs(r3.DrawdownPct - 16.6667m) < 0.01m, "Drawdown must be computed against the PERSISTED HWM (120,000), not the raw call argument (100,000). Got " + r3.DrawdownPct);

                // Call 4: equity fully recovers to a brand-new peak (200,000, above the 120,000 HWM that
                // tripped it) -- 0% instantaneous drawdown. The STICKY-LATCH contract: once tripped, stays
                // tripped until manually reset, regardless of how healthy the current reading is.
                var r4 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(statePath, 200000m, 200000m, cfg);
                Assert(r4.Halted,
                    "Once tripped, the latch must stay Halted=true even after equity fully recovers to a brand-new " +
                    "all-time high (200,000) -- sticky by design, only a manual reset (deleting the state file) clears it.");
                var s4 = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(statePath);
                Assert(s4.Tripped, "The persisted state file itself must still show Tripped=true after the recovery tick.");
                Assert(s4.HighWaterMarkUsd == 200000m,
                    "HWM must keep growing even while the latch is tripped (200,000) -- persistence and the sticky " +
                    "halt are independent concerns, not coupled.");
            }
            finally
            {
                try { if (File.Exists(statePath)) File.Delete(statePath); } catch { }
            }
        }

        // 5. ComputeCapacityScale: the three-zone decay curve described in EdgeLibrary.cs's own comments
        // (and mirrored in edge_library.json's capacityDecay block comment) -- below AumSoftCapUsd, no
        // decay (scale=1.0); between soft and hard cap, linear decay toward MinScaleFloor; at/above
        // AumHardCapUsd, floored at MinScaleFloor. Plus the liquidity haircut, which only engages once AUM
        // decay has already started biting.
        private static void TestComputeCapacityScaleThreeZoneCurve(Composition composition)
        {
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig
            { Enabled = true, AumSoftCapUsd = 250000m, AumHardCapUsd = 2000000m, MinScaleFloor = 0.35m, LiquidityRefDailyVolumeUsd = 5000000m };

            // Zone 1: at/below the soft cap -> full size, no decay, regardless of liquidity data.
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(100000m, null, cfg) == 1m,
                "AUM below the soft cap ($100k < $250k) must scale at 1.0 (no decay).");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(250000m, null, cfg) == 1m,
                "AUM exactly AT the soft cap must still scale at 1.0 (boundary is inclusive of full size).");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(100000m, 1000m, cfg) == 1m,
                "Below the soft cap, even a razor-thin symbol (ADV=$1,000) must NOT get a liquidity haircut -- " +
                "the liquidity penalty only engages once AUM decay has already started (see EdgeLibrary.cs comment); " +
                "a small paper account should not be penalized for a thin alt.");

            // Zone 2: strictly between soft and hard cap -> linear decay toward MinScaleFloor. Midpoint of
            // [250,000 .. 2,000,000] = 1,125,000 -> frac=0.5 -> scale = 1 - 0.5*(1-0.35) = 0.675 exactly.
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(1125000m, null, cfg) == 0.675m,
                "AUM at the exact midpoint between soft/hard cap, with no liquidity data, must scale to exactly 0.675. Got " +
                Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(1125000m, null, cfg));

            // Zone 2 + liquidity haircut engaged: aumScale=0.675 (<1, so the haircut applies). ADV=$4,000,000
            // is 80% of the $5,000,000 reference -> liqScale=0.8 -> final = max(0.35, 0.675*0.8=0.54) = 0.54.
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(1125000m, 4000000m, cfg) == 0.54m,
                "Once AUM decay has started (0.675 < 1), a symbol trading below the liquidity reference volume " +
                "must take an ADDITIONAL haircut (0.675 * 0.8 = 0.54), not just the AUM-only scale. Got " +
                Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(1125000m, 4000000m, cfg));

            // Zone 3: at/above the hard cap -> floored at MinScaleFloor regardless of liquidity.
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(2000000m, null, cfg) == 0.35m,
                "AUM exactly AT the hard cap must be floored at MinScaleFloor (0.35).");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(3000000m, null, cfg) == 0.35m,
                "AUM above the hard cap ($3M > $2M) must be floored at MinScaleFloor (0.35), never scale further down.");

            // Defensive/no-op paths: disabled config or null config must return full size (1.0), matching
            // the documented "additive and OFF/neutral by default" contract.
            var disabledCfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CapacityDecayConfig { Enabled = false };
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(5000000m, null, disabledCfg) == 1m,
                "A disabled CapacityDecayConfig must return 1.0 (no-op) even at extreme AUM.");
            Assert(Apex.Domains.DecisionKernel.EdgeLibrary.ComputeCapacityScale(5000000m, null, null) == 1m,
                "A null CapacityDecayConfig must return 1.0 (no-op), never throw.");
        }

        private static Apex.Domains.DecisionKernel.EdgeDecision MakeDecision(string symbol, decimal signalValue, decimal riskPerTradePct = 5m)
        {
            return new Apex.Domains.DecisionKernel.EdgeDecision
            {
                EdgeName = "test_edge",
                Symbol = symbol,
                Side = signalValue > 0m ? "SHORT" : "LONG",
                RiskPerTradePct = riskPerTradePct,
                HoldIntervals = 6,
                CatastropheStopBps = 300m,
                SignalValue = signalValue
            };
        }

        // 10. Phase D end-to-end gate proof. The latch math (boundary, stickiness, HWM persistence) is
        // covered above, and SizePortfolio on an empty decision list is covered by the degenerate-input
        // test -- but NOTHING verified the link between them: that a TRIPPED breaker actually yields ZERO
        // new entries at every site that routes. That link is a one-line ternary/early-return at four
        // separate call sites, exactly the kind of wiring a refactor removes silently (the same failure
        // shape as the retention-allowlist and EL_ENTRY-adoption bug classes). Losing it would leave the
        // breaker "enabled" in config, logging TRIPPED, while entries kept flowing -- the single worst
        // failure mode before real money, since this latch is the last line against ruin. Guard all four.
        private static void TestCircuitBreakerGatesHaltEntriesAtEverySite(Composition composition)
        {
            string op = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "applications", "Operator", "Program.cs"));
            string live = ReadLiveExecutionSource(composition);

            // Operator sites: the live $100k paper track, the executor dry-run, and the backtest sim all
            // gate routing on Halted by substituting an EMPTY decision list.
            int emptyOnHalt = 0, idx = 0;
            while ((idx = op.IndexOf("Halted", idx, StringComparison.Ordinal)) >= 0)
            {
                // look ahead a short window for the empty-decision substitution that follows the gate
                int end = Math.Min(op.Length, idx + 200);
                if (op.IndexOf("new List<Apex.Domains.DecisionKernel.EdgeDecision>()", idx, end - idx, StringComparison.Ordinal) >= 0)
                    emptyOnHalt++;
                idx += 1;
            }
            Assert(emptyOnHalt >= 3,
                "All three Operator routing sites (edgelib-paper-track's live $100k proof track, the executor dry-run, and the backtest simulation) must substitute an EMPTY EdgeDecision list when the circuit breaker reports Halted. Found " + emptyOnHalt.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". If a gate was refactored away the breaker would log TRIPPED while entries kept flowing -- restore it deliberately rather than weaken this test.");

            // Live orchestrator: the gate is now DELEGATED to CircuitBreakerLatch.ApplyGate, which is
            // pure and covered by TestCircuitBreakerGateActuallyEmptiesDecisions -- a real behavioural
            // test that calls it and asserts the decision list comes back empty.
            //
            // Rewritten 2026-08-07, and how it broke is the argument for that test existing. The old
            // version searched THIS source for the literal "CIRCUIT_BREAKER_TRIPPED" and for
            // "new List<EdgeDecision>()" within 400 characters of it. Extracting the gate into a
            // testable function moved the literal into a named constant in another file, and the test
            // FAILED -- not because the breaker stopped working, but because the code got better. A
            // check that fires on an improvement and stays silent on a logic change that keeps the
            // strings is measuring the wrong thing.
            //
            // What survives here is the one thing source text can honestly prove: that the orchestrator
            // still calls the gate at all. If someone deletes the call, no behavioural test of the pure
            // function would notice, because the function would still be correct and simply unused.
            Assert(live.IndexOf("CircuitBreakerLatch.ApplyGate", StringComparison.Ordinal) >= 0,
                "The live EdgeLibrary orchestrator must route its circuit-breaker decision through "
                + "CircuitBreakerLatch.ApplyGate. Behaviour is covered by "
                + "TestCircuitBreakerGateActuallyEmptiesDecisions; this asserts only that the call site "
                + "still exists, which no test of the pure function can detect.");
            int liveGate = live.IndexOf("ApplyGate(cbResult.Halted", StringComparison.Ordinal);
            Assert(liveGate >= 0, "The orchestrator must pass the latch verdict into the gate: ApplyGate(cbResult.Halted, ...).");
            int liveWindowStart = Math.Max(0, liveGate);
            string liveWindow = live.Substring(liveWindowStart, Math.Min(live.Length - liveWindowStart, 700));
            Assert(liveWindow.IndexOf("return", StringComparison.Ordinal) >= 0,
                "The orchestrator must feed the latch's Halted verdict into the gate and RETURN before "
                + "placing orders -- a logged-but-unenforced trip is worse than no breaker, because it "
                + "looks safe.");

            // The breaker must never gate EXITS: halting new entries is safety, blocking exits would trap
            // capital in a drawdown. Verified structurally -- the exit/close loop runs before the gate.
            int gateIdx = op.IndexOf("var decisions = cbResult.Halted", StringComparison.Ordinal);
            int closeIdx = op.IndexOf("EdgeLedger.ShouldClose", StringComparison.Ordinal);
            Assert(closeIdx >= 0 && gateIdx >= 0 && closeIdx < gateIdx,
                "Position CLOSING must run BEFORE the circuit-breaker entry gate: the breaker halts new entries only. If exits ever fell behind the gate, a tripped breaker would trap open positions in a deepening drawdown -- the opposite of its purpose.");
        }

        // The shipped edge_library.json must be REAL JSON, and the loader must reject anything that is
        // not. This test could not have existed before 2026-08-06: the loader was a set of regexes, and
        // any test would have read the file through those same regexes -- the instrument sharing the
        // blind spot with the thing it checks. The file spent at least a day genuinely invalid (two
        // missing closing braces, so execution and edges were nested inside symbolLiquidityCap) with
        // every test green.
        private static void TestShippedEdgeLibraryConfigIsRealJsonAndLoadsTheLiveEdge(Composition composition)
        {
            string path = Path.Combine(composition.Paths.ConfigurationRoot ?? string.Empty, "defaults", "edge_library.json");
            Assert(File.Exists(path), "edge_library.json must exist at " + path);

            // The loader IS the strict parser now, so "it loaded without recording a parse error" is
            // exactly the assertion that the file is real JSON. No second JSON reader is used here on
            // purpose -- a test that brings its own parser can disagree with the one production uses,
            // and then neither is authoritative.
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(path);
            Assert(string.IsNullOrEmpty(Apex.Domains.DecisionKernel.EdgeLibrary.LastParseError),
                "Loading the shipped config must not report a parse error, got: " + Apex.Domains.DecisionKernel.EdgeLibrary.LastParseError);
            Assert(lib.Edges.Count > 0, "Loader must return the configured edges.");
            Assert(lib.CircuitBreaker != null && lib.CircuitBreaker.Enabled,
                "The circuit breaker must stay enabled in the shipped config.");

            // Malformed input must fail CLOSED -- no edges -- and say why, rather than salvaging
            // fragments of a configuration nobody authored.
            var broken = Apex.Domains.DecisionKernel.EdgeLibrary.FromJsonString("{ \"edges\": [ { \"name\": \"x\" ");
            Assert(broken.Edges.Count == 0, "A malformed config must yield no edges, not a partial parse.");
            Assert(!string.IsNullOrEmpty(Apex.Domains.DecisionKernel.EdgeLibrary.LastParseError),
                "A malformed config must record why it failed.");
        }

        // THE GATE BETWEEN A DECISION AND REAL MONEY (added 2026-08-15).
        //
        // ValidationSuite halts the deploy when the CODE is wrong. Nothing read the CONFIG -- and the
        // config is where riskPerTradePct, catastropheStopBps, maxConcurrent and maxGrossExposurePct
        // live. So the one file that decides how much of a real account is at risk was the one file no
        // gate looked at.
        //
        // WHAT THAT COST, 2026-08-14: riskPerTradePct 6 -> 10 and maxGrossExposurePct 85 -> 160 shipped
        // to a real-money account, argued from a bench that modelled 80 symbols with a dead mark cache
        // and a stop that a stale cache had silently disabled. Both reverted the same day. No test could
        // have caught it, because no test was looking.
        //
        // The rule is deliberately weak enough to be usable and strong enough to bite: every tunable an
        // ENABLED edge carries must appear in approved_values.json with the evidence that produced it,
        // OR carry an explicit operator_override with a reason. Shipping ahead of measurement stays
        // possible -- it just becomes a thing someone wrote down rather than a thing that happened.
        //
        // DISABLED edges are not checked. They cannot place an order, and demanding evidence for values
        // nobody trades would train people to add rows without meaning them, which is worse than no gate.
        private static void TestEveryLiveTunableIsAccountedFor(Composition composition)
        {
            string cfgDir = composition.Paths.ConfigurationRoot ?? string.Empty;
            string cfgPath = Path.Combine(cfgDir, "defaults", "edge_library.json");
            string approvedPath = Path.Combine(cfgDir, "approved_values.json");

            Assert(File.Exists(cfgPath), "edge_library.json must exist at " + cfgPath);
            Assert(File.Exists(approvedPath),
                "approved_values.json must exist at " + approvedPath + ". It is the record of which live "
                + "risk settings have evidence behind them; without it every value is unaccounted for and "
                + "this gate cannot answer its question.");

            string approved = File.ReadAllText(approvedPath);
            string cfgRaw = File.ReadAllText(cfgPath);

            // Read the config through the SAME loader production uses. A test that brings its own parser
            // can disagree with the one that actually runs, and then neither is authoritative -- the
            // reason the previous test in this file makes the same choice.
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(cfgPath);
            Assert(string.IsNullOrEmpty(Apex.Domains.DecisionKernel.EdgeLibrary.LastParseError),
                "Config must parse before its values can be checked: " + Apex.Domains.DecisionKernel.EdgeLibrary.LastParseError);

            var unaccounted = new List<string>();

            foreach (var e in lib.Edges)
            {
                if (!e.Enabled) continue;

                // Locate this edge's block, so a value approved for one edge cannot silently satisfy
                // another. Two edges may legitimately run different stops.
                int b = approved.IndexOf("\"" + e.Name + "\"", StringComparison.OrdinalIgnoreCase);
                if (b < 0)
                {
                    unaccounted.Add(e.Name + " :: the whole edge is absent from approved_values.json");
                    continue;
                }
                int end = approved.IndexOf("\n    },", b, StringComparison.Ordinal);
                string block = end > b ? approved.Substring(b, end - b) : approved.Substring(b);

                // ENUMERATE WHAT THE CONFIG ACTUALLY CONTAINS -- do not tick off a list of names.
                //
                // The first version of this gate checked six known tunables and passed if each matched.
                // That is a roll-call, not a fence: a tunable the list does not name is not merely
                // unchecked, it is INVISIBLE. Caught the same day it shipped, by a real event rather
                // than a hypothetical -- kellyWinRatePct, kellyProfitFactor and kellyFractionMultiplier
                // appeared on the live edge, changing riskPerTradePct from the sizing TARGET into a
                // ceiling with the actual size derived from a Kelly formula, and this gate said PASS.
                //
                // A gate that answers "the values I know about are fine" while the semantics of the
                // money path change underneath it is worse than no gate, because it is reassuring.
                foreach (var key in NumericKeysOf(EdgeBlockOf(cfgRaw, e.Name)))
                {
                    CheckTunable(unaccounted, block, e.Name, key.Key, key.Value);
                }
            }

            if (lib.Risk != null)
            {
                CheckTunable(unaccounted, approved, "risk", "maxGrossExposurePct", lib.Risk.MaxGrossExposurePct);
                CheckTunable(unaccounted, approved, "risk", "maxSingleNotionalPct", lib.Risk.MaxSingleNotionalPct);
            }
            if (lib.CircuitBreaker != null && lib.CircuitBreaker.Enabled)
            {
                CheckTunable(unaccounted, approved, "circuitBreaker", "maxDrawdownPct", lib.CircuitBreaker.MaxDrawdownPct);
            }

            Assert(unaccounted.Count == 0,
                "LIVE RISK SETTINGS WITH NO EVIDENCE BEHIND THEM -- deploy halted.\n  "
                + string.Join("\n  ", unaccounted.ToArray())
                + "\n\nEither measure the value and add a row to product/configuration/approved_values.json "
                + "citing the evidence, or add \"operator_override\" with a reason and a date. Shipping ahead "
                + "of measurement is allowed; shipping something nobody can account for is not.");
        }

        // Returns the raw JSON text of one edge's object, so its keys can be enumerated as they are
        // written rather than as the loader's typed fields happen to expose them. A field the loader
        // does not model is exactly the field most likely to be new, and therefore least likely to
        // have evidence behind it.
        private static string EdgeBlockOf(string raw, string edgeName)
        {
            int at = raw.IndexOf("\"" + edgeName + "\"", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return string.Empty;
            int open = raw.LastIndexOf('{', at);
            if (open < 0) return string.Empty;
            int depth = 0;
            for (int i = open; i < raw.Length; i++)
            {
                if (raw[i] == '{') depth++;
                else if (raw[i] == '}')
                {
                    depth--;
                    if (depth == 0) return raw.Substring(open, i - open + 1);
                }
            }
            return raw.Substring(open);
        }

        // Every "key": <number> pair in a block, minus the ones that are documentation or identity.
        // Underscore-prefixed keys are this codebase's convention for decision notes -- they carry
        // dates and rationale, never behaviour.
        private static List<KeyValuePair<string, decimal>> NumericKeysOf(string block)
        {
            var found = new List<KeyValuePair<string, decimal>>();
            if (string.IsNullOrEmpty(block)) return found;
            foreach (Match m in Regex.Matches(block, "\"([A-Za-z_][A-Za-z0-9_]*)\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)",
                                              RegexOptions.CultureInvariant))
            {
                string key = m.Groups[1].Value;
                if (key.Length > 0 && key[0] == '_') continue;
                decimal v;
                if (!decimal.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v)) continue;
                found.Add(new KeyValuePair<string, decimal>(key, v));
            }
            return found;
        }

        // Matches on the VALUE, not merely on the key being present. A row that records 6 does not
        // approve 10, which is exactly the substitution that reached real money on 2026-08-14.
        private static void CheckTunable(List<string> unaccounted, string block, string owner,
                                         string key, decimal live)
        {
            int k = block.IndexOf("\"" + key + "\"", StringComparison.OrdinalIgnoreCase);
            if (k < 0)
            {
                unaccounted.Add(owner + "." + key + " = " + Fmt(live) + " -- no row in approved_values.json");
                return;
            }
            // Take the window after the key so "value" and "operator_override" are read from THIS row.
            int stop = block.IndexOf("},", k, StringComparison.Ordinal);
            string row = stop > k ? block.Substring(k, stop - k) : block.Substring(k);

            if (row.IndexOf("operator_override", StringComparison.OrdinalIgnoreCase) >= 0) return;

            var m = Regex.Match(row, "\"value\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)", RegexOptions.CultureInvariant);
            decimal recorded;
            if (!m.Success ||
                !decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out recorded))
            {
                unaccounted.Add(owner + "." + key + " = " + Fmt(live) + " -- its row records no readable value");
                return;
            }
            if (recorded != live)
            {
                unaccounted.Add(owner + "." + key + " = " + Fmt(live) + " but approved_values.json records "
                                + Fmt(recorded));
            }
        }

        private static string Fmt(decimal d)
        {
            return d.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // Symbols this account is not PERMITTED to trade must never be routed by the enabled edge.
        //
        // WHAT HAPPENED (2026-08-07). Tokenized-equity perps -- AAPL, NVDA, TSLA, SPY, SAMSUNG,
        // SKHYNIX, GS and 50 more -- reject every order with -4411 "Please sign TradFi-Perps agreement
        // contract fapi". This account holds no such agreement, so those orders cannot reach the book
        // at all. On 2026-07-29 the signal favoured them and 918 entry orders died that way in a
        // single day. Nothing noticed for ten days, because a rejected placement costs API calls and
        // not money: no equity moves, no reconciliation shifts, no per-trade statistic changes.
        //
        // The exclusion already existed in the shipped config -- on funding_harvest_crypto, which is
        // DISABLED. funding_momentum_neutral, the only enabled edge, carried its own 8-symbol list and
        // never inherited it. That is the failure this test exists for, and it is a failure of
        // INHERITANCE, not of the exclusion mechanism: excludeSymbols itself is already covered
        // behaviourally (Program.cs, "excludeSymbols: a symbol on the exclude list is never routed").
        // What was missing is anything asserting that the ENABLED edge actually carries the list.
        //
        // Deliberately routed rather than merely inspected. Asserting the list contains a string only
        // proves someone typed it; routing a snapshot where every untradeable symbol carries funding
        // far above threshold proves the routing path honours it. A test that reads the same field the
        // config sets, and stops there, is the kind of tautology this suite has too many of already.
        private static void TestEnabledEdgeRefusesSymbolsTheExchangeWillNotAccept(Composition composition)
        {
            string path = Path.Combine(composition.Paths.ConfigurationRoot ?? string.Empty, "defaults", "edge_library.json");
            Assert(File.Exists(path), "edge_library.json must exist at " + path);
            var lib = Apex.Domains.DecisionKernel.EdgeLibrary.LoadFromJson(path);

            // A representative sample across the categories seen in el_fill_events.jsonl: US single
            // names, an ETF, an index product, and non-US listings. If the mechanism works for these it
            // works for the rest of the list; naming all 56 here would just duplicate the config.
            string[] mustNeverRoute = { "AAPLUSDT", "NVDAUSDT", "TSLAUSDT", "SPYUSDT", "QQQUSDT",
                                        "SAMSUNGUSDT", "SKHYNIXUSDT", "GSUSDT", "SOXLUSDT", "HK1810USDT" };

            var enabled = lib.Edges.FirstOrDefault(e => e.Enabled);
            Assert(enabled != null, "The shipped config must have exactly one enabled edge to protect.");
            foreach (string sym in mustNeverRoute)
            {
                Assert(enabled.ExcludeSymbols != null && enabled.ExcludeSymbols.Contains(sym),
                    "The ENABLED edge (" + enabled.Name + ") must exclude " + sym + ": the exchange "
                    + "rejects every order to it with -4411 (TradFi-Perps agreement not signed), so "
                    + "routing it burns entry cycles on an order that can never be placed.");
            }

            // Funding far above any configured threshold, so nothing but the exclusion can stop them.
            var snapshot = new Dictionary<string, decimal>();
            foreach (string sym in mustNeverRoute)
                snapshot[sym] = 0.0090m;
            snapshot["ETHUSDT"] = 0.0090m;          // control: a tradeable symbol on identical funding

            var decisions = lib.Route(snapshot);
            foreach (var d in decisions)
            {
                Assert(Array.IndexOf(mustNeverRoute, d.Symbol) < 0,
                    "Routed " + d.Symbol + ", which the exchange will not accept an order for. The "
                    + "exclusion list is present but the routing path is not honouring it.");
            }
            // The control proves the snapshot was strong enough to route at all -- without it, an edge
            // that routed NOTHING (wrong type, threshold above 90 bps, disabled) would pass this test
            // while proving nothing whatsoever.
            Assert(decisions.Any(d => d.Symbol == "ETHUSDT"),
                "Control symbol ETHUSDT must route on 90 bps funding; if it does not, this test is "
                + "passing vacuously and proves nothing about the exclusions.");
        }

        // A HIGH-WATER MARK MUST NEVER DECREASE (added 2026-08-08).
        //
        // The live caller passes the current equity as highWaterMarkSoFar and relies on the latch file
        // to remember the real peak. When Load fell through to an empty state on an unreadable file,
        // max(equity, 0) was the current equity and Save wrote it back as the new peak. Observed live:
        // the mainnet latch fell from a 311.52 peak to 287.10, moving the halt level down by $17 with
        // nothing reporting it. A peak that decreases is impossible by definition.
        //
        // The failure COUNTER for this was added on 2026-08-06 and the behaviour was left unchanged --
        // it counted the problem without preventing it. This test is on the behaviour.
        private static void TestUnreadableLatchNeverLowersTheHighWaterMark(Composition composition)
        {
            string dir = Path.Combine(Path.GetTempPath(), "apex_latch_hwm_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "cb.json");
                var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig
                {
                    Enabled = true,
                    MaxDrawdownPct = 30m
                };

                // Establish a real peak of 311.52, then let equity fall to 287.
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 311.52m, 311.52m, cfg);
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 287.04m, 287.04m, cfg);
                var kept = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(path);
                Assert(kept.HighWaterMarkUsd == 311.52m,
                    "A falling equity must not lower the peak. Got " + kept.HighWaterMarkUsd);

                // TRUNCATION, not a lock. A lock breaks the read AND the write, so the peak would
                // survive even without the fix and the test would prove nothing. A truncated file is
                // both the likelier corruption and the one that actually bites: it parses cleanly,
                // yields no peak, throws no exception, and the write that follows succeeds.
                File.WriteAllText(path, "{ \"tripped\": false, \"trippedAtUtc\": \"\", \"trip");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 287.04m, 287.04m, cfg);

                var after = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(path);
                Assert(after.HighWaterMarkUsd != 287.04m,
                    "A DAMAGED latch must never be overwritten with today's equity as the new peak. "
                    + "Got " + after.HighWaterMarkUsd + ", i.e. the current balance was written back as "
                    + "the high-water mark. That silently lowers the halt level and hands the account "
                    + "more rope -- observed live on 2026-08-08 as a peak falling 311.52 -> 287.10.");

                // And a genuinely ABSENT file must still behave as a fresh latch, or a first run could
                // never establish a peak at all.
                string fresh = Path.Combine(dir, "fresh.json");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(fresh, 500m, 500m, cfg);
                Assert(Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(fresh).HighWaterMarkUsd == 500m,
                    "An ABSENT latch is a legitimate fresh start and must still record its first peak.");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // A DELETED latch must not be indistinguishable from a FRESH one (added 2026-08-14).
        //
        // The 2026-08-08 fix closed the UNREADABLE door and left ABSENT open, on the reasoning that a new
        // latch legitimately starts empty. Found live one week later: the mainnet peak read 293.81 against
        // a seeded 311.52. Evaluate takes Math.Max and cannot lower a peak, so no sequence of equities
        // explains that number -- only a lost file, re-seeded through the absent branch at the balance of
        // the day. $12.39 of extra rope on the halt level, reported by nothing.
        //
        // This test is on the behaviour, and it asserts BOTH directions: a deleted latch recovers, and a
        // genuinely fresh one still starts clean -- because a fix that made every absent latch refuse to
        // establish a first peak would break the first run of every new account.
        private static void TestDeletedLatchRecoversItsPeakFromTheJournal(Composition composition)
        {
            string dir = Path.Combine(Path.GetTempPath(), "apex_latch_journal_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.CircuitBreakerConfig
                {
                    Enabled = true,
                    MaxDrawdownPct = 30m
                };

                string path = Path.Combine(dir, "cb.json");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 311.52m, 311.52m, cfg);
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 293.81m, 293.81m, cfg);

                // THE EXACT LIVE EVENT: the state file disappears mid-life, and the next cycle arrives
                // with today's equity as its only claim about the peak.
                File.Delete(path);
                var recovered = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(path, 293.81m, 293.81m, cfg);

                Assert(recovered.HighWaterMark == 311.52m,
                    "A DELETED latch must recover its true peak from the journal, not re-seed at today's "
                    + "equity. Got " + recovered.HighWaterMark + " -- at a 30% cap that moves the halt "
                    + "level from 218.06 to 205.67 and hands the account rope nothing reports.");

                var reloaded = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(path);
                Assert(reloaded.HighWaterMarkUsd == 311.52m,
                    "Recovery must also self-heal the state file, or every subsequent cycle pays the "
                    + "journal read. Got " + reloaded.HighWaterMarkUsd);

                // A TRIP must survive the same loss. A latch that forgets it tripped resumes trading on
                // the next restart, which is precisely what the sticky semantics exist to prevent.
                string tp = Path.Combine(dir, "tripped.json");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(tp, 1000m, 1000m, cfg);
                var tripped = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(tp, 600m, 600m, cfg);
                Assert(tripped.Halted, "Control: a 40% drawdown against a 30% cap must trip. If it does "
                    + "not, the rest of this block proves nothing.");
                File.Delete(tp);
                var afterLoss = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(tp, 1000m, 1000m, cfg);
                Assert(afterLoss.Halted,
                    "A tripped latch whose state file is deleted must stay tripped -- even at an equity "
                    + "that would not trip it on its own. Got Halted=false, i.e. losing one file silently "
                    + "resumes a halted account.");

                // AND THE OTHER DIRECTION. With no journal there is no history, so a first run must still
                // be free to establish its first peak.
                string fresh = Path.Combine(dir, "fresh.json");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(fresh, 500m, 500m, cfg);
                Assert(Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(fresh).HighWaterMarkUsd == 500m,
                    "A latch with no journal is a genuine fresh start and must still record its first peak.");

                // The journal must stay CHEAP: it is written on every Evaluate call but must only grow on
                // a real new peak, or the live cycle appends a line every few seconds forever.
                string q = Path.Combine(dir, "quiet.json");
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(q, 100m, 100m, cfg);
                for (int i = 0; i < 20; i++) Apex.Domains.DecisionKernel.CircuitBreakerLatch.Evaluate(q, 95m, 95m, cfg);
                int lines = File.ReadAllLines(Apex.Domains.DecisionKernel.CircuitBreakerLatch.PeakJournalPath(q)).Length;
                Assert(lines == 1,
                    "The journal must append only when the peak RISES. 21 calls at or below the peak "
                    + "produced " + lines + " lines; on the live cycle's cadence that is an unbounded file.");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // An UNREADABLE ledger must not be indistinguishable from an EMPTY one (added 2026-08-07).
        //
        // Load() wrapped everything in one try/catch returning a fresh EdgeLedgerState. The live call
        // site passes capital0IfNew = 10000m, so one transient read failure told the engine it holds
        // no positions on a $10,000 account: twelve real positions stop being managed, and sizing goes
        // to 6% of a fabricated $10,000 (~$600) instead of the ~$17 a $283 account should place. The
        // read happens while APEX-Backup copies runtime/, so a sharing violation is a live scenario,
        // not a thought experiment. Same defect class as CircuitBreakerLatch's -- fixed there on
        // 2026-08-06, left here.
        //
        // Counters are process-static, so this asserts on a DELTA.
        private static void TestUnreadableLedgerIsNotMistakenForAnEmptyOne(Composition composition)
        {
            string dir = Path.Combine(Path.GetTempPath(), "apex_ledger_load_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // 1. ABSENT is legitimate and must stay the permissive path -- a genuinely new ledger
                //    really does hold nothing.
                string missing = Path.Combine(dir, "not_there.json");
                var fresh = Apex.Domains.DecisionKernel.EdgeLedger.Load(missing, 10000m);
                Assert(fresh != null && !fresh.LoadFailed,
                    "An ABSENT ledger is a legitimate fresh start and must NOT be flagged as failed.");

                // 2. PRESENT BUT LOCKED is the real scenario. FileShare.None reproduces exactly what a
                //    backup copy does to this file. Holding the lock is what makes this a behavioural
                //    test rather than an assertion that a flag can be set.
                string locked = Path.Combine(dir, "ledger.json");
                File.WriteAllText(locked, "{\"capital0\":283.0,\"realized\":-27.9,\"closedCount\":381,\"open\":[]}");
                int before = Apex.Domains.DecisionKernel.EdgeLedger.StateLoadFailures;
                using (var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var blocked = Apex.Domains.DecisionKernel.EdgeLedger.Load(locked, 10000m);
                    Assert(blocked != null && blocked.LoadFailed,
                        "A ledger that EXISTS but cannot be read must come back flagged, not as an "
                        + "empty book. Without the flag the engine trades a $283 account as a $10,000 "
                        + "one and stops managing every open position.");
                    Assert(Apex.Domains.DecisionKernel.EdgeLedger.StateLoadFailures == before + 1,
                        "The read failure must be COUNTED, so a persistent one is visible rather than "
                        + "being ridden out silently cycle after cycle.");
                }

                // 3. Once the lock clears the same file must load normally -- the flag is a report of a
                //    real condition, not a latch that poisons the ledger after one bad read.
                var ok = Apex.Domains.DecisionKernel.EdgeLedger.Load(locked, 10000m);
                Assert(ok != null && !ok.LoadFailed && ok.ClosedCount == 381 && ok.Capital0 == 283.0m,
                    "After the lock releases the ledger must load normally and carry its real values, "
                    + "not the capital0IfNew fallback. Got closedCount=" + (ok == null ? -1 : ok.ClosedCount));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // The latch's persistence FAILURES must be counted, not swallowed (added 2026-08-06).
        // WriteAtomic deliberately rethrows so a partial write cannot be mistaken for a good one, and
        // Save() used to swallow that exception -- leaving the in-memory latch saying TRIPPED while the
        // file on disk said otherwise, with the next restart reading the file. That is how a real halt
        // silently becomes a resumed one. Load() had the mirror problem: an unreadable file fell through
        // to a default whose Tripped is false, the permissive answer, by the same path as a genuinely
        // absent file.
        //
        // Counters are process-static, so this asserts on DELTAS -- an absolute check would depend on
        // whatever ran before it in the suite.
        private static void TestCircuitBreakerPersistenceFailuresAreCounted(Composition composition)
        {
            int saveBefore = Apex.Domains.DecisionKernel.CircuitBreakerLatch.SaveFailures;
            int loadBefore = Apex.Domains.DecisionKernel.CircuitBreakerLatch.LoadFailures;

            // A directory standing where the state file should be: every write against it throws.
            string blocked = Path.Combine(Path.GetTempPath(), "apex_cb_blocked_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(blocked);
            try
            {
                var st = new Apex.Domains.DecisionKernel.CircuitBreakerLatchState
                {
                    Tripped = true,
                    TrippedAtUtc = DateTime.UtcNow.ToString("o"),
                    TrippedAtDrawdownPct = 16.67m,
                    HighWaterMarkUsd = 120000m
                };

                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Save(blocked, st);
                Assert(Apex.Domains.DecisionKernel.CircuitBreakerLatch.SaveFailures == saveBefore + 1,
                    "A failed latch Save must increment SaveFailures. A save that fails silently means the " +
                    "on-disk breaker disagrees with the in-memory one and a restart resumes trading after a halt.");
                Assert(!string.IsNullOrEmpty(Apex.Domains.DecisionKernel.CircuitBreakerLatch.LastError),
                    "A failed latch Save must retain why it failed.");

                // Save must NOT throw: failing to persist the breaker cannot be allowed to crash the loop
                // that is still enforcing it in memory.
                Apex.Domains.DecisionKernel.CircuitBreakerLatch.Save(blocked, st);

                // Load's failure branch needs a file that EXISTS but cannot be read. A directory does
                // not work: File.Exists is false for one, so Load takes the "absent" path and correctly
                // does not count a failure. That was the first version of this test and it was wrong --
                // it asserted a counter would move on a path that is a legitimate no-op.
                string locked = Path.Combine(blocked, "latch.json");
                File.WriteAllText(locked, "{}");
                using (var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var loaded = Apex.Domains.DecisionKernel.CircuitBreakerLatch.Load(locked);
                    Assert(Apex.Domains.DecisionKernel.CircuitBreakerLatch.LoadFailures == loadBefore + 1,
                        "A latch file that exists but cannot be read must increment LoadFailures -- 'absent' " +
                        "and 'unreadable' must not be indistinguishable on the mechanism that stops the " +
                        "account bleeding, because the default they share reports Tripped=false.");
                    Assert(loaded != null && !loaded.Tripped,
                        "A failed Load still returns a usable default; the counter is what makes it visible.");
                }
            }
            finally
            {
                try { Directory.Delete(blocked, true); } catch { }
            }
        }

        // BEHAVIOURAL test of the circuit-breaker gate (2026-08-07). Replaces reliance on
        // TestCircuitBreakerGatesHaltEntriesAtEverySite, which reads Program.cs and
        // FastLoopOrchestrator*.cs as TEXT and asserts the strings "Halted" and
        // "new List<EdgeDecision>()" appear within 200 characters of each other. That test breaks on
        // a rename and passes on a logic change that keeps the strings -- it checks the shape of the
        // source, never what the code does. It stays, because a source-shape check still catches a
        // deleted gate, but it is no longer the only thing standing behind the mechanism that halts
        // the account at 15% drawdown.
        //
        // This calls the gate and asserts on what comes back.
        private static void TestCircuitBreakerGateActuallyEmptiesDecisions(Composition composition)
        {
            var decisions = new List<Apex.Domains.DecisionKernel.EdgeDecision>
            {
                new Apex.Domains.DecisionKernel.EdgeDecision { Symbol = "BTCUSDT", Side = "LONG" },
                new Apex.Domains.DecisionKernel.EdgeDecision { Symbol = "ETHUSDT", Side = "SHORT" },
                new Apex.Domains.DecisionKernel.EdgeDecision { Symbol = "SOLUSDT", Side = "LONG" }
            };

            var tripped = Apex.Domains.DecisionKernel.CircuitBreakerLatch.ApplyGate(true, decisions);
            Assert(tripped.EntriesHalted, "A tripped breaker must report entries halted.");
            Assert(tripped.Decisions != null && tripped.Decisions.Count == 0,
                "A tripped breaker must leave ZERO decisions. Anything else means orders can still be "
                + "placed while the breaker reports TRIPPED, which is worse than no breaker because it "
                + "looks safe. Got " + (tripped.Decisions == null ? -1 : tripped.Decisions.Count));
            Assert(tripped.RoutedDecisionCount == 0, "A tripped breaker must route zero decisions.");
            Assert(string.Equals(tripped.Blocker, Apex.Domains.DecisionKernel.CircuitBreakerLatch.TrippedBlocker,
                       StringComparison.Ordinal),
                "A tripped breaker must publish the CIRCUIT_BREAKER_TRIPPED blocker -- without it the "
                + "halt is invisible in runtime truth.");

            var open = Apex.Domains.DecisionKernel.CircuitBreakerLatch.ApplyGate(false, decisions);
            Assert(!open.EntriesHalted, "An untripped breaker must not report a halt.");
            Assert(open.Decisions != null && open.Decisions.Count == 3,
                "An untripped breaker must pass every decision through untouched. A breaker that "
                + "silently drops entries when it has NOT tripped is a different failure, and just as "
                + "invisible. Got " + (open.Decisions == null ? -1 : open.Decisions.Count));
            Assert(open.RoutedDecisionCount == 3, "An untripped breaker must route all decisions.");
            Assert(string.IsNullOrEmpty(open.Blocker), "An untripped breaker must publish no blocker.");

            // Degenerate input must not throw: the decision cycle has to survive an empty book.
            var empty = Apex.Domains.DecisionKernel.CircuitBreakerLatch.ApplyGate(true, null);
            Assert(empty.Decisions != null && empty.Decisions.Count == 0,
                "A null decision list must yield an empty one, not a null reference.");
        }

        // The two accounting fixes of 2026-08-07, locked by behaviour.
        //
        // Both were found by reconciling APEX against sources it cannot control -- the exchange
        // balance and Binance's published funding history -- and both had gone unnoticed for the
        // life of the account because every internal check compared the system to itself.
        private static void TestRealizedPnlBooksTheActualFillNotTheConfiguredStop(Composition composition)
        {
            // SHORT at 100, stop 300bps. A stop that actually fills at 104 lost 400bps, not 300.
            var p = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "BTCUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                Notional = 10000m, StopBps = 300m, HoldIntervals = 6, ExitStopped = true,
                AccruedCarryBps = 0m, CarryUpdatedThroughMs = 1
            };

            decimal modelled = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsd(p, 104m, 0, 0m, true);
            Assert(Math.Abs(modelled - (-300m)) < 0.5m,
                "SIMULATION semantics must still book a stop at exactly its configured width (-300bps "
                + "on $10k = -$300). The backtest prices slippage separately and must not change. Got " + modelled);

            decimal actual = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsdAtFill(p, 104m, 0, 0m);
            Assert(Math.Abs(actual - (-400m)) < 0.5m,
                "LIVE semantics must book the ACTUAL fill: a SHORT from 100 closed at 104 lost 400bps "
                + "= -$400, not the configured -$300. Discarding the real fill price is what made the "
                + "ledger claim ~12.7 bps per trade more than the exchange held. Got " + actual);
            Assert(actual < modelled,
                "Booking the real fill of a stop that slipped must be WORSE than the modelled stop. "
                + "If it is not, the fix has inverted the sign of the correction.");

            // No usable fill price must fall back to the modelled outcome, never to zero.
            decimal fallback = Apex.Domains.DecisionKernel.EdgeLedger.RealizedUsdAtFill(p, 0m, 0, 0m);
            Assert(Math.Abs(fallback - (-300m)) < 0.5m,
                "With no usable fill price the live path must fall back to the modelled stop, not book "
                + "zero PnL. A missing price must never look like a break-even trade. Got " + fallback);
        }

        private static void TestCarryAccruesOneIntervalAtItsOwnRate(Composition composition)
        {
            // A SHORT collects funding. Three intervals at three DIFFERENT rates.
            var p = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "HFTUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                Notional = 10000m, StopBps = 1600m, HoldIntervals = 6
            };
            long H8ms = 8L * 3600L * 1000L;

            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, 0.003035m, H8ms);
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, 0.003357m, 2 * H8ms);
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, 0.008640m, 3 * H8ms);

            // Each rate applies to its OWN interval: (0.003035 + 0.003357 + 0.008640) * 10000 = 150.32
            decimal expected = (0.003035m + 0.003357m + 0.008640m) * 10000m;
            Assert(Math.Abs(p.AccruedCarryBps - expected) < 0.01m,
                "Each interval must accrue at the rate observed FOR THAT INTERVAL. Expected "
                + expected + " bps, got " + p.AccruedCarryBps + ". The old code multiplied one "
                + "snapshot by the interval count, which on these exact live rates recorded -312.46 "
                + "bps where the settled prints say -150.32.");

            // A tick that arrives several intervals late must accrue ONE interval, not back-fill the
            // gap with today's rate. Late carry is recoverable; wrong carry is not.
            var q = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "HFTUSDT", Side = "SHORT", EntryMs = 0, EntryPrice = 100m, EntryRate = 0m,
                Notional = 10000m, StopBps = 1600m, HoldIntervals = 6
            };
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(q, 0.010000m, 3 * H8ms);
            Assert(Math.Abs(q.AccruedCarryBps - 100m) < 0.01m,
                "A tick three intervals late must accrue ONE interval (100 bps), not three (300 bps) "
                + "at a rate that was never in force for the earlier two. Got " + q.AccruedCarryBps);
        }

        // Stage 6 fractional Kelly. REWRITTEN 2026-08-18 -- the previous version could not fail.
        //
        // It computed its own expectation with `decimal fullKelly = w - (1m - w) / pf;` -- the exact
        // expression under test -- and asserted the production code agreed with that copy. A test that
        // re-implements its subject passes for ANY formula, right or wrong, and this one blessed a
        // wrong one for three days. It is the class of test this project deleted 85 of on 2026-08-06.
        //
        // The calibration it shipped with says the rest: win rate 86.4%, profit factor 0.42. A profit
        // factor below 1 means the strategy loses money -- 42 cents won per dollar lost. The old
        // formula turned that into "stake 54% of capital", quarter-Kelly 13.5%, clamped to the 6%
        // ceiling and sized. Kelly exists to refuse exactly that bet.
        //
        // This version asserts PROPERTIES, with every expected number computed by hand in the comment
        // so that no shared expression can hide a shared mistake.
        private static void TestKellySizing_WithCalibration_UsesKellyFormula(Composition composition)
        {
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 200m, MaxSingleNotionalPct = 50m, MaxConcurrent = 10 };
            const decimal capital = 100000m;

            // (A) A LOSING EDGE MUST BE REFUSED, NOT SIZED. W=86.4%, PF=0.42.
            //     f* = W(1 - 1/PF) = 0.864 * (1 - 2.38095) = -1.193  ->  stake nothing.
            //     The old formula returned 0.864 - 0.136/0.42 = +0.540 and staked the 6% ceiling.
            var losing = MakeKelly("BTCUSDT", winPct: 86.4m, pf: 0.42m, fraction: 0.25m, capPct: 6m);
            var sizedLosing = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new List<Apex.Domains.DecisionKernel.EdgeDecision> { losing }, capital, cfg);
            decimal losingNotional = sizedLosing.Count == 0 ? 0m : sizedLosing[0].NotionalUsd;
            Assert(losingNotional == 0m,
                "A configured Kelly that computes non-positive (PF=0.42 is a LOSING edge) must stake " +
                "NOTHING. Falling back to flat riskPerTradePct bets exactly where Kelly refuses. Got $" +
                losingNotional.ToString("0.00"));

            // (B) A WINNING EDGE IS SIZED BY THE PAYOFF RATIO, NOT THE PROFIT FACTOR. W=56%, PF=1.5.
            //     f* = W(1 - 1/PF) = 0.56 * (1 - 0.666667) = 0.186667  ->  18.6667% at full Kelly.
            //     The profit-factor substitution W-(1-W)/PF gives 0.56 - 0.293333 = 0.266667, which is
            //     42% larger. The two agree only at W = 0.5, so W is deliberately not 0.5 here.
            var winning = MakeKelly("ETHUSDT", winPct: 56m, pf: 1.5m, fraction: 1m, capPct: 50m);
            var sizedWinning = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new List<Apex.Domains.DecisionKernel.EdgeDecision> { winning }, capital, cfg);
            Assert(sizedWinning.Count == 1, "The winning-edge decision must survive. Got " + sizedWinning.Count);
            decimal pctOfCapital = sizedWinning[0].NotionalUsd / capital * 100m;
            Assert(Math.Abs(pctOfCapital - 18.6667m) < 0.01m,
                "Kelly at W=0.56, PF=1.5 must stake W*(1-1/PF) = 18.6667% of capital. Got " +
                pctOfCapital.ToString("0.0000") + "%");
            Assert(Math.Abs(pctOfCapital - 26.6667m) > 0.01m,
                "Kelly must NOT return the profit-factor substitution W-(1-W)/PF = 26.6667%, which " +
                "oversizes by 42% at this win rate.");
            Assert(Math.Abs(winning.KellyFractionUsed - 18.6667m) < 0.01m,
                "KellyFractionUsed must record what Kelly actually produced, or an oversize is " +
                "unattributable after the fact. Got " + winning.KellyFractionUsed.ToString("0.0000"));

            // (C) riskPerTradePct REMAINS A HARD CEILING on a larger Kelly fraction.
            //     Same edge, ceiling 5% against a Kelly of 18.6667%.
            var capped = MakeKelly("SOLUSDT", winPct: 56m, pf: 1.5m, fraction: 1m, capPct: 5m);
            var sizedCapped = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new List<Apex.Domains.DecisionKernel.EdgeDecision> { capped }, capital, cfg);
            Assert(Math.Abs(sizedCapped[0].NotionalUsd / capital * 100m - 5m) < 0.01m,
                "riskPerTradePct must clamp a larger Kelly fraction. Got " +
                (sizedCapped[0].NotionalUsd / capital * 100m).ToString("0.0000") + "%");

            // (D) NO KELLY FIELDS -> the flat legacy path, unchanged. This is the case that must NOT
            //     be touched by (A): "never configured" and "configured and refused" are different.
            var flat = MakeDecision("ADAUSDT", 0.0009m, 6m);
            var sizedFlat = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new List<Apex.Domains.DecisionKernel.EdgeDecision> { flat }, capital, cfg);
            Assert(Math.Abs(sizedFlat[0].NotionalUsd / capital * 100m - 6m) < 0.01m,
                "An edge with no Kelly fields must still size at flat riskPerTradePct = 6%. Got " +
                (sizedFlat[0].NotionalUsd / capital * 100m).ToString("0.0000") + "%");
            Assert(flat.KellyFractionUsed == 0m,
                "KellyFractionUsed must stay 0 when Kelly was never configured. Got " + flat.KellyFractionUsed);
        }

        private static Apex.Domains.DecisionKernel.EdgeDecision MakeKelly(
            string symbol, decimal winPct, decimal pf, decimal fraction, decimal capPct)
        {
            return new Apex.Domains.DecisionKernel.EdgeDecision
            {
                EdgeName = "funding_momentum_neutral",
                Symbol = symbol,
                Side = "LONG",
                RiskPerTradePct = capPct,
                KellyWinRatePct = winPct,
                KellyProfitFactor = pf,
                KellyFractionMultiplier = fraction,
                CatastropheStopBps = 1600m,
                HoldIntervals = 6,
                SignalValue = 0.003m
            };
        }

        private static void TestKellySizing_WithoutCalibration_FallsBackToFlat(Composition composition)
        {
            // An edge with KellyWinRatePct=0 (all Kelly fields absent/zero) must behave EXACTLY
            // as the pre-Stage-6 flat riskPerTradePct path. Not "approximately" -- the same decimal value.
            decimal riskPct = 7.5m;
            decimal capital = 50000m;

            var flat = new Apex.Domains.DecisionKernel.EdgeDecision
            {
                EdgeName = "legacy_edge",
                Symbol = "ETHUSDT",
                Side = "SHORT",
                RiskPerTradePct = riskPct,
                KellyWinRatePct = 0m,
                KellyProfitFactor = 0m,
                KellyFractionMultiplier = 0m,
                CatastropheStopBps = 150m,
                HoldIntervals = 6,
                SignalValue = -0.002m
            };

            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 200m, MaxSingleNotionalPct = 50m, MaxConcurrent = 5 };

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new System.Collections.Generic.List<Apex.Domains.DecisionKernel.EdgeDecision> { flat }, capital, cfg);

            Assert(sized.Count == 1, "One decision must produce one sized position.");
            decimal expectedNotional = capital * riskPct / 100m;  // 50000 * 7.5% = 3750
            Assert(Math.Abs(sized[0].NotionalUsd - expectedNotional) < 0.01m,
                "An edge with Kelly fields all=0 must fall back to flat riskPerTradePct sizing. " +
                "Expected $" + expectedNotional.ToString("0.00") + ", got $" + sized[0].NotionalUsd.ToString("0.00") +
                ". KellyWinRatePct=0 must be the backward-compatible path that leaves old edges unchanged.");

            // Audit field must NOT be set (no Kelly was computed)
            Assert(flat.KellyFractionUsed == 0m,
                "KellyFractionUsed must stay 0 when Kelly params are absent -- only set when Kelly is active. Got " + flat.KellyFractionUsed);
        }

        // A Kelly BELOW the ceiling must be used as the size, not raised to the ceiling. The ceiling
        // clamps Kelly downward and never lifts it upward.
        //
        // REWRITTEN 2026-08-18 for the same reason as the test above: this one also computed its own
        // expectation with `decimal fullKelly = w - (1m - w) / pf;`, the very expression under test, so
        // it could not detect that the expression was wrong. Its arithmetic came out at 10% because
        // that is what the profit-factor substitution gives; the correct Kelly is 7.5%.
        //
        // Hand-checked, both ways, so no shared expression can hide a shared mistake:
        //   W = 0.60, PF = 2.0
        //   payoff ratio R = PF * (1-W)/W = 2.0 * 0.4/0.6 = 1.33333
        //   f* = W - (1-W)/R = 0.60 - 0.40/1.33333 = 0.30      (and W*(1-1/PF) = 0.6*0.5 = 0.30)
        //   quarter Kelly = 0.30 * 0.25 = 0.075 -> 7.5% of capital, $7,500 on $100,000
        // The old formula gave 0.60 - 0.40/2.0 = 0.40 -> 10%, which is 33% too large.
        private static void TestKellySizing_PositiveKellyBelowCeiling_UsesKellyNotCeiling(Composition composition)
        {
            const decimal capital = 100000m;
            var d = MakeKelly("BTCUSDT", winPct: 60m, pf: 2.0m, fraction: 0.25m, capPct: 20m);
            var cfg = new Apex.Domains.DecisionKernel.EdgeLibrary.PortfolioRiskConfig
            { MaxGrossExposurePct = 200m, MaxSingleNotionalPct = 50m, MaxConcurrent = 10 };

            var sized = Apex.Domains.DecisionKernel.EdgeLibrary.SizePortfolio(
                new List<Apex.Domains.DecisionKernel.EdgeDecision> { d }, capital, cfg);
            Assert(sized.Count == 1, "One decision must produce one sized position. Got " + sized.Count);

            decimal pct = sized[0].NotionalUsd / capital * 100m;
            Assert(Math.Abs(pct - 7.5m) < 0.01m,
                "Quarter-Kelly at W=0.60, PF=2.0 is 7.5% of capital ($7,500). Got " +
                pct.ToString("0.0000") + "% ($" + sized[0].NotionalUsd.ToString("0.00") + ")");
            Assert(Math.Abs(pct - 20m) > 0.01m,
                "A Kelly below the ceiling must NOT be raised to riskPerTradePct = 20%. The ceiling " +
                "clamps downward only.");
            Assert(Math.Abs(pct - 10m) > 0.01m,
                "10% is what the profit-factor substitution W-(1-W)/PF returns. Kelly takes a PAYOFF " +
                "RATIO; the correct answer is 7.5%.");
            Assert(Math.Abs(d.KellyFractionUsed - 7.5m) < 0.01m,
                "KellyFractionUsed must record 7.5%. Got " + d.KellyFractionUsed.ToString("0.0000"));
        }
        private static void TestEdgeLibraryRiskEngineTZBatch(Composition composition)
        {
            TestRealizedPnlBooksTheActualFillNotTheConfiguredStop(composition);
            TestCarryAccruesOneIntervalAtItsOwnRate(composition);
            TestShippedEdgeLibraryConfigIsRealJsonAndLoadsTheLiveEdge(composition);
            TestEnabledEdgeRefusesSymbolsTheExchangeWillNotAccept(composition);
            TestUnreadableLedgerIsNotMistakenForAnEmptyOne(composition);
            TestUnreadableLatchNeverLowersTheHighWaterMark(composition);
            TestDeletedLatchRecoversItsPeakFromTheJournal(composition);
            TestEveryLiveTunableIsAccountedFor(composition);
            TestCircuitBreakerPersistenceFailuresAreCounted(composition);
            TestCircuitBreakerGateActuallyEmptiesDecisions(composition);
            TestCircuitBreakerGatesHaltEntriesAtEverySite(composition);
            TestSizePortfolioMaxConcurrentRanksBySignalStrength(composition);
            TestSizePortfolioGrossExposureCapsTotalNotional(composition);
            TestSizePortfolioSingleNameCapClampsOnePosition(composition);
            TestSizePortfolioDegenerateInputsReturnEmptyWithoutThrowing(composition);
            TestSizePortfolioSixArgFormAppliesCapacityAndLiquidityCaps(composition);
            TestSizePortfolioAdvFloorRefusesThinAndUnknownSymbols(composition);
            TestSizePortfolioEnforcesPerEdgeMarketNeutrality(composition);
            TestSizePortfolioThreeArgFormIgnoresCapacityAndLiquidityCaps(composition);
            TestEvaluateCircuitBreakerHaltsAtDrawdownBoundary(composition);
            TestCircuitBreakerLatchStickyAndHighWaterMarkPersistence(composition);
            TestComputeCapacityScaleThreeZoneCurve(composition);
            TestClosedTradeHashChainDetectsTampering(composition);
            TestCarryStopsAtTheEndOfTheHold(composition);
            TestAntiWhipsawCooldownRefusesRecentlyStoppedSymbols(composition);
            TestRealOrderPathIndependentOfLegacyCourtOwnerTierPipeline(composition);
            TestKellySizing_WithCalibration_UsesKellyFormula(composition);
            TestKellySizing_WithoutCalibration_FallsBackToFlat(composition);
            TestKellySizing_PositiveKellyBelowCeiling_UsesKellyNotCeiling(composition);
        }

        // THE ANTI-WHIPSAW COOLDOWN MUST ACTUALLY REFUSE (added 2026-08-16 after a mutation run: the
        // whole predicate could be replaced with `return false` and the suite stayed green).
        //
        // This is a live-path mechanism with money behind it. Deployed 2026-08-01 after 89 of 146 real
        // stops turned out to be the same symbol being re-entered immediately after stopping out, at a
        // measured cost of about $9.94. Re-entering a name that just took a 1600 bps stop is paying the
        // spread twice to hold the position that just proved wrong.
        //
        // The boundary is tested in both directions on purpose. A cooldown that never expires quietly
        // removes symbols from the universe forever, which is the opposite failure and just as invisible.
        private static void TestAntiWhipsawCooldownRefusesRecentlyStoppedSymbols(Composition composition)
        {
            const long H = 3600000L;
            long now = 1700000000000L;
            long cooldown = 8L * H;

            var st = new Apex.Domains.DecisionKernel.EdgeLedgerState();
            st.RecentStops = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            st.RecentStops["WHIPUSDT"] = now - 1L * H;    // stopped an hour ago
            st.RecentStops["OLDUSDT"] = now - 9L * H;     // stopped nine hours ago

            Assert(Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, "WHIPUSDT", now, cooldown),
                "A symbol stopped 1h ago must be inside an 8h cooldown. Re-entering a name that just took "
                + "a 1600 bps stop is paying the spread twice to re-hold the position that just proved "
                + "wrong -- 89 of 146 real stops were exactly this.");

            Assert(!Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, "OLDUSDT", now, cooldown),
                "A symbol stopped 9h ago is PAST an 8h cooldown and must be tradeable again. A cooldown "
                + "that never expires removes symbols from the universe permanently.");

            Assert(!Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, "FRESHUSDT", now, cooldown),
                "A symbol that has never stopped must not be in cooldown.");

            // The exact boundary: at t = cooldown the comparison is strict, so the symbol is free again.
            st.RecentStops["EDGEUSDT"] = now - cooldown;
            Assert(!Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, "EDGEUSDT", now, cooldown),
                "At exactly the cooldown length the symbol is out of cooldown -- the comparison is '<'. "
                + "Pinning this stops a future refactor from turning it into '<=' unnoticed.");

            Assert(!Apex.Domains.DecisionKernel.EdgeLedger.IsInStopCooldown(st, "WHIPUSDT", now, 0L),
                "A zero cooldown disables the mechanism entirely and must never hold a symbol back.");
        }

        // CARRY MUST STOP AT THE END OF THE HOLD (added 2026-08-16, after a mutation run proved nothing
        // was watching it).
        //
        // AccrueCarryTick caps accrual at the position's REMAINING hold:
        //     intervalsToAccrue = Math.Min(newIntervals, remainingCap)
        // Remove that Math.Min and the whole suite still passed. TestCarryAccruesOneIntervalAtItsOwnRate
        // covers the RATE half of this mechanism -- a tick arriving three intervals late accruing one
        // interval at its own rate rather than three at today's -- and says nothing about the CAP.
        //
        // Why the cap matters: a position is closed by hold-expiry at HoldIntervals, so any carry booked
        // past that point is charged to time the position did not exist for. The rate half of this same
        // function already produced a 162 bps-per-trade error against an edge whose entire claim is
        // 21.6 bps per hold, so the tolerance for arithmetic drift here is zero.
        private static void TestCarryStopsAtTheEndOfTheHold(Composition composition)
        {
            const long H8 = 8L * 60L * 60L * 1000L;
            // No digit separators: `1_700_000_000_000L` is C# 7.0 and this tree compiles with the
            // Framework 4.8 toolchain the deploy uses. Same family as inline `out var`.
            long entry = 1700000000000L;

            // hold = 2 intervals. Tick far beyond it, one interval at a time, and the accrued carry must
            // stop growing after the second -- not keep charging a live rate to a finished position.
            var p = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "CARRYUSDT", Side = "SHORT", EntryMs = entry,
                Notional = 10000m, StopBps = 1600m, HoldIntervals = 2
            };

            for (int i = 1; i <= 6; i++)
            {
                Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(p, 0.010000m, entry + i * H8);
            }

            // Each accrued interval at 0.01 is 100 bps, short side positive. Two intervals of hold = 200.
            Assert(Math.Abs(p.AccruedCarryBps - 200m) < 0.01m,
                "Carry must stop at the end of the hold. A position held 2 intervals, ticked 6 times at "
                + "100 bps each, must accrue 200 bps and not 600 -- carry booked past hold-expiry is "
                + "charged to time the position did not exist for. Got " + p.AccruedCarryBps);

            // And the boundary itself: at exactly the last interval of the hold, carry is still due.
            var q = new Apex.Domains.DecisionKernel.EdgePosition
            {
                Symbol = "CARRYUSDT", Side = "SHORT", EntryMs = entry,
                Notional = 10000m, StopBps = 1600m, HoldIntervals = 2
            };
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(q, 0.010000m, entry + H8);
            Apex.Domains.DecisionKernel.EdgeLedger.AccrueCarryTick(q, 0.010000m, entry + 2 * H8);
            Assert(Math.Abs(q.AccruedCarryBps - 200m) < 0.01m,
                "The cap must not fire EARLY either: both intervals of a 2-interval hold are owed. "
                + "Got " + q.AccruedCarryBps);
        }

        // Regression guard for the product/docs/audits/system-audit-2026-07-24.md §11 / court_owner_tier_removal_manifest.md finding:
        // MultiEdgePoolRuntime.cs (confirmed the sole real-money order-placement path all session) has zero
        // references to the legacy Court/Owner/Tier/Capital/Domination pipeline's output types. That
        // independence is exactly what makes a future stage-2 teardown of that pipeline safe from a
        // real-money perspective -- this test converts the one-time manual grep into a permanent check, so
        // if anyone (or a future pass) ever wires a legacy-pipeline value into real order placement, this
        // fails immediately instead of silently reintroducing the coupling stage 2 was written to remove.
        // Deliberately does NOT check for "BranchCandidate": that type legitimately appears in this file in
        // three diagnostic/proof-string-building functions (BuildEdgeQualityScoreProof/BuildEventStrengthScore/
        // BuildRegimeAlphaProof) called only from FastLoopOrchestrator.CandidateClassification.cs's reporting
        // chain, not from order-placement logic -- asserting its absence would be a false requirement.
        private static void TestRealOrderPathIndependentOfLegacyCourtOwnerTierPipeline(Composition composition)
        {
            // The real order path became its own class on 2026-08-18. Both files are read: the lifted
            // money path, and the runtime it left, because the 117 shared helpers that stayed behind are
            // still called from it and a legacy type reaching the order path through one of them would
            // be the same defect by a longer route.
            // THIS ONE NAMES ITS FILES ON PURPOSE, AND THAT IS NOT THE MISTAKE THE OTHERS MADE.
            //
            // Broadening it to the whole live execution source was tried on 2026-08-20 and was wrong
            // within one run: it immediately found OwnerVerdict -- in the legacy pipeline itself,
            // which is allowed to have it. The property here is not "the class avoids these types",
            // it is "THE ORDER PATH does not depend on that pipeline", and a property about one path
            // has to name that path. Everywhere else in this suite a filename was standing in for a
            // property; here the path IS the property.
            string realOrderPath = CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "EdgeLibraryDecisionRuntime.cs"))
                + Environment.NewLine
                + CachedReadAllText(Path.Combine(composition.Paths.SourceRoot, "domains", "ExchangeClient", "FastLoopOrchestrator.MultiEdgePoolRuntime.cs"));
            string[] legacyPipelineOutputTypes = { "OwnerVerdict", "CapitalVerdict", "DominationStatus", "MultiEdgeStatus" };
            foreach (var typeName in legacyPipelineOutputTypes)
            {
                Assert(realOrderPath.IndexOf(typeName, StringComparison.Ordinal) < 0,
                    "The real-money order-placement path (EdgeLibraryDecisionRuntime.cs + MultiEdgePoolRuntime.cs) referenced legacy Court/Owner/Tier/Capital/Domination output type '" + typeName + "'. " +
                    "Real order placement must never depend on that pipeline -- if this is a deliberate, reviewed change, update this test's exclusion list explicitly; do not just delete the assertion.");
            }
        }

        // PHASE E: the closed-trade log must be tamper-EVIDENT, not merely append-only. An append-only
        // file an investor is asked to trust is trust in the operator; a hash chain replaces that with
        // proof. This exercises the real AppendClosedTrade/VerifyClosedTradeChain on a temp dir: an intact
        // chain verifies, and every class of tampering -- edit a field, delete a record, reorder two --
        // is caught. A tamper-evidence claim no test tries to defeat is just a comment.
        private static void TestClosedTradeHashChainDetectsTampering(Composition composition)
        {
            string dir = Path.Combine(Path.GetTempPath(), "apex_tradelog_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "closed_trades.jsonl");
                for (int i = 0; i < 5; i++)
                {
                    // Trailing-zero decimal scale ON PURPOSE (1632.70000000, -0.00068435, -50.3182960000):
                    // this is exactly the shape of real prices/rates/pnl, and the shape whose scale is lost
                    // on the JSON round trip. If the digest is not round-trip stable, a freshly written,
                    // untouched chain fails to verify -- the 2026-07-22 bug. Simple values would hide it.
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, new Apex.Domains.DecisionKernel.ClosedTrade
                    {
                        Symbol = "SYM" + i, Side = i % 2 == 0 ? "LONG" : "SHORT",
                        EntryMs = 1000 + i, EntryPrice = 1632.70000000m + i, EntryRate = -0.00068435m,
                        ExitMs = 2000 + i, ExitPrice = 1567.57000000m + i, ExitRate = 0.00000000m,
                        Notional = 3125.36m, RealizedPnl = -50.3182960000m + i,
                        CloseReason = i == 4 ? "hold-expiry" : "stop", HoldActualSec = 30000 + i
                    });
                }

                // Snapshot of the intact chain, restored between digest-coverage probes below so each
                // field is tested on its own rather than on top of the previous tamper.
                string[] lines0 = File.ReadAllLines(path);

                var ok = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(ok.Verified && ok.ChainedLines == 5 && ok.FirstBrokenSeq == -1L,
                    "A freshly written 5-record chain must verify intact. Got Verified=" + ok.Verified +
                    " chained=" + ok.ChainedLines + " brokenSeq=" + ok.FirstBrokenSeq + " detail=" + ok.Detail);

                // WHICH FIELDS THE DIGEST ACTUALLY COVERS (added 2026-08-16 after a mutation run).
                //
                // Removing entryPrice from ClosedTradeDigestPayload -- replacing DecCanon(t.EntryPrice)
                // with a constant -- left the whole suite green. This test proved the chain catches
                // tampering with A field; it did not prove the digest COVERS a given one. On a ledger
                // whose entire purpose is tamper-evidence, an uncovered field is a field anyone can
                // forge, and entry price is the field every per-trade statistic is computed from.
                //
                // Each economically load-bearing field is therefore tampered with individually. A
                // single representative field is not coverage -- it is one sample from the set that
                // matters, and the set is small enough to check exhaustively.
                foreach (var probe in new[] {
                    new[] { "\"entryPrice\":1633.70000000", "\"entryPrice\":1633.80000000", "entryPrice" },
                    new[] { "\"exitPrice\":1568.57000000",  "\"exitPrice\":1568.67000000",  "exitPrice"  },
                    new[] { "\"notional\":3125.36",         "\"notional\":3125.46",         "notional"   },
                    new[] { "\"entryRate\":-0.00068435",    "\"entryRate\":-0.00068436",    "entryRate"  },
                })
                {
                    string[] probeLines = File.ReadAllLines(path);
                    bool hit = false;
                    for (int i = 0; i < probeLines.Length; i++)
                    {
                        if (probeLines[i].IndexOf(probe[0], StringComparison.Ordinal) >= 0)
                        {
                            probeLines[i] = probeLines[i].Replace(probe[0], probe[1]);
                            hit = true;
                            break;
                        }
                    }
                    Assert(hit, "Digest-coverage probe found no record containing " + probe[0]
                        + " -- the probe is vacuous and proves nothing. Fix the fixture, do not delete "
                        + "the assertion.");
                    File.WriteAllLines(path, probeLines);
                    var probed = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                    Assert(!probed.Verified,
                        "Tampering with '" + probe[2] + "' must break the chain. It did not, which means "
                        + "the digest does not commit to that field and it can be forged undetected.");
                    // Put the intact chain back before the next probe, so each field is tested alone.
                    File.WriteAllLines(path, lines0);
                }

                // Tamper 1: edit a realizedPnl in the middle. The hash commits to the fields, so this must break.
                string[] lines = File.ReadAllLines(path);
                lines[2] = System.Text.RegularExpressions.Regex.Replace(lines[2], "\"realizedPnl\":[-0-9.]+", "\"realizedPnl\":999999");
                File.WriteAllLines(path, lines);
                var edited = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(!edited.Verified,
                    "Editing a realizedPnl after the fact must break the chain -- this is the exact fraud the trail exists to make impossible. It verified as intact, which means the hash does not actually commit to the trade fields.");

                // Tamper 2: delete a record entirely. The next record's prevHash no longer matches.
                var kept = new List<string>();
                for (int i = 0; i < 5; i++) kept.Add(string.Empty);
                // rebuild a clean 5-chain, then delete the middle line
                Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                for (int i = 0; i < 5; i++)
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, new Apex.Domains.DecisionKernel.ClosedTrade
                    { Symbol = "S" + i, Side = "LONG", EntryMs = i, EntryPrice = 1m, EntryRate = 0m, ExitMs = i + 1, ExitPrice = 1m, ExitRate = 0m, Notional = 100m, RealizedPnl = i, CloseReason = "stop", HoldActualSec = 1 });
                var full = new List<string>(File.ReadAllLines(path));
                full.RemoveAt(2);
                File.WriteAllLines(path, full.ToArray());
                var deleted = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(!deleted.Verified,
                    "Deleting a record must break the chain -- otherwise a losing trade could be quietly removed from the record. It still verified.");

                // Tamper 3: reorder two adjacent records. Each links to a specific predecessor hash, so a swap breaks both.
                Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                for (int i = 0; i < 5; i++)
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, new Apex.Domains.DecisionKernel.ClosedTrade
                    { Symbol = "R" + i, Side = "LONG", EntryMs = i, EntryPrice = 1m, EntryRate = 0m, ExitMs = i + 1, ExitPrice = 1m, ExitRate = 0m, Notional = 100m, RealizedPnl = i, CloseReason = "stop", HoldActualSec = 1 });
                var swap = new List<string>(File.ReadAllLines(path));
                var tmp = swap[1]; swap[1] = swap[2]; swap[2] = tmp;
                File.WriteAllLines(path, swap.ToArray());
                var reordered = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(!reordered.Verified,
                    "Reordering two records must break the chain -- trade sequence is itself evidence (it drives drawdown and the young-track bias), so order must be provable, not assumed. It verified despite the swap.");

                // Tamper 4: the PRE-CHAIN transition. This is the live $100k track's exact situation and the
                // case the original test missed -- it only ever built genesis:empty chains, so a genesis
                // that disagreed between writer and verifier (the \r\n-vs-\n bug found 2026-07-22 by the
                // pre-mainnet readiness check) sailed through while the real log read as TAMPERED. Write
                // hashless pre-chain records the way the old binary did, then start the chain on top.
                Directory.Delete(dir, true); Directory.CreateDirectory(dir);
                var preChainLines = new List<string>();
                for (int i = 0; i < 3; i++)
                    preChainLines.Add("{\"symbol\":\"P" + i + "\",\"side\":\"LONG\",\"entryMs\":" + i +
                        ",\"entryPrice\":1,\"entryRate\":0,\"exitMs\":" + (i + 1) +
                        ",\"exitPrice\":1,\"exitRate\":0,\"notional\":100,\"realizedPnl\":" + i +
                        ",\"closeReason\":\"stop\",\"holdActualSec\":1}");
                File.WriteAllLines(path, preChainLines.ToArray());   // Environment.NewLine terminators, like the writer
                for (int i = 0; i < 3; i++)
                    Apex.Domains.DecisionKernel.EdgeLedger.AppendClosedTrade(dir, new Apex.Domains.DecisionKernel.ClosedTrade
                    { Symbol = "C" + i, Side = "LONG", EntryMs = i, EntryPrice = 1m, EntryRate = 0m, ExitMs = i + 1, ExitPrice = 1m, ExitRate = 0m, Notional = 100m, RealizedPnl = i, CloseReason = "stop", HoldActualSec = 1 });
                var trans = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(trans.Verified && trans.PreChainLines == 3 && trans.ChainedLines == 3,
                    "A chain that STARTS on top of pre-chain history must verify intact -- this is the live track's exact shape. The first chained record's seed is trusted, so verification does not depend on reproducing any byte formatting of the pre-chain text. Got Verified=" + trans.Verified + " pre=" + trans.PreChainLines + " chained=" + trans.ChainedLines + " detail=" + trans.Detail);

                // Editing a CHAINED record that sits right after pre-chain history must still break -- the
                // forward-integrity guarantee has to hold from the very first chained record, not just deep
                // in the chain. (Editing a pre-chain record is deliberately out of scope now; the guarantee
                // is integrity from activation forward, documented on FirstChainedRecordSentinel.)
                string[] tl = File.ReadAllLines(path);
                int firstChained = 3; // 3 pre-chain lines, then the first chained record
                tl[firstChained] = tl[firstChained].Replace("\"realizedPnl\":0", "\"realizedPnl\":424242");
                File.WriteAllLines(path, tl);
                var firstEdit = Apex.Domains.DecisionKernel.EdgeLedger.VerifyClosedTradeChain(dir);
                Assert(!firstEdit.Verified,
                    "Editing the FIRST chained record must break the chain -- forward integrity must hold from activation, not only for records deep in the chain. It verified despite the edit.");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        }
    }
}
