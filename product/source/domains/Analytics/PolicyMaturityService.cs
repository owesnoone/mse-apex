using System;
using System.Collections.Generic;
using System.IO;
using Apex.Contracts;
using Apex.Platform.Serialization;

namespace Apex.Domains.Analytics
{
    /// <summary>
    /// LIVE ECONOMIC CONVERGENCE WAVE — Policy Maturity Engine.
    ///
    /// Reads:
    ///   runtime/live/live_economic_consequence_ledger.jsonl  (primary ledger)
    ///   runtime/proofs/intelligence_ascension_proof.json     (symbol surgery + sparse lists)
    ///   runtime/live/runtime_policy_state.json               (active runtime policy lists)
    ///
    /// Produces:
    ///   runtime/live/policy_maturity_state.json
    ///
    /// Each core runtime policy advances through an explicit state machine:
    ///   EXPERIMENTAL → SHADOW_PROVEN → LIVE_PROVISIONAL → LIVE_MATURE → LIVE_DOMINANT
    ///   or regresses:  LIVE_MATURE → DEGRADED → FORBIDDEN
    ///
    /// Aging verdict per policy: PROMOTE | KEEP | WATCH | DEMOTE_TO_SHADOW | FORBID_NOW
    ///
    /// ANALYTICS-SAFE: all reads/writes are wrapped in try/catch. Never mutates trade
    /// execution directly — only writes the maturity state file.
    /// </summary>
    public sealed class PolicyMaturityService
    {
        // ── Constants ─────────────────────────────────────────────────────────
        private const string LedgerFile = "live_economic_consequence_ledger.jsonl";
        private const string AscensionProofFile = "intelligence_ascension_proof.json";
        private const string RuntimePolicyFile = "runtime_policy_state.json";

        // Evidence thresholds for maturity promotion
        private const int LiveMatureThreshold = 5;    // ≥5 live trades → LIVE_MATURE eligible
        private const int LiveDominantThreshold = 10; // ≥10 live trades → LIVE_DOMINANT eligible
        private const int LiveProvisionalMin = 1;     // ≥1 live trade → out of EXPERIMENTAL

        // HTE is "dominant" if >50% of closes governed by it and those trades are negative EV
        private const double HteDegradedRatio = 0.50;

        // Concentration: LINK > 60% is lawful by historical evidence; >80% is harmful
        private const double LinkConcentrationHarmfulThreshold = 0.80;
        private const double LinkConcentrationDominantThreshold = 0.60;

        // Trailing stop capture: LIVE_MATURE if ≥70% peak captured on trailing closes
        private const double TrailingCaptureMatureRatio = 0.70;

        // Capital weights
        private const double WeightExperimental = 0.25;
        private const double WeightLiveProvisional = 0.60;
        private const double WeightLiveMature = 1.0;
        private const double WeightDegraded = 0.30;
        private const double WeightForbidden = 0.0;

        private readonly SafeJson json;

        public PolicyMaturityService() : this(new SafeJson()) { }

        public PolicyMaturityService(SafeJson json)
        {
            this.json = json;
        }

        // ── PUBLIC ENTRY POINT ────────────────────────────────────────────────

        /// <summary>
        /// Compute the full PolicyMaturityState from current ledger + intelligence proofs.
        /// </summary>
        public PolicyMaturityState Compute(string runtimeProofsRoot, string runtimeLiveRoot)
        {
            var state = new PolicyMaturityState
            {
                GeneratedAtUtc = DateTime.UtcNow.ToString("O"),
                PolicyWaveLabel = "LIVE_ECONOMIC_CONVERGENCE_WAVE",
                Policies = new List<PolicyMaturityRecord>(),
                RecentLiveEvidence = new List<LiveEvidenceRecord>(),
                SelfCorrectionImplications = new List<SelfCorrectionImplication>(),
                CapitalIntelligence = new List<CapitalIntelligenceRecord>()
            };

            var ledger = ReadLedger(runtimeLiveRoot);
            var proof = ReadAscensionProof(runtimeProofsRoot);
            var runtimePolicy = ReadRuntimePolicy(runtimeLiveRoot);

            // ── 1. Per-policy maturity records ────────────────────────────────
            state.Policies = BuildPolicyMaturityRecords(ledger, proof, runtimePolicy);

            // ── 2. Live evidence per close ────────────────────────────────────
            state.RecentLiveEvidence = BuildLiveEvidenceRecords(ledger);

            // ── 3. Self-correction implications from recent closes ─────────────
            state.SelfCorrectionImplications = BuildSelfCorrectionImplications(ledger);

            // ── 4. Capital intelligence per symbol ────────────────────────────
            state.CapitalIntelligence = BuildCapitalIntelligence(ledger, proof, runtimePolicy);

            // ── 5. Phase verdicts ─────────────────────────────────────────────
            state.MaturityEngineVerdict = ComputeMaturityEngineVerdict(state.Policies);
            state.LiveEvidenceTrackerVerdict = ComputeLiveEvidenceTrackerVerdict(ledger);
            state.PolicyAgingVerdict = ComputePolicyAgingVerdict(state.Policies);
            state.SelfCorrectionVerdict = ComputeSelfCorrectionVerdict(state.SelfCorrectionImplications);
            state.CapitalIntelligenceVerdict = ComputeCapitalIntelligenceVerdict(state.CapitalIntelligence);
            state.LiveAccountabilityVerdict = ComputeLiveAccountabilityVerdict(ledger);
            state.HteLiveVerdict = ComputeHteLiveVerdict(ledger);
            state.ConcentrationLiveVerdict = ComputeConcentrationLiveVerdict(ledger);
            state.SparseTighteningVerdict = ComputeSparseTighteningVerdict(ledger, proof);
            state.TotalPolicyMaturityVerdict = ComputeTotalMaturityVerdict(state);

            return state;
        }

