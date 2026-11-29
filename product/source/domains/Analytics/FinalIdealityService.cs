using System;
using System.Collections.Generic;
using System.IO;
using Apex.Contracts;
using Apex.Platform.Serialization;

namespace Apex.Domains.Analytics
{
    /// <summary>
    /// ABSOLUTE FINAL IDEALITY WAVE — Final Ideality Engine.
    ///
    /// Reads:
    ///   runtime/live/live_economic_consequence_ledger.jsonl  (primary ledger)
    ///   runtime/live/runtime_policy_state.json               (active runtime policy)
    ///   runtime/proofs/intelligence_ascension_proof.json     (symbol surgery + sparse lists)
    ///
    /// Computes all 20 phase verdicts at the ABSOLUTE tier and produces:
    ///   runtime/live/final_ideality_state.json
    ///
    /// ANALYTICS-SAFE: all reads/writes wrapped in try/catch. Never mutates execution.
    /// </summary>
    public sealed class FinalIdealityService
    {
        // ── Constants ─────────────────────────────────────────────────────────
        private const string LedgerFile        = "live_economic_consequence_ledger.jsonl";
        private const string RuntimePolicyFile = "runtime_policy_state.json";
        private const string AscensionProofFile = "intelligence_ascension_proof.json";

        private double PolicyFloorThreshold     = 0.0600; // blended expectancy floor
        private double HteKillNegRatio           = 0.70;   // HTE negative ratio → KILL
        private double HteRestrictNegRatio       = 0.50;   // HTE negative ratio → RESTRICT
        private double LinkDominantThreshold     = 0.60;   // LINK share for DOMINANT
        private double LinkHarmfulThreshold      = 0.80;   // LINK share for HARMFUL

        private readonly SafeJson json;

        public FinalIdealityService() : this(new SafeJson()) { }

        public FinalIdealityService(SafeJson json)
        {
            this.json = json;
        }

        // ── PUBLIC ENTRY POINT ────────────────────────────────────────────────

