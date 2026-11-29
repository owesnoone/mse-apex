using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CapitalGovernance;
using Apex.Domains.CandidateCourt;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.FeedbackLoop;
using Apex.Domains.MachineState;
using Apex.Domains.MarketDiscovery;
using Apex.Domains.OwnerSelection;
using Apex.Domains.PortfolioGovernance;
using Apex.Domains.ReplayEvaluation;
using Apex.Domains.SafetyGovernance;
using Apex.Domains.TierGovernance;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExecutionRuntime;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.TotalAudit;
using Apex.Domains.Analytics;
using Apex.Platform.DiskLayout;
using Apex.Platform.Logging;
using Apex.Platform.Persistence;
using Apex.Platform.ProcessControl;
using Apex.Platform.PublishPipeline;
using Apex.Platform.RootResolution;
using Apex.Platform.RuntimePolicies;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Apex.Platform.Secrets;
using Doctor;
using Maintenance;

namespace ServiceHost
{
    public sealed partial class AutonomyCoordinator
    {
        private void EnsureGovernedTruth(OperationalState state)
        {
            var dynamicSymbols = this.ResolveDynamicDiscoverySymbols();
            bool rebuildDiscovery = state.Discovery.Universe.Count == 0 || this.ShouldRebuildDiscoveryUniverse(state.Discovery, dynamicSymbols);
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.Ordinal))
            {
                rebuildDiscovery = false;
            }
            if (rebuildDiscovery)
            {
                state.Discovery = this.marketDiscovery.Run(this.BuildMassiveDiscoveryPolicy(this.Policies.Discovery), DateTime.UtcNow, dynamicSymbols);
                state.FactoryCandidates = new List<BranchCandidate>();
                state.CourtCandidates = new List<BranchCandidate>();
                state.TierState = new TierState { TerminalTruthStatus = "zero-terminal-truth" };
            }

            // LEGACY TEARDOWN, STAGE 2, physical removal (2026-07-25, operator-authorized after the
            // risk/benefit tradeoff was made explicit -- see court_owner_tier_removal_manifest.md section
            // C0). BranchFactoryService.Generate was a hardcoded-constant stub (always returned an empty
            // list regardless of input) -- inlined directly and the class deleted, since a stub with no
            // real logic left to run is genuinely dead weight, not a "cascading retirement" the way the
            // three services below are. predatorCourt.Score is deliberately NOT inlined: it still runs its
            // real scoring logic, which naturally produces an empty result because its input
            // (state.FactoryCandidates) is always empty now -- that's the correct, self-consistent way for
            // a cascading retirement to behave (if FactoryCandidates were ever non-empty again for any
            // reason, Score would correctly resume scoring), unlike a hardcoded stub which would silently
            // ignore real input. Same reasoning kept TierGovernanceService/OwnerCourtService/
            // DominationAssessmentService unmodified elsewhere.
            if (state.FactoryCandidates.Count == 0)
            {
                state.FactoryCandidates = new List<BranchCandidate>();
            }

            if (state.CourtCandidates.Count == 0)
            {
                state.CourtCandidates = this.predatorCourt.Score(state.FactoryCandidates);
            }