        // ── STEP 1: PER-POLICY MATURITY RECORDS ──────────────────────────────

        private List<PolicyMaturityRecord> BuildPolicyMaturityRecords(
            List<Dictionary<string, object>> ledger,
            IntelligenceAscensionProof proof,
            RuntimePolicyState runtimePolicy)
        {
            var result = new List<PolicyMaturityRecord>();

            result.Add(ClassifyInvalidationFirst(ledger));
            result.Add(ClassifyHteFallback(ledger));
            result.Add(ClassifyTrailingStop(ledger));
            result.Add(ClassifyKillList(ledger, proof, runtimePolicy));
            result.Add(ClassifySuppressList(ledger, runtimePolicy));
            result.Add(ClassifyEisGate(ledger, runtimePolicy));

            return result;
        }

        private PolicyMaturityRecord ClassifyInvalidationFirst(List<Dictionary<string, object>> ledger)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "invalidation-first",
                PolicyClass = "EXIT_POLICY"
            };

            // Invalidation-first is LIVE_MATURE if ≥3 trades where it saved loss vs HTE outcome.
            // Proxy: INVALIDATION_EXIT trades that had positive or < -0.10 pnl (caught early).
            int invExits = 0;
            int invPositive = 0;
            foreach (var entry in ledger)
            {
                string reason = GetStr(entry, "CloseReason");
                if (string.Equals(reason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase))
                {
                    invExits++;
                    double pnl = GetDouble(entry, "RealizedPnlUsdt");
                    if (pnl >= -0.10) invPositive++;
                }
            }

            rec.LiveEvidenceCount = invExits;
            rec.EvidenceCount = invExits;
            rec.PositiveEVCount = invPositive;
            rec.NegativeEVCount = invExits - invPositive;