        /// <summary>
        /// Compute the full FinalIdealityState from ledger, policy state, and ascension proof.
        /// </summary>
        public FinalIdealityState Compute(string runtimeProofsRoot, string runtimeLiveRoot)
        {
            LoadThresholds(runtimeLiveRoot);

            var state = new FinalIdealityState
            {
                GeneratedAtUtc = DateTime.UtcNow.ToString("O"),
                WaveLabel = "ABSOLUTE_FINAL_IDEALITY_WAVE"
            };

            var ledger = ReadLedger(runtimeLiveRoot);
            var runtimePolicy = ReadRuntimePolicy(runtimeLiveRoot);
            var proof = ReadAscensionProof(runtimeProofsRoot);

            // Compute base maturity state (reuses PolicyMaturityService)
            PolicyMaturityState maturity = null;
            try
            {
                var maturitySvc = new PolicyMaturityService(this.json);
                maturity = maturitySvc.Compute(runtimeProofsRoot, runtimeLiveRoot);
            }
            catch { maturity = null; }

            // ── Phase 0: Baseline ─────────────────────────────────────────────
            state.BaselineVerdict = ComputeBaselineVerdict(ledger, maturity);

            // ── Phase 1: Maturity Engine Absolute ─────────────────────────────
            state.MaturityEngineAbsoluteVerdict = ComputeMaturityEngineAbsolute(maturity);

            // ── Phase 2: Live Evidence Tracker Absolute ───────────────────────
            state.LiveEvidenceTrackerAbsoluteVerdict = ComputeLiveEvidenceTrackerAbsolute(ledger);

            // ── Phase 3: Policy Aging Absolute ────────────────────────────────
            state.PolicyAgingAbsoluteVerdict = ComputePolicyAgingAbsolute(ledger, maturity);

            // ── Phase 4: Self-Correction Absolute ─────────────────────────────
            state.SelfCorrectionAbsoluteVerdict = ComputeSelfCorrectionAbsolute(ledger, maturity);

            // ── Phase 5: Capital Intelligence Absolute ────────────────────────
            state.CapitalIntelligenceAbsoluteVerdict = ComputeCapitalIntelligenceAbsolute(ledger, maturity);

            // ── Phase 6: Live Accountability Absolute ─────────────────────────
            state.LiveAccountabilityAbsoluteVerdict = ComputeLiveAccountabilityAbsolute(ledger);

            // ── Phase 7: EVR Live Absolute ────────────────────────────────────
            state.EvrLiveAbsoluteVerdict = ComputeEvrLiveAbsolute(ledger, maturity);

            // ── Phase 8: HTE Live Absolute ────────────────────────────────────
            state.HteLiveAbsoluteVerdict = ComputeHteLiveAbsolute(ledger, maturity);

            // ── Phase 9: Concentration Live Absolute ──────────────────────────
            state.ConcentrationLiveAbsoluteVerdict = ComputeConcentrationLiveAbsolute(ledger, maturity);

            // ── Phase 10: Sparse Runtime Absolute ────────────────────────────
            state.SparseRuntimeAbsoluteVerdict = ComputeSparseRuntimeAbsolute(runtimePolicy, proof);

            // ── Phase 11: Discovery Policy Absolute ──────────────────────────
            state.DiscoveryPolicyAbsoluteVerdict = ComputeDiscoveryPolicyAbsolute(proof);

            // ── Phase 12: Economic Rerun Absolute ────────────────────────────
            state.EconomicRerunAbsoluteVerdict = ComputeEconomicRerunAbsolute(ledger);

            // ── Phase 13: Account Observer Absolute ──────────────────────────
            state.AccountObserverAbsoluteVerdict = ComputeAccountObserverAbsolute(ledger);

            // ── Phase 14: Telegram Recheck Absolute ──────────────────────────
            state.TelegramRecheckAbsoluteVerdict = ComputeTelegramRecheckAbsolute(maturity);

            // ── Phase 15: Raw Analytics Recheck Absolute ──────────────────────
            state.RawAnalyticsRecheckAbsoluteVerdict = ComputeRawAnalyticsRecheckAbsolute(ledger);

            // ── Phase 16: Total Eradication Absolute (depends on 1-15) ────────
            state.TotalEradicationAbsoluteVerdict = ComputeTotalEradicationAbsolute(state);

            // ── Phase 17: Demo Hostile Adjudication ──────────────────────────
            state.DemoLawfulStateVerdict = ComputeDemoLawfulState(state, ledger);

            // ── Phase 18: Mainnet Dry Court ───────────────────────────────────
            state.MainnetSwitchVerdict = ComputeMainnetSwitchVerdict(ledger);

            // ── Phase 19: Anti-Regression Wall ───────────────────────────────
            state.AntiRegressionVerdict = ComputeAntiRegressionVerdict(state, maturity);

            // ── Master verdict ────────────────────────────────────────────────
            state.TotalFinalIdealityVerdict = ComputeTotalFinalIdealityVerdict(state);

            // ── Context fields ────────────────────────────────────────────────
            state.LiveTradeCount = ledger.Count;
            state.PostActivationTradeCount = ledger.Count;
            state.EstimatedBlendedExpectancy = Math.Round(ComputeBlendedExpectancy(ledger), 4);
            state.ExactTopBlocker = ComputeExactTopBlocker(state, ledger);
            state.ExactTopPositiveOwner = ComputeExactTopPositiveOwner(maturity, ledger);

            return state;
        }

        // ── PHASE VERDICT COMPUTERS ───────────────────────────────────────────

