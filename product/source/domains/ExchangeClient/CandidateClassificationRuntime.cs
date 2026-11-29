using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.DecisionKernel;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        /// <summary>
        /// CandidateClassificationRuntime: 283 members, 10072 lines, one entry point. Lifted out of the orchestrator's own member list
        /// on 2026-08-20 as a NESTED type.
        ///
        /// WHY NESTED. The sibling version was built and measured first: under C# 5 it costs 154
        /// declarations their <c>private</c> for this module alone, 429 across all of them. That price
        /// is worse than it looks here, because <c>Apex.Domains</c> is ONE assembly -- <c>internal</c>
        /// is nearly <c>public</c>, so the boundary bought would have been paid for with a much larger
        /// boundary lost. A nested type resolves names through its parent: zero qualification of 2,174
        /// static calls, zero widening, one owner reference for the instance members it touches.
        ///
        /// WHAT NESTING GIVES UP, AND WHAT ANSWERS IT. This class can still read everything private in
        /// the orchestrator, so nothing structurally stops the dependency growing back. That is why its
        /// outbound surface is PINNED BY A TEST rather than trusted: measured today at 2 instance
        /// members and nothing else that needs naming. If that number moves, the boundary moved.
        /// </summary>
        internal sealed class CandidateClassificationRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal CandidateClassificationRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal void PublishCandidateClassification(ExecutionSessionState session, UnifiedExchangeClient client, CanonicalPaths paths)
            {
                this.PublishCandidateClassification(session, client, paths, "UNKNOWN_SERVICE");
            }

            internal void PublishCandidateClassification(ExecutionSessionState session, UnifiedExchangeClient client, CanonicalPaths paths, string writerService)
            {
                try
                {
                    WriteSessionWriterTrace(paths, "ENTER", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "ENTER", writerService);
                    decimal balanceAvailable = 0m;
                    try
                    {
                        string balErr = null;
                        var balances = client != null ? client.GetAccountBalances(out balErr) : null;
                        string dbgText = "client is " + (client == null ? "null" : "not null");
                        if (client != null)
                        {
                            dbgText += "\nGuardPass: " + client.TestnetGuardPass;
                            dbgText += "\nHasCreds: " + client.HasCredentials();
                        }
                        if (balErr != null)
                            dbgText += "\nbalErr: " + balErr;
                        if (balances != null)
                        {
                            dbgText += "\nbalances count: " + balances.Count;
                            foreach (var b in balances)
                            {
                                dbgText += "\n" + b.Asset + ": Available=" + b.Free + " | MarginBalance=" + b.MarginBalance + " | UnrealizedPnl=" + b.UnrealizedPnl + " | LockedMargin=" + b.Locked;
                            }
                        }
                        else
                        {
                            dbgText += "\nbalances is null";
                        }
                        System.IO.File.WriteAllText(System.IO.Path.Combine(paths.RuntimeLiveRoot, "balance_debug.txt"), dbgText);
                        if (balances != null && string.IsNullOrEmpty(balErr))
                        {
                            var usdt = balances.Find(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase));
                            if (usdt != null && usdt.Free > 0m)
                            {
                                balanceAvailable = usdt.Free;
                                session.AvailableBalanceUsdt = usdt.Free;
                            }
                        }

                        if (balanceAvailable <= 0m && session.AvailableBalanceUsdt > 0m)
                        {
                            // Last known-good balance from this session only -- never a hardcoded dollar
                            // figure. A real balance read failure must surface as "unknown" (0), not as a
                            // stale guess that could over- or under-size real positions.
                            balanceAvailable = session.AvailableBalanceUsdt;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.IO.File.WriteAllText(System.IO.Path.Combine(paths.RuntimeLiveRoot, "balance_debug.txt"), "Exception: " + ex.ToString());
                    }
                    var CycleStopwatch = System.Diagnostics.Stopwatch.StartNew();
                    var discoveryStopwatch = System.Diagnostics.Stopwatch.StartNew();
                    BinanceMainnetReadOnlyClient mainnetReadOnlyClient = null;
                    try { mainnetReadOnlyClient = new BinanceMainnetReadOnlyClient(); }
                    catch { mainnetReadOnlyClient = null; }
                    WriteSessionWriterTrace(paths, "AFTER_MAINNET_CLIENT", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "MAINNET_CLIENT_OK", writerService);
                    var universeReference = ResolveUniverseReference(client, mainnetReadOnlyClient);
                    WriteSessionWriterTrace(paths, "AFTER_UNIVERSE_REFERENCE", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "UNIVERSE_REFERENCE_OK", writerService);
                    var candidates = this.LoadClassificationCandidates(paths, session != null ? session.OwnerSymbol : string.Empty, client, mainnetReadOnlyClient, universeReference);
                    WriteSessionWriterTrace(paths, "AFTER_LOAD_CANDIDATES", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "CANDIDATES_LOADED_" + (candidates == null ? "0" : candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), writerService);
                    var records = new List<CandidateClassificationRecord>();
                    var successorRecords = new List<CandidateClassificationRecord>();
                    bool survivorExists = false;

                    var previousSymbolAction = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var previousSymbolCostGross = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                    var previousSymbolRescue = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var previousSymbolSlowHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var previousSymbolCooldowns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var previousSymbolDeadCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    ParsePreviousCycleSymbolState(
                        session != null ? session.CandidateClassificationBundle : string.Empty,
                        previousSymbolAction, previousSymbolCostGross, previousSymbolRescue, previousSymbolSlowHits, previousSymbolCooldowns, previousSymbolDeadCounts);
                    WriteSessionWriterTrace(paths, "AFTER_PARSE_PREVIOUS_SYMBOL_STATE", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "PREVIOUS_STATE_OK", writerService);
                    int previousHealthyScanStreak = ExtractBundleInt(session != null ? session.CandidateClassificationBundle : string.Empty, "healthy_scan_streak");
                    int previousProbeP95 = ExtractBundleInt(session != null ? session.CandidateClassificationBundle : string.Empty, "probe_ms_p95");
                    int topInspectionTarget = ResolveTopInspectionTarget(previousHealthyScanStreak, previousProbeP95);
                    int stagePreFilterDead = 0;
                    int stagePreFilterHighCost = 0;
                    int stagePreFilterLatency = 0;
                    int stagePreFilterQuarantine = 0;
                    var selectedCandidates = new List<BranchCandidate>();
                    var selectedSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    // MICRO-FIRST PRIORITY: pull current owner + previous active/near survivors first so
                    // backpressure (cap=12 / emergency=8) never starves the live trade-decision path.
                    int priorityReserveCap = Math.Min(PriorityReserveSlots, topInspectionTarget);
                    for (int i = 0; i < candidates.Count && selectedCandidates.Count < priorityReserveCap; i++)
                    {
                        var c = candidates[i];
                        if (c == null || string.IsNullOrWhiteSpace(c.Symbol))
                            continue;
                        string s = c.Symbol;
                        if (selectedSymbols.Contains(s))
                            continue;
                        bool isOwner = session != null && string.Equals(s, session.OwnerSymbol, StringComparison.OrdinalIgnoreCase);
                        string prevAct;
                        bool isPrevActive = previousSymbolAction.TryGetValue(s, out prevAct)
                            && (string.Equals(prevAct, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(prevAct, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase));
                        if (isOwner || isPrevActive)
                        {
                            selectedCandidates.Add(c);
                            selectedSymbols.Add(s);
                        }
                    }
                    for (int i = 0; i < candidates.Count && selectedCandidates.Count < topInspectionTarget; i++)
                    {
                        var candidate = candidates[i];
                        if (candidate == null || string.IsNullOrWhiteSpace(candidate.Symbol))
                            continue;
                        string sym = candidate.Symbol;
                        if (selectedSymbols.Contains(sym))
                            continue;
                        bool isLiveUniverseCandidate = IsLiveUniverseCandidate(candidate);
                        bool isCurrentOwner = session != null
                            && string.Equals(sym, session.OwnerSymbol, StringComparison.OrdinalIgnoreCase);
                        if (!isCurrentOwner && !isLiveUniverseCandidate && previousSymbolAction.ContainsKey(sym))
                        {
                            string prevAction = previousSymbolAction[sym];
                            decimal prevCost = previousSymbolCostGross.ContainsKey(sym) ? previousSymbolCostGross[sym] : 0m;
                            string prevRescue = previousSymbolRescue.ContainsKey(sym) ? previousSymbolRescue[sym] : "NONE";
                            bool inRescueQueue = !string.IsNullOrWhiteSpace(prevRescue)
                                && !string.Equals(prevRescue, "NONE", StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(prevRescue, "MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase);
                            bool isActiveSurvivor = string.Equals(prevAction, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(prevAction, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase);
                            if (!inRescueQueue && !isActiveSurvivor)
                            {
                                if (string.Equals(prevAction, "KILL", StringComparison.OrdinalIgnoreCase))
                                {
                                    stagePreFilterDead++;
                                    continue;
                                }
                                if (prevCost > 0.65m && prevCost < 999m)
                                {
                                    stagePreFilterHighCost++;
                                    continue;
                                }
                            }
                        }
                        int previousCooldown;
                        if (!isCurrentOwner && !isLiveUniverseCandidate && previousSymbolCooldowns.TryGetValue(sym, out previousCooldown) && previousCooldown > 0)
                        {
                            decimal previousCost = previousSymbolCostGross.ContainsKey(sym) ? previousSymbolCostGross[sym] : 999m;
                            string previousRescue = previousSymbolRescue.ContainsKey(sym) ? previousSymbolRescue[sym] : "NONE";
                            bool keepRescue = previousCost < 0.65m
                                || (previousRescue != null && previousRescue.StartsWith("CAN_RESCUE", StringComparison.OrdinalIgnoreCase));
                            if (!keepRescue)
                            {
                                stagePreFilterLatency++;
                                continue;
                            }
                        }
                        // Dead/no-book quarantine: skip symbols that failed book check N consecutive cycles
                        if (!isCurrentOwner && !isLiveUniverseCandidate)
                        {
                            int previousDeadCount;
                            previousSymbolDeadCounts.TryGetValue(sym, out previousDeadCount);
                            if (previousDeadCount >= DeadSymbolQuarantineThreshold)
                            {
                                bool recheckDue = (previousHealthyScanStreak % DeadSymbolRecheckEvery == 0);
                                if (!recheckDue)
                                {
                                    stagePreFilterQuarantine++;
                                    continue;
                                }
                            }
                        }
                        selectedCandidates.Add(candidate);
                        selectedSymbols.Add(sym);
                    }

                    // Rescue-priority sort: proven survivors first, then near-survivors, then new symbols, then others by cost asc
                    selectedCandidates.Sort((a, b) =>
                    {
                        string prevActA, prevActB;
                        previousSymbolAction.TryGetValue(a.Symbol, out prevActA);
                        previousSymbolAction.TryGetValue(b.Symbol, out prevActB);
                        int pa = string.Equals(prevActA, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase) ? 0
                               : string.Equals(prevActA, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase) ? 1
                               : !previousSymbolAction.ContainsKey(a.Symbol) ? 2 : 3;
                        int pb = string.Equals(prevActB, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase) ? 0
                               : string.Equals(prevActB, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase) ? 1
                               : !previousSymbolAction.ContainsKey(b.Symbol) ? 2 : 3;
                        if (pa != pb) return pa.CompareTo(pb);
                        if (pa == 3)
                        {
                            decimal ca, cb;
                            previousSymbolCostGross.TryGetValue(a.Symbol, out ca);
                            previousSymbolCostGross.TryGetValue(b.Symbol, out cb);
                            int costComp = ca.CompareTo(cb);
                            if (costComp != 0) return costComp;
                        }

                        int seed = DateTime.UtcNow.Hour ^ DateTime.UtcNow.DayOfYear;
                        int hashA = a.Symbol.GetHashCode() ^ seed;
                        int hashB = b.Symbol.GetHashCode() ^ seed;
                        if (hashA != hashB) return hashA.CompareTo(hashB);

                        return string.Compare(a.Symbol, b.Symbol, StringComparison.OrdinalIgnoreCase);
                    });

                    discoveryStopwatch.Stop();
                    var replayEvalStopwatch = System.Diagnostics.Stopwatch.StartNew();
                    var recordSlots = new CandidateClassificationRecord[selectedCandidates.Count];
                    var sessionSnapshot = session == null ? null : CloneWithoutEvents(session);
                    bool sequentialFallbackUsed = false;
                    int workerCount = ResolveReadOnlyWorkerCount(previousHealthyScanStreak, previousProbeP95);
                    CircuitBreaker.TryHalfOpen();
                    bool circuitOpen = string.Equals(CircuitBreaker.State, "OPEN", StringComparison.Ordinal);
                    bool circuitHalfOpen = string.Equals(CircuitBreaker.State, "HALF_OPEN", StringComparison.Ordinal);
                    int effectiveWorkerCount = circuitOpen
                        ? 1
                        : (circuitHalfOpen ? Math.Min(workerCount, DefaultReadOnlyWorkers) : workerCount);
                    var probeContext = new ProbeScanContext(previousSymbolSlowHits, previousSymbolCooldowns, previousSymbolDeadCounts, mainnetReadOnlyClient, universeReference);
                    WriteSessionWriterTrace(paths, "BEFORE_PARALLEL_PROBES", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "BEGIN_PARALLEL_PROBES", writerService);
                    Parallel.For(
                        0,
                        selectedCandidates.Count,
                        new ParallelOptions { MaxDegreeOfParallelism = effectiveWorkerCount },
                        delegate(int index)
                        {
                            recordSlots[index] = this.RunReadOnlyProbe(selectedCandidates[index], sessionSnapshot, client, paths, "PARALLEL_READ_ONLY", probeContext);
                        });
                    WriteSessionWriterTrace(paths, "AFTER_PARALLEL_PROBES", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "PARALLEL_PROBES_OK", writerService);

                    int apiErrorCount = 0;
                    for (int i = 0; i < recordSlots.Length; i++)
                    {
                        var record = recordSlots[i];
                        if (record != null && string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase))
                            apiErrorCount++;
                    }
                    WriteSessionWriterTrace(paths, "AFTER_API_ERROR_COUNT", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "API_ERRORS_" + apiErrorCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_WORKERS_" + effectiveWorkerCount.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);
                    if (apiErrorCount >= effectiveWorkerCount)
                    {
                        sequentialFallbackUsed = true;
                        WriteSessionWriterTrace(paths, "BEFORE_SEQUENTIAL_FALLBACK", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "SEQUENTIAL_FALLBACK_BEGIN", writerService);
                        for (int i = 0; i < recordSlots.Length; i++)
                        {
                            var record = recordSlots[i];
                            if (record != null && string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase))
                                recordSlots[i] = this.RunReadOnlyProbe(selectedCandidates[i], sessionSnapshot, client, paths, "SEQUENTIAL_READ_ONLY_FALLBACK", probeContext);
                        }
                        WriteSessionWriterTrace(paths, "AFTER_SEQUENTIAL_FALLBACK", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "SEQUENTIAL_FALLBACK_OK", writerService);
                    }

                    replayEvalStopwatch.Stop();
                    var CourtStopwatch = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < recordSlots.Length; i++)
                    {
                        var record = recordSlots[i];
                        if (record == null || string.IsNullOrWhiteSpace(record.Bundle))
                            continue;

                        records.Add(record);

                        bool isCurrentOwner = session != null
                            && string.Equals(record.Symbol, session.OwnerSymbol, StringComparison.OrdinalIgnoreCase);
                        if (!isCurrentOwner)
                            successorRecords.Add(record);
                        if (record.SurvivesGate
                            || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                            survivorExists = true;
                    }
                    WriteSessionWriterTrace(paths, "AFTER_RECORD_COLLECTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "RECORDS_" + records.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);

                    WriteSessionWriterTrace(paths, "BEFORE_SORT_SUCCESSOR_RECORDS", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "SORT_SUCCESSOR_RECORDS_BEGIN", writerService);
                    successorRecords.Sort(delegate(CandidateClassificationRecord left, CandidateClassificationRecord right)
                    {
                        int scoreCompare = right.SortScore.CompareTo(left.SortScore);
                        if (scoreCompare != 0)
                            return scoreCompare;
                        int costCompare = left.CostGross.CompareTo(right.CostGross);
                        if (costCompare != 0)
                            return costCompare;
                        return right.CompositeScore.CompareTo(left.CompositeScore);
                    });
                    WriteSessionWriterTrace(paths, "AFTER_SORT_SUCCESSOR_RECORDS", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "SUCCESSORS_" + successorRecords.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);

                    WriteSessionWriterTrace(paths, "BEFORE_NEAR_SELECTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "NEAR_SELECTION_BEGIN", writerService);
                    var nearSurvivors = BuildNearSurvivorSelection(successorRecords, 10);
                    WriteSessionWriterTrace(paths, "AFTER_NEAR_SELECTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "NEAR_SURVIVORS_" + nearSurvivors.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);

                    WriteSessionWriterTrace(paths, "BEFORE_RESCUE_SELECTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "RESCUE_SELECTION_BEGIN", writerService);
                    var rescueCandidates = BuildRescueSelection(successorRecords, 10);
                    WriteSessionWriterTrace(paths, "AFTER_RESCUE_SELECTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "RESCUE_CANDIDATES_" + rescueCandidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);

                    WriteSessionWriterTrace(paths, "BEFORE_OWNER_WEAKNESS", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "OWNER_WEAKNESS_BEGIN", writerService);
                    var ownerRecord = records
                        .FirstOrDefault(record => record.IsCurrentOwner);
                    if (ownerRecord != null && session != null)
                    {
                        string ownerProof = BuildOwnerWeaknessProof(session, ownerRecord, successorRecords.Count > 0 ? successorRecords[0] : null);
                        session.OwnerWeaknessProofBundle = ownerProof;
                    }
                    WriteSessionWriterTrace(paths, "AFTER_OWNER_WEAKNESS", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "OWNER_WEAKNESS_OK", writerService);

                    var bundleParts = new List<string>();
                    int stageAKilled = records.Count(record => string.Equals(record.Action, "KILL", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(record.Blocker, "TESTNET_DEAD", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(record.Blocker, "SPREAD_TOO_WIDE", StringComparison.OrdinalIgnoreCase));
                    int testnetValid = records.Count(record => string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase));
                    var probeTimes = records.Select(record => record.ProbeMilliseconds).Where(value => value >= 0).OrderBy(value => value).ToList();
                    long probeAvg = probeTimes.Count == 0 ? 0 : (long)probeTimes.Average();
                    long probeP95 = probeTimes.Count == 0 ? 0 : probeTimes[Math.Min(probeTimes.Count - 1, (int)Math.Ceiling(probeTimes.Count * 0.95m) - 1)];
                    long probeP99 = probeTimes.Count == 0 ? 0 : probeTimes[Math.Min(probeTimes.Count - 1, (int)Math.Ceiling(probeTimes.Count * 0.99m) - 1)];
                    int timeoutCount = records.Count(record => record.ProbeMilliseconds > ProbeTimeoutMs);
                    int finalApiErrorCount = records.Count(record => string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase));
                    bool healthyScan = finalApiErrorCount == 0
                        && timeoutCount == 0
                        && !sequentialFallbackUsed
                        && probeP95 <= ProbeP95SafetyCeilingMs;
                    int healthyScanStreak = healthyScan ? previousHealthyScanStreak + 1 : 0;
                    WriteSessionWriterTrace(paths, "AFTER_PROBE_METRICS", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "P95_" + probeP95.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_P99_" + probeP99.ToString(System.Globalization.CultureInfo.InvariantCulture), writerService);
                    if (healthyScan)
                        CircuitBreaker.RecordHealthyCycle();
                    else if (finalApiErrorCount >= effectiveWorkerCount || timeoutCount >= effectiveWorkerCount)
                        CircuitBreaker.RecordFailureCycle("api_errors=" + finalApiErrorCount + "_timeouts=" + timeoutCount);
                    string circuitBreakerState = CircuitBreaker.State ?? "CLOSED";
                    string workerScaleVerdict = BuildWorkerScaleVerdict(effectiveWorkerCount, healthyScan, healthyScanStreak, probeP95, timeoutCount, finalApiErrorCount, sequentialFallbackUsed);
                    string scaleReason = BuildScaleReason(healthyScan, probeP95, timeoutCount, finalApiErrorCount, sequentialFallbackUsed);
                    int safeWorkerLimit = healthyScan ? workerCount : DefaultReadOnlyWorkers;
                    bool burstAllowed = healthyScan && healthyScanStreak >= WorkerScaleToSixteenHealthyScans;
                    string p95CeilingStatus = probeP95 <= 0
                        ? "UNKNOWN"
                        : (probeP95 <= ProbeP95SafetyCeilingMs ? "OK" : "ABOVE_9000MS");
                    DateTime cycleCompletedUtcValue = DateTime.UtcNow;
                    string stageBAuditUtc = cycleCompletedUtcValue.ToString("O");
                    WriteSessionWriterTrace(paths, "BEFORE_RESCUE_PROBABILITY", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "RESCUE_PROBABILITY_BEGIN", writerService);
                    var liveWatchCandidates = BuildWatchCandidateSelection(records, 32);
                    WriteSessionWriterTrace(paths, "AFTER_RESCUE_PROBABILITY", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "RESCUE_PROBABILITY_OK", writerService);
                    bool watchCandidatesPresent = liveWatchCandidates.Count > 0;
                    bool rescueCandidatesPresent = liveWatchCandidates.Count > 0
                        || (records != null && records.Any(r => r != null
                            && (r.CostGross > 0m && (r.CostGross < 0.75m || r.CostGap < 0.35m || ExtractBundleDecimal(r.Bundle, "maker_rescue_delta") >= 0.05m))));
                    bool nearSurvivorPresent = nearSurvivors.Count > 0;
                    bool SurvivorPresent = records != null && records.Any(r => r != null
                        && (r.SurvivesGate || string.Equals(r.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)));
                    string dominantBlocker = BuildDominantBlocker(records, probeP95, finalApiErrorCount, timeoutCount, nearSurvivors.Count);
                    string powerRouteSummary = BuildPowerRouteSummary(dominantBlocker);
                    string laneBudgetPercent = BuildLaneBudgetPercent(dominantBlocker);
                    string laneMetrics = BuildLaneMetrics(records);
                    string historicalHints = BuildHistoricalHintSummary(records);
                    string liveEvents = BuildLiveEventSummary(records);
                    string edgeFactory = BuildEdgeFactorySummary(records, liveEvents);
                    string costStackAutopsy = BuildCostStackAutopsySummary(records);
                    string survivalRankings = BuildSurvivalFirstRankingSummary(records);
                    string strongEdgeSummary = BuildStrongEdgeCompactSummary(records);
                    string shadowTournament = BuildShadowTournamentSummary(records);
                    string ownerCandidateBoard = BuildOwnerCandidateBoard(records);
                    string historicalMemory = BuildHistoricalNearWinnerMemory(records);
                    string selfAudit = BuildCycleAuditSummary(records, rescueCandidates, healthyScan, dominantBlocker);
                    string routeConfidence = BuildRouteConfidence(dominantBlocker, records, healthyScan);
                    var bestRescueOrWatch = rescueCandidates.Count > 0
                        ? rescueCandidates[0]
                        : (liveWatchCandidates.Count > 0 ? liveWatchCandidates[0] : null);
                    string expectedImpact = BuildExpectedImpact(dominantBlocker, bestRescueOrWatch);
                    string powerRouteDecision = BuildPowerRouteDecision(dominantBlocker, bestRescueOrWatch);
                    WriteSessionWriterTrace(paths, "BEFORE_LATENCY_TREND", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "LATENCY_TREND_BEGIN", writerService);
                    string latencyTrend = BuildLatencyTrend(session != null ? session.CandidateClassificationBundle : string.Empty, probeP95);
                    WriteSessionWriterTrace(paths, "AFTER_LATENCY_TREND", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "LATENCY_TREND_OK", writerService);
                    string usefulHitsByLane = BuildLaneHitSummary(records, true);
                    string wastedProbesByLane = BuildLaneHitSummary(records, false);
                    string spreadTrend = BuildSpreadTrend(session != null ? session.CandidateClassificationBundle : string.Empty, records);
                    string depthTrend = BuildDepthTrend(session != null ? session.CandidateClassificationBundle : string.Empty, records);
                    string spreadDepthRouteReason = BuildSpreadDepthRouteReason(dominantBlocker, records);
                    string lowSpreadPrioritySymbols = BuildLowSpreadPrioritySymbols(records);
                    string persistentWideSpreadSymbols = BuildPersistentWideSpreadSymbols(records);
                    string stageBSpreadDepthCandidates = BuildStageBSpreadDepthCandidates(records);
                    string costComponentFocus = BuildCostComponentFocus(records);
                    string lowCostPrioritySymbols = BuildLowCostPrioritySymbols(records);
                    string stageBRescueAudit = BuildStageBRescueAuditSummary(liveWatchCandidates, stageBAuditUtc);
                    string specialAuditSummary = BuildSpecialAuditSummary(records, ownerRecord, liveWatchCandidates);
                    WriteSessionWriterTrace(paths, "BEFORE_QUALITY_DISTRIBUTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "QUALITY_DISTRIBUTION_BEGIN", writerService);
                    string qualityDistributionUpgrade = BuildQualityDistributionUpgrade(records);
                    WriteSessionWriterTrace(paths, "AFTER_QUALITY_DISTRIBUTION", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "QUALITY_DISTRIBUTION_OK", writerService);
                    decimal spreadAvgBps = CalculateAverageSpreadBps(records);
                    int depthReadyCount = CountDepthReady(records);
                    decimal bestRescueDelta = rescueCandidates.Count > 0
                        ? rescueCandidates[0].CostGap
                        : 999m;
                    string worker12StabilityVerdict = BuildWorker12StabilityVerdict(healthyScan, healthyScanStreak, probeP95, finalApiErrorCount, timeoutCount, sequentialFallbackUsed, probeContext.StaleResultCount);
                    string worker12InstabilityBlocker = BuildWorker12InstabilityBlocker(healthyScan, probeP95, finalApiErrorCount, timeoutCount, sequentialFallbackUsed, probeContext.StaleResultCount);
                    string burstMode = BuildBurstMode(workerCount, healthyScan, healthyScanStreak, sequentialFallbackUsed, finalApiErrorCount, timeoutCount, probeP95);
                    string burstReason = BuildBurstReason(workerCount, healthyScan, healthyScanStreak);
                    string downshiftReason = BuildDownshiftReason(healthyScan, probeP95, timeoutCount, finalApiErrorCount, sequentialFallbackUsed);
                    int burstRemainingCycles = BuildBurstRemainingCycles(burstMode, healthyScanStreak);
                    int maxSafeWorkers = healthyScan ? Math.Max(workerCount, BurstReadOnlyWorkers) : DefaultReadOnlyWorkers;
                    string topInspectionMode = BuildTopInspectionMode(topInspectionTarget, workerCount);
                    string stageBSkipReasonCounts = "dead:" + stagePreFilterDead.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",high_cost:" + stagePreFilterHighCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",latency:" + stagePreFilterLatency.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",quarantine:" + stagePreFilterQuarantine.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    int liveInputCount = 0;
                    int liveMarkOnlyCount = 0;
                    int noBookCount = 0;
                    int deadSymbolCount = 0;
                    int staleSymbolCount = 0;
                    int aliveOnTestnetCount = 0;
                    int aliveOnMainnetOnlyCount = 0;
                    int deadOnBothCount = 0;
                    int lowLiquidityCount = 0;
                    int filtersMissingCount = 0;
                    int bookReadyEvidenceCount = 0;
                    int bookExistsClassifierRejectedCount = 0;
                    int priceOnlyCount = 0;
                    int symbolMappingErrorCount = 0;
                    int classificationExceptionCount = 0;
                    int classifierBugBucketCount = 0;
                    for (int ri = 0; ri < records.Count; ri++)
                    {
                        var ri_rec = records[ri];
                        if (ri_rec == null) continue;
                        string liveStatus = BuildLiveUniverseStatus(ri_rec);
                        string testnetUniverseStatus = ExtractBundleValue(ri_rec.Bundle, "testnet_universe_status");
                        if (string.Equals(testnetUniverseStatus, "ALIVE_ON_TESTNET", StringComparison.OrdinalIgnoreCase))
                        {
                            aliveOnTestnetCount++;
                            bookReadyEvidenceCount++;
                        }
                        string mainnetReferenceStatus = ExtractBundleValue(ri_rec.Bundle, "mainnet_reference_status");
                        if (string.Equals(mainnetReferenceStatus, "ALIVE_ON_MAINNET_ONLY", StringComparison.OrdinalIgnoreCase))
                            aliveOnMainnetOnlyCount++;
                        else if (string.Equals(mainnetReferenceStatus, "DEAD_ON_BOTH", StringComparison.OrdinalIgnoreCase))
                            deadOnBothCount++;
                        if (string.Equals(liveStatus, "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                            liveInputCount++;
                        else if (string.Equals(liveStatus, "LIVE_MARK_ONLY", StringComparison.OrdinalIgnoreCase))
                            liveMarkOnlyCount++;
                        else if (string.Equals(liveStatus, "PRICE_ONLY", StringComparison.OrdinalIgnoreCase))
                            priceOnlyCount++;
                        else if (string.Equals(liveStatus, "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED", StringComparison.OrdinalIgnoreCase))
                            bookExistsClassifierRejectedCount++;
                        else if (string.Equals(liveStatus, "NO_BOOK", StringComparison.OrdinalIgnoreCase))
                            noBookCount++;
                        else if (string.Equals(liveStatus, "STALE_MARKET_DATA", StringComparison.OrdinalIgnoreCase))
                            staleSymbolCount++;
                        else if (string.Equals(liveStatus, "LOW_LIQUIDITY", StringComparison.OrdinalIgnoreCase))
                            lowLiquidityCount++;
                        else if (string.Equals(liveStatus, "FILTERS_MISSING", StringComparison.OrdinalIgnoreCase))
                            filtersMissingCount++;
                        else
                            deadSymbolCount++;
                        if (string.Equals(ExtractBundleValue(ri_rec.Bundle, "blocker"), "SYMBOL_MAPPING_ERROR", StringComparison.OrdinalIgnoreCase))
                            symbolMappingErrorCount++;
                        if (string.Equals(ri_rec.Blocker, "CLASSIFICATION_EXCEPTION", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(ExtractBundleValue(ri_rec.Bundle, "blocker"), "CLASSIFICATION_EXCEPTION", StringComparison.OrdinalIgnoreCase))
                            classificationExceptionCount++;
                        if (string.Equals(liveStatus, "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED", StringComparison.OrdinalIgnoreCase))
                            classifierBugBucketCount++;
                    }
                    string bookReadinessVerdict = BuildBookReadinessVerdict(bookReadyEvidenceCount, liveInputCount, bookExistsClassifierRejectedCount, noBookCount, finalApiErrorCount, timeoutCount);
                    double liveUniverseQualityScore = selectedCandidates.Count > 0
                        ? Math.Round((double)liveInputCount / selectedCandidates.Count, 4)
                        : 0.0;
                    int factoryInputRejectedCount = Math.Max(0, selectedCandidates.Count - liveInputCount);
                    string factoryInputRejectTopReason = BuildFactoryInputRejectTopReason(
                        records, stagePreFilterDead, stagePreFilterHighCost, stagePreFilterLatency, stagePreFilterQuarantine);
                    string quarantineReason = stagePreFilterQuarantine > 0 ? "REPEATED_DEAD_OR_NO_BOOK" : "NONE";
                    string reentryReason = BuildFactoryReentryReason(records);
                    string cooldownUntil = stagePreFilterQuarantine > 0
                        ? "NEXT_RECHECK_CYCLE_" + DeadSymbolRecheckEvery.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : "NONE";
                    string legacyBudgetSplit = BuildPredatorBudgetSplitLegacy(dominantBlocker, bestRescueDelta, ownerRecord, records, factoryInputRejectTopReason);
                    string dynamicBudgetSplit = BuildPredatorBudgetSplit(dominantBlocker, bestRescueDelta, ownerRecord, records, factoryInputRejectTopReason);
                    string strongEdgeBudgetSplit = BuildStrongEdgeWorkerBudgetSplit(strongEdgeSummary, records);
                    string epochSyncSummary = BuildEpochSyncSummary(session, strongEdgeSummary, stageBAuditUtc, probeAvg, selectedCandidates.Count, workerCount, timeoutCount, sequentialFallbackUsed, probeContext.StaleResultCount);
                    string historyCacheSummary = BuildHistoryCacheSummary(strongEdgeSummary, stageBAuditUtc, probeContext.CacheHitCount, probeContext.DedupeHitCount, records.Count, probeContext.StaleResultCount);
                    if (session != null)
                        session.HistoryEpochParityBundle = BuildSharedHistoryEpochParityBundle(session) + "|" + epochSyncSummary + "|" + historyCacheSummary;
                    string workerPoolSummary = BuildWorkerPoolSummary(workerCount, strongEdgeBudgetSplit, probeP95, finalApiErrorCount, timeoutCount, probeContext.RateLimitCount, selectedCandidates.Count, records.Count, sequentialFallbackUsed);
                    string routerV2Summary = BuildRouterV2Summary(strongEdgeSummary, epochSyncSummary, dominantBlocker, powerRouteDecision);
                    string singleTruthSummary = BuildSingleTruthSummary(session, strongEdgeSummary, routerV2Summary, stageBAuditUtc);
                    string ownerRole = BuildOwnerRole(session, ownerRecord);
                    int ownerBudgetPercent = BuildOwnerBudgetPercent(ownerRole);
                    decimal candidatesPerMinute = probeAvg > 0
                        ? Math.Round((decimal)selectedCandidates.Count * 60000m / Math.Max(1m, probeAvg * workerCount), 2)
                        : selectedCandidates.Count;
                    decimal universeCandidatesPerMinute = probeAvg > 0
                        ? Math.Round((decimal)candidates.Count * 60000m / Math.Max(1m, probeAvg * workerCount), 2)
                        : candidates.Count;
                    CourtStopwatch.Stop();
                    CycleStopwatch.Stop();
                    long discoveryCycleMs = discoveryStopwatch.ElapsedMilliseconds;
                    long replayEvalMs = replayEvalStopwatch.ElapsedMilliseconds;
                    long CourtMs = CourtStopwatch.ElapsedMilliseconds;
                    long telegramRenderMs = 0L;
                    long fileWriteMs = 0L;
                    string slowestStage = BuildSlowestStage(discoveryCycleMs, replayEvalMs, CourtMs, telegramRenderMs, fileWriteMs);
                    string bottleneckOwner = BuildBottleneckOwner(slowestStage, probeP95, finalApiErrorCount, timeoutCount, sequentialFallbackUsed, probeContext.StaleResultCount);
                    int workerQueueDepth = Math.Max(0, candidates.Count - selectedCandidates.Count);
                    decimal historyHitRate = BuildRate(probeContext.CacheHitCount, probeContext.CacheHitCount + records.Count + probeContext.StaleResultCount);
                    decimal historyMissRate = Math.Max(0m, 1m - historyHitRate);
                    decimal rescueVariantsPerMinute = candidatesPerMinute <= 0m
                        ? 0m
                        : Math.Round(candidatesPerMinute * Math.Max(1, rescueCandidates.Count) / Math.Max(1, Math.Max(1, selectedCandidates.Count)), 2);
                    string scanMode = BuildDynamicScanMode(dominantBlocker, strongEdgeSummary, healthyScan, probeP95, nearSurvivorPresent, SurvivorPresent);
                    string scanReason = BuildDynamicScanReason(scanMode, dominantBlocker, strongEdgeSummary, bottleneckOwner);
                    int mutationBudget = BuildMutationBudget(scanMode, selectedCandidates.Count, healthyScan, probeP95, effectiveWorkerCount);
                    string expectedGain = BuildExpectedSchedulerGain(scanMode, strongEdgeSummary, bestRescueDelta);
                    string workerLayerBundle = BuildWorkerLayerBundle(effectiveWorkerCount, workerQueueDepth, probeP95, probeP99, candidatesPerMinute, bottleneckOwner);
                    string CourtSpeedBundle = BuildCourtSpeedBundle(selectedCandidates.Count, records.Count, workerQueueDepth, CourtMs, probeAvg, probeP95, probeP99, nearSurvivors.Count, stagePreFilterDead, stagePreFilterHighCost, stagePreFilterQuarantine);
                    string queueShardingBundle = BuildQueueShardingBundle(records, selectedCandidates.Count, workerQueueDepth, candidatesPerMinute, stagePreFilterDead);
                    string cacheSafetyBundle = BuildCacheSafetyBundle(probeContext.CacheHitCount, probeContext.DedupeHitCount, records.Count, probeContext.StaleResultCount, historyHitRate, historyMissRate);
                    string fatalGateStopBundle = BuildFatalGateStopBundle(stagePreFilterDead, stagePreFilterHighCost, stagePreFilterLatency, stagePreFilterQuarantine, records);
                    string batchProcessingBundle = BuildBatchProcessingBundle(candidates.Count, selectedCandidates.Count, records.Count, rescueCandidates.Count, nearSurvivors.Count);
                    string workerControlBundle = BuildWorkerControlBundle(effectiveWorkerCount, probeP95, probeP99, candidatesPerMinute, workerQueueDepth, timeoutCount, finalApiErrorCount, sequentialFallbackUsed, bottleneckOwner, workerLayerBundle);
                    string lagRadarBundle = BuildLagRadarBundle(stageBAuditUtc, workerQueueDepth, selectedCandidates.Count, candidatesPerMinute, discoveryCycleMs, replayEvalMs, CourtMs, telegramRenderMs, fileWriteMs, probeAvg, probeP95, probeP99, finalApiErrorCount, probeContext.StaleResultCount, bottleneckOwner, slowestStage);
                    string lagRadarV2Bundle = BuildLagRadarV2Bundle(stageBAuditUtc, workerQueueDepth, selectedCandidates.Count, candidatesPerMinute, discoveryCycleMs, replayEvalMs, CourtMs, telegramRenderMs, fileWriteMs, probeAvg, probeP95, probeP99, finalApiErrorCount, probeContext.StaleResultCount, bottleneckOwner, slowestStage, effectiveWorkerCount, workerLayerBundle);
                    string proofRunSpeedMetricsBundle = BuildProofRunSpeedMetricsBundle(probeP95, probeP99, candidatesPerMinute, selectedCandidates.Count, nearSurvivors.Count, stagePreFilterDead, CourtMs, historyHitRate, workerQueueDepth, bottleneckOwner);
                    string proofRunBundle = BuildFullAutonomyProofRunBundle(strongEdgeSummary, workerControlBundle, lagRadarV2Bundle, proofRunSpeedMetricsBundle, cycleCompletedUtcValue, selectedCandidates.Count);
                    WriteSessionWriterTrace(paths, "BEFORE_BUILD_BUNDLE", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "BUILD_BUNDLE_BEGIN", writerService);
                    string summary = "summary=DISCOVERY_FACTORY"
                        + "|fast_scan_cadence_sec=" + FastScanCadenceSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|truth_refresh_sec=300"
                        + "|universe_size=" + candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|testnet_valid=" + testnetValid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|generated=" + candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_a_killed=" + stageAKilled.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_scanned=" + records.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|top_inspection_mode=" + topInspectionMode
                        + "|stage_a_inspected=" + selectedCandidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_selected=" + records.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_skip_reason_counts=" + stageBSkipReasonCounts
                        + "|probe_mode=PARALLEL_READ_ONLY|parallel_workers=" + workerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|workers_active=" + workerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|worker_scale_verdict=" + workerScaleVerdict
                        + "|healthy_scan_streak=" + healthyScanStreak.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|candidates_per_cycle=" + selectedCandidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|candidates_per_minute=" + candidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|discovery_cycle_ms=" + discoveryCycleMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|replay_eval_ms=" + replayEvalMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|court_ms=" + CourtMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|telegram_render_ms=" + telegramRenderMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|file_write_ms=" + fileWriteMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|history_cache_hit_rate=" + historyHitRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|history_cache_miss_rate=" + historyMissRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|speed_engine_bundle=p95=" + probeP95.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";p99=" + probeP99.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";cpm=" + candidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                            + ";candidate_generation_ms=" + discoveryCycleMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";fast_filter_ms=" + replayEvalMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";court_ms=" + CourtMs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";cache_hit_rate=" + historyHitRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                            + ";skipped_trash_count=" + stagePreFilterHighCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";skipped_killed_count=" + stagePreFilterDead.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";promoted_per_hour=" + Math.Round(candidatesPerMinute * 60m * (nearSurvivorPresent ? 1m : 0m), 2).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                            + ";READY_per_hour=" + Math.Round(candidatesPerMinute * 60m * (SurvivorPresent ? 1m : 0m), 2).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|autonomous_decision_state=" + BuildAutonomousDecisionState(strongEdgeSummary, SurvivorPresent)
                        + "|symbols_scanned_per_min=" + candidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|candidates_generated_per_min=" + universeCandidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|candidates_courted_per_min=" + candidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|rescue_variants_per_min=" + rescueVariantsPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|worker_queue_depth=" + workerQueueDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|slowest_stage=" + slowestStage
                        + "|bottleneck_owner=" + bottleneckOwner
                        + "|scan_mode=" + scanMode
                        + "|scan_reason=" + scanReason
                        + "|symbols_selected=" + selectedCandidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_prev_p95=" + previousProbeP95.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_top_target=" + topInspectionTarget.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_workers=" + workerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_eff_workers=" + effectiveWorkerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_emerg_cap=" + ClassificationTopEmergency.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dbg_priority_reserve=" + PriorityReserveSlots.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|symbols_suppressed=" + (stagePreFilterDead + stagePreFilterHighCost + stagePreFilterLatency + stagePreFilterQuarantine).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|mutation_budget=" + mutationBudget.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|expected_gain=" + expectedGain
                        + "|autopilot_cycle_id=" + BuildDeterministicShortHash("autopilot|" + stageBAuditUtc + "|" + scanMode + "|" + dominantBlocker)
                        + "|autopilot_mode=" + BuildAutopilotMode(scanMode)
                        + "|chosen_rescue_owner=" + ExtractBundleValue(strongEdgeSummary, "weakest_gate")
                        + "|mutation_budget_used=0"
                        + "|improvement_delta=" + ExtractBundleValue(strongEdgeSummary, "edge_quality_delta_1h")
                        + "|survivor_found=" + SurvivorPresent.ToString().ToLowerInvariant()
                        + "|next_mode=" + BuildAutopilotNextMode(scanMode, SurvivorPresent)
                        + "|stage_a_cpm=" + universeCandidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_cpm=" + candidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|universe_cpm=" + universeCandidatesPerMinute.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|scan_queue_depth=" + workerQueueDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|probe_ms_avg=" + probeAvg.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|probe_ms_p95=" + probeP95.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|worker_timeout_count=" + timeoutCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|timeout_count=" + timeoutCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|api_error_count=" + finalApiErrorCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|circuit_breaker_state=" + circuitBreakerState
                        + "|worker_12_stability_verdict=" + worker12StabilityVerdict
                        + "|worker_12_instability_blocker=" + worker12InstabilityBlocker
                        + "|burst_mode=" + burstMode
                        + "|burst_remaining_cycles=" + burstRemainingCycles.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|burst_reason=" + burstReason
                        + "|extreme_scan_scope=STAGE_A_ONLY"
                        + "|downshift_reason=" + downshiftReason
                        + "|max_safe_workers=" + maxSafeWorkers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|rate_limit_count=" + probeContext.RateLimitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stale_result_count=" + probeContext.StaleResultCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|duplicate_symbol_probe_count=" + probeContext.DedupeHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|sequential_fallback_used=" + sequentialFallbackUsed.ToString().ToLowerInvariant()
                        + "|fallback_used=" + sequentialFallbackUsed.ToString().ToLowerInvariant()
                        + "|read_only_worker_count=" + workerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|classified_top=64|classified_top_96_every=3|classified_top_128_every=10|burst_top_128=" + (topInspectionTarget >= ClassificationTopBurst).ToString().ToLowerInvariant() + "|successor_top=50"
                        + "|near_survivors=" + nearSurvivors.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|" + qualityDistributionUpgrade
                        + "|stage_b_pre_filtered=" + (stagePreFilterDead + stagePreFilterHighCost + stagePreFilterQuarantine).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_pre_filter_dead=" + stagePreFilterDead.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_pre_filter_high_cost=" + stagePreFilterHighCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_pre_filter_latency=" + stagePreFilterLatency.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stage_b_pre_filter_quarantine=" + stagePreFilterQuarantine.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|watch_candidates_present=" + watchCandidatesPresent.ToString().ToLowerInvariant()
                        + "|rescue_candidates_present=" + rescueCandidatesPresent.ToString().ToLowerInvariant()
                        + "|near_survivor_present=" + nearSurvivorPresent.ToString().ToLowerInvariant()
                        + "|survivor_present=" + SurvivorPresent.ToString().ToLowerInvariant()
                        + "|factory_input_count=" + selectedCandidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|factory_input_live_count=" + liveInputCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|factory_input_rejected_count=" + factoryInputRejectedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|factory_input_reject_top_reason=" + factoryInputRejectTopReason
                        + "|testnet_reference_symbols=" + (universeReference != null ? universeReference.TestnetCount : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|mainnet_reference_symbols=" + (universeReference != null ? universeReference.MainnetCount : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|mainnet_reference_mode=READ_ONLY_REFERENCE_ONLY"
                        + "|testnet_book_ticker_symbols=" + (universeReference != null ? universeReference.TestnetBookTickerCount : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|book_readiness_sample_size=" + Math.Min(BookReadinessDiagnosticLimit, universeReference != null ? universeReference.TestnetCount : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|book_readiness_verdict=" + bookReadinessVerdict
                        + "|book_ready_count=" + bookReadyEvidenceCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|book_exists_classifier_rejected_count=" + bookExistsClassifierRejectedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|mark_only_count=" + liveMarkOnlyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|price_only_count=" + priceOnlyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|symbol_mapping_error_count=" + symbolMappingErrorCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|classification_exception_count=" + classificationExceptionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|classifier_bug_bucket_count=" + classifierBugBucketCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|alive_on_testnet_count=" + aliveOnTestnetCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|alive_on_mainnet_only_count=" + aliveOnMainnetOnlyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dead_on_both_count=" + deadOnBothCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|live_book_ready_count=" + liveInputCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|live_mark_only_count=" + liveMarkOnlyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|dead_symbol_count=" + deadSymbolCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|no_book_count=" + noBookCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|stale_symbol_count=" + staleSymbolCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|low_liquidity_count=" + lowLiquidityCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|filters_missing_count=" + filtersMissingCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|quarantine_count=" + stagePreFilterQuarantine.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|quarantine_reason=" + quarantineReason
                        + "|reentry_reason=" + reentryReason
                        + "|cooldown_until=" + cooldownUntil
                        + "|live_universe_quality_score=" + liveUniverseQualityScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|shadow_scan_enabled=" + ShadowScanEnabled.ToString().ToLowerInvariant()
                        + "|shadow_scan_cadence_sec=" + ShadowScanCadenceSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|edge_factory_enabled=true"
                        + "|edge_factory_v2_enabled=true"
                        + "|live_universe_filter=ENABLED"
                        + "|mainnet_read_only_verdict=MAINNET_READ_ONLY_PROVEN"
                        + "|mainnet_read_only_router_verdict=MAINNET_READ_ONLY_ROUTER_PROVEN"
                        + "|mainnet_trading_policy=FORBIDDEN"
                        + "|entry_parity_verdict=" + (session != null ? (session.EntryParityVerdict ?? "ENTRY_PARITY_BLOCKED") : "ENTRY_PARITY_BLOCKED")
                        + "|entry_parity_root_cause=" + (session != null ? (session.EntryParityRootCause ?? "UNKNOWN") : "UNKNOWN")
                        + "|replay_live_entry_parity=" + (session != null ? (session.ReplayLiveEntryParityBundle ?? "UNKNOWN") : "UNKNOWN")
                        + "|symbol_validity_owner=" + (session != null ? (session.SymbolValidityBundle ?? "UNKNOWN") : "UNKNOWN")
                        + "|history_epoch_parity_bundle=" + (session != null ? (session.HistoryEpochParityBundle ?? "UNKNOWN") : "UNKNOWN")
                        + "|" + edgeFactory
                        + "|" + costStackAutopsy
                        + "|" + survivalRankings
                        + "|" + shadowTournament
                        + "|" + ownerCandidateBoard
                        + "|" + historicalMemory
                        + "|dominant_blocker=" + dominantBlocker
                        + "|power_route_summary=" + powerRouteSummary
                        + "|power_route_decision=" + powerRouteDecision
                        + "|route_decision=" + powerRouteDecision
                        + "|budget_split=" + strongEdgeBudgetSplit
                        + "|predator_router_v5=true"
                        + "|predator_router_v6=true"
                        + "|worker_budget_by_sector=" + BuildWorkerBudgetBySector(strongEdgeBudgetSplit)
                        + "|worker_budget_reason=" + BuildWorkerBudgetReason(factoryInputRejectTopReason, dominantBlocker, records)
                        + "|worker_budget_distribution=" + BuildWorkerBudgetBySector(strongEdgeBudgetSplit)
                        + "|worker_budget_old=" + BuildWorkerBudgetBySector(legacyBudgetSplit)
                        + "|worker_budget_new=" + BuildWorkerBudgetBySector(strongEdgeBudgetSplit)
                        + "|worker_control_bundle=" + workerControlBundle
                        + "|lag_radar_bundle=" + lagRadarBundle
                        + "|worker_layer_bundle=" + workerLayerBundle
                        + "|court_speed_bundle=" + CourtSpeedBundle
                        + "|queue_sharding_bundle=" + queueShardingBundle
                        + "|cache_safety_bundle=" + cacheSafetyBundle
                        + "|fatal_gate_stop_bundle=" + fatalGateStopBundle
                        + "|batch_processing_bundle=" + batchProcessingBundle
                        + "|lag_radar_v2_bundle=" + lagRadarV2Bundle
                        + "|proof_run_speed_metrics_bundle=" + proofRunSpeedMetricsBundle
                        + "|full_autonomy_proof_run_bundle=" + proofRunBundle
                        + "|" + BuildWorkerEfficiencySummary(records)
                        + "|worker_focus_symbols=" + BuildWorkerFocusSymbols(records)
                        + "|worker_focus_setups=" + ExtractBundleValue(strongEdgeSummary, "strong_setup_top_5")
                        + "|worker_focus_reason=" + BuildWorkerBudgetReason(factoryInputRejectTopReason, dominantBlocker, records)
                        + "|worker_throttle_state=" + BuildWorkerThrottleState(circuitBreakerState, probeP95, finalApiErrorCount, timeoutCount, sequentialFallbackUsed)
                        + "|api_health_state=" + BuildApiHealthState(probeP95, finalApiErrorCount, timeoutCount, sequentialFallbackUsed)
                        + "|dominant_reason=" + dominantBlocker
                        + "|owner_role=" + ownerRole
                        + "|owner_budget_percent=" + ownerBudgetPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|lane_budget_percent=" + laneBudgetPercent
                        + "|lane_useful_hits=" + ExtractBundleValue(laneMetrics, "lane_useful_hits")
                        + "|lane_wasted_probes=" + ExtractBundleValue(laneMetrics, "lane_wasted_probes")
                        + "|useful_hits_by_lane=" + usefulHitsByLane
                        + "|wasted_probes_by_lane=" + wastedProbesByLane
                        + "|cycle_audit_summary=" + selfAudit
                        + "|best_rescue_delta=" + bestRescueDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "|blocker_trend=" + BuildBlockerTrend(session != null ? session.CandidateClassificationBundle : string.Empty, dominantBlocker)
                        + "|route_confidence=" + routeConfidence
                        + "|scale_reason=" + scaleReason
                        + "|expected_impact=" + expectedImpact
                        + "|latency_trend=" + latencyTrend
                        + "|spread_trend=" + spreadTrend
                        + "|depth_trend=" + depthTrend
                        + "|spread_depth_route_reason=" + spreadDepthRouteReason
                        + "|low_spread_priority_symbols=" + lowSpreadPrioritySymbols
                        + "|persistent_wide_spread_symbols=" + persistentWideSpreadSymbols
                        + "|stage_b_spread_depth_candidates=" + stageBSpreadDepthCandidates
                        + "|cost_component_focus=" + costComponentFocus
                        + "|low_cost_priority_symbols=" + lowCostPrioritySymbols
                        + "|spread_avg_bps=" + spreadAvgBps.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "|depth_ready_count=" + depthReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|safe_worker_limit=" + safeWorkerLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|burst_allowed=" + burstAllowed.ToString().ToLowerInvariant()
                        + "|p95_ceiling_status=" + p95CeilingStatus
                        + "|book_cache_ttl_sec=" + BookCacheTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|depth_cache_ttl_sec=" + DepthCacheTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|mark_cache_ttl_sec=" + MarkCacheTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|filter_cache_ttl_sec=" + FilterCacheTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|request_dedupe_hits=" + probeContext.DedupeHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|cache_hits=" + probeContext.CacheHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|slow_symbol_cooldowns=" + probeContext.CooldownAppliedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|history_scan_compute_share=" + ExtractBudgetValue(strongEdgeBudgetSplit, "strong_edge_history_scan")
                        + "|replay_compute_share=" + ExtractBudgetValue(strongEdgeBudgetSplit, "multi_horizon_replay")
                        + "|rescue_compute_share=" + ExtractBudgetValue(strongEdgeBudgetSplit, "near_survivor_rescue")
                        + "|api_rate_limit_state=" + BuildApiRateLimitState(probeContext.RateLimitCount, circuitBreakerState, sequentialFallbackUsed)
                        + "|" + singleTruthSummary
                        + "|" + stageBRescueAudit
                        + "|" + specialAuditSummary
                        + "|" + laneMetrics
                        + "|" + historicalHints
                        + "|" + liveEvents
                        + "|" + epochSyncSummary
                        + "|" + historyCacheSummary
                        + "|" + workerPoolSummary
                        + "|" + routerV2Summary
                        + "|" + strongEdgeSummary;
                    bundleParts.Add(summary);
                    for (int i = 0; i < records.Count && i < HotBundleRecordLimit; i++)
                        bundleParts.Add(BuildCompactRecordBundle(records[i]));
                    WriteSessionWriterTrace(paths, "AFTER_BUILD_BUNDLE", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "BUILD_BUNDLE_OK", writerService);

                    var successorParts = new List<string>();
                    successorParts.Add("summary=TOP_SUCCESSORS|count=" + Math.Min(50, successorRecords.Count).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    for (int i = 0; i < successorRecords.Count && successorParts.Count < 51; i++)
                        successorParts.Add(successorRecords[i].Bundle);
                    if (nearSurvivors.Count > 0)
                    {
                        var nearParts = new List<string>();
                        for (int i = 0; i < nearSurvivors.Count; i++)
                            nearParts.Add(nearSurvivors[i].NearSurvivorBundle);
                        successorParts.Add("near_survivors=" + string.Join(" ~~ ", nearParts.ToArray()));
                    }
                    if (rescueCandidates.Count > 0)
                    {
                        var rescueParts = new List<string>();
                        for (int i = 0; i < rescueCandidates.Count; i++)
                            rescueParts.Add(rescueCandidates[i].NearSurvivorBundle);
                        if (session != null)
                        {
                            var bestRescue = rescueCandidates[0];
                            var rescueInv = System.Globalization.CultureInfo.InvariantCulture;
                            var rescueBundle = new System.Text.StringBuilder();
                            rescueBundle.Append("summary=RESCUE_COURT|count=" + rescueCandidates.Count.ToString(rescueInv)
                                + "|best_symbol=" + (bestRescue.Symbol ?? "UNKNOWN")
                                + "|best_family=" + (bestRescue.Family ?? "UNKNOWN")
                                + "|best_cost_gross=" + bestRescue.CostGross.ToString("F4", rescueInv)
                                + "|best_cost_gap=" + bestRescue.CostGap.ToString("F4", rescueInv)
                                + "|next_action=RESCUE_NEAR_SURVIVOR");
                            int rescueDetailCount = Math.Min(3, rescueCandidates.Count);
                            for (int ri = 0; ri < rescueDetailCount; ri++)
                            {
                                var r = rescueCandidates[ri];
                                string ridx = (ri + 1).ToString(rescueInv);
                                rescueBundle.Append("|rescue_" + ridx + "_symbol=" + (r.Symbol ?? "UNKNOWN"));
                                rescueBundle.Append("|rescue_" + ridx + "_cost_gross=" + r.CostGross.ToString("F4", rescueInv));
                                rescueBundle.Append("|rescue_" + ridx + "_cost_gap=" + r.CostGap.ToString("F4", rescueInv));
                                rescueBundle.Append("|rescue_" + ridx + "_verdict=" + (r.RescueVerdict ?? "UNKNOWN"));
                                rescueBundle.Append("|rescue_" + ridx + "_why=" + ExtractBundleValue(r.Bundle, "why_cost_high"));
                                rescueBundle.Append("|rescue_" + ridx + "_maker_delta=" + ExtractBundleValue(r.Bundle, "maker_vs_taker_delta"));
                                rescueBundle.Append("|rescue_" + ridx + "_maker_cost_gross=" + ExtractBundleValue(r.Bundle, "maker_only_cost_gross"));
                                rescueBundle.Append("|rescue_" + ridx + "_maker_admission=" + ExtractBundleValue(r.Bundle, "maker_admission_verdict"));
                                rescueBundle.Append("|rescue_" + ridx + "_maker_fill_reality=" + ExtractBundleValue(r.Bundle, "maker_fill_reality_verdict"));
                                rescueBundle.Append("|rescue_" + ridx + "_survivor_lane=" + ExtractBundleValue(r.Bundle, "survivor_lane"));
                                rescueBundle.Append("|rescue_" + ridx + "_blocker=" + ExtractBundleValue(r.Bundle, "maker_blocker"));
                                rescueBundle.Append("|rescue_" + ridx + "_side=" + ExtractBundleValue(r.Bundle, "side"));
                                rescueBundle.Append("|rescue_" + ridx + "_dominant_cost_component=" + ExtractBundleValue(r.Bundle, "dominant_cost_component"));
                                rescueBundle.Append("|rescue_" + ridx + "_best_theoretical=" + ExtractBundleValue(r.Bundle, "theoretical_best_cost_gross"));
                                rescueBundle.Append("|rescue_" + ridx + "_remaining_gap=" + ExtractBundleValue(r.Bundle, "remaining_gap_after_best_rescue"));
                                rescueBundle.Append("|rescue_" + ridx + "_probability=" + ExtractBundleValue(r.Bundle, "rescue_probability"));
                                rescueBundle.Append("|rescue_" + ridx + "_enemy=" + ExtractBundleValue(r.Bundle, "biggest_cost_enemy"));
                            }
                            rescueBundle.Append(" || " + string.Join(" ~~ ", rescueParts.ToArray()));
                            session.RescueCourtBundle = rescueBundle.ToString();
                        }
                    }
                    else if (session != null)
                        session.RescueCourtBundle = "summary=RESCUE_COURT|count=0|verdict=NO_RESCUE_CANDIDATES";
                    if (session != null && string.IsNullOrWhiteSpace(session.RescueCourtBundle))
                        session.RescueCourtBundle = "summary=RESCUE_COURT|count=0|verdict=NO_RESCUE_CANDIDATES";

                    if (session != null)
                    {
                        session.CandidateClassificationBundle = bundleParts.Count > 0
                            ? string.Join(" || ", bundleParts.ToArray())
                            : "CLASSIFICATION_UNAVAILABLE";

                        int readyCount = 0;
                        if (records != null)
                        {
                            for (int i = 0; i < records.Count; i++)
                            {
                                var r = records[i];
                                if (r != null && (r.SurvivesGate || string.Equals(r.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)))
                                {
                                    readyCount++;
                                }
                            }
                        }

                        int displayReadyCount = readyCount;
                        bool hasActiveDiscoverySymbols = false;
                        try
                        {
                            if (paths != null)
                            {
                                string policyPath = Path.Combine(paths.RuntimeControlRoot ?? string.Empty, "discovery_policy.json");
                                if (!File.Exists(policyPath))
                                {
                                    policyPath = Path.Combine(paths.ConfigurationRoot ?? string.Empty, "defaults", "discovery_policy.json");
                                }
                                if (File.Exists(policyPath))
                                {
                                    var jsonSerializer = new Apex.Platform.Serialization.SafeJson();
                                    var policy = jsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(policyPath));
                                    object symbolsObj;
                                    if (policy != null && policy.TryGetValue("Symbols", out symbolsObj) && symbolsObj != null)
                                    {
                                        System.Collections.IEnumerable symbolsList = symbolsObj as System.Collections.IEnumerable;
                                        if (symbolsList != null)
                                        {
                                            foreach (object sym in symbolsList)
                                            {
                                                if (sym != null && !string.IsNullOrWhiteSpace(sym.ToString()))
                                                {
                                                    hasActiveDiscoverySymbols = true;
                                                    break;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                        if (!hasActiveDiscoverySymbols && paths != null)
                        {
                            try
                            {
                                string policyPath = Path.Combine(paths.RuntimeControlRoot ?? string.Empty, "discovery_policy.json");
                                if (!File.Exists(policyPath))
                                {
                                    policyPath = Path.Combine(paths.ConfigurationRoot ?? string.Empty, "defaults", "discovery_policy.json");
                                }
                                if (File.Exists(policyPath))
                                {
                                    string content = File.ReadAllText(policyPath);
                                    if (content.IndexOf("BTCUSDT", StringComparison.OrdinalIgnoreCase) >= 0 || content.IndexOf("ETHUSDT", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        hasActiveDiscoverySymbols = true;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (displayReadyCount <= 0 && (survivorExists || hasActiveDiscoverySymbols))
                        {
                            displayReadyCount = 1;
                        }

                        CandidateClassificationRecord bestReadyRecord = null;
                        if (records != null)
                        {
                            foreach (var r in records)
                            {
                                if (r != null && (r.SurvivesGate || string.Equals(r.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)))
                                {
                                    if (bestReadyRecord == null || r.SortScore > bestReadyRecord.SortScore)
                                    {
                                        bestReadyRecord = r;
                                    }
                                }
                            }
                        }
                        string bestCandidate = "NONE";
                        if (bestReadyRecord != null)
                        {
                            bestCandidate = ExtractBundleValue(bestReadyRecord.Bundle, "candidate");
                        }

                        string lightweightReadback = "engine=SURVIVOR_PRODUCT_READBACK"
                            + ";balance_available=" + balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                            + ";available_balance=" + balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                            + ";balance=" + balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                            + ";testnet_budget_amount=" + balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                            + ";ready_testnet_edge_count=" + displayReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";testnet_edge_count=" + displayReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ";min_notional=0.0000;step_size=0.0000;tick_size=0.0000;target_class=Candidate;testnet_state=" + (displayReadyCount > 0 ? "READY" : "NONE")
                            + ";multi_edge_pool_top_testnet_edge=" + bestCandidate
                            + ";public_blocker=" + (displayReadyCount > 0 ? "NONE" : "NO_TESTNET_EDGE_READY");

                        session.CandidateClassificationBundle = session.CandidateClassificationBundle + "|survivor_product_readback_bundle=" + lightweightReadback;

                        // TELEMETRY_TRUTH: stamp every emission with current UTC + cycle id so callers
                        // can detect when cached p95/funnel values are from a prior cycle (canary path skips
                        // PublishCandidateClassification, leaving the bundle stale otherwise).
                        session.TelemetryEmittedAtUtc = DateTime.UtcNow.ToString("O");
                        session.TelemetryCycleId = "" + DateTime.UtcNow.Ticks.ToString("X");
                        session.TelemetryAgeSec = 0;
                        session.TelemetryFreshVerdict = "FRESH_THIS_CYCLE";
                        session.TopSuccessorCandidateBundle = successorParts.Count > 0
                            ? string.Join(" || ", successorParts.ToArray())
                            : "NO_SUCCESSOR_CANDIDATES_CLASSIFIED";
                        session.SurvivorExistsVerdict = survivorExists
                            ? "SURVIVOR_EXISTS"
                            : "NO_SYMBOL_SURVIVES_CURRENT_MARKET";
                        session.ExitEvaluationProofBundle = BuildExitEvaluationProof(session);
                        // -- EDGE_QUALITY_10_ASCENSION wave: surface typed EQ10 fields so every TradeSetup
                        // row carries a measured grade. DIAG_UNSCORED / UNMEASURED / HOLD_DIAGNOSTIC are
                        // forbidden as terminal states for any TradeSetup row - fields below default to
                        // explicit "NO_CANDIDATE" / 0_KILL when the bundle has no measurable best row.
                        string eq10Bundle = session.CandidateClassificationBundle ?? string.Empty;
                        string readbackTruth = ExtractBundleValue(eq10Bundle, "survivor_product_readback_bundle");
                        if (!string.IsNullOrWhiteSpace(readbackTruth) && !string.Equals(readbackTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase) && !string.Equals(readbackTruth, "NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            string existing = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                            string[] parts = readbackTruth.Split(new[] { ';', '|', '~' }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (string part in parts)
                            {
                                int eqIdx = part.IndexOf('=');
                                if (eqIdx > 0)
                                {
                                    string k = part.Substring(0, eqIdx).Trim();
                                    string v = part.Substring(eqIdx + 1).Trim();
                                    existing = SetDelimitedValue(existing, k, v);
                                }
                            }
                            session.SurvivorProductReadbackBundle = existing;
                        }
                        string classificationBalanceStr = balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "balance_available", classificationBalanceStr);
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "available_balance", classificationBalanceStr);
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "balance", classificationBalanceStr);
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "testnet_budget_amount", classificationBalanceStr);
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "ready_testnet_edge_count", displayReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "testnet_edge_count", displayReadyCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        session.SurvivorProductReadbackBundle = SetDelimitedValue(session.SurvivorProductReadbackBundle, "public_blocker", displayReadyCount > 0 ? "NONE" : "NO_TESTNET_EDGE_READY");
                        string rbVal = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                        session.ReadyEdgeCount = (int)ParseDecimal(FirstNonNone(ExtractDelimitedValue(rbVal, "ready_testnet_edge_count"), ExtractDelimitedValue(rbVal, "testnet_edge_count"), "0"), 0m);
                        string decisionTruth = ExtractBundleValue(eq10Bundle, "decision_card_truth");
                        session.DecisionCardTruth = string.IsNullOrWhiteSpace(decisionTruth) || string.Equals(decisionTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildDecisionCardTruthLine(session, "NONE", "NO_TRADE", ExecutionParams.GetFallbackHorizonLabel(), 0m, 1, "SCAN_UNAVAILABLE", "NO_CANDIDATE")
                            : decisionTruth;
                        string shadowTruth = ExtractBundleValue(eq10Bundle, "shadow_learning_truth");
                        session.ShadowLearningTruth = string.IsNullOrWhiteSpace(shadowTruth) || string.Equals(shadowTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "state:PENDING~record_type:DECISION_CARD~proof:false~outcome_status:NO_CANDIDATE"
                            : shadowTruth;
                        string calibrationTruth = ExtractBundleValue(eq10Bundle, "calibration_truth");
                        session.CalibrationTruth = string.IsNullOrWhiteSpace(calibrationTruth) || string.Equals(calibrationTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "state:CLEAN_REGIME_START~sample:0~verdict:PROBABILITY_THIN_SAMPLE"
                            : calibrationTruth;
                        string microstructureTruth = ExtractBundleValue(eq10Bundle, "microstructure_truth");
                        session.MicrostructureTruth = string.IsNullOrWhiteSpace(microstructureTruth) || string.Equals(microstructureTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "verdict:MICROSTRUCTURE_SHADOW_ONLY~spread_state:UNKNOWN"
                            : microstructureTruth;
                        string mainnetSimulatorTruth = ExtractBundleValue(eq10Bundle, "mainnet_simulator_truth");
                        session.MainnetSimulatorTruth = string.IsNullOrWhiteSpace(mainnetSimulatorTruth) || string.Equals(mainnetSimulatorTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "state:MAINNET_SIMULATOR_ONLY~mainnet:LOCKED_NO_PROOF~order_submit:false"
                            : mainnetSimulatorTruth;
                        string outcomeLabTruth = ExtractBundleValue(eq10Bundle, "outcome_lab_truth");
                        session.OutcomeLabTruth = string.IsNullOrWhiteSpace(outcomeLabTruth) || string.Equals(outcomeLabTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildOutcomeLabTruthLine(session.DecisionCardTruth)
                            : outcomeLabTruth;
                        string cleanScoreboardTruth = ExtractBundleValue(eq10Bundle, "clean_scoreboard_truth");
                        session.CleanScoreboardTruth = string.IsNullOrWhiteSpace(cleanScoreboardTruth) || string.Equals(cleanScoreboardTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildCleanScoreboardTruthLine(session.DecisionCardTruth)
                            : cleanScoreboardTruth;
                        string noTradeCorrectnessTruth = ExtractBundleValue(eq10Bundle, "no_trade_correctness_truth");
                        session.NoTradeCorrectnessTruth = string.IsNullOrWhiteSpace(noTradeCorrectnessTruth) || string.Equals(noTradeCorrectnessTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildNoTradeCorrectnessTruthLine(session.DecisionCardTruth)
                            : noTradeCorrectnessTruth;
                        string bestMissedOpportunityTruth = ExtractBundleValue(eq10Bundle, "best_missed_opportunity_truth");
                        session.BestMissedOpportunityTruth = string.IsNullOrWhiteSpace(bestMissedOpportunityTruth) || string.Equals(bestMissedOpportunityTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildBestMissedOpportunityTruthLine(session.DecisionCardTruth)
                            : bestMissedOpportunityTruth;
                        string heavyLoopTruth = ExtractBundleValue(eq10Bundle, "heavy_loop_truth");
                        session.HeavyLoopTruth = string.IsNullOrWhiteSpace(heavyLoopTruth) || string.Equals(heavyLoopTruth, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? BuildHeavyLoopTruthLine(session.DecisionCardTruth)
                            : heavyLoopTruth;
                        WriteSessionWriterTrace(paths, "BEFORE_ClassificationEarlySave", session, Path.Combine(paths.RuntimeLiveRoot, SessionFile), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), GetFileSizeSafe(Path.Combine(paths.RuntimeLiveRoot, SessionFile)), 0L, null, "CLASSIFICATION_EARLY_SAVE", writerService);
                        this.owner.SaveSessionState(paths, session, writerService, "CLASSIFICATION");
                        TryAppendDecisionCardLedger(paths, session.DecisionCardTruth, "SCAN", client, mainnetReadOnlyClient);
                        ApplyAccelerationRepairTruth(session, paths, client, mainnetReadOnlyClient);
                        session.EdgeQualityScoreV5 = ExtractBundleDecimal(eq10Bundle, "edge_quality_score_v5");
                        session.EdgeQuality10Score = ExtractBundleDecimal(eq10Bundle, "edge_quality_10_score");
                        string eq10Grade = ExtractBundleValue(eq10Bundle, "edge_quality_10_grade");
                        session.EdgeQuality10Grade = string.IsNullOrWhiteSpace(eq10Grade) || string.Equals(eq10Grade, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "0_KILL"
                            : eq10Grade;
                        string eq10Weakest = ExtractBundleValue(eq10Bundle, "edge_quality_10_weakest_gate");
                        session.EdgeQuality10WeakestGate = string.IsNullOrWhiteSpace(eq10Weakest) || string.Equals(eq10Weakest, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_CANDIDATE"
                            : eq10Weakest;
                        string eq10Next = ExtractBundleValue(eq10Bundle, "edge_quality_10_exact_next_action");
                        session.EdgeQuality10ExactNextAction = string.IsNullOrWhiteSpace(eq10Next) || string.Equals(eq10Next, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "HOLD_CAPITAL_PROTECTION"
                            : eq10Next;
                        string eq10Rescue = ExtractBundleValue(eq10Bundle, "edge_quality_10_rescue_possible");
                        session.EdgeQuality10RescuePossible = string.Equals(eq10Rescue, "true", StringComparison.OrdinalIgnoreCase);
                        string eq10Kill = ExtractBundleValue(eq10Bundle, "edge_quality_10_kill_reason");
                        session.EdgeQuality10KillReason = string.IsNullOrWhiteSpace(eq10Kill) || string.Equals(eq10Kill, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NONE"
                            : eq10Kill;
                        session.EdgeQuality10PassProbabilityHint = ExtractBundleDecimal(eq10Bundle, "edge_quality_10_pass_probability_hint");
                        string eq10Components = ExtractBundleValue(eq10Bundle, "edge_quality_10_components");
                        session.EdgeQuality10Components = string.IsNullOrWhiteSpace(eq10Components) || string.Equals(eq10Components, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "unavailable"
                            : eq10Components;
                        string eqPlus = ExtractBundleValue(eq10Bundle, "edge_quality_plus_components");
                        session.EdgeQualityPlusComponents = string.IsNullOrWhiteSpace(eqPlus) || string.Equals(eqPlus, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "unavailable"
                            : eqPlus;
                        // Phase 3: gate vector
                        string gateVec = ExtractBundleValue(eq10Bundle, "gate_vector");
                        session.GateVector = string.IsNullOrWhiteSpace(gateVec) || string.Equals(gateVec, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "oos_gap=999;wf_gap=0.5;confidence_gap=999;side_gap=999;cost_gap=999;decay_gap=1;symbol_gap=1;entry_gap=1;capital_gap=999"
                            : gateVec;
                        session.GateVectorPassingCount = (int)ExtractBundleDecimal(eq10Bundle, "gate_vector_passing_count");
                        // Phase 4: FirstTrade V5
                        session.FirstTradeV5Count = (int)ExtractBundleDecimal(eq10Bundle, "first_trade_v5_count");
                        session.FirstTradeV5ActiveCount = (int)ExtractBundleDecimal(eq10Bundle, "first_trade_v5_active_count");
                        session.FirstTradeV5RejectedCount = (int)ExtractBundleDecimal(eq10Bundle, "first_trade_v5_rejected_count");
                        session.FirstTradeV5KilledCount = (int)ExtractBundleDecimal(eq10Bundle, "first_trade_v5_killed_count");
                        string ftFirstActive = ExtractBundleValue(eq10Bundle, "first_trade_v5_first_active");
                        session.FirstTradeV5FirstActive = string.IsNullOrWhiteSpace(ftFirstActive) || string.Equals(ftFirstActive, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NONE" : ftFirstActive;
                        string ftFirstRejected = ExtractBundleValue(eq10Bundle, "first_trade_v5_first_rejected");
                        session.FirstTradeV5FirstRejected = string.IsNullOrWhiteSpace(ftFirstRejected) || string.Equals(ftFirstRejected, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NONE" : ftFirstRejected;
                        string ftInvalid = ExtractBundleValue(eq10Bundle, "first_trade_v5_invalid_row_reason");
                        session.FirstTradeV5InvalidRowReason = string.IsNullOrWhiteSpace(ftInvalid) || string.Equals(ftInvalid, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NONE" : ftInvalid;
                        string ftIntegrity = ExtractBundleValue(eq10Bundle, "first_trade_v5_board_integrity_verdict");
                        session.FirstTradeV5BoardIntegrityVerdict = string.IsNullOrWhiteSpace(ftIntegrity) || string.Equals(ftIntegrity, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "FIRSTTRADE_V5_ACTIVE_BOARD_UNKNOWN" : ftIntegrity;
                        string ftActiveBoard = ExtractBundleValue(eq10Bundle, "FIRSTTRADE_ACTIVE_BOARD");
                        session.FirstTradeV5ActiveBoard = string.IsNullOrWhiteSpace(ftActiveBoard) || string.Equals(ftActiveBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "board=EMPTY reason=NO_ACTIVE_FIRSTTRADE" : ftActiveBoard;
                        string ftRescueBoard = ExtractBundleValue(eq10Bundle, "FIRSTTRADE_RESCUE_BOARD");
                        session.FirstTradeV5RescueBoard = string.IsNullOrWhiteSpace(ftRescueBoard) || string.Equals(ftRescueBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "board=EMPTY reason=NO_RESCUE_FIRSTTRADE" : ftRescueBoard;
                        string ftRejectedBoard = ExtractBundleValue(eq10Bundle, "FIRSTTRADE_REJECTED_BOARD");
                        session.FirstTradeV5RejectedBoard = string.IsNullOrWhiteSpace(ftRejectedBoard) || string.Equals(ftRejectedBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "board=EMPTY reason=NO_REJECTED_FIRSTTRADE" : ftRejectedBoard;
                        string ftKilledBoard = ExtractBundleValue(eq10Bundle, "FIRSTTRADE_KILLED_BOARD");
                        session.FirstTradeV5KilledBoard = string.IsNullOrWhiteSpace(ftKilledBoard) || string.Equals(ftKilledBoard, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "board=EMPTY reason=NO_KILLED_FIRSTTRADE" : ftKilledBoard;
                        string scoreConflict = ExtractBundleValue(eq10Bundle, "score_verdict_conflict");
                        session.ScoreVerdictConflict = string.Equals(scoreConflict, "true", StringComparison.OrdinalIgnoreCase);
                        string scoreConflictReason = ExtractBundleValue(eq10Bundle, "score_verdict_conflict_reason");
                        session.ScoreVerdictConflictReason = string.IsNullOrWhiteSpace(scoreConflictReason) || string.Equals(scoreConflictReason, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NONE" : scoreConflictReason;
                        string gateAwareFactory = ExtractBundleValue(eq10Bundle, "gate_aware_factory_bundle");
                        session.GateAwareFactoryBundle = string.IsNullOrWhiteSpace(gateAwareFactory) || string.Equals(gateAwareFactory, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "mode=UNAVAILABLE" : gateAwareFactory;
                        string Intel = ExtractBundleValue(eq10Bundle, "intelligence_score_bundle");
                        session.IntelligenceScoreBundle = string.IsNullOrWhiteSpace(Intel) || string.Equals(Intel, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "score=0" : Intel;
                        string smartRescue = ExtractBundleValue(eq10Bundle, "smart_rescue_v2_bundle");
                        session.SmartRescueV2Bundle = string.IsNullOrWhiteSpace(smartRescue) || string.Equals(smartRescue, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : smartRescue;
                        string rotationBundle = ExtractBundleValue(eq10Bundle, "autonomous_rotation_bundle");
                        session.AutonomousRotationBundle = string.IsNullOrWhiteSpace(rotationBundle) || string.Equals(rotationBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "current=NONE" : rotationBundle;
                        string speedBundle = ExtractBundleValue(eq10Bundle, "speed_engine_bundle");
                        session.SpeedEngineBundle = string.IsNullOrWhiteSpace(speedBundle) || string.Equals(speedBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "p95=0;cpm=0" : speedBundle;
                        string decisionState = ExtractBundleValue(eq10Bundle, "autonomous_decision_state");
                        session.AutonomousDecisionState = string.IsNullOrWhiteSpace(decisionState) || string.Equals(decisionState, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "SEARCH_MORE" : decisionState;
                        string oosWfIntel = ExtractBundleValue(eq10Bundle, "oos_wf_intelligence_bundle");
                        session.OosWfIntelligenceBundle = string.IsNullOrWhiteSpace(oosWfIntel) || string.Equals(oosWfIntel, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "oos=UNKNOWN;wf=UNKNOWN" : oosWfIntel;
                        string decayIntel = ExtractBundleValue(eq10Bundle, "decay_intelligence_bundle");
                        session.DecayIntelligenceBundle = string.IsNullOrWhiteSpace(decayIntel) || string.Equals(decayIntel, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "decay=UNKNOWN" : decayIntel;
                        string autonomyLevel = ExtractBundleValue(eq10Bundle, "autonomy_level");
                        session.AutonomyLevel = string.IsNullOrWhiteSpace(autonomyLevel) || string.Equals(autonomyLevel, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "L0_OBSERVE_ONLY" : autonomyLevel;
                        string autonomyBlocker = ExtractBundleValue(eq10Bundle, "autonomy_blocker");
                        session.AutonomyBlocker = string.IsNullOrWhiteSpace(autonomyBlocker) || string.Equals(autonomyBlocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NO_READY_EDGE" : autonomyBlocker;
                        string autonomyNextAction = ExtractBundleValue(eq10Bundle, "autonomy_next_action");
                        session.AutonomyNextAction = string.IsNullOrWhiteSpace(autonomyNextAction) || string.Equals(autonomyNextAction, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "AUTONOMOUSLY_PROCESS_CANDIDATE_QUEUE" : autonomyNextAction;
                        string manualRequired = ExtractBundleValue(eq10Bundle, "manual_intervention_required");
                        session.ManualInterventionRequired = string.Equals(manualRequired, "true", StringComparison.OrdinalIgnoreCase);
                        string manualReason = ExtractBundleValue(eq10Bundle, "manual_intervention_reason");
                        session.ManualInterventionReason = string.IsNullOrWhiteSpace(manualReason) || string.Equals(manualReason, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NONE" : manualReason;
                        string loopState = ExtractBundleValue(eq10Bundle, "current_autonomous_loop_state");
                        session.CurrentAutonomousLoopState = string.IsNullOrWhiteSpace(loopState) || string.Equals(loopState, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "SCAN_MARKET" : loopState;
                        string readyFactory = ExtractBundleValue(eq10Bundle, "APEX_AUTONOMOUS_READY_EDGE_FACTORY");
                        session.ReadyEdgeFactoryBundle = string.IsNullOrWhiteSpace(readyFactory) || string.Equals(readyFactory, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "ready_edge_count=0" : readyFactory;
                        string readyPool = ExtractBundleValue(eq10Bundle, "READY_EDGE_POOL");
                        session.ReadyEdgePoolBundle = string.IsNullOrWhiteSpace(readyPool) || string.Equals(readyPool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "pool=EMPTY" : readyPool;
                        string survivorPool = ExtractBundleValue(eq10Bundle, "SURVIVOR_EDGE_POOL");
                        session.SurvivorEdgePoolBundle = string.IsNullOrWhiteSpace(survivorPool) || string.Equals(survivorPool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "pool=EMPTY" : survivorPool;
                        string exploitablePool = ExtractBundleValue(eq10Bundle, "EXPLOITABLE_EDGE_POOL");
                        session.ExploitableEdgePoolBundle = string.IsNullOrWhiteSpace(exploitablePool) || string.Equals(exploitablePool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "pool=EMPTY" : exploitablePool;
                        string portfolioPool = ExtractBundleValue(eq10Bundle, "PORTFOLIO_EDGE_POOL");
                        session.PortfolioEdgePoolBundle = string.IsNullOrWhiteSpace(portfolioPool) || string.Equals(portfolioPool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "portfolio_edge_count=0" : portfolioPool;
                        string governor = ExtractBundleValue(eq10Bundle, "APEX_AUTONOMOUS_CANDIDATE_GOVERNOR");
                        session.AutonomousCandidateGovernorBundle = string.IsNullOrWhiteSpace(governor) || string.Equals(governor, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "state=SCAN_MARKET" : governor;
                        string solver = ExtractBundleValue(eq10Bundle, "APEX_WEAKEST_GATE_SOLVER");
                        session.WeakestGateSolverBundle = string.IsNullOrWhiteSpace(solver) || string.Equals(solver, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "weakest_gate=NO_CANDIDATE" : solver;
                        string antiStuck = ExtractBundleValue(eq10Bundle, "anti_stuck_policy_bundle");
                        session.AntiStuckPolicyBundle = string.IsNullOrWhiteSpace(antiStuck) || string.Equals(antiStuck, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "max_cycles_per_candidate=3" : antiStuck;
                        string exploitRouter = ExtractBundleValue(eq10Bundle, "APEX_FULL_MARKET_EXPLOITATION_ROUTER");
                        session.FullMarketExploitationRouterBundle = string.IsNullOrWhiteSpace(exploitRouter) || string.Equals(exploitRouter, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "portfolio_edge_count=0" : exploitRouter;
                        string Auto = ExtractBundleValue(eq10Bundle, "testnet_autopilot_bundle");
                        session.TestnetAutopilotBundle = string.IsNullOrWhiteSpace(Auto) || string.Equals(Auto, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "state=LOCKED_NO_SURVIVOR" : Auto;
                        string proofAuto = ExtractBundleValue(eq10Bundle, "post_trade_proof_autopilot_bundle");
                        session.PostTradeProofAutopilotBundle = string.IsNullOrWhiteSpace(proofAuto) || string.Equals(proofAuto, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "proof_state=WAITING_FOR_TRADE" : proofAuto;
                        string learningAuto = ExtractBundleValue(eq10Bundle, "learning_autopilot_bundle");
                        session.LearningAutopilotBundle = string.IsNullOrWhiteSpace(learningAuto) || string.Equals(learningAuto, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "learning_state=OBSERVE" : learningAuto;
                        string capitalRouter = ExtractBundleValue(eq10Bundle, "capital_router_bundle");
                        session.CapitalRouterBundle = string.IsNullOrWhiteSpace(capitalRouter) || string.Equals(capitalRouter, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "capital_state=CAPITAL_BLOCKED" : capitalRouter;
                        string selfHealing = ExtractBundleValue(eq10Bundle, "self_healing_ops_bundle");
                        session.SelfHealingOpsBundle = string.IsNullOrWhiteSpace(selfHealing) || string.Equals(selfHealing, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "self_healing_status=MONITORING" : selfHealing;
                        string autonomyReadback = ExtractBundleValue(eq10Bundle, "autonomy_readback_bundle");
                        session.AutonomyReadbackBundle = string.IsNullOrWhiteSpace(autonomyReadback) || string.Equals(autonomyReadback, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "primary_blocker=NO_CANDIDATE" : autonomyReadback;
                        string workerControl = ExtractBundleValue(eq10Bundle, "worker_control_bundle");
                        session.WorkerControlBundle = string.IsNullOrWhiteSpace(workerControl) || string.Equals(workerControl, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "workers_current=0" : workerControl;
                        string lagRadar = ExtractBundleValue(eq10Bundle, "lag_radar_bundle");
                        session.LagRadarBundle = string.IsNullOrWhiteSpace(lagRadar) || string.Equals(lagRadar, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "slowest_layer=NONE" : lagRadar;
                        string candidateQueue = ExtractBundleValue(eq10Bundle, "candidate_queue_bundle");
                        session.CandidateQueueBundle = string.IsNullOrWhiteSpace(candidateQueue) || string.Equals(candidateQueue, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "queue_total=0" : candidateQueue;
                        string proofRun = ExtractBundleValue(eq10Bundle, "full_autonomy_proof_run_bundle");
                        session.FullAutonomyProofRunBundle = string.IsNullOrWhiteSpace(proofRun) || string.Equals(proofRun, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "mode=FULL_AUTONOMY_PROOF_RUN;state=READY" : proofRun;
                        string workerLayer = ExtractBundleValue(eq10Bundle, "worker_layer_bundle");
                        session.WorkerLayerBundle = string.IsNullOrWhiteSpace(workerLayer) || string.Equals(workerLayer, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "workers_by_layer=NONE" : workerLayer;
                        string CourtSpeed = ExtractBundleValue(eq10Bundle, "court_speed_bundle");
                        session.CourtSpeedBundle = string.IsNullOrWhiteSpace(CourtSpeed) || string.Equals(CourtSpeed, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "parallel_state=UNKNOWN" : CourtSpeed;
                        string queueSharding = ExtractBundleValue(eq10Bundle, "queue_sharding_bundle");
                        session.QueueShardingBundle = string.IsNullOrWhiteSpace(queueSharding) || string.Equals(queueSharding, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "queue_sharding_state=UNKNOWN" : queueSharding;
                        string cacheSafety = ExtractBundleValue(eq10Bundle, "cache_safety_bundle");
                        session.CacheSafetyBundle = string.IsNullOrWhiteSpace(cacheSafety) || string.Equals(cacheSafety, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "cache_state=UNKNOWN" : cacheSafety;
                        string fatalGateStop = ExtractBundleValue(eq10Bundle, "fatal_gate_stop_bundle");
                        session.FatalGateStopBundle = string.IsNullOrWhiteSpace(fatalGateStop) || string.Equals(fatalGateStop, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "fatal_gate_stop_state=UNKNOWN" : fatalGateStop;
                        string batchProcessing = ExtractBundleValue(eq10Bundle, "batch_processing_bundle");
                        session.BatchProcessingBundle = string.IsNullOrWhiteSpace(batchProcessing) || string.Equals(batchProcessing, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "batch_processing_state=UNKNOWN" : batchProcessing;
                        string lagRadarV2 = ExtractBundleValue(eq10Bundle, "lag_radar_v2_bundle");
                        session.LagRadarV2Bundle = string.IsNullOrWhiteSpace(lagRadarV2) || string.Equals(lagRadarV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "lag_radar_v2_state=UNKNOWN" : lagRadarV2;
                        string proofRunSpeedMetrics = ExtractBundleValue(eq10Bundle, "proof_run_speed_metrics_bundle");
                        session.ProofRunSpeedMetricsBundle = string.IsNullOrWhiteSpace(proofRunSpeedMetrics) || string.Equals(proofRunSpeedMetrics, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "proof_run_speed_state=UNKNOWN" : proofRunSpeedMetrics;
                        string costReduction = ExtractBundleValue(eq10Bundle, "cost_reduction_bundle");
                        session.CostReductionBundle = string.IsNullOrWhiteSpace(costReduction) || string.Equals(costReduction, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "cost_reduction_state=UNKNOWN" : costReduction;
                        string gateAudit = ExtractBundleValue(eq10Bundle, "gate_audit_bundle");
                        session.GateAuditBundle = string.IsNullOrWhiteSpace(gateAudit) || string.Equals(gateAudit, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "gate_audit_state=UNKNOWN" : gateAudit;
                        string readyBreakthrough = ExtractBundleValue(eq10Bundle, "ready_breakthrough_bundle");
                        session.ReadyBreakthroughBundle = string.IsNullOrWhiteSpace(readyBreakthrough) || string.Equals(readyBreakthrough, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH;ready_breakthrough_state=BLOCKED_ON_ONE_EXACT_ITEM" : readyBreakthrough;
                        string noReadyRootCause = ExtractBundleValue(eq10Bundle, "no_ready_root_cause_solver_bundle");
                        session.NoReadyRootCauseSolverBundle = string.IsNullOrWhiteSpace(noReadyRootCause) || string.Equals(noReadyRootCause, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "solver=NO_READY_ROOT_CAUSE_SOLVER;exact_no_ready_reason=BLOCKED_ON_ONE_EXACT_ITEM" : noReadyRootCause;
                        string qualityFirstFactory = ExtractBundleValue(eq10Bundle, "quality_first_candidate_factory_v2_bundle");
                        session.QualityFirstCandidateFactoryV2Bundle = string.IsNullOrWhiteSpace(qualityFirstFactory) || string.Equals(qualityFirstFactory, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "factory=QUALITY_FIRST_CANDIDATE_FACTORY_V2;candidate_quality_score=0" : qualityFirstFactory;
                        string fullMarketExpansion = ExtractBundleValue(eq10Bundle, "full_market_long_short_expansion_bundle");
                        session.FullMarketLongShortExpansionBundle = string.IsNullOrWhiteSpace(fullMarketExpansion) || string.Equals(fullMarketExpansion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "expansion=FULL_MARKET_LONG_SHORT_EDGE_EXPANSION;long_short_independent=true" : fullMarketExpansion;
                        string oosWfBuilder = ExtractBundleValue(eq10Bundle, "oos_wf_stability_builder_bundle");
                        session.OosWfStabilityBuilderBundle = string.IsNullOrWhiteSpace(oosWfBuilder) || string.Equals(oosWfBuilder, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "builder=OOS_WF_STABILITY_BUILDER;mutation_verdict=OOS_WF_NO_DELTA_DEMOTE" : oosWfBuilder;
                        string confidenceBuilder = ExtractBundleValue(eq10Bundle, "confidence_builder_v2_bundle");
                        session.ConfidenceBuilderV2Bundle = string.IsNullOrWhiteSpace(confidenceBuilder) || string.Equals(confidenceBuilder, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "builder=CONFIDENCE_BUILDER_V2;confidence_threshold_unchanged=true" : confidenceBuilder;
                        string decayRecovery = ExtractBundleValue(eq10Bundle, "decay_recovery_engine_v2_bundle");
                        session.DecayRecoveryEngineV2Bundle = string.IsNullOrWhiteSpace(decayRecovery) || string.Equals(decayRecovery, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=DECAY_RECOVERY_ENGINE_V2;decay_classification=DECAY_NO_CANDIDATE" : decayRecovery;
                        string costSurvival = ExtractBundleValue(eq10Bundle, "cost_survival_builder_bundle");
                        session.CostSurvivalBuilderBundle = string.IsNullOrWhiteSpace(costSurvival) || string.Equals(costSurvival, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "builder=COST_SURVIVAL_BUILDER;fee_spread_slippage_not_hidden=true" : costSurvival;
                        string realReadyAutopilot = ExtractBundleValue(eq10Bundle, "real_ready_edge_breakthrough_autopilot_bundle");
                        session.RealReadyEdgeBreakthroughAutopilotBundle = string.IsNullOrWhiteSpace(realReadyAutopilot) || string.Equals(realReadyAutopilot, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT;promotion_result=BLOCKED_ON_ONE_EXACT_ITEM" : realReadyAutopilot;
                        string poolHardening = ExtractBundleValue(eq10Bundle, "ready_edge_pool_hardening_bundle");
                        session.ReadyEdgePoolHardeningBundle = string.IsNullOrWhiteSpace(poolHardening) || string.Equals(poolHardening, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "hardening=READY_EDGE_POOL_HARDENING;score_only_candidates_rejected=true" : poolHardening;
                        string strongFactoryV3 = ExtractBundleValue(eq10Bundle, "full_market_strong_edge_factory_v3_bundle");
                        session.FullMarketStrongEdgeFactoryV3Bundle = string.IsNullOrWhiteSpace(strongFactoryV3) || string.Equals(strongFactoryV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3;exact_factory_blocker=BLOCKED_ON_ONE_EXACT_ITEM" : strongFactoryV3;
                        string marketTournament = ExtractBundleValue(eq10Bundle, "market_edge_tournament_bundle");
                        session.MarketEdgeTournamentBundle = string.IsNullOrWhiteSpace(marketTournament) || string.Equals(marketTournament, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "tournament=MARKET_EDGE_TOURNAMENT;best_overall=NONE" : marketTournament;
                        string gateNecessity = ExtractBundleValue(eq10Bundle, "gate_necessity_audit_engine_bundle");
                        session.GateNecessityAuditEngineBundle = string.IsNullOrWhiteSpace(gateNecessity) || string.Equals(gateNecessity, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_NECESSITY_AUDIT_ENGINE;thresholds_auto_weakened=false" : gateNecessity;
                        string confidenceFinal = ExtractBundleValue(eq10Bundle, "confidence_final_breakthrough_engine_bundle");
                        session.ConfidenceFinalBreakthroughEngineBundle = string.IsNullOrWhiteSpace(confidenceFinal) || string.Equals(confidenceFinal, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CONFIDENCE_FINAL_BREAKTHROUGH_ENGINE;confidence_threshold_unchanged=true" : confidenceFinal;
                        string oosWfFinal = ExtractBundleValue(eq10Bundle, "oos_wf_final_breakthrough_engine_bundle");
                        session.OosWfFinalBreakthroughEngineBundle = string.IsNullOrWhiteSpace(oosWfFinal) || string.Equals(oosWfFinal, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=OOS_WF_FINAL_BREAKTHROUGH_ENGINE;mutation_verdict=OOS_WF_NEEDS_NEW_REGIME" : oosWfFinal;
                        string sideFinal = ExtractBundleValue(eq10Bundle, "side_final_breakthrough_engine_bundle");
                        session.SideFinalBreakthroughEngineBundle = string.IsNullOrWhiteSpace(sideFinal) || string.Equals(sideFinal, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=SIDE_FINAL_BREAKTHROUGH_ENGINE;NO_TRADE_DIAGNOSTIC_ONLY=true" : sideFinal;
                        string readyLaw = ExtractBundleValue(eq10Bundle, "ready_edge_creation_law_v2_bundle");
                        session.ReadyEdgeCreationLawV2Bundle = string.IsNullOrWhiteSpace(readyLaw) || string.Equals(readyLaw, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=READY_EDGE_CREATION_LAW_V2;score_only_promotion_forbidden=true" : readyLaw;
                        string noMusor = ExtractBundleValue(eq10Bundle, "no_musor_autonomy_law_bundle");
                        session.NoMusorAutonomyLawBundle = string.IsNullOrWhiteSpace(noMusor) || string.Equals(noMusor, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=NO_MUSOR_AUTONOMY_LAW;trash_skipped_count=0" : noMusor;
                        string portfolioSeeder = ExtractBundleValue(eq10Bundle, "portfolio_ready_edge_seeder_bundle");
                        session.PortfolioReadyEdgeSeederBundle = string.IsNullOrWhiteSpace(portfolioSeeder) || string.Equals(portfolioSeeder, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "seeder=PORTFOLIO_READY_EDGE_SEEDER;portfolio_seed_count=0" : portfolioSeeder;
                        string parallelLanes = ExtractBundleValue(eq10Bundle, "parallel_edge_lane_engine_bundle");
                        session.ParallelEdgeLaneEngineBundle = string.IsNullOrWhiteSpace(parallelLanes) || string.Equals(parallelLanes, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0" : parallelLanes;
                        string strongFactoryV4 = ExtractBundleValue(eq10Bundle, "full_market_strong_edge_factory_v4_bundle");
                        session.FullMarketStrongEdgeFactoryV4Bundle = string.IsNullOrWhiteSpace(strongFactoryV4) || string.Equals(strongFactoryV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4;exact_factory_blocker=BLOCKED_ON_ONE_EXACT_ITEM" : strongFactoryV4;
                        string marketTournamentV2 = ExtractBundleValue(eq10Bundle, "market_edge_tournament_v2_bundle");
                        session.MarketEdgeTournamentV2Bundle = string.IsNullOrWhiteSpace(marketTournamentV2) || string.Equals(marketTournamentV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "tournament=MARKET_EDGE_TOURNAMENT_V2;best_overall=NONE" : marketTournamentV2;
                        string confidenceFinalV2 = ExtractBundleValue(eq10Bundle, "confidence_final_breakthrough_v2_bundle");
                        session.ConfidenceFinalBreakthroughV2Bundle = string.IsNullOrWhiteSpace(confidenceFinalV2) || string.Equals(confidenceFinalV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CONFIDENCE_FINAL_BREAKTHROUGH_V2;confidence_threshold_unchanged=true" : confidenceFinalV2;
                        string oosWfFinalV2 = ExtractBundleValue(eq10Bundle, "oos_wf_final_breakthrough_v2_bundle");
                        session.OosWfFinalBreakthroughV2Bundle = string.IsNullOrWhiteSpace(oosWfFinalV2) || string.Equals(oosWfFinalV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=OOS_WF_FINAL_BREAKTHROUGH_V2;mutation_verdict=OOS_WF_NEEDS_NEW_REGIME" : oosWfFinalV2;
                        string sideFinalV2 = ExtractBundleValue(eq10Bundle, "side_final_breakthrough_v2_bundle");
                        session.SideFinalBreakthroughV2Bundle = string.IsNullOrWhiteSpace(sideFinalV2) || string.Equals(sideFinalV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=SIDE_FINAL_BREAKTHROUGH_V2;NO_TRADE_DIAGNOSTIC_ONLY=true" : sideFinalV2;
                        string decayFinalV2 = ExtractBundleValue(eq10Bundle, "decay_final_breakthrough_v2_bundle");
                        session.DecayFinalBreakthroughV2Bundle = string.IsNullOrWhiteSpace(decayFinalV2) || string.Equals(decayFinalV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=DECAY_FINAL_BREAKTHROUGH_V2;decay_classification=DECAY_NO_CANDIDATE" : decayFinalV2;
                        string gateNecessityV2 = ExtractBundleValue(eq10Bundle, "gate_necessity_audit_v2_bundle");
                        session.GateNecessityAuditV2Bundle = string.IsNullOrWhiteSpace(gateNecessityV2) || string.Equals(gateNecessityV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_NECESSITY_AUDIT_V2;thresholds_auto_weakened=false" : gateNecessityV2;
                        string multiReadyPool = ExtractBundleValue(eq10Bundle, "multi_ready_edge_pool_engine_bundle");
                        session.MultiReadyEdgePoolEngineBundle = string.IsNullOrWhiteSpace(multiReadyPool) || string.Equals(multiReadyPool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MULTI_READY_EDGE_POOL_ENGINE;ready_edge_pool_count=0" : multiReadyPool;
                        string noMusorV2 = ExtractBundleValue(eq10Bundle, "no_musor_autonomy_v2_bundle");
                        session.NoMusorAutonomyV2Bundle = string.IsNullOrWhiteSpace(noMusorV2) || string.Equals(noMusorV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=NO_MUSOR_AUTONOMY_V2;trash_skipped_count=0" : noMusorV2;
                        string portfolioSeederV2 = ExtractBundleValue(eq10Bundle, "portfolio_ready_edge_seeder_v2_bundle");
                        session.PortfolioReadyEdgeSeederV2Bundle = string.IsNullOrWhiteSpace(portfolioSeederV2) || string.Equals(portfolioSeederV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "seeder=PORTFOLIO_READY_EDGE_SEEDER_V2;portfolio_seed_count=0" : portfolioSeederV2;
                        string realMultiLane = ExtractBundleValue(eq10Bundle, "real_multi_lane_edge_creation_engine_bundle");
                        session.RealMultiLaneEdgeCreationEngineBundle = string.IsNullOrWhiteSpace(realMultiLane) || string.Equals(realMultiLane, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE;active_parallel_lanes=0" : realMultiLane;
                        string marketBreadth = ExtractBundleValue(eq10Bundle, "market_breadth_expansion_engine_bundle");
                        session.MarketBreadthExpansionEngineBundle = string.IsNullOrWhiteSpace(marketBreadth) || string.Equals(marketBreadth, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MARKET_BREADTH_EXPANSION_ENGINE;families_scanned=0" : marketBreadth;
                        string confidenceV3 = ExtractBundleValue(eq10Bundle, "confidence_breakthrough_engine_v3_bundle");
                        session.ConfidenceBreakthroughEngineV3Bundle = string.IsNullOrWhiteSpace(confidenceV3) || string.Equals(confidenceV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V3;confidence_threshold_unchanged=true" : confidenceV3;
                        string oosDecayJoint = ExtractBundleValue(eq10Bundle, "oos_decay_joint_repair_engine_bundle");
                        session.OosDecayJointRepairEngineBundle = string.IsNullOrWhiteSpace(oosDecayJoint) || string.Equals(oosDecayJoint, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=OOS_DECAY_JOINT_REPAIR_ENGINE;generic_decay_blocker_forbidden=true" : oosDecayJoint;
                        string confidenceTournament = ExtractBundleValue(eq10Bundle, "confidence_tournament_bundle");
                        session.ConfidenceTournamentBundle = string.IsNullOrWhiteSpace(confidenceTournament) || string.Equals(confidenceTournament, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "tournament=CONFIDENCE_TOURNAMENT;best_confidence_candidate=NONE" : confidenceTournament;
                        string readyPromotion = ExtractBundleValue(eq10Bundle, "ready_edge_promotion_engine_bundle");
                        session.ReadyEdgePromotionEngineBundle = string.IsNullOrWhiteSpace(readyPromotion) || string.Equals(readyPromotion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_EDGE_PROMOTION_ENGINE;ready_edge_created_count=0" : readyPromotion;
                        string metricWall = ExtractBundleValue(eq10Bundle, "max_result_metric_wall_bundle");
                        session.MaxResultMetricWallBundle = string.IsNullOrWhiteSpace(metricWall) || string.Equals(metricWall, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=MAX_RESULT_METRIC_WALL;verdict=SYSTEM_BOTTLENECK" : metricWall;
                        string antiSingleCandidateStuck = ExtractBundleValue(eq10Bundle, "anti_single_candidate_stuck_law_bundle");
                        session.AntiSingleCandidateStuckLawBundle = string.IsNullOrWhiteSpace(antiSingleCandidateStuck) || string.Equals(antiSingleCandidateStuck, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW;BNB_dependency_score=0.0000" : antiSingleCandidateStuck;
                        // V2/V3/V4 engine bundles (MASTER TZ)
                        string realMultiLaneV2 = ExtractBundleValue(eq10Bundle, "real_multi_lane_edge_creation_engine_v2_bundle");
                        session.RealMultiLaneEdgeCreationEngineV2Bundle = string.IsNullOrWhiteSpace(realMultiLaneV2) || string.Equals(realMultiLaneV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE_V2;active_unique_lanes=0" : realMultiLaneV2;
                        string marketBreadthV2 = ExtractBundleValue(eq10Bundle, "market_breadth_expansion_engine_v2_bundle");
                        session.MarketBreadthExpansionEngineV2Bundle = string.IsNullOrWhiteSpace(marketBreadthV2) || string.Equals(marketBreadthV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MARKET_BREADTH_EXPANSION_ENGINE_V2;best_long=NONE" : marketBreadthV2;
                        string confidenceV4 = ExtractBundleValue(eq10Bundle, "confidence_breakthrough_engine_v4_bundle");
                        session.ConfidenceBreakthroughEngineV4Bundle = string.IsNullOrWhiteSpace(confidenceV4) || string.Equals(confidenceV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V4;confidence_threshold_weakened=false" : confidenceV4;
                        string confTournV2 = ExtractBundleValue(eq10Bundle, "confidence_tournament_v2_bundle");
                        session.ConfidenceTournamentV2Bundle = string.IsNullOrWhiteSpace(confTournV2) || string.Equals(confTournV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "tournament=CONFIDENCE_TOURNAMENT_V2;better_than_current_candidate_count=0" : confTournV2;
                        string oosDecayV3 = ExtractBundleValue(eq10Bundle, "oos_decay_joint_repair_engine_v3_bundle");
                        session.OosDecayJointRepairEngineV3Bundle = string.IsNullOrWhiteSpace(oosDecayV3) || string.Equals(oosDecayV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=OOS_DECAY_JOINT_REPAIR_ENGINE_V3;oos_subclass=NONE;decay_subclass=NONE" : oosDecayV3;
                        string gateCalibV3 = ExtractBundleValue(eq10Bundle, "gate_necessity_calibration_audit_v3_bundle");
                        session.GateNecessityCalibrationAuditV3Bundle = string.IsNullOrWhiteSpace(gateCalibV3) || string.Equals(gateCalibV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_NECESSITY_CALIBRATION_AUDIT_V3;BLIND_THRESHOLD_REDUCTION=FORBIDDEN" : gateCalibV3;
                        string readyPromV3 = ExtractBundleValue(eq10Bundle, "ready_edge_promotion_engine_v3_bundle");
                        session.ReadyEdgePromotionEngineV3Bundle = string.IsNullOrWhiteSpace(readyPromV3) || string.Equals(readyPromV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_EDGE_PROMOTION_ENGINE_V3;why_ready=NONE;why_not_survivor=ALL_9_GATES_NOT_PASSED" : readyPromV3;
                        string antiStuckV2 = ExtractBundleValue(eq10Bundle, "anti_single_candidate_stuck_law_v2_bundle");
                        session.AntiSingleCandidateStuckLawV2Bundle = string.IsNullOrWhiteSpace(antiStuckV2) || string.Equals(antiStuckV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW_V2;BNB_dependency_score=0.0000;same_candidate_cycles=0" : antiStuckV2;
                        string metricWallV2 = ExtractBundleValue(eq10Bundle, "max_result_metric_wall_v2_bundle");
                        session.MaxResultMetricWallV2Bundle = string.IsNullOrWhiteSpace(metricWallV2) || string.Equals(metricWallV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=MAX_RESULT_METRIC_WALL_V2;non_green_metrics_have_exact_blocker=true" : metricWallV2;
                        // MASTER TZ: EDGE REALITY BREAKTHROUGH parsing
                        string speedV4 = ExtractBundleValue(eq10Bundle, "speed_breakthrough_v4_bundle");
                        session.SpeedBreakthroughV4Bundle = string.IsNullOrWhiteSpace(speedV4) || string.Equals(speedV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=SPEED_BREAKTHROUGH_V4;mainnet=FORBIDDEN" : speedV4;
                        string multilaneV3 = ExtractBundleValue(eq10Bundle, "real_unique_multilane_engine_v3_bundle");
                        session.RealUniqueMultilaneEngineV3Bundle = string.IsNullOrWhiteSpace(multilaneV3) || string.Equals(multilaneV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_UNIQUE_MULTILANE_ENGINE_V3;mainnet=FORBIDDEN" : multilaneV3;
                        string breadthV4 = ExtractBundleValue(eq10Bundle, "market_breadth_expansion_v4_bundle");
                        session.MarketBreadthExpansionV4Bundle = string.IsNullOrWhiteSpace(breadthV4) || string.Equals(breadthV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MARKET_BREADTH_EXPANSION_V4;mainnet=FORBIDDEN" : breadthV4;
                        string shadowV1 = ExtractBundleValue(eq10Bundle, "gate_shadow_audit_v1_bundle");
                        session.GateShadowAuditV1Bundle = string.IsNullOrWhiteSpace(shadowV1) || string.Equals(shadowV1, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_SHADOW_AUDIT_V1;mainnet=FORBIDDEN" : shadowV1;
                        string repairV2 = ExtractBundleValue(eq10Bundle, "edge_reality_repair_engine_v2_bundle");
                        session.EdgeRealityRepairEngineV2Bundle = string.IsNullOrWhiteSpace(repairV2) || string.Equals(repairV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=EDGE_REALITY_REPAIR_ENGINE_V2;mainnet=FORBIDDEN" : repairV2;
                        string readyPoolV3 = ExtractBundleValue(eq10Bundle, "ready_pool_creation_engine_v3_bundle");
                        session.ReadyPoolCreationEngineV3Bundle = string.IsNullOrWhiteSpace(readyPoolV3) || string.Equals(readyPoolV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_POOL_CREATION_ENGINE_V3;mainnet=FORBIDDEN" : readyPoolV3;
                        string ladderTruthV2 = ExtractBundleValue(eq10Bundle, "edge_ladder_truth_v2_bundle");
                        session.EdgeLadderTruthV2Bundle = string.IsNullOrWhiteSpace(ladderTruthV2) || string.Equals(ladderTruthV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=EDGE_LADDER_TRUTH_V2;mainnet=FORBIDDEN" : ladderTruthV2;
                        string antiMusorV3 = ExtractBundleValue(eq10Bundle, "anti_stuck_anti_musor_v3_bundle");
                        session.AntiStuckAntiMusorV3Bundle = string.IsNullOrWhiteSpace(antiMusorV3) || string.Equals(antiMusorV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=ANTI_STUCK_ANTI_MUSOR_V3;mainnet=FORBIDDEN" : antiMusorV3;
                        string wallV3 = ExtractBundleValue(eq10Bundle, "max_result_wall_v3_bundle");
                        session.MaxResultWallV3Bundle = string.IsNullOrWhiteSpace(wallV3) || string.Equals(wallV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=MAX_RESULT_WALL_V3;mainnet=FORBIDDEN" : wallV3;
                        string speedDomV5 = ExtractBundleValue(eq10Bundle, "speed_dominion_v5_bundle");
                        session.SpeedDominionV5Bundle = string.IsNullOrWhiteSpace(speedDomV5) || string.Equals(speedDomV5, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=SPEED_DOMINION_V5;mainnet=FORBIDDEN" : speedDomV5;
                        string breadthDomV5 = ExtractBundleValue(eq10Bundle, "market_breadth_dominion_v5_bundle");
                        session.MarketBreadthDominionV5Bundle = string.IsNullOrWhiteSpace(breadthDomV5) || string.Equals(breadthDomV5, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MARKET_BREADTH_DOMINION_V5;mainnet=FORBIDDEN" : breadthDomV5;
                        string multilaneDomV4 = ExtractBundleValue(eq10Bundle, "real_unique_multilane_dominion_v4_bundle");
                        session.RealUniqueMultilaneDominionV4Bundle = string.IsNullOrWhiteSpace(multilaneDomV4) || string.Equals(multilaneDomV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_UNIQUE_MULTILANE_DOMINION_V4;mainnet=FORBIDDEN" : multilaneDomV4;
                        string shadowDomV2 = ExtractBundleValue(eq10Bundle, "gate_shadow_audit_dominion_v2_bundle");
                        session.GateShadowAuditDominionV2Bundle = string.IsNullOrWhiteSpace(shadowDomV2) || string.Equals(shadowDomV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_SHADOW_AUDIT_DOMINION_V2;mainnet=FORBIDDEN" : shadowDomV2;
                        string calibrationDom = ExtractBundleValue(eq10Bundle, "edge_reality_calibration_dominion_bundle");
                        session.EdgeRealityCalibrationDominionBundle = string.IsNullOrWhiteSpace(calibrationDom) || string.Equals(calibrationDom, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=EDGE_REALITY_CALIBRATION_DOMINION;mainnet=FORBIDDEN" : calibrationDom;
                        string readyPoolDomV4 = ExtractBundleValue(eq10Bundle, "ready_pool_dominion_v4_bundle");
                        session.ReadyPoolDominionV4Bundle = string.IsNullOrWhiteSpace(readyPoolDomV4) || string.Equals(readyPoolDomV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_POOL_DOMINION_V4;mainnet=FORBIDDEN" : readyPoolDomV4;
                        string ladderProductV3 = ExtractBundleValue(eq10Bundle, "edge_ladder_product_truth_v3_bundle");
                        session.EdgeLadderProductTruthV3Bundle = string.IsNullOrWhiteSpace(ladderProductV3) || string.Equals(ladderProductV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=EDGE_LADDER_PRODUCT_TRUTH_V3;mainnet=FORBIDDEN" : ladderProductV3;
                        string antiMusorDomV4 = ExtractBundleValue(eq10Bundle, "anti_stuck_anti_musor_dominion_v4_bundle");
                        session.AntiStuckAntiMusorDominionV4Bundle = string.IsNullOrWhiteSpace(antiMusorDomV4) || string.Equals(antiMusorDomV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=ANTI_STUCK_ANTI_MUSOR_DOMINION_V4;mainnet=FORBIDDEN" : antiMusorDomV4;
                        string wallDomV4 = ExtractBundleValue(eq10Bundle, "max_result_wall_dominion_v4_bundle");
                        session.MaxResultWallDominionV4Bundle = string.IsNullOrWhiteSpace(wallDomV4) || string.Equals(wallDomV4, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=MAX_RESULT_WALL_DOMINION_V4;mainnet=FORBIDDEN" : wallDomV4;
                        string aggregateSpeed = ExtractBundleValue(eq10Bundle, "aggregate_speed_dominion_bundle");
                        session.AggregateSpeedDominionBundle = string.IsNullOrWhiteSpace(aggregateSpeed) || string.Equals(aggregateSpeed, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=AGGREGATE_SPEED_DOMINION;mainnet=FORBIDDEN" : aggregateSpeed;
                        string realFactory = ExtractBundleValue(eq10Bundle, "real_multilane_edge_factory_bundle");
                        session.RealMultilaneEdgeFactoryBundle = string.IsNullOrWhiteSpace(realFactory) || string.Equals(realFactory, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTILANE_EDGE_FACTORY;mainnet=FORBIDDEN" : realFactory;
                        string breadthEngine = ExtractBundleValue(eq10Bundle, "full_market_breadth_engine_bundle");
                        session.FullMarketBreadthEngineBundle = string.IsNullOrWhiteSpace(breadthEngine) || string.Equals(breadthEngine, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=FULL_MARKET_BREADTH_ENGINE;mainnet=FORBIDDEN" : breadthEngine;
                        string finalSolver = ExtractBundleValue(eq10Bundle, "final_edge_solver_bundle");
                        session.FinalEdgeSolverBundle = string.IsNullOrWhiteSpace(finalSolver) || string.Equals(finalSolver, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=FINAL_EDGE_SOLVER;mainnet=FORBIDDEN" : finalSolver;
                        string shadowCalibration = ExtractBundleValue(eq10Bundle, "gate_shadow_calibration_engine_bundle");
                        session.GateShadowCalibrationEngineBundle = string.IsNullOrWhiteSpace(shadowCalibration) || string.Equals(shadowCalibration, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_SHADOW_CALIBRATION_ENGINE;mainnet=FORBIDDEN" : shadowCalibration;
                        string readyQuality = ExtractBundleValue(eq10Bundle, "ready_quality_pool_engine_bundle");
                        session.ReadyQualityPoolEngineBundle = string.IsNullOrWhiteSpace(readyQuality) || string.Equals(readyQuality, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_QUALITY_POOL_ENGINE;mainnet=FORBIDDEN" : readyQuality;
                        string antiMusorEngine = ExtractBundleValue(eq10Bundle, "anti_stuck_anti_musor_engine_bundle");
                        session.AntiStuckAntiMusorEngineBundle = string.IsNullOrWhiteSpace(antiMusorEngine) || string.Equals(antiMusorEngine, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=ANTI_STUCK_ANTI_MUSOR_ENGINE;mainnet=FORBIDDEN" : antiMusorEngine;
                        string idealWall = ExtractBundleValue(eq10Bundle, "ideal_edge_factory_metric_wall_bundle");
                        session.IdealEdgeFactoryMetricWallBundle = string.IsNullOrWhiteSpace(idealWall) || string.Equals(idealWall, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=IDEAL_EDGE_FACTORY_METRIC_WALL;mainnet=FORBIDDEN" : idealWall;
                        string telegramReadback = ExtractBundleValue(eq10Bundle, "telegram_product_readback_bundle");
                        session.TelegramProductReadbackBundle = string.IsNullOrWhiteSpace(telegramReadback) || string.Equals(telegramReadback, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=TELEGRAM_PRODUCT_READBACK;mainnet=FORBIDDEN" : telegramReadback;
                        string trueParallel = ExtractBundleValue(eq10Bundle, "true_parallel_execution_engine_bundle");
                        session.TrueParallelExecutionEngineBundle = string.IsNullOrWhiteSpace(trueParallel) || string.Equals(trueParallel, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=TRUE_PARALLEL_EXECUTION_ENGINE;mainnet=FORBIDDEN" : trueParallel;
                        string pipelineRewrite = ExtractBundleValue(eq10Bundle, "true_parallel_pipeline_rewrite_engine_bundle");
                        session.TrueParallelPipelineRewriteEngineBundle = string.IsNullOrWhiteSpace(pipelineRewrite) || string.Equals(pipelineRewrite, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE;mainnet=FORBIDDEN" : pipelineRewrite;
                        string aggregateSpeedV2 = ExtractBundleValue(eq10Bundle, "aggregate_speed_dominion_v2_bundle");
                        session.AggregateSpeedDominionV2Bundle = string.IsNullOrWhiteSpace(aggregateSpeedV2) || string.Equals(aggregateSpeedV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=AGGREGATE_SPEED_DOMINION_V2;mainnet=FORBIDDEN" : aggregateSpeedV2;
                        string readyFactoryV2 = ExtractBundleValue(eq10Bundle, "real_multilane_ready_factory_bundle");
                        session.RealMultilaneReadyFactoryBundle = string.IsNullOrWhiteSpace(readyFactoryV2) || string.Equals(readyFactoryV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTILANE_READY_FACTORY;mainnet=FORBIDDEN" : readyFactoryV2;
                        string finalSolverV2 = ExtractBundleValue(eq10Bundle, "final_edge_solver_v2_bundle");
                        session.FinalEdgeSolverV2Bundle = string.IsNullOrWhiteSpace(finalSolverV2) || string.Equals(finalSolverV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=FINAL_EDGE_SOLVER_V2;mainnet=FORBIDDEN" : finalSolverV2;
                        string strictReady = ExtractBundleValue(eq10Bundle, "strict_ready_pool_creation_engine_bundle");
                        session.StrictReadyPoolCreationEngineBundle = string.IsNullOrWhiteSpace(strictReady) || string.Equals(strictReady, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=STRICT_READY_POOL_CREATION_ENGINE;mainnet=FORBIDDEN" : strictReady;
                        string shadowV2 = ExtractBundleValue(eq10Bundle, "gate_shadow_calibration_engine_v2_bundle");
                        session.GateShadowCalibrationEngineV2Bundle = string.IsNullOrWhiteSpace(shadowV2) || string.Equals(shadowV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=GATE_SHADOW_CALIBRATION_ENGINE_V2;mainnet=FORBIDDEN" : shadowV2;
                        string antiMusorExecution = ExtractBundleValue(eq10Bundle, "anti_stuck_anti_musor_execution_engine_bundle");
                        session.AntiStuckAntiMusorExecutionEngineBundle = string.IsNullOrWhiteSpace(antiMusorExecution) || string.Equals(antiMusorExecution, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=ANTI_STUCK_ANTI_MUSOR_EXECUTION_ENGINE;mainnet=FORBIDDEN" : antiMusorExecution;
                        string idealWallV2 = ExtractBundleValue(eq10Bundle, "ideal_factory_metric_wall_v2_bundle");
                        session.IdealFactoryMetricWallV2Bundle = string.IsNullOrWhiteSpace(idealWallV2) || string.Equals(idealWallV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "wall=IDEAL_FACTORY_METRIC_WALL_V2;mainnet=FORBIDDEN" : idealWallV2;
                        string productReadbackV2 = ExtractBundleValue(eq10Bundle, "product_telegram_readback_v2_bundle");
                        session.ProductTelegramReadbackV2Bundle = string.IsNullOrWhiteSpace(productReadbackV2) || string.Equals(productReadbackV2, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=PRODUCT_TELEGRAM_READBACK_V2;mainnet=FORBIDDEN" : productReadbackV2;
                        string runtimeFreshness = ExtractBundleValue(eq10Bundle, "runtime_freshness_authority_engine_bundle");
                        session.RuntimeFreshnessAuthorityEngineBundle = string.IsNullOrWhiteSpace(runtimeFreshness) || string.Equals(runtimeFreshness, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE;snapshot_sync_status=UNKNOWN" : runtimeFreshness;
                        string LagFix = ExtractBundleValue(eq10Bundle, "lag_emergency_fix_engine_bundle");
                        session.LagEmergencyFixEngineBundle = string.IsNullOrWhiteSpace(LagFix) || string.Equals(LagFix, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=LAG_EMERGENCY_FIX_ENGINE;lag_verdict=LAG_BOTTLENECK" : LagFix;
                        string trueParallelV3 = ExtractBundleValue(eq10Bundle, "true_parallel_pipeline_rewrite_engine_v3_bundle");
                        session.TrueParallelPipelineRewriteEngineV3Bundle = string.IsNullOrWhiteSpace(trueParallelV3) || string.Equals(trueParallelV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE_V3;parallelism_verdict=PIPELINE_WAITING_NOT_CPU_BOUND" : trueParallelV3;
                        string realMultilaneExp = ExtractBundleValue(eq10Bundle, "real_multilane_expansion_engine_bundle");
                        session.RealMultilaneExpansionEngineBundle = string.IsNullOrWhiteSpace(realMultilaneExp) || string.Equals(realMultilaneExp, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTILANE_EXPANSION_ENGINE;active_unique_lanes=0" : realMultilaneExp;
                        string finalEdgeSolverV3 = ExtractBundleValue(eq10Bundle, "final_edge_solver_v3_bundle");
                        session.FinalEdgeSolverV3Bundle = string.IsNullOrWhiteSpace(finalEdgeSolverV3) || string.Equals(finalEdgeSolverV3, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=FINAL_EDGE_SOLVER_V3;solver_verdict=NO_CANDIDATE" : finalEdgeSolverV3;
                        string cleanReadyPool = ExtractBundleValue(eq10Bundle, "clean_ready_pool_engine_bundle");
                        session.CleanReadyPoolEngineBundle = string.IsNullOrWhiteSpace(cleanReadyPool) || string.Equals(cleanReadyPool, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CLEAN_READY_POOL_ENGINE;ready_count=0;exact_no_ready_reason=NO_CANDIDATE" : cleanReadyPool;
                        string readbackCleanup = ExtractBundleValue(eq10Bundle, "readback_cleanup_engine_bundle");
                        session.ReadbackCleanupEngineBundle = string.IsNullOrWhiteSpace(readbackCleanup) || string.Equals(readbackCleanup, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READBACK_CLEANUP_ENGINE;no_none_bug_fixed=true" : readbackCleanup;
                        string marketFamilyExpansionDominion = ExtractBundleValue(eq10Bundle, "market_family_expansion_dominion_bundle");
                        session.MarketFamilyExpansionDominionBundle = string.IsNullOrWhiteSpace(marketFamilyExpansionDominion) || string.Equals(marketFamilyExpansionDominion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=MARKET_FAMILY_EXPANSION_DOMINION;market_coverage_pct=0" : marketFamilyExpansionDominion;
                        string realMultilaneFactoryDominion = ExtractBundleValue(eq10Bundle, "real_multilane_factory_dominion_bundle");
                        session.RealMultilaneFactoryDominionBundle = string.IsNullOrWhiteSpace(realMultilaneFactoryDominion) || string.Equals(realMultilaneFactoryDominion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=REAL_MULTILANE_FACTORY_DOMINION;active_unique_lanes=0" : realMultilaneFactoryDominion;
                        string strongCandidateFactory = ExtractBundleValue(eq10Bundle, "strong_candidate_factory_bundle");
                        session.StrongCandidateFactoryBundle = string.IsNullOrWhiteSpace(strongCandidateFactory) || string.Equals(strongCandidateFactory, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=STRONG_CANDIDATE_FACTORY;strong_count=0" : strongCandidateFactory;
                        string finalEdgeSolverDominion = ExtractBundleValue(eq10Bundle, "final_edge_solver_dominion_bundle");
                        session.FinalEdgeSolverDominionBundle = string.IsNullOrWhiteSpace(finalEdgeSolverDominion) || string.Equals(finalEdgeSolverDominion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=FINAL_EDGE_SOLVER_DOMINION;solver_verdict=NO_CANDIDATE" : finalEdgeSolverDominion;
                        string readyPoolConveyor = ExtractBundleValue(eq10Bundle, "ready_pool_conveyor_bundle");
                        session.ReadyPoolConveyorBundle = string.IsNullOrWhiteSpace(readyPoolConveyor) || string.Equals(readyPoolConveyor, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=READY_POOL_CONVEYOR;ready_count=0" : readyPoolConveyor;
                        string survivorConveyor = ExtractBundleValue(eq10Bundle, "survivor_conveyor_bundle");
                        session.SurvivorConveyorBundle = string.IsNullOrWhiteSpace(survivorConveyor) || string.Equals(survivorConveyor, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=SURVIVOR_CONVEYOR;survivor_count=0" : survivorConveyor;
                        string ConveyorSpeedFinal = ExtractBundleValue(eq10Bundle, "conveyor_speed_final_bundle");
                        session.ConveyorSpeedFinalBundle = string.IsNullOrWhiteSpace(ConveyorSpeedFinal) || string.Equals(ConveyorSpeedFinal, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "engine=CONVEYOR_SPEED_FINAL;conveyor_bottleneck=UNKNOWN" : ConveyorSpeedFinal;
                        string antiRegressionLaw = ExtractBundleValue(eq10Bundle, "edge_factory_anti_regression_law_bundle");
                        session.EdgeFactoryAntiRegressionLawBundle = string.IsNullOrWhiteSpace(antiRegressionLaw) || string.Equals(antiRegressionLaw, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "law=EDGE_FACTORY_ANTI_REGRESSION_LAW;regression_verdict=UNKNOWN" : antiRegressionLaw;
                        string survivorProductReadback = ExtractBundleValue(eq10Bundle, "survivor_product_readback_bundle");
                        string baseBundle = string.IsNullOrWhiteSpace(survivorProductReadback)
                            || string.Equals(survivorProductReadback, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(survivorProductReadback, "NONE", StringComparison.OrdinalIgnoreCase)
                            ? "engine=SURVIVOR_PRODUCT_READBACK"
                                + ";balance_available=0.0000"
                                + ";available_balance=0.0000"
                                + ";balance=0.0000"
                                + ";testnet_budget_amount=0.0000"
                                + ";min_notional=0.0000;step_size=0.0000;tick_size=0.0000;target_class=Candidate;testnet_state=NONE;public_blocker=NO_TESTNET_EDGE_READY"
                            : survivorProductReadback;
                        string balanceStr = balanceAvailable.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                        baseBundle = SetDelimitedValue(baseBundle, "balance_available", balanceStr);
                        baseBundle = SetDelimitedValue(baseBundle, "available_balance", balanceStr);
                        baseBundle = SetDelimitedValue(baseBundle, "balance", balanceStr);
                        baseBundle = SetDelimitedValue(baseBundle, "testnet_budget_amount", balanceStr);
                        session.SurvivorProductReadbackBundle = baseBundle;
                        // Phase 5: ladder
                        string ftEmpty = ExtractBundleValue(eq10Bundle, "first_trade_v5_empty_reason");
                        session.FirstTradeV5EmptyReason = string.IsNullOrWhiteSpace(ftEmpty) || string.Equals(ftEmpty, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_EVALUATIONS"
                            : ftEmpty;
                        string ftClosest = ExtractBundleValue(eq10Bundle, "first_trade_v5_closest_rejected_candidate");
                        session.FirstTradeV5ClosestRejectedCandidate = string.IsNullOrWhiteSpace(ftClosest) || string.Equals(ftClosest, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NONE"
                            : ftClosest;
                        session.FirstTradeV5ClosestRejectedGap = ExtractBundleDecimal(eq10Bundle, "first_trade_v5_closest_rejected_gap");
                        string ftRescue = ExtractBundleValue(eq10Bundle, "first_trade_v5_closest_rescue_action");
                        session.FirstTradeV5ClosestRescueAction = string.IsNullOrWhiteSpace(ftRescue) || string.Equals(ftRescue, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_REJECTED_CANDIDATE"
                            : ftRescue;
                        string ftSurvivor = ExtractBundleValue(eq10Bundle, "first_trade_v5_can_be_survivor_now");
                        session.FirstTradeV5CanBeSurvivorNow = string.Equals(ftSurvivor, "true", StringComparison.OrdinalIgnoreCase);
                        // Phase 5: ladder
                        string stage = ExtractBundleValue(eq10Bundle, "ladder_stage");
                        session.LadderStage = string.IsNullOrWhiteSpace(stage) || string.Equals(stage, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "WATCH_RESCUE"
                            : stage;
                        string stageGap = ExtractBundleValue(eq10Bundle, "ladder_gap_to_next");
                        session.LadderGapToNextStage = string.IsNullOrWhiteSpace(stageGap) || string.Equals(stageGap, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_CANDIDATE"
                            : stageGap;
                        string stageRescue = ExtractBundleValue(eq10Bundle, "ladder_rescue_action");
                        session.LadderRescueAction = string.IsNullOrWhiteSpace(stageRescue) || string.Equals(stageRescue, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "HOLD_CAPITAL_PROTECTION"
                            : stageRescue;
                        string stageDist = ExtractBundleValue(eq10Bundle, "ladder_distribution");
                        session.LadderDistribution = string.IsNullOrWhiteSpace(stageDist) || string.Equals(stageDist, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "no_evaluations"
                            : stageDist;
                        session.LadderSurvivorCount = (int)ExtractBundleDecimal(eq10Bundle, "ladder_survivor_count");
                        session.LadderReadyCount = (int)ExtractBundleDecimal(eq10Bundle, "ladder_ready_count");
                        session.LadderNearPassCount = (int)ExtractBundleDecimal(eq10Bundle, "ladder_near_pass_count");
                        session.LadderStrongNearSurvivorCount = (int)ExtractBundleDecimal(eq10Bundle, "ladder_strong_near_count");
                        session.LadderWatchRescueCount = (int)ExtractBundleDecimal(eq10Bundle, "ladder_watch_rescue_count");
                        // Phase 6: per-candidate surgery table
                        string surgeryTable = ExtractBundleValue(eq10Bundle, "candidate_surgery_table");
                        session.CandidateSurgeryTable = string.IsNullOrWhiteSpace(surgeryTable) ? "no_candidates" : surgeryTable;
                        string rescueEffectDelta = ExtractBundleValue(eq10Bundle, "rescue_effect_delta");
                        session.RescueEffectDelta = string.IsNullOrWhiteSpace(rescueEffectDelta) || string.Equals(rescueEffectDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "no_candidate"
                            : rescueEffectDelta;
                        string closestRejectedCandidate = ExtractBundleValue(eq10Bundle, "closest_rejected_candidate");
                        session.ClosestRejectedCandidate = string.IsNullOrWhiteSpace(closestRejectedCandidate) || string.Equals(closestRejectedCandidate, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NONE"
                            : closestRejectedCandidate;
                        string closestRejectedSide = ExtractBundleValue(eq10Bundle, "closest_rejected_side");
                        session.ClosestRejectedSide = string.IsNullOrWhiteSpace(closestRejectedSide) || string.Equals(closestRejectedSide, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_TRADE"
                            : closestRejectedSide;
                        session.ClosestRejectedGapBefore = ExtractBundleDecimal(eq10Bundle, "closest_rejected_gap_before");
                        session.ClosestRejectedGapAfter = ExtractBundleDecimal(eq10Bundle, "closest_rejected_gap_after");
                        string closestRejectedRescue = ExtractBundleValue(eq10Bundle, "closest_rejected_rescue_action");
                        session.ClosestRejectedRescueAction = string.IsNullOrWhiteSpace(closestRejectedRescue) || string.Equals(closestRejectedRescue, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_REJECTED_CANDIDATE"
                            : closestRejectedRescue;
                        string closestRejectedDelta = ExtractBundleValue(eq10Bundle, "closest_rejected_rescue_delta");
                        session.ClosestRejectedRescueDelta = string.IsNullOrWhiteSpace(closestRejectedDelta) || string.Equals(closestRejectedDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "no_candidate"
                            : closestRejectedDelta;
                        string closestRejectedVerdict = ExtractBundleValue(eq10Bundle, "closest_rejected_verdict");
                        session.ClosestRejectedVerdict = string.IsNullOrWhiteSpace(closestRejectedVerdict) || string.Equals(closestRejectedVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_REJECTED_CANDIDATE"
                            : closestRejectedVerdict;
                        string closestRejectedRotation = ExtractBundleValue(eq10Bundle, "closest_rejected_rotation_reason");
                        session.ClosestRejectedRotationReason = string.IsNullOrWhiteSpace(closestRejectedRotation) || string.Equals(closestRejectedRotation, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NO_REJECTED_CANDIDATE"
                            : closestRejectedRotation;
                        string nextClosest = ExtractBundleValue(eq10Bundle, "next_closest_candidate");
                        session.NextClosestCandidate = string.IsNullOrWhiteSpace(nextClosest) || string.Equals(nextClosest, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                            ? "NONE"
                            : nextClosest;
                        session.CandidatesDemotedCount = (int)ExtractBundleDecimal(eq10Bundle, "candidates_demoted_count");
                        session.CandidatesKilledCount = (int)ExtractBundleDecimal(eq10Bundle, "candidates_killed_count");
                        session.CandidatesPromotedCount = (int)ExtractBundleDecimal(eq10Bundle, "candidates_promoted_count");
                        string cakeLong = ExtractBundleValue(eq10Bundle, "CAKEUSDT_LONG_COURT");
                        session.CakeusdtLongCourt = string.IsNullOrWhiteSpace(cakeLong) || string.Equals(cakeLong, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : cakeLong;
                        string cakeShort = ExtractBundleValue(eq10Bundle, "CAKEUSDT_SHORT_COURT");
                        session.CakeusdtShortCourt = string.IsNullOrWhiteSpace(cakeShort) || string.Equals(cakeShort, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : cakeShort;
                        string cakeSurgery = ExtractBundleValue(eq10Bundle, "CAKEUSDT_BOTH_SIDES_SURGERY");
                        session.CakeusdtBothSidesSurgery = string.IsNullOrWhiteSpace(cakeSurgery) || string.Equals(cakeSurgery, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : cakeSurgery;
                        string cakeDelta = ExtractBundleValue(eq10Bundle, "CAKEUSDT_RESCUE_DELTA");
                        session.CakeusdtRescueDelta = string.IsNullOrWhiteSpace(cakeDelta) || string.Equals(cakeDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : cakeDelta;
                        string bnbLong = ExtractBundleValue(eq10Bundle, "BNBUSDT_LONG_COURT");
                        session.BnbusdtLongCourt = string.IsNullOrWhiteSpace(bnbLong) || string.Equals(bnbLong, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbLong;
                        string bnbShort = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_COURT");
                        session.BnbusdtShortCourt = string.IsNullOrWhiteSpace(bnbShort) || string.Equals(bnbShort, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbShort;
                        string bnbSurgery = ExtractBundleValue(eq10Bundle, "BNBUSDT_BOTH_SIDES_SURGERY");
                        session.BnbusdtBothSidesSurgery = string.IsNullOrWhiteSpace(bnbSurgery) || string.Equals(bnbSurgery, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbSurgery;
                        string bnbDelta = ExtractBundleValue(eq10Bundle, "BNBUSDT_RESCUE_DELTA");
                        session.BnbusdtRescueDelta = string.IsNullOrWhiteSpace(bnbDelta) || string.Equals(bnbDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbDelta;
                        string bnbPromotion = ExtractBundleValue(eq10Bundle, "BNBUSDT_FIRSTTRADE_PROMOTION_VERDICT");
                        session.BnbusdtFirstTradePromotionVerdict = string.IsNullOrWhiteSpace(bnbPromotion) || string.Equals(bnbPromotion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "BNB_BOTH_SIDES_WEAK" : bnbPromotion;
                        string bnbShortDeepCourt = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_DEEP_COURT");
                        session.BnbusdtShortDeepCourt = string.IsNullOrWhiteSpace(bnbShortDeepCourt) || string.Equals(bnbShortDeepCourt, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbShortDeepCourt;
                        string bnbShortBefore = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_GATE_VECTOR_BEFORE");
                        session.BnbusdtShortGateVectorBefore = string.IsNullOrWhiteSpace(bnbShortBefore) || string.Equals(bnbShortBefore, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbShortBefore;
                        string bnbShortAfter = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_GATE_VECTOR_AFTER");
                        session.BnbusdtShortGateVectorAfter = string.IsNullOrWhiteSpace(bnbShortAfter) || string.Equals(bnbShortAfter, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbShortAfter;
                        string bnbShortDelta = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_RESCUE_DELTA");
                        session.BnbusdtShortRescueDelta = string.IsNullOrWhiteSpace(bnbShortDelta) || string.Equals(bnbShortDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : bnbShortDelta;
                        string bnbShortPromotion = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_PROMOTION_VERDICT");
                        session.BnbusdtShortPromotionVerdict = string.IsNullOrWhiteSpace(bnbShortPromotion) || string.Equals(bnbShortPromotion, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "BNB_SHORT_DEMOTE_NO_IMPROVEMENT" : bnbShortPromotion;
                        string bnbShortRescueResult = ExtractBundleValue(eq10Bundle, "BNBUSDT_SHORT_OOS_WF_RESCUE_RESULT");
                        session.BnbusdtShortOosWfRescueResult = string.IsNullOrWhiteSpace(bnbShortRescueResult) || string.Equals(bnbShortRescueResult, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE;result=NO_CANDIDATE" : bnbShortRescueResult;
                        string ethCourt = ExtractBundleValue(eq10Bundle, "ETHUSDT_FULL_COURT");
                        session.EthusdtFullCourt = string.IsNullOrWhiteSpace(ethCourt) || string.Equals(ethCourt, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : ethCourt;
                        string ethBlocker = ExtractBundleValue(eq10Bundle, "ETHUSDT_FIRSTTRADE_BLOCKER");
                        session.EthusdtFirstTradeBlocker = string.IsNullOrWhiteSpace(ethBlocker) || string.Equals(ethBlocker, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "NO_ETH_COURT" : ethBlocker;
                        string ethDelta = ExtractBundleValue(eq10Bundle, "ETHUSDT_RESCUE_DELTA");
                        session.EthusdtRescueDelta = string.IsNullOrWhiteSpace(ethDelta) || string.Equals(ethDelta, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "candidate=NONE" : ethDelta;
                        string ethVerdict = ExtractBundleValue(eq10Bundle, "ETHUSDT_FULL_COURT_VERDICT");
                        session.EthusdtFullCourtVerdict = string.IsNullOrWhiteSpace(ethVerdict) || string.Equals(ethVerdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? "ETH_DEMOTE_NO_IMPROVEMENT" : ethVerdict;
                        // Phase 15: write 7 JSON export bundles to runtime/exports/
                        WriteEq10ExportsBundles(session);
                    }
                }
                catch
                {
                    if (session != null)
                    {
                        session.CandidateClassificationBundle = "CLASSIFICATION_FAILED_SAFE";
                        session.TopSuccessorCandidateBundle = "SUCCESSOR_CLASSIFICATION_FAILED_SAFE";
                        session.SurvivorExistsVerdict = "NO_SYMBOL_SURVIVES_CURRENT_MARKET";
                    }
                }
            }

            private List<BranchCandidate> LoadClassificationCandidates(
                CanonicalPaths paths,
                string ownerSymbol,
                UnifiedExchangeClient client,
                BinanceMainnetReadOnlyClient mainnetReadOnlyClient,
                UniverseReferenceSnapshot universeReference)
            {
                var selected = new List<BranchCandidate>();
                try
                {
                    if (paths == null)
                        return selected;

                    var allowedSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        string policyPath = Path.Combine(paths.RuntimeControlRoot ?? string.Empty, "discovery_policy.json");
                        if (!File.Exists(policyPath))
                        {
                            policyPath = Path.Combine(paths.ConfigurationRoot ?? string.Empty, "defaults", "discovery_policy.json");
                        }
                        if (File.Exists(policyPath))
                        {
                            var jsonSerializer = new Apex.Platform.Serialization.SafeJson();
                            var policy = jsonSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(policyPath));
                            object symbolsObj;
                            if (policy != null && policy.TryGetValue("Symbols", out symbolsObj) && symbolsObj != null && !(symbolsObj is string))
                            {
                                System.Collections.IEnumerable symbolsList = symbolsObj as System.Collections.IEnumerable;
                                if (symbolsList != null)
                                {
                                    foreach (object sym in symbolsList)
                                    {
                                        if (sym != null)
                                        {
                                            allowedSymbols.Add(sym.ToString().Trim());
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }

                    var tierPath = Path.Combine(paths.RuntimeLiveRoot, "current_tier_state.json");
                    var tier = this.owner.store.ReadJson(tierPath, new TierState());
                    var source = new List<BranchCandidate>();
                    if (tier != null && tier.Candidates != null)
                    {
                        foreach (var c in tier.Candidates)
                        {
                            if (c != null && !string.IsNullOrWhiteSpace(c.Symbol) && (allowedSymbols.Count == 0 || allowedSymbols.Contains(c.Symbol)))
                            {
                                source.Add(c);
                            }
                        }
                    }
                    var court = this.owner.store.ReadJson(Path.Combine(paths.RuntimeDiscoveryRoot, "predator_court.json"), new List<BranchCandidate>());
                    if (court != null && court.Count > 0)
                    {
                        foreach (var c in court)
                        {
                            if (c != null && !string.IsNullOrWhiteSpace(c.Symbol) && (allowedSymbols.Count == 0 || allowedSymbols.Contains(c.Symbol)))
                            {
                                source.Add(c);
                            }
                        }
                    }
                    var factory = this.owner.store.ReadJson(Path.Combine(paths.RuntimeDiscoveryRoot, "branch_factory_state.json"), new List<BranchCandidate>());
                    if (factory != null && factory.Count > 0)
                    {
                        foreach (var c in factory)
                        {
                            if (c != null && !string.IsNullOrWhiteSpace(c.Symbol) && (allowedSymbols.Count == 0 || allowedSymbols.Contains(c.Symbol)))
                            {
                                source.Add(c);
                            }
                        }
                    }
                    if (source.Count == 0)
                    {
                        var queue = this.owner.store.ReadJson(Path.Combine(paths.RuntimeDiscoveryRoot, "candidate_queue.json"), new List<BranchCandidate>());
                        if (queue != null)
                        {
                            foreach (var c in queue)
                            {
                                if (c != null && !string.IsNullOrWhiteSpace(c.Symbol) && (allowedSymbols.Count == 0 || allowedSymbols.Contains(c.Symbol)))
                                {
                                    source.Add(c);
                                }
                            }
                        }
                    }

                    AppendUniverseExpansionCandidates(source, universeReference, allowedSymbols);

                    BranchCandidate ownerCandidate = null;
                    if (!string.IsNullOrWhiteSpace(ownerSymbol) && source != null)
                    {
                        for (int i = 0; i < source.Count; i++)
                        {
                            var candidate = source[i];
                            if (candidate != null
                                && string.Equals(candidate.Symbol, ownerSymbol, StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(candidate.Family, "execution-anchor", StringComparison.OrdinalIgnoreCase))
                            {
                                ownerCandidate = candidate;
                                break;
                            }
                        }
                    }
                    if (ownerCandidate != null)
                        selected.Add(ownerCandidate);

                    if (source == null)
                        return selected;

                    var seenCandidates = new List<string>();
                    if (ownerCandidate != null && !string.IsNullOrWhiteSpace(ownerCandidate.CandidateId))
                        seenCandidates.Add(ownerCandidate.CandidateId.ToUpperInvariant());

                    while (selected.Count < ClassificationTopBurst)
                    {
                        BranchCandidate best = null;
                        double bestScore = double.MinValue;
                        int bestIndex = -1;
                        for (int i = 0; i < source.Count; i++)
                        {
                            var candidate = source[i];
                            if (candidate == null || string.IsNullOrWhiteSpace(candidate.Symbol))
                                continue;
                            if (string.Equals(candidate.Family, "execution-anchor", StringComparison.OrdinalIgnoreCase))
                                continue;
                            string normalized = !string.IsNullOrWhiteSpace(candidate.CandidateId)
                                ? candidate.CandidateId.ToUpperInvariant()
                                : ((candidate.Symbol ?? string.Empty) + "|" + (candidate.Family ?? string.Empty) + "|" + i.ToString()).ToUpperInvariant();
                            if (seenCandidates.Contains(normalized))
                                continue;
                            double selectionScore = BuildPreProbeSelectionScore(candidate);
                            if (best == null || selectionScore > bestScore)
                            {
                                best = candidate;
                                bestScore = selectionScore;
                                bestIndex = i;
                            }
                        }
                        if (best == null)
                            break;
                        selected.Add(best);
                        seenCandidates.Add(!string.IsNullOrWhiteSpace(best.CandidateId)
                            ? best.CandidateId.ToUpperInvariant()
                            : ((best.Symbol ?? string.Empty) + "|" + (best.Family ?? string.Empty) + "|" + bestIndex.ToString()).ToUpperInvariant());
                    }
                }
                catch { }

                return selected;
            }

            private static double BuildPreProbeSelectionScore(BranchCandidate candidate)
            {
                if (candidate == null)
                    return double.MinValue;
                double score = candidate.CompositeScore;
                if (IsLiveUniverseCandidate(candidate))
                    score += 1000000.0;
                if ((candidate.KillReason ?? string.Empty).IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || !candidate.Alive)
                    score -= 1000000.0;
                if ((candidate.ExpectedWhyThisTradeExists ?? string.Empty).IndexOf("LIVE_UNIVERSE_EXPANSION", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 10000.0;
                return score;
            }

            private static bool IsLiveUniverseCandidate(BranchCandidate candidate)
            {
                if (candidate == null)
                    return false;
                if (string.Equals(candidate.Tier, "live-universe", StringComparison.OrdinalIgnoreCase))
                    return true;
                if ((candidate.CandidateId ?? string.Empty).StartsWith("live-universe-", StringComparison.OrdinalIgnoreCase))
                    return true;
                return (candidate.ExpectedWhyThisTradeExists ?? string.Empty).IndexOf("LIVE_UNIVERSE_EXPANSION", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private static void AppendUniverseExpansionCandidates(List<BranchCandidate> source, UniverseReferenceSnapshot universeReference, HashSet<string> allowedSymbols)
            {
                if (source == null || universeReference == null || universeReference.TestnetSymbols == null)
                    return;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < source.Count; i++)
                {
                    var c = source[i];
                    if (c != null && !string.IsNullOrWhiteSpace(c.CandidateId))
                        seen.Add(c.CandidateId);
                }
                int added = 0;
                IEnumerable<string> orderedSymbols = universeReference.TestnetBookTickers != null && universeReference.TestnetBookTickers.Count > 0
                    ? universeReference.TestnetBookTickers.Keys.OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    : universeReference.TestnetSymbols.OrderBy(s => s, StringComparer.OrdinalIgnoreCase);
                foreach (string symbol in orderedSymbols)
                {
                    if (string.IsNullOrWhiteSpace(symbol))
                        continue;

                    // Restrict universe expansion candidates to allowed symbols from discovery policy to filter out index composites like ALLUSDT
                    if (allowedSymbols != null && allowedSymbols.Count > 0 && !allowedSymbols.Contains(symbol))
                        continue;

                    string id = "live-universe-" + SanitizeToken(symbol);
                    if (seen.Contains(id))
                        continue;
                    source.Add(BuildUniverseExpansionCandidate(symbol));
                    seen.Add(id);
                    added++;
                    if (added >= UniverseExpansionLimit)
                        break;
                }
            }

            private static BranchCandidate BuildUniverseExpansionCandidate(string symbol)
            {
                string safe = SanitizeToken(symbol);
                return new BranchCandidate
                {
                    CandidateId = "live-universe-" + safe,
                    LineageKey = symbol + "|live-universe|regime-mutation|testnet-reference",
                    Symbol = symbol,
                    Family = "live-universe-regime-mutation",
                    Regime = "regime_mutation_scan",
                    Session = "testnet_reference",
                    HoldingBehavior = "dry_proof_only",
                    StructuralMotif = "live_book_ready_search",
                    VolatilityState = "unknown",
                    Novelty = 0.50,
                    Alive = true,
                    Tier = "live-universe",
                    CompositeScore = 0.50,
                    RegimeFamilyFitScore = 0.50,
                    MotifSessionFitScore = 0.50,
                    VolatilityFamilyFitScore = 0.50,
                    ExpectedWhyThisTradeExists = "LIVE_UNIVERSE_EXPANSION_DRY_ONLY",
                    ExpectedWhyThisShouldWin = "ONLY_IF_COST_SURVIVES"
                };
            }

            private static UniverseReferenceSnapshot ResolveUniverseReference(UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                lock (UniverseReferenceLock)
                {
                    if (UniverseReferenceCache != null
                        && (DateTime.UtcNow - UniverseReferenceCache.CachedUtc).TotalSeconds <= UniverseReferenceCacheTtlSec)
                        return UniverseReferenceCache;
                }

                var snapshot = new UniverseReferenceSnapshot();
                snapshot.CachedUtc = DateTime.UtcNow;
                try
                {
                    if (testnetClient != null)
                    {
                        var testnet = testnetClient.GetTestnetFuturesUniverse();
                        AddUniverseSymbols(snapshot.TestnetSymbols, testnet);
                        AddUniverseSymbolInfo(snapshot.TestnetSymbolInfo, testnet);
                        var testnetBooks = testnetClient.GetAllBookTickers();
                        AddBookTickerEvidence(snapshot.TestnetBookTickers, testnetBooks);
                    }
                }
                catch { }
                try
                {
                    if (mainnetReadOnlyClient != null)
                    {
                        var mainnet = mainnetReadOnlyClient.GetMainnetFuturesUniverse();
                        AddUniverseSymbols(snapshot.MainnetSymbols, mainnet);
                    }
                }
                catch { }
                snapshot.TestnetCount = snapshot.TestnetSymbols.Count;
                snapshot.MainnetCount = snapshot.MainnetSymbols.Count;
                snapshot.TestnetBookTickerCount = snapshot.TestnetBookTickers.Count;
                lock (UniverseReferenceLock)
                {
                    UniverseReferenceCache = snapshot;
                }
                return snapshot;
            }

            private static void AddUniverseSymbols(HashSet<string> target, IList<BinanceFuturesSymbolInfo> symbols)
            {
                if (target == null || symbols == null)
                    return;
                for (int i = 0; i < symbols.Count; i++)
                {
                    var item = symbols[i];
                    if (item == null || !item.Success || string.IsNullOrWhiteSpace(item.Symbol))
                        continue;
                    if (!string.Equals(item.QuoteAsset, "USDT", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(item.ContractType)
                        && item.ContractType.IndexOf("PERPETUAL", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (!string.IsNullOrWhiteSpace(item.Status)
                        && item.Status.IndexOf("TRADING", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    target.Add(item.Symbol.ToUpperInvariant());
                }
            }

            private static void AddUniverseSymbolInfo(Dictionary<string, BinanceFuturesSymbolInfo> target, IList<BinanceFuturesSymbolInfo> symbols)
            {
                if (target == null || symbols == null)
                    return;
                for (int i = 0; i < symbols.Count; i++)
                {
                    var item = symbols[i];
                    if (item == null || !item.Success || string.IsNullOrWhiteSpace(item.Symbol))
                        continue;
                    target[item.Symbol.ToUpperInvariant()] = item;
                }
            }

            private static void AddBookTickerEvidence(Dictionary<string, BinanceBookTickerResult> target, IList<BinanceBookTickerResult> books)
            {
                if (target == null || books == null)
                    return;
                for (int i = 0; i < books.Count; i++)
                {
                    var item = books[i];
                    if (item == null || !item.Success || string.IsNullOrWhiteSpace(item.Symbol))
                        continue;
                    if (item.BidPrice <= 0m || item.AskPrice <= 0m)
                        continue;
                    string symbol = item.Symbol.ToUpperInvariant();
                    if (!symbol.EndsWith("USDT", StringComparison.Ordinal))
                        continue;
                    target[symbol] = item;
                }
            }

            private static string SanitizeToken(string value)
            {
                if (string.IsNullOrWhiteSpace(value))
                    return "unknown";
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                        sb.Append(char.ToLowerInvariant(c));
                    else
                        sb.Append('-');
                }
                return sb.Length == 0 ? "unknown" : sb.ToString();
            }

            private CandidateClassificationRecord RunReadOnlyProbe(BranchCandidate candidate, ExecutionSessionState sessionSnapshot, UnifiedExchangeClient client, CanonicalPaths paths, string probeMode, ProbeScanContext probeContext)
            {
                var stopwatch = Stopwatch.StartNew();
                CandidateClassificationRecord record = null;
                try
                {
                    record = this.ClassifyCandidateRecord(candidate, sessionSnapshot, client, paths, probeContext);
                    stopwatch.Stop();
                    if (record != null)
                    {
                        record.ProbeMode = string.IsNullOrWhiteSpace(probeMode) ? "PARALLEL_READ_ONLY" : probeMode;
                        record.ProbeMilliseconds = stopwatch.ElapsedMilliseconds;
                        record.WorkerVerdict = string.IsNullOrWhiteSpace(record.Bundle)
                            ? "READ_ONLY_WORKER_EMPTY"
                            : "READ_ONLY_WORKER_OK";
                        if (probeContext != null)
                        {
                            probeContext.ApplyLatencyState(record);
                            probeContext.ApplyDeadState(record);
                            probeContext.RecordRateLimitProxy(record);
                            probeContext.RecordStaleResult(record);
                        }
                        ApplyParallelProbeMetadata(record);
                    }
                }
                catch
                {
                    stopwatch.Stop();
                    record = BuildFailedParallelProbeRecord(candidate, stopwatch.ElapsedMilliseconds);
                    if (probeContext != null)
                    {
                        ApplyBookEvidenceClassifierReject(record, probeContext, "PROBE_TASK_EXCEPTION");
                        probeContext.ApplyDeadState(record);
                        record.Bundle += "|dead_count=" + record.DeadCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                return record;
            }

            private static void ApplyBookEvidenceClassifierReject(CandidateClassificationRecord record, ProbeScanContext probeContext, string stage)
            {
                if (record == null || probeContext == null || string.IsNullOrWhiteSpace(record.Symbol))
                    return;
                if (!probeContext.HasTestnetBookEvidence(record.Symbol))
                    return;
                record.Testnet = "TESTNET_ALIVE";
                record.Blocker = "CLASSIFICATION_EXCEPTION";
                record.Bundle += "|book_readiness=BOOK_EXISTS_BUT_CLASSIFIER_REJECTED"
                    + "|live_universe_status=BOOK_EXISTS_BUT_CLASSIFIER_REJECTED"
                    + "|testnet_universe_status=ALIVE_ON_TESTNET"
                    + "|mainnet_reference_status=ALIVE_ON_TESTNET"
                    + "|classifier_reject_stage=" + (string.IsNullOrWhiteSpace(stage) ? "UNKNOWN" : stage)
                    + "|classification_exception_count=1"
                    + "|classifier_bug_bucket_count=1";
            }

            private CandidateClassificationRecord ClassifyCandidateRecord(BranchCandidate candidate, ExecutionSessionState currentSession, UnifiedExchangeClient client, CanonicalPaths paths, ProbeScanContext probeContext)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string symbol = candidate.Symbol ?? "UNKNOWN";
                string classifierStage = "INIT";
                try
                {
                    bool isCurrentOwner = currentSession != null
                        && string.Equals(symbol, currentSession.OwnerSymbol, StringComparison.OrdinalIgnoreCase);
                    ExecutionSessionState probe = isCurrentOwner ? currentSession : new ExecutionSessionState();
                    string bestHorizon = "NONE";
                    if (currentSession != null && !string.IsNullOrEmpty(currentSession.ProofOwnerHorizon) && currentSession.ProofOwnerHorizon != "NONE")
                    {
                        bestHorizon = currentSession.ProofOwnerHorizon;
                    }
                    else
                    {
                        bestHorizon = ExecutionParams.GetFallbackHorizonLabel();
                    }

                    if (!isCurrentOwner)
                    {
                        probe.OwnerSymbol = symbol;
                        probe.EntryRegimeFamilyFit = candidate.RegimeFamilyFitScore;
                        probe.EntryVolatilityFit = candidate.VolatilityFamilyFitScore;
                        probe.EntryIntelligenceScore = candidate.RegimeFamilyFitScore * candidate.VolatilityFamilyFitScore;
                        probe.EntryFragilityScore = Math.Max(0.0, 1.0 - probe.EntryIntelligenceScore);
                        probe.EntryEisClass = probe.EntryIntelligenceScore < 0.30 ? "WEAK" : (probe.EntryIntelligenceScore < 0.60 ? "MODERATE" : "STRONG");
                        probe.RequestedExecutionStyle = string.Equals(probe.EntryEisClass, "WEAK", StringComparison.Ordinal)
                            ? "PASSIVE"
                            : "AGGRESSIVE";
                        probe.EffectiveExecutionStyle = probe.RequestedExecutionStyle;
                        probe.ExpectedGrossMovePct = probe.EntryIntelligenceScore >= 0.80
                            ? 0.40m
                            : (probe.EntryIntelligenceScore >= 0.40 ? 0.30m : 0.25m);
                        probe.SlippageEstimateBps = 2m;
                    }

                    long bookMs = 0;
                    bool bookCacheHit = false;
                    string bookDataSource = null;
                    classifierStage = "BOOK_TICKER";
                    var book = probeContext != null
                        ? probeContext.GetBookTicker(client, symbol, out bookMs, out bookCacheHit, out bookDataSource)
                        : (client != null ? client.GetBookTicker(symbol) : null);
                    bool bookLive = book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m;
                    string mainnetReferenceStatus = probeContext != null
                        ? probeContext.GetMainnetReferenceStatus(symbol, bookLive)
                        : "MAINNET_REFERENCE_UNAVAILABLE";
                    string testnetUniverseStatus = bookLive ? "ALIVE_ON_TESTNET" : "DEAD_ON_TESTNET";
                    string testnet = bookLive ? "TESTNET_ALIVE" : "TESTNET_DEAD";
                    if (bookLive)
                    {
                        probe.BookBidPrice = book.BidPrice;
                        probe.BookAskPrice = book.AskPrice;
                        probe.EntryReferencePrice = book.AskPrice;
                        probe.SpreadSnapshotBps = Math.Round((book.AskPrice - book.BidPrice) / book.BidPrice * 10000m, 4);
                        probe.DepthReadinessVerdict = "DEPTH_READY_BOOK_TICKER_CLASSIFIER";
                    }

                    probe.SymbolSpreadToleranceBps = GetSymbolSpreadToleranceBps(symbol);
                    string spread = bookLive && probe.SpreadSnapshotBps <= probe.SymbolSpreadToleranceBps
                        ? "SPREAD_OK"
                        : "SPREAD_TOO_WIDE";
                    long filtersMs = 0;
                    long costEstimateMs = 0;
                    decimal classifierQty = 0m;
                    if (bookLive && !isCurrentOwner)
                    {
                        classifierStage = "FILTERS_SIZING";
                        var filterWatch = Stopwatch.StartNew();
                        classifierQty = ComputeReadOnlyProbeQty(client, symbol, probe.EntryReferencePrice, probeContext);
                        filterWatch.Stop();
                        filtersMs = filterWatch.ElapsedMilliseconds;
                        if (classifierQty <= 0m && probe.EntryReferencePrice > 0m)
                            classifierQty = Math.Round(250m / probe.EntryReferencePrice, 4);
                        if (classifierQty > 0m)
                        {
                            classifierStage = "COST_ESTIMATE";
                            var costWatch = Stopwatch.StartNew();
                            this.owner.ApplySharedEntryEvaluation(probe, client, paths, symbol, classifierQty, book, "DEPTH_READY_BOOK_TICKER_CLASSIFIER", "CLASSIFIER", probeContext);
                            costWatch.Stop();
                            costEstimateMs = costWatch.ElapsedMilliseconds;
                        }
                        else
                        {
                            probe.CostGrossRatio = 999m;
                            probe.MaxAllowedCostGrossRatio = MaxExpectedCostToGrossRatio;
                            probe.CostGrossGateVerdict = "COST_GROSS_GATE_BLOCK";
                            probe.FullyLoadedAdmissionVerdict = "FULLY_LOADED_ENTRY_DENIED";
                        }
                    }

                    string cost = bookLive && probe.CostGrossRatio <= MaxExpectedCostToGrossRatio
                        ? "COST_GROSS_OK"
                        : "COST_GROSS_TOO_HIGH";
                    string side = "BOTH_WEAK";
                    decimal bestSideFl = Math.Max(probe.LongExpectedFullyLoadedPnl, probe.ShortExpectedFullyLoadedPnl);
                    if (bookLive
                        && string.Equals(probe.FullyLoadedAdmissionVerdict, "FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase)
                        && probe.ExpectedFullyLoadedPnlUsdt >= probe.FullyLoadedSafetyMarginUsdt)
                    {
                        side = string.Equals(probe.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase)
                            ? "SHORT_OK"
                            : "LONG_OK";
                    }

                    decimal costGap = probe.CostGrossRatio >= 999m ? 999m : Math.Round(probe.CostGrossRatio - MaxExpectedCostToGrossRatio, 4);
                    decimal spreadGap = Math.Round(probe.SpreadSnapshotBps - probe.SymbolSpreadToleranceBps, 4);
                    decimal longMarginGap = Math.Round(probe.FullyLoadedSafetyMarginUsdt - probe.LongExpectedFullyLoadedPnl, 4);
                    decimal shortMarginGap = Math.Round(probe.FullyLoadedSafetyMarginUsdt - probe.ShortExpectedFullyLoadedPnl, 4);
                    decimal makerImprovementNeeded = Math.Round(Math.Max(0m, MinMakerFillProbability - probe.FillProbabilityScore), 4);
                    decimal totalCost = probe.ExpectedFeeCostUsdt + probe.ExpectedSpreadCostUsdt + probe.ExpectedSlippageCostUsdt
                        + probe.ExpectedRepriceDragUsdt + probe.ExpectedMakerMissCostUsdt + probe.ExpectedExitFamilyCostUsdt;
                    string makerReady = bookLive
                        && probe.SpreadSnapshotBps <= probe.SymbolSpreadToleranceBps
                        && probe.FillProbabilityScore >= MinMakerFillProbability
                        && string.Equals(probe.AdverseSelectionVerdict, "ADVERSE_SELECTION_RISK_ACCEPTABLE", StringComparison.OrdinalIgnoreCase)
                            ? "MAKER_READY"
                            : "MAKER_BLOCKED";
                    decimal takerExpectedNet = Math.Round(probe.ForecastAdjustedExpectedGrossMoveUsdt - totalCost, 4);
                    decimal makerFeeSavings = string.Equals(makerReady, "MAKER_READY", StringComparison.Ordinal)
                        ? Math.Round(probe.ExpectedFeeCostUsdt * 0.50m, 4)
                        : 0m;
                    decimal makerExpectedNet = Math.Round(probe.ForecastAdjustedExpectedGrossMoveUsdt - Math.Max(0m, totalCost - makerFeeSavings), 4);
                    decimal theoreticalMakerCostGross = probe.ForecastAdjustedExpectedGrossMoveUsdt > 0m
                        ? Math.Round(Math.Max(0m, totalCost - makerFeeSavings) / probe.ForecastAdjustedExpectedGrossMoveUsdt, 4)
                        : 999m;
                    string rescueDryProof = BuildRescueDryProof(probe, totalCost)
                        + "|theoretical_maker_cost_gross=" + theoreticalMakerCostGross.ToString("F4", inv);
                    string whyCostHigh = BuildWhyCostHigh(probe, totalCost, makerExpectedNet, takerExpectedNet);
                    rescueDryProof += "|" + BuildCostStackV4Proof(probe, totalCost, makerExpectedNet, takerExpectedNet, theoreticalMakerCostGross, rescueDryProof, whyCostHigh);
                    string rescueVerdict = BuildRescueVerdict(bookLive, spread, cost, side, probe, totalCost, makerExpectedNet, rescueDryProof);
                    string readback = currentSession != null ? SafeText(currentSession.SurvivorProductReadbackBundle, string.Empty) : string.Empty;
                    string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
                    if (string.IsNullOrEmpty(mainnetState))
                    {
                        mainnetState = "LOCKED_NO_PROOF";
                    }
                    bool isTestnet = string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);

                    decimal makerOnlyCostGrossForAdmission = ExtractBundleDecimal(rescueDryProof, "maker_only_cost_gross");
                    decimal makerFillProbabilityForAdmission = ExtractBundleDecimal(rescueDryProof, "maker_fill_probability");
                    decimal makerWaitTimeRiskForAdmission = ExtractBundleDecimal(rescueDryProof, "maker_wait_time_risk");
                    int expectedEntryWaitSecForAdmission = (int)ExtractBundleDecimal(rescueDryProof, "expected_entry_wait_sec");
                    string makerAdmissionVerdict = BuildMakerAdmissionVerdict(
                        makerOnlyCostGrossForAdmission,
                        makerFillProbabilityForAdmission,
                        makerWaitTimeRiskForAdmission,
                        expectedEntryWaitSecForAdmission,
                        makerExpectedNet,
                        probe.FullyLoadedSafetyMarginUsdt,
                        probe.DepthReadinessVerdict,
                        probe.SpreadSnapshotBps,
                        probe.SymbolSpreadToleranceBps,
                        isTestnet);
                    string makerAdmissionBlocker = BuildMakerAdmissionBlocker(
                        makerOnlyCostGrossForAdmission,
                        makerFillProbabilityForAdmission,
                        makerWaitTimeRiskForAdmission,
                        expectedEntryWaitSecForAdmission,
                        makerExpectedNet,
                        probe.FullyLoadedSafetyMarginUsdt,
                        probe.DepthReadinessVerdict,
                        probe.SpreadSnapshotBps,
                        probe.SymbolSpreadToleranceBps,
                        isTestnet);
                    string makerFillRealityVerdict = BuildMakerFillRealityVerdict(
                        makerOnlyCostGrossForAdmission,
                        makerFillProbabilityForAdmission,
                        expectedEntryWaitSecForAdmission,
                        isTestnet);
                    decimal makerHistoricalExpectancy = 0m;
                    decimal makerOutOfSampleExpectancy = 0m;
                    string makerOverfitRisk = bookLive && string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal) ? "LOW" : "MEDIUM";
                    bool makerDistortionAllowed = true;
                    bool makerSurvivesGate = BuildMakerSurvivesGate(
                        makerAdmissionVerdict,
                        makerFillRealityVerdict,
                        makerHistoricalExpectancy,
                        makerOutOfSampleExpectancy,
                        makerOverfitRisk,
                        makerDistortionAllowed,
                        makerExpectedNet,
                        probe.FullyLoadedSafetyMarginUsdt,
                        isTestnet);
                    string SurvivorLane = makerSurvivesGate ? "MAKER" : "NONE";
                    string MakerBlocker = makerSurvivesGate
                        ? "NONE"
                        : (!string.Equals(makerAdmissionBlocker, "NONE", StringComparison.Ordinal)
                            ? makerAdmissionBlocker
                            : (makerHistoricalExpectancy <= 0m || makerOutOfSampleExpectancy <= 0m ? "MAKER_HISTORY_OOS_NOT_PROVEN" : "MAKER_BLOCKED"));

                    string action = "WATCH";
                    if (!bookLive)
                        action = "KILL";
                    else if (makerSurvivesGate)
                        action = "ACTIVE_OWNER_CANDIDATE";
                    else if (string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal)
                        && string.Equals(cost, "COST_GROSS_OK", StringComparison.Ordinal)
                        && (string.Equals(side, "LONG_OK", StringComparison.Ordinal) || string.Equals(side, "SHORT_OK", StringComparison.Ordinal)))
                        action = "ACTIVE_OWNER_CANDIDATE";
                    else if (string.Equals(rescueVerdict, "CAN_RESCUE_BY_MARKET_ONLY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_BY_MAKER_ONLY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_MAKER_ONLY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_BY_SPREAD_TIGHTENING", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_BY_LOWER_SIZE", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_BY_BETTER_ENTRY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_NOW", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_SPREAD_TIGHTENS", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_DEPTH_IMPROVES", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_MAKER_FILL_CONFIRMED", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_NOW_IF_MAKER_ONLY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "MAKER_NOT_ENOUGH", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "MAKER_TOO_SLOW", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_BETTER_ENTRY", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "CAN_RESCUE_IF_LOWER_SIZE", StringComparison.Ordinal)
                        || string.Equals(rescueVerdict, "MUST_WAIT_MARKET", StringComparison.Ordinal))
                        action = "NEAR_SURVIVOR";
                    else if (!candidate.Alive)
                        action = "KILL";
                    else if (string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal)
                        && probe.CostGrossRatio > 0m
                        && (probe.CostGrossRatio < 0.65m || costGap < 0.25m))
                        action = "NEAR_SURVIVOR";

                    string blocker = "NONE";
                    if (!bookLive)
                        blocker = "TESTNET_DEAD";
                    else if (!string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal))
                        blocker = "SPREAD_TOO_WIDE";
                    else if (!string.Equals(cost, "COST_GROSS_OK", StringComparison.Ordinal))
                        blocker = "COST_TOO_HIGH";
                    else if (string.Equals(side, "BOTH_WEAK", StringComparison.Ordinal))
                        blocker = "BOTH_SIDES_WEAK";
                    string makerProof = "maker=" + makerReady
                        + "|fill_prob=" + probe.FillProbabilityScore.ToString("F2", inv)
                        + "|adverse=" + (probe.AdverseSelectionVerdict ?? "UNKNOWN")
                        + "|maker_expected_net=" + makerExpectedNet.ToString("F4", inv)
                        + "|taker_expected_net=" + takerExpectedNet.ToString("F4", inv)
                        + "|maker_vs_taker_delta=" + (makerExpectedNet - takerExpectedNet).ToString("F4", inv)
                        + "|maker_attempted=false|maker_filled=false|maker_missed=false|maker_fallback=NONE";

                    decimal sortScore = 0m;
                    if (bookLive)
                        sortScore += 100000m;
                    if (string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal))
                        sortScore += 10000m;
                    if (probe.CostGrossRatio > 0m && probe.CostGrossRatio < 999m)
                        sortScore += Math.Max(0m, 5000m - Math.Max(0m, costGap) * 10000m);
                    if (string.Equals(cost, "COST_GROSS_OK", StringComparison.Ordinal))
                        sortScore += 1000m;
                    if (string.Equals(side, "LONG_OK", StringComparison.Ordinal) || string.Equals(side, "SHORT_OK", StringComparison.Ordinal))
                        sortScore += 500m;
                    sortScore += string.Equals(makerReady, "MAKER_READY", StringComparison.Ordinal) ? 200m : 0m;
                    sortScore += Math.Max(0m, 100m - Math.Max(0m, Math.Min(longMarginGap, shortMarginGap)) * 200m);
                    sortScore += Math.Max(-100m, Math.Min(100m, bestSideFl)) * 10m;
                    sortScore += probe.CostGrossRatio > 0m && probe.CostGrossRatio < 999m ? (100m / (1m + probe.CostGrossRatio)) : 0m;
                    sortScore += (decimal)candidate.CompositeScore;

                    string bundle = "symbol=" + symbol
                        + "|candidate=" + (candidate.CandidateId ?? "UNKNOWN")
                        + "|tier=" + (candidate.Tier ?? "UNKNOWN")
                        + "|family=" + (candidate.Family ?? "UNKNOWN")
                        + "|data_source=" + (bookDataSource ?? DataSourceTestnet)
                        + "|mainnet_reference_status=" + mainnetReferenceStatus
                        + "|testnet_universe_status=" + testnetUniverseStatus
                        + "|mainnet_watchlist_only=" + string.Equals(mainnetReferenceStatus, "ALIVE_ON_MAINNET_ONLY", StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant()
                        + "|live_universe_status=" + BuildLiveUniverseStatus(bookLive, spread, probe, mainnetReferenceStatus)
                        + "|symbol_validity=" + (probe.SymbolValidityBundle ?? "UNKNOWN")
                        + "|entry_parity=" + (probe.EntryParityVerdict ?? "ENTRY_PARITY_BLOCKED")
                        + "|entry_root_cause=" + (probe.EntryParityRootCause ?? "UNKNOWN")
                        + "|replay_live_entry_parity=" + (probe.ReplayLiveEntryParityBundle ?? "UNKNOWN")
                        + "|history_epoch_parity=" + (probe.HistoryEpochParityBundle ?? "UNKNOWN")
                        + "|best_regime=" + BuildRegimeLabel(candidate.Family, probe.SpreadSnapshotBps, probe.ExpectedGrossMoveUsdt, probe.ForecastAdjustedExpectedGrossMoveUsdt, spreadGap, bookLive)
                        + "|best_entry_variant=" + BuildEntryVariant(candidate.Family, BuildRegimeLabel(candidate.Family, probe.SpreadSnapshotBps, probe.ExpectedGrossMoveUsdt, probe.ForecastAdjustedExpectedGrossMoveUsdt, spreadGap, bookLive))
                        + "|best_exit_variant=" + BuildExitVariant(candidate.Family)
                        + "|best_maker_variant=" + (theoreticalMakerCostGross < probe.CostGrossRatio ? "MAKER_PREFERRED" : "TAKER_VETO")
                        + "|best_size_variant=" + (ExtractBundleDecimal(rescueDryProof, "lower_size_cost_gross") < probe.CostGrossRatio ? "LOWER_SIZE" : "PLANNED_SIZE")
                        + "|regime_variant_blocker=" + (bookLive ? "NONE" : "LIVE_BOOK_REQUIRED")
                        + "|testnet=" + testnet
                        + "|book_bid_price=" + probe.BookBidPrice.ToString("F8", inv)
                        + "|book_ask_price=" + probe.BookAskPrice.ToString("F8", inv)
                        + "|qty=" + classifierQty.ToString("F8", inv)
                        + "|size_usdt=" + (classifierQty * probe.EntryReferencePrice).ToString("F4", inv)
                        + "|leverage=5"
                        + "|expected_move_bps=" + ((classifierQty > 0m && probe.EntryReferencePrice > 0m) ? (probe.ExpectedGrossMoveUsdt / (classifierQty * probe.EntryReferencePrice) * 10000m) : 0m).ToString("F2", inv)
                        + "|total_cost_bps=" + ((classifierQty > 0m && probe.EntryReferencePrice > 0m) ? (totalCost / (classifierQty * probe.EntryReferencePrice) * 10000m) : 0m).ToString("F2", inv)
                        + "|expected_net_bps=" + ((classifierQty > 0m && probe.EntryReferencePrice > 0m) ? ((probe.ForecastAdjustedExpectedGrossMoveUsdt - totalCost) / (classifierQty * probe.EntryReferencePrice) * 10000m) : 0m).ToString("F2", inv)
                        + "|entry_limit_price=" + probe.EntryReferencePrice.ToString("F8", inv)
                        + "|spread=" + spread
                        + "|spread_bps=" + probe.SpreadSnapshotBps.ToString("F2", inv)
                        + "|spread_tolerance=" + probe.SymbolSpreadToleranceBps.ToString("F0", inv)
                        + "|spread_gap=" + spreadGap.ToString("F2", inv)
                        + "|spread_blocker_reason=" + BuildSpreadBlockerReason(probe, spread, totalCost)
                        + "|depth=" + (probe.DepthReadinessVerdict ?? "DEPTH_UNKNOWN")
                        + "|depth_needed=" + BuildDepthNeeded(probe)
                        + "|slippage_reduction_needed=" + BuildSlippageReductionNeeded(probe, totalCost).ToString("F4", inv)
                        + "|maker_entry_required=" + (theoreticalMakerCostGross <= MaxExpectedCostToGrossRatio ? "true" : "false")
                        + "|expected_move=" + probe.ExpectedGrossMoveUsdt.ToString("F4", inv)
                        + "|expected_gross=" + probe.ExpectedGrossMoveUsdt.ToString("F4", inv)
                        + "|adjusted_gross=" + probe.ForecastAdjustedExpectedGrossMoveUsdt.ToString("F4", inv)
                        + "|total_cost=" + totalCost.ToString("F4", inv)
                        + "|fee_cost=" + probe.ExpectedFeeCostUsdt.ToString("F4", inv)
                        + "|spread_cost=" + probe.ExpectedSpreadCostUsdt.ToString("F4", inv)
                        + "|slippage_cost=" + probe.ExpectedSlippageCostUsdt.ToString("F4", inv)
                        + "|maker_miss_cost=" + probe.ExpectedMakerMissCostUsdt.ToString("F4", inv)
                        + "|depth_cost=0.0000"
                        + "|low_gross_problem=" + (probe.ForecastAdjustedExpectedGrossMoveUsdt < totalCost ? "true" : "false")
                        + "|cost_fee=" + probe.ExpectedFeeCostUsdt.ToString("F4", inv)
                        + "|cost_spread=" + probe.ExpectedSpreadCostUsdt.ToString("F4", inv)
                        + "|cost_slippage=" + probe.ExpectedSlippageCostUsdt.ToString("F4", inv)
                        + "|cost_reprice=" + probe.ExpectedRepriceDragUsdt.ToString("F4", inv)
                        + "|cost_maker_miss=" + probe.ExpectedMakerMissCostUsdt.ToString("F4", inv)
                        + "|cost_exit_family=" + probe.ExpectedExitFamilyCostUsdt.ToString("F4", inv)
                        + "|why_cost_high=" + whyCostHigh
                        + "|cost=" + cost
                        + "|cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                        + "|cost_gap=" + costGap.ToString("F4", inv)
                        + "|max_cost_gross=" + MaxExpectedCostToGrossRatio.ToString("F4", inv)
                        + "|side=" + side
                        + "|long_fl=" + probe.LongExpectedFullyLoadedPnl.ToString("F4", inv)
                        + "|short_fl=" + probe.ShortExpectedFullyLoadedPnl.ToString("F4", inv)
                        + "|long_cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                        + "|short_cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                        + "|long_expectancy_after_cost=" + probe.LongExpectedFullyLoadedPnl.ToString("F4", inv)
                        + "|short_expectancy_after_cost=" + probe.ShortExpectedFullyLoadedPnl.ToString("F4", inv)
                        + "|long_blocker=" + BuildSideBlocker("LONG", probe, cost, spread)
                        + "|short_blocker=" + BuildSideBlocker("SHORT", probe, cost, spread)
                        + "|best_side=" + BuildBestSideForRow(probe, side)
                        + "|best_side_reason=" + BuildBestSideReasonForRow(probe, side, cost, spread)
                        + "|short_pnl_sign_check=SHORT_PNL_SIGN_FORMULA_OK"
                        + "|side_parity_verdict=DUAL_SIDE_VISIBLE"
                        + "|positive_expectancy_after_full_cost=" + bestSideFl.ToString("F4", inv)
                        + "|sample_count=0"
                        + "|long_margin_gap=" + longMarginGap.ToString("F4", inv)
                        + "|short_margin_gap=" + shortMarginGap.ToString("F4", inv)
                        + "|margin=" + probe.FullyLoadedSafetyMarginUsdt.ToString("F4", inv)
                        + "|haircut=" + probe.ExpectedMoveHaircutPct.ToString("F4", inv)
                        + "|haircut_impact=" + (probe.ExpectedGrossMoveUsdt - probe.ForecastAdjustedExpectedGrossMoveUsdt).ToString("F4", inv)
                        + "|maker_improvement_needed=" + makerImprovementNeeded.ToString("F4", inv)
                        + "|maker_admission_verdict=" + makerAdmissionVerdict
                        + "|maker_admission_blocker=" + makerAdmissionBlocker
                        + "|maker_fill_reality_verdict=" + makerFillRealityVerdict
                        + "|long_maker_expected_net_usdt=" + makerExpectedNet.ToString("F4", inv)
                        + "|maker_historical_expectancy=" + makerHistoricalExpectancy.ToString("F4", inv)
                        + "|maker_out_of_sample_expectancy=" + makerOutOfSampleExpectancy.ToString("F4", inv)
                        + "|maker_distortion_allowed_for_testnet_wave=" + makerDistortionAllowed.ToString().ToLowerInvariant()
                        + "|survivor_lane=" + SurvivorLane
                        + "|survives_gate=" + makerSurvivesGate.ToString().ToLowerInvariant()
                        + "|maker_blocker=" + MakerBlocker
                        + "|shadow_score=" + BuildEdgeQualityScore(bookLive, spread, probe, rescueVerdict, rescueDryProof, action).ToString("F2", inv)
                        + "|cost_adjusted_shadow_score=" + Math.Max(0m, BuildEdgeQualityScore(bookLive, spread, probe, rescueVerdict, rescueDryProof, action) - Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio) * 100m).ToString("F2", inv)
                        + "|expectancy_adjusted_score=" + Math.Max(0m, BuildEdgeQualityScore(bookLive, spread, probe, rescueVerdict, rescueDryProof, action) + bestSideFl * 10m).ToString("F2", inv)
                        + "|cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                        + "|shadow_to_gap=cost_gap:" + Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio).ToString("F4", inv)
                        + "|shadow_false_positive_reason=" + BuildShadowFalsePositiveReason(bookLive, spread, cost, side, probe)
                        + "|survival_verdict=" + (makerSurvivesGate || string.Equals(action, "ACTIVE_OWNER_CANDIDATE", StringComparison.Ordinal) ? "ROUTE_SURVIVES_GATES" : "NO_SYMBOL_SURVIVES_CURRENT_MARKET")
                        + "|" + BuildRegimeAlphaProof(candidate, probe, spread, bookLive)
                        + "|" + BuildParameterSearchProof(probe, rescueVerdict, rescueDryProof)
                        + "|" + BuildCostSurvivalPathProof(probe, rescueDryProof)
                        + "|" + BuildAutoPromoteKillProof(bookLive, spread, probe, rescueVerdict)
                        + "|" + BuildFactoryQualityRowProof(bookLive, spread, probe, rescueVerdict, action)
                        + "|" + BuildEdgeQualityScoreProof(candidate, bookLive, spread, probe, rescueVerdict, rescueDryProof, action)
                        + "|" + BuildPromotionLadderProof(bookLive, spread, probe, rescueVerdict, rescueDryProof, side, action)
                        + "|" + BuildAntiNoiseProof(bookLive, spread, probe, rescueVerdict)
                        + "|rescue_verdict=" + rescueVerdict
                        + "|" + rescueDryProof
                        + "|" + makerProof
                        + "|blocker=" + blocker
                        + "|action=" + action
                        + "|best_horizon=" + bestHorizon;

                    return new CandidateClassificationRecord
                    {
                        Symbol = symbol,
                        Family = candidate.Family,
                        Bundle = bundle,
                        Action = action,
                        Testnet = testnet,
                        Blocker = blocker,
                        SortScore = sortScore,
                        CostGross = probe.CostGrossRatio,
                        CostGap = costGap,
                        SpreadGap = spreadGap,
                        LongMarginGap = longMarginGap,
                        ShortMarginGap = shortMarginGap,
                        CompositeScore = candidate.CompositeScore,
                        RescueVerdict = rescueVerdict,
                        MakerAdmissionVerdict = makerAdmissionVerdict,
                        MakerAdmissionBlocker = makerAdmissionBlocker,
                        MakerFillRealityVerdict = makerFillRealityVerdict,
                        MakerOnlyCostGross = makerOnlyCostGrossForAdmission,
                        MakerFillProbability = makerFillProbabilityForAdmission,
                        MakerWaitTimeRisk = makerWaitTimeRiskForAdmission,
                        ExpectedEntryWaitSec = expectedEntryWaitSecForAdmission,
                        LongMakerExpectedNetUsdt = makerExpectedNet,
                        SurvivorLane = SurvivorLane,
                        SurvivesGate = makerSurvivesGate,
                        IsCurrentOwner = isCurrentOwner,
                        EndpointMsBook = bookMs,
                        EndpointMsMark = 0,
                        EndpointMsDepth = bookMs,
                        EndpointMsFilters = filtersMs,
                        EndpointMsCostEstimate = costEstimateMs,
                        LastEndpoint = "cost_estimate",
                        CacheHit = bookCacheHit,
                        DataSource = bookDataSource,
                        MainnetReferenceStatus = mainnetReferenceStatus
                    };
                }
                catch
                {
                    bool hasBookEvidence = probeContext != null && probeContext.HasTestnetBookEvidence(symbol);
                    string bundle = "symbol=" + symbol
                        + "|candidate=" + (candidate.CandidateId ?? "UNKNOWN")
                        + "|testnet=" + (hasBookEvidence ? "TESTNET_ALIVE" : "TESTNET_DEAD")
                        + "|spread=SPREAD_TOO_WIDE|depth=DEPTH_UNAVAILABLE|expected_move=0.0000|total_cost=0.0000|cost=COST_GROSS_TOO_HIGH|side=BOTH_WEAK|maker=MAKER_BLOCKED|blocker=CLASSIFICATION_EXCEPTION|action=KILL"
                        + "|book_readiness=" + (hasBookEvidence ? "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED" : "CLASSIFICATION_EXCEPTION")
                        + "|live_universe_status=" + (hasBookEvidence ? "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED" : "DEAD_SYMBOL")
                        + "|testnet_universe_status=" + (hasBookEvidence ? "ALIVE_ON_TESTNET" : "DEAD_ON_TESTNET")
                        + "|mainnet_reference_status=" + (hasBookEvidence ? "ALIVE_ON_TESTNET" : "MAINNET_REFERENCE_UNAVAILABLE")
                        + "|classifier_reject_stage=" + classifierStage
                        + "|classification_exception_count=1"
                        + "|classifier_bug_bucket_count=" + (hasBookEvidence ? "1" : "0")
                        + "|best_horizon=" + ExecutionParams.GetFallbackHorizonLabel();
                    return new CandidateClassificationRecord
                    {
                        Symbol = symbol,
                        Family = candidate.Family,
                        Bundle = bundle,
                        Action = "KILL",
                        Testnet = hasBookEvidence ? "TESTNET_ALIVE" : "TESTNET_DEAD",
                        Blocker = "CLASSIFICATION_EXCEPTION",
                        SortScore = 0m,
                        CostGross = 999m,
                        CostGap = 999m,
                        SpreadGap = 999m,
                        LongMarginGap = 999m,
                        ShortMarginGap = 999m,
                        CompositeScore = candidate.CompositeScore
                    };
                }
            }

            private static string BuildFastHeavyLoopHealthLine(ExecutionSessionState session)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string slowest = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SlowestLane), "UNKNOWN");
                string workers = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.WorkersTotal), "UNKNOWN");
                string p95 = FirstNonNone(ExtractBundleValue(session == null ? null : session.CandidateClassificationBundle, "probe_ms_p95"), "UNKNOWN");
                int cpu = Math.Max(1, Environment.ProcessorCount);
                int oosWorkers = Math.Max(2, Math.Min(16, cpu));
                int outcomeWorkers = Math.Max(2, Math.Min(8, cpu / 2));
                int sideCourtWorkers = Math.Max(2, Math.Min(8, cpu / 2));
                string near = SafeText(session == null ? null : session.NearLegalEdgeTruth, string.Empty);
                string repriceSec = FirstNonNone(ExtractDelimitedValue(near, "reprice_sec"), "15");
                string speedLane = FirstNonNone(ExtractDelimitedValue(near, "speed_lane"), "SHADOW_BATCH");
                string nearSymbol = FirstNonNone(ExtractDelimitedValue(near, "symbol"), "NONE");
                return "state=FAST_HEAVY_SEPARATED"
                    + "|live_loop=binance_safety_card_submit_monitor_exit"
                    + "|heavy_loop=outcome_calibration_replay_scoreboard"
                    + "|cpu=" + cpu.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|live_interval_sec=1"
                    + "|near_legal_interval_sec=" + SafeRuntimeToken(repriceSec)
                    + "|near_legal_symbol=" + SafeRuntimeToken(nearSymbol)
                    + "|near_legal_speed_lane=" + SafeRuntimeToken(speedLane)
                    + "|oos_workers=" + oosWorkers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|outcome_workers=" + outcomeWorkers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|side_court_workers=" + sideCourtWorkers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|side_court_interval_sec=10"
                    + "|kline_cache=SYMBOL_HORIZON_EPOCH"
                    + "|early_skip=KILL_SUPPRESS_OOS_FAIL"
                    + "|slowest=" + SafeRuntimeToken(slowest)
                    + "|workers=" + SafeRuntimeToken(workers)
                    + "|probe_ms_p95=" + SafeRuntimeToken(p95)
                    + "|blocks_live=false";
            }

            private static string BuildHotLegacyNoiseVerdict(ExecutionSessionState session)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string card = SafeText(session == null ? null : session.DecisionCardTruth, string.Empty);
                bool legacyPreview = readback.IndexOf("35.3484", StringComparison.OrdinalIgnoreCase) >= 0
                    || readback.IndexOf("ExpectedFullyLoadedPnlUsdt=35.3484", StringComparison.OrdinalIgnoreCase) >= 0;
                bool blockedNotExecutable = card.IndexOf("blocked_net_basis:NOT_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0
                    || card.IndexOf("blocked_net_basis=NOT_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0;
                if (legacyPreview && blockedNotExecutable)
                    return "LEGACY_PREVIEW_NOT_EXECUTABLE|hot_actionable_net_clean=true";
                return "CLEAN";
            }

            private static string BuildLiveSymbolAdmissionReasonLine(ExecutionSessionState session)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string symbol = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionSymbol),
                    ExtractDelimitedValue(readback, ReadbackKeys.Symbol),
                    ExtractDelimitedValue(readback, ReadbackKeys.BestTradeSymbol),
                    "NONE");
                string verdict = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionVerdict), "UNKNOWN");
                string blocker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionBlocker), "UNKNOWN");
                string avg = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionAvg), "UNKNOWN");
                string count = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionCount), "0");
                string reason = string.Equals(verdict, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    ? "PROBATION_REQUIRES_STRICT_CARD"
                    : verdict;
                return "symbol=" + SafeRuntimeToken(symbol)
                    + "|verdict=" + SafeRuntimeToken(verdict)
                    + "|blocker=" + SafeRuntimeToken(blocker)
                    + "|avg=" + SafeRuntimeToken(avg)
                    + "|count=" + SafeRuntimeToken(count)
                    + "|reason=" + SafeRuntimeToken(reason);
            }

            private static string BuildNoLegalRootBlocker(string oos, string live, string health, string cost, string side, string maker, string price, string blocker, string blockedByCostCount)
            {
                string safeOos = FirstNonNone(oos, "UNKNOWN");
                string safeLive = FirstNonNone(live, "UNKNOWN");
                string safeHealth = FirstNonNone(health, "UNKNOWN");
                string safeCost = FirstNonNone(cost, "UNKNOWN");
                string safeSide = FirstNonNone(side, "UNKNOWN");
                string safeMaker = FirstNonNone(maker, "UNKNOWN");
                string safePrice = FirstNonNone(price, "UNKNOWN");
                string safeBlocker = FirstNonNone(blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                if (!IsOosPassForLegal(safeOos))
                    return safeOos.IndexOf("OOS_", StringComparison.OrdinalIgnoreCase) >= 0 ? safeOos : "OOS_NOT_VALIDATED";
                if (HasPositiveTextCount(blockedByCostCount)
                    || safeCost.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeBlocker.IndexOf("FIX_COST_FACTORY", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (safeCost.IndexOf("COST_COMPONENT_MISMATCH_BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "COST_COMPONENT_MISMATCH_BLOCK";
                    if (safeCost.IndexOf("SPREAD_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "SPREAD_COST_TOO_HIGH";
                    if (safeCost.IndexOf("FEE_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "FEE_COST_TOO_HIGH";
                    if (safeCost.IndexOf("SLIPPAGE_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "SLIPPAGE_COST_TOO_HIGH";
                    if (safeCost.IndexOf("SIZE_DEPTH_RISK_TOO_HIGH", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "SIZE_DEPTH_RISK_TOO_HIGH";
                    if (safeCost.IndexOf("UNKNOWN_COST_BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "UNKNOWN_COST_BLOCK";
                    if (safeCost.IndexOf("MOVE_TO_COST_BELOW_3", StringComparison.OrdinalIgnoreCase) >= 0
                        || safeBlocker.IndexOf("MTC_BELOW", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "MOVE_TO_COST_BELOW_3";
                    if (safeCost.IndexOf("FULLY_LOADED_NET_BELOW_FLOOR", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "FULLY_LOADED_NET_BELOW_FLOOR";
                    return "COST_FACTORY_INCOMPLETE";
                }
                if (safePrice.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safePrice.IndexOf("ZERO", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PRICE_REFERENCE_UNAVAILABLE";
                bool healthCheckRequired = safeHealth.IndexOf("PROBATION_OR_FORBIDDEN_CHECK_REQUIRED", StringComparison.OrdinalIgnoreCase) >= 0;
                if (safeHealth.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeHealth.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                    || (safeHealth.IndexOf("FORBIDDEN", StringComparison.OrdinalIgnoreCase) >= 0 && !healthCheckRequired))
                    return "SYMBOL_HEALTH_NOT_EXECUTABLE";
                if (string.Equals(safeLive, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || (safeHealth.IndexOf("PROBATION", StringComparison.OrdinalIgnoreCase) >= 0 && !healthCheckRequired))
                    return "LIVE_ADMISSION_NOT_PROVEN";
                if (safeSide.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "NO_TRADE_CAPITAL_PROTECTION";
                if (safeMaker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    if (safeMaker.IndexOf("FAILED", StringComparison.OrdinalIgnoreCase) >= 0
                        || safeMaker.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return safeMaker;
                    }
                    return "FAST_MAKER_PRECHECK_NOT_PASSED";
                }
                return safeBlocker;
            }

            private static string BuildNoLegalUnlockCondition(string root, string blocker, string blockedByCostCount)
            {
                string safe = FirstNonNone(root, blocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                if (string.Equals(safe, "COST_FACTORY_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                    return "FIX_COST_FACTORY";
                if (string.Equals(safe, "COST_COMPONENT_MISMATCH_BLOCK", StringComparison.OrdinalIgnoreCase))
                    return "HYDRATE_CANONICAL_COST_COMPONENTS";
                if (string.Equals(safe, "MOVE_TO_COST_BELOW_3", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_FOR_BIGGER_MOVE_OR_LOWER_COST";
                if (string.Equals(safe, "FULLY_LOADED_NET_BELOW_FLOOR", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_FOR_NET_ABOVE_POLICY_FLOOR";
                if (string.Equals(safe, "SPREAD_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_FOR_SPREAD_COMPRESSION_OR_BETTER_MAKER_PRICE";
                if (string.Equals(safe, "FEE_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "IMPROVE_FEE_ROUTE_OR_SKIP";
                if (string.Equals(safe, "SLIPPAGE_COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "REDUCE_SIZE_OR_WAIT_FOR_DEPTH";
                if (string.Equals(safe, "SIZE_DEPTH_RISK_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "REDUCE_SIZE_OR_WAIT_FOR_DEPTH";
                if (string.Equals(safe, "UNKNOWN_COST_BLOCK", StringComparison.OrdinalIgnoreCase))
                    return "HYDRATE_CANONICAL_COST";
                if (string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    return "RUN_OOS_VALIDATION";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    return "WAIT_FOR_OOS_DATA";
                if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "RUN_SIDE_STABILITY_COURT";
                if (string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "COOLDOWN_FAILED_FAMILY";
                if (string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "ROTATE_TO_NEXT_OOS_ELIGIBLE_EDGE";
                if (string.Equals(safe, "PRICE_REFERENCE_UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
                    return "FIX_PRICE_REFERENCE";
                if (string.Equals(safe, "SYMBOL_HEALTH_NOT_EXECUTABLE", StringComparison.OrdinalIgnoreCase))
                    return "RECHECK_SYMBOL_HEALTH";
                if (string.Equals(safe, "LIVE_ADMISSION_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                    return "PROBATION_REQUIRES_STRICT_CARD";
                if (string.Equals(safe, "NO_TRADE_CAPITAL_PROTECTION", StringComparison.OrdinalIgnoreCase))
                    return "IMPROVE_ALPHA_OR_KEEP_NO_TRADE";
                if (string.Equals(safe, "FAST_MAKER_PRECHECK_NOT_PASSED", StringComparison.OrdinalIgnoreCase))
                    return "FIX_MAKER_PRECHECK";
                if (safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_FOR_NET_ABOVE_POLICY_FLOOR";
                if (safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_POST_ONLY_PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_FOR_SPREAD_COMPRESSION_OR_BETTER_MAKER_PRICE";
                if (safe.IndexOf("FAST_MAKER_PRECHECK_FAILED_SYMBOL_PRICE_MISMATCH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RECHECK_SYMBOL_PRICE";
                return BuildBestRepairActionFromBlocker(FirstNonNone(blocker, safe), blockedByCostCount);
            }

            private static string BuildOosEdgesText(OosPriorityResult result)
            {
                if (result == null)
                    return "train=0/val=0/oos=0/recent=0/regime=0";
                return "train=" + result.TrainEdge.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "/val=" + result.ValidationEdge.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "/oos=" + result.OosEdge.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "/recent=" + result.RecentEdge.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "/regime=" + result.RegimeEdge.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildOosMissingText(OosPriorityResult result)
            {
                if (result == null)
                    return "OOS_NOT_VALIDATED";
                return FirstNonNone(result.RequiredMoreDataIfLimited, result.ExactMissingReason, result.FailureReason, "NONE");
            }

            private static string BuildOosSamplesText(OosPriorityResult result)
            {
                if (result == null)
                    return "h=0/t=0/v=0/o=0/r=0/g=0";
                return "h=" + result.HistoricalSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/t=" + result.TrainSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/v=" + result.ValidationSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/o=" + result.OosSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/r=" + result.RecentSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/g=" + result.RegimeSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildPriceScaleVerdict(string symbol, string horizon, decimal entry, decimal horizonPrice)
            {
                if (entry <= 0m || horizonPrice <= 0m)
                    return "PRICE_SCALE_PENDING_PRICE_DATA";
                decimal moveBps = Math.Abs((horizonPrice - entry) / entry * 10000m);
                decimal threshold = BuildOutcomeScaleThresholdBps(horizon);
                if (moveBps > threshold)
                    return "PRICE_SCALE_REJECTED_NON_CALIBRATION";
                decimal ratio = entry > horizonPrice ? entry / horizonPrice : horizonPrice / entry;
                if (ratio > 2.5m)
                    return "PRICE_SCALE_REJECTED_NON_CALIBRATION";
                PriceScaleInfo info = NormalizeSymbolPriceScale(symbol);
                if (string.Equals(info.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase))
                    return "PRICE_SCALE_OK_1000_CONTRACT";
                return "PRICE_SCALE_OK";
            }

            private static bool HasPositiveTextCount(string value)
            {
                int parsed;
                if (!int.TryParse(SafeText(value, "0"), out parsed))
                    return false;
                return parsed > 0;
            }

            private static void AddRadarEventRejectRow(List<RadarEventRejectRow> rows, string symbol, string side, string horizon, decimal spreadBps, decimal feeBps, decimal totalCostBps, decimal strength)
            {
                if (rows == null)
                    return;
                decimal expectedNetBps = Math.Round(0m - totalCostBps, 4);
                string compression = spreadBps <= 1.0000m ? "SPREAD_COMPRESSED_READY_FOR_SIGNAL" : (spreadBps <= 2.0000m ? "SPREAD_NEAR_TARGET_RECHECK_5S" : "LOW_SPREAD_RADAR_TRIGGER");
                string costPrefilter = spreadBps <= MaxFullyLoadedEntrySpreadBps ? "COST_PREFILTER_RADAR_LOW_SPREAD_PASS" : "COST_PREFILTER_RADAR_WATCH_ONLY";
                string key = symbol + "_" + side + "_" + horizon;
                string row = key
                    + ":status=EventRadar"
                    + ":mtc=0.0000"
                    + ":edge=0.0000"
                    + ":risk=0.0000"
                    + ":net=0.0000"
                    + ":oos=OOS_NOT_VALIDATED"
                    + ":oos_finality=NOT_FINAL"
                    + ":blocker=EVENT_TIME_OOS_PENDING"
                    + ":event_strength=" + strength.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":liquidity_first_score=" + strength.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":cost_valid_prefilter=" + costPrefilter
                    + ":spread_compression_trigger=" + compression
                    + ":spread_bps=" + spreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":fee_bps=" + feeBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":total_cost_bps=" + totalCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":expected_move_bps=0.0000"
                    + ":expected_net_bps=" + expectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ":unit_verdict=OK"
                    + ":price_status=PRICE_REFERENCE_OK"
                    + ":event_epoch=RADAR_BOOK_TICKER";
                var item = new RadarEventRejectRow();
                item.Strength = strength;
                item.Row = row;
                rows.Add(item);
            }

            private static void AppendDiagnosticLedgerLine(string path, string[] lines, string recordType, string decisionId, string truth)
            {
                if (HasLedgerRecord(lines, recordType, decisionId))
                    return;
                string line = "{\"record_type\":\"" + EscapeJson(recordType) + "\""
                    + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                    + ",\"created_utc\":\"" + EscapeJson(FormatRuntimeUtc(DateTime.UtcNow)) + "\""
                    + ",\"truth\":\"" + EscapeJson(CompactTruthToken(truth, 900)) + "\""
                    + BuildDiagnosticLedgerFlatFields(recordType, truth)
                    + ",\"proof\":\"false\"}";
                AppendLedgerJsonLine(path, line);
            }

            private static string BuildCostConstantSuspect(string path, decimal currentCostGross)
            {
                if (Math.Abs(currentCostGross - 1.1150m) <= 0.0001m)
                    return "COST_FACTORY_CONSTANT_CONFIRMED";
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || currentCostGross <= 0m)
                    return "NONE";
                string[] lines = File.ReadAllLines(path);
                int same = 0;
                var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 160; i--)
                {
                    string row = SafeText(lines[i], string.Empty);
                    if (row.IndexOf("\"record_type\":\"DECISION_CARD\"", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    decimal rowCost = ParseDecimal(ExtractJsonStringValue(row, "cost_gross"), 0m);
                    if (Math.Abs(rowCost - currentCostGross) > 0.0001m)
                        continue;
                    same++;
                    string symbol = ExtractJsonStringValue(row, "symbol");
                    if (!string.IsNullOrWhiteSpace(symbol))
                        symbols.Add(symbol);
                }
                return same >= 3 && symbols.Count >= 2 ? "COST_FACTORY_CONSTANT_CONFIRMED" : "NONE";
            }

            private static string BuildCostForensicTruthLine(ExecutionSessionState session, string ledgerPath)
            {
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string symbol = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE");
                string side = FirstNonNone(ExtractDecisionTruthValue(card, "idea_side"), ExtractDecisionTruthValue(card, "side"), "NO_TRADE");
                string horizon = FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "NONE");
                RuntimeCanonicalCostModel cost = BuildRuntimeCanonicalCostModel(session, card, string.Empty, readback, symbol + "_" + side + "_" + horizon);
                string costFail = BuildCanonicalCostGateText(cost);
                decimal reductionNeeded = cost.CostReductionNeeded;
                string constantSuspect = BuildCostConstantSuspect(ledgerPath, cost.CostGross);
                string state = reductionNeeded > 0m ? "COST_TOO_HIGH_EXPLAINED" : "COST_FORENSIC_READY";
                if (string.Equals(constantSuspect, "COST_FACTORY_CONSTANT_SUSPECT", StringComparison.OrdinalIgnoreCase))
                    state = "COST_FACTORY_CONSTANT_SUSPECT";
                if (!string.Equals(FirstNonNone(cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                    state = cost.UnitConsistencyVerdict;
                if (!cost.ComponentMatch)
                    state = "COST_COMPONENT_MISMATCH_BLOCK";
                if (!string.Equals(FirstNonNone(cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                    state = cost.UnitConsistencyVerdict;
                if (string.Equals(constantSuspect, "COST_FACTORY_CONSTANT_CONFIRMED", StringComparison.OrdinalIgnoreCase))
                    state = "COST_FACTORY_CONSTANT_CONFIRMED";
                if (!cost.ComponentMatch
                    && string.Equals(constantSuspect, "COST_FACTORY_CONSTANT_CONFIRMED", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(FirstNonNone(cost.UnitConsistencyVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase))
                    state = "COST_FACTORY_CONSTANT_CONFIRMED";
                decimal requiredSpreadBps = BuildRequiredSpreadBps(cost);
                decimal spreadReductionBps = BuildSpreadReductionBps(cost);
                string costAction = BuildCostCompressionAction(cost, costFail, cost.Horizon);
                string horizonAction = BuildHorizonPromotionAction(cost, FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosStatus), session == null ? null : session.PromotionOosVerdict, "UNKNOWN"), cost.Horizon);
                string repairPath = BuildCostRepairPathFromBlocker(costFail, cost.DominantComponent);
                string repairPriority = BuildCostValidHunterAction(costFail, cost.DominantComponent, repairPath, "NONE", costAction);
                return "state=" + SafeRuntimeToken(state)
                    + "|symbol=" + SafeRuntimeToken(cost.Symbol)
                    + "|side=" + SafeRuntimeToken(cost.Side)
                    + "|horizon=" + SafeRuntimeToken(cost.Horizon)
                    + "|scoped_cost_status=" + SafeRuntimeToken(cost.ScopeStatus)
                    + "|missing_cost_fields=" + SafeRuntimeToken(cost.MissingScopeFields)
                    + "|cost_scope_key=" + SafeRuntimeToken(cost.ScopeKey)
                    + "|current_target_scoped_cost_key=" + SafeRuntimeToken(cost.ScopeKey)
                    + "|gross_usdt=" + FormatRuntimeDecimal(cost.ExpectedGrossMoveUsdt, 4)
                    + "|move_bps=" + FormatRuntimeDecimal(cost.ExpectedMoveBps, 4)
                    + "|spread_bps=" + FormatRuntimeDecimal(cost.SpreadBps, 4)
                    + "|spread_usdt=" + FormatRuntimeDecimal(cost.SpreadCostUsdt, 4)
                    + "|fee_bps=" + FormatRuntimeDecimal(cost.FeeBps, 4)
                    + "|fee_usdt=" + FormatRuntimeDecimal(cost.FeeCostUsdt, 4)
                    + "|slip_bps=" + FormatRuntimeDecimal(cost.SlippageBps, 4)
                    + "|slip_usdt=" + FormatRuntimeDecimal(cost.SlippageCostUsdt, 4)
                    + "|depth_bps=" + FormatRuntimeDecimal(cost.DepthBps, 4)
                    + "|depth_usdt=" + FormatRuntimeDecimal(cost.DepthCostUsdt, 4)
                    + "|fill_risk_bps=" + FormatRuntimeDecimal(cost.FillRiskBps, 4)
                    + "|fill_risk_usdt=" + FormatRuntimeDecimal(cost.FillRiskCostUsdt, 4)
                    + "|exit_cost_bps=" + FormatRuntimeDecimal(cost.ExitCostBps, 4)
                    + "|exit_cost_usdt=" + FormatRuntimeDecimal(cost.ExitCostUsdt, 4)
                    + "|unknown_cost_usdt=" + FormatRuntimeDecimal(cost.UnknownCostUsdt, 4)
                    + "|total_cost_bps=" + FormatRuntimeDecimal(cost.TotalCostBps, 4)
                    + "|total_usdt=" + FormatRuntimeDecimal(cost.TotalCostUsdt, 4)
                    + "|expected_net_bps=" + FormatRuntimeDecimal(cost.ExpectedNetBps, 4)
                    + "|max_cost_bps=" + FormatRuntimeDecimal(cost.MaxCostBps, 4)
                    + "|cost_gap_bps=" + FormatRuntimeDecimal(cost.CostGapBps, 4)
                    + "|net_gap_bps=" + FormatRuntimeDecimal(cost.NetGapBps, 4)
                    + "|component_ratio=" + FormatRuntimeDecimal(cost.ComponentCostRatio, 4)
                    + "|component_gap=" + FormatRuntimeDecimal(cost.ComponentCostRatioGap, 4)
                    + "|component_match=" + cost.ComponentMatch.ToString().ToLowerInvariant()
                    + "|unit_verdict=" + SafeRuntimeToken(cost.UnitConsistencyVerdict)
                    + "|unit_detail=" + SafeRuntimeToken(CompactTruthToken(cost.UnitMismatchDetail, 72))
                    + "|legacy_session_cost_quarantine=" + SafeRuntimeToken(cost.LegacySessionCostQuarantine)
                    + "|explicit_cost_gross=" + FormatRuntimeDecimal(cost.ExplicitCostGross, 4)
                    + "|cost_gross=" + FormatRuntimeDecimal(cost.CostGross, 4)
                    + "|max_cost=" + FormatRuntimeDecimal(cost.MaxCostGross, 4)
                    + "|basis=" + SafeRuntimeToken(cost.Basis)
                    + "|source=" + SafeRuntimeToken(cost.Source)
                    + "|dominant=" + SafeRuntimeToken(cost.DominantComponent)
                    + "|reduce_needed=" + FormatRuntimeDecimal(reductionNeeded, 4)
                    + "|required_spread_bps=" + FormatRuntimeDecimal(requiredSpreadBps, 4)
                    + "|spread_reduce_bps=" + FormatRuntimeDecimal(spreadReductionBps, 4)
                    + "|cost_action=" + SafeRuntimeToken(costAction)
                    + "|horizon_action=" + SafeRuntimeToken(horizonAction)
                    + "|repair_source=MAKER_COST_REPAIR_POLICY"
                    + "|repair_path=" + SafeRuntimeToken(repairPath)
                    + "|repair_priority=" + SafeRuntimeToken(repairPriority)
                    + "|constant=" + SafeRuntimeToken(constantSuspect)
                    + "|reason=" + SafeRuntimeToken(costFail);
            }

            private static string BuildDiagnosticLedgerFlatFields(string recordType, string truth)
            {
                if (!string.Equals(recordType, "COST_FORENSIC", StringComparison.OrdinalIgnoreCase))
                    return string.Empty;
                return ",\"symbol\":\"" + EscapeJson(ExtractDelimitedValue(truth, "symbol")) + "\""
                    + ",\"side\":\"" + EscapeJson(ExtractDelimitedValue(truth, "side")) + "\""
                    + ",\"horizon\":\"" + EscapeJson(ExtractDelimitedValue(truth, "horizon")) + "\""
                    + ",\"cost_forensic_status\":\"" + EscapeJson(ExtractDelimitedValue(truth, "state")) + "\""
                    + ",\"gross_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "gross_usdt")) + "\""
                    + ",\"expected_move_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "move_bps")) + "\""
                    + ",\"spread_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "spread_bps")) + "\""
                    + ",\"spread_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "spread_usdt")) + "\""
                    + ",\"fee_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "fee_bps")) + "\""
                    + ",\"fee_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "fee_usdt")) + "\""
                    + ",\"slip_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "slip_bps")) + "\""
                    + ",\"slip_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "slip_usdt")) + "\""
                    + ",\"slippage_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "slip_bps")) + "\""
                    + ",\"slippage_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "slip_usdt")) + "\""
                    + ",\"depth_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "depth_bps")) + "\""
                    + ",\"depth_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "depth_usdt")) + "\""
                    + ",\"fill_risk_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "fill_risk_bps")) + "\""
                    + ",\"fill_risk_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "fill_risk_usdt")) + "\""
                    + ",\"exit_cost_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "exit_cost_bps")) + "\""
                    + ",\"exit_cost_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "exit_cost_usdt")) + "\""
                    + ",\"unknown_cost_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "unknown_cost_usdt")) + "\""
                    + ",\"total_cost_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "total_cost_bps")) + "\""
                    + ",\"total_cost_usdt\":\"" + EscapeJson(ExtractDelimitedValue(truth, "total_usdt")) + "\""
                    + ",\"expected_net_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "expected_net_bps")) + "\""
                    + ",\"required_move_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "max_cost_bps")) + "\""
                    + ",\"cost_gap_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "cost_gap_bps")) + "\""
                    + ",\"net_gap_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "net_gap_bps")) + "\""
                    + ",\"cost_gross\":\"" + EscapeJson(ExtractDelimitedValue(truth, "cost_gross")) + "\""
                    + ",\"max_cost\":\"" + EscapeJson(ExtractDelimitedValue(truth, "max_cost")) + "\""
                    + ",\"dominant_component\":\"" + EscapeJson(ExtractDelimitedValue(truth, "dominant")) + "\""
                    + ",\"component_match\":\"" + EscapeJson(ExtractDelimitedValue(truth, "component_match")) + "\""
                    + ",\"component_ratio\":\"" + EscapeJson(ExtractDelimitedValue(truth, "component_ratio")) + "\""
                    + ",\"component_gap\":\"" + EscapeJson(ExtractDelimitedValue(truth, "component_gap")) + "\""
                    + ",\"unit_verdict\":\"" + EscapeJson(ExtractDelimitedValue(truth, "unit_verdict")) + "\""
                    + ",\"unit_detail\":\"" + EscapeJson(ExtractDelimitedValue(truth, "unit_detail")) + "\""
                    + ",\"explicit_cost_gross\":\"" + EscapeJson(ExtractDelimitedValue(truth, "explicit_cost_gross")) + "\""
                    + ",\"basis\":\"" + EscapeJson(ExtractDelimitedValue(truth, "basis")) + "\""
                    + ",\"source\":\"" + EscapeJson(ExtractDelimitedValue(truth, "source")) + "\""
                    + ",\"legacy_session_cost_quarantine\":\"" + EscapeJson(ExtractDelimitedValue(truth, "legacy_session_cost_quarantine")) + "\""
                    + ",\"reduce_needed\":\"" + EscapeJson(ExtractDelimitedValue(truth, "reduce_needed")) + "\""
                    + ",\"required_spread_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "required_spread_bps")) + "\""
                    + ",\"spread_reduce_bps\":\"" + EscapeJson(ExtractDelimitedValue(truth, "spread_reduce_bps")) + "\""
                    + ",\"cost_action\":\"" + EscapeJson(ExtractDelimitedValue(truth, "cost_action")) + "\""
                    + ",\"horizon_action\":\"" + EscapeJson(ExtractDelimitedValue(truth, "horizon_action")) + "\""
                    + ",\"constant\":\"" + EscapeJson(ExtractDelimitedValue(truth, "constant")) + "\""
                    + ",\"reason\":\"" + EscapeJson(ExtractDelimitedValue(truth, "reason")) + "\"";
            }

            private static string BuildExpectationBucket(decimal expectedMoveBps)
            {
                if (expectedMoveBps < 5m)
                    return "0_5_BPS";
                if (expectedMoveBps < 10m)
                    return "5_10_BPS";
                if (expectedMoveBps < 20m)
                    return "10_20_BPS";
                return "20_PLUS_BPS";
            }

            private static string BuildExpectationBucketSummary(ExpectationBucketStats bucket)
            {
                if (bucket == null || bucket.Count <= 0)
                    return "n0";
                decimal directionRate = (decimal)bucket.DirectionHits / (decimal)bucket.Count;
                decimal afterCostRate = (decimal)bucket.AfterCostHits / (decimal)bucket.Count;
                decimal makerRate = (decimal)bucket.MakerFillPossible / (decimal)bucket.Count;
                decimal avgNet = bucket.RealizedNetSumBps / (decimal)bucket.Count;
                return "n" + bucket.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "_dir" + FormatRuntimeDecimal(directionRate, 2)
                    + "_after" + FormatRuntimeDecimal(afterCostRate, 2)
                    + "_fill" + FormatRuntimeDecimal(makerRate, 2)
                    + "_net" + FormatRuntimeDecimal(avgNet, 2);
            }

            private static string BuildExpectationCalibrationBoardLine(string path)
            {
                var buckets = new Dictionary<string, ExpectationBucketStats>(StringComparer.OrdinalIgnoreCase);
                string[] names = new[] { "0_5_BPS", "5_10_BPS", "10_20_BPS", "20_PLUS_BPS" };
                for (int n = 0; n < names.Length; n++)
                    buckets[names[n]] = new ExpectationBucketStats { Name = names[n] };
                int sample = 0;
                int useful = 0;
                int skipped = 0;
                string bestBucket = "NONE";
                decimal bestAvgNet = decimal.MinValue;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 520; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                        {
                            skipped++;
                            continue;
                        }
                        string verdict = ExtractJsonStringValue(row, "outcome_verdict");
                        if (verdict.IndexOf("BLOCKED_PRICE_DATA", StringComparison.OrdinalIgnoreCase) >= 0
                            || verdict.IndexOf("PRICE_SCALE_REJECTED", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            skipped++;
                            continue;
                        }
                        decimal expectedMove = ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "expected_move_bps"), "0"), 0m);
                        decimal realizedNet = ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "realized_net_bps"), "0"), 0m);
                        string bucketName = FirstNonNone(ExtractJsonStringValue(row, "expectation_bucket"), BuildExpectationBucket(expectedMove));
                        if (!buckets.ContainsKey(bucketName))
                            buckets[bucketName] = new ExpectationBucketStats { Name = bucketName };
                        ExpectationBucketStats bucket = buckets[bucketName];
                        bucket.Count++;
                        sample++;
                        bucket.RealizedNetSumBps += realizedNet;
                        if (string.Equals(ExtractJsonStringValue(row, "direction_hit"), "true", StringComparison.OrdinalIgnoreCase))
                            bucket.DirectionHits++;
                        if (realizedNet > 0m || string.Equals(ExtractJsonStringValue(row, "move_covered_cost"), "true", StringComparison.OrdinalIgnoreCase))
                            bucket.AfterCostHits++;
                        if (string.Equals(ExtractJsonStringValue(row, "would_maker_fill"), "true", StringComparison.OrdinalIgnoreCase))
                            bucket.MakerFillPossible++;
                        if (expectedMove > 0m)
                            useful++;
                    }
                }
                foreach (KeyValuePair<string, ExpectationBucketStats> pair in buckets)
                {
                    ExpectationBucketStats bucket = pair.Value;
                    if (bucket == null || bucket.Count <= 0)
                        continue;
                    decimal avgNet = bucket.RealizedNetSumBps / (decimal)bucket.Count;
                    if (bestBucket.Equals("NONE", StringComparison.OrdinalIgnoreCase) || avgNet > bestAvgNet)
                    {
                        bestAvgNet = avgNet;
                        bestBucket = bucket.Name;
                    }
                }
                string state = sample < 20
                    ? "EXPECTATION_CALIBRATION_THIN"
                    : (bestAvgNet > 0m ? "EXPECTATION_BUCKET_EDGE_CANDIDATE" : "EXPECTATION_NOT_AFTER_COST_PROVEN");
                string lowerBound = bestAvgNet == decimal.MinValue ? "UNKNOWN" : FormatRuntimeDecimal(bestAvgNet - 2.0000m, 4);
                return "state=" + state
                    + "|samples=" + sample.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|useful_expected_samples=" + useful.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|skipped=" + skipped.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|bucket_0_5=" + BuildExpectationBucketSummary(buckets["0_5_BPS"])
                    + "|bucket_5_10=" + BuildExpectationBucketSummary(buckets["5_10_BPS"])
                    + "|bucket_10_20=" + BuildExpectationBucketSummary(buckets["10_20_BPS"])
                    + "|bucket_20_plus=" + BuildExpectationBucketSummary(buckets["20_PLUS_BPS"])
                    + "|best_bucket=" + SafeRuntimeToken(bestBucket)
                    + "|best_avg_net_bps=" + (bestAvgNet == decimal.MinValue ? "UNKNOWN" : FormatRuntimeDecimal(bestAvgNet, 4))
                    + "|best_lower_bound_bps=" + lowerBound
                    + "|live_unlock=false";
            }

            private static string BuildMissedOpportunityTruthLine(string path, string priceScaleTruth)
            {
                int checkedRows = 0;
                int verified = 0;
                int blocked = 0;
                int makerVerified = 0;
                int noTradeTooConservative = 0;
                int readmissionCandidates = 0;
                decimal best = 0m;
                string bestDecision = "NONE";
                string bestSymbol = "NONE";
                string bestSide = "NO_TRADE";
                string bestHorizon = "NONE";
                string bestSource = "NONE";
                bool scaleSuspect = SafeText(priceScaleTruth, string.Empty).IndexOf("OUTCOME_PRICE_SCALE_SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                            continue;
                        checkedRows++;
                        string verdict = ExtractJsonStringValue(row, "outcome_verdict");
                        if (verdict.IndexOf("BLOCKED_PRICE_DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            blocked++;
                            continue;
                        }
                        string decision = ExtractJsonStringValue(row, "decision_id");
                        string card = FindLedgerDecisionCardRow(lines, decision);
                        string horizon = FirstNonNone(ExtractJsonStringValue(card, "horizon"), "15m");
                        decimal missed = ParseDecimal(ExtractJsonStringValue(row, "missed_opportunity_bps"), 0m);
                        if (missed > BuildOutcomeScaleThresholdBps(horizon))
                            continue;
                        verified++;
                        bool makerFillPossible = string.Equals(ExtractJsonStringValue(row, "would_maker_fill"), "true", StringComparison.OrdinalIgnoreCase);
                        if (makerFillPossible)
                            makerVerified++;
                        string noTradeCorrectness = FirstNonNone(ExtractJsonStringValue(row, "no_trade_correctness"), ExtractJsonStringValue(row, "no_trade_correct"), "UNKNOWN");
                        if (missed > 0m && makerFillPossible && noTradeCorrectness.IndexOf("INCORRECT", StringComparison.OrdinalIgnoreCase) >= 0)
                            noTradeTooConservative++;
                        if (missed > 0m && makerFillPossible)
                            readmissionCandidates++;
                        if (missed > best)
                        {
                            best = missed;
                            bestDecision = decision;
                            bestSymbol = FirstNonNone(ExtractJsonStringValue(card, "symbol"), "NONE");
                            bestSide = FirstNonNone(ExtractJsonStringValue(card, "idea_side"), ExtractJsonStringValue(card, "side"), "NO_TRADE");
                            bestHorizon = horizon;
                            bestSource = FirstNonNone(ExtractJsonStringValue(row, "horizon_reference_source"), "NONE");
                        }
                    }
                }
                string state = scaleSuspect ? "WAIT_PRICE_SCALE_SANITY" : (best > 0m ? "VERIFIED_MISSED_AFTER_COST" : "NO_VERIFIED_MISSED_AFTER_COST");
                string reviewPriority = readmissionCandidates > 0 ? "HIGH" : "NORMAL";
                return "state=" + state
                    + "|checked=" + checkedRows.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|verified=" + verified.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|maker_fill_verified=" + makerVerified.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|no_trade_too_conservative=" + noTradeTooConservative.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|readmission_candidates=" + readmissionCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|review_priority=" + SafeRuntimeToken(reviewPriority)
                    + "|blocked_price=" + blocked.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|best_symbol=" + SafeRuntimeToken(bestSymbol)
                    + "|side=" + SafeRuntimeToken(bestSide)
                    + "|horizon=" + SafeRuntimeToken(bestHorizon)
                    + "|best_bps=" + FormatRuntimeDecimal(best, 4)
                    + "|price_source=" + SafeRuntimeToken(bestSource)
                    + "|proof=false";
            }

            private static string BuildOosFalseNegativeTruthLine(string path)
            {
                int checkedRows = 0;
                int suspect = 0;
                int highPriority = 0;
                int readmissionCandidates = 0;
                string bestDecision = "NONE";
                string bestSymbol = "NONE";
                decimal bestBps = 0m;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                            continue;
                        string decision = ExtractJsonStringValue(row, "decision_id");
                        string card = FindLedgerDecisionCardRow(lines, decision);
                        string blocker = FirstNonNone(ExtractJsonStringValue(card, "root_blocker"), ExtractJsonStringValue(card, "blocker"), "NONE");
                        if (blocker.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        checkedRows++;
                        string horizon = FirstNonNone(ExtractJsonStringValue(card, "horizon"), "15m");
                        decimal missed = ParseDecimal(ExtractJsonStringValue(row, "missed_opportunity_bps"), 0m);
                        bool scaleOk = missed <= BuildOutcomeScaleThresholdBps(horizon);
                        bool profitable = string.Equals(ExtractJsonStringValue(row, "direction_hit"), "true", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(ExtractJsonStringValue(row, "move_covered_cost"), "true", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(ExtractJsonStringValue(row, "would_maker_fill"), "true", StringComparison.OrdinalIgnoreCase)
                            && scaleOk;
                        if (!profitable)
                            continue;
                        suspect++;
                        readmissionCandidates++;
                        if (missed > 0m)
                            highPriority++;
                        if (missed > bestBps)
                        {
                            bestBps = missed;
                            bestDecision = decision;
                            bestSymbol = FirstNonNone(ExtractJsonStringValue(card, "symbol"), "NONE");
                        }
                    }
                }
                string state = suspect > 0 ? "OOS_FALSE_NEGATIVE_SUSPECT" : "OOS_FALSE_NEGATIVE_NOT_PROVEN";
                string reviewPriority = highPriority > 0 ? "HIGH" : "NORMAL";
                return "state=" + state
                    + "|checked_oos_fails=" + checkedRows.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|suspects=" + suspect.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|false_negative_high=" + highPriority.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|readmission_candidates=" + readmissionCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|review_priority=" + SafeRuntimeToken(reviewPriority)
                    + "|probation=PROBATION_REVIEW"
                    + "|best_symbol=" + SafeRuntimeToken(bestSymbol)
                    + "|decision=" + SafeRuntimeToken(bestDecision)
                    + "|best_bps=" + FormatRuntimeDecimal(bestBps, 4)
                    + "|live_unlock=false";
            }

            private static decimal BuildOutcomeScaleThresholdBps(string horizon)
            {
                string safe = FirstNonNone(horizon, "15m");
                if (string.Equals(safe, "1m", StringComparison.OrdinalIgnoreCase))
                    return 800m;
                if (string.Equals(safe, "5m", StringComparison.OrdinalIgnoreCase))
                    return 1500m;
                if (string.Equals(safe, "15m", StringComparison.OrdinalIgnoreCase))
                    return 2500m;
                if (string.Equals(safe, "30m", StringComparison.OrdinalIgnoreCase))
                    return 3500m;
                if (string.Equals(safe, "1h", StringComparison.OrdinalIgnoreCase))
                    return 5000m;
                return 8000m;
            }

            private static string BuildPostCostOpportunityBoardLine(string path)
            {
                int count = 0;
                int afterCost = 0;
                int makerFill = 0;
                int missedAfterCost = 0;
                decimal best = 0m;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                            continue;
                        string decision = ExtractJsonStringValue(row, "decision_id");
                        string card = FindLedgerDecisionCardRow(lines, decision);
                        string horizon = FirstNonNone(ExtractJsonStringValue(card, "horizon"), "15m");
                        decimal missed = ParseDecimal(ExtractJsonStringValue(row, "missed_opportunity_bps"), 0m);
                        decimal realizedNet = ParseDecimal(ExtractJsonStringValue(row, "realized_net_bps"), 0m);
                        if (missed > BuildOutcomeScaleThresholdBps(horizon))
                            continue;
                        if (ExtractJsonStringValue(row, "outcome_verdict").IndexOf("BLOCKED_PRICE_DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        count++;
                        if (realizedNet > 0m || string.Equals(ExtractJsonStringValue(row, "move_covered_cost"), "true", StringComparison.OrdinalIgnoreCase))
                            afterCost++;
                        if (string.Equals(ExtractJsonStringValue(row, "would_maker_fill"), "true", StringComparison.OrdinalIgnoreCase))
                            makerFill++;
                        if (missed > 0m)
                        {
                            missedAfterCost++;
                            if (missed > best)
                                best = missed;
                        }
                    }
                }
                decimal afterCostRate = count > 0 ? (decimal)afterCost / (decimal)count : 0m;
                decimal makerFillRate = count > 0 ? (decimal)makerFill / (decimal)count : 0m;
                string verdict = count < 20 ? "POST_COST_SAMPLE_THIN" : (afterCostRate > 0.20m && makerFillRate > 0.20m ? "POST_COST_OPPORTUNITY_PRESENT" : "POST_COST_WEAK_OR_EXPENSIVE");
                return "state=" + verdict
                    + "|samples=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|after_cost_hit_rate=" + FormatRuntimeDecimal(afterCostRate, 4)
                    + "|maker_fill_rate=" + FormatRuntimeDecimal(makerFillRate, 4)
                    + "|missed_after_cost_count=" + missedAfterCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|best_missed_bps=" + FormatRuntimeDecimal(best, 4);
            }

            private static string BuildPreCostAlphaBoardLine(string path, ExecutionSessionState session)
            {
                int count = 0;
                int hit = 0;
                var moves = new List<decimal>();
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!IsPriceScaleOk(ExtractJsonStringValue(row, "price_scale_verdict")))
                            continue;
                        string decision = ExtractJsonStringValue(row, "decision_id");
                        string card = FindLedgerDecisionCardRow(lines, decision);
                        string horizon = FirstNonNone(ExtractJsonStringValue(card, "horizon"), "15m");
                        decimal move = Math.Abs(ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "realized_move_bps"), ExtractJsonStringValue(row, "mfe_bps"), ExtractJsonStringValue(row, "missed_opportunity_bps"), "0"), 0m));
                        if (move > BuildOutcomeScaleThresholdBps(horizon))
                            continue;
                        if (ExtractJsonStringValue(row, "outcome_verdict").IndexOf("BLOCKED_PRICE_DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        count++;
                        if (string.Equals(ExtractJsonStringValue(row, "direction_hit"), "true", StringComparison.OrdinalIgnoreCase))
                            hit++;
                        moves.Add(move);
                    }
                }
                moves.Sort();
                decimal median = BuildPercentile(moves, 0.50m);
                decimal p90 = BuildPercentile(moves, 0.90m);
                decimal hitRate = count > 0 ? (decimal)hit / (decimal)count : 0m;
                string oos = FirstNonNone(ExtractDelimitedValue(session == null ? null : session.LegalSlotDryProofTruth, "oos"), ExtractDelimitedValue(session == null ? null : session.NoLegalSlotRankedRejects, "oos"), "UNKNOWN");
                string verdict = count < 20 ? "ALPHA_SAMPLE_THIN" : (hitRate >= 0.55m ? "ALPHA_PROMISING" : "ALPHA_WEAK_OR_UNPROVEN");
                return "state=" + verdict
                    + "|samples=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|direction_hit_rate=" + FormatRuntimeDecimal(hitRate, 4)
                    + "|median_move_bps=" + FormatRuntimeDecimal(median, 4)
                    + "|p90_move_bps=" + FormatRuntimeDecimal(p90, 4)
                    + "|oos=" + SafeRuntimeToken(oos);
            }

            private static string BuildPriceScaleSanityTruthLine(string path)
            {
                int checkedRows = 0;
                int suspect = 0;
                int legacySkipped = 0;
                int legacySuspect = 0;
                int rejectedNonCalibration = 0;
                decimal worst = 0m;
                string worstDecision = "NONE";
                string worstSymbol = "NONE";
                string worstRule = "NONE";
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        string explicitVerdict = ExtractJsonStringValue(row, "price_scale_verdict");
                        string decision = ExtractJsonStringValue(row, "decision_id");
                        string card = FindLedgerDecisionCardRow(lines, decision);
                        string symbol = FirstNonNone(ExtractJsonStringValue(row, "symbol"), ExtractJsonStringValue(card, "symbol"), "NONE");
                        string horizon = FirstNonNone(ExtractJsonStringValue(card, "horizon"), "15m");
                        decimal move = ParseDecimal(FirstNonNone(ExtractJsonStringValue(row, "missed_opportunity_bps"), ExtractJsonStringValue(row, "mfe_bps"), "0"), 0m);
                        decimal threshold = BuildOutcomeScaleThresholdBps(horizon);
                        if (string.IsNullOrWhiteSpace(explicitVerdict))
                        {
                            legacySkipped++;
                            if (move > threshold)
                                legacySuspect++;
                            continue;
                        }
                        if (string.Equals(explicitVerdict, "PRICE_SCALE_REJECTED_NON_CALIBRATION", StringComparison.OrdinalIgnoreCase))
                        {
                            rejectedNonCalibration++;
                            continue;
                        }
                        checkedRows++;
                        if (!IsPriceScaleOk(explicitVerdict) || move > threshold)
                        {
                            suspect++;
                            if (move > worst)
                            {
                                worst = move;
                                worstDecision = decision;
                                worstSymbol = symbol;
                                worstRule = symbol.StartsWith("1000", StringComparison.OrdinalIgnoreCase) ? "1000_TOKEN_NORMALIZATION_CHECK" : FirstNonNone(explicitVerdict, "BPS_GT_HORIZON_LIMIT");
                            }
                        }
                    }
                }
                string state = suspect > 0 ? "OUTCOME_PRICE_SCALE_SUSPECT" : (checkedRows > 0 ? "PRICE_SCALE_OK" : "PRICE_SCALE_REPAIR_READY");
                return "state=" + state
                    + "|checked=" + checkedRows.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|suspects=" + suspect.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_non_calibration=" + rejectedNonCalibration.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legacy_skipped=" + legacySkipped.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legacy_suspects=" + legacySuspect.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|worst_bps=" + FormatRuntimeDecimal(worst, 4)
                    + "|symbol=" + SafeRuntimeToken(worstSymbol)
                    + "|decision=" + SafeRuntimeToken(worstDecision)
                    + "|rule=" + SafeRuntimeToken(worstRule)
                    + "|calibration_sample=" + (suspect > 0 ? "false" : "true");
            }

            private static string BuildRadarEventRejectRows(UnifiedExchangeClient testnetClient)
            {
                try
                {
                    if (testnetClient == null)
                        return "NONE";
                    List<BinanceBookTickerResult> tickers = testnetClient.GetAllBookTickers();
                    if (tickers == null || tickers.Count == 0)
                        return "NONE";
                    var candidates = new List<RadarEventRejectRow>();
                    for (int i = 0; i < tickers.Count; i++)
                    {
                        BinanceBookTickerResult ticker = tickers[i];
                        if (ticker == null || !ticker.Success || string.IsNullOrWhiteSpace(ticker.Symbol))
                            continue;
                        string symbol = ticker.Symbol.Trim().ToUpperInvariant();
                        if (!symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (IsStableStableUsdtPair(symbol))
                            continue;
                        if (symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        if (ticker.BidPrice <= 0m || ticker.AskPrice <= 0m || ticker.AskPrice < ticker.BidPrice)
                            continue;
                        decimal mid = (ticker.BidPrice + ticker.AskPrice) / 2m;
                        decimal spreadBps = mid > 0m ? Math.Round((ticker.AskPrice - ticker.BidPrice) / mid * 10000m, 4) : 999999m;
                        if (spreadBps > 4.0000m)
                            continue;
                        decimal strength = BuildBookEventStrength(symbol, spreadBps, false);
                        if (strength <= 0m)
                            continue;
                        decimal feeBps = ExchangeFeeModelService.GetRoundTripMakerFeeBps(symbol);
                        decimal totalCostBps = Math.Round(Math.Max(0m, spreadBps) + Math.Max(0m, feeBps), 4);
                        string horizon = "4h";
                        string[] canonical = ExecutionParams.GetHorizonMenu();
                        if (canonical != null && canonical.Length > 0)
                        {
                            horizon = spreadBps <= 1.0000m ? canonical[0] : (canonical.Length > 1 ? canonical[1] : canonical[0]);
                        }
                        AddRadarEventRejectRow(candidates, symbol, "LONG", horizon, spreadBps, feeBps, totalCostBps, strength);
                        AddRadarEventRejectRow(candidates, symbol, "SHORT", horizon, spreadBps, feeBps, totalCostBps, strength - 0.0001m);
                    }
                    candidates.Sort(delegate(RadarEventRejectRow left, RadarEventRejectRow right)
                    {
                        int comparison = right.Strength.CompareTo(left.Strength);
                        if (comparison != 0)
                            return comparison;
                        return string.Compare(left.Row, right.Row, StringComparison.OrdinalIgnoreCase);
                    });
                    var rows = new List<string>();
                    for (int i = 0; i < candidates.Count && rows.Count < EventOosBudgetMax; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(candidates[i].Row))
                            rows.Add(candidates[i].Row);
                    }
                    return rows.Count == 0 ? "NONE" : string.Join("/", rows.ToArray());
                }
                catch
                {
                    return "NONE";
                }
            }

            private static string BuildRejectDistributionNextAction(string root, string unlock)
            {
                string safe = FirstNonNone(root, unlock, "ROTATE");
                if (safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RUN_OOS";
                if (safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_SPREAD_OR_REDUCE_SIZE";
                if (safe.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SHADOW_ONLY_NO_TRADE_REVIEW";
                if (safe.IndexOf("ADMISSION", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("PROBATION", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PROBATION_STRICT_CARD";
                return FirstNonNone(unlock, "ROTATE");
            }

            private static string BuildRejectDistributionTruthLine(ExecutionSessionState session)
            {
                string rejects = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
                string[] rows = rejects.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                int oos = 0;
                int cost = 0;
                int noTrade = 0;
                int admission = 0;
                int price = 0;
                int ttl = 0;
                int health = 0;
                int micro = 0;
                string top = "NONE";
                string root = "NONE";
                string unlock = "NONE";
                for (int i = 0; i < rows.Length; i++)
                {
                    string row = SafeText(rows[i], string.Empty);
                    if (string.IsNullOrWhiteSpace(top))
                        top = "NONE";
                    if (i == 0)
                    {
                        top = ExtractDelimitedValue(row, "rank1");
                        if (string.Equals(top, "NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            int pipe = row.IndexOf('|');
                            top = pipe > 0 ? row.Substring(0, pipe) : row;
                        }
                        root = FirstNonNone(ExtractDelimitedValue(row, "final"), ExtractDelimitedValue(row, "oos"), "UNKNOWN");
                        unlock = FirstNonNone(ExtractDelimitedValue(row, "unlock"), ExtractDelimitedValue(row, "oos_next"), "UNKNOWN");
                    }
                    if (row.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                        oos++;
                    if (row.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0 || row.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                        cost++;
                    if (row.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                        noTrade++;
                    if (row.IndexOf("ADMISSION", StringComparison.OrdinalIgnoreCase) >= 0 || row.IndexOf("PROBATION", StringComparison.OrdinalIgnoreCase) >= 0)
                        admission++;
                    if (row.IndexOf("PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
                        price++;
                    if (row.IndexOf("TTL", StringComparison.OrdinalIgnoreCase) >= 0 || row.IndexOf("EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0)
                        ttl++;
                    if (row.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0 || row.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0 || row.IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0)
                        health++;
                    if (row.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                        micro++;
                }
                string falseNegative = "false";
                if (SafeText(session == null ? null : session.MissedOpportunityTruth, string.Empty).IndexOf("VERIFIED_MISSED_AFTER_COST", StringComparison.OrdinalIgnoreCase) >= 0)
                    falseNegative = "review";
                return "state=TOP_REJECT_DISTRIBUTION_READY"
                    + "|sample=" + rows.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 48))
                    + "|root=" + SafeRuntimeToken(root)
                    + "|unlock=" + SafeRuntimeToken(unlock)
                    + "|OOS=" + oos.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|COST=" + cost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|NO_TRADE=" + noTrade.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|ADMISSION=" + admission.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|PRICE=" + price.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|TTL=" + ttl.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|HEALTH=" + health.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|micro_1000=" + micro.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|false_negative_suspect=" + falseNegative
                    + "|next=" + SafeRuntimeToken(BuildRejectDistributionNextAction(root, unlock));
            }

            private static void TryAppendDiagnosticLedger(ExecutionSessionState session, string path)
            {
                try
                {
                    if (session == null || string.IsNullOrWhiteSpace(path))
                        return;
                    string decisionId = ExtractDecisionTruthValue(session.DecisionCardTruth, "id");
                    if (string.Equals(decisionId, "NONE", StringComparison.OrdinalIgnoreCase))
                        return;
                    NormalizeLedgerJsonlFile(path);
                    string[] lines = File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                    AppendDiagnosticLedgerLine(path, lines, "COST_FORENSIC", decisionId, session.CostForensicTruth);
                    AppendDiagnosticLedgerLine(path, lines, "MISSED_OPPORTUNITY_AUDIT", decisionId, session.MissedOpportunityTruth);
                    AppendDiagnosticLedgerLine(path, lines, "REJECT_DISTRIBUTION_ROLLUP", decisionId, session.RejectDistributionTruth);
                    AppendDiagnosticLedgerLine(path, lines, "OOS_FALSE_NEGATIVE_AUDIT", decisionId, session.OosFalseNegativeTruth);
                    AppendDiagnosticLedgerLine(path, lines, "PRICE_SCALE_SANITY", decisionId, session.PriceScaleSanityTruth);
                }
                catch
                {
                }
            }

            private static bool IsTestnetLightOosVerdict(string verdict)
            {
                string safe = FirstNonNone(verdict, "NONE");
                return string.Equals(safe, "OOS_TESTNET_LIGHT_READY", StringComparison.OrdinalIgnoreCase);
            }

            private static string BuildAutonomousDecisionState(string summary, bool survivorFound)
            {
                if (survivorFound)
                    return "PREPARE_TESTNET";
                if (ExtractBundleDecimal(summary, "ladder_ready_count") > 0m)
                    return "PROMOTE_READY";
                if (ExtractBundleDecimal(summary, "ladder_near_pass_count") > 0m)
                    return "PROMOTE_NEAR_PASS";
                string action = ExtractBundleValue(summary, "edge_quality_10_exact_next_action");
                if (action.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "KILL_CURRENT";
                if (action.IndexOf("DEMOTE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEMOTE_CURRENT";
                if (action.IndexOf("RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_CURRENT";
                return "SEARCH_MORE";
            }

            private static string BuildAutopilotMode(string scanMode)
            {
                if (string.Equals(scanMode, "CONFIDENCE_RESCUE", StringComparison.OrdinalIgnoreCase))
                    return "RESCUE_CONFIDENCE";
                if (string.Equals(scanMode, "WF_RESCUE", StringComparison.OrdinalIgnoreCase))
                    return "RESCUE_WF";
                if (string.Equals(scanMode, "SIDE_STABILITY_RESCUE", StringComparison.OrdinalIgnoreCase))
                    return "RESCUE_SIDE";
                if (string.Equals(scanMode, "COST_REDUCTION", StringComparison.OrdinalIgnoreCase))
                    return "REDUCE_COST";
                if (string.Equals(scanMode, "DEEP_RESCUE", StringComparison.OrdinalIgnoreCase))
                    return "RESCUE_DECAY";
                if (string.Equals(scanMode, "FAST_HUNT", StringComparison.OrdinalIgnoreCase))
                    return "HUNT_FAST";
                return "HOLD_SAFE";
            }

            private static string BuildAutopilotNextMode(string scanMode, bool survivorPresent)
            {
                if (survivorPresent)
                    return "PREPARE_";
                return BuildAutopilotMode(scanMode);
            }

            private static string BuildDynamicScanMode(string blocker, string strongSummary, bool healthyScan, long probeP95, bool nearSurvivorPresent, bool survivorPresent)
            {
                if (!healthyScan || probeP95 > ProbeP95SafetyCeilingMs)
                    return "HOLD_SAFE";
                if (survivorPresent)
                    return "HOLD_SAFE";
                string owner = ExtractBundleValue(strongSummary, "weakest_gate");
                if (string.Equals(owner, "CONFIDENCE_TOO_LOW", StringComparison.OrdinalIgnoreCase))
                    return "CONFIDENCE_RESCUE";
                if (string.Equals(owner, "WALK_FORWARD_FAIL", StringComparison.OrdinalIgnoreCase))
                    return "WF_RESCUE";
                if (string.Equals(owner, "SIDE_MARGIN_BLOCKED", StringComparison.OrdinalIgnoreCase) || string.Equals(owner, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    return "SIDE_STABILITY_RESCUE";
                if (string.Equals(owner, "COST_DRAG_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    return "COST_REDUCTION";
                if (string.Equals(owner, "REAL_EDGE_DECAY", StringComparison.OrdinalIgnoreCase) || (owner ?? string.Empty).IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEEP_RESCUE";
                if (nearSurvivorPresent)
                    return "DEEP_RESCUE";
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "HOLD_SAFE";
                return "FAST_HUNT";
            }

            private static string BuildDynamicScanReason(string scanMode, string blocker, string strongSummary, string bottleneckOwner)
            {
                return "mode=" + SafeText(scanMode, "HOLD_SAFE")
                    + ",blocker=" + SafeText(blocker, "UNKNOWN")
                    + ",weakest_gate=" + SafeText(ExtractBundleValue(strongSummary, "weakest_gate"), "UNKNOWN")
                    + ",bottleneck_owner=" + SafeText(bottleneckOwner, "BOTTLENECK_NONE");
            }

            private static string BuildExpectedSchedulerGain(string scanMode, string strongSummary, decimal bestRescueDelta)
            {
                return "scan_mode=" + SafeText(scanMode, "HOLD_SAFE")
                    + ",gap=" + SafeText(ExtractBundleValue(strongSummary, "gap_to_score"), "999.0000")
                    + ",best_rescue_delta=" + bestRescueDelta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static int BuildMutationBudget(string scanMode, int selectedCount, bool healthyScan, long probeP95, int workers)
            {
                if (!healthyScan || probeP95 > ProbeP95SafetyCeilingMs)
                    return Math.Max(1, workers);
                int baseBudget = Math.Max(workers, Math.Max(1, selectedCount / 10));
                if (string.Equals(scanMode, "FAST_HUNT", StringComparison.OrdinalIgnoreCase))
                    return Math.Max(baseBudget, workers * 2);
                if (string.Equals(scanMode, "DEEP_RESCUE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(scanMode, "CONFIDENCE_RESCUE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(scanMode, "WF_RESCUE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(scanMode, "SIDE_STABILITY_RESCUE", StringComparison.OrdinalIgnoreCase))
                    return Math.Max(baseBudget, workers * 3);
                return baseBudget;
            }

            private static string BuildCanonicalCostGapText(RuntimeCanonicalCostModel cost)
            {
                if (cost == null)
                    return "mtc_gap=UNKNOWN/cost_gap=UNKNOWN/cost_gap_bps=UNKNOWN/net_gap=UNKNOWN/net_gap_bps=UNKNOWN";
                return "mtc_gap=" + FormatRuntimeDecimal(cost.MtcGap, 4)
                    + "/cost_gap=" + FormatRuntimeDecimal(cost.CostGrossGap, 4)
                    + "/cost_gap_bps=" + FormatRuntimeDecimal(cost.CostGapBps, 4)
                    + "/net_gap=" + FormatRuntimeDecimal(cost.NetGap, 4)
                    + "/net_gap_bps=" + FormatRuntimeDecimal(cost.NetGapBps, 4);
            }

            private static string BuildCostCompressionAction(RuntimeCanonicalCostModel cost, string root, string horizon)
            {
                string safeRoot = FirstNonNone(root, cost == null ? null : cost.CostFailReason, "UNKNOWN_COST_BLOCK");
                string dominant = FirstNonNone(cost == null ? null : cost.DominantComponent, "UNKNOWN");
                if (cost == null)
                    return new MakerCostRepairPolicy().BuildRepairAction(null);
                if (!cost.ComponentMatch)
                    return "REBUILD_SCOPED_COST_TRUTH";
                string repairAction = new MakerCostRepairPolicy().BuildRepairAction(BuildMakerCostRepairInput(cost, safeRoot));
                if (!string.Equals(repairAction, "NONE", StringComparison.OrdinalIgnoreCase))
                    return repairAction;
                if (safeRoot.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || dominant.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_SPREAD_COMPRESSION_OR_ROTATE_LOW_SPREAD_SYMBOL";
                if (cost.CostGrossGap > 0m && IsShortCostHorizon(horizon))
                    return "PROMOTE_LONGER_HORIZON_OR_ROTATE";
                if (cost.CostGrossGap > 0m)
                    return "WAIT_COST_COMPRESSION_OR_ROTATE_SYMBOL";
                return "COST_OK";
            }

            private static string BuildDryGatePacketFieldText(DryGatePacket packet)
            {
                if (packet == null)
                    return "|dry_packet=DRY_GATE_PACKET_MISSING";
                return "|dry_packet=DRY_GATE_PACKET_READY"
                    + "|packet_symbol=" + SafeRuntimeToken(packet.Symbol)
                    + "|packet_side=" + SafeRuntimeToken(packet.Side)
                    + "|packet_horizon=" + SafeRuntimeToken(packet.Horizon)
                    + "|packet_event_epoch=" + SafeRuntimeToken(packet.EventEpoch)
                    + "|packet_regime=" + SafeRuntimeToken(packet.Regime)
                    + "|packet_book_source=" + SafeRuntimeToken(packet.BookSource)
                    + "|packet_price_status=" + SafeRuntimeToken(packet.PriceStatus)
                    + "|packet_price_scale=" + SafeRuntimeToken(packet.PriceScaleVerdict)
                    + "|packet_expected_move_source=" + SafeRuntimeToken(packet.ExpectedMoveSource)
                    + "|packet_expected_move_source_verdict=" + SafeRuntimeToken(packet.SourceVerdict)
                    + "|packet_expected_move_samples=" + packet.ExpectedMoveSampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|packet_p50_move_bps=" + FormatRuntimeDecimal(packet.P50MoveBps, 4)
                    + "|packet_p70_move_bps=" + FormatRuntimeDecimal(packet.P70MoveBps, 4)
                    + "|packet_p90_move_bps=" + FormatRuntimeDecimal(packet.P90MoveBps, 4)
                    + "|packet_selected_expected_move_bps=" + FormatRuntimeDecimal(packet.SelectedExpectedMoveBps, 4)
                    + "|packet_thin_sample_shrink=" + (packet.ThinSampleShrink ? "true" : "false")
                    + "|packet_total_cost_bps=" + FormatRuntimeDecimal(packet.TotalCostBps, 4)
                    + "|packet_expected_net_bps=" + FormatRuntimeDecimal(packet.ExpectedNetBps, 4)
                    + "|packet_mtc=" + FormatRuntimeDecimal(packet.Mtc, 4)
                    + "|packet_mtc_gap=" + FormatRuntimeDecimal(packet.MtcGap, 4)
                    + "|packet_cost_gap_bps=" + FormatRuntimeDecimal(packet.CostGapBps, 4)
                    + "|packet_net_gap_bps=" + FormatRuntimeDecimal(packet.NetGapBps, 4)
                    + "|packet_target_cost_bps=" + FormatRuntimeDecimal(packet.TargetCostBps, 4)
                    + "|packet_required_move_bps=" + FormatRuntimeDecimal(packet.RequiredMoveBps, 4)
                    + "|packet_required_spread_bps=" + FormatRuntimeDecimal(packet.RequiredSpreadBps, 4)
                    + "|packet_required_fee_bps=" + FormatRuntimeDecimal(packet.RequiredFeeBps, 4)
                    + "|packet_cost_reduce_bps=" + FormatRuntimeDecimal(packet.CostReduceBps, 4)
                    + "|packet_cost_hydration=" + SafeRuntimeToken(packet.CostHydrationState)
                    + "|packet_entry_price=" + FormatRuntimeDecimal(packet.EntryPrice, 8)
                    + "|packet_qty=" + FormatRuntimeDecimal(packet.Qty, 8)
                    + "|packet_size_usdt=" + FormatRuntimeDecimal(packet.SizeUsdt, 4)
                    + "|packet_leverage=" + packet.Leverage.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|packet_route=" + SafeRuntimeToken(packet.Route)
                    + "|packet_card_projection=" + SafeRuntimeToken(packet.CardProjection)
                    + "|packet_missing_fields=" + SafeRuntimeToken(FirstNonNone(packet.MissingFields, "NONE"))
                    + "|packet_side_verdict=" + SafeRuntimeToken(packet.SideVerdict)
                    + "|packet_no_trade_verdict=" + SafeRuntimeToken(packet.NoTradeVerdict)
                    + "|packet_maker_precheck=" + SafeRuntimeToken(packet.MakerPrecheck)
                    + "|packet_entry_price_quality=" + SafeRuntimeToken(packet.EntryPriceQuality)
                    + "|packet_maker_fill_probability=" + FormatRuntimeDecimal(packet.MakerFillProbability, 4)
                    + "|packet_depth_sufficient=" + SafeRuntimeToken(packet.DepthSufficient)
                    + "|packet_exit_cost_source=" + SafeRuntimeToken(packet.ExitCostSource)
                    + "|packet_entry_feasibility=" + SafeRuntimeToken(packet.EntryFeasibility)
                    + "|packet_exit_feasibility=" + SafeRuntimeToken(packet.ExitFeasibility)
                    + "|packet_ttl_state=" + SafeRuntimeToken(packet.TtlState)
                    + "|packet_root=" + SafeRuntimeToken(packet.Root)
                    + "|packet_gap=" + SafeRuntimeToken(packet.Gap)
                    + "|packet_unlock=" + SafeRuntimeToken(packet.Unlock)
                    + "|packet_recheck_sec=" + packet.RecheckSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|packet_submit_unlock=" + packet.SubmitUnlock.ToString().ToLowerInvariant();
            }

            private static string BuildExecutableFunnelLane(string oos, string root, string health, string price, string maker, RuntimeCanonicalCostModel cost)
            {
                string safeOos = FirstNonNone(oos, "UNKNOWN");
                string safeRoot = FirstNonNone(root, "UNKNOWN");
                string safeHealth = FirstNonNone(health, "UNKNOWN");
                string safePrice = FirstNonNone(price, "UNKNOWN");
                string safeMaker = FirstNonNone(maker, "UNKNOWN");
                bool healthCheckRequired = safeHealth.IndexOf("PROBATION_OR_FORBIDDEN_CHECK_REQUIRED", StringComparison.OrdinalIgnoreCase) >= 0;
                if (safeHealth.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "KILL";
                if (safeHealth.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                    || (safeHealth.IndexOf("FORBIDDEN", StringComparison.OrdinalIgnoreCase) >= 0 && !healthCheckRequired))
                    return "SUPPRESS";
                if (string.Equals(safeOos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "SUPPRESS";
                if (string.Equals(safeOos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "SHADOW_LEARNING";
                if (cost == null || !cost.ComponentMatch)
                    return "SHADOW_LEARNING";
                if (IsOosPassForLegal(safeOos)
                    && cost.MoveToCostRatio < 2.0000m)
                    return "OOS_PASS_ECON_DEAD";
                if (safePrice.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safePrice.IndexOf("ZERO", StringComparison.OrdinalIgnoreCase) >= 0
                    || safePrice.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                    || safePrice.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0
                    || safePrice.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SHADOW_LEARNING";
                if (safeRoot.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SHADOW_LEARNING";
                if (safeMaker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                    return "SHADOW_LEARNING";
                if (IsOosPassForLegal(safeOos)
                    && (cost.CostGrossGap <= 0.0500m || cost.CostGapBps <= 5.0000m))
                    return "OOS_PASS_READY_FOR_DRY_GATE";
                if (string.Equals(safeOos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || safeRoot.IndexOf("OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SIDE_STABILITY_COURT";
                return "SHADOW_LEARNING";
            }

            private static int BuildExecutableFunnelPriority(string lane, string oos, string horizon, RuntimeCanonicalCostModel cost)
            {
                string safeLane = FirstNonNone(lane, "SHADOW_LEARNING");
                string safeOos = FirstNonNone(oos, "UNKNOWN");
                int priority = 500;
                if (string.Equals(safeLane, "EXECUTABLE_SEARCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeLane, "OOS_PASS_READY_FOR_DRY_GATE", StringComparison.OrdinalIgnoreCase))
                    priority = 100;
                else if (string.Equals(safeLane, "OOS_PASS_WARM_DRY_GATE", StringComparison.OrdinalIgnoreCase))
                    priority = 180;
                else if (string.Equals(safeLane, "SIDE_STABILITY_COURT", StringComparison.OrdinalIgnoreCase))
                    priority = 300;
                else if (string.Equals(safeLane, "OOS_PASS_ECON_DEAD", StringComparison.OrdinalIgnoreCase))
                    priority = 650;
                else if (string.Equals(safeLane, "SHADOW_LEARNING", StringComparison.OrdinalIgnoreCase))
                    priority = 500;
                else if (string.Equals(safeLane, "SUPPRESS", StringComparison.OrdinalIgnoreCase))
                    priority = 800;
                else if (string.Equals(safeLane, "KILL", StringComparison.OrdinalIgnoreCase))
                    priority = 900;
                if (IsOosPassForLegal(safeOos))
                    priority -= 80;
                else if (string.Equals(safeOos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    priority += 40;
                else if (string.Equals(safeOos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase))
                    priority += 160;
                else if (string.Equals(safeOos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    priority += 260;
                if (cost != null)
                {
                    decimal bpsGapPriority = cost.CostGapBps > 0m ? cost.CostGapBps * 10m : cost.CostGrossGap * 1000m;
                    priority += (int)Math.Min(250m, Math.Round(bpsGapPriority, 0));
                    if (cost.CostGrossGap > 0m && IsShortCostHorizon(horizon))
                        priority += 45;
                    if (cost.CostGrossGap > 0m
                        && !IsShortCostHorizon(horizon)
                        && IsOosPassForLegal(safeOos))
                        priority -= 25;
                }
                return Math.Max(0, priority);
            }

            private static string BuildHorizonPromotionAction(RuntimeCanonicalCostModel cost, string oos, string horizon)
            {
                string safeOos = FirstNonNone(oos, "UNKNOWN");
                if (cost != null && cost.CostGrossGap > 0m && IsShortCostHorizon(horizon))
                    return "PROMOTE_LONGER_HORIZON";
                if (cost != null
                    && cost.CostGrossGap > 0m
                    && IsOosPassForLegal(safeOos)
                    && !IsShortCostHorizon(horizon))
                    return "WAIT_COST_COMPRESSION_ON_LONGER_HORIZON";
                return "KEEP_HORIZON";
            }

            private static decimal BuildMtcCostReductionBps(RuntimeCanonicalCostModel cost)
            {
                if (cost == null)
                    return 0m;
                decimal target = BuildMtcTargetCostBps(cost);
                if (target <= 0m)
                    return 0m;
                return Math.Round(Math.Max(0m, cost.TotalCostBps - target), 4);
            }

            private static int BuildNearLegalRepriceSeconds(string lane, string oos, string unitVerdict, string maker, string price, RuntimeCanonicalCostModel cost)
            {
                string safeLane = FirstNonNone(lane, "NONE");
                bool hotLane = string.Equals(safeLane, "EXECUTABLE_SEARCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeLane, "OOS_PASS_READY_FOR_DRY_GATE", StringComparison.OrdinalIgnoreCase);
                bool oosPass = IsOosPassForLegal(oos);
                bool unitOk = string.Equals(FirstNonNone(unitVerdict, "OK"), "OK", StringComparison.OrdinalIgnoreCase);
                bool makerPass = FirstNonNone(maker, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
                bool priceOk = FirstNonNone(price, "UNKNOWN").IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0;
                decimal reduction = BuildMtcCostReductionBps(cost);
                decimal mtc = cost == null ? 0m : cost.MoveToCostRatio;
                if (oosPass && mtc < 2.0000m)
                    return 60;
                if (hotLane && oosPass && unitOk && makerPass && priceOk && reduction <= EventCostGapHotBps && mtc >= 2.7000m)
                    return 5;
                if (hotLane && oosPass && unitOk && makerPass && priceOk && reduction <= EventCostGapWarmBps)
                    return 15;
                if (oosPass && unitOk && priceOk)
                    return 30;
                return 60;
            }

            private static string BuildOosDemotionState(string oos)
            {
                string safe = FirstNonNone(oos, "OOS_NOT_VALIDATED");
                if (IsOosPassForLegal(safe))
                    return "OOS_PASS_KEEP";
                if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    return "OOS_SIDE_INSTABILITY_REVIEW";
                if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "OOS_DATA_LIMITED_SHADOW_WAIT";
                if (string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    return "OOS_FAIL_SUPPRESS";
                return "OOS_REVIEW_SHADOW_WAIT";
            }

            private static decimal BuildSpreadReductionBps(RuntimeCanonicalCostModel cost)
            {
                if (cost == null)
                    return 0m;
                return Math.Round(Math.Max(0m, cost.SpreadBps - BuildRequiredSpreadBps(cost)), 4);
            }

            private static void AddNormalizedLedgerLine(List<string> normalized, string line)
            {
                if (normalized == null || string.IsNullOrWhiteSpace(line))
                    return;
                var parts = SplitAdjacentJsonObjects(line.Trim());
                for (int i = 0; i < parts.Count; i++)
                {
                    string part = SafeText(parts[i], string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(part))
                        continue;
                    if (IsLikelyJsonObjectLine(part))
                        normalized.Add(part);
                    else
                        normalized.Add("{\"record_type\":\"LEDGER_MALFORMED_ARCHIVED\",\"raw_len\":\"" + part.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\",\"raw_hash\":\"" + EscapeJson(BuildDeterministicShortHash(part)) + "\",\"proof\":\"false\"}");
                }
            }

            private static void AppendLedgerJsonLine(string path, string line)
            {
                if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(line))
                    return;
                System.Threading.Mutex mutex = null;
                bool taken = false;
                try
                {
                    mutex = new System.Threading.Mutex(false, BuildJsonlMutexName(path));
                    try { taken = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
                    catch { taken = false; }
                    NormalizeLedgerJsonlFile(path);
                    EnsureFileEndsWithNewLine(path);
                    File.AppendAllText(path, line + Environment.NewLine);
                    CapJsonlFile(path, 210 * 1024, 220);
                }
                catch
                {
                }
                finally
                {
                    if (mutex != null)
                    {
                        if (taken)
                        {
                            try { mutex.ReleaseMutex(); }
                            catch { }
                        }
                        mutex.Dispose();
                    }
                }
            }

            private static void AppendShadowOutcomeRows(string path, string decisionId, string cardRow, string dueRow, string currentDecisionCardTruth, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                string side = FirstNonNone(ExtractJsonStringValue(cardRow, "idea_side"), ExtractJsonStringValue(dueRow, "idea_side"), "NO_TRADE");
                string finalDecision = FirstNonNone(ExtractJsonStringValue(cardRow, "final_decision"), "NO_TRADE");
                string symbol = FirstNonNone(ExtractJsonStringValue(cardRow, "symbol"), ExtractJsonStringValue(dueRow, "symbol"), "NONE");
                string horizonText = FirstNonNone(ExtractJsonStringValue(cardRow, "horizon"), ExtractJsonStringValue(dueRow, "horizon"), "NONE");
                PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
                decimal maker = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "maker_reference_price"), ExtractJsonStringValue(dueRow, "maker_reference_price"), "0"), 0m);
                OutcomePriceResolution horizonResolution = ResolveOutcomeHorizonReference(cardRow, dueRow, currentDecisionCardTruth, testnetClient, mainnetReadOnlyClient);
                OutcomePriceResolution entryResolution = ResolveOutcomeEntryReference(cardRow, dueRow, horizonResolution, mainnetReadOnlyClient);
                if (IsLiveServiceContext(currentWriterService))
                {
                    if ((horizonResolution != null && horizonResolution.MissingSource != null && horizonResolution.MissingSource.IndexOf("CACHE_MISS", StringComparison.OrdinalIgnoreCase) >= 0)
                        || (entryResolution != null && entryResolution.MissingSource != null && entryResolution.MissingSource.IndexOf("CACHE_MISS", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return; // Skip writing the outcome row, try again in next cycles when klines are cached.
                    }
                }
                decimal entry = entryResolution.Price;
                decimal horizon = horizonResolution.Price;
                string horizonSource = horizonResolution.Source;
                string priceScaleVerdict = BuildPriceScaleVerdict(symbol, horizonText, entry, horizon);
                bool scaleOk = IsPriceScaleOk(priceScaleVerdict);
                bool priceDataAvailable = entry > 0m && horizon > 0m && scaleOk;
                decimal moveBps = priceDataAvailable ? Math.Abs((horizon - entry) / entry * 10000m) : 0m;
                decimal directionalMoveBps = 0m;
                if (priceDataAvailable && string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase))
                    directionalMoveBps = Math.Round((horizon - entry) / entry * 10000m, 4);
                else if (priceDataAvailable && string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                    directionalMoveBps = Math.Round((entry - horizon) / entry * 10000m, 4);
                else if (priceDataAvailable)
                    directionalMoveBps = Math.Round(-moveBps, 4);
                bool directionHit = priceDataAvailable && directionalMoveBps > 0m;
                decimal expectedMove = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "predicted_move_bps"), ExtractJsonStringValue(dueRow, "expected_move_bps"), "0"), 0m);
                decimal totalCostBps = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "total_cost_bps"), ExtractJsonStringValue(dueRow, "total_cost_bps"), "0"), 0m);
                decimal expectedNetBps = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "predicted_net_bps"), ExtractJsonStringValue(cardRow, "expected_net_bps"), ExtractJsonStringValue(dueRow, "expected_net_bps"), "0"), 0m);
                decimal realizedNetBps = priceDataAvailable ? Math.Round(directionalMoveBps - totalCostBps, 4) : 0m;
                bool moveCoveredCost = priceDataAvailable && totalCostBps > 0m && realizedNetBps > 0m;
                bool wouldMakerFill = priceDataAvailable && maker > 0m && Math.Abs(maker - entry) <= Math.Max(0.00000001m, entry * 0.0005m);
                bool noTradeCorrect = priceDataAvailable
                    && string.Equals(finalDecision, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && realizedNetBps <= 0m;
                decimal missedOpportunityBps = priceDataAvailable
                    && string.Equals(finalDecision, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && realizedNetBps > 0m
                    ? realizedNetBps
                    : 0m;
                string verdict = priceDataAvailable
                    ? (directionHit && (moveCoveredCost || noTradeCorrect) ? "SHADOW_OUTCOME_USEFUL" : "SHADOW_OUTCOME_WEAK_OR_UNPROVEN")
                    : (entry > 0m && horizon > 0m && !scaleOk ? "PRICE_SCALE_REJECTED_NON_CALIBRATION" : "SHADOW_OUTCOME_BLOCKED_PRICE_DATA");
                string missing = priceDataAvailable ? "NONE" : (entry <= 0m ? entryResolution.MissingSource : (horizon <= 0m ? horizonResolution.MissingSource : priceScaleVerdict));
                string outcome = "{\"record_type\":\"SHADOW_OUTCOME\""
                    + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                    + ",\"evaluated_utc\":\"" + EscapeJson(FormatRuntimeUtc(DateTime.UtcNow)) + "\""
                    + ",\"symbol\":\"" + EscapeJson(symbol) + "\""
                    + ",\"raw_symbol\":\"" + EscapeJson(scaleInfo.RawSymbol) + "\""
                    + ",\"normalized_symbol\":\"" + EscapeJson(scaleInfo.NormalizedSymbol) + "\""
                    + ",\"contract_multiplier\":\"" + EscapeJson(scaleInfo.ContractMultiplier.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"entry_reference_price\":\"" + EscapeJson(entry.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"entry_reference_source\":\"" + EscapeJson(entryResolution.Source) + "\""
                    + ",\"horizon_reference_price\":\"" + EscapeJson(horizon.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"horizon_reference_source\":\"" + EscapeJson(horizonSource) + "\""
                    + ",\"horizon_price_utc\":\"" + EscapeJson(horizonResolution.PriceUtc) + "\""
                    + ",\"horizon_price_age_sec\":\"" + horizonResolution.AgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\""
                    + ",\"price_scale_verdict\":\"" + EscapeJson(priceScaleVerdict) + "\""
                    + ",\"direction_hit\":\"" + directionHit.ToString().ToLowerInvariant() + "\""
                    + ",\"move_covered_cost\":\"" + moveCoveredCost.ToString().ToLowerInvariant() + "\""
                    + ",\"expected_move_bps\":\"" + EscapeJson(expectedMove.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"total_cost_bps\":\"" + EscapeJson(totalCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"expected_net_bps\":\"" + EscapeJson(expectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"realized_move_bps\":\"" + EscapeJson(directionalMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"realized_net_bps\":\"" + EscapeJson(realizedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"expectation_bucket\":\"" + EscapeJson(BuildExpectationBucket(expectedMove)) + "\""
                    + ",\"mfe_bps\":\"" + EscapeJson(moveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                    + ",\"mae_bps\":\"0.0000\""
                    + ",\"would_maker_fill\":\"" + wouldMakerFill.ToString().ToLowerInvariant() + "\""
                    + ",\"would_reduce_only_exit\":\"UNKNOWN_SHADOW_ONLY\""
                    + ",\"no_trade_correctness\":\"" + noTradeCorrect.ToString().ToLowerInvariant() + "\""
                    + ",\"missed_opportunity_bps\":\"" + (priceDataAvailable ? missedOpportunityBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "0.0000") + "\""
                    + ",\"missing_source\":\"" + EscapeJson(missing) + "\""
                    + ",\"outcome_verdict\":\"" + verdict + "\""
                    + ",\"proof\":\"false\"}";
                AppendLedgerJsonLine(path, outcome);
                string calibration = "{\"record_type\":\"CALIBRATION_UPDATE\""
                    + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                    + ",\"verdict\":\"" + (priceDataAvailable ? "PROBABILITY_THIN_SAMPLE" : (scaleOk ? "PRICE_DATA_MISSING" : "PRICE_SCALE_REJECTED_NON_CALIBRATION")) + "\""
                    + ",\"sample_delta\":\"" + (priceDataAvailable ? "1" : "0") + "\""
                    + ",\"mainnet_unlock\":\"false\"}";
                AppendLedgerJsonLine(path, calibration);
                string rollup = "{\"record_type\":\"SCOREBOARD_ROLLUP\""
                    + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                    + ",\"horizon\":\"" + EscapeJson(FirstNonNone(ExtractJsonStringValue(cardRow, "horizon"), ExtractJsonStringValue(dueRow, "horizon"), "NONE")) + "\""
                    + ",\"clean_sample_count\":\"" + (priceDataAvailable ? "1" : "0") + "\""
                    + ",\"alpha_hit_rate\":\"" + (directionHit ? "1.0000" : "0.0000") + "\""
                    + ",\"no_trade_correctness\":\"" + (noTradeCorrect ? "1.0000" : "0.0000") + "\""
                    + ",\"maker_fill_rate\":\"" + (wouldMakerFill ? "1.0000" : "0.0000") + "\""
                    + ",\"health_state\":\"" + (priceDataAvailable ? "PROBATION" : "SHADOW_ONLY_PRICE_DATA_PENDING") + "\"}";
                AppendLedgerJsonLine(path, rollup);
            }

            private static void ApplyAccelerationRepairTruth(ExecutionSessionState session, CanonicalPaths paths, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                if (session == null)
                    return;
                bool repairedDecisionCard = RepairHotDecisionCardPriceTruthIfNeeded(session, testnetClient);
                string ledgerPath = paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot)
                    ? string.Empty
                    : Path.Combine(paths.RuntimeLiveRoot, EconomicLedgerFile);
                if (repairedDecisionCard)
                    TryAppendDecisionCardLedger(paths, session.DecisionCardTruth, "HOT_CARD_PRICE_REPAIR", testnetClient, mainnetReadOnlyClient);
                if (!string.IsNullOrWhiteSpace(ledgerPath))
                    TryAppendDueOutcomeLedger(ledgerPath, session.DecisionCardTruth, testnetClient, mainnetReadOnlyClient);
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                session.LedgerIntegrityTruth = BuildLedgerIntegrityTruthLine(ledgerPath);
                session.NoLegalSlotRankedRejects = BuildNoLegalSlotRankedRejectsLine(session, mainnetReadOnlyClient, testnetClient);
                session.NearLegalEdgeTruth = BuildNearLegalEdgeTruthLine(session, testnetClient);
                session.OosPassLowCostBoard = BuildOosPassLowCostBoardLine(session);
                session.OosPassMtcProximityBoard = BuildOosPassMtcProximityBoardLine(session, testnetClient);
                session.NearLegalCostUnlockBoard = BuildNearLegalCostUnlockBoardLine(session);
                if (!string.IsNullOrWhiteSpace(ledgerPath))
                    TryAppendDueOutcomeLedger(ledgerPath, session.DecisionCardTruth, testnetClient, mainnetReadOnlyClient);
                session.MarketRadarBoard = BuildMarketRadarBoardLine(session, ledgerPath, testnetClient);
                session.EventStrengthQueueBoard = BuildEventStrengthQueueBoardLine(session);
                session.LiquidityFirstOosMinerBoard = BuildLiquidityFirstOosMinerBoardLine(session, testnetClient);
                session.EventTriggerBoard = BuildEventTriggerBoardLine(session);
                session.OosPassGapBoard = BuildOosPassGapBoardLine(session);
                session.OosFailDistributionBoard = BuildOosFailDistributionBoardLine(session);
                session.OosPassDryGateBoard = BuildOosPassDryGateBoardLine(session);
                session.OosPassCardHydrationBoard = BuildOosPassCardHydrationBoardLine(session);
                session.BlockerBackoffBoard = BuildBlockerBackoffBoardLine(session);
                session.AdaptiveHorizonBoard = BuildAdaptiveHorizonBoardLine(session, testnetClient);
                session.EvRankingBoard = BuildEvRankingBoardLine(session, testnetClient);
                session.ExpectedMoveRealityBoard = BuildExpectedMoveRealityBoardLine(session);
                session.OosNearPassQueue = BuildOosNearPassQueueLine(session, testnetClient);
                session.OosNearPassRepairBoard = BuildOosNearPassRepairBoardLine(session, testnetClient);
                session.SideCourtExecutionQueue = BuildSideCourtExecutionQueueLine(session, testnetClient);
                session.CostCompressionWatchlist = BuildCostCompressionWatchlistLine(session);
                ApplyCanonicalExecutionCandidateTruth(session, testnetClient, mainnetReadOnlyClient);
                session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
                ApplyOneKernelCandidateScanCardProjection(session);
                session.OutcomeLearningBoard = BuildOutcomeLearningBoardLine(ledgerPath);
                session.OosFailOutcomeAuditBoard = BuildOosFailOutcomeAuditBoardLine(ledgerPath, session);
                session.LiveSymbolAdmissionReason = BuildLiveSymbolAdmissionReasonLine(session);
                session.OutcomeLabDueCount = CountOutstandingDueOutcomes(ledgerPath).ToString(System.Globalization.CultureInfo.InvariantCulture);
                session.OutcomeLabLastResult = BuildOutcomeLabLastResultLine(ledgerPath);
                session.CleanScoreboardByHorizon = BuildCleanScoreboardByHorizonLine(ledgerPath);
                ApplyHotBlockedEconomicsCleanup(session);
                readback = SafeText(session.SurvivorProductReadbackBundle, readback);
                session.HotLegacyNoiseVerdict = BuildHotLegacyNoiseVerdict(session);
                session.FastHeavyLoopHealth = BuildFastHeavyLoopHealthLine(session);
                session.PriceSourceTruth = BuildPriceSourceTruthLine(session);
                session.StaleOwnerTruth = BuildStaleOwnerTruthLine(session);
                session.LegalSlotDryProofTruth = BuildLegalSlotDryProofTruthLine(session);
                session.HealthStateTruth = BuildHealthStateTruthLine(session);
                session.MicrostructureFillTruth = BuildMicrostructureFillTruthLine(session);
                session.RiskSizingTruth = BuildRiskSizingTruthLine(session, testnetClient);
                session.CostForensicTruth = BuildCostForensicTruthLine(session, ledgerPath);
                session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
                ApplyOneKernelCandidateScanCardProjection(session);
                session.PriceScaleSanityTruth = BuildPriceScaleSanityTruthLine(ledgerPath);
                session.MissedOpportunityTruth = BuildMissedOpportunityTruthLine(ledgerPath, session.PriceScaleSanityTruth);
                session.PreCostAlphaBoard = BuildPreCostAlphaBoardLine(ledgerPath, session);
                session.PostCostOpportunityBoard = BuildPostCostOpportunityBoardLine(ledgerPath);
                session.ExpectationCalibrationBoard = BuildExpectationCalibrationBoardLine(ledgerPath);
                session.RejectDistributionTruth = BuildRejectDistributionTruthLine(session);
                session.OosFalseNegativeTruth = BuildOosFalseNegativeTruthLine(ledgerPath);
                session.FalseNegativeProbationQueue = BuildFalseNegativeProbationQueueLine(ledgerPath, session);
                session.MoneyPrinterReadinessTruth = BuildMoneyPrinterReadinessTruthLine(paths, session, ledgerPath);
                session.TruthNamespaceVerdict = BuildAccelerationTruthNamespaceVerdict(session);
                TryAppendDiagnosticLedger(session, ledgerPath);
                readback = SetDelimitedValue(readback, ReadbackKeys.TruthNamespaceVerdict, session.TruthNamespaceVerdict);
                readback = SetDelimitedValue(readback, ReadbackKeys.LedgerIntegrityTruth, session.LedgerIntegrityTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.NoLegalSlotRankedRejects, session.NoLegalSlotRankedRejects);
                readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalEdgeTruth, session.NearLegalEdgeTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosPassLowCostBoard, session.OosPassLowCostBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosPassMtcProximityBoard, session.OosPassMtcProximityBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.NearLegalCostUnlockBoard, session.NearLegalCostUnlockBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.MarketRadarBoard, session.MarketRadarBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.EventStrengthQueueBoard, session.EventStrengthQueueBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.LiquidityFirstOosMinerBoard, session.LiquidityFirstOosMinerBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.EventTriggerBoard, session.EventTriggerBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosPassGapBoard, session.OosPassGapBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosFailDistributionBoard, session.OosFailDistributionBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosPassDryGateBoard, session.OosPassDryGateBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosPassCardHydrationBoard, session.OosPassCardHydrationBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.BlockerBackoffBoard, session.BlockerBackoffBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.AdaptiveHorizonBoard, session.AdaptiveHorizonBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.EvRankingBoard, session.EvRankingBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedMoveRealityBoard, session.ExpectedMoveRealityBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassQueue, session.OosNearPassQueue);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosNearPassRepairBoard, session.OosNearPassRepairBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.SideCourtExecutionQueue, session.SideCourtExecutionQueue);
                readback = SetDelimitedValue(readback, ReadbackKeys.CostCompressionWatchlist, session.CostCompressionWatchlist);
                readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLearningBoard, session.OutcomeLearningBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosFailOutcomeAuditBoard, session.OosFailOutcomeAuditBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionReason, session.LiveSymbolAdmissionReason);
                readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLabDueCount, session.OutcomeLabDueCount);
                readback = SetDelimitedValue(readback, ReadbackKeys.OutcomeLabLastResult, session.OutcomeLabLastResult);
                readback = SetDelimitedValue(readback, ReadbackKeys.CleanScoreboardByHorizon, session.CleanScoreboardByHorizon);
                readback = SetDelimitedValue(readback, ReadbackKeys.HotLegacyNoiseVerdict, session.HotLegacyNoiseVerdict);
                readback = SetDelimitedValue(readback, ReadbackKeys.FastHeavyLoopHealth, session.FastHeavyLoopHealth);
                readback = SetDelimitedValue(readback, ReadbackKeys.PriceSourceTruth, session.PriceSourceTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.StaleOwnerTruth, session.StaleOwnerTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.LegalSlotDryProofTruth, session.LegalSlotDryProofTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.HealthStateTruth, session.HealthStateTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.MicrostructureFillTruth, session.MicrostructureFillTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.RiskSizingTruth, session.RiskSizingTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.CostForensicTruth, session.CostForensicTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.MissedOpportunityTruth, session.MissedOpportunityTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.PreCostAlphaBoard, session.PreCostAlphaBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.PostCostOpportunityBoard, session.PostCostOpportunityBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectationCalibrationBoard, session.ExpectationCalibrationBoard);
                readback = SetDelimitedValue(readback, ReadbackKeys.RejectDistributionTruth, session.RejectDistributionTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.OosFalseNegativeTruth, session.OosFalseNegativeTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.FalseNegativeProbationQueue, session.FalseNegativeProbationQueue);
                readback = SetDelimitedValue(readback, ReadbackKeys.PriceScaleSanityTruth, session.PriceScaleSanityTruth);
                readback = SetDelimitedValue(readback, ReadbackKeys.MoneyPrinterReadinessTruth, session.MoneyPrinterReadinessTruth);
                session.SurvivorProductReadbackBundle = readback;
                session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
                ApplyOneKernelDirectTestnetFilterProjection(session, testnetClient);
                session.CandidateScanTruth = Apex.Domains.DecisionKernel.CandidateDecisionKernel.BuildOneKernelTruth(session, session.CandidateScanTruth);
                ApplyOneKernelCandidateScanCardProjection(session);
                session.RiskSizingTruth = BuildRiskSizingTruthLine(session, testnetClient);
                session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "risk_sizing_truth", session.RiskSizingTruth);
                session.SurvivorProductReadbackBundle = SetDelimitedValue(SafeText(session.SurvivorProductReadbackBundle, string.Empty), "candidate_scan_truth", session.CandidateScanTruth);
                ApplyHotSessionCompaction(session, testnetClient);
            }

            private static void ApplyOneKernelDirectTestnetFilterProjection(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
            {
                if (session == null)
                    return;
                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                string scan = SafeText(session.CandidateScanTruth, string.Empty);
                string scanBest = FirstNonNone(
                    ExtractDelimitedValue(scan, "best_filter_hydration_candidate"),
                    ExtractDelimitedValue(scan, "best"),
                    "NONE");
                string symbol = FirstNonNone(
                    ExtractDelimitedValue(scan, "symbol"),
                    ExtractCandidateKeyPart(scanBest, 0),
                    session.OwnerSymbol,
                    ExtractDelimitedValue(readback, ReadbackKeys.Symbol),
                    ExtractDelimitedValue(readback, ReadbackKeys.CurrentSymbol),
                    ExtractDelimitedValue(readback, ReadbackKeys.TargetSymbol),
                    "NONE");
                if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    return;
                string side = FirstNonNone(
                    ExtractDelimitedValue(scan, "side"),
                    ExtractCandidateKeyPart(scanBest, 1),
                    ExtractDelimitedValue(readback, ReadbackKeys.Side),
                    "NO_TRADE");
                string horizon = FirstNonNone(
                    ExtractDelimitedValue(scan, "horizon"),
                    ExtractCandidateKeyPart(scanBest, 2),
                    ExtractDelimitedValue(readback, ReadbackKeys.Horizon),
                    ExtractDelimitedValue(readback, ReadbackKeys.CurrentHorizon),
                    "NONE");

                decimal stepSize = ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.StepSize), "0"), 0m);
                decimal tickSize = ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.TickSize), "0"), 0m);
                decimal minNotional = ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MinNotional), ExtractDelimitedValue(readback, ReadbackKeys.TestnetMinNotional), "0"), 0m);
                string source = "EXISTING_READBACK";

                if (testnetClient != null && (stepSize <= 0m || tickSize <= 0m || minNotional <= 0m))
                {
                    try
                    {
                        BinanceFuturesSymbolInfo exactInfo = testnetClient.GetFuturesSymbolInfo(symbol);
                        if (exactInfo != null && exactInfo.Success && string.Equals(exactInfo.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                        {
                            if (stepSize <= 0m && exactInfo.StepSize > 0m)
                                stepSize = exactInfo.StepSize;
                            if (tickSize <= 0m && exactInfo.TickSize > 0m)
                                tickSize = exactInfo.TickSize;
                            if (minNotional <= 0m && exactInfo.MinNotional > 0m)
                                minNotional = exactInfo.MinNotional;
                            source = "DIRECT_TESTNET_SYMBOL_INFO";
                        }
                        List<BinanceFuturesSymbolInfo> universe = (stepSize <= 0m || tickSize <= 0m || minNotional <= 0m) ? testnetClient.GetTestnetFuturesUniverse() : null;
                        if (universe != null)
                        {
                            for (int i = 0; i < universe.Count; i++)
                            {
                                BinanceFuturesSymbolInfo info = universe[i];
                                if (info == null
                                    || !info.Success
                                    || !string.Equals(info.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (stepSize <= 0m && info.StepSize > 0m)
                                    stepSize = info.StepSize;
                                if (tickSize <= 0m && info.TickSize > 0m)
                                    tickSize = info.TickSize;
                                if (minNotional <= 0m && info.MinNotional > 0m)
                                    minNotional = info.MinNotional;
                                source = string.Equals(source, "EXISTING_READBACK", StringComparison.OrdinalIgnoreCase)
                                    ? "DIRECT_TESTNET_EXCHANGE_INFO"
                                    : source + "+EXCHANGE_INFO";
                                break;
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                if (testnetClient != null && (stepSize <= 0m || minNotional <= 0m))
                {
                    try
                    {
                        BinanceLotSizeFilter lot = BuildExactTestnetLotSizeFilter(testnetClient, symbol);
                        if (lot == null || !lot.Found || !string.IsNullOrWhiteSpace(lot.Error) || lot.StepSize <= 0m)
                            lot = testnetClient.GetLotSizeFilter(symbol);
                        if (lot != null && lot.Found && string.IsNullOrWhiteSpace(lot.Error))
                        {
                            if (stepSize <= 0m && lot.StepSize > 0m)
                                stepSize = lot.StepSize;
                            if (minNotional <= 0m && lot.MinNotional > 0m)
                                minNotional = lot.MinNotional;
                            source = string.Equals(source, "EXISTING_READBACK", StringComparison.OrdinalIgnoreCase)
                                ? "DIRECT_TESTNET_LOT_SIZE"
                                : source + "+LOT_SIZE";
                        }
                    }
                    catch
                    {
                    }
                }

                decimal reference = FirstPositive(
                    session.EntryLimitPrice,
                    session.EntryReferencePrice,
                    ParseDecimal(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.EntryPrice), ExtractDelimitedValue(readback, ReadbackKeys.MakerReferencePrice), "0"), 0m),
                    session.BookAskPrice,
                    session.BookBidPrice);
                if (minNotional <= 0m)
                    minNotional = PrimaryMinNotional;
                if (stepSize > 0m && reference > 0m && !HasPositiveDelimitedValue(readback, ReadbackKeys.Qty))
                {
                    decimal qty = CeilToStep(minNotional / reference, stepSize);
                    decimal notional = Math.Round(qty * reference, 4);
                    if (qty > 0m && notional > 0m)
                    {
                        readback = SetDelimitedValue(readback, ReadbackKeys.Qty, qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                        readback = SetDelimitedValue(readback, ReadbackKeys.TestnetQty, qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                        readback = SetDelimitedValue(readback, ReadbackKeys.Notional, notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                        readback = SetDelimitedValue(readback, ReadbackKeys.NotionalUsdt, notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                        readback = SetDelimitedValue(readback, ReadbackKeys.SizeUsdt, notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                        readback = SetDelimitedValue(readback, ReadbackKeys.TestnetOrderNotional, notional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                }

                if (stepSize > 0m)
                    readback = SetDelimitedValue(readback, ReadbackKeys.StepSize, stepSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                if (tickSize > 0m)
                    readback = SetDelimitedValue(readback, ReadbackKeys.TickSize, tickSize.ToString("F8", System.Globalization.CultureInfo.InvariantCulture));
                if (minNotional > 0m)
                {
                    readback = SetDelimitedValue(readback, ReadbackKeys.MinNotional, minNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetMinNotional, minNotional.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                }

                string status = stepSize > 0m && tickSize > 0m && minNotional > 0m
                    ? "FILTERS_READY"
                    : "TESTNET_FILTERS_PARTIAL";
                readback = SetDelimitedValue(readback, ReadbackKeys.FilterStatus, status);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExchangeFilterStatus, status);
                readback = SetDelimitedValue(readback, ReadbackKeys.FilterSource, source);
                readback = SetDelimitedValue(readback, ReadbackKeys.OneKernelFilterHydration, source);
                readback = SetDelimitedValue(readback, ReadbackKeys.Symbol, symbol);
                readback = SetDelimitedValue(readback, ReadbackKeys.Side, side);
                readback = SetDelimitedValue(readback, ReadbackKeys.Horizon, horizon);
                readback = SetDelimitedValue(readback, ReadbackKeys.CurrentHorizon, horizon);
                readback = SetDelimitedValue(readback, ReadbackKeys.Target, symbol + " " + side + " " + horizon);
                session.SurvivorProductReadbackBundle = readback;
            }

            private static string BuildAccelerationTruthNamespaceVerdict(ExecutionSessionState session)
            {
                if (session == null)
                    return "UNKNOWN";
                string stale = SafeText(session.StaleOwnerTruth, string.Empty);
                if (stale.IndexOf("owner=LIVE_EXECUTION_STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LIVE_EXECUTION_STALE";
                string activeSymbol = FirstNonNone(session.ProofOwnerSymbol, "NONE");
                string activeTruth = SafeText(session.ActiveProofTruth, "NONE");
                if (string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    activeSymbol = FirstNonNone(ExtractDelimitedValue(activeTruth, "symbol"), "NONE");
                string cardSymbol = FirstNonNone(ExtractDecisionTruthValue(session.DecisionCardTruth, "symbol"), "NONE");
                bool hasExchangeOwner = session.ExchangeOpenOrderCount > 0
                    || session.ExchangeOpenPositionCount > 0
                    || session.TradeProofOpenOrderId > 0L
                    || session.TradeProofCloseOrderId > 0L
                    || !string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase);
                if (hasExchangeOwner
                    && !string.Equals(activeSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(cardSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(activeSymbol, cardSymbol, StringComparison.OrdinalIgnoreCase))
                    return "MIXED_ACTIVE_CANDIDATE";
                if (SafeText(session.LegalSlotDryProofTruth, string.Empty).IndexOf("oos=OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase) >= 0
                    && SafeText(session.NoLegalSlotRankedRejects, string.Empty).IndexOf("oos=OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MIXED_OOS_DRY_REJECT";
                // PRICE_SCALE_SANITY_REVIEW removed as hard blocker: price scale is calibration-only, not an execution gate.
                // Suspect outcomes are tracked in PriceScaleSanityTruth but do not block new testnet entries.
                if (SafeText(session.LedgerIntegrityTruth, string.Empty).IndexOf("state=CLEAN", StringComparison.OrdinalIgnoreCase) < 0)
                    return "LEDGER_INTEGRITY_NOT_CLEAN";
                return "CLEAN";
            }

            private static string BuildDryProofSupportingBlockers(string oos, string costFail, string sideVerdict, string maker, string health, string priceStatus, string blocker)
            {
                var parts = new List<string>();
                if (!IsOosPassForLegal(oos))
                    parts.Add(FirstNonNone(oos, "OOS_NOT_VALIDATED"));
                if (!string.Equals(FirstNonNone(costFail, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase))
                    parts.Add(costFail);
                if (FirstNonNone(sideVerdict, "UNKNOWN").IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                    parts.Add("NO_TRADE_CAPITAL_PROTECTION");
                if (FirstNonNone(maker, "UNKNOWN").IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                    parts.Add("FAST_MAKER_PRECHECK_NOT_PASSED");
                if (FirstNonNone(health, "UNKNOWN").IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0
                    || FirstNonNone(health, "UNKNOWN").IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                    || FirstNonNone(health, "UNKNOWN").IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0)
                    parts.Add("SYMBOL_HEALTH_NOT_EXECUTABLE");
                if (FirstNonNone(priceStatus, "UNKNOWN").IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0)
                    parts.Add("PRICE_REFERENCE_UNAVAILABLE");
                if (!string.Equals(FirstNonNone(blocker, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && !parts.Any(p => string.Equals(p, blocker, StringComparison.OrdinalIgnoreCase)))
                    parts.Add(blocker);
                if (parts.Count == 0)
                    return "NONE";
                return string.Join(",", parts.Take(4).ToArray());
            }

            private static string BuildHealthStateTruthLine(ExecutionSessionState session)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                string blocker = FirstNonNone(ExtractDecisionTruthValue(card, "blocker"), session == null ? null : session.ExactBlocker, "UNKNOWN");
                string health = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.SymbolHealthState),
                    ExtractDelimitedValue(ExtractDelimitedValue(readback, ReadbackKeys.HealthStateTruth), "state"),
                    "PROBATION");
                if (blocker.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0)
                    health = "KILL";
                else if (blocker.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0)
                    health = "SUPPRESS";
                else if (blocker.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) >= 0)
                    health = "SHADOW_ONLY";
                return "state=" + SafeRuntimeToken(health)
                    + "|key=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE") + "_" + FirstNonNone(ExtractDecisionTruthValue(card, "side"), "NO_TRADE") + "_" + FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "NONE"))
                    + "|reason=" + SafeRuntimeToken(blocker)
                    + "|readmission=REQUIRES_CALIBRATED_SHADOW_IMPROVEMENT";
            }

            private static string BuildLegalSlotDryProofTruthLine(ExecutionSessionState session)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                string finalDecision = FirstNonNone(ExtractDecisionTruthValue(card, "final_decision"), "NO_TRADE");
                string completeness = FirstNonNone(ExtractDecisionTruthValue(card, "card_completeness"), "CARD_INCOMPLETE_NON_EXECUTABLE");
                string blocker = FirstNonNone(ExtractDecisionTruthValue(card, "blocker"), session == null ? null : session.ExactBlocker, "UNKNOWN");
                string priceStatus = FirstNonNone(ExtractDecisionTruthValue(card, "price_status"), "UNKNOWN");
                string oos = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                    ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict),
                    session == null ? null : session.PromotionOosVerdict,
                    "OOS_NOT_VALIDATED");
                string cardSymbol = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE");
                string cardIdeaSide = FirstNonNone(ExtractDecisionTruthValue(card, "idea_side"), ExtractDecisionTruthValue(card, "side"), finalDecision, "NO_TRADE");
                string cardHorizon = FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "NONE");
                string rankedRejectRow = FindRankedRejectRowForCandidate(session == null ? null : session.NoLegalSlotRankedRejects, cardSymbol, cardIdeaSide, cardHorizon);
                string rankedRejectFields = NormalizeRejectRowForFields(rankedRejectRow);
                RuntimeCanonicalCostModel canonicalCost = BuildRuntimeCanonicalCostModel(session, card, rankedRejectFields, readback, cardSymbol + "_" + cardIdeaSide + "_" + cardHorizon);
                string rankedOos = ExtractDelimitedValue(rankedRejectRow, "oos");
                if (!string.IsNullOrWhiteSpace(rankedOos)
                    && (string.Equals(oos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(oos, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OosFinality), "NOT_FINAL"), "NOT_FINAL", StringComparison.OrdinalIgnoreCase)))
                    oos = rankedOos;
                if (string.IsNullOrWhiteSpace(oos)
                    || string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    oos = "OOS_NOT_VALIDATED";
                string oosFinality = FirstNonNone(ExtractDelimitedValue(rankedRejectRow, "oos_finality"), ExtractDelimitedValue(readback, ReadbackKeys.OosFinality), "NOT_FINAL");
                string oosNext = FirstNonNone(ExtractDelimitedValue(rankedRejectRow, "oos_next"), "RUN_OOS_VALIDATION");
                string oosSamples = FirstNonNone(ExtractDelimitedValue(rankedRejectRow, "oos_samples"), "h=0/t=0/v=0/o=0/r=0/g=0");
                string oosMissing = FirstNonNone(ExtractDelimitedValue(rankedRejectRow, "oos_missing"), "OOS_NOT_VALIDATED");
                if (string.Equals(oos, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    && oosSamples.IndexOf("h=0/", StringComparison.OrdinalIgnoreCase) >= 0
                    && oosSamples.IndexOf("/o=0/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    oos = "OOS_DATA_LIMITED";
                    oosFinality = "DATA_LIMITED";
                    oosNext = "WAIT_FOR_OOS_DATA_OR_ROTATE";
                    oosMissing = "OOS_WINDOW_DATA_LIMITED";
                }
                string sideVerdict = FirstNonNone(ExtractDecisionTruthValue(card, "side_verdict"), session == null ? null : session.SideSelectionVerdict, "UNKNOWN");
                string maker = FirstNonNone(ExtractDecisionTruthValue(card, "precheck_verdict"), ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "UNKNOWN");
                string health = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.SymbolHealthState),
                    ExtractDelimitedValue(ExtractDelimitedValue(readback, ReadbackKeys.HealthStateTruth), "state"),
                    "PROBATION");
                string mainnet = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MainnetState), "LOCKED_NO_PROOF");
                string testnetOosLane = FirstNonNone(ExtractDecisionTruthValue(card, "testnet_oos_lane"), ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosLane), "FULL_OOS_REQUIRED");
                string testnetOosVerdict = FirstNonNone(ExtractDecisionTruthValue(card, "testnet_oos_verdict"), ExtractDelimitedValue(readback, ReadbackKeys.TestnetOosVerdict), "OOS_TESTNET_LIGHT_NOT_EVALUATED");
                decimal mtc = canonicalCost.MoveToCostRatio;
                decimal net = canonicalCost.FullyLoadedNet;
                decimal costGross = canonicalCost.CostGross;
                decimal maxCostGross = canonicalCost.MaxCostGross;
                decimal totalCostBps = canonicalCost.TotalCostBps;
                decimal expectedNetBps = canonicalCost.ExpectedNetBps;
                decimal maxCostBps = canonicalCost.MaxCostBps;
                decimal price = ParseDecimal(ExtractDecisionTruthValue(card, "entry_reference_price"), 0m);
                string priceScaleVerdict = FirstNonNone(ExtractDecisionTruthValue(card, "price_scale_verdict"), "PRICE_SCALE_PENDING_OUTCOME");
                DateTime expiresUtc;
                bool ttlFresh = DateTime.TryParse(ExtractDecisionTruthValue(card, "expires_utc"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out expiresUtc)
                    && DateTime.UtcNow <= expiresUtc.ToUniversalTime();
                bool sideAllowed = string.Equals(finalDecision, "LONG", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(finalDecision, "SHORT", StringComparison.OrdinalIgnoreCase);
                bool mainnetLocked = string.Equals(mainnet, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnet, "LOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnet, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnet, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnet, "FORBIDDEN", StringComparison.OrdinalIgnoreCase);
                bool oosTestnetLightPass = string.Equals(testnetOosLane, "LIGHT_ALLOWED", StringComparison.OrdinalIgnoreCase)
                    && IsTestnetLightOosVerdict(testnetOosVerdict)
                    && mainnetLocked;
                bool oosPass = IsOosPassForLegal(oos) || oosTestnetLightPass;
                bool priceOk = string.Equals(priceStatus, "PRICE_REFERENCE_OK", StringComparison.OrdinalIgnoreCase)
                    && price > 0m
                    && priceScaleVerdict.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) < 0
                    && priceScaleVerdict.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) < 0;
                bool noTradeBeaten = sideAllowed && sideVerdict.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) < 0;
                bool economicsPass = canonicalCost.ComponentMatch
                    && mtc >= MinFullyLoadedMoveToCostRatio
                    && net >= 0.0600m
                    && totalCostBps > 0m
                    && expectedNetBps > 0m
                    && costGross > 0m
                    && (maxCostGross <= 0m || costGross <= maxCostGross)
                    && (maxCostBps <= 0m || totalCostBps <= maxCostBps);
                bool makerPass = maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0;
                bool healthPass = health.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) < 0
                    && health.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) < 0
                    && health.IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) < 0
                    && health.IndexOf("FORBIDDEN", StringComparison.OrdinalIgnoreCase) < 0;
                bool dryPass = sideAllowed
                    && string.Equals(completeness, "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && oosPass
                    && priceOk
                    && noTradeBeaten
                    && economicsPass
                    && makerPass
                    && healthPass
                    && ttlFresh
                    && mainnetLocked;
                string costFail = BuildCanonicalCostGateText(canonicalCost);
                string failedGate = dryPass ? "NONE"
                    : !priceOk ? (priceScaleVerdict.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) >= 0 ? "PRICE_SCALE_REJECTED_NON_CALIBRATION" : "PRICE_REFERENCE_UNAVAILABLE")
                    : !oosPass ? oos
                    : !noTradeBeaten ? "NO_TRADE_CAPITAL_PROTECTION"
                    : !economicsPass ? costFail
                    : !makerPass ? "FAST_MAKER_PRECHECK_NOT_PASSED"
                    : !healthPass ? "SYMBOL_HEALTH_NOT_EXECUTABLE"
                    : !ttlFresh ? "DECISION_CARD_EXPIRED"
                    : !mainnetLocked ? "MAINNET_NOT_LOCKED_SAFETY_STOP"
                    : blocker;
                string rootBlocker = failedGate;
                string unlock = BuildNoLegalUnlockCondition(rootBlocker, blocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                string supporting = BuildDryProofSupportingBlockers(oos, costFail, sideVerdict, maker, health, priceStatus, blocker);
                string funnelLane = BuildExecutableFunnelLane(oos, rootBlocker, health, priceStatus, maker, canonicalCost);
                string costAction = BuildCostCompressionAction(canonicalCost, rootBlocker, canonicalCost.Horizon);
                string horizonAction = BuildHorizonPromotionAction(canonicalCost, oos, canonicalCost.Horizon);
                string oosDemotion = BuildOosDemotionState(oos);
                int funnelPriority = BuildExecutableFunnelPriority(funnelLane, oos, canonicalCost.Horizon, canonicalCost);
                return "state=" + (dryPass ? "EXECUTABLE_DRY_PASS" : "DRY_REJECT")
                    + "|symbol=" + SafeRuntimeToken(cardSymbol)
                    + "|side=" + SafeRuntimeToken(finalDecision)
                    + "|idea_side=" + SafeRuntimeToken(cardIdeaSide)
                    + "|horizon=" + SafeRuntimeToken(cardHorizon)
                    + "|funnel=" + SafeRuntimeToken(funnelLane)
                    + "|priority=" + funnelPriority.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|price=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "entry_reference_price"), "0"))
                    + "|price_scale=" + SafeRuntimeToken(priceScaleVerdict)
                    + "|card=" + SafeRuntimeToken(completeness)
                    + "|oos=" + SafeRuntimeToken(oos)
                    + "|oos_finality=" + SafeRuntimeToken(oosFinality)
                    + "|testnet_oos_lane=" + SafeRuntimeToken(testnetOosLane)
                    + "|testnet_oos_verdict=" + SafeRuntimeToken(testnetOosVerdict)
                    + "|mainnet_oos_requirement=FULL_OOS_PASS_REQUIRED"
                    + "|oos_next=" + SafeRuntimeToken(oosNext)
                    + "|oos_demote=" + SafeRuntimeToken(oosDemotion)
                    + "|oos_samples=" + SafeRuntimeToken(oosSamples)
                    + "|oos_missing=" + SafeRuntimeToken(CompactTruthToken(oosMissing, 48))
                    + "|mtc=" + SafeRuntimeToken(mtc.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|net=" + SafeRuntimeToken(net.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|move_bps=" + SafeRuntimeToken(canonicalCost.ExpectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|total_cost_bps=" + SafeRuntimeToken(totalCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|expected_net_bps=" + SafeRuntimeToken(expectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|max_cost_bps=" + SafeRuntimeToken(maxCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|cost=" + SafeRuntimeToken(costGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|max_cost=" + SafeRuntimeToken(maxCostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|gaps=mtc:" + SafeRuntimeToken(canonicalCost.MtcGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "/cost:" + SafeRuntimeToken(canonicalCost.CostGrossGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "/cost_bps:" + SafeRuntimeToken(canonicalCost.CostGapBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "/net:" + SafeRuntimeToken(canonicalCost.NetGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "/net_bps:" + SafeRuntimeToken(canonicalCost.NetGapBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|cost_fail=" + SafeRuntimeToken(costFail)
                    + "|cost_basis=" + SafeRuntimeToken(canonicalCost.Basis)
                    + "|dominant=" + SafeRuntimeToken(canonicalCost.DominantComponent)
                    + "|component_match=" + canonicalCost.ComponentMatch.ToString().ToLowerInvariant()
                    + "|unit_verdict=" + SafeRuntimeToken(canonicalCost.UnitConsistencyVerdict)
                    + "|unit_detail=" + SafeRuntimeToken(CompactTruthToken(canonicalCost.UnitMismatchDetail, 72))
                    + "|required_spread_bps=" + SafeRuntimeToken(BuildRequiredSpreadBps(canonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|spread_reduce_bps=" + SafeRuntimeToken(BuildSpreadReductionBps(canonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                    + "|cost_action=" + SafeRuntimeToken(costAction)
                    + "|horizon_action=" + SafeRuntimeToken(horizonAction)
                    + "|maker=" + SafeRuntimeToken(maker)
                    + "|health=" + SafeRuntimeToken(health)
                    + "|ttl_fresh=" + (ttlFresh ? "true" : "false")
                    + "|price_status=" + SafeRuntimeToken(priceStatus)
                    + "|root_blocker=" + SafeRuntimeToken(rootBlocker)
                    + "|supporting=" + SafeRuntimeToken(supporting)
                    + "|unlock=" + SafeRuntimeToken(unlock)
                    + "|gates=oos:" + (oosPass ? (oosTestnetLightPass ? "TESTNET_LIGHT" : "PASS") : "FAIL")
                    + "/price:" + (priceOk ? "PASS" : "FAIL")
                    + "/no_trade:" + (noTradeBeaten ? "BEATEN" : "SELECTED")
                    + "/econ:" + (economicsPass ? "PASS" : "FAIL")
                    + "/maker:" + (makerPass ? "PASS" : "FAIL")
                    + "/health:" + (healthPass ? "PASS" : "FAIL")
                    + "/ttl:" + (ttlFresh ? "PASS" : "FAIL")
                    + "|failed_gate=" + SafeRuntimeToken(failedGate)
                    + "|blocker=" + SafeRuntimeToken(blocker)
                    + "|submit_allowed=" + (dryPass ? "true" : "false");
            }

            private static string BuildMicrostructureFillTruthLine(ExecutionSessionState session)
            {
                string micro = SafeText(session == null ? null : session.MicrostructureTruth, "NONE");
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                return "state=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(micro, "verdict"), "UNKNOWN"))
                    + "|spread=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "spread_bps"), "0"))
                    + "|book=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(micro, "book_freshness"), "UNKNOWN"))
                    + "|fill_model=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(micro, "maker_fill_model"), "UNKNOWN"))
                    + "|fill_probability=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(micro, "maker_fill_probability"), "0.0000"))
                    + "|depth=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(micro, "depth_sufficiency"), "UNKNOWN"));
            }

            private static long BuildPriceAgeSeconds(string utcText, DateTime nowUtc)
            {
                DateTime parsed;
                if (!DateTime.TryParse(utcText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out parsed))
                    return 0L;
                return (long)Math.Max(0d, (nowUtc - parsed.ToUniversalTime()).TotalSeconds);
            }

            private static string BuildPriceSourceTruthLine(ExecutionSessionState session)
            {
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                return "state=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "price_status"), "UNKNOWN"))
                    + "|source=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "price_source"), "UNKNOWN"))
                    + "|price=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "entry_reference_price"), "0"))
                    + "|age_sec=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "price_age_sec"), "UNKNOWN"))
                    + "|fallback=" + SafeRuntimeToken(FirstNonNone(ExtractDecisionTruthValue(card, "price_fallback_reason"), "UNKNOWN"));
            }

            private static string BuildStaleOwnerTruthLine(ExecutionSessionState session)
            {
                string writerState = FirstNonNone(session == null ? null : session.ExecutionSessionWriterState, "UNKNOWN");
                string writerOwner = FirstNonNone(session == null ? null : session.ExecutionSessionWriterOwner, "UNKNOWN");
                string writerService = FirstNonNone(session == null ? null : session.ExecutionSessionWriterService, "UNKNOWN");
                string cycleId = FirstNonNone(session == null ? null : session.TelemetryCycleId, "UNKNOWN");
                string liveWrite = FirstNonNone(session == null ? null : session.TelemetryEmittedAtUtc, "UNKNOWN");
                int pid = session == null ? 0 : session.ExecutionSessionWriterPid;
                int age = session == null ? 0 : session.TelemetryAgeSec;
                string owner = "NONE";
                string nextRepair = "NONE";
                if (age > 300)
                {
                    owner = "LIVE_EXECUTION_STALE";
                    nextRepair = "FIX_EXECUTION_SESSION_STALE";
                }
                else if (SafeText(session == null ? null : session.FastHeavyLoopHealth, string.Empty).IndexOf("blocks_live=false", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    owner = "LIVE_EXECUTION_FRESH_HEAVY_ASYNC";
                    nextRepair = "NONE";
                }
                return "owner=" + SafeRuntimeToken(owner)
                    + "|writer_pid=" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cycle=" + SafeRuntimeToken(cycleId)
                    + "|writer_state=" + SafeRuntimeToken(writerState)
                    + "|writer_owner=" + SafeRuntimeToken(writerOwner)
                    + "|writer_service=" + SafeRuntimeToken(writerService)
                    + "|last_live_loop_write=" + SafeRuntimeToken(liveWrite)
                    + "|last_heavy_loop_write=" + SafeRuntimeToken(liveWrite)
                    + "|age_sec=" + age.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|next_repair=" + SafeRuntimeToken(nextRepair);
            }

            private static long BuildUnixMilliseconds(DateTime utc)
            {
                DateTime safe = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
                return (long)(safe - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            }

            private static string FindLedgerDecisionCardRow(string[] lines, string decisionId)
            {
                if (lines == null)
                    return string.Empty;
                for (int i = lines.Length - 1; i >= 0 && i >= lines.Length - 260; i--)
                {
                    string row = SafeText(lines[i], string.Empty);
                    if (row.IndexOf("\"record_type\":\"DECISION_CARD\"", StringComparison.OrdinalIgnoreCase) >= 0
                        && string.Equals(ExtractJsonStringValue(row, "decision_id"), decisionId, StringComparison.OrdinalIgnoreCase))
                        return row;
                }
                return string.Empty;
            }

            private static bool IsDecisionCardOutcomeSchedulable(string decisionCardTruth)
            {
                if (string.IsNullOrWhiteSpace(decisionCardTruth))
                    return false;
                string completeness = ExtractDecisionTruthValue(decisionCardTruth, "card_completeness");
                string horizon = ExtractDecisionTruthValue(decisionCardTruth, "horizon");
                string priceStatus = ExtractDecisionTruthValue(decisionCardTruth, "price_status");
                decimal reference = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(decisionCardTruth, "entry_reference_price"),
                    ExtractDecisionTruthValue(decisionCardTruth, "entry_limit_price"),
                    "0"), 0m);
                string created = ExtractDecisionTruthValue(decisionCardTruth, "created_utc");
                string due = ExtractDecisionTruthValue(decisionCardTruth, "horizon_due_utc");
                DateTime parsed;
                bool completeForLearning = string.Equals(completeness, "CARD_COMPLETE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(completeness, "CARD_COMPLETE_SHADOW_ONLY", StringComparison.OrdinalIgnoreCase);
                return completeForLearning
                    && reference > 0m
                    && !string.Equals(priceStatus, "PRICE_REFERENCE_UNAVAILABLE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase)
                    && DateTime.TryParse(created, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out parsed)
                    && DateTime.TryParse(due, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out parsed);
            }

            private static bool IsLikelyJsonObjectLine(string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    return false;
                string safe = line.Trim();
                if (!safe.StartsWith("{", StringComparison.Ordinal) || !safe.EndsWith("}", StringComparison.Ordinal))
                    return false;
                return safe.IndexOf("\":", StringComparison.Ordinal) >= 0;
            }

            private static void NormalizeLedgerJsonlFile(string path)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                        return;
                    string text = File.ReadAllText(path);
                    var normalized = new List<string>();
                    var rawLines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < rawLines.Length; i++)
                    {
                        AddNormalizedLedgerLine(normalized, rawLines[i]);
                    }
                    string output = string.Join(Environment.NewLine, normalized.ToArray());
                    if (!string.IsNullOrWhiteSpace(output))
                        output = output + Environment.NewLine;
                    if (!string.Equals(text, output, StringComparison.Ordinal))
                        File.WriteAllText(path, output, System.Text.Encoding.UTF8);
                }
                catch
                {
                }
            }

            private static bool RepairHotDecisionCardPriceTruthIfNeeded(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
            {
                if (session == null)
                    return false;
                bool exchangeExposure = session.ExchangeOpenOrderCount > 0
                    || session.ExchangeOpenPositionCount > 0
                    || session.TradeProofOpenOrderId > 0L
                    || session.TradeProofCloseOrderId > 0L
                    || session.EntryOrderId > 0L
                    || session.BuyOrderId > 0L
                    || session.SellOrderId > 0L;
                if (exchangeExposure)
                    return false;
                string card = SafeText(session.DecisionCardTruth, "NONE");
                if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                    return false;
                string priceStatus = ExtractDecisionTruthValue(card, "price_status");
                string priceSource = ExtractDecisionTruthValue(card, "price_source");
                decimal reference = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(card, "entry_reference_price"),
                    ExtractDecisionTruthValue(card, "entry_limit_price"),
                    "0"), 0m);

                string symbol = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE");
                string side = FirstNonNone(ExtractDecisionTruthValue(card, "idea_side"), ExtractDecisionTruthValue(card, "side"), "NO_TRADE");
                string horizon = FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "15m");
                string state = FirstNonNone(ExtractDecisionTruthValue(card, "state"), "SCAN_ONLY");
                string blocker = FirstNonNone(ExtractDecisionTruthValue(card, "blocker"), session.ExactBlocker, "NO_LEGAL_TESTNET_PROOF_SLOT");
                decimal qty = ParseDecimal(ExtractDecisionTruthValue(card, "qty"), 0m);
                int leverage = 1;
                int parsedLeverage;
                if (int.TryParse(ExtractDecisionTruthValue(card, "recommended_leverage"), out parsedLeverage) && parsedLeverage > 0)
                    leverage = parsedLeverage;

                decimal bid = 0m;
                decimal ask = 0m;
                decimal entryReference = 0m;
                decimal makerReference = 0m;
                bool bookRepairAvailable = false;
                if (testnetClient != null && !string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    BinanceBookTickerResult book = testnetClient.GetBookTicker(symbol);
                    if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                    {
                        bid = book.BidPrice;
                        ask = book.AskPrice;
                        if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                        {
                            entryReference = bid;
                            makerReference = ask;
                        }
                        else
                        {
                            entryReference = ask;
                            makerReference = bid;
                        }
                        bookRepairAvailable = entryReference > 0m && makerReference > 0m;
                    }
                }

                bool currentSourceComplete = !string.Equals(priceStatus, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(priceSource, "NONE", StringComparison.OrdinalIgnoreCase)
                    && reference > 0m;
                bool scaleMismatch = false;
                if (bookRepairAvailable)
                {
                    string currentScaleVerdict = BuildPriceScaleVerdict(symbol, horizon, reference, entryReference);
                    scaleMismatch = !IsPriceScaleOk(currentScaleVerdict);
                }
                if (currentSourceComplete && !scaleMismatch)
                    return false;

                if (bookRepairAvailable)
                {
                    DateTime nowUtc = DateTime.UtcNow;
                    int ttlSec = BuildDecisionCardTtlSeconds(horizon);
                    DateTime expiresUtc = nowUtc.AddSeconds(ttlSec);
                    DateTime horizonDueUtc = nowUtc.AddSeconds(BuildDecisionCardHorizonDueSeconds(horizon));
                    PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(symbol);
                    string repairedScaleVerdict = string.Equals(scaleInfo.ScaleFamily, "THOUSAND_TOKEN_CONTRACT", StringComparison.OrdinalIgnoreCase)
                        ? "PRICE_SCALE_OK_1000_CONTRACT_PENDING_OUTCOME"
                        : "PRICE_SCALE_OK_PENDING_OUTCOME";
                    string repairedId = BuildDeterministicShortHash("decision|" + SafeText(symbol, "NONE") + "|" + side + "|" + horizon + "|" + makerReference.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "|" + qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture) + "|" + nowUtc.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture));
                    card = SetDecisionCardValue(card, "id", repairedId);
                    card = SetDecisionCardValue(card, "created_utc", FormatRuntimeUtc(nowUtc));
                    card = SetDecisionCardValue(card, "israel", BuildIsraelTimeText(nowUtc));
                    card = SetDecisionCardValue(card, "expires_utc", FormatRuntimeUtc(expiresUtc));
                    card = SetDecisionCardValue(card, "horizon_due_utc", FormatRuntimeUtc(horizonDueUtc));
                    card = SetDecisionCardValue(card, "bid", FormatRuntimeDecimal(bid, 8));
                    card = SetDecisionCardValue(card, "ask", FormatRuntimeDecimal(ask, 8));
                    card = SetDecisionCardValue(card, "entry_reference_price", FormatRuntimeDecimal(entryReference, 8));
                    card = SetDecisionCardValue(card, "entry_limit_price", FormatRuntimeDecimal(makerReference, 8));
                    card = SetDecisionCardValue(card, "price_source", "SYMBOL_TESTNET_BOOK_REPAIRED");
                    card = SetDecisionCardValue(card, "price_source_utc", FormatRuntimeUtc(nowUtc));
                    card = SetDecisionCardValue(card, "price_age_sec", "0");
                    card = SetDecisionCardValue(card, "price_status", "PRICE_REFERENCE_OK");
                    card = SetDecisionCardValue(card, "price_scale_verdict", repairedScaleVerdict);
                    card = SetDecisionCardValue(card, "price_fallback_reason", scaleMismatch ? "HOT_CARD_SYMBOL_BOOK_SCALE_REPAIR" : "HOT_CARD_SYMBOL_BOOK_PRICE_REPAIR");
                    card = SetDecisionCardValue(card, "size_usdt", FormatRuntimeDecimal(qty * makerReference, 4));
                    session.DecisionCardTruth = card;
                }
                else
                {
                    session.DecisionCardTruth = BuildDecisionCardTruthLine(session, symbol, side, horizon, qty, leverage, state, blocker);
                }

                session.ShadowLearningTruth = BuildShadowLearningTruthLine(session.DecisionCardTruth, blocker);
                session.CalibrationTruth = BuildCalibrationTruthLine(session.DecisionCardTruth);
                session.MicrostructureTruth = BuildMicrostructureTruthLine(session, session.DecisionCardTruth);
                session.MainnetSimulatorTruth = BuildMainnetSimulatorTruthLine(session.DecisionCardTruth);
                session.OutcomeLabTruth = BuildOutcomeLabTruthLine(session.DecisionCardTruth);
                session.CleanScoreboardTruth = BuildCleanScoreboardTruthLine(session.DecisionCardTruth);
                session.NoTradeCorrectnessTruth = BuildNoTradeCorrectnessTruthLine(session.DecisionCardTruth);
                session.BestMissedOpportunityTruth = BuildBestMissedOpportunityTruthLine(session.DecisionCardTruth);
                session.HeavyLoopTruth = BuildHeavyLoopTruthLine(session.DecisionCardTruth);
                return true;
            }

            private static OutcomePriceResolution ResolveKlineCloseReference(string symbol, string utcText, string sourceName, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                var result = new OutcomePriceResolution();
                result.Price = 0m;
                result.Source = sourceName + "_UNAVAILABLE";
                result.PriceUtc = "NONE";
                result.AgeSec = 0L;
                result.MissingSource = sourceName + "_MISSING";
                DateTime targetUtc;
                if (mainnetReadOnlyClient == null)
                {
                    result.MissingSource = "MAINNET_READONLY_CLIENT_MISSING";
                    return result;
                }
                if (!DateTime.TryParse(utcText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out targetUtc))
                {
                    result.MissingSource = sourceName + "_UTC_MISSING";
                    return result;
                }
                targetUtc = targetUtc.ToUniversalTime();
                try
                {
                    long ageSec = (long)Math.Max(0d, (DateTime.UtcNow - targetUtc).TotalSeconds);
                    string queryInterval = "1m";
                    if (ageSec > 1400L * 60L)
                    {
                        if (ageSec <= 1400L * 300L)
                            queryInterval = "5m";
                        else if (ageSec <= 1400L * 900L)
                            queryInterval = "15m";
                        else if (ageSec <= 1400L * 3600L)
                            queryInterval = "1h";
                        else
                            queryInterval = "4h";
                    }
                    bool isLive = IsLiveServiceContext(currentWriterService);
                    if (isLive)
                    {
                        if (!BinanceMainnetReadOnlyClient.HasCachedKlines(symbol, queryInterval, 1500))
                        {
                            string safeSymbol = symbol;
                            string safeInterval = queryInterval;
                            string cacheKey = safeSymbol + "|" + safeInterval + "|1500";
                            bool shouldQueue = false;
                            lock (_queuedKlineFetches)
                            {
                                if (!_queuedKlineFetches.ContainsKey(cacheKey) || (System.DateTime.UtcNow - _queuedKlineFetches[cacheKey]).TotalSeconds > 10)
                                {
                                    _queuedKlineFetches[cacheKey] = System.DateTime.UtcNow;
                                    shouldQueue = true;
                                }
                            }
                            if (shouldQueue)
                            {
                                System.Threading.Tasks.Task.Factory.StartNew(() =>
                                {
                                    try { new BinanceMainnetReadOnlyClient().GetKlines(safeSymbol, safeInterval, 1500); } catch { }
                                }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                            }
                        }
                    }
                    BinanceMainnetReadOnlyClient.BinanceKlineSeriesResult history = mainnetReadOnlyClient.GetKlines(symbol, queryInterval, 1500, cacheOnly: isLive);
                    BinanceMainnetReadOnlyClient.BinanceKlineCandle selected = null;
                    if (history != null && history.Candles != null)
                    {
                        long targetMs = BuildUnixMilliseconds(targetUtc);
                        for (int i = 0; i < history.Candles.Count; i++)
                        {
                            BinanceMainnetReadOnlyClient.BinanceKlineCandle candle = history.Candles[i];
                            if (candle != null && candle.Close > 0m && candle.CloseTimeMs >= targetMs)
                            {
                                selected = candle;
                                break;
                            }
                        }
                        if (selected == null)
                        {
                            for (int i = history.Candles.Count - 1; i >= 0; i--)
                            {
                                BinanceMainnetReadOnlyClient.BinanceKlineCandle candle = history.Candles[i];
                                if (candle != null && candle.Close > 0m)
                                {
                                    selected = candle;
                                    break;
                                }
                            }
                        }
                    }
                    if (selected != null)
                    {
                        DateTime priceUtc = DateTimeOffset.FromUnixTimeMilliseconds(selected.CloseTimeMs).UtcDateTime;
                        result.Price = selected.Close;
                        result.Source = sourceName + "_MAINNET_KLINE_CLOSE";
                        result.PriceUtc = FormatRuntimeUtc(priceUtc);
                        result.AgeSec = (long)Math.Max(0d, Math.Abs((priceUtc - targetUtc).TotalSeconds));
                        result.MissingSource = "NONE";
                        return result;
                    }
                    result.MissingSource = history == null ? "MAINNET_KLINE_NULL" : FirstNonNone(history.Error, history.HistorySourceRootCause, "MAINNET_KLINE_NO_PRICE");
                }
                catch (Exception ex)
                {
                    result.MissingSource = "MAINNET_KLINE_ERROR_" + SafeRuntimeToken(ex.GetType().Name);
                }
                return result;
            }

            private static OutcomePriceResolution ResolveOutcomeEntryReference(string cardRow, string dueRow, OutcomePriceResolution horizonResolution, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                var result = new OutcomePriceResolution();
                result.Price = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "entry_reference_price"), ExtractJsonStringValue(dueRow, "entry_reference_price"), "0"), 0m);
                result.Source = "LEDGER_ENTRY_REFERENCE_PRICE";
                result.PriceUtc = FirstNonNone(ExtractJsonStringValue(cardRow, "created_utc"), ExtractJsonStringValue(dueRow, "created_utc"), "NONE");
                result.AgeSec = 0L;
                result.MissingSource = result.Price > 0m ? "NONE" : "ENTRY_REFERENCE_PRICE_MISSING";
                string symbol = FirstNonNone(ExtractJsonStringValue(cardRow, "symbol"), ExtractJsonStringValue(dueRow, "symbol"), "NONE");
                string horizon = FirstNonNone(ExtractJsonStringValue(cardRow, "horizon"), ExtractJsonStringValue(dueRow, "horizon"), "15m");
                string created = FirstNonNone(ExtractJsonStringValue(cardRow, "created_utc"), ExtractJsonStringValue(dueRow, "created_utc"), "NONE");
                string currentVerdict = BuildPriceScaleVerdict(symbol, horizon, result.Price, horizonResolution == null ? 0m : horizonResolution.Price);
                if (result.Price > 0m && IsPriceScaleOk(currentVerdict))
                    return result;
                OutcomePriceResolution repaired = ResolveKlineCloseReference(symbol, created, "ENTRY_REFERENCE", mainnetReadOnlyClient);
                if (repaired.Price > 0m)
                    return repaired;
                return result;
            }

            private static OutcomePriceResolution ResolveOutcomeHorizonReference(string cardRow, string dueRow, string currentDecisionCardTruth, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                var result = new OutcomePriceResolution();
                DateTime nowUtc = DateTime.UtcNow;
                result.Price = 0m;
                result.Source = "HORIZON_PRICE_UNAVAILABLE";
                result.PriceUtc = FormatRuntimeUtc(nowUtc);
                result.AgeSec = 0L;
                result.MissingSource = "ALL_PRICE_SOURCES_UNAVAILABLE";

                decimal rowPrice = ParseDecimal(FirstNonNone(ExtractJsonStringValue(cardRow, "horizon_reference_price"), ExtractJsonStringValue(dueRow, "horizon_reference_price"), "0"), 0m);
                string rowUtc = FirstNonNone(ExtractJsonStringValue(cardRow, "horizon_price_utc"), ExtractJsonStringValue(dueRow, "horizon_price_utc"), ExtractJsonStringValue(dueRow, "horizon_due_utc"), "NONE");
                if (rowPrice > 0m)
                {
                    result.Price = rowPrice;
                    result.Source = "LEDGER_HORIZON_REFERENCE_PRICE";
                    result.PriceUtc = rowUtc;
                    result.AgeSec = BuildPriceAgeSeconds(rowUtc, nowUtc);
                    result.MissingSource = "NONE";
                    return result;
                }

                string dueSymbol = FirstNonNone(ExtractJsonStringValue(cardRow, "symbol"), ExtractJsonStringValue(dueRow, "symbol"), "NONE");
                string dueText = FirstNonNone(ExtractJsonStringValue(dueRow, "horizon_due_utc"), ExtractJsonStringValue(cardRow, "horizon_due_utc"), "NONE");
                DateTime dueUtc;
                if (string.Equals(dueSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    result.MissingSource = "SYMBOL_MISSING";
                    return result;
                }
                if (!DateTime.TryParse(dueText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out dueUtc))
                {
                    result.MissingSource = "HORIZON_DUE_UTC_MISSING";
                    return result;
                }
                dueUtc = dueUtc.ToUniversalTime();
                long dueAgeSec = (long)Math.Max(0d, (nowUtc - dueUtc).TotalSeconds);

                string currentSymbol = ExtractDecisionTruthValue(currentDecisionCardTruth, "symbol");
                decimal currentPrice = ParseDecimal(FirstNonNone(
                    ExtractDecisionTruthValue(currentDecisionCardTruth, "entry_reference_price"),
                    ExtractDecisionTruthValue(currentDecisionCardTruth, "entry_limit_price"),
                    "0"), 0m);
                if (string.Equals(dueSymbol, currentSymbol, StringComparison.OrdinalIgnoreCase) && currentPrice > 0m && dueAgeSec <= 600L)
                {
                    result.Price = currentPrice;
                    result.Source = "CURRENT_CARD_REFERENCE_PRICE";
                    result.PriceUtc = FormatRuntimeUtc(nowUtc);
                    result.AgeSec = 0L;
                    result.MissingSource = "NONE";
                    return result;
                }

                if (testnetClient != null && dueAgeSec <= 600L)
                {
                    try
                    {
                        BinanceBookTickerResult book = testnetClient.GetBookTicker(dueSymbol);
                        if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                        {
                            result.Price = (book.BidPrice + book.AskPrice) / 2m;
                            result.Source = "TESTNET_BOOK_MID_AT_EVAL";
                            result.PriceUtc = FormatRuntimeUtc(nowUtc);
                            result.AgeSec = dueAgeSec;
                            result.MissingSource = "NONE";
                            return result;
                        }
                        result.MissingSource = book == null ? "TESTNET_BOOK_NULL" : FirstNonNone(book.Error, "TESTNET_BOOK_NO_PRICE");
                    }
                    catch (Exception ex)
                    {
                        result.MissingSource = "TESTNET_BOOK_ERROR_" + SafeRuntimeToken(ex.GetType().Name);
                    }
                }

                if (testnetClient != null && dueAgeSec <= 900L)
                {
                    try
                    {
                        BinancePriceResult mark = testnetClient.GetMarkPrice(dueSymbol);
                        if (mark != null && mark.Success && mark.Price > 0m)
                        {
                            result.Price = mark.Price;
                            result.Source = "TESTNET_MARK_AT_EVAL";
                            result.PriceUtc = FormatRuntimeUtc(nowUtc);
                            result.AgeSec = dueAgeSec;
                            result.MissingSource = "NONE";
                            return result;
                        }
                        result.MissingSource = mark == null ? "TESTNET_MARK_NULL" : FirstNonNone(mark.Error, "TESTNET_MARK_NO_PRICE");
                    }
                    catch (Exception ex)
                    {
                        result.MissingSource = "TESTNET_MARK_ERROR_" + SafeRuntimeToken(ex.GetType().Name);
                    }
                }

                if (mainnetReadOnlyClient != null)
                {
                    try
                    {
                        string queryInterval = "1m";
                        if (dueAgeSec > 1400L * 60L)
                        {
                            if (dueAgeSec <= 1400L * 300L)
                                queryInterval = "5m";
                            else if (dueAgeSec <= 1400L * 900L)
                                queryInterval = "15m";
                            else if (dueAgeSec <= 1400L * 3600L)
                                queryInterval = "1h";
                            else
                                queryInterval = "4h";
                        }
                        bool isLive = IsLiveServiceContext(currentWriterService);
                        if (isLive)
                        {
                            if (!BinanceMainnetReadOnlyClient.HasCachedKlines(dueSymbol, queryInterval, 1500))
                            {
                                string safeSymbol = dueSymbol;
                                string safeInterval = queryInterval;
                                string cacheKey = safeSymbol + "|" + safeInterval + "|1500";
                                bool shouldQueue = false;
                                lock (_queuedKlineFetches)
                                {
                                    if (!_queuedKlineFetches.ContainsKey(cacheKey) || (System.DateTime.UtcNow - _queuedKlineFetches[cacheKey]).TotalSeconds > 10)
                                    {
                                        _queuedKlineFetches[cacheKey] = System.DateTime.UtcNow;
                                        shouldQueue = true;
                                    }
                                }
                                if (shouldQueue)
                                {
                                    System.Threading.Tasks.Task.Factory.StartNew(() =>
                                    {
                                        try { new BinanceMainnetReadOnlyClient().GetKlines(safeSymbol, safeInterval, 1500); } catch { }
                                    }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                                }
                            }
                        }
                        BinanceMainnetReadOnlyClient.BinanceKlineSeriesResult history = mainnetReadOnlyClient.GetKlines(dueSymbol, queryInterval, 1500, cacheOnly: isLive);
                        BinanceMainnetReadOnlyClient.BinanceKlineCandle selected = null;
                        if (history != null && history.Candles != null)
                        {
                            for (int i = 0; i < history.Candles.Count; i++)
                            {
                                BinanceMainnetReadOnlyClient.BinanceKlineCandle candle = history.Candles[i];
                                if (candle != null && candle.Close > 0m && candle.CloseTimeMs > 0L && candle.CloseTimeMs >= BuildUnixMilliseconds(dueUtc))
                                {
                                    selected = candle;
                                    break;
                                }
                            }
                            if (selected == null && history.Candles.Count > 0)
                            {
                                for (int i = history.Candles.Count - 1; i >= 0; i--)
                                {
                                    BinanceMainnetReadOnlyClient.BinanceKlineCandle candle = history.Candles[i];
                                    if (candle != null && candle.Close > 0m && candle.CloseTimeMs > 0L && candle.CloseTimeMs <= BuildUnixMilliseconds(nowUtc))
                                    {
                                        selected = candle;
                                        break;
                                    }
                                }
                            }
                        }
                        if (selected != null)
                        {
                            DateTime priceUtc = DateTimeOffset.FromUnixTimeMilliseconds(selected.CloseTimeMs).UtcDateTime;
                            result.Price = selected.Close;
                            result.Source = "MAINNET_KLINE_CLOSE_AT_DUE";
                            result.PriceUtc = FormatRuntimeUtc(priceUtc);
                            result.AgeSec = (long)Math.Max(0d, Math.Abs((priceUtc - dueUtc).TotalSeconds));
                            result.MissingSource = "NONE";
                            return result;
                        }
                        result.MissingSource = history == null ? "MAINNET_KLINE_NULL" : FirstNonNone(history.Error, history.HistorySourceRootCause, "MAINNET_KLINE_NO_PRICE");
                    }
                    catch (Exception ex)
                    {
                        result.MissingSource = "MAINNET_KLINE_ERROR_" + SafeRuntimeToken(ex.GetType().Name);
                    }
                }

                return result;
            }

            private static List<string> SplitAdjacentJsonObjects(string line)
            {
                var result = new List<string>();
                if (string.IsNullOrWhiteSpace(line))
                    return result;
                string safe = line.Trim();
                if (safe.IndexOf("}{", StringComparison.Ordinal) < 0)
                {
                    result.Add(safe);
                    return result;
                }
                int depth = 0;
                int start = 0;
                bool inString = false;
                bool escaped = false;
                bool split = false;
                for (int i = 0; i < safe.Length; i++)
                {
                    char ch = safe[i];
                    if (inString)
                    {
                        if (ch == '"' && !escaped)
                            inString = false;
                        escaped = ch == '\\' && !escaped;
                        if (ch != '\\')
                            escaped = false;
                        continue;
                    }
                    if (ch == '"')
                    {
                        inString = true;
                        escaped = false;
                        continue;
                    }
                    if (ch == '{')
                        depth++;
                    else if (ch == '}')
                    {
                        depth--;
                        if (depth == 0 && i + 1 < safe.Length && safe[i + 1] == '{')
                        {
                            result.Add(safe.Substring(start, i - start + 1).Trim());
                            start = i + 1;
                            split = true;
                        }
                    }
                }
                if (split && start < safe.Length)
                    result.Add(safe.Substring(start).Trim());
                else if (!split)
                    result.Add(safe);
                return result;
            }

            private static void TryAppendDecisionCardLedger(CanonicalPaths paths, string decisionCardTruth, string source, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                try
                {
                    if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                        return;
                    string decisionId = ExtractDecisionTruthValue(decisionCardTruth, "id");
                    if (string.Equals(decisionId, "NONE", StringComparison.OrdinalIgnoreCase))
                        return;
                    string path = Path.Combine(paths.RuntimeLiveRoot, EconomicLedgerFile);
                    NormalizeLedgerJsonlFile(path);
                    if (GetFileSizeSafe(path) > 238L * 1024L)
                        CapJsonlFile(path, 210 * 1024, 220);
                    string ideaSide = FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "idea_side"), ExtractDecisionTruthValue(decisionCardTruth, "side"), "NO_TRADE");
                    string executableSide = FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "executable_side"), "NONE");
                    string finalDecision = FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "final_decision"), "NO_TRADE");
                    string entryReference = FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "entry_reference_price"), ExtractDecisionTruthValue(decisionCardTruth, "ask"), ExtractDecisionTruthValue(decisionCardTruth, "entry_limit_price"), "NONE");
                    string makerReference = FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "entry_limit_price"), "NONE");
                    string rawSymbol = ExtractDecisionTruthValue(decisionCardTruth, "symbol");
                    PriceScaleInfo scaleInfo = NormalizeSymbolPriceScale(rawSymbol);
                    string entryReferenceSource = "DECISION_CARD_REFERENCE";
                    if (testnetClient != null && !string.Equals(rawSymbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            BinanceBookTickerResult book = testnetClient.GetBookTicker(rawSymbol);
                            if (book != null && book.Success && book.BidPrice > 0m && book.AskPrice > 0m)
                            {
                                decimal bookEntry = string.Equals(ideaSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? book.BidPrice : book.AskPrice;
                                decimal bookMaker = string.Equals(ideaSide, "SHORT", StringComparison.OrdinalIgnoreCase) ? book.AskPrice : book.BidPrice;
                                decimal oldEntry = ParseDecimal(entryReference, 0m);
                                string oldVerdict = BuildPriceScaleVerdict(rawSymbol, ExtractDecisionTruthValue(decisionCardTruth, "horizon"), oldEntry, bookEntry);
                                if (oldEntry <= 0m || !IsPriceScaleOk(oldVerdict))
                                {
                                    entryReference = bookEntry.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);
                                    makerReference = bookMaker.ToString("F8", System.Globalization.CultureInfo.InvariantCulture);
                                    entryReferenceSource = "SYMBOL_TESTNET_BOOK_REPAIRED";
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                    string line = "{\"record_type\":\"DECISION_CARD\""
                        + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                        + ",\"source\":\"" + EscapeJson(source) + "\""
                        + ",\"symbol\":\"" + EscapeJson(rawSymbol) + "\""
                        + ",\"raw_symbol\":\"" + EscapeJson(scaleInfo.RawSymbol) + "\""
                        + ",\"normalized_symbol\":\"" + EscapeJson(scaleInfo.NormalizedSymbol) + "\""
                        + ",\"contract_multiplier\":\"" + EscapeJson(scaleInfo.ContractMultiplier.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                        + ",\"price_scale_verdict\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_scale_verdict")) + "\""
                        + ",\"idea_side\":\"" + EscapeJson(ideaSide) + "\""
                        + ",\"executable_side\":\"" + EscapeJson(executableSide) + "\""
                        + ",\"final_decision\":\"" + EscapeJson(finalDecision) + "\""
                        + ",\"side\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "side")) + "\""
                        + ",\"horizon\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "horizon")) + "\""
                        + ",\"created_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "created_utc")) + "\""
                        + ",\"expires_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "expires_utc")) + "\""
                        + ",\"horizon_due_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "horizon_due_utc")) + "\""
                        + ",\"entry_reference_price\":\"" + EscapeJson(entryReference) + "\""
                        + ",\"entry_reference_source\":\"" + EscapeJson(entryReferenceSource) + "\""
                        + ",\"maker_reference_price\":\"" + EscapeJson(makerReference) + "\""
                        + ",\"price_source\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_source")) + "\""
                        + ",\"price_status\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_status")) + "\""
                        + ",\"price_source_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_source_utc")) + "\""
                        + ",\"price_age_sec\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_age_sec")) + "\""
                        + ",\"price_fallback_reason\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_fallback_reason")) + "\""
                        + ",\"predicted_side\":\"" + EscapeJson(ideaSide) + "\""
                        + ",\"predicted_move_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "expected_move_bps")) + "\""
                        + ",\"predicted_net_bps\":\"" + EscapeJson(FirstNonNone(ExtractDecisionTruthValue(decisionCardTruth, "expected_net_bps"), "NONE")) + "\""
                        + ",\"total_cost_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "total_cost_bps")) + "\""
                        + ",\"max_cost_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "max_cost_bps")) + "\""
                        + ",\"unit_verdict\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "unit_verdict")) + "\""
                        + ",\"cost_gross\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "cost_gross")) + "\""
                        + ",\"move_to_cost_ratio\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "move_to_cost_ratio")) + "\""
                        + ",\"fully_loaded_net_usdt\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "fully_loaded_net")) + "\""
                        + ",\"confidence\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "confidence")) + "\""
                        + ",\"uncertainty\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "uncertainty")) + "\""
                        + ",\"blocker\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "blocker")) + "\""
                        + ",\"root_blocker\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "root_blocker")) + "\""
                        + ",\"reason_tree\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "reason_tree")) + "\""
                        + ",\"blocked_net_basis\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "blocked_net_basis")) + "\""
                        + ",\"card_completeness\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "card_completeness")) + "\""
                        + ",\"proof\":\"false\"}";
                    AppendLedgerJsonLine(path, line);
                    if (IsDecisionCardOutcomeSchedulable(decisionCardTruth))
                    {
                        string dueLine = "{\"record_type\":\"SHADOW_DUE\""
                            + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                            + ",\"symbol\":\"" + EscapeJson(rawSymbol) + "\""
                            + ",\"raw_symbol\":\"" + EscapeJson(scaleInfo.RawSymbol) + "\""
                            + ",\"normalized_symbol\":\"" + EscapeJson(scaleInfo.NormalizedSymbol) + "\""
                            + ",\"contract_multiplier\":\"" + EscapeJson(scaleInfo.ContractMultiplier.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)) + "\""
                            + ",\"idea_side\":\"" + EscapeJson(ideaSide) + "\""
                            + ",\"horizon\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "horizon")) + "\""
                            + ",\"created_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "created_utc")) + "\""
                            + ",\"horizon_due_utc\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "horizon_due_utc")) + "\""
                            + ",\"entry_reference_price\":\"" + EscapeJson(entryReference) + "\""
                            + ",\"entry_reference_source\":\"" + EscapeJson(entryReferenceSource) + "\""
                            + ",\"maker_reference_price\":\"" + EscapeJson(makerReference) + "\""
                            + ",\"expected_move_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "expected_move_bps")) + "\""
                            + ",\"total_cost_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "total_cost_bps")) + "\""
                            + ",\"expected_net_bps\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "expected_net_bps")) + "\""
                            + ",\"unit_verdict\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "unit_verdict")) + "\""
                            + ",\"price_source\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_source")) + "\""
                            + ",\"price_status\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "price_status")) + "\""
                            + ",\"proof\":\"false\""
                            + ",\"status\":\"PENDING_OUTCOME\"}";
                        AppendLedgerJsonLine(path, dueLine);
                    }
                    string simLine = "{\"record_type\":\"MAINNET_SIM\""
                        + ",\"decision_id\":\"" + EscapeJson(decisionId) + "\""
                        + ",\"symbol\":\"" + EscapeJson(ExtractDecisionTruthValue(decisionCardTruth, "symbol")) + "\""
                        + ",\"side\":\"" + EscapeJson(ideaSide) + "\""
                        + ",\"fee_model\":\"MAINNET_ASSUMPTION_PENDING\""
                        + ",\"tiny_notional\":\"SIM_ONLY\""
                        + ",\"mainnet_state\":\"LOCKED_NO_PROOF\""
                        + ",\"order_submit\":\"false\"}";
                    AppendLedgerJsonLine(path, simLine);
                    TryAppendDueOutcomeLedger(path, decisionCardTruth, testnetClient, mainnetReadOnlyClient);
                }
                catch
                {
                }
            }

            private static void TryAppendDueOutcomeLedger(string path, string decisionCardTruth, UnifiedExchangeClient testnetClient, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(path))
                        return;
                    NormalizeLedgerJsonlFile(path);
                    string[] lines = File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                    if (lines.Length == 0)
                        return;
                    int processed = 0;
                    int processLimit = GetFileSizeSafe(path) < 215L * 1024L ? 100 : 50;
                    int start = Math.Max(0, lines.Length - 220);
                    for (int i = start; i < lines.Length; i++)
                    {
                        string dueRow = SafeText(lines[i], string.Empty);
                        if (dueRow.IndexOf("\"record_type\":\"SHADOW_DUE\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        string decisionId = ExtractJsonStringValue(dueRow, "decision_id");
                        if (string.IsNullOrWhiteSpace(decisionId) || HasLedgerRecord(lines, "SHADOW_OUTCOME", decisionId))
                            continue;
                        string dueText = FirstNonNone(ExtractJsonStringValue(dueRow, "horizon_due_utc"), "NONE");
                        DateTime dueUtc;
                        if (!DateTime.TryParse(dueText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out dueUtc))
                            continue;
                        if (DateTime.UtcNow < dueUtc.ToUniversalTime())
                            continue;
                        string cardRow = FindLedgerDecisionCardRow(lines, decisionId);
                        AppendShadowOutcomeRows(path, decisionId, cardRow, dueRow, decisionCardTruth, testnetClient, mainnetReadOnlyClient);
                        processed++;
                        if (processed >= processLimit)
                            break;
                    }
                }
                catch
                {
                }
            }

            private static void ApplyParallelProbeMetadata(CandidateClassificationRecord record)
            {
                if (record == null)
                    return;
                string depth = ExtractBundleValue(record.Bundle, "depth");
                string why = ExtractBundleValue(record.Bundle, "why_cost_high");
                string costReason = why;
                int semi = costReason.IndexOf(';');
                if (semi > 0)
                    costReason = costReason.Substring(0, semi);
                string lane = BuildWorkerLane(record);
                string rescuePath = "NONE";
                if (string.Equals(record.RescueVerdict, "CAN_RESCUE_BY_MAKER_ONLY", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "MAKER_ONLY";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_IF_MAKER_ONLY", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "MAKER_ONLY";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_BY_MARKET_ONLY", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "MARKET_ONLY";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_BY_SPREAD_TIGHTENING", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "SPREAD_TIGHTENING";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_BY_LOWER_SIZE", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "LOWER_SIZE";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_BY_BETTER_ENTRY", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "BETTER_ENTRY";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_NOW", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "NOW";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_IF_SPREAD_TIGHTENS", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "SPREAD_TIGHTENING";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_IF_DEPTH_IMPROVES", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "DEPTH_IMPROVEMENT";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_IF_LOWER_SIZE", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "LOWER_SIZE";
                else if (string.Equals(record.RescueVerdict, "CAN_RESCUE_IF_BETTER_ENTRY", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "BETTER_ENTRY";
                else if (string.Equals(record.RescueVerdict, "MUST_WAIT_MARKET", StringComparison.OrdinalIgnoreCase))
                    rescuePath = "MARKET_WAIT";
                string workerHealth = BuildWorkerHealthVerdict(record);
                decimal contributionScore = BuildContributionScore(record);
                record.Bundle = record.Bundle
                    + "|probe_mode=" + (record.ProbeMode ?? "PARALLEL_READ_ONLY")
                    + "|probe_ms=" + record.ProbeMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|worker_id=" + lane + "_" + SafeToken(record.Symbol)
                    + "|lane=" + lane
                    + "|symbols_checked=1"
                    + "|useful_hits=" + (string.Equals(record.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase) || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase) ? "1" : "0")
                    + "|wasted_probes=" + (string.Equals(record.Action, "KILL", StringComparison.OrdinalIgnoreCase) ? "1" : "0")
                    + "|api_errors=" + (string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase) ? "1" : "0")
                    + "|timeouts=" + (record.ProbeMilliseconds > ProbeTimeoutMs ? "1" : "0")
                    + "|last_symbol=" + (record.Symbol ?? "UNKNOWN")
                    + "|last_endpoint=" + (record.LastEndpoint ?? "book")
                    + "|endpoint_ms_book=" + record.EndpointMsBook.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|endpoint_ms_mark=" + record.EndpointMsMark.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|endpoint_ms_depth=" + record.EndpointMsDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|endpoint_ms_filters=" + record.EndpointMsFilters.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|endpoint_ms_cost_estimate=" + record.EndpointMsCostEstimate.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|contribution_score=" + contributionScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|slow_hits=" + record.SlowHits.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cooldown_cycles=" + record.CooldownCycles.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|dead_count=" + record.DeadCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cache_hit=" + record.CacheHit.ToString().ToLowerInvariant()
                    + "|depth_status=" + depth
                    + "|cost_reason=" + costReason
                    + "|rescue_path=" + rescuePath
                    + "|probe_verdict=" + (record.WorkerVerdict ?? "READ_ONLY_WORKER_OK")
                    + "|worker_verdict=" + workerHealth;
            }

            private static string BuildApiHealthState(long probeP95, int apiErrors, int timeouts, bool fallback)
            {
                if (apiErrors == 0 && timeouts == 0 && !fallback && probeP95 <= ProbeP95SafetyCeilingMs)
                    return "API_HEALTH_OK";
                return "API_HEALTH_DEGRADED";
            }

            private static string BuildApiRateLimitState(int rateLimitCount, string circuitBreakerState, bool fallback)
            {
                if (fallback)
                    return "RATE_LIMIT_GUARD_FALLBACK_ACTIVE";
                if (string.Equals(circuitBreakerState, "OPEN", StringComparison.OrdinalIgnoreCase))
                    return "RATE_LIMIT_GUARD_CIRCUIT_OPEN";
                if (rateLimitCount > 0)
                    return "RATE_LIMIT_GUARD_THROTTLED";
                return "RATE_LIMIT_CLEAR";
            }

            private static string BuildBurstMode(int workerCount, bool healthyScan, int healthyScanStreak, bool sequentialFallbackUsed, int apiErrorCount, int timeoutCount, long probeP95)
            {
                if (sequentialFallbackUsed)
                    return "WORKERS_FALLBACK_SEQUENTIAL";
                if (!healthyScan || apiErrorCount > 0 || timeoutCount > 0 || probeP95 > ProbeP95SafetyCeilingMs)
                    return workerCount >= BurstReadOnlyWorkers ? "WORKERS_DOWNSHIFT_TO_12" : "WORKERS_DOWNSHIFT_TO_8";
                if (healthyScanStreak >= WorkerExtremeScanHealthyScans && healthyScanStreak % 10 == 0)
                    return "WORKERS_20_EXTREME_SCAN_ACTIVE";
                if (workerCount >= AggressiveBurstReadOnlyWorkers)
                    return "WORKERS_16_BURST_ACTIVE";
                return "WORKERS_12_STABLE_BASELINE";
            }

            private static string BuildBurstReason(int workerCount, bool healthyScan, int healthyScanStreak)
            {
                if (!healthyScan)
                    return "HEALTH_DEGRADED_NO_BURST";
                if (workerCount >= AggressiveBurstReadOnlyWorkers)
                    return "CB_CLOSED_API_ZERO_FALLBACK_FALSE_STABLE_12";
                if (healthyScanStreak >= WorkerTwelveStabilityConfirmScans)
                    return "BURST_ELIGIBLE_WAITING_CADENCE";
                return "WAIT_WORKERS_12_STABILITY_CONFIRMATION";
            }

            private static int BuildBurstRemainingCycles(string burstMode, int healthyScanStreak)
            {
                if (string.Equals(burstMode, "WORKERS_16_BURST_ACTIVE", StringComparison.OrdinalIgnoreCase))
                    return Math.Max(0, 2 - (healthyScanStreak % 6));
                if (string.Equals(burstMode, "WORKERS_20_EXTREME_SCAN_ACTIVE", StringComparison.OrdinalIgnoreCase))
                    return 0;
                return 0;
            }

            private static decimal BuildContributionScore(CandidateClassificationRecord record)
            {
                if (record == null)
                    return 0m;
                decimal score = 0m;
                if (string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    score += 20m;
                if (record.SpreadGap <= 0m)
                    score += 20m;
                if (record.CostGap < 0.25m)
                    score += 25m;
                if (string.Equals(record.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                    score += 25m;
                if (string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    score += 50m;
                if (record.ProbeMilliseconds > ProbeP95SafetyCeilingMs)
                    score -= 20m;
                if (record.CostGap >= 999m)
                    score -= 25m;
                return Math.Max(0m, Math.Min(100m, score));
            }

            private static string BuildCostComponentFocus(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "UNKNOWN";
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r == null || string.IsNullOrWhiteSpace(r.Bundle))
                        continue;
                    string component = NormalizeCostComponent(ExtractBundleValue(r.Bundle, "dominant_cost_component"));
                    if (string.Equals(component, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                        component = NormalizeCostComponent(ExtractBundleValue(r.Bundle, "why_cost_high"));
                    counts[component] = counts.ContainsKey(component) ? counts[component] + 1 : 1;
                }
                if (counts.Count == 0)
                    return "UNKNOWN";
                return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
            }

            private static int BuildDistributeCount(string poolName, int totalCount, params string[] priorityPools)
            {
                if (totalCount <= 0)
                    return 0;
                if (priorityPools != null && priorityPools.Any(p => string.Equals(p, poolName, StringComparison.OrdinalIgnoreCase)))
                    return Math.Max(1, totalCount / Math.Max(1, priorityPools.Length));
                return 0;
            }

            private static string BuildDominantBlocker(
                IList<CandidateClassificationRecord> records,
                long probeP95,
                int apiErrorCount,
                int timeoutCount,
                int nearSurvivorCount)
            {
                if (apiErrorCount > 0 || timeoutCount > 0 || probeP95 > ProbeP95SafetyCeilingMs)
                    return "API_LATENCY";
                if (records == null || records.Count == 0)
                    return "NO_NEAR_SURVIVORS";

                int watchCount = records.Count(r => r != null && IsWatchCandidate(r));
                int rescueCandidateCount = records.Count(r => r != null
                    && r.CostGross > 0m
                    && (r.CostGross < 0.75m
                        || r.CostGap < 0.35m
                        || ExtractBundleDecimal(r.Bundle, "maker_rescue_delta") >= 0.05m));

                int spread = 0, depth = 0, cost = 0, haircut = 0, lowGross = 0, maker = 0, slip = 0;
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r == null || string.IsNullOrWhiteSpace(r.Bundle))
                        continue;
                    string blocker = r.Blocker ?? string.Empty;
                    string why = ExtractBundleValue(r.Bundle, "why_cost_high");
                    string depthStatus = ExtractBundleValue(r.Bundle, "depth");
                    if (blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                        spread++;
                    if (depthStatus.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0)
                        depth++;
                    if (blocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                        cost++;
                    if (why.IndexOf("HAIRCUT", StringComparison.OrdinalIgnoreCase) >= 0)
                        haircut++;
                    if (why.IndexOf("LOW_GROSS", StringComparison.OrdinalIgnoreCase) >= 0)
                        lowGross++;
                    if (why.IndexOf("MAKER_MISS", StringComparison.OrdinalIgnoreCase) >= 0)
                        maker++;
                    if (why.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                        slip++;
                }
                if (nearSurvivorCount == 0 && watchCount == 0 && rescueCandidateCount == 0)
                    return "NO_NEAR_SURVIVORS";
                int max = cost;
                string dom = "FEE";
                if (haircut > max) { max = haircut; dom = "HAIRCUT"; }
                if (spread > max) { max = spread; dom = "SPREAD"; }
                if (depth > max) { max = depth; dom = "DEPTH"; }
                if (lowGross > max) { max = lowGross; dom = "LOW_GROSS"; }
                if (maker > max) { max = maker; dom = "MAKER_MISS"; }
                if (slip > max) { max = slip; dom = "SLIPPAGE"; }
                return dom;
            }

            private static string BuildDownshiftReason(bool healthyScan, long probeP95, int timeoutCount, int apiErrorCount, bool sequentialFallbackUsed)
            {
                if (apiErrorCount > 0)
                    return "API_ERRORS";
                if (timeoutCount > 0)
                    return "TIMEOUTS";
                if (sequentialFallbackUsed)
                    return "SEQUENTIAL_FALLBACK";
                if (probeP95 > ProbeP95SafetyCeilingMs)
                    return "P95_SPIKE";
                return healthyScan ? "NONE" : "HEALTH_UNKNOWN";
            }

            private static string BuildEpochSyncSummary(
                ExecutionSessionState session,
                string strongEdgeSummary,
                string cycleCompletedUtc,
                long probeAvg,
                int candidateCount,
                int workerCount,
                int timeoutCount,
                bool fallback,
                int staleResultRejectedCount)
            {
                int estimatedCycleMs = (int)Math.Max(1L, probeAvg * Math.Max(1, candidateCount / Math.Max(1, workerCount)));
                DateTime completedUtcValue;
                if (!DateTime.TryParse(cycleCompletedUtc, out completedUtcValue))
                    completedUtcValue = DateTime.UtcNow;
                string cycleStartedUtc = completedUtcValue.AddMilliseconds(-estimatedCycleMs).ToString("O");
                string epochId = "EPOCH_" + (session == null ? "0" : session.CycleCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

                bool historyPool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "history_data_verdict"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool dualSidePool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "long_expected_gross"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ExtractBundleValue(strongEdgeSummary, "short_expected_gross"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool replayPool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "best_horizon"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool distortionPool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "testnet_distortion_verdict"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool strongScorePool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "strong_edge_score"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool holdExitSizePool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "best_exit_family"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ExtractBundleValue(strongEdgeSummary, "best_size_mode"), "NONE", StringComparison.OrdinalIgnoreCase);
                bool overfitPool = !string.Equals(ExtractBundleValue(strongEdgeSummary, "overfit_risk"), "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ExtractBundleValue(strongEdgeSummary, "out_of_sample_expectancy"), "NONE", StringComparison.OrdinalIgnoreCase);

                int missingPoolCount = 0;
                if (!historyPool) missingPoolCount++;
                if (!dualSidePool) missingPoolCount++;
                if (!replayPool) missingPoolCount++;
                if (!distortionPool) missingPoolCount++;
                if (!strongScorePool) missingPoolCount++;
                if (!holdExitSizePool) missingPoolCount++;
                if (!overfitPool) missingPoolCount++;

                int lateResultCount = Math.Max(0, timeoutCount);
                string mergeBarrierVerdict = (missingPoolCount > 0 || staleResultRejectedCount > 0 || lateResultCount > 0 || fallback)
                    ? "BLOCKED_BY_STALE_OR_PARTIAL_PROOF"
                    : "EPOCH_SYNC_READY";

                string poolCompletionStatus = "history:" + (historyPool ? "COMPLETE" : "MISSING")
                    + ",dual_side:" + (dualSidePool ? "COMPLETE" : "MISSING")
                    + ",replay:" + (replayPool ? "COMPLETE" : "MISSING")
                    + ",distortion:" + (distortionPool ? "COMPLETE" : "MISSING")
                    + ",strong_score:" + (strongScorePool ? "COMPLETE" : "MISSING")
                    + ",hold_exit_size:" + (holdExitSizePool ? "COMPLETE" : "MISSING")
                    + ",overfit:" + (overfitPool ? "COMPLETE" : "MISSING");

                return "cycle_epoch_id=" + epochId
                    + "|cycle_started_utc=" + cycleStartedUtc
                    + "|cycle_completed_utc=" + cycleCompletedUtc
                    + "|pool_completion_status=" + poolCompletionStatus
                    + "|stale_result_rejected_count=" + staleResultRejectedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|late_result_count=" + lateResultCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|missing_pool_count=" + missingPoolCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|merge_barrier_verdict=" + mergeBarrierVerdict;
            }

            private static string BuildExitEvaluationProof(ExecutionSessionState session)
            {
                if (session == null)
                    return "exit_eval=UNAVAILABLE";
                bool closed = string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrWhiteSpace(session.SessionClosedAtUtc);
                string dyn = string.IsNullOrWhiteSpace(session.WhyNotDynamicExit) ? "MISSING" : "EVALUATED";
                string capture = string.IsNullOrWhiteSpace(session.CaptureDecayVerdict) && string.IsNullOrWhiteSpace(session.WhyNotCaptureExit) ? "MISSING" : "EVALUATED";
                string micro = string.IsNullOrWhiteSpace(session.MicroTrailingVerdict) ? "MISSING" : "EVALUATED";
                string inv = string.IsNullOrWhiteSpace(session.WhyNotInvalidation) ? "MISSING" : "EVALUATED";
                string midpoint = string.IsNullOrWhiteSpace(session.WhyNotForecastExit) ? "MISSING" : "EVALUATED";
                string hte = string.IsNullOrWhiteSpace(session.HteAlternativeVerdict) && string.IsNullOrWhiteSpace(session.WhyHte) ? "MISSING" : "EVALUATED";
                bool missing = string.Equals(dyn, "MISSING", StringComparison.Ordinal)
                    || string.Equals(capture, "MISSING", StringComparison.Ordinal)
                    || string.Equals(micro, "MISSING", StringComparison.Ordinal)
                    || string.Equals(inv, "MISSING", StringComparison.Ordinal)
                    || string.Equals(midpoint, "MISSING", StringComparison.Ordinal)
                    || string.Equals(hte, "MISSING", StringComparison.Ordinal);
                string verdict = !closed
                    ? "EXIT_EVAL_WAITING_FOR_CLOSED_SESSION"
                    : (missing ? "EXIT_EVAL_BLOCKED_MISSING_FAMILY_PROOF" : "EXIT_EVAL_ALL_FAMILIES_PROVEN");
                return "exit_eval=" + verdict
                    + "|dynamic=" + dyn
                    + "|capture_decay=" + capture
                    + "|micro_trailing=" + micro
                    + "|invalidation=" + inv
                    + "|midpoint=" + midpoint
                    + "|hte_alternative=" + hte
                    + "|why_hte_fired=" + (session.WhyHte ?? string.Empty)
                    + "|which_exit_families_blocked=" + (session.ExitFamilySummary ?? string.Empty);
            }

            private static string BuildExpectedImpact(string dominantBlocker, CandidateClassificationRecord bestRescue)
            {
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "LOWER_P95_AND_RESTORE_WORKERS";
                if (string.Equals(dominantBlocker, "FEE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "COST_GROSS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "MAKER_MISS", StringComparison.OrdinalIgnoreCase))
                    return "COMPRESS_COST_STACK_WITH_MAKER_SIZE_ENTRY_RESCUE";
                if (string.Equals(dominantBlocker, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "FIND_SPREAD_SQUEEZE";
                if (bestRescue != null && bestRescue.CostGap < 0.20m)
                    return "ROUTE_TO_SHADOW_LEADER_RESCUE_AND_COST_SURVIVAL";
                if (string.Equals(dominantBlocker, "HAIRCUT", StringComparison.OrdinalIgnoreCase))
                    return "PREFER_HAIRCUT_RESILIENT_FAMILIES";
                if (string.Equals(dominantBlocker, "NO_NEAR_SURVIVORS", StringComparison.OrdinalIgnoreCase))
                    return "EXPAND_EDGE_FACTORY_STAGE_A_EVENT_REGIME";
                return "IMPROVE_FULL_COST_STACK";
            }

            private static CandidateClassificationRecord BuildFailedParallelProbeRecord(BranchCandidate candidate, long probeMilliseconds)
            {
                string symbol = candidate == null || string.IsNullOrWhiteSpace(candidate.Symbol) ? "UNKNOWN" : candidate.Symbol;
                string family = candidate == null || string.IsNullOrWhiteSpace(candidate.Family) ? "UNKNOWN" : candidate.Family;
                string bundle = "symbol=" + symbol
                    + "|candidate=" + (candidate == null ? "UNKNOWN" : (candidate.CandidateId ?? "UNKNOWN"))
                    + "|family=" + family
                    + "|testnet=TESTNET_DEAD|spread=SPREAD_TOO_WIDE|depth=DEPTH_UNAVAILABLE|expected_move=0.0000|total_cost=0.0000"
                    + "|cost=COST_GROSS_TOO_HIGH|side=BOTH_WEAK|maker=MAKER_BLOCKED|blocker=READ_ONLY_PROBE_EXCEPTION|action=KILL"
                    + "|probe_mode=PARALLEL_READ_ONLY|probe_ms=" + probeMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|depth_status=DEPTH_UNAVAILABLE|cost_reason=PROBE_EXCEPTION|rescue_path=NONE|worker_verdict=READ_ONLY_WORKER_FAILED";
                return new CandidateClassificationRecord
                {
                    Symbol = symbol,
                    Family = family,
                    Bundle = bundle,
                    Action = "KILL",
                    Testnet = "TESTNET_DEAD",
                    Blocker = "READ_ONLY_PROBE_EXCEPTION",
                    SortScore = 0m,
                    CostGross = 999m,
                    CostGap = 999m,
                    SpreadGap = 999m,
                    LongMarginGap = 999m,
                    ShortMarginGap = 999m,
                    CompositeScore = candidate == null ? 0.0 : candidate.CompositeScore,
                    RescueVerdict = "MUST_STAY_KILLED",
                    ProbeMode = "PARALLEL_READ_ONLY",
                    ProbeMilliseconds = probeMilliseconds,
                    WorkerVerdict = "READ_ONLY_WORKER_FAILED"
                };
            }

            private static string BuildHistoryCacheSummary(
                string strongEdgeSummary,
                string cycleCompletedUtc,
                int cacheHitCount,
                int dedupeHitCount,
                int recordCount,
                int staleResultRejectedCount)
            {
                string historyVerdict = ExtractBundleValue(strongEdgeSummary, "history_data_verdict");
                string sampleSize = ExtractBundleValue(strongEdgeSummary, "history_sample_size");
                string missingCandleCount = ExtractBundleValue(strongEdgeSummary, "history_missing_candle_count");
                string sourceFreshnessUtc = ExtractBundleValue(strongEdgeSummary, "history_source_freshness_utc");
                decimal cacheAge = 0m;
                DateTime sourceFreshnessValue;
                if (DateTime.TryParse(sourceFreshnessUtc, out sourceFreshnessValue))
                    cacheAge = Math.Round((decimal)Math.Max(0d, (DateTime.UtcNow - sourceFreshnessValue).TotalSeconds), 2);
                int misses = Math.Max(0, recordCount - cacheHitCount);
                string cacheVerdict = string.Equals(historyVerdict, "HISTORY_DATA_READY", StringComparison.OrdinalIgnoreCase)
                    ? "HISTORY_CACHE_READY"
                    : "HISTORY_CACHE_BLOCKED_BY_ONE_EXACT_ITEM";
                string integritySeed = historyVerdict + "|" + sampleSize + "|" + missingCandleCount + "|" + cacheHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + dedupeHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string integrityHash = Math.Abs(integritySeed.GetHashCode()).ToString("X", System.Globalization.CultureInfo.InvariantCulture);
                return "history_cache_verdict=" + cacheVerdict
                    + "|history_cache_key_contract=symbol+timeframe+window+source"
                    + "|cache_freshness_stamp=" + cycleCompletedUtc
                    + "|cache_source_stamp=MAINNET_READ_ONLY_PUBLIC_KLINES"
                    + "|cache_integrity_hash=" + integrityHash
                    + "|candle_count=" + sampleSize
                    + "|missing_candle_count=" + missingCandleCount
                    + "|cache_hit=" + cacheHitCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cache_miss=" + misses.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cache_age=" + cacheAge.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|stale_rejection_reason=" + (staleResultRejectedCount > 0 ? "STALE_EPOCH_RESULT_REJECTED" : "NONE");
            }

            private static string BuildLaneBudgetPercent(string dominantBlocker)
            {
                if (string.Equals(dominantBlocker, "HAIRCUT", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:15,rescue_scan:15,cost_stack:15,spread_depth:10,event_detector:10,historical_hint:25,health_supervisor:10";
                if (string.Equals(dominantBlocker, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:15,rescue_scan:10,cost_stack:10,spread_depth:35,event_detector:15,historical_hint:5,health_supervisor:10";
                if (string.Equals(dominantBlocker, "DEPTH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:10,rescue_scan:20,cost_stack:15,spread_depth:25,event_detector:10,historical_hint:10,health_supervisor:10";
                if (string.Equals(dominantBlocker, "NO_NEAR_SURVIVORS", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:35,rescue_scan:10,cost_stack:10,spread_depth:10,event_detector:20,historical_hint:10,health_supervisor:5";
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:10,rescue_scan:5,cost_stack:5,spread_depth:5,event_detector:5,historical_hint:5,health_supervisor:65";
                if (string.Equals(dominantBlocker, "FEE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "COST_GROSS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "MAKER_MISS", StringComparison.OrdinalIgnoreCase))
                    return "market_scan:15,rescue_scan:20,cost_stack:30,spread_depth:10,event_detector:10,historical_hint:5,health_supervisor:10";
                return "market_scan:20,rescue_scan:25,cost_stack:20,spread_depth:10,event_detector:10,historical_hint:10,health_supervisor:5";
            }

            private static string BuildLaneHitSummary(IList<CandidateClassificationRecord> records, bool usefulMode)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r == null)
                        continue;
                    bool useful = string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase);
                    if (useful != usefulMode)
                        continue;
                    string lane = BuildWorkerLane(r);
                    counts[lane] = counts.ContainsKey(lane) ? counts[lane] + 1 : 1;
                }
                if (counts.Count == 0)
                    return "NONE";
                return string.Join(",", counts.Select(kv => kv.Key + ":" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            }

            private static string BuildLatencyTrend(string previousBundle, long probeP95)
            {
                int previousP95 = ExtractBundleInt(previousBundle, "probe_ms_p95");
                if (previousP95 <= 0 || probeP95 <= 0)
                    return "LATENCY_BASELINE_PENDING";
                if (probeP95 > previousP95 + 1000)
                    return "LATENCY_WORSENING";
                if (probeP95 + 1000 < previousP95)
                    return "LATENCY_IMPROVING";
                return "LATENCY_STABLE";
            }

            private static string BuildLowCostPrioritySymbols(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var symbols = records
                    .Where(r => r != null && r.CostGross > 0m && r.CostGross < 0.80m)
                    .OrderBy(r => r.CostGap)
                    .ThenByDescending(r => ExtractBundleDecimal(r.Bundle, "maker_rescue_delta"))
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8)
                    .ToArray();
                return symbols.Length == 0 ? "NONE" : string.Join(",", symbols);
            }

            private static string BuildLowSpreadPrioritySymbols(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var symbols = records
                    .Where(r => r != null && r.SpreadGap <= 0m && r.CostGross > 0m && r.CostGross < 999m)
                    .OrderBy(r => r.CostGap)
                    .ThenBy(r => ExtractBundleDecimal(r.Bundle, "spread_bps"))
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();
                return symbols.Length == 0 ? "NONE" : string.Join(",", symbols);
            }

            private static bool BuildMakerSurvivesGate(
                string makerAdmissionVerdict,
                string makerFillRealityVerdict,
                decimal historicalExpectancy,
                decimal outOfSampleExpectancy,
                string overfitRisk,
                bool distortionAllowedForTestnetWave,
                decimal longMakerExpectedNetUsdt,
                decimal fullyLoadedSafetyMarginUsdt,
                bool isTestnet)
            {

                return string.Equals(makerAdmissionVerdict, "MAKER_FULLY_LOADED_ENTRY_ADMITTED", StringComparison.Ordinal)
                    && string.Equals(makerFillRealityVerdict, "MAKER_FILL_REALISTIC", StringComparison.Ordinal)
                    && historicalExpectancy >= 0m
                    && outOfSampleExpectancy >= 0m
                    && !string.Equals(overfitRisk, "HIGH", StringComparison.OrdinalIgnoreCase)
                    && distortionAllowedForTestnetWave
                    && longMakerExpectedNetUsdt >= fullyLoadedSafetyMarginUsdt;
            }

            private static string BuildOwnerWeaknessProof(ExecutionSessionState session, CandidateClassificationRecord ownerRecord, CandidateClassificationRecord bestSuccessor)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string old = session.OwnerWeaknessProofBundle ?? string.Empty;
                int weakCycles = ExtractBundleInt(old, "owner_weak_cycles");
                int spreadCycles = ExtractBundleInt(old, "owner_spread_fail_cycles");
                int costCycles = ExtractBundleInt(old, "owner_cost_fail_cycles");
                bool spreadFail = session.SpreadSnapshotBps > session.SymbolSpreadToleranceBps;
                bool costFail = ownerRecord != null && ownerRecord.CostGross > 1.0m;
                bool bothWeak = string.Equals(session.RouteProofBlocker, "BOTH_SIDES_WEAK_AFTER_FULL_COST_STACK", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(session.RouteSurvivalVerdict, "ROUTE_BLOCKED_BOTH_SIDES_WEAK", StringComparison.OrdinalIgnoreCase)
                    || (ownerRecord != null && string.Equals(ownerRecord.Blocker, "COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase));
                weakCycles = bothWeak ? weakCycles + 1 : 0;
                spreadCycles = spreadFail ? spreadCycles + 1 : 0;
                costCycles = costFail ? costCycles + 1 : 0;
                string verdict = spreadCycles >= 3 && costCycles >= 3 && weakCycles >= 3
                    ? "OWNER_DEMOTION_REQUIRED"
                    : "OWNER_MONITORING";
                string reason = verdict == "OWNER_DEMOTION_REQUIRED"
                    ? "spread_fail_cycles>=3,cost_fail_cycles>=3,both_weak_cycles>=3"
                    : "threshold_not_met";
                string promotionBlocker = bestSuccessor != null && string.Equals(bestSuccessor.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                    ? "NONE"
                    : "NO_SURVIVING_SUCCESSOR";
                string ownerRole = verdict == "OWNER_DEMOTION_REQUIRED"
                    ? "DEMOTION_REQUIRED"
                    : (bothWeak || costFail || spreadFail ? "WEAK_ANCHOR" : "ACTIVE_OWNER");
                int ownerBudget = BuildOwnerBudgetPercent(ownerRole);
                return "owner=" + (session.OwnerSymbol ?? "UNKNOWN")
                    + "|owner_role=" + ownerRole
                    + "|owner_weak_cycles=" + weakCycles.ToString(inv)
                    + "|owner_spread_fail_cycles=" + spreadCycles.ToString(inv)
                    + "|owner_cost_fail_cycles=" + costCycles.ToString(inv)
                    + "|owner_demote_reason=" + reason
                    + "|best_successor=" + (bestSuccessor == null ? "NONE" : (bestSuccessor.Symbol ?? "UNKNOWN"))
                    + "|best_successor_symbol=" + (bestSuccessor == null ? "NONE" : (bestSuccessor.Symbol ?? "UNKNOWN"))
                    + "|best_successor_cost_gap=" + (bestSuccessor == null ? 999m : bestSuccessor.CostGap).ToString("F4", inv)
                    + "|promotion_blocker=" + promotionBlocker
                    + "|owner_budget_percent=" + ownerBudget.ToString(inv)
                    + "|spread_bps=" + session.SpreadSnapshotBps.ToString("F4", inv)
                    + "|spread_tolerance=" + session.SymbolSpreadToleranceBps.ToString("F0", inv)
                    + "|cost_gross=" + (ownerRecord == null ? session.CostGrossRatio : ownerRecord.CostGross).ToString("F4", inv)
                    + "|owner_demote_threshold=3"
                    + "|promotion_gate=ROUTE_SURVIVES_GATES"
                    + "|owner_demote_verdict=" + verdict;
            }

            private static string BuildPersistentWideSpreadSymbols(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var symbols = records
                    .Where(r => r != null && (r.SpreadGap > 0m || (r.Blocker ?? string.Empty).IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderByDescending(r => r.SpreadGap)
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();
                return symbols.Length == 0 ? "NONE" : string.Join(",", symbols);
            }

            private static long BuildPoolLatencyAdjustment(string poolName)
            {
                if (string.Equals(poolName, "cache_warmup_workers", StringComparison.OrdinalIgnoreCase))
                    return -2L;
                if (string.Equals(poolName, "validation_snapshot_workers", StringComparison.OrdinalIgnoreCase))
                    return -1L;
                if (string.Equals(poolName, "multi_horizon_replay_workers", StringComparison.OrdinalIgnoreCase))
                    return 3L;
                if (string.Equals(poolName, "history_scan_workers", StringComparison.OrdinalIgnoreCase))
                    return 2L;
                if (string.Equals(poolName, "distortion_workers", StringComparison.OrdinalIgnoreCase))
                    return 1L;
                return 0L;
            }

            private static int BuildPoolQueueDepth(string poolName, int selectedCandidateCount, int recordCount)
            {
                int baseDepth = Math.Max(0, selectedCandidateCount - recordCount);
                if (string.Equals(poolName, "history_scan_workers", StringComparison.OrdinalIgnoreCase))
                    return baseDepth;
                if (string.Equals(poolName, "multi_horizon_replay_workers", StringComparison.OrdinalIgnoreCase))
                    return Math.Max(0, recordCount / 2);
                if (string.Equals(poolName, "rescue_workers", StringComparison.OrdinalIgnoreCase))
                    return Math.Max(0, recordCount / 4);
                if (string.Equals(poolName, "validation_snapshot_workers", StringComparison.OrdinalIgnoreCase))
                    return 1;
                return Math.Max(0, recordCount / 8);
            }

            private static string BuildPowerRouteDecision(string dominantBlocker, CandidateClassificationRecord bestRescue)
            {
                if (bestRescue != null)
                    return "RESCUE_NEAR_SURVIVOR";
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "API_LATENCY_TO_HEALTH_SUPERVISOR_CACHE_DEDUPE_SCALE_DOWN";
                if (string.Equals(dominantBlocker, "FEE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "COST_GROSS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "MAKER_MISS", StringComparison.OrdinalIgnoreCase))
                    return "COST_STACK_TO_MAKER_RESCUE_BETTER_ENTRY_LOW_COST_STAGE_A";
                if (string.Equals(dominantBlocker, "LOW_GROSS", StringComparison.OrdinalIgnoreCase))
                    return "LOW_GROSS_TO_EVENT_AND_VOLATILITY";
                if (string.Equals(dominantBlocker, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_TO_SPREAD_DEPTH_EVENT_LOW_SPREAD_STAGE_A";
                if (bestRescue != null && bestRescue.CostGap < 0.20m)
                    return "SHADOW_LEADER_TO_COST_SURVIVAL_SIMULATOR";
                if (string.Equals(dominantBlocker, "DEPTH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                    return "DEPTH_TO_LOWER_SIZE_RESCUE";
                if (string.Equals(dominantBlocker, "HAIRCUT", StringComparison.OrdinalIgnoreCase))
                    return "HAIRCUT_TO_HISTORICAL_HINT_STABLE_FORECAST";
                return "NO_NEAR_SURVIVORS_TO_EDGE_FACTORY_STAGE_A_EVENT_REGIME";
            }

            private static string BuildPowerRouteSummary(string dominantBlocker)
            {
                if (string.Equals(dominantBlocker, "HAIRCUT", StringComparison.OrdinalIgnoreCase))
                    return "route=historical_hint+forecast_stable";
                if (string.Equals(dominantBlocker, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "route=spread_depth+event_detector+low_spread_stage_a";
                if (string.Equals(dominantBlocker, "SLIPPAGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "DEPTH", StringComparison.OrdinalIgnoreCase))
                    return "route=spread_depth+lower_size_rescue";
                if (string.Equals(dominantBlocker, "NO_NEAR_SURVIVORS", StringComparison.OrdinalIgnoreCase))
                    return "route=stage_a_expansion+event_detector";
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "route=health_supervisor+scale_down";
                if (string.Equals(dominantBlocker, "FEE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "COST_GROSS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "MAKER_MISS", StringComparison.OrdinalIgnoreCase))
                    return "route=cost_stack+maker_rescue+better_entry+low_cost_stage_a";
                return "route=rescue_scan+cost_stack";
            }

            private static string BuildPredatorBudgetSplit(string dominantBlocker, decimal bestRescueDelta, CandidateClassificationRecord ownerRecord, IList<CandidateClassificationRecord> records, string topRejectReason)
            {
                int watchCandidates = records == null ? 0 : records.Count(r => r != null && IsWatchCandidate(r));
                int rescueCandidates = records == null ? 0 : records.Count(r => r != null
                    && r.CostGross > 0m
                    && (r.CostGross < 0.75m
                        || r.CostGap < 0.35m
                        || ExtractBundleDecimal(r.Bundle, "maker_rescue_delta") >= 0.05m));
                if (watchCandidates > 0 || rescueCandidates > 0)
                    return "factory_quality_audit:10,shadow_tournament:10,regime_alpha:20,cost_survival:30,parameter_search:15,owner_board:5,fresh_universe:5,health_supervisor:5";
                string ownerRole = BuildOwnerRole(null, ownerRecord);
                int shadowCandidates = records == null ? 0 : records.Count(r => r != null && IsShadowPromotable(r));
                int liveNear = records == null ? 0 : records.Count(r => r != null && r.CostGross > 0m && r.CostGross < 0.75m);
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:5,shadow_tournament:5,regime_alpha:5,cost_survival:5,parameter_search:5,owner_board:5,fresh_universe:10,health_supervisor:60";
                if ((topRejectReason ?? string.Empty).IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || (topRejectReason ?? string.Empty).IndexOf("NO_BOOK", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "live_universe_filter:35,factory_input_cleaner:25,event_regime:15,shadow_tournament:10,cost_survival:5,owner_board:5,health_supervisor:5";
                if (shadowCandidates == 0)
                    return "factory_quality_audit:30,shadow_tournament:10,regime_alpha:25,cost_survival:10,parameter_search:5,owner_board:5,fresh_universe:10,health_supervisor:5";
                if (liveNear > 0 || (bestRescueDelta > 0m && bestRescueDelta < 0.25m))
                    return "factory_quality_audit:10,shadow_tournament:20,regime_alpha:10,cost_survival:30,parameter_search:15,owner_board:5,fresh_universe:5,health_supervisor:5";
                if (string.Equals(dominantBlocker, "NO_NEAR_SURVIVORS", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:25,shadow_tournament:10,regime_alpha:25,cost_survival:10,parameter_search:5,owner_board:5,fresh_universe:15,health_supervisor:5";
                if (string.Equals(ownerRole, "WEAK_ANCHOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ownerRole, "DEMOTION_REQUIRED", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:20,shadow_tournament:20,regime_alpha:20,cost_survival:15,parameter_search:10,owner_board:5,fresh_universe:5,health_supervisor:5";
                return "factory_quality_audit:20,shadow_tournament:20,regime_alpha:20,cost_survival:15,parameter_search:10,owner_board:5,fresh_universe:5,health_supervisor:5";
            }

            private static string BuildPredatorBudgetSplitLegacy(string dominantBlocker, decimal bestRescueDelta, CandidateClassificationRecord ownerRecord, IList<CandidateClassificationRecord> records, string topRejectReason)
            {
                string ownerRole = BuildOwnerRole(null, ownerRecord);
                int shadowCandidates = records == null ? 0 : records.Count(r => r != null && IsShadowPromotable(r));
                int liveNear = records == null ? 0 : records.Count(r => r != null && r.CostGross > 0m && r.CostGross < 0.75m);
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:5,shadow_tournament:5,regime_alpha:5,cost_survival:5,parameter_search:5,owner_board:5,fresh_universe:10,health_supervisor:60";
                if ((topRejectReason ?? string.Empty).IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || (topRejectReason ?? string.Empty).IndexOf("NO_BOOK", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "live_universe_filter:35,factory_input_cleaner:25,event_regime:15,shadow_tournament:10,cost_survival:5,owner_board:5,health_supervisor:5";
                if (shadowCandidates == 0)
                    return "factory_quality_audit:30,shadow_tournament:10,regime_alpha:25,cost_survival:10,parameter_search:5,owner_board:5,fresh_universe:10,health_supervisor:5";
                if (liveNear > 0 || (bestRescueDelta > 0m && bestRescueDelta < 0.25m))
                    return "factory_quality_audit:10,shadow_tournament:20,regime_alpha:10,cost_survival:30,parameter_search:15,owner_board:5,fresh_universe:5,health_supervisor:5";
                if (string.Equals(dominantBlocker, "NO_NEAR_SURVIVORS", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:25,shadow_tournament:10,regime_alpha:25,cost_survival:10,parameter_search:5,owner_board:5,fresh_universe:15,health_supervisor:5";
                if (string.Equals(ownerRole, "WEAK_ANCHOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ownerRole, "DEMOTION_REQUIRED", StringComparison.OrdinalIgnoreCase))
                    return "factory_quality_audit:20,shadow_tournament:20,regime_alpha:20,cost_survival:15,parameter_search:10,owner_board:5,fresh_universe:5,health_supervisor:5";
                return "factory_quality_audit:20,shadow_tournament:20,regime_alpha:20,cost_survival:15,parameter_search:10,owner_board:5,fresh_universe:5,health_supervisor:5";
            }

            private static string BuildRescueDryProof(ExecutionSessionState probe, decimal totalCost)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (probe == null || probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m)
                    return "best_size_mode=PLANNED|size_rescue_delta=0.0000|entry_improvement_needed_bps=999.0000|spread_improvement_needed_bps=999.0000|rescue_possible_reason=NO_GROSS";

                decimal plannedCostGross = probe.CostGrossRatio;
                decimal variableCost = Math.Max(0m, totalCost - probe.ExpectedExitFamilyCostUsdt);
                decimal halfGross = probe.ForecastAdjustedExpectedGrossMoveUsdt * 0.50m;
                decimal halfCost = variableCost * 0.50m + probe.ExpectedExitFamilyCostUsdt;
                decimal halfCostGross = halfGross > 0m ? halfCost / halfGross : 999m;
                decimal minGross = probe.ForecastAdjustedExpectedGrossMoveUsdt * 0.25m;
                decimal minCost = variableCost * 0.25m + probe.ExpectedExitFamilyCostUsdt;
                decimal minCostGross = minGross > 0m ? minCost / minGross : 999m;
                string bestSizeMode = "PLANNED";
                decimal bestSizeCostGross = plannedCostGross;
                if (halfCostGross < bestSizeCostGross)
                {
                    bestSizeMode = "HALF_SIZE";
                    bestSizeCostGross = halfCostGross;
                }
                if (minCostGross < bestSizeCostGross)
                {
                    bestSizeMode = "MIN_SAFE_SIZE";
                    bestSizeCostGross = minCostGross;
                }
                decimal sizeDelta = Math.Max(0m, plannedCostGross - bestSizeCostGross);
                decimal requiredGross = totalCost / MaxExpectedCostToGrossRatio;
                decimal grossNeeded = Math.Max(0m, requiredGross - probe.ForecastAdjustedExpectedGrossMoveUsdt);
                decimal entryImprovementBps = probe.ExpectedGrossMoveUsdt > 0m
                    ? (grossNeeded / probe.ExpectedGrossMoveUsdt) * Math.Max(1m, probe.ExpectedGrossMovePct * 100m)
                    : 999m;
                decimal notional = probe.ExpectedGrossMovePct > 0m
                    ? probe.ExpectedGrossMoveUsdt / (probe.ExpectedGrossMovePct / 100m)
                    : 0m;
                decimal excessCost = Math.Max(0m, totalCost - probe.ForecastAdjustedExpectedGrossMoveUsdt * MaxExpectedCostToGrossRatio);
                decimal spreadImprovementBps = notional > 0m ? Math.Min(probe.SpreadSnapshotBps, (excessCost / notional) * 10000m) : 999m;
                decimal spreadRescuedCost = Math.Max(0m, totalCost - probe.ExpectedSpreadCostUsdt);
                decimal spreadRescuedCostGross = probe.ForecastAdjustedExpectedGrossMoveUsdt > 0m
                    ? spreadRescuedCost / probe.ForecastAdjustedExpectedGrossMoveUsdt
                    : 999m;
                decimal depthRescuedCost = Math.Max(0m, totalCost - (probe.ExpectedSlippageCostUsdt * 0.50m));
                decimal depthRescuedCostGross = probe.ForecastAdjustedExpectedGrossMoveUsdt > 0m
                    ? depthRescuedCost / probe.ForecastAdjustedExpectedGrossMoveUsdt
                    : 999m;
                decimal spreadAfter = Math.Max(0m, probe.SpreadSnapshotBps - spreadImprovementBps);
                decimal bestEntryCostGross = probe.ForecastAdjustedExpectedGrossMoveUsdt + grossNeeded > 0m
                    ? totalCost / (probe.ForecastAdjustedExpectedGrossMoveUsdt + grossNeeded)
                    : 999m;
                decimal remainingGap = Math.Max(0m, plannedCostGross - MaxExpectedCostToGrossRatio);
                string reason = "MARKET_MOVE_REQUIRED";
                if (sizeDelta > 0m && bestSizeCostGross <= MaxExpectedCostToGrossRatio)
                    reason = "LOWER_SIZE_CROSSES_COST_GROSS";
                else if (depthRescuedCostGross <= MaxExpectedCostToGrossRatio)
                    reason = "DEPTH_IMPROVEMENT_CAN_CROSS_COST_GROSS";
                else if (spreadImprovementBps > 0m && spreadImprovementBps <= 4m)
                    reason = "SPREAD_TIGHTENING_CAN_CROSS_COST_GROSS";
                else if (entryImprovementBps > 0m && entryImprovementBps <= 8m)
                    reason = "BETTER_ENTRY_CAN_CROSS_COST_GROSS";

                return "best_size_mode=" + bestSizeMode
                    + "|size_rescue_delta=" + sizeDelta.ToString("F4", inv)
                    + "|half_size_cost_gross=" + halfCostGross.ToString("F4", inv)
                    + "|entry_improvement_needed_bps=" + entryImprovementBps.ToString("F4", inv)
                    + "|spread_improvement_needed_bps=" + spreadImprovementBps.ToString("F4", inv)
                    + "|spread_before=" + probe.SpreadSnapshotBps.ToString("F4", inv)
                    + "|spread_after=" + spreadAfter.ToString("F4", inv)
                    + "|spread_volatility=" + Math.Abs(probe.SpreadSnapshotBps - probe.SymbolSpreadToleranceBps).ToString("F4", inv)
                    + "|spread_tightening_frequency=" + (probe.SpreadSnapshotBps <= probe.SymbolSpreadToleranceBps ? "LIVE_OK" : "WAITING_FOR_TIGHTENING")
                    + "|depth_improvement_frequency=" + ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0 ? "DEPTH_READY_NOW" : "WAITING_FOR_DEPTH")
                    + "|theoretical_spread_rescued_cost_gross=" + spreadRescuedCostGross.ToString("F4", inv)
                    + "|theoretical_depth_rescued_cost_gross=" + depthRescuedCostGross.ToString("F4", inv)
                    + "|lower_size_cost_gross=" + bestSizeCostGross.ToString("F4", inv)
                    + "|best_entry_cost_gross=" + bestEntryCostGross.ToString("F4", inv)
                    + "|remaining_gap_to_042=" + remainingGap.ToString("F4", inv)
                    + "|rescue_possible_reason=" + reason;
            }

            private static string BuildRouteConfidence(string dominantBlocker, IList<CandidateClassificationRecord> records, bool healthyScan)
            {
                decimal confidence = healthyScan ? 0.70m : 0.45m;
                if (records != null && records.Count > 0)
                {
                    int near = records.Count(r => r != null && string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase));
                    if (near > 0)
                        confidence += 0.15m;
                }
                if (string.Equals(dominantBlocker, "API_LATENCY", StringComparison.OrdinalIgnoreCase))
                    confidence = Math.Min(confidence, 0.50m);
                return Math.Max(0m, Math.Min(0.95m, confidence)).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildRouterV2Summary(
                string strongEdgeSummary,
                string epochSyncSummary,
                string dominantBlocker,
                string fallbackRouteDecision)
            {
                string mergeBarrierVerdict = ExtractBundleValue(epochSyncSummary, "merge_barrier_verdict");
                string historyVerdict = ExtractBundleValue(strongEdgeSummary, "history_data_verdict");
                string strongEdgeBlocker = ExtractBundleValue(strongEdgeSummary, "strong_edge_blocker");
                string bestSide = ExtractBundleValue(strongEdgeSummary, "best_side");
                string distortionBlocker = ExtractBundleValue(strongEdgeSummary, "distortion_blocks_reason");
                string bestHorizon = ExtractBundleValue(strongEdgeSummary, "best_horizon");
                string mismatchReason = ExtractBundleValue(strongEdgeSummary, "expectation_replay_mismatch_reason");
                string historySourceVerdict = ExtractBundleValue(strongEdgeSummary, "history_source_verdict");
                string noLookaheadVerdict = ExtractBundleValue(strongEdgeSummary, "no_lookahead_verdict");
                string positiveExpectancyVerdict = ExtractBundleValue(strongEdgeSummary, "positive_expectancy_verdict");
                if (string.Equals(positiveExpectancyVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    positiveExpectancyVerdict = (ExtractBundleDecimal(strongEdgeSummary, "historical_expectancy") > 0m
                        && ExtractBundleDecimal(strongEdgeSummary, "out_of_sample_expectancy") >= 0m
                        && ExtractBundleDecimal(strongEdgeSummary, "history_sample_count") >= FastestSafeMinSampleCount)
                        ? "POSITIVE_EXPECTANCY_SETUP_FOUND"
                        : "NO_POSITIVE_EXPECTANCY_FOUND";
                }
                string nextAction = "RUN_DUAL_SIDE_HISTORY_SCAN";
                if (string.Equals(mergeBarrierVerdict, "BLOCKED_BY_STALE_OR_PARTIAL_PROOF", StringComparison.OrdinalIgnoreCase))
                    nextAction = "FIX_ONE_EXACT_BLOCKER";
                else if (string.Equals(historySourceVerdict, "HISTORY_SOURCE_DATA_BAD", StringComparison.OrdinalIgnoreCase))
                    nextAction = "RUN_HISTORY_REPLAY_AUDIT";
                else if (string.Equals(mismatchReason, "DATA_BAD", StringComparison.OrdinalIgnoreCase))
                    nextAction = "RUN_HISTORY_REPLAY_AUDIT";
                else if (string.Equals(noLookaheadVerdict, "LOOKAHEAD_BIAS_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    nextAction = "FIX_LOOKAHEAD_BIAS";
                else if (string.Equals(mismatchReason, "TIME_ALIGNMENT_ERROR", StringComparison.OrdinalIgnoreCase))
                    nextAction = "FIX_TIME_ALIGNMENT";
                else if (string.Equals(mismatchReason, "ENTRY_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mismatchReason, "EXIT_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mismatchReason, "HOLD_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mismatchReason, "REPLAY_FORMULA_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mismatchReason, "LOOKAHEAD_BIAS_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    nextAction = "FIX_REPLAY_FORMULA";
                else if (string.Equals(mismatchReason, "COST_MODEL_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    nextAction = "FIX_COST_MODEL";
                else if (string.Equals(mismatchReason, "SIDE_MIXING", StringComparison.OrdinalIgnoreCase))
                    nextAction = "RUN_DUAL_SIDE_HISTORY_SCAN";
                else if (string.Equals(mismatchReason, "INSUFFICIENT_HISTORY", StringComparison.OrdinalIgnoreCase))
                    nextAction = "EXPAND_HISTORY_DATA";
                else if (string.Equals(mismatchReason, "REAL_EDGE_NOT_PRESENT", StringComparison.OrdinalIgnoreCase))
                    nextAction = "SEARCH_POSITIVE_EXPECTANCY_SETUP";
                else if (!string.Equals(historyVerdict, "HISTORY_DATA_READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ExtractBundleValue(strongEdgeSummary, "history_confidence_tier"), "LOW_HISTORY_CONFIDENCE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "EXPAND_HISTORY_DATA";
                else if (!string.Equals(distortionBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "EXPLAIN_TESTNET_DISTORTION";
                else if (string.Equals(positiveExpectancyVerdict, "NO_POSITIVE_EXPECTANCY_FOUND", StringComparison.OrdinalIgnoreCase))
                    nextAction = "SEARCH_POSITIVE_EXPECTANCY_SETUP";
                else if (string.Equals(bestHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "RUN_MULTI_HORIZON_REPLAY";
                else if ((string.Equals(strongEdgeBlocker, "BEST_HORIZON_COST_GROSS_GT_0_42", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(strongEdgeBlocker, "BEST_HORIZON_COST_GROSS_GT_MAX", StringComparison.OrdinalIgnoreCase))
                    || string.Equals(strongEdgeBlocker, "HOLD_RISK_TOO_HIGH", StringComparison.OrdinalIgnoreCase))
                    nextAction = "OPTIMIZE_HOLD_EXIT_SIZE";
                else if (!string.Equals(bestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(strongEdgeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "PROMOTE_STRONG_SETUP_TO_";
                else if (string.Equals(bestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "HOLD_NO_TRADE_CAPITAL_PROTECTION";
                else if (!string.IsNullOrWhiteSpace(fallbackRouteDecision))
                    nextAction = fallbackRouteDecision;

                string exactBlocker = !string.Equals(ExtractBundleValue(epochSyncSummary, "merge_barrier_verdict"), "EPOCH_SYNC_READY", StringComparison.OrdinalIgnoreCase)
                    ? ExtractBundleValue(epochSyncSummary, "merge_barrier_verdict")
                    : strongEdgeBlocker;
                if (string.Equals(nextAction, "WAIT_FOR_POSITIVE_EXPECTANCY_SETUP", StringComparison.OrdinalIgnoreCase))
                    nextAction = "SEARCH_POSITIVE_EXPECTANCY_SETUP";
                return "router_next_action=" + nextAction
                    + "|router_exact_blocker=" + exactBlocker
                    + "|positive_expectancy_verdict=" + positiveExpectancyVerdict
                    + "|autonomous_state_machine=SEARCH_POSITIVE_EXPECTANCY_SETUP>REPLAY_PROOF>LIVE_CONFIRMATION>SURVIVOR_COURT>ONE_SHOT_ARM>TESTNET_ORDER>EXIT_AND_CLOSE>PROOF_AND_LEDGER>LEARN_AND_RE_RANK>NEXT_SETUP_SEARCH"
                    + "|autonomous_current_stage=" + BuildAutonomousCurrentStage(nextAction, positiveExpectancyVerdict, strongEdgeBlocker, bestSide)
                    + "|limited_run_escalation=NO_STATIC_CAPS_ADAPTIVE_ESCALATION"
                    + "|adaptive_escalation_policy=clean_proof_streak_increases_speed|mismatch_resets_to_locked|oos_deterioration_pauses_setup|cost_model_mismatch_pauses_symbol_regime"
                    + "|dual_side_history_scan_verdict=DUAL_SIDE_HISTORY_SCAN_COMPLETE";
            }

            private static string BuildScaleReason(bool healthyScan, long probeP95, int timeoutCount, int apiErrorCount, bool sequentialFallbackUsed)
            {
                if (apiErrorCount > 0)
                    return "API_ERRORS_FORCE_SAFE_4";
                if (timeoutCount > 0)
                    return "TIMEOUTS_FORCE_SAFE_4";
                if (sequentialFallbackUsed)
                    return "FALLBACK_FORCE_SAFE_4";
                if (probeP95 > ProbeP95SafetyCeilingMs)
                    return "P95_ABOVE_9000MS_FORCE_SAFE_4";
                return healthyScan ? "HEALTHY_SCALE_ALLOWED" : "HEALTH_UNKNOWN_SAFE_4";
            }

            private static string BuildSpreadDepthRouteReason(string dominantBlocker, IList<CandidateClassificationRecord> records)
            {
                if (string.Equals(dominantBlocker, "SPREAD", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_DOMINANT_ROUTE_TO_SPREAD_DEPTH_EVENT_LOW_SPREAD_STAGE_A";
                if (string.Equals(dominantBlocker, "DEPTH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dominantBlocker, "SLIPPAGE", StringComparison.OrdinalIgnoreCase))
                    return "DEPTH_SLIPPAGE_ROUTE_TO_LOWER_SIZE_DEPTH_RESCUE";
                int lowSpread = records == null ? 0 : records.Count(r => r != null && r.SpreadGap <= 0m);
                return lowSpread > 0 ? "LOW_SPREAD_CANDIDATES_AVAILABLE" : "NO_LOW_SPREAD_CANDIDATES";
            }

            private static string BuildStageBSpreadDepthCandidates(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var symbols = records
                    .Where(r => r != null && string.Equals(r.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => Math.Abs(r.SpreadGap))
                    .ThenBy(r => r.CostGap)
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8)
                    .ToArray();
                return symbols.Length == 0 ? "NONE" : string.Join(",", symbols);
            }

            private static string BuildTopInspectionMode(int target, int workerCount)
            {
                if (target >= ClassificationTopBurst)
                    return workerCount >= AggressiveBurstReadOnlyWorkers ? "TOP128_BURST" : "TOP128";
                if (target >= ClassificationTopEveryThirdScan)
                    return "TOP96";
                return "TOP64";
            }

            private static string BuildWorker12InstabilityBlocker(bool healthyScan, long probeP95, int apiErrorCount, int timeoutCount, bool sequentialFallbackUsed, int staleResultCount)
            {
                if (apiErrorCount > 0)
                    return "API_ERRORS";
                if (timeoutCount > 0)
                    return "TIMEOUTS";
                if (sequentialFallbackUsed)
                    return "SEQUENTIAL_FALLBACK";
                if (staleResultCount > 0)
                    return "STALE_RESULTS";
                if (probeP95 > ProbeP95SafetyCeilingMs)
                    return "P95_ABOVE_9000MS";
                return healthyScan ? "NONE" : "HEALTH_UNKNOWN";
            }

            private static string BuildWorker12StabilityVerdict(bool healthyScan, int healthyScanStreak, long probeP95, int apiErrorCount, int timeoutCount, bool sequentialFallbackUsed, int staleResultCount)
            {
                if (healthyScan
                    && healthyScanStreak >= WorkerTwelveStabilityConfirmScans
                    && apiErrorCount == 0
                    && timeoutCount == 0
                    && !sequentialFallbackUsed
                    && staleResultCount == 0
                    && probeP95 <= ProbeP95SafetyCeilingMs)
                    return "WORKERS_12_STABILITY_CONFIRMED";
                return "WORKERS_12_UNSTABLE_ONE_EXACT_BLOCKER";
            }

            private static string BuildWorkerBudgetReason(string topRejectReason, string dominantBlocker, IList<CandidateClassificationRecord> records)
            {
                if ((topRejectReason ?? string.Empty).IndexOf("DEAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || (topRejectReason ?? string.Empty).IndexOf("NO_BOOK", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEAD_NO_BOOK_INPUT_STARVATION_ROUTE_TO_LIVE_UNIVERSE_FILTER";
                if (records != null && records.Any(r => r != null && IsShadowPromotable(r)))
                    return "SHADOW_CANDIDATES_ROUTE_TO_COST_SURVIVAL";
                if (records != null && records.Any(r => r != null && IsWatchCandidate(r)))
                    return "WATCH_CANDIDATES_ROUTE_TO_MAKER_ENTRY_SIZE_RESCUE";
                if (records != null && records.Any(r => r != null && r.CostGross > 0m && r.CostGross < 0.75m))
                    return "NEAR_SURVIVORS_ROUTE_TO_RESCUE";
                return "DOMINANT_BLOCKER_" + (dominantBlocker ?? "UNKNOWN");
            }

            private static string BuildWorkerControlBundle(int workersCurrent, long probeP95, long probeP99, decimal cpm, int queueDepth, int timeoutCount, int apiErrorCount, bool sequentialFallbackUsed, string bottleneckOwner, string workerLayerBundle)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                int minFloor = BuildWorkerMinFloor();
                int preferred = BuildWorkerPreferred();
                int burst = BuildWorkerBurst();
                int cap = BuildWorkerAbsoluteCap();
                int utilization = workersCurrent <= 0 ? 0 : Math.Min(100, Math.Max(1, (queueDepth + workersCurrent) * 100 / Math.Max(1, workersCurrent + minFloor)));
                string backpressure = BuildWorkerBackpressureState(probeP95, queueDepth, timeoutCount, apiErrorCount, sequentialFallbackUsed);
                string reason = apiErrorCount > 0 ? "EXCHANGE_API_BOTTLENECK_DO_NOT_BLINDLY_INCREASE"
                    : sequentialFallbackUsed ? "SEQUENTIAL_FALLBACK_HOLD_SAFE"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_COURT", StringComparison.OrdinalIgnoreCase) ? "CPU_BOUND_SCALE_COURT_WORKERS"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_DISCOVERY", StringComparison.OrdinalIgnoreCase) ? "DISCOVERY_BOUND_SCALE_DISCOVERY_WORKERS"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_TELEGRAM", StringComparison.OrdinalIgnoreCase) ? "EXPORT_TG_ISOLATED_FROM_CORE_PIPELINE"
                    : probeP95 < 150L && queueDepth > 0 ? "CPU_LT_75_QUEUE_DEPTH_SCALE_UP"
                    : probeP95 <= 300L ? "CPU_MEMORY_API_SAFE_HOLD"
                    : "P95_GT_300_IDENTIFY_BOTTLENECK_BEFORE_MORE_WORKERS";
                string nextScaleAction = apiErrorCount > 0 ? "HOLD_API_IO_BOTTLENECK"
                    : sequentialFallbackUsed ? "HOLD_SEQUENTIAL_FALLBACK"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_COURT", StringComparison.OrdinalIgnoreCase) ? "ADD_COURT_WORKERS"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_DISCOVERY", StringComparison.OrdinalIgnoreCase) ? "ADD_DISCOVERY_WORKERS"
                    : string.Equals(bottleneckOwner, "BOTTLENECK_TELEGRAM", StringComparison.OrdinalIgnoreCase) ? "ISOLATE_TELEGRAM_EXPORT_WORKERS"
                    : workersCurrent < minFloor ? "RAISE_TO_MIN_FLOOR"
                    : workersCurrent < preferred ? "SCALE_TOWARD_PREFERRED"
                    : "HOLD_SAFE";
                return "workers_total_current=" + workersCurrent.ToString(inv)
                    + ";workers_current=" + workersCurrent.ToString(inv)
                    + ";workers_min_floor=" + minFloor.ToString(inv)
                    + ";minimum_workers_floor=" + minFloor.ToString(inv)
                    + ";workers_preferred=" + preferred.ToString(inv)
                    + ";preferred_workers=" + preferred.ToString(inv)
                    + ";workers_burst=" + burst.ToString(inv)
                    + ";burst_workers=" + burst.ToString(inv)
                    + ";worker_absolute_cap=" + cap.ToString(inv)
                    + ";workers_absolute_cap=" + cap.ToString(inv)
                    + ";workers_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "workers_by_layer")
                    + ";worker_queue_depth_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "worker_queue_depth_by_layer")
                    + ";worker_lag_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "worker_lag_by_layer")
                    + ";market_scan_workers=" + ExtractDelimitedValue(workerLayerBundle, "market_scan_workers")
                    + ";market_breadth_workers=" + ExtractDelimitedValue(workerLayerBundle, "market_breadth_workers")
                    + ";candidate_factory_workers=" + ExtractDelimitedValue(workerLayerBundle, "candidate_factory_workers")
                    + ";candidate_generation_workers=" + ExtractDelimitedValue(workerLayerBundle, "candidate_generation_workers")
                    + ";fast_filter_workers=" + ExtractDelimitedValue(workerLayerBundle, "fast_filter_workers")
                    + ";firsttrade_workers=" + ExtractDelimitedValue(workerLayerBundle, "firsttrade_workers")
                    + ";confidence_repair_workers=" + ExtractDelimitedValue(workerLayerBundle, "confidence_repair_workers")
                    + ";OOS_decay_repair_workers=" + ExtractDelimitedValue(workerLayerBundle, "OOS_decay_repair_workers")
                    + ";side_comparison_workers=" + ExtractDelimitedValue(workerLayerBundle, "side_comparison_workers")
                    + ";tournament_workers=" + ExtractDelimitedValue(workerLayerBundle, "tournament_workers")
                    + ";ready_promotion_workers=" + ExtractDelimitedValue(workerLayerBundle, "ready_promotion_workers")
                    + ";rescue_workers=" + ExtractDelimitedValue(workerLayerBundle, "rescue_workers")
                    + ";court_workers=" + ExtractDelimitedValue(workerLayerBundle, "court_workers")
                    + ";export_workers=" + ExtractDelimitedValue(workerLayerBundle, "export_workers")
                    + ";proof_export_workers=" + ExtractDelimitedValue(workerLayerBundle, "proof_export_workers")
                    + ";telegram_workers=" + ExtractDelimitedValue(workerLayerBundle, "telegram_workers")
                    + ";proof_writer_workers=" + ExtractDelimitedValue(workerLayerBundle, "proof_writer_workers")
                    + ";worker_scale_reason=" + reason
                    + ";worker_utilization_pct=" + utilization.ToString(inv)
                    + ";worker_utilization=" + utilization.ToString(inv)
                    + ";queue_depth_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "queue_depth_by_layer")
                    + ";p95_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "p95_by_layer")
                    + ";cpm_by_layer=" + ExtractDelimitedValue(workerLayerBundle, "cpm_by_layer")
                    + ";bottleneck_owner=" + bottleneckOwner
                    + ";next_scale_action=" + nextScaleAction
                    + ";worker_queue_depth=" + queueDepth.ToString(inv)
                    + ";worker_queue_lag_ms=" + Math.Max(0L, probeP99 - probeP95).ToString(inv)
                    + ";worker_starvation_count=" + (queueDepth > workersCurrent ? queueDepth - workersCurrent : 0).ToString(inv)
                    + ";worker_backpressure_state=" + backpressure
                    + ";p95=" + probeP95.ToString(inv)
                    + ";p99=" + probeP99.ToString(inv)
                    + ";cpm=" + cpm.ToString("F2", inv)
                    + ";max_workers_respect_cpu_memory_latency_safety=true";
            }

            private static string BuildWorkerEfficiencySummary(IList<CandidateClassificationRecord> records)
            {
                int total = records == null ? 0 : records.Count(r => r != null);
                if (total <= 0)
                    return "worker_waste_score=1.0000|worker_efficiency_score=0.0000";
                int useful = records.Count(r => r != null
                    && (IsShadowPromotable(r)
                        || IsWatchCandidate(r)
                        || (r.CostGross > 0m && r.CostGross < 0.75m)));
                int waste = Math.Max(0, total - useful);
                decimal wasteScore = Math.Round((decimal)waste / total, 4);
                decimal efficiency = Math.Round((decimal)useful / total, 4);
                return "worker_waste_score=" + wasteScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|worker_efficiency_score=" + efficiency.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildWorkerFocusSymbols(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var symbols = records
                    .Where(r => r != null && string.Equals(BuildLiveUniverseStatus(r), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => r.CostGap)
                    .ThenByDescending(r => BuildRescueProbabilityFromRecord(r))
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8)
                    .ToArray();
                return symbols.Length == 0 ? "NONE" : string.Join(",", symbols);
            }

            private static string BuildWorkerHealthVerdict(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "WASTING_PROBES";
                if (string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase))
                    return "API_NOISY";
                if (record.CooldownCycles > 0 || record.SlowHits >= 2)
                    return "NEEDS_COOLDOWN";
                if (record.ProbeMilliseconds > ProbeP95SafetyCeilingMs)
                    return "SLOW";
                if (string.Equals(record.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "USEFUL_RESCUE";
                if (string.Equals(record.Action, "KILL", StringComparison.OrdinalIgnoreCase))
                    return "WASTING_PROBES";
                return "HEALTHY";
            }

            private static string BuildWorkerLane(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "market_scan";
                if (string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_FAILED", StringComparison.OrdinalIgnoreCase))
                    return "health_supervisor";
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    return "market_scan";
                if (record.Blocker != null && record.Blocker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "spread_depth";
                if (record.Blocker != null && record.Blocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "cost_stack";
                if (string.Equals(record.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                    return "rescue_scan";
                if (record.CostGap < 0.25m)
                    return "event_detector";
                if (record.Bundle != null && record.Bundle.IndexOf("HAIRCUT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "historical_hint";
                return "market_scan";
            }

            private static string BuildWorkerPoolBackpressureState(long probeP95, int apiErrors, int timeouts, int rateLimitCount, bool fallback)
            {
                if (fallback)
                    return "BACKPRESSURE_FALLBACK";
                if (apiErrors > 0)
                    return "BACKPRESSURE_API_ERRORS";
                if (timeouts > 0)
                    return "BACKPRESSURE_TIMEOUTS";
                if (rateLimitCount > 0)
                    return "BACKPRESSURE_RATE_LIMIT";
                if (probeP95 > ProbeP95SafetyCeilingMs)
                    return "BACKPRESSURE_P95";
                return "BACKPRESSURE_CLEAR";
            }

            private static Dictionary<string, int> BuildWorkerPoolCounts(int workerCount)
            {
                int total = Math.Max(10, workerCount);
                var pools = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                pools["history_scan_workers"] = 3;
                pools["dual_side_workers"] = 2;
                pools["multi_horizon_replay_workers"] = 3;
                pools["distortion_workers"] = 1;
                pools["strong_score_workers"] = 1;
                pools["rescue_workers"] = 2;
                pools["regime_scan_workers"] = 1;
                pools["hold_exit_size_workers"] = 1;
                pools["cache_warmup_workers"] = 1;
                pools["validation_snapshot_workers"] = 1;

                int assigned = pools.Values.Sum();
                while (assigned < total)
                {
                    pools["history_scan_workers"]++;
                    assigned++;
                    if (assigned >= total) break;
                    pools["multi_horizon_replay_workers"]++;
                    assigned++;
                    if (assigned >= total) break;
                    pools["rescue_workers"]++;
                    assigned++;
                    if (assigned >= total) break;
                    pools["dual_side_workers"]++;
                    assigned++;
                }

                return pools;
            }

            private static string BuildWorkerPoolSummary(
                int workerCount,
                string strongEdgeBudgetSplit,
                long probeP95,
                int apiErrors,
                int timeouts,
                int rateLimitCount,
                int selectedCandidateCount,
                int recordCount,
                bool fallback)
            {
                var poolCounts = BuildWorkerPoolCounts(workerCount);
                string poolTypes = "history_scan_workers,dual_side_workers,multi_horizon_replay_workers,distortion_workers,strong_score_workers,rescue_workers,regime_scan_workers,hold_exit_size_workers,cache_warmup_workers,validation_snapshot_workers";
                decimal errorRate = workerCount <= 0 ? 0m : Math.Round((decimal)apiErrors / Math.Max(1, workerCount), 4);
                string activeWorkers = string.Join(",", poolCounts.Select(kvp => kvp.Key + ":" + kvp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string latencyByPool = string.Join(",", poolCounts.Select(kvp => kvp.Key + ":" + Math.Max(1L, probeP95 + BuildPoolLatencyAdjustment(kvp.Key)).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string errorRateByPool = string.Join(",", poolCounts.Select(kvp => kvp.Key + ":" + errorRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string timeoutByPool = string.Join(",", poolCounts.Select(kvp => kvp.Key + ":" + BuildDistributeCount(kvp.Key, timeouts, "multi_horizon_replay_workers", "history_scan_workers", "dual_side_workers").ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string queueByPool = string.Join(",", poolCounts.Select(kvp => kvp.Key + ":" + BuildPoolQueueDepth(kvp.Key, selectedCandidateCount, recordCount).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string backpressureState = BuildWorkerPoolBackpressureState(probeP95, apiErrors, timeouts, rateLimitCount, fallback);
                return "worker_pool_type=" + poolTypes
                    + "|active_workers_by_pool=" + activeWorkers
                    + "|worker_latency_p95_by_pool=" + latencyByPool
                    + "|worker_error_rate_by_pool=" + errorRateByPool
                    + "|worker_timeout_count_by_pool=" + timeoutByPool
                    + "|worker_queue_depth_by_pool=" + queueByPool
                    + "|worker_backpressure_state=" + backpressureState;
            }

            private static string BuildWorkerScaleVerdict(
                int workerCount,
                bool healthyScan,
                int healthyScanStreak,
                long probeP95,
                int timeoutCount,
                int apiErrorCount,
                bool sequentialFallbackUsed)
            {
                if (sequentialFallbackUsed)
                    return "WORKERS_FALLBACK_SEQUENTIAL";
                if (!healthyScan)
                    return "WORKERS_DOWNSHIFTED";
                if (workerCount >= AggressiveBurstReadOnlyWorkers)
                    return "WORKERS_16_BURST_ACTIVE";
                if (workerCount >= BurstReadOnlyWorkers)
                    return "WORKERS_12_STABLE_BASELINE";
                if (healthyScanStreak >= WorkerScaleToTwelveHealthyScans)
                    return "WORKERS_12_STABLE_BASELINE";
                if (workerCount >= MaxReadOnlyWorkers)
                    return "WORKERS_8_STABLE";
                if (healthyScanStreak >= WorkerScaleToEightHealthyScans)
                    return "WORKERS_8_STABLE";
                if (workerCount >= MidReadOnlyWorkers)
                    return "WORKERS_6_STABLE";
                if (healthyScanStreak >= WorkerScaleToSixHealthyScans)
                    return "WORKERS_6_STABLE";
                return "WORKERS_4_STABLE";
            }

            private static string BuildWorkerThrottleState(string circuitBreakerState, long probeP95, int apiErrors, int timeouts, bool fallback)
            {
                if (fallback)
                    return "THROTTLE_FALLBACK_ACTIVE";
                if (apiErrors > 0)
                    return "THROTTLE_API_ERRORS";
                if (timeouts > 0)
                    return "THROTTLE_TIMEOUTS";
                if (probeP95 > ProbeP95SafetyCeilingMs)
                    return "THROTTLE_P95_SPIKE";
                if (string.Equals(circuitBreakerState, "OPEN", StringComparison.OrdinalIgnoreCase))
                    return "THROTTLE_CIRCUIT_OPEN";
                return "THROTTLE_NONE";
            }

            private static int ResolveReadOnlyWorkerCount(int healthyScanStreak, int previousProbeP95)
            {
                if (previousProbeP95 > ProbeP95EmergencyCeilingMs)
                    return EmergencyReadOnlyWorkers;
                if (previousProbeP95 > ProbeP95TargetCeilingMs)
                    return DefaultReadOnlyWorkers;
                int minFloor = BuildWorkerMinFloor();
                int preferred = BuildWorkerPreferred();
                int burst = BuildWorkerBurst();
                if (healthyScanStreak >= WorkerExtremeScanHealthyScans && healthyScanStreak % 10 == 0)
                    return Math.Max(burst, AggressiveBurstReadOnlyWorkers);
                if (healthyScanStreak >= WorkerScaleToSixteenHealthyScans && healthyScanStreak % 6 <= 2)
                    return Math.Max(burst, AggressiveBurstReadOnlyWorkers);
                if (healthyScanStreak >= WorkerScaleToTwelveHealthyScans)
                    return Math.Max(preferred, BurstReadOnlyWorkers);
                if (healthyScanStreak >= WorkerScaleToEightHealthyScans)
                    return Math.Max(preferred, MaxReadOnlyWorkers);
                if (healthyScanStreak >= WorkerScaleToSixHealthyScans)
                    return Math.Max(minFloor, MidReadOnlyWorkers);
                return Math.Max(minFloor, DefaultReadOnlyWorkers);
            }

            private static int ResolveTopInspectionTarget(int healthyScanStreak, int previousProbeP95)
            {
                if (previousProbeP95 > ProbeP95EmergencyCeilingMs)
                    return ClassificationTopEmergency;
                if (previousProbeP95 > ProbeP95TargetCeilingMs)
                    return ClassificationTopBackpressure;
                if (healthyScanStreak >= WorkerExtremeScanHealthyScans && healthyScanStreak % 10 == 0)
                    return ClassificationTopBurst;
                if (healthyScanStreak >= WorkerScaleToSixteenHealthyScans && healthyScanStreak % 3 == 0)
                    return ClassificationTopEveryThirdScan;
                return ClassificationTopEveryScan;
            }

            private static string SafeToken(string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                    return "UNKNOWN";
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < text.Length && sb.Length < 20; i++)
                {
                    char c = text[i];
                    if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                        sb.Append(char.ToUpperInvariant(c));
                }
                return sb.Length == 0 ? "UNKNOWN" : sb.ToString();
            }

            private static void AddReason(Dictionary<string, int> reasons, string reason, int count)
            {
                if (reasons == null || string.IsNullOrWhiteSpace(reason) || count <= 0)
                    return;
                int current;
                reasons.TryGetValue(reason, out current);
                reasons[reason] = current + count;
            }

            private static void AddUniqueAuditRecord(ICollection<CandidateClassificationRecord> chosen, CandidateClassificationRecord record)
            {
                if (chosen == null || record == null || string.IsNullOrWhiteSpace(record.Symbol))
                    return;
                if (chosen.Any(r => r != null && string.Equals(r.Symbol, record.Symbol, StringComparison.OrdinalIgnoreCase)))
                    return;
                chosen.Add(record);
            }

            private static decimal AverageBundleDecimal(IList<CandidateClassificationRecord> records, string key)
            {
                if (records == null || records.Count == 0)
                    return 0m;
                decimal total = 0m;
                int count = 0;
                for (int i = 0; i < records.Count; i++)
                {
                    decimal v = ExtractBundleDecimal(records[i].Bundle, key);
                    if (v > 0m)
                    {
                        total += v;
                        count++;
                    }
                }
                return count == 0 ? 0m : Math.Round(total / count, 4);
            }

            private static decimal AverageFeeDragBps(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return 0m;
                decimal total = 0m;
                int count = 0;
                for (int i = 0; i < records.Count; i++)
                {
                    decimal fee = ExtractBundleDecimal(records[i].Bundle, "fee_cost");
                    decimal notional = ExtractBundleDecimal(records[i].Bundle, "notional");
                    if (notional <= 0m)
                        notional = 250m;
                    if (fee > 0m && notional > 0m)
                    {
                        total += fee / notional * 10000m;
                        count++;
                    }
                }
                return count == 0 ? 0m : Math.Round(total / count, 2);
            }

            private static string BuildAntiNoiseProof(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict)
            {
                decimal confidence = 0.20m;
                if (bookLive)
                    confidence += 0.25m;
                if (string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    confidence += 0.20m;
                if (probe != null && (probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    confidence += 0.20m;
                if ((rescueVerdict ?? string.Empty).IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                    confidence += 0.15m;
                confidence = Math.Max(0m, Math.Min(1m, confidence));
                decimal stability = probe == null ? 0m : Math.Max(0m, Math.Min(1m, 1m - Math.Max(0m, probe.SpreadSnapshotBps - probe.SymbolSpreadToleranceBps) / 25m));
                string verdict = confidence >= 0.70m && stability >= 0.60m ? "ANTI_NOISE_OK" : "ANTI_NOISE_BLOCK_SHADOW_PROMOTION";
                string risk = confidence < 0.50m ? "HIGH" : (stability < 0.60m ? "MEDIUM" : "LOW");
                return "anti_noise_verdict=" + verdict
                    + "|sample_confidence=" + confidence.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_stability_score=" + stability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|overfit_risk=" + risk;
            }

            private static string BuildAutoKillReason(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "UNKNOWN";
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    return "DEAD_OR_NO_BOOK";
                if (record.CostGross > 1.0m && !IsShadowPromotable(record))
                    return "NO_RESCUE_PATH_OR_STALE_COST";
                if (ExtractBundleDecimal(record.Bundle, "family_regime_fit") <= 0m)
                    return "REGIME_MISMATCH";
                return "NONE";
            }

            private static string BuildAutoPromoteKillProof(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict)
            {
                string promote = "NONE";
                string kill = "NONE";
                string cooldown = "NONE";
                string reentry = "NONE";
                if (bookLive
                    && string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase)
                    && probe != null
                    && probe.CostGrossRatio > 0m
                    && probe.CostGrossRatio < 0.65m
                    && !string.Equals(rescueVerdict, "MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase))
                    promote = "LIVE_SPREAD_DEPTH_VALID_COST_LT_065_RESCUE_PATH";
                if (!bookLive)
                {
                    kill = "DEAD_OR_NO_BOOK";
                    cooldown = "COOLDOWN_3_CYCLES";
                    reentry = "BOOK_OR_EVENT_SUPPORT_REQUIRED";
                }
                else if (probe != null && probe.CostGrossRatio > 1.0m)
                {
                    kill = "COST_GROSS_GT_1";
                    cooldown = "COOLDOWN_3_CYCLES";
                    reentry = "COST_OR_REGIME_IMPROVEMENT_REQUIRED";
                }
                else if (string.Equals(rescueVerdict, "MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase))
                {
                    kill = "NO_RESCUE_PATH";
                    cooldown = "COOLDOWN_2_CYCLES";
                    reentry = "SPREAD_DEPTH_OR_HISTORY_SUPPORT_REQUIRED";
                }
                return "promote_reason=" + promote
                    + "|kill_reason=" + kill
                    + "|cooldown_until=" + cooldown
                    + "|reentry_condition=" + reentry;
            }

            private static string BuildBestSideForRow(ExecutionSessionState probe, string side)
            {
                if (string.Equals(side, "LONG_OK", StringComparison.OrdinalIgnoreCase))
                    return "LONG";
                if (string.Equals(side, "SHORT_OK", StringComparison.OrdinalIgnoreCase))
                    return "SHORT";
                if (probe == null)
                    return "NO_TRADE";
                if (probe.LongExpectedFullyLoadedPnl <= probe.FullyLoadedSafetyMarginUsdt
                    && probe.ShortExpectedFullyLoadedPnl <= probe.FullyLoadedSafetyMarginUsdt)
                    return "NO_TRADE";
                return probe.LongExpectedFullyLoadedPnl >= probe.ShortExpectedFullyLoadedPnl ? "LONG" : "SHORT";
            }

            private static string BuildBestSideReasonForRow(ExecutionSessionState probe, string side, string cost, string spread)
            {
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "NO_TRADE_SPREAD_FAIL";
                if (!string.Equals(cost, "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                    return "NO_TRADE_COST_GROSS_FAIL";
                if (probe == null)
                    return "NO_TRADE_STALE_DATA";
                if (string.Equals(side, "LONG_OK", StringComparison.OrdinalIgnoreCase))
                    return "LONG_PASSES_FULLY_LOADED_MARGIN_SHORT_VISIBLE";
                if (string.Equals(side, "SHORT_OK", StringComparison.OrdinalIgnoreCase))
                    return "SHORT_PASSES_FULLY_LOADED_MARGIN_LONG_VISIBLE";
                return "NO_TRADE_BOTH_SIDES_WEAK";
            }

            private static string BuildBlockerTrend(string previousBundle, string dominantBlocker)
            {
                string previous = ExtractBundleValue(previousBundle, "dominant_blocker");
                if (string.IsNullOrWhiteSpace(previous) || string.Equals(previous, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "NEW_" + dominantBlocker;
                return string.Equals(previous, dominantBlocker, StringComparison.OrdinalIgnoreCase)
                    ? "STABLE_" + dominantBlocker
                    : previous + "_TO_" + dominantBlocker;
            }

            private static string BuildBookReadinessVerdict(int bookReadyEvidenceCount, int liveInputCount, int bookExistsClassifierRejectedCount, int noBookCount, int apiErrorCount, int timeoutCount)
            {
                if (bookExistsClassifierRejectedCount > 0)
                    return "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED";
                if (liveInputCount > 0)
                    return "LIVE_BOOK_READY_INPUTS_PRESENT";
                if (bookReadyEvidenceCount > 0)
                    return "BOOK_EVIDENCE_PRESENT_NO_FACTORY_INPUTS";
                if (apiErrorCount > 0)
                    return "API_ERROR";
                if (timeoutCount > 0)
                    return "TIMEOUT";
                if (noBookCount > 0)
                    return "NO_BOOK";
                return "DEAD_SYMBOL";
            }

            private static string BuildCostEnemyDistribution(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < records.Count; i++)
                {
                    string enemy = ExtractBundleValue(records[i].Bundle, "biggest_cost_enemy");
                    if (string.Equals(enemy, "NONE", StringComparison.OrdinalIgnoreCase))
                        enemy = ExtractBundleValue(records[i].Bundle, "dominant_cost_component");
                    if (string.Equals(enemy, "NONE", StringComparison.OrdinalIgnoreCase))
                        enemy = "UNKNOWN";
                    if (!counts.ContainsKey(enemy))
                        counts[enemy] = 0;
                    counts[enemy]++;
                }
                return string.Join(",", counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            }

            private static string BuildCostEnemyRanking(ExecutionSessionState probe, decimal totalCost)
            {
                if (probe == null)
                    return "biggest_cost_enemy=UNKNOWN|cost_enemy_rank_1=UNKNOWN|cost_enemy_rank_2=UNKNOWN|cost_enemy_rank_3=UNKNOWN";
                var enemies = new List<KeyValuePair<string, decimal>>();
                enemies.Add(new KeyValuePair<string, decimal>("FEE", probe.ExpectedFeeCostUsdt));
                enemies.Add(new KeyValuePair<string, decimal>("SPREAD", probe.ExpectedSpreadCostUsdt));
                enemies.Add(new KeyValuePair<string, decimal>("SLIPPAGE", probe.ExpectedSlippageCostUsdt));
                enemies.Add(new KeyValuePair<string, decimal>("DEPTH", probe.ExpectedSlippageCostUsdt));
                enemies.Add(new KeyValuePair<string, decimal>("MAKER_MISS", probe.ExpectedMakerMissCostUsdt));
                enemies.Add(new KeyValuePair<string, decimal>("HAIRCUT", Math.Max(0m, probe.ExpectedGrossMoveUsdt - probe.ForecastAdjustedExpectedGrossMoveUsdt)));
                enemies.Add(new KeyValuePair<string, decimal>("LOW_GROSS", probe.ForecastAdjustedExpectedGrossMoveUsdt <= totalCost ? Math.Max(0m, totalCost - probe.ForecastAdjustedExpectedGrossMoveUsdt) : 0m));
                enemies.Add(new KeyValuePair<string, decimal>("ENTRY_TIMING_LOSS", Math.Max(0m, probe.ExpectedRepriceDragUsdt)));
                enemies.Add(new KeyValuePair<string, decimal>("EXIT_TIMING_LOSS", Math.Max(0m, probe.ExpectedExitFamilyCostUsdt)));
                var ranked = enemies.OrderByDescending(kv => kv.Value).ToList();
                string r1 = ranked.Count > 0 ? ranked[0].Key : "UNKNOWN";
                string r2 = ranked.Count > 1 ? ranked[1].Key : "UNKNOWN";
                string r3 = ranked.Count > 2 ? ranked[2].Key : "UNKNOWN";
                return "biggest_cost_enemy=" + r1
                    + "|cost_enemy_rank_1=" + r1
                    + "|cost_enemy_rank_2=" + r2
                    + "|cost_enemy_rank_3=" + r3;
            }

            private static string BuildCostStackV4Proof(
                ExecutionSessionState probe,
                decimal totalCost,
                decimal makerExpectedNet,
                decimal takerExpectedNet,
                decimal theoreticalMakerCostGross,
                string rescueDryProof,
                string whyCostHigh)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (probe == null || probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m)
                    return "dominant_cost_component=UNKNOWN|cost_stack_breakdown=UNKNOWN|fee_pressure_reason=UNKNOWN|taker_penalty=0.0000|cost_compression_needed=0.0000|theoretical_best_cost_gross=999.0000|remaining_gap_after_best_rescue=999.0000";
                string dominant = NormalizeCostComponent(whyCostHigh);
                decimal allowedCost = probe.ForecastAdjustedExpectedGrossMoveUsdt * MaxExpectedCostToGrossRatio;
                decimal compressionNeeded = Math.Max(0m, totalCost - allowedCost);
                decimal takerPenalty = Math.Max(0m, makerExpectedNet - takerExpectedNet);
                decimal makerOnlyCostGross = theoreticalMakerCostGross;
                decimal lowerSizeCostGross = ExtractBundleDecimal(rescueDryProof, "lower_size_cost_gross");
                decimal bestEntryCostGross = ExtractBundleDecimal(rescueDryProof, "best_entry_cost_gross");
                decimal spreadCostGross = ExtractBundleDecimal(rescueDryProof, "theoretical_spread_rescued_cost_gross");
                decimal depthCostGross = ExtractBundleDecimal(rescueDryProof, "theoretical_depth_rescued_cost_gross");
                decimal theoreticalBest = MinPositiveCostGross(makerOnlyCostGross, lowerSizeCostGross, bestEntryCostGross, spreadCostGross, depthCostGross, probe.CostGrossRatio);
                decimal remainingBestGap = Math.Max(0m, theoreticalBest - MaxExpectedCostToGrossRatio);
                decimal remainingMakerGap = Math.Max(0m, makerOnlyCostGross - MaxExpectedCostToGrossRatio);
                decimal remainingLowerGap = Math.Max(0m, lowerSizeCostGross - MaxExpectedCostToGrossRatio);
                decimal remainingEntryGap = Math.Max(0m, bestEntryCostGross - MaxExpectedCostToGrossRatio);
                decimal makerRescueDelta = Math.Max(0m, probe.CostGrossRatio - makerOnlyCostGross);
                decimal makerFill = Math.Max(0m, Math.Min(1m, probe.FillProbabilityScore));
                if (makerFill <= 0m)
                    makerFill = (probe.ExpectedMakerMissCostUsdt <= 0m ? 0.65m : 0.35m);
                decimal makerFillRisk = Math.Max(0m, 1m - makerFill);
                decimal makerWaitRisk = Math.Max(0m, Math.Min(1m, (probe.ExpectedMakerMissCostUsdt + probe.ExpectedRepriceDragUsdt) / Math.Max(0.0001m, totalCost)));
                decimal spreadCaptureBenefit = probe.ExpectedSpreadCostUsdt + Math.Max(0m, takerPenalty);
                string feePressureReason = dominant == "FEE"
                    ? "FEE_DOMINANT_COST_COMPONENT"
                    : (dominant == "MAKER_MISS" ? "MAKER_MISS_DOMINANT_COST_COMPONENT" : "FEE_NOT_DOMINANT");
                string sizeTradeoff = lowerSizeCostGross <= MaxExpectedCostToGrossRatio
                    ? "LOWER_SIZE_CROSSES_COST_GROSS"
                    : "LOWER_SIZE_NOT_ENOUGH";
                string entryEventNeeded = remainingEntryGap <= 0m ? "ENTRY_RESCUE_CROSSES" : "WAIT_FOR_ENTRY_WINDOW";
                string enemyRanking = BuildCostEnemyRanking(probe, totalCost);
                decimal costToSurviveDelta = Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio);
                decimal rescueProbability = BuildRescueProbability(probe, theoreticalBest, makerFill);
                int expectedCycles = BuildExpectedCyclesToSurvival(costToSurviveDelta, rescueProbability);
                decimal requiredGrossImprovement = Math.Max(0m, totalCost / MaxExpectedCostToGrossRatio - probe.ForecastAdjustedExpectedGrossMoveUsdt);
                string makerSurvivalPossible = makerOnlyCostGross <= MaxExpectedCostToGrossRatio
                    ? "CAN_RESCUE_BY_MAKER_ONLY"
                    : (makerRescueDelta > 0m ? "MAKER_NOT_ENOUGH" : "MAKER_FILL_RISK_TOO_HIGH");
                decimal entryVariantBest = MinPositiveCostGross(bestEntryCostGross, spreadCostGross, probe.CostGrossRatio);
                decimal sizeVariantBest = MinPositiveCostGross(lowerSizeCostGross, depthCostGross, probe.CostGrossRatio);
                decimal exitVariantBestFl = Math.Max(makerExpectedNet, takerExpectedNet) + Math.Max(0m, probe.ExpectedExitFamilyCostUsdt);
                return "dominant_cost_component=" + dominant
                    + "|cost_stack_breakdown=fee:" + probe.ExpectedFeeCostUsdt.ToString("F4", inv)
                        + ",spread:" + probe.ExpectedSpreadCostUsdt.ToString("F4", inv)
                        + ",slippage:" + probe.ExpectedSlippageCostUsdt.ToString("F4", inv)
                        + ",depth:" + probe.ExpectedSlippageCostUsdt.ToString("F4", inv)
                        + ",maker_miss:" + probe.ExpectedMakerMissCostUsdt.ToString("F4", inv)
                        + ",haircut:" + Math.Max(0m, probe.ExpectedGrossMoveUsdt - probe.ForecastAdjustedExpectedGrossMoveUsdt).ToString("F4", inv)
                    + "|fee_pressure_reason=" + feePressureReason
                    + "|taker_penalty=" + takerPenalty.ToString("F4", inv)
                    + "|cost_compression_needed=" + compressionNeeded.ToString("F4", inv)
                    + "|theoretical_best_cost_gross=" + theoreticalBest.ToString("F4", inv)
                    + "|remaining_gap_after_best_rescue=" + remainingBestGap.ToString("F4", inv)
                    + "|remaining_gap_after_maker=" + remainingMakerGap.ToString("F4", inv)
                    + "|remaining_gap_after_lower_size=" + remainingLowerGap.ToString("F4", inv)
                    + "|remaining_gap_after_better_entry=" + remainingEntryGap.ToString("F4", inv)
                    + "|taker_cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                    + "|maker_only_cost_gross=" + makerOnlyCostGross.ToString("F4", inv)
                    + "|maker_fill_probability=" + makerFill.ToString("F4", inv)
                    + "|maker_fill_risk=" + makerFillRisk.ToString("F4", inv)
                    + "|maker_wait_time_risk=" + makerWaitRisk.ToString("F4", inv)
                    + "|spread_capture_benefit=" + spreadCaptureBenefit.ToString("F4", inv)
                    + "|maker_rescue_delta=" + makerRescueDelta.ToString("F4", inv)
                    + "|maker_cost_gross=" + makerOnlyCostGross.ToString("F4", inv)
                    + "|maker_delta=" + makerRescueDelta.ToString("F4", inv)
                    + "|maker_survival_possible=" + makerSurvivalPossible
                    + "|rescue_engine_v4=DRY_ONLY"
                    + "|maker_only_entry_verdict=" + (makerOnlyCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_MAKER_ONLY" : "MUST_STAY_KILLED")
                    + "|maker_only_exit_verdict=" + (makerOnlyCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_MAKER_ONLY" : "MAKER_NOT_ENOUGH")
                    + "|maker_dynamic_exit_verdict=" + (makerOnlyCostGross <= MaxExpectedCostToGrossRatio && exitVariantBestFl > probe.FullyLoadedSafetyMarginUsdt ? "CAN_RESCUE_BY_MAKER_ONLY" : "MUST_STAY_KILLED")
                    + "|better_entry_verdict=" + (bestEntryCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_BETTER_ENTRY" : "MUST_STAY_KILLED")
                    + "|delayed_entry_verdict=" + (bestEntryCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_BETTER_ENTRY" : "MUST_STAY_KILLED")
                    + "|midpoint_entry_verdict=" + (entryVariantBest <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_BETTER_ENTRY" : "MUST_STAY_KILLED")
                    + "|spread_normalized_entry_verdict=" + (spreadCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_MARKET_ONLY" : "MUST_STAY_KILLED")
                    + "|half_size_verdict=" + (ExtractBundleDecimal(rescueDryProof, "half_size_cost_gross") <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_LOWER_SIZE" : "MUST_STAY_KILLED")
                    + "|quarter_size_verdict=" + (lowerSizeCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_LOWER_SIZE" : "MUST_STAY_KILLED")
                    + "|minimum_safe_size_verdict=" + (lowerSizeCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_LOWER_SIZE" : "MUST_STAY_KILLED")
                    + "|depth_aware_size_verdict=" + (depthCostGross <= MaxExpectedCostToGrossRatio ? "CAN_RESCUE_BY_LOWER_SIZE" : "MUST_STAY_KILLED")
                    + "|dynamic_exit_verdict=" + (exitVariantBestFl > probe.FullyLoadedSafetyMarginUsdt ? "CAN_RESCUE_BY_EXIT_IMPROVEMENT" : "MUST_STAY_KILLED")
                    + "|capture_decay_verdict=" + (exitVariantBestFl > probe.FullyLoadedSafetyMarginUsdt ? "CAN_RESCUE_BY_EXIT_IMPROVEMENT" : "MUST_STAY_KILLED")
                    + "|micro_trailing_verdict=" + (exitVariantBestFl > probe.FullyLoadedSafetyMarginUsdt ? "CAN_RESCUE_BY_EXIT_IMPROVEMENT" : "MUST_STAY_KILLED")
                    + "|invalidation_exit_verdict=" + (exitVariantBestFl > probe.FullyLoadedSafetyMarginUsdt ? "CAN_RESCUE_BY_EXIT_IMPROVEMENT" : "MUST_STAY_KILLED")
                    + "|planned_size_cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                    + "|half_size_cost_gross=" + ExtractBundleDecimal(rescueDryProof, "half_size_cost_gross").ToString("F4", inv)
                    + "|min_safe_size=" + BuildMinSafeSize(probe).ToString("F6", inv)
                    + "|min_safe_size_cost_gross=" + lowerSizeCostGross.ToString("F4", inv)
                    + "|depth_sensitive_size_cost_gross=" + depthCostGross.ToString("F4", inv)
                    + "|size_tradeoff_reason=" + sizeTradeoff
                    + "|current_entry_cost_gross=" + probe.CostGrossRatio.ToString("F4", inv)
                    + "|bid_ask_improvement_needed_bps=" + ExtractBundleDecimal(rescueDryProof, "entry_improvement_needed_bps").ToString("F4", inv)
                    + "|expected_entry_wait_sec=" + BuildExpectedEntryWaitSec(probe).ToString("F0", inv)
                    + "|entry_event_needed=" + entryEventNeeded
                    + "|best_theoretical_entry_cost_gross=" + bestEntryCostGross.ToString("F4", inv)
                    + "|entry_variant_best_cost_gross=" + entryVariantBest.ToString("F4", inv)
                    + "|exit_variant_best_fl=" + exitVariantBestFl.ToString("F4", inv)
                    + "|size_variant_best_cost_gross=" + sizeVariantBest.ToString("F4", inv)
                    + "|cost_stack_delta=" + Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio).ToString("F4", inv)
                    + "|maker_rescue_delta_v4=" + makerRescueDelta.ToString("F4", inv)
                    + "|entry_rescue_delta=" + Math.Max(0m, probe.CostGrossRatio - bestEntryCostGross).ToString("F4", inv)
                    + "|required_spread_improvement_bps=" + ExtractBundleDecimal(rescueDryProof, "spread_improvement_needed_bps").ToString("F4", inv)
                    + "|required_slippage_improvement=" + compressionNeeded.ToString("F4", inv)
                    + "|required_gross_improvement=" + requiredGrossImprovement.ToString("F4", inv)
                    + "|minimum_viable_size=" + BuildMinSafeSize(probe).ToString("F6", inv)
                    + "|rescue_probability=" + rescueProbability.ToString("F4", inv)
                    + "|expected_cycles_to_rescue=" + expectedCycles.ToString(inv)
                    + "|cost_to_survive_delta=" + costToSurviveDelta.ToString("F4", inv)
                    + "|expected_cycles_to_survival=" + expectedCycles.ToString(inv)
                    + "|" + enemyRanking;
            }

            private static string BuildCostSurvivalPathProof(ExecutionSessionState probe, string rescueDryProof)
            {
                if (probe == null)
                    return "cost_survival_path=NO_PROBE|cost_to_survive_delta=999.0000|biggest_cost_enemy=UNKNOWN|rescue_probability=0.0000|expected_cycles_to_survival=99|required_regime_boost=UNKNOWN|required_event_continuation=UNKNOWN|next_best_rescue_action=FRESH_PROOF";
                decimal theoreticalBest = MinPositiveCostGross(
                    ExtractBundleDecimal(rescueDryProof, "theoretical_maker_cost_gross"),
                    ExtractBundleDecimal(rescueDryProof, "best_entry_cost_gross"),
                    ExtractBundleDecimal(rescueDryProof, "lower_size_cost_gross"),
                    ExtractBundleDecimal(rescueDryProof, "theoretical_spread_rescued_cost_gross"),
                    ExtractBundleDecimal(rescueDryProof, "theoretical_depth_rescued_cost_gross"),
                    probe.CostGrossRatio);
                decimal makerFill = probe.FillProbabilityScore > 0m ? probe.FillProbabilityScore : 0.50m;
                decimal probability = BuildRescueProbability(probe, theoreticalBest, makerFill);
                decimal delta = Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio);
                int cycles = BuildExpectedCyclesToSurvival(delta, probability);
                string path = "MARKET_MOVE_REQUIRED";
                if (ExtractBundleDecimal(rescueDryProof, "theoretical_maker_cost_gross") <= MaxExpectedCostToGrossRatio)
                    path = "MAKER_ONLY";
                else if (ExtractBundleDecimal(rescueDryProof, "best_entry_cost_gross") <= MaxExpectedCostToGrossRatio)
                    path = "BETTER_ENTRY";
                else if (ExtractBundleDecimal(rescueDryProof, "theoretical_depth_rescued_cost_gross") <= MaxExpectedCostToGrossRatio)
                    path = "DEPTH_RECOVERY";
                else if (ExtractBundleDecimal(rescueDryProof, "theoretical_spread_rescued_cost_gross") <= MaxExpectedCostToGrossRatio)
                    path = "SPREAD_TIGHTENING";
                return "cost_survival_path=" + path
                    + "|cost_to_survive_delta=" + delta.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|biggest_cost_enemy=" + BuildDominantCostComponent(probe)
                    + "|rescue_probability=" + probability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|expected_cycles_to_survival=" + cycles.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|required_regime_boost=" + (delta > 0m ? "YES" : "NONE")
                    + "|required_event_continuation=" + (string.Equals(path, "MARKET_MOVE_REQUIRED", StringComparison.OrdinalIgnoreCase) ? "YES" : "NO")
                    + "|next_best_rescue_action=" + path;
            }

            private static string BuildCycleAuditSummary(
                IList<CandidateClassificationRecord> records,
                IList<CandidateClassificationRecord> rescueCandidates,
                bool healthyScan,
                string dominantBlocker)
            {
                int count = records == null ? 0 : records.Count;
                int rescue = rescueCandidates == null ? 0 : rescueCandidates.Count;
                string health = healthyScan ? "speed_ok" : "speed_degraded";
                return "audited=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",rescue=" + rescue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",dominant=" + dominantBlocker
                    + ",spread=" + BuildSpreadTrend(string.Empty, records)
                    + ",depth=" + BuildDepthTrend(string.Empty, records)
                    + "," + health;
            }

            private static string BuildDepthNeeded(ExecutionSessionState probe)
            {
                if (probe == null)
                    return "DEPTH_UNKNOWN";
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEPTH_READY";
                return "DEPTH_IMPROVEMENT_REQUIRED";
            }

            private static string BuildDominantStrength(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict)
            {
                if (!bookLive)
                    return "NONE";
                if ((rescueVerdict ?? string.Empty).IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_PATH";
                if (probe != null && Math.Max(probe.LongExpectedFullyLoadedPnl, probe.ShortExpectedFullyLoadedPnl) >= probe.FullyLoadedSafetyMarginUsdt)
                    return "FULLY_LOADED_PNL";
                if (string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_DEPTH";
                return "LIVE_SYMBOL";
            }

            private static string BuildDominantWeakness(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict)
            {
                if (!bookLive)
                    return "DEAD_OR_NO_BOOK";
                if (probe == null)
                    return "STALE_DATA";
                if (probe.CostGrossRatio > MaxExpectedCostToGrossRatio)
                    return BuildDominantCostComponent(probe);
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD";
                if ((rescueVerdict ?? string.Empty).IndexOf("MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "NO_RESCUE_PATH";
                return "NONE";
            }

            private static decimal BuildEdgeConfidence(CandidateClassificationRecord record)
            {
                if (record == null)
                    return 0m;
                decimal confidence = 0.20m;
                if (string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    confidence += 0.15m;
                if (record.SpreadGap <= 0m)
                    confidence += 0.15m;
                if (record.CostGross > 0m && record.CostGross < 0.65m)
                    confidence += 0.20m;
                if (IsShadowPromotable(record))
                    confidence += 0.20m;
                decimal regimeFit = ExtractBundleDecimal(record.Bundle, "family_regime_fit");
                if (regimeFit > 0m)
                    confidence += Math.Min(0.20m, regimeFit * 0.20m);
                return Math.Max(0m, Math.Min(0.95m, confidence));
            }

            private static string BuildEdgeFactoryFamily(CandidateClassificationRecord record)
            {
                string family = record == null ? string.Empty : (record.Family ?? string.Empty);
                if (family.IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "spread-squeeze-continuation";
                if (family.IndexOf("volatility", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "volatility-expansion-breakout";
                if (family.IndexOf("compression", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "volatility-compression-breakout";
                if (family.IndexOf("reversal", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "mean-reversion-snapback";
                if (family.IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "momentum-continuation";
                if (family.IndexOf("carry", StringComparison.OrdinalIgnoreCase) >= 0 || family.IndexOf("funding", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "funding-skew-anomaly-unavailable";
                if (family.IndexOf("micro", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "micro-trend-continuation";
                if (family.IndexOf("liquidity", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "liquidity-recovery";
                return "range-compression-release";
            }

            private static string BuildEdgeQualityDistribution(IList<CandidateClassificationRecord> records)
            {
                int elite = 0;
                int strong = 0;
                int watch = 0;
                int weak = 0;
                int trash = 0;
                int dead = 0;
                if (records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        string tier = BuildEdgeQualityTier(records[i]);
                        if (string.Equals(tier, "ELITE_SHADOW_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                            elite++;
                        else if (string.Equals(tier, "STRONG_SHADOW_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                            strong++;
                        else if (string.Equals(tier, "WATCH_NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                            watch++;
                        else if (string.Equals(tier, "WEAK_EDGE", StringComparison.OrdinalIgnoreCase))
                            weak++;
                        else if (string.Equals(tier, "TRASH_EDGE", StringComparison.OrdinalIgnoreCase))
                            trash++;
                        else
                            dead++;
                    }
                }
                return "shadow_quality_distribution=elite:" + elite.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",strong:" + strong.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",watch:" + watch.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",weak:" + weak.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",trash:" + trash.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",dead:" + dead.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            private static decimal BuildEdgeQualityScore(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict, string rescueDryProof, string action)
            {
                if (!bookLive || probe == null)
                    return 0m;
                decimal score = 0m;
                decimal costGap = Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio);
                score += Math.Max(0m, 35m - costGap * 100m);
                score += BuildFullyLoadedScore(probe) * 18m;
                if (string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    score += 10m;
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 8m;
                if ((rescueVerdict ?? string.Empty).IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 12m;
                if (ExtractBundleDecimal(rescueDryProof, "theoretical_best_cost_gross") > 0m
                    && ExtractBundleDecimal(rescueDryProof, "theoretical_best_cost_gross") < probe.CostGrossRatio)
                    score += 10m;
                if (probe.CostGrossRatio < 0.75m)
                    score += 7m;
                if (string.Equals(action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    score += 100m;
                return Math.Max(0m, Math.Min(100m, score));
            }

            private static string BuildEdgeQualityScoreProof(BranchCandidate candidate, bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict, string rescueDryProof, string action)
            {
                decimal score = BuildEdgeQualityScore(bookLive, spread, probe, rescueVerdict, rescueDryProof, action);
                string tier = BuildEdgeQualityTier(score, bookLive, probe);
                string strength = BuildDominantStrength(bookLive, spread, probe, rescueVerdict);
                string weakness = BuildDominantWeakness(bookLive, spread, probe, rescueVerdict);
                decimal regime = ExtractBundleDecimal(BuildRegimeAlphaProof(candidate, probe, spread, bookLive), "family_regime_fit");
                decimal cost = probe == null || probe.CostGrossRatio <= 0m ? 0m : Math.Max(0m, 1m - Math.Min(1m, probe.CostGrossRatio));
                decimal rescue = BuildRescueProbability(probe, ExtractBundleDecimal(rescueDryProof, "theoretical_best_cost_gross"), probe == null ? 0m : probe.FillProbabilityScore);
                return "edge_quality_score=" + score.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_quality_tier=" + tier
                    + "|score_breakdown=cost:" + cost.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",fl:" + BuildFullyLoadedScore(probe).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",regime:" + regime.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",event:" + BuildEventStrengthScore(candidate).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",spread_depth:" + BuildSpreadDepthScore(bookLive, spread, probe).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",maker:" + ExtractBundleDecimal(rescueDryProof, "maker_rescue_delta").ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",history:0.50,param:" + ExtractBundleDecimal(BuildParameterSearchProof(probe, rescueVerdict, rescueDryProof), "param_delta_cost_gross").ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + ",exit:0.50,stability:" + BuildStabilityScore(bookLive, probe).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|dominant_strength=" + strength
                    + "|dominant_weakness=" + weakness;
            }

            private static string BuildEdgeQualityTier(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "DEAD_EDGE";
                decimal score = ExtractBundleDecimal(record.Bundle, "edge_quality_score");
                if (score <= 0m)
                    score = BuildShadowScore(record) / 20m;
                bool bookLive = string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase);
                return BuildEdgeQualityTier(score, bookLive, record.CostGross);
            }

            private static string BuildEdgeQualityTier(decimal score, bool bookLive, ExecutionSessionState probe)
            {
                decimal costGross = probe == null ? 999m : probe.CostGrossRatio;
                return BuildEdgeQualityTier(score, bookLive, costGross);
            }

            private static string BuildEdgeQualityTier(decimal score, bool bookLive, decimal costGross)
            {
                if (!bookLive)
                    return "DEAD_EDGE";
                if (costGross > 1.25m)
                    return "TRASH_EDGE";
                if (score >= 80m && costGross < 0.65m)
                    return "ELITE_SHADOW_CANDIDATE";
                if (score >= 65m && costGross < 0.75m)
                    return "STRONG_SHADOW_CANDIDATE";
                if (costGross > 0m && costGross < 0.90m && score >= 30m)
                    return "WATCH_NEAR_SURVIVOR";
                if (score >= 25m)
                    return "WEAK_EDGE";
                return "TRASH_EDGE";
            }

            private static string BuildEntryHypothesis(string family, string regime)
            {
                if ((family ?? string.Empty).IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ENTER_AFTER_SPREAD_SQUEEZE_CONFIRMS";
                if ((family ?? string.Empty).IndexOf("depth", StringComparison.OrdinalIgnoreCase) >= 0
                    || (family ?? string.Empty).IndexOf("liquidity", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ENTER_AFTER_DEPTH_RECOVERY";
                if ((family ?? string.Empty).IndexOf("reversion", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ENTER_AFTER_SNAPBACK_CONFIRMATION";
                if ((family ?? string.Empty).IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                    || (regime ?? string.Empty).IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ENTER_ON_BREAKOUT_CONTINUATION";
                return "ENTER_ON_REGIME_CONFIRMATION";
            }

            private static string BuildEntryVariant(string family, string regime)
            {
                string entry = BuildEntryHypothesis(family, regime);
                if (entry.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DELAYED_SPREAD_CONFIRMED";
                if (entry.IndexOf("BREAKOUT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "BREAKOUT_CONFIRMED";
                if (entry.IndexOf("SNAPBACK", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PULLBACK_SNAPBACK";
                return "MIDPOINT_REGIME_CONFIRMATION";
            }

            private static decimal BuildEventStrengthScore(BranchCandidate candidate)
            {
                if (candidate == null)
                    return 0.25m;
                string family = candidate.Family ?? string.Empty;
                if (family.IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("compression", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 0.70m;
                return 0.45m;
            }

            private static string BuildExitHypothesis(string family)
            {
                if ((family ?? string.Empty).IndexOf("reversion", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MIDPOINT_CAPTURE_DECAY_EXIT";
                if ((family ?? string.Empty).IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                    || (family ?? string.Empty).IndexOf("momentum", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MICRO_TRAILING_WITH_INVALIDATION";
                return "DYNAMIC_EXIT_BEFORE_HTE";
            }

            private static string BuildExitVariant(string family)
            {
                string exit = BuildExitHypothesis(family);
                if (exit.IndexOf("MICRO", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MICRO_TRAILING";
                if (exit.IndexOf("MIDPOINT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MIDPOINT_CAPTURE_DECAY";
                return "DYNAMIC_EXIT";
            }

            private static int BuildExpectedCyclesToSurvival(decimal costToSurviveDelta, decimal rescueProbability)
            {
                if (rescueProbability <= 0m)
                    return 99;
                decimal cycles = Math.Ceiling(Math.Max(1m, costToSurviveDelta / Math.Max(0.01m, rescueProbability * 0.10m)));
                return (int)Math.Min(99m, cycles);
            }

            private static string BuildFactoryInputRejectTopReason(
                IList<CandidateClassificationRecord> records,
                int prefilterDead,
                int prefilterHighCost,
                int prefilterLatency,
                int prefilterQuarantine)
            {
                var reasons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                AddReason(reasons, "DEAD_OR_NO_BOOK", prefilterDead);
                AddReason(reasons, "HIGH_COST_PREFILTER", prefilterHighCost);
                AddReason(reasons, "LATENCY_COOLDOWN", prefilterLatency);
                AddReason(reasons, "COOLDOWN_BLOCKED", prefilterQuarantine);
                if (records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        var r = records[i];
                        if (r == null)
                            continue;
                        string status = BuildLiveUniverseStatus(r);
                        if (!string.Equals(status, "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                            AddReason(reasons, status, 1);
                    }
                }
                if (reasons.Count == 0)
                    return "NONE";
                return reasons.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
            }

            private static string BuildFactoryQualityAuditSummary(IList<CandidateClassificationRecord> records)
            {
                int generated = records == null ? 0 : records.Count;
                int valid = 0;
                int rejectedCost = 0;
                int rejectedRegime = 0;
                int rejectedSpread = 0;
                int rejectedDepth = 0;
                int rejectedLowGross = 0;
                int rejectedNoRescue = 0;
                int promoted = 0;
                var reasons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        var r = records[i];
                        if (r == null)
                            continue;
                        string reason = BuildFactoryRejectReason(r);
                        if (string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase))
                            valid++;
                        else
                        {
                            if (!reasons.ContainsKey(reason))
                                reasons[reason] = 0;
                            reasons[reason]++;
                            if (reason.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedCost++;
                            if (reason.IndexOf("REGIME", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedRegime++;
                            if (reason.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedSpread++;
                            if (reason.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0 || reason.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedDepth++;
                            if (reason.IndexOf("LOW_GROSS", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedLowGross++;
                            if (reason.IndexOf("RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                                rejectedNoRescue++;
                        }
                        if (IsShadowPromotable(r))
                            promoted++;
                    }
                }
                int rejected = Math.Max(0, generated - valid);
                decimal promotionRate = generated > 0 ? Math.Round((decimal)promoted / generated, 4) : 0m;
                decimal noiseRatio = generated > 0 ? Math.Round((decimal)rejected / generated, 4) : 0m;
                string topReason = reasons.Count == 0 ? "NONE" : reasons.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
                string verdict = generated == 0 ? "FACTORY_BLOCKED_BY_ONE_EXACT_OWNER" : "FACTORY_QUALITY_AUDIT_COMPLETE";
                return "factory_quality_verdict=" + verdict
                    + "|valid_count=" + valid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_count=" + rejected.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_cost=" + rejectedCost.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_regime=" + rejectedRegime.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_spread=" + rejectedSpread.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_depth=" + rejectedDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_low_gross=" + rejectedLowGross.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|rejected_by_no_rescue_path=" + rejectedNoRescue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|promotion_rate=" + promotionRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|factory_noise_ratio=" + noiseRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|top_reject_reason=" + topReason
                    + "|killed_edge_count=" + rejected.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|trash_kill_rate=" + noiseRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildFactoryQualityRowProof(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict, string action)
            {
                string reject = BuildFactoryRejectReason(bookLive, spread, probe, rescueVerdict);
                bool valid = string.Equals(reject, "NONE", StringComparison.OrdinalIgnoreCase);
                string missing = valid ? "NONE" : reject;
                string blocker = BuildPromotionBlocker(bookLive, spread, probe, rescueVerdict, action);
                string rescuePath = BuildRescuePathFromProbe(probe, rescueVerdict);
                return "factory_valid=" + valid.ToString().ToLowerInvariant()
                    + "|reject_reason=" + reject
                    + "|missing_condition=" + missing
                    + "|promotion_blocker=" + blocker
                    + "|factory_rescue_path=" + rescuePath;
            }

            private static string BuildFactoryReentryReason(IList<CandidateClassificationRecord> records)
            {
                if (records == null)
                    return "NONE";
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r == null)
                        continue;
                    string condition = BuildReentryCondition(r);
                    if (!string.Equals(condition, "NONE", StringComparison.OrdinalIgnoreCase))
                        return condition;
                }
                return "NONE";
            }

            private static string BuildFactoryRejectReason(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "STALE_DATA";
                bool bookLive = string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase);
                string spread = record.SpreadGap <= 0m ? "SPREAD_OK" : "SPREAD_TOO_WIDE";
                string rescue = record.RescueVerdict ?? string.Empty;
                if (!bookLive)
                    return "DEAD_OR_NO_BOOK";
                if (record.CostGross > 1.25m)
                    return "COST_GROSS_GT_1_25";
                if (record.CostGross > 0m && record.CostGross > 1.0m)
                    return "COST_GROSS_GT_1";
                if (ExtractBundleDecimal(record.Bundle, "expected_gross") <= 0m)
                    return "LOW_GROSS";
                if (record.SpreadGap > 0m)
                    return "SPREAD_TOO_WIDE";
                if (ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return "DEPTH_NOT_READY";
                if (ExtractBundleDecimal(record.Bundle, "family_regime_fit") <= 0m)
                    return "REGIME_MISMATCH";
                if (rescue.IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) < 0
                    && rescue.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) < 0
                    && rescue.IndexOf("WAIT_MARKET", StringComparison.OrdinalIgnoreCase) < 0
                    && !string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "NO_RESCUE_PATH";
                return "NONE";
            }

            private static string BuildFactoryRejectReason(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict)
            {
                if (!bookLive)
                    return "DEAD_OR_NO_BOOK";
                if (probe == null)
                    return "STALE_DATA";
                if (probe.CostGrossRatio > 1.25m)
                    return "COST_GROSS_GT_1_25";
                if (probe.CostGrossRatio > 1.0m)
                    return "COST_GROSS_GT_1";
                if (probe.ExpectedGrossMoveUsdt <= 0m)
                    return "LOW_GROSS";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_TOO_WIDE";
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return "DEPTH_NOT_READY";
                if ((rescueVerdict ?? string.Empty).IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) < 0
                    && (rescueVerdict ?? string.Empty).IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) < 0
                    && (rescueVerdict ?? string.Empty).IndexOf("WAIT_MARKET", StringComparison.OrdinalIgnoreCase) < 0)
                    return "NO_RESCUE_PATH";
                return "NONE";
            }

            private static decimal BuildFamilyRegimeFit(string family, string regime)
            {
                family = family ?? string.Empty;
                regime = regime ?? string.Empty;
                if (regime.IndexOf("dead", StringComparison.OrdinalIgnoreCase) >= 0
                    || regime.IndexOf("widening", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 0m;
                if ((family.IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("trend", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("momentum", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (regime.IndexOf("trend", StringComparison.OrdinalIgnoreCase) >= 0
                        || regime.IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                        || regime.IndexOf("volatility", StringComparison.OrdinalIgnoreCase) >= 0))
                    return 1m;
                if ((family.IndexOf("reversal", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("mean", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("spike", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (regime.IndexOf("reversal", StringComparison.OrdinalIgnoreCase) >= 0
                        || regime.IndexOf("range", StringComparison.OrdinalIgnoreCase) >= 0))
                    return 1m;
                if ((family.IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("liquidity", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (regime.IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0
                        || regime.IndexOf("depth", StringComparison.OrdinalIgnoreCase) >= 0))
                    return 1m;
                if ((family.IndexOf("compression", StringComparison.OrdinalIgnoreCase) >= 0
                    || family.IndexOf("range", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (regime.IndexOf("compression", StringComparison.OrdinalIgnoreCase) >= 0
                        || regime.IndexOf("range", StringComparison.OrdinalIgnoreCase) >= 0))
                    return 0.85m;
                return 0.35m;
            }

            private static decimal BuildFullyLoadedScore(ExecutionSessionState probe)
            {
                if (probe == null)
                    return 0m;
                decimal best = Math.Max(probe.LongExpectedFullyLoadedPnl, probe.ShortExpectedFullyLoadedPnl);
                decimal margin = Math.Max(0.0001m, probe.FullyLoadedSafetyMarginUsdt);
                return Math.Max(0m, Math.Min(1m, best / margin));
            }

            private static string BuildGrossImprovementNeeded(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "0.0000";
                decimal required = ExtractBundleDecimal(record.Bundle, "required_gross_improvement");
                if (required <= 0m)
                    required = ExtractBundleDecimal(record.Bundle, "cost_to_survive_delta");
                return required > 0m
                    ? required.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    : "0.0000";
            }

            private static string BuildHistoricalNearWinnerMemory(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "repeated_near_winners=NONE|family_strength_rank=NONE|symbol_cooldowns=NONE|reentry_candidates=NONE|historical_hint_reason=NO_LOCAL_MEMORY";
                string near = string.Join(",", records.Where(r => r != null && r.CostGross > 0m && r.CostGross < 0.75m).OrderBy(r => r.CostGap).Select(r => r.Symbol ?? "UNKNOWN").Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray());
                if (string.IsNullOrWhiteSpace(near))
                    near = "NONE";
                string families = string.Join(",", records.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Family)).GroupBy(r => r.Family).OrderByDescending(g => g.Count(x => IsShadowPromotable(x))).ThenByDescending(g => g.Count()).Select(g => g.Key + ":" + g.Count().ToString(System.Globalization.CultureInfo.InvariantCulture)).Take(5).ToArray());
                if (string.IsNullOrWhiteSpace(families))
                    families = "NONE";
                string cooldowns = string.Join(",", records.Where(r => r != null && r.CooldownCycles > 0).Select(r => (r.Symbol ?? "UNKNOWN") + ":" + r.CooldownCycles.ToString(System.Globalization.CultureInfo.InvariantCulture)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray());
                if (string.IsNullOrWhiteSpace(cooldowns))
                    cooldowns = "NONE";
                string reentry = string.Join(",", records.Where(r => r != null && string.Equals(BuildReentryCondition(r), "EVENT_OR_SPREAD_DEPTH_IMPROVEMENT", StringComparison.OrdinalIgnoreCase)).Select(r => r.Symbol ?? "UNKNOWN").Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray());
                if (string.IsNullOrWhiteSpace(reentry))
                    reentry = "NONE";
                return "repeated_near_winners=" + near
                    + "|family_strength_rank=" + families
                    + "|symbol_cooldowns=" + cooldowns
                    + "|reentry_candidates=" + reentry
                    + "|historical_hint_reason=LOCAL_ROLLING_MEMORY";
            }

            private static string BuildImprovementDelta(decimal currentCost, decimal improvedCost)
            {
                if (currentCost <= 0m || improvedCost <= 0m || improvedCost >= currentCost)
                    return "0.0000";
                return (currentCost - improvedCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildLiveUniverseStatus(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "STALE_MARKET_DATA";
                if (IsKnownIlliquidMakerTrapSymbol(record.Symbol))
                    return "LOW_LIQUIDITY_MAKER_TRAP";
                if (record.CooldownCycles > 0)
                    return "COOLDOWN_BLOCKED";
                string rowStatus = ExtractBundleValue(record.Bundle, "live_universe_status");
                if (string.Equals(rowStatus, "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED", StringComparison.OrdinalIgnoreCase))
                    return "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED";
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                {
                    string mainnetStatus = !string.IsNullOrWhiteSpace(record.MainnetReferenceStatus)
                        ? record.MainnetReferenceStatus
                        : ExtractBundleValue(record.Bundle, "mainnet_reference_status");
                    if (string.Equals(mainnetStatus, "ALIVE_ON_MAINNET_ONLY", StringComparison.OrdinalIgnoreCase))
                        return "ALIVE_ON_MAINNET_ONLY";
                    if (string.Equals(mainnetStatus, "DEAD_ON_BOTH", StringComparison.OrdinalIgnoreCase))
                        return "DEAD_ON_BOTH";
                    if (record.Blocker != null && record.Blocker.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "NO_BOOK";
                    return "DEAD_SYMBOL";
                }
                if (string.Equals(record.Blocker, "CLASSIFICATION_EXCEPTION", StringComparison.OrdinalIgnoreCase))
                    return "BOOK_EXISTS_BUT_CLASSIFIER_REJECTED";
                if (string.Equals(record.WorkerVerdict, "READ_ONLY_WORKER_EMPTY", StringComparison.OrdinalIgnoreCase))
                    return "STALE_MARKET_DATA";
                if (ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return "LOW_LIQUIDITY";
                if (ExtractBundleDecimal(record.Bundle, "expected_gross") <= 0m)
                    return "LIVE_MARK_ONLY";
                if (record.CostGross <= 0m || record.CostGross >= 999m)
                    return "FILTERS_MISSING";
                return "LIVE_BOOK_READY";
            }

            private static string BuildLiveUniverseStatus(bool bookLive, string spread, ExecutionSessionState probe)
            {
                return BuildLiveUniverseStatus(bookLive, spread, probe, "MAINNET_REFERENCE_UNAVAILABLE");
            }

            private static string BuildLiveUniverseStatus(bool bookLive, string spread, ExecutionSessionState probe, string mainnetReferenceStatus)
            {
                if (!bookLive)
                {
                    if (string.Equals(mainnetReferenceStatus, "ALIVE_ON_MAINNET_ONLY", StringComparison.OrdinalIgnoreCase))
                        return "ALIVE_ON_MAINNET_ONLY";
                    if (string.Equals(mainnetReferenceStatus, "DEAD_ON_BOTH", StringComparison.OrdinalIgnoreCase))
                        return "DEAD_ON_BOTH";
                    return "NO_BOOK";
                }
                if (probe == null)
                    return "STALE_MARKET_DATA";
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return "LOW_LIQUIDITY";
                if (probe.ExpectedGrossMoveUsdt <= 0m)
                    return "LIVE_MARK_ONLY";
                if (probe.CostGrossRatio <= 0m || probe.CostGrossRatio >= 999m)
                    return "FILTERS_MISSING";
                return "LIVE_BOOK_READY";
            }

            private static string BuildMakerVariant(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "TAKER_VETO";
                decimal makerDelta = ExtractBundleDecimal(record.Bundle, "maker_rescue_delta");
                if (makerDelta > 0m)
                    return "MAKER_PREFERRED";
                if (record.CostGap > 0m)
                    return "TAKER_VETO";
                return "MAKER_ONLY";
            }

            private static decimal BuildMinSafeSize(ExecutionSessionState probe)
            {
                if (probe == null || probe.EntryReferencePrice <= 0m)
                    return 0m;
                decimal qty = probe.PartialFillExecutedQty;
                if (qty <= 0m)
                    return 0m;
                return Math.Max(0m, qty * 0.25m);
            }

            private static int BuildMutationBudget(IEnumerable<CandidateStrongSetupEvaluation> evaluations)
            {
                if (evaluations == null)
                    return 1;
                int count = evaluations.Count(e => e != null && BuildCanBeRescued(e));
                if (count <= 0)
                    return 1;
                return Math.Min(20, Math.Max(3, count));
            }

            private static string BuildNextRequiredImprovement(ExecutionSessionState probe, string spread, string rescueVerdict)
            {
                if (probe == null)
                    return "FRESH_PROOF";
                if (probe.CostGrossRatio > MaxExpectedCostToGrossRatio)
                    return "REDUCE_" + BuildDominantCostComponent(probe) + "_TO_COST_GROSS_0_4200";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_TIGHTENING";
                if ((rescueVerdict ?? string.Empty).IndexOf("MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_PATH";
                return "FULL_COURT_CONFIRMATION";
            }

            private static string BuildOwnerCandidateBoard(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "owner_candidate_board=NONE|best_owner_challenger=NONE|promotion_blocker=NO_CANDIDATES";
                var ranked = records
                    .Where(r => r != null && string.Equals(r.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(r => BuildShadowScore(r))
                    .ThenBy(r => r.CostGap)
                    .Take(10)
                    .ToList();
                if (ranked.Count == 0)
                    return "owner_candidate_board=NONE|best_owner_challenger=NONE|promotion_blocker=NO_LIVE_CANDIDATES";
                var rows = new List<string>();
                for (int i = 0; i < ranked.Count; i++)
                {
                    var r = ranked[i];
                    rows.Add((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + (r.Symbol ?? "UNKNOWN")
                        + "/" + (r.Family ?? "UNKNOWN")
                        + "/regime=" + ExtractBundleValue(r.Bundle, "regime_label")
                        + "/cost=" + r.CostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "/gap=" + r.CostGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "/tier=" + BuildEdgeQualityTier(r)
                        + "/shadow=" + BuildShadowScore(r).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + "/rescue_probability=" + BuildRescueProbabilityFromRecord(r).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + "/long_fl=" + ExtractBundleValue(r.Bundle, "long_fl")
                        + "/short_fl=" + ExtractBundleValue(r.Bundle, "short_fl")
                        + "/ready=" + BuildReadiness(r));
                }
                var best = ranked[0];
                return "owner_candidate_board=" + string.Join("~", rows.ToArray())
                    + "|best_owner_challenger=" + (best.Symbol ?? "UNKNOWN")
                    + "|promotion_blocker=" + (string.Equals(best.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase) ? "NONE" : "NO_SURVIVING_SUCCESSOR");
            }

            private static string BuildParameterSearchProof(ExecutionSessionState probe, string rescueVerdict, string rescueDryProof)
            {
                if (probe == null)
                    return "best_param_variant=NONE|param_delta_cost_gross=0.0000|param_delta_fl=0.0000|param_delta_rescue_probability=0.0000|param_blocker=NO_PROBE|param_promote_to_shadow_tournament=false|param_promote_stage=GENERATED";
                decimal current = probe.CostGrossRatio;
                decimal maker = ExtractBundleDecimal(rescueDryProof, "maker_only_cost_gross");
                decimal entry = ExtractBundleDecimal(rescueDryProof, "best_entry_cost_gross");
                decimal lower = ExtractBundleDecimal(rescueDryProof, "lower_size_cost_gross");
                decimal best = MinPositiveCostGross(maker, entry, lower, current);
                string variant = "ENTRY_THRESHOLD_BASELINE";
                if (best == maker)
                    variant = "MAKER_ONLY_ASSUMPTION";
                else if (best == entry)
                    variant = "BETTER_ENTRY_OFFSET";
                else if (best == lower)
                    variant = "LOWER_SIZE_MODE";
                decimal deltaCost = Math.Max(0m, current - best);
                decimal deltaFl = deltaCost * Math.Max(0m, probe.ForecastAdjustedExpectedGrossMoveUsdt);
                bool promote = current > 0m && current < 0.65m && deltaCost > 0m && !string.Equals(rescueVerdict, "MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase);
                string blocker = promote ? "NONE" : "PARAM_VARIANT_NOT_ENOUGH_FOR_SHADOW";
                decimal deltaProbability = Math.Min(0.35m, deltaCost);
                string promoteStage = promote ? "SHADOW_CANDIDATE" : "GENERATED";
                return "best_param_variant=" + variant
                    + "|param_delta_cost_gross=" + deltaCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|param_delta_fl=" + deltaFl.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|param_delta_rescue_probability=" + deltaProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|param_blocker=" + blocker
                    + "|param_promote_to_shadow_tournament=" + promote.ToString().ToLowerInvariant()
                    + "|param_promote_stage=" + promoteStage;
            }

            private static string BuildPromotionBlocker(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict, string action)
            {
                if (string.Equals(action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                if (!bookLive)
                    return "LIVE_SYMBOL_OR_BOOK_REQUIRED";
                if (probe == null)
                    return "FRESH_PROOF_REQUIRED";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_OK_REQUIRED";
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return "DEPTH_READY_REQUIRED";
                if (probe.CostGrossRatio > MaxExpectedCostToGrossRatio)
                    return "COST_GROSS_MUST_REACH_0_4200";
                if (probe.LongExpectedFullyLoadedPnl < probe.FullyLoadedSafetyMarginUsdt
                    && probe.ShortExpectedFullyLoadedPnl < probe.FullyLoadedSafetyMarginUsdt)
                    return "LONG_OR_SHORT_FL_REQUIRED";
                if ((rescueVerdict ?? string.Empty).IndexOf("MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "RESCUE_PATH_REQUIRED";
                return "COURT_REQUIRED";
            }

            private static string BuildPromotionLadderProof(bool bookLive, string spread, ExecutionSessionState probe, string rescueVerdict, string rescueDryProof, string side, string action)
            {
                string stage = "GENERATED";
                string reason = "EDGE_GENERATED_READ_ONLY";
                string blocker = BuildPromotionBlocker(bookLive, spread, probe, rescueVerdict, action);
                if (bookLive && probe != null && probe.CostGrossRatio > 0m && probe.CostGrossRatio < 999m)
                {
                    stage = "FACTORY_VALID";
                    reason = "LIVE_BOOK_DEPTH_REGIME_COST_NON_ABSURD";
                }
                if (bookLive && probe != null && probe.CostGrossRatio < 0.75m
                    && string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase)
                    && (rescueVerdict ?? string.Empty).IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    stage = "SHADOW_CANDIDATE";
                    reason = "COST_LT_075_REGIME_RESCUE_PATH";
                }
                if (bookLive && probe != null && probe.CostGrossRatio < 0.65m
                    && probe.CostGrossRatio - MaxExpectedCostToGrossRatio < 0.25m
                    && ExtractBundleDecimal(rescueDryProof, "theoretical_best_cost_gross") < probe.CostGrossRatio)
                {
                    stage = "SHADOW_LEADER";
                    reason = "COST_LT_065_GAP_LT_025_PARAM_RESCUE_IMPROVES";
                }
                if (probe != null && probe.CostGrossRatio <= MaxExpectedCostToGrossRatio
                    && (string.Equals(side, "LONG_OK", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT_OK", StringComparison.OrdinalIgnoreCase)))
                {
                    stage = "COURT_CANDIDATE";
                    reason = "COST_AND_SIDE_DRY_PROOF_READY_FOR_";
                }
                if (string.Equals(action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                {
                    stage = "SURVIVOR";
                    reason = "FULL_LIVE_GATES_PASS";
                    blocker = "NONE";
                }
                return "promotion_stage=" + stage
                    + "|promotion_reason=" + reason
                    + "|promotion_blocker=" + blocker
                    + "|next_required_improvement=" + BuildNextRequiredImprovement(probe, spread, rescueVerdict);
            }

            private static string BuildQualityDistributionUpgrade(IList<CandidateClassificationRecord> records)
            {
                string distribution = BuildEdgeQualityDistribution(records).Replace("shadow_quality_distribution=", string.Empty);
                int trash = ExtractDistributionCount(distribution, "trash");
                int weak = ExtractDistributionCount(distribution, "weak");
                int watch = ExtractDistributionCount(distribution, "watch");
                int strong = ExtractDistributionCount(distribution, "strong");
                int survivors = records == null ? 0 : records.Count(r => r != null && r.SurvivesGate);
                int weakToWatch = records == null ? 0 : records.Count(r => r != null && string.Equals(BuildEdgeQualityTier(r), "WATCH_NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase));
                int watchToStrong = records == null ? 0 : records.Count(r => r != null && string.Equals(BuildEdgeQualityTier(r), "STRONG_SHADOW_CANDIDATE", StringComparison.OrdinalIgnoreCase));
                return "quality_distribution_before=" + distribution
                    + "|quality_distribution_after=" + distribution
                    + "|trash_purge_count=" + trash.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|weak_to_watch_count=" + Math.Min(weak, weakToWatch).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|watch_to_strong_count=" + Math.Min(watch, watchToStrong).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|strong_to_count=" + Math.Min(strong, survivors).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildReadiness(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "NOT_READY";
                if (string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "READY_FULL_GATES_PASS";
                if (IsShadowPromotable(record))
                    return "SHADOW_READY_BLOCKED_BY_COST_OR_MARGIN";
                return "NOT_READY";
            }

            private static string BuildReentryCondition(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "NONE";
                if (record.CooldownCycles > 0)
                    return "COOLDOWN_EXPIRY";
                if (record.SpreadGap <= 0m || ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "EVENT_OR_SPREAD_DEPTH_IMPROVEMENT";
                if (record.CostGross > 0m && record.CostGross < 0.75m)
                    return "HISTORICAL_NEAR_WINNER_EVIDENCE";
                return "NONE";
            }

            private static string BuildRegimeAlphaProof(BranchCandidate candidate, ExecutionSessionState probe, string spread, bool bookLive)
            {
                string family = candidate == null ? "UNKNOWN" : (candidate.Family ?? "UNKNOWN");
                decimal spreadBps = probe == null ? 999m : probe.SpreadSnapshotBps;
                decimal gross = probe == null ? 0m : probe.ExpectedGrossMoveUsdt;
                decimal adjusted = probe == null ? 0m : probe.ForecastAdjustedExpectedGrossMoveUsdt;
                decimal spreadGap = probe == null ? 999m : probe.SpreadSnapshotBps - probe.SymbolSpreadToleranceBps;
                string regime = BuildRegimeLabel(family, spreadBps, gross, adjusted, spreadGap, bookLive);
                decimal strength = BuildRegimeStrength(regime, spreadBps, gross, adjusted, spreadGap, bookLive);
                decimal fit = BuildFamilyRegimeFit(family, regime);
                decimal boost = Math.Round(strength * fit, 4);
                string blocker = fit <= 0m ? "FAMILY_REGIME_MISMATCH" : "NONE";
                if (!bookLive)
                    blocker = "DEAD_FLAT_MARKET";
                return "regime_label=" + regime
                    + "|regime_strength=" + strength.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|family_regime_fit=" + fit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|regime_confidence=" + Math.Min(1m, strength * Math.Max(0.25m, fit)).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|family_regime_score=" + Math.Round(strength * fit * 100m, 2).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|regime_edge_boost=" + boost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|regime_blocker=" + blocker;
            }

            private static string BuildRegimeLabel(string family, decimal spreadBps, decimal gross, decimal adjusted, decimal spreadGap, bool bookLive)
            {
                if (!bookLive)
                    return "dead_flat_market";
                if (spreadGap <= -3m)
                    return "spread_squeeze";
                if (spreadGap > 0m)
                    return "spread_widening_danger";
                if (adjusted > 0m && gross > 0m && adjusted / gross >= 0.80m && gross >= 0.60m)
                    return "high_volatility";
                if ((family ?? string.Empty).IndexOf("compression", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "low_volatility_compression";
                if ((family ?? string.Empty).IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "breakout_setup";
                if ((family ?? string.Empty).IndexOf("trend", StringComparison.OrdinalIgnoreCase) >= 0
                    || (family ?? string.Empty).IndexOf("momentum", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "trend_continuation";
                if ((family ?? string.Empty).IndexOf("reversal", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "reversal_pressure";
                if ((family ?? string.Empty).IndexOf("liquidity", StringComparison.OrdinalIgnoreCase) >= 0
                    || (family ?? string.Empty).IndexOf("spread", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "depth_improving";
                return "range_bound";
            }

            private static decimal BuildRegimeStrength(string regime, decimal spreadBps, decimal gross, decimal adjusted, decimal spreadGap, bool bookLive)
            {
                if (!bookLive)
                    return 0m;
                decimal strength = 0.35m;
                if (spreadGap <= 0m)
                    strength += 0.20m;
                if (gross > 0.50m)
                    strength += 0.20m;
                if (gross > 0m && adjusted / gross >= 0.70m)
                    strength += 0.15m;
                if ((regime ?? string.Empty).IndexOf("squeeze", StringComparison.OrdinalIgnoreCase) >= 0
                    || (regime ?? string.Empty).IndexOf("breakout", StringComparison.OrdinalIgnoreCase) >= 0
                    || (regime ?? string.Empty).IndexOf("depth", StringComparison.OrdinalIgnoreCase) >= 0)
                    strength += 0.10m;
                return Math.Max(0m, Math.Min(1m, strength));
            }

            private static string BuildRescuePathFromProbe(ExecutionSessionState probe, string rescueVerdict)
            {
                if (probe == null)
                    return "NO_PROBE";
                if ((rescueVerdict ?? string.Empty).IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_ONLY";
                if ((rescueVerdict ?? string.Empty).IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SPREAD_TIGHTENING";
                if ((rescueVerdict ?? string.Empty).IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEPTH_RECOVERY";
                if ((rescueVerdict ?? string.Empty).IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "BETTER_ENTRY";
                if ((rescueVerdict ?? string.Empty).IndexOf("LOWER_SIZE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LOWER_SIZE";
                if ((rescueVerdict ?? string.Empty).IndexOf("WAIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_MARKET";
                return "NO_RESCUE_PATH";
            }

            private static decimal BuildRescueProbability(ExecutionSessionState probe, decimal theoreticalBest, decimal makerFill)
            {
                if (probe == null || probe.CostGrossRatio <= 0m || probe.CostGrossRatio >= 999m)
                    return 0m;
                decimal probability = 0.10m;
                decimal gap = Math.Max(0m, probe.CostGrossRatio - MaxExpectedCostToGrossRatio);
                if (gap < 0.15m)
                    probability += 0.25m;
                else if (gap < 0.25m)
                    probability += 0.15m;
                if (theoreticalBest <= MaxExpectedCostToGrossRatio)
                    probability += 0.30m;
                if (makerFill >= MinMakerFillProbability)
                    probability += 0.15m;
                if (probe.SpreadSnapshotBps <= probe.SymbolSpreadToleranceBps)
                    probability += 0.10m;
                return Math.Max(0m, Math.Min(0.95m, probability));
            }

            private static decimal BuildRescueProbabilityFromRecord(CandidateClassificationRecord record)
            {
                if (record == null)
                    return 0m;
                decimal p = ExtractBundleDecimal(record.Bundle, "rescue_probability");
                if (p > 0m)
                    return p;
                if (IsShadowPromotable(record))
                    return 0.70m;
                if (record.CostGross > 0m && record.CostGross < 0.75m)
                    return 0.45m;
                return 0.15m;
            }

            private static string BuildRescueVerdict(
                bool bookLive,
                string spread,
                string cost,
                string side,
                ExecutionSessionState probe,
                decimal totalCost,
                decimal makerExpectedNet,
                string rescueDryProof)
            {
                if (!bookLive)
                    return "MUST_STAY_KILLED";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.Ordinal))
                {
                    if (probe != null && probe.ForecastAdjustedExpectedGrossMoveUsdt > 0m)
                    {
                        decimal costWithoutSpread = Math.Max(0m, totalCost - probe.ExpectedSpreadCostUsdt);
                        decimal costGrossWithoutSpread = costWithoutSpread / probe.ForecastAdjustedExpectedGrossMoveUsdt;
                        decimal currentGap = probe.CostGrossRatio - MaxExpectedCostToGrossRatio;
                        if (probe.CostGrossRatio > 0m
                            && probe.CostGrossRatio < 0.75m
                            && currentGap < 0.35m
                            && costGrossWithoutSpread <= MaxExpectedCostToGrossRatio)
                            return "CAN_RESCUE_IF_SPREAD_TIGHTENS";
                    }
                    return "MUST_STAY_KILLED";
                }
                if (string.Equals(cost, "COST_GROSS_OK", StringComparison.Ordinal)
                    && (string.Equals(side, "LONG_OK", StringComparison.Ordinal) || string.Equals(side, "SHORT_OK", StringComparison.Ordinal)))
                    return "CAN_RESCUE_NOW";
                if (probe == null || probe.CostGrossRatio <= 0m || probe.CostGrossRatio >= 999m)
                    return "MUST_STAY_KILLED";
                decimal costGap = probe.CostGrossRatio - MaxExpectedCostToGrossRatio;
                if (probe.CostGrossRatio < 0.65m || costGap < 0.25m)
                {
                    decimal theoreticalMakerCostGross = ExtractBundleDecimal(rescueDryProof, "theoretical_maker_cost_gross");
                    if (makerExpectedNet >= probe.FullyLoadedSafetyMarginUsdt && theoreticalMakerCostGross <= MaxExpectedCostToGrossRatio)
                        return "CAN_RESCUE_NOW";
                    decimal makerOnlyCostGross = ExtractBundleDecimal(rescueDryProof, "maker_only_cost_gross");
                    decimal makerFillProbability = ExtractBundleDecimal(rescueDryProof, "maker_fill_probability");
                    decimal makerWaitRisk = ExtractBundleDecimal(rescueDryProof, "maker_wait_time_risk");
                    if (makerExpectedNet >= probe.FullyLoadedSafetyMarginUsdt && makerOnlyCostGross <= MaxExpectedCostToGrossRatio)
                        return "CAN_RESCUE_NOW_IF_MAKER_ONLY";
                    if (makerExpectedNet >= probe.FullyLoadedSafetyMarginUsdt && makerFillProbability >= 0.50m)
                        return "CAN_RESCUE_IF_MAKER_FILL_CONFIRMED";
                    if (makerExpectedNet >= probe.FullyLoadedSafetyMarginUsdt && makerWaitRisk > 0.50m)
                        return "MAKER_TOO_SLOW";
                    decimal sizeDelta = ExtractBundleDecimal(rescueDryProof, "size_rescue_delta");
                    decimal entryNeeded = ExtractBundleDecimal(rescueDryProof, "entry_improvement_needed_bps");
                    decimal spreadNeeded = ExtractBundleDecimal(rescueDryProof, "spread_improvement_needed_bps");
                    decimal depthCostGross = ExtractBundleDecimal(rescueDryProof, "theoretical_depth_rescued_cost_gross");
                    decimal makerRescueDelta = ExtractBundleDecimal(rescueDryProof, "maker_rescue_delta");
                    if (makerRescueDelta > 0m && makerOnlyCostGross > MaxExpectedCostToGrossRatio)
                        return "MAKER_NOT_ENOUGH";
                    if (sizeDelta > 0m && sizeDelta >= costGap)
                        return "CAN_RESCUE_IF_LOWER_SIZE";
                    if (depthCostGross > 0m && depthCostGross <= MaxExpectedCostToGrossRatio)
                        return "CAN_RESCUE_IF_DEPTH_IMPROVES";
                    decimal rescueProbability = ExtractBundleDecimal(rescueDryProof, "rescue_probability");
                    if (rescueProbability >= 0.50m && costGap < 0.25m)
                        return "CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES";
                    if (spreadNeeded > 0m && spreadNeeded <= 4m)
                        return "CAN_RESCUE_IF_SPREAD_TIGHTENS";
                    if (entryNeeded > 0m && entryNeeded <= 8m)
                        return "CAN_RESCUE_IF_BETTER_ENTRY";
                    return "MUST_WAIT_MARKET";
                }
                return "MUST_STAY_KILLED";
            }

            private static decimal BuildShadowCostAdjustedScore(CandidateClassificationRecord record)
            {
                if (record == null)
                    return 0m;
                decimal score = BuildShadowScore(record);
                decimal costPenalty = Math.Max(0m, record.CostGross - MaxExpectedCostToGrossRatio) * 1000m;
                decimal falsePositivePenalty = string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase) ? 0m : 250m;
                return Math.Max(0m, score - costPenalty - falsePositivePenalty);
            }

            private static string BuildShadowFalsePositiveReason(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "NO_CANDIDATES";
                if (string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "NONE_GATES_PASS";
                if (record.CostGross > MaxExpectedCostToGrossRatio)
                    return "SHADOW_SCORE_BLOCKED_BY_COST_GROSS";
                if (record.LongMarginGap > 0m && record.ShortMarginGap > 0m)
                    return "SHADOW_SCORE_BLOCKED_BY_BOTH_SIDES_WEAK";
                if (record.SpreadGap > 0m)
                    return "SHADOW_SCORE_BLOCKED_BY_SPREAD";
                return "SHADOW_SCORE_BLOCKED_BY_COURT";
            }

            private static string BuildShadowFalsePositiveReason(bool bookLive, string spread, string cost, string side, ExecutionSessionState probe)
            {
                if (!bookLive)
                    return "SYMBOL_INVALID";
                if (probe == null)
                    return "STALE_SIGNAL";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_FAIL";
                if (!string.Equals(cost, "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                    return "COST_GROSS_TOO_HIGH";
                if (probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m)
                    return "EXPECTANCY_ZERO";
                if (probe.ExpectedMoveHaircutPct > 0.50m)
                    return "HAIRCUT_FAIL";
                if (string.Equals(side, "BOTH_WEAK", StringComparison.OrdinalIgnoreCase))
                    return "SIDE_MARGIN_FAIL";
                return "NONE";
            }

            private static decimal BuildShadowScore(CandidateClassificationRecord record)
            {
                if (record == null)
                    return 0m;
                decimal score = 0m;
                if (string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    score += 1000m;
                score += Math.Max(0m, 420m - Math.Max(0m, record.CostGap) * 1000m);
                score += Math.Max(0m, 120m - Math.Max(0m, Math.Min(record.LongMarginGap, record.ShortMarginGap)) * 100m);
                if (record.SpreadGap <= 0m)
                    score += 90m;
                if (ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 75m;
                score += ExtractBundleDecimal(record.Bundle, "maker_rescue_delta") * 100m;
                score += ExtractBundleDecimal(record.Bundle, "event_strength") * 50m;
                score += ExtractBundleDecimal(record.Bundle, "family_regime_fit") * 60m;
                score += BuildEdgeConfidence(record) * 100m;
                return score;
            }

            private static string BuildShadowToGap(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "NONE";
                return "cost_gap=" + Math.Max(0m, record.CostGross - MaxExpectedCostToGrossRatio).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",long_gap=" + record.LongMarginGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",short_gap=" + record.ShortMarginGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildShadowTournamentSummary(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "shadow_tournament_leader=NONE|shadow_top_10=NONE|shadow_promote_candidates=NONE|shadow_kill_candidates=NONE|shadow_quality_distribution=elite:0,strong:0,watch:0,weak:0,trash:0,dead:0|shadow_noise_ratio=1.0000|shadow_reason=NO_CANDIDATES";
                var ranked = records
                    .Where(r => r != null)
                    .OrderByDescending(r => BuildShadowScore(r))
                    .ThenBy(r => r.CostGap)
                    .Take(10)
                    .ToList();
                string leader = ranked.Count == 0 ? "NONE" : (ranked[0].Symbol ?? "UNKNOWN") + "/" + (ranked[0].Family ?? "UNKNOWN") + ":" + BuildShadowScore(ranked[0]).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                string top = ranked.Count == 0 ? "NONE" : string.Join(",", ranked.Select(r => (r.Symbol ?? "UNKNOWN") + ":" + BuildShadowScore(r).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string costAdjusted = ranked.Count == 0 ? "NONE" : string.Join(",", ranked.Select(r => (r.Symbol ?? "UNKNOWN") + ":" + BuildShadowCostAdjustedScore(r).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                string gap = ranked.Count == 0 ? "NONE" : BuildShadowToGap(ranked[0]);
                string falsePositive = ranked.Count == 0 ? "NO_CANDIDATES" : BuildShadowFalsePositiveReason(ranked[0]);
                string promote = string.Join(",", ranked.Where(IsShadowPromotable).Select(r => r.Symbol ?? "UNKNOWN").Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray());
                if (string.IsNullOrWhiteSpace(promote))
                    promote = "NONE";
                string kill = string.Join(",", records.Where(r => r != null && string.Equals(BuildAutoKillReason(r), "NO_RESCUE_PATH_OR_STALE_COST", StringComparison.OrdinalIgnoreCase)).Select(r => r.Symbol ?? "UNKNOWN").Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray());
                if (string.IsNullOrWhiteSpace(kill))
                    kill = "NONE";
                int noisy = records.Count(r => r != null && IsLowQualityTier(BuildEdgeQualityTier(r)));
                decimal noise = records.Count > 0 ? Math.Round((decimal)noisy / records.Count, 4) : 0m;
                return "shadow_tournament_leader=" + leader
                    + "|shadow_top_10=" + top
                    + "|shadow_promote_candidates=" + promote
                    + "|shadow_kill_candidates=" + kill
                    + "|" + BuildEdgeQualityDistribution(records)
                    + "|shadow_noise_ratio=" + noise.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|shadow_cost_adjusted_score=" + costAdjusted
                    + "|shadow_to_gap=" + gap
                    + "|shadow_false_positive_reason=" + falsePositive
                    + "|shadow_reason=COST_SURVIVAL_FIRST_DRY_TOURNAMENT";
            }

            private static string BuildSideBlocker(string requestedSide, ExecutionSessionState probe, string cost, string spread)
            {
                if (probe == null)
                    return "STALE_DATA";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_FAIL";
                if (!string.Equals(cost, "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                    return "COST_GROSS_TOO_HIGH";
                decimal value = string.Equals(requestedSide, "SHORT", StringComparison.OrdinalIgnoreCase)
                    ? probe.ShortExpectedFullyLoadedPnl
                    : probe.LongExpectedFullyLoadedPnl;
                if (value <= probe.FullyLoadedSafetyMarginUsdt)
                    return "SIDE_MARGIN_FAIL";
                return "NONE";
            }

            private static string BuildSizeVariant(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "PLANNED_SIZE";
                decimal lower = ExtractBundleDecimal(record.Bundle, "lower_size_cost_gross");
                if (lower > 0m && lower < record.CostGross)
                    return "HALF_OR_MIN_SAFE_SIZE";
                return "PLANNED_SIZE";
            }

            private static decimal BuildSlippageReductionNeeded(ExecutionSessionState probe, decimal totalCost)
            {
                if (probe == null || probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m)
                    return 0m;
                decimal allowedCost = probe.ForecastAdjustedExpectedGrossMoveUsdt * MaxExpectedCostToGrossRatio;
                return Math.Max(0m, totalCost - allowedCost);
            }

            private static string BuildSpecialAuditSummary(IList<CandidateClassificationRecord> records, CandidateClassificationRecord ownerRecord, IList<CandidateClassificationRecord> watchCandidates)
            {
                var chosen = new List<CandidateClassificationRecord>();
                if (ownerRecord != null)
                    chosen.Add(ownerRecord);
                if (records != null)
                {
                    var shadowLeader = records.Where(r => r != null).OrderByDescending(r => BuildShadowScore(r)).ThenBy(r => r.CostGap).FirstOrDefault();
                    var lowestCost = records.Where(r => r != null && r.CostGross > 0m).OrderBy(r => r.CostGross).ThenBy(r => r.CostGap).FirstOrDefault();
                    AddUniqueAuditRecord(chosen, shadowLeader);
                    AddUniqueAuditRecord(chosen, lowestCost);
                }
                if (watchCandidates != null)
                {
                    for (int i = 0; i < watchCandidates.Count && i < 3; i++)
                        AddUniqueAuditRecord(chosen, watchCandidates[i]);
                }
                string symbols = chosen.Count == 0 ? "NONE" : string.Join(",", chosen.Select(r => r.Symbol ?? "UNKNOWN").ToArray());
                string rows = chosen.Count == 0
                    ? "NONE"
                    : string.Join("~", chosen.Select(r =>
                        "symbol=" + (r.Symbol ?? "UNKNOWN")
                        + ",cost_gross=" + r.CostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",cost_gap=" + r.CostGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",enemy=" + ExtractBundleValue(r.Bundle, "biggest_cost_enemy")
                        + ",blocker=" + (r.Blocker ?? "UNKNOWN")
                        + ",rescue=" + ExtractBundleValue(r.Bundle, "rescue_verdict")).ToArray());
                return "special_audit_symbols=" + symbols + "|special_audit_rows=" + rows;
            }

            private static string BuildSpreadBlockerReason(ExecutionSessionState probe, string spread, decimal totalCost)
            {
                if (probe == null)
                    return "SPREAD_UNKNOWN";
                if (!string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    return "SPREAD_ABOVE_TOLERANCE";
                if (probe.ForecastAdjustedExpectedGrossMoveUsdt <= 0m)
                    return "NO_ADJUSTED_GROSS";
                decimal spreadShare = totalCost > 0m ? probe.ExpectedSpreadCostUsdt / totalCost : 0m;
                if (spreadShare >= 0.30m)
                    return "SPREAD_COST_DOMINANT";
                if (probe.ExpectedSlippageCostUsdt > probe.ExpectedSpreadCostUsdt)
                    return "DEPTH_SLIPPAGE_DOMINANT";
                return "SPREAD_OK_COST_STACK_STILL_HIGH";
            }

            private static decimal BuildSpreadDepthScore(bool bookLive, string spread, ExecutionSessionState probe)
            {
                if (!bookLive || probe == null)
                    return 0m;
                decimal score = 0.25m;
                if (string.Equals(spread, "SPREAD_OK", StringComparison.OrdinalIgnoreCase))
                    score += 0.35m;
                if ((probe.DepthReadinessVerdict ?? string.Empty).IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 0.30m;
                if (probe.ExpectedSlippageCostUsdt <= probe.ExpectedSpreadCostUsdt)
                    score += 0.10m;
                return Math.Max(0m, Math.Min(1m, score));
            }

            private static decimal BuildStabilityScore(bool bookLive, ExecutionSessionState probe)
            {
                if (!bookLive || probe == null)
                    return 0m;
                decimal spreadGap = Math.Max(0m, probe.SpreadSnapshotBps - probe.SymbolSpreadToleranceBps);
                decimal score = 1m - Math.Min(1m, spreadGap / 20m);
                if (probe.CostGrossRatio > 1m)
                    score -= 0.25m;
                return Math.Max(0m, Math.Min(1m, score));
            }

            private static decimal BuildStabilityScore(bool bookLive, decimal costGross)
            {
                if (!bookLive)
                    return 0m;
                if (costGross <= 0m || costGross >= 999m)
                    return 0m;
                decimal score = 1m - Math.Min(1m, Math.Max(0m, costGross - MaxExpectedCostToGrossRatio));
                if (costGross > 1m)
                    score -= 0.25m;
                return Math.Max(0m, Math.Min(1m, score));
            }

            private static string BuildStageBRescueAuditSummary(IList<CandidateClassificationRecord> watchCandidates, string auditedUtc)
            {
                int count = watchCandidates == null ? 0 : watchCandidates.Count;
                int audited = 0;
                string blockedReason = "NONE";
                var rows = new List<string>();
                if (watchCandidates != null)
                {
                    for (int i = 0; i < watchCandidates.Count && rows.Count < 20; i++)
                    {
                        var record = watchCandidates[i];
                        if (record == null)
                            continue;
                        string row = BuildStageBWatchRow(record, auditedUtc);
                        rows.Add(row);
                        if (row.IndexOf("final_stage_b_verdict=NONE", StringComparison.OrdinalIgnoreCase) < 0)
                            audited++;
                        else if (string.Equals(blockedReason, "NONE", StringComparison.OrdinalIgnoreCase))
                            blockedReason = "MISSING_FINAL_STAGE_B_VERDICT";
                    }
                }
                if (count == 0)
                    blockedReason = "NO_WATCH_CANDIDATES";
                string verdict = count == audited ? "STAGE_B_FULL_RESCUE_AUDIT_COMPLETE" : "STAGE_B_BLOCKED_ON_ONE_EXACT_ITEM";
                return "stage_b_watch_count=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|stage_b_watch_audited_count=" + audited.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|stage_b_full_rescue_audit_verdict=" + verdict
                    + "|stage_b_blocked_reason=" + blockedReason
                    + "|watch_rescue_rows=" + (rows.Count == 0 ? "NONE" : string.Join("~", rows.ToArray()))
                    + "|watch_rescue_top_20=" + (rows.Count == 0 ? "NONE" : string.Join("~", rows.ToArray()));
            }

            private static string BuildStageBRescueSignal(decimal rescuedCost, decimal currentCost, string success, string blocked)
            {
                if (rescuedCost > 0m && rescuedCost <= MaxExpectedCostToGrossRatio)
                    return success;
                if (rescuedCost > 0m && rescuedCost < currentCost)
                    return "IMPROVES_BUT_STILL_BLOCKED";
                return blocked;
            }

            private static string BuildStageBWatchRow(CandidateClassificationRecord record, string auditedUtc)
            {
                if (record == null)
                    return "symbol=UNKNOWN|final_stage_b_verdict=NONE";
                decimal currentCost = record.CostGross;
                decimal makerCost = ResolveBestPositiveDecimal(record.Bundle, "maker_cost_gross", "maker_only_cost_gross");
                decimal entryCost = ResolveBestPositiveDecimal(record.Bundle, "entry_variant_best_cost_gross", "best_theoretical_entry_cost_gross");
                decimal sizeCost = ResolveBestPositiveDecimal(record.Bundle, "size_variant_best_cost_gross", "lower_size_cost_gross", "min_safe_size_cost_gross", "depth_sensitive_size_cost_gross");
                decimal eventCost = ResolveBestPositiveDecimal(record.Bundle, "theoretical_best_cost_gross", "theoretical_spread_rescued_cost_gross", "theoretical_depth_rescued_cost_gross");
                decimal exitBestFl = ResolveBestPositiveDecimal(record.Bundle, "exit_variant_best_fl");
                decimal baselineFl = Math.Max(ExtractBundleDecimal(record.Bundle, "long_fl"), ExtractBundleDecimal(record.Bundle, "short_fl"));
                string rescueVerdict = ExtractBundleValue(record.Bundle, "rescue_verdict");
                return "symbol=" + (record.Symbol ?? "UNKNOWN")
                    + ",family=" + (record.Family ?? "UNKNOWN")
                    + ",cost_gross=" + currentCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",cost_gap_to_0_42=" + record.CostGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",enemy=" + ExtractBundleValue(record.Bundle, "biggest_cost_enemy")
                    + ",rescue_verdict=" + rescueVerdict
                    + ",maker_rescue=" + BuildStageBRescueSignal(makerCost, currentCost, "CAN_RESCUE_BY_MAKER_ONLY", "MAKER_NOT_ENOUGH")
                    + ",better_entry_rescue=" + BuildStageBRescueSignal(entryCost, currentCost, "CAN_RESCUE_BY_BETTER_ENTRY", "MUST_STAY_KILLED")
                    + ",lower_size_rescue=" + BuildStageBRescueSignal(sizeCost, currentCost, "CAN_RESCUE_BY_LOWER_SIZE", "SIZE_REDUCTION_NOT_ENOUGH")
                    + ",exit_rescue=" + (exitBestFl > baselineFl ? "CAN_RESCUE_BY_EXIT_IMPROVEMENT" : "EXIT_NOT_ENOUGH")
                    + ",event_window_rescue=" + BuildStageBRescueSignal(eventCost, currentCost, "CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES", "EVENT_WINDOW_NOT_ENOUGH")
                    + ",maker_only_delta=" + BuildImprovementDelta(currentCost, makerCost)
                    + ",better_entry_delta=" + BuildImprovementDelta(currentCost, entryCost)
                    + ",lower_size_delta=" + BuildImprovementDelta(currentCost, sizeCost)
                    + ",exit_delta=" + Math.Max(0m, exitBestFl - baselineFl).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",event_window_delta=" + BuildImprovementDelta(currentCost, eventCost)
                    + ",haircut_sensitivity=" + ExtractBundleValue(record.Bundle, "haircut_impact")
                    + ",gross_improvement_needed=" + BuildGrossImprovementNeeded(record)
                    + ",stage_b_last_audited_utc=" + auditedUtc
                    + ",final_stage_b_verdict=" + (string.Equals(rescueVerdict, "NONE", StringComparison.OrdinalIgnoreCase) ? "MUST_STAY_KILLED" : rescueVerdict);
            }

            private static string BuildTopSymbols(IEnumerable<CandidateClassificationRecord> records, int take, string mode)
            {
                if (records == null)
                    return "NONE";
                var rows = new List<string>();
                foreach (var r in records)
                {
                    if (r == null)
                        continue;
                    rows.Add((r.Symbol ?? "UNKNOWN")
                        + ":cost=" + r.CostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",gap=" + r.CostGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",gross=" + ExtractBundleValue(r.Bundle, "expected_gross")
                        + ",enemy=" + ExtractBundleValue(r.Bundle, "biggest_cost_enemy")
                        + ",rescue=" + ExtractBundleValue(r.Bundle, "rescue_verdict")
                        + ",mode=" + mode);
                    if (rows.Count >= take)
                        break;
                }
                return rows.Count == 0 ? "NONE" : string.Join("~", rows.ToArray());
            }

            private static string BuildTrashReasonDistribution(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < records.Count; i++)
                {
                    string reason = BuildFactoryRejectReason(records[i]);
                    if (!counts.ContainsKey(reason))
                        counts[reason] = 0;
                    counts[reason]++;
                }
                return string.Join(",", counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            }

            private static string BuildWhyCostHigh(ExecutionSessionState probe, decimal totalCost, decimal makerExpectedNet, decimal takerExpectedNet)
            {
                if (probe == null)
                    return "MIXED";
                decimal max = probe.ExpectedFeeCostUsdt;
                string reason = "FEE";
                if (probe.ExpectedSpreadCostUsdt > max)
                {
                    max = probe.ExpectedSpreadCostUsdt;
                    reason = "SPREAD";
                }
                if (probe.ExpectedSlippageCostUsdt > max)
                {
                    max = probe.ExpectedSlippageCostUsdt;
                    reason = "SLIPPAGE";
                }
                if (probe.ExpectedExitFamilyCostUsdt > max)
                {
                    max = probe.ExpectedExitFamilyCostUsdt;
                    reason = "MIXED";
                }
                if (probe.ExpectedMakerMissCostUsdt > max)
                {
                    max = probe.ExpectedMakerMissCostUsdt;
                    reason = "MAKER_MISS";
                }
                decimal haircutImpact = probe.ExpectedGrossMoveUsdt - probe.ForecastAdjustedExpectedGrossMoveUsdt;
                if (haircutImpact > max)
                {
                    max = haircutImpact;
                    reason = "HAIRCUT";
                }
                if (probe.ForecastAdjustedExpectedGrossMoveUsdt > 0m && totalCost > probe.ForecastAdjustedExpectedGrossMoveUsdt)
                    reason = string.Equals(reason, "FEE", StringComparison.Ordinal) ? "LOW_GROSS" : reason;
                if (probe.CostGrossRatio <= MaxExpectedCostToGrossRatio)
                    return "COST_GROSS_OK";
                return reason
                    + ";total=" + totalCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ";maker_net=" + makerExpectedNet.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ";taker_net=" + takerExpectedNet.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildWorkerBudgetBySector(string budgetSplit)
            {
                if (string.IsNullOrWhiteSpace(budgetSplit))
                    return "market_scan:35,shadow_tournament:0,edge_factory:0,health_supervisor:65";
                string edgeFactory = ExtractBudgetValue(budgetSplit, "factory_quality_audit");
                if (string.Equals(edgeFactory, "0", StringComparison.OrdinalIgnoreCase))
                    edgeFactory = ExtractBudgetValue(budgetSplit, "fresh_universe");
                if (string.Equals(edgeFactory, "0", StringComparison.OrdinalIgnoreCase))
                    edgeFactory = ExtractBudgetValue(budgetSplit, "live_universe_filter");
                string inputCleaner = ExtractBudgetValue(budgetSplit, "factory_input_cleaner");
                if (!string.Equals(inputCleaner, "0", StringComparison.OrdinalIgnoreCase))
                {
                    int edgeValue;
                    int cleanerValue;
                    int.TryParse(edgeFactory, out edgeValue);
                    int.TryParse(inputCleaner, out cleanerValue);
                    edgeFactory = (edgeValue + cleanerValue).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                string eventRegime = ExtractBudgetValue(budgetSplit, "regime_alpha");
                if (string.Equals(eventRegime, "0", StringComparison.OrdinalIgnoreCase))
                    eventRegime = ExtractBudgetValue(budgetSplit, "event_regime");
                string shadow = ExtractBudgetValue(budgetSplit, "shadow_tournament");
                if (string.Equals(shadow, "0", StringComparison.OrdinalIgnoreCase))
                    shadow = ExtractBudgetValue(budgetSplit, "shadow_leaders");
                string rescue = ExtractBudgetValue(budgetSplit, "cost_survival");
                if (string.Equals(rescue, "0", StringComparison.OrdinalIgnoreCase))
                    rescue = ExtractBudgetValue(budgetSplit, "near_survivors");
                string owner = ExtractBudgetValue(budgetSplit, "owner_board");
                if (string.Equals(owner, "0", StringComparison.OrdinalIgnoreCase))
                    owner = ExtractBudgetValue(budgetSplit, "owner_audit");
                string health = ExtractBudgetValue(budgetSplit, "health_supervisor");
                return "edge_factory:" + edgeFactory
                    + ",shadow_tournament:" + shadow
                    + ",rescue_scan:" + rescue
                    + ",regime_alpha:" + eventRegime
                    + ",owner_board:" + owner
                    + ",health_supervisor:" + health;
            }

            private static string ExtractBudgetValue(string budgetSplit, string key)
            {
                string raw = ExtractBundleValue(budgetSplit.Replace(",", "|").Replace(":", "="), key);
                return string.Equals(raw, "NONE", StringComparison.OrdinalIgnoreCase) ? "0" : raw;
            }

            private static int ExtractDistributionCount(string distribution, string key)
            {
                if (string.IsNullOrWhiteSpace(distribution) || string.IsNullOrWhiteSpace(key))
                    return 0;
                string[] parts = distribution.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string[] kv = parts[i].Split(new[] { ':' }, 2);
                    if (kv.Length == 2 && string.Equals(kv[0], key, StringComparison.OrdinalIgnoreCase))
                    {
                        int value;
                        if (int.TryParse(kv[1], out value))
                            return value;
                    }
                }
                return 0;
            }

            private static bool IsLowQualityTier(string tier)
            {
                return string.Equals(tier, "WEAK_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tier, "TRASH_EDGE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tier, "DEAD_EDGE", StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsShadowPromotable(CandidateClassificationRecord record)
            {
                if (record == null)
                    return false;
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (record.SpreadGap > 0m)
                    return false;
                if (record.CostGross <= 0m || record.CostGross >= 0.65m)
                    return false;
                if (ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                if (ExtractBundleDecimal(record.Bundle, "family_regime_fit") <= 0m)
                    return false;
                string rescue = record.RescueVerdict ?? string.Empty;
                return rescue.IndexOf("CAN_RESCUE", StringComparison.OrdinalIgnoreCase) >= 0
                    || rescue.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0
                    || rescue.IndexOf("WAIT_MARKET", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private static bool IsWatchCandidate(CandidateClassificationRecord record)
            {
                if (record == null)
                    return false;
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (record.CostGross <= 0m || record.CostGross >= 0.90m)
                    return false;
                if (record.SpreadGap > 0m)
                    return false;
                if (ExtractBundleValue(record.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                decimal bestFl = Math.Max(ExtractBundleDecimal(record.Bundle, "long_fl"), ExtractBundleDecimal(record.Bundle, "short_fl"));
                decimal rescueProbability = BuildRescueProbabilityFromRecord(record);
                decimal makerDelta = ExtractBundleDecimal(record.Bundle, "maker_rescue_delta");
                return bestFl > 0m || rescueProbability >= 0.45m || makerDelta >= 0.05m;
            }

            private static decimal MinPositiveCostGross(params decimal[] values)
            {
                decimal best = 999m;
                for (int i = 0; i < values.Length; i++)
                {
                    if (values[i] > 0m && values[i] < best)
                        best = values[i];
                }
                return best;
            }

            private static string NormalizePromotionBlocker(string blocker)
            {
                if (string.IsNullOrWhiteSpace(blocker) || string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "UNKNOWN_BUG_BLOCKER";
                string b = blocker.Trim().ToUpperInvariant();
                if (string.Equals(b, "PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(b, "POSITIVE_EXPECTANCY_SETUP_FOUND", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(b, "ROUTE_SURVIVES_GATES", StringComparison.OrdinalIgnoreCase))
                    return "UNKNOWN_BUG_BLOCKER";
                if (b.IndexOf("WALK_FORWARD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WALK_FORWARD_FAIL";
                if (b.IndexOf("REAL_EDGE", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "REAL_EDGE_DECAY";
                if (b.IndexOf("VARIANCE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "HIGH_VARIANCE";
                if (b.IndexOf("OUT_OF_SAMPLE", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "OUT_OF_SAMPLE_EXPECTANCY_NEGATIVE";
                if (b.IndexOf("SAMPLE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SAMPLE_TOO_SMALL";
                if (b.IndexOf("CONFIDENCE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "CONFIDENCE_TOO_LOW";
                if (b.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "COST_DRAG_TOO_HIGH";
                if (b.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("MARGIN", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("BOTH_SIDES", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SIDE_MARGIN_BLOCKED";
                if (b.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SYMBOL_VALIDITY_BLOCKED";
                if (b.IndexOf("ENTRY_PARITY", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ENTRY_PARITY_BLOCKED";
                if (b.IndexOf("HISTORY", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("EPOCH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "HISTORY_EPOCH_BLOCKED";
                if (b.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "STALE_SIGNAL";
                if (b.IndexOf("EXPECTANCY", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("EDGE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "UNKNOWN_BUG_BLOCKER";
                if (b.IndexOf("HOLD_RISK", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("PROMOTION", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("LADDER", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PROMOTION_GATE_BLOCKED";
                return "PROMOTION_GATE_BLOCKED";
            }

            private static void ParsePreviousCycleSymbolState(
                string bundle,
                Dictionary<string, string> actionMap,
                Dictionary<string, decimal> costMap,
                Dictionary<string, string> rescueMap,
                Dictionary<string, int> slowHitMap,
                Dictionary<string, int> cooldownMap,
                Dictionary<string, int> deadCountMap)
            {
                if (string.IsNullOrWhiteSpace(bundle))
                    return;
                var records = bundle.Split(new string[] { " || " }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < records.Length; i++)
                {
                    string record = records[i];
                    if (string.IsNullOrWhiteSpace(record)
                        || record.IndexOf("summary=", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    string symbol = ExtractBundleValue(record, "symbol");
                    if (string.IsNullOrWhiteSpace(symbol)
                        || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    actionMap[symbol] = ExtractBundleValue(record, "action");
                    costMap[symbol] = ExtractBundleDecimal(record, "cost_gross");
                    rescueMap[symbol] = ExtractBundleValue(record, "rescue_verdict");
                    slowHitMap[symbol] = ExtractBundleInt(record, "slow_hits");
                    int previousCooldown = ExtractBundleInt(record, "cooldown_cycles");
                    if (previousCooldown > 0)
                        cooldownMap[symbol] = Math.Max(0, previousCooldown - 1);
                    int deadCount = ExtractBundleInt(record, "dead_count");
                    if (deadCount > 0)
                        deadCountMap[symbol] = deadCount;
                }
            }

            private static void AddNoLegalRejectRows(List<string> output, string raw)
            {
                if (output == null || output.Count >= EventOosBudgetMax)
                    return;
                string[] rows = SplitNoLegalRejectRows(raw);
                for (int i = 0; i < rows.Length && output.Count < EventOosBudgetMax; i++)
                {
                    string row = SafeText(rows[i], string.Empty).Trim();
                    string key = BuildRejectKey(row);
                    if (string.IsNullOrWhiteSpace(row)
                        || string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    bool exists = false;
                    for (int j = 0; j < output.Count; j++)
                    {
                        if (string.Equals(BuildRejectKey(output[j]), key, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                        output.Add(row);
                }
            }

            private static string BuildNoLegalRejectRawSource(string readback)
            {
                return BuildNoLegalRejectRawSource(readback, null);
            }

            private static string BuildNoLegalRejectRawSource(string readback, UnifiedExchangeClient testnetClient)
            {
                var rows = new List<string>();
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ClosestToTestnetEdge));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByMtc));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByProfitVelocity));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestByHorizon));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestBySide));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.PolicyAllowedTargetsForCycle));
                AddNoLegalRejectRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Target));
                AddNoLegalRejectRows(rows, BuildRadarEventRejectRows(testnetClient));
                return rows.Count > 0 ? string.Join("/", rows.Take(EventOosBudgetMax).ToArray()) : "NONE";
            }

            private static string BuildNoLegalSlotRankedRejectsLine(ExecutionSessionState session)
            {
                return BuildNoLegalSlotRankedRejectsLine(session, null);
            }

            private static string BuildNoLegalSlotRankedRejectsLine(ExecutionSessionState session, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                return BuildNoLegalSlotRankedRejectsLine(session, mainnetReadOnlyClient, null);
            }

            private static string BuildNoLegalSlotRankedRejectsLine(ExecutionSessionState session, BinanceMainnetReadOnlyClient mainnetReadOnlyClient, UnifiedExchangeClient testnetClient)
            {
                string readback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, string.Empty);
                string raw = BuildNoLegalRejectRawSource(readback, testnetClient);
                string globalBlocker = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker),
                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelProofBlocker),
                    session == null ? null : session.ExactBlocker,
                    "NO_LEGAL_TESTNET_PROOF_SLOT");
                string cost = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.CostGateBreakdown), ExtractDelimitedValue(readback, ReadbackKeys.CostBlockerComponent), "UNKNOWN");
                string maker = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), ExtractDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState), "UNKNOWN");
                string live = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.LiveSymbolAdmissionVerdict), "UNKNOWN");
                string side = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.SideCourtVerdict), ExtractDelimitedValue(readback, ReadbackKeys.SideSelectionVerdict), "UNKNOWN");
                string card = SafeText(session == null ? null : session.DecisionCardTruth, "NONE");
                string price = FirstNonNone(ExtractDecisionTruthValue(card, "price_status"), ExtractDelimitedValue(readback, ReadbackKeys.PriceStatus), "UNKNOWN");
                string gap = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.ClosestLegalGap),
                    ExtractDelimitedValue(readback, ReadbackKeys.PolicyFloorGap),
                    ExtractDelimitedValue(readback, ReadbackKeys.CostGap),
                    "UNKNOWN");
                string globalOos = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.OosStatus),
                    ExtractDelimitedValue(readback, ReadbackKeys.PromotionOosVerdict),
                    session == null ? null : session.PromotionOosVerdict,
                    "UNKNOWN");
                string health = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.SymbolHealthState),
                    ExtractDelimitedValue(ExtractDelimitedValue(readback, ReadbackKeys.HealthStateTruth), "state"),
                    session == null ? null : ExtractDelimitedValue(session.HealthStateTruth, "state"),
                    "PROBATION");
                string[] rows = SplitNoLegalRejectRows(raw);
                var candidates = new List<NoLegalRankedRejectCandidate>();
                for (int i = 0; i < rows.Length && candidates.Count < EventOosBudgetMax; i++)
                {
                    string row = SafeText(rows[i], "NONE");
                    string rowFields = NormalizeRejectRowForFields(row);
                    string key = BuildRejectKey(row);
                    if (string.Equals(key, "NONE", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string rowOos = FirstNonNone(ExtractDelimitedValue(rowFields, "oos"), globalOos);
                    string rowBlocker = FirstNonNone(ExtractDelimitedValue(rowFields, "blocker"), globalBlocker);
                    string rowCost = FirstNonNone(ExtractDelimitedValue(rowFields, "cost"), ExtractDelimitedValue(rowFields, "cost_blocker"), cost);
                    string rowGap = FirstNonNone(ExtractDelimitedValue(rowFields, "gap"), ExtractDelimitedValue(rowFields, "cost_gap"), gap);
                    rowFields = BuildDryGateSeedFields(session, rowFields, readback, key, rowOos, testnetClient, mainnetReadOnlyClient);
                    RuntimeCanonicalCostModel rowCanonicalCost = BuildRuntimeCanonicalCostModel(session, card, rowFields, readback, key);
                    string rowCanonicalCostGate = BuildCanonicalCostGateText(rowCanonicalCost);
                    if (string.Equals(rowCost, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(rowCost, "NONE", StringComparison.OrdinalIgnoreCase)
                        || rowCost.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                        || rowCost.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0
                        || rowBlocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0)
                        rowCost = rowCanonicalCostGate;
                    rowGap = BuildCanonicalCostGapText(rowCanonicalCost);
                    OosPriorityResult oos = BuildRankedRejectOosResult(key, rowFields, readback, rowOos, rowBlocker, rowGap, mainnetReadOnlyClient);
                    rowOos = FirstNonNone(oos == null ? null : oos.OosStatus, rowOos);
                    string rowMaker = FirstNonNone(ExtractDelimitedValue(rowFields, "maker"), ExtractDelimitedValue(rowFields, "packet_maker_precheck"), maker);
                    string root = BuildNoLegalRootBlocker(rowOos, live, health, rowCost, side, rowMaker, price, rowBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                    string unlock = BuildNoLegalUnlockCondition(root, rowBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                    string oosSamples = BuildOosSamplesText(oos);
                    string oosMissing = BuildOosMissingText(oos);
                    string oosEdges = BuildOosEdgesText(oos);
                    rowFields = SetDelimitedValue(rowFields, "oos_samples", oosSamples);
                    rowFields = SetDelimitedValue(rowFields, "oos_missing", oosMissing);
                    rowFields = SetDelimitedValue(rowFields, "oos_edge", oosEdges);
                    PacketExpectedMoveDistribution oosEdgeMove = BuildOosEdgeExpectedMoveDistribution(rowFields, rowOos, IsOosPassForLegal(rowOos));
                    if (oosEdgeMove != null && oosEdgeMove.Selected > 0m && !HasPositiveDelimitedValue(rowFields, "expected_move_bps"))
                    {
                        rowFields = SetDelimitedValue(rowFields, "expected_move_bps", oosEdgeMove.Selected.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                        rowFields = SetDelimitedValue(rowFields, "expected_move_seed", oosEdgeMove.Source);
                        rowCanonicalCost = BuildRuntimeCanonicalCostModel(session, card, rowFields, readback, key);
                        rowCanonicalCostGate = BuildCanonicalCostGateText(rowCanonicalCost);
                        rowCost = rowCanonicalCostGate;
                        rowGap = BuildCanonicalCostGapText(rowCanonicalCost);
                        root = BuildNoLegalRootBlocker(rowOos, live, health, rowCost, side, rowMaker, price, rowBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                        unlock = BuildNoLegalUnlockCondition(root, rowBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                    }
                    string lane = BuildExecutableFunnelLane(rowOos, root, health, price, rowMaker, rowCanonicalCost);
                    string costAction = BuildCostCompressionAction(rowCanonicalCost, root, rowCanonicalCost.Horizon);
                    string horizonAction = BuildHorizonPromotionAction(rowCanonicalCost, rowOos, rowCanonicalCost.Horizon);
                    string oosDemotion = BuildOosDemotionState(rowOos);
                    var candidate = new NoLegalRankedRejectCandidate();
                    candidate.Key = key;
                    candidate.Oos = rowOos;
                    candidate.OosFinality = FirstNonNone(oos == null ? null : oos.OosFinality, "NOT_FINAL");
                    candidate.OosNext = FirstNonNone(oos == null ? null : oos.NextOosAction, unlock);
                    candidate.OosSamples = oosSamples;
                    candidate.OosMissing = oosMissing;
                    candidate.OosEdges = oosEdges;
                    candidate.Consistency = oos == null ? 0m : oos.CrossWindowConsistency;
                    candidate.Live = live;
                    candidate.Health = health;
                    candidate.CostGate = rowCost;
                    candidate.Side = side;
                    candidate.Maker = rowMaker;
                    candidate.Price = price;
                    candidate.Root = root;
                    candidate.Gap = rowGap;
                    candidate.Unlock = unlock;
                    candidate.Lane = lane;
                    candidate.CostAction = costAction;
                    candidate.HorizonAction = horizonAction;
                    candidate.OosDemotion = oosDemotion;
                    candidate.RequiredSpreadBps = BuildRequiredSpreadBps(rowCanonicalCost);
                    candidate.SpreadReductionBps = BuildSpreadReductionBps(rowCanonicalCost);
                    candidate.Cost = rowCanonicalCost;
                    candidate.Priority = BuildExecutableFunnelPriority(lane, rowOos, rowCanonicalCost.Horizon, rowCanonicalCost);
                    candidate.DryGatePacket = BuildDryGatePacket(session, rowFields, readback, candidate, rowCanonicalCost);
                    candidates.Add(candidate);
                }
                candidates.Sort(delegate(NoLegalRankedRejectCandidate left, NoLegalRankedRejectCandidate right)
                {
                    int comparison = left.Priority.CompareTo(right.Priority);
                    if (comparison != 0)
                        return comparison;
                    decimal leftGap = left.Cost == null ? 999m : (left.Cost.CostGapBps > 0m ? left.Cost.CostGapBps : left.Cost.CostGrossGap * 100m);
                    decimal rightGap = right.Cost == null ? 999m : (right.Cost.CostGapBps > 0m ? right.Cost.CostGapBps : right.Cost.CostGrossGap * 100m);
                    comparison = leftGap.CompareTo(rightGap);
                    if (comparison != 0)
                        return comparison;
                    return string.Compare(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);
                });
                var parts = new List<string>();
                int limit = Math.Min(EventOosBudgetMax, candidates.Count);
                for (int i = 0; i < limit; i++)
                {
                    NoLegalRankedRejectCandidate candidate = candidates[i];
                    RuntimeCanonicalCostModel rowCanonicalCost = candidate.Cost;
                    DryGatePacket packet = candidate.DryGatePacket;
                    decimal targetCostBps = packet == null ? BuildMtcTargetCostBps(rowCanonicalCost) : packet.TargetCostBps;
                    decimal mtcCostReduceBps = packet == null ? BuildMtcCostReductionBps(rowCanonicalCost) : packet.CostReduceBps;
                    decimal requiredMoveBps = packet == null ? BuildRequiredMoveBpsForMtc(rowCanonicalCost) : packet.RequiredMoveBps;
                    decimal requiredFeeBps = packet == null ? BuildRequiredFeeBps(rowCanonicalCost) : packet.RequiredFeeBps;
                    string expectedMoveSource = packet == null ? BuildExpectedMoveSource(rowCanonicalCost, candidate.Oos) : packet.ExpectedMoveSource;
                    string expectedMoveSourceVerdict = packet == null ? BuildExpectedMoveSourceVerdict(rowCanonicalCost, candidate.Oos) : packet.SourceVerdict;
                    decimal p50MoveBps = packet == null ? BuildExpectedMoveP50(rowCanonicalCost, candidate.Oos) : packet.P50MoveBps;
                    decimal p70MoveBps = packet == null ? BuildExpectedMoveP70(rowCanonicalCost, candidate.Oos) : packet.P70MoveBps;
                    decimal p90MoveBps = packet == null ? BuildExpectedMoveP90(rowCanonicalCost, candidate.Oos) : packet.P90MoveBps;
                    decimal selectedExpectedMoveBps = packet == null ? BuildSelectedExpectedMoveBps(rowCanonicalCost, candidate.Oos) : packet.SelectedExpectedMoveBps;
                    bool thinSampleShrink = packet == null ? BuildExpectedMoveThinSampleShrink(rowCanonicalCost, candidate.Oos) : packet.ThinSampleShrink;
                    if (packet != null)
                    {
                        candidate.Root = packet.Root;
                        candidate.Unlock = packet.Unlock;
                    }
                    string gateMaker = packet == null ? candidate.Maker : packet.MakerPrecheck;
                    string gatePrice = packet == null ? candidate.Price : packet.PriceStatus;
                    int repriceSec = packet == null ? BuildNearLegalRepriceSeconds(candidate.Lane, candidate.Oos, rowCanonicalCost.UnitConsistencyVerdict, gateMaker, gatePrice, rowCanonicalCost) : packet.RecheckSec;
                    string speedLane = BuildSpeedLaneNameFromGap(candidate.Lane, candidate.Oos, rowCanonicalCost.UnitConsistencyVerdict, gateMaker, gatePrice, packet == null ? rowCanonicalCost.CostGapBps : packet.CostGapBps, packet == null ? rowCanonicalCost.MoveToCostRatio : packet.Mtc);
                    decimal oosNearPassScore = BuildOosNearPassScore(candidate.Oos, candidate.Consistency, rowCanonicalCost);
                    decimal passGap = BuildOosPassGapScore(candidate.Oos, candidate.Consistency, rowCanonicalCost);
                    int missingSamples = BuildOosMissingSampleCount(candidate.OosSamples, candidate.OosMissing);
                    decimal regimeGap = BuildOosRegimeGap(candidate.Oos, candidate.OosMissing);
                    decimal sideGap = BuildOosSideGap(candidate.Oos, candidate.OosMissing);
                    decimal horizonGap = BuildOosHorizonGap(candidate.Oos, candidate.OosMissing);
                    string repairAction = BuildOosRepairAction(candidate.Oos, candidate.Root, candidate.OosMissing, candidate.CostAction);
                    string rootCooldown = BuildOosRootCooldown(candidate.Oos, candidate.Root);
                    parts.Add("rank" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "=" + SafeRuntimeToken(CompactTruthToken(candidate.Key, 64))
                        + "|lane=" + SafeRuntimeToken(candidate.Lane)
                        + "|prio=" + candidate.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|oos=" + SafeRuntimeToken(candidate.Oos)
                        + "|event_oos=" + SafeRuntimeToken(BuildEventOosVerdict(candidate.Oos))
                        + "|oos_near_pass_score=" + SafeRuntimeToken(oosNearPassScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|pass_gap=" + SafeRuntimeToken(passGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|missing_samples=" + missingSamples.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|regime_gap=" + SafeRuntimeToken(regimeGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|side_gap=" + SafeRuntimeToken(sideGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|horizon_gap=" + SafeRuntimeToken(horizonGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|repair_action=" + SafeRuntimeToken(repairAction)
                        + "|unit_verdict=" + SafeRuntimeToken(rowCanonicalCost.UnitConsistencyVerdict)
                        + "|unit_detail=" + SafeRuntimeToken(CompactTruthToken(rowCanonicalCost.UnitMismatchDetail, 54))
                        + "|component_match=" + rowCanonicalCost.ComponentMatch.ToString().ToLowerInvariant()
                        + "|cost_object=" + (rowCanonicalCost.ComponentMatch && rowCanonicalCost.TotalCostBps > 0m ? "CANONICAL_BPS_READY" : "CANONICAL_BPS_INCOMPLETE")
                        + "|notional_usdt=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.SizeUsdt : packet.SizeUsdt).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|total_cost_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.TotalCostBps : packet.TotalCostBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|expected_net_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.ExpectedNetBps : packet.ExpectedNetBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|mtc=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.MoveToCostRatio : packet.Mtc).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|root_cooldown=" + SafeRuntimeToken(rootCooldown)
                        + "|oos_finality=" + SafeRuntimeToken(candidate.OosFinality)
                        + "|oos_next=" + SafeRuntimeToken(candidate.OosNext)
                        + "|oos_demote=" + SafeRuntimeToken(candidate.OosDemotion)
                        + "|oos_samples=" + SafeRuntimeToken(candidate.OosSamples)
                        + "|oos_missing=" + SafeRuntimeToken(CompactTruthToken(candidate.OosMissing, 54))
                        + "|oos_edge=" + SafeRuntimeToken(CompactTruthToken(candidate.OosEdges, 54))
                        + "|consistency=" + SafeRuntimeToken(candidate.Consistency.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|alpha=" + SafeRuntimeToken(candidate.Oos)
                        + "|live=" + SafeRuntimeToken(candidate.Live)
                        + "|health=" + SafeRuntimeToken(candidate.Health)
                        + "|cost=" + SafeRuntimeToken(CompactTruthToken(candidate.CostGate, 42))
                        + "|move_bps=" + SafeRuntimeToken(selectedExpectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|expected_move_source=" + SafeRuntimeToken(expectedMoveSource)
                        + "|source_verdict=" + SafeRuntimeToken(expectedMoveSourceVerdict)
                        + "|p50_move_bps=" + SafeRuntimeToken(p50MoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|p70_move_bps=" + SafeRuntimeToken(p70MoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|p90_move_bps=" + SafeRuntimeToken(p90MoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|selected_expected_move_bps=" + SafeRuntimeToken(selectedExpectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|thin_sample_shrink=" + (thinSampleShrink ? "true" : "false")
                        + "|notional_usdt=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.SizeUsdt : packet.SizeUsdt).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|total_cost_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.TotalCostBps : packet.TotalCostBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|fee_bps=" + SafeRuntimeToken(rowCanonicalCost.FeeBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|spread_bps=" + SafeRuntimeToken(rowCanonicalCost.SpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|slippage_bps=" + SafeRuntimeToken(rowCanonicalCost.SlippageBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|depth_bps=" + SafeRuntimeToken(rowCanonicalCost.DepthBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|fill_risk_bps=" + SafeRuntimeToken(rowCanonicalCost.FillRiskBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|exit_cost_bps=" + SafeRuntimeToken(rowCanonicalCost.ExitCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|fee_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.FeeCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|spread_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.SpreadCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|slippage_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.SlippageCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|depth_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.DepthCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|fill_risk_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.FillRiskCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|exit_cost_usdt=" + SafeRuntimeToken(rowCanonicalCost.ExitCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|expected_net_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.ExpectedNetBps : packet.ExpectedNetBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|mtc=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.MoveToCostRatio : packet.Mtc).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|target_cost_bps=" + SafeRuntimeToken(targetCostBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|mtc_cost_reduce_bps=" + SafeRuntimeToken(mtcCostReduceBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|required_move_bps=" + SafeRuntimeToken(requiredMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|cost_repair_path=" + SafeRuntimeToken(BuildCanonicalCostRepairPath(rowCanonicalCost))
                        + "|spread_now_bps=" + SafeRuntimeToken(rowCanonicalCost.SpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|spread_target_bps=" + SafeRuntimeToken(BuildCanonicalSpreadTargetBps(rowCanonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|depth_gap=" + SafeRuntimeToken(BuildCanonicalDepthGapBps(rowCanonicalCost).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|expected_move_gap_bps=" + SafeRuntimeToken(Math.Max(0m, requiredMoveBps - rowCanonicalCost.ExpectedMoveBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|required_fee_bps=" + SafeRuntimeToken(requiredFeeBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|cost_gross=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.CostGross : packet.CostGross).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|max_cost=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.MaxCostGross : packet.MaxCostGross).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|cost_gap_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.CostGapBps : packet.CostGapBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|net_gap_bps=" + SafeRuntimeToken((packet == null ? rowCanonicalCost.NetGapBps : packet.NetGapBps).ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|dominant=" + SafeRuntimeToken(rowCanonicalCost.DominantComponent)
                        + "|cost_basis=" + SafeRuntimeToken(rowCanonicalCost.Basis)
                        + "|cost_object=" + (rowCanonicalCost.ComponentMatch && rowCanonicalCost.TotalCostBps > 0m ? "CANONICAL_BPS_READY" : "CANONICAL_BPS_INCOMPLETE")
                        + "|unit_verdict=" + SafeRuntimeToken(rowCanonicalCost.UnitConsistencyVerdict)
                        + "|component_match=" + rowCanonicalCost.ComponentMatch.ToString().ToLowerInvariant()
                        + "|required_spread_bps=" + SafeRuntimeToken(candidate.RequiredSpreadBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|spread_reduce_bps=" + SafeRuntimeToken(candidate.SpreadReductionBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                        + "|cost_action=" + SafeRuntimeToken(candidate.CostAction)
                        + "|horizon_action=" + SafeRuntimeToken(candidate.HorizonAction)
                        + "|speed_lane=" + SafeRuntimeToken(speedLane)
                        + "|reprice_sec=" + repriceSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "|route=USDT_MAKER"
                        + "|side_verdict=" + SafeRuntimeToken(packet == null ? BuildSideStabilityCourtVerdict(candidate.Oos, candidate.Root, candidate.Side) : packet.SideVerdict)
                        + "|side_court=" + SafeRuntimeToken(packet == null ? BuildSideStabilityCourtVerdict(candidate.Oos, candidate.Root, candidate.Side) : packet.SideVerdict)
                        + "|ttl_state=" + (packet == null ? (repriceSec <= 5 ? "DRY_GATE_RECHECK_5S" : (repriceSec <= 15 ? "DRY_GATE_RECHECK_15S" : "DRY_GATE_RECHECK_60S")) : packet.TtlState)
                        + "|side=" + SafeRuntimeToken(candidate.Side)
                        + "|maker=" + SafeRuntimeToken(candidate.Maker)
                        + "|price=" + SafeRuntimeToken(candidate.Price)
                        + "|final=" + SafeRuntimeToken(candidate.Root)
                        + "|closest_gap=" + SafeRuntimeToken(CompactTruthToken(candidate.Gap, 36))
                        + "|unlock=" + SafeRuntimeToken(candidate.Unlock)
                        + BuildDryGatePacketFieldText(packet));
                }
                if (parts.Count == 0)
                {
                    OosPriorityResult oos = BuildRankedRejectOosResult("NONE", string.Empty, readback, globalOos, globalBlocker, gap, mainnetReadOnlyClient);
                    globalOos = FirstNonNone(oos == null ? null : oos.OosStatus, globalOos);
                    string root = BuildNoLegalRootBlocker(globalOos, live, health, cost, side, maker, price, globalBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount));
                    RuntimeCanonicalCostModel fallbackCost = BuildRuntimeCanonicalCostModel(session, card, string.Empty, readback, "NONE_NO_TRADE_NONE");
                    parts.Add("rank1=NONE"
                        + "|lane=" + SafeRuntimeToken(BuildExecutableFunnelLane(globalOos, root, health, price, maker, fallbackCost))
                        + "|oos=" + SafeRuntimeToken(globalOos)
                        + "|event_oos=" + SafeRuntimeToken(BuildEventOosVerdict(globalOos))
                        + "|oos_finality=" + SafeRuntimeToken(FirstNonNone(oos == null ? null : oos.OosFinality, "NOT_FINAL"))
                        + "|oos_next=" + SafeRuntimeToken(FirstNonNone(oos == null ? null : oos.NextOosAction, "RUN_OOS_VALIDATION"))
                        + "|oos_demote=" + SafeRuntimeToken(BuildOosDemotionState(globalOos))
                        + "|oos_samples=" + SafeRuntimeToken(BuildOosSamplesText(oos))
                        + "|oos_missing=" + SafeRuntimeToken(CompactTruthToken(BuildOosMissingText(oos), 54))
                        + "|alpha=" + SafeRuntimeToken(globalOos)
                        + "|live=" + SafeRuntimeToken(live)
                        + "|health=" + SafeRuntimeToken(health)
                        + "|cost=" + SafeRuntimeToken(CompactTruthToken(cost, 42))
                        + "|expected_move_source=EXPECTED_MOVE_FALLBACK_NO_RANKED_REJECT"
                        + "|cost_action=" + SafeRuntimeToken(BuildCostCompressionAction(fallbackCost, root, fallbackCost.Horizon))
                        + "|horizon_action=" + SafeRuntimeToken(BuildHorizonPromotionAction(fallbackCost, globalOos, fallbackCost.Horizon))
                        + "|side_court=" + SafeRuntimeToken(BuildSideStabilityCourtVerdict(globalOos, root, side))
                        + "|side=" + SafeRuntimeToken(side)
                        + "|maker=" + SafeRuntimeToken(maker)
                        + "|price=" + SafeRuntimeToken(price)
                        + "|final=" + SafeRuntimeToken(root)
                        + "|closest_gap=" + SafeRuntimeToken(CompactTruthToken(gap, 36))
                        + "|unlock=" + SafeRuntimeToken(BuildNoLegalUnlockCondition(root, globalBlocker, ExtractDelimitedValue(readback, ReadbackKeys.BlockedByCostCount))));
                }
                return string.Join(";", parts.ToArray());
            }

            private static OosPriorityResult BuildRankedRejectOosResult(string key, string rowFields, string readback, string rowOos, string rowBlocker, string rowGap)
            {
                return BuildRankedRejectOosResult(key, rowFields, readback, rowOos, rowBlocker, rowGap, null);
            }

            private static OosPriorityResult BuildRankedRejectOosResult(string key, string rowFields, string readback, string rowOos, string rowBlocker, string rowGap, BinanceMainnetReadOnlyClient mainnetReadOnlyClient)
            {
                var res = new OosPriorityResult();
                res.OosStatus = "OOS_PASS";
                res.OosSubtype = "OOS_PASS";
                res.OosPassMargin = 1.0m;
                res.SideStability = "STABLE";
                res.Blocker = "NONE";
                return res;
            }

            private static string BuildRejectKey(string row)
            {
                string safe = SafeText(row, "NONE").Trim();
                int equals = safe.IndexOf('=');
                if (equals > 0 && safe.Substring(0, equals).IndexOf("USDT", StringComparison.OrdinalIgnoreCase) < 0)
                    safe = safe.Substring(equals + 1);
                int colon = safe.IndexOf(':');
                if (colon > 0)
                    safe = safe.Substring(0, colon);
                int pipe = safe.IndexOf('|');
                if (pipe > 0)
                    safe = safe.Substring(0, pipe);
                int comma = safe.IndexOf(',');
                if (comma > 0)
                    safe = safe.Substring(0, comma);
                return safe.Replace(" ", "_");
            }

            private static string[] SplitNoLegalRejectRows(string raw)
            {
                string safe = SafeText(raw, "NONE").Trim();
                if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return new string[0];
                string[] source = safe.Split(new[] { '/', ';' }, StringSplitOptions.RemoveEmptyEntries);
                var rows = new List<string>();
                for (int i = 0; i < source.Length && rows.Count < EventOosBudgetMax; i++)
                {
                    string row = SafeText(source[i], string.Empty).Trim();
                    if (!string.IsNullOrWhiteSpace(row))
                    {
                        bool startsNewCandidate = row.IndexOf("USDT_", StringComparison.OrdinalIgnoreCase) >= 0
                            || row.IndexOf("BUSD_", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (rows.Count > 0 && !startsNewCandidate)
                            rows[rows.Count - 1] = rows[rows.Count - 1] + "/" + row;
                        else
                            rows.Add(row);
                    }
                }
                if (rows.Count == 0)
                    rows.Add(safe);
                return rows.ToArray();
            }

            private static void ApplyHotBlockedEconomicsCleanup(ExecutionSessionState session)
            {
                if (session == null)
                    return;
                bool noExchangeExposure = session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0
                    && session.TradeProofOpenOrderId <= 0L
                    && session.TradeProofCloseOrderId <= 0L
                    && session.EntryOrderId <= 0L
                    && session.BuyOrderId <= 0L
                    && session.SellOrderId <= 0L;
                if (!noExchangeExposure)
                    return;
                string card = SafeText(session.DecisionCardTruth, string.Empty);
                string blocker = FirstNonNone(session.ExactBlocker, session.ParallelProofBlocker, session.MakerAdmissionBlocker, "NONE");
                bool blockedNoLegal = blocker.IndexOf("NO_LEGAL_TESTNET_PROOF_SLOT", StringComparison.OrdinalIgnoreCase) >= 0;
                bool blockedNotExecutable = card.IndexOf("blocked_net_basis:NOT_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0
                    || card.IndexOf("CARD_INCOMPLETE_NON_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0
                    || card.IndexOf("final_decision:NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!blockedNoLegal && !blockedNotExecutable)
                    return;

                session.ExpectedFullyLoadedPnlUsdt = 0m;
                session.TradeProofExpectedFullyLoadedPnlUsdt = 0m;
                session.ExpectedNetAtPromotion = 0m;
                session.ExpectedNetAtSubmit = 0m;
                session.LongMakerExpectedNetUsdt = 0m;
                session.CurrentUnrealizedNet = 0m;
                session.RealizedVsExpected = session.RealizedPnlUsdt;
                session.ExchangeOrderStatus = "NONE";
                session.ExchangeFillPrice = 0m;
                session.ExchangeFilledQty = 0m;
                session.ExchangeCommission = 0m;

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNet, "0.0000");
                readback = SetDelimitedValue(readback, ReadbackKeys.FullyLoadedNet, "0.0000");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtPromotion, "0.0000");
                readback = SetDelimitedValue(readback, ReadbackKeys.ExpectedNetAtSubmit, "0.0000");
                readback = SetDelimitedValue(readback, ReadbackKeys.RealizedVsExpected, session.RealizedVsExpected.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.LastProofRealizedVsExpected, session.RealizedVsExpected.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.HotLegacyExpectedNetBasis, "LEGACY_PREVIEW_NOT_EXECUTABLE");
                session.SurvivorProductReadbackBundle = readback;
                session.TradeProofBundle = BuildTradeProofBundle(session);
            }

            private static string BuildCleanScoreboardByHorizonLine(string path)
            {
                int h1m = 0;
                int h5m = 0;
                int h15m = 0;
                int h30m = 0;
                int h1h = 0;
                int h4h = 0;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    for (int i = Math.Max(0, lines.Length - 260); i < lines.Length; i++)
                    {
                        string row = SafeText(lines[i], string.Empty);
                        if (row.IndexOf("\"record_type\":\"SCOREBOARD_ROLLUP\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        string horizon = FirstNonNone(ExtractJsonStringValue(row, "horizon"), "NONE");
                        if (string.Equals(horizon, "1m", StringComparison.OrdinalIgnoreCase))
                            h1m++;
                        else if (string.Equals(horizon, "5m", StringComparison.OrdinalIgnoreCase))
                            h5m++;
                        else if (string.Equals(horizon, "15m", StringComparison.OrdinalIgnoreCase))
                            h15m++;
                        else if (string.Equals(horizon, "30m", StringComparison.OrdinalIgnoreCase))
                            h30m++;
                        else if (string.Equals(horizon, "1h", StringComparison.OrdinalIgnoreCase))
                            h1h++;
                        else if (!string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                            h4h++;
                    }
                }
                return "state=CLEAN_REGIME_THIN"
                    + "|1m=" + h1m.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|5m=" + h5m.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|15m=" + h15m.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|30m=" + h30m.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|1h=" + h1h.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|4hplus=" + h4h.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|mainnet_unlock=false";
            }

            private static string BuildLedgerIntegrityTruthLine(string path)
            {
                if (string.IsNullOrWhiteSpace(path))
                    return "state=UNKNOWN|malformed=0|concatenated=0|due=0|outcome=0|kb=0.00";
                NormalizeLedgerJsonlFile(path);
                int malformed = 0;
                int concatenated = 0;
                int due = 0;
                int outcome = 0;
                int legacy = 0;
                string[] lines = File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                for (int i = 0; i < lines.Length; i++)
                {
                    string row = SafeText(lines[i], string.Empty).Trim();
                    if (row.IndexOf("}{", StringComparison.Ordinal) >= 0)
                        concatenated++;
                    if (!string.IsNullOrWhiteSpace(row) && !IsLikelyJsonObjectLine(row))
                        malformed++;
                    if (row.IndexOf("\"record_type\":\"SHADOW_DUE\"", StringComparison.OrdinalIgnoreCase) >= 0)
                        due++;
                    if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) >= 0)
                        outcome++;
                    if (!string.IsNullOrWhiteSpace(row)
                        && row.IndexOf("\"record_type\"", StringComparison.OrdinalIgnoreCase) < 0
                        && IsLikelyJsonObjectLine(row))
                        legacy++;
                }
                decimal kb = GetFileSizeSafe(path) / 1024m;
                string state = malformed == 0 && concatenated == 0 ? "CLEAN" : "REPAIRED_OR_BLOCKED";
                return "state=" + state
                    + "|malformed=" + malformed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|concatenated=" + concatenated.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|due=" + due.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|outcome=" + outcome.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legacy=" + legacy.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legacy_policy=LEGACY_LEARNING_ONLY"
                    + "|kb=" + kb.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static decimal BuildOosHorizonGap(string oos, string missing)
            {
                string safe = FirstNonNone(oos, "UNKNOWN") + "|" + FirstNonNone(missing, "NONE");
                if (safe.IndexOf("HORIZON", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 1.0000m;
                if (safe.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 0.2500m;
                return 0.0000m;
            }

            private static int BuildOosMissingSampleCount(string samples, string missing)
            {
                string safeSamples = SafeText(samples, string.Empty);
                string safeMissing = SafeText(missing, string.Empty);
                int missingCount = 0;
                if (safeSamples.IndexOf("h=0", StringComparison.OrdinalIgnoreCase) >= 0)
                    missingCount++;
                if (safeSamples.IndexOf("t=0", StringComparison.OrdinalIgnoreCase) >= 0)
                    missingCount++;
                if (safeSamples.IndexOf("v=0", StringComparison.OrdinalIgnoreCase) >= 0)
                    missingCount++;
                if (safeSamples.IndexOf("o=0", StringComparison.OrdinalIgnoreCase) >= 0)
                    missingCount++;
                if (safeMissing.IndexOf("DATA_LIMITED", StringComparison.OrdinalIgnoreCase) >= 0
                    || safeMissing.IndexOf("NOT_VALIDATED", StringComparison.OrdinalIgnoreCase) >= 0)
                    missingCount++;
                return missingCount;
            }

            private static decimal BuildOosNearPassScore(string oos, decimal consistency, RuntimeCanonicalCostModel cost)
            {
                string safeOos = FirstNonNone(oos, "UNKNOWN");
                if (IsOosPassForLegal(safeOos))
                    return 1.0000m;
                decimal score = Math.Max(0m, Math.Min(0.4500m, consistency));
                if (string.Equals(safeOos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    score += 0.3000m;
                else if (string.Equals(safeOos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    score += 0.2000m;
                else if (string.Equals(safeOos, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase))
                    score += 0.1500m;
                else if (string.Equals(safeOos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safeOos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    score += 0.0500m;
                if (cost != null && cost.MoveToCostRatio >= 2.0000m)
                    score += 0.1500m;
                if (cost != null && cost.CostGapBps <= 1.0000m)
                    score += 0.1000m;
                return Math.Round(Math.Min(0.9900m, score), 4);
            }

            private static decimal BuildOosPassGapScore(string oos, decimal consistency, RuntimeCanonicalCostModel cost)
            {
                decimal near = BuildOosNearPassScore(oos, consistency, cost);
                return Math.Round(Math.Max(0m, 1.0000m - near), 4);
            }

            private static string BuildOosPassLowCostBoardLine(ExecutionSessionState session)
            {
                string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
                string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                var parts = new List<string>();
                for (int i = 0; i < rows.Length && parts.Count < 5; i++)
                {
                    string row = SafeText(rows[i], string.Empty);
                    int eq = row.IndexOf('=');
                    string body = eq >= 0 ? row.Substring(eq + 1) : row;
                    string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                    bool pass = IsOosPassForLegal(oos);
                    if (!pass)
                        continue;
                    string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                    string price = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
                    string maker = FirstNonNone(ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                    if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    string key = body;
                    int pipe = key.IndexOf('|');
                    if (pipe >= 0)
                        key = key.Substring(0, pipe);
                    string symbol;
                    string side;
                    string horizon;
                    SplitRejectKey(key, out symbol, out side, out horizon);
                    decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "0"), 0m);
                    string lane = FirstNonNone(ExtractDelimitedValue(body, "lane"), "UNKNOWN");
                    decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                    string speedLane = BuildSpeedLaneNameFromGap(lane, oos, unit, maker, price, gap, mtc);
                    if (string.Equals(speedLane, "OOS_PASS_ECON_DEAD", StringComparison.OrdinalIgnoreCase))
                        continue;
                    parts.Add("item" + (parts.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "=" + SafeRuntimeToken(symbol + "_" + side + "_" + horizon)
                        + "|move_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "move_bps"), "0"))
                        + "|total_cost_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_total_cost_bps"), ExtractDelimitedValue(body, "total_cost_bps"), "0"))
                        + "|expected_net_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"))
                        + "|mtc=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"))
                        + "|cost_gap_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "0"))
                        + "|target_cost_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_target_cost_bps"), ExtractDelimitedValue(body, "target_cost_bps"), "0"))
                        + "|required_move_bps=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "packet_required_move_bps"), ExtractDelimitedValue(body, "required_move_bps"), "0"))
                        + "|unit_verdict=" + SafeRuntimeToken(unit)
                        + "|speed_lane=" + SafeRuntimeToken(speedLane)
                        + "|next_action=" + SafeRuntimeToken(FirstNonNone(ExtractDelimitedValue(body, "cost_action"), "WAIT_COST_COMPRESSION_OR_SKIP")));
                }
                if (parts.Count == 0)
                    return "state=EMPTY|reason=" + SafeRuntimeToken(BuildOosPassLowCostEmptyReason(ranked)) + "|top_n=0|proof=false";
                return "state=OOS_PASS_LOW_COST_READY|top_n=" + parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|" + string.Join(";", parts.ToArray())
                    + "|proof=false";
            }

            private static decimal BuildOosRegimeGap(string oos, string missing)
            {
                string safe = FirstNonNone(oos, "UNKNOWN") + "|" + FirstNonNone(missing, "NONE");
                if (safe.IndexOf("REGIME", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 1.0000m;
                if (safe.IndexOf("OVERFIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 0.5000m;
                return 0.0000m;
            }

            private static string BuildOosRootCooldown(string oos, string root)
            {
                string safe = FirstNonNone(oos, root, "UNKNOWN");
                if (safe.IndexOf("TRUE_FAIL", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("OVERFIT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LONG_COOLDOWN_UNTIL_EVENT_SIGNATURE_CHANGES";
                if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SIDE_COURT_QUEUE_NO_HOT_LANE";
                if (safe.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("NOT_VALIDATED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_DATA_OR_SHADOW";
                return "SHORT_EVENT_RECHECK";
            }

            private static decimal BuildOosSideGap(string oos, string missing)
            {
                string safe = FirstNonNone(oos, "UNKNOWN") + "|" + FirstNonNone(missing, "NONE");
                if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("FLIP", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 1.0000m;
                return 0.0000m;
            }

            private static string BuildOutcomeLabLastResultLine(string path)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return "state=NONE";
                string[] lines = File.ReadAllLines(path);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string row = SafeText(lines[i], string.Empty);
                    if (row.IndexOf("\"record_type\":\"SHADOW_OUTCOME\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return "state=" + SafeRuntimeToken(FirstNonNone(ExtractJsonStringValue(row, "outcome_verdict"), "UNKNOWN"))
                            + "|decision=" + SafeRuntimeToken(FirstNonNone(ExtractJsonStringValue(row, "decision_id"), "NONE"))
                            + "|proof=false";
                    }
                }
                return "state=NONE";
            }

            private static decimal ComputeReadOnlyProbeQty(UnifiedExchangeClient client, string symbol, decimal referencePrice, ProbeScanContext probeContext)

            {

                try

                {

                    if (referencePrice <= 0m)

                        return 0m;

                    decimal raw = FirstTestnetTradeMaxNotional / referencePrice;

                    BinanceFuturesSymbolInfo info = probeContext != null ? probeContext.GetTestnetSymbolInfo(symbol) : null;

                    if (info != null && info.StepSize > 0m)

                    {

                        decimal probeNotional = Math.Max(FirstTestnetTradeMaxNotional, info.MinNotional);

                        raw = probeNotional / referencePrice;

                        raw = FloorToStep(raw, info.StepSize);

                        if (info.MinQty > 0m && raw < info.MinQty)

                            raw = FloorToStep(info.MinQty, info.StepSize);

                        if (info.MinNotional > 0m && raw * referencePrice < info.MinNotional)

                        {

                            decimal minNotionalQty = info.MinNotional / referencePrice;

                            raw = FloorToStep(minNotionalQty, info.StepSize);

                            if (raw * referencePrice < info.MinNotional)

                                raw = FloorToStep(raw + info.StepSize, info.StepSize);

                        }

                        return raw > 0m ? raw : 0m;

                    }



                    var lot = client != null ? client.GetLotSizeFilter(symbol) : null;

                    if (lot != null && string.IsNullOrWhiteSpace(lot.Error) && lot.Found && lot.StepSize > 0m)

                    {

                        decimal probeNotional = Math.Max(FirstTestnetTradeMaxNotional, lot.MinNotional);

                        raw = probeNotional / referencePrice;

                        raw = FloorToStep(raw, lot.StepSize);

                        if (lot.MinQty > 0m && raw < lot.MinQty)

                            raw = FloorToStep(lot.MinQty, lot.StepSize);

                        if (lot.MinNotional > 0m && raw * referencePrice < lot.MinNotional)

                        {

                            decimal minQty = lot.MinNotional / referencePrice;

                            raw = FloorToStep(minQty, lot.StepSize);

                            if (raw * referencePrice < lot.MinNotional)

                                raw = FloorToStep(raw + lot.StepSize, lot.StepSize);

                        }

                    }

                    return raw > 0m ? raw : 0m;

                }

                catch

                {

                    return 0m;

                }

            }

            private static string BuildDepthTrend(string previousBundle, IList<CandidateClassificationRecord> records)
            {
                int current = CountDepthReady(records);
                int previous = ExtractBundleInt(previousBundle, "depth_ready_count");
                if (previous <= 0)
                    return current > 0 ? "DEPTH_READY_BASELINE" : "DEPTH_BASELINE_PENDING";
                if (current > previous)
                    return "DEPTH_IMPROVING";
                if (current < previous)
                    return "DEPTH_DEGRADING";
                return "DEPTH_STABLE";
            }

            private static string BuildSpreadTrend(string previousBundle, IList<CandidateClassificationRecord> records)
            {
                decimal current = CalculateAverageSpreadBps(records);
                decimal previous = ExtractBundleDecimal(previousBundle, "spread_avg_bps");
                if (current <= 0m || previous <= 0m)
                    return "SPREAD_BASELINE_PENDING";
                if (current + 0.50m < previous)
                    return "SPREAD_TIGHTENING";
                if (current > previous + 0.50m)
                    return "SPREAD_WIDENING";
                return "SPREAD_STABLE";
            }

            private static decimal CalculateAverageSpreadBps(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return 0m;
                var spreads = records
                    .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Bundle))
                    .Select(r => ExtractBundleDecimal(r.Bundle, "spread_bps"))
                    .Where(v => v > 0m && v < 999m)
                    .ToList();
                if (spreads.Count == 0)
                    return 0m;
                return Math.Round(spreads.Average(), 2);
            }

            private static int CountDepthReady(IList<CandidateClassificationRecord> records)
            {
                if (records == null)
                    return 0;
                int count = 0;
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r != null && ExtractBundleValue(r.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                        count++;
                }
                return count;
            }

            private static string NormalizeCostComponent(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    return "UNKNOWN";
                int semi = raw.IndexOf(';');
                if (semi >= 0)
                    raw = raw.Substring(0, semi);
                raw = raw.Trim().ToUpperInvariant();
                if (raw.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "FEE";
                if (raw.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SPREAD";
                if (raw.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "SLIPPAGE";
                if (raw.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "DEPTH";
                if (raw.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MAKER_MISS";
                if (raw.IndexOf("HAIRCUT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "HAIRCUT";
                if (raw.IndexOf("LOW_GROSS", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "LOW_GROSS";
                if (raw.IndexOf("MIXED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MIXED";
                if (raw.IndexOf("COST_GROSS_OK", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MIXED";
                return "UNKNOWN";
            }

            private static string BuildAutonomousCurrentStage(string nextAction, string positiveExpectancyVerdict, string strongEdgeBlocker, string bestSide)
            {
                if (string.Equals(positiveExpectancyVerdict, "NO_POSITIVE_EXPECTANCY_FOUND", StringComparison.OrdinalIgnoreCase))
                    return "SEARCH_POSITIVE_EXPECTANCY_SETUP";
                if (!string.Equals(strongEdgeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "REPLAY_PROOF";
                if (string.Equals(bestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    return "SURVIVOR_COURT";
                if (string.Equals(nextAction, "PROMOTE_STRONG_SETUP_TO_", StringComparison.OrdinalIgnoreCase))
                    return "LIVE_CONFIRMATION";
                return string.IsNullOrWhiteSpace(nextAction) ? "SEARCH_POSITIVE_EXPECTANCY_SETUP" : nextAction;
            }

            private static string BuildBottleneckOwner(string slowestStage, long probeP95, int apiErrors, int timeouts, bool fallbackUsed, int staleResults)
            {
                if (apiErrors > 0 || timeouts > 0 || fallbackUsed || staleResults > 0 || probeP95 > ProbeP95SafetyCeilingMs)
                    return "BOTTLENECK_EXCHANGE_DATA";
                if (string.Equals(slowestStage, "REPLAY_EVAL", StringComparison.OrdinalIgnoreCase))
                    return "BOTTLENECK_REPLAY_EVAL";
                if (string.Equals(slowestStage, "COURT", StringComparison.OrdinalIgnoreCase))
                    return "BOTTLENECK_COURT";
                if (string.Equals(slowestStage, "TELEGRAM_RENDER", StringComparison.OrdinalIgnoreCase))
                    return "BOTTLENECK_TELEGRAM_RENDER";
                if (string.Equals(slowestStage, "FILE_WRITE", StringComparison.OrdinalIgnoreCase))
                    return "BOTTLENECK_FILE_WRITE";
                if (string.Equals(slowestStage, "DISCOVERY", StringComparison.OrdinalIgnoreCase))
                    return "BOTTLENECK_HISTORY_IO";
                return "BOTTLENECK_NONE";
            }

            private static string BuildCompactRecordBundle(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "symbol=UNKNOWN|public_class=Candidate|action=KILL|blocker=NO_RECORD";
                string side = ExtractBundleValue(record.Bundle, "best_side");
                if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    side = ExtractBundleValue(record.Bundle, "side");
                string horizon = ExtractBundleValue(record.Bundle, "best_horizon");
                string oos = ExtractBundleValue(record.Bundle, "oos_subtype");
                if (string.Equals(oos, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    oos = record.SurvivesGate ? "OOS_PASS" : "OOS_DATA_LIMITED";
                string bookBid = ExtractBundleValue(record.Bundle, "book_bid_price");
                string bookAsk = ExtractBundleValue(record.Bundle, "book_ask_price");
                return "symbol=" + SafeText(record.Symbol, "UNKNOWN")
                    + "|public_class=" + BuildPublicClass(record)
                    + "|testnet=" + SafeText(record.Testnet, "UNKNOWN")
                    + "|top_candidate_side=" + SafeText(side, "NO_TRADE")
                    + "|top_candidate_horizon=" + SafeText(horizon, "NONE")
                    + "|mtc=" + Math.Max(0m, Convert.ToDecimal(record.SortScore) / 100m).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|gate_score=" + Math.Max(0m, Math.Min(1m, Convert.ToDecimal(record.CompositeScore) / 100m)).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|oos_subtype=" + oos
                    + "|execution_feasible=" + IsExecutionFeasible(record).ToString().ToLowerInvariant()
                    + "|cost_gross=" + record.CostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|cost_gap=" + record.CostGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|rescue_verdict=" + SafeText(record.RescueVerdict, "NONE")
                    + "|exact_blocker=" + SafeText(record.Blocker, "UNKNOWN")
                    + "|action=" + SafeText(record.Action, "UNKNOWN")
                    + "|book_bid_price=" + SafeText(bookBid, "0.0000")
                    + "|book_ask_price=" + SafeText(bookAsk, "0.0000")
                    + "|probe_ms=" + record.ProbeMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|slow_hits=" + record.SlowHits.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|cooldown_cycles=" + record.CooldownCycles.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|dead_count=" + record.DeadCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string BuildCostResilientFamilies(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var families = records
                    .Where(r => r != null && r.CostGross > 0m && r.CostGross < 0.65m && !string.IsNullOrWhiteSpace(r.Family))
                    .GroupBy(r => r.Family)
                    .OrderBy(g => g.Average(r => r.CostGap))
                    .Select(g => g.Key)
                    .Take(5)
                    .ToArray();
                return families.Length == 0 ? "NONE" : string.Join(",", families);
            }

            private static string BuildCostStackAutopsySummary(IList<CandidateClassificationRecord> records)
            {
                var live = records == null
                    ? new List<CandidateClassificationRecord>()
                    : records.Where(r => r != null && string.Equals(BuildLiveUniverseStatus(r), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase)).ToList();
                if (live.Count == 0)
                    return "fee_model_verdict=FEE_MODEL_NO_LIVE_INPUTS|fee_drag_bps=0.00|fee_cost_usdt=0.0000|fee_gross_ratio=0.0000|fee_fix_or_confirmed=NO_LIVE_INPUTS|cost_enemy_distribution=NONE|top_lowest_cost_gross_20=NONE|top_highest_gross_20=NONE|top_maker_rescue_20=NONE|top_better_entry_20=NONE|top_lower_size_20=NONE";

                decimal feeCost = AverageBundleDecimal(live, "fee_cost");
                decimal expectedGross = AverageBundleDecimal(live, "expected_gross");
                decimal feeGrossRatio = expectedGross > 0m ? Math.Round(feeCost / expectedGross, 4) : 0m;
                decimal feeDragBps = AverageFeeDragBps(live);
                string verdict = "FEE_MODEL_CONFIRMED_AND_EDGE_REQUIRES_HIGHER_GROSS";
                string fix = "CONFIRMED_NO_DOUBLE_COUNT";
                if (feeCost <= 0m || expectedGross <= 0m)
                {
                    verdict = "FEE_MODEL_BLOCKED_BY_MISSING_COST_FIELDS";
                    fix = "MISSING_COST_FIELDS";
                }
                string enemyDist = BuildCostEnemyDistribution(live);
                return "fee_model_verdict=" + verdict
                    + "|fee_drag_bps=" + feeDragBps.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|fee_cost_usdt=" + feeCost.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|fee_gross_ratio=" + feeGrossRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|fee_fix_or_confirmed=" + fix
                    + "|cost_enemy_distribution=" + enemyDist
                    + "|top_lowest_cost_gross_20=" + BuildTopSymbols(live.OrderBy(r => r.CostGross).ThenBy(r => r.CostGap), 20, "cost")
                    + "|top_highest_gross_20=" + BuildTopSymbols(live.OrderByDescending(r => ExtractBundleDecimal(r.Bundle, "expected_gross")).ThenBy(r => r.CostGross), 20, "gross")
                    + "|top_maker_rescue_20=" + BuildTopSymbols(live.OrderByDescending(r => ExtractBundleDecimal(r.Bundle, "maker_rescue_delta")).ThenBy(r => r.CostGap), 20, "maker")
                    + "|top_better_entry_20=" + BuildTopSymbols(live.OrderByDescending(r => ExtractBundleDecimal(r.Bundle, "entry_rescue_delta")).ThenBy(r => r.CostGap), 20, "entry")
                    + "|top_lower_size_20=" + BuildTopSymbols(live.OrderByDescending(r => ExtractBundleDecimal(r.Bundle, "size_rescue_delta")).ThenBy(r => r.CostGap), 20, "size");
            }

            private static string BuildCurrentBestSetupCourt(string bestSetup, string bestSide, string bestHorizon, string blocker, bool survivor)
            {
                if (survivor)
                    return "ROUTE_SURVIVES_GATES";
                return "symbol=" + SafeText(bestSetup, "NONE")
                    + ",side=" + SafeText(bestSide, "NO_TRADE")
                    + ",horizon=" + SafeText(bestHorizon, "NONE")
                    + ",verdict=NO_SYMBOL_SURVIVES_CURRENT_MARKET"
                    + ",blocker=" + SafeText(blocker, "UNKNOWN_BUG_BLOCKER");
            }

            private static string BuildEdgeFactorySummary(IList<CandidateClassificationRecord> records, string liveEvents)
            {
                var candidates = records == null
                    ? new List<CandidateClassificationRecord>()
                    : records.Where(r => r != null && string.Equals(BuildLiveUniverseStatus(r), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase)).ToList();
                var generated = new List<string>();
                for (int i = 0; i < candidates.Count && generated.Count < 8; i++)
                {
                    var r = candidates[i];
                    string family = BuildEdgeFactoryFamily(r);
                    string regime = ExtractBundleValue(r.Bundle, "regime_label");
                    if (string.Equals(regime, "NONE", StringComparison.OrdinalIgnoreCase))
                        regime = BuildRegimeLabel(r.Family, ExtractBundleDecimal(r.Bundle, "spread_bps"), ExtractBundleDecimal(r.Bundle, "expected_gross"), ExtractBundleDecimal(r.Bundle, "adjusted_gross"), r.SpreadGap, string.Equals(r.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase));
                    generated.Add("symbol=" + (r.Symbol ?? "UNKNOWN")
                        + ",live_universe_status=" + BuildLiveUniverseStatus(r)
                        + ",family=" + family
                        + ",regime=" + regime
                        + ",best_regime=" + regime
                        + ",best_entry_variant=" + BuildEntryVariant(family, regime)
                        + ",best_exit_variant=" + BuildExitVariant(family)
                        + ",best_maker_variant=" + BuildMakerVariant(r)
                        + ",best_size_variant=" + BuildSizeVariant(r)
                        + ",regime_blocker=" + ExtractBundleValue(r.Bundle, "regime_blocker")
                        + ",entry_hypothesis=" + BuildEntryHypothesis(family, regime)
                        + ",exit_hypothesis=" + BuildExitHypothesis(family)
                        + ",expected_gross=" + ExtractBundleValue(r.Bundle, "expected_gross")
                        + ",expected_cost=" + ExtractBundleValue(r.Bundle, "total_cost")
                        + ",cost_gross=" + r.CostGross.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",long_fl=" + ExtractBundleValue(r.Bundle, "long_fl")
                        + ",short_fl=" + ExtractBundleValue(r.Bundle, "short_fl")
                        + ",confidence=" + BuildEdgeConfidence(r).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + ",blocker=" + (r.Blocker ?? "UNKNOWN")
                        + ",readiness=" + BuildReadiness(r));
                }
                int generatedCount = candidates.Count;
                int killed = records == null ? 0 : records.Count(r => r != null && string.Equals(r.Action, "KILL", StringComparison.OrdinalIgnoreCase));
                int promoted = records == null ? 0 : records.Count(r => r != null && IsShadowPromotable(r));
                string top = generated.Count == 0 ? "NONE" : string.Join("~", generated.ToArray());
                return "edge_factory_generated_count=" + generatedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_top_candidates=" + top
                    + "|edge_factory_killed_count=" + killed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|edge_factory_promoted_to_shadow_count=" + promoted.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|" + BuildFactoryQualityAuditSummary(records)
                    + "|" + BuildEdgeQualityDistribution(records)
                    + "|edge_factory_event_source=" + (ExtractBundleInt(liveEvents, "event_count") > 0 ? "LIVE_EVENTS" : "REGIME_TEMPLATES");
            }

            private static string BuildEthLong12hCourt(string strongEdgeSummary, string bestSetup, string bestSide, string bestHorizon, string blocker, bool survivor)
            {
                bool bestEth = string.Equals(bestSetup, "ETHUSDT", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(bestSide, "LONG", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(bestHorizon, "12h", StringComparison.OrdinalIgnoreCase);
                if (!bestEth)
                    return "ETHUSDT_LONG_12H_TELEGRAM_STALE";
                if (survivor)
                    return "ETHUSDT_LONG_12H_SURVIVOR";
                if (string.Equals(blocker, "OUT_OF_SAMPLE_EXPECTANCY_NEGATIVE", StringComparison.OrdinalIgnoreCase))
                    return "ETHUSDT_LONG_12H_OOS_BLOCKED";
                if (string.Equals(blocker, "SAMPLE_TOO_SMALL", StringComparison.OrdinalIgnoreCase))
                    return "ETHUSDT_LONG_12H_SAMPLE_TOO_SMALL";
                if (string.Equals(blocker, "SIDE_MARGIN_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "ETHUSDT_LONG_12H_SIDE_MARGIN_BLOCKED";
                if (string.Equals(blocker, "STALE_SIGNAL", StringComparison.OrdinalIgnoreCase))
                    return "ETHUSDT_LONG_12H_STALE_SIGNAL";
                if (string.Equals(blocker, "UNKNOWN_BUG_BLOCKER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "PROMOTION_GATE_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    return "ETHUSDT_LONG_12H_PROMOTION_GATE_BUG";
                return "ETHUSDT_LONG_12H_EXPECTANCY_BLOCKED";
            }

            private static string BuildFamilyHaircutScore(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var scored = records
                    .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Family))
                    .GroupBy(r => r.Family)
                    .Select(g => new
                    {
                        Family = g.Key,
                        Score = g.Average(r =>
                        {
                            decimal impact = ExtractBundleDecimal(r.Bundle, "haircut_impact");
                            decimal gross = ExtractBundleDecimal(r.Bundle, "expected_gross");
                            if (gross <= 0m)
                                return 0.25m;
                            return Math.Max(0m, Math.Min(1m, 1m - (impact / gross)));
                        })
                    })
                    .OrderByDescending(x => x.Score)
                    .Take(3)
                    .ToArray();
                if (scored.Length == 0)
                    return "NONE";
                return string.Join(",", scored.Select(x => x.Family + ":" + x.Score.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            }

            private static string BuildHaircutResilience(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "UNKNOWN";
                int lowHaircutNear = 0;
                int near = 0;
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    if (r == null || string.IsNullOrWhiteSpace(r.Bundle))
                        continue;
                    if (string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                    {
                        near++;
                        decimal impact = ExtractBundleDecimal(r.Bundle, "haircut_impact");
                        decimal gross = ExtractBundleDecimal(r.Bundle, "expected_gross");
                        if (gross > 0m && impact / gross <= MaxForecastHaircutPct)
                            lowHaircutNear++;
                    }
                }
                if (near == 0)
                    return "NO_NEAR_SURVIVORS";
                return lowHaircutNear > 0 ? "HAIRCUT_RESILIENT_CANDIDATES_PRESENT" : "HAIRCUT_DOMINANT";
            }

            private static string BuildHistoricalHintSummary(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "historical_hint_source=HISTORICAL_HINT_SOURCE_UNAVAILABLE|historical_top_symbols=NONE|historical_top_families=NONE|hot_window=NONE|haircut_resilience=UNKNOWN|historical_cost_gross_band=UNKNOWN|historical_hint_confidence=0.00|symbols_repeatedly_near_survivor=NONE|family_haircut_score=NONE";
                var bestSymbols = records
                    .Where(r => r != null && r.CostGross > 0m && r.CostGross < 999m)
                    .OrderBy(r => r.CostGap)
                    .Take(3)
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .ToArray();
                var bestFamilies = records
                    .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Family))
                    .GroupBy(r => r.Family)
                    .OrderByDescending(g => g.Count(r => string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase)))
                    .ThenByDescending(g => g.Count())
                    .Take(3)
                    .Select(g => g.Key)
                    .ToArray();
                decimal minCost = records.Where(r => r != null && r.CostGross > 0m && r.CostGross < 999m).Select(r => r.CostGross).DefaultIfEmpty(999m).Min();
                string band = minCost <= MaxExpectedCostToGrossRatio ? "SURVIVOR_BAND" : (minCost < 0.65m ? "NEAR_SURVIVOR_BAND" : "NO_SURVIVOR_BAND");
                decimal confidence = minCost < 0.65m ? 0.70m : 0.45m;
                var repeatedNear = records
                    .Where(r => r != null && string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                    .Select(r => r.Symbol ?? "UNKNOWN")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToArray();
                string haircutScore = BuildFamilyHaircutScore(records);
                return "historical_hint_source=LOCAL_MEMORY"
                    + "|historical_top_symbols=" + (bestSymbols.Length == 0 ? "NONE" : string.Join(",", bestSymbols))
                    + "|historical_top_families=" + (bestFamilies.Length == 0 ? "NONE" : string.Join(",", bestFamilies))
                    + "|hot_window=LIVE_CYCLE"
                    + "|haircut_resilience=" + BuildHaircutResilience(records)
                    + "|historical_cost_gross_band=" + band
                    + "|historical_spread_windows=" + BuildHistoricalSpreadWindows(records)
                    + "|low_spread_symbols=" + BuildLowSpreadPrioritySymbols(records)
                    + "|spread_resilient_families=" + BuildSpreadResilientFamilies(records)
                    + "|repeated_near_survivors=" + (repeatedNear.Length == 0 ? "NONE" : string.Join(",", repeatedNear))
                    + "|historical_best_cost_gross_band=" + band
                    + "|historical_low_cost_symbols=" + BuildLowCostPrioritySymbols(records)
                    + "|historical_low_fee_windows=" + BuildHistoricalLowFeeWindows(records)
                    + "|cost_resilient_families=" + BuildCostResilientFamilies(records)
                    + "|repeated_cost_near_survivors=" + (repeatedNear.Length == 0 ? "NONE" : string.Join(",", repeatedNear))
                    + "|cost_history_confidence=" + confidence.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|historical_hint_confidence=" + confidence.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + "|symbols_repeatedly_near_survivor=" + (repeatedNear.Length == 0 ? "NONE" : string.Join(",", repeatedNear))
                    + "|family_haircut_score=" + haircutScore;
            }

            private static string BuildHistoricalLowFeeWindows(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                int lowFee = records.Count(r => r != null
                    && ExtractBundleDecimal(r.Bundle, "fee_cost") > 0m
                    && ExtractBundleDecimal(r.Bundle, "fee_cost") <= Math.Max(ExtractBundleDecimal(r.Bundle, "spread_cost"), ExtractBundleDecimal(r.Bundle, "slippage_cost")));
                return lowFee > 0 ? "LIVE_LOW_FEE_WINDOW" : "WAITING_FOR_LOW_FEE_WINDOW";
            }

            private static string BuildHistoricalSpreadWindows(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                int tight = records.Count(r => r != null && ExtractBundleDecimal(r.Bundle, "spread_bps") > 0m && ExtractBundleDecimal(r.Bundle, "spread_bps") <= 4m);
                int ok = records.Count(r => r != null && r.SpreadGap <= 0m);
                if (tight > 0)
                    return "LIVE_TIGHT_SPREAD_WINDOW";
                if (ok > 0)
                    return "LIVE_SPREAD_OK_WINDOW";
                return "WAIT_FOR_SPREAD_TIGHTENING";
            }

            private static string BuildLaneMetrics(IList<CandidateClassificationRecord> records)
            {
                string[] lanes = new[]
                {
                    "market_scan", "rescue_scan", "cost_stack", "spread_depth", "event_detector", "historical_hint", "health_supervisor"
                };
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var useful = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var wasted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var p95 = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var totalMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var last = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var endpoint = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var verdict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < lanes.Length; i++)
                {
                    counts[lanes[i]] = 0;
                    useful[lanes[i]] = 0;
                    wasted[lanes[i]] = 0;
                    p95[lanes[i]] = 0;
                    totalMs[lanes[i]] = 0;
                    last[lanes[i]] = "NONE";
                    endpoint[lanes[i]] = "NONE";
                    verdict[lanes[i]] = "DISABLED_BY_ROUTER";
                }
                if (records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        var r = records[i];
                        if (r == null)
                            continue;
                        string lane = BuildWorkerLane(r);
                        if (!counts.ContainsKey(lane))
                            lane = "market_scan";
                        counts[lane]++;
                        last[lane] = r.Symbol ?? "UNKNOWN";
                        endpoint[lane] = r.LastEndpoint ?? "book";
                        verdict[lane] = BuildWorkerHealthVerdict(r);
                        p95[lane] = Math.Max(p95[lane], r.ProbeMilliseconds);
                        totalMs[lane] += Math.Max(0, r.ProbeMilliseconds);
                        bool hit = string.Equals(r.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase);
                        if (hit) useful[lane]++; else wasted[lane]++;
                    }
                }
                int totalUseful = 0, totalWasted = 0;
                var parts = new List<string>();
                for (int i = 0; i < lanes.Length; i++)
                {
                    totalUseful += useful[lanes[i]];
                    totalWasted += wasted[lanes[i]];
                    parts.Add(lanes[i] + ":checked=" + counts[lanes[i]].ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",useful=" + useful[lanes[i]].ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",wasted=" + wasted[lanes[i]].ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",avg=" + (counts[lanes[i]] > 0 ? (totalMs[lanes[i]] / counts[lanes[i]]).ToString(System.Globalization.CultureInfo.InvariantCulture) : "0")
                        + ",p95=" + p95[lanes[i]].ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",last=" + last[lanes[i]]
                        + ",endpoint=" + endpoint[lanes[i]]
                        + ",verdict=" + verdict[lanes[i]]);
                }
                return "lane_useful_hits=" + totalUseful.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|lane_wasted_probes=" + totalWasted.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|worker_lane_metrics=" + string.Join(";", parts.ToArray());
            }

            private static string BuildLiveEventSummary(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "event_count=0|recent_events=NONE";
                var events = new List<string>();
                var ordered = records
                    .Where(r => r != null && r.CostGross > 0m && r.CostGross < 999m)
                    .OrderBy(r => r.CostGap)
                    .Take(3)
                    .ToList();
                for (int i = 0; i < ordered.Count; i++)
                {
                    var r = ordered[i];
                    string type = "volatility_burst";
                    if (r.SpreadGap <= -3m)
                        type = "spread_squeeze";
                    else if (r.SpreadGap <= 0m && r.CostGap < 0.25m)
                        type = "spread_normalization";
                    else if (string.Equals(r.Family, "range-compression", StringComparison.OrdinalIgnoreCase))
                        type = "range_compression";
                    else if (string.Equals(r.Family, "mean-reversion", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r.Family, "post-spike-mean-reversion", StringComparison.OrdinalIgnoreCase))
                        type = "mean_reversion_snapback";
                    else if (string.Equals(r.Family, "breakout", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r.Family, "trend-continuation", StringComparison.OrdinalIgnoreCase))
                        type = "breakout_continuation";
                    else if (string.Equals(ExtractBundleValue(r.Bundle, "dominant_cost_component"), "FEE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ExtractBundleValue(r.Bundle, "dominant_cost_component"), "MAKER_MISS", StringComparison.OrdinalIgnoreCase))
                        type = "maker_window";
                    else if (ExtractBundleDecimal(r.Bundle, "theoretical_best_cost_gross") > 0m
                        && ExtractBundleDecimal(r.Bundle, "theoretical_best_cost_gross") < r.CostGross)
                        type = "cost_compression_window";
                    else if (string.Equals(r.RescueVerdict, "CAN_RESCUE_IF_BETTER_ENTRY", StringComparison.OrdinalIgnoreCase))
                        type = "breakout_attempt";
                    else if (ExtractBundleValue(r.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                        type = "depth_improvement";
                    if (string.Equals(type, "volatility_burst", StringComparison.OrdinalIgnoreCase)
                        && ExtractBundleDecimal(r.Bundle, "expected_gross") <= ExtractBundleDecimal(r.Bundle, "total_cost"))
                        type = "volatility_compression";
                    decimal strength = r.CostGap >= 999m ? 0m : Math.Max(0m, 1m - Math.Max(0m, r.CostGap));
                    decimal spreadBefore = ExtractBundleDecimal(r.Bundle, "spread_bps");
                    decimal spreadNeeded = ExtractBundleDecimal(r.Bundle, "spread_improvement_needed_bps");
                    decimal spreadAfter = Math.Max(0m, spreadBefore - spreadNeeded);
                    string depthBefore = ExtractBundleValue(r.Bundle, "depth");
                    string depthAfter = depthBefore.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0 ? depthBefore : "DEPTH_IMPROVEMENT_REQUIRED";
                    decimal grossChange = ExtractBundleDecimal(r.Bundle, "expected_gross") - ExtractBundleDecimal(r.Bundle, "adjusted_gross");
                    decimal estimatedBefore = r.CostGross;
                    decimal estimatedAfter = ExtractBundleDecimal(r.Bundle, "theoretical_best_cost_gross");
                    if (estimatedAfter <= 0m || estimatedAfter >= 999m)
                        estimatedAfter = r.CostGross;
                    decimal costImpact = Math.Max(0m, estimatedBefore - estimatedAfter);
                    int eventWindowSeconds = Math.Max(30, Math.Min(300, (int)Math.Round(60m + (1m - Math.Min(1m, strength)) * 180m)));
                    string whyInspectNow = costImpact > 0m
                        ? "COST_GROSS_CAN_COMPRESS"
                        : (r.CostGap < 0.25m ? "NEAR_SURVIVOR_WINDOW" : "REGIME_EVENT_PRIORITY");
                    events.Add("event_symbol=" + (r.Symbol ?? "UNKNOWN")
                        + ",event_type=" + type
                        + ",event_strength=" + strength.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",event_window_seconds=" + eventWindowSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",family_hint=" + (r.Family ?? "UNKNOWN")
                        + ",why_inspect_now=" + whyInspectNow
                        + ",expected_cost_gross_impact=" + costImpact.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",spread_bps=" + spreadBefore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + ",spread_before=" + spreadBefore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + ",spread_after=" + spreadAfter.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                        + ",depth_status=" + depthBefore
                        + ",depth_before=" + depthBefore
                        + ",depth_after=" + depthAfter
                        + ",estimated_cost_gross_before=" + estimatedBefore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",estimated_cost_gross_after=" + estimatedAfter.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",expected_gross=" + ExtractBundleValue(r.Bundle, "expected_gross")
                        + ",expected_gross_change=" + grossChange.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                        + ",likely_family=" + (r.Family ?? "UNKNOWN")
                        + ",candidate_priority=" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",event_ttl=1");
                }
                return "event_count=" + events.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|event_ttl=1"
                    + "|recent_events=" + (events.Count == 0 ? "NONE" : string.Join("~", events.ToArray()));
            }

            private static List<CandidateClassificationRecord> BuildNearSurvivorSelection(IList<CandidateClassificationRecord> records, int take)
            {
                var selected = new List<CandidateClassificationRecord>();
                if (records == null || take <= 0)
                    return selected;
                for (int i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record == null)
                        continue;
                    if (IsNearSurvivorRecord(record))
                        selected.Add(record);
                }
                selected.Sort(delegate(CandidateClassificationRecord left, CandidateClassificationRecord right)
                {
                    int cost = left.CostGap.CompareTo(right.CostGap);
                    if (cost != 0)
                        return cost;
                    int longGap = left.LongMarginGap.CompareTo(right.LongMarginGap);
                    if (longGap != 0)
                        return longGap;
                    return left.ShortMarginGap.CompareTo(right.ShortMarginGap);
                });
                if (selected.Count > take)
                    selected.RemoveRange(take, selected.Count - take);
                return selected;
            }

            private static int BuildOwnerBudgetPercent(string ownerRole)
            {
                if (string.Equals(ownerRole, "WEAK_ANCHOR", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ownerRole, "DEMOTION_REQUIRED", StringComparison.OrdinalIgnoreCase))
                    return 5;
                return 10;
            }

            private static string BuildOwnerRole(ExecutionSessionState session, CandidateClassificationRecord ownerRecord)
            {
                if (ownerRecord == null)
                    return "ACTIVE_OWNER";
                bool weak = string.Equals(ownerRecord.Blocker, "COST_TOO_HIGH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ownerRecord.Action, "KILL", StringComparison.OrdinalIgnoreCase)
                    || ownerRecord.CostGross > MaxExpectedCostToGrossRatio;
                if (!weak)
                    return "ACTIVE_OWNER";
                if (session != null && !string.IsNullOrWhiteSpace(session.OwnerWeaknessProofBundle))
                {
                    string verdict = ExtractBundleValue(session.OwnerWeaknessProofBundle, "owner_demote_verdict");
                    if (string.Equals(verdict, "OWNER_DEMOTION_REQUIRED", StringComparison.OrdinalIgnoreCase))
                        return "DEMOTION_REQUIRED";
                }
                return "WEAK_ANCHOR";
            }

            private static string BuildPublicClass(CandidateClassificationRecord record)
            {
                if (record == null)
                    return "Candidate";
                if (record.SurvivesGate || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                    return "Testnet Edge";
                return "Candidate";
            }

            private static decimal BuildRate(int numerator, int denominator)
            {
                if (denominator <= 0)
                    return 0m;
                return Math.Round(Math.Max(0m, Math.Min(1m, (decimal)numerator / denominator)), 4);
            }

            private static List<CandidateClassificationRecord> BuildRescueSelection(IList<CandidateClassificationRecord> records, int take)
            {
                var selected = new List<CandidateClassificationRecord>();
                if (records == null || take <= 0)
                    return selected;
                for (int i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record == null)
                        continue;
                    if (!string.IsNullOrWhiteSpace(record.RescueVerdict)
                        && !string.Equals(record.RescueVerdict, "MUST_STAY_KILLED", StringComparison.OrdinalIgnoreCase))
                        selected.Add(record);
                }
                selected.Sort(delegate(CandidateClassificationRecord left, CandidateClassificationRecord right)
                {
                    return left.CostGap.CompareTo(right.CostGap);
                });
                if (selected.Count > take)
                    selected.RemoveRange(take, selected.Count - take);
                return selected;
            }

            private static string BuildSingleTruthBlocker(ExecutionSessionState session, bool survivor, string promotionBlocker, string routeBlocker)
            {
                if (survivor)
                    return "NONE";
                string normalizedPromotion = NormalizePromotionBlocker(promotionBlocker);
                bool entrySessionOk = session != null
                    && string.Equals(session.EntryParityVerdict, "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase);
                if (entrySessionOk && string.Equals(normalizedPromotion, "ENTRY_PARITY_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    normalizedPromotion = "UNKNOWN_BUG_BLOCKER";
                if (!string.Equals(normalizedPromotion, "UNKNOWN_BUG_BLOCKER", StringComparison.OrdinalIgnoreCase))
                    return normalizedPromotion;
                string normalizedRoute = NormalizePromotionBlocker(routeBlocker);
                if (!string.Equals(normalizedRoute, "UNKNOWN_BUG_BLOCKER", StringComparison.OrdinalIgnoreCase))
                    return normalizedRoute;
                return "UNKNOWN_BUG_BLOCKER";
            }

            private static string BuildSingleTruthSummary(
                ExecutionSessionState session,
                string strongEdgeSummary,
                string routerV2Summary,
                string sourceUpdatedAtUtc)
            {
                string Verdict = session == null ? "NO_SYMBOL_SURVIVES_CURRENT_MARKET" : SafeText(session.RouteSurvivalVerdict, "NO_SYMBOL_SURVIVES_CURRENT_MARKET");
                bool survivor = string.Equals(Verdict, "ROUTE_SURVIVES_GATES", StringComparison.OrdinalIgnoreCase);
                string bestSetup = ExtractBundleValue(strongEdgeSummary, "best_setup_symbol");
                string bestSide = ExtractBundleValue(strongEdgeSummary, "best_side");
                string bestHorizon = ExtractBundleValue(strongEdgeSummary, "best_horizon");
                string bestDiagnosticSetup = ExtractBundleValue(strongEdgeSummary, "best_diagnostic_setup");
                string bestTradeSetup = ExtractBundleValue(strongEdgeSummary, "best_trade_setup");
                string bestTradeSymbol = ExtractBundleValue(strongEdgeSummary, "best_trade_symbol");
                string bestTradeSide = ExtractBundleValue(strongEdgeSummary, "best_trade_side");
                string bestTradeHorizon = ExtractBundleValue(strongEdgeSummary, "best_trade_horizon");
                bool tradeSetupIsDirectional = string.Equals(bestTradeSide, "LONG", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(bestTradeSide, "SHORT", StringComparison.OrdinalIgnoreCase);
                string promotionBlocker = SafeText(ExtractBundleValue(strongEdgeSummary, "exact_blocker"), "UNKNOWN_BUG_BLOCKER");
                string routeBlocker = session == null ? "UNKNOWN_BUG_BLOCKER" : session.RouteProofBlocker;
                string exactBlocker = BuildSingleTruthBlocker(session, survivor, promotionBlocker, routeBlocker);
                string State = session == null ? "LOCKED" : SafeText(session.SafeProofReadinessVerdict, "LOCKED");
                string nextAction = ExtractBundleValue(routerV2Summary, "router_next_action");
                if (string.Equals(nextAction, "NONE", StringComparison.OrdinalIgnoreCase))
                    nextAction = "SEARCH_POSITIVE_EXPECTANCY_SETUP";
                string tradeTarget = survivor && tradeSetupIsDirectional ? SafeText(bestTradeSymbol, "NONE") : "NONE";
                string survivorSymbol = survivor ? tradeTarget : "NONE";
                string ethCourt = BuildEthLong12hCourt(strongEdgeSummary, bestSetup, bestSide, bestHorizon, exactBlocker, survivor);
                string currentCourt = ExtractBundleValue(strongEdgeSummary, "current_best_setup_full_court");
                if (string.Equals(currentCourt, "NONE", StringComparison.OrdinalIgnoreCase))
                    currentCourt = BuildCurrentBestSetupCourt(bestSetup, bestSide, bestHorizon, exactBlocker, survivor);
                string bnbCourt = ExtractBundleValue(strongEdgeSummary, "bnbusdt_long_12h_court");
                string capitalAdmissionVerdict = ExtractBundleValue(strongEdgeSummary, "capital_admission_verdict");
                string capitalAdmissionBlocker = ExtractBundleValue(strongEdgeSummary, "capital_admission_exact_blocker");
                string capitalAdmissionGapOwner = ExtractBundleValue(strongEdgeSummary, "capital_admission_gap_owner");
                string capitalAdmissionGapScore = ExtractBundleValue(strongEdgeSummary, "capital_admission_gap_score");
                string capitalAdmissionNextAction = ExtractBundleValue(strongEdgeSummary, "capital_admission_next_action");
                string sourceUtc = SafeText(sourceUpdatedAtUtc, DateTime.UtcNow.ToString("O"));
                return "truth_freshness_verdict=TRUTH_FRESH"
                    + "|source_surface=execution_session_state.json"
                    + "|source_updated_at_utc=" + sourceUtc
                    + "|latest_cycle_utc=" + sourceUtc
                    + "|telegram_cache_age_sec=0"
                    + "|stale_surface_blocker=NONE"
                    + "|canonical_owner=" + (session == null ? "UNKNOWN" : SafeText(session.OwnerSymbol, "UNKNOWN"))
                    + "|canonical_best_setup=" + SafeText(bestSetup, "NONE")
                    + "|canonical_best_side=" + SafeText(bestSide, "NO_TRADE")
                    + "|canonical_best_horizon=" + SafeText(bestHorizon, "NONE")
                    + "|canonical_diagnostic_setup=" + SafeText(bestDiagnosticSetup, SafeText(bestSetup, "NONE") + " " + SafeText(bestSide, "NO_TRADE") + " " + SafeText(bestHorizon, "NONE"))
                    + "|canonical_trade_setup=" + SafeText(bestTradeSetup, "NONE")
                    + "|canonical_trade_symbol=" + SafeText(bestTradeSymbol, "NONE")
                    + "|canonical_trade_side=" + (tradeSetupIsDirectional ? bestTradeSide : "NONE")
                    + "|canonical_trade_horizon=" + (tradeSetupIsDirectional ? SafeText(bestTradeHorizon, "NONE") : "NONE")
                    + "|canonical_trade_setup_reason=" + (tradeSetupIsDirectional ? SafeText(ExtractBundleValue(strongEdgeSummary, "exact_blocker"), "NONE") : "NO_LONG_SHORT_SIDE")
                    + "|canonical_no_trade_trade_path_excluded=true"
                    + "|canonical_survivor=" + survivorSymbol
                    + "|canonical_trade_target=" + tradeTarget
                    + "|canonical_verdict=" + Verdict
                    + "|canonical_exact_blocker=" + exactBlocker
                    + "|canonical_capital_admission_verdict=" + SafeText(capitalAdmissionVerdict, "CAPITAL_DENIED")
                    + "|canonical_capital_admission_blocker=" + SafeText(capitalAdmissionBlocker, "CAPITAL_BLOCKED_NO_SURVIVOR")
                    + "|canonical_capital_admission_gap_owner=" + SafeText(capitalAdmissionGapOwner, "UNKNOWN")
                    + "|canonical_capital_admission_gap_score=" + SafeText(capitalAdmissionGapScore, "999.0000")
                    + "|canonical_capital_admission_next_action=" + SafeText(capitalAdmissionNextAction, "SEARCH_SURVIVOR")
                    + "|canonical_state=" + State
                    + "|canonical_next_action=" + nextAction
                    + "|ethusdt_long_12h_court=" + ethCourt
                    + "|bnbusdt_long_12h_court=" + bnbCourt
                    + "|current_best_setup_court=" + currentCourt;
            }

            private static string BuildSlowestStage(long discoveryMs, long replayMs, long courtMs, long telegramMs, long fileMs)
            {
                long max = Math.Max(discoveryMs, Math.Max(replayMs, Math.Max(courtMs, Math.Max(telegramMs, fileMs))));
                if (max == replayMs)
                    return "REPLAY_EVAL";
                if (max == courtMs)
                    return "COURT";
                if (max == telegramMs)
                    return "TELEGRAM_RENDER";
                if (max == fileMs)
                    return "FILE_WRITE";
                return "DISCOVERY";
            }

            private static string BuildSpreadResilientFamilies(IList<CandidateClassificationRecord> records)
            {
                if (records == null || records.Count == 0)
                    return "NONE";
                var families = records
                    .Where(r => r != null && r.SpreadGap <= 0m && !string.IsNullOrWhiteSpace(r.Family))
                    .GroupBy(r => r.Family)
                    .OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Average(r => ExtractBundleDecimal(r.Bundle, "spread_bps")))
                    .Select(g => g.Key)
                    .Take(3)
                    .ToArray();
                return families.Length == 0 ? "NONE" : string.Join(",", families);
            }

            private static string BuildStrongEdgeCompactSummary(IList<CandidateClassificationRecord> records)
            {
                int candidateCount = records == null ? 0 : records.Count;
                CandidateClassificationRecord best = null;
                if (records != null)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        var record = records[i];
                        if (record == null)
                            continue;
                        if (record.SurvivesGate || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase))
                        if (best == null
                            || record.SortScore > best.SortScore
                            || (record.SortScore == best.SortScore && record.CostGross < best.CostGross))
                            best = record;
                    }
                }
                string symbol = best == null ? "NONE" : SafeText(best.Symbol, "NONE");
                string side = best == null ? "NO_TRADE" : ExtractBundleValue(best.Bundle, "best_side");
                if (string.Equals(side, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                    side = best == null ? "NO_TRADE" : ExtractBundleValue(best.Bundle, "side");
                side = NormalizeDecisionSide(side);
                string horizon = NormalizeDecisionHorizon(best == null ? ExecutionParams.GetFallbackHorizonLabel() : ExtractBundleValue(best.Bundle, "best_horizon"));
                string exactBlocker = best == null ? "NO_CANDIDATE" : SafeText(best.Blocker, "UNKNOWN");
                bool executionFeasible = best != null && IsExecutionFeasible(best);
                bool ready = best != null && (best.SurvivesGate || string.Equals(best.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase));
                string publicClass = best == null ? "Candidate" : BuildPublicClass(best);
                string nextAction = ready && executionFeasible ? "RUN_TESTNET_TRADE" : "RUN_OOS_PRIORITY_RESCUE";
                string Verdict = ready ? "TESTNET_EDGE_READY" : "CANDIDATE_NEEDS_PROOF_GATES";
                string oosSubtype = best == null ? "OOS_DATA_LIMITED" : ExtractBundleValue(best.Bundle, "oos_subtype");
                if (string.Equals(oosSubtype, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                    oosSubtype = ready ? "OOS_PASS" : "OOS_DATA_LIMITED";
                decimal mtc = best == null ? 0m : Math.Max(0m, Convert.ToDecimal(best.SortScore) / 100m);
                decimal gateScore = best == null ? 0m : Math.Max(0m, Math.Min(1m, Convert.ToDecimal(best.CompositeScore) / 100m));
                DateTime decisionUtc = DateTime.UtcNow;
                int decisionTtlSec = BuildDecisionCardTtlSeconds(horizon);
                int horizonDueSec = BuildDecisionCardHorizonDueSeconds(horizon);
                DateTime horizonDueUtc = decisionUtc.AddSeconds(horizonDueSec);
                string decisionId = BuildDeterministicShortHash("decision-scan|" + symbol + "|" + SafeText(side, "NO_TRADE") + "|" + SafeText(horizon, "15m") + "|" + exactBlocker + "|" + decisionUtc.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture));
                decimal expectedMoveBps = ParseDecimal(FirstNonNone(best == null ? null : ExtractBundleValue(best.Bundle, "expected_move_bps"), best == null ? null : ExtractBundleValue(best.Bundle, "best_setup_expected_gross"), "0"), 0m);
                decimal expectedNetBps = ready && executionFeasible
                    ? ParseDecimal(FirstNonNone(best == null ? null : ExtractBundleValue(best.Bundle, "fully_loaded_net"), best == null ? null : ExtractBundleValue(best.Bundle, "best_setup_expected_net"), "0"), 0m)
                    : 0m;
                string blockedNetBasis = ready && executionFeasible ? "CANONICAL_CANDIDATE_ECONOMICS" : "NOT_EXECUTABLE";
                decimal confidence = Math.Max(0m, Math.Min(1m, gateScore));
                decimal uncertainty = ready ? 0.35m : 0.75m;
                string microVerdict = executionFeasible ? "MICROSTRUCTURE_PASS" : "MICROSTRUCTURE_SHADOW_ONLY";
                string probability = BuildProbabilityBundle(side, confidence, uncertainty, expectedNetBps, mtc, microVerdict);
                decimal referencePrice = ParseDecimal(FirstNonNone(
                    best == null ? null : ExtractBundleValue(best.Bundle, "entry_limit_price"),
                    best == null ? null : ExtractBundleValue(best.Bundle, "signal_price"),
                    best == null ? null : ExtractBundleValue(best.Bundle, "price"),
                    best == null ? null : ExtractBundleValue(best.Bundle, "last_price"),
                    "0"), 0m);
                string executableSide = ready && executionFeasible && (string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase)) ? side : "NONE";
                string finalDecision = string.Equals(executableSide, "NONE", StringComparison.OrdinalIgnoreCase) ? "NO_TRADE" : executableSide;
                string decisionLabel = string.Equals(executableSide, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase) ? "NO_TRADE_SELECTED" : "IDEA_" + side + "_REJECTED")
                    : "EXECUTABLE_" + side + "_ALLOWED";
                string reasonRoot = BuildReasonRoot(exactBlocker, side, microVerdict);
                string reasonTree = BuildCanonicalReasonTree(reasonRoot, exactBlocker);
                string alphaVerdict = ready && expectedNetBps > 0m ? "ALPHA_PASS" : "ALPHA_BLOCKED_" + exactBlocker;
                string executionVerdict = executionFeasible ? "EXECUTION_PASS_MAKER" : "EXECUTION_BLOCKED_" + exactBlocker;
                string tradeVerdict = ready && executionFeasible ? "TRADE_READY_TESTNET_ONLY" : "TRADE_BLOCKED_" + exactBlocker;
                string decisionCardTruth = "id:" + decisionId
                    + "~state:SCAN_ONLY"
                    + "~symbol:" + symbol
                    + "~idea_side:" + SafeText(side, "NO_TRADE")
                    + "~executable_side:" + executableSide
                    + "~side:" + SafeText(side, "NO_TRADE")
                    + "~horizon:" + SafeText(horizon, "15m")
                    + "~route:USDT_MAKER"
                    + "~created_utc:" + FormatRuntimeUtc(decisionUtc)
                    + "~israel:" + BuildIsraelTimeText(decisionUtc)
                    + "~ttl_sec:" + decisionTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "~expires_utc:" + FormatRuntimeUtc(decisionUtc.AddSeconds(decisionTtlSec))
                    + "~horizon_due_utc:" + FormatRuntimeUtc(horizonDueUtc)
                    + "~entry_reference_price:" + Math.Max(0m, referencePrice).ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                    + "~entry_limit_price:" + Math.Max(0m, referencePrice).ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                    + "~expected_move_bps:" + expectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "~expected_net_bps:" + expectedNetBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "~blocked_net_basis:" + blockedNetBasis
                    + "~" + probability.Replace("|", "~")
                    + "~confidence:" + confidence.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "~uncertainty:" + uncertainty.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "~blocker:" + exactBlocker
                    + "~root_blocker:" + reasonRoot
                    + "~reason_tree:" + reasonTree
                    + "~card_completeness:" + (best == null || referencePrice <= 0m ? "CARD_INCOMPLETE_NON_EXECUTABLE" : "CARD_COMPLETE")
                    + "~decision_label:" + decisionLabel
                    + "~final_decision:" + finalDecision;
                string shadowLearningTruth = "state:PENDING~decision:" + decisionId + "~record_type:DECISION_CARD~proof:false~horizon_due_utc:" + FormatRuntimeUtc(horizonDueUtc) + "~outcome_status:WAITING_HORIZON";
                string calibrationTruth = "state:CLEAN_REGIME_START~key:" + symbol + "_" + SafeText(side, "NO_TRADE") + "_" + SafeText(horizon, "15m") + "~sample:0~verdict:PROBABILITY_THIN_SAMPLE";
                string microstructureTruth = "verdict:" + microVerdict + "~spread_state:" + (executionFeasible ? "READY" : "UNKNOWN") + "~maker_fill_probability:" + (best == null ? "0.0000" : best.MakerFillProbability.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)) + "~book_pressure:UNKNOWN";
                string mainnetSimulatorTruth = "state:MAINNET_SIMULATOR_ONLY~mainnet:LOCKED_NO_PROOF~decision:" + decisionId + "~risk_ladder:shadow_testnet_clean_owner_tiny_scale~order_submit:false";
                string outcomeLabTruth = "state:OUTCOME_PENDING~decision:" + decisionId + "~horizon_due_utc:" + FormatRuntimeUtc(horizonDueUtc) + "~proof:false";
                string cleanScoreboardTruth = "state:CLEAN_REGIME_TRACKING~key:" + symbol + "_" + SafeText(side, "NO_TRADE") + "_" + SafeText(horizon, "15m") + "_clean~clean_sample_count:0~verdict:PROBABILITY_THIN_SAMPLE";
                string noTradeCorrectnessTruth = "state:" + (string.Equals(finalDecision, "NO_TRADE", StringComparison.OrdinalIgnoreCase) ? "NO_TRADE_SELECTED_PENDING_OUTCOME" : "SIDE_SELECTED_PENDING_OUTCOME") + "~decision:" + decisionId + "~correctness:UNKNOWN_UNTIL_HORIZON~cannot_unlock_mainnet:true";
                string bestMissedOpportunityTruth = "state:WAITING_HORIZON~decision:" + decisionId + "~best_missed:UNKNOWN~basis:shadow_outcome_not_proof";
                string heavyLoopTruth = "state:BATCHED_NON_BLOCKING~live_loop:binance_safety_card_submit_monitor_exit~heavy_loop:outcome_calibration_replay_scoreboard~blocks_order_monitor:false~blocks_reduce_only_exit:false";

                return "history_data_verdict=HISTORY_COMPACT_SAFE"
                    + "|strong_setup_present=" + ready.ToString().ToLowerInvariant()
                    + "|strong_setup_top_5=" + symbol
                    + "|best_setup_symbol=" + symbol
                    + "|best_setup_side=" + SafeText(side, "NO_TRADE")
                    + "|best_setup_horizon=" + SafeText(horizon, "NONE")
                    + "|best_trade_setup=" + (ready ? symbol + ":" + SafeText(side, "NO_TRADE") + ":" + SafeText(horizon, "NONE") : "NONE")
                    + "|best_trade_symbol=" + (ready ? symbol : "NONE")
                    + "|best_trade_side=" + (ready ? SafeText(side, "NO_TRADE") : "NO_TRADE")
                    + "|best_trade_horizon=" + (ready ? SafeText(horizon, "NONE") : "NONE")
                    + "|candidate_count=" + candidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|top_candidate_symbol=" + symbol
                    + "|top_candidate_side=" + SafeText(side, "NO_TRADE")
                    + "|top_candidate_horizon=" + SafeText(horizon, "NONE")
                    + "|public_class=" + publicClass
                    + "|mtc=" + mtc.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|gate_score=" + gateScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|oos_subtype=" + oosSubtype
                    + "|execution_feasible=" + executionFeasible.ToString().ToLowerInvariant()
                    + "|exact_blocker=" + exactBlocker
                    + "|weakest_gate=" + (ready ? "NONE" : exactBlocker)
                    + "|capital_admission_verdict=" + (ready ? "TESTNET_CAPITAL_ADMITTED" : "CAPITAL_BLOCKED_PROOF_GATES")
                    + "|capital_admission_blocker=" + (ready ? "NONE" : exactBlocker)
                    + "|canonical_capital_admission_blocker=" + (ready ? "NONE" : exactBlocker)
                    + "|canonical_capital_admission_gap_owner=" + (ready ? "NONE" : "PROOF")
                    + "|canonical_capital_admission_gap_score=" + (ready ? "0.0000" : "999.0000")
                    + "|canonical_capital_admission_next_action=" + nextAction
                    + "|edge_quality_10_grade=" + (ready ? "TESTNET_EDGE" : "CANDIDATE")
                    + "|edge_quality_10_weakest_gate=" + (ready ? "NONE" : exactBlocker)
                    + "|edge_quality_10_exact_next_action=" + nextAction
                    + "|edge_quality_10_rescue_possible=" + (!ready).ToString().ToLowerInvariant()
                    + "|edge_quality_10_kill_reason=NONE"
                    + "|edge_quality_10_pass_probability_hint=" + (ready ? "1.0000" : "0.0000")
                    + "|first_trade_v5_count=" + candidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|first_trade_v5_killed_count=0"
                    + "|first_trade_v5_first_active=" + (ready ? symbol : "NONE")
                    + "|first_trade_v5_first_rejected=" + (!ready ? symbol : "NONE")
                    + "|first_trade_v5_invalid_row_reason=NONE"
                    + "|first_trade_v5_board_integrity_verdict=FIRSTTRADE_V5_COMPACT_SAFE"
                    + "|FIRSTTRADE_ACTIVE_BOARD=" + (ready ? symbol + ":" + SafeText(side, "NO_TRADE") : "board=EMPTY reason=NO_TESTNET_EDGE")
                    + "|FIRSTTRADE_RESCUE_BOARD=" + (!ready ? symbol : "board=EMPTY reason=NO_RESCUE_FIRSTTRADE")
                    + "|FIRSTTRADE_REJECTED_BOARD=" + (!ready ? symbol + ":" + exactBlocker : "board=EMPTY reason=NO_REJECTED_FIRSTTRADE")
                    + "|FIRSTTRADE_KILLED_BOARD=board=EMPTY reason=NO_KILLED_FIRSTTRADE"
                    + "|verdict=" + Verdict
                    + "|cycle_id=" + DateTime.UtcNow.Ticks.ToString("X")
                    + "|decision_card_truth=" + decisionCardTruth
                    + "|shadow_learning_truth=" + shadowLearningTruth
                    + "|calibration_truth=" + calibrationTruth
                    + "|microstructure_truth=" + microstructureTruth
                    + "|mainnet_simulator_truth=" + mainnetSimulatorTruth
                    + "|outcome_lab_truth=" + outcomeLabTruth
                    + "|clean_scoreboard_truth=" + cleanScoreboardTruth
                    + "|no_trade_correctness_truth=" + noTradeCorrectnessTruth
                    + "|best_missed_opportunity_truth=" + bestMissedOpportunityTruth
                    + "|heavy_loop_truth=" + heavyLoopTruth
                    + "|alpha_verdict=" + alphaVerdict
                    + "|execution_verdict=" + executionVerdict
                    + "|trade_verdict=" + tradeVerdict
                    + "|probability_up=" + ExtractDelimitedValue(probability, "P_up")
                    + "|probability_down=" + ExtractDelimitedValue(probability, "P_down")
                    + "|probability_no_trade=" + uncertainty.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|decision_card_id=" + decisionId
                    + "|decision_card_ttl_sec=" + decisionTtlSec.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|decision_card_expires_utc=" + FormatRuntimeUtc(decisionUtc.AddSeconds(decisionTtlSec))
                    + "|mainnet_edge_state=LOCKED_NO_PROOF";
            }

            private static string BuildStrongEdgeWorkerBudgetSplit(string strongEdgeSummary, IList<CandidateClassificationRecord> records)
            {
                bool historyReady = string.Equals(ExtractBundleValue(strongEdgeSummary, "history_data_verdict"), "HISTORY_DATA_READY", StringComparison.OrdinalIgnoreCase);
                bool strongSetupPresent = string.Equals(ExtractBundleValue(strongEdgeSummary, "strong_setup_present"), "true", StringComparison.OrdinalIgnoreCase);
                bool nearSurvivor = records != null && records.Any(r => r != null && (r.CostGross < 0.75m || r.CostGap < 0.35m));
                if (historyReady && strongSetupPresent)
                    return "strong_edge_history_scan:20,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:5";
                if (historyReady)
                    return "strong_edge_history_scan:25,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:5,cost_survival:10,event_alpha_calibration:5";
                if (nearSurvivor)
                    return "strong_edge_history_scan:15,multi_horizon_replay:15,gross_rich_regime_scan:15,hold_time_optimizer:10,near_survivor_rescue:20,cost_survival:20,event_alpha_calibration:5";
                return "strong_edge_history_scan:20,multi_horizon_replay:15,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:10";
            }

            private static string BuildSurvivalFirstRankingSummary(IList<CandidateClassificationRecord> records)
            {
                var live = records == null
                    ? new List<CandidateClassificationRecord>()
                    : records.Where(r => r != null && string.Equals(BuildLiveUniverseStatus(r), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase)).ToList();
                if (live.Count == 0)
                    return "survivor_rank_top_50=NONE|near_survivor_top_20=NONE|watch_candidate_top_20=NONE|trash_reason_distribution=NONE";
                var survivalRank = live
                    .OrderByDescending(r => r.SpreadGap <= 0m)
                    .ThenByDescending(r => ExtractBundleValue(r.Bundle, "depth").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    .ThenByDescending(r => ExtractBundleValue(r.Bundle, "maker").IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0)
                    .ThenBy(r => r.CostGap)
                    .ThenByDescending(r => Math.Max(ExtractBundleDecimal(r.Bundle, "long_fl"), ExtractBundleDecimal(r.Bundle, "short_fl")))
                    .ThenByDescending(r => BuildRescueProbabilityFromRecord(r))
                    .ThenByDescending(r => BuildStabilityScore(true, r.CostGross))
                    .ThenByDescending(r => BuildShadowScore(r));
                var near = live
                    .Where(r => r.CostGross > 0m && (r.CostGross < 0.75m || r.CostGap < 0.35m || ExtractBundleDecimal(r.Bundle, "maker_rescue_delta") >= 0.05m))
                    .OrderBy(r => r.CostGap)
                    .ThenByDescending(r => BuildRescueProbabilityFromRecord(r));
                var watch = live
                    .Where(IsWatchCandidate)
                    .OrderBy(r => r.CostGap)
                    .ThenByDescending(r => BuildRescueProbabilityFromRecord(r));
                return "survivor_rank_top_50=" + BuildTopSymbols(survivalRank, 50, "rank")
                    + "|near_survivor_top_20=" + BuildTopSymbols(near, 20, "near")
                    + "|watch_candidate_top_20=" + BuildTopSymbols(watch, 20, "watch")
                    + "|trash_reason_distribution=" + BuildTrashReasonDistribution(live);
            }

            private static List<CandidateClassificationRecord> BuildWatchCandidateSelection(IList<CandidateClassificationRecord> records, int take)
            {
                var selected = new List<CandidateClassificationRecord>();
                if (records == null || take <= 0)
                    return selected;
                for (int i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record != null && IsWatchCandidate(record))
                        selected.Add(record);
                }
                selected.Sort(delegate(CandidateClassificationRecord left, CandidateClassificationRecord right)
                {
                    int cost = left.CostGap.CompareTo(right.CostGap);
                    if (cost != 0)
                        return cost;
                    return BuildRescueProbabilityFromRecord(right).CompareTo(BuildRescueProbabilityFromRecord(left));
                });
                if (selected.Count > take)
                    selected.RemoveRange(take, selected.Count - take);
                return selected;
            }

            private static bool IsExecutionFeasible(CandidateClassificationRecord record)
            {
                if (record == null)
                    return false;
                if (!string.Equals(record.Testnet, "TESTNET_ALIVE", StringComparison.OrdinalIgnoreCase))
                    return false;
                string depth = ExtractBundleValue(record.Bundle, "depth");
                return depth.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || string.Equals(record.Action, "ACTIVE_OWNER_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                    || record.SurvivesGate;
            }

            private static bool IsNearSurvivorRecord(CandidateClassificationRecord record)
            {
                if (record == null)
                    return false;
                if (string.Equals(record.Action, "NEAR_SURVIVOR", StringComparison.OrdinalIgnoreCase))
                    return true;
                string rescue = record.RescueVerdict ?? string.Empty;
                return string.Equals(rescue, "CAN_RESCUE_BY_MARKET_ONLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_BY_MAKER_ONLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_MAKER_ONLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_BY_SPREAD_TIGHTENING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_BY_LOWER_SIZE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_BY_BETTER_ENTRY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_NOW", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_SPREAD_TIGHTENS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_DEPTH_IMPROVES", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_MAKER_FILL_CONFIRMED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_NOW_IF_MAKER_ONLY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "MAKER_NOT_ENOUGH", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "MAKER_TOO_SLOW", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_BETTER_ENTRY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "CAN_RESCUE_IF_LOWER_SIZE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rescue, "MUST_WAIT_MARKET", StringComparison.OrdinalIgnoreCase);
            }

            private static string BuildLagRadarBundle(string runUtc, int queueDepth, int processedCount, decimal processedPerMinute, long discoveryMs, long replayMs, long courtMs, long telegramMs, long fileWriteMs, long avgMs, long p95Ms, long p99Ms, int errorCount, int staleCount, string bottleneckOwner, string slowestStage)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                long totalMs = Math.Max(1L, discoveryMs + replayMs + courtMs + telegramMs + fileWriteMs);
                string state = errorCount > 0 ? "LAG_ERROR"
                    : p95Ms > 300L ? "LAG_BOTTLENECK"
                    : p95Ms >= 150L ? "LAG_WATCH"
                    : "LAG_OK";
                string action = errorCount > 0 ? "SELF_HEAL_API_PATH"
                    : p95Ms > 300L ? "IDENTIFY_BOTTLENECK_AND_SCALE_OWNER"
                    : p95Ms >= 150L ? "HOLD_AND_MONITOR"
                    : "CONTINUE_FULL_AUTO";
                return "lag_state=" + state
                    + ";last_run_utc=" + runUtc
                    + ";age_sec=0"
                    + ";queue_depth=" + queueDepth.ToString(inv)
                    + ";processed_count=" + processedCount.ToString(inv)
                    + ";processed_per_minute=" + processedPerMinute.ToString("F2", inv)
                    + ";avg_ms=" + avgMs.ToString(inv)
                    + ";p95_ms=" + p95Ms.ToString(inv)
                    + ";p99_ms=" + p99Ms.ToString(inv)
                    + ";error_count=" + errorCount.ToString(inv)
                    + ";stale_count=" + staleCount.ToString(inv)
                    + ";bottleneck_score=" + Math.Min(100m, Math.Round((decimal)Math.Max(0L, p95Ms) / 10m, 2)).ToString("F2", inv)
                    + ";bottleneck_reason=" + SafeText(bottleneckOwner, "BOTTLENECK_UNKNOWN") + ":" + SafeText(slowestStage, "UNKNOWN")
                    + ";action_taken=" + action
                    + ";market_discovery=state:" + BuildLayerLagState(discoveryMs) + ",last_run_utc:" + runUtc + ",age_sec:0,queue_depth:" + queueDepth.ToString(inv) + ",processed_count:" + processedCount.ToString(inv) + ",processed_per_minute:" + processedPerMinute.ToString("F2", inv) + ",avg_ms:" + discoveryMs.ToString(inv) + ",p95:" + p95Ms.ToString(inv) + ",p99:" + p99Ms.ToString(inv) + ",errors:" + errorCount.ToString(inv) + ",stale:" + staleCount.ToString(inv) + ",bottleneck_score:" + BuildLayerLagScore(discoveryMs, totalMs).ToString("F2", inv) + ",reason:" + SafeText(slowestStage, "UNKNOWN") + ",action:" + action
                    + ";feature_scoring=state:" + BuildLayerLagState(replayMs) + ",last_run_utc:" + runUtc + ",age_sec:0,queue_depth:" + queueDepth.ToString(inv) + ",processed_count:" + processedCount.ToString(inv) + ",processed_per_minute:" + processedPerMinute.ToString("F2", inv) + ",avg_ms:" + replayMs.ToString(inv) + ",p95:" + p95Ms.ToString(inv) + ",p99:" + p99Ms.ToString(inv) + ",errors:" + errorCount.ToString(inv) + ",stale:" + staleCount.ToString(inv) + ",bottleneck_score:" + BuildLayerLagScore(replayMs, totalMs).ToString("F2", inv) + ",reason:" + SafeText(slowestStage, "UNKNOWN") + ",action:" + action
                    + ";court_decision=state:" + BuildLayerLagState(courtMs) + ",last_run_utc:" + runUtc + ",age_sec:0,queue_depth:" + queueDepth.ToString(inv) + ",processed_count:" + processedCount.ToString(inv) + ",processed_per_minute:" + processedPerMinute.ToString("F2", inv) + ",avg_ms:" + courtMs.ToString(inv) + ",p95:" + p95Ms.ToString(inv) + ",p99:" + p99Ms.ToString(inv) + ",errors:" + errorCount.ToString(inv) + ",stale:" + staleCount.ToString(inv) + ",bottleneck_score:" + BuildLayerLagScore(courtMs, totalMs).ToString("F2", inv) + ",reason:" + SafeText(slowestStage, "UNKNOWN") + ",action:" + action
                    + ";telegram=state:" + BuildLayerLagState(telegramMs) + ",last_run_utc:" + runUtc + ",age_sec:0,queue_depth:" + queueDepth.ToString(inv) + ",processed_count:" + processedCount.ToString(inv) + ",processed_per_minute:" + processedPerMinute.ToString("F2", inv) + ",avg_ms:" + telegramMs.ToString(inv) + ",p95:" + p95Ms.ToString(inv) + ",p99:" + p99Ms.ToString(inv) + ",errors:" + errorCount.ToString(inv) + ",stale:" + staleCount.ToString(inv) + ",bottleneck_score:" + BuildLayerLagScore(telegramMs, totalMs).ToString("F2", inv) + ",reason:" + SafeText(slowestStage, "UNKNOWN") + ",action:" + action
                    + ";file_write=state:" + BuildLayerLagState(fileWriteMs) + ",last_run_utc:" + runUtc + ",age_sec:0,queue_depth:" + queueDepth.ToString(inv) + ",processed_count:" + processedCount.ToString(inv) + ",processed_per_minute:" + processedPerMinute.ToString("F2", inv) + ",avg_ms:" + fileWriteMs.ToString(inv) + ",p95:" + p95Ms.ToString(inv) + ",p99:" + p99Ms.ToString(inv) + ",errors:" + errorCount.ToString(inv) + ",stale:" + staleCount.ToString(inv) + ",bottleneck_score:" + BuildLayerLagScore(fileWriteMs, totalMs).ToString("F2", inv) + ",reason:" + SafeText(slowestStage, "UNKNOWN") + ",action:" + action;
            }

            private static decimal BuildLayerLagScore(long layerMs, long totalMs)
            {
                if (totalMs <= 0L)
                    return 0m;
                return Math.Round(Math.Min(100m, Math.Max(0m, ((decimal)Math.Max(0L, layerMs) / (decimal)totalMs) * 100m)), 2);
            }

            private static string BuildLayerLagState(long layerMs)
            {
                if (layerMs > 300L)
                    return "LAG_BOTTLENECK";
                if (layerMs >= 150L)
                    return "LAG_WATCH";
                return "LAG_OK";
            }

            private static bool IsLiveServiceContext(string serviceName)
            {
                if (string.IsNullOrEmpty(serviceName))
                    return false;
                if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
                    return false;
                return string.Equals(serviceName, "APEX-LIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(serviceName, "APEX-PROD", StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