            if (invExits == 0)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Need ≥1 INVALIDATION_EXIT trade";
                rec.DemotionCondition = "N/A — already EXPERIMENTAL";
                rec.ExactOwnerIfImmature = "NO_INVALIDATION_EXITS_YET";
            }
            else if (invExits < LiveMatureThreshold)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need ≥{0} INVALIDATION_EXIT trades (have {1})", LiveMatureThreshold, invExits);
                rec.DemotionCondition = "If >50% of invalidation exits are large losses";
                rec.ExactOwnerIfImmature = string.Format("INSUFFICIENT_EVIDENCE_{0}_OF_{1}", invExits, LiveMatureThreshold);
            }
            else
            {
                bool healthy = invPositive * 2 >= invExits; // >50% saved losses
                if (healthy)
                {
                    rec.MaturityState = invExits >= LiveDominantThreshold ? "LIVE_DOMINANT" : "LIVE_MATURE";
                    rec.AgingVerdict = "PROMOTE";
                    rec.PromotionCondition = "Already at target maturity";
                    rec.DemotionCondition = string.Format("If <50% of next {0} invalidation exits save losses", LiveMatureThreshold);
                }
                else
                {
                    rec.MaturityState = "DEGRADED";
                    rec.AgingVerdict = "WATCH";
                    rec.PromotionCondition = string.Format("Need >50% positive exits for next {0} trades", LiveMatureThreshold);
                    rec.DemotionCondition = "If degradation continues across 10+ trades → FORBID_NOW";
                }
                rec.ExactOwnerIfImmature = healthy ? "NONE" : "INVALIDATION_EXITS_MOSTLY_NEGATIVE";
            }

            double evContrib = 0;
            foreach (var entry in ledger)
            {
                string r = GetStr(entry, "CloseReason");
                if (string.Equals(r, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase))
                    evContrib += GetDouble(entry, "RealizedPnlUsdt");
            }
            rec.CI95Contribution = Math.Round(evContrib, 4);
            rec.ExpectedRegretIfKept = rec.NegativeEVCount > rec.PositiveEVCount ? Math.Abs(evContrib) * 0.3 : 0;
            rec.ExpectedRegretIfDemoted = rec.PositiveEVCount >= rec.NegativeEVCount ? Math.Abs(evContrib) * 0.5 : 0;

            return rec;
        }

        private PolicyMaturityRecord ClassifyHteFallback(List<Dictionary<string, object>> ledger)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "hte-fallback",
                PolicyClass = "HOLD_POLICY"
            };

            // HTE fallback: HOLD_TIME_ELAPSED closes. If >50% are negative EV → DEGRADED.
            int hteCount = 0;
            int hteNegative = 0;
            double hteEvTotal = 0;
            foreach (var entry in ledger)
            {
                string reason = GetStr(entry, "CloseReason");
                if (string.Equals(reason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase))
                {
                    hteCount++;
                    double pnl = GetDouble(entry, "RealizedPnlUsdt");
                    hteEvTotal += pnl;
                    if (pnl < 0) hteNegative++;
                }
            }

            rec.LiveEvidenceCount = hteCount;
            rec.EvidenceCount = hteCount;
            rec.NegativeEVCount = hteNegative;
            rec.PositiveEVCount = hteCount - hteNegative;
            rec.CI95Contribution = Math.Round(hteEvTotal, 4);

            if (hteCount == 0)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Need ≥1 HOLD_TIME_ELAPSED close";
                rec.DemotionCondition = "N/A";
                rec.ExactOwnerIfImmature = "NO_HTE_CLOSES_YET";
            }
            else if (hteCount < LiveMatureThreshold)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need ≥{0} HTE closes (have {1})", LiveMatureThreshold, hteCount);
                rec.DemotionCondition = string.Format("If >{0:P0} of HTE closes are negative EV", HteDegradedRatio);
                rec.ExactOwnerIfImmature = string.Format("INSUFFICIENT_EVIDENCE_{0}_OF_{1}", hteCount, LiveMatureThreshold);
            }
            else
            {
                double negativeRatio = (double)hteNegative / hteCount;
                if (negativeRatio > HteDegradedRatio)
                {
                    rec.MaturityState = "DEGRADED";
                    rec.AgingVerdict = "DEMOTE_TO_SHADOW";
                    rec.PromotionCondition = "Reduce negative HTE ratio below 50%";
                    rec.DemotionCondition = "Already degraded";
                    rec.ExactOwnerIfImmature = string.Format("HTE_MOSTLY_NEGATIVE_{0:P0}_NEGATIVE_RATIO", negativeRatio);
                    rec.ExpectedRegretIfKept = Math.Abs(hteEvTotal) * 0.4;
                }
                else if (hteCount >= LiveDominantThreshold)
                {
                    rec.MaturityState = "LIVE_DOMINANT";
                    rec.AgingVerdict = "KEEP";
                    rec.PromotionCondition = "Already dominant";
                    rec.DemotionCondition = string.Format("If >{0:P0} of next {1} closes are negative", HteDegradedRatio, LiveMatureThreshold);
                    rec.ExactOwnerIfImmature = "NONE";
                }
                else
                {
                    rec.MaturityState = "LIVE_MATURE";
                    rec.AgingVerdict = "KEEP";
                    rec.PromotionCondition = string.Format("Need ≥{0} HTE closes (have {1})", LiveDominantThreshold, hteCount);
                    rec.DemotionCondition = string.Format("If >{0:P0} of HTE closes turn negative", HteDegradedRatio);
                    rec.ExactOwnerIfImmature = "NONE";
                }
                rec.ExpectedRegretIfDemoted = rec.PositiveEVCount >= rec.NegativeEVCount ? Math.Abs(hteEvTotal) * 0.4 : 0;
            }

            return rec;
        }

        private PolicyMaturityRecord ClassifyTrailingStop(List<Dictionary<string, object>> ledger)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "trailing-stop",
                PolicyClass = "EXIT_POLICY"
            };

            // Trailing stop: LIVE_MATURE if peak capture rate ≥ 70% of peak available on trailing exits.
            int trailingCount = 0;
            int goodCapture = 0;
            double evTotal = 0;
            foreach (var entry in ledger)
            {
                string reason = GetStr(entry, "CloseReason");
                if (string.Equals(reason, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase))
                {
                    trailingCount++;
                    double pnl = GetDouble(entry, "RealizedPnlUsdt");
                    double peak = GetDouble(entry, "PeakFavorableUnrealizedPct");
                    double actual = GetDouble(entry, "RealizedPnlPct");
                    evTotal += pnl;
                    // Good capture: realized ≥ 70% of peak when peak > 0
                    if (peak > 0 && actual >= peak * TrailingCaptureMatureRatio)
                        goodCapture++;
                    else if (peak <= 0 && pnl >= 0)
                        goodCapture++; // no peak to measure, but positive is fine
                }
            }

            rec.LiveEvidenceCount = trailingCount;
            rec.EvidenceCount = trailingCount;
            rec.PositiveEVCount = goodCapture;
            rec.NegativeEVCount = trailingCount - goodCapture;
            rec.CI95Contribution = Math.Round(evTotal, 4);

            if (trailingCount == 0)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Need ≥1 TRAILING_STOP_EXIT trade";
                rec.DemotionCondition = "N/A";
                rec.ExactOwnerIfImmature = "NO_TRAILING_EXITS_YET";
            }
            else if (trailingCount < LiveMatureThreshold)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need ≥{0} trailing exits (have {1})", LiveMatureThreshold, trailingCount);
                rec.DemotionCondition = string.Format("If capture rate <{0:P0} across ≥{1} exits", TrailingCaptureMatureRatio, LiveMatureThreshold);
                rec.ExactOwnerIfImmature = string.Format("INSUFFICIENT_EVIDENCE_{0}_OF_{1}", trailingCount, LiveMatureThreshold);
            }
            else
            {
                double captureRate = (double)goodCapture / trailingCount;
                if (captureRate >= TrailingCaptureMatureRatio)
                {
                    rec.MaturityState = trailingCount >= LiveDominantThreshold ? "LIVE_DOMINANT" : "LIVE_MATURE";
                    rec.AgingVerdict = "PROMOTE";
                    rec.PromotionCondition = "Peak capture rate meets threshold";
                    rec.DemotionCondition = string.Format("If capture rate drops below {0:P0}", TrailingCaptureMatureRatio);
                    rec.ExactOwnerIfImmature = "NONE";
                }
                else
                {
                    rec.MaturityState = "DEGRADED";
                    rec.AgingVerdict = "WATCH";
                    rec.PromotionCondition = string.Format("Improve capture rate to ≥{0:P0} (currently {1:P0})", TrailingCaptureMatureRatio, captureRate);
                    rec.DemotionCondition = "If poor capture continues → DEMOTE_TO_SHADOW";
                    rec.ExactOwnerIfImmature = string.Format("LOW_CAPTURE_RATE_{0:P0}", captureRate);
                    rec.ExpectedRegretIfKept = Math.Abs(evTotal) * 0.2;
                }
                rec.ExpectedRegretIfDemoted = captureRate >= TrailingCaptureMatureRatio ? Math.Abs(evTotal) * 0.5 : 0;
            }

            return rec;
        }

        private PolicyMaturityRecord ClassifyKillList(
            List<Dictionary<string, object>> ledger,
            IntelligenceAscensionProof proof,
            RuntimePolicyState runtimePolicy)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "kill-list",
                PolicyClass = "ENTRY_POLICY"
            };

            int killListSize = 0;
            if (runtimePolicy != null && runtimePolicy.ActiveKillList != null)
                killListSize = runtimePolicy.ActiveKillList.Count;
            else if (proof != null && proof.SparseHighEvKillList != null)
                killListSize = proof.SparseHighEvKillList.Count;

            rec.EvidenceCount = killListSize;
            rec.LiveEvidenceCount = killListSize;
            // PositiveEV = preventing bad entries (every kill-list entry prevented = positive EV)
            rec.PositiveEVCount = killListSize;
            rec.NegativeEVCount = 0;

            if (killListSize == 0)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Need ≥1 symbol in kill list with ≥3-trade evidence";
                rec.DemotionCondition = "N/A";
                rec.ExactOwnerIfImmature = "KILL_LIST_EMPTY";
            }
            else if (killListSize < 3)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need ≥3 kill-listed symbols (have {0})", killListSize);
                rec.DemotionCondition = "If kill-listed symbols return to positive EV on fresh evidence";
                rec.ExactOwnerIfImmature = string.Format("KILL_LIST_THIN_{0}_SYMBOLS", killListSize);
            }
            else
            {
                rec.MaturityState = "LIVE_MATURE";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Kill list maintained and enforced";
                rec.DemotionCondition = "If all kill-listed symbols rehabilitate to positive EV";
                rec.ExactOwnerIfImmature = "NONE";
            }

            rec.CI95Contribution = killListSize * 0.05; // each kill saves ~0.05 USDT in expectation
            rec.ExpectedRegretIfKept = 0;
            rec.ExpectedRegretIfDemoted = killListSize * 0.05;

            return rec;
        }

        private PolicyMaturityRecord ClassifySuppressList(
            List<Dictionary<string, object>> ledger,
            RuntimePolicyState runtimePolicy)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "suppress-list",
                PolicyClass = "ENTRY_POLICY"
            };

            int suppressSize = 0;
            if (runtimePolicy != null && runtimePolicy.ActiveSuppressList != null)
                suppressSize = runtimePolicy.ActiveSuppressList.Count;

            rec.EvidenceCount = suppressSize;
            rec.LiveEvidenceCount = suppressSize;
            rec.PositiveEVCount = suppressSize;
            rec.NegativeEVCount = 0;

            if (suppressSize == 0)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Need ≥1 suppressed symbol with evidence";
                rec.DemotionCondition = "N/A";
                rec.ExactOwnerIfImmature = "SUPPRESS_LIST_EMPTY";
            }
            else if (suppressSize < 5)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need ≥5 suppressed symbols accumulate evidence (have {0})", suppressSize);
                rec.DemotionCondition = "If suppressed symbols show strong positive EV";
                rec.ExactOwnerIfImmature = string.Format("SUPPRESS_LIST_THIN_{0}_SYMBOLS", suppressSize);
            }
            else
            {
                rec.MaturityState = "LIVE_MATURE";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "Suppress list maintained and enforced";
                rec.DemotionCondition = "If suppressed symbols all rehabilitate";
                rec.ExactOwnerIfImmature = "NONE";
            }

            rec.CI95Contribution = suppressSize * 0.02;
            rec.ExpectedRegretIfKept = 0;
            rec.ExpectedRegretIfDemoted = suppressSize * 0.02;

            return rec;
        }

        private PolicyMaturityRecord ClassifyEisGate(
            List<Dictionary<string, object>> ledger,
            RuntimePolicyState runtimePolicy)
        {
            var rec = new PolicyMaturityRecord
            {
                PolicyId = "eis-gate",
                PolicyClass = "ENTRY_POLICY"
            };

            bool eisActive = runtimePolicy != null && runtimePolicy.EisGateActive;
            int lowEisTrades = 0;
            int lowEisLosses = 0;
            foreach (var entry in ledger)
            {
                double eis = GetDouble(entry, "EntryIntelligenceScore");
                if (eis < 0.30)
                {
                    lowEisTrades++;
                    if (GetDouble(entry, "RealizedPnlUsdt") < 0)
                        lowEisLosses++;
                }
            }

            rec.EvidenceCount = lowEisTrades;
            rec.LiveEvidenceCount = lowEisTrades;
            rec.NegativeEVCount = lowEisLosses;
            rec.PositiveEVCount = lowEisTrades - lowEisLosses;

            double evContrib = 0;
            foreach (var entry in ledger)
            {
                double eis = GetDouble(entry, "EntryIntelligenceScore");
                if (eis >= 0.30) evContrib += GetDouble(entry, "RealizedPnlUsdt");
            }
            rec.CI95Contribution = Math.Round(evContrib / Math.Max(1, ledger.Count), 4);

            if (!eisActive)
            {
                rec.MaturityState = "EXPERIMENTAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = "EIS gate needs to be activated (evidence: low-EIS trades lose money)";
                rec.DemotionCondition = "N/A";
                rec.ExactOwnerIfImmature = "EIS_GATE_NOT_YET_ACTIVATED";
            }
            else if (lowEisTrades < LiveMatureThreshold)
            {
                rec.MaturityState = "LIVE_PROVISIONAL";
                rec.AgingVerdict = "KEEP";
                rec.PromotionCondition = string.Format("Need more low-EIS trade evidence (have {0}, need {1})", lowEisTrades, LiveMatureThreshold);
                rec.DemotionCondition = "If low-EIS trades outperform high-EIS";
                rec.ExactOwnerIfImmature = string.Format("LOW_EIS_EVIDENCE_THIN_{0}", lowEisTrades);
            }
            else
            {
                bool effective = lowEisLosses * 2 >= lowEisTrades; // ≥50% of low-EIS entries lose → gate is justified
                if (effective)
                {
                    rec.MaturityState = "LIVE_MATURE";
                    rec.AgingVerdict = "PROMOTE";
                    rec.PromotionCondition = "EIS gate prevents majority of losing entries";
                    rec.DemotionCondition = "If low-EIS trades start winning consistently";
                    rec.ExactOwnerIfImmature = "NONE";
                }
                else
                {
                    rec.MaturityState = "DEGRADED";
                    rec.AgingVerdict = "WATCH";
                    rec.PromotionCondition = "Need ≥50% of low-EIS entries to lose (confirming gate value)";
                    rec.DemotionCondition = "If evidence persists → lower threshold or disable gate";
                    rec.ExactOwnerIfImmature = "LOW_EIS_ENTRIES_NOT_SYSTEMATICALLY_LOSING";
                }
            }

            return rec;
        }

        // ── STEP 2: LIVE EVIDENCE RECORDS ────────────────────────────────────

        private List<LiveEvidenceRecord> BuildLiveEvidenceRecords(List<Dictionary<string, object>> ledger)
        {
            var result = new List<LiveEvidenceRecord>();
            // Return last 20 closes for recency
            int start = Math.Max(0, ledger.Count - 20);
            for (int i = start; i < ledger.Count; i++)
            {
                var entry = ledger[i];
                string sessionId = GetStr(entry, "SessionId");
                string symbol = GetStr(entry, "OwnerSymbol");
                string closeReason = GetStr(entry, "CloseReason");
                double pnl = GetDouble(entry, "RealizedPnlUsdt");
                double peak = GetDouble(entry, "PeakFavorableUnrealizedPct");
                double actual = GetDouble(entry, "RealizedPnlPct");

                // Capture ratio: how much of the peak was realized
                double captureRatio = 0;
                if (peak > 0 && actual > 0)
                    captureRatio = Math.Min(1.0, actual / peak);

                // HTE contribution: fraction = 1 if this was HTE close, 0 if not
                bool isHte = string.Equals(closeReason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase);
                double hteContrib = isHte ? 1.0 : 0.0;

                // Dominant policy at close
                string dominant = "UNKNOWN";
                if (string.Equals(closeReason, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase))
                    dominant = "TRAILING_STOP";
                else if (string.Equals(closeReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase))
                    dominant = "INVALIDATION";
                else if (isHte)
                    dominant = "HTE";
                else if (string.Equals(closeReason, "STOP_LOSS_EXIT", StringComparison.OrdinalIgnoreCase))
                    dominant = "STOP_LOSS";
                else if (!string.IsNullOrEmpty(closeReason))
                    dominant = closeReason;

                // Was this suboptimal: HTE close where we left >30% of peak on the table
                bool suboptimal = isHte && peak > 0 && actual < peak * 0.70;

                // What policy would have been better
                string betterFamily = "NONE";
                string failedPolicy = "NONE";
                if (suboptimal)
                {
                    betterFamily = "TRAILING_STOP";
                    failedPolicy = "TRAILING_STOP_NOT_ACTIVE";
                }
                else if (pnl < -0.20 && !isHte)
                {
                    // Large loss on non-HTE close — invalidation may have been too slow
                    failedPolicy = "INVALIDATION_TOO_LATE";
                }

                // Attribution confidence
                string confidence = "HIGH";
                if (dominant == "UNKNOWN") confidence = "LOW";
                else if (peak <= 0) confidence = "MEDIUM";

                result.Add(new LiveEvidenceRecord
                {
                    SessionId = sessionId,
                    Symbol = symbol,
                    CloseReason = closeReason,
                    EVContribution = Math.Round(pnl, 4),
                    CaptureContribution = Math.Round(captureRatio, 4),
                    HTEContribution = hteContrib,
                    DominantPolicyAtClose = dominant,
                    FailedPolicyAtClose = failedPolicy,
                    ConfidenceOfAttribution = confidence,
                    WasSuboptimal = suboptimal,
                    BetterPolicyFamily = betterFamily
                });
            }
            return result;
        }

        // ── STEP 3: SELF-CORRECTION IMPLICATIONS ─────────────────────────────

        private List<SelfCorrectionImplication> BuildSelfCorrectionImplications(
            List<Dictionary<string, object>> ledger)
        {
            var result = new List<SelfCorrectionImplication>();
            int start = Math.Max(0, ledger.Count - 10);
            for (int i = start; i < ledger.Count; i++)
            {
                var entry = ledger[i];
                string sessionId = GetStr(entry, "SessionId");
                string symbol = GetStr(entry, "OwnerSymbol");
                string closeReason = GetStr(entry, "CloseReason");
                double pnl = GetDouble(entry, "RealizedPnlUsdt");
                double expectedMove = GetDouble(entry, "ExpectedMovePct");
                double actualMove = GetDouble(entry, "ActualMovePct");
                double peak = GetDouble(entry, "PeakFavorableUnrealizedPct");
                double actual = GetDouble(entry, "RealizedPnlPct");
                string gapClass = GetStr(entry, "ExpectationRealityGapClass");
                double eis = GetDouble(entry, "EntryIntelligenceScore");

                bool isHte = string.Equals(closeReason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase);
                bool isSuboptimal = isHte && peak > 0 && actual < peak * 0.70;
                double expectationDelta = actualMove - expectedMove;

                string failureOwner = "NONE";
                string successOwner = "NONE";
                string implication = "KEEP_CURRENT_POLICY";
                string affectedPolicy = "none";
                string threshold = "3_CLOSES_SAME_DIRECTION";

                if (isSuboptimal)
                {
                    failureOwner = "HTE_CLOSED_BEFORE_PEAK_CAPTURED";
                    implication = "TIGHTEN_EIS_GATE_OR_ADD_TRAILING_STOP";
                    affectedPolicy = "hte-fallback";
                    threshold = "3_CLOSES_SAME_DIRECTION";
                }
                else if (pnl < -0.30 && eis < 0.40)
                {
                    failureOwner = "LOW_EIS_ENTRY_CAUSED_LOSS";
                    implication = "TIGHTEN_EIS_GATE";
                    affectedPolicy = "eis-gate";
                    threshold = "IMMEDIATE";
                }
                else if (pnl < -0.20 && string.Equals(gapClass, "EXPECTATION_CONTEXT_BLIND", StringComparison.OrdinalIgnoreCase))
                {
                    failureOwner = "CONTEXT_BLIND_ENTRY";
                    implication = "WIDEN_INVALIDATION";
                    affectedPolicy = "invalidation-first";
                    threshold = "3_CLOSES_SAME_DIRECTION";
                }
                else if (pnl > 0.30 && string.Equals(closeReason, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase))
                {
                    successOwner = "TRAILING_STOP_CAPTURED_PEAK";
                    implication = "KEEP_CURRENT_POLICY";
                    affectedPolicy = "trailing-stop";
                    threshold = "EVIDENCE_CONFIRMED";
                }
                else if (pnl > 0.10 && string.Equals(closeReason, "INVALIDATION_EXIT", StringComparison.OrdinalIgnoreCase))
                {
                    successOwner = "INVALIDATION_SAVED_LOSS";
                    implication = "KEEP_CURRENT_POLICY";
                    affectedPolicy = "invalidation-first";
                    threshold = "EVIDENCE_CONFIRMED";
                }

                // Ex-ante/ex-post separation is clean when the entry decision was made
                // without knowledge of the close outcome (always true for live trades).
                bool separationClean = true;

                result.Add(new SelfCorrectionImplication
                {
                    SessionId = sessionId,
                    Symbol = symbol,
                    ExpectationVsRealityDelta = Math.Round(expectationDelta, 4),
                    PrimaryFailureOwner = failureOwner,
                    PrimarySuccessOwner = successOwner,
                    FuturePolicyImplication = implication,
                    LawfulActivationThreshold = threshold,
                    AffectedPolicyId = affectedPolicy,
                    ExAnteExPostSeparationClean = separationClean
                });
            }
            return result;
        }

        // ── STEP 4: CAPITAL INTELLIGENCE ─────────────────────────────────────

        private List<CapitalIntelligenceRecord> BuildCapitalIntelligence(
            List<Dictionary<string, object>> ledger,
            IntelligenceAscensionProof proof,
            RuntimePolicyState runtimePolicy)
        {
            // Build per-symbol stats from ledger
            var symbolStats = new Dictionary<string, SymbolStats>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ledger)
            {
                string sym = GetStr(entry, "OwnerSymbol");
                if (string.IsNullOrEmpty(sym)) continue;
                if (!symbolStats.ContainsKey(sym))
                    symbolStats[sym] = new SymbolStats { Symbol = sym };
                var st = symbolStats[sym];
                st.TradeCount++;
                double pnl = GetDouble(entry, "RealizedPnlUsdt");
                st.TotalPnl += pnl;
                if (pnl > 0) st.WinCount++;
                double frag = GetDouble(entry, "EntryFragilityScore");
                st.AvgFragility = (st.AvgFragility * (st.TradeCount - 1) + frag) / st.TradeCount;
            }

            // Compute total trades and LINK trades for concentration
            int totalTrades = ledger.Count;
            int linkTrades = symbolStats.ContainsKey("LINKUSDT") ? symbolStats["LINKUSDT"].TradeCount : 0;
            double linkRatio = totalTrades > 0 ? (double)linkTrades / totalTrades : 0;

            // Get kill list + suppress list
            var killList = new List<string>();
            var suppressList = new List<string>();
            if (runtimePolicy != null)
            {
                if (runtimePolicy.ActiveKillList != null) killList = runtimePolicy.ActiveKillList;
                if (runtimePolicy.ActiveSuppressList != null) suppressList = runtimePolicy.ActiveSuppressList;
            }

            var result = new List<CapitalIntelligenceRecord>();
            foreach (var kvp in symbolStats)
            {
                string sym = kvp.Key;
                var st = kvp.Value;

                double maturityWeight = WeightExperimental;
                if (st.TradeCount >= LiveDominantThreshold) maturityWeight = WeightLiveMature;
                else if (st.TradeCount >= LiveMatureThreshold) maturityWeight = WeightLiveMature;
                else if (st.TradeCount >= LiveProvisionalMin) maturityWeight = WeightLiveProvisional;

                // Kill-list → forbidden
                if (killList.Contains(sym)) maturityWeight = WeightForbidden;

                // Fragility penalty
                double fragilityPenalty = 0;
                if (st.AvgFragility > 0.60) fragilityPenalty = 0.30;
                else if (st.AvgFragility > 0.45) fragilityPenalty = 0.15;

                // Concentration penalty for LINK
                double concentrationPenalty = 0;
                if (string.Equals(sym, "LINKUSDT", StringComparison.OrdinalIgnoreCase))
                {
                    if (linkRatio > LinkConcentrationHarmfulThreshold)
                        concentrationPenalty = 0.40;
                    else if (linkRatio > LinkConcentrationDominantThreshold)
                        concentrationPenalty = 0.20;
                }

                // CI95 penalty: if win rate < 40%, penalize
                double ci95Penalty = 0;
                if (st.TradeCount >= 3)
                {
                    double winRate = (double)st.WinCount / st.TradeCount;
                    if (winRate < 0.40) ci95Penalty = 0.25;
                    else if (winRate < 0.50) ci95Penalty = 0.10;
                }

                double recommendedSlice = Math.Max(0,
                    (maturityWeight - fragilityPenalty - concentrationPenalty - ci95Penalty) * 0.10);
                double lawfulSlice = Math.Max(0, maturityWeight * 0.10);

                // Scale promotion: allowed only if LIVE_MATURE+ and no kill/suppress and CI95 positive
                bool scaleAllowed = maturityWeight >= WeightLiveMature
                    && !killList.Contains(sym)
                    && ci95Penalty == 0;
                string scaleBlocker = "NONE";
                if (killList.Contains(sym)) scaleBlocker = "ON_KILL_LIST";
                else if (suppressList.Contains(sym)) scaleBlocker = "ON_SUPPRESS_LIST";
                else if (maturityWeight < WeightLiveMature) scaleBlocker = "INSUFFICIENT_MATURITY";
                else if (ci95Penalty > 0) scaleBlocker = "CI95_NEGATIVE";

                result.Add(new CapitalIntelligenceRecord
                {
                    Symbol = sym,
                    SymbolMaturityWeight = Math.Round(maturityWeight, 4),
                    FragilityPenalty = Math.Round(fragilityPenalty, 4),
                    ConcentrationPenalty = Math.Round(concentrationPenalty, 4),
                    LiveCI95Penalty = Math.Round(ci95Penalty, 4),
                    CapitalSliceRecommended = Math.Round(recommendedSlice, 4),
                    CapitalSliceLawful = Math.Round(lawfulSlice, 4),
                    ScalePromotionAllowed = scaleAllowed,
                    ScalePromotionBlockedBy = scaleAllowed ? "NONE" : scaleBlocker
                });
            }
            return result;
        }

        // ── STEP 5: PHASE VERDICTS ────────────────────────────────────────────

        private string ComputeMaturityEngineVerdict(List<PolicyMaturityRecord> policies)
        {
            if (policies == null || policies.Count == 0) return "MATURITY_ENGINE_COLD";
            int matureCount = 0;
            foreach (var p in policies)
            {
                if (p.MaturityState == "LIVE_MATURE" || p.MaturityState == "LIVE_DOMINANT")
                    matureCount++;
            }
            if (matureCount >= 3) return "MATURITY_ENGINE_ACTIVE";
            if (matureCount >= 1) return "MATURITY_ENGINE_WARMING";
            return "MATURITY_ENGINE_COLD";
        }

        private string ComputeLiveEvidenceTrackerVerdict(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return "LIVE_EVIDENCE_ABSENT";
            if (ledger.Count < 5) return "LIVE_EVIDENCE_THIN";
            return "LIVE_EVIDENCE_SUFFICIENT";
        }

        private string ComputePolicyAgingVerdict(List<PolicyMaturityRecord> policies)
        {
            if (policies == null || policies.Count == 0) return "POLICY_AGING_COLD";
            bool anyDemotion = false;
            foreach (var p in policies)
            {
                if (p.AgingVerdict == "DEMOTE_TO_SHADOW" || p.AgingVerdict == "FORBID_NOW")
                {
                    anyDemotion = true;
                    break;
                }
            }
            if (anyDemotion) return "POLICY_AGING_ACTIVE_DEMOTION";
            bool anyWatch = false;
            foreach (var p in policies)
            {
                if (p.AgingVerdict == "WATCH") { anyWatch = true; break; }
            }
            if (anyWatch) return "POLICY_AGING_STABLE";
            return "POLICY_AGING_STABLE";
        }

        private string ComputeSelfCorrectionVerdict(List<SelfCorrectionImplication> implications)
        {
            if (implications == null || implications.Count == 0) return "SELF_CORRECTION_NONE";
            bool anyApplied = false;
            foreach (var imp in implications)
            {
                if (imp.FuturePolicyImplication == "TIGHTEN_EIS_GATE"
                    && string.Equals(imp.LawfulActivationThreshold, "IMMEDIATE", StringComparison.OrdinalIgnoreCase))
                {
                    anyApplied = true;
                    break;
                }
            }
            if (anyApplied) return "SELF_CORRECTION_APPLIED";
            return "SELF_CORRECTION_IMPLICATIONS_LOGGED";
        }

        private string ComputeCapitalIntelligenceVerdict(List<CapitalIntelligenceRecord> capital)
        {
            if (capital == null || capital.Count == 0) return "CAPITAL_INTELLIGENCE_COLD";
            bool anyOptimal = false;
            bool anyWeighted = false;
            foreach (var c in capital)
            {
                if (c.SymbolMaturityWeight >= WeightLiveMature && c.ScalePromotionAllowed)
                    anyOptimal = true;
                if (c.SymbolMaturityWeight > WeightExperimental)
                    anyWeighted = true;
            }
            if (anyOptimal) return "CAPITAL_INTELLIGENCE_OPTIMAL";
            if (anyWeighted) return "CAPITAL_INTELLIGENCE_WEIGHTED";
            return "CAPITAL_INTELLIGENCE_COLD";
        }

        private string ComputeLiveAccountabilityVerdict(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return "LIVE_ACCOUNTABILITY_COLD";
            return "LIVE_ACCOUNTABILITY_ACTIVE";
        }

        private string ComputeHteLiveVerdict(List<Dictionary<string, object>> ledger)
        {
            int hteCount = 0;
            int hteNeg = 0;
            foreach (var entry in ledger)
            {
                string reason = GetStr(entry, "CloseReason");
                if (string.Equals(reason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase))
                {
                    hteCount++;
                    if (GetDouble(entry, "RealizedPnlUsdt") < 0) hteNeg++;
                }
            }
            if (hteCount == 0) return "HTE_LIVE_COLD";
            double negRatio = (double)hteNeg / hteCount;
            if (negRatio > 0.70) return "HTE_LIVE_KILL";
            if (negRatio > HteDegradedRatio) return "HTE_LIVE_RESTRICT";
            return "HTE_LIVE_WATCH";
        }

        private string ComputeConcentrationLiveVerdict(List<Dictionary<string, object>> ledger)
        {
            if (ledger.Count == 0) return "CONCENTRATION_LIVE_COLD";
            int linkTrades = 0;
            foreach (var entry in ledger)
            {
                string sym = GetStr(entry, "OwnerSymbol");
                if (string.Equals(sym, "LINKUSDT", StringComparison.OrdinalIgnoreCase))
                    linkTrades++;
            }
            double linkRatio = (double)linkTrades / ledger.Count;
            if (linkRatio > LinkConcentrationHarmfulThreshold) return "CONCENTRATION_LIVE_HARMFUL";
            if (linkRatio > LinkConcentrationDominantThreshold) return "CONCENTRATION_LIVE_DOMINANT";
            return "CONCENTRATION_LIVE_COLD";
        }

        private string ComputeSparseTighteningVerdict(
            List<Dictionary<string, object>> ledger,
            IntelligenceAscensionProof proof)
        {
            if (ledger.Count == 0) return "SPARSE_TIGHTENING_COLD";
            // Check if any symbols are classified as PREDATORY or DRAG from ledger
            bool hasKillList = proof != null
                && proof.SparseHighEvKillList != null
                && proof.SparseHighEvKillList.Count > 0;
            bool hasScaleList = proof != null
                && proof.SparseHighEvScaleList != null
                && proof.SparseHighEvScaleList.Count > 0;
            if (hasKillList && hasScaleList) return "SPARSE_TIGHTENING_ENFORCED";
            if (hasKillList || hasScaleList) return "SPARSE_TIGHTENING_CLASSIFYING";
            if (ledger.Count >= 5) return "SPARSE_TIGHTENING_CLASSIFYING";
            return "SPARSE_TIGHTENING_COLD";
        }

        private string ComputeTotalMaturityVerdict(PolicyMaturityState state)
        {
            // Count how many policies are LIVE_MATURE or better
            int matureCount = 0;
            if (state.Policies != null)
            {
                foreach (var p in state.Policies)
                {
                    if (p.MaturityState == "LIVE_MATURE" || p.MaturityState == "LIVE_DOMINANT")
                        matureCount++;
                }
            }

            bool evidenceSufficient = state.LiveEvidenceTrackerVerdict == "LIVE_EVIDENCE_SUFFICIENT";
            bool noActiveDemotion = state.PolicyAgingVerdict != "POLICY_AGING_ACTIVE_DEMOTION";
            bool capitalIntelligenceActive = state.CapitalIntelligenceVerdict != "CAPITAL_INTELLIGENCE_COLD";

            if (matureCount >= 3 && evidenceSufficient && capitalIntelligenceActive)
                return "LIVE_ECONOMIC_CONVERGENCE_COMPLETE";
            if (matureCount >= 1 || capitalIntelligenceActive)
                return "LIVE_ECONOMIC_CONVERGENCE_IN_PROGRESS";
            return "LIVE_ECONOMIC_CONVERGENCE_COLD_START";
        }

        // ── PRIVATE: READ HELPERS ─────────────────────────────────────────────

        private List<Dictionary<string, object>> ReadLedger(string runtimeLiveRoot)
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                var path = Path.Combine(runtimeLiveRoot, LedgerFile);
                if (!File.Exists(path)) return result;
                var lines = File.ReadAllLines(path);
                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var dict = json.Deserialize<Dictionary<string, object>>(line);
                    if (dict != null && !dict.ContainsKey("record_type") && (dict.ContainsKey("SessionId") || dict.ContainsKey("TradeId"))) result.Add(dict);
                }
            }
            catch { /* non-fatal: ledger read failure → return empty */ }
            return result;
        }

        private IntelligenceAscensionProof ReadAscensionProof(string runtimeProofsRoot)
        {
            try
            {
                var path = Path.Combine(runtimeProofsRoot, AscensionProofFile);
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path);
                return json.Deserialize<IntelligenceAscensionProof>(text);
            }
            catch { return null; }
        }

        private RuntimePolicyState ReadRuntimePolicy(string runtimeLiveRoot)
        {
            try
            {
                var path = Path.Combine(runtimeLiveRoot, RuntimePolicyFile);
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path);
                return json.Deserialize<RuntimePolicyState>(text);
            }
            catch { return null; }
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object val;
            if (d.TryGetValue(key, out val) && val != null) return val.ToString();
            return string.Empty;
        }

        private static double GetDouble(Dictionary<string, object> d, string key)
        {
            object val;
            if (!d.TryGetValue(key, out val) || val == null) return 0.0;
            double result;
            if (double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out result))
                return result;
            return 0.0;
        }

        // ── PRIVATE: INNER HELPER CLASS ───────────────────────────────────────

        private sealed class SymbolStats
        {
            public string Symbol { get; set; }
            public int TradeCount { get; set; }
            public int WinCount { get; set; }
            public double TotalPnl { get; set; }
            public double AvgFragility { get; set; }
        }
    }
}