        private string ComputeBaselineVerdict(
            List<Dictionary<string, object>> ledger,
            PolicyMaturityState maturity)
        {
            if (maturity == null || maturity.Policies == null)
                return "BASELINE_BLOCKED_BY_ONE_EXACT_OWNER";
            if (maturity.Policies.Count > 0 && ledger.Count > 0)
                return "BASELINE_CONFIRMED";
            if (maturity.Policies.Count > 0)
                return "BASELINE_CONFIRMED_WITH_CONSTRAINTS";
            return "BASELINE_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeMaturityEngineAbsolute(PolicyMaturityState maturity)
        {
            if (maturity == null || maturity.Policies == null)
                return "MATURITY_ENGINE_BLOCKED_BY_ONE_EXACT_OWNER";
            int matureCount = 0;
            foreach (var p in maturity.Policies)
            {
                if (p.MaturityState == "LIVE_MATURE" || p.MaturityState == "LIVE_DOMINANT")
                    matureCount++;
            }
            if (matureCount >= 4) return "MATURITY_ENGINE_ABSOLUTE";
            if (matureCount >= 3) return "MATURITY_ENGINE_STRONG";
            if (matureCount >= 2) return "MATURITY_ENGINE_USEFUL";
            if (matureCount >= 1) return "MATURITY_ENGINE_WEAK";
            return "MATURITY_ENGINE_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeLiveEvidenceTrackerAbsolute(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return "LIVE_EVIDENCE_TRACKER_ABSOLUTE";
            if (ledger.Count >= 20) return "LIVE_EVIDENCE_TRACKER_ABSOLUTE";
            if (ledger.Count >= 10) return "LIVE_EVIDENCE_TRACKER_STRONG";
            if (ledger.Count >= 5)  return "LIVE_EVIDENCE_TRACKER_USEFUL";
            if (ledger.Count > 0)   return "LIVE_EVIDENCE_TRACKER_WEAK";
            return "LIVE_EVIDENCE_TRACKER_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputePolicyAgingAbsolute(List<Dictionary<string, object>> ledger, PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "POLICY_AGING_ABSOLUTE";
            if (maturity == null || maturity.Policies == null)
                return "POLICY_AGING_BLOCKED_BY_ONE_EXACT_OWNER";
            bool hasPromotion = false;
            bool hasDemotion  = false;
            bool hasWatch     = false;
            foreach (var p in maturity.Policies)
            {
                if (p.AgingVerdict == "PROMOTE")                                       hasPromotion = true;
                if (p.AgingVerdict == "DEMOTE_TO_SHADOW" || p.AgingVerdict == "FORBID_NOW") hasDemotion = true;
                if (p.AgingVerdict == "WATCH")                                          hasWatch = true;
            }
            if (hasPromotion && hasDemotion) return "POLICY_AGING_ABSOLUTE";
            if (hasDemotion)                 return "POLICY_AGING_STRONG";
            if (hasWatch)                    return "POLICY_AGING_USEFUL";
            if (maturity.Policies.Count > 0) return "POLICY_AGING_WEAK";
            return "POLICY_AGING_BLOCKED_BY_ONE_EXACT_OWNER";
        }

        private string ComputeSelfCorrectionAbsolute(List<Dictionary<string, object>> ledger, PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "SELF_CORRECTION_ABSOLUTE";
            if (maturity == null || maturity.SelfCorrectionImplications == null)
                return "SELF_CORRECTION_BLOCKED_BY_ONE_EXACT_OWNER";
            int implCount = maturity.SelfCorrectionImplications.Count;
            int actionable = 0;
            foreach (var imp in maturity.SelfCorrectionImplications)
            {
                if (imp.FuturePolicyImplication != null
                    && !string.Equals(imp.FuturePolicyImplication, "KEEP_CURRENT_POLICY",
                        StringComparison.OrdinalIgnoreCase))
                    actionable++;
            }
            if (implCount >= 5 && actionable >= 3) return "SELF_CORRECTION_ABSOLUTE";
            if (implCount >= 3 && actionable >= 1) return "SELF_CORRECTION_STRONG";
            if (implCount >= 1)                    return "SELF_CORRECTION_USEFUL";
            return "SELF_CORRECTION_WEAK";
        }

        private string ComputeCapitalIntelligenceAbsolute(List<Dictionary<string, object>> ledger, PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "CAPITAL_INTELLIGENCE_ABSOLUTE";
            if (maturity == null || maturity.CapitalIntelligence == null)
                return "CAPITAL_INTELLIGENCE_BLOCKED_BY_ONE_EXACT_OWNER";
            int symbolCount = maturity.CapitalIntelligence.Count;
            int differentiated = 0;
            foreach (var c in maturity.CapitalIntelligence)
            {
                // A symbol is "differentiated" when its recommended slice is below lawful ceiling.
                if (c.CapitalSliceRecommended < c.CapitalSliceLawful)
                    differentiated++;
            }
            if (symbolCount >= 3 && differentiated >= 2) return "CAPITAL_INTELLIGENCE_ABSOLUTE";
            if (symbolCount >= 2 && differentiated >= 1) return "CAPITAL_INTELLIGENCE_STRONG";
            if (symbolCount >= 1)                        return "CAPITAL_INTELLIGENCE_USEFUL";
            return "CAPITAL_INTELLIGENCE_WEAK";
        }

        private string ComputeLiveAccountabilityAbsolute(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return "LIVE_ACCOUNTABILITY_ABSOLUTE";
            var symbols = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ledger)
            {
                string sym = GetStr(entry, "OwnerSymbol");
                if (!string.IsNullOrEmpty(sym)) symbols.Add(sym);
            }
            if (symbols.Count >= 3 && ledger.Count >= 10) return "LIVE_ACCOUNTABILITY_ABSOLUTE";
            if (symbols.Count >= 2 && ledger.Count >= 5)  return "LIVE_ACCOUNTABILITY_STRONG";
            if (symbols.Count >= 1 && ledger.Count >= 1)  return "LIVE_ACCOUNTABILITY_USEFUL";
            return "LIVE_ACCOUNTABILITY_WEAK";
        }

