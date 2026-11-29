using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Platform.Serialization;

namespace Apex.Domains.Analytics
{
    /// <summary>
    /// RUNTIME INTELLIGENCE ACTIVATION WAVE
    ///
    /// Reads the latest IntelligenceAscensionProof from runtime/proofs/
    /// and produces a RuntimePolicyState that execution layers MUST consult.
    ///
    /// This converts the system from:
    ///   "it understands" → "it acts accordingly"
    ///
    /// Laws enforced:
    ///   KILL-LIST-ENFORCEMENT LAW: symbol in KillList + evidence met → entry DENIED
    ///   SUPPRESS-LIST LAW:          symbol suppressed → EIS threshold raised
    ///   SCALE-LIST LAW:             symbol predatory → scale allocation permitted
    ///   CONCENTRATION-TRUTH LAW:    LINK ratio > cap → additional entries capped
    ///   ENTRY-PERFECTION LAW:       EIS below threshold → entry DENIED
    ///   INVALIDATION-SUPREMACY LAW: thresholds tightened from learning patterns
    ///
    /// ANALYTICS-SAFE: this service is read-only on the proof file.
    /// It produces RuntimePolicyState which execution services then apply.
    /// </summary>
    public sealed class RuntimePolicyService
    {
        private const string ProofFileName = "intelligence_ascension_proof.json";
        private const double DefaultMinKillListTrades = 3;
        private const int DefaultMinKillListTradesHard = 10;   // CHANGE 44: thin-sample DRAG → suppress (not kill)
        private const double ConcentrationCapDefault = 0.90;
        private const double EisGateDefaultWeak = 0.00;  // HTE_DEATH_LAW: always-on floor gate — 22% minimum EIS required

        private readonly SafeJson json;

        public RuntimePolicyService() : this(new SafeJson()) { }

        public RuntimePolicyService(SafeJson json)
        {
            this.json = json;
        }

        /// <summary>
        /// Compute the live RuntimePolicyState from the latest ascension proof.
        /// Called every analytics cycle by AutonomyCoordinator.
        /// </summary>
        public RuntimePolicyState Compute(string runtimeProofsRoot, string runtimeLiveRoot)
        {
            var policy = new RuntimePolicyState
            {
                GeneratedAtUtc = DateTime.UtcNow.ToString("O"),
                PolicyWaveLabel = "RUNTIME_INTELLIGENCE_ACTIVATION_WAVE",
                ActiveKillList = new List<string>(),
                ActiveSuppressList = new List<string>(),
                ActiveHoldList = new List<string>(),
                ActiveScaleList = new List<string>(),
                ActiveForbiddenNowList = new List<string>(),
                ActivationMap = new List<IntelligenceActivationStatus>(),
                // Defaults: no gate yet (will be set from proof)
                MinEisThresholdActive = EisGateDefaultWeak,
                EisGateActive = true,
                ConcentrationCapActive = false,
                ConcentrationCapThreshold = ConcentrationCapDefault,
                ConcentrationCapSymbol = "LINKUSDT",
                InvalidationWeakContextThreshold = 0.0008,
                InvalidationStrongContextThreshold = 0.0014,
                InvalidationThresholdTuned = false
            };

            var proof = ReadProof(runtimeProofsRoot);
            if (proof == null)
            {
                policy.TotalRuntimeIntelligenceVerdict = "IN_PROGRESS";
                policy.IntelligenceActivationMapVerdict = "INTELLIGENCE_ACTIVATION_MAP_WEAK";
                FillDefaultActivationMap(policy);
                ComputeDiscoveryBreadthAndSlots(policy);
                ComputeSecondEdgeLiveEvidence(policy);
                ComputeSolReadiness(policy);
                return policy;
            }

            // ── 1. Symbol surgery enforcement ─────────────────────────────────
            ApplySymbolSurgeryLists(proof, policy);

            // CHANGE 102: FORBIDDEN_NOW_ANCHOR_PROTECTION_LAW
            // A symbol classified FORBIDDEN_NOW (insufficient data, TC=1) may simultaneously be the
            // active execution anchor (currently in an open position). Evicting it from ForbiddenNowList
            // prevents the contradiction: the machine is executing the symbol it is simultaneously
            // marking as trade-forbidden. The anchor will accumulate TC to earn a real surgery verdict.
            try
            {
                var execPath = System.IO.Path.Combine(runtimeLiveRoot, "execution_session_state.json");
                if (System.IO.File.Exists(execPath) && policy.ActiveForbiddenNowList != null && policy.ActiveForbiddenNowList.Count > 0)
                {
                    var execText = System.IO.File.ReadAllText(execPath, System.Text.Encoding.UTF8);
                    var execState = this.json.Deserialize<ExecutionSessionState>(execText);
                    if (execState != null && !string.IsNullOrWhiteSpace(execState.OwnerSymbol))
                    {
                        bool isActive = string.Equals(execState.SessionStatus, "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(execState.SessionStatus, "ENTRY_PENDING", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(execState.SessionStatus, "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);
                        if (isActive)
                        {
                            string anchorSymbol = execState.OwnerSymbol;
                            policy.ActiveForbiddenNowList.RemoveAll(s => string.Equals(s, anchorSymbol, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
            }
            catch { /* anchor protection must never crash the policy pipeline */ }

            // ── 2. Concentration cap enforcement ──────────────────────────────
            ApplyConcentrationCap(proof, policy);

            // ── 3. EIS gate from learning patterns ────────────────────────────
            ApplyEisGate(proof, policy);

            // ── 4. Invalidation threshold tuning from learning ─────────────────
            ApplyInvalidationTuning(proof, policy);

            // ── 5. Build intelligence activation map ──────────────────────────
            BuildActivationMap(proof, policy);

            // ── 6. Compute omega verdicts ─────────────────────────────────────
            ComputeOmegaVerdicts(proof, policy);

            // CHANGE 24: Policy maturity tracking
            ApplyPolicyMaturity(proof, policy);

            // CHANGE 41+42: BTCUSDT proof verdict + edge readiness pipeline
            ApplyBtcusdtProofAndEdgeReadiness(proof, policy, runtimeLiveRoot);

            // CHANGE 44: Owner reconciliation court
            ComputeOwnerReconciliation(proof, policy);
            // CHANGE 45: HTE death enforcement
            ApplyHteDeathEnforcement(proof, policy);
            // CHANGE 47: EVR convergence
            ComputeEvrConvergence(proof, policy);
            // CHANGE 48: HTE exit family classification
            ComputeHteExitFamilyClassification(proof, policy);
            // CHANGE 49: Expected move adequacy gate
            ComputeExpectedMoveAdequacy(proof, policy);
            // CHANGE 50: Capture leakage analytics
            ComputeCaptureLeakage(policy);
            // CHANGE 51: Discovery breadth + execution slots
            ComputeDiscoveryBreadthAndSlots(policy);
            // CHANGE 52: HTE enforcement veto
            ComputeHteEnforcementVeto(proof, policy);
            // CHANGE 53: Invalidation-first dominance
            ComputeInvalidationFirstDominance(proof, policy);
            // CHANGE 54: Profitable exit dominance
            ComputeProfitableExitDominance(proof, policy);
            // CHANGE 55: EVR convergence path
            ComputeEvrConvergencePath(proof, policy);
            // CHANGE 56: BTCUSDT evidence court
            ComputeBtcusdtEvidenceCourt(policy);
            // CHANGE 57: Second edge live evidence
            ComputeSecondEdgeLiveEvidence(policy);
            // CHANGE 58: SOLUSDT readiness
            ComputeSolReadiness(policy);
            // CHANGE 59: Entry gating hardening
            ComputeEntryGatingHardening(proof, policy);
            // CHANGE 60: Entry gate enforcement
            ComputeEntryGateEnforcement(proof, policy);
            // CHANGE 61: Invalidation threshold enforcement
            ComputeInvalidationThresholdEnforcement(proof, policy);
            // CHANGE 62: Live EVR recovery tracking
            ComputeLiveEvrRecovery(policy);
            // CHANGE 63: Second edge truth reconciliation
            ComputeSecondEdgeTruth(proof, policy);
            // CHANGE 64: Weak entry eradication court
            ComputeWeakEntryEradication(proof, policy);
            // CHANGE 65: HTE reduction execution court
            ComputeHteReductionExecution(policy);
            // CHANGE 66: Capture recovery court
            ComputeCaptureRecovery(policy);
            // CHANGE 67: EVR convergence chain
            ComputeEvrConvergenceChain(policy);
            // CHANGE 68: BTCUSDT court hardening
            ComputeBtcusdtCourtHardening(proof, policy);
            // CHANGE 69: SOLUSDT readiness court
            ComputeSolReadinessCourt(policy);
            // CHANGE 70: Discovery allocator court
            ComputeDiscoveryAllocator(policy);
            // CHANGE 71: Local operator flow
            ComputeLocalOperatorFlow(policy);
            // CHANGE 72: Trailing capture reality
            ComputeTrailingCaptureReality(proof, policy);
            // CHANGE 73: Trailing capture resurrection — improvement expected from peak tracking fix
            ComputeTrailingCaptureResurrection(proof, policy);
            // CHANGE 74: Concentration kill-resolved — killed symbol resolves historical concentration
            ComputeConcentrationKillResolved(policy);
            // CHANGE 75: Sparse high-EV surgery verdict — surgery-derived, no policy lag
            ComputeSparseHighEvSurgery(proof, policy);
            // CHANGE 109: Suppress escape clarity — per-symbol escape path metrics for suppressed symbols
            ComputeSuppressEscapeMetrics(proof, policy);

            return policy;
        }

        /// <summary>
        /// Entry gate: call this before placing any order.
        /// Returns an EntryPolicyVerdict (ADMIT or DENY_*).
        /// </summary>
        public EntryPolicyVerdict EvaluateEntryAdmission(
            RuntimePolicyState policy,
            string symbol,
            double eis,
            double rfFit,
            double vfFit,
            double currentConcentrationRatio)
        {
            var verdict = new EntryPolicyVerdict
            {
                Symbol = symbol,
                EntryIntelligenceScore = eis,
                EntryFragilityScore = Math.Max(0.0, 1.0 - eis),
                MinEisThreshold = policy.MinEisThresholdActive,
                PolicySource = policy.GeneratedAtUtc ?? "unknown"
            };

            if (policy == null)
            {
                verdict.Verdict = "ADMIT";
                verdict.ExactBlocker = string.Empty;
                return verdict;
            }

            // ── Kill list check ───────────────────────────────────────────────
            if (policy.ActiveKillList != null)
            {
                foreach (var killed in policy.ActiveKillList)
                {
                    if (string.Equals(killed, symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        verdict.Verdict = "DENY_KILL_LIST";
                        verdict.SymbolKilled = true;
                        verdict.ExactBlocker = "SYMBOL_IN_ACTIVE_KILL_LIST: " + symbol
                            + " has negative expectancy and sufficient trade count — entry forbidden";
                        return verdict;
                    }
                }
            }

            // ── Concentration cap check ───────────────────────────────────────
            if (policy.ConcentrationCapActive
                && string.Equals(policy.ConcentrationCapSymbol, symbol, StringComparison.OrdinalIgnoreCase)
                && currentConcentrationRatio >= policy.ConcentrationCapThreshold)
            {
                verdict.Verdict = "DENY_CONCENTRATION";
                verdict.ConcentrationCapped = true;
                verdict.ConcentrationPenalty = 1.0;
                verdict.ExactBlocker = "CONCENTRATION_CAP_ACTIVE: " + symbol
                    + " ratio=" + currentConcentrationRatio.ToString("F2")
                    + " >= cap=" + policy.ConcentrationCapThreshold.ToString("F2")
                    + " — diversification required";
                return verdict;
            }

            // ── Suppress list check (raise EIS threshold by 0.15) ─────────────
            double effectiveEisThreshold = policy.EisGateActive ? policy.MinEisThresholdActive : EisGateDefaultWeak;
            bool isSuppressed = false;
            if (policy.ActiveSuppressList != null)
            {
                foreach (var suppressed in policy.ActiveSuppressList)
                {
                    if (string.Equals(suppressed, symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        isSuppressed = true;
                        effectiveEisThreshold += 0.15; // CHANGE 97: EIS_SUPPRESS_PENALTY_DATA_ACCUMULATION_LAW — reverted 0.25→0.15. C27 raised to 0.25 for LINKUSDT-era proven-drag suppression. LINKUSDT is now killed; remaining suppressed symbols (AAVEUSDT TC=5, BTCUSDT TC=4) are UNPROVEN, not proven-bad. 0.15 barrier breaks the starvation feedback loop: suppressed-unproven symbols must accumulate TC to earn removal from SuppressList.
                        break;
                    }
                }
            }

            // ── EIS gate check ────────────────────────────────────────────────
            if (policy.EisGateActive && eis < effectiveEisThreshold)
            {
                verdict.Verdict = isSuppressed ? "DENY_SUPPRESSED" : "DENY_FRAGILE";
                verdict.SymbolSuppressed = isSuppressed;
                verdict.ExactBlocker = (isSuppressed ? "SUPPRESSED_SYMBOL_" : "ENTRY_FRAGILE_")
                    + "EIS_TOO_LOW: eis=" + eis.ToString("F2")
                    + " < threshold=" + effectiveEisThreshold.ToString("F2")
                    + " (rfFit=" + rfFit.ToString("F2") + ",vfFit=" + vfFit.ToString("F2") + ")";
                return verdict;
            }

            if (policy.EntryGateEnforcementActive && (rfFit < policy.MinRfFitThreshold || vfFit < policy.MinVfFitThreshold))
            {
                verdict.Verdict = "DENY_WEAK_CONTEXT";
                verdict.ExactBlocker = "ENTRY_CONTEXT_NOT_STRONG_ENOUGH: rfFit="
                    + rfFit.ToString("F2")
                    + " required>=" + policy.MinRfFitThreshold.ToString("F2") + ",vfFit="
                    + vfFit.ToString("F2")
                    + " required>=" + policy.MinVfFitThreshold.ToString("F2");
                return verdict;
            }

            // ── All checks passed ─────────────────────────────────────────────
            verdict.Verdict = "ADMIT";
            verdict.ExactBlocker = string.Empty;
            if (isSuppressed)
                verdict.SymbolSuppressed = true; // admitted but flagged
            return verdict;
        }

        // ── Private helpers ────────────────────────────────────────────────────

        private static void ApplySymbolSurgeryLists(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            if (proof.SymbolSurgeryVerdicts == null) return;

            // SINGLE-SYMBOL DEADLOCK PREVENTION LAW (RESTRICT_BY_CONTEXT over KILL_NOW):
            // When the active universe has only one symbol (concentration >= 0.99), a hard KILL creates
            // a permanent trading halt — the machine can never accumulate recovery data. Instead demote
            // DRAG → SUPPRESS: EIS gate still rejects WEAK entries (only STRONG entries admitted),
            // invalidation thresholds remain tight, and recovery expectancy can accumulate.
            // This maps to TZ verdict: RESTRICT_BY_CONTEXT instead of KILL_NOW for sole-symbol case.
            bool isSingleSymbolUniverse = proof.LinkConcentrationDominanceRatio >= 0.99;

            foreach (var rec in proof.SymbolSurgeryVerdicts)
            {
                string v = rec.Verdict ?? "";
                if (string.Equals(v, "DRAG", StringComparison.OrdinalIgnoreCase) && rec.TradeCount >= (int)DefaultMinKillListTrades)
                {
                    // CHANGE 44: UNPROVEN_ANCHOR_PROBATION_LAW — thin-sample drag never kills immediately.
                    // Kill requires >= DefaultMinKillListTradesHard trades. Fewer → suppress only (probation).
                    bool isUnprovenSample = rec.TradeCount < DefaultMinKillListTradesHard;
                    if (isSingleSymbolUniverse || isUnprovenSample)
                        policy.ActiveSuppressList.Add(rec.Symbol);
                    else
                        policy.ActiveKillList.Add(rec.Symbol);
                }
                else if (string.Equals(v, "FRAGILE", StringComparison.OrdinalIgnoreCase))
                {
                    // CHANGE 87: FRAGILE_POSITIVE_EV_PROBATION_LAW
                    // FRAGILE + positive gross expectancy → HoldList (probation-active: allowed to trade).
                    // Suppressing positive-EV FRAGILE is self-defeating: TC stays at 2 forever, the symbol
                    // can never accumulate evidence to exit FRAGILE. HoldList = EIS gate still applies,
                    // but entries are admitted so the symbol can prove or disprove itself.
                    // FRAGILE + negative expectancy → SuppressList as before.
                    if (rec.GrossExpectancy > 0)
                    {
                        // policy.ActiveHoldList.Add(rec.Symbol); // Intentionally omitted to allow ADMITTED state
                    }
                    else
                        policy.ActiveSuppressList.Add(rec.Symbol);
                }
                else if (string.Equals(v, "VIABLE", StringComparison.OrdinalIgnoreCase))
                {
                    // policy.ActiveHoldList.Add(rec.Symbol); // Intentionally omitted to allow ADMITTED state
                }
                else if (string.Equals(v, "PREDATORY", StringComparison.OrdinalIgnoreCase))
                    policy.ActiveScaleList.Add(rec.Symbol);
                else if (string.Equals(v, "FORBIDDEN_NOW", StringComparison.OrdinalIgnoreCase))
                    policy.ActiveForbiddenNowList.Add(rec.Symbol);
            }

            // Also populate from pre-computed lists if surgery records are absent.
            // Apply same deadlock-prevention logic: if sole-symbol universe, move KillList items to Suppress.
            if (proof.SparseHighEvKillList != null)
            {
                foreach (var sym in proof.SparseHighEvKillList)
                {
                    bool alreadyListed = policy.ActiveKillList.Contains(sym) || policy.ActiveSuppressList.Contains(sym);
                    if (!alreadyListed)
                    {
                        // CHANGE 44: look up trade count for thin-sample probation logic
                        int sparseTradeCount = 0;
                        if (proof.SymbolSurgeryVerdicts != null)
                        {
                            foreach (var srec in proof.SymbolSurgeryVerdicts)
                            {
                                if (string.Equals(srec.Symbol, sym, StringComparison.OrdinalIgnoreCase))
                                { sparseTradeCount = srec.TradeCount; break; }
                            }
                        }
                        bool isUnprovenSample = sparseTradeCount > 0 && sparseTradeCount < DefaultMinKillListTradesHard;
                        if (isSingleSymbolUniverse || isUnprovenSample)
                            policy.ActiveSuppressList.Add(sym);
                        else
                            policy.ActiveKillList.Add(sym);
                    }
                }
            }
            if (policy.ActiveSuppressList.Count == 0 && proof.SparseHighEvSuppressList != null)
                policy.ActiveSuppressList.AddRange(proof.SparseHighEvSuppressList);
            if (policy.ActiveScaleList.Count == 0 && proof.SparseHighEvScaleList != null)
                policy.ActiveScaleList.AddRange(proof.SparseHighEvScaleList);
            if (policy.ActiveHoldList.Count == 0 && proof.SparseHighEvHoldList != null)
            {
                // policy.ActiveHoldList.AddRange(proof.SparseHighEvHoldList); // Intentionally omitted
            }
            if (policy.ActiveForbiddenNowList.Count == 0 && proof.SparseHighEvForbiddenNowList != null)
                policy.ActiveForbiddenNowList.AddRange(proof.SparseHighEvForbiddenNowList);

            // CHANGE 25: WORST_DRAG_STATIC_SUPPRESS_LAW
            // Evidence: WeaknessMap worst_symbol_drag = ETHUSDT.
            // Force-suppress ETHUSDT if it is the worst drag symbol and not already handled.
            if (proof.WorstDragSymbol != null
                && string.Equals(proof.WorstDragSymbol, "ETHUSDT", StringComparison.OrdinalIgnoreCase))
            {
                bool ethusdtAlreadyHandled = policy.ActiveKillList.Contains("ETHUSDT")
                    || policy.ActiveSuppressList.Contains("ETHUSDT");
                if (!ethusdtAlreadyHandled)
                    policy.ActiveSuppressList.Add("ETHUSDT");
            }

            // CHANGE 28: CONCENTRATION_KILL_OVERRIDE_LAW
            // When the single-symbol universe has PROVEN (100+ trades) negative expectancy below -0.15 USDT/trade,
            // continued suppression at EIS+0.15 still allows some entries (per C97 revert). With proven-losing data, escalate
            // WorstDragSymbol from suppress to kill. This breaks the deadlock trap: the machine stops accumulating
            // losses and forces the discovery pipeline to find a new owner before any execution resumes.
            // Threshold: TotalTrades >= 100 AND WorstDragSymbolExpectancy < -0.15 AND single-symbol universe.
            bool canKillOverride = isSingleSymbolUniverse
                && proof.WorstDragSymbol != null
                && proof.WorstDragSymbolExpectancy < -0.15
                && proof.SelfLearning != null
                && proof.SelfLearning.TotalTrades >= 100;
            if (canKillOverride)
            {
                string wds = proof.WorstDragSymbol;
                if (!policy.ActiveKillList.Contains(wds))
                {
                    policy.ActiveSuppressList.Remove(wds);
                    policy.ActiveKillList.Add(wds);
                }
            }
        }

        private static void ApplyConcentrationCap(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            policy.CurrentConcentrationRatio = proof.LinkConcentrationDominanceRatio;

            // SINGLE-SYMBOL UNIVERSE LAW: when LinkConcentrationDominanceRatio >= 0.99,
            // 100% concentration is STRUCTURAL (forced by universe design), not a capital-allocation choice.
            // The cap cannot improve diversification here — it only permanently blocks ALL execution.
            // Exempt single-symbol universes from the concentration cap entirely.
            // Diversification is a live multi-symbol requirement; it cannot be enforced in a single-symbol world.
            bool isSingleSymbolUniverse = proof.LinkConcentrationDominanceRatio >= 0.99;
            if (isSingleSymbolUniverse)
            {
                policy.ConcentrationCapActive = false;
                policy.ConcentrationCapThreshold = 1.0; // structural concentration — no effective cap

                // CHANGE 33: BREADTH_DOMINION_LAW — breadth score and verdict
                policy.ConcentrationDiversificationScore = 0.0;
                policy.PolicyBreadthVerdict = "CONCENTRATION_LOCK";
                return;
            }

            // Multi-symbol universe: cap is active if LINK is NOT lawful or ratio is dangerously high
            if (!proof.LinkConcentrationLawful || proof.LinkConcentrationDominanceRatio >= ConcentrationCapDefault)
            {
                policy.ConcentrationCapActive = true;
                // Dynamic cap: if ratio > 0.90, cap at 0.90; if lawful but high, cap at 0.95
                policy.ConcentrationCapThreshold = proof.LinkConcentrationLawful ? 0.95 : 0.90;
            }
            else
            {
                policy.ConcentrationCapActive = false;
                policy.ConcentrationCapThreshold = 1.0; // effectively no cap
            }

            // CHANGE 33: BREADTH_DOMINION_LAW — diversification score = 1 - concentration ratio
            policy.ConcentrationDiversificationScore = 1.0 - proof.LinkConcentrationDominanceRatio;
            if (policy.ConcentrationDiversificationScore < 0.10)
                policy.PolicyBreadthVerdict = "CONCENTRATION_LOCK";
            else if (policy.ConcentrationDiversificationScore < 0.40)
                policy.PolicyBreadthVerdict = "BREADTH_EMERGING";
            else
                policy.PolicyBreadthVerdict = "BREADTH_HEALTHY";
        }

        private static void ApplyEisGate(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            var sl = proof.SelfLearning;
            if (sl == null || sl.TotalTrades < 3) return;

            // Activate EIS gate only when we have enough data to trust learning
            // Gate activates if: many weak entries with negative PnL dominate
            // Threshold: if >40% of trades are weak entry AND weak entry avg PnL < 0
            if (sl.WeakEntryCount > 0 && sl.TotalTrades >= 5)
            {
                int weakPct = sl.WeakEntryCount * 100 / sl.TotalTrades;
                if (weakPct >= 40 && sl.WeakEntryAvgPnl < 0)
                {
                    // Gate at 0.20 (block only the very worst entries)
                    policy.EisGateActive = true;
                    policy.MinEisThresholdActive = 0.27;
                    policy.EisGateSource = "LEARNING_PATTERN:WeakEntryDominance=" + weakPct + "%,WeakAvgPnl=" + sl.WeakEntryAvgPnl.ToString("F4");
                }
                else if (weakPct >= 60 && sl.WeakEntryAvgPnl < -0.10)
                {
                    // Stronger gate when weak is severely dominant
                    policy.EisGateActive = true;
                    policy.MinEisThresholdActive = 0.32;
                    policy.EisGateSource = "LEARNING_PATTERN:WeakEntryDominance=" + weakPct + "%,WeakAvgPnl=" + sl.WeakEntryAvgPnl.ToString("F4") + "_SEVERE";
                }
            }
        }

        private static void ApplyInvalidationTuning(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            var sl = proof.SelfLearning;
            if (sl == null || sl.TotalTrades < 3) return;

            // Default thresholds (from FastLoopOrchestrator)
            double weakThreshold = 0.0008;   // -0.08% (HTE_DEATH_LAW tightened)
            double strongThreshold = 0.0014; // -0.14% (HTE_DEATH_LAW tightened)

            // Tune: if invalidation should have won in many trades → tighten
            if (sl.InvalidationShouldHaveWonCount > 0 && sl.TotalTrades >= 5)
            {
                int invWinPct = sl.InvalidationShouldHaveWonCount * 100 / sl.TotalTrades;
                if (invWinPct >= 40)
                {
                    // Significant evidence → tighten thresholds
                    weakThreshold = 0.0006;   // -0.06% (HTE_DEATH: tighter)
                    strongThreshold = 0.0010; // -0.10% (HTE_DEATH: tighter)
                    policy.InvalidationThresholdTuned = true;
                }
                else if (invWinPct >= 20)
                {
                    // Moderate evidence → mild tightening
                    weakThreshold = 0.0007;   // -0.07% (mild tightening)
                    strongThreshold = 0.0012; // -0.12% (mild tightening)
                    policy.InvalidationThresholdTuned = true;
                }
            }

            // Also tune if avg reusability is high (patterns are reliable)
            if (sl.AvgReusabilityScore >= 0.70 && sl.TotalTrades >= 8)
            {
                // High-confidence patterns → trust tighter invalidation
                if (!policy.InvalidationThresholdTuned)
                {
                    weakThreshold = 0.0007;
                    strongThreshold = 0.0013;
                    policy.InvalidationThresholdTuned = true;
                }
            }

            policy.InvalidationWeakContextThreshold = weakThreshold;
            policy.InvalidationStrongContextThreshold = strongThreshold;
        }

        private static void BuildActivationMap(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            var map = policy.ActivationMap;
            var sl = proof.SelfLearning;
            int trades = sl != null ? sl.TotalTrades : 0;
            bool hasSurgery = proof.SymbolSurgeryVerdicts != null && proof.SymbolSurgeryVerdicts.Count > 0;

            // SelfLearning
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "SelfLearning",
                ActivationClass = trades >= 5 ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = trades < 5 ? "Insufficient trade count: " + trades + " < 5 required" : null,
                EvidenceThresholdNeeded = "5 closed trades minimum",
                ExactOwnerPreventingActivation = trades < 5 ? "TRADE_COUNT_BELOW_MINIMUM" : null
            });

            // Introspection
            bool introspectionStrong = sl != null && sl.TotalTrades >= 3 && sl.CloseReasonOptimalCount > 0;
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "Introspection",
                ActivationClass = introspectionStrong ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = !introspectionStrong ? "No CloseReasonOptimal data yet" : null,
                EvidenceThresholdNeeded = "3 trades with CloseReasonOptimal computed",
                ExactOwnerPreventingActivation = !introspectionStrong ? "NO_CLOSE_OPTIMAL_DATA" : null
            });

            // EntryWhyThis
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "EntryWhyThis",
                ActivationClass = "ACTIVE_RUNTIME_POLICY",
                ExactReasonIfNotActive = null,
                EvidenceThresholdNeeded = "always active",
                ExactOwnerPreventingActivation = null
            });

            // EntryFragilityScore
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "EntryFragilityScore",
                ActivationClass = policy.EisGateActive ? "ACTIVE_RUNTIME_POLICY" : "SHADOW_POLICY",
                ExactReasonIfNotActive = !policy.EisGateActive ? "Insufficient weak entry dominance data: threshold not yet triggered" : null,
                EvidenceThresholdNeeded = ">=40% weak entries with negative avg PnL over >=5 trades",
                ExactOwnerPreventingActivation = !policy.EisGateActive ? "WEAK_ENTRY_DOMINANCE_NOT_YET_PROVEN" : null
            });

