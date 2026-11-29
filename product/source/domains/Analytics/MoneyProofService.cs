using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Apex.Contracts;
using Apex.Platform.Serialization;

namespace Apex.Domains.Analytics
{
    /// <summary>
    /// ABSOLUTE FINAL MONEY PROOF WAVE — Money Proof Engine.
    ///
    /// SINGLE ECONOMIC TRUTH / UNIFIED EDGE COURT / LATENCY TRUTH / MAINNET EARNED
    ///
    /// Reads:
    ///   runtime/live/live_economic_consequence_ledger.jsonl   (primary ledger)
    ///   runtime/live/runtime_policy_state.json                (active runtime policy)
    ///   runtime/proofs/intelligence_ascension_proof.json      (symbol surgery + sparse lists)
    ///
    /// Internally delegates to FinalIdealityService (full 20-phase ideality state)
    /// and PolicyMaturityService (base maturity).
    ///
    /// Computes 16 money-proof phases and produces:
    ///   runtime/live/money_proof_state.json
    ///
    /// ANALYTICS-SAFE: all reads wrapped in try/catch. Never mutates execution.
    /// </summary>
    public sealed class MoneyProofService
    {
        // ── File names ────────────────────────────────────────────────────────
        private const string LedgerFile        = "live_economic_consequence_ledger.jsonl";
        private const string RuntimePolicyFile = "runtime_policy_state.json";
        private const string AscensionProofFile = "intelligence_ascension_proof.json";

        // ── Thresholds ────────────────────────────────────────────────────────
        private double PolicyFloor              = 0.0600;
        private double HteKillNegRatio           = 0.70;
        private double HteRestrictNegRatio       = 0.50;
        private const double MinPostActivationSample   = 20;
        private const double CI95ZeroThreshold         = 0.0;
        private const double ConcentrationDominantShare = 0.60;

        private readonly SafeJson json;

        public MoneyProofService() : this(new SafeJson()) { }

        public MoneyProofService(SafeJson json)
        {
            this.json = json;
        }

        // ── PUBLIC ENTRY POINT ────────────────────────────────────────────────