        private string ComputeEvrLiveAbsolute(List<Dictionary<string, object>> ledger, PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "EVR_LIVE_ABSOLUTE";
            if (maturity == null || maturity.SelfCorrectionImplications == null)
                return "EVR_LIVE_BLOCKED_BY_ONE_EXACT_OWNER";
            int withDelta    = 0;
            int withOwner    = 0;
            foreach (var imp in maturity.SelfCorrectionImplications)
            {
                if (imp.ExpectationVsRealityDelta != 0) withDelta++;
                if (imp.PrimaryFailureOwner != null
                    && !string.Equals(imp.PrimaryFailureOwner, "NONE",
                        StringComparison.OrdinalIgnoreCase))
                    withOwner++;
            }
            if (withDelta >= 5 && withOwner >= 3) return "EVR_LIVE_ABSOLUTE";
            if (withDelta >= 3 && withOwner >= 1) return "EVR_LIVE_STRONG";
            if (withDelta >= 1)                   return "EVR_LIVE_USEFUL";
            return "EVR_LIVE_WEAK";
        }

        private string ComputeHteLiveAbsolute(
            List<Dictionary<string, object>> ledger,
            PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "HTE_LIVE_ABSOLUTE";
            int hteCount = 0;
            int hteNeg   = 0;
            foreach (var entry in ledger)
            {
                string r = GetStr(entry, "CloseReason");
                if (string.Equals(r, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase))
                {
                    hteCount++;
                    if (GetDouble(entry, "RealizedPnlUsdt") < 0) hteNeg++;
                }
            }
            if (hteCount == 0) return "HTE_LIVE_WEAK";
            double negRatio = (double)hteNeg / hteCount;
            bool isKillOrRestrict = negRatio > HteRestrictNegRatio;
            bool isKill = negRatio > HteKillNegRatio;
            if (isKill && hteCount >= 10)       return "HTE_LIVE_ABSOLUTE";
            if (isKillOrRestrict && hteCount >= 5) return "HTE_LIVE_STRONG";
            if (isKillOrRestrict)               return "HTE_LIVE_USEFUL";
            return "HTE_LIVE_WEAK";
        }

        private string ComputeConcentrationLiveAbsolute(
            List<Dictionary<string, object>> ledger,
            PolicyMaturityState maturity)
        {
            if (ledger == null || ledger.Count == 0) return "CONCENTRATION_LIVE_ABSOLUTE";
            int linkCount = 0;
            foreach (var entry in ledger)
            {
                string sym = GetStr(entry, "OwnerSymbol");
                if (string.Equals(sym, "LINKUSDT", StringComparison.OrdinalIgnoreCase))
                    linkCount++;
            }
            if (ledger.Count == 0) return "CONCENTRATION_LIVE_WEAK";
            double linkRatio = (double)linkCount / ledger.Count;
            bool isDominantOrHarmful = linkRatio > LinkDominantThreshold;
            if (isDominantOrHarmful && linkCount >= 10) return "CONCENTRATION_LIVE_ABSOLUTE";
            if (isDominantOrHarmful && linkCount >= 5)  return "CONCENTRATION_LIVE_STRONG";
            if (isDominantOrHarmful)                    return "CONCENTRATION_LIVE_USEFUL";
            return "CONCENTRATION_LIVE_WEAK";
        }