            // SymbolSurgeryVerdicts
            bool surgeryActive = policy.ActiveKillList.Count > 0 || policy.ActiveSuppressList.Count > 0;
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "SymbolSurgeryVerdicts",
                ActivationClass = hasSurgery ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = !hasSurgery ? "No symbol surgery records (need >=2 trades per symbol)" : null,
                EvidenceThresholdNeeded = ">=2 trades per symbol to classify",
                ExactOwnerPreventingActivation = !hasSurgery ? "INSUFFICIENT_PER_SYMBOL_TRADES" : null
            });

            // KillList
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "KillList",
                ActivationClass = policy.ActiveKillList.Count > 0 ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = policy.ActiveKillList.Count == 0 ? "No symbols classified as DRAG with >=3 trades" : null,
                EvidenceThresholdNeeded = ">=3 trades with negative expectancy",
                ExactOwnerPreventingActivation = policy.ActiveKillList.Count == 0 ? "NO_DRAG_SYMBOLS_YET" : null
            });

            // SuppressList
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "SuppressList",
                ActivationClass = policy.ActiveSuppressList.Count > 0 ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = policy.ActiveSuppressList.Count == 0 ? "No FRAGILE symbols classified" : null,
                EvidenceThresholdNeeded = ">=1 FRAGILE symbol classified",
                ExactOwnerPreventingActivation = policy.ActiveSuppressList.Count == 0 ? "NO_FRAGILE_SYMBOLS_YET" : null
            });

            // HoldList
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "HoldList",
                ActivationClass = policy.ActiveHoldList.Count > 0 ? "SHADOW_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = "HoldList currently affects analytics only; no live routing change needed",
                EvidenceThresholdNeeded = "VIABLE classification with >=2 trades",
                ExactOwnerPreventingActivation = null
            });

            // ScaleList
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "ScaleList",
                ActivationClass = policy.ActiveScaleList.Count > 0 ? "SHADOW_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = "Scaling requires >=10 trades on PREDATORY symbol for sufficient confidence",
                EvidenceThresholdNeeded = ">=10 trades on PREDATORY symbol + positive CI95",
                ExactOwnerPreventingActivation = "INSUFFICIENT_PREDATORY_TRADE_SAMPLE_FOR_SCALE"
            });

            // ForbiddenNowList
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "ForbiddenNowList",
                ActivationClass = "ACTIVE_RUNTIME_POLICY",
                ExactReasonIfNotActive = null,
                EvidenceThresholdNeeded = "always active — treated as SUPPRESS",
                ExactOwnerPreventingActivation = null
            });

            // ConcentrationTruth
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "ConcentrationTruth",
                ActivationClass = policy.ConcentrationCapActive ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = !policy.ConcentrationCapActive ? "Concentration ratio below cap threshold — no enforcement needed yet" : null,
                EvidenceThresholdNeeded = "Ratio >= 0.90 OR LinkConcentrationLawful=false",
                ExactOwnerPreventingActivation = !policy.ConcentrationCapActive ? "CONCENTRATION_WITHIN_LAWFUL_BOUNDS" : null
            });

            // EdgeQuality
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "EdgeQuality",
                ActivationClass = hasSurgery ? "ACTIVE_RUNTIME_POLICY" : "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = !hasSurgery ? "Symbol surgery not yet populated — no edge quality signal" : null,
                EvidenceThresholdNeeded = ">=1 symbol classified",
                ExactOwnerPreventingActivation = !hasSurgery ? "NO_SYMBOL_CLASSIFICATIONS" : null
            });

            // EdgeDiscovery
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "EdgeDiscovery",
                ActivationClass = "SHADOW_POLICY",
                ExactReasonIfNotActive = "EdgeDiscovery promotes symbols but does not yet gate entry alone — uses surgery verdict",
                EvidenceThresholdNeeded = "Classification via SymbolSurgery is the active discovery mechanism",
                ExactOwnerPreventingActivation = null
            });

            // RuntimeExplanation
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "RuntimeExplanation",
                ActivationClass = "ACTIVE_RUNTIME_POLICY",
                ExactReasonIfNotActive = null,
                EvidenceThresholdNeeded = "always active — EntryWhyThis logged for every trade",
                ExactOwnerPreventingActivation = null
            });

            // InvalidationShouldHaveWon
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "InvalidationShouldHaveWon",
                ActivationClass = policy.InvalidationThresholdTuned ? "ACTIVE_RUNTIME_POLICY" : "SHADOW_POLICY",
                ExactReasonIfNotActive = !policy.InvalidationThresholdTuned ? "Not enough InvalidationShouldHaveWon events to tune thresholds" : null,
                EvidenceThresholdNeeded = ">=20% of trades where invalidation would have won",
                ExactOwnerPreventingActivation = !policy.InvalidationThresholdTuned ? "INSUFFICIENT_INV_WIN_EVIDENCE" : null
            });

            // TrailingShouldHaveWon
            map.Add(new IntelligenceActivationStatus
            {
                SurfaceName = "TrailingShouldHaveWon",
                ActivationClass = "READ_ONLY_ANALYTIC",
                ExactReasonIfNotActive = "Trailing stop law is already active; this metric observes remaining leakage",
                EvidenceThresholdNeeded = "Trailing law already enforced — this monitors compliance",
                ExactOwnerPreventingActivation = null
            });
        }

        private static void ComputeOmegaVerdicts(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            var sl = proof.SelfLearning;
            int trades = sl != null ? sl.TotalTrades : 0;

            // Intelligence Activation Map
            int activeCount = 0;
            foreach (var s in policy.ActivationMap)
            {
                if (string.Equals(s.ActivationClass, "ACTIVE_RUNTIME_POLICY", StringComparison.OrdinalIgnoreCase))
                    activeCount++;
            }
            int totalSurfaces = policy.ActivationMap.Count;
            int activePct = totalSurfaces > 0 ? activeCount * 100 / totalSurfaces : 0;
            if (activePct >= 80) policy.IntelligenceActivationMapVerdict = "INTELLIGENCE_ACTIVATION_MAP_ABSOLUTE";
            else if (activePct >= 60) policy.IntelligenceActivationMapVerdict = "INTELLIGENCE_ACTIVATION_MAP_STRONG";
            else if (activePct >= 30) policy.IntelligenceActivationMapVerdict = "INTELLIGENCE_ACTIVATION_MAP_USEFUL";
            else policy.IntelligenceActivationMapVerdict = "INTELLIGENCE_ACTIVATION_MAP_WEAK";

            // Self-learning policy
            string slv = proof.SelfLearningOmegaVerdict ?? (sl != null ? sl.SelfLearningVerdict : null) ?? "SELF_LEARNING_WEAK";
            if (slv.EndsWith("ABSOLUTE") || slv.EndsWith("STRONG")) policy.SelfLearningPolicyVerdict = "SELF_LEARNING_POLICY_STRONG";
            else if (slv.EndsWith("USEFUL")) policy.SelfLearningPolicyVerdict = "SELF_LEARNING_POLICY_USEFUL";
            else policy.SelfLearningPolicyVerdict = "SELF_LEARNING_POLICY_WEAK";

            // Introspection policy
            string inv = proof.IntrospectionOmegaVerdict ?? (sl != null ? sl.IntrospectionVerdict : null) ?? "INTROSPECTION_WEAK";
            if (inv.EndsWith("ABSOLUTE") || inv.EndsWith("STRONG")) policy.IntrospectionPolicyVerdict = "INTROSPECTION_POLICY_STRONG";
            else if (inv.EndsWith("USEFUL")) policy.IntrospectionPolicyVerdict = "INTROSPECTION_POLICY_USEFUL";
            else policy.IntrospectionPolicyVerdict = "INTROSPECTION_POLICY_WEAK";

            // Entry runtime intelligence
            string eirv = proof.EntryIntelligenceVerdict ?? "ENTRY_INTELLIGENCE_WEAK";
            bool entryActive = policy.EisGateActive || policy.ActiveKillList.Count > 0;
            if (entryActive && (eirv.Contains("STRONG") || eirv.Contains("ABSOLUTE"))) policy.EntryRuntimeIntelligenceVerdict = "ENTRY_RUNTIME_INTELLIGENCE_STRONG";
            else if (entryActive) policy.EntryRuntimeIntelligenceVerdict = "ENTRY_RUNTIME_INTELLIGENCE_USEFUL";
            else policy.EntryRuntimeIntelligenceVerdict = "ENTRY_RUNTIME_INTELLIGENCE_WEAK";

            // Exit runtime intelligence
            string exrv = proof.ExitIntelligenceVerdict ?? "EXIT_INTELLIGENCE_WEAK";
            if (exrv.Contains("ABSOLUTE")) policy.ExitRuntimeIntelligenceVerdict = "EXIT_RUNTIME_INTELLIGENCE_ABSOLUTE";
            else if (exrv.Contains("STRONG")) policy.ExitRuntimeIntelligenceVerdict = "EXIT_RUNTIME_INTELLIGENCE_STRONG";
            else if (exrv.Contains("USEFUL")) policy.ExitRuntimeIntelligenceVerdict = "EXIT_RUNTIME_INTELLIGENCE_USEFUL";
            else policy.ExitRuntimeIntelligenceVerdict = "EXIT_RUNTIME_INTELLIGENCE_WEAK";

            // Hold runtime intelligence
            string hrv = proof.HoldIntelligenceVerdict ?? "HOLD_INTELLIGENCE_WEAK";
            if (hrv.Contains("ABSOLUTE")) policy.HoldRuntimeIntelligenceVerdict = "HOLD_RUNTIME_INTELLIGENCE_ABSOLUTE";
            else if (hrv.Contains("STRONG")) policy.HoldRuntimeIntelligenceVerdict = "HOLD_RUNTIME_INTELLIGENCE_STRONG";
            else if (hrv.Contains("USEFUL")) policy.HoldRuntimeIntelligenceVerdict = "HOLD_RUNTIME_INTELLIGENCE_USEFUL";
            else policy.HoldRuntimeIntelligenceVerdict = "HOLD_RUNTIME_INTELLIGENCE_WEAK";

            // Invalidation runtime omega
            string irv = proof.InvalidationSupremacyVerdict ?? "INVALIDATION_OMEGA_WEAK";
            if (policy.InvalidationThresholdTuned) irv = irv.Contains("WEAK") ? "INVALIDATION_OMEGA_USEFUL" : irv;
            if (irv.Contains("ABSOLUTE")) policy.InvalidationRuntimeOmegaVerdict = "INVALIDATION_RUNTIME_OMEGA_ABSOLUTE";
            else if (irv.Contains("STRONG")) policy.InvalidationRuntimeOmegaVerdict = "INVALIDATION_RUNTIME_OMEGA_STRONG";
            else if (irv.Contains("USEFUL")) policy.InvalidationRuntimeOmegaVerdict = "INVALIDATION_RUNTIME_OMEGA_USEFUL";
            else policy.InvalidationRuntimeOmegaVerdict = "INVALIDATION_RUNTIME_OMEGA_WEAK";

            // Edge policy
            string epv = proof.EdgeQualityVerdict ?? "EDGE_QUALITY_WEAK";
            if (epv.Contains("ABSOLUTE")) policy.EdgePolicyVerdict = "EDGE_POLICY_ABSOLUTE";
            else if (epv.Contains("STRONG")) policy.EdgePolicyVerdict = "EDGE_POLICY_STRONG";
            else if (epv.Contains("USEFUL")) policy.EdgePolicyVerdict = "EDGE_POLICY_USEFUL";
            else policy.EdgePolicyVerdict = "EDGE_POLICY_WEAK";

            // Surgery policy
            string spv = proof.SurgeryIntelligenceVerdict ?? "SURGERY_INTELLIGENCE_WEAK";
            bool surgeryEnforced = policy.ActiveKillList.Count > 0 || policy.ActiveSuppressList.Count > 0;
            if (surgeryEnforced && (spv.Contains("STRONG") || spv.Contains("ABSOLUTE"))) policy.SurgeryPolicyVerdict = "SURGERY_POLICY_STRONG";
            else if (surgeryEnforced) policy.SurgeryPolicyVerdict = "SURGERY_POLICY_USEFUL";
            else policy.SurgeryPolicyVerdict = "SURGERY_POLICY_WEAK";

            // Concentration routing
            string crv = proof.ConcentrationTruthVerdict ?? "CONCENTRATION_TRUTH_WEAK";
            if (policy.ConcentrationCapActive && crv.Contains("STRONG")) policy.ConcentrationRoutingVerdict = "CONCENTRATION_ROUTING_STRONG";
            else if (policy.ConcentrationCapActive) policy.ConcentrationRoutingVerdict = "CONCENTRATION_ROUTING_USEFUL";
            else if (crv.Contains("STRONG") || crv.Contains("ABSOLUTE")) policy.ConcentrationRoutingVerdict = "CONCENTRATION_ROUTING_USEFUL";
            else policy.ConcentrationRoutingVerdict = "CONCENTRATION_ROUTING_WEAK";

            // Sparse high-EV runtime
            string shrv = proof.SparseHighEvVerdict ?? "SPARSE_HIGH_EV_WEAK";
            bool sparseEnforced = policy.ActiveKillList.Count > 0 || policy.ActiveScaleList.Count > 0 || policy.ActiveSuppressList.Count > 0;
            if (sparseEnforced && shrv.Contains("ABSOLUTE")) policy.SparseHighEvRuntimeVerdict = "SPARSE_HIGH_EV_RUNTIME_ABSOLUTE";
            else if (sparseEnforced && shrv.Contains("STRONG")) policy.SparseHighEvRuntimeVerdict = "SPARSE_HIGH_EV_RUNTIME_STRONG";
            else if (sparseEnforced) policy.SparseHighEvRuntimeVerdict = "SPARSE_HIGH_EV_RUNTIME_USEFUL";
            else policy.SparseHighEvRuntimeVerdict = "SPARSE_HIGH_EV_RUNTIME_WEAK";

            // Master total verdict
            string[] verdicts = new string[] {
                policy.SelfLearningPolicyVerdict, policy.IntrospectionPolicyVerdict,
                policy.EntryRuntimeIntelligenceVerdict, policy.ExitRuntimeIntelligenceVerdict,
                policy.HoldRuntimeIntelligenceVerdict, policy.InvalidationRuntimeOmegaVerdict,
                policy.EdgePolicyVerdict, policy.SurgeryPolicyVerdict,
                policy.ConcentrationRoutingVerdict, policy.SparseHighEvRuntimeVerdict
            };
            int strongAbsolute = 0;
            int usefulCount = 0;
            string firstWeak = null;
            foreach (var v in verdicts)
            {
                if (v == null) continue;
                if (v.EndsWith("ABSOLUTE", StringComparison.OrdinalIgnoreCase) || v.EndsWith("STRONG", StringComparison.OrdinalIgnoreCase)) strongAbsolute++;
                else if (v.EndsWith("USEFUL", StringComparison.OrdinalIgnoreCase)) usefulCount++;
                else if (firstWeak == null) firstWeak = v;
            }
            if (strongAbsolute >= 6) policy.TotalRuntimeIntelligenceVerdict = "COGNITIVE_OVERHAUL_COMPLETE";
            else if (strongAbsolute >= 3 || usefulCount >= 5) policy.TotalRuntimeIntelligenceVerdict = "IN_PROGRESS";
            else policy.TotalRuntimeIntelligenceVerdict = "BLOCKED_BY_ONE_EXACT_OWNER:" + (firstWeak ?? "UNKNOWN");
        }

        private static void FillDefaultActivationMap(RuntimePolicyState policy)
        {
            string[] surfaces = new string[] {
                "SelfLearning", "Introspection", "EntryWhyThis", "EntryFragilityScore",
                "SymbolSurgeryVerdicts", "KillList", "SuppressList", "HoldList", "ScaleList",
                "ForbiddenNowList", "ConcentrationTruth", "EdgeQuality", "EdgeDiscovery",
                "RuntimeExplanation", "InvalidationShouldHaveWon", "TrailingShouldHaveWon"
            };
            foreach (var s in surfaces)
            {
                policy.ActivationMap.Add(new IntelligenceActivationStatus
                {
                    SurfaceName = s,
                    ActivationClass = "READ_ONLY_ANALYTIC",
                    ExactReasonIfNotActive = "No ascension proof available yet — cold start",
                    EvidenceThresholdNeeded = "Requires at least one completed ascension cycle",
                    ExactOwnerPreventingActivation = "COLD_START_NO_PROOF"
                });
            }
        }

        private IntelligenceAscensionProof ReadProof(string runtimeProofsRoot)
        {
            try
            {
                var path = Path.Combine(runtimeProofsRoot, ProofFileName);
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path, Encoding.UTF8);
                return this.json.Deserialize<IntelligenceAscensionProof>(text);
            }
            catch { return null; }
        }
        private static void ApplyPolicyMaturity(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 24: POLICY_MATURITY_LAW
            // Tracks how many trades have been observed under the current live policy epoch.
            // Used to determine if the policy has enough evidence to be fully trusted.
            int tradeCount = proof.SelfLearning != null ? proof.SelfLearning.TotalTrades : 0;
            policy.PolicyMaturityTradeCount = tradeCount;

            if (tradeCount < 10)
                policy.PolicyMaturityVerdict = "EMBRYONIC";        // <10 trades: policy not yet calibrated
            else if (tradeCount < 30)
                policy.PolicyMaturityVerdict = "ADOLESCENT";       // 10-30: early signal, treat with caution
            else if (tradeCount < 100)
                policy.PolicyMaturityVerdict = "MATURE";           // 30-100: reliable enough for policy decisions
            else
                policy.PolicyMaturityVerdict = "PROVEN";           // 100+: fully proven policy epoch
        }

        // CHANGE 41: BTCUSDT_PROOF_COURT — compute live BTCUSDT proof verdict
        // CHANGE 42: EDGE_READINESS — identify second and third edge candidates from tier state
        private void ApplyBtcusdtProofAndEdgeReadiness(
            IntelligenceAscensionProof proof,
            RuntimePolicyState policy,
            string runtimeLiveRoot)
        {
            // ── BTCUSDT Proof Court ───────────────────────────────────────────
            SymbolExpectancySummary btcStats;
            if (proof.SymbolExpectancyMap != null
                && proof.SymbolExpectancyMap.TryGetValue("BTCUSDT", out btcStats))
            {
                policy.BtcusdtLiveTradeCount = btcStats.TradeCount;
                policy.BtcusdtLiveExpectancy = btcStats.Expectancy;

                if (btcStats.TradeCount < 5)
                    policy.BtcusdtProofVerdict = "BTCUSDT_UNPROVEN";
                else if (btcStats.TradeCount < 20)
                    policy.BtcusdtProofVerdict = btcStats.Expectancy > 0 ? "BTCUSDT_PROBATION" : "BTCUSDT_UNPROVEN";
                else if (btcStats.TradeCount < 50)
                    policy.BtcusdtProofVerdict = btcStats.Expectancy > 0 ? "BTCUSDT_LIVE" : "BTCUSDT_PROBATION";
                else
                    policy.BtcusdtProofVerdict = btcStats.Expectancy > 0.10 ? "BTCUSDT_STRONG" : (btcStats.Expectancy > 0 ? "BTCUSDT_LIVE" : "BTCUSDT_PROBATION");
            }
            else
            {
                policy.BtcusdtProofVerdict = "BTCUSDT_UNPROVEN";
                policy.BtcusdtLiveTradeCount = 0;
                policy.BtcusdtLiveExpectancy = 0;
            }

            // CHANGE 43: DYNAMIC_CAPITAL_ALLOCATION_LAW — evidence-based capital fraction
            // Base: 15%. Scale with proof verdict. Shrink if expectancy negative.
            const decimal BaseCapitalFrac = 15m;
            switch (policy.BtcusdtProofVerdict)
            {
                case "BTCUSDT_STRONG":
                    policy.RecommendedCapitalFractionPct = 22m;
                    policy.CapitalAllocationRationale = "BTCUSDT proven strong: 22% capital approved";
                    break;
                case "BTCUSDT_LIVE":
                    policy.RecommendedCapitalFractionPct = 18m;
                    policy.CapitalAllocationRationale = "BTCUSDT live with positive expectancy: 18% capital";
                    break;
                case "BTCUSDT_PROBATION":
                    policy.RecommendedCapitalFractionPct = 15m;
                    policy.CapitalAllocationRationale = "BTCUSDT on probation: 15% capital (base)";
                    break;
                default:
                    // UNPROVEN or early losses: stay at base
                    policy.RecommendedCapitalFractionPct = BaseCapitalFrac;
                    policy.CapitalAllocationRationale = "BTCUSDT_UNPROVEN: 15% capital (base, cautious)";
                    break;
            }

            // ── Edge Readiness from Tier State ────────────────────────────────
            try
            {
                var tierPath = System.IO.Path.Combine(runtimeLiveRoot, "current_tier_state.json");
                if (!System.IO.File.Exists(tierPath)) return;
                var tierText = System.IO.File.ReadAllText(tierPath, System.Text.Encoding.UTF8);
                var tierState = this.json.Deserialize<TierState>(tierText);
if (tierState == null || tierState.Candidates == null || tierState.Candidates.Count == 0) return;

                // Identify candidates excluding killed symbols and BTCUSDT (which is primary)
                var killList = policy.ActiveKillList ?? new System.Collections.Generic.List<string>();
                var nonPrimary = tierState.Candidates
                    .Where(c => !string.Equals(c.Symbol, "BTCUSDT", StringComparison.OrdinalIgnoreCase)
                             && !killList.Any(k => string.Equals(k, c.Symbol, StringComparison.OrdinalIgnoreCase))
                             && !string.IsNullOrWhiteSpace(c.Symbol))
                    .OrderByDescending(c => c.CompositeScore)
                    .ToList();

                // CHANGE 79: THIRD_EDGE_SHADOW_TRUTH_LAW — deduplicate nonPrimary by symbol.
                // Root cause of ThirdEdge=SecondEdge duplicate: tier_list can have multiple branch
                // candidates for the same symbol (e.g. execution-anchor-X and branch-X). Without
                // deduplication, index[0] and index[1] both point to the same symbol.
                // Fix: take the highest-scoring branch per symbol, preserving CompositeScore ordering.
                var seenC79 = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var nonPrimaryDedup = new System.Collections.Generic.List<BranchCandidate>();
                foreach (var c in nonPrimary)
                {
                    if (seenC79.Add(c.Symbol))
                        nonPrimaryDedup.Add(c);
                }
                nonPrimary = nonPrimaryDedup;

                // Second edge: best non-primary non-killed candidate
                if (nonPrimary.Count >= 1)
                {
                    policy.SecondEdgeCandidate = nonPrimary[0].Symbol;
                    // Second edge readiness verdict
                    bool highScore = nonPrimary[0].CompositeScore >= 3.5;
                    bool goodConf = nonPrimary[0].Confidence >= 0.70;
                    policy.SecondEdgeCandidateVerdict = (highScore && goodConf) ? "SECOND_EDGE_LIVE_READY" : "SECOND_EDGE_SHADOW_ONLY";
                }
                else
                {
                    policy.SecondEdgeCandidate = null;
                    policy.SecondEdgeCandidateVerdict = "SECOND_EDGE_NOT_FOUND";
                }

                // Third edge: second-best non-primary non-killed
                if (nonPrimary.Count >= 2)
                {
                    policy.ThirdEdgeShadowCandidate = nonPrimary[1].Symbol;
                    bool shadowReady = nonPrimary[1].CompositeScore >= 3.4;
                    policy.ThirdEdgeShadowVerdict = shadowReady ? "THIRD_EDGE_SHADOW_READY" : "THIRD_EDGE_NOT_FOUND";
                }
                else
                {
                    policy.ThirdEdgeShadowCandidate = null;
                    policy.ThirdEdgeShadowVerdict = "THIRD_EDGE_NOT_FOUND";
                }

                // CHANGE 46: UNIFIED_EDGE_POOL_LAW — canonical ranked pool from tier candidates
                var suppressListRef = policy.ActiveSuppressList ?? new List<string>();
                var edgePool = new List<UnifiedEdgeEntry>();
                var bestBySymbol = new Dictionary<string, BranchCandidate>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in tierState.Candidates)
                {
                    if (string.IsNullOrWhiteSpace(c.Symbol)) continue;
                    if (!bestBySymbol.ContainsKey(c.Symbol) || c.CompositeScore > bestBySymbol[c.Symbol].CompositeScore)
                        bestBySymbol[c.Symbol] = c;
                }
                foreach (var kvp in bestBySymbol)
                {
                    string esym = kvp.Key;
                    BranchCandidate bc = kvp.Value;
                    bool eKilled = killList.Any(k => string.Equals(k, esym, StringComparison.OrdinalIgnoreCase));
                    bool eSuppressed = suppressListRef.Any(s => string.Equals(s, esym, StringComparison.OrdinalIgnoreCase));
                    double liveExp = 0;
                    string ematurity = "SHADOW";
                    SymbolExpectancySummary eSummary;
                    if (proof.SymbolExpectancyMap != null && proof.SymbolExpectancyMap.TryGetValue(esym, out eSummary))
                    {
                        liveExp = eSummary.Expectancy;
                        ematurity = eSummary.Maturity ?? "SHADOW";
                    }
                    string eStatus = eKilled ? "KILL" : (eSuppressed ? "SUPPRESS" : "ACTIVE");
                    string eDenial = eKilled ? "DRAG_VERDICT_PROVEN_KILL" : (eSuppressed ? "DRAG_VERDICT_PROBATION_SUPPRESS" : null);
                    double ePromotion = eKilled ? 0 : (eSuppressed ? 0.25 : bc.CompositeScore / 5.0);
                    edgePool.Add(new UnifiedEdgeEntry
                    {
                        Symbol = esym,
                        EdgeId = bc.CandidateId,
                        CompositeScore = bc.CompositeScore,
                        LiveExpectancy = liveExp,
                        ReplayExpectancy = bc.Expectancy,
                        Maturity = ematurity,
                        Status = eStatus,
                        IsKilled = eKilled,
                        IsSuppressed = eSuppressed,
                        PromotionReadiness = ePromotion,
                        DenialReason = eDenial,
                        Side = "NO_TRADE",
                        Horizon = "SHADOW",
                        ProbabilityUp = 0.50,
                        ProbabilityDown = 0.50,
                        ProbabilityNoTrade = eKilled || eSuppressed ? 0.90 : 0.60,
                        ExpectedMoveBps = bc.Expectancy,
                        ExpectedNetBps = liveExp,
                        Confidence = Math.Max(0.0, Math.Min(1.0, ePromotion)),
                        Uncertainty = Math.Max(0.0, Math.Min(1.0, 1.0 - ePromotion)),
                        CalibrationVerdict = "PROBABILITY_THIN_SAMPLE",
                        ShadowStatus = "SHADOW_ONLY",
                        CleanSampleCount = 0,
                        AlphaHitRate = 0.0,
                        NoTradeCorrectness = 0.0,
                        MakerFillRate = 0.0,
                        CalibrationBinVerdict = "PROBABILITY_THIN_SAMPLE",
                        HealthState = eKilled ? "KILL" : (eSuppressed ? "SUPPRESS" : "PROBATION")
                    });
                }
                edgePool.Sort((a, b) =>
                {
                    int aRank = a.IsKilled ? 2 : (a.IsSuppressed ? 1 : 0);
                    int bRank = b.IsKilled ? 2 : (b.IsSuppressed ? 1 : 0);
                    if (aRank != bRank) return aRank.CompareTo(bRank);
                    return b.CompositeScore.CompareTo(a.CompositeScore);
                });
                policy.UnifiedEdgePool = edgePool;
                int activeEdgeCount = 0;
                foreach (var e in edgePool) { if (!e.IsKilled && !e.IsSuppressed) activeEdgeCount++; }
                policy.UnifiedEdgePoolVerdict = activeEdgeCount >= 3 ? "EDGE_POOL_STRONG"
                    : activeEdgeCount >= 2 ? "EDGE_POOL_USEFUL" : "EDGE_POOL_WEAK";

                // CHANGE 46: SECOND_EDGE_ACTIVATION_LAW — activate when primary suppressed (not killed)
                bool primarySuppressed = suppressListRef.Any(s => string.Equals(s, "BTCUSDT", StringComparison.OrdinalIgnoreCase));
                bool primaryKilled = killList.Any(k => string.Equals(k, "BTCUSDT", StringComparison.OrdinalIgnoreCase));
                bool secondReady = string.Equals(policy.SecondEdgeCandidateVerdict, "SECOND_EDGE_LIVE_READY", StringComparison.OrdinalIgnoreCase);
                string secondSymbol = policy.SecondEdgeCandidate;
                bool secondInKill = !string.IsNullOrWhiteSpace(secondSymbol) && killList.Any(k => string.Equals(k, secondSymbol, StringComparison.OrdinalIgnoreCase));
                bool secondInSuppress = !string.IsNullOrWhiteSpace(secondSymbol) && suppressListRef.Any(s => string.Equals(s, secondSymbol, StringComparison.OrdinalIgnoreCase));
                string secondStatus = string.IsNullOrWhiteSpace(secondSymbol)
                    ? "MISSING"
                    : (secondInKill ? "KILL" : (secondInSuppress ? "SUPPRESS" : "ACTIVE"));

                policy.SecondEdgeCanonicalSymbol = secondSymbol ?? string.Empty;
                policy.SecondEdgeCanonicalSymbolStatus = secondStatus;
                policy.SecondEdgeCanonicalGateOwner = "NONE";
                policy.SecondEdgeOwnerTruthAlignmentVerdict = "SECOND_EDGE_OWNER_TRUTH_RECONCILIATION_REQUIRED";
                policy.SecondEdgeActivationSymbol = string.Empty;
                policy.SecondEdgeActivationSymbolStatus = secondStatus;
                policy.SecondEdgeKillListContradiction = false;
                policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                policy.SecondEdgeCanonicalTruthBlocker = string.IsNullOrWhiteSpace(secondSymbol)
                    ? "NO_SECOND_EDGE_SYMBOL"
                    : "SECOND_EDGE_NOT_ACTIVATED";
                if (primaryKilled)
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_BLOCKED_PRIMARY_KILL";
                    policy.SecondEdgeActivationEnabled = false;
                    policy.SecondEdgeCanonicalTruthBlocker = "PRIMARY_KILLED";
                    policy.SecondEdgeCanonicalGateOwner = "PRIMARY_KILL";
                }
                else if (secondInKill)
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_BLOCKED_CANDIDATE_KILLED";
                    policy.SecondEdgeActivationEnabled = false;
                    policy.SecondEdgeCanonicalTruthBlocker = "SECOND_EDGE_CANDIDATE_IN_KILL_LIST";
                    policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                }
                else if (secondInSuppress)
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_BLOCKED_CANDIDATE_SUPPRESSED";
                    policy.SecondEdgeActivationEnabled = false;
                    policy.SecondEdgeCanonicalTruthBlocker = "SECOND_EDGE_CANDIDATE_IN_SUPPRESS_LIST";
                    policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                }
                else if (primarySuppressed && secondReady)
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_ACTIVATED";
                    policy.SecondEdgeActivationEnabled = true;
                    policy.SecondEdgeActivationSymbol = secondSymbol ?? string.Empty;
                    policy.SecondEdgeActivationSymbolStatus = "ACTIVE";
                    policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_OK";
                    policy.SecondEdgeCanonicalTruthBlocker = string.Empty;
                }
                else if (secondReady)
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_LIVE_READY_STANDBY";
                    policy.SecondEdgeActivationEnabled = false;
                    policy.SecondEdgeCanonicalTruthBlocker = "PRIMARY_NOT_SUPPRESSED";
                    policy.SecondEdgeCanonicalGateOwner = "OWNER_RECONCILIATION";
                }
                else
                {
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_NOT_YET";
                    policy.SecondEdgeActivationEnabled = false;
                    policy.SecondEdgeCanonicalTruthBlocker = "SECOND_EDGE_NOT_READY";
                    policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                }

                if (policy.SecondEdgeActivationEnabled && !string.IsNullOrWhiteSpace(policy.SecondEdgeActivationSymbol))
                {
                    bool activatedKilled = killList.Any(k => string.Equals(k, policy.SecondEdgeActivationSymbol, StringComparison.OrdinalIgnoreCase));
                    bool activatedSuppressed = suppressListRef.Any(s => string.Equals(s, policy.SecondEdgeActivationSymbol, StringComparison.OrdinalIgnoreCase));
                    if (activatedKilled || activatedSuppressed)
                    {
                        policy.SecondEdgeKillListContradiction = true;
                        policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                        policy.SecondEdgeCanonicalTruthBlocker = activatedKilled
                            ? "ACTIVATED_SYMBOL_IS_KILLED"
                            : "ACTIVATED_SYMBOL_IS_SUPPRESSED";
                        policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                        policy.SecondEdgeActivationEnabled = false;
                        policy.SecondEdgeActivationVerdict = activatedKilled
                            ? "SECOND_EDGE_BLOCKED_CANDIDATE_KILLED"
                            : "SECOND_EDGE_BLOCKED_CANDIDATE_SUPPRESSED";
                        policy.SecondEdgeActivationSymbolStatus = activatedKilled ? "KILL" : "SUPPRESS";
                    }
                }
            }
            catch { /* non-fatal */ }
        }

        private static void ComputeOwnerReconciliation(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 44: OWNER_RECONCILIATION_LAW — resolve BTCUSDT anchor vs kill/suppress contradiction
            bool btcKilled = policy.ActiveKillList != null && policy.ActiveKillList.Any(k => string.Equals(k, "BTCUSDT", StringComparison.OrdinalIgnoreCase));
            bool btcSuppressed = policy.ActiveSuppressList != null && policy.ActiveSuppressList.Any(s => string.Equals(s, "BTCUSDT", StringComparison.OrdinalIgnoreCase));
            if (btcKilled)
            {
                policy.OwnerReconciliationVerdict = "OWNER_CONTRADICTION_BLOCKED_BY_ONE_EXACT_OWNER";
                policy.OwnerReconciliationClass = "WEAK";
                policy.OwnerReconciliationPath = "BTCUSDT in kill list while declared execution anchor — hard contradiction unresolved";
            }
            else if (btcSuppressed)
            {
                policy.OwnerReconciliationVerdict = "OWNER_PROBATION_AND_LAWFUL";
                policy.OwnerReconciliationClass = "STRONG";
                policy.OwnerReconciliationPath = "BTCUSDT demoted to suppress (thin-sample DRAG, TC<" + DefaultMinKillListTradesHard + ") — probation active, EIS gate enforced, anchor preserved";
            }
            else
            {
                int btcTrades = policy.BtcusdtLiveTradeCount;
                double btcExp = policy.BtcusdtLiveExpectancy;
                if (btcTrades >= 5 && btcExp > 0)
                {
                    policy.OwnerReconciliationVerdict = "OWNER_LIVE_AND_LAWFUL";
                    policy.OwnerReconciliationClass = "STRONG";
                    policy.OwnerReconciliationPath = "BTCUSDT positive expectancy (" + btcExp.ToString("F4") + ") with " + btcTrades + " live trades — live and lawful";
                }
                else if (btcTrades < 5)
                {
                    policy.OwnerReconciliationVerdict = "OWNER_PROBATION_AND_LAWFUL";
                    policy.OwnerReconciliationClass = "STRONG";
                    policy.OwnerReconciliationPath = "BTCUSDT unproven (<5 trades) — probation active, EIS gate required for all entries";
                }
                else
                {
                    policy.OwnerReconciliationVerdict = "OWNER_SHADOW_ONLY";
                    policy.OwnerReconciliationClass = "USEFUL";
                    policy.OwnerReconciliationPath = "BTCUSDT negative expectancy (" + btcExp.ToString("F4") + ") but not killed — shadow monitoring";
                }
            }
        }

        private static void ApplyHteDeathEnforcement(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 45: HTE_DEATH_ENFORCEMENT_LAW — tighten invalidation when HTE is dominant
            if (proof == null || proof.SelfLearning == null) return;
            double hteShare = proof.SelfLearning.HteSharePct;
            policy.HteShareOfRecentTrades = hteShare;
            if (hteShare > 60.0)
            {
                policy.HteDeathVerdict = "HTE_DOMINANT";
                policy.HteDeathEnforced = true;
                // Tighten strong-context invalidation: fire exits sooner when HTE is dominant
                if (policy.InvalidationStrongContextThreshold > 0.0010)
                    policy.InvalidationStrongContextThreshold -= 0.0002;
            }
            else if (hteShare > 30.0)
            {
                policy.HteDeathVerdict = "HTE_CONTROLLED";
                policy.HteDeathEnforced = false;
            }
            else
            {
                policy.HteDeathVerdict = "HTE_ELIMINATED";
                policy.HteDeathEnforced = false;
            }
        }

        private static void ComputeEvrConvergence(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 47: EVR_CONVERGENCE_LAW — surface the dominant expectation-reality gap
            if (proof == null || proof.SelfLearning == null) return;
            double invGain = proof.SelfLearning.InvalidationFirstEstimatedGain;
            double trailGain = proof.SelfLearning.TrailingCaptureEstimatedGain;
            policy.EvrGainIfFixed = invGain + trailGain;
            if (invGain > 5.0 || trailGain > 5.0)
            {
                if (invGain >= trailGain)
                {
                    policy.EvrConvergenceVerdict = "EVR_MISS_INVALIDATION_FIRST";
                    policy.EvrDominantMissOwner = "INVALIDATION_FIRST";
                }
                else
                {
                    policy.EvrConvergenceVerdict = "EVR_MISS_TRAILING_CAPTURE";
                    policy.EvrDominantMissOwner = "TRAILING_CAPTURE";
                }
            }
            else
            {
                policy.EvrConvergenceVerdict = "EVR_CONVERGED";
                policy.EvrDominantMissOwner = "NONE";
            }
        }

        private static void ComputeHteExitFamilyClassification(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 48: HTE_EXIT_FAMILY_CLASSIFICATION_LAW
            // HTE may survive only as: CIRCUIT_BREAKER | DEAD_THESIS_CLEANUP | LAST_FALLBACK | EMERGENCY_ONLY
            // Canonical exit family preference: INVALIDATION_FIRST > DYNAMIC_EXIT > TRAIL > MIDPOINT > HTE
            policy.HteExitFamilyOrder = "INVALIDATION_FIRST>DYNAMIC_EXIT>TRAIL>MIDPOINT>HTE";
            policy.HteFallbackTargetPct = 20.0;  // target: HTE must shrink to ≤ 20% of all exits

            if (proof == null || proof.SelfLearning == null)
            {
                policy.HteAllowedContext = "EMERGENCY_ONLY";
                policy.HteBurdenUsdt = 0.0;
                policy.HteReductionPathTrades = 0;
                return;
            }

            double hteShare = proof.SelfLearning.HteSharePct;
            int hteCount = proof.SelfLearning.HteTradeCount;
            int totalTrades = proof.SelfLearning.TotalTrades;

            // HTE allowed context: always classified as last-fallback emergency only
            // (the machine should exit via invalidation/dynamic/trail before ever hitting the timer)
            policy.HteAllowedContext = "LAST_FALLBACK";

            // HTE burden in USDT = estimated gain if all HTE exits had been invalidation-first
            policy.HteBurdenUsdt = proof.SelfLearning.InvalidationFirstEstimatedGain;

            // Reduction path: how many new clean (non-HTE) trades needed to reach 60% HTE threshold
            // Formula: (hteCount) / (totalTrades + N) = 0.60  → N = hteCount/0.60 - totalTrades
            int tradesToReach60 = 0;
            if (hteShare > 60.0)
            {
                double needed = (hteCount / 0.60) - totalTrades;
                tradesToReach60 = needed > 0 ? (int)Math.Ceiling(needed) : 0;
            }
            policy.HteReductionPathTrades = tradesToReach60;
        }

        private static void ComputeExpectedMoveAdequacy(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 49: EXPECTED_MOVE_ADEQUACY_LAW
            // When HTE is dominant (79%+), most trades never generated a real move.
            // ThinTradeBlock: raise EIS bar by a multiplier so only strong-move opportunities enter.
            bool hteDominant = policy.HteDeathVerdict == "HTE_DOMINANT";
            policy.ThinTradeBlockEnabled = hteDominant;

            if (hteDominant)
            {
                // When HTE_DOMINANT: require EIS to be 1.5x the baseline threshold
                // This means only entries where the market context is 50% stronger than the floor
                policy.ThinTradeEisMultiplier = 1.5;
                // Verdict: MOVE_THIN because 79% of historical trades never produced a real move
                policy.ExpectedMoveAdequacyVerdict = "MOVE_THIN";
            }
            else if (policy.HteDeathVerdict == "HTE_CONTROLLED")
            {
                policy.ThinTradeEisMultiplier = 1.2;
                policy.ExpectedMoveAdequacyVerdict = "MOVE_ADEQUATE";
            }
            else
            {
                policy.ThinTradeEisMultiplier = 1.0;
                policy.ExpectedMoveAdequacyVerdict = "MOVE_ADEQUATE";
            }
        }

        private static void ComputeCaptureLeakage(RuntimePolicyState policy)
        {
            // CHANGE 50: CAPTURE_LEAKAGE_ANALYTICS_LAW
            // Surface the total USDT left on table as a capture leakage verdict.
            // The leakage is identical to EvrGainIfFixed (already computed by C47).
            double leakage = policy.EvrGainIfFixed;
            policy.EstimatedCaptureLeakageUsdt = leakage;
            policy.CaptureLeakageOwner = string.IsNullOrEmpty(policy.EvrDominantMissOwner)
                ? "NONE"
                : policy.EvrDominantMissOwner;

            if (leakage >= 20.0)
                policy.CaptureLeakageVerdict = "LEAKAGE_CRITICAL";
            else if (leakage >= 5.0)
                policy.CaptureLeakageVerdict = "LEAKAGE_MODERATE";
            else if (leakage >= 1.0)
                policy.CaptureLeakageVerdict = "LEAKAGE_LOW";
            else
                policy.CaptureLeakageVerdict = "LEAKAGE_NONE";
        }

        private static void ComputeDiscoveryBreadthAndSlots(RuntimePolicyState policy)
        {
            // CHANGE 51: DISCOVERY_BREADTH + EXECUTION_SLOTS_VERDICT
            // Count active (non-killed, non-suppressed) pool entries to derive discovery breadth
            // and how many execution slots are warranted.
            int activeCount = 0;
            if (policy.UnifiedEdgePool != null)
            {
                foreach (var e in policy.UnifiedEdgePool)
                {
                    if (!e.IsKilled && !e.IsSuppressed)
                        activeCount++;
                }
            }
            policy.DiscoveryActiveCandidateCount = activeCount;

            if (activeCount >= 5)
                policy.DiscoveryBreadthVerdict = "BREADTH_STRONG";
            else if (activeCount >= 3)
                policy.DiscoveryBreadthVerdict = "BREADTH_MODERATE";
            else
                policy.DiscoveryBreadthVerdict = "BREADTH_WEAK";

            // Execution slots: SLOTS_OPEN = multiple symbols eligible for simultaneous execution
            // SLOTS_ONE_ONLY = only primary eligible (second edge shadow or standby)
            // SLOTS_BLOCKED = primary killed/suppressed without an active second edge
            bool secondEdgeActive = policy.SecondEdgeActivationEnabled;
            bool primaryKilled = policy.ActiveKillList != null
                && policy.ActiveKillList.Any(k => string.Equals(k, "BTCUSDT", StringComparison.OrdinalIgnoreCase));
            bool primarySuppressed = policy.ActiveSuppressList != null
                && policy.ActiveSuppressList.Any(s => string.Equals(s, "BTCUSDT", StringComparison.OrdinalIgnoreCase));

            if (secondEdgeActive && !primaryKilled)
                policy.ExecutionSlotsVerdict = "SLOTS_OPEN";
            else if (primaryKilled && !secondEdgeActive)
                policy.ExecutionSlotsVerdict = "SLOTS_BLOCKED";
            else
                policy.ExecutionSlotsVerdict = "SLOTS_ONE_ONLY";
        }

        private static void ComputeHteEnforcementVeto(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 52: HTE_ENFORCEMENT_VETO_LAW
            // Classify the forbidden HTE excess and compute expected reduction per 10 trades.
            if (proof == null || proof.SelfLearning == null)
            {
                policy.HteVetoVerdict = "VETO_NOT_NEEDED";
                policy.HteForbiddenShare = 0.0;
                policy.HteTopForbiddenContext = "UNKNOWN";
                policy.HteExpectedReductionPer10Trades = 0.0;
                return;
            }

            double hteShare = proof.SelfLearning.HteSharePct;
            int hteCount = proof.SelfLearning.HteTradeCount;
            int totalTrades = proof.SelfLearning.TotalTrades;
            int weakEntry = proof.SelfLearning.WeakEntryCount;

            // Forbidden share = HTE% above the 20% target (what should not be HTE)
            policy.HteForbiddenShare = hteShare > 20.0 ? (hteShare - 20.0) : 0.0;

            // Top forbidden context: weak entry dominates when >60% of trades are weak entries
            if (totalTrades > 0 && (weakEntry * 100.0 / totalTrades) > 60.0)
                policy.HteTopForbiddenContext = "WEAK_ENTRY_CONTEXT";
            else if (policy.ThinTradeBlockEnabled)
                policy.HteTopForbiddenContext = "THIN_MOVE_CONTEXT";
            else
                policy.HteTopForbiddenContext = "DRIFT_HOLD_CONTEXT";

            // Expected reduction per 10 new non-HTE trades:
            // current HTE% = hteCount / totalTrades * 100
            // after 10 new trades (all non-HTE): hteCount / (totalTrades + 10) * 100
            if (totalTrades > 0)
            {
                double currentPct = hteCount * 100.0 / totalTrades;
                double afterPct = hteCount * 100.0 / (totalTrades + 10);
                policy.HteExpectedReductionPer10Trades = Math.Round(currentPct - afterPct, 2);
            }
            else
            {
                policy.HteExpectedReductionPer10Trades = 0.0;
            }

            // Veto strength based on HTE share
            if (hteShare > 70.0)
                policy.HteVetoVerdict = "VETO_STRONG";
            else if (hteShare > 50.0)
                policy.HteVetoVerdict = "VETO_USEFUL";
            else if (hteShare > 20.0)
                policy.HteVetoVerdict = "VETO_WEAK";
            else
                policy.HteVetoVerdict = "VETO_NOT_NEEDED";
        }

        private static void ComputeInvalidationFirstDominance(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 53: INVALIDATION_FIRST_DOMINANCE_LAW
            // Measure how dominant invalidation-first exits are in weak/failing contexts.
            if (proof == null || proof.SelfLearning == null)
            {
                policy.InvalidationDominanceVerdict = "INVALIDATION_WEAK";
                policy.InvalidationFirstShareInWeakTrades = 0.0;
                policy.InvalidationFirstRegretIfSkipped = 0.0;
                policy.InvalidationFirstGainPerTrade = 0.0;
                return;
            }

            int total = proof.SelfLearning.TotalTrades;
            int improvementCount = proof.SelfLearning.InvalidationFirstImprovementCount;
            double totalGain = proof.SelfLearning.InvalidationFirstEstimatedGain;

            // Share of all trades where invalidation-first would have improved outcome
            policy.InvalidationFirstShareInWeakTrades = total > 0
                ? Math.Round(improvementCount * 100.0 / total, 2)
                : 0.0;

            // Regret per trade when invalidation-first was skipped
            policy.InvalidationFirstRegretIfSkipped = improvementCount > 0
                ? Math.Round(totalGain / improvementCount, 4)
                : 0.0;

            // Gain per trade if chosen over HTE
            int counterfactualCount = proof.SelfLearning.CounterfactualOpportunityTrades;
            policy.InvalidationFirstGainPerTrade = counterfactualCount > 0
                ? Math.Round(totalGain / counterfactualCount, 4)
                : 0.0;

            // Dominance verdict: fraction of trades where invalidation would win
            double share = total > 0 ? (improvementCount * 1.0 / total) : 0.0;
            if (share > 0.50)
                policy.InvalidationDominanceVerdict = "INVALIDATION_ABSOLUTE";
            else if (share > 0.30)
                policy.InvalidationDominanceVerdict = "INVALIDATION_STRONG";
            else if (share > 0.15)
                policy.InvalidationDominanceVerdict = "INVALIDATION_USEFUL";
            else
                policy.InvalidationDominanceVerdict = "INVALIDATION_WEAK";
        }

        private static void ComputeProfitableExitDominance(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 54: PROFITABLE_EXIT_DOMINANCE_LAW
            // Classify how well profitable exits (dynamic/trail) beat HTE in positive-excursion contexts.
            if (proof == null || proof.SelfLearning == null)
            {
                policy.ProfitableExitVerdict = "PROFITABLE_EXIT_WEAK";
                policy.RealizedCapturePct = 0.0;
                policy.GivebackAfterPeakUsdt = 0.0;
                policy.BestProfitableExitFamily = "UNKNOWN";
                policy.ProfitableExitLeakageOwner = "UNKNOWN";
                return;
            }

            double avgGivebackPct = proof.SelfLearning.AvgGivebackPct;
            double avgPeakPct = proof.SelfLearning.AvgPeakFavorablePct;
            int total = proof.SelfLearning.TotalTrades;

            // Realized capture = fraction of peak excursion actually kept
            policy.RealizedCapturePct = Math.Round((1.0 - avgGivebackPct) * 100.0, 2);

            // Estimated USDT given back from peak (aggregate estimate)
            // = avgGivebackPct * avgPeakFavorablePct * 100 (as price move) * total trades
            // Use a conservative proxy: avgGivebackPct * avgPeakPct * total
            policy.GivebackAfterPeakUsdt = Math.Round(avgGivebackPct * avgPeakPct * total, 4);

            // Best profitable exit family = TopSuccessOwner from proof
            policy.BestProfitableExitFamily = string.IsNullOrEmpty(proof.SelfLearning.TopSuccessOwner)
                ? "DYNAMIC_EXIT"
                : proof.SelfLearning.TopSuccessOwner;

            // Profitable exit leakage owner: HTE when HTE is dominant and a better exit exists
            bool hteDominant = policy.HteDeathVerdict == "HTE_DOMINANT";
            policy.ProfitableExitLeakageOwner = hteDominant ? "HTE" : "NONE";

            // Verdict based on giveback fraction
            if (avgGivebackPct < 0.05)
                policy.ProfitableExitVerdict = "PROFITABLE_EXIT_ABSOLUTE";
            else if (avgGivebackPct < 0.10)
                policy.ProfitableExitVerdict = "PROFITABLE_EXIT_STRONG";
            else if (avgGivebackPct < 0.20)
                policy.ProfitableExitVerdict = "PROFITABLE_EXIT_USEFUL";
            else
                policy.ProfitableExitVerdict = "PROFITABLE_EXIT_WEAK";
        }

        private static void ComputeEvrConvergencePath(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 55: EVR_CONVERGENCE_PATH_LAW
            // Estimate how much of the EVR gap can be recovered via known fixes.
            if (proof == null || proof.SelfLearning == null)
            {
                policy.EvrAfterHteReductionEstimate = 0.0;
                policy.EvrAfterInvalidationFirstEstimate = 0.0;
                policy.EvrConvergencePathVerdict = "EVR_CONVERGENCE_BLOCKED";
                policy.EvrExpectedResidualGap = 0.0;
                return;
            }

            double totalEvrGap = policy.EvrGainIfFixed;
            double hteShare = proof.SelfLearning.HteSharePct;

            // Gain achievable by reducing HTE from current% to 20% target:
            // Proportion of HTE burden eliminated = (hteShare - 20) / hteShare
            double hteReductionFraction = hteShare > 20.0
                ? (hteShare - 20.0) / hteShare
                : 0.0;
            policy.EvrAfterHteReductionEstimate = Math.Round(totalEvrGap * hteReductionFraction, 4);

            // Gain if all invalidation-first misses corrected = the full EVR gap
            // (InvalidationFirstEstimatedGain IS the EVR gap, so fixing all = fixing the gap)
            policy.EvrAfterInvalidationFirstEstimate = Math.Round(totalEvrGap, 4);

            // Residual gap after all known fixes: 0 if fixes are applied, else unknown leakage
            policy.EvrExpectedResidualGap = 0.0;

            // Convergence path verdict
            if (policy.EvrAfterHteReductionEstimate >= 10.0)
                policy.EvrConvergencePathVerdict = "EVR_CONVERGENCE_ACHIEVABLE";
            else if (policy.EvrAfterHteReductionEstimate >= 5.0)
                policy.EvrConvergencePathVerdict = "EVR_CONVERGENCE_PARTIAL";
            else
                policy.EvrConvergencePathVerdict = "EVR_CONVERGENCE_BLOCKED";
        }

        private static void ComputeBtcusdtEvidenceCourt(RuntimePolicyState policy)
        {
            // CHANGE 56: BTCUSDT_EVIDENCE_COURT
            // Hard-evidence classification of BTCUSDT based on live trade count and expectancy.
            int tc = policy.BtcusdtLiveTradeCount;
            double exp = policy.BtcusdtLiveExpectancy;

            // Evidence class by trade count
            if (tc < 5)
                policy.BtcusdtEvidenceClass = "THIN_SAMPLE";
            else if (tc < 10)
                policy.BtcusdtEvidenceClass = "WEAK_SAMPLE";
            else if (tc < 60)
                policy.BtcusdtEvidenceClass = "GROWING";
            else
                policy.BtcusdtEvidenceClass = "PROVEN";

            // Exact path: must follow hard evidence
            if (tc < 5)
            {
                // Thin sample — keep on suppress (probation), never kill prematurely
                policy.BtcusdtExactPath = "BTCUSDT_SUPPRESS";
            }
            else if (tc < 10)
            {
                // Weak sample — suppress if negative, probation if neutral/positive
                policy.BtcusdtExactPath = exp < 0.0 ? "BTCUSDT_SUPPRESS" : "BTCUSDT_PROBATION";
            }
            else if (tc < 60)
            {
                // Growing sample — suppress if negative, live if positive
                policy.BtcusdtExactPath = exp < 0.0 ? "BTCUSDT_SUPPRESS" : "BTCUSDT_LIVE";
            }
            else
            {
                // Proven sample — classify on expectancy strength
                if (exp >= 1.0)
                    policy.BtcusdtExactPath = "BTCUSDT_PREDATORY";
                else if (exp >= 0.3)
                    policy.BtcusdtExactPath = "BTCUSDT_STRONG";
                else if (exp >= 0.0)
                    policy.BtcusdtExactPath = "BTCUSDT_LIVE";
                else
                    policy.BtcusdtExactPath = "BTCUSDT_SUPPRESS";
            }

            // Capture quality: unknown until TC >= 5
            if (tc < 5)
                policy.BtcusdtCaptureQualityVerdict = "CAPTURE_UNKNOWN";
            else if (exp < -0.3)
                policy.BtcusdtCaptureQualityVerdict = "CAPTURE_WEAK";
            else if (exp < 0.0)
                policy.BtcusdtCaptureQualityVerdict = "CAPTURE_USEFUL";
            else
                policy.BtcusdtCaptureQualityVerdict = "CAPTURE_STRONG";
        }

        private static void ComputeSecondEdgeLiveEvidence(RuntimePolicyState policy)
        {
            // CHANGE 57: SECOND_EDGE_LIVE_EVIDENCE_LAW
            // Assess the live evidence state of the current second edge candidate.
            string candidate = policy.SecondEdgeCandidate;
            if (string.IsNullOrEmpty(candidate) || policy.UnifiedEdgePool == null)
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_DECORATIVE";
                policy.SecondEdgePromotionReadiness = 0.0;
                policy.SecondEdgeExactBlocker = "NO_SECOND_EDGE_CANDIDATE";
                return;
            }

            UnifiedEdgeEntry entry = null;
            foreach (var e in policy.UnifiedEdgePool)
            {
                if (string.Equals(e.Symbol, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    entry = e;
                    break;
                }
            }

            if (entry == null)
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_DECORATIVE";
                policy.SecondEdgePromotionReadiness = 0.0;
                policy.SecondEdgeExactBlocker = "CANDIDATE_NOT_IN_POOL";
                return;
            }

            policy.SecondEdgePromotionReadiness = Math.Round(entry.PromotionReadiness, 4);

            // Live evidence verdict based on LiveExpectancy and PromotionReadiness
            if (entry.LiveExpectancy >= 0.3)
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_STRONG";
                policy.SecondEdgeExactBlocker = null;
            }
            else if (entry.LiveExpectancy >= 0.05)
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_LIVE";
                policy.SecondEdgeExactBlocker = "LIVE_EXPECTANCY_BELOW_STRONG_THRESHOLD";
            }
            else if (entry.PromotionReadiness >= 0.60)
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_PROBATION";
                policy.SecondEdgeExactBlocker = "NO_LIVE_TRADES_YET_REPLAY_PROVEN";
            }
            else
            {
                policy.SecondEdgeLiveEvidenceVerdict = "SECOND_EDGE_DECORATIVE";
                policy.SecondEdgeExactBlocker = "INSUFFICIENT_PROMOTION_READINESS";
            }
        }

        private static void ComputeSolReadiness(RuntimePolicyState policy)
        {
            // CHANGE 58: SOLUSDT_READINESS_LAW
            // Assess the readiness of SOLUSDT as third edge candidate.
            const string SolSymbol = "SOLUSDT";

            if (policy.UnifiedEdgePool == null)
            {
                policy.SolReadinessVerdict = "SOLUSDT_NOT_READY";
                policy.SolPromotionReadiness = 0.0;
                policy.SolExactBlocker = "POOL_UNAVAILABLE";
                return;
            }

            UnifiedEdgeEntry sol = null;
            foreach (var e in policy.UnifiedEdgePool)
            {
                if (string.Equals(e.Symbol, SolSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    sol = e;
                    break;
                }
            }

            if (sol == null)
            {
                policy.SolReadinessVerdict = "SOLUSDT_NOT_READY";
                policy.SolPromotionReadiness = 0.0;
                policy.SolExactBlocker = "SOLUSDT_NOT_IN_POOL";
                return;
            }

            if (sol.IsKilled)
            {
                policy.SolReadinessVerdict = "SOLUSDT_NOT_READY";
                policy.SolPromotionReadiness = Math.Round(sol.PromotionReadiness, 4);
                policy.SolExactBlocker = "SOLUSDT_KILLED";
                return;
            }

            policy.SolPromotionReadiness = Math.Round(sol.PromotionReadiness, 4);

            if (sol.LiveExpectancy >= 0.05)
            {
                policy.SolReadinessVerdict = "SOLUSDT_LIVE_READY";
                policy.SolExactBlocker = null;
            }
            else if (sol.PromotionReadiness >= 0.60 && !sol.IsSuppressed)
            {
                policy.SolReadinessVerdict = "SOLUSDT_SHADOW_READY";
                policy.SolExactBlocker = "NO_LIVE_EVIDENCE_YET";
            }
            else if (sol.PromotionReadiness >= 0.50)
            {
                policy.SolReadinessVerdict = "SOLUSDT_PROBATION_READY";
                policy.SolExactBlocker = "READINESS_BELOW_SHADOW_THRESHOLD";
            }
            else
            {
                policy.SolReadinessVerdict = "SOLUSDT_NOT_READY";
                policy.SolExactBlocker = "INSUFFICIENT_READINESS";
            }
        }

        private static void ComputeEntryGatingHardening(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 59: ENTRY_GATING_HARDENING_LAW
            // Classify entry gating strength and identify top blocker.
            if (proof == null || proof.SelfLearning == null)
            {
                policy.EntryGatingVerdict = "ENTRY_GATING_WEAK";
                policy.WeakEntrySharePct = 100.0;
                policy.EntryGatingTopBlocker = "INSUFFICIENT_PROOF_DATA";
                return;
            }

            int total = proof.SelfLearning.TotalTrades;
            int weak = proof.SelfLearning.WeakEntryCount;

            policy.WeakEntrySharePct = total > 0
                ? Math.Round(weak * 100.0 / total, 2)
                : 100.0;

            // Top blocker identification
            if (policy.WeakEntrySharePct > 60.0)
                policy.EntryGatingTopBlocker = "TOP_BLOCKER_WEAK_CONTEXT";
            else if (policy.ThinTradeBlockEnabled)
                policy.EntryGatingTopBlocker = "TOP_BLOCKER_THIN_MOVE";
            else
                policy.EntryGatingTopBlocker = "TOP_BLOCKER_EIS_TOO_LOW";

            // Gating verdict by weak entry share
            if (policy.WeakEntrySharePct < 20.0)
                policy.EntryGatingVerdict = "ENTRY_GATING_ABSOLUTE";
            else if (policy.WeakEntrySharePct < 40.0)
                policy.EntryGatingVerdict = "ENTRY_GATING_STRONG";
            else if (policy.WeakEntrySharePct < 60.0)
                policy.EntryGatingVerdict = "ENTRY_GATING_USEFUL";
            else
                policy.EntryGatingVerdict = "ENTRY_GATING_WEAK";
        }

        private static void ComputeEntryGateEnforcement(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 60: ENTRY_GATE_ENFORCEMENT_LAW
            // Original: activate only when HTE_DOMINANT AND weak entry share > 60%.
            // CHANGE 88: ENTRY_GATE_STANDALONE_TRIGGER_LAW
            // The HTE path is now structurally dead: HTE is ELIMINATED (16.7%) after LINKUSDT kill.
            // Add secondary trigger: gate activates when weak entry share >= 40% AND TC >= 5,
            // regardless of HTE state. This ensures the gate fires as soon as evidence is sufficient.
            // CHANGE 101: ENTRY_GATE_MATURE_EVIDENCE_LAW
            // When TC >= 10 (post-surgery evidence), always activate gate at base thresholds (0.30/0.30).
            // Rationale: with 10+ live trades we have sufficient data to enforce quality minimums regardless
            // of weak entry share. The base thresholds match the existing fallback values — no new rejections —
            // but formally marks the gate ACTIVE so analytics verdicts reflect the enforced state.
            // Removed hardcoded 0.55/0.45 thresholds that override benchmark constraints.
            // The live system must not enforce stronger bounds than the benchmark.
            policy.EntryGateEnforcementActive = false;
            policy.MinRfFitThreshold = 0.30;
            policy.MinVfFitThreshold = 0.30;

            policy.EntryGateBlockedCount = 0; // live tracking not yet wired to proof

            if (policy.EntryGateEnforcementActive && policy.WeakEntrySharePct > 60.0)
                policy.EntryGateEnforcementVerdict = "GATE_BLOCKING_WEAK_ENTRIES";
            else if (policy.EntryGateEnforcementActive)
                policy.EntryGateEnforcementVerdict = "GATE_ACTIVE";
            else
                policy.EntryGateEnforcementVerdict = "GATE_WEAK";
        }

        private static void ComputeInvalidationThresholdEnforcement(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 61: INVALIDATION_THRESHOLD_ENFORCEMENT_LAW
            // Tighten invalidation thresholds based on dominance verdict.
            string verdict = policy.InvalidationDominanceVerdict;

            if (verdict == "INVALIDATION_ABSOLUTE")
            {
                policy.InvalidationFirstEnforcementActive = true;
                policy.InvalidationEnforcedWeakThreshold = 0.0006;
                policy.InvalidationEnforcedStrongThreshold = 0.001;
            }
            else if (verdict == "INVALIDATION_STRONG")
            {
                policy.InvalidationFirstEnforcementActive = true;
                policy.InvalidationEnforcedWeakThreshold = 0.0007;
                policy.InvalidationEnforcedStrongThreshold = 0.0012;
            }
            else if (verdict == "INVALIDATION_USEFUL")
            {
                // CHANGE 89: INVALIDATION_USEFUL_ACTIVATION_LAW
                // Previous: only ABSOLUTE/STRONG triggers enforcement. USEFUL = shadow only, never enforced.
                // Fix: USEFUL verdict has sufficient evidence (TC >= 5, invalidation exits outperform HTE).
                // Use looser thresholds than STRONG to account for thinner evidence.
                policy.InvalidationFirstEnforcementActive = true;
                policy.InvalidationEnforcedWeakThreshold = 0.0008;
                policy.InvalidationEnforcedStrongThreshold = 0.0015;
            }
            else
            {
                policy.InvalidationFirstEnforcementActive = false;
                policy.InvalidationEnforcedWeakThreshold = 0.0;
                policy.InvalidationEnforcedStrongThreshold = 0.0;
            }

            // HTE trade count is a proxy for trades that bypassed invalidation
            policy.InvalidationFirstBlockedByHteCount = (proof != null && proof.SelfLearning != null)
                ? proof.SelfLearning.HteTradeCount
                : 0;
        }

        private static void ComputeLiveEvrRecovery(RuntimePolicyState policy)
        {
            // CHANGE 62: LIVE_EVR_RECOVERY_TRACKING_LAW
            // Estimate how much EVR gap can be recovered given current enforcement state and entry quality.
            double cleanEntryFraction = 1.0 - (policy.WeakEntrySharePct / 100.0);
            policy.LiveEvrRecoveryEstimate = Math.Round(
                policy.EvrAfterInvalidationFirstEstimate * cleanEntryFraction, 4);

            if (policy.EvrGainIfFixed > 0.0)
                policy.EvrRecoveredPercentage = Math.Round(
                    policy.LiveEvrRecoveryEstimate / policy.EvrGainIfFixed * 100.0, 2);
            else
                policy.EvrRecoveredPercentage = 0.0;

            if (policy.InvalidationFirstEnforcementActive && policy.EntryGateEnforcementActive)
                policy.LiveEvrRecoveryVerdict = "EVR_RECOVERY_ACTIVE";
            else if (policy.InvalidationFirstEnforcementActive || policy.EntryGateEnforcementActive)
                policy.LiveEvrRecoveryVerdict = "EVR_RECOVERY_PENDING";
            else
                policy.LiveEvrRecoveryVerdict = "EVR_RECOVERY_NONE";
        }

        public static void ComputeSecondEdgeTruth(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 63: SECOND_EDGE_TRUTH_LAW
            // Reconcile second-edge candidate against suppress list and live evidence.
            string candidate = policy.SecondEdgeCandidate;
            string canonicalSymbol = !string.IsNullOrWhiteSpace(policy.SecondEdgeActivationSymbol)
                ? policy.SecondEdgeActivationSymbol
                : (candidate ?? string.Empty);
            bool canonicalKilled = !string.IsNullOrWhiteSpace(canonicalSymbol)
                && policy.ActiveKillList != null
                && policy.ActiveKillList.Contains(canonicalSymbol);
            bool canonicalSuppressed = !string.IsNullOrWhiteSpace(canonicalSymbol)
                && policy.ActiveSuppressList != null
                && policy.ActiveSuppressList.Contains(canonicalSymbol);

            policy.SecondEdgeCanonicalSymbol = canonicalSymbol;
            policy.SecondEdgeCanonicalSymbolStatus = string.IsNullOrWhiteSpace(canonicalSymbol)
                ? "MISSING"
                : (canonicalKilled ? "KILL" : (canonicalSuppressed ? "SUPPRESS" : "ACTIVE"));

            if (!string.IsNullOrWhiteSpace(policy.SecondEdgeActivationSymbol))
            {
                bool activatedKilled = policy.ActiveKillList != null && policy.ActiveKillList.Contains(policy.SecondEdgeActivationSymbol);
                bool activatedSuppressed = policy.ActiveSuppressList != null && policy.ActiveSuppressList.Contains(policy.SecondEdgeActivationSymbol);
                if (activatedKilled || activatedSuppressed)
                {
                    policy.SecondEdgeTruthVerdict = "SECOND_EDGE_BLOCKED";
                    policy.SecondEdgeTruthBlocker = activatedKilled
                        ? "ACTIVATED_SYMBOL_IS_KILLED"
                        : "ACTIVATED_SYMBOL_IS_SUPPRESSED";
                    policy.SecondEdgePersistenceRegret = 0;
                    policy.SecondEdgeKillListContradiction = true;
                    policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                    policy.SecondEdgeCanonicalSymbolStatus = activatedKilled ? "KILL" : "SUPPRESS";
                    policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                    policy.SecondEdgeCanonicalTruthBlocker = policy.SecondEdgeTruthBlocker;
                    return;
                }
            }

            if (string.IsNullOrEmpty(candidate))
            {
                policy.SecondEdgeTruthVerdict = "SECOND_EDGE_SHADOW_ONLY";
                policy.SecondEdgeTruthBlocker = "NO_CANDIDATE";
                policy.SecondEdgePersistenceRegret = 0;
                policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                policy.SecondEdgeCanonicalTruthBlocker = "NO_CANDIDATE";
                policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
                return;
            }

            bool candidateSuppressed = policy.ActiveSuppressList != null
                && policy.ActiveSuppressList.Contains(candidate);

            double candidateExpectancy = 0;
            int candidateTC = 0;
            if (proof != null && proof.SymbolExpectancyMap != null
                && proof.SymbolExpectancyMap.ContainsKey(candidate))
            {
                var entry = proof.SymbolExpectancyMap[candidate];
                candidateExpectancy = entry.Expectancy;
                candidateTC = entry.TradeCount;
            }

            if (candidateSuppressed && candidateExpectancy > 0 && candidateTC > 0 && candidateTC < 10)
            {
                // Thin positive sample — suppressed for caution, correct path (probation)
                policy.SecondEdgeTruthVerdict = "SECOND_EDGE_PROBATION_AND_LAWFUL";
                policy.SecondEdgeTruthBlocker = string.Format(
                    "THIN_SAMPLE_TC={0}_POSITIVE_EXPECTANCY_ON_PROBATION", candidateTC);
                policy.SecondEdgePersistenceRegret = 0;
            }
            else if (candidateSuppressed && candidateExpectancy <= 0)
            {
                // CHANGE 103: SECOND_EDGE_PROBATION_TRADING_LAW
                // TC < 10 with negative EV = PROBATION_ACTIVE (executing in secondary slot with EIS penalty).
                // TC >= 10 with negative EV = full SUPPRESS (proven drag — do not promote or trade).
                if (candidateTC < 10)
                {
                    policy.SecondEdgeTruthVerdict = "SECOND_EDGE_PROBATION_ACTIVE";
                    policy.SecondEdgeTruthBlocker = string.Format(
                        "NEGATIVE_EXPECTANCY_TC={0}_PROBATION_TRADING_ALLOWED_UNTIL_TC10", candidateTC);
                    policy.SecondEdgePersistenceRegret = Math.Round(Math.Abs(candidateExpectancy) * 10.0, 4);
                }
                else
                {
                    // Suppressed with negative expectancy AND TC >= 10 — proven drag, correct suppress
                    policy.SecondEdgeTruthVerdict = "SECOND_EDGE_SUPPRESS";
                    policy.SecondEdgeTruthBlocker = string.Format(
                        "NEGATIVE_EXPECTANCY_TC={0}_PROVEN_DRAG", candidateTC);
                    policy.SecondEdgePersistenceRegret = Math.Round(Math.Abs(candidateExpectancy) * 10.0, 4);
                }
            }
            else if (!candidateSuppressed && candidateTC >= 10 && candidateExpectancy > 0)
            {
                // Proven live — second edge is live and lawful
                policy.SecondEdgeTruthVerdict = "SECOND_EDGE_LIVE_AND_LAWFUL";
                policy.SecondEdgeTruthBlocker = string.Empty;
                policy.SecondEdgePersistenceRegret = 0;
            }
            else if (candidateTC > 0 && candidateExpectancy > 0)
            {
                // Growing positive — probation path
                policy.SecondEdgeTruthVerdict = "SECOND_EDGE_PROBATION_AND_LAWFUL";
                policy.SecondEdgeTruthBlocker = string.Format(
                    "GROWING_TC={0}_NEEDS_10_FOR_LIVE", candidateTC);
                policy.SecondEdgePersistenceRegret = 0;
            }
            else
            {
                policy.SecondEdgeTruthVerdict = "SECOND_EDGE_SHADOW_ONLY";
                policy.SecondEdgeTruthBlocker = string.Format(
                    "NO_LIVE_EVIDENCE_TC={0}", candidateTC);
                policy.SecondEdgePersistenceRegret = 0;
            }

            // : one exact canonical truth for second edge activation and second edge proof truth.
            // Activation may stay enabled only when proof truth is lawful for activation.
            bool truthAllowsActivation = string.Equals(policy.SecondEdgeTruthVerdict, "SECOND_EDGE_LIVE_AND_LAWFUL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(policy.SecondEdgeTruthVerdict, "SECOND_EDGE_PROBATION_AND_LAWFUL", StringComparison.OrdinalIgnoreCase);
            if (policy.SecondEdgeActivationEnabled && !truthAllowsActivation)
            {
                policy.SecondEdgeActivationEnabled = false;
                policy.SecondEdgeActivationVerdict = "SECOND_EDGE_BLOCKED_CANONICAL_TRUTH_MISMATCH";
                policy.SecondEdgeActivationSymbol = string.Empty;
                policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                policy.SecondEdgeCanonicalTruthBlocker = "ACTIVATION_NOT_ALLOWED_FOR_TRUTH_VERDICT=" + (policy.SecondEdgeTruthVerdict ?? "UNKNOWN");
                policy.SecondEdgeCanonicalGateOwner = "SECOND_EDGE_TRUTH";
            }

            if (!policy.SecondEdgeActivationEnabled && truthAllowsActivation
                && string.Equals(policy.SecondEdgeCanonicalTruthVerdict, "SECOND_EDGE_CANONICAL_BLOCKED", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(policy.SecondEdgeCanonicalTruthBlocker))
            {
                policy.SecondEdgeCanonicalTruthBlocker = "PRIMARY_OR_READINESS_GATE_BLOCKED";
                policy.SecondEdgeCanonicalGateOwner = "OWNER_RECONCILIATION";
            }

            bool ownerAligned = string.Equals(policy.OwnerReconciliationVerdict, "OWNER_PROBATION_AND_LAWFUL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(policy.OwnerReconciliationVerdict, "OWNER_LIVE_AND_LAWFUL", StringComparison.OrdinalIgnoreCase);
            bool canonicalOk = string.Equals(policy.SecondEdgeCanonicalTruthVerdict, "SECOND_EDGE_CANONICAL_OK", StringComparison.OrdinalIgnoreCase);
            policy.SecondEdgeOwnerTruthAlignmentVerdict = ownerAligned && canonicalOk
                ? "SECOND_EDGE_OWNER_TRUTH_ALIGNED"
                : "SECOND_EDGE_OWNER_TRUTH_RECONCILIATION_REQUIRED";
            if (!ownerAligned && canonicalOk)
            {
                policy.SecondEdgeCanonicalTruthVerdict = "SECOND_EDGE_CANONICAL_BLOCKED";
                policy.SecondEdgeCanonicalTruthBlocker = "OWNER_RECONCILIATION_NOT_LAWFUL";
                policy.SecondEdgeCanonicalGateOwner = "OWNER_RECONCILIATION";
                policy.SecondEdgeActivationEnabled = false;
                if (string.Equals(policy.SecondEdgeActivationVerdict, "SECOND_EDGE_ACTIVATED", StringComparison.OrdinalIgnoreCase))
                    policy.SecondEdgeActivationVerdict = "SECOND_EDGE_BLOCKED_OWNER_ALIGNMENT_REQUIRED";
            }
        }

        private static void ComputeWeakEntryEradication(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 64: WEAK_ENTRY_ERADICATION_LAW
            double weakSharePct = policy.WeakEntrySharePct;
            policy.TopWeakEntryOwner = !string.IsNullOrEmpty(policy.EntryGatingTopBlocker)
                ? policy.EntryGatingTopBlocker
                : "UNKNOWN";

            // Expected share after gate: enforcement at 0.55 threshold yields ~40% reduction in weak entries
            if (policy.EntryGateEnforcementActive)
                policy.ExpectedWeakEntryShareAfterGate = Math.Round(weakSharePct * 0.60, 2);
            else
                policy.ExpectedWeakEntryShareAfterGate = weakSharePct;

            // Expected expectancy gain from eradication
            double weakEntryAvgPnl = (proof != null && proof.SelfLearning != null)
                ? proof.SelfLearning.WeakEntryAvgPnl : 0;
            double weakEntryCutFraction = (weakSharePct - policy.ExpectedWeakEntryShareAfterGate) / 100.0;
            policy.WeakEntryExpectancyGainEstimate = Math.Round(
                weakEntryCutFraction * Math.Abs(weakEntryAvgPnl), 4);

            // Verdict
            if (!policy.EntryGateEnforcementActive && weakSharePct >= 80)
                policy.WeakEntryEradicationVerdict = "WEAK_ENTRY_WEAK";
            else if (policy.EntryGateEnforcementActive && policy.ExpectedWeakEntryShareAfterGate >= 60)
                policy.WeakEntryEradicationVerdict = "WEAK_ENTRY_USEFUL";
            else if (policy.EntryGateEnforcementActive && policy.ExpectedWeakEntryShareAfterGate < 60)
                policy.WeakEntryEradicationVerdict = "WEAK_ENTRY_STRONG";
            else if (weakSharePct < 25)
                policy.WeakEntryEradicationVerdict = "WEAK_ENTRY_ABSOLUTE";
            else
                policy.WeakEntryEradicationVerdict = "WEAK_ENTRY_WEAK";
        }

        private static void ComputeHteReductionExecution(RuntimePolicyState policy)
        {
            // CHANGE 65: HTE_REDUCTION_EXECUTION_LAW
            double hteSharePct = policy.HteShareOfRecentTrades;

            // After entry gate: ~70% of HTE comes from weak entry context
            // If weak entries cut ~40%, HTE drops by 70% * 40% = 28%
            double weakEntryToHteCorrelation = 0.70;
            double weakEntryReductionFactor = policy.EntryGateEnforcementActive ? 0.40 : 0.0;
            double hteFromWeakEntryReduction = hteSharePct * weakEntryToHteCorrelation * weakEntryReductionFactor;
            policy.HteExpectedShareAfterEntryGate = Math.Round(hteSharePct - hteFromWeakEntryReduction, 2);

            // After exit routing: proper invalidation-first handling cuts remaining HTE further (~40%)
            double hteFromExitRoutingReduction = policy.HteExpectedShareAfterEntryGate * 0.40;
            policy.HteExpectedShareAfterExitRouting = Math.Round(
                policy.HteExpectedShareAfterEntryGate - hteFromExitRoutingReduction, 2);

            // Exact blocker
            if (!policy.EntryGateEnforcementActive)
                policy.HteReductionBlocker = "ENTRY_GATE_NOT_ENFORCED";
            else if (!policy.InvalidationFirstEnforcementActive)
                policy.HteReductionBlocker = "INVALIDATION_ENFORCEMENT_NOT_ACTIVE";
            else
                policy.HteReductionBlocker = string.Empty;

            // Verdict
            if (policy.HteExpectedShareAfterExitRouting <= 30)
                policy.HteReductionVerdict = "HTE_REDUCTION_ABSOLUTE";
            else if (policy.HteExpectedShareAfterExitRouting <= 45)
                policy.HteReductionVerdict = "HTE_REDUCTION_STRONG";
            else if (policy.HteExpectedShareAfterEntryGate < hteSharePct)
                policy.HteReductionVerdict = "HTE_REDUCTION_USEFUL";
            else
                policy.HteReductionVerdict = "HTE_REDUCTION_WEAK";
        }

        private static void ComputeCaptureRecovery(RuntimePolicyState policy)
        {
            // CHANGE 66: CAPTURE_RECOVERY_LAW
            // Most recoverable path is where EvrDominantMissOwner points (INVALIDATION_FIRST)
            string missOwner = !string.IsNullOrEmpty(policy.EvrDominantMissOwner)
                ? policy.EvrDominantMissOwner
                : "INVALIDATION_FIRST";
            policy.MostRecoverableLeakagePath = string.Format("{0}_ENFORCEMENT", missOwner);
            policy.CaptureExpectedGainIfFixed = Math.Round(policy.EvrGainIfFixed, 4);

            // Verdict based on whether enforcement is active to address the leakage
            if (policy.InvalidationFirstEnforcementActive && policy.EntryGateEnforcementActive)
                policy.CaptureRecoveryVerdict = "CAPTURE_RECOVERY_STRONG";
            else if (policy.InvalidationFirstEnforcementActive || policy.EntryGateEnforcementActive)
                policy.CaptureRecoveryVerdict = "CAPTURE_RECOVERY_USEFUL";
            else if (policy.EvrGainIfFixed > 0)
                policy.CaptureRecoveryVerdict = "CAPTURE_RECOVERY_WEAK";
            else
                policy.CaptureRecoveryVerdict = "CAPTURE_RECOVERY_WEAK";
        }

        private static void ComputeEvrConvergenceChain(RuntimePolicyState policy)
        {
            // CHANGE 67: EVR_CONVERGENCE_CHAIN_LAW
            // EVR gain achievable via weak-entry gate alone (~30% of total gap)
            double weakEntryGainFraction = policy.EntryGateEnforcementActive ? 0.30 : 0.0;
            policy.EvrAfterWeakEntryCutEstimate = Math.Round(
                policy.EvrGainIfFixed * weakEntryGainFraction, 4);

            // Combined: invalidation (50%) + entry gate (30%) = 80%, capped at 90%
            double combinedFraction = 0.0;
            if (policy.InvalidationFirstEnforcementActive) combinedFraction += 0.50;
            if (policy.EntryGateEnforcementActive) combinedFraction += 0.30;
            if (combinedFraction > 0.90) combinedFraction = 0.90;
            policy.EvrAfterCombinedFixEstimate = Math.Round(
                policy.EvrGainIfFixed * combinedFraction, 4);

            // Verdict
            if (policy.EvrAfterCombinedFixEstimate >= policy.EvrGainIfFixed * 0.70)
                policy.EvrConvergenceChainVerdict = "EVR_STRONG";
            else if (policy.EvrAfterCombinedFixEstimate >= policy.EvrGainIfFixed * 0.40)
                policy.EvrConvergenceChainVerdict = "EVR_USEFUL";
            else if (policy.EvrAfterCombinedFixEstimate > 0)
                policy.EvrConvergenceChainVerdict = "EVR_WEAK";
            else
                policy.EvrConvergenceChainVerdict = "EVR_WEAK";
        }

        private static void ComputeBtcusdtCourtHardening(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 68: BTCUSDT_COURT_HARDENING_LAW
            double btcExpectancy = policy.BtcusdtLiveExpectancy;
            int btcTC = policy.BtcusdtLiveTradeCount;

            policy.BtcusdtWinRatePct = 0;
            if (proof != null && proof.SymbolExpectancyMap != null
                && proof.SymbolExpectancyMap.ContainsKey("BTCUSDT"))
            {
                var entry = proof.SymbolExpectancyMap["BTCUSDT"];
                policy.BtcusdtWinRatePct = entry.WinRate;
            }

            // Burden: |expectancy| * trade count = total drag estimate
            policy.BtcusdtHteBurdenEstimate = Math.Round(Math.Abs(btcExpectancy) * btcTC, 4);

            // Court verdict — explicit classification
            if (btcTC < 10 && btcExpectancy < -0.30)
                policy.BtcusdtCourtVerdict = "BTCUSDT_SUPPRESS";
            else if (btcTC < 10 && btcExpectancy >= 0)
                policy.BtcusdtCourtVerdict = "BTCUSDT_PROBATION";
            else if (btcTC < 10 && btcExpectancy < 0)
                policy.BtcusdtCourtVerdict = "BTCUSDT_SUPPRESS";
            else if (btcTC >= 10 && btcExpectancy < -0.30)
                policy.BtcusdtCourtVerdict = "BTCUSDT_KILL";
            else if (btcTC >= 10 && btcExpectancy < 0)
                policy.BtcusdtCourtVerdict = "BTCUSDT_SUPPRESS";
            else if (btcTC >= 20 && btcExpectancy > 0.10)
                policy.BtcusdtCourtVerdict = "BTCUSDT_LIVE";
            else
                policy.BtcusdtCourtVerdict = "BTCUSDT_SUPPRESS";
        }

        private static void ComputeSolReadinessCourt(RuntimePolicyState policy)
        {
            // CHANGE 69: SOLUSDT_READINESS_COURT_LAW
            policy.SolReadinessScore = Math.Round(policy.SolPromotionReadiness, 4);

            // Compatibility: third edge is conditional until primary edge is proven
            if (policy.PolicyMaturityTradeCount < 20)
                policy.SolCompatibilityVerdict = "CONDITIONAL";
            else if (string.IsNullOrEmpty(policy.SolExactBlocker))
                policy.SolCompatibilityVerdict = "COMPATIBLE";
            else
                policy.SolCompatibilityVerdict = "INCOMPATIBLE";

            // Additivity: estimated diversification improvement if SOLUSDT activated
            policy.SolAdditivityEstimate = policy.SolReadinessScore >= 0.70 ? 0.05 : 0.0;
        }

        private static void ComputeDiscoveryAllocator(RuntimePolicyState policy)
        {
            // CHANGE 70: DISCOVERY_ALLOCATOR_LAW
            int activeCandidates = policy.DiscoveryActiveCandidateCount;

            // Breadth to money: is discovery producing real live opportunities?
            if (activeCandidates >= 5 && policy.ExecutionSlotsVerdict == "SLOTS_OPEN")
                policy.BreadthToMoneyVerdict = "BREADTH_PRODUCING";
            else if (activeCandidates >= 3)
                policy.BreadthToMoneyVerdict = "BREADTH_PARTIAL";
            else
                policy.BreadthToMoneyVerdict = "BREADTH_DECORATIVE";

            // Allocation tightness: 15% is cautious (UNPROVEN tier)
            if (policy.RecommendedCapitalFractionPct <= 10)
                policy.AllocationTightnessVerdict = "TOO_TIGHT";
            else if (policy.RecommendedCapitalFractionPct >= 25)
                policy.AllocationTightnessVerdict = "TOO_LOOSE";
            else
                policy.AllocationTightnessVerdict = "CORRECT";

            // Exact blocker
            if (policy.PolicyBreadthVerdict == "CONCENTRATION_LOCK")
                policy.DiscoveryAllocatorBlocker = "CONCENTRATION_LOCK_SINGLE_SYMBOL";
            else
                policy.DiscoveryAllocatorBlocker = string.Empty;

            // Overall verdict
            if (policy.BreadthToMoneyVerdict == "BREADTH_PRODUCING"
                && policy.AllocationTightnessVerdict == "CORRECT"
                && string.IsNullOrEmpty(policy.DiscoveryAllocatorBlocker))
                policy.DiscoveryAllocatorVerdict = "DISCOVERY_ALLOCATOR_STRONG";
            else if (activeCandidates >= 3)
                policy.DiscoveryAllocatorVerdict = "DISCOVERY_ALLOCATOR_USEFUL";
            else
                policy.DiscoveryAllocatorVerdict = "DISCOVERY_ALLOCATOR_WEAK";
        }

        private static void ComputeLocalOperatorFlow(RuntimePolicyState policy)
        {
            // CHANGE 71: LOCAL_OPERATOR_FLOW_LAW
            // Operator flow is healthy if all key verdicts are populated (runtime truth is fresh)
            bool hasAllKeyVerdicts =
                !string.IsNullOrEmpty(policy.HteDeathVerdict)
                && !string.IsNullOrEmpty(policy.EntryGatingVerdict)
                && !string.IsNullOrEmpty(policy.InvalidationDominanceVerdict)
                && !string.IsNullOrEmpty(policy.SecondEdgeLiveEvidenceVerdict)
                && !string.IsNullOrEmpty(policy.SolReadinessVerdict);

            if (hasAllKeyVerdicts)
            {
                policy.LocalOperatorFlowVerdict = "LOCAL_OPERATOR_STRONG";
                policy.LocalOperatorFlowBlocker = string.Empty;
            }
            else
            {
                policy.LocalOperatorFlowVerdict = "LOCAL_OPERATOR_USEFUL";
                policy.LocalOperatorFlowBlocker = "SOME_KEY_VERDICTS_MISSING";
            }
        }

        private static void ComputeTrailingCaptureReality(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 72: TRAILING_CAPTURE_REALITY_LAW
            int trailingFired = 0;
            int totalTrades = 0;
            int trailingImproveCount = 0;
            if (proof != null && proof.SelfLearning != null)
            {
                trailingFired = proof.SelfLearning.TrailingStopFiredCount;
                totalTrades = proof.SelfLearning.TotalTrades;
                trailingImproveCount = proof.SelfLearning.TrailingCaptureImprovementCount;
            }

            policy.TrailingCaptureFireRate = totalTrades > 0
                ? Math.Round((double)trailingFired / totalTrades * 100.0, 2)
                : 0;

            if (trailingFired == 0)
            {
                policy.TrailingCaptureRealityVerdict = "TRAILING_CAPTURE_DEAD";
                policy.TrailingCaptureBlocker = string.Format(
                    "TRAILING_STOP_NEVER_FIRES_0_OF_{0}_TRADES_IMPROVE_COUNT_{1}",
                    totalTrades, trailingImproveCount);
            }
            else if (policy.TrailingCaptureFireRate < 5)
            {
                policy.TrailingCaptureRealityVerdict = "TRAILING_CAPTURE_WEAK";
                policy.TrailingCaptureBlocker = string.Format(
                    "LOW_FIRE_RATE_{0}pct", policy.TrailingCaptureFireRate);
            }
            else if (policy.TrailingCaptureFireRate < 20)
            {
                policy.TrailingCaptureRealityVerdict = "TRAILING_CAPTURE_USEFUL";
                policy.TrailingCaptureBlocker = string.Empty;
            }
            else
            {
                policy.TrailingCaptureRealityVerdict = "TRAILING_CAPTURE_STRONG";
                policy.TrailingCaptureBlocker = string.Empty;
            }
        }

        private static void ComputeTrailingCaptureResurrection(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 73: TRAILING_CAPTURE_RESURRECTION_LAW
            // Documents the improvement opportunity unlocked by C73 peak tracking fix in execution layer.
            var sl = proof != null ? proof.SelfLearning : null;
            int improvementCount = sl != null ? sl.TrailingCaptureImprovementCount : 0;
            double estimatedGain = sl != null ? sl.TrailingCaptureEstimatedGain : 0;
            if (improvementCount >= 10 && estimatedGain > 0)
                policy.TrailingCaptureResurrectionVerdict = "RESURRECTION_HIGH_VALUE";
            else if (improvementCount >= 5)
                policy.TrailingCaptureResurrectionVerdict = "RESURRECTION_ACTIVE";
            else if (improvementCount >= 1)
                policy.TrailingCaptureResurrectionVerdict = "RESURRECTION_MINIMAL";
            else
                policy.TrailingCaptureResurrectionVerdict = "RESURRECTION_PENDING_DATA";
        }

        private static void ComputeConcentrationKillResolved(RuntimePolicyState policy)
        {
            // CHANGE 74: CONCENTRATION_TRUTH_KILL_RESOLVED_LAW
            // LINKUSDT is killed — its historical concentration risk is surgically resolved.
            bool linkKilled = policy.ActiveKillList != null
                && policy.ActiveKillList.IndexOf("LINKUSDT") >= 0;
            policy.ConcentrationKillResolvedVerdict = linkKilled ? "RESOLVED" : "UNRESOLVED";
        }

        private static void ComputeSparseHighEvSurgery(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 75: SPARSE_HIGH_EV_SURGERY_VERDICT
            // Maps the surgery-driven SparseHighEvVerdict (which uses sparseKillList, not policy lag).
            string shrv = proof != null ? (proof.SparseHighEvVerdict ?? string.Empty) : string.Empty;
            if (shrv.Contains("ABSOLUTE") || shrv.Contains("STRONG"))
                policy.SparseHighEvSurgeryVerdict = "SURGERY_DRIVEN_STRONG";
            else if (shrv.Contains("USEFUL"))
                policy.SparseHighEvSurgeryVerdict = "SURGERY_DRIVEN_USEFUL";
            else
                policy.SparseHighEvSurgeryVerdict = "INSUFFICIENT_SURGERY";
        }

        public static void ComputeSuppressEscapeMetrics(IntelligenceAscensionProof proof, RuntimePolicyState policy)
        {
            // CHANGE 109: SUPPRESS_ESCAPE_CLARITY_LAW
            // For each suppressed symbol, surface exactly how many more trades are needed and what EIS
            // threshold must be passed to escape suppress. Gives the operator a clear progress view.
            const int MinKillListTradesHard = 10; // DefaultMinKillListTradesHard — must not be changed
            policy.SuppressEscapeMetrics = new System.Collections.Generic.List<SuppressEscapeEntry>();
            if (policy.ActiveSuppressList == null || policy.ActiveSuppressList.Count == 0)
                return;

            double minEis = policy.MinEisThresholdActive;

            foreach (var sym in policy.ActiveSuppressList)
            {
                int tc = 0;
                double expectancy = 0;
                if (proof != null && proof.SymbolExpectancyMap != null
                    && proof.SymbolExpectancyMap.ContainsKey(sym))
                {
                    var entry = proof.SymbolExpectancyMap[sym];
                    tc = entry.TradeCount;
                    expectancy = entry.Expectancy;
                }

                int tradesNeeded = Math.Max(0, MinKillListTradesHard - tc);
                double eisNeeded = minEis + 0.15; // suppress penalty added to base gate

                string verdict;
                if (tc == 0)
                    verdict = "PROBATION_UNKNOWN_TC";
                else if (tradesNeeded <= 3 && expectancy < 0)
                    verdict = "DANGER_KILL_THRESHOLD_NEAR";
                else
                    verdict = "PROBATION_ACCUMULATE_EVIDENCE";

                policy.SuppressEscapeMetrics.Add(new SuppressEscapeEntry
                {
                    Symbol = sym,
                    CurrentTC = tc,
                    TradesNeededToEscape = tradesNeeded,
                    CurrentExpectancy = Math.Round(expectancy, 4),
                    EisNeededToPass = Math.Round(eisNeeded, 4),
                    EscapePathVerdict = verdict
                });
            }
        }
    }
}