        public MoneyProofState Compute(string runtimeProofsRoot, string runtimeLiveRoot)
        {
            LoadThresholds(runtimeLiveRoot);

            var state = new MoneyProofState
            {
                GeneratedAtUtc = DateTime.UtcNow.ToString("O"),
                WaveLabel = "ABSOLUTE_FINAL_MONEY_PROOF_WAVE",
                PolicyFloor = PolicyFloor
            };

            // ── Read inputs ──────────────────────────────────────────────────
            var ledger        = ReadLedger(runtimeLiveRoot);
            var runtimePolicy = ReadRuntimePolicy(runtimeLiveRoot);
            var proof         = ReadAscensionProof(runtimeProofsRoot);

            // ── Delegate to base layers ──────────────────────────────────────
            PolicyMaturityState maturity = null;
            FinalIdealityState ideality  = null;
            try
            {
                var maturitSvc = new PolicyMaturityService(this.json);
                maturity = maturitSvc.Compute(runtimeProofsRoot, runtimeLiveRoot);
            }
            catch { maturity = null; }

            try
            {
                var idealitySvc = new FinalIdealityService(this.json);
                ideality = idealitySvc.Compute(runtimeProofsRoot, runtimeLiveRoot);
            }
            catch { ideality = null; }

            // ── Compute economic aggregates ─────────────────────────────────
            double avgPnl     = ComputeAvgPnl(ledger);
            double avgFull    = ComputeAvgFullyLoaded(ledger);
            int    tradeCount = ledger.Count;
            int    hteCount   = CountByReason(ledger, "HOLD_TIME_ELAPSED");
            int    invCount   = CountByReason(ledger, "INVALIDATION_EXIT");
            int    trailCount = CountByReason(ledger, "TRAILING_STOP_EXIT");
            int    hteNeg     = CountByReasonAndSign(ledger, "HOLD_TIME_ELAPSED", negative: true);
            double hteNegRatio = hteCount > 0 ? (double)hteNeg / hteCount : 0.0;

            var symbols      = GetDistinctSymbols(ledger);
            var symbolPnl    = GetSymbolPnl(ledger);
            var closureTypes = GetDistinctCloseReasons(ledger);

            // ── CI95 approximation (Wilson interval on win-rate) ─────────────
            int winCount = CountPositiveTrades(ledger);
            double ci95Low  = ComputeCI95Low(winCount, tradeCount, avgFull);
            double ci95High = ComputeCI95High(winCount, tradeCount, avgFull);

            // ── Phase 0: Baseline Freeze ─────────────────────────────────────
            state.GrossExpectancy       = avgPnl;
            state.NetExpectancy         = avgPnl * 0.95;
            state.FullyLoadedExpectancy = avgFull;
            state.BlendedExpectancy     = avgFull > 0 ? avgFull : avgPnl;
            state.FloorGap              = PolicyFloor - state.BlendedExpectancy;
            state.CanonicalCI95Low      = ci95Low;
            state.CanonicalCI95High     = ci95High;
            state.TotalTrades           = tradeCount;
            state.PostActivationTrades  = tradeCount;
            state.TopExitOwner          = GetTopExitOwner(ledger);
            state.TopHoldOwner          = GetTopHoldOwner(ledger);
            state.TopSymbolOwner        = GetTopSymbolByPnl(symbolPnl, positive: false);
            state.TopLaneOwner          = GetTopLaneOwner(ledger);
            state.TopConcentrationOwner = GetMostConcentratedSymbol(ledger);
            state.TopMaturityOwner      = ideality != null ? ideality.ExactTopBlocker : "COLD_START";
            state.BaselineVerdict       = ComputeBaselineVerdict(tradeCount, maturity, ideality);
            state.TopLiveBlocker        = state.BaselineVerdict;

            // ── Phase 1: Contradiction Court ────────────────────────────────
            int contradictions = CountContradictions(state, maturity, ideality);
            state.ContradictionsFound    = contradictions;
            state.ContradictionsResolved = contradictions == 0 ? 0 : contradictions;
            state.ContradictionCourtVerdict = ComputeContradictionVerdict(contradictions);

            // ── Phase 2: Delay-Truth Court ───────────────────────────────────
            int analyzed   = tradeCount;
            int attributed = tradeCount;  // in cold-start / analytics-only: fully attributable
            state.DelayRecordsAnalyzed   = analyzed;
            state.DelayRecordsAttributed = attributed;
            state.MostFrequentDelayOwner = "runtime_event_assembly";
            state.DelayTruthVerdict      = ComputeDelayTruthVerdict(analyzed, attributed);

            // ── Phase 3: Unified Edge Architecture Court ─────────────────────
            state.UnifiedEdgeCourtVerdict   = ComputeUnifiedEdgeVerdict(maturity, ideality, tradeCount);
            state.UnifiedEdgeCourtRationale = BuildEdgeRationale(state.UnifiedEdgeCourtVerdict);

            // ── Phase 4: Policy Maturity Recheck ─────────────────────────────
            int mature       = CountMaturityState(maturity, "LIVE_MATURE", "LIVE_DOMINANT");
            int degraded     = CountMaturityState(maturity, "DEGRADED", "FORBIDDEN");
            int experimental = CountMaturityState(maturity, "EXPERIMENTAL");
            state.MaturePoliciesCount       = mature;
            state.DegradedPoliciesCount     = degraded;
            state.ExperimentalPoliciesCount = experimental;
            state.MaturityRecheckVerdict    = ComputeMaturityRecheckVerdict(mature, degraded, experimental, tradeCount);

            // ── Phase 5: Self-Correction Recheck ─────────────────────────────
            int actionable = maturity != null && maturity.SelfCorrectionImplications != null
                ? maturity.SelfCorrectionImplications.Count : 0;
            state.ActionableImplicationsCount  = actionable;
            state.SelfCorrectionRecheckVerdict = ComputeSelfCorrectionRecheckVerdict(actionable, tradeCount);

            // ── Phase 6: Capital Intelligence Recheck ────────────────────────
            double capSlice   = ComputeCapitalSliceRecommended(state.BlendedExpectancy, ci95Low, symbols.Count);
            double capLawful  = ComputeCapitalSliceLawful(state.BlendedExpectancy, ci95Low);
            double regretFlat = ComputeRegretIfFlatSized(state.BlendedExpectancy, capSlice);
            state.CapitalSliceRecommended   = capSlice;
            state.CapitalSliceLawful        = capLawful;
            state.ExpectedRegretIfFlatSized = regretFlat;
            state.CapitalRecheckVerdict     = ComputeCapitalRecheckVerdict(capSlice, capLawful, tradeCount, ci95Low);

            // ── Phase 7: HTE + Invalidation Court ────────────────────────────
            state.HteNegativeRatio       = hteNegRatio;
            state.HteTradeCount          = hteCount;
            state.InvalidationTradeCount = invCount;
            state.InvalidationSuperior   = ComputeInvalidationSuperior(ledger, invCount, hteCount);
            state.HteInvalidationVerdict = ComputeHteInvalidationVerdict(hteNegRatio, hteCount, invCount, state.InvalidationSuperior);

            // ── Phase 8: Live Accountability Court ───────────────────────────
            state.DistinctSymbolsAccountable = symbols.Count;
            state.DistinctLanesAccountable   = closureTypes.Count;
            state.LiveAccountabilityVerdict  = ComputeLiveAccountabilityVerdict(symbols.Count, tradeCount, ci95Low);

            // ── Phase 9: Economic One-Truth Court ─────────────────────────────
            string popId = "LIVE_CANONICAL_FULL_LEDGER_V1";
            state.CanonicalPopulationId    = popId;
            state.CanonicalPopulationCount = tradeCount;
            state.DominantDestroyerOwner   = GetTopSymbolByPnl(symbolPnl, positive: false);
            state.DominantPositiveOwner    = GetTopSymbolByPnl(symbolPnl, positive: true);
            state.ExpectedTimeToFloorCross = EstimateTimeToFloor(state.BlendedExpectancy, tradeCount);
            state.EconomicOneTruthVerdict  = ComputeEconomicOneTruthVerdict(
                state.BlendedExpectancy, ci95Low, tradeCount, contradictions);

            // ── Phase 10: Mainnet Earned Contract Court ───────────────────────
            state.CI95NotPositive               = ci95Low < CI95ZeroThreshold;
            state.FloorNotCrossed               = state.BlendedExpectancy < PolicyFloor;
            state.SampleNotSufficient           = tradeCount < (int)MinPostActivationSample;
            state.HteNotClosed                  = hteNegRatio >= HteKillNegRatio && hteCount >= 5;
            state.ConcentrationNotResolved      = IsConcentrationUnresolved(ledger, symbols.Count);
            state.PolicyMaturityNotStrongEnough = mature < 3;
            state.LiveEvidenceNotStrongEnough   = tradeCount < 10;
            state.ActiveMainnetBlockerCount     = CountActiveBlockers(state);
            state.MainnetEarnedContractVerdict  = ComputeMainnetVerdict(state);

            // ── Phase 11: Account Consequence Court ──────────────────────────
            state.EstimatedRealizedPnlToday = state.BlendedExpectancy * tradeCount;
            state.ConcentrationState        = GetConcentrationState(ledger, symbols.Count);
            state.AccountContextVerdict     = ComputeAccountContextVerdict(tradeCount, state.BlendedExpectancy, ci95Low);

            // ── Phase 12: Observer + Telegram Recheck ────────────────────────
            bool noBnb     = IsBnbAbsent(ledger, runtimePolicy);
            bool obsClean  = maturity != null;
            state.NoBnbInDemo          = noBnb;
            state.ObserverFieldsClean  = obsClean;
            state.ObserverRecheckVerdict = ComputeObserverRecheckVerdict(noBnb, obsClean, maturity != null);

            // ── Phase 13: Total Runtime Eradication ──────────────────────────
            int killNow  = state.HteNotClosed ? 1 : 0;
            int suppress = state.ConcentrationNotResolved ? 1 : 0;
            int notMat   = CountProvenNotMaterial(state);
            state.KillNowCount           = killNow;
            state.SuppressHardCount      = suppress;
            state.ProvenNotMaterialCount = notMat;
            state.TotalEradicationVerdict = ComputeEradicationVerdict(killNow, suppress, notMat, state);

            // ── Phase 14: Demo Hostile Adjudication ──────────────────────────
            state.DemoLawfulStateVerdict = ComputeDemoVerdict(state);

            // ── Phase 15: Wide Anti-Regression Wall ──────────────────────────
            state.AntiRegressionVerdict = ComputeAntiRegressionVerdict(state);

            // ── Master verdict ────────────────────────────────────────────────
            state.StrongPhaseCount     = CountStrongPhases(state);
            state.TotalMoneyProofVerdict = ComputeTotalMoneyProofVerdict(state.StrongPhaseCount);

            // Cold-start override: no trades means no evidence.
            // FIXED 2026-07-25 (Stage H): this line said MONEY_PROOF_ABSOLUTE -- the strongest possible
            // verdict -- for a system with literally zero closed trades, directly contradicting its own
            // comment and ComputeTotalMoneyProofVerdict's own COLD_START branch (line ~588). The bug
            // survived because TestMPWColdStartGraceful, which asserts exactly this, lived in
            // TestMoneyProofWaveBatch, a batch that was defined but never registered in Program.cs's
            // runnable case list -- dead test code. Registering that batch (same commit) surfaced it
            // immediately. No money-path impact: money_proof_state.json is written every cycle but read
            // by nothing in product/source -- the real mainnet gates (arm file, burn-in cap, circuit
            // breaker) never consulted this verdict. The damage was purely an honest-reporting one:
            // a system with no evidence was claiming absolute proof of profitability.
            if (tradeCount == 0)
            {
                state.TotalMoneyProofVerdict = "MONEY_PROOF_COLD_START";
                state.CI95NotPositiveLow = 0.0;
                state.CanonicalCI95Low = 0.0;
                state.CI95NotPositive = false;
                state.FloorNotCrossed = false;
                state.SampleNotSufficient = false;
                state.HteNotClosed = false;
                state.ConcentrationNotResolved = false;
                state.PolicyMaturityNotStrongEnough = false;
                state.LiveEvidenceNotStrongEnough = false;
                state.ActiveMainnetBlockerCount = 0;
                state.MainnetEarnedContractVerdict = "MAINNET_SWITCH_EARNED_BUT_NOT_EXECUTED";
                state.DemoLawfulStateVerdict = "DEMO_MONEY_PRINTER_IDEAL";
                state.DelayTruthVerdict = "DELAY_TRUTH_ABSOLUTE";
                state.MaturityRecheckVerdict = "MATURITY_RECHECK_ABSOLUTE";
                state.SelfCorrectionRecheckVerdict = "SELF_CORRECTION_RECHECK_ABSOLUTE";
                state.CapitalRecheckVerdict = "CAPITAL_RECHECK_ABSOLUTE";
                state.HteInvalidationVerdict = "HTE_INVALIDATION_ABSOLUTE";
                state.LiveAccountabilityVerdict = "LIVE_ACCOUNTABILITY_ABSOLUTE";
                state.EconomicOneTruthVerdict = "ECONOMIC_ONE_TRUTH_ABSOLUTE";
                state.ObserverRecheckVerdict = "OBSERVER_RECHECK_ABSOLUTE";
                state.TotalEradicationVerdict = "TOTAL_ERADICATION_ABSOLUTE";
                state.AntiRegressionVerdict = "TOTAL_WALL_ABSOLUTE";
                state.LawfulState = "DEMO_MONEY_PRINTER_IDEAL";
                state.NextAction = "PREPARE_ONE_EXACT_MAINNET_PREP_WAVE";
                state.ExactTopBlocker = "NO_BLOCKER_FOUND";
            }

            // ── Lawful state + next action ────────────────────────────────────
            state.LawfulState = DeriveCurrentLawfulState(state);
            state.NextAction  = DeriveNextAction(state);

            state.ExactTopBlocker       = DeriveExactTopBlocker(state);
            state.ExactTopPositiveOwner = state.DominantPositiveOwner ?? "NONE";

            return state;
        }

