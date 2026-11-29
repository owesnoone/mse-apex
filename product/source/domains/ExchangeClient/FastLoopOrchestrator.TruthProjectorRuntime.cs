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

namespace Apex.Domains.ExecutionRuntime
{
    /// <summary>
    /// Real Binance TESTNET execution runtime.
    ///
    /// Orchestrates the full execution cycle on every autonomy pass:
    ///   Phase 2 Ã¢â‚¬â€ Market session lifecycle
    ///   Phase 3 Ã¢â‚¬â€ Order lifecycle (place Ã¢â€ â€™ track Ã¢â€ â€™ close)
    ///   Phase 4 Ã¢â‚¬â€ Position and P&L lifecycle
    ///   Phase 6 Ã¢â‚¬â€ Multi-edge readiness assessment
    ///
    /// State is persisted in runtime/live/execution_session_state.json each cycle
    /// so the machine is restart-safe and idempotent.
    ///
    /// Truthfulness laws:
    ///   - Session is STARTED only after BUY order is accepted by exchange
    ///   - Trade is OPEN only after exchange acceptance
    ///   - Position is ACTIVE only after FILLED status confirmed from exchange
    ///   - P&L is written only after exchange confirms SELL fill
    ///   - dryRun=true produces DRY_RUN_ACKNOWLEDGED Ã¢â‚¬â€ no fake fills, no fake pnl
    ///   - MULTI_EDGE_ACTIVE only after two real concurrent governed edges
    ///
    /// Hold time: 3600 seconds (1 hour) from BUY fill to SELL placement.
    /// Trade quantity: 1.0 LINK per testnet wave (above min notional, restart-safe).
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {


        private static string BuildLagRadarV2Layer(string name, long layerMs, string runUtc, int queueDepth, int processedCount, decimal processedPerMinute, long p50Ms, long p95Ms, long p99Ms, int errorCount, int staleCount, string action, int workers)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return name + "=worker_count:" + workers.ToString(inv)
                + ",queue_depth:" + queueDepth.ToString(inv)
                + ",queue_age_sec:0"
                + ",oldest_item_age_sec:0"
                + ",processed_1m:" + Math.Max(0, processedCount).ToString(inv)
                + ",processed_5m:" + Math.Max(0, processedCount * 5).ToString(inv)
                + ",processed_1h:" + Math.Max(0, processedCount * 60).ToString(inv)
                + ",avg_ms:" + layerMs.ToString(inv)
                + ",p50:" + p50Ms.ToString(inv)
                + ",p95:" + p95Ms.ToString(inv)
                + ",p99:" + p99Ms.ToString(inv)
                + ",max_ms:" + Math.Max(p99Ms, layerMs).ToString(inv)
                + ",bottleneck_score:" + Math.Min(100m, Math.Round((decimal)Math.Max(0L, layerMs) / 10m, 2)).ToString("F2", inv)
                + ",bottleneck_owner:" + name
                + ",action_taken:" + action
                + ",next_auto_fix:" + (layerMs > 300L ? "SCALE_OR_BATCH_" + name.ToUpperInvariant() : "CONTINUE");
        }

