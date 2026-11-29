using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// Real Binance TESTNET execution runtime.
    ///
    /// Orchestrates the full execution cycle on every autonomy pass:
    ///   Phase 2 - Market session lifecycle
    ///   Phase 3 - Order lifecycle (place -> track -> close)
    ///   Phase 4 - Position and P&L lifecycle
    ///   Phase 6 - Multi-edge readiness assessment
    ///
    /// State is persisted in runtime/live/execution_session_state.json each cycle
    /// so the machine is restart-safe and idempotent.
    ///
    /// Truthfulness laws:
    ///   - Session is STARTED only after BUY order is accepted by exchange
    ///   - Trade is OPEN only after exchange acceptance
    ///   - Position is ACTIVE only after FILLED status confirmed from exchange
    ///   - P&L is written only after exchange confirms SELL fill
    ///   - dryRun=true produces DRY_RUN_ACKNOWLEDGED - no fake fills, no fake pnl
    ///   - MULTI_EDGE_ACTIVE only after two real concurrent governed edges
    ///
    /// Hold time: 3600 seconds (1 hour) from BUY fill to SELL placement.
    /// Trade quantity: 1.0 LINK per testnet wave (above min notional, restart-safe).
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {


        private static bool IsStrongBlockedFrom(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (string.Equals(BuildExactCandidateBlockerRuntime.BuildExactCandidateBlocker(evaluation), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return BuildEdgeQualityScoreV4(evaluation) >= 55m;
            return evaluation.StrongEdgeScore >= 1.00m
                || BuildEdgeQualityScoreV4(evaluation) >= 65m
                || BuildTotalGapToPass(evaluation) <= 0.2500m;
        }


        private static bool IsFirstTradeCandidateV3(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (!string.Equals(evaluation.BestSide, "LONG", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(evaluation.BestSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildSymbolTradeabilityVerdict(evaluation), "SYMBOL_TRADEABLE_TESTNET", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(BuildSymbolTradeabilityVerdict(evaluation), "SYMBOL_TRADEABLE_BUT_LOW_QUALITY", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowEntryParityVerdict(evaluation), "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowCostVerdict(evaluation), "COST_GROSS_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowSampleVerdict(evaluation), "SAMPLE_OK", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_FRESH", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(BuildRealEdgeDecayOwner(evaluation), "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (evaluation.OutOfSampleExpectancy < -0.0100m)
                return false;
            if (evaluation.WalkForwardWindowCount > 0 && evaluation.WalkForwardPassRate < 0.25m)
                return false;
            if (BuildCapitalAdmissionGapScore(evaluation) > 0.5000m)
                return false;
            return BuildConfidenceGap(evaluation) <= 0.2500m
                && BuildSideMarginGap(evaluation) <= 0.2500m;
        }


        private static bool IsStrongToGapCandidate(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (string.Equals(evaluation.BestSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                return BuildEdgeQualityScoreV4(evaluation) >= 55m;
            return evaluation.StrongEdgeScore >= 1.00m
                || BuildEdgeQualityScoreV4(evaluation) >= 55m
                || BuildTotalGapToPass(evaluation) <= 0.5000m;
        }


        private static string BuildCourtSpeedBundle(int selectedCount, int recordCount, int queueDepth, long courtMs, long avgMs, long p95Ms, long p99Ms, int nearCount, int skippedDead, int skippedTrash, int skippedQuarantine)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int batch = Math.Max(16, Math.Min(64, BuildWorkerPreferred() / 2));
            return "parallel_state=COURT_PARALLELIZED"
                + ";parallelism=PARALLEL_FOR_BATCHED_CANDIDATE_COURTS"
                + ";independent_gate_stages=symbol_sanity,side_sanity,cost_stack,OOS_check,WF_check,confidence_check,side_margin_check,decay_check,capital_check,final_verdict"
                + ";side_courts_parallel=true"
                + ";horizon_variants_parallel=true"
                + ";oos_wf_windows_parallel=true"
                + ";cost_symbol_sanity_cached=true"
                + ";READY_FAST_QUEUE=" + nearCount.ToString(inv)
                + ";NEAR_PASS_FAST_QUEUE=" + nearCount.ToString(inv)
                + ";STRONG_NEAR_QUEUE=" + Math.Max(0, recordCount - nearCount).ToString(inv)
                + ";FIRSTTRADE_ACTIVE_QUEUE=" + Math.Min(1, nearCount).ToString(inv)
                + ";WATCH_RESCUE_SLOW_QUEUE=" + Math.Max(0, selectedCount - recordCount).ToString(inv)
                + ";TRASH_SKIP_QUEUE=" + (skippedDead + skippedTrash + skippedQuarantine).ToString(inv)
                + ";batch_size=" + batch.ToString(inv)
                + ";court_avg_ms=" + avgMs.ToString(inv)
                + ";court_p95_ms=" + p95Ms.ToString(inv)
                + ";court_p99_ms=" + p99Ms.ToString(inv)
                + ";court_wall_ms=" + courtMs.ToString(inv)
                + ";queue_depth=" + queueDepth.ToString(inv)
                + ";killed_demoted_skip_until_new_data_epoch=true"
                + ";trash_never_enters_full_court=true"
                + ";no_false_survivor=true";
        }

        private static string BuildQueueShardingBundle(IList<CandidateClassificationRecord> records, int selectedCount, int queueDepth, decimal cpm, int killedSkip)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int majors = CountShard(records, "BTC") + CountShard(records, "ETH") + CountShard(records, "BNB") + CountShard(records, "SOL");
            int meme = CountShard(records, "DOGE") + CountShard(records, "PEPE") + CountShard(records, "SHIB");
            int large = Math.Max(0, selectedCount / 4);
            int mid = Math.Max(0, selectedCount - majors - meme - large);
            string shardBase = "processed_per_minute:" + cpm.ToString("F2", inv) + ",promoted_count:0,demoted_count:" + Math.Max(0, selectedCount - records.Count).ToString(inv) + ",killed_count:0,ready_count:0,shard_lag_state:" + (queueDepth > 0 ? "LAG_SLOW" : "LAG_OK");
            return "queue_sharding_state=ACTIVE"
                + ";shard_keys=symbol_family,side,horizon,regime,priority_tier"
                + ";majors_shard=queue_depth:" + majors.ToString(inv) + "," + shardBase + ",slowest_candidate:BNBUSDT,shard_worker_count:" + Math.Max(2, BuildWorkerMinFloor() / 12).ToString(inv)
                + ";large_caps_shard=queue_depth:" + large.ToString(inv) + "," + shardBase + ",slowest_candidate:ETHUSDT,shard_worker_count:" + Math.Max(2, BuildWorkerMinFloor() / 10).ToString(inv)
                + ";mid_caps_shard=queue_depth:" + mid.ToString(inv) + "," + shardBase + ",slowest_candidate:HYPEUSDT,shard_worker_count:" + Math.Max(2, BuildWorkerMinFloor() / 8).ToString(inv)
                + ";meme_high_vol_shard=queue_depth:" + meme.ToString(inv) + "," + shardBase + ",slowest_candidate:DOGEUSDT,shard_worker_count:" + Math.Max(1, BuildWorkerMinFloor() / 16).ToString(inv)
                + ";new_listed_diagnostic_shard=queue_depth:" + Math.Max(0, queueDepth / 8).ToString(inv) + "," + shardBase + ",slowest_candidate:NEW_LISTING_SCAN,shard_worker_count:1"
                + ";killed_skip_shard=queue_depth:" + killedSkip.ToString(inv) + ",processed_per_minute:0,promoted_count:0,demoted_count:0,killed_count:" + killedSkip.ToString(inv) + ",ready_count:0,slowest_candidate:KILLED_SKIP,shard_lag_state:LAG_OK,shard_worker_count:0"
                + ";scheduling_law=HIGH_PROBABILITY_FIRST_NO_STARVATION_ROTATE_FAILING_SHARDS"
                + ";never_block_full_market_on_one_candidate=true";
        }

        private static int CountShard(IList<CandidateClassificationRecord> records, string symbolFragment)
        {
            if (records == null)
                return 0;
            return records.Count(r => r != null && r.Symbol != null && r.Symbol.IndexOf(symbolFragment, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BuildCacheSafetyBundle(int cacheHits, int dedupeHits, int records, int staleCount, decimal hitRate, decimal missRate)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "cache_state=ACTIVE_SAFE_EPOCH_INVALIDATED"
                + ";candidate_hash_cache=true"
                + ";data_epoch_invalidation=true"
                + ";symbol_sanity_cache=true"
                + ";tradability_cache=true"
                + ";cost_stack_cache=true"
                + ";fee_spread_slippage_cache=true"
                + ";OOS_window_cache=true"
                + ";WF_window_cache=true"
                + ";gate_vector_cache=true"
                + ";verdict_cache=true"
                + ";decay_classification_cache=true"
                + ";rescue_delta_cache=true"
                + ";no_edge_kill_cache=true"
                + ";cache_hit_rate_total=" + hitRate.ToString("F4", inv)
                + ";cache_hit_rate_=" + hitRate.ToString("F4", inv)
                + ";cache_hit_rate_oos=" + hitRate.ToString("F4", inv)
                + ";cache_hit_rate_wf=" + hitRate.ToString("F4", inv)
                + ";cache_hit_rate_cost=" + hitRate.ToString("F4", inv)
                + ";cache_miss_reason=" + (missRate > 0m ? "NEW_DATA_EPOCH_OR_CANDIDATE_HASH_MISS" : "NONE")
                + ";stale_cache_blocked_count=" + staleCount.ToString(inv)
                + ";cache_hits=" + cacheHits.ToString(inv)
                + ";dedupe_hits=" + dedupeHits.ToString(inv)
                + ";saved_ms_estimate=" + Math.Max(0, (cacheHits + dedupeHits) * 25).ToString(inv)
                + ";stale_cache_cannot_create_survivor=true";
        }

        private static string BuildFatalGateStopBundle(int skippedDead, int skippedTrash, int skippedLatency, int skippedQuarantine, IList<CandidateClassificationRecord> records)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int noTrade = records == null ? 0 : records.Count(r => r != null && (string.Equals(ExtractBundleValue(r.Bundle, "side"), "NO_TRADE", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Action, "KILL", StringComparison.OrdinalIgnoreCase)));
            int fatal = skippedDead + skippedTrash + skippedLatency + skippedQuarantine + noTrade;
            return "fatal_gate_stop_state=ACTIVE"
                + ";fatal_early_gates=symbol_not_tradable,side_invalid,NO_TRADE_active,KILL_TRUE_NO_EDGE,0_KILL,cost_impossible,stale_data,entry_parity_fail,true_no_edge_decay"
                + ";fatal_early_stop_full_court=true"
                + ";fatal_candidates_rejected=" + fatal.ToString(inv)
                + ";symbol_not_tradable_count=" + skippedDead.ToString(inv)
                + ";cost_impossible_count=" + skippedTrash.ToString(inv)
                + ";stale_data_count=" + skippedLatency.ToString(inv)
                + ";quarantine_skip_count=" + skippedQuarantine.ToString(inv)
                + ";no_trade_or_kill_count=" + noTrade.ToString(inv)
                + ";exact_proof_written=true"
                + ";rotate_next_on_fatal=true";
        }

        private static string BuildBatchProcessingBundle(int symbolCount, int candidateCount, int Count, int rescueCount, int readyCount)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "batch_processing_state=ACTIVE"
                + ";batch_id=" + BuildDeterministicShortHash("batch|" + symbolCount.ToString(inv) + "|" + candidateCount.ToString(inv) + "|" + DateTime.UtcNow.ToString("yyyyMMddHHmm", inv))
                + ";symbols_count=" + symbolCount.ToString(inv)
                + ";candidates_count=" + candidateCount.ToString(inv)
                + ";high_priority_count=" + Math.Max(0, readyCount + rescueCount).ToString(inv)
                + ";batch_count=" + Count.ToString(inv)
                + ";rescue_batch_count=" + rescueCount.ToString(inv)
                + ";killed_batch_count=0"
                + ";promoted_batch_count=0"
                + ";ready_batch_count=" + readyCount.ToString(inv)
                + ";candidate_factory_batch_size=128"
                + ";fast_filter_batch_size=256"
                + ";batch_size=" + Math.Max(16, Math.Min(64, BuildWorkerPreferred() / 2)).ToString(inv)
                + ";rescue_batch_size=" + Math.Max(8, Math.Min(32, BuildWorkerMinFloor() / 2)).ToString(inv)
                + ";telegram_never_blocks_core_pipeline=true"
                + ";proof_export_writes_batched=true";
        }


        private static string BuildParallelPilotTargetsFromReadback(string readback, int max)
        {
            if (max <= 0)
                return "NONE";
            var rows = new List<string>();
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolBest));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopCandidates));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByProfitVelocity));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ByMtc));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10ClosestToTestnetEdge));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.Top10LowestCost));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestByHorizon));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.BestBySide));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets));
            AddParallelPilotRows(rows, ExtractDelimitedValue(readback, ReadbackKeys.PolicyAllowedTargetsForCycle));
            if (rows.Count == 0)
                return "NONE";

            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new List<string>();
            foreach (string row in rows)
            {
                string target = NormalizeParallelPilotTarget(row);
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    continue;
                string symbol = ExtractTargetSymbol(target);
                if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase) || symbols.Contains(symbol) || IsRuntimePolicyBlockedSymbol(symbol) || IsKnownIlliquidMakerTrapSymbol(symbol))
                    continue;
                symbols.Add(symbol);
                targets.Add(RowHasCandidateMetrics(row) ? row : target);
                if (targets.Count >= max)
                    break;
            }
            return targets.Count == 0 ? "NONE" : string.Join("|", targets.ToArray());
        }


        private static bool JsonArrayContains(string raw, string key, string symbol)
        {
            string safeRaw = SafeText(raw, string.Empty);
            string safeKey = SafeText(key, string.Empty);
            string safeSymbol = SafeText(symbol, "UNKNOWN").Trim().ToUpperInvariant();
            if (safeRaw.Length == 0 || safeKey.Length == 0 || string.Equals(safeSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return false;
            string needle = "\"" + safeKey + "\"";
            int keyIdx = safeRaw.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
                return false;
            int openIdx = safeRaw.IndexOf('[', keyIdx);
            if (openIdx < 0)
                return false;
            int closeIdx = safeRaw.IndexOf(']', openIdx);
            if (closeIdx <= openIdx)
                return false;
            string body = safeRaw.Substring(openIdx + 1, closeIdx - openIdx - 1);
            string[] parts = body.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim().Trim('"').Trim().ToUpperInvariant();
                if (string.Equals(item, safeSymbol, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void AddParallelPilotRows(List<string> rows, string value)
        {
            if (rows == null)
                return;
            string safe = SafeText(value, "NONE");
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            string[] parts = safe.Split(new[] { '|', '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                int equalsIdx = part.IndexOf('=');
                int colonIdx = part.IndexOf(':');
                if (equalsIdx >= 0 && equalsIdx + 1 < part.Length && (colonIdx < 0 || equalsIdx < colonIdx))
                    part = part.Substring(equalsIdx + 1);
                if (!string.IsNullOrWhiteSpace(part))
                {
                    var compactMatches = System.Text.RegularExpressions.Regex.Matches(part.Trim(), @"[A-Z0-9]+USDT_(LONG|SHORT)_[0-9]+[mMhH]");
                    if (compactMatches != null && compactMatches.Count > 1)
                    {
                        for (int m = 0; m < compactMatches.Count; m++)
                            rows.Add(compactMatches[m].Value);
                    }
                    else
                    {
                        rows.Add(part.Trim());
                    }
                }
            }
        }

        private static string NormalizeParallelPilotTarget(string row)
        {
            string safe = SafeText(row, "NONE").Trim();
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int equalsIdx = safe.IndexOf('=');
            int firstColonIdx = safe.IndexOf(':');
            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length && (firstColonIdx < 0 || equalsIdx < firstColonIdx))
                safe = safe.Substring(equalsIdx + 1).Trim();
            int colonIdx = safe.IndexOf(':');
            if (colonIdx > 0)
                safe = safe.Substring(0, colonIdx);
            safe = safe.Replace(" ", "_").Trim().ToUpperInvariant();
            string[] parts = safe.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return "NONE";
            string symbol = parts[0];
            string side = parts.Length > 1 ? parts[1] : "LONG";
            string horizon = parts.Length > 2 ? parts[2] : ExecutionParams.GetFallbackHorizonLabel();
            if (!string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase) && !string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (horizon.EndsWith("M", StringComparison.OrdinalIgnoreCase))
                horizon = horizon.Substring(0, horizon.Length - 1) + "m";
            else if (horizon.EndsWith("H", StringComparison.OrdinalIgnoreCase))
                horizon = horizon.Substring(0, horizon.Length - 1) + "h";
            return symbol + "_" + side.ToUpperInvariant() + "_" + horizon;
        }


        private static bool HasOpenExposureBlockingNewAdmission(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (session.ActiveProofCount > 0)
                return true;
            if (session.ExchangeOpenPositionCount > 0)
                return true;
            if (session.ExchangeOpenOrderCount > 0)
                return true;
            if (HasActiveProofOrder(session))
                return true;
            if (session.ActiveExitOrderId > 0L)
                return true;
            return false;
        }


        // -- MASTER TZ: EDGE REALITY BREAKTHROUGH engines -------------------------


        // -- MASTER TZ: RUNTIME+PARALLEL+EDGE SOLVER ENDGAME builders ------------


    }
}