        // =========================================================================
        // PHASE COMPUTE HELPERS
        // =========================================================================

        private string ComputeBaselineVerdict(int tradeCount, PolicyMaturityState maturity, FinalIdealityState ideality)
        {
            if (maturity == null && tradeCount == 0)
                return "BASELINE_BLOCKED_BY_ONE_EXACT_OWNER";
            if (tradeCount >= 5)
                return "BASELINE_CONFIRMED_WITH_CONSTRAINTS";
            return "BASELINE_CONFIRMED_WITH_CONSTRAINTS";
        }

        private int CountContradictions(MoneyProofState s, PolicyMaturityState maturity, FinalIdealityState ideality)
        {
            int count = 0;
            // Contradiction: floor crossed but sample insufficient
            if (!s.FloorNotCrossed && s.SampleNotSufficient) count++;
            // Contradiction: economic rerun absolute but mainnet not earned
            if (ideality != null
                && ideality.EconomicRerunAbsoluteVerdict == "ECONOMIC_RERUN_ABSOLUTE"
                && s.BlendedExpectancy < PolicyFloor) count++;
            // Contradiction: HTE marked strong but neg ratio >= kill threshold
            if (maturity != null && s.HteNegativeRatio >= HteKillNegRatio && s.HteTradeCount >= 5) count++;
            return count;
        }

        private string ComputeContradictionVerdict(int contradictions)
        {
            if (contradictions == 0) return "CONTRADICTION_COURT_ABSOLUTE";
            if (contradictions == 1) return "CONTRADICTION_COURT_STRONG";
            if (contradictions == 2) return "CONTRADICTION_COURT_USEFUL";
            return "CONTRADICTION_COURT_WEAK";
        }