            // CHANGE 35: KILL_LIST_CANDIDATE_FILTER_LAW
            // Evict killed symbols from CourtCandidates and loaded TierState before governance runs.
            // Prevents killed execution anchors from winning TierGovernance by score inertia.
            // If the current TerminalTruth was a killed symbol, mark tier state for re-run.
            // CHANGE 98: KILL_LIST_CONTINUITY_CLEAR_LAW + SUPPRESS_LIST_PRIMARY_FILTER_LAW
            // Clear owner_continuity.txt when it anchors a killed symbol — breaks the stale-anchor
            // deadlock that occurs when execution_session_state.json fails to parse (file-race at 1Hz).
            // Also evict suppressed (probation) symbols from primary TierState so court routes to the
            // next eligible candidate (e.g. XRPUSDT) instead of a suppress-locked symbol (BTCUSDT).
            RuntimePolicyState governancePolicy = null;
            try
            {
                var killPolicyPath = System.IO.Path.Combine(this.Paths.RuntimeLiveRoot, "runtime_policy_state.json");
                if (System.IO.File.Exists(killPolicyPath))
                {
                    var lp = this.ReadRuntimePolicyStateForGovernance(killPolicyPath);
                    if (lp != null)
                    {
                        governancePolicy = lp;
                        bool isValidationBypass = false;
                        if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.Ordinal))
                        {
                            if (state.TierState != null && state.TierState.Candidates != null && state.TierState.Candidates.Count > 0)
                            {
                                isValidationBypass = true;
                            }
                        }

                        if (!isValidationBypass)
                        {
                            if (lp.ActiveKillList != null && lp.ActiveKillList.Count > 0)
                            {
                                var ks = new System.Collections.Generic.HashSet<string>(lp.ActiveKillList, StringComparer.OrdinalIgnoreCase);
                                if (state.CourtCandidates != null)
                                    state.CourtCandidates = state.CourtCandidates.Where(c => !ks.Contains(c.Symbol)).ToList();
                                if (state.TierState != null && state.TierState.Candidates != null)
                                {
                                    state.TierState.Candidates = state.TierState.Candidates.Where(c => !ks.Contains(c.Symbol)).ToList();
                                    bool evicted = state.TierState.TerminalTruthId != null
                                        && !state.TierState.Candidates.Any(c => string.Equals(c.CandidateId, state.TierState.TerminalTruthId, StringComparison.OrdinalIgnoreCase));
                                    if (evicted) { state.TierState.TerminalTruthId = null; state.TierState.TerminalTruthStatus = "kill-list-evicted"; }
                                }
                                // CHANGE 98: Clear owner_continuity.txt if it contains a killed symbol.
                                // Prevents exec-state file-race from falling through to a stale killed anchor.
                                try
                                {
                                    var contPath = System.IO.Path.Combine(this.Paths.RuntimeLiveRoot, "owner_continuity.txt");
                                    if (System.IO.File.Exists(contPath))
                                    {
                                        var contSymbol = System.IO.File.ReadAllText(contPath).Trim();
                                        if (!string.IsNullOrEmpty(contSymbol) && ks.Contains(contSymbol))
                                        {
                                            System.IO.File.WriteAllText(contPath, string.Empty);
                                        }
                                    }
                                }
                                catch { }
                            }
                            // CHANGE 98: Evict suppressed (probation) symbols from primary TierState.
                            // Suppressed symbols have insufficient evidence and must not win primary owner.
                            if (lp.ActiveSuppressList != null && lp.ActiveSuppressList.Count > 0)
                            {
                                var ss = new System.Collections.Generic.HashSet<string>(lp.ActiveSuppressList, StringComparer.OrdinalIgnoreCase);
                                if (state.TierState != null && state.TierState.Candidates != null)
                                {
                                    state.TierState.Candidates = state.TierState.Candidates.Where(c => !ss.Contains(c.Symbol)).ToList();
                                    bool evictedBySuppress = state.TierState.TerminalTruthId != null
                                        && !state.TierState.Candidates.Any(c => string.Equals(c.CandidateId, state.TierState.TerminalTruthId, StringComparison.OrdinalIgnoreCase));
                                    if (evictedBySuppress) { state.TierState.TerminalTruthId = null; state.TierState.TerminalTruthStatus = "suppress-list-evicted"; }
                                }
                                // CHANGE 110: SUPPRESS_CONTINUITY_CLEAR_LAW
                                // Clear owner_continuity.txt if it contains a suppressed symbol.
                                // Mirrors CHANGE 98 kill-list logic: prevents a stale suppressed anchor from
                                // winning the OwnerCourt execution-anchor bypass with hardcoded scores,
                                // routing execution to a suppressed symbol that the policy gate will then DENY.
                                try
                                {
                                    var contPath = System.IO.Path.Combine(this.Paths.RuntimeLiveRoot, "owner_continuity.txt");
                                    if (System.IO.File.Exists(contPath))
                                    {
                                        var contSymbol = System.IO.File.ReadAllText(contPath).Trim();
                                        if (!string.IsNullOrEmpty(contSymbol) && ss.Contains(contSymbol))
                                        {
                                            System.IO.File.WriteAllText(contPath, string.Empty);
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                }
            }
            catch { /* kill-list filter must never crash the pipeline */ }

            bool policyEvictedTerminal = this.ApplyRuntimePolicyGovernanceFilters(state, governancePolicy);

            string activeOwner = this.ReadActiveExecutionOwner(governancePolicy);
            bool isStaleAnchor = state.TierState != null
                && string.Equals(state.TierState.TerminalTruthStatus, "execution-anchor", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(activeOwner);

            bool shouldReduce = false;
            if (state.TierState == null || state.TierState.Candidates == null || state.TierState.Candidates.Count == 0
                || string.Equals(state.TierState.TerminalTruthStatus, "kill-list-evicted", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.TierState.TerminalTruthStatus, "suppress-list-evicted", StringComparison.OrdinalIgnoreCase)
                || policyEvictedTerminal
                || isStaleAnchor)
            {
                shouldReduce = true;
            }

            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.Ordinal))
            {
                if (state.TierState != null && state.TierState.Candidates != null && state.TierState.Candidates.Count > 0)
                {
                    shouldReduce = false;
                }
            }

            // tierGovernance.Reduce and ownerCourt.Select below are unmodified -- state.CourtCandidates is
            // always empty now (see the retirement note above), and both already handle that as an
            // existing cold-start state (zero-terminal-truth / hard-no-winner) via their own intact logic.
            // Verified this is the correct choice, not an oversight: gutting DominationAssessmentService
            // the same way CapitalGateService/BranchFactoryService were gutted broke 16 integration tests
            // that check its output is a member of a fixed classification set -- "no answer" isn't a valid
            // member, but the real logic run on empty input already produces the correct one. Same
            // reasoning applies here by construction. See court_owner_tier_removal_manifest.md section C0.
            if (shouldReduce)
            {
                state.TierState = this.tierGovernance.Reduce(state.CourtCandidates);
            }

            if (this.IsForbiddenOwner(state.OwnerVerdict, governancePolicy) || this.ShouldRefreshOwnerVerdict(state))
            {
                state.OwnerVerdict = this.ownerCourt.Select(state.TierState, this.Policies.Owner, this.ReadActiveExecutionOwner(governancePolicy));
            }
        }

        private List<string> ResolveDynamicDiscoverySymbols()
        {
            var symbols = new List<string>();
            try
            {
                var profile = this.store.ReadJson(
                    Path.Combine(this.Paths.SecretsRoot, "binance", "testnet.json"),
                    new BinanceSecretProfile());
                var client = new UnifiedExchangeClient(profile);
                var universe = client.GetTestnetFuturesUniverse();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (universe != null)
                {
                    foreach (var info in universe)
                    {
                        if (info != null && info.Success && !string.IsNullOrWhiteSpace(info.Symbol) && seen.Add(info.Symbol))
                        {
                            symbols.Add(info.Symbol.Trim().ToUpperInvariant());
                        }
                    }
                }
            }
            catch { }

            return symbols;
        }

        private DiscoveryPolicy BuildMassiveDiscoveryPolicy(DiscoveryPolicy source)
        {
            if (source == null)
            {
                source = new DiscoveryPolicy();
            }

            return new DiscoveryPolicy
            {
                MarketRotationSize = Math.Max(24, source.MarketRotationSize),
                SymbolsPerSession = Math.Max(120, source.SymbolsPerSession),
                Symbols = source.Symbols != null ? new List<string>(source.Symbols) : new List<string>(),
                Sessions = source.Sessions != null ? new List<string>(source.Sessions) : new List<string>(),
                Regimes = this.ExpandUnique(source.Regimes, new[] { "trend", "range", "shock", "reversal", "session-volatility", "funding-dislocation", "compression-breakout", "post-spike-reversion" }),
                Families = this.ExpandUnique(source.Families, new[] { "micro-structure", "mean-reversion", "momentum", "breakout", "carry", "volatility-expansion", "range-compression", "trend-continuation", "reversal", "liquidity-sweep", "spread-normalization", "session-volatility", "funding-carry-dislocation", "compression-breakout", "post-spike-mean-reversion" }),
                HoldingBehaviors = this.ExpandUnique(source.HoldingBehaviors, new[] { "scalp", "intraday", "swing", "short-horizon", "medium-horizon", "long-intraday" }),
                StructuralMotifs = this.ExpandUnique(source.StructuralMotifs, new[] { "breakout-continuation", "reversion-reclaim", "carry-trend", "liquidity-sweep", "momentum-cascade", "session-volatility-burst", "funding-dislocation-revert", "compression-breakout", "post-spike-reversion" }),
                VolatilityStates = this.ExpandUnique(source.VolatilityStates, new[] { "compressed", "expanding", "dislocated", "calm", "impulse", "post-spike" })
            };
        }

        private FactoryPolicy BuildMassiveFactoryPolicy(FactoryPolicy source)
        {
            if (source == null)
            {
                source = new FactoryPolicy();
            }

            return new FactoryPolicy
            {
                FamilyBudget = Math.Max(30, source.FamilyBudget),
                NoveltyQuota = Math.Max(800, source.NoveltyQuota),
                MaxBranchesPerFamily = Math.Max(80, source.MaxBranchesPerFamily),
                MaxBranchesPerSymbol = Math.Max(20, source.MaxBranchesPerSymbol),
                SuccessorBuffer = Math.Max(20, source.SuccessorBuffer)
            };
        }

        private List<string> ExpandUnique(IList<string> source, IEnumerable<string> required)
        {
            var expanded = source != null ? new List<string>(source) : new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < expanded.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(expanded[i]))
                    seen.Add(expanded[i].Trim());
            }

            if (required != null)
            {
                foreach (var item in required)
                {
                    if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim()))
                        expanded.Add(item.Trim());
                }
            }

            return expanded;
        }

        private bool ShouldRebuildDiscoveryUniverse(DiscoveryState discovery, IList<string> dynamicSymbols)
        {
            if (discovery == null || discovery.Universe == null || discovery.Universe.Count == 0)
            {
                return true;
            }

            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.Ordinal))
            {
                return false;
            }

            var currentSymbols = discovery.Universe
                .Select(slice => slice.Symbol)
                .Where(symbol => !string.IsNullOrWhiteSpace(symbol))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            var currentFamilies = discovery.Universe
                .Select(slice => slice.Family)
                .Where(family => !string.IsNullOrWhiteSpace(family))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (dynamicSymbols != null && dynamicSymbols.Count >= 40 && currentSymbols < Math.Min(40, dynamicSymbols.Count))
            {
                return true;
            }

            if (currentFamilies < 15)
            {
                return true;
            }

            return dynamicSymbols != null && dynamicSymbols.Count >= 50 && discovery.Universe.Count < 600;
        }
    }
}
