using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Apex.Domains.DecisionKernel
{
    // Config-driven Edge Library engine (Plan v5, Stage 3). The code is the ENGINE; the library of
    // proven edges lives in config (edge_library.json). A router reads the current market state and
    // returns the positions the enabled edges want -- or nothing, when no edge applies (sitting out is
    // a valid decision). This module is intentionally isolated from the live paper orchestrator: it
    // computes decisions only; wiring to execution is a later, separately-proven step.
    //
    // First edge wired: FundingHarvest (Edge #2, proven 2026-07-14 -- market-neutral, OOS +133 bps/trade
    // PF 1.9, ~40%/yr capacity-aware, near-0 RoR at fractional sizing). See edge_funding_harvest memory.

    public sealed class EdgeDecision
    {
        public string EdgeName { get; set; }
        public string Symbol { get; set; }
        public string Side { get; set; }              // "LONG" or "SHORT"
        public decimal RiskPerTradePct { get; set; }  // ceiling on notional as % of capital (Stage 6: now a cap, not the target)
        public int HoldIntervals { get; set; }        // funding intervals to hold (~8h each) -- FundingHarvest only
        // Calendar-day hold length -- CashAndCarry only (funding intervals don't apply to a
        // fixed-expiry position). Zero/unused for FundingHarvest decisions.
        public int HoldDays { get; set; }
        public decimal CatastropheStopBps { get; set; }
        public decimal SignalValue { get; set; }      // the funding rate (fraction) that triggered it
        public decimal TrailingMfeTriggerBps { get; set; }
        public decimal TrailingMfeGivebackPct { get; set; }
        // Stage 6 (2026-08-15): Kelly calibration parameters, propagated from EdgeDefinition by Route().
        // SizePortfolio uses these to compute f*=W-(1-W)/PF * KellyFractionMultiplier when all three are > 0;
        // when any is 0, it falls back to the flat RiskPerTradePct path (backward-compatible).
        public decimal KellyWinRatePct { get; set; }         // % of trades closing by hold-expiry (not stop-out)
        public decimal KellyProfitFactor { get; set; }       // (mean_win * win_rate) / (mean_loss * loss_rate)
        public decimal KellyFractionMultiplier { get; set; } // e.g. 0.25 = quarter-Kelly
        // Audit field: set to the Kelly-computed pct by SizePortfolio when Kelly was active (>0).
        // Zero means the flat RiskPerTradePct fallback was used. Read-only from outside SizePortfolio.
        public decimal KellyFractionUsed { get; set; }
    }

    public sealed class EdgeDefinition
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public bool Enabled { get; set; }
        // Flip the side a FundingHarvest edge takes (2026-08-05). false = collect the funding (the
        // original, now-disproven formulation); true = take the paying side and ride the crowd.
        // See DecideFundingHarvest for the measurement behind this.
        public bool InvertSignal { get; set; }
        // Cap net directional exposure as a % of gross, per edge. 0 = uncapped (legacy behaviour).
        // The momentum formulation was validated as a MARKET-NEUTRAL basket (+248.1 bps post-spike,
        // t=+4.43) and is materially weaker run directionally (+153.3, t=+3.37) -- neutrality is part
        // of the edge, not a nicety, so it has to be enforced rather than hoped for.
        public decimal MaxNetExposurePctOfGross { get; set; }
        public decimal ThresholdBps { get; set; }
        public int HoldIntervals { get; set; }
        public decimal CatastropheStopBps { get; set; }
        // Stage 6 (2026-08-15): riskPerTradePct is now a CEILING, not the sizing target. When
        // KellyWinRatePct > 0, SizePortfolio derives the actual notional from the Kelly formula
        // (f* = W - (1-W)/PF) * KellyFractionMultiplier, clamped at [0, riskPerTradePct]. When
        // KellyWinRatePct == 0 (legacy behaviour, backward-compatible), riskPerTradePct is used
        // as-is as the flat target -- zero code-path change for every existing edge that omits
        // the Kelly fields from its JSON config block.
        public decimal RiskPerTradePct { get; set; }
        // Stage 6: Kelly calibration from bench.py. Derive these from `b.run(name, signal, ...)`:
        //   - KellyWinRatePct: % of trades that close by hold-expiry (not stop-out). bench.py
        //     close_reasons['hold-expiry'] / n_trades * 100.
        //   - KellyProfitFactor: (mean_win * win_rate) / (mean_loss * loss_rate). Use OOS numbers.
        //   - KellyFractionMultiplier: how conservative to be. 0.25 = quarter-Kelly (recommended
        //     for fat-tail edges like momentum-neutral whose worst-5pct rebalance is -750bps);
        //     0.50 = half-Kelly (acceptable for edges with lower tail risk and shorter hold).
        // Leave these at 0/0/0 to keep the legacy flat riskPerTradePct behaviour unchanged.
        public decimal KellyWinRatePct { get; set; }        // e.g. 86.4  (bench close_reasons analysis)
        public decimal KellyProfitFactor { get; set; }      // e.g. 2.35  (OOS mean_win/mean_loss ratio)
        public decimal KellyFractionMultiplier { get; set; } // e.g. 0.25 (quarter-Kelly)
        public int MaxConcurrent { get; set; }
        // Symbols this edge must never trade (e.g. an asset-class sleeve proven net-negative).
        public HashSet<string> ExcludeSymbols { get; set; }
        // If non-empty, this edge trades ONLY these symbols (asset-class sleeve with its own calibration
        // -- e.g. tokenized stocks vs crypto majors have different funding dynamics and history depth).
        public HashSet<string> IncludeSymbols { get; set; }
        // CashAndCarry only: days-to-expiry at which the edge is willing to enter. Proven at 90 (see
        // repository guidelines "Dated-futures (quarterly) cash-and-carry") -- this is a PROVEN parameter, not a
        // free dial; do not re-tune without new walk-forward evidence. Defaults to 90 when absent.
        public int EntryDaysToExpiry { get; set; }
        public decimal VelocityThresholdBps { get; set; }
        public decimal BasisThresholdBps { get; set; }
        public decimal TrailingMfeTriggerBps { get; set; }
        public decimal TrailingMfeGivebackPct { get; set; }
    }

    // ââ Cash-and-carry (dated quarterly futures) support types ââââââââââââââââââââââââââââââââââââ
    // Real, PROVEN edge (confirmed independently twice -- see repository guidelines "Dated-futures (quarterly)
    // cash-and-carry"): Binance quarterly contracts (BTCUSDT_YYMMDD / ETHUSDT_YYMMDD, USDT-margined
    // fapi ONLY) converge to spot at expiry by construction, unlike perpetuals (which never converge).
    // Mechanism: SHORT the quarterly future + LONG spot (100% of capital) when the futures premium over
    // spot is cost-net-positive at ~90 days to expiry; harvest the premium as it converges to zero by
    // settlement. Downgraded from "edge #2 candidate" to small satellite/diversifier: universe is a hard
    // exchange-listing ceiling (only BTC/ETH have ever had quarterly fapi contracts), ~4 entry
    // decisions/year total, modest ~8% unlevered CAGR from low trade frequency despite strong Sharpe
    // (2.17 at 90d entry). See EdgeLibrary.CashAndCarryUniverse and edge_library.json's
    // "dated_futures_cash_and_carry" entry for the full numbers.
    public sealed class CashAndCarryContractState
    {
        public string Symbol { get; set; }           // base perp/spot symbol, e.g. "BTCUSDT"
        public string QuarterlySymbol { get; set; }   // dated contract symbol, e.g. "BTCUSDT_250926"
        public DateTime ExpiryUtc { get; set; }
        public decimal QuarterlyPrice { get; set; }
        public decimal SpotPrice { get; set; }
        public DateTime AsOfUtc { get; set; }
    }

    public sealed class EdgeLibrary
    {
        // HARD ceiling, not a placeholder: only BTC/ETH have ever had Binance USDT-margined quarterly
        // (dated) futures contracts (verified against exchangeInfo -- every other major 400s on the
        // guessed symbol; see repository guidelines). Enforced here IN CODE, in addition to whatever
        // edge_library.json's own includeSymbols says, because this is a permanent exchange-listing
        // fact, not a risk/sizing preference an operator could accidentally widen via config.
        public static readonly HashSet<string> CashAndCarryUniverse =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "BTCUSDT", "ETHUSDT" };

        public List<EdgeDefinition> Edges { get; private set; }
        // Portfolio risk caps loaded from the config "risk" block (falls back to the built-in defaults
        // when absent). Under the new model the operator commands read this instead of hardcoding.
        public PortfolioRiskConfig Risk { get; private set; }
        // Real-time risk-management additions (plan v7 section 1.1) -- these close the gap that the
        // Monte Carlo Risk-of-Ruin bootstrap cannot manufacture a worse-than-historical CORRELATED
        // shock (it only reshuffles what already happened). Additive and OFF/neutral by default so
        // existing consumers (edgelib-paper-track's live-accumulating ledger in particular) see zero
        // behavior change unless the operator explicitly opts in via edge_library.json.
        public CircuitBreakerConfig CircuitBreaker { get; private set; }
        public CorrelationMonitorConfig CorrelationMonitor { get; private set; }
        public CapacityDecayConfig CapacityDecay { get; private set; }
        // ââ 4. Per-symbol liquidity cap (2026-07-17) ââââââââââââââââââââââââââââââââââââââââââââ
        // Closes the specific capacity-blindness bug the RAVEUSDT/LIGHTUSDT data-quality investigation
        // found: CapacityDecay above caps total portfolio size against overall AUM growth, but nothing
        // capped a SINGLE symbol's notional against ITS OWN real liquidity independent of AUM -- so as
        // equity compounds off real (if extreme) early wins, pct-of-equity sizing pushed impossible
        // notionals (e.g. $150k) into illiquid microcaps. See repository guidelines "Data-quality investigation
        // resolved (2026-07-17)". Unlike CircuitBreaker/CapacityDecay (which defaulted OFF because they
        // were new RISK CHOICES for a paper track mid-accumulation), this defaults ON in code: it is not
        // an aggressive/conservative sizing preference, it corrects an honesty bug in SizePortfolio
        // itself. edge_library.json still carries the explicit "enabled" flag for the same reason every
        // other block does -- config is the source of truth, this is just a safe fallback if the block
        // is ever missing entirely.
        public SymbolLiquidityCapConfig SymbolLiquidityCap { get; private set; }

        public EdgeLibrary()
        {
            Edges = new List<EdgeDefinition>();
            Risk = new PortfolioRiskConfig();
            CircuitBreaker = new CircuitBreakerConfig();
            CorrelationMonitor = new CorrelationMonitorConfig();
            CapacityDecay = new CapacityDecayConfig();
            SymbolLiquidityCap = new SymbolLiquidityCapConfig();
        }

        // Parse failures on the last FromJsonString call. edge_library.json spent at least a day as
        // INVALID JSON (2026-08-05..06: symbolLiquidityCap and risk both missing a closing brace, so
        // execution and edges were syntactically nested inside symbolLiquidityCap) and nothing noticed,
        // because the old loader was a set of regexes -- `"circuitBreaker"\s*:\s*\{[^}]*\}` and friends --
        // to which nesting is invisible. Worse, the tests could not have caught it either: they read the
        // same file through the same regexes, so the instrument shared the blind spot with the thing it
        // was checking. Real parsing removes both failure modes at once.
        public static string LastParseError { get; private set; }

        public static EdgeLibrary LoadFromJson(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return new EdgeLibrary();
            return FromJsonString(File.ReadAllText(path));
        }

        // Strict JSON parse of the known edge_library.json schema. Unknown fields are ignored; missing
        // fields fall back to the documented defaults.
        //
        // FAIL-CLOSED ON MALFORMED INPUT, deliberately. A config this loader cannot parse yields an
        // EMPTY library, which means no enabled edges, which means no new entries. Existing positions
        // keep being managed from the ledger, so nothing is abandoned mid-flight -- the machine simply
        // stops opening new risk it cannot prove it understands. The alternative (carry on with whatever
        // a lenient reader salvaged) is how a system ends up trading a configuration nobody authored.
        public static EdgeLibrary FromJsonString(string json)
        {
            var lib = new EdgeLibrary();
            LastParseError = null;
            if (string.IsNullOrWhiteSpace(json)) return lib;

            Dictionary<string, object> root;
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                root = serializer.Deserialize<Dictionary<string, object>>(StripBom(json));
            }
            catch (Exception ex)
            {
                LastParseError = ex.GetType().Name + ": " + ex.Message;
                return lib;
            }
            if (root == null) { LastParseError = "root object is null"; return lib; }

            var risk = Obj(root, "risk");
            if (risk != null)
            {
                lib.Risk = new PortfolioRiskConfig
                {
                    MaxGrossExposurePct = Dec(risk, "maxGrossExposurePct", 70m),
                    MaxSingleNotionalPct = Dec(risk, "maxSingleNotionalPct", 10m),
                    MaxConcurrent = (int)Dec(risk, "maxConcurrent", 20m),
                    AntiWhipsawCooldownHours = Dec(risk, "antiWhipsawCooldownHours", 8m),
                    RefuseBelowMinNotional = Bool(risk, "refuseBelowMinNotional", false)
                };
            }

            var cb = Obj(root, "circuitBreaker");
            if (cb != null)
            {
                lib.CircuitBreaker = new CircuitBreakerConfig
                {
                    Enabled = Bool(cb, "enabled", false),
                    MaxDrawdownPct = Dec(cb, "maxDrawdownPct", 15m)
                };
            }

            var cm = Obj(root, "correlationMonitor");
            if (cm != null)
            {
                lib.CorrelationMonitor = new CorrelationMonitorConfig
                {
                    Enabled = Bool(cm, "enabled", true),
                    LookbackBars = (int)Dec(cm, "lookbackBars", 60m),
                    KlineInterval = Str(cm, "klineInterval"),
                    PairwiseCorrThreshold = Dec(cm, "pairwiseCorrThreshold", 0.7m),
                    ConcentrationWarnPct = Dec(cm, "concentrationWarnPct", 60m)
                };
                if (string.IsNullOrEmpty(lib.CorrelationMonitor.KlineInterval)) lib.CorrelationMonitor.KlineInterval = "4h";
            }

            var cd = Obj(root, "capacityDecay");
            if (cd != null)
            {
                lib.CapacityDecay = new CapacityDecayConfig
                {
                    Enabled = Bool(cd, "enabled", false),
                    AumSoftCapUsd = Dec(cd, "aumSoftCapUsd", 250000m),
                    AumHardCapUsd = Dec(cd, "aumHardCapUsd", 2000000m),
                    MinScaleFloor = Dec(cd, "minScaleFloor", 0.35m),
                    LiquidityRefDailyVolumeUsd = Dec(cd, "liquidityRefDailyVolumeUsd", 5000000m)
                };
            }

            var sl = Obj(root, "symbolLiquidityCap");
            if (sl != null)
            {
                lib.SymbolLiquidityCap = new SymbolLiquidityCapConfig
                {
                    Enabled = Bool(sl, "enabled", true),
                    MaxAdvFractionPct = Dec(sl, "maxAdvFractionPct", 2m),
                    AdvLookbackDays = (int)Dec(sl, "advLookbackDays", 30m),
                    MinAdvUsd = Dec(sl, "minAdvUsd", 0m)
                };
            }

            object edgesRaw;
            if (root.TryGetValue("edges", out edgesRaw))
            {
                var arr = edgesRaw as System.Collections.IEnumerable;
                if (arr != null)
                {
                    foreach (var item in arr)
                    {
                        var e = item as Dictionary<string, object>;
                        if (e == null) continue;
                        string name = Str(e, "name");
                        string type = Str(e, "type");
                        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(type)) continue;
                        lib.Edges.Add(new EdgeDefinition
                        {
                            Name = name,
                            Type = type,
                            Enabled = Bool(e, "enabled", true),
                            InvertSignal = Bool(e, "invertSignal", false),
                            MaxNetExposurePctOfGross = Dec(e, "maxNetExposurePctOfGross", 0m),
                            ThresholdBps = Dec(e, "thresholdBps", 5m),
                            HoldIntervals = (int)Dec(e, "holdIntervals", 6m),
                            CatastropheStopBps = Dec(e, "catastropheStopBps", 300m),
                            RiskPerTradePct = Dec(e, "riskPerTradePct", 5m),
                            // Stage 6 Kelly fields -- default 0/0/0 for backward-compatible flat sizing
                            KellyWinRatePct = Dec(e, "kellyWinRatePct", 0m),
                            KellyProfitFactor = Dec(e, "kellyProfitFactor", 0m),
                            KellyFractionMultiplier = Dec(e, "kellyFractionMultiplier", 0m),
                            MaxConcurrent = (int)Dec(e, "maxConcurrent", 20m),
                            ExcludeSymbols = StrList(e, "excludeSymbols"),
                            IncludeSymbols = StrList(e, "includeSymbols"),
                            EntryDaysToExpiry = (int)Dec(e, "entryDaysToExpiry", 90m),
                            VelocityThresholdBps = Dec(e, "velocityThresholdBps", 0m),
                            BasisThresholdBps = Dec(e, "basisThresholdBps", 0m),
                            TrailingMfeTriggerBps = Dec(e, "trailingMfeTriggerBps", 0m),
                            TrailingMfeGivebackPct = Dec(e, "trailingMfeGivebackPct", 0m)
                        });
                    }
                }
            }
            return lib;
        }

        private static string StripBom(string s)
        {
            return (s != null && s.Length > 0 && s[0] == '﻿') ? s.Substring(1) : s;
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v)) ? v as Dictionary<string, object> : null;
        }

        private static decimal Dec(Dictionary<string, object> d, string key, decimal fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDecimal(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }

        private static bool Bool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool parsed;
            return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed) ? parsed : fallback;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return string.Empty;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static HashSet<string> StrList(Dictionary<string, object> d, string key)
        {
            var outList = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return outList;
            var arr = v as System.Collections.IEnumerable;
            if (arr == null) return outList;
            foreach (var item in arr)
            {
                if (item == null) continue;
                string s = Convert.ToString(item, CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(s)) outList.Add(s);
            }
            return outList;
        }

        // Router: given the current per-symbol funding rates (as fractions, e.g. 0.0006 = 6 bps),
        // return the positions all enabled edges want. Empty list = sit out.
        public List<EdgeDecision> Route(Dictionary<string, decimal> fundingRates)
        {
            return Route(fundingRates, null);
        }

        // Overload: also routes CashAndCarry-type edges from a snapshot of dated-contract basis state
        // (see CashAndCarryContractState). carryState is OPTIONAL (null/empty = no CashAndCarry
        // decisions) -- purely additive, so the original 1-argument Route(fundingRates) above still
        // compiles and behaves byte-identically for every existing call site.
        public List<EdgeDecision> Route(Dictionary<string, decimal> fundingRates, List<CashAndCarryContractState> carryState = null, Dictionary<string, decimal> velocityRates = null, Dictionary<string, decimal> basisSpreads = null, Dictionary<string, decimal> openInterestPctChange = null)
        {
            var decisions = new List<EdgeDecision>();
            if (fundingRates != null)
            {
                foreach (var e in Edges)
                {
                    if (!e.Enabled) continue;
                    if (string.Equals(e.Type, "FundingHarvest", StringComparison.OrdinalIgnoreCase))
                        decisions.AddRange(DecideFundingHarvest(e, fundingRates, velocityRates));
                    else if (string.Equals(e.Type, "SpotFuturesBasisExtreme", StringComparison.OrdinalIgnoreCase) && basisSpreads != null)
                        decisions.AddRange(DecideSpotFuturesBasisExtreme(e, basisSpreads));
                }
            }
            // OpenInterestSurgeSqueeze REQUIRES real Open Interest data -- it must NEVER silently fall back
            // to fundingRates (that was the 2026-07-26 bug: this type was wired to the funding dict under
            // an "OI" label). Re-audited 2026-07-27: honest non-overlapping re-test on the real
            // storage/oi_cache/ data gives n=27, mean net -39.8bps, Sharpe -0.91 -- proven DEAD, not a
            // borderline candidate. Kept structurally inert (only fires if a real openInterestPctChange
            // dict is explicitly passed) so it can never be silently re-enabled onto the wrong data again.
            if (openInterestPctChange != null && openInterestPctChange.Count > 0)
            {
                foreach (var e in Edges)
                {
                    if (!e.Enabled) continue;
                    if (string.Equals(e.Type, "OpenInterestSurgeSqueeze", StringComparison.OrdinalIgnoreCase))
                        decisions.AddRange(DecideOpenInterestSurgeSqueeze(e, openInterestPctChange));
                }
            }
            if (carryState != null && carryState.Count > 0)
            {
                foreach (var e in Edges)
                {
                    if (!e.Enabled) continue;
                    if (string.Equals(e.Type, "CashAndCarry", StringComparison.OrdinalIgnoreCase))
                        decisions.AddRange(DecideCashAndCarry(e, carryState));
                }
            }
            return decisions;
        }

        private static List<EdgeDecision> DecideFundingHarvest(EdgeDefinition e, Dictionary<string, decimal> fundingRates, Dictionary<string, decimal> velocityRates = null)
        {
            decimal thr = e.ThresholdBps / 10000m;
            decimal velThr = e.VelocityThresholdBps / 10000m;
            var ranked = fundingRates
                .Where(kv =>
                {
                    if (Math.Abs(kv.Value) < thr) return false;
                    if (velThr > 0m)
                    {
                        decimal vel;
                        if (velocityRates == null || !velocityRates.TryGetValue(kv.Key, out vel) || Math.Abs(vel) < velThr) return false;
                    }
                    if (e.ExcludeSymbols != null && e.ExcludeSymbols.Contains(kv.Key)) return false;
                    if (e.IncludeSymbols != null && e.IncludeSymbols.Count > 0 && !e.IncludeSymbols.Contains(kv.Key)) return false;
                    return true;
                })
                .OrderByDescending(kv => Math.Abs(kv.Value))
                .ToList();
            var outp = new List<EdgeDecision>();
            foreach (var kv in ranked)
            {
                if (e.MaxConcurrent > 0 && outp.Count >= e.MaxConcurrent) break;
                outp.Add(new EdgeDecision
                {
                    EdgeName = e.Name,
                    Symbol = kv.Key,
                    // Default (InvertSignal=false): COLLECT the funding -- short the crowded-long side.
                    // That formulation was measured significantly negative on the corrected 1h bench
                    // (-60.0 bps/trade, t=-3.77) and is disabled in the shipped config.
                    // InvertSignal=true: take the side that PAYS funding instead. Extreme funding turns
                    // out to predict CONTINUATION rather than reversion, so the crowded side keeps
                    // winning -- the collect side loses ~60bps precisely because it fades a real trend.
                    // Inversion is not free: costs are paid in both directions, so it only helps when
                    // the loss exceeds twice the round-trip cost (here 60 >> 22, so it does).
                    Side = (kv.Value > 0m) != e.InvertSignal ? "SHORT" : "LONG",
                    RiskPerTradePct = e.RiskPerTradePct,
                    KellyWinRatePct = e.KellyWinRatePct,
                    KellyProfitFactor = e.KellyProfitFactor,
                    KellyFractionMultiplier = e.KellyFractionMultiplier,
                    HoldIntervals = e.HoldIntervals,
                    CatastropheStopBps = e.CatastropheStopBps,
                    SignalValue = kv.Value,
                    TrailingMfeTriggerBps = e.TrailingMfeTriggerBps,
                    TrailingMfeGivebackPct = e.TrailingMfeGivebackPct
                });
            }
            return outp;
        }

        // Router for the CashAndCarry edge type. Entry: SHORT the quarterly + (implicitly) LONG spot
        // when (a) the symbol is in the hard BTC/ETH universe (CashAndCarryUniverse), (b) the futures
        // premium over spot is cost-net-positive (>= e.ThresholdBps), and (c) days-to-expiry is at/inside
        // the proven entry window (e.EntryDaysToExpiry, proven at 90d -- see repository guidelines, NOT re-tuned
        // here). One EdgeDecision per qualifying contract; Symbol carries the DATED contract symbol (not
        // the base perp/spot symbol) since that is what actually gets shorted -- the spot leg is implied
        // by the edge type itself (100% of capital; a CashAndCarry decision always pairs a SHORT dated
        // future with a LONG spot position of the same notional, see CashAndCarryContractState comment).
        // SignalValue carries the premium as a FRACTION (matching FundingHarvest's SignalValue units) so
        // SizePortfolio's existing "keep highest |SignalValue| when a cap binds" ranking works unchanged.
        private static List<EdgeDecision> DecideCashAndCarry(EdgeDefinition e, List<CashAndCarryContractState> carryState)
        {
            decimal minPremiumBps = e.ThresholdBps;
            int entryDays = e.EntryDaysToExpiry > 0 ? e.EntryDaysToExpiry : 90;
            var outp = new List<EdgeDecision>();
            if (carryState == null) return outp;

            var ranked = carryState
                .Where(c => c != null && !string.IsNullOrEmpty(c.Symbol)
                    && CashAndCarryUniverse.Contains(c.Symbol)
                    && (e.ExcludeSymbols == null || !e.ExcludeSymbols.Contains(c.Symbol))
                    && (e.IncludeSymbols == null || e.IncludeSymbols.Count == 0 || e.IncludeSymbols.Contains(c.Symbol))
                    && c.SpotPrice > 0m && c.QuarterlyPrice > 0m
                    && c.ExpiryUtc > c.AsOfUtc)
                .Select(c => new
                {
                    Contract = c,
                    DaysToExpiry = (c.ExpiryUtc - c.AsOfUtc).TotalDays,
                    PremiumBps = (c.QuarterlyPrice - c.SpotPrice) / c.SpotPrice * 10000m
                })
                .Where(x => x.DaysToExpiry <= entryDays && x.PremiumBps >= minPremiumBps)
                .OrderByDescending(x => x.PremiumBps)
                .ToList();

            foreach (var x in ranked)
            {
                if (e.MaxConcurrent > 0 && outp.Count >= e.MaxConcurrent) break;
                outp.Add(new EdgeDecision
                {
                    EdgeName = e.Name,
                    Symbol = x.Contract.QuarterlySymbol,
                    Side = "SHORT",           // short the dated future; LONG spot leg is implied (see class comment)
                    RiskPerTradePct = e.RiskPerTradePct,
                    KellyWinRatePct = e.KellyWinRatePct,
                    KellyProfitFactor = e.KellyProfitFactor,
                    KellyFractionMultiplier = e.KellyFractionMultiplier,
                    HoldIntervals = 0,        // funding-interval concept does not apply to a fixed-expiry position
                    HoldDays = (int)Math.Ceiling(x.DaysToExpiry),
                    CatastropheStopBps = e.CatastropheStopBps,
                    SignalValue = x.PremiumBps / 10000m
                });
            }
            return outp;
        }

        private static List<EdgeDecision> DecideSpotFuturesBasisExtreme(EdgeDefinition e, Dictionary<string, decimal> basisSpreads)
        {
            decimal thrBps = e.BasisThresholdBps > 0m ? e.BasisThresholdBps : 100m;
            var outp = new List<EdgeDecision>();
            if (basisSpreads == null) return outp;

            var ranked = basisSpreads
                .Where(kv => Math.Abs(kv.Value) >= thrBps / 10000m
                    && (e.ExcludeSymbols == null || !e.ExcludeSymbols.Contains(kv.Key))
                    && (e.IncludeSymbols == null || e.IncludeSymbols.Count == 0 || e.IncludeSymbols.Contains(kv.Key)))
                .OrderByDescending(kv => Math.Abs(kv.Value))
                .ToList();

            foreach (var kv in ranked)
            {
                if (e.MaxConcurrent > 0 && outp.Count >= e.MaxConcurrent) break;
                outp.Add(new EdgeDecision
                {
                    EdgeName = e.Name,
                    Symbol = kv.Key,
                    Side = kv.Value > 0m ? "SHORT" : "LONG", // basis > 0 -> perp overpriced vs spot -> SHORT perp + LONG spot
                    RiskPerTradePct = e.RiskPerTradePct,
                    KellyWinRatePct = e.KellyWinRatePct,
                    KellyProfitFactor = e.KellyProfitFactor,
                    KellyFractionMultiplier = e.KellyFractionMultiplier,
                    HoldIntervals = e.HoldIntervals > 0 ? e.HoldIntervals : 6,
                    CatastropheStopBps = e.CatastropheStopBps > 0m ? e.CatastropheStopBps : 150m,
                    SignalValue = kv.Value,
                    TrailingMfeTriggerBps = e.TrailingMfeTriggerBps,
                    TrailingMfeGivebackPct = e.TrailingMfeGivebackPct
                });
            }
            return outp;
        }

        // openInterestPctChange is a REAL Open Interest percent-change-per-bar dict (e.g. 2.0m == +2%),
        // never the funding-rate dict -- see Route()'s comment on why this must stay structurally separate.
        private static List<EdgeDecision> DecideOpenInterestSurgeSqueeze(EdgeDefinition e, Dictionary<string, decimal> openInterestPctChange)
        {
            decimal thrPct = e.ThresholdBps > 0m ? e.ThresholdBps / 100m : 2.0m;
            var outp = new List<EdgeDecision>();
            if (openInterestPctChange == null) return outp;

            var ranked = openInterestPctChange
                .Where(kv => kv.Value >= thrPct
                    && (e.ExcludeSymbols == null || !e.ExcludeSymbols.Contains(kv.Key))
                    && (e.IncludeSymbols == null || e.IncludeSymbols.Count == 0 || e.IncludeSymbols.Contains(kv.Key)))
                .OrderByDescending(kv => kv.Value)
                .ToList();

            foreach (var kv in ranked)
            {
                if (e.MaxConcurrent > 0 && outp.Count >= e.MaxConcurrent) break;
                outp.Add(new EdgeDecision
                {
                    EdgeName = e.Name,
                    Symbol = kv.Key,
                    Side = kv.Value > 0m ? "SHORT" : "LONG", // fade sharp OI expansion on extreme side
                    RiskPerTradePct = e.RiskPerTradePct > 0m ? e.RiskPerTradePct : 2m,
                    KellyWinRatePct = e.KellyWinRatePct,
                    KellyProfitFactor = e.KellyProfitFactor,
                    KellyFractionMultiplier = e.KellyFractionMultiplier,
                    HoldIntervals = e.HoldIntervals > 0 ? e.HoldIntervals : 6,
                    CatastropheStopBps = e.CatastropheStopBps > 0m ? e.CatastropheStopBps : 150m,
                    SignalValue = kv.Value,
                    TrailingMfeTriggerBps = e.TrailingMfeTriggerBps,
                    TrailingMfeGivebackPct = e.TrailingMfeGivebackPct
                });
            }
            return outp;
        }

        // ââ Portfolio risk sizing ââââââââââââââââââââââââââââââââââââââââââââââââââââââââââââââââ
        // Turns edge decisions into concrete position notionals under hard risk caps. This is where
        // "aggressive returns WITHOUT ruin" is actually enforced: fractional risk per trade, a gross
        // exposure (leverage) ceiling, a per-name cap, and a concurrency cap. Measured on the funding
        // edge, ~0 risk-of-ruin comes from diversification (many concurrent names) + fractional sizing,
        // NOT leverage -- so the default gross cap keeps exposure below 1x. See edge_funding_harvest memory.
        public sealed class PortfolioRiskConfig
        {
            public decimal MaxGrossExposurePct = 70m;  // sum of notionals / capital (leverage ceiling)
            public decimal MaxSingleNotionalPct = 10m; // cap any one name (diversification)
            public int MaxConcurrent = 20;             // cap number of simultaneous positions
            // ANTI-WHIPSAW COOLDOWN (2026-08-01): hours a symbol is blocked from re-entering (any edge)
            // after its own most recent STOP close. 0 = off. Found live: 89/146 real stop-outs since
            // 07-29 were the same symbol re-stopping within 6h of its own prior stop -- a persistent
            // trend keeps re-qualifying a losing entry, costing ~$9.94 of ~$16.91 total real stop damage
            // in that window. Re-tested via `operator edgelib-param-sweep` (six-point proof bar, stacked
            // on live 75bps stop/3bps threshold): 1h-24h all beat cooldown=0 on the honest portfolio-
            // constrained engine, degrading again by 48h. 8h chosen (one funding interval, within the
            // tested-good range, and the natural "wait for the next funding print" unit already used
            // throughout this codebase) rather than the raw backtest optimum (~12h) -- the live problem
            // is finer-grained than this H8-resolution backtest can even model (real re-entries happen
            // within the SAME funding interval, which the backtest cannot represent), so a round, legible,
            // clearly-tested-safe value was preferred over chasing a coarse backtest's exact peak. See
            // edge-registry.md for the full proof trail.
            public decimal AntiWhipsawCooldownHours = 8m;
            // When true, skip entries whose sized notional falls below exchange MIN_NOTIONAL
            // rather than clamping up and distorting portfolio neutrality.
            public bool RefuseBelowMinNotional = false;
        }

        // ââ 1. Portfolio circuit breaker (cumulative drawdown kill-switch) âââââââââââââââââââââââââ
        // Hard cap on drawdown from the equity high-water mark. When tripped it halts NEW entries only
        // -- it never force-closes existing positions (that is a separate, riskier operator decision).
        // This exists because the Monte Carlo Risk-of-Ruin bootstrap only reshuffles REAL historical
        // trade PnLs -- it cannot manufacture a worse-than-historical CORRELATED shock (e.g. every alt
        // crashing together on a BTC event that never happened exactly this way in the sample). A
        // real-time drawdown breaker is a safety net for exactly the scenario backtest statistics can't
        // see coming, not a replacement for per-trade catastrophe stops.
        public sealed class CircuitBreakerConfig
        {
            public bool Enabled = false;      // default OFF -- see edge_library.json "_comment" for why
            public decimal MaxDrawdownPct = 15m;
        }

        public sealed class CircuitBreakerResult
        {
            public bool Halted { get; set; }
            public decimal DrawdownPct { get; set; }
            public decimal HighWaterMark { get; set; }
        }

        // Pure function: given the current equity and the equity high-water-mark observed so far
        // (caller tracks HWM across calls -- this function only ever RAISES it, never resets it), report
        // whether the circuit breaker is tripped. Callers gate NEW-entry sizing on !Halted; existing
        // open positions are never touched here.
        public static CircuitBreakerResult EvaluateCircuitBreaker(decimal currentEquity, decimal highWaterMarkSoFar, CircuitBreakerConfig cfg)
        {
            decimal hwm = Math.Max(highWaterMarkSoFar, currentEquity);
            decimal ddPct = hwm > 0m ? (hwm - currentEquity) / hwm * 100m : 0m;
            bool halted = cfg != null && cfg.Enabled && ddPct >= cfg.MaxDrawdownPct;
            return new CircuitBreakerResult { Halted = halted, DrawdownPct = ddPct, HighWaterMark = hwm };
        }

        // ââ 2. Live correlation monitor (config only here; math lives in CorrelationMonitor.cs) ââââ
        // Not a backtest-time correlation assumption: recomputes REAL pairwise price-return correlation
        // across the CURRENTLY OPEN positions each cycle. Informational only (a flag), never an
        // automatic kill -- concentrating into one correlated cluster is a portfolio-construction signal
        // a human should act on, not something this module force-closes.
        public sealed class CorrelationMonitorConfig
        {
            public bool Enabled = true;                  // informational-only -- safe to leave on
            public int LookbackBars = 60;                 // rolling window length
            public string KlineInterval = "4h";           // practical proxy -- see CorrelationMonitor.cs
            public decimal PairwiseCorrThreshold = 0.7m;  // |corr| >= this joins the same cluster
            public decimal ConcentrationWarnPct = 60m;    // % of gross notional in one cluster -> flag
        }

        // ââ 3. Capacity-decay-aware position sizing âââââââââââââââââââââââââââââââââââââââââââââââââ
        // The funding edge has a documented, qualitative physical capacity ceiling on small-cap alts
        // (repository guidelines: "Capacity (small-cap funding size limits) is the main unquantified caveat before
        // real money"). This encodes a simple, honest, monotone decay: per-symbol size scales down as
        // total AUM grows past a soft cap, floored at MinScaleFloor. When a per-symbol liquidity proxy
        // is available (average daily USD volume from kline_cache), it applies an ADDITIONAL haircut to
        // symbols thinner than LiquidityRefDailyVolumeUsd -- but only once the AUM decay has already
        // started biting (a small paper account should not be penalized for a thin alt being illiquid;
        // that only matters once real size is actually being pushed into it). This is a deliberately
        // simple two-factor curve, not a precise market-impact model -- the repo has no order-book-depth
        // history to calibrate a real impact model, and fabricating that precision would be dishonest.
        public sealed class CapacityDecayConfig
        {
            public bool Enabled = false;   // default OFF -- current paper AUM is nowhere near the soft cap
            public decimal AumSoftCapUsd = 250000m;   // below this, no decay (full size)
            public decimal AumHardCapUsd = 2000000m;  // at/above this, size is floored
            public decimal MinScaleFloor = 0.35m;     // never shrink a position below 35% of its base size
            public decimal LiquidityRefDailyVolumeUsd = 5000000m; // "no extra penalty" reference volume
        }

        // ââ 4. Per-symbol liquidity cap (hard notional ceiling, independent of AUM) ââââââââââââââââ
        // CapacityDecay above answers "how much should the WHOLE portfolio shrink as AUM grows"; this
        // answers a different question: "no matter what pct-of-equity sizing says, how big can ONE
        // position in THIS symbol possibly be before it stops being realistically tradeable." A position
        // capped here can still be small relative to a big portfolio (that's CapacityDecay's job) --
        // this only ever caps the absolute dollar notional in a single illiquid name.
        //
        // maxAdvFractionPct=2% is the chosen default. Reasoning (documented here, not just in config,
        // since this is new engine behavior): standard market-microstructure guidance for keeping
        // participation-driven price impact negligible on a single-day unwind is to stay in the
        // low-single-digit percent of that day's ADV (a widely-cited rule of thumb, e.g. 1-5% of ADV for
        // "low impact" participation, used informally across execution-desk practice) -- this repo has
        // no order-book-depth history to fit an honest, calibrated impact model (see CapacityDecay's own
        // comment making the same admission), so 2% is a conservative, defensible POINT on that
        // commonly-cited range, not a precisely fitted number. It also intentionally does not assume the
        // position can be unwound over multiple days (this edge's hold is a fixed ~48h with a hard
        // catastrophe stop, not a discretionary multi-day exit), so staying nearer the conservative end
        // of the commonly-cited range is the honest choice over the aggressive end.
        public sealed class SymbolLiquidityCapConfig
        {
            public bool Enabled = true;             // ON by default -- see EdgeLibrary.SymbolLiquidityCap comment
            public decimal MaxAdvFractionPct = 2m;   // cap one position's notional at this % of the symbol's own trailing ADV
            public int AdvLookbackDays = 30;         // trailing window used to compute ADV (LoadSymbolLiquidityUsd)
            // MINIMUM ADV FLOOR (2026-08-05) -- mechanism retained, DEFAULT DISABLED. Unlike
            // MaxAdvFractionPct, which only shrinks a position on a thin symbol, this refuses it
            // outright so it cannot consume a concurrency slot. It was enabled at $50M for part of
            // one day and reverted the same day; the revert is the instructive part.
            //
            // Enabled on: a tier decomposition showing the live loss concentrated in thin/unknown
            // names, plus a floor sweep with a textbook plateau
            //   (none -60.0 | >=$5M -5.5 | >=$20M +11.4 | >=$50M +13.3 | >=$100M -46.9).
            // Reverted on: the same sweep, same engine, after a 1h-kline backfill lifted ADV coverage
            // from 205/298 to 292/298 symbols
            //   (none -60.0 | >=$5M -46.6 | >=$20M -48.8 | >=$50M -99.1 | >=$100M -173.6).
            // Every level negative, and the deployed $50M level WORSE than no floor.
            //
            // The original decomposition was not wrong arithmetic -- it was arithmetic over a field
            // that was only 69% populated, so 'DEEP' was a biased subsample and most genuinely liquid
            // symbols were misfiled under 'UNKNOWN'. A plateau shape is necessary but NOT sufficient:
            // it can be produced by the coverage pattern of the underlying data rather than by the
            // effect. Before trusting any decomposition, check the completeness of the field being
            // decomposed on.
            //
            // Set to a positive USD value to re-enable; behaviour is unit-tested either way
            // (TestSizePortfolioAdvFloorRefusesThinAndUnknownSymbols).
            public decimal MinAdvUsd = 0m;
        }

        // Returns a [MinScaleFloor..1.0] multiplier applied to a position's target notional pct.
        public static decimal ComputeCapacityScale(decimal aumUsd, decimal? symbolAvgDailyVolumeUsd, CapacityDecayConfig cfg)
        {
            if (cfg == null || !cfg.Enabled) return 1m;
            decimal aumScale;
            if (aumUsd <= cfg.AumSoftCapUsd) aumScale = 1m;
            else if (cfg.AumHardCapUsd <= cfg.AumSoftCapUsd || aumUsd >= cfg.AumHardCapUsd) aumScale = cfg.MinScaleFloor;
            else
            {
                decimal frac = (aumUsd - cfg.AumSoftCapUsd) / (cfg.AumHardCapUsd - cfg.AumSoftCapUsd);
                aumScale = 1m - frac * (1m - cfg.MinScaleFloor);
            }
            // Liquidity haircut only engages once AUM decay has already started (aumScale < 1) -- a
            // thin symbol is not penalized while the whole portfolio is still small.
            if (aumScale >= 1m || symbolAvgDailyVolumeUsd == null || cfg.LiquidityRefDailyVolumeUsd <= 0m) return aumScale;
            decimal liqScale = Math.Min(1m, symbolAvgDailyVolumeUsd.Value / cfg.LiquidityRefDailyVolumeUsd);
            return Math.Max(cfg.MinScaleFloor, aumScale * liqScale);
        }

        // Practical per-symbol liquidity proxy for the capacity decay above: average daily USD volume
        // (close * base-asset volume) over the last `lookbackDays` rows of the symbol's cached daily
        // kline (storage/kline_cache/{symbol}_1d.csv, read-only; schema: openTime,closeTime,open,high,
        // low,close,volume). A symbol with no 1d cache file simply has no entry in the result -- callers
        // treat a missing entry as "no liquidity data" (SizePortfolio then applies AUM-only decay, no
        // extra liquidity haircut for that symbol) rather than guessing a number.
        public static Dictionary<string, decimal> LoadSymbolLiquidityUsd(string klineCacheDir, IEnumerable<string> symbols, int lookbackDays)
        {
            var outp = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (symbols == null || lookbackDays <= 0 || string.IsNullOrEmpty(klineCacheDir)) return outp;
            foreach (var sym in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string path = Path.Combine(klineCacheDir, sym.ToUpperInvariant() + "_1d.csv");
                if (!File.Exists(path)) continue;
                var usdVolumes = new List<decimal>();
                try
                {
                    foreach (var line in File.ReadLines(path))
                    {
                        var parts = line.Split(',');
                        if (parts.Length < 7) continue;
                        decimal close, vol;
                        if (decimal.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out close) &&
                            decimal.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out vol) && close > 0m && vol >= 0m)
                            usdVolumes.Add(close * vol);
                    }
                }
                catch { continue; }
                if (usdVolumes.Count == 0) continue;
                var recent = usdVolumes.Skip(Math.Max(0, usdVolumes.Count - lookbackDays)).ToList();
                outp[sym] = recent.Average();
            }
            return outp;
        }

        // Time-varying counterpart of LoadSymbolLiquidityUsd above, for honest use inside a multi-year
        // BACKTEST (as opposed to a live "what should I do right now" command, where a single current
        // snapshot is correct because there is no earlier point in time to look ahead from). Discovered
        // necessary 2026-07-17 while wiring the SymbolLiquidityCap: a single "current" ADV snapshot
        // applied uniformly across a 2yr backtest is a LOOKAHEAD BUG, not a harmless simplification --
        // e.g. RAVEUSDT's real trailing-30d ADV measured TODAY is ~$32M/day, inflated by the very +50-
        // 220% pump this cap exists to price-realistically constrain; using that single number would
        // retroactively "legitimize" a huge position size on a trade entered when RAVEUSDT was still a
        // genuinely illiquid microcap, defeating the cap's purpose. This returns each symbol's FULL
        // trailing-ADV series (one value per daily bar, each computed ONLY from that bar and the
        // `lookbackDays` bars strictly before it -- never from a later bar), so a caller walking forward
        // through history can look up "what was this symbol's real liquidity AS OF this trade's entry
        // time" via LookupTrailingAdv, with zero lookahead.
        public sealed class LiquiditySeries
        {
            public long[] CloseTimeMs;
            public decimal[] TrailingAdvUsd;
        }

        public static Dictionary<string, LiquiditySeries> LoadSymbolLiquidityUsdSeries(string klineCacheDir, IEnumerable<string> symbols, int lookbackDays)
        {
            var outp = new Dictionary<string, LiquiditySeries>(StringComparer.OrdinalIgnoreCase);
            if (symbols == null || lookbackDays <= 0 || string.IsNullOrEmpty(klineCacheDir)) return outp;
            foreach (var sym in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string path = Path.Combine(klineCacheDir, sym.ToUpperInvariant() + "_1d.csv");
                if (!File.Exists(path)) continue;
                var raw = new List<KeyValuePair<long, decimal>>(); // closeTimeMs -> that day's USD volume
                try
                {
                    foreach (var line in File.ReadLines(path))
                    {
                        var parts = line.Split(',');
                        if (parts.Length < 7) continue;
                        long closeMs; decimal close, vol;
                        if (long.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out closeMs) &&
                            decimal.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out close) &&
                            decimal.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out vol) && close > 0m && vol >= 0m)
                            raw.Add(new KeyValuePair<long, decimal>(closeMs, close * vol));
                    }
                }
                catch { continue; }
                if (raw.Count == 0) continue;
                raw.Sort((a, b) => a.Key.CompareTo(b.Key)); // cache files are append-sorted already, but don't assume
                var times = new long[raw.Count];
                var trailing = new decimal[raw.Count];
                var window = new Queue<decimal>();
                decimal windowSum = 0m;
                for (int i = 0; i < raw.Count; i++)
                {
                    window.Enqueue(raw[i].Value);
                    windowSum += raw[i].Value;
                    if (window.Count > lookbackDays) windowSum -= window.Dequeue();
                    times[i] = raw[i].Key;
                    trailing[i] = windowSum / window.Count; // uses bar i and up to (lookbackDays-1) bars before it only
                }
                outp[sym] = new LiquiditySeries { CloseTimeMs = times, TrailingAdvUsd = trailing };
            }
            return outp;
        }

        // Binary search for the trailing ADV as of atTimeMs: the value attached to the LATEST bar whose
        // CloseTimeMs is <= atTimeMs (i.e. the most recent fully-closed daily bar known at that instant).
        // Returns null if atTimeMs is before the symbol's first cached bar closed (no lookahead possible).
        public static decimal? LookupTrailingAdv(LiquiditySeries series, long atTimeMs)
        {
            if (series == null || series.CloseTimeMs == null || series.CloseTimeMs.Length == 0) return null;
            var times = series.CloseTimeMs;
            int lo = 0, hi = times.Length - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (times[mid] <= atTimeMs) { ans = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return ans >= 0 ? series.TrailingAdvUsd[ans] : (decimal?)null;
        }

        public sealed class SizedPosition
        {
            public string EdgeName { get; set; }
            public string Symbol { get; set; }
            public string Side { get; set; }
            public decimal NotionalUsd { get; set; }
            public decimal CapitalAtRiskUsd { get; set; }   // loss if the catastrophe stop hits
            public decimal CatastropheStopBps { get; set; }
            public int HoldIntervals { get; set; }
            public int HoldDays { get; set; }  // CashAndCarry only -- see EdgeDecision.HoldDays
            public decimal TrailingMfeTriggerBps { get; set; }
            public decimal TrailingMfeGivebackPct { get; set; }
        }

        // Size a set of decisions against available capital under the risk caps. Highest-conviction
        // (largest |funding|) decisions are kept when a cap binds. Notionals are scaled down uniformly
        // if the gross-exposure ceiling would otherwise be breached.
        // capacityCfg/symbolLiquidityUsd are OPTIONAL and default to a no-op (capacityCfg null, or
        // capacityCfg.Enabled=false loaded from config) -- every existing 3-argument call site (the
        // live-accumulating paper-track included) compiles and behaves BYTE-IDENTICAL to before this
        // was added; the decay only ever applies where a caller explicitly opts in.
        // liquidityCapCfg is likewise OPTIONAL (null = no-op) and reuses the SAME symbolLiquidityUsd
        // dictionary as capacityCfg's haircut -- both read "does this symbol have a real ADV number",
        // they just use it for different math (see SymbolLiquidityCapConfig comment). Applied AFTER the
        // capacityCfg pct scaling and BEFORE the gross-exposure uniform scale-down below, so it is a hard
        // floor on one name's dollar size regardless of what the pct-based caps alone would have allowed.
        public static List<SizedPosition> SizePortfolio(List<EdgeDecision> decisions, decimal capitalUsd, PortfolioRiskConfig cfg,
            CapacityDecayConfig capacityCfg = null, Dictionary<string, decimal> symbolLiquidityUsd = null,
            SymbolLiquidityCapConfig liquidityCapCfg = null,
            // edgeName -> MaxNetExposurePctOfGross. OPTIONAL (null = no neutrality enforcement, which is
            // every pre-2026-08-05 call site's behaviour unchanged).
            Dictionary<string, decimal> edgeNeutralityLimits = null)
        {
            var outp = new List<SizedPosition>();
            if (decisions == null || capitalUsd <= 0m || cfg == null) return outp;

            // ADV FLOOR (2026-08-05) -- applied BEFORE ranking so an untradeable symbol never consumes
            // a concurrency slot. This is deliberately a REFUSAL, not a size reduction: the per-symbol
            // ADV cap further down only shrinks such a position, which still leaves it holding a slot
            // and still losing money. See SymbolLiquidityCapConfig.MinAdvUsd for the measurement --
            // the entire live loss decomposes into the tiers this removes. A symbol with NO ADV data
            // is also refused when the floor is active: unknown liquidity is treated as failing the
            // floor, not passing it (conservative-by-construction -- an unmeasurable symbol is exactly
            // the population that measured worst, at -122.1 bps).
            var eligible = decisions;
            if (liquidityCapCfg != null && liquidityCapCfg.Enabled && liquidityCapCfg.MinAdvUsd > 0m)
            {
                eligible = decisions.Where(dz =>
                {
                    decimal adv;
                    return symbolLiquidityUsd != null
                        && symbolLiquidityUsd.TryGetValue(dz.Symbol, out adv)
                        && adv >= liquidityCapCfg.MinAdvUsd;
                }).ToList();
            }

            var ranked = eligible
                .OrderByDescending(dz => Math.Abs(dz.SignalValue))
                .Take(cfg.MaxConcurrent > 0 ? cfg.MaxConcurrent : decisions.Count)
                .ToList();

            // MARKET-NEUTRALITY (2026-08-05). For any edge declaring MaxNetExposurePctOfGross > 0, trim
            // the heavier side until |long - short| / (long + short) is within the declared limit. This
            // is not risk cosmetics: the momentum formulation was validated as a NEUTRAL basket
            // (+248.1 bps post-spike, t=+4.43) and is much weaker directionally (+153.3, t=+3.37),
            // because cancelling the common market factor between the legs is where a large part of the
            // measured result comes from. Deploying the directional version of a neutral backtest would
            // be shipping something we never tested.
            // Trimming drops the WEAKEST-signal positions on the heavy side (the list is already sorted
            // by |signal|), so neutrality is bought with the least-conviction trades. A side with no
            // counterpart at all is dropped entirely -- an unhedged basket is not the tested strategy.
            var neutralCfgEdge = ranked
                .Select(dz => dz.EdgeName)
                .Distinct()
                .ToList();
            if (edgeNeutralityLimits != null && edgeNeutralityLimits.Count > 0)
            {
                foreach (var edgeName in neutralCfgEdge)
                {
                    decimal limitPct;
                    if (string.IsNullOrEmpty(edgeName) || !edgeNeutralityLimits.TryGetValue(edgeName, out limitPct) || limitPct <= 0m)
                        continue;
                    var mine = ranked.Where(dz => string.Equals(dz.EdgeName, edgeName, StringComparison.OrdinalIgnoreCase)).ToList();
                    var longs = mine.Where(dz => !string.Equals(dz.Side, "SHORT", StringComparison.OrdinalIgnoreCase)).ToList();
                    var shorts = mine.Where(dz => string.Equals(dz.Side, "SHORT", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (longs.Count == 0 || shorts.Count == 0)
                    {
                        foreach (var dz in mine) ranked.Remove(dz);
                    }
                }
            }

            // Target notional per position, per-name capped.
            // Stage 6 (2026-08-15): fractional Kelly. When KellyWinRatePct>0 on a decision, use
            // f*=W-(1-W)/PF * KellyFractionMultiplier. riskPerTradePct is a HARD CEILING on Kelly pct.
            // When KellyWinRatePct==0 (legacy, default), flat riskPerTradePct is used unchanged.
            var targets = new List<decimal>();
            decimal gross = 0m;
            foreach (var dz in ranked)
            {
                // --- Stage 6: Kelly-based sizing ---
                decimal kellyPct = 0m;
                if (dz.KellyWinRatePct > 0m && dz.KellyProfitFactor > 0m && dz.KellyFractionMultiplier > 0m)
                {
                    decimal w = Math.Min(Math.Max(dz.KellyWinRatePct / 100m, 0.01m), 0.99m);
                    decimal pf = dz.KellyProfitFactor;
                    // KELLY TAKES A PAYOFF RATIO, NOT A PROFIT FACTOR (corrected 2026-08-18).
                    //
                    // This read `w - (1m - w) / pf`. The textbook form is f* = W - (1-W)/R where R is
                    // the PAYOFF RATIO, mean_win / mean_loss. `pf` is a PROFIT FACTOR, total wins over
                    // total losses, and the two are not interchangeable:
                    //
                    //     PF = R * W / (1 - W)   =>   R = PF * (1 - W) / W
                    //     f* = W - (1-W)/R = W - W/PF = W * (1 - 1/PF)
                    //
                    // Substituting PF where R belongs is the standard version of this mistake. The two
                    // expressions agree at exactly one point, W = 0.5, which is why it survives casual
                    // checking. Away from it the error is one-sided: above W = 0.5 the old form
                    // subtracts too little and OVERSIZES. At the live edge measured win rate of 0.5595
                    // with PF 1.5 it returns 0.266 against a true 0.187 -- 42% too large.
                    //
                    // DORMANT WHEN FOUND, NOT HARMLESS. No enabled edge sets the three Kelly fields, so
                    // every live decision takes the flat riskPerTradePct path below and no position was
                    // ever sized by this. It would have armed itself the first time someone added
                    // kellyWinRatePct to a config block.
                    decimal fullKelly = w * (1m - 1m / pf);
                    if (fullKelly > 0m)
                    {
                        kellyPct = fullKelly * dz.KellyFractionMultiplier * 100m;
                        if (kellyPct > dz.RiskPerTradePct) kellyPct = dz.RiskPerTradePct;
                    }
                    dz.KellyFractionUsed = kellyPct;
                }

                // "KELLY SAYS DO NOT BET" MUST NOT MEAN "BET THE FLAT AMOUNT" (corrected 2026-08-18).
                //
                // This line read `kellyPct > 0m ? kellyPct : dz.RiskPerTradePct`, which conflates two
                // completely different situations:
                //
                //   Kelly NOT CONFIGURED  -> flat riskPerTradePct. Correct, and the documented
                //                            backward-compatible path for every edge without the fields.
                //   Kelly CONFIGURED and  -> the criterion just said this edge has no positive expectancy
                //   non-positive             worth staking. Falling back to the flat size bets anyway.
                //
                // The second case is the ONLY one where Kelly protects capital, and it was exactly the
                // one being ignored. The test calibration shipped with Stage 6 -- win rate 86.4%, profit
                // factor 0.42 -- describes an edge that loses 58 cents on the dollar, and under the old
                // formula it produced "stake 54% of capital", clamped to the 6% ceiling and sized.
                bool kellyConfigured = dz.KellyWinRatePct > 0m && dz.KellyProfitFactor > 0m
                                       && dz.KellyFractionMultiplier > 0m;
                decimal pct;
                if (kellyPct > 0m) pct = kellyPct;
                else if (kellyConfigured) pct = 0m;      // Kelly was asked and answered: stake nothing.
                else pct = dz.RiskPerTradePct;           // Kelly was never configured: legacy flat path.
                pct = Math.Min(pct, cfg.MaxSingleNotionalPct);
                if (pct < 0m) pct = 0m;
                if (capacityCfg != null && capacityCfg.Enabled)
                {
                    decimal? liq = null;
                    decimal liqVal;
                    if (symbolLiquidityUsd != null && symbolLiquidityUsd.TryGetValue(dz.Symbol, out liqVal)) liq = liqVal;
                    pct *= ComputeCapacityScale(capitalUsd, liq, capacityCfg);
                }
                decimal notional = capitalUsd * pct / 100m;
                if (liquidityCapCfg != null && liquidityCapCfg.Enabled && symbolLiquidityUsd != null)
                {
                    decimal advVal;
                    if (symbolLiquidityUsd.TryGetValue(dz.Symbol, out advVal) && advVal > 0m)
                    {
                        decimal advCap = advVal * liquidityCapCfg.MaxAdvFractionPct / 100m;
                        if (advCap < notional) notional = advCap;
                    }
                }
                targets.Add(notional);
                gross += notional;
            }

            // DOLLAR-BALANCE THE TWO SIDES (2026-08-05). Neutrality is enforced on NOTIONAL, not on
            // position count. The validated backtest weighted each side at half the capital and kept
            // every candidate on it (0.5*mean(longs) + 0.5*mean(shorts)); trimming to equal counts
            // instead -- as the first live implementation did -- turned 12 routed candidates into 2
            // positions on the very first live cycle, discarding 10 real signals and destroying the
            // within-side diversification that the tested strategy relies on. Same net exposure, very
            // different strategy. Scaling the heavier side down preserves every candidate while making
            // the dollar exposure match what was actually measured.
            if (edgeNeutralityLimits != null && edgeNeutralityLimits.Count > 0)
            {
                foreach (var kvLimit in edgeNeutralityLimits)
                {
                    if (kvLimit.Value <= 0m) continue;
                    decimal longNotional = 0m, shortNotional = 0m;
                    for (int i = 0; i < ranked.Count; i++)
                    {
                        if (!string.Equals(ranked[i].EdgeName, kvLimit.Key, StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(ranked[i].Side, "SHORT", StringComparison.OrdinalIgnoreCase)) shortNotional += targets[i];
                        else longNotional += targets[i];
                    }
                    decimal grossSide = longNotional + shortNotional;
                    if (grossSide <= 0m) continue;
                    decimal netPct = Math.Abs(longNotional - shortNotional) * 100m / grossSide;
                    if (netPct <= kvLimit.Value) continue;
                    // Shrink the heavy side to the largest notional that satisfies the limit. Solving
                    // |H - L| / (H + L) = limit for H with L fixed gives H = L * (100 + limit) / (100 - limit).
                    bool longHeavy = longNotional > shortNotional;
                    decimal light = longHeavy ? shortNotional : longNotional;
                    decimal heavy = longHeavy ? longNotional : shortNotional;
                    decimal allowed = kvLimit.Value >= 100m ? heavy : light * (100m + kvLimit.Value) / (100m - kvLimit.Value);
                    if (allowed >= heavy || heavy <= 0m) continue;
                    decimal shrink = allowed / heavy;
                    for (int i = 0; i < ranked.Count; i++)
                    {
                        if (!string.Equals(ranked[i].EdgeName, kvLimit.Key, StringComparison.OrdinalIgnoreCase)) continue;
                        bool isShort = string.Equals(ranked[i].Side, "SHORT", StringComparison.OrdinalIgnoreCase);
                        if (isShort != longHeavy) targets[i] *= shrink;   // scale whichever side is heavy
                    }
                }
                gross = targets.Sum();
            }

            // Scale down uniformly if gross exposure exceeds the leverage ceiling.
            decimal grossCap = capitalUsd * cfg.MaxGrossExposurePct / 100m;
            decimal scale = (gross > grossCap && gross > 0m) ? grossCap / gross : 1m;

            for (int i = 0; i < ranked.Count; i++)
            {
                var dz = ranked[i];
                decimal notional = targets[i] * scale;
                if (notional <= 0m) continue;
                outp.Add(new SizedPosition
                {
                    EdgeName = dz.EdgeName,
                    Symbol = dz.Symbol,
                    Side = dz.Side,
                    NotionalUsd = notional,
                    CapitalAtRiskUsd = notional * dz.CatastropheStopBps / 10000m,
                    CatastropheStopBps = dz.CatastropheStopBps,
                    HoldIntervals = dz.HoldIntervals,
                    HoldDays = dz.HoldDays,
                    TrailingMfeTriggerBps = dz.TrailingMfeTriggerBps,
                    TrailingMfeGivebackPct = dz.TrailingMfeGivebackPct
                });
            }
            return outp;
        }

        private static string ParseStr(string block, string field)
        {
            var m = Regex.Match(block, "\"" + Regex.Escape(field) + "\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        private static HashSet<string> ParseStrArray(string block, string field)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var m = Regex.Match(block, "\"" + Regex.Escape(field) + "\"\\s*:\\s*\\[([^\\]]*)\\]", RegexOptions.CultureInvariant);
            if (!m.Success) return set;
            foreach (Match s in Regex.Matches(m.Groups[1].Value, "\"([^\"]+)\"", RegexOptions.CultureInvariant))
                set.Add(s.Groups[1].Value);
            return set;
        }

        private static bool ParseBool(string block, string field, bool dflt)
        {
            var m = Regex.Match(block, "\"" + Regex.Escape(field) + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return m.Success ? string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase) : dflt;
        }

        private static decimal ParseNum(string block, string field, decimal dflt)
        {
            var m = Regex.Match(block, "\"" + Regex.Escape(field) + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)", RegexOptions.CultureInvariant);
            decimal v;
            return m.Success && decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : dflt;
        }
    }
}