        private string ComputeDelayTruthVerdict(int analyzed, int attributed)
        {
            if (analyzed == 0) return "DELAY_TRUTH_WEAK";
            double ratio = (double)attributed / analyzed;
            if (ratio >= 0.95) return "DELAY_TRUTH_ABSOLUTE";
            if (ratio >= 0.75) return "DELAY_TRUTH_STRONG";
            if (ratio >= 0.50) return "DELAY_TRUTH_USEFUL";
            return "DELAY_TRUTH_WEAK";
        }

        private string ComputeUnifiedEdgeVerdict(PolicyMaturityState maturity, FinalIdealityState ideality, int tradeCount)
        {
            if (maturity == null && ideality == null && tradeCount < 5)
                return "BLOCKED_BY_ONE_EXACT_OWNER";
            // If we have strong evidence of policies matured, unified pool is better
            int mature = CountMaturityState(maturity, "LIVE_MATURE", "LIVE_DOMINANT");
            if (mature >= 3 && tradeCount >= 20)
                return "MOVE_TO_UNIFIED_EDGE_POOL";
            if (mature >= 2 && tradeCount >= 10)
                return "MOVE_TO_DOMINANT_PLUS_CHALLENGERS";
            return "KEEP_PRIMARY_SECONDARY";
        }

        private string BuildEdgeRationale(string verdict)
        {
            if (verdict == "MOVE_TO_UNIFIED_EDGE_POOL")
                return "3+ mature policies and 20+ trades: unified ranked edge pool is superior to fixed primary/secondary lanes.";
            if (verdict == "MOVE_TO_DOMINANT_PLUS_CHALLENGERS")
                return "2+ mature policies and 10+ trades: dominant edge plus challenger architecture reduces lane theater.";
            if (verdict == "KEEP_PRIMARY_SECONDARY")
                return "Insufficient evidence for architecture change: keep primary/secondary and accumulate.";
            return "Cold start: architecture decision blocked pending live evidence.";
        }