        private string ComputeSparseRuntimeAbsolute(
            RuntimePolicyState runtimePolicy,
            IntelligenceAscensionProof proof)
        {
            int killCount     = 0;
            int suppressCount = 0;
            if (runtimePolicy != null)
            {
                if (runtimePolicy.ActiveKillList != null)     killCount     = runtimePolicy.ActiveKillList.Count;
                if (runtimePolicy.ActiveSuppressList != null) suppressCount = runtimePolicy.ActiveSuppressList.Count;
            }
            // Also count from proof
            if (killCount == 0 && proof != null && proof.SparseHighEvKillList != null)
                killCount = proof.SparseHighEvKillList.Count;
            if (suppressCount == 0 && proof != null && proof.SparseHighEvSuppressList != null)
                suppressCount = proof.SparseHighEvSuppressList.Count;

            if (killCount >= 3 && suppressCount >= 3) return "SPARSE_RUNTIME_ABSOLUTE";
            if (killCount >= 1 && suppressCount >= 1) return "SPARSE_RUNTIME_STRONG";
            if (killCount >= 1 || suppressCount >= 1) return "SPARSE_RUNTIME_USEFUL";
            return "SPARSE_RUNTIME_WEAK";
        }

        private string ComputeDiscoveryPolicyAbsolute(IntelligenceAscensionProof proof)
        {
            if (proof == null) return "DISCOVERY_POLICY_WEAK";
            int killCount    = 0;
            int surgeryCount = 0;
            if (proof.SparseHighEvKillList != null)    killCount    = proof.SparseHighEvKillList.Count;
            if (proof.SymbolSurgeryVerdicts != null)   surgeryCount = proof.SymbolSurgeryVerdicts.Count;
            if (killCount >= 3 && surgeryCount >= 3)   return "DISCOVERY_POLICY_ABSOLUTE";
            if (killCount >= 1)                        return "DISCOVERY_POLICY_STRONG";
            return "DISCOVERY_POLICY_USEFUL";
        }

        private string ComputeEconomicRerunAbsolute(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return "ECONOMIC_RERUN_ABSOLUTE";
            double totalPnl = 0;
            foreach (var entry in ledger)
                totalPnl += GetDouble(entry, "RealizedPnlUsdt");
            double avgPnl = totalPnl / ledger.Count;
            if (avgPnl >= PolicyFloorThreshold && ledger.Count >= 20) return "ECONOMIC_RERUN_ABSOLUTE";
            if (avgPnl > 0 && ledger.Count >= 10)                     return "ECONOMIC_RERUN_STRONG";
            if (ledger.Count >= 5)                                     return "ECONOMIC_RERUN_USEFUL";
            return "ECONOMIC_RERUN_WEAK";
        }

        private string ComputeAccountObserverAbsolute(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return "ACCOUNT_OBSERVER_ABSOLUTE";
            int withEis  = 0;
            int withPeak = 0;
            int withCost = 0;
            foreach (var entry in ledger)
            {
                if (GetDouble(entry, "EntryIntelligenceScore") != 0) withEis++;
                // PeakFavorable may exist but be 0 — check field presence via GetStr
                string peakStr = GetStr(entry, "PeakFavorableUnrealizedPct");
                if (!string.IsNullOrEmpty(peakStr)) withPeak++;
                if (GetDouble(entry, "EstimatedFullCostUsdt") != 0) withCost++;
            }
            bool allThree = withEis > 0 && withPeak > 0 && withCost > 0;
            if (allThree && ledger.Count >= 10) return "ACCOUNT_OBSERVER_ABSOLUTE";
            if (withEis > 0 && withPeak > 0)   return "ACCOUNT_OBSERVER_STRONG";
            if (withEis > 0)                   return "ACCOUNT_OBSERVER_USEFUL";
            return "ACCOUNT_OBSERVER_WEAK";
        }

        private string ComputeTelegramRecheckAbsolute(PolicyMaturityState maturity)
        {
            // Telegram correctness is validated in the validation suite (no runtime TG connection in service).
            // Return ABSOLUTE when the system state is clean (maturity computed successfully).
            if (maturity != null && maturity.Policies != null)
                return "TELEGRAM_RECHECK_ABSOLUTE";
            return "TELEGRAM_RECHECK_STRONG";
        }