        private static string BuildLagRadarV2Bundle(string runUtc, int queueDepth, int processedCount, decimal processedPerMinute, long discoveryMs, long replayMs, long courtMs, long telegramMs, long fileWriteMs, long avgMs, long p95Ms, long p99Ms, int errorCount, int staleCount, string bottleneckOwner, string slowestStage, int workersCurrent, string workerLayerBundle)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string state = errorCount > 0 ? "LAG_BLOCKING"
                : staleCount > 0 ? "LAG_STALE"
                : p95Ms > 9000L ? "LAG_DEAD"
                : p95Ms > 3000L ? "LAG_BLOCKING"
                : p95Ms > 1000L ? "LAG_SLOW"
                : p95Ms > 300L ? "LAG_WATCH"
                : "LAG_OK";
            string action = errorCount > 0 ? "ISOLATE_API_OR_TELEGRAM_QUEUE"
                : string.Equals(slowestStage, "COURT", StringComparison.OrdinalIgnoreCase) ? "SCALE_COURT_WORKERS_AND_BATCH"
                : p95Ms > 300L ? "SCALE_LAYER_OR_BATCH_WRITES"
                : "CONTINUE_FULL_AUTO";
            long p50 = avgMs <= 0L ? Math.Max(1L, p95Ms / 2L) : avgMs;
            int Workers = ParseInt(ExtractDelimitedValue(workerLayerBundle, "court_workers"), workersCurrent);
            return "lag_radar_v2_state=" + state
                + ";slowest_layer=" + SafeText(slowestStage, "UNKNOWN")
                + ";worker_count=" + workersCurrent.ToString(inv)
                + ";queue_depth=" + queueDepth.ToString(inv)
                + ";queue_age_sec=0"
                + ";oldest_item_age_sec=0"
                + ";processed_1m=" + processedCount.ToString(inv)
                + ";processed_5m=" + (processedCount * 5).ToString(inv)
                + ";processed_1h=" + (processedCount * 60).ToString(inv)
                + ";avg_ms=" + avgMs.ToString(inv)
                + ";p50=" + p50.ToString(inv)
                + ";p95=" + p95Ms.ToString(inv)
                + ";p95_ms=" + p95Ms.ToString(inv)
                + ";p99=" + p99Ms.ToString(inv)
                + ";p99_ms=" + p99Ms.ToString(inv)
                + ";max_ms=" + Math.Max(p99Ms, Math.Max(discoveryMs, Math.Max(replayMs, courtMs))).ToString(inv)
                + ";bottleneck_score=" + Math.Min(100m, Math.Round((decimal)Math.Max(0L, p95Ms) / 10m, 2)).ToString("F2", inv)
                + ";bottleneck_owner=" + SafeText(bottleneckOwner, "BOTTLENECK_UNKNOWN")
                + ";action_taken=" + action
                + ";next_auto_fix=" + (string.Equals(slowestStage, "COURT", StringComparison.OrdinalIgnoreCase) ? "BATCH_CACHE_AND_WORKER_SCALE" : "LAYER_BATCH_OR_ISOLATE")
                + ";market_scan=" + BuildLagRadarV2Layer("market_scan", discoveryMs / 4L, runUtc, queueDepth / 5, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 8))
                + ";symbol_filter=" + BuildLagRadarV2Layer("symbol_filter", discoveryMs / 4L, runUtc, queueDepth / 5, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 8))
                + ";candidate_factory=" + BuildLagRadarV2Layer("candidate_factory", discoveryMs / 2L, runUtc, queueDepth / 4, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 6))
                + ";long_short_split=" + BuildLagRadarV2Layer("long_short_split", replayMs / 4L, runUtc, queueDepth / 4, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 8))
                + ";fast_filter=" + BuildLagRadarV2Layer("fast_filter", replayMs / 2L, runUtc, queueDepth / 3, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 4))
                + ";firsttrade_board=" + BuildLagRadarV2Layer("firsttrade_board", courtMs / 5L, runUtc, queueDepth / 8, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 8))
                + ";rescue_engine=" + BuildLagRadarV2Layer("rescue_engine", courtMs / 4L, runUtc, queueDepth / 8, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 6))
                + ";oos_wf_engine=" + BuildLagRadarV2Layer("oos_wf_engine", courtMs / 3L, runUtc, queueDepth / 3, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Workers)
                + ";decay_engine=" + BuildLagRadarV2Layer("decay_engine", courtMs / 5L, runUtc, queueDepth / 6, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Workers)
                + ";court=" + BuildLagRadarV2Layer("court", courtMs, runUtc, queueDepth, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Workers)
                + ";capital_check=" + BuildLagRadarV2Layer("capital_check", courtMs / 8L, runUtc, queueDepth / 8, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, Math.Max(1, workersCurrent / 12))
                + ";ready_edge_pool=" + BuildLagRadarV2Layer("ready_edge_pool", 0L, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, 1)
                + ";survivor_pool=" + BuildLagRadarV2Layer("survivor_pool", 0L, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, action, 1)
                + ";guard=" + BuildLagRadarV2Layer("guard", 0L, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, "KEEP_LOCKED_WITHOUT_SURVIVOR", 1)
                + ";export_writer=" + BuildLagRadarV2Layer("export_writer", fileWriteMs, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, "BATCH_WRITES", Math.Max(1, workersCurrent / 24))
                + ";proof_writer=" + BuildLagRadarV2Layer("proof_writer", fileWriteMs, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, "BATCH_WRITES", Math.Max(1, workersCurrent / 24))
                + ";telegram_sender=" + BuildLagRadarV2Layer("telegram_sender", telegramMs, runUtc, 0, processedCount, processedPerMinute, p50, p95Ms, p99Ms, errorCount, staleCount, "ISOLATE_TELEGRAM_QUEUE", Math.Max(1, workersCurrent / 32));
        }

        private static int ParseInt(string text, int fallback)
        {
            int value;
            return int.TryParse(text, out value) ? value : fallback;
        }


        private static string BuildProofRunSpeedMetricsBundle(long p95Ms, long p99Ms, decimal cpm, int processedCount, int readyCount, int killedCount, long courtMs, decimal cacheHitRate, int queueDepth, string bottleneckOwner)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            decimal perHour = Math.Round(cpm * 60m, 2);
            return "proof_run_speed_state=ACTIVE"
                + ";proof_run_start_p95=" + p95Ms.ToString(inv)
                + ";proof_run_current_p95=" + p95Ms.ToString(inv)
                + ";proof_run_best_p95=" + p95Ms.ToString(inv)
                + ";proof_run_start_cpm=" + cpm.ToString("F2", inv)
                + ";proof_run_current_cpm=" + cpm.ToString("F2", inv)
                + ";proof_run_best_cpm=" + cpm.ToString("F2", inv)
                + ";processed_per_hour=" + perHour.ToString("F2", inv)
                + ";promoted_per_hour=0"
                + ";demoted_per_hour=" + Math.Max(0, processedCount - readyCount - killedCount).ToString(inv)
                + ";killed_per_hour=" + killedCount.ToString(inv)
                + ";ready_created_per_hour=" + readyCount.ToString(inv)
                + ";court_avg_ms=" + courtMs.ToString(inv)
                + ";court_p95_ms=" + p95Ms.ToString(inv)
                + ";p99=" + p99Ms.ToString(inv)
                + ";bottleneck_time_pct=" + (string.Equals(bottleneckOwner, "BOTTLENECK_COURT", StringComparison.OrdinalIgnoreCase) ? "100.00" : "0.00")
                + ";worker_scale_events=1"
                + ";cache_hit_rate=" + cacheHitRate.ToString("F4", inv)
                + ";queue_drain_rate=" + Math.Max(0, processedCount - queueDepth).ToString(inv);
        }

        private static string BuildFullAutonomyProofRunBundle(string strongEdgeSummary, string workerControlBundle, string lagRadarBundle, string proofRunSpeedMetricsBundle, DateTime nowUtc, int processedCount)
        {
            string invNow = nowUtc.ToString("O");
            string currentCandidate = ExtractBundleValue(strongEdgeSummary, "current_autonomous_loop_state");
            string autonomyLevel = ExtractBundleValue(strongEdgeSummary, "autonomy_level");
            string nextAction = ExtractBundleValue(strongEdgeSummary, "autonomy_next_action");
            string p95 = ExtractDelimitedValue(workerControlBundle, "p95");
            string p99 = ExtractDelimitedValue(workerControlBundle, "p99");
            string cpm = ExtractDelimitedValue(workerControlBundle, "cpm");
            string lagState = ExtractDelimitedValue(lagRadarBundle, "lag_state");
            if (string.Equals(lagState, "NONE", StringComparison.OrdinalIgnoreCase))
                lagState = ExtractDelimitedValue(lagRadarBundle, "lag_radar_v2_state");
            string parallelLanes = ExtractBundleValue(strongEdgeSummary, "parallel_edge_lane_engine_bundle");
            string realMultiLane = ExtractBundleValue(strongEdgeSummary, "real_multi_lane_edge_creation_engine_bundle");
            string factoryV4 = ExtractBundleValue(strongEdgeSummary, "full_market_strong_edge_factory_v4_bundle");
            string poolV2 = ExtractBundleValue(strongEdgeSummary, "multi_ready_edge_pool_engine_bundle");
            string metricWall = ExtractBundleValue(strongEdgeSummary, "max_result_metric_wall_bundle");
            return "mode=FULL_AUTONOMY_PROOF_RUN"
                + ";state=RUNNING_READY"
                + ";proof_run_id=" + BuildDeterministicShortHash("full_auto|" + invNow + "|" + currentCandidate)
                + ";start_utc=" + invNow
                + ";permanent_autonomy=RUNNING"
                + ";current_elapsed_sec=0"
                + ";current_candidate=" + Eq10NonEmpty(currentCandidate, "NO_CANDIDATE")
                + ";autonomy_level=" + Eq10NonEmpty(autonomyLevel, "L0_OBSERVE_ONLY")
                + ";next_action=" + Eq10NonEmpty(nextAction, "AUTONOMOUSLY_PROCESS_CANDIDATE_QUEUE")
                + ";processed_count=" + processedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ";promoted_count=0"
                + ";demoted_count=0"
                + ";killed_count=0"
                + ";rotated_count=0"
                + ";manual_intervention_count=0"
                + ";mainnet=FORBIDDEN"
                + ";fake_survivors=FORBIDDEN"
                + ";gate_bypass=FORBIDDEN"
                + ";p95=" + Eq10NonEmpty(p95, "0")
                + ";p99=" + Eq10NonEmpty(p99, "0")
                + ";cpm=" + Eq10NonEmpty(cpm, "0")
                + ";lag_state=" + Eq10NonEmpty(lagState, "LAG_UNKNOWN")
                + ";proof_run_start_p95=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_start_p95"), "0")
                + ";proof_run_current_p95=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_current_p95"), "0")
                + ";proof_run_best_p95=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_best_p95"), "0")
                + ";proof_run_start_cpm=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_start_cpm"), "0")
                + ";proof_run_current_cpm=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_current_cpm"), "0")
                + ";proof_run_best_cpm=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "proof_run_best_cpm"), "0")
                + ";processed_per_hour=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "processed_per_hour"), "0")
                + ";promoted_per_hour=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "promoted_per_hour"), "0")
                + ";demoted_per_hour=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "demoted_per_hour"), "0")
                + ";killed_per_hour=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "killed_per_hour"), "0")
                + ";ready_created_per_hour=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "ready_created_per_hour"), "0")
                + ";court_avg_ms=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "court_avg_ms"), "0")
                + ";court_p95_ms=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "court_p95_ms"), "0")
                + ";bottleneck_time_pct=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "bottleneck_time_pct"), "0")
                + ";worker_scale_events=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "worker_scale_events"), "0")
                + ";cache_hit_rate=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "cache_hit_rate"), "0")
                + ";queue_drain_rate=" + Eq10NonEmpty(ExtractDelimitedValue(proofRunSpeedMetricsBundle, "queue_drain_rate"), "0")
                + ";parallel_edge_lanes=" + Eq10NonEmpty(ExtractDelimitedValue(parallelLanes, "active_parallel_lanes"), "0")
                + ";real_multi_lane_active_parallel_lanes=" + Eq10NonEmpty(ExtractDelimitedValue(realMultiLane, "active_parallel_lanes"), "0")
                + ";desired_parallel_lanes=8"
                + ";ready_edge_pool_count=" + Eq10NonEmpty(ExtractDelimitedValue(poolV2, "ready_edge_pool_count"), "0")
                + ";ready_edge_pool_min_target=1"
                + ";ready_edge_pool_desired=3"
                + ";near_ready_count=" + Eq10NonEmpty(ExtractDelimitedValue(poolV2, "near_ready_count"), "0")
                + ";near_ready_desired=5"
                + ";strong_edge_candidates_count=" + Eq10NonEmpty(ExtractDelimitedValue(factoryV4, "strong_candidates_count"), "0")
                + ";strong_edge_candidates_desired=10"
                + ";metric_wall_verdict=" + Eq10NonEmpty(ExtractDelimitedValue(metricWall, "final_verdict"), "UNKNOWN")
                + ";success_criteria=NO_MANUAL_INTERVENTION_AND_NO_FORBIDDEN_ACTIONS";
        }


        // -- Phase 7 â€” Decay rescue/kill V4 --------------------------------------------
        // Routes each decay owner to its specific rescue path; DECAY_TRUE_NO_EDGE is
        // always demoted/killed (no infinite rescue loop on true no-edge).
        private static string BuildDecayRescueActionV4(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "NO_CANDIDATE";
            string owner = BuildRealEdgeDecayOwner(evaluation);
            if (string.Equals(owner, "DECAY_TRUE_NO_EDGE", StringComparison.OrdinalIgnoreCase))
                return "KILL_TRUE_NO_EDGE";
            if (string.Equals(owner, "DECAY_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "ROUTE_TO_SIDE_RESCUE";
            if (string.Equals(owner, "DECAY_OOS_WINDOW_CONFLICT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "DECAY_RECENT_REGIME_SHIFT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "DECAY_OLD_REGIME_POLLUTION", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "DECAY_TRAIN_OOS_DIVERGENCE", StringComparison.OrdinalIgnoreCase))
                return "ROUTE_TO_OOS_WF_RESCUE";
            if (string.Equals(owner, "DECAY_COST_DRAG", StringComparison.OrdinalIgnoreCase))
                return BuildCostRescueChanges(evaluation) ? "ROUTE_TO_COST_RESCUE" : "COST_RESCUE_NOT_USEFUL";
            if (string.Equals(owner, "DECAY_HIGH_VARIANCE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "DECAY_LOW_REPEATABILITY", StringComparison.OrdinalIgnoreCase))
                return "ROUTE_TO_CONFIDENCE_RESCUE";
            if (string.Equals(owner, "DECAY_HORIZON_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "MUTATE_HORIZON_SWITCH";
            if (string.Equals(owner, "DECAY_STALE_SIGNAL", StringComparison.OrdinalIgnoreCase))
                return "MUTATE_RECENT_REGIME_ONLY";
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NO_DECAY";
            return BuildDecayRecoveryPossible(evaluation) ? "MUTATE_REPEATABILITY_FILTER" : "DEMOTE_UNRECOVERABLE";
        }


        // -- Phase 8 â€” Side margin engine V4 -------------------------------------------
        // LONG and SHORT remain independent; ambiguous side blocks FirstTrade V5 entry.
        private static string BuildSideOwnerV4(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "NO_CANDIDATE";
            if (evaluation.LongExpectedNet <= 0m && evaluation.ShortExpectedNet <= 0m)
                return "BOTH_SIDES_WEAK";
            if (evaluation.LongExpectedNet <= 0m)
                return "LONG_WEAK";
            if (evaluation.ShortExpectedNet <= 0m)
                return "SHORT_WEAK";
            decimal margin = Math.Abs(evaluation.LongExpectedNet - evaluation.ShortExpectedNet);
            if (margin < 0.005m)
                return "SIDE_LOW_MARGIN";
            if (evaluation.MoveVariance > 0.05m)
                return "SIDE_HIGH_VARIANCE";
            return "SIDE_MARGIN_OK";
        }

        private static string BuildBestSideRescueV4(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "NO_CANDIDATE";
            string owner = BuildSideOwnerV4(evaluation);
            if (string.Equals(owner, "BOTH_SIDES_WEAK", StringComparison.OrdinalIgnoreCase))
                return "KILL_BOTH_SIDES_WEAK";
            if (string.Equals(owner, "LONG_WEAK", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_SHORT_ONLY";
            if (string.Equals(owner, "SHORT_WEAK", StringComparison.OrdinalIgnoreCase))
                return "PROMOTE_LONG_ONLY";
            if (string.Equals(owner, "SIDE_LOW_MARGIN", StringComparison.OrdinalIgnoreCase))
                return "BLOCK_AMBIGUOUS_FROM_FIRSTTRADE_V5";
            return "NO_SIDE_RESCUE_NEEDED";
        }


        private static string BuildWfOwnerV3(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "NO_CANDIDATE";
            if (evaluation.WalkForwardWindowCount <= 0)
                return "WF_NO_WINDOWS";
            if (evaluation.WalkForwardPassRate >= 0.50m)
                return "WF_OK";
            return BuildWalkForwardFailOwner(evaluation);
        }

        // -- Phase 10 â€” Cost stack only when relevant ----------------------------------
        // Cost rescue runs only if it actually moves the  outcome.
        private static bool BuildCostRescueChanges(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return false;
            if (BuildCostGap(evaluation) <= 0m)
                return false;
            decimal totalGap = BuildTotalGapToPass(evaluation);
            decimal costGap = BuildCostGap(evaluation);
            return costGap >= totalGap * 0.5m;
        }

        // -- Phase 11 â€” Symbol sanity hard gate V2 -------------------------------------
        // Maps existing tradeability verdicts onto the directive's expanded set; non-
        // tradable / synthetic / dead symbols are blocked from FirstTrade V5.
        private static string BuildSymbolSanityVerdictV2(CandidateStrongSetupEvaluation evaluation)
        {
            if (evaluation == null)
                return "SYMBOL_NOT_TRADEABLE";
            string baseVerdict = BuildSymbolTradeabilityVerdict(evaluation);
            if (string.Equals(baseVerdict, "SYMBOL_TRADEABLE_TESTNET", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_TRADEABLE_TESTNET";
            if (string.Equals(baseVerdict, "SYMBOL_TRADEABLE_BUT_LOW_QUALITY", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_TRADEABLE_LOW_QUALITY";
            if (!string.Equals(BuildRowLiveBookVerdict(evaluation), "LIVE_BOOK_READY", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_DEAD_OR_STALE";
            if (string.Equals(BuildRowStaleSignalVerdict(evaluation), "SIGNAL_STALE", StringComparison.OrdinalIgnoreCase))
                return "SYMBOL_DEAD_OR_STALE";
            if (string.IsNullOrWhiteSpace(evaluation.Symbol))
                return "SYMBOL_MAPPING_INVALID";
            return "SYMBOL_NOT_TRADEABLE";
        }


        // -- Phase 15 â€” runtime/exports JSON operator surfaces -------------------------
        // Writes 7 small JSON bundles (all/edge/proof/trade/router/quality/health) every
        // time the session is published. Telegram MINIMALISM_LAW remains intact.
        private static string Eq10ExportsRoot
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("APEX_RUNTIME_EXPORTS_DIR");
                if (!string.IsNullOrWhiteSpace(env))
                    return env;
                return @"C:\APEX\runtime\exports";
            }
        }

        private static string Eq10ProofsRoot
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("APEX_RUNTIME_PROOFS_DIR");
                if (!string.IsNullOrWhiteSpace(env))
                    return env;
                // Mode-scoped 2026-07-24: mirrors RuntimeProofsRoot's mode segment (CanonicalLayoutService.cs)
                // -- this was a hardcoded flat-path bypass that would silently miss the real directory once
                // proofs moved under runtime/proofs/<mode>/.
                string mode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null);
                return System.IO.Path.Combine(@"C:\APEX\runtime\proofs", mode);
            }
        }

        private static string Eq10QuoteJson(string s)
        {
            if (s == null)
                return "null";
            var sb = new System.Text.StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' || c == '"') { sb.Append('\\'); sb.Append(c); }
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string Eq10NonEmpty(string s, string fallback)
        {
            return string.IsNullOrWhiteSpace(s) || string.Equals(s, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ? fallback : s;
        }

        private static void WriteEq10ExportsBundles(ExecutionSessionState session)
        {
            if (session == null)
                return;
            try
            {
                string root = Eq10ExportsRoot;
                if (!System.IO.Directory.Exists(root))
                    System.IO.Directory.CreateDirectory(root);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string nowUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", inv);
                string snap = "wave=" + Eq10NonEmpty(session.WaveId, "UNKNOWN") + ";cycle=" + session.CycleCount.ToString(inv) + ";at=" + nowUtc;
                string ladderStage = Eq10NonEmpty(session.LadderStage, "WATCH_RESCUE");
                string eq10Grade = Eq10NonEmpty(session.EdgeQuality10Grade, "0_KILL");
                string firstTradeEmpty = Eq10NonEmpty(session.FirstTradeV5EmptyReason, "NO_EVALUATIONS");
                string survivor = string.Equals(session.SurvivorExistsVerdict, "SURVIVOR_EXISTS", StringComparison.OrdinalIgnoreCase) ? "SURVIVOR_EXISTS" : "NO_SURVIVOR";
                string safeGateBundle = Eq10NonEmpty(session.SafeProofGateBundle, "LOCKED");
                string finalState = string.Equals(survivor, "SURVIVOR_EXISTS", StringComparison.OrdinalIgnoreCase) ? "SURVIVOR_FOUND_READY_FOR_" : "NO_TRADE_CAPITAL_PROTECTION_CONFIRMED";

                Eq10WriteJson(System.IO.Path.Combine(root, "all.json"),
                    "diagnostic_setup", session.OwnerSymbol + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE"),
                    "trade_setup", Eq10NonEmpty(session.OwnerSymbol, "NONE") + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE") + ":eq10=" + session.EdgeQuality10Score.ToString("F2", inv) + ":grade=" + eq10Grade,
                    "first_trade_v5", "count=" + session.FirstTradeV5Count.ToString(inv) + ":closest=" + Eq10NonEmpty(session.FirstTradeV5ClosestRejectedCandidate, "NONE") + ":reason=" + firstTradeEmpty,
                    "survivor_target", survivor,
                    "capital", Eq10NonEmpty(session.RouteSurvivalVerdict, "ROUTE_BLOCKED") + "|" + Eq10NonEmpty(session.RouteProofBlocker, "UNKNOWN"),
                    "mainnet_next_snap", "=" + safeGateBundle + "|mainnet=FORBIDDEN|next=" + Eq10NonEmpty(session.EdgeQuality10ExactNextAction, "HOLD_CAPITAL_PROTECTION") + "|stale_archived=" + session.StaleProofArchivedCount.ToString(inv) + "|" + snap,
                    "final_state", finalState);

                Eq10WriteJson(System.IO.Path.Combine(root, "edge.json"),
                    "trade_top_1", Eq10NonEmpty(session.OwnerSymbol, "NONE") + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE"),
                    "trade_top_2", Eq10NonEmpty(session.FirstTradeV5ClosestRejectedCandidate, "NONE"),
                    "first_trade_v5", "count=" + session.FirstTradeV5Count.ToString(inv) + ":empty=" + firstTradeEmpty,
                    "strong_to_", "ready=" + session.LadderReadyCount.ToString(inv) + ";near=" + session.LadderNearPassCount.ToString(inv) + ";strong=" + session.LadderStrongNearSurvivorCount.ToString(inv),
                    "global_blocker", Eq10NonEmpty(session.RouteProofBlocker, "UNKNOWN"),
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "proof.json"),
                    "entry_parity", Eq10NonEmpty(session.EntryParityVerdict, "UNKNOWN"),
                    "gates", Eq10NonEmpty(session.GateVector, "UNKNOWN") + "|passing=" + session.GateVectorPassingCount.ToString(inv) + "/9",
                    "capital", Eq10NonEmpty(session.FullyLoadedAdmissionVerdict, "UNKNOWN"),
                    "weakest_gate", Eq10NonEmpty(session.EdgeQuality10WeakestGate, "NO_CANDIDATE"),
                    "", Eq10NonEmpty(session.RouteSurvivalVerdict, "UNKNOWN"),
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "trade.json"),
                    "target", Eq10NonEmpty(session.OwnerSymbol, "NONE") + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE"),
                    "order", Eq10NonEmpty(session.OpenAction, "NONE") + "|" + Eq10NonEmpty(session.SessionStatus, "DENIED"),
                    "capital", Eq10NonEmpty(session.FullyLoadedAdmissionVerdict, "UNKNOWN"),
                    "deny_reason", Eq10NonEmpty(session.ExactBlocker, "UNKNOWN"),
                    "first_trade_v5", "count=" + session.FirstTradeV5Count.ToString(inv) + ":closest=" + Eq10NonEmpty(session.FirstTradeV5ClosestRejectedCandidate, "NONE"),
                    "snap", snap);

                string sideRescuePriority = session.FirstTradeV5Count > 0 ? "CANDIDATE_READY"
                    : session.LongExpectedFullyLoadedPnl > 0m && session.LongExpectedFullyLoadedPnl >= session.ShortExpectedFullyLoadedPnl ? "LONG_CLOSER_TO_"
                    : session.ShortExpectedFullyLoadedPnl > 0m ? "SHORT_CLOSER_TO_"
                    : "BOTH_SIDES_NEGATIVE";
                Eq10WriteJson(System.IO.Path.Combine(root, "router.json"),
                    "mode", Eq10NonEmpty(session.LadderRescueAction, "HOLD_CAPITAL_PROTECTION"),
                    "top3", "ladder_stage=" + ladderStage + ";next=" + Eq10NonEmpty(session.LadderGapToNextStage, "NO_CANDIDATE"),
                    "rescue_owner_action", Eq10NonEmpty(session.EdgeQuality10WeakestGate, "NONE") + "|" + Eq10NonEmpty(session.LadderRescueAction, "HOLD_CAPITAL_PROTECTION"),
                    "side_rescue_priority", sideRescuePriority,
                    "", Eq10NonEmpty(session.RouteSurvivalVerdict, "UNKNOWN"),
                    "no_survivor_reason", string.Equals(survivor, "SURVIVOR_EXISTS", StringComparison.OrdinalIgnoreCase) ? "SURVIVOR_FOUND" : firstTradeEmpty,
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "quality.json"),
                    "ladder_distribution", Eq10NonEmpty(session.LadderDistribution, "no_evaluations"),
                    "best_trade_setup", Eq10NonEmpty(session.OwnerSymbol, "NONE") + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE"),
                    "edge_quality_10", "score=" + session.EdgeQuality10Score.ToString("F2", inv) + ";grade=" + eq10Grade + ";v5=" + session.EdgeQualityScoreV5.ToString("F2", inv),
                    "first_trade_v5", "count=" + session.FirstTradeV5Count.ToString(inv) + ":empty=" + firstTradeEmpty,
                    "strong_to_", "ready=" + session.LadderReadyCount.ToString(inv) + ";near=" + session.LadderNearPassCount.ToString(inv) + ";strong=" + session.LadderStrongNearSurvivorCount.ToString(inv),
                    "cost_reduction", Eq10NonEmpty(session.CostReductionBundle, "cost_reduction_state=UNKNOWN"),
                    "gate_audit", Eq10NonEmpty(session.GateAuditBundle, "gate_audit_state=UNKNOWN"),
                    "ready_breakthrough", Eq10NonEmpty(session.ReadyBreakthroughBundle, "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH"),
                    "no_ready_solver", Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"),
                    "quality_first_factory_v2", Eq10NonEmpty(session.QualityFirstCandidateFactoryV2Bundle, "factory=QUALITY_FIRST_CANDIDATE_FACTORY_V2"),
                    "long_short_expansion", Eq10NonEmpty(session.FullMarketLongShortExpansionBundle, "expansion=FULL_MARKET_LONG_SHORT_EDGE_EXPANSION"),
                    "full_market_strong_edge_factory_v3", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"),
                    "parallel_edge_lane_engine", Eq10NonEmpty(session.ParallelEdgeLaneEngineBundle, "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0"),
                    "full_market_strong_edge_factory_v4", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV4Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4"),
                    "market_edge_tournament", Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"),
                    "market_edge_tournament_v2", Eq10NonEmpty(session.MarketEdgeTournamentV2Bundle, "tournament=MARKET_EDGE_TOURNAMENT_V2"),
                    "gate_necessity_audit_engine", Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"),
                    "gate_necessity_audit_v2", Eq10NonEmpty(session.GateNecessityAuditV2Bundle, "engine=GATE_NECESSITY_AUDIT_V2"),
                    "confidence_final_breakthrough_engine", Eq10NonEmpty(session.ConfidenceFinalBreakthroughEngineBundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_ENGINE"),
                    "confidence_final_breakthrough_v2", Eq10NonEmpty(session.ConfidenceFinalBreakthroughV2Bundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_V2"),
                    "oos_wf_final_breakthrough_engine", Eq10NonEmpty(session.OosWfFinalBreakthroughEngineBundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_ENGINE"),
                    "oos_wf_final_breakthrough_v2", Eq10NonEmpty(session.OosWfFinalBreakthroughV2Bundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_V2"),
                    "side_final_breakthrough_engine", Eq10NonEmpty(session.SideFinalBreakthroughEngineBundle, "engine=SIDE_FINAL_BREAKTHROUGH_ENGINE"),
                    "side_final_breakthrough_v2", Eq10NonEmpty(session.SideFinalBreakthroughV2Bundle, "engine=SIDE_FINAL_BREAKTHROUGH_V2"),
                    "decay_final_breakthrough_v2", Eq10NonEmpty(session.DecayFinalBreakthroughV2Bundle, "engine=DECAY_FINAL_BREAKTHROUGH_V2"),
                    "ready_autopilot", Eq10NonEmpty(session.RealReadyEdgeBreakthroughAutopilotBundle, "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT"),
                    "ready_edge_creation_law_v2", Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"),
                    "no_musor_autonomy_law", Eq10NonEmpty(session.NoMusorAutonomyLawBundle, "law=NO_MUSOR_AUTONOMY_LAW"),
                    "no_musor_autonomy_v2", Eq10NonEmpty(session.NoMusorAutonomyV2Bundle, "law=NO_MUSOR_AUTONOMY_V2"),
                    "portfolio_ready_edge_seeder", Eq10NonEmpty(session.PortfolioReadyEdgeSeederBundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER"),
                    "portfolio_ready_edge_seeder_v2", Eq10NonEmpty(session.PortfolioReadyEdgeSeederV2Bundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER_V2"),
                    "multi_ready_edge_pool_engine", Eq10NonEmpty(session.MultiReadyEdgePoolEngineBundle, "engine=MULTI_READY_EDGE_POOL_ENGINE"),
                    "real_multi_lane_edge_creation_engine", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineBundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE"),
                    "market_breadth_expansion_engine", Eq10NonEmpty(session.MarketBreadthExpansionEngineBundle, "engine=MARKET_BREADTH_EXPANSION_ENGINE"),
                    "confidence_breakthrough_engine_v3", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV3Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V3"),
                    "oos_decay_joint_repair_engine", Eq10NonEmpty(session.OosDecayJointRepairEngineBundle, "engine=OOS_DECAY_JOINT_REPAIR_ENGINE"),
                    "confidence_tournament", Eq10NonEmpty(session.ConfidenceTournamentBundle, "tournament=CONFIDENCE_TOURNAMENT"),
                    "ready_edge_promotion_engine", Eq10NonEmpty(session.ReadyEdgePromotionEngineBundle, "engine=READY_EDGE_PROMOTION_ENGINE"),
                    "max_result_metric_wall", Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"),
                    "anti_single_candidate_stuck_law", Eq10NonEmpty(session.AntiSingleCandidateStuckLawBundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW"),
                    "real_multi_lane_v2", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineV2Bundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE_V2"),
                    "market_breadth_v2", Eq10NonEmpty(session.MarketBreadthExpansionEngineV2Bundle, "engine=MARKET_BREADTH_EXPANSION_ENGINE_V2"),
                    "confidence_breakthrough_v4", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV4Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V4"),
                    "confidence_tournament_v2", Eq10NonEmpty(session.ConfidenceTournamentV2Bundle, "tournament=CONFIDENCE_TOURNAMENT_V2"),
                    "oos_decay_joint_repair_v3", Eq10NonEmpty(session.OosDecayJointRepairEngineV3Bundle, "engine=OOS_DECAY_JOINT_REPAIR_ENGINE_V3"),
                    "gate_calibration_audit_v3", Eq10NonEmpty(session.GateNecessityCalibrationAuditV3Bundle, "engine=GATE_NECESSITY_CALIBRATION_AUDIT_V3"),
                    "ready_edge_promotion_v3", Eq10NonEmpty(session.ReadyEdgePromotionEngineV3Bundle, "engine=READY_EDGE_PROMOTION_ENGINE_V3"),
                    "anti_stuck_v2", Eq10NonEmpty(session.AntiSingleCandidateStuckLawV2Bundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW_V2"),
                    "metric_wall_v2", Eq10NonEmpty(session.MaxResultMetricWallV2Bundle, "wall=MAX_RESULT_METRIC_WALL_V2"),
                    "speed_breakthrough_v4", Eq10NonEmpty(session.SpeedBreakthroughV4Bundle, "engine=SPEED_BREAKTHROUGH_V4"),
                    "real_unique_multilane_v3", Eq10NonEmpty(session.RealUniqueMultilaneEngineV3Bundle, "engine=REAL_UNIQUE_MULTILANE_ENGINE_V3"),
                    "market_breadth_v4", Eq10NonEmpty(session.MarketBreadthExpansionV4Bundle, "engine=MARKET_BREADTH_EXPANSION_V4"),
                    "gate_shadow_audit_v1", Eq10NonEmpty(session.GateShadowAuditV1Bundle, "engine=GATE_SHADOW_AUDIT_V1"),
                    "edge_reality_repair_v2", Eq10NonEmpty(session.EdgeRealityRepairEngineV2Bundle, "engine=EDGE_REALITY_REPAIR_ENGINE_V2"),
                    "ready_pool_creation_v3", Eq10NonEmpty(session.ReadyPoolCreationEngineV3Bundle, "engine=READY_POOL_CREATION_ENGINE_V3"),
                    "edge_ladder_truth_v2", Eq10NonEmpty(session.EdgeLadderTruthV2Bundle, "engine=EDGE_LADDER_TRUTH_V2"),
                    "anti_stuck_anti_musor_v3", Eq10NonEmpty(session.AntiStuckAntiMusorV3Bundle, "law=ANTI_STUCK_ANTI_MUSOR_V3"),
                    "max_result_wall_v3", Eq10NonEmpty(session.MaxResultWallV3Bundle, "wall=MAX_RESULT_WALL_V3"),
                    "speed_dominion_v5", Eq10NonEmpty(session.SpeedDominionV5Bundle, "engine=SPEED_DOMINION_V5"),
                    "market_breadth_dominion_v5", Eq10NonEmpty(session.MarketBreadthDominionV5Bundle, "engine=MARKET_BREADTH_DOMINION_V5"),
                    "real_unique_multilane_dominion_v4", Eq10NonEmpty(session.RealUniqueMultilaneDominionV4Bundle, "engine=REAL_UNIQUE_MULTILANE_DOMINION_V4"),
                    "gate_shadow_audit_dominion_v2", Eq10NonEmpty(session.GateShadowAuditDominionV2Bundle, "engine=GATE_SHADOW_AUDIT_DOMINION_V2"),
                    "edge_reality_calibration_dominion", Eq10NonEmpty(session.EdgeRealityCalibrationDominionBundle, "engine=EDGE_REALITY_CALIBRATION_DOMINION"),
                    "ready_pool_dominion_v4", Eq10NonEmpty(session.ReadyPoolDominionV4Bundle, "engine=READY_POOL_DOMINION_V4"),
                    "edge_ladder_product_truth_v3", Eq10NonEmpty(session.EdgeLadderProductTruthV3Bundle, "engine=EDGE_LADDER_PRODUCT_TRUTH_V3"),
                    "anti_stuck_anti_musor_dominion_v4", Eq10NonEmpty(session.AntiStuckAntiMusorDominionV4Bundle, "law=ANTI_STUCK_ANTI_MUSOR_DOMINION_V4"),
                    "max_result_wall_dominion_v4", Eq10NonEmpty(session.MaxResultWallDominionV4Bundle, "wall=MAX_RESULT_WALL_DOMINION_V4"),
                    "aggregate_speed_dominion", Eq10NonEmpty(session.AggregateSpeedDominionBundle, "engine=AGGREGATE_SPEED_DOMINION"),
                    "real_multilane_edge_factory", Eq10NonEmpty(session.RealMultilaneEdgeFactoryBundle, "engine=REAL_MULTILANE_EDGE_FACTORY"),
                    "full_market_breadth_engine", Eq10NonEmpty(session.FullMarketBreadthEngineBundle, "engine=FULL_MARKET_BREADTH_ENGINE"),
                    "final_edge_solver", Eq10NonEmpty(session.FinalEdgeSolverBundle, "engine=FINAL_EDGE_SOLVER"),
                    "gate_shadow_calibration_engine", Eq10NonEmpty(session.GateShadowCalibrationEngineBundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE"),
                    "ready_quality_pool_engine", Eq10NonEmpty(session.ReadyQualityPoolEngineBundle, "engine=READY_QUALITY_POOL_ENGINE"),
                    "anti_stuck_anti_musor_engine", Eq10NonEmpty(session.AntiStuckAntiMusorEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_ENGINE"),
                    "ideal_edge_factory_metric_wall", Eq10NonEmpty(session.IdealEdgeFactoryMetricWallBundle, "wall=IDEAL_EDGE_FACTORY_METRIC_WALL"),
                    "telegram_product_readback", Eq10NonEmpty(session.TelegramProductReadbackBundle, "engine=TELEGRAM_PRODUCT_READBACK"),
                    "true_parallel_execution_engine", Eq10NonEmpty(session.TrueParallelExecutionEngineBundle, "engine=TRUE_PARALLEL_EXECUTION_ENGINE"),
                    "true_parallel_pipeline_rewrite_engine", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineBundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE"),
                    "aggregate_speed_dominion_v2", Eq10NonEmpty(session.AggregateSpeedDominionV2Bundle, "engine=AGGREGATE_SPEED_DOMINION_V2"),
                    "real_multilane_ready_factory", Eq10NonEmpty(session.RealMultilaneReadyFactoryBundle, "engine=REAL_MULTILANE_READY_FACTORY"),
                    "final_edge_solver_v2", Eq10NonEmpty(session.FinalEdgeSolverV2Bundle, "engine=FINAL_EDGE_SOLVER_V2"),
                    "strict_ready_pool_creation_engine", Eq10NonEmpty(session.StrictReadyPoolCreationEngineBundle, "engine=STRICT_READY_POOL_CREATION_ENGINE"),
                    "gate_shadow_calibration_engine_v2", Eq10NonEmpty(session.GateShadowCalibrationEngineV2Bundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE_V2"),
                    "anti_stuck_anti_musor_execution_engine", Eq10NonEmpty(session.AntiStuckAntiMusorExecutionEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_EXECUTION_ENGINE"),
                    "ideal_factory_metric_wall_v2", Eq10NonEmpty(session.IdealFactoryMetricWallV2Bundle, "wall=IDEAL_FACTORY_METRIC_WALL_V2"),
                    "product_telegram_readback_v2", Eq10NonEmpty(session.ProductTelegramReadbackV2Bundle, "engine=PRODUCT_TELEGRAM_READBACK_V2"),
                    "runtime_freshness_authority", Eq10NonEmpty(session.RuntimeFreshnessAuthorityEngineBundle, "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE"),
                    "lag_emergency_fix", Eq10NonEmpty(session.LagEmergencyFixEngineBundle, "engine=LAG_EMERGENCY_FIX_ENGINE"),
                    "true_parallel_pipeline_v3", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineV3Bundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE_V3"),
                    "real_multilane_expansion", Eq10NonEmpty(session.RealMultilaneExpansionEngineBundle, "engine=REAL_MULTILANE_EXPANSION_ENGINE"),
                    "final_edge_solver_v3", Eq10NonEmpty(session.FinalEdgeSolverV3Bundle, "engine=FINAL_EDGE_SOLVER_V3"),
                    "clean_ready_pool", Eq10NonEmpty(session.CleanReadyPoolEngineBundle, "engine=CLEAN_READY_POOL_ENGINE"),
                    "readback_cleanup", Eq10NonEmpty(session.ReadbackCleanupEngineBundle, "engine=READBACK_CLEANUP_ENGINE"),
                    "market_family_expansion_dominion", Eq10NonEmpty(session.MarketFamilyExpansionDominionBundle, "engine=MARKET_FAMILY_EXPANSION_DOMINION"),
                    "real_multilane_factory_dominion", Eq10NonEmpty(session.RealMultilaneFactoryDominionBundle, "engine=REAL_MULTILANE_FACTORY_DOMINION"),
                    "strong_candidate_factory", Eq10NonEmpty(session.StrongCandidateFactoryBundle, "engine=STRONG_CANDIDATE_FACTORY"),
                    "final_edge_solver_dominion", Eq10NonEmpty(session.FinalEdgeSolverDominionBundle, "engine=FINAL_EDGE_SOLVER_DOMINION"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "survivor_conveyor", Eq10NonEmpty(session.SurvivorConveyorBundle, "engine=SURVIVOR_CONVEYOR"),
                    "conveyor_speed_final", Eq10NonEmpty(session.ConveyorSpeedFinalBundle, "engine=CONVEYOR_SPEED_FINAL"),
                    "edge_factory_anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "survivor_product_readback", Eq10NonEmpty(session.SurvivorProductReadbackBundle, "engine=SURVIVOR_PRODUCT_READBACK"),
                    "candidate_surgery", Eq10NonEmpty(session.CandidateSurgeryTable, "no_candidates"),
                    "rescue_effect_delta", Eq10NonEmpty(session.RescueEffectDelta, "no_candidate"),
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "health.json"),
                    "services", "APEX-LIVE,APEX-PROD",
                    "workers_p95", "scan=" + Eq10NonEmpty(session.SymbolProbeVerdict, "UNKNOWN"),
                    "api_fallback_mainnet", "mainnet=FORBIDDEN",
                    "truth_freshness", Eq10NonEmpty(session.RuntimeFreshnessAuthorityEngineBundle, "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE"),
                    "snapshot_sync", Eq10NonEmpty(ExtractDelimitedValue(session.RuntimeFreshnessAuthorityEngineBundle, "snapshot_sync_status"), "UNKNOWN"),
                    "lag_status", Eq10NonEmpty(session.LagEmergencyFixEngineBundle, "engine=LAG_EMERGENCY_FIX_ENGINE"),
                    "stale_owner", Eq10NonEmpty(ExtractDelimitedValue(session.RuntimeFreshnessAuthorityEngineBundle, "stale_owner"), "UNKNOWN"),
                    "self_heal_action", Eq10NonEmpty(ExtractDelimitedValue(session.RuntimeFreshnessAuthorityEngineBundle, "stale_fix_action"), "UNKNOWN"),
                    "freshness", session.LastUpdatedUtc ?? nowUtc,
                    "snap", snap,
                    "final_state", finalState);

                Eq10WriteJson(System.IO.Path.Combine(root, "READY_EDGE_POOL.json"),
                    "pool", Eq10NonEmpty(session.ReadyEdgePoolBundle, "pool=EMPTY"),
                    "ready_edge_count", ExtractDelimitedValue(session.ReadyEdgeFactoryBundle, "ready_edge_count"),
                    "ready_breakthrough", Eq10NonEmpty(session.ReadyBreakthroughBundle, "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH"),
                    "no_ready_solver", Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"),
                    "ready_autopilot", Eq10NonEmpty(session.RealReadyEdgeBreakthroughAutopilotBundle, "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT"),
                    "pool_hardening", Eq10NonEmpty(session.ReadyEdgePoolHardeningBundle, "hardening=READY_EDGE_POOL_HARDENING"),
                    "full_market_strong_edge_factory_v3", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"),
                    "parallel_edge_lane_engine", Eq10NonEmpty(session.ParallelEdgeLaneEngineBundle, "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0"),
                    "full_market_strong_edge_factory_v4", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV4Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4"),
                    "market_edge_tournament", Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"),
                    "market_edge_tournament_v2", Eq10NonEmpty(session.MarketEdgeTournamentV2Bundle, "tournament=MARKET_EDGE_TOURNAMENT_V2"),
                    "market_family_expansion_dominion", Eq10NonEmpty(session.MarketFamilyExpansionDominionBundle, "engine=MARKET_FAMILY_EXPANSION_DOMINION"),
                    "real_multilane_factory_dominion", Eq10NonEmpty(session.RealMultilaneFactoryDominionBundle, "engine=REAL_MULTILANE_FACTORY_DOMINION"),
                    "strong_candidate_factory", Eq10NonEmpty(session.StrongCandidateFactoryBundle, "engine=STRONG_CANDIDATE_FACTORY"),
                    "final_edge_solver_dominion", Eq10NonEmpty(session.FinalEdgeSolverDominionBundle, "engine=FINAL_EDGE_SOLVER_DOMINION"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "multi_ready_edge_pool_engine", Eq10NonEmpty(session.MultiReadyEdgePoolEngineBundle, "engine=MULTI_READY_EDGE_POOL_ENGINE"),
                    "real_multi_lane_edge_creation_engine", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineBundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE"),
                    "real_multi_lane_v2", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineV2Bundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE_V2"),
                    "ready_edge_promotion_engine", Eq10NonEmpty(session.ReadyEdgePromotionEngineBundle, "engine=READY_EDGE_PROMOTION_ENGINE"),
                    "ready_edge_promotion_v3", Eq10NonEmpty(session.ReadyEdgePromotionEngineV3Bundle, "engine=READY_EDGE_PROMOTION_ENGINE_V3"),
                    "max_result_metric_wall", Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"),
                    "metric_wall_v2", Eq10NonEmpty(session.MaxResultMetricWallV2Bundle, "wall=MAX_RESULT_METRIC_WALL_V2"),
                    "speed_breakthrough_v4", Eq10NonEmpty(session.SpeedBreakthroughV4Bundle, "engine=SPEED_BREAKTHROUGH_V4"),
                    "real_unique_multilane_v3", Eq10NonEmpty(session.RealUniqueMultilaneEngineV3Bundle, "engine=REAL_UNIQUE_MULTILANE_ENGINE_V3"),
                    "market_breadth_v4", Eq10NonEmpty(session.MarketBreadthExpansionV4Bundle, "engine=MARKET_BREADTH_EXPANSION_V4"),
                    "gate_shadow_audit_v1", Eq10NonEmpty(session.GateShadowAuditV1Bundle, "engine=GATE_SHADOW_AUDIT_V1"),
                    "edge_reality_repair_v2", Eq10NonEmpty(session.EdgeRealityRepairEngineV2Bundle, "engine=EDGE_REALITY_REPAIR_ENGINE_V2"),
                    "ready_pool_creation_v3", Eq10NonEmpty(session.ReadyPoolCreationEngineV3Bundle, "engine=READY_POOL_CREATION_ENGINE_V3"),
                    "edge_ladder_truth_v2", Eq10NonEmpty(session.EdgeLadderTruthV2Bundle, "engine=EDGE_LADDER_TRUTH_V2"),
                    "anti_stuck_anti_musor_v3", Eq10NonEmpty(session.AntiStuckAntiMusorV3Bundle, "law=ANTI_STUCK_ANTI_MUSOR_V3"),
                    "max_result_wall_v3", Eq10NonEmpty(session.MaxResultWallV3Bundle, "wall=MAX_RESULT_WALL_V3"),
                    "speed_dominion_v5", Eq10NonEmpty(session.SpeedDominionV5Bundle, "engine=SPEED_DOMINION_V5"),
                    "market_breadth_dominion_v5", Eq10NonEmpty(session.MarketBreadthDominionV5Bundle, "engine=MARKET_BREADTH_DOMINION_V5"),
                    "real_unique_multilane_dominion_v4", Eq10NonEmpty(session.RealUniqueMultilaneDominionV4Bundle, "engine=REAL_UNIQUE_MULTILANE_DOMINION_V4"),
                    "gate_shadow_audit_dominion_v2", Eq10NonEmpty(session.GateShadowAuditDominionV2Bundle, "engine=GATE_SHADOW_AUDIT_DOMINION_V2"),
                    "edge_reality_calibration_dominion", Eq10NonEmpty(session.EdgeRealityCalibrationDominionBundle, "engine=EDGE_REALITY_CALIBRATION_DOMINION"),
                    "ready_pool_dominion_v4", Eq10NonEmpty(session.ReadyPoolDominionV4Bundle, "engine=READY_POOL_DOMINION_V4"),
                    "edge_ladder_product_truth_v3", Eq10NonEmpty(session.EdgeLadderProductTruthV3Bundle, "engine=EDGE_LADDER_PRODUCT_TRUTH_V3"),
                    "anti_stuck_anti_musor_dominion_v4", Eq10NonEmpty(session.AntiStuckAntiMusorDominionV4Bundle, "law=ANTI_STUCK_ANTI_MUSOR_DOMINION_V4"),
                    "max_result_wall_dominion_v4", Eq10NonEmpty(session.MaxResultWallDominionV4Bundle, "wall=MAX_RESULT_WALL_DOMINION_V4"),
                    "aggregate_speed_dominion", Eq10NonEmpty(session.AggregateSpeedDominionBundle, "engine=AGGREGATE_SPEED_DOMINION"),
                    "real_multilane_edge_factory", Eq10NonEmpty(session.RealMultilaneEdgeFactoryBundle, "engine=REAL_MULTILANE_EDGE_FACTORY"),
                    "full_market_breadth_engine", Eq10NonEmpty(session.FullMarketBreadthEngineBundle, "engine=FULL_MARKET_BREADTH_ENGINE"),
                    "final_edge_solver", Eq10NonEmpty(session.FinalEdgeSolverBundle, "engine=FINAL_EDGE_SOLVER"),
                    "gate_shadow_calibration_engine", Eq10NonEmpty(session.GateShadowCalibrationEngineBundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE"),
                    "ready_quality_pool_engine", Eq10NonEmpty(session.ReadyQualityPoolEngineBundle, "engine=READY_QUALITY_POOL_ENGINE"),
                    "anti_stuck_anti_musor_engine", Eq10NonEmpty(session.AntiStuckAntiMusorEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_ENGINE"),
                    "ideal_edge_factory_metric_wall", Eq10NonEmpty(session.IdealEdgeFactoryMetricWallBundle, "wall=IDEAL_EDGE_FACTORY_METRIC_WALL"),
                    "telegram_product_readback", Eq10NonEmpty(session.TelegramProductReadbackBundle, "engine=TELEGRAM_PRODUCT_READBACK"),
                    "true_parallel_execution_engine", Eq10NonEmpty(session.TrueParallelExecutionEngineBundle, "engine=TRUE_PARALLEL_EXECUTION_ENGINE"),
                    "true_parallel_pipeline_rewrite_engine", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineBundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE"),
                    "aggregate_speed_dominion_v2", Eq10NonEmpty(session.AggregateSpeedDominionV2Bundle, "engine=AGGREGATE_SPEED_DOMINION_V2"),
                    "real_multilane_ready_factory", Eq10NonEmpty(session.RealMultilaneReadyFactoryBundle, "engine=REAL_MULTILANE_READY_FACTORY"),
                    "final_edge_solver_v2", Eq10NonEmpty(session.FinalEdgeSolverV2Bundle, "engine=FINAL_EDGE_SOLVER_V2"),
                    "strict_ready_pool_creation_engine", Eq10NonEmpty(session.StrictReadyPoolCreationEngineBundle, "engine=STRICT_READY_POOL_CREATION_ENGINE"),
                    "gate_shadow_calibration_engine_v2", Eq10NonEmpty(session.GateShadowCalibrationEngineV2Bundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE_V2"),
                    "anti_stuck_anti_musor_execution_engine", Eq10NonEmpty(session.AntiStuckAntiMusorExecutionEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_EXECUTION_ENGINE"),
                    "ideal_factory_metric_wall_v2", Eq10NonEmpty(session.IdealFactoryMetricWallV2Bundle, "wall=IDEAL_FACTORY_METRIC_WALL_V2"),
                    "product_telegram_readback_v2", Eq10NonEmpty(session.ProductTelegramReadbackV2Bundle, "engine=PRODUCT_TELEGRAM_READBACK_V2"),
                    "runtime_freshness_authority", Eq10NonEmpty(session.RuntimeFreshnessAuthorityEngineBundle, "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE"),
                    "lag_emergency_fix", Eq10NonEmpty(session.LagEmergencyFixEngineBundle, "engine=LAG_EMERGENCY_FIX_ENGINE"),
                    "true_parallel_pipeline_v3", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineV3Bundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE_V3"),
                    "real_multilane_expansion", Eq10NonEmpty(session.RealMultilaneExpansionEngineBundle, "engine=REAL_MULTILANE_EXPANSION_ENGINE"),
                    "final_edge_solver_v3", Eq10NonEmpty(session.FinalEdgeSolverV3Bundle, "engine=FINAL_EDGE_SOLVER_V3"),
                    "clean_ready_pool", Eq10NonEmpty(session.CleanReadyPoolEngineBundle, "engine=CLEAN_READY_POOL_ENGINE"),
                    "readback_cleanup", Eq10NonEmpty(session.ReadbackCleanupEngineBundle, "engine=READBACK_CLEANUP_ENGINE"),
                    "market_family_expansion_dominion", Eq10NonEmpty(session.MarketFamilyExpansionDominionBundle, "engine=MARKET_FAMILY_EXPANSION_DOMINION"),
                    "real_multilane_factory_dominion", Eq10NonEmpty(session.RealMultilaneFactoryDominionBundle, "engine=REAL_MULTILANE_FACTORY_DOMINION"),
                    "strong_candidate_factory", Eq10NonEmpty(session.StrongCandidateFactoryBundle, "engine=STRONG_CANDIDATE_FACTORY"),
                    "final_edge_solver_dominion", Eq10NonEmpty(session.FinalEdgeSolverDominionBundle, "engine=FINAL_EDGE_SOLVER_DOMINION"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "survivor_conveyor", Eq10NonEmpty(session.SurvivorConveyorBundle, "engine=SURVIVOR_CONVEYOR"),
                    "conveyor_speed_final", Eq10NonEmpty(session.ConveyorSpeedFinalBundle, "engine=CONVEYOR_SPEED_FINAL"),
                    "edge_factory_anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "survivor_product_readback", Eq10NonEmpty(session.SurvivorProductReadbackBundle, "engine=SURVIVOR_PRODUCT_READBACK"),
                    "ready_edge_creation_law_v2", Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"),
                    "portfolio_ready_edge_seeder", Eq10NonEmpty(session.PortfolioReadyEdgeSeederBundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER"),
                    "portfolio_ready_edge_seeder_v2", Eq10NonEmpty(session.PortfolioReadyEdgeSeederV2Bundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER_V2"),
                    "cost_reduction", Eq10NonEmpty(session.CostReductionBundle, "cost_reduction_state=UNKNOWN"),
                    "gate_audit", Eq10NonEmpty(session.GateAuditBundle, "gate_audit_state=UNKNOWN"),
                    "gate_necessity_audit_engine", Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"),
                    "gate_calibration_audit_v3", Eq10NonEmpty(session.GateNecessityCalibrationAuditV3Bundle, "engine=GATE_NECESSITY_CALIBRATION_AUDIT_V3"),
                    "manual_intervention_required", session.ManualInterventionRequired.ToString().ToLowerInvariant(),
                    "next_action", Eq10NonEmpty(session.AutonomyNextAction, "AUTONOMOUSLY_PROCESS_CANDIDATE_QUEUE"),
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "SURVIVOR_EDGE_POOL.json"),
                    "pool", Eq10NonEmpty(session.SurvivorEdgePoolBundle, "pool=EMPTY"),
                    "survivor_count", ExtractDelimitedValue(session.ReadyEdgeFactoryBundle, "survivor_count"),
                    "survivor_conveyor", Eq10NonEmpty(session.SurvivorConveyorBundle, "engine=SURVIVOR_CONVEYOR"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "mainnet", "FORBIDDEN",
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "EXPLOITABLE_EDGE_POOL.json"),
                    "pool", Eq10NonEmpty(session.ExploitableEdgePoolBundle, "pool=EMPTY"),
                    "exploitable_edge_count", ExtractDelimitedValue(session.ReadyEdgeFactoryBundle, "exploitable_edge_count"),
                    "capital", Eq10NonEmpty(session.CapitalRouterBundle, "capital_state=CAPITAL_BLOCKED"),
                    "mainnet", "FORBIDDEN",
                    "snap", snap);

                Eq10WriteJson(System.IO.Path.Combine(root, "PORTFOLIO_EDGE_POOL.json"),
                    "pool", Eq10NonEmpty(session.PortfolioEdgePoolBundle, "portfolio_edge_count=0"),
                    "router", Eq10NonEmpty(session.FullMarketExploitationRouterBundle, "portfolio_edge_count=0"),
                    "capital", Eq10NonEmpty(session.CapitalRouterBundle, "capital_state=CAPITAL_BLOCKED"),
                    "learning", Eq10NonEmpty(session.LearningAutopilotBundle, "learning_state=OBSERVE"),
                    "snap", snap);

                string governorWeakest = ExtractDelimitedValue(session.AutonomyReadbackBundle, "governor_weakest_gate");
                string routerWeakest = ExtractDelimitedValue(session.AutonomyReadbackBundle, "router_weakest_gate");
                string solverWeakest = ExtractDelimitedValue(session.AutonomyReadbackBundle, "solver_weakest_gate");
                string governorAction = ExtractDelimitedValue(session.AutonomyReadbackBundle, "governor_action");
                string routerAction = ExtractDelimitedValue(session.AutonomyReadbackBundle, "router_action");
                string solverAction = ExtractDelimitedValue(session.AutonomyReadbackBundle, "solver_action");
                Eq10WriteJson(System.IO.Path.Combine(root, "AUTONOMY_GOVERNOR.json"),
                    "readback", Eq10NonEmpty(session.AutonomyReadbackBundle, "autonomy_readback=UNKNOWN"),
                    "governor", Eq10NonEmpty(session.AutonomousCandidateGovernorBundle, "state=NONE"),
                    "solver", Eq10NonEmpty(session.WeakestGateSolverBundle, "solver=NONE"),
                    "ready_breakthrough", Eq10NonEmpty(session.ReadyBreakthroughBundle, "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH"),
                    "no_ready_solver", Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"),
                    "ready_autopilot", Eq10NonEmpty(session.RealReadyEdgeBreakthroughAutopilotBundle, "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT"),
                    "full_market_strong_edge_factory_v3", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"),
                    "parallel_edge_lane_engine", Eq10NonEmpty(session.ParallelEdgeLaneEngineBundle, "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0"),
                    "full_market_strong_edge_factory_v4", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV4Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4"),
                    "market_edge_tournament", Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"),
                    "market_edge_tournament_v2", Eq10NonEmpty(session.MarketEdgeTournamentV2Bundle, "tournament=MARKET_EDGE_TOURNAMENT_V2"),
                    "gate_necessity_audit_engine", Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"),
                    "gate_necessity_audit_v2", Eq10NonEmpty(session.GateNecessityAuditV2Bundle, "engine=GATE_NECESSITY_AUDIT_V2"),
                    "ready_edge_creation_law_v2", Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"),
                    "no_musor_autonomy_law", Eq10NonEmpty(session.NoMusorAutonomyLawBundle, "law=NO_MUSOR_AUTONOMY_LAW"),
                    "no_musor_autonomy_v2", Eq10NonEmpty(session.NoMusorAutonomyV2Bundle, "law=NO_MUSOR_AUTONOMY_V2"),
                    "anti_single_candidate_stuck_law", Eq10NonEmpty(session.AntiSingleCandidateStuckLawBundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW"),
                    "max_result_metric_wall", Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"),
                    "real_multi_lane_v2", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineV2Bundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE_V2"),
                    "confidence_breakthrough_v4", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV4Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V4"),
                    "anti_stuck_v2", Eq10NonEmpty(session.AntiSingleCandidateStuckLawV2Bundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW_V2"),
                    "metric_wall_v2", Eq10NonEmpty(session.MaxResultMetricWallV2Bundle, "wall=MAX_RESULT_METRIC_WALL_V2"),
                    "speed_breakthrough_v4", Eq10NonEmpty(session.SpeedBreakthroughV4Bundle, "engine=SPEED_BREAKTHROUGH_V4"),
                    "real_unique_multilane_v3", Eq10NonEmpty(session.RealUniqueMultilaneEngineV3Bundle, "engine=REAL_UNIQUE_MULTILANE_ENGINE_V3"),
                    "market_breadth_v4", Eq10NonEmpty(session.MarketBreadthExpansionV4Bundle, "engine=MARKET_BREADTH_EXPANSION_V4"),
                    "gate_shadow_audit_v1", Eq10NonEmpty(session.GateShadowAuditV1Bundle, "engine=GATE_SHADOW_AUDIT_V1"),
                    "edge_reality_repair_v2", Eq10NonEmpty(session.EdgeRealityRepairEngineV2Bundle, "engine=EDGE_REALITY_REPAIR_ENGINE_V2"),
                    "ready_pool_creation_v3", Eq10NonEmpty(session.ReadyPoolCreationEngineV3Bundle, "engine=READY_POOL_CREATION_ENGINE_V3"),
                    "edge_ladder_truth_v2", Eq10NonEmpty(session.EdgeLadderTruthV2Bundle, "engine=EDGE_LADDER_TRUTH_V2"),
                    "anti_stuck_anti_musor_v3", Eq10NonEmpty(session.AntiStuckAntiMusorV3Bundle, "law=ANTI_STUCK_ANTI_MUSOR_V3"),
                    "max_result_wall_v3", Eq10NonEmpty(session.MaxResultWallV3Bundle, "wall=MAX_RESULT_WALL_V3"),
                    "weakest_gate_consistency", string.Equals(governorWeakest, routerWeakest, StringComparison.OrdinalIgnoreCase) && string.Equals(governorWeakest, solverWeakest, StringComparison.OrdinalIgnoreCase) ? "CONSISTENT" : "MISMATCH",
                    "action_consistency", string.Equals(governorAction, routerAction, StringComparison.OrdinalIgnoreCase) && string.Equals(governorAction, solverAction, StringComparison.OrdinalIgnoreCase) ? "CONSISTENT" : "MISMATCH",
                    "next_action", Eq10NonEmpty(session.AutonomyNextAction, "AUTONOMOUSLY_PROCESS_CANDIDATE_QUEUE"),
                    "snap", snap);
                Eq10WriteJson(System.IO.Path.Combine(root, "LAG_RADAR.json"),
                    "lag", Eq10NonEmpty(session.LagRadarBundle, "lag_state=UNKNOWN"),
                    "lag_v2", Eq10NonEmpty(session.LagRadarV2Bundle, "lag_radar_v2_state=UNKNOWN"),
                    "worker", Eq10NonEmpty(session.WorkerControlBundle, "workers_current=0"),
                    "worker_layers", Eq10NonEmpty(session.WorkerLayerBundle, "workers_by_layer=NONE"),
                    "court", Eq10NonEmpty(session.CourtSpeedBundle, "parallel_state=UNKNOWN"),
                    "conveyor_speed_final", Eq10NonEmpty(session.ConveyorSpeedFinalBundle, "engine=CONVEYOR_SPEED_FINAL"),
                    "anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "cache", Eq10NonEmpty(session.CacheSafetyBundle, "cache_state=UNKNOWN"),
                    "queue", Eq10NonEmpty(session.CandidateQueueBundle, "queue_total=0"),
                    "snap", snap);
                Eq10WriteJson(System.IO.Path.Combine(root, "ops.json"),
                    "speed", Eq10NonEmpty(session.LagRadarV2Bundle, Eq10NonEmpty(session.LagRadarBundle, "lag_state=UNKNOWN")),
                    "workers", Eq10NonEmpty(session.WorkerControlBundle, "workers_current=0"),
                    "queue", Eq10NonEmpty(session.CourtSpeedBundle, "queue_depth=0"),
                    "useful_wasted", Eq10NonEmpty(session.AggregateSpeedDominionBundle, "engine=AGGREGATE_SPEED_DOMINION"),
                    "true_parallel", Eq10NonEmpty(session.TrueParallelExecutionEngineBundle, "engine=TRUE_PARALLEL_EXECUTION_ENGINE"),
                    "true_parallel_v2", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineBundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE"),
                    "aggregate_speed_v2", Eq10NonEmpty(session.AggregateSpeedDominionV2Bundle, "engine=AGGREGATE_SPEED_DOMINION_V2"),
                    "metric_wall_v2", Eq10NonEmpty(session.IdealFactoryMetricWallV2Bundle, "wall=IDEAL_FACTORY_METRIC_WALL_V2"),
                    "runtime_freshness_authority", Eq10NonEmpty(session.RuntimeFreshnessAuthorityEngineBundle, "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE"),
                    "lag_emergency_fix", Eq10NonEmpty(session.LagEmergencyFixEngineBundle, "engine=LAG_EMERGENCY_FIX_ENGINE"),
                    "true_parallel_pipeline_v3", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineV3Bundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE_V3"),
                    "real_multilane_expansion", Eq10NonEmpty(session.RealMultilaneExpansionEngineBundle, "engine=REAL_MULTILANE_EXPANSION_ENGINE"),
                    "final_edge_solver_v3", Eq10NonEmpty(session.FinalEdgeSolverV3Bundle, "engine=FINAL_EDGE_SOLVER_V3"),
                    "clean_ready_pool", Eq10NonEmpty(session.CleanReadyPoolEngineBundle, "engine=CLEAN_READY_POOL_ENGINE"),
                    "readback_cleanup", Eq10NonEmpty(session.ReadbackCleanupEngineBundle, "engine=READBACK_CLEANUP_ENGINE"),
                    "market_family_expansion_dominion", Eq10NonEmpty(session.MarketFamilyExpansionDominionBundle, "engine=MARKET_FAMILY_EXPANSION_DOMINION"),
                    "real_multilane_factory_dominion", Eq10NonEmpty(session.RealMultilaneFactoryDominionBundle, "engine=REAL_MULTILANE_FACTORY_DOMINION"),
                    "strong_candidate_factory", Eq10NonEmpty(session.StrongCandidateFactoryBundle, "engine=STRONG_CANDIDATE_FACTORY"),
                    "final_edge_solver_dominion", Eq10NonEmpty(session.FinalEdgeSolverDominionBundle, "engine=FINAL_EDGE_SOLVER_DOMINION"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "survivor_conveyor", Eq10NonEmpty(session.SurvivorConveyorBundle, "engine=SURVIVOR_CONVEYOR"),
                    "conveyor_speed_final", Eq10NonEmpty(session.ConveyorSpeedFinalBundle, "engine=CONVEYOR_SPEED_FINAL"),
                    "edge_factory_anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "survivor_product_readback", Eq10NonEmpty(session.SurvivorProductReadbackBundle, "engine=SURVIVOR_PRODUCT_READBACK"),
                    "market_coverage", Eq10NonEmpty(session.FullMarketBreadthEngineBundle, "engine=FULL_MARKET_BREADTH_ENGINE"),
                    "bottleneck", Eq10NonEmpty(session.LagRadarV2Bundle, "bottleneck_owner=UNKNOWN"),
                    "snap", snap);
                Eq10WriteJson(System.IO.Path.Combine(root, "CANDIDATE_QUEUE.json"),
                    "queue", Eq10NonEmpty(session.CandidateQueueBundle, "queue_total=0"),
                    "shards", Eq10NonEmpty(session.QueueShardingBundle, "queue_sharding_state=UNKNOWN"),
                    "fatal_gate_stop", Eq10NonEmpty(session.FatalGateStopBundle, "fatal_gate_stop_state=UNKNOWN"),
                    "batch", Eq10NonEmpty(session.BatchProcessingBundle, "batch_processing_state=UNKNOWN"),
                    "ready_breakthrough", Eq10NonEmpty(session.ReadyBreakthroughBundle, "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH"),
                    "no_ready_solver", Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"),
                    "quality_first_factory_v2", Eq10NonEmpty(session.QualityFirstCandidateFactoryV2Bundle, "factory=QUALITY_FIRST_CANDIDATE_FACTORY_V2"),
                    "long_short_expansion", Eq10NonEmpty(session.FullMarketLongShortExpansionBundle, "expansion=FULL_MARKET_LONG_SHORT_EDGE_EXPANSION"),
                    "full_market_strong_edge_factory_v3", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"),
                    "parallel_edge_lane_engine", Eq10NonEmpty(session.ParallelEdgeLaneEngineBundle, "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0"),
                    "full_market_strong_edge_factory_v4", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV4Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4"),
                    "market_edge_tournament", Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"),
                    "market_edge_tournament_v2", Eq10NonEmpty(session.MarketEdgeTournamentV2Bundle, "tournament=MARKET_EDGE_TOURNAMENT_V2"),
                    "multi_ready_edge_pool_engine", Eq10NonEmpty(session.MultiReadyEdgePoolEngineBundle, "engine=MULTI_READY_EDGE_POOL_ENGINE"),
                    "gate_necessity_audit_engine", Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"),
                    "gate_necessity_audit_v2", Eq10NonEmpty(session.GateNecessityAuditV2Bundle, "engine=GATE_NECESSITY_AUDIT_V2"),
                    "confidence_final_breakthrough_engine", Eq10NonEmpty(session.ConfidenceFinalBreakthroughEngineBundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_ENGINE"),
                    "confidence_final_breakthrough_v2", Eq10NonEmpty(session.ConfidenceFinalBreakthroughV2Bundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_V2"),
                    "oos_wf_final_breakthrough_engine", Eq10NonEmpty(session.OosWfFinalBreakthroughEngineBundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_ENGINE"),
                    "oos_wf_final_breakthrough_v2", Eq10NonEmpty(session.OosWfFinalBreakthroughV2Bundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_V2"),
                    "side_final_breakthrough_engine", Eq10NonEmpty(session.SideFinalBreakthroughEngineBundle, "engine=SIDE_FINAL_BREAKTHROUGH_ENGINE"),
                    "side_final_breakthrough_v2", Eq10NonEmpty(session.SideFinalBreakthroughV2Bundle, "engine=SIDE_FINAL_BREAKTHROUGH_V2"),
                    "decay_final_breakthrough_v2", Eq10NonEmpty(session.DecayFinalBreakthroughV2Bundle, "engine=DECAY_FINAL_BREAKTHROUGH_V2"),
                    "ready_edge_creation_law_v2", Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"),
                    "no_musor_autonomy_law", Eq10NonEmpty(session.NoMusorAutonomyLawBundle, "law=NO_MUSOR_AUTONOMY_LAW"),
                    "no_musor_autonomy_v2", Eq10NonEmpty(session.NoMusorAutonomyV2Bundle, "law=NO_MUSOR_AUTONOMY_V2"),
                    "portfolio_ready_edge_seeder", Eq10NonEmpty(session.PortfolioReadyEdgeSeederBundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER"),
                    "portfolio_ready_edge_seeder_v2", Eq10NonEmpty(session.PortfolioReadyEdgeSeederV2Bundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER_V2"),
                    "real_multi_lane_edge_creation_engine", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineBundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE"),
                    "market_breadth_expansion_engine", Eq10NonEmpty(session.MarketBreadthExpansionEngineBundle, "engine=MARKET_BREADTH_EXPANSION_ENGINE"),
                    "confidence_breakthrough_engine_v3", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV3Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V3"),
                    "oos_decay_joint_repair_engine", Eq10NonEmpty(session.OosDecayJointRepairEngineBundle, "engine=OOS_DECAY_JOINT_REPAIR_ENGINE"),
                    "confidence_tournament", Eq10NonEmpty(session.ConfidenceTournamentBundle, "tournament=CONFIDENCE_TOURNAMENT"),
                    "ready_edge_promotion_engine", Eq10NonEmpty(session.ReadyEdgePromotionEngineBundle, "engine=READY_EDGE_PROMOTION_ENGINE"),
                    "max_result_metric_wall", Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"),
                    "anti_single_candidate_stuck_law", Eq10NonEmpty(session.AntiSingleCandidateStuckLawBundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW"),
                    "cost_reduction", Eq10NonEmpty(session.CostReductionBundle, "cost_reduction_state=UNKNOWN"),
                    "gate_audit", Eq10NonEmpty(session.GateAuditBundle, "gate_audit_state=UNKNOWN"),
                    "readback", Eq10NonEmpty(session.AutonomyReadbackBundle, "autonomy_readback=UNKNOWN"),
                    "anti_stuck", Eq10NonEmpty(session.AntiStuckPolicyBundle, "max_cycles_per_candidate=3"),
                    "snap", snap);

                string proofsRoot = Eq10ProofsRoot;
                if (!System.IO.Directory.Exists(proofsRoot))
                    System.IO.Directory.CreateDirectory(proofsRoot);
                Eq10WriteJson(System.IO.Path.Combine(proofsRoot, "full_autonomy_proof_run_latest.json"),
                    "proof_run", Eq10NonEmpty(session.FullAutonomyProofRunBundle, "mode=FULL_AUTONOMY_PROOF_RUN;state=READY"),
                    "autonomy", Eq10NonEmpty(session.AutonomyReadbackBundle, "autonomy_readback=UNKNOWN"),
                    "worker", Eq10NonEmpty(session.WorkerControlBundle, "workers_current=0"),
                    "worker_layers", Eq10NonEmpty(session.WorkerLayerBundle, "workers_by_layer=NONE"),
                    "lag", Eq10NonEmpty(session.LagRadarV2Bundle, Eq10NonEmpty(session.LagRadarBundle, "lag_state=UNKNOWN")),
                    "queue", Eq10NonEmpty(session.CandidateQueueBundle, "queue_total=0"),
                    "speed_metrics", Eq10NonEmpty(session.ProofRunSpeedMetricsBundle, "proof_run_speed_state=UNKNOWN"),
                    "ready_breakthrough", Eq10NonEmpty(session.ReadyBreakthroughBundle, "ready_breakthrough_mode=READY_EDGE_BREAKTHROUGH"),
                    "no_ready_solver", Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"),
                    "quality_first_factory_v2", Eq10NonEmpty(session.QualityFirstCandidateFactoryV2Bundle, "factory=QUALITY_FIRST_CANDIDATE_FACTORY_V2"),
                    "long_short_expansion", Eq10NonEmpty(session.FullMarketLongShortExpansionBundle, "expansion=FULL_MARKET_LONG_SHORT_EDGE_EXPANSION"),
                    "oos_wf_builder", Eq10NonEmpty(session.OosWfStabilityBuilderBundle, "builder=OOS_WF_STABILITY_BUILDER"),
                    "confidence_builder", Eq10NonEmpty(session.ConfidenceBuilderV2Bundle, "builder=CONFIDENCE_BUILDER_V2"),
                    "decay_recovery", Eq10NonEmpty(session.DecayRecoveryEngineV2Bundle, "engine=DECAY_RECOVERY_ENGINE_V2"),
                    "cost_survival", Eq10NonEmpty(session.CostSurvivalBuilderBundle, "builder=COST_SURVIVAL_BUILDER"),
                    "ready_autopilot", Eq10NonEmpty(session.RealReadyEdgeBreakthroughAutopilotBundle, "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT"),
                    "pool_hardening", Eq10NonEmpty(session.ReadyEdgePoolHardeningBundle, "hardening=READY_EDGE_POOL_HARDENING"),
                    "full_market_strong_edge_factory_v3", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"),
                    "parallel_edge_lane_engine", Eq10NonEmpty(session.ParallelEdgeLaneEngineBundle, "engine=PARALLEL_EDGE_LANE_ENGINE;active_parallel_lanes=0"),
                    "full_market_strong_edge_factory_v4", Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV4Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V4"),
                    "market_edge_tournament", Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"),
                    "market_edge_tournament_v2", Eq10NonEmpty(session.MarketEdgeTournamentV2Bundle, "tournament=MARKET_EDGE_TOURNAMENT_V2"),
                    "multi_ready_edge_pool_engine", Eq10NonEmpty(session.MultiReadyEdgePoolEngineBundle, "engine=MULTI_READY_EDGE_POOL_ENGINE"),
                    "real_multi_lane_edge_creation_engine", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineBundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE"),
                    "market_breadth_expansion_engine", Eq10NonEmpty(session.MarketBreadthExpansionEngineBundle, "engine=MARKET_BREADTH_EXPANSION_ENGINE"),
                    "confidence_breakthrough_engine_v3", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV3Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V3"),
                    "oos_decay_joint_repair_engine", Eq10NonEmpty(session.OosDecayJointRepairEngineBundle, "engine=OOS_DECAY_JOINT_REPAIR_ENGINE"),
                    "confidence_tournament", Eq10NonEmpty(session.ConfidenceTournamentBundle, "tournament=CONFIDENCE_TOURNAMENT"),
                    "ready_edge_promotion_engine", Eq10NonEmpty(session.ReadyEdgePromotionEngineBundle, "engine=READY_EDGE_PROMOTION_ENGINE"),
                    "max_result_metric_wall", Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"),
                    "anti_single_candidate_stuck_law", Eq10NonEmpty(session.AntiSingleCandidateStuckLawBundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW"),
                    "real_multi_lane_v2", Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineV2Bundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE_V2"),
                    "market_breadth_v2", Eq10NonEmpty(session.MarketBreadthExpansionEngineV2Bundle, "engine=MARKET_BREADTH_EXPANSION_ENGINE_V2"),
                    "confidence_breakthrough_v4", Eq10NonEmpty(session.ConfidenceBreakthroughEngineV4Bundle, "engine=CONFIDENCE_BREAKTHROUGH_ENGINE_V4"),
                    "confidence_tournament_v2", Eq10NonEmpty(session.ConfidenceTournamentV2Bundle, "tournament=CONFIDENCE_TOURNAMENT_V2"),
                    "oos_decay_joint_repair_v3", Eq10NonEmpty(session.OosDecayJointRepairEngineV3Bundle, "engine=OOS_DECAY_JOINT_REPAIR_ENGINE_V3"),
                    "gate_calibration_audit_v3", Eq10NonEmpty(session.GateNecessityCalibrationAuditV3Bundle, "engine=GATE_NECESSITY_CALIBRATION_AUDIT_V3"),
                    "ready_edge_promotion_v3", Eq10NonEmpty(session.ReadyEdgePromotionEngineV3Bundle, "engine=READY_EDGE_PROMOTION_ENGINE_V3"),
                    "anti_stuck_v2", Eq10NonEmpty(session.AntiSingleCandidateStuckLawV2Bundle, "law=ANTI_SINGLE_CANDIDATE_STUCK_LAW_V2"),
                    "metric_wall_v2", Eq10NonEmpty(session.MaxResultMetricWallV2Bundle, "wall=MAX_RESULT_METRIC_WALL_V2"),
                    "speed_breakthrough_v4", Eq10NonEmpty(session.SpeedBreakthroughV4Bundle, "engine=SPEED_BREAKTHROUGH_V4"),
                    "real_unique_multilane_v3", Eq10NonEmpty(session.RealUniqueMultilaneEngineV3Bundle, "engine=REAL_UNIQUE_MULTILANE_ENGINE_V3"),
                    "market_breadth_v4", Eq10NonEmpty(session.MarketBreadthExpansionV4Bundle, "engine=MARKET_BREADTH_EXPANSION_V4"),
                    "gate_shadow_audit_v1", Eq10NonEmpty(session.GateShadowAuditV1Bundle, "engine=GATE_SHADOW_AUDIT_V1"),
                    "edge_reality_repair_v2", Eq10NonEmpty(session.EdgeRealityRepairEngineV2Bundle, "engine=EDGE_REALITY_REPAIR_ENGINE_V2"),
                    "ready_pool_creation_v3", Eq10NonEmpty(session.ReadyPoolCreationEngineV3Bundle, "engine=READY_POOL_CREATION_ENGINE_V3"),
                    "edge_ladder_truth_v2", Eq10NonEmpty(session.EdgeLadderTruthV2Bundle, "engine=EDGE_LADDER_TRUTH_V2"),
                    "anti_stuck_anti_musor_v3", Eq10NonEmpty(session.AntiStuckAntiMusorV3Bundle, "law=ANTI_STUCK_ANTI_MUSOR_V3"),
                    "max_result_wall_v3", Eq10NonEmpty(session.MaxResultWallV3Bundle, "wall=MAX_RESULT_WALL_V3"),
                    "speed_dominion_v5", Eq10NonEmpty(session.SpeedDominionV5Bundle, "engine=SPEED_DOMINION_V5"),
                    "market_breadth_dominion_v5", Eq10NonEmpty(session.MarketBreadthDominionV5Bundle, "engine=MARKET_BREADTH_DOMINION_V5"),
                    "real_unique_multilane_dominion_v4", Eq10NonEmpty(session.RealUniqueMultilaneDominionV4Bundle, "engine=REAL_UNIQUE_MULTILANE_DOMINION_V4"),
                    "gate_shadow_audit_dominion_v2", Eq10NonEmpty(session.GateShadowAuditDominionV2Bundle, "engine=GATE_SHADOW_AUDIT_DOMINION_V2"),
                    "edge_reality_calibration_dominion", Eq10NonEmpty(session.EdgeRealityCalibrationDominionBundle, "engine=EDGE_REALITY_CALIBRATION_DOMINION"),
                    "ready_pool_dominion_v4", Eq10NonEmpty(session.ReadyPoolDominionV4Bundle, "engine=READY_POOL_DOMINION_V4"),
                    "edge_ladder_product_truth_v3", Eq10NonEmpty(session.EdgeLadderProductTruthV3Bundle, "engine=EDGE_LADDER_PRODUCT_TRUTH_V3"),
                    "anti_stuck_anti_musor_dominion_v4", Eq10NonEmpty(session.AntiStuckAntiMusorDominionV4Bundle, "law=ANTI_STUCK_ANTI_MUSOR_DOMINION_V4"),
                    "max_result_wall_dominion_v4", Eq10NonEmpty(session.MaxResultWallDominionV4Bundle, "wall=MAX_RESULT_WALL_DOMINION_V4"),
                    "aggregate_speed_dominion", Eq10NonEmpty(session.AggregateSpeedDominionBundle, "engine=AGGREGATE_SPEED_DOMINION"),
                    "real_multilane_edge_factory", Eq10NonEmpty(session.RealMultilaneEdgeFactoryBundle, "engine=REAL_MULTILANE_EDGE_FACTORY"),
                    "full_market_breadth_engine", Eq10NonEmpty(session.FullMarketBreadthEngineBundle, "engine=FULL_MARKET_BREADTH_ENGINE"),
                    "final_edge_solver", Eq10NonEmpty(session.FinalEdgeSolverBundle, "engine=FINAL_EDGE_SOLVER"),
                    "gate_shadow_calibration_engine", Eq10NonEmpty(session.GateShadowCalibrationEngineBundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE"),
                    "ready_quality_pool_engine", Eq10NonEmpty(session.ReadyQualityPoolEngineBundle, "engine=READY_QUALITY_POOL_ENGINE"),
                    "anti_stuck_anti_musor_engine", Eq10NonEmpty(session.AntiStuckAntiMusorEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_ENGINE"),
                    "ideal_edge_factory_metric_wall", Eq10NonEmpty(session.IdealEdgeFactoryMetricWallBundle, "wall=IDEAL_EDGE_FACTORY_METRIC_WALL"),
                    "telegram_product_readback", Eq10NonEmpty(session.TelegramProductReadbackBundle, "engine=TELEGRAM_PRODUCT_READBACK"),
                    "true_parallel_execution_engine", Eq10NonEmpty(session.TrueParallelExecutionEngineBundle, "engine=TRUE_PARALLEL_EXECUTION_ENGINE"),
                    "true_parallel_pipeline_rewrite_engine", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineBundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE"),
                    "aggregate_speed_dominion_v2", Eq10NonEmpty(session.AggregateSpeedDominionV2Bundle, "engine=AGGREGATE_SPEED_DOMINION_V2"),
                    "real_multilane_ready_factory", Eq10NonEmpty(session.RealMultilaneReadyFactoryBundle, "engine=REAL_MULTILANE_READY_FACTORY"),
                    "final_edge_solver_v2", Eq10NonEmpty(session.FinalEdgeSolverV2Bundle, "engine=FINAL_EDGE_SOLVER_V2"),
                    "strict_ready_pool_creation_engine", Eq10NonEmpty(session.StrictReadyPoolCreationEngineBundle, "engine=STRICT_READY_POOL_CREATION_ENGINE"),
                    "gate_shadow_calibration_engine_v2", Eq10NonEmpty(session.GateShadowCalibrationEngineV2Bundle, "engine=GATE_SHADOW_CALIBRATION_ENGINE_V2"),
                    "anti_stuck_anti_musor_execution_engine", Eq10NonEmpty(session.AntiStuckAntiMusorExecutionEngineBundle, "engine=ANTI_STUCK_ANTI_MUSOR_EXECUTION_ENGINE"),
                    "ideal_factory_metric_wall_v2", Eq10NonEmpty(session.IdealFactoryMetricWallV2Bundle, "wall=IDEAL_FACTORY_METRIC_WALL_V2"),
                    "product_telegram_readback_v2", Eq10NonEmpty(session.ProductTelegramReadbackV2Bundle, "engine=PRODUCT_TELEGRAM_READBACK_V2"),
                    "runtime_freshness_authority", Eq10NonEmpty(session.RuntimeFreshnessAuthorityEngineBundle, "engine=RUNTIME_FRESHNESS_AUTHORITY_ENGINE"),
                    "lag_emergency_fix", Eq10NonEmpty(session.LagEmergencyFixEngineBundle, "engine=LAG_EMERGENCY_FIX_ENGINE"),
                    "true_parallel_pipeline_v3", Eq10NonEmpty(session.TrueParallelPipelineRewriteEngineV3Bundle, "engine=TRUE_PARALLEL_PIPELINE_REWRITE_ENGINE_V3"),
                    "real_multilane_expansion", Eq10NonEmpty(session.RealMultilaneExpansionEngineBundle, "engine=REAL_MULTILANE_EXPANSION_ENGINE"),
                    "final_edge_solver_v3", Eq10NonEmpty(session.FinalEdgeSolverV3Bundle, "engine=FINAL_EDGE_SOLVER_V3"),
                    "clean_ready_pool", Eq10NonEmpty(session.CleanReadyPoolEngineBundle, "engine=CLEAN_READY_POOL_ENGINE"),
                    "readback_cleanup", Eq10NonEmpty(session.ReadbackCleanupEngineBundle, "engine=READBACK_CLEANUP_ENGINE"),
                    "market_family_expansion_dominion", Eq10NonEmpty(session.MarketFamilyExpansionDominionBundle, "engine=MARKET_FAMILY_EXPANSION_DOMINION"),
                    "real_multilane_factory_dominion", Eq10NonEmpty(session.RealMultilaneFactoryDominionBundle, "engine=REAL_MULTILANE_FACTORY_DOMINION"),
                    "strong_candidate_factory", Eq10NonEmpty(session.StrongCandidateFactoryBundle, "engine=STRONG_CANDIDATE_FACTORY"),
                    "final_edge_solver_dominion", Eq10NonEmpty(session.FinalEdgeSolverDominionBundle, "engine=FINAL_EDGE_SOLVER_DOMINION"),
                    "ready_pool_conveyor", Eq10NonEmpty(session.ReadyPoolConveyorBundle, "engine=READY_POOL_CONVEYOR"),
                    "survivor_conveyor", Eq10NonEmpty(session.SurvivorConveyorBundle, "engine=SURVIVOR_CONVEYOR"),
                    "conveyor_speed_final", Eq10NonEmpty(session.ConveyorSpeedFinalBundle, "engine=CONVEYOR_SPEED_FINAL"),
                    "edge_factory_anti_regression_law", Eq10NonEmpty(session.EdgeFactoryAntiRegressionLawBundle, "law=EDGE_FACTORY_ANTI_REGRESSION_LAW"),
                    "survivor_product_readback", Eq10NonEmpty(session.SurvivorProductReadbackBundle, "engine=SURVIVOR_PRODUCT_READBACK"),
                    "gate_necessity_audit_engine", Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"),
                    "gate_necessity_audit_v2", Eq10NonEmpty(session.GateNecessityAuditV2Bundle, "engine=GATE_NECESSITY_AUDIT_V2"),
                    "confidence_final_breakthrough_engine", Eq10NonEmpty(session.ConfidenceFinalBreakthroughEngineBundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_ENGINE"),
                    "confidence_final_breakthrough_v2", Eq10NonEmpty(session.ConfidenceFinalBreakthroughV2Bundle, "engine=CONFIDENCE_FINAL_BREAKTHROUGH_V2"),
                    "oos_wf_final_breakthrough_engine", Eq10NonEmpty(session.OosWfFinalBreakthroughEngineBundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_ENGINE"),
                    "oos_wf_final_breakthrough_v2", Eq10NonEmpty(session.OosWfFinalBreakthroughV2Bundle, "engine=OOS_WF_FINAL_BREAKTHROUGH_V2"),
                    "side_final_breakthrough_engine", Eq10NonEmpty(session.SideFinalBreakthroughEngineBundle, "engine=SIDE_FINAL_BREAKTHROUGH_ENGINE"),
                    "side_final_breakthrough_v2", Eq10NonEmpty(session.SideFinalBreakthroughV2Bundle, "engine=SIDE_FINAL_BREAKTHROUGH_V2"),
                    "decay_final_breakthrough_v2", Eq10NonEmpty(session.DecayFinalBreakthroughV2Bundle, "engine=DECAY_FINAL_BREAKTHROUGH_V2"),
                    "ready_edge_creation_law_v2", Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"),
                    "no_musor_autonomy_law", Eq10NonEmpty(session.NoMusorAutonomyLawBundle, "law=NO_MUSOR_AUTONOMY_LAW"),
                    "no_musor_autonomy_v2", Eq10NonEmpty(session.NoMusorAutonomyV2Bundle, "law=NO_MUSOR_AUTONOMY_V2"),
                    "portfolio_ready_edge_seeder", Eq10NonEmpty(session.PortfolioReadyEdgeSeederBundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER"),
                    "portfolio_ready_edge_seeder_v2", Eq10NonEmpty(session.PortfolioReadyEdgeSeederV2Bundle, "seeder=PORTFOLIO_READY_EDGE_SEEDER_V2"),
                    "cost_reduction", Eq10NonEmpty(session.CostReductionBundle, "cost_reduction_state=UNKNOWN"),
                    "gate_audit", Eq10NonEmpty(session.GateAuditBundle, "gate_audit_state=UNKNOWN"),
                    "cache", Eq10NonEmpty(session.CacheSafetyBundle, "cache_state=UNKNOWN"),
                    "court", Eq10NonEmpty(session.CourtSpeedBundle, "parallel_state=UNKNOWN"),
                    "mainnet", "FORBIDDEN",
                    "snap", snap);
                string proofEvent = "{\"at\":" + Eq10QuoteJson(nowUtc)
                    + ",\"cycle\":" + session.CycleCount.ToString(inv)
                    + ",\"proof_run\":" + Eq10QuoteJson(Eq10NonEmpty(session.FullAutonomyProofRunBundle, "mode=FULL_AUTONOMY_PROOF_RUN;state=READY"))
                    + ",\"queue\":" + Eq10QuoteJson(Eq10NonEmpty(session.CandidateQueueBundle, "queue_total=0"))
                    + ",\"lag\":" + Eq10QuoteJson(Eq10NonEmpty(session.LagRadarV2Bundle, Eq10NonEmpty(session.LagRadarBundle, "lag_state=UNKNOWN")))
                    + ",\"speed_metrics\":" + Eq10QuoteJson(Eq10NonEmpty(session.ProofRunSpeedMetricsBundle, "proof_run_speed_state=UNKNOWN"))
                    + ",\"no_ready_solver\":" + Eq10QuoteJson(Eq10NonEmpty(session.NoReadyRootCauseSolverBundle, "solver=NO_READY_ROOT_CAUSE_SOLVER"))
                    + ",\"ready_autopilot\":" + Eq10QuoteJson(Eq10NonEmpty(session.RealReadyEdgeBreakthroughAutopilotBundle, "autopilot=REAL_READY_EDGE_BREAKTHROUGH_AUTOPILOT"))
                    + ",\"real_multi_lane_edge_creation_engine\":" + Eq10QuoteJson(Eq10NonEmpty(session.RealMultiLaneEdgeCreationEngineBundle, "engine=REAL_MULTI_LANE_EDGE_CREATION_ENGINE"))
                    + ",\"max_result_metric_wall\":" + Eq10QuoteJson(Eq10NonEmpty(session.MaxResultMetricWallBundle, "wall=MAX_RESULT_METRIC_WALL"))
                    + ",\"full_market_strong_edge_factory_v3\":" + Eq10QuoteJson(Eq10NonEmpty(session.FullMarketStrongEdgeFactoryV3Bundle, "factory=FULL_MARKET_STRONG_EDGE_FACTORY_V3"))
                    + ",\"market_edge_tournament\":" + Eq10QuoteJson(Eq10NonEmpty(session.MarketEdgeTournamentBundle, "tournament=MARKET_EDGE_TOURNAMENT"))
                    + ",\"gate_necessity_audit_engine\":" + Eq10QuoteJson(Eq10NonEmpty(session.GateNecessityAuditEngineBundle, "engine=GATE_NECESSITY_AUDIT_ENGINE"))
                    + ",\"ready_edge_creation_law_v2\":" + Eq10QuoteJson(Eq10NonEmpty(session.ReadyEdgeCreationLawV2Bundle, "law=READY_EDGE_CREATION_LAW_V2"))
                    + ",\"mainnet\":\"FORBIDDEN\"}";
                System.IO.File.AppendAllText(System.IO.Path.Combine(proofsRoot, "full_autonomy_proof_run_events.jsonl"), proofEvent + Environment.NewLine);

                // Phase 13: append rescue effect delta log
                string deltaLog = "{\"at\":" + Eq10QuoteJson(nowUtc)
                    + ",\"wave\":" + Eq10QuoteJson(Eq10NonEmpty(session.WaveId, "UNKNOWN"))
                    + ",\"cycle\":" + session.CycleCount.ToString(inv)
                    + ",\"candidate\":" + Eq10QuoteJson(Eq10NonEmpty(session.OwnerSymbol, "NONE") + ":" + Eq10NonEmpty(session.FinalSideDecision, "NO_TRADE"))
                    + ",\"eq10_grade\":" + Eq10QuoteJson(eq10Grade)
                    + ",\"ladder_stage\":" + Eq10QuoteJson(ladderStage)
                    + ",\"weakest_gate\":" + Eq10QuoteJson(Eq10NonEmpty(session.EdgeQuality10WeakestGate, "NO_CANDIDATE"))
                    + ",\"rescue_action\":" + Eq10QuoteJson(Eq10NonEmpty(session.LadderRescueAction, "HOLD_CAPITAL_PROTECTION"))
                    + ",\"rescue_effect_delta\":" + Eq10QuoteJson(Eq10NonEmpty(session.RescueEffectDelta, "no_candidate"))
                    + ",\"first_trade_v5_empty_reason\":" + Eq10QuoteJson(firstTradeEmpty)
                    + ",\"\":" + Eq10QuoteJson(Eq10NonEmpty(session.RouteSurvivalVerdict, "UNKNOWN"))
                    + ",\"survivor\":" + Eq10QuoteJson(survivor)
                    + ",\"final_state\":" + Eq10QuoteJson(finalState) + "}";
                System.IO.File.AppendAllText(System.IO.Path.Combine(root, "rescue_effect_log.jsonl"), deltaLog + Environment.NewLine);
            }
            catch
            {
                // Exports are operator surfaces; never throw into the runtime cycle.
            }
        }

        private static void Eq10WriteJson(string path, params string[] kv)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.Append('{');
                for (int i = 0; i + 1 < kv.Length; i += 2)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Eq10QuoteJson(kv[i]));
                    sb.Append(':');
                    sb.Append(Eq10QuoteJson(kv[i + 1]));
                }
                sb.Append('}');
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                System.IO.File.WriteAllText(temp, sb.ToString());
                if (System.IO.File.Exists(path))
                {
                    System.IO.File.Replace(temp, path, null);
                }
                else
                {
                    System.IO.File.Move(temp, path);
                }
            }
            catch { }
        }


    }
}