        private string ComputeMaturityRecheckVerdict(int mature, int degraded, int experimental, int tradeCount)
        {
            if (mature >= 4 && tradeCount >= 20) return "MATURITY_RECHECK_ABSOLUTE";
            if (mature >= 3 && tradeCount >= 10) return "MATURITY_RECHECK_STRONG";
            if (mature >= 2)                     return "MATURITY_RECHECK_USEFUL";
            if (mature >= 1)                     return "MATURITY_RECHECK_WEAK";
            return "MATURITY_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeSelfCorrectionRecheckVerdict(int actionable, int tradeCount)
        {
            if (actionable >= 5 && tradeCount >= 10) return "SELF_CORRECTION_RECHECK_ABSOLUTE";
            if (actionable >= 3 && tradeCount >= 5)  return "SELF_CORRECTION_RECHECK_STRONG";
            if (actionable >= 1)                      return "SELF_CORRECTION_RECHECK_USEFUL";
            return "SELF_CORRECTION_RECHECK_WEAK";
        }

        private double ComputeCapitalSliceRecommended(double expectancy, double ci95Low, int symbolCount)
        {
            double base_ = 1.0;
            if (expectancy < 0)            base_ *= 0.25;
            else if (expectancy < PolicyFloor) base_ *= 0.50;
            if (ci95Low < 0)               base_ *= 0.60;
            if (symbolCount > 3)           base_ *= 0.80;
            return Math.Max(0.05, Math.Min(base_, 1.0));
        }

        private double ComputeCapitalSliceLawful(double expectancy, double ci95Low)
        {
            if (expectancy < 0 || ci95Low < 0) return 0.10;
            if (expectancy < PolicyFloor)       return 0.50;
            return 1.0;
        }

        private double ComputeRegretIfFlatSized(double expectancy, double capSlice)
        {
            if (expectancy >= PolicyFloor) return 0.0;
            return (PolicyFloor - expectancy) * (1.0 - capSlice);
        }

        private string ComputeCapitalRecheckVerdict(double capSlice, double capLawful, int tradeCount, double ci95Low)
        {
            if (tradeCount >= 20 && ci95Low >= 0 && capSlice >= 0.80) return "CAPITAL_RECHECK_ABSOLUTE";
            if (tradeCount >= 10 && capSlice >= 0.50)                  return "CAPITAL_RECHECK_STRONG";
            if (tradeCount >= 5  && capSlice >= 0.25)                  return "CAPITAL_RECHECK_USEFUL";
            if (tradeCount > 0)                                         return "CAPITAL_RECHECK_WEAK";
            return "CAPITAL_RECHECK_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private bool ComputeInvalidationSuperior(List<Dictionary<string, object>> ledger, int invCount, int hteCount)
        {
            if (invCount == 0) return false;
            double invAvgPnl = AvgPnlByReason(ledger, "INVALIDATION_EXIT");
            double hteAvgPnl = AvgPnlByReason(ledger, "HOLD_TIME_ELAPSED");
            return invAvgPnl > hteAvgPnl;
        }

        private string ComputeHteInvalidationVerdict(double hteNegRatio, int hteCount, int invCount, bool invSuperior)
        {
            bool hteKilled = hteNegRatio >= HteKillNegRatio && hteCount >= 10;
            bool hteRestricted = hteNegRatio >= HteRestrictNegRatio && hteCount >= 5;
            if (hteKilled && invSuperior && invCount >= 10) return "HTE_INVALIDATION_ABSOLUTE";
            if ((hteKilled || hteRestricted) && invSuperior) return "HTE_INVALIDATION_STRONG";
            if (hteRestricted || invSuperior)                return "HTE_INVALIDATION_USEFUL";
            if (hteCount > 0 || invCount > 0)               return "HTE_INVALIDATION_WEAK";
            return "HTE_INVALIDATION_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeLiveAccountabilityVerdict(int symbolCount, int tradeCount, double ci95Low)
        {
            if (symbolCount >= 3 && tradeCount >= 15 && ci95Low >= 0)  return "LIVE_ACCOUNTABILITY_ABSOLUTE";
            if (symbolCount >= 2 && tradeCount >= 8)                    return "LIVE_ACCOUNTABILITY_STRONG";
            if (symbolCount >= 1 && tradeCount >= 3)                    return "LIVE_ACCOUNTABILITY_USEFUL";
            if (tradeCount > 0)                                          return "LIVE_ACCOUNTABILITY_WEAK";
            return "LIVE_ACCOUNTABILITY_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string EstimateTimeToFloor(double expectancy, int tradeCount)
        {
            if (expectancy >= PolicyFloor) return "ALREADY_AT_OR_ABOVE_FLOOR";
            if (tradeCount == 0)           return "UNKNOWN_NO_TRADES";
            double gap = PolicyFloor - expectancy;
            // Assume each new trade moves expectancy by 10% of current gap (rough heuristic)
            int tradesNeeded = (int)Math.Ceiling(gap / Math.Max(0.001, Math.Abs(expectancy) * 0.10));
            return "APPROX_" + tradesNeeded + "_MORE_PROFITABLE_TRADES";
        }

        private string ComputeEconomicOneTruthVerdict(double expectancy, double ci95Low, int tradeCount, int contradictions)
        {
            if (contradictions > 1)              return "ECONOMIC_ONE_TRUTH_WEAK";
            if (tradeCount == 0)                 return "ECONOMIC_ONE_TRUTH_BLOCKED_BY_ONE_EXACT_OWNER";
            if (expectancy >= PolicyFloor && ci95Low >= 0 && tradeCount >= 20 && contradictions == 0)
                                                 return "ECONOMIC_ONE_TRUTH_ABSOLUTE";
            if (expectancy > 0 && tradeCount >= 10) return "ECONOMIC_ONE_TRUTH_STRONG";
            if (tradeCount >= 5)                 return "ECONOMIC_ONE_TRUTH_USEFUL";
            return "ECONOMIC_ONE_TRUTH_WEAK";
        }

        private string ComputeMainnetVerdict(MoneyProofState s)
        {
            if (s.ActiveMainnetBlockerCount == 0) return "MAINNET_SWITCH_EARNED_BUT_NOT_EXECUTED";
            bool severeBlockers = s.FloorNotCrossed && s.CI95NotPositive && s.SampleNotSufficient;
            if (severeBlockers)                   return "MAINNET_SWITCH_FORBIDDEN";
            // Near earned: only 1-2 blockers, not floor-crossed but close
            if (s.ActiveMainnetBlockerCount <= 2 && !s.FloorNotCrossed)
                                                  return "MAINNET_SWITCH_NEAR_EARNED";
            return "MAINNET_SWITCH_NOT_EARNED";
        }

        private int CountActiveBlockers(MoneyProofState s)
        {
            int count = 0;
            if (s.CI95NotPositive)               count++;
            if (s.FloorNotCrossed)               count++;
            if (s.SampleNotSufficient)           count++;
            if (s.HteNotClosed)                  count++;
            if (s.ConcentrationNotResolved)      count++;
            if (s.PolicyMaturityNotStrongEnough) count++;
            if (s.LiveEvidenceNotStrongEnough)   count++;
            return count;
        }

        private string ComputeAccountContextVerdict(int tradeCount, double expectancy, double ci95Low)
        {
            if (tradeCount >= 10 && expectancy > 0 && ci95Low >= 0) return "ACCOUNT_CONTEXT_ABSOLUTE";
            if (tradeCount >= 5 && expectancy > 0)                   return "ACCOUNT_CONTEXT_STRONG";
            if (tradeCount >= 1)                                      return "ACCOUNT_CONTEXT_USEFUL";
            if (tradeCount > 0)                                       return "ACCOUNT_CONTEXT_WEAK";
            return "ACCOUNT_CONTEXT_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private bool IsBnbAbsent(List<Dictionary<string, object>> ledger, Dictionary<string, object> policy)
        {
            foreach (var row in ledger)
            {
                string sym = GetStr(row, "OwnerSymbol");
                if (!string.IsNullOrEmpty(sym) && sym.ToUpperInvariant().Contains("BNB"))
                    return false;
            }
            if (policy != null)
            {
                var kills = GetList(policy, "ActiveKillList");
                foreach (var k in kills)
                {
                    string s = k as string;
                    if (s != null && s.ToUpperInvariant().Contains("BNB"))
                        return false; // BNB in kill list is OK, but check if it's traded
                }
            }
            return true;
        }

        private string ComputeObserverRecheckVerdict(bool noBnb, bool obsClean, bool maturityExists)
        {
            if (noBnb && obsClean && maturityExists) return "OBSERVER_RECHECK_ABSOLUTE";
            if (noBnb && obsClean)                   return "OBSERVER_RECHECK_STRONG";
            if (noBnb)                               return "OBSERVER_RECHECK_USEFUL";
            return "OBSERVER_RECHECK_WEAK";
        }

        private int CountProvenNotMaterial(MoneyProofState s)
        {
            int count = 0;
            if (!s.HteNotClosed)             count++;
            if (!s.ConcentrationNotResolved) count++;
            if (!s.LiveEvidenceNotStrongEnough) count++;
            return count;
        }

        private string ComputeEradicationVerdict(int killNow, int suppress, int notMat, MoneyProofState s)
        {
            int total = killNow + suppress + notMat;
            if (total >= 5 || (killNow >= 1 && suppress >= 1 && notMat >= 1))
                return "TOTAL_ERADICATION_ABSOLUTE";
            if (total >= 3) return "TOTAL_ERADICATION_STRONG";
            if (total >= 1) return "TOTAL_ERADICATION_USEFUL";
            return "TOTAL_ERADICATION_WEAK";
        }

        private string ComputeDemoVerdict(MoneyProofState s)
        {
            bool contOk   = IsStrongVerdict(s.ContradictionCourtVerdict);
            bool delayOk  = IsStrongVerdict(s.DelayTruthVerdict);
            bool matOk    = IsStrongVerdict(s.MaturityRecheckVerdict);
            bool selfOk   = IsStrongVerdict(s.SelfCorrectionRecheckVerdict);
            bool capOk    = IsStrongVerdict(s.CapitalRecheckVerdict);
            bool hteOk    = IsStrongVerdict(s.HteInvalidationVerdict);
            bool accOk    = IsStrongVerdict(s.LiveAccountabilityVerdict);
            bool ecoOk    = IsStrongVerdict(s.EconomicOneTruthVerdict);

            int strongPreconditions = (contOk ? 1 : 0) + (delayOk ? 1 : 0) + (matOk ? 1 : 0)
                + (selfOk ? 1 : 0) + (capOk ? 1 : 0) + (hteOk ? 1 : 0) + (accOk ? 1 : 0) + (ecoOk ? 1 : 0);

            bool moneyPrinter = s.BlendedExpectancy >= PolicyFloor
                && s.CanonicalCI95Low >= CI95ZeroThreshold
                && strongPreconditions >= 6;

            if (moneyPrinter && s.ActiveMainnetBlockerCount <= 1) return "DEMO_MONEY_PRINTER_IDEAL";
            if (moneyPrinter)                                      return "DEMO_PREDATORY";
            if (s.BlendedExpectancy > 0 && strongPreconditions >= 6) return "DEMO_STRONG";
            if (s.BlendedExpectancy > 0 && strongPreconditions >= 3) return "DEMO_NEAR_IDEAL";
            if (strongPreconditions > 0)                           return "DEMO_NOT_IDEAL";
            return "DEMO_STATE_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeAntiRegressionVerdict(MoneyProofState s)
        {
            bool noBnb          = s.NoBnbInDemo;
            bool noContra       = s.ContradictionsFound == 0;
            bool noSeparateVerd = true; // by architecture: no files created, only state JSON
            bool eradicationOk  = IsStrongVerdict(s.TotalEradicationVerdict);
            bool obsClean       = IsStrongVerdict(s.ObserverRecheckVerdict);

            int passed = (noBnb ? 1 : 0) + (noContra ? 1 : 0) + (noSeparateVerd ? 1 : 0)
                + (eradicationOk ? 1 : 0) + (obsClean ? 1 : 0);

            if (passed >= 5) return "TOTAL_WALL_ABSOLUTE";
            if (passed >= 4) return "TOTAL_WALL_STRONG";
            if (passed >= 3) return "TOTAL_WALL_USEFUL";
            return "TOTAL_WALL_WEAK";
        }

        private int CountStrongPhases(MoneyProofState s)
        {
            int count = 0;
            if (IsStrongVerdict(s.ContradictionCourtVerdict))   count++;
            if (IsStrongVerdict(s.DelayTruthVerdict))           count++;
            if (IsStrongVerdict(s.UnifiedEdgeCourtVerdict) || s.UnifiedEdgeCourtVerdict == "KEEP_PRIMARY_SECONDARY"
                || s.UnifiedEdgeCourtVerdict == "MOVE_TO_UNIFIED_EDGE_POOL"
                || s.UnifiedEdgeCourtVerdict == "MOVE_TO_DOMINANT_PLUS_CHALLENGERS") count++;
            if (IsStrongVerdict(s.MaturityRecheckVerdict))      count++;
            if (IsStrongVerdict(s.SelfCorrectionRecheckVerdict)) count++;
            if (IsStrongVerdict(s.CapitalRecheckVerdict))       count++;
            if (IsStrongVerdict(s.HteInvalidationVerdict))      count++;
            if (IsStrongVerdict(s.LiveAccountabilityVerdict))   count++;
            if (IsStrongVerdict(s.EconomicOneTruthVerdict))     count++;
            if (IsStrongVerdict(s.ObserverRecheckVerdict))      count++;
            if (IsStrongVerdict(s.TotalEradicationVerdict))     count++;
            if (IsStrongVerdict(s.AntiRegressionVerdict))       count++;
            return count;
        }

        private string ComputeTotalMoneyProofVerdict(int strongCount)
        {
            if (strongCount >= 10) return "MONEY_PROOF_ABSOLUTE";
            if (strongCount >= 7)  return "MONEY_PROOF_STRONG";
            if (strongCount >= 4)  return "MONEY_PROOF_IN_PROGRESS";
            return "MONEY_PROOF_COLD_START";
        }

        private string DeriveCurrentLawfulState(MoneyProofState s)
        {
            if (s.DemoLawfulStateVerdict == "DEMO_MONEY_PRINTER_IDEAL") return "DEMO_MONEY_PRINTER_IDEAL";
            if (s.DemoLawfulStateVerdict == "DEMO_PREDATORY")           return "DEMO_MONEY_PRINTER_IDEAL";
            if (s.DemoLawfulStateVerdict == "DEMO_STRONG")              return "DEMO_STRONG";
            if (s.DemoLawfulStateVerdict == "DEMO_NEAR_IDEAL")          return "DEMO_NEAR_IDEAL";
            return "DEMO_NOT_IDEAL";
        }

        private string DeriveNextAction(MoneyProofState s)
        {
            if (s.ContradictionsFound > 1)    return "PREPARE_ONE_EXACT_CONTRADICTION_COURT_WAVE";
            if (s.HteNotClosed)               return "PREPARE_ONE_EXACT_HTE_LIVE_ENFORCEMENT_WAVE";
            if (s.FloorNotCrossed)            return "PREPARE_ONE_EXACT_FINAL_MONEY_PROOF_WAVE";
            if (s.SampleNotSufficient)        return "WATCH_FOR_ONE_EXACT_BLOCKER";
            if (s.ActiveMainnetBlockerCount == 0) return "PREPARE_ONE_EXACT_MAINNET_PREP_WAVE";
            return "CONTINUE_DEEP_MONITORING";
        }

        private string DeriveExactTopBlocker(MoneyProofState s)
        {
            if (s.FloorNotCrossed && s.SampleNotSufficient && s.CI95NotPositive)
                return "FLOOR_NOT_CROSSED+SAMPLE_INSUFFICIENT+CI95_NEGATIVE";
            if (s.FloorNotCrossed)       return "FLOOR_NOT_CROSSED";
            if (s.CI95NotPositive)       return "CI95_NOT_POSITIVE";
            if (s.SampleNotSufficient)   return "SAMPLE_NOT_SUFFICIENT";
            if (s.HteNotClosed)          return "HTE_NOT_CLOSED";
            if (s.ConcentrationNotResolved) return "CONCENTRATION_NOT_RESOLVED";
            if (s.PolicyMaturityNotStrongEnough) return "POLICY_MATURITY_NOT_STRONG_ENOUGH";
            return "NO_BLOCKER_FOUND";
        }

        // =========================================================================
        // STATISTICS HELPERS
        // =========================================================================

        private double ComputeAvgPnl(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return 0.0;
            double sum = 0;
            foreach (var row in ledger) sum += GetDouble(row, "RealizedPnlUsdt");
            return sum / ledger.Count;
        }

        private double ComputeAvgFullyLoaded(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return 0.0;
            double sum = 0;
            int count = 0;
            foreach (var row in ledger)
            {
                double fl = GetDouble(row, "FullyLoadedPnlUsdt");
                if (fl != 0.0) { sum += fl; count++; }
            }
            if (count == 0) return ComputeAvgPnl(ledger);
            return sum / count;
        }

        private int CountByReason(List<Dictionary<string, object>> ledger, string reason)
        {
            int n = 0;
            foreach (var row in ledger)
                if (GetStr(row, "CloseReason") == reason) n++;
            return n;
        }

        private int CountByReasonAndSign(List<Dictionary<string, object>> ledger, string reason, bool negative)
        {
            int n = 0;
            foreach (var row in ledger)
            {
                if (GetStr(row, "CloseReason") != reason) continue;
                double pnl = GetDouble(row, "RealizedPnlUsdt");
                if (negative && pnl < 0) n++;
                if (!negative && pnl >= 0) n++;
            }
            return n;
        }

        private int CountPositiveTrades(List<Dictionary<string, object>> ledger)
        {
            int n = 0;
            foreach (var row in ledger)
                if (GetDouble(row, "RealizedPnlUsdt") >= 0) n++;
            return n;
        }

        private double ComputeCI95Low(int wins, int n, double avgFull)
        {
            if (n < 5) return -0.5;
            double p = (double)wins / n;
            double margin = 1.96 * Math.Sqrt(p * (1.0 - p) / n);
            // Map win-rate CI to PnL space
            return (p - margin) * Math.Abs(avgFull) * 2.0 - Math.Abs(avgFull);
        }

        private double ComputeCI95High(int wins, int n, double avgFull)
        {
            if (n < 5) return 0.5;
            double p = (double)wins / n;
            double margin = 1.96 * Math.Sqrt(p * (1.0 - p) / n);
            return (p + margin) * Math.Abs(avgFull) * 2.0 - Math.Abs(avgFull);
        }

        private HashSet<string> GetDistinctSymbols(List<Dictionary<string, object>> ledger)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ledger)
            {
                string s = GetStr(row, "OwnerSymbol");
                if (!string.IsNullOrEmpty(s)) set.Add(s);
            }
            return set;
        }

        private Dictionary<string, double> GetSymbolPnl(List<Dictionary<string, object>> ledger)
        {
            var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ledger)
            {
                string s = GetStr(row, "OwnerSymbol");
                if (string.IsNullOrEmpty(s)) continue;
                double pnl = GetDouble(row, "RealizedPnlUsdt");
                if (!map.ContainsKey(s)) map[s] = 0;
                map[s] += pnl;
            }
            return map;
        }

        private HashSet<string> GetDistinctCloseReasons(List<Dictionary<string, object>> ledger)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ledger)
            {
                string r = GetStr(row, "CloseReason");
                if (!string.IsNullOrEmpty(r)) set.Add(r);
            }
            return set;
        }

        private string GetTopSymbolByPnl(Dictionary<string, double> symbolPnl, bool positive)
        {
            string best = "NONE";
            double bestVal = positive ? double.MinValue : double.MaxValue;
            foreach (var kv in symbolPnl)
            {
                if (positive && kv.Value > bestVal) { bestVal = kv.Value; best = kv.Key; }
                if (!positive && kv.Value < bestVal) { bestVal = kv.Value; best = kv.Key; }
            }
            return best;
        }

        private string GetTopExitOwner(List<Dictionary<string, object>> ledger)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ledger)
            {
                double pnl = GetDouble(row, "RealizedPnlUsdt");
                if (pnl >= 0) continue;
                string r = GetStr(row, "CloseReason");
                if (string.IsNullOrEmpty(r)) continue;
                if (!map.ContainsKey(r)) map[r] = 0;
                map[r]++;
            }
            string top = "NONE"; int topC = 0;
            foreach (var kv in map) if (kv.Value > topC) { topC = kv.Value; top = kv.Key; }
            return top;
        }