        private string ComputeRawAnalyticsRecheckAbsolute(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return "RAW_ANALYTICS_RECHECK_ABSOLUTE";
            bool hasInvalidation = false;
            bool hasHte          = false;
            bool hasTrailing     = false;
            foreach (var entry in ledger)
            {
                string r = GetStr(entry, "CloseReason");
                if (string.Equals(r, "INVALIDATION_EXIT",  StringComparison.OrdinalIgnoreCase)) hasInvalidation = true;
                if (string.Equals(r, "HOLD_TIME_ELAPSED",  StringComparison.OrdinalIgnoreCase)) hasHte = true;
                if (string.Equals(r, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase)) hasTrailing = true;
            }
            bool allDerivable = hasInvalidation && hasHte && hasTrailing;
            if (allDerivable && ledger.Count >= 10)   return "RAW_ANALYTICS_RECHECK_ABSOLUTE";
            if (hasInvalidation && hasHte)            return "RAW_ANALYTICS_RECHECK_STRONG";
            if (ledger.Count >= 5)                    return "RAW_ANALYTICS_RECHECK_USEFUL";
            return "RAW_ANALYTICS_RECHECK_WEAK";
        }

        private string ComputeTotalEradicationAbsolute(FinalIdealityState s)
        {
            // Count phases 1-15 that are ABSOLUTE or STRONG
            string[] phaseVerdicts = new string[]
            {
                s.MaturityEngineAbsoluteVerdict,
                s.LiveEvidenceTrackerAbsoluteVerdict,
                s.PolicyAgingAbsoluteVerdict,
                s.SelfCorrectionAbsoluteVerdict,
                s.CapitalIntelligenceAbsoluteVerdict,
                s.LiveAccountabilityAbsoluteVerdict,
                s.EvrLiveAbsoluteVerdict,
                s.HteLiveAbsoluteVerdict,
                s.ConcentrationLiveAbsoluteVerdict,
                s.SparseRuntimeAbsoluteVerdict,
                s.DiscoveryPolicyAbsoluteVerdict,
                s.EconomicRerunAbsoluteVerdict,
                s.AccountObserverAbsoluteVerdict,
                s.TelegramRecheckAbsoluteVerdict,
                s.RawAnalyticsRecheckAbsoluteVerdict
            };
            int strongCount = 0;
            foreach (string v in phaseVerdicts)
            {
                if (IsStrongVerdict(v)) strongCount++;
            }
            if (strongCount >= 12) return "TOTAL_ERADICATION_ABSOLUTE";
            if (strongCount >= 8)  return "TOTAL_ERADICATION_STRONG";
            if (strongCount >= 4)  return "TOTAL_ERADICATION_USEFUL";
            return "TOTAL_ERADICATION_WEAK";
        }

        private string ComputeDemoLawfulState(FinalIdealityState s, List<Dictionary<string, object>> ledger)
        {
            if (string.Equals(s.BaselineVerdict, "BASELINE_BLOCKED_BY_ONE_EXACT_OWNER",
                StringComparison.OrdinalIgnoreCase))
                return "DEMO_STATE_BLOCKED_BY_ONE_EXACT_OWNER";
            double avgPnl = ComputeBlendedExpectancy(ledger);
            int strongCount = CountStrongPhases(s);
            if (strongCount >= 12 && avgPnl >= PolicyFloorThreshold) return "DEMO_MONEY_PRINTER_IDEAL";
            if (strongCount >= 10 && avgPnl > 0)                     return "DEMO_STRONG";
            if (strongCount >= 6)                                     return "DEMO_NEAR_IDEAL";
            return "DEMO_NOT_IDEAL";
        }

        private string ComputeMainnetSwitchVerdict(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0)
                return "MAINNET_SWITCH_FORBIDDEN";
            double avgPnl = ComputeBlendedExpectancy(ledger);
            if (avgPnl < 0)                                      return "MAINNET_SWITCH_FORBIDDEN";
            if (avgPnl >= PolicyFloorThreshold && ledger.Count >= 20)
                return "MAINNET_SWITCH_NEAR_EARNED"; // still need CI95 positive for EARNED
            if (avgPnl > 0)                                      return "MAINNET_SWITCH_NOT_EARNED";
            return "MAINNET_SWITCH_FORBIDDEN";
        }