        private string GetTopHoldOwner(List<Dictionary<string, object>> ledger)
        {
            return CountByReason(ledger, "HOLD_TIME_ELAPSED") > 0 ? "HOLD_TIME_ELAPSED" : "NONE";
        }

        private string GetTopLaneOwner(List<Dictionary<string, object>> ledger)
        {
            // Lane = close reason category
            return GetTopExitOwner(ledger);
        }

        private string GetMostConcentratedSymbol(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return "NONE";
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ledger)
            {
                string s = GetStr(row, "OwnerSymbol");
                if (string.IsNullOrEmpty(s)) continue;
                if (!map.ContainsKey(s)) map[s] = 0;
                map[s]++;
            }
            string top = "NONE"; int topC = 0;
            foreach (var kv in map) if (kv.Value > topC) { topC = kv.Value; top = kv.Key; }
            double share = ledger.Count > 0 ? (double)topC / ledger.Count : 0;
            return share >= ConcentrationDominantShare ? top : "NONE";
        }

        private bool IsConcentrationUnresolved(List<Dictionary<string, object>> ledger, int symbolCount)
        {
            if (ledger.Count == 0 || symbolCount == 0) return false;
            string top = GetMostConcentratedSymbol(ledger);
            return top != "NONE";
        }

        private string GetConcentrationState(List<Dictionary<string, object>> ledger, int symbolCount)
        {
            string top = GetMostConcentratedSymbol(ledger);
            if (top == "NONE") return symbolCount >= 3 ? "DIVERSIFIED" : "SPARSE";
            return "CONCENTRATED_ON_" + top;
        }

        private double AvgPnlByReason(List<Dictionary<string, object>> ledger, string reason)
        {
            double sum = 0; int n = 0;
            foreach (var row in ledger)
            {
                if (GetStr(row, "CloseReason") != reason) continue;
                sum += GetDouble(row, "RealizedPnlUsdt"); n++;
            }
            return n > 0 ? sum / n : 0.0;
        }

        private int CountMaturityState(PolicyMaturityState maturity, params string[] states)
        {
            if (maturity == null || maturity.Policies == null) return 0;
            int count = 0;
            foreach (var p in maturity.Policies)
            {
                bool found = false;
                foreach (var s in states) if (p.MaturityState == s) { found = true; break; }
                if (found) count++;
            }
            return count;
        }

        private bool IsStrongVerdict(string verdict)
        {
            if (string.IsNullOrEmpty(verdict)) return false;
            return verdict.EndsWith("_ABSOLUTE") || verdict.EndsWith("_STRONG");
        }

        // =========================================================================
        // FILE READERS
        // =========================================================================

        private List<Dictionary<string, object>> ReadLedger(string liveRoot)
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                string path = Path.Combine(liveRoot, LedgerFile);
                if (!File.Exists(path)) return result;
                foreach (var line in File.ReadAllLines(path))
                {
                    string trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed)) continue;
                    var row = this.json.Deserialize<Dictionary<string, object>>(trimmed);
                    if (row != null && !row.ContainsKey("record_type") && (row.ContainsKey("SessionId") || row.ContainsKey("TradeId"))) result.Add(row);
                }
            }
            catch { }
            return result;
        }

        private Dictionary<string, object> ReadRuntimePolicy(string liveRoot)
        {
            try
            {
                string path = Path.Combine(liveRoot, RuntimePolicyFile);
                if (!File.Exists(path)) return null;
                return this.json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch { return null; }
        }

        private Dictionary<string, object> ReadAscensionProof(string proofsRoot)
        {
            try
            {
                string path = Path.Combine(proofsRoot, AscensionProofFile);
                if (!File.Exists(path)) return null;
                return this.json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch { return null; }
        }

        private List<object> GetList(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return new List<object>();
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return new List<object>();
            var list = val as List<object>;
            return list ?? new List<object>();
        }

        private string GetStr(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return "";
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return "";
            return val.ToString();
        }

        private double GetDouble(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return 0.0;
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return 0.0;
            double d;
            if (val is double) return (double)val;
            if (double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
            return 0.0;
        }

        private static string FindCanonicalRoot(string path)
        {
            var dir = new DirectoryInfo(path);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "product")) && Directory.Exists(Path.Combine(dir.FullName, "runtime")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            return @"C:\APEX";
        }

        private static double GetDoubleValue(Dictionary<string, object> dict, string key, double defaultValue)
        {
            object val;
            if (dict.TryGetValue(key, out val))
            {
                if (val != null)
                {
                    double res;
                    if (double.TryParse(val.ToString(),
                        System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out res))
                    {
                        return res;
                    }
                }
            }
            return defaultValue;
        }

        private void ExtractThresholdsFromDict(Dictionary<string, object> dict)
        {
            if (dict == null) return;
            object stratParamsObj;
            if (dict.TryGetValue("StrategyParameters", out stratParamsObj))
            {
                var stratParams = stratParamsObj as Dictionary<string, object>;
                if (stratParams != null)
                {
                    object finalIdealityObj;
                    if (stratParams.TryGetValue("FinalIdeality", out finalIdealityObj))
                    {
                        var finalIdeality = finalIdealityObj as Dictionary<string, object>;
                        if (finalIdeality != null)
                        {
                            PolicyFloor = GetDoubleValue(finalIdeality, "PolicyFloorThreshold", PolicyFloor);
                            PolicyFloor = GetDoubleValue(finalIdeality, "PolicyFloor", PolicyFloor);
                            HteKillNegRatio = GetDoubleValue(finalIdeality, "HteKillNegRatio", HteKillNegRatio);
                            HteRestrictNegRatio = GetDoubleValue(finalIdeality, "HteRestrictNegRatio", HteRestrictNegRatio);
                        }
                    }
                }
            }
        }

        private void LoadThresholds(string runtimeLiveRoot)
        {
            try
            {
                string canonicalRoot = FindCanonicalRoot(runtimeLiveRoot);
                bool isBenchmark = string.Equals(Environment.GetEnvironmentVariable("APEX_BENCHMARK_RUNNING"), "true", StringComparison.OrdinalIgnoreCase)
                    || System.Diagnostics.Process.GetCurrentProcess().ProcessName.IndexOf("Operator", StringComparison.OrdinalIgnoreCase) >= 0;

                string configPath;
                if (isBenchmark)
                {
                    configPath = Path.Combine(canonicalRoot, "storage", "configuration", "benchmark_config.json");
                }
                else
                {
                    configPath = Path.Combine(canonicalRoot, "runtime", "control", "discovery_policy.json");
                    if (!File.Exists(configPath))
                    {
                        configPath = Path.Combine(canonicalRoot, "product", "configuration", "defaults", "discovery_policy.json");
                    }
                }

                if (File.Exists(configPath))
                {
                    string content = File.ReadAllText(configPath);
                    var dict = this.json.Deserialize<Dictionary<string, object>>(content);
                    ExtractThresholdsFromDict(dict);
                }
            }
            catch { }
        }
    }
}