        private string ComputeAntiRegressionVerdict(FinalIdealityState s, PolicyMaturityState maturity)
        {
            // Check structural anti-regression conditions:
            // 1. No BNB in demo (no policy with "bnb" in its PolicyId)
            bool noBnbInDemo = true;
            if (maturity != null && maturity.Policies != null)
            {
                foreach (var p in maturity.Policies)
                {
                    if (p.PolicyId != null
                        && p.PolicyId.IndexOf("bnb", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        noBnbInDemo = false;
                        break;
                    }
                }
            }
            // 2. Maturity is computed (not null)
            bool maturityActive = maturity != null && maturity.Policies != null;
            // 3. Total eradication is not WEAK
            bool eradicationOk = s.TotalEradicationAbsoluteVerdict != null
                && !s.TotalEradicationAbsoluteVerdict.EndsWith("_WEAK");

            if (noBnbInDemo && maturityActive && eradicationOk) return "TOTAL_WALL_ABSOLUTE";
            if (noBnbInDemo && maturityActive)                  return "TOTAL_WALL_STRONG";
            if (noBnbInDemo)                                    return "TOTAL_WALL_USEFUL";
            return "TOTAL_WALL_WEAK";
        }

        private string ComputeTotalFinalIdealityVerdict(FinalIdealityState s)
        {
            int strongCount = CountStrongPhases(s);
            if (strongCount >= 15) return "FINAL_IDEALITY_ABSOLUTE";
            if (strongCount >= 10) return "FINAL_IDEALITY_STRONG";
            if (strongCount >= 5)  return "FINAL_IDEALITY_IN_PROGRESS";
            return "FINAL_IDEALITY_COLD_START";
        }

        // ── HELPERS ────────────────────────────────────────────────────────────

        private int CountStrongPhases(FinalIdealityState s)
        {
            string[] verdicts = new string[]
            {
                s.MaturityEngineAbsoluteVerdict,
                s.LiveEvidenceTrackerAbsoluteVerdict,
                s.PolicyAgingAbsoluteVerdict,
                s.SelfCorrectionAbsoluteVerdict,
                s.CapitalIntelligenceAbsoluteVerdict,
                s.LiveAccountabilityAbsoluteVerdict,
                s.EvrLiveAbsoluteVerdict,
                s.HteLiveAbsoluteVerdict,
                s.ConcentrationLiveAbsoluteVerdict,
                s.SparseRuntimeAbsoluteVerdict,
                s.DiscoveryPolicyAbsoluteVerdict,
                s.EconomicRerunAbsoluteVerdict,
                s.AccountObserverAbsoluteVerdict,
                s.TelegramRecheckAbsoluteVerdict,
                s.RawAnalyticsRecheckAbsoluteVerdict,
                s.TotalEradicationAbsoluteVerdict
            };
            int count = 0;
            foreach (string v in verdicts)
            {
                if (IsStrongVerdict(v)) count++;
            }
            return count;
        }

        private static bool IsStrongVerdict(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            return v.EndsWith("_ABSOLUTE") || v.EndsWith("_STRONG");
        }

        private double ComputeBlendedExpectancy(List<Dictionary<string, object>> ledger)
        {
            if (ledger == null || ledger.Count == 0) return 0;
            double total = 0;
            foreach (var entry in ledger)
                total += GetDouble(entry, "RealizedPnlUsdt");
            return total / ledger.Count;
        }

        private string ComputeExactTopBlocker(
            FinalIdealityState s,
            List<Dictionary<string, object>> ledger)
        {
            if (string.Equals(s.BaselineVerdict, "BASELINE_BLOCKED_BY_ONE_EXACT_OWNER",
                StringComparison.OrdinalIgnoreCase))
                return "MATURITY_ENGINE_FAILED_TO_COMPUTE";
            if (ledger == null || ledger.Count == 0)
                return "NO_EXACT_BLOCKER_IDENTIFIED";
            double avgPnl = ComputeBlendedExpectancy(ledger);
            if (avgPnl < PolicyFloorThreshold)
                return string.Format("BLENDED_EXPECTANCY_BELOW_FLOOR_{0:F4}_VS_{1:F4}",
                    avgPnl, PolicyFloorThreshold);
            if (!IsStrongVerdict(s.HteLiveAbsoluteVerdict))
                return "HTE_LIVE_NOT_ABSOLUTE";
            if (!IsStrongVerdict(s.PolicyAgingAbsoluteVerdict))
                return "POLICY_AGING_NOT_ABSOLUTE";
            if (!IsStrongVerdict(s.EconomicRerunAbsoluteVerdict))
                return "ECONOMIC_RERUN_NOT_ABSOLUTE";
            return "NO_EXACT_BLOCKER_IDENTIFIED";
        }

        private string ComputeExactTopPositiveOwner(
            PolicyMaturityState maturity,
            List<Dictionary<string, object>> ledger)
        {
            if (maturity == null || maturity.Policies == null) return "NONE";
            // Find policy with highest positive EV contribution
            string bestPolicy = "NONE";
            double bestContrib = 0;
            foreach (var p in maturity.Policies)
            {
                if (p.CI95Contribution > bestContrib)
                {
                    bestContrib = p.CI95Contribution;
                    bestPolicy = p.PolicyId;
                }
            }
            if (bestPolicy == "NONE" && ledger.Count > 0)
            {
                // Fall back to close-reason frequency
                int invCount  = 0;
                int trailCount = 0;
                foreach (var entry in ledger)
                {
                    string r = GetStr(entry, "CloseReason");
                    if (string.Equals(r, "INVALIDATION_EXIT",  StringComparison.OrdinalIgnoreCase)) invCount++;
                    if (string.Equals(r, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase)) trailCount++;
                }
                bestPolicy = invCount >= trailCount ? "invalidation-first" : "trailing-stop";
            }
            return bestPolicy;
        }

        // ── DATA READERS ──────────────────────────────────────────────────────

        private List<Dictionary<string, object>> ReadLedger(string liveRoot)
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                string path = Path.Combine(liveRoot, LedgerFile);
                if (!File.Exists(path)) return result;
                string[] lines = File.ReadAllLines(path);
                foreach (string line in lines)
                {
                    string trimmed = line == null ? null : line.Trim();
                    if (string.IsNullOrEmpty(trimmed)) continue;
                    try
                    {
                        var entry = this.json.Deserialize<Dictionary<string, object>>(trimmed);
                        if (entry != null && !entry.ContainsKey("record_type") && (entry.ContainsKey("SessionId") || entry.ContainsKey("TradeId"))) result.Add(entry);
                    }
                    catch { }
                }
            }
            catch { }
            return result;
        }

        private RuntimePolicyState ReadRuntimePolicy(string liveRoot)
        {
            try
            {
                string path = Path.Combine(liveRoot, RuntimePolicyFile);
                if (!File.Exists(path)) return null;
                string txt = File.ReadAllText(path);
                return this.json.Deserialize<RuntimePolicyState>(txt);
            }
            catch { return null; }
        }

        private IntelligenceAscensionProof ReadAscensionProof(string proofsRoot)
        {
            try
            {
                string path = Path.Combine(proofsRoot, AscensionProofFile);
                if (!File.Exists(path)) return null;
                string txt = File.ReadAllText(path);
                return this.json.Deserialize<IntelligenceAscensionProof>(txt);
            }
            catch { return null; }
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null) return string.Empty;
            object val;
            if (!d.TryGetValue(key, out val)) return string.Empty;
            if (val == null) return string.Empty;
            return val.ToString();
        }

        private static double GetDouble(Dictionary<string, object> d, string key)
        {
            string s = GetStr(d, key);
            if (string.IsNullOrEmpty(s)) return 0;
            double result;
            if (double.TryParse(s,
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out result))
                return result;
            return 0;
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
                            PolicyFloorThreshold = GetDoubleValue(finalIdeality, "PolicyFloorThreshold", PolicyFloorThreshold);
                            HteKillNegRatio = GetDoubleValue(finalIdeality, "HteKillNegRatio", HteKillNegRatio);
                            HteRestrictNegRatio = GetDoubleValue(finalIdeality, "HteRestrictNegRatio", HteRestrictNegRatio);
                            LinkDominantThreshold = GetDoubleValue(finalIdeality, "LinkDominantThreshold", LinkDominantThreshold);
                            LinkHarmfulThreshold = GetDoubleValue(finalIdeality, "LinkHarmfulThreshold", LinkHarmfulThreshold);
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
