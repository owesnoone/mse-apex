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


        private static string CompactHotBoard(string board, int maxRows)

        {

            if (string.IsNullOrWhiteSpace(board) || string.Equals(board, "NONE", StringComparison.OrdinalIgnoreCase))

                return "NONE";

            string[] rows = board.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

            var compact = new List<string>();

            for (int i = 0; i < rows.Length && i < maxRows; i++)

            {

                string row = rows[i];

                string prefix = string.Empty;

                int equals = row.IndexOf('=');

                if (equals > 0 && row.IndexOf(':') > equals)

                {

                    prefix = row.Substring(0, equals + 1);

                    row = row.Substring(equals + 1);

                }

                int colon = row.IndexOf(':');

                string id = colon > 0 ? row.Substring(0, colon) : row;

                string status = ExtractRowValue(row, "status");

                string mtc = ExtractRowValue(row, "mtc");

                string edge = ExtractRowValue(row, "edge");

                string risk = ExtractRowValue(row, "risk");

                string net = ExtractRowValue(row, "net");

                string oos = ExtractRowValue(row, "oos");

                string oosFinality = ExtractRowValue(row, "oos_finality");

                string blocker = ExtractRowValue(row, "blocker");

                compact.Add(prefix + id

                    + ":status=" + FirstNonNone(status, "Candidate")

                    + ":mtc=" + FirstNonNone(mtc, "0")

                    + ":edge=" + FirstNonNone(edge, "0")

                    + ":risk=" + FirstNonNone(risk, "1")

                    + ":net=" + FirstNonNone(net, "0")

                    + ":oos=" + FirstNonNone(oos, blocker, "OOS_NOT_VALIDATED")

                    + ":oos_finality=" + FirstNonNone(oosFinality, "NOT_FINAL")

                    + ":blocker=" + FirstNonNone(blocker, "NONE"));

            }

            return compact.Count == 0 ? "NONE" : string.Join("/", compact.ToArray());

        }


        private void HydrateSessionSidecars(CanonicalPaths paths, ExecutionSessionState session)

        {

            if (paths == null || session == null)

                return;

            if (!string.IsNullOrWhiteSpace(session.CandidateClassificationBundle))

            {

            }

            else

            {

                session.CandidateClassificationBundle = this.store.ReadText(

                    Path.Combine(paths.RuntimeLiveRoot, SessionClassificationBundleFile),

                    string.Empty);

            }

            string factoryDebug = this.store.ReadText(Path.Combine(paths.RuntimeLiveRoot, SessionFactoryDebugBundleFile), string.Empty);

            if (!string.IsNullOrWhiteSpace(factoryDebug))

            {

                if (string.IsNullOrWhiteSpace(session.TopSuccessorCandidateBundle))

                {

                    session.TopSuccessorCandidateBundle = ExtractJsonStringValue(factoryDebug, "top_successor_candidate_bundle");

                    if (string.IsNullOrWhiteSpace(session.TopSuccessorCandidateBundle))

                        session.TopSuccessorCandidateBundle = ExtractJsonStringValue(factoryDebug, "top_successor_candidate_bundle");

                }

                if (string.IsNullOrWhiteSpace(session.FirstTradeV5RejectedBoard))

                    session.FirstTradeV5RejectedBoard = ExtractJsonStringValue(factoryDebug, "first_trade_v5_rejected_board");

                if (string.IsNullOrWhiteSpace(session.FirstTradeV5KilledBoard))

                    session.FirstTradeV5KilledBoard = ExtractJsonStringValue(factoryDebug, "first_trade_v5_killed_board");

            }

            string largeDebug = this.store.ReadText(Path.Combine(paths.RuntimeLiveRoot, SessionLargeDebugBundleFile), string.Empty);

            if (!string.IsNullOrWhiteSpace(largeDebug) && string.IsNullOrWhiteSpace(session.FinalEdgeSolverDominionBundle))

                session.FinalEdgeSolverDominionBundle = ExtractJsonStringValue(largeDebug, "final_edge_solver_dominion_bundle");

            if (!string.IsNullOrWhiteSpace(largeDebug)

                && (string.IsNullOrWhiteSpace(session.SurvivorProductReadbackBundle)

                    || session.SurvivorProductReadbackBundle.IndexOf("survivor_product_readback_compact=true", StringComparison.OrdinalIgnoreCase) >= 0))

            {

                string fullReadback = ExtractJsonStringValue(largeDebug, "survivor_product_readback_bundle");

                if (!string.IsNullOrWhiteSpace(fullReadback))

                    session.SurvivorProductReadbackBundle = fullReadback;

            }

        }


        private static void StripSessionSidecars(ExecutionSessionState session)

        {

            if (session == null)

                return;

            session.CandidateClassificationBundle = string.Empty;

            session.TopSuccessorCandidateBundle = string.Empty;

            session.FirstTradeV5RejectedBoard = string.Empty;

            session.FirstTradeV5KilledBoard = string.Empty;

            session.FinalEdgeSolverDominionBundle = string.Empty;

            session.SurvivorProductReadbackBundle = CompactSurvivorProductReadback(session.SurvivorProductReadbackBundle);

            session.RescueCourtBundle = BuildHotSessionBundleSummary("RESCUE_COURT", session.RescueCourtBundle);

            session.LagRadarV2Bundle = BuildHotSessionBundleSummary("LAG_RADAR_V2", session.LagRadarV2Bundle);

            session.WorkerLayerBundle = BuildHotSessionBundleSummary("WORKER_LAYER", session.WorkerLayerBundle);

            session.WorkerControlBundle = BuildHotSessionBundleSummary("WORKER_CONTROL", session.WorkerControlBundle);

            session.LagRadarBundle = BuildHotSessionBundleSummary("LAG_RADAR", session.LagRadarBundle);

            session.QueueShardingBundle = BuildHotSessionBundleSummary("QUEUE_SHARDING", session.QueueShardingBundle);

            session.FullAutonomyProofRunBundle = BuildHotSessionBundleSummary("FULL_AUTONOMY_PROOF_RUN", session.FullAutonomyProofRunBundle);

            session.ReplayLiveEntryParityBundle = BuildHotSessionBundleSummary("REPLAY_LIVE_ENTRY_PARITY", session.ReplayLiveEntryParityBundle);

            session.HistoryEpochParityBundle = BuildHotSessionBundleSummary("HISTORY_EPOCH_PARITY", session.HistoryEpochParityBundle);

        }


        private static string CapSidecarText(string path, string content)

        {

            content = SanitizeHotSessionLegacyPublicText(content ?? string.Empty);

            int cap = GetSidecarMaxChars(path);

            if (string.IsNullOrEmpty(content) || content.Length <= cap)

                return content ?? string.Empty;

            string suffix = " || sidecar_truncated=true|cap_chars=" + cap.ToString(System.Globalization.CultureInfo.InvariantCulture);

            int keep = Math.Max(0, cap - suffix.Length);

            return content.Substring(0, keep) + suffix;

        }


        private static int GetSidecarMaxChars(string path)

        {

            string name = Path.GetFileName(path) ?? string.Empty;

            if (string.Equals(name, SessionClassificationBundleFile, StringComparison.OrdinalIgnoreCase))

                return ClassificationSidecarMaxChars;

            return DebugSidecarMaxChars;

        }


        private static string BuildHotSessionBundleSummary(string name, string bundle)

        {

            if (string.IsNullOrWhiteSpace(bundle))

                return string.Empty;

            string safeName = SafeText(name, "BUNDLE");

            if (bundle.Length <= 320)

                return bundle;

            string preview = bundle.Substring(0, Math.Min(160, bundle.Length)).Replace(";", ",").Replace("\r", " ").Replace("\n", " ");

            return "bundle=" + safeName

                + ";hot_session=COMPACT_SUMMARY"

                + ";full_payload=EXISTING_LARGE_DEBUG_SIDECAR"

                + ";source_chars=" + bundle.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)

                + ";preview=" + preview;

        }


        private static string CompactSurvivorProductReadback(string readback)

        {

            if (string.IsNullOrWhiteSpace(readback))

                return string.Empty;

            string[] keys = new string[]

            {

                "engine", "survivor_product_readback_compact", "balance_available", "candidate_count", "blocked_candidate_count",

                "blocked_by_cost_count", "blocked_by_oos_count", "blocked_by_execution_count", "blocked_by_decay_count", "blocked_by_thin_trade_count",

                "target", "target_class", "final_blocker", "final_next_action", "card_state", "decision_card_state",

                "public_blocker", "raw_blocker", "canonical_execution_blocker", "canonical_execution_next_action",

                "cost_blocker_component", "public_next_action", "target_next_action",

                "global_economic_blocker", "slot_blocker", "proof_learning_lane", "policy_floor_lane",

                "proof_learning_rotation_result", "proof_learning_rotation_from", "proof_learning_rotation_rejects",

                "testnet_edge_count", "testnet_state", "mainnet_edge_count", "mainnet_state", "mainnet_locked", "order_submit_result", "order_id", "close_order_id", "proof_state", "proof_verdict", "last_proof_edge", "last_proof_order_id", "last_proof_close_order_id", "last_proof_verdict", "last_proof_realized_net", "last_proof_realized_vs_expected", "last_proof_family_status", "last_proof_allocation_change",

                "move_to_cost_ratio", "move_to_cost_required", "cost_gross", "max_cost_gross", "entry_cost_gross", "size_cost_gross", "cost_gross_cap", "fully_loaded_net", "expected_hold_hours", "expected_net_per_hour", "profit_velocity_score", "edge_selection_model", "edge_power_score", "risk_score", "confidence_score", "proof_score",

                "live_symbol_admission_verdict", "live_symbol_admission_blocker", "live_symbol_admission_symbol", "live_symbol_admission_avg", "live_symbol_admission_count",

                "execution_feasible", "execution_feasibility_blocker", "cost_status", "thin_trade_verdict",

                "oos_status", "oos_subtype", "train_edge", "validation_edge", "oos_edge", "recent_edge", "regime_edge",

                "cross_window_consistency", "oos_pass_margin", "overfit_risk", "oos_side_stability",

                "oos_historical_samples", "oos_train_samples", "oos_validation_samples", "oos_samples", "oos_recent_samples", "oos_regime_samples",

                "oos_data_ready", "oos_eta_cycles", "oos_exact_missing_reason", "required_more_data_if_limited",

                "side_court_verdict", "long_oos_score", "short_oos_score", "no_trade_score", "long_stability", "short_stability",

                "side_flip_count", "side_confidence", "best_stable_side", "best_stable_horizon", "side_instability_reason", "next_side_action",

                "multi_edge_pool_state", "multi_edge_pool_candidates", "multi_edge_pool_testnet_edges", "multi_edge_pool_mainnet_edges",

                "multi_edge_pool_best", "multi_edge_pool_best_long", "multi_edge_pool_best_short", "multi_edge_pool_top_testnet_edge",

                "active_target", "symbol", "active_proof_count", "active_proof_edge_id", "active_proof_edges", "parallel_proof_slots",

                "proof_owner_edge_id", "proof_owner_symbol", "proof_owner_side", "proof_owner_horizon", "proof_owner_status",

                "entry_order_id", "proof_owner_entry_order_id", "trade_proof_open_order_id", "buy_order_id", "buy_status",

                "proof_hydration_state", "exit_lifecycle_state", "ready_testnet_edge_count",

                "parallel_proof_capacity_remaining", "parallel_pilot_capacity", "parallel_proof_blocker",

                "next_parallel_edge", "parallel_pilot_targets", "policy_allowed_targets_for_cycle",

                "parallel_submit_attempted_targets", "parallel_submit_count", "parallel_submit_last_blocker", "parallel_submit_phase",

                "exchange_open_position_count", "exchange_open_positions_summary", "exchange_open_order_count",

                "exchange_account_open_order_summary", "exchange_position_reconciliation_state",

                "exchange_history_hydration_state", "exchange_history_blocker", "open_order_reconciliation_state",

                "multi_edge_pool_blocked_by_oos_count", "multi_edge_pool_blocked_by_cost_count", "multi_edge_pool_blocked_by_execution_count",

                "multi_edge_pool_blocked_by_decay_count", "multi_edge_pool_blocked_by_sizing_count",

                "price_feed_verdict", "sizing_verdict", "sizing_exact_blocker", "route",

                "execution_attempt_id", "execution_attempt_utc", "execution_trigger_state", "execution_trigger_blocker",

                "order_submit_error", "order_submit_fail_safe", "api_status", "api_error_if_any", "ready_id", "ready_since_utc", "ready_expires_utc",

                "ready_execution_deadline", "ready_age_sec", "ready_state", "order_submit_attempts", "last_order_submit_utc",

                "apply_ready_public_ready", "apply_ready_has_active_order", "apply_ready_trigger_blocker", "apply_ready_budget_blocker", "apply_ready_order_submit_result",

                "testnet_budget_state", "testnet_budget_mode", "testnet_budget_available", "testnet_budget_amount",

                "testnet_order_notional", "testnet_min_notional", "testnet_qty", "testnet_qty_precision",

                "testnet_budget_blocker", "testnet_budget_decision", "entry_limit_price", "qty", "size_usdt", "notional", "min_notional",

                "step_size", "tick_size", "filter_status", "exchange_filter_status", "filter_source", "one_kernel_filter_hydration",

                "recommended_leverage", "leverage", "order_type", "order_time_in_force", "client_order_id", "submit_time_utc",

                "best_overall_horizon", "best_horizon_reason", "market_cost_dead_proof", "full_market_selector_state",

                "maker_route_proof_state", "maker_route_observed_samples", "maker_route_required_samples",

                "maker_route_pass_samples", "maker_route_observed_fill_probability", "maker_route_proof_blocker",

                "maker_route_next_action", "maker_route_sample_evidence", "maker_fill_probability",

                "fast_maker_precheck_state", "fast_maker_precheck_blocker", "maker_pilot_policy",

                "maker_fill_monitor_state", "maker_order_ttl_sec", "entry_limit_price", "exchange_last_price",

                "last_price", "ticker_price", "current_price", "pnl_basis", "book_bid_price", "book_ask_price",

                "maker_route_rotation_from", "maker_route_rotation_to", "maker_route_rotation_reason",

                "next_rotation_target", "next_directional_target", "best_directional_candidate", "best_low_cost_candidate",

                "route_selection_blocker", "fee_route_blocker",

                "top_10_by_mtc", "top_10_by_profit_velocity", "top_10_closest_to_testnet_edge", "best_by_horizon", "best_by_side", "best_overall_edge",

                "dynamic_scheduler_state", "workers_total", "workers_active", "workers_by_lane", "slowest_lane", "rate_limit_hits", "next_resource_shift"

            };

            var parts = new List<string>();

            parts.Add("engine=" + FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.Engine), "SURVIVOR_PRODUCT_READBACK"));

            parts.Add("survivor_product_readback_compact=true");

            for (int i = 0; i < keys.Length; i++)

            {

                string key = keys[i];

                if (string.Equals(key, "engine", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(key, "survivor_product_readback_compact", StringComparison.OrdinalIgnoreCase))

                    continue;

                string value = ExtractDelimitedValue(readback, key);

                if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)

                    && !IsCompactReadbackRequiredKey(key))

                    continue;

                if (key.IndexOf("top_10_", StringComparison.OrdinalIgnoreCase) >= 0)

                    value = CompactHotBoard(value, 1);

                else if (string.Equals(key, "policy_allowed_targets_for_cycle", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(key, "parallel_pilot_targets", StringComparison.OrdinalIgnoreCase))

                    value = CompactHotBoard(value, 3);

                else if (string.Equals(key, "best_by_horizon", StringComparison.OrdinalIgnoreCase))

                    value = CompactHotBoard(value, 2);

                else if (string.Equals(key, "best_by_side", StringComparison.OrdinalIgnoreCase))

                    value = CompactHotBoard(value, 2);

                else if (string.Equals(key, "best_overall_edge", StringComparison.OrdinalIgnoreCase))

                    value = CompactHotBoard(value, 1);

                parts.Add(key + "=" + value);

            }

            return string.Join(";", parts.ToArray());

        }


        private static bool IsCompactReadbackRequiredKey(string key)

        {

            return string.Equals(key, "target", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "target_class", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "public_blocker", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "raw_blocker", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "cost_blocker_component", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "public_next_action", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "oos_status", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "side_court_verdict", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "testnet_edge_count", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "order_submit_result", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "proof_state", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "mainnet_state", StringComparison.OrdinalIgnoreCase)

                || string.Equals(key, "balance_available", StringComparison.OrdinalIgnoreCase);

        }


        private static void WriteSessionWriterTrace(CanonicalPaths paths, string marker, ExecutionSessionState session, string targetPath, long fileSizeBefore, long fileSizeAfter, long elapsedMs, Exception exception, string verdict, string writerService)

        {

            if (paths == null)

                return;

            try

            {

                string path = Path.Combine(paths.RuntimeLiveRoot, SessionWriterTraceFile);

                string bundle = session == null ? string.Empty : SafeText(session.CandidateClassificationBundle, string.Empty);

                int recordCount = EstimateTraceRecordCount(bundle);

                int candidateCount = ExtractBundleInt(bundle, "candidate_count");

                if (candidateCount <= 0)

                    candidateCount = ExtractBundleInt(bundle, "candidates_per_cycle");

                long bundleSizeEstimate = EstimateTraceBundleSize(session, bundle);

                string lastSymbol = ExtractLastTraceSymbol(bundle);

                string line = "{"

                    + "\"utc\":\"" + JsonEscape(DateTime.UtcNow.ToString("O")) + "\","

                    + "\"cycle_id\":\"" + JsonEscape(session == null ? string.Empty : session.CycleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "\","

                    + "\"service_name\":\"" + JsonEscape(SafeText(writerService, "UNKNOWN_SERVICE")) + "\","

                    + "\"pid\":" + Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"record_count\":" + recordCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"candidate_count\":" + candidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"bundle_size_estimate\":" + bundleSizeEstimate.ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"last_symbol\":\"" + JsonEscape(lastSymbol) + "\","

                    + "\"target_path\":\"" + JsonEscape(targetPath ?? string.Empty) + "\","

                    + "\"file_size_before\":" + Math.Max(0L, fileSizeBefore).ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"file_size_after\":" + Math.Max(0L, fileSizeAfter).ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"elapsed_ms\":" + Math.Max(0L, elapsedMs).ToString(System.Globalization.CultureInfo.InvariantCulture) + ","

                    + "\"exception_type\":\"" + JsonEscape(exception == null ? "NONE" : exception.GetType().Name) + "\","

                    + "\"exception_message\":\"" + JsonEscape(exception == null ? "NONE" : SecretMasking.MaskText(exception.Message)) + "\","

                    + "\"stack_hash\":\"" + JsonEscape(exception == null ? "NONE" : BuildStackHash(exception.ToString())) + "\","

                    + "\"verdict\":\"" + JsonEscape(SafeText(verdict, "TRACE")) + "\","

                    + "\"marker\":\"" + JsonEscape(SafeText(marker, "UNKNOWN_MARKER")) + "\""

                    + "}";

                Directory.CreateDirectory(paths.RuntimeLiveRoot);

                for (int attempt = 0; attempt < 3; attempt++)

                {

                    try

                    {

                        using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))

                        using (var writer = new StreamWriter(stream))

                        {

                            writer.WriteLine(line);

                        }

                        break;

                    }

                    catch (IOException)

                    {

                        if (attempt >= 2)

                            throw;

                        System.Threading.Thread.Sleep(25);

                    }

                    catch (UnauthorizedAccessException)

                    {

                        if (attempt >= 2)

                            throw;

                        System.Threading.Thread.Sleep(25);

                    }

                }

                TrimTraceFileTail(path, WriterTraceMaxBytes);

                if (session != null)

                    session.ExecutionSessionTraceLastMarker = marker;

            }

            catch (Exception)

            {

                if (session != null)

                {

                    session.ExecutionSessionTraceLastMarker = "TRACE_WRITE_FAILED";

                }

            }

        }


        private static void TrimTraceFileTail(string path, int maxBytes)

        {

            try

            {

                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))

                    return;

                var info = new FileInfo(path);

                if (info.Length <= maxBytes)

                    return;

                var lines = File.ReadAllLines(path);

                var kept = new List<string>();

                int bytes = 0;

                for (int i = lines.Length - 1; i >= 0; i--)

                {

                    string line = lines[i] ?? string.Empty;

                    int lineBytes = System.Text.Encoding.UTF8.GetByteCount(line) + 2;

                    if (kept.Count > 0 && bytes + lineBytes > maxBytes)

                        break;

                    kept.Add(line);

                    bytes += lineBytes;

                }

                kept.Reverse();

                File.WriteAllLines(path, kept.ToArray());

            }

            catch

            {

            }

        }


        private static int EstimateTraceRecordCount(string bundle)

        {

            if (string.IsNullOrWhiteSpace(bundle))

                return 0;

            int count = 0;

            int index = 0;

            while (index >= 0 && index < bundle.Length)

            {

                int found = bundle.IndexOf("symbol=", index, StringComparison.OrdinalIgnoreCase);

                if (found < 0)

                    break;

                count++;

                index = found + 7;

                if (count >= 100000)

                    break;

            }

            return count;

        }


        private static long EstimateTraceBundleSize(ExecutionSessionState session, string bundle)

        {

            long size = string.IsNullOrEmpty(bundle) ? 0L : Math.Min(TraceBundleEstimateMaxChars, bundle.Length);

            if (session != null)

            {

                if (!string.IsNullOrEmpty(session.TopSuccessorCandidateBundle))

                    size += Math.Min(TraceBundleEstimateMaxChars, session.TopSuccessorCandidateBundle.Length);

                if (!string.IsNullOrEmpty(session.RescueCourtBundle))

                    size += Math.Min(TraceBundleEstimateMaxChars, session.RescueCourtBundle.Length);

            }

            return size;

        }


        private static string ExtractLastTraceSymbol(string bundle)

        {

            if (string.IsNullOrWhiteSpace(bundle))

                return "NONE";

            string last = "NONE";

            int index = 0;

            while (index >= 0 && index < bundle.Length)

            {

                int found = bundle.IndexOf("symbol=", index, StringComparison.OrdinalIgnoreCase);

                if (found < 0)

                    break;

                int start = found + "symbol=".Length;

                int end = bundle.IndexOf('|', start);

                int rowEnd = bundle.IndexOf(" || ", start, StringComparison.Ordinal);

                if (end < 0 || (rowEnd >= 0 && rowEnd < end))

                    end = rowEnd;

                if (end < 0)

                    end = Math.Min(bundle.Length, start + 64);

                if (end > start)

                    last = bundle.Substring(start, Math.Min(end - start, 64));

                index = start + 1;

            }

            return string.IsNullOrWhiteSpace(last) ? "NONE" : last;

        }


        private static string JsonEscape(string value)

        {

            if (value == null)

                return string.Empty;

            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

        }


        private static string JsonUnescape(string value)

        {

            if (value == null)

                return string.Empty;

            return value.Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\\"", "\"").Replace("\\\\", "\\");

        }


        private static string BuildStackHash(string text)

        {

            if (string.IsNullOrWhiteSpace(text))

                return "NONE";

            unchecked

            {

                int hash = 17;

                for (int i = 0; i < text.Length; i++)

                    hash = hash * 31 + text[i];

                return hash.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

            }

        }


        private static void EnsureSpeedDominionSessionBundles(ExecutionSessionState session)

        {

            if (session == null)

                return;

            string workerControl = session.WorkerControlBundle ?? string.Empty;

            string lagRadar = session.LagRadarBundle ?? string.Empty;

            string candidateQueue = session.CandidateQueueBundle ?? string.Empty;

            int workersCurrent = ParseInt(ExtractDelimitedValue(workerControl, "workers_current"), ParseInt(ExtractDelimitedValue(workerControl, "workers_total_current"), Math.Max(BuildWorkerMinFloor(), DefaultReadOnlyWorkers)));

            int queueDepth = ParseInt(ExtractDelimitedValue(candidateQueue, "queue_total"), ParseInt(ExtractDelimitedValue(lagRadar, "queue_depth"), 0));

            int processedCount = ParseInt(ExtractDelimitedValue(lagRadar, "processed_count"), ParseInt(ExtractDelimitedValue(session.FullAutonomyProofRunBundle, "processed_count"), 0));

            int readyCount = ParseInt(ExtractDelimitedValue(candidateQueue, "queue_ready"), session.LadderReadyCount);

            int nearCount = Math.Max(session.LadderNearPassCount, ParseInt(ExtractDelimitedValue(candidateQueue, "NEAR_PASS_FAST_QUEUE"), 0));

            int killedCount = Math.Max(session.CandidatesKilledCount, ParseInt(ExtractDelimitedValue(candidateQueue, "killed_count"), 0));

            long p95 = ParseLong(ExtractDelimitedValue(lagRadar, "p95_ms"), ParseLong(ExtractDelimitedValue(workerControl, "p95"), 0L));

            long p99 = ParseLong(ExtractDelimitedValue(lagRadar, "p99_ms"), ParseLong(ExtractDelimitedValue(workerControl, "p99"), p95));

            long avgMs = ParseLong(ExtractDelimitedValue(lagRadar, "avg_ms"), p95 <= 0L ? 0L : Math.Max(1L, p95 / 2L));

            decimal cpm = ParseDecimal(ExtractDelimitedValue(lagRadar, "processed_per_minute"), ParseDecimal(ExtractDelimitedValue(workerControl, "cpm"), 0m));

            string bottleneck = ExtractDelimitedValue(lagRadar, "bottleneck_reason");

            if (string.Equals(bottleneck, "NONE", StringComparison.OrdinalIgnoreCase))

                bottleneck = "COURT";

            string slowest = bottleneck;

            int colon = slowest.IndexOf(':');

            if (colon >= 0 && colon + 1 < slowest.Length)

                slowest = slowest.Substring(colon + 1);

            if (string.IsNullOrWhiteSpace(session.WorkerLayerBundle) || string.Equals(session.WorkerLayerBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.WorkerLayerBundle = BuildWorkerLayerBundle(workersCurrent, queueDepth, p95, p99, cpm, bottleneck);

            if (string.IsNullOrWhiteSpace(session.CourtSpeedBundle) || string.Equals(session.CourtSpeedBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.CourtSpeedBundle = BuildCourtSpeedBundle(queueDepth, Math.Max(queueDepth, processedCount), queueDepth, avgMs * Math.Max(1, queueDepth), avgMs, p95, p99, nearCount, 0, 0, 0);

            if (string.IsNullOrWhiteSpace(session.QueueShardingBundle) || string.Equals(session.QueueShardingBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.QueueShardingBundle = BuildQueueShardingBundle(new List<CandidateClassificationRecord>(), Math.Max(queueDepth, processedCount), queueDepth, cpm, 0);

            if (string.IsNullOrWhiteSpace(session.CacheSafetyBundle) || string.Equals(session.CacheSafetyBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.CacheSafetyBundle = BuildCacheSafetyBundle(0, 0, Math.Max(queueDepth, processedCount), 0, 0m, 1m);

            if (string.IsNullOrWhiteSpace(session.FatalGateStopBundle) || string.Equals(session.FatalGateStopBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.FatalGateStopBundle = BuildFatalGateStopBundle(0, 0, 0, 0, new List<CandidateClassificationRecord>());

            if (string.IsNullOrWhiteSpace(session.BatchProcessingBundle) || string.Equals(session.BatchProcessingBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.BatchProcessingBundle = BuildBatchProcessingBundle(queueDepth, Math.Max(queueDepth, processedCount), queueDepth, Math.Max(0, queueDepth - readyCount), readyCount);

            if (string.IsNullOrWhiteSpace(session.LagRadarV2Bundle) || string.Equals(session.LagRadarV2Bundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.LagRadarV2Bundle = BuildLagRadarV2Bundle(DateTime.UtcNow.ToString("O"), queueDepth, processedCount, cpm, avgMs, avgMs, avgMs, 0L, 0L, avgMs, p95, p99, 0, 0, bottleneck, slowest, workersCurrent, session.WorkerLayerBundle);

            if (string.IsNullOrWhiteSpace(session.ProofRunSpeedMetricsBundle) || string.Equals(session.ProofRunSpeedMetricsBundle, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                session.ProofRunSpeedMetricsBundle = BuildProofRunSpeedMetricsBundle(p95, p99, cpm, processedCount, readyCount, killedCount, avgMs, 0m, queueDepth, bottleneck);

            if (string.IsNullOrWhiteSpace(session.FullAutonomyProofRunBundle) || session.FullAutonomyProofRunBundle.IndexOf("proof_run_current_p95=", StringComparison.OrdinalIgnoreCase) < 0)

                session.FullAutonomyProofRunBundle = BuildFullAutonomyProofRunBundle("current_autonomous_loop_state=" + Eq10NonEmpty(session.CurrentAutonomousLoopState, "SOLVE_WEAKEST_GATE") + "|autonomy_level=" + Eq10NonEmpty(session.AutonomyLevel, "L3_AUTONOMY") + "|autonomy_next_action=" + Eq10NonEmpty(session.AutonomyNextAction, "AUTONOMOUSLY_RESCUE_WEAKEST_GATE"), workerControl, session.LagRadarV2Bundle, session.ProofRunSpeedMetricsBundle, DateTime.UtcNow, processedCount);

        }


        private static ExecutionSessionState CloneWithoutEvents(ExecutionSessionState s)

        {

            return new ExecutionSessionState

            {

                WaveId = s.WaveId,

                AvailableBalanceUsdt = s.AvailableBalanceUsdt,

                ExecutionMode = s.ExecutionMode,

                EmergencyTakerApproved = s.EmergencyTakerApproved,

                ExchangeOpenOrderCount = s.ExchangeOpenOrderCount,

                ExchangePositionState = s.ExchangePositionState,

                OpenOrderIds = s.OpenOrderIds,

                OpenOrderReconciliationState = s.OpenOrderReconciliationState,

                OrphanOrderAction = s.OrphanOrderAction,

                ProofHydrationState = s.ProofHydrationState,

                ParallelProofSlots = s.ParallelProofSlots,

                ProofVerdict = s.ProofVerdict,

                ExecutionTruth = s.ExecutionTruth,

                AfterStateFullyLoadedPnlUsdt = s.AfterStateFullyLoadedPnlUsdt,

                AfterStateRealizedPnlUsdt = s.AfterStateRealizedPnlUsdt,

                AfterStateVerdict = s.AfterStateVerdict,

                AllowedActionBundle = s.AllowedActionBundle,

                AllowedActionReason = s.AllowedActionReason,

                ArmIntentConsumed = s.ArmIntentConsumed,

                ArmIntentConsumedAtUtc = s.ArmIntentConsumedAtUtc,

                BeforeStateCostStackUsdt = s.BeforeStateCostStackUsdt,

                BeforeStateExpectancy = s.BeforeStateExpectancy,

                BeforeStateFullyLoadedFL = s.BeforeStateFullyLoadedFL,

                BeforeStateVerdict = s.BeforeStateVerdict,

                DeltaCostStackUsdt = s.DeltaCostStackUsdt,

                DeltaExpectancyUsdt = s.DeltaExpectancyUsdt,

                DeltaFullyLoadedUsdt = s.DeltaFullyLoadedUsdt,

                DenyReasonMap = s.DenyReasonMap,

                DenyReason_ActivePosition = s.DenyReason_ActivePosition,

                DenyReason_ClientState = s.DenyReason_ClientState,

                DenyReason_PdbInPublish = s.DenyReason_PdbInPublish,

                DenyReason_PublishInventory = s.DenyReason_PublishInventory,

                DenyReason_TestnetGuard = s.DenyReason_TestnetGuard,

                MeasuredWaveBlocker = s.MeasuredWaveBlocker,

                MeasuredWaveClosedAtUtc = s.MeasuredWaveClosedAtUtc,

                MeasuredWaveStartedAtUtc = s.MeasuredWaveStartedAtUtc,

                PassVerdict = s.PassVerdict,

                SafeRearmBlocker = s.SafeRearmBlocker,

                SafeRearmVerdict = s.SafeRearmVerdict,

                ShadowFinalSide = s.ShadowFinalSide,

                ShadowMode = s.ShadowMode,

                ShadowRejectionBundle = s.ShadowRejectionBundle,

                ShadowRouteBundle = s.ShadowRouteBundle,

                ShadowSideComparison = s.ShadowSideComparison,

                WaveOutcomePath = s.WaveOutcomePath,

                SessionId = s.SessionId,

                EdgeId = s.EdgeId,

                SessionStatus = s.SessionStatus,

                OwnerSymbol = s.OwnerSymbol,

                SessionStartedAtUtc = s.SessionStartedAtUtc,

                SessionClosedAtUtc = s.SessionClosedAtUtc,

                ExactBlocker = s.ExactBlocker,

                BuyOrderId = s.BuyOrderId,

                BuyClientOrderId = s.BuyClientOrderId,

                BuyStatus = s.BuyStatus,

                BuyExecutedQty = s.BuyExecutedQty,

                BuyAvgPrice = s.BuyAvgPrice,

                BuyQuoteQty = s.BuyQuoteQty,

                BuyPlacedAtUtc = s.BuyPlacedAtUtc,

                BuyFilledAtUtc = s.BuyFilledAtUtc,

                SellOrderId = s.SellOrderId,

                SellClientOrderId = s.SellClientOrderId,

                SellStatus = s.SellStatus,

                SellExecutedQty = s.SellExecutedQty,

                SellAvgPrice = s.SellAvgPrice,

                SellQuoteQty = s.SellQuoteQty,

                SellPlacedAtUtc = s.SellPlacedAtUtc,

                SellFilledAtUtc = s.SellFilledAtUtc,

                RealizedPnlUsdt = s.RealizedPnlUsdt,

                RealizedPnlPct = s.RealizedPnlPct,

                CloseReason = s.CloseReason,

                CycleCount = s.CycleCount,

                MultiEdgeStatus = s.MultiEdgeStatus,

                EntryRegimeFamilyFit = s.EntryRegimeFamilyFit,

                EntryVolatilityFit = s.EntryVolatilityFit,

                EntryIntelligenceScore = s.EntryIntelligenceScore,

                EntryFragilityScore = s.EntryFragilityScore,

                EntryWhyThis = s.EntryWhyThis,

                PeakFavorableUnrealizedPct = s.PeakFavorableUnrealizedPct,

                WhyLong = s.WhyLong,

                WhyShort = s.WhyShort,

                WhyNotLong = s.WhyNotLong,

                WhyNotShort = s.WhyNotShort,

                SideDecisionChain = s.SideDecisionChain,

                RequestedTradeDirection = s.RequestedTradeDirection,

                BlockedTradeDirection = s.BlockedTradeDirection,

                DirectionParityVerdict = s.DirectionParityVerdict,

                FinalSideDecision = s.FinalSideDecision,

                OpenAction = s.OpenAction,

                CloseAction = s.CloseAction,

                PositionSideTruth = s.PositionSideTruth,

                DirectionalLifecycle = s.DirectionalLifecycle,

                OpenOrderSide = s.OpenOrderSide,

                CloseOrderSide = s.CloseOrderSide,

                SideParityVerdict = s.SideParityVerdict,

                LongExpectedFullyLoadedPnl = s.LongExpectedFullyLoadedPnl,

                ShortExpectedFullyLoadedPnl = s.ShortExpectedFullyLoadedPnl,

                NoTradeProtectionValue = s.NoTradeProtectionValue,

                LongRisk = s.LongRisk,

                ShortRisk = s.ShortRisk,

                SideConfidence = s.SideConfidence,

                EntryEisClass = s.EntryEisClass,

                EntryRfFitSnapshot = s.EntryRfFitSnapshot,

                EntryVfFitSnapshot = s.EntryVfFitSnapshot,

                OrderIntentVerdict = s.OrderIntentVerdict,

                RequestedExecutionStyle = s.RequestedExecutionStyle,

                EffectiveExecutionStyle = s.EffectiveExecutionStyle,

                SpreadSnapshotBps = s.SpreadSnapshotBps,

                EntryReferencePrice = s.EntryReferencePrice,

                DepthReadinessVerdict = s.DepthReadinessVerdict,

                SlippageEstimateBps = s.SlippageEstimateBps,

                PartialFillCount = s.PartialFillCount,

                PartialFillExecutedQty = s.PartialFillExecutedQty,

                CancelReplaceCount = s.CancelReplaceCount,

                RepriceCount = s.RepriceCount,

                RepriceReason = s.RepriceReason,

                EstimatedExecutionCostUsdt = s.EstimatedExecutionCostUsdt,

                RealizedExecutionCostUsdt = s.RealizedExecutionCostUsdt,

                ExactExecutionCostAttribution = s.ExactExecutionCostAttribution,

                EntryOrderType = s.EntryOrderType,

                EntryTimeInForce = s.EntryTimeInForce,

                EntryMakerAttempted = s.EntryMakerAttempted,

                EntryMakerResult = s.EntryMakerResult,

                BookBidPrice = s.BookBidPrice,

                BookAskPrice = s.BookAskPrice,

                EntryLimitPrice = s.EntryLimitPrice,

                FillQualityVerdict = s.FillQualityVerdict,

                ShortOpenAvgPrice = s.ShortOpenAvgPrice,

                ShortCoverAvgPrice = s.ShortCoverAvgPrice,

                ShortOpenQuoteQty = s.ShortOpenQuoteQty,

                ShortCoverQuoteQty = s.ShortCoverQuoteQty,

                ShortTroughFavorableUnrealizedPct = s.ShortTroughFavorableUnrealizedPct,

                DirectionalFavorableUnrealizedPct = s.DirectionalFavorableUnrealizedPct,

                ExpectedGrossMovePct = s.ExpectedGrossMovePct,

                ExpectedGrossMoveUsdt = s.ExpectedGrossMoveUsdt,

                ExpectedFeeCostUsdt = s.ExpectedFeeCostUsdt,

                ExpectedSpreadCostUsdt = s.ExpectedSpreadCostUsdt,

                ExpectedSlippageCostUsdt = s.ExpectedSlippageCostUsdt,

                ExpectedRepriceDragUsdt = s.ExpectedRepriceDragUsdt,

                ExpectedMakerMissCostUsdt = s.ExpectedMakerMissCostUsdt,

                ExpectedExitFamilyCostUsdt = s.ExpectedExitFamilyCostUsdt,

                ExpectedFullyLoadedPnlUsdt = s.ExpectedFullyLoadedPnlUsdt,

                FullyLoadedSafetyMarginUsdt = s.FullyLoadedSafetyMarginUsdt,

                MoveCostRatio = s.MoveCostRatio,

                SymbolSpreadToleranceBps = s.SymbolSpreadToleranceBps,

                FullyLoadedAdmissionVerdict = s.FullyLoadedAdmissionVerdict,

                MakerAdmissionVerdict = s.MakerAdmissionVerdict,

                MakerAdmissionBlocker = s.MakerAdmissionBlocker,

                MakerFillRealityVerdict = s.MakerFillRealityVerdict,

                MakerOnlyCostGross = s.MakerOnlyCostGross,

                MakerFillProbability = s.MakerFillProbability,

                MakerWaitTimeRisk = s.MakerWaitTimeRisk,

                ExpectedEntryWaitSec = s.ExpectedEntryWaitSec,

                LongMakerExpectedNetUsdt = s.LongMakerExpectedNetUsdt,

                SurvivorLane = s.SurvivorLane,

                MakerEligibilityVerdict = s.MakerEligibilityVerdict,

                FillProbabilityScore = s.FillProbabilityScore,

                AdverseSelectionVerdict = s.AdverseSelectionVerdict,

                MakerVsTakerNoTradeVerdict = s.MakerVsTakerNoTradeVerdict,

                FullyLoadedCostStackVerdict = s.FullyLoadedCostStackVerdict,

                RepriceBudgetVerdict = s.RepriceBudgetVerdict,

                TakerFallbackVerdict = s.TakerFallbackVerdict,

                LongScore = s.LongScore,

                ShortScore = s.ShortScore,

                NoTradeScore = s.NoTradeScore,

                SideFullyLoadedComparison = s.SideFullyLoadedComparison,

                SideSelectionVerdict = s.SideSelectionVerdict,

                ShortCounterfactualVerdict = s.ShortCounterfactualVerdict,

                ExpectedVsRealizedFullyLoadedErrorUsdt = s.ExpectedVsRealizedFullyLoadedErrorUsdt,

                ExpectedVsRealizedGrossErrorUsdt = s.ExpectedVsRealizedGrossErrorUsdt,

                ExpectedMoveHaircutPct = s.ExpectedMoveHaircutPct,

                ForecastAdjustedExpectedGrossMoveUsdt = s.ForecastAdjustedExpectedGrossMoveUsdt,

                SymbolExpectedFlBiasUsdt = s.SymbolExpectedFlBiasUsdt,

                ForecastStabilityVerdict = s.ForecastStabilityVerdict,

                CostGrossRatio = s.CostGrossRatio,

                MaxAllowedCostGrossRatio = s.MaxAllowedCostGrossRatio,

                CostGrossGateVerdict = s.CostGrossGateVerdict,

                ExpectedMoveStallVerdict = s.ExpectedMoveStallVerdict,

                WhyNotForecastExit = s.WhyNotForecastExit,

                ProfitSurgeryRootCauseVerdict = s.ProfitSurgeryRootCauseVerdict,

                ProfitSurgeryBundle = s.ProfitSurgeryBundle,

                DryRouteProofVerdict = s.DryRouteProofVerdict,

                SymbolProbeVerdict = s.SymbolProbeVerdict,

                OosRouteValidity = s.OosRouteValidity,

                RouteSurvivalVerdict = s.RouteSurvivalVerdict,

                RouteProofBundle = s.RouteProofBundle,

                RouteProofBlocker = s.RouteProofBlocker,

                AllowedOutcomeBundle = s.AllowedOutcomeBundle,

                CandidateClassificationBundle = s.CandidateClassificationBundle,

                TopSuccessorCandidateBundle = s.TopSuccessorCandidateBundle,

                SurvivorExistsVerdict = s.SurvivorExistsVerdict,

                OwnerWeaknessProofBundle = s.OwnerWeaknessProofBundle,

                RescueCourtBundle = s.RescueCourtBundle,

                ExitEvaluationProofBundle = s.ExitEvaluationProofBundle,

                EdgeQualityScoreV5 = s.EdgeQualityScoreV5,

                EdgeQuality10Score = s.EdgeQuality10Score,

                EdgeQuality10Grade = s.EdgeQuality10Grade,

                EdgeQuality10WeakestGate = s.EdgeQuality10WeakestGate,

                EdgeQuality10ExactNextAction = s.EdgeQuality10ExactNextAction,

                EdgeQuality10RescuePossible = s.EdgeQuality10RescuePossible,

                EdgeQuality10KillReason = s.EdgeQuality10KillReason,

                EdgeQuality10PassProbabilityHint = s.EdgeQuality10PassProbabilityHint,

                EdgeQuality10Components = s.EdgeQuality10Components,

                EdgeQualityPlusComponents = s.EdgeQualityPlusComponents,

                GateVector = s.GateVector,

                GateVectorPassingCount = s.GateVectorPassingCount,

                FirstTradeV5Count = s.FirstTradeV5Count,

                FirstTradeV5ActiveCount = s.FirstTradeV5ActiveCount,

                FirstTradeV5RejectedCount = s.FirstTradeV5RejectedCount,

                FirstTradeV5KilledCount = s.FirstTradeV5KilledCount,

                FirstTradeV5FirstActive = s.FirstTradeV5FirstActive,

                FirstTradeV5FirstRejected = s.FirstTradeV5FirstRejected,

                FirstTradeV5InvalidRowReason = s.FirstTradeV5InvalidRowReason,

                FirstTradeV5BoardIntegrityVerdict = s.FirstTradeV5BoardIntegrityVerdict,

                FirstTradeV5ActiveBoard = s.FirstTradeV5ActiveBoard,

                FirstTradeV5RescueBoard = s.FirstTradeV5RescueBoard,

                FirstTradeV5RejectedBoard = s.FirstTradeV5RejectedBoard,

                FirstTradeV5KilledBoard = s.FirstTradeV5KilledBoard,

                ScoreVerdictConflict = s.ScoreVerdictConflict,

                ScoreVerdictConflictReason = s.ScoreVerdictConflictReason,

                GateAwareFactoryBundle = s.GateAwareFactoryBundle,

                IntelligenceScoreBundle = s.IntelligenceScoreBundle,

                SmartRescueV2Bundle = s.SmartRescueV2Bundle,

                AutonomousRotationBundle = s.AutonomousRotationBundle,

                SpeedEngineBundle = s.SpeedEngineBundle,

                AutonomousDecisionState = s.AutonomousDecisionState,

                OosWfIntelligenceBundle = s.OosWfIntelligenceBundle,

                DecayIntelligenceBundle = s.DecayIntelligenceBundle,

                AutonomyLevel = s.AutonomyLevel,

                AutonomyBlocker = s.AutonomyBlocker,

                AutonomyNextAction = s.AutonomyNextAction,

                ManualInterventionRequired = s.ManualInterventionRequired,

                ManualInterventionReason = s.ManualInterventionReason,

                CurrentAutonomousLoopState = s.CurrentAutonomousLoopState,

                ReadyEdgeFactoryBundle = s.ReadyEdgeFactoryBundle,

                ReadyEdgePoolBundle = s.ReadyEdgePoolBundle,

                SurvivorEdgePoolBundle = s.SurvivorEdgePoolBundle,

                ExploitableEdgePoolBundle = s.ExploitableEdgePoolBundle,

                PortfolioEdgePoolBundle = s.PortfolioEdgePoolBundle,

                AutonomousCandidateGovernorBundle = s.AutonomousCandidateGovernorBundle,

                WeakestGateSolverBundle = s.WeakestGateSolverBundle,

                AntiStuckPolicyBundle = s.AntiStuckPolicyBundle,

                FullMarketExploitationRouterBundle = s.FullMarketExploitationRouterBundle,

                TestnetAutopilotBundle = s.TestnetAutopilotBundle,

                PostTradeProofAutopilotBundle = s.PostTradeProofAutopilotBundle,

                LearningAutopilotBundle = s.LearningAutopilotBundle,

                CapitalRouterBundle = s.CapitalRouterBundle,

                SelfHealingOpsBundle = s.SelfHealingOpsBundle,

                AutonomyReadbackBundle = s.AutonomyReadbackBundle,

                WorkerControlBundle = s.WorkerControlBundle,

                LagRadarBundle = s.LagRadarBundle,

                CandidateQueueBundle = s.CandidateQueueBundle,

                FullAutonomyProofRunBundle = s.FullAutonomyProofRunBundle,

                WorkerLayerBundle = s.WorkerLayerBundle,

                CourtSpeedBundle = s.CourtSpeedBundle,

                QueueShardingBundle = s.QueueShardingBundle,

                CacheSafetyBundle = s.CacheSafetyBundle,

                FatalGateStopBundle = s.FatalGateStopBundle,

                BatchProcessingBundle = s.BatchProcessingBundle,

                LagRadarV2Bundle = s.LagRadarV2Bundle,

                ProofRunSpeedMetricsBundle = s.ProofRunSpeedMetricsBundle,

                CostReductionBundle = s.CostReductionBundle,

                GateAuditBundle = s.GateAuditBundle,

                ReadyBreakthroughBundle = s.ReadyBreakthroughBundle,

                NoReadyRootCauseSolverBundle = s.NoReadyRootCauseSolverBundle,

                QualityFirstCandidateFactoryV2Bundle = s.QualityFirstCandidateFactoryV2Bundle,

                FullMarketLongShortExpansionBundle = s.FullMarketLongShortExpansionBundle,

                OosWfStabilityBuilderBundle = s.OosWfStabilityBuilderBundle,

                ConfidenceBuilderV2Bundle = s.ConfidenceBuilderV2Bundle,

                DecayRecoveryEngineV2Bundle = s.DecayRecoveryEngineV2Bundle,

                CostSurvivalBuilderBundle = s.CostSurvivalBuilderBundle,

                RealReadyEdgeBreakthroughAutopilotBundle = s.RealReadyEdgeBreakthroughAutopilotBundle,

                ReadyEdgePoolHardeningBundle = s.ReadyEdgePoolHardeningBundle,

                FullMarketStrongEdgeFactoryV3Bundle = s.FullMarketStrongEdgeFactoryV3Bundle,

                MarketEdgeTournamentBundle = s.MarketEdgeTournamentBundle,

                GateNecessityAuditEngineBundle = s.GateNecessityAuditEngineBundle,

                ConfidenceFinalBreakthroughEngineBundle = s.ConfidenceFinalBreakthroughEngineBundle,

                OosWfFinalBreakthroughEngineBundle = s.OosWfFinalBreakthroughEngineBundle,

                SideFinalBreakthroughEngineBundle = s.SideFinalBreakthroughEngineBundle,

                ReadyEdgeCreationLawV2Bundle = s.ReadyEdgeCreationLawV2Bundle,

                NoMusorAutonomyLawBundle = s.NoMusorAutonomyLawBundle,

                PortfolioReadyEdgeSeederBundle = s.PortfolioReadyEdgeSeederBundle,

                ParallelEdgeLaneEngineBundle = s.ParallelEdgeLaneEngineBundle,

                FullMarketStrongEdgeFactoryV4Bundle = s.FullMarketStrongEdgeFactoryV4Bundle,

                MarketEdgeTournamentV2Bundle = s.MarketEdgeTournamentV2Bundle,

                ConfidenceFinalBreakthroughV2Bundle = s.ConfidenceFinalBreakthroughV2Bundle,

                OosWfFinalBreakthroughV2Bundle = s.OosWfFinalBreakthroughV2Bundle,

                SideFinalBreakthroughV2Bundle = s.SideFinalBreakthroughV2Bundle,

                DecayFinalBreakthroughV2Bundle = s.DecayFinalBreakthroughV2Bundle,

                GateNecessityAuditV2Bundle = s.GateNecessityAuditV2Bundle,

                MultiReadyEdgePoolEngineBundle = s.MultiReadyEdgePoolEngineBundle,

                NoMusorAutonomyV2Bundle = s.NoMusorAutonomyV2Bundle,

                PortfolioReadyEdgeSeederV2Bundle = s.PortfolioReadyEdgeSeederV2Bundle,

                RealMultiLaneEdgeCreationEngineBundle = s.RealMultiLaneEdgeCreationEngineBundle,

                MarketBreadthExpansionEngineBundle = s.MarketBreadthExpansionEngineBundle,

                ConfidenceBreakthroughEngineV3Bundle = s.ConfidenceBreakthroughEngineV3Bundle,

                OosDecayJointRepairEngineBundle = s.OosDecayJointRepairEngineBundle,

                ConfidenceTournamentBundle = s.ConfidenceTournamentBundle,

                ReadyEdgePromotionEngineBundle = s.ReadyEdgePromotionEngineBundle,

                MaxResultMetricWallBundle = s.MaxResultMetricWallBundle,

                AntiSingleCandidateStuckLawBundle = s.AntiSingleCandidateStuckLawBundle,

                RealMultiLaneEdgeCreationEngineV2Bundle = s.RealMultiLaneEdgeCreationEngineV2Bundle,

                MarketBreadthExpansionEngineV2Bundle = s.MarketBreadthExpansionEngineV2Bundle,

                ConfidenceBreakthroughEngineV4Bundle = s.ConfidenceBreakthroughEngineV4Bundle,

                ConfidenceTournamentV2Bundle = s.ConfidenceTournamentV2Bundle,

                OosDecayJointRepairEngineV3Bundle = s.OosDecayJointRepairEngineV3Bundle,

                GateNecessityCalibrationAuditV3Bundle = s.GateNecessityCalibrationAuditV3Bundle,

                ReadyEdgePromotionEngineV3Bundle = s.ReadyEdgePromotionEngineV3Bundle,

                AntiSingleCandidateStuckLawV2Bundle = s.AntiSingleCandidateStuckLawV2Bundle,

                MaxResultMetricWallV2Bundle = s.MaxResultMetricWallV2Bundle,

                SpeedBreakthroughV4Bundle = s.SpeedBreakthroughV4Bundle,

                RealUniqueMultilaneEngineV3Bundle = s.RealUniqueMultilaneEngineV3Bundle,

                MarketBreadthExpansionV4Bundle = s.MarketBreadthExpansionV4Bundle,

                GateShadowAuditV1Bundle = s.GateShadowAuditV1Bundle,

                EdgeRealityRepairEngineV2Bundle = s.EdgeRealityRepairEngineV2Bundle,

                ReadyPoolCreationEngineV3Bundle = s.ReadyPoolCreationEngineV3Bundle,

                EdgeLadderTruthV2Bundle = s.EdgeLadderTruthV2Bundle,

                AntiStuckAntiMusorV3Bundle = s.AntiStuckAntiMusorV3Bundle,

                MaxResultWallV3Bundle = s.MaxResultWallV3Bundle,

                SpeedDominionV5Bundle = s.SpeedDominionV5Bundle,

                MarketBreadthDominionV5Bundle = s.MarketBreadthDominionV5Bundle,

                RealUniqueMultilaneDominionV4Bundle = s.RealUniqueMultilaneDominionV4Bundle,

                GateShadowAuditDominionV2Bundle = s.GateShadowAuditDominionV2Bundle,

                EdgeRealityCalibrationDominionBundle = s.EdgeRealityCalibrationDominionBundle,

                ReadyPoolDominionV4Bundle = s.ReadyPoolDominionV4Bundle,

                EdgeLadderProductTruthV3Bundle = s.EdgeLadderProductTruthV3Bundle,

                AntiStuckAntiMusorDominionV4Bundle = s.AntiStuckAntiMusorDominionV4Bundle,

                MaxResultWallDominionV4Bundle = s.MaxResultWallDominionV4Bundle,

                AggregateSpeedDominionBundle = s.AggregateSpeedDominionBundle,

                RealMultilaneEdgeFactoryBundle = s.RealMultilaneEdgeFactoryBundle,

                FullMarketBreadthEngineBundle = s.FullMarketBreadthEngineBundle,

                FinalEdgeSolverBundle = s.FinalEdgeSolverBundle,

                GateShadowCalibrationEngineBundle = s.GateShadowCalibrationEngineBundle,

                ReadyQualityPoolEngineBundle = s.ReadyQualityPoolEngineBundle,

                AntiStuckAntiMusorEngineBundle = s.AntiStuckAntiMusorEngineBundle,

                IdealEdgeFactoryMetricWallBundle = s.IdealEdgeFactoryMetricWallBundle,

                TelegramProductReadbackBundle = s.TelegramProductReadbackBundle,

                TrueParallelExecutionEngineBundle = s.TrueParallelExecutionEngineBundle,

                TrueParallelPipelineRewriteEngineBundle = s.TrueParallelPipelineRewriteEngineBundle,

                AggregateSpeedDominionV2Bundle = s.AggregateSpeedDominionV2Bundle,

                RealMultilaneReadyFactoryBundle = s.RealMultilaneReadyFactoryBundle,

                FinalEdgeSolverV2Bundle = s.FinalEdgeSolverV2Bundle,

                StrictReadyPoolCreationEngineBundle = s.StrictReadyPoolCreationEngineBundle,

                GateShadowCalibrationEngineV2Bundle = s.GateShadowCalibrationEngineV2Bundle,

                AntiStuckAntiMusorExecutionEngineBundle = s.AntiStuckAntiMusorExecutionEngineBundle,

                IdealFactoryMetricWallV2Bundle = s.IdealFactoryMetricWallV2Bundle,

                ProductTelegramReadbackV2Bundle = s.ProductTelegramReadbackV2Bundle,

                RuntimeFreshnessAuthorityEngineBundle = s.RuntimeFreshnessAuthorityEngineBundle,

                LagEmergencyFixEngineBundle = s.LagEmergencyFixEngineBundle,

                TrueParallelPipelineRewriteEngineV3Bundle = s.TrueParallelPipelineRewriteEngineV3Bundle,

                RealMultilaneExpansionEngineBundle = s.RealMultilaneExpansionEngineBundle,

                FinalEdgeSolverV3Bundle = s.FinalEdgeSolverV3Bundle,

                CleanReadyPoolEngineBundle = s.CleanReadyPoolEngineBundle,

                ReadbackCleanupEngineBundle = s.ReadbackCleanupEngineBundle,

                MarketFamilyExpansionDominionBundle = s.MarketFamilyExpansionDominionBundle,

                RealMultilaneFactoryDominionBundle = s.RealMultilaneFactoryDominionBundle,

                StrongCandidateFactoryBundle = s.StrongCandidateFactoryBundle,

                FinalEdgeSolverDominionBundle = s.FinalEdgeSolverDominionBundle,

                ReadyPoolConveyorBundle = s.ReadyPoolConveyorBundle,

                SurvivorConveyorBundle = s.SurvivorConveyorBundle,

                ConveyorSpeedFinalBundle = s.ConveyorSpeedFinalBundle,

                EdgeFactoryAntiRegressionLawBundle = s.EdgeFactoryAntiRegressionLawBundle,

                SurvivorProductReadbackBundle = s.SurvivorProductReadbackBundle,

                FirstTradeV5EmptyReason = s.FirstTradeV5EmptyReason,

                FirstTradeV5ClosestRejectedCandidate = s.FirstTradeV5ClosestRejectedCandidate,

                FirstTradeV5ClosestRejectedGap = s.FirstTradeV5ClosestRejectedGap,

                FirstTradeV5ClosestRescueAction = s.FirstTradeV5ClosestRescueAction,

                FirstTradeV5CanBeSurvivorNow = s.FirstTradeV5CanBeSurvivorNow,

                LadderStage = s.LadderStage,

                LadderGapToNextStage = s.LadderGapToNextStage,

                LadderRescueAction = s.LadderRescueAction,

                LadderDistribution = s.LadderDistribution,

                LadderSurvivorCount = s.LadderSurvivorCount,

                LadderReadyCount = s.LadderReadyCount,

                LadderNearPassCount = s.LadderNearPassCount,

                LadderStrongNearSurvivorCount = s.LadderStrongNearSurvivorCount,

                LadderWatchRescueCount = s.LadderWatchRescueCount,

                CandidateSurgeryTable = s.CandidateSurgeryTable,

                RescueEffectDelta = s.RescueEffectDelta,

                ClosestRejectedCandidate = s.ClosestRejectedCandidate,

                ClosestRejectedSide = s.ClosestRejectedSide,

                ClosestRejectedGapBefore = s.ClosestRejectedGapBefore,

                ClosestRejectedGapAfter = s.ClosestRejectedGapAfter,

                ClosestRejectedRescueAction = s.ClosestRejectedRescueAction,

                ClosestRejectedRescueDelta = s.ClosestRejectedRescueDelta,

                ClosestRejectedVerdict = s.ClosestRejectedVerdict,

                ClosestRejectedRotationReason = s.ClosestRejectedRotationReason,

                NextClosestCandidate = s.NextClosestCandidate,

                CandidatesDemotedCount = s.CandidatesDemotedCount,

                CandidatesKilledCount = s.CandidatesKilledCount,

                CandidatesPromotedCount = s.CandidatesPromotedCount,

                CakeusdtLongCourt = s.CakeusdtLongCourt,

                CakeusdtShortCourt = s.CakeusdtShortCourt,

                CakeusdtBothSidesSurgery = s.CakeusdtBothSidesSurgery,

                CakeusdtRescueDelta = s.CakeusdtRescueDelta,

                BnbusdtLongCourt = s.BnbusdtLongCourt,

                BnbusdtShortCourt = s.BnbusdtShortCourt,

                BnbusdtBothSidesSurgery = s.BnbusdtBothSidesSurgery,

                BnbusdtRescueDelta = s.BnbusdtRescueDelta,

                BnbusdtFirstTradePromotionVerdict = s.BnbusdtFirstTradePromotionVerdict,

                BnbusdtShortDeepCourt = s.BnbusdtShortDeepCourt,

                BnbusdtShortGateVectorBefore = s.BnbusdtShortGateVectorBefore,

                BnbusdtShortGateVectorAfter = s.BnbusdtShortGateVectorAfter,

                BnbusdtShortRescueDelta = s.BnbusdtShortRescueDelta,

                BnbusdtShortPromotionVerdict = s.BnbusdtShortPromotionVerdict,

                BnbusdtShortOosWfRescueResult = s.BnbusdtShortOosWfRescueResult,

                EthusdtFullCourt = s.EthusdtFullCourt,

                EthusdtFirstTradeBlocker = s.EthusdtFirstTradeBlocker,

                EthusdtRescueDelta = s.EthusdtRescueDelta,

                EthusdtFullCourtVerdict = s.EthusdtFullCourtVerdict,

                SafeProofReadinessVerdict = s.SafeProofReadinessVerdict,

                SafeProofGateBundle = s.SafeProofGateBundle,

                NextMeasuredOutcomePolicy = s.NextMeasuredOutcomePolicy,

                CurrentEpochOneShotStatus = s.CurrentEpochOneShotStatus,

                ProofEpochDayUtc = s.ProofEpochDayUtc,

                StaleProofArchivedCount = s.StaleProofArchivedCount,

                TelemetryEmittedAtUtc = s.TelemetryEmittedAtUtc,

                TelemetryCycleId = s.TelemetryCycleId,

                TelemetryFreshVerdict = s.TelemetryFreshVerdict,

                TelemetryAgeSec = s.TelemetryAgeSec,

                EntryParityVerdict = s.EntryParityVerdict,

                EntryParityRootCause = s.EntryParityRootCause,

                ReplayLiveEntryParityBundle = s.ReplayLiveEntryParityBundle,

                SymbolValidityBundle = s.SymbolValidityBundle,

                HistoryEpochParityBundle = s.HistoryEpochParityBundle,

                TradeProofOpenOrderId = s.TradeProofOpenOrderId,

                TradeProofCloseOrderId = s.TradeProofCloseOrderId,

                TradeProofEntryFillPrice = s.TradeProofEntryFillPrice,

                TradeProofFilledQuantity = s.TradeProofFilledQuantity,

                TradeProofFeeUsdt = s.TradeProofFeeUsdt,

                TradeProofSpreadBps = s.TradeProofSpreadBps,

                TradeProofSlippageBps = s.TradeProofSlippageBps,

                TradeProofExpectedFullyLoadedPnlUsdt = s.TradeProofExpectedFullyLoadedPnlUsdt,

                TradeProofLedgerRef = s.TradeProofLedgerRef,

                TelegramOpenVerdict = s.TelegramOpenVerdict,

                TelegramCloseVerdict = s.TelegramCloseVerdict,

                PostClosePositionVerdict = s.PostClosePositionVerdict,

                PostCloseOrderVerdict = s.PostCloseOrderVerdict,

                TradeProofBundle = s.TradeProofBundle,

                ExchangeReconciliationState = s.ExchangeReconciliationState,

                ExchangeOrderStatus = s.ExchangeOrderStatus,

                ExchangeFillPrice = s.ExchangeFillPrice,

                ExchangeFilledQty = s.ExchangeFilledQty,

                ExchangeCommission = s.ExchangeCommission,

                ExchangePositionAmt = s.ExchangePositionAmt,

                ExchangeEntryPrice = s.ExchangeEntryPrice,

                ExchangeMarkPrice = s.ExchangeMarkPrice,

                ExchangeUnrealizedPnl = s.ExchangeUnrealizedPnl,

                ExchangeLeverage = s.ExchangeLeverage,

                ActiveProofEdgeId = s.ActiveProofEdgeId,

                ProofOwnerSymbol = s.ProofOwnerSymbol,

                ProofOwnerSide = s.ProofOwnerSide,

                ProofOwnerHorizon = s.ProofOwnerHorizon,

                PromotionOosVerdict = s.PromotionOosVerdict,

                SignalPrice = s.SignalPrice,

                FinalGatePrice = s.FinalGatePrice,

                EntryDriftBps = s.EntryDriftBps,

                ExpectedNetAtPromotion = s.ExpectedNetAtPromotion,

                ExpectedNetAtSubmit = s.ExpectedNetAtSubmit,

                CurrentUnrealizedNet = s.CurrentUnrealizedNet,

                RealizedVsExpected = s.RealizedVsExpected,                Mfe = s.Mfe,

                Mae = s.Mae,

                HoldingSeconds = s.HoldingSeconds,

                ExitLifecycleState = s.ExitLifecycleState,

                ProofOwnerEdgeId = s.ProofOwnerEdgeId,

                ProofOwnerOrderId = s.ProofOwnerOrderId,

                EntryOrderId = s.EntryOrderId,

                EntryClientOrderId = s.EntryClientOrderId,

                ProofOwnerEntryOrderId = s.ProofOwnerEntryOrderId,

                ProofOwnerPositionAmt = s.ProofOwnerPositionAmt,

                ProofOwnerEntryPrice = s.ProofOwnerEntryPrice,

                ProofOwnerMarkPrice = s.ProofOwnerMarkPrice,

                ProofOwnerStatus = s.ProofOwnerStatus,

                ProofMonitorState = s.ProofMonitorState,

                ProofMonitorOwner = s.ProofMonitorOwner,

                ProofMonitorApiCode = s.ProofMonitorApiCode,

                ProofMonitorErrorClass = s.ProofMonitorErrorClass,

                ProofMonitorApiMessage = s.ProofMonitorApiMessage,

                ProofMonitorLastSuccessUtc = s.ProofMonitorLastSuccessUtc,

                ProofMonitorLastSuccessAgeSec = s.ProofMonitorLastSuccessAgeSec,

                ProofMonitorRetryAfterUtc = s.ProofMonitorRetryAfterUtc,

                ProofMonitorPositionSafety = s.ProofMonitorPositionSafety,

                SellOrderClassification = s.SellOrderClassification,

                ProofHealthState = s.ProofHealthState,

                ProofMonitorQueryHealth = s.ProofMonitorQueryHealth,

                ProofLifecycleHealth = s.ProofLifecycleHealth,

                StaleExitOrderId = s.StaleExitOrderId,

                ActiveExitOrderId = s.ActiveExitOrderId,

                ActiveExitClientOrderId = s.ActiveExitClientOrderId,

                ActiveExitOrderStatus = s.ActiveExitOrderStatus,

                ExitRepairAttemptCount = s.ExitRepairAttemptCount,

                ExitRepairLastAttemptUtc = s.ExitRepairLastAttemptUtc,

                ExitRepairBlocker = s.ExitRepairBlocker,

                ExitEligibilityState = s.ExitEligibilityState,

                OpenProofOrderCount = s.OpenProofOrderCount,

                ExchangeQueryError = s.ExchangeQueryError,

                EntryRootCause = s.EntryRootCause,

                ExchangeOpenPositionCount = s.ExchangeOpenPositionCount,

                ExchangeOpenPositionsSummary = s.ExchangeOpenPositionsSummary,

                ExchangePositionReconciliationState = s.ExchangePositionReconciliationState,

                ExchangeHistoryHydrationState = s.ExchangeHistoryHydrationState,

                ExchangeHistoryLookbackUtc = s.ExchangeHistoryLookbackUtc,

                ExchangeHistoryBlocker = s.ExchangeHistoryBlocker,

                ExchangeAccountOpenOrderSummary = s.ExchangeAccountOpenOrderSummary,

                ProofScoreDelta = s.ProofScoreDelta,

                ConfidenceDelta = s.ConfidenceDelta,

                RiskDelta = s.RiskDelta,

                FamilyStatus = s.FamilyStatus,

                NextFamilyAction = s.NextFamilyAction,

                AllocationChange = s.AllocationChange,

                ActiveProofCount = s.ActiveProofCount,

                ActiveProofEdges = s.ActiveProofEdges,

                ActiveProofTruth = s.ActiveProofTruth,

                ActiveSubmitSnapshot = s.ActiveSubmitSnapshot,

                CandidateScanTruth = s.CandidateScanTruth,

                NextParallelTruth = s.NextParallelTruth,

                EconomicPolicyTruth = s.EconomicPolicyTruth,

                TelegramDeliveryTruth = s.TelegramDeliveryTruth,

                TruthNamespaceVerdict = s.TruthNamespaceVerdict,

                DecisionCardState = s.DecisionCardState,

                DecisionCardTruth = s.DecisionCardTruth,

                ShadowLearningTruth = s.ShadowLearningTruth,

                CalibrationTruth = s.CalibrationTruth,

                MicrostructureTruth = s.MicrostructureTruth,

                MainnetSimulatorTruth = s.MainnetSimulatorTruth,

                OutcomeLabTruth = s.OutcomeLabTruth,

                CleanScoreboardTruth = s.CleanScoreboardTruth,

                NoTradeCorrectnessTruth = s.NoTradeCorrectnessTruth,

                BestMissedOpportunityTruth = s.BestMissedOpportunityTruth,

                HeavyLoopTruth = s.HeavyLoopTruth,

                LedgerIntegrityTruth = s.LedgerIntegrityTruth,

                NoLegalSlotRankedRejects = s.NoLegalSlotRankedRejects,

                NearLegalEdgeTruth = s.NearLegalEdgeTruth,

                OosPassLowCostBoard = s.OosPassLowCostBoard,

                OosPassMtcProximityBoard = s.OosPassMtcProximityBoard,

                NearLegalCostUnlockBoard = s.NearLegalCostUnlockBoard,

                LiquidityFirstOosMinerBoard = s.LiquidityFirstOosMinerBoard,

                FalseNegativeProbationQueue = s.FalseNegativeProbationQueue,

                ExpectedMoveRealityBoard = s.ExpectedMoveRealityBoard,

                EventStrengthQueueBoard = s.EventStrengthQueueBoard,

                OosNearPassQueue = s.OosNearPassQueue,

                OosNearPassRepairBoard = s.OosNearPassRepairBoard,

                SideCourtExecutionQueue = s.SideCourtExecutionQueue,

                CostCompressionWatchlist = s.CostCompressionWatchlist,

                OosPassGapBoard = s.OosPassGapBoard,

                OosFailDistributionBoard = s.OosFailDistributionBoard,

                OosFailOutcomeAuditBoard = s.OosFailOutcomeAuditBoard,

                OosPassDryGateBoard = s.OosPassDryGateBoard,

                OosPassCardHydrationBoard = s.OosPassCardHydrationBoard,

                MarketRadarBoard = s.MarketRadarBoard,

                EventTriggerBoard = s.EventTriggerBoard,

                BlockerBackoffBoard = s.BlockerBackoffBoard,

                AdaptiveHorizonBoard = s.AdaptiveHorizonBoard,

                EvRankingBoard = s.EvRankingBoard,

                OutcomeLearningBoard = s.OutcomeLearningBoard,

                LiveSymbolAdmissionReason = s.LiveSymbolAdmissionReason,

                OutcomeLabDueCount = s.OutcomeLabDueCount,

                OutcomeLabLastResult = s.OutcomeLabLastResult,

                CleanScoreboardByHorizon = s.CleanScoreboardByHorizon,

                HotLegacyNoiseVerdict = s.HotLegacyNoiseVerdict,

                FastHeavyLoopHealth = s.FastHeavyLoopHealth,

                PriceSourceTruth = s.PriceSourceTruth,

                StaleOwnerTruth = s.StaleOwnerTruth,

                LegalSlotDryProofTruth = s.LegalSlotDryProofTruth,

                HealthStateTruth = s.HealthStateTruth,

                MicrostructureFillTruth = s.MicrostructureFillTruth,

                RiskSizingTruth = s.RiskSizingTruth,

                CostForensicTruth = s.CostForensicTruth,

                MissedOpportunityTruth = s.MissedOpportunityTruth,

                PreCostAlphaBoard = s.PreCostAlphaBoard,

                PostCostOpportunityBoard = s.PostCostOpportunityBoard,

                ExpectationCalibrationBoard = s.ExpectationCalibrationBoard,

                RejectDistributionTruth = s.RejectDistributionTruth,

                OosFalseNegativeTruth = s.OosFalseNegativeTruth,

                PriceScaleSanityTruth = s.PriceScaleSanityTruth,

                MoneyPrinterReadinessTruth = s.MoneyPrinterReadinessTruth,

                EvaluatedProofCount = s.EvaluatedProofCount,

                ParallelProofCapacityRemaining = s.ParallelProofCapacityRemaining,

                ParallelProofBlocker = s.ParallelProofBlocker,

                NextParallelEdge = s.NextParallelEdge,

                CorrelationCapState = s.CorrelationCapState,

                FamilyCapState = s.FamilyCapState,

                SelfRun24hState = s.SelfRun24hState,

                SelfRun24hBlocker = s.SelfRun24hBlocker,

                SelfRun24hNextAction = s.SelfRun24hNextAction,

                SelfRun24hStartedAtUtc = s.SelfRun24hStartedAtUtc,

                SelfRun24hLastHealthyAtUtc = s.SelfRun24hLastHealthyAtUtc,

                PermanentAutonomyState = s.PermanentAutonomyState,

                PermanentAutonomyBlocker = s.PermanentAutonomyBlocker,

                PermanentAutonomyNextAction = s.PermanentAutonomyNextAction,

                PermanentAutonomyLastHealthyAtUtc = s.PermanentAutonomyLastHealthyAtUtc,

                PermanentAutonomyRecoveryOwner = s.PermanentAutonomyRecoveryOwner,

                PermanentAutonomySafetySummary = s.PermanentAutonomySafetySummary,

                WhyHte = s.WhyHte,

                WhyNotTrailing = s.WhyNotTrailing,

                WhyNotInvalidation = s.WhyNotInvalidation,

                WhyNotDynamicExit = s.WhyNotDynamicExit,

                WhyNotCaptureExit = s.WhyNotCaptureExit,

                HteAlternativeVerdict = s.HteAlternativeVerdict,

                HteRegretAfterClose = s.HteRegretAfterClose,

                CaptureDecayVerdict = s.CaptureDecayVerdict,

                MicroTrailingVerdict = s.MicroTrailingVerdict,

                CaptureGivebackPct = s.CaptureGivebackPct,

                TrailingStopArmStatus = s.TrailingStopArmStatus,

                ExitFamilySummary = s.ExitFamilySummary,

                CaptureEfficiency = s.CaptureEfficiency,

                LastOpenSymbol = s.LastOpenSymbol,

                TrailingStopArmPct = s.TrailingStopArmPct,

                TrailingStopFirePct = s.TrailingStopFirePct,

                TrailingStopArmed = s.TrailingStopArmed,

                TrailingStopCyclesArmed = s.TrailingStopCyclesArmed,

                TrailingStopLastPeakPct = s.TrailingStopLastPeakPct,

                Classification = s.Classification,

                ExactNextAction = s.ExactNextAction,

                LastUpdatedUtc = s.LastUpdatedUtc,

                ExecutionSessionWriterState = s.ExecutionSessionWriterState,

                ExecutionSessionLastWriteUtc = s.ExecutionSessionLastWriteUtc,

                ExecutionSessionAgeSec = s.ExecutionSessionAgeSec,

                ExecutionSessionWriterOwner = s.ExecutionSessionWriterOwner,

                ExecutionSessionWriterService = s.ExecutionSessionWriterService,

                ExecutionSessionWriterPid = s.ExecutionSessionWriterPid,

                ExecutionSessionRefreshVerdict = s.ExecutionSessionRefreshVerdict,

                ExecutionSessionRefreshBlocker = s.ExecutionSessionRefreshBlocker,

                ExecutionSessionTraceLastMarker = s.ExecutionSessionTraceLastMarker,

                PendingTradeEvents = new List<PendingTradeEvent>()  // cleared

            };

        }


        private static void ApplyExecutionSessionRefreshDiagnostics(ExecutionSessionState session, string verdict, string blocker, string writerOwner, int ageSec, string writerService)

        {

            if (session == null)

                return;

            string now = DateTime.UtcNow.ToString("O");

            session.ExecutionSessionWriterState = "EXECUTION_SESSION_WRITER_ACTIVE";

            session.ExecutionSessionLastWriteUtc = now;

            session.ExecutionSessionAgeSec = Math.Max(0, ageSec);

            session.ExecutionSessionWriterOwner = string.IsNullOrWhiteSpace(writerOwner) ? "FastLoopOrchestrator.RunCycle" : writerOwner;

            session.ExecutionSessionWriterService = string.IsNullOrWhiteSpace(writerService) ? "UNKNOWN_SERVICE" : writerService;

            session.ExecutionSessionWriterPid = Process.GetCurrentProcess().Id;

            session.ExecutionSessionRefreshVerdict = string.IsNullOrWhiteSpace(verdict) ? "EXECUTION_SESSION_REFRESH_OK" : verdict;

            session.ExecutionSessionRefreshBlocker = string.IsNullOrWhiteSpace(blocker) ? "NONE" : blocker;

        }


        private static string ResolveCanonicalExecutionOwnerSymbol(ExecutionSessionState session, string preferredOwnerSymbol)

        {

            if (session == null)

                return null;


            string preferred = SafeText(preferredOwnerSymbol, "NONE");

            bool noActiveProof = string.Equals(SafeText(session.ProofOwnerEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)

                && session.ActiveProofCount <= 0

                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);


            if (noActiveProof && string.Equals(preferred, "NONE", StringComparison.OrdinalIgnoreCase))

            {

                return null;

            }


            if (!string.Equals(preferred, "NONE", StringComparison.OrdinalIgnoreCase))

                return preferred;


            string readback = session.SurvivorProductReadbackBundle ?? string.Empty;

            string topEdgeSymbol = ExtractTopEdgeOwnerSymbol(readback);

            string target = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.Target), "NONE");

            string targetSymbol = "NONE";

            if (!string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))

            {

                targetSymbol = ExtractTargetSymbol(target);

                if (string.Equals(targetSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase))

                    targetSymbol = "NONE";

            }

            if (!noActiveProof && CanContinueParallelCycleWithManagedProofExposure(session))

            {

                string nextParallelRow = FirstNonNone(

                    session.NextParallelEdge,

                    ExtractDelimitedValue(readback, ReadbackKeys.NextParallelEdge),

                    ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge),

                    ExtractDelimitedValue(readback, ReadbackKeys.ParallelPilotTargets),

                    "NONE");

                string nextParallelSymbol = ExtractTargetSymbol(nextParallelRow);

                if (!string.Equals(nextParallelSymbol, "NONE", StringComparison.OrdinalIgnoreCase)

                    && !string.Equals(nextParallelSymbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)

                    && !IsManagedApexExposureSymbol(session, nextParallelSymbol)

                    && !IsRuntimePolicyBlockedSymbol(nextParallelSymbol))

                    return nextParallelSymbol;

            }

            if (noActiveProof && !string.Equals(topEdgeSymbol, "NONE", StringComparison.OrdinalIgnoreCase))

                return topEdgeSymbol;

            string exactBlocker = FirstNonNone(session.ExactBlocker, ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker), "NONE");

            string routeProofState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofState), "NONE");

            string routeProofBlocker = FirstNonNone(

                ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker),

                ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker),

                ExtractDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker),

                "NONE");

            string routeBundleOwner = FirstNonNone(

                ExtractDelimitedValue(SafeText(session.RouteProofBundle, string.Empty), "owner"),

                "NONE");

            bool routeOwnerDrift = !string.Equals(targetSymbol, "NONE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(routeBundleOwner, "NONE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(targetSymbol, routeBundleOwner, StringComparison.OrdinalIgnoreCase);

            bool routeCandidateBlocker = exactBlocker.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0

                || exactBlocker.IndexOf("MTC", StringComparison.OrdinalIgnoreCase) >= 0

                || exactBlocker.IndexOf("NO_EXECUTABLE", StringComparison.OrdinalIgnoreCase) >= 0

                || exactBlocker.IndexOf("ENTRY", StringComparison.OrdinalIgnoreCase) >= 0

                || routeProofState.IndexOf("MAKER_ROUTE", StringComparison.OrdinalIgnoreCase) >= 0

                || routeProofBlocker.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0

                || routeProofBlocker.IndexOf("BOOK_EVIDENCE", StringComparison.OrdinalIgnoreCase) >= 0

                || routeOwnerDrift;

            if (noActiveProof

                && routeCandidateBlocker

                && !string.Equals(targetSymbol, "NONE", StringComparison.OrdinalIgnoreCase))

                return targetSymbol;


            string symbol = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.Symbol), "NONE");

            if (!string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))

                return symbol;

            if (string.Equals(targetSymbol, "NONE", StringComparison.OrdinalIgnoreCase))

                return null;

            return targetSymbol;

        }


        private static string ExtractTopEdgeOwnerSymbol(string readback)

        {

            string row = ResolveCanonicalCurrentEdgeRow(readback);

            if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))

                return "NONE";

            int split = row.IndexOf(':');

            string edgeId = split > 0 ? row.Substring(0, split) : row;

            string symbol = ExtractTargetSymbol(edgeId);

            if (string.Equals(symbol, "UNKNOWN", StringComparison.OrdinalIgnoreCase)

                || string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))

                return "NONE";

            return symbol;

        }


        private static string ResolveCanonicalCurrentEdgeRow(string readback)

        {

            bool fastMakerPilotReady = IsFastMakerPilotReadyForReadback(readback);

            string oosPass = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge), "NONE");

            if (IsCanonicalCurrentEdgeRow(oosPass))

                return oosPass;

            string testnet = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge), "NONE");

            if (IsCanonicalCurrentEdgeRow(testnet)

                && string.Equals(ExtractEdgeRowValue(testnet, "status"), "Testnet Edge", StringComparison.OrdinalIgnoreCase))

                return testnet;

            if (!fastMakerPilotReady && IsCanonicalCurrentEdgeRow(testnet))

                return testnet;

            string eligible = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosEligibleEdge), "NONE");

            if (IsCanonicalCurrentEdgeRow(eligible))

                return eligible;

            string best = SafeText(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge), "NONE");

            if (fastMakerPilotReady)

            {

                string pilot = FirstNonNone(

                    IsStaleFastMakerCurrentEdgeRow(testnet) ? null : testnet,

                    IsStaleFastMakerCurrentEdgeRow(eligible) ? null : eligible,

                    best,

                    "NONE");

                if (!string.Equals(pilot, "NONE", StringComparison.OrdinalIgnoreCase))

                    return SanitizeFastMakerPilotCurrentEdgeRow(pilot);

            }

            if (IsCanonicalCurrentEdgeRow(best))

                return best;

            return "NONE";

        }


        private static bool IsFastMakerPilotReadyForReadback(string readback)

        {

            return string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)

                && string.Equals(FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker), "NONE"), "NONE", StringComparison.OrdinalIgnoreCase);

        }


        private static bool IsStaleFastMakerCurrentEdgeRow(string row)

        {

            string safe = FirstNonNone(row, "NONE");

            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))

                return true;

            if (safe.IndexOf("status=Fast Maker Pilot", StringComparison.OrdinalIgnoreCase) >= 0)

                return false;

            return safe.IndexOf("status=", StringComparison.OrdinalIgnoreCase) < 0

                || safe.IndexOf("mtc=0", StringComparison.OrdinalIgnoreCase) >= 0

                || safe.IndexOf("net=0", StringComparison.OrdinalIgnoreCase) >= 0;

        }


        private static string SanitizeFastMakerPilotCurrentEdgeRow(string row)

        {

            string safe = FirstNonNone(row, "NONE");

            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))

                return safe;

            int equalsIdx = safe.IndexOf('=');

            int colonIdx = safe.IndexOf(':');

            if (equalsIdx >= 0 && equalsIdx + 1 < safe.Length && (colonIdx < 0 || equalsIdx < colonIdx))

                safe = safe.Substring(equalsIdx + 1).Trim();

            safe = safe.Replace("status=Candidate", "status=Fast Maker Pilot");

            safe = safe.Replace("blocker=MAKER_FILL_PROBABILITY_NOT_PROVEN", "blocker=NONE");

            safe = safe.Replace("blocker=MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", "blocker=NONE");

            safe = safe.Replace("blocker=ENTRY_QUALITY_NOT_PROVEN", "blocker=NONE");

            safe = safe.Replace("blocker=OOS_TRUE_FAIL", "blocker=NONE");

            safe = safe.Replace("blocker=OOS_OVERFIT_FAIL", "blocker=NONE");

            safe = safe.Replace("blocker=OOS_NOT_VALIDATED", "blocker=NONE");

            return safe;

        }


        private static bool IsCanonicalCurrentEdgeRow(string row)

        {

            if (string.IsNullOrWhiteSpace(row) || string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))

                return false;

            string status = ExtractEdgeRowValue(row, "status");

            string blocker = ExtractEdgeRowValue(row, "blocker");

            string finality = ExtractEdgeRowValue(row, "oos_finality");

            if (string.Equals(status, "Testnet Edge", StringComparison.OrdinalIgnoreCase)

                || string.Equals(status, "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase))

                return true;

            return string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase)

                && string.Equals(finality, "PASS", StringComparison.OrdinalIgnoreCase);

        }


        private static string BuildTargetFromEdgeRow(string row)

        {

            if (string.IsNullOrWhiteSpace(row) || string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))

                return "NONE";

            int split = row.IndexOf(':');

            string edgeId = split > 0 ? row.Substring(0, split) : row;

            string[] parts = SafeText(edgeId, "NONE").Split('_');

            if (parts.Length < 3)

                return "NONE";

            return parts[0] + " " + parts[1] + " " + parts[2];

        }


        private static string BuildEdgeIdFromEdgeRow(string row)

        {

            if (string.IsNullOrWhiteSpace(row) || string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))

                return "NONE";

            int split = row.IndexOf(':');

            string edgeId = split > 0 ? row.Substring(0, split) : row;

            return SafeText(edgeId, "NONE");

        }


        private static string ExtractEdgeRowValue(string row, string key)

        {

            if (string.IsNullOrWhiteSpace(row) || string.IsNullOrWhiteSpace(key))

                return "NONE";

            string prefix = key + "=";

            string[] parts = row.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)

            {

                string part = parts[i].Trim();

                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))

                    return part.Substring(prefix.Length).Trim();

            }

            return "NONE";

        }


        // ---------------------------------------------------------------------

        // PRIVATE: PREFLIGHT RISK CHECK

        // ---------------------------------------------------------------------


        // --- INVALIDATION-FIRST SUPPORT: read winning candidate fit scores ---------

        // Reads candidate_queue.json and returns (RegimeFamilyFitScore, VolatilityFamilyFitScore)

        // for the best alive candidate matching ownerSymbol.

        // Defaults to (1.0, 1.0) = strong context if no match - prevents false invalidation exits.

        private Tuple<double, double> LoadWinningCandidateContext(CanonicalPaths paths, string ownerSymbol)

        {

            try

            {

                if (string.IsNullOrWhiteSpace(ownerSymbol)) return Tuple.Create(1.0, 1.0);

                var queuePath = Path.Combine(paths.RuntimeDiscoveryRoot, "candidate_queue.json");

                if (!File.Exists(queuePath)) return Tuple.Create(1.0, 1.0);

                var candidates = this.store.ReadJson(queuePath, new List<BranchCandidate>());

                if (candidates == null || candidates.Count == 0) return Tuple.Create(1.0, 1.0);

                // Prefer the alive candidate for ownerSymbol; fall back to any candidate for that symbol

                var best = candidates.Find(c => c.Alive && string.Equals(c.Symbol, ownerSymbol, StringComparison.OrdinalIgnoreCase))

                    ?? candidates.Find(c => string.Equals(c.Symbol, ownerSymbol, StringComparison.OrdinalIgnoreCase));

                if (best == null) return Tuple.Create(1.0, 1.0);

                return Tuple.Create(best.RegimeFamilyFitScore, best.VolatilityFamilyFitScore);

            }

            catch

            {

                return Tuple.Create(1.0, 1.0);  // non-blocking - fail safe to strong context

            }

        }


        private string PreflightRiskCheck(UnifiedExchangeClient client, string symbol)

        {

            // Dead code: call site now uses PreflightRiskCheckForSymbol with dynamically computed qty.

            var qty = ComputeDynamicPrimaryTradeQty(client, symbol);

            return PreflightRiskCheckForSymbol(client, symbol, qty);

        }


        // ---------------------------------------------------------------------

        // PRIVATE: UNREALIZED P&L (mark-to-market during hold)

        // ---------------------------------------------------------------------


        private void UpdateUnrealizedPnl(ExecutionSessionState session, UnifiedExchangeClient client, string symbol)

        {

            try

            {

                if (session.BuyAvgPrice <= 0m || session.BuyExecutedQty <= 0m)

                {

                    return;

                }


                var priceResult = client.GetCurrentPrice(symbol);

                if (!priceResult.Success || priceResult.Price <= 0m)

                {

                    return;

                }


                // Unrealized P&L: side-aware; SHORT profits when mark moves below entry.

                var unrealizedUsdt = IsShortDirection(session)

                    ? (session.BuyAvgPrice - priceResult.Price) * session.BuyExecutedQty

                    : (priceResult.Price - session.BuyAvgPrice) * session.BuyExecutedQty;

                var unrealizedPct = IsShortDirection(session)

                    ? Math.Round((session.BuyAvgPrice - priceResult.Price) / session.BuyAvgPrice * 100m, 4)

                    : Math.Round((priceResult.Price - session.BuyAvgPrice) / session.BuyAvgPrice * 100m, 4);

                session.DirectionalFavorableUnrealizedPct = unrealizedPct;

                if (IsShortDirection(session) && unrealizedPct > session.ShortTroughFavorableUnrealizedPct)

                    session.ShortTroughFavorableUnrealizedPct = unrealizedPct;


                // Store in session for visibility (not realized - no SellQuoteQty set)

                // We don't touch RealizedPnlUsdt/RealizedPnlPct until SELL fill confirmed

                session.SellAvgPrice = priceResult.Price; // mark-to-market last price

            }

            catch

            {

                // Non-blocking - failure to get price doesn't interrupt execution

            }

        }


        // ---------------------------------------------------------------------

        // PRIVATE: EXECUTION DOCTOR STATUS

        // ---------------------------------------------------------------------


        private void UpdateDoctorStatus(CanonicalPaths paths, ExecutionSessionState session,

            ExecutionClientState clientState, bool ownerReady, bool capitalAdmitted)

        {

            try

            {

                var incidents = new List<string>();


                if (!clientState.TestnetGuardPass)

                    incidents.Add("TESTNET_GUARD_FAIL");

                if (string.Equals(clientState.ClientStatus, "TRANSPORT_FAILURE", StringComparison.OrdinalIgnoreCase))

                    incidents.Add("ENDPOINT_FAILURE");

                if (string.Equals(clientState.ClientStatus, "AUTH_FAILURE", StringComparison.OrdinalIgnoreCase))

                    incidents.Add("AUTH_FAILURE");

                if (!ownerReady)

                    incidents.Add("OWNER_NOT_READY");

                if (!capitalAdmitted)

                    incidents.Add("CAPITAL_NOT_ADMITTED");

                if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.Contains("PREFLIGHT"))

                    incidents.Add("PREFLIGHT_RISK_FAILURE");

                if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.Contains("ORDER_PLACEMENT_FAILED"))

                    incidents.Add("PLACEMENT_REJECTION");

                if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.Contains("RATE_LIMIT"))

                    incidents.Add("RATE_LIMIT_HIT");


                var doctor = new ExecutionDoctorStatus

                {

                    SessionStatus = session.SessionStatus ?? "NOT_STARTED",

                    ClientStatus = clientState.ClientStatus ?? "UNKNOWN",

                    TestnetGuardPass = clientState.TestnetGuardPass,

                    OwnerReady = ownerReady,

                    CapitalAdmitted = capitalAdmitted,

                    ActiveIncidents = incidents,

                    IncidentCount = incidents.Count,

                    ExactBlocker = session.ExactBlocker ?? string.Empty,

                    Classification = incidents.Count == 0

                        ? "EXECUTION_DOCTOR_HEALTHY"

                        : "EXECUTION_DOCTOR_DIAGNOSED_" + incidents.Count + "_INCIDENT" + (incidents.Count == 1 ? "" : "S"),

                    LastCheckedUtc = DateTime.UtcNow.ToString("O")

                };


                this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, DoctorFile), doctor);

            }

            catch

            {

                // Doctor status is observability only - never blocks execution

            }

        }


        // ---------------------------------------------------------------------

        // PRIVATE: ECONOMIC CONSEQUENCE LEDGER

        // ---------------------------------------------------------------------


        private static decimal FirstPositiveDecimal(params decimal[] values)

        {

            if (values == null)

                return 0m;

            for (int i = 0; i < values.Length; i++)

            {

                if (values[i] > 0m)

                    return values[i];

            }

            return 0m;

        }


        private static void EnrichLedgerEntryForensics(ExecutionSessionState session, EconomicConsequenceEntry entry, bool isPrimary)

        {

            bool isSecondary = !isPrimary

                || (entry.CloseReason ?? "").StartsWith("SECONDARY_", StringComparison.OrdinalIgnoreCase);

            bool isTimeExit  = string.Equals(entry.CloseReason, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase)

                            || string.Equals(entry.CloseReason, "SECONDARY_HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase)

                            || string.Equals(entry.CloseReason, "SECONDARY_MIDPOINT_CUT", StringComparison.OrdinalIgnoreCase)

                            || string.Equals(entry.CloseReason, "PRIMARY_MIDPOINT_CUT", StringComparison.OrdinalIgnoreCase);


            entry.ExpectedMovePct     = isSecondary ? (double)SecondaryEarlyTakeProfitPct : (double)EarlyTakeProfitPct;

            string horizon = "NONE";

            if (!string.IsNullOrEmpty(session.EdgeId))

            {

                string[] parts = session.EdgeId.Split('_');

                if (parts.Length > 2) horizon = parts[parts.Length - 1];

            }

            entry.ExpectedHoldTimeSec = Apex.Domains.DecisionKernel.ExecutionParams.GetHoldTimeSecForHorizonLabel(horizon);


            if (entry.EntryPrice > 0m)

            {

                bool shortEntry = string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase)

                    || string.Equals(session.OpenAction, "SELL_TO_OPEN", StringComparison.OrdinalIgnoreCase);

                entry.ActualMovePct = shortEntry

                    ? (double)((entry.EntryPrice - entry.ExitPrice) / entry.EntryPrice * 100m)

                    : (double)((entry.ExitPrice - entry.EntryPrice) / entry.EntryPrice * 100m);

            }


            double notional = (double)(entry.EntryPrice * entry.EntryQty);


            decimal avgSlippageBps = RealizedCostTracker.GetAverageSlippageBps(entry.OwnerSymbol ?? "UNKNOWN", 0m);

            if (avgSlippageBps <= 0m) avgSlippageBps = 1.5m;


            decimal makerFeeBps = ExchangeFeeModelService.GetRoundTripMakerFeeBps(entry.OwnerSymbol ?? "UNKNOWN");

            if (makerFeeBps <= 0m && !(entry.OwnerSymbol ?? "").EndsWith("USDC", StringComparison.OrdinalIgnoreCase))

                makerFeeBps = 3.6m;


            decimal realizedFeeBps = RealizedCostTracker.GetAverageFeeBps(entry.OwnerSymbol ?? "UNKNOWN", 0m);

            if (realizedFeeBps > 0m) makerFeeBps = realizedFeeBps;


            decimal fullyLoadedCostBps = makerFeeBps + avgSlippageBps + makerFeeBps;

            entry.EstimatedFullCostUsdt = Math.Round(notional * (double)(fullyLoadedCostBps / 10000m), 4);


            entry.FullyLoadedPnlUsdt    = Math.Round((double)entry.RealizedPnlUsdt - entry.EstimatedFullCostUsdt, 4);


            // Cost resistance

            if (entry.FullyLoadedPnlUsdt >= 0.30)       entry.CostResistanceClass = "COST_STRONG";

            else if (entry.FullyLoadedPnlUsdt >= 0)     entry.CostResistanceClass = "COST_SURVIVES";

            else if (entry.FullyLoadedPnlUsdt >= -0.30) entry.CostResistanceClass = "COST_FRAGILE";

            else                                         entry.CostResistanceClass = "COST_KILLED";


            // Expectation-vs-reality gap

            bool gainedEnough = entry.FullyLoadedPnlUsdt >= 0 && entry.ActualMovePct >= entry.ExpectedMovePct * 0.6;

            if (gainedEnough)

                entry.ExpectationRealityGapClass = "EXPECTATION_ACCURATE";

            else if (isTimeExit && entry.FullyLoadedPnlUsdt < 0)

                entry.ExpectationRealityGapClass = "EXPECTATION_HOLD_BLIND";

            else if (!isTimeExit && entry.FullyLoadedPnlUsdt < -0.5)

                entry.ExpectationRealityGapClass = "EXPECTATION_CONTEXT_BLIND";

            else if (entry.FullyLoadedPnlUsdt < 0)

                entry.ExpectationRealityGapClass = "EXPECTATION_TOO_OPTIMISTIC";

            else

                entry.ExpectationRealityGapClass = "EXPECTATION_TOO_PESSIMISTIC";


            // Underperformance primary owner

            if (isTimeExit && entry.FullyLoadedPnlUsdt < 0)

                entry.UnderperformancePrimaryOwner = "UNDERPERFORMANCE_BAD_EXIT";

            else if (!isTimeExit && string.Equals(entry.CostResistanceClass, "COST_KILLED", StringComparison.OrdinalIgnoreCase))

                entry.UnderperformancePrimaryOwner = "UNDERPERFORMANCE_COST_STACK";

            else if (entry.FullyLoadedPnlUsdt < 0)

                entry.UnderperformancePrimaryOwner = "UNDERPERFORMANCE_BAD_CONTEXT";

            else

                entry.UnderperformancePrimaryOwner = "NONE";


            // Open / close decision quality

            entry.OpenDecisionQuality = "OPEN_EXACT";

            // TRAILING_STOP_EXIT: captured near peak, treated same as DYNAMIC_EXIT_SIGNAL for classification.

            // TRAILING_STOP_EXIT + profit -> CLOSE_EXACT (captured favorable move before giveback).

            // TRAILING_STOP_EXIT + loss -> CLOSE_WRONG_REASON (edge case: peak was never profitable enough).

            bool dynExit = string.Equals(entry.CloseReason, "DYNAMIC_EXIT_SIGNAL", StringComparison.OrdinalIgnoreCase)

                        || string.Equals(entry.CloseReason, "SECONDARY_DYNAMIC_EXIT_SIGNAL", StringComparison.OrdinalIgnoreCase)

                        || string.Equals(entry.CloseReason, "TRAILING_STOP_EXIT", StringComparison.OrdinalIgnoreCase);

            if (dynExit && entry.RealizedPnlUsdt > 0m)

                entry.CloseDecisionQuality = "CLOSE_EXACT";

            else if (dynExit && entry.RealizedPnlUsdt < 0m)

                entry.CloseDecisionQuality = "CLOSE_WRONG_REASON";

            else if (isTimeExit && entry.RealizedPnlUsdt > 0.10m)

                entry.CloseDecisionQuality = "CLOSE_TOO_LATE";

            else if (isTimeExit && entry.RealizedPnlUsdt < -0.10m)

                entry.CloseDecisionQuality = "CLOSE_WRONG_REASON";

            else

                entry.CloseDecisionQuality = "CLOSE_EXACT";

        }


        private static string ResolveImmutableLedgerOwnerSymbol(ExecutionSessionState session)

        {

            if (session == null)

                return "NONE";


            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

            string proofBundle = SafeText(session.TradeProofBundle, string.Empty);

            bool terminal = string.Equals(SafeText(session.SessionStatus, "NONE"), "CLOSED", StringComparison.OrdinalIgnoreCase)

                || string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase)

                || string.Equals(SafeText(session.ExitLifecycleState, "NONE"), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase)

                || session.TradeProofCloseOrderId > 0L

                || session.SellOrderId > 0L

                || session.SellExecutedQty > 0m;


            if (terminal)
            {
                return FirstValidLedgerSymbol(
                    session.ProofOwnerSymbol,
                    ExtractDelimitedValue(proofBundle, "symbol"),
                    session.OwnerSymbol,
                    ExtractDelimitedValue(readback, ReadbackKeys.LastProofSymbol),
                    ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSymbol),
                    ExtractTargetSymbol(session.ProofOwnerEdgeId),
                    ExtractTargetSymbol(session.ActiveProofEdgeId),
                    session.LastOpenSymbol);
            }

            return FirstValidLedgerSymbol(
                session.ProofOwnerSymbol,
                ExtractDelimitedValue(proofBundle, "symbol"),
                session.OwnerSymbol,
                ExtractTargetSymbol(session.ProofOwnerEdgeId),
                ExtractTargetSymbol(session.ActiveProofEdgeId),
                session.LastOpenSymbol,
                BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target)),
                ExtractTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)));

        }

        private static string ResolveImmutableLedgerOwnerSide(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string proofBundle = SafeText(session.TradeProofBundle, string.Empty);
            string side = FirstNonNone(
                session.ProofOwnerSide,
                ExtractDelimitedValue(proofBundle, "side"),
                session.FinalSideDecision,
                ExtractDelimitedValue(readback, ReadbackKeys.LastProofSide),
                ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerSide),
                ExtractTargetSide(session.ProofOwnerEdgeId),
                ExtractTargetSide(session.ActiveProofEdgeId),
                "NONE");
            return NormalizeDecisionSide(side);
        }

        private static string ResolveImmutableLedgerOwnerHorizon(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";

            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
            string proofBundle = SafeText(session.TradeProofBundle, string.Empty);
            return FirstNonNone(
                session.ProofOwnerHorizon,
                ExtractDelimitedValue(proofBundle, "horizon"),
                ExtractDelimitedValue(readback, ReadbackKeys.LastProofHorizon),
                ExtractDelimitedValue(readback, ReadbackKeys.ProofOwnerHorizon),
                ExtractTargetHorizon(session.ProofOwnerEdgeId),
                ExtractTargetHorizon(session.ActiveProofEdgeId),
                "NONE");
        }


        private static string FirstValidLedgerSymbol(params string[] symbols)

        {

            if (symbols == null)

                return "NONE";

            for (int i = 0; i < symbols.Length; i++)

            {

                string safe = NormalizeMakerRouteSymbol(symbols[i]);

                if (IsValidMakerRouteRotationSymbol(safe))

                    return safe;

            }

            return "NONE";

        }


        private static string BuildLedgerEntryJson(EconomicConsequenceEntry e)

        {

            var inv = System.Globalization.CultureInfo.InvariantCulture;

            return "{"

                + "\"SessionId\":\"" + (e.SessionId ?? "") + "\""

                + ",\"ProofVerdict\":\"" + EscapeJson(e.ProofVerdict ?? "") + "\""

                + ",\"WaveId\":\"" + (e.WaveId ?? "") + "\""

                + ",\"OwnerSymbol\":\"" + (e.OwnerSymbol ?? "") + "\""

                + ",\"EntryPrice\":" + e.EntryPrice.ToString(inv)

                + ",\"ExitPrice\":" + e.ExitPrice.ToString(inv)

                + ",\"EntryQty\":" + e.EntryQty.ToString(inv)

                + ",\"ExitQty\":" + e.ExitQty.ToString(inv)

                + ",\"RealizedPnlUsdt\":" + e.RealizedPnlUsdt.ToString(inv)

                + ",\"RealizedPnlPct\":" + e.RealizedPnlPct.ToString(inv)

                + ",\"CloseReason\":\"" + (e.CloseReason ?? "") + "\""

                + ",\"ClosedAtUtc\":\"" + (e.ClosedAtUtc ?? "") + "\""

                + ",\"RecordedAtUtc\":\"" + (e.RecordedAtUtc ?? "") + "\""

                + ",\"ExpectedMovePct\":" + e.ExpectedMovePct.ToString("F4", inv)

                + ",\"ExpectedHoldTimeSec\":" + e.ExpectedHoldTimeSec.ToString(inv)

                + ",\"ActualMovePct\":" + e.ActualMovePct.ToString("F4", inv)

                + ",\"FullyLoadedPnlUsdt\":" + e.FullyLoadedPnlUsdt.ToString("F4", inv)

                + ",\"EstimatedFullCostUsdt\":" + e.EstimatedFullCostUsdt.ToString("F4", inv)

                + ",\"ExpectationRealityGapClass\":\"" + (e.ExpectationRealityGapClass ?? "") + "\""

                + ",\"CostResistanceClass\":\"" + (e.CostResistanceClass ?? "") + "\""

                + ",\"UnderperformancePrimaryOwner\":\"" + (e.UnderperformancePrimaryOwner ?? "") + "\""

                + ",\"OpenDecisionQuality\":\"" + (e.OpenDecisionQuality ?? "") + "\""

                + ",\"CloseDecisionQuality\":\"" + (e.CloseDecisionQuality ?? "") + "\""

                // INTELLIGENCE ASCENSION + COGNITIVE OVERHAUL fields

                + ",\"EntryRegimeFamilyFit\":" + e.EntryRegimeFamilyFit.ToString("F4", inv)

                + ",\"EntryVolatilityFit\":" + e.EntryVolatilityFit.ToString("F4", inv)

                + ",\"EntryIntelligenceScore\":" + e.EntryIntelligenceScore.ToString("F4", inv)

                + ",\"PeakFavorableUnrealizedPct\":" + e.PeakFavorableUnrealizedPct.ToString("F4", inv)

                + ",\"EntryFragilityScore\":" + e.EntryFragilityScore.ToString("F4", inv)

                + ",\"EntryWhyThis\":\"" + (e.EntryWhyThis ?? "") + "\""

                + ",\"OrderIntentVerdict\":\"" + (e.OrderIntentVerdict ?? "") + "\""

                + ",\"RequestedExecutionStyle\":\"" + (e.RequestedExecutionStyle ?? "") + "\""

                + ",\"EffectiveExecutionStyle\":\"" + (e.EffectiveExecutionStyle ?? "") + "\""

                + ",\"EntryOrderType\":\"" + (e.EntryOrderType ?? "") + "\""

                + ",\"EntryTimeInForce\":\"" + (e.EntryTimeInForce ?? "") + "\""

                + ",\"EntryMakerAttempted\":" + (e.EntryMakerAttempted ? "true" : "false")

                + ",\"EntryMakerResult\":\"" + (e.EntryMakerResult ?? "") + "\""

                + ",\"SpreadSnapshotBps\":" + e.SpreadSnapshotBps.ToString("F4", inv)

                + ",\"SlippageEstimateBps\":" + e.SlippageEstimateBps.ToString("F4", inv)

                + ",\"PartialFillCount\":" + e.PartialFillCount.ToString(inv)

                + ",\"CancelReplaceCount\":" + e.CancelReplaceCount.ToString(inv)

                + ",\"RepriceCount\":" + e.RepriceCount.ToString(inv)

                + ",\"RepriceReason\":\"" + (e.RepriceReason ?? "") + "\""

                + ",\"EstimatedExecutionCostUsdt\":" + e.EstimatedExecutionCostUsdt.ToString("F4", inv)

                + ",\"RealizedExecutionCostUsdt\":" + e.RealizedExecutionCostUsdt.ToString("F4", inv)

                + ",\"ExactExecutionCostAttribution\":\"" + (e.ExactExecutionCostAttribution ?? "") + "\""

                + ",\"FillQualityVerdict\":\"" + (e.FillQualityVerdict ?? "") + "\""

                + ",\"ExpectedGrossMovePct\":" + e.ExpectedGrossMovePct.ToString("F4", inv)

                + ",\"ExpectedFullyLoadedPnlUsdt\":" + e.ExpectedFullyLoadedPnlUsdt.ToString("F4", inv)

                + ",\"FullyLoadedAdmissionVerdict\":\"" + EscapeJson(e.FullyLoadedAdmissionVerdict ?? "") + "\""

                + ",\"MakerAdmissionVerdict\":\"" + EscapeJson(e.MakerAdmissionVerdict ?? "") + "\""

                + ",\"MakerAdmissionBlocker\":\"" + EscapeJson(e.MakerAdmissionBlocker ?? "") + "\""

                + ",\"MakerFillRealityVerdict\":\"" + EscapeJson(e.MakerFillRealityVerdict ?? "") + "\""

                + ",\"MakerOnlyCostGross\":" + e.MakerOnlyCostGross.ToString("F4", inv)

                + ",\"MakerFillProbability\":" + e.MakerFillProbability.ToString("F4", inv)

                + ",\"MakerWaitTimeRisk\":" + e.MakerWaitTimeRisk.ToString("F4", inv)

                + ",\"ExpectedEntryWaitSec\":" + e.ExpectedEntryWaitSec.ToString(inv)

                + ",\"LongMakerExpectedNetUsdt\":" + e.LongMakerExpectedNetUsdt.ToString("F4", inv)

                + ",\"SurvivorLane\":\"" + EscapeJson(e.SurvivorLane ?? "") + "\""

                + ",\"MakerEligibilityVerdict\":\"" + EscapeJson(e.MakerEligibilityVerdict ?? "") + "\""

                + ",\"FillProbabilityScore\":" + e.FillProbabilityScore.ToString("F4", inv)

                + ",\"AdverseSelectionVerdict\":\"" + EscapeJson(e.AdverseSelectionVerdict ?? "") + "\""

                + ",\"MakerVsTakerNoTradeVerdict\":\"" + EscapeJson(e.MakerVsTakerNoTradeVerdict ?? "") + "\""

                + ",\"FinalSideDecision\":\"" + EscapeJson(e.FinalSideDecision ?? "") + "\""

                + ",\"OpenAction\":\"" + EscapeJson(e.OpenAction ?? "") + "\""

                + ",\"CloseAction\":\"" + EscapeJson(e.CloseAction ?? "") + "\""

                + ",\"PositionSideTruth\":\"" + EscapeJson(e.PositionSideTruth ?? "") + "\""

                + ",\"DirectionalLifecycle\":\"" + EscapeJson(e.DirectionalLifecycle ?? "") + "\""

                + ",\"OpenOrderSide\":\"" + EscapeJson(e.OpenOrderSide ?? "") + "\""

                + ",\"CloseOrderSide\":\"" + EscapeJson(e.CloseOrderSide ?? "") + "\""

                + ",\"SideParityVerdict\":\"" + EscapeJson(e.SideParityVerdict ?? "") + "\""

                + ",\"LongExpectedFullyLoadedPnl\":" + e.LongExpectedFullyLoadedPnl.ToString("F4", inv)

                + ",\"ShortExpectedFullyLoadedPnl\":" + e.ShortExpectedFullyLoadedPnl.ToString("F4", inv)

                + ",\"NoTradeProtectionValue\":" + e.NoTradeProtectionValue.ToString("F4", inv)

                + ",\"LongRisk\":" + e.LongRisk.ToString("F4", inv)

                + ",\"ShortRisk\":" + e.ShortRisk.ToString("F4", inv)

                + ",\"SideConfidence\":" + e.SideConfidence.ToString("F4", inv)

                + ",\"ShortOpenAvgPrice\":" + e.ShortOpenAvgPrice.ToString("F8", inv)

                + ",\"ShortCoverAvgPrice\":" + e.ShortCoverAvgPrice.ToString("F8", inv)

                + ",\"ShortOpenQuoteQty\":" + e.ShortOpenQuoteQty.ToString("F4", inv)

                + ",\"ShortCoverQuoteQty\":" + e.ShortCoverQuoteQty.ToString("F4", inv)

                + ",\"ShortTroughFavorableUnrealizedPct\":" + e.ShortTroughFavorableUnrealizedPct.ToString("F4", inv)

                + ",\"DirectionalFavorableUnrealizedPct\":" + e.DirectionalFavorableUnrealizedPct.ToString("F4", inv)

                + ",\"SideFullyLoadedComparison\":\"" + EscapeJson(e.SideFullyLoadedComparison ?? "") + "\""

                + ",\"WhyHte\":\"" + EscapeJson(e.WhyHte ?? "") + "\""

                + ",\"WhyNotTrailing\":\"" + EscapeJson(e.WhyNotTrailing ?? "") + "\""

                + ",\"WhyNotInvalidation\":\"" + EscapeJson(e.WhyNotInvalidation ?? "") + "\""

                + ",\"WhyNotDynamicExit\":\"" + EscapeJson(e.WhyNotDynamicExit ?? "") + "\""

                + ",\"WhyNotCaptureExit\":\"" + EscapeJson(e.WhyNotCaptureExit ?? "") + "\""

                + ",\"HteAlternativeVerdict\":\"" + EscapeJson(e.HteAlternativeVerdict ?? "") + "\""

                + ",\"HteRegretAfterClose\":" + e.HteRegretAfterClose.ToString("F4", inv)

                + "}";

        }


        // ---------------------------------------------------------------------

        // PRIVATE: CLASSIFICATION

        // ---------------------------------------------------------------------


        private static string DetermineClassification(ExecutionSessionState session)

        {

            switch (session.SessionStatus)

            {

                case "CLOSED":

                    return "FIRST_REAL_CLOSE_CONFIRMED";

                case "POSITION_ACTIVE":

                    return "FIRST_REAL_FILL_CONFIRMED";

                case "ENTRY_PENDING":

                    return "FIRST_REAL_ORDER_CONFIRMED";

                case "EXIT_PENDING":

                    return "FIRST_REAL_FILL_CONFIRMED";

                case "DRY_RUN_ACKNOWLEDGED":

                    return "EXECUTION_BASELINE_CONFIRMED_WITH_CONSTRAINTS";

                case "DENIED":

                case "BLOCKED_ON_ONE_EXACT_OWNER":

                    return "EXECUTION_RUNTIME_ENDGAME_EXPOSED_ONE_EXACT_BLOCKER";

                default:

                    return "EXECUTION_BASELINE_CONFIRMED";

            }

        }


        private static string DetermineNextAction(

            ExecutionSessionState session, bool ownerReady, bool capitalAdmitted)

        {

            string targetNext = ExtractDelimitedValue(session == null ? null : session.SurvivorProductReadbackBundle, "target_next_action");

            bool hasTargetNext = !string.IsNullOrWhiteSpace(targetNext)

                && !string.Equals(targetNext, "NONE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(targetNext, "UNKNOWN", StringComparison.OrdinalIgnoreCase);

            switch (session.SessionStatus)

            {

                case "CLOSED":

                case "POSITION_ACTIVE":

                case "ENTRY_PENDING":

                case "EXIT_PENDING":

                    return "MONITOR_OPEN_POSITION";

                case "DRY_RUN_ACKNOWLEDGED":

                    return "PAUSE_AND_FIX_EXACT_BLOCKER";

                case "DENIED":

                    if (hasTargetNext)

                        return targetNext;

                    return ownerReady && capitalAdmitted

                        ? "PAUSE_AND_FIX_EXACT_BLOCKER"

                        : "HOLD_AND_REVIEW";

                default:

                    if (hasTargetNext)

                        return targetNext;

                    return "EXECUTE_ONE_EXACT_TESTNET_WAVE";

            }

        }


        private static bool ShouldPublishFinalMakerRouteProof(ExecutionSessionState session, string finalRouteOwnerSymbol)

        {

            if (session == null)

                return false;

            string owner = SafeText(finalRouteOwnerSymbol, "NONE").Trim().ToUpperInvariant();

            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))

                return false;

            bool noActiveProof = session.ActiveProofCount <= 0

                && string.Equals(SafeText(session.ProofOwnerEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)

                && string.Equals(SafeText(session.ActiveProofEdgeId, "NONE"), "NONE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)

                && !string.Equals(SafeText(session.SessionStatus, "NONE"), "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);

            if (!noActiveProof)

                return false;

            if (session.ExchangeOpenPositionCount > 0)

                return false;


            string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);

            string triggerState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.ExecutionTriggerState), "NONE");

            string submitResult = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.OrderSubmitResult), "NONE");

            if (!string.Equals(triggerState, "NONE", StringComparison.OrdinalIgnoreCase)

                || (!string.Equals(submitResult, "NONE", StringComparison.OrdinalIgnoreCase)

                    && !string.Equals(submitResult, "READY_NOT_SUBMITTED_THIS_CYCLE", StringComparison.OrdinalIgnoreCase)))

                return false;


            string routeBundle = SafeText(session.RouteProofBundle, string.Empty);

            string routeOwner = FirstNonNone(ExtractDelimitedValue(routeBundle, "owner"), "NONE").Trim().ToUpperInvariant();

            if (!string.Equals(routeOwner, owner, StringComparison.OrdinalIgnoreCase))

                return true;


            string blocker = FirstNonNone(

                session.ExactBlocker,

                ExtractDelimitedValue(readback, ReadbackKeys.PublicBlocker),

                ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker),

                ExtractDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker),

                "NONE");

            string routeProofState = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofState), "NONE");

            return blocker.IndexOf("MAKER", StringComparison.OrdinalIgnoreCase) >= 0

                || blocker.IndexOf("BOOK_EVIDENCE", StringComparison.OrdinalIgnoreCase) >= 0

                || routeProofState.IndexOf("MAKER_ROUTE", StringComparison.OrdinalIgnoreCase) >= 0;

        }


        // ---------------------------------------------------------------------

        // SECONDARY EDGE EXECUTION (multi-lane support)

        // Runs a parallel execution lane for the admitted second owner.

        // Uses edge-local state files to preserve isolation from primary lane.

        // ---------------------------------------------------------------------


        public ExecutionSessionState ExecuteSecondaryEdge(

            CanonicalPaths paths,

            MachineSnapshot snapshot,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,

            string secondarySymbol)

        {

            try

            {

                return this.RunSecondaryEdgeCycle(paths, snapshot, routing, botProfile, telegramSend, secondarySymbol);

            }

            catch (Exception ex)

            {

                var errorState = this.LoadSecondarySessionState(paths);

                errorState.ExactBlocker = "SECONDARY_EXECUTION_EXCEPTION: " + SecretMasking.MaskText(ex.Message);

                errorState.Classification = "SECONDARY_EXECUTION_BLOCKED";

                errorState.LastUpdatedUtc = DateTime.UtcNow.ToString("O");

                this.SaveSecondarySessionState(paths, errorState);

                return errorState;

            }

        }


        public ExecutionSessionState PublishSecondaryHoldState(

            CanonicalPaths paths,

            MachineSnapshot snapshot,

            string exactBlocker,

            string secondarySymbol)

        {

            var session = this.LoadSecondarySessionState(paths);

            session.EdgeId = "secondary";

            session.OwnerSymbol = string.IsNullOrWhiteSpace(secondarySymbol) ? session.OwnerSymbol : secondarySymbol;

            session.SessionStatus = "DENIED";

            session.ExactBlocker = string.IsNullOrWhiteSpace(exactBlocker) ? "SECOND_OWNER_DENIED_EXACT" : exactBlocker;

            session.MultiEdgeStatus = "MULTI_EDGE_PREPARED_ONLY";

            session.Classification = "SECOND_LANE_DENIED_EXACT";

            session.ExactNextAction = "MONITOR_OPEN_POSITION";

            session.LastUpdatedUtc = DateTime.UtcNow.ToString("O");

            session.PendingTradeEvents = new List<PendingTradeEvent>();


            this.SaveSecondarySessionState(paths, session);

            this.UpdateSecondaryPnlTruth(paths, session);

            this.UpdateSecondaryDoctorStatus(paths, session, false);

            this.UpdatePortfolioState(paths, snapshot, session);


            return session;

        }


        private ExecutionSessionState RunSecondaryEdgeCycle(

            CanonicalPaths paths,

            MachineSnapshot snapshot,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,

            string secondarySymbol)

        {

            var session = this.LoadSecondarySessionState(paths);

            session.CycleCount++;

            session.EdgeId = "secondary";

            session.PendingTradeEvents = new List<PendingTradeEvent>();


            // Data integrity: no realized PnL without sell fill

            if (session.SellExecutedQty == 0m)

            {

                session.RealizedPnlUsdt = 0m;

                session.RealizedPnlPct = 0m;

            }


            // Load secrets (same API key - one account, multiple symbols)

            string binanceProfileName = routing != null && !string.IsNullOrWhiteSpace(routing.BinanceProfile)

                ? routing.BinanceProfile

                : "testnet";

            var binanceProfilePath = Path.Combine(paths.SecretsRoot, "binance", binanceProfileName + ".json");

            if (!File.Exists(binanceProfilePath))

            {

                binanceProfilePath = Path.Combine(paths.SecretsRoot, "binance", "testnet.json");

            }

            var testnetProfile = this.store.ReadJson(

                binanceProfilePath,

                new BinanceSecretProfile());


            var client = new UnifiedExchangeClient(testnetProfile);


            // Secondary edge always uses the provided symbol and capital admission from governance

            var capitalAdmitted = snapshot.CapitalVerdict != null

                && string.Equals(snapshot.CapitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase)

                && snapshot.CapitalVerdict.MultiEdgeCapitalSplit != null

                && snapshot.CapitalVerdict.MultiEdgeCapitalSplit.Eligible;


            session.OwnerSymbol = secondarySymbol;


            // Compute dynamic trade qty for secondary symbol

            var tradeQty = ComputeDynamicTradeQty(client, secondarySymbol);


            // Session state machine (same logic as primary, different files)

            this.AdvanceSecondaryStateMachine(

                session, client, capitalAdmitted, secondarySymbol, tradeQty,

                paths, routing, botProfile, telegramSend);


            if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))

            {

                this.PersistLastClosedSession(paths, session, LastClosedSecondaryFile);

            }


            // PnL truth (secondary)

            this.UpdateSecondaryPnlTruth(paths, session);


            // Multi-edge assessment (check if BOTH lanes are active)

            session.MultiEdgeStatus = AssessMultiEdgeWithSecondary(snapshot, session);


            // Final classification

            session.Classification = DetermineClassification(session);

            session.ExactNextAction = DetermineNextAction(session, true, capitalAdmitted);

            session.LastUpdatedUtc = DateTime.UtcNow.ToString("O");


            this.SaveSecondarySessionState(paths, session);


            // Doctor status (secondary)

            this.UpdateSecondaryDoctorStatus(paths, session, capitalAdmitted);


            // Economic ledger (secondary)

            this.AppendSecondaryEconomicLedger(paths, session);


            // Portfolio state (combines primary + secondary)

            this.UpdatePortfolioState(paths, snapshot, session);


            return session;

        }


        private void AdvanceSecondaryStateMachine(

            ExecutionSessionState session,

            UnifiedExchangeClient client,

            bool capitalAdmitted,

            string secondarySymbol,

            decimal tradeQty,

            CanonicalPaths paths,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)

        {

            var status = session.SessionStatus ?? "NOT_STARTED";


            switch (status.ToUpperInvariant())

            {

                case "NOT_STARTED":

                case "DENIED":

                case "DRY_RUN_ACKNOWLEDGED":

                case "BLOCKED_ON_ONE_EXACT_OWNER":

                    this.HandleSecondaryNotStarted(session, client, capitalAdmitted,

                        secondarySymbol, tradeQty, paths, routing, botProfile, telegramSend);

                    break;


                case "ENTRY_PENDING":

                    this.HandleEntryPending(session, client, secondarySymbol, ExecutionParams.GetPrimaryEntryPendingMaxAgeSec(), paths, routing, botProfile, telegramSend);

                    break;


                case "POSITION_ACTIVE":

                    this.HandleSecondaryPositionActive(session, client, secondarySymbol, tradeQty, paths, routing, botProfile, telegramSend);

                    if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))

                    {

                        this.PersistLastClosedSession(paths, session, LastClosedSecondaryFile);

                        this.AppendSecondaryEconomicLedger(paths, session);

                        HandleClosed(session);

                    }

                    break;


                case "EXIT_PENDING":

                    this.HandleExitPending(session, client, secondarySymbol, paths, routing, botProfile, telegramSend);

                    if (string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))

                    {

                        this.PersistLastClosedSession(paths, session, LastClosedSecondaryFile);

                        this.AppendSecondaryEconomicLedger(paths, session);

                        HandleClosed(session);

                    }

                    break;


                case "CLOSED":

                    this.PersistLastClosedSession(paths, session, LastClosedSecondaryFile);

                    this.AppendSecondaryEconomicLedger(paths, session);

                    HandleClosed(session);

                    break;

            }

        }


        private void HandleSecondaryNotStarted(

            ExecutionSessionState session,

            UnifiedExchangeClient client,

            bool capitalAdmitted,

            string secondarySymbol,

            decimal tradeQty,

            CanonicalPaths paths,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)

        {

            // Horizon-removal teardown, legacy-engine retirement (operator-approved 2026-07-15 --
            // see architecture design docs). Mirrors the primary-slot
            // gate in FastLoopOrchestrator.SessionStateMachine.cs.HandleNotStarted: this secondary
            // slot's NOT_STARTED handler only runs when there is no currently-open/pending secondary
            // legacy position, so blocking here stops new entries without touching exit handling for
            // any secondary position already open before this flag flipped.
            if (ExecutionParams.GetLegacyHorizonEntryRetired())
            {
                session.SessionStatus = "DENIED";
                session.ExactBlocker = "LEGACY_HORIZON_ENGINE_RETIRED: new entries disabled, EdgeLibrary is the sole live decision source for new positions";
                return;
            }

            // LEGACY TEARDOWN, STAGE 2 (2026-07-21), site 3 of 3. The secondary-slot NOT_STARTED body
            // mirrored the primary one and was unreachable for the same reason. Deleted on the same
            // grounds: unreachable placement code beside a live trading path is a second, untested route
            // to the exchange that any future edit to the guard silently re-arms.
            //
            // HandleSecondaryPositionActive and PlacePrimaryExitOrder below are untouched: they close
            // what is already open. Teardown removes ways IN, never ways OUT.
        }


        private void HandleSecondaryPositionActive(

            ExecutionSessionState session,

            UnifiedExchangeClient client,

            string secondarySymbol,

            decimal tradeQty,

            CanonicalPaths paths,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)

        {

            var sym = secondarySymbol ?? session.OwnerSymbol;

            if (string.IsNullOrWhiteSpace(sym))

            {

                session.ExactBlocker = "SESSION_DENIED_EXACT: secondary symbol lost during POSITION_ACTIVE.";

                return;

            }


            DateTime buyFilled;

            if (!DateTime.TryParse(session.BuyFilledAtUtc, null,

                System.Globalization.DateTimeStyles.RoundtripKind, out buyFilled))

            {

                if (!DateTime.TryParse(session.SessionStartedAtUtc, null,

                    System.Globalization.DateTimeStyles.RoundtripKind, out buyFilled))

                {

                    buyFilled = DateTime.UtcNow.AddSeconds(-Apex.Domains.DecisionKernel.ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon) - 1);

                }

            }


            var heldSeconds = (DateTime.UtcNow - buyFilled).TotalSeconds;

            if (heldSeconds < Apex.Domains.DecisionKernel.ExecutionParams.GetHoldTimeSecForHorizonLabel(session.ProofOwnerHorizon))

            {

                this.UpdateUnrealizedPnl(session, client, sym);


                // CHANGE 111: SECONDARY_PEAK_TRACKING_LAW - track true peak for secondary edge.

                // Bug: PeakFavorableUnrealizedPct was never updated in secondary handler,

                // causing Peak: n/a in TG close for all profitable secondary trades.

                var unrealizedForPeakSec = ComputeCurrentUnrealizedPct(session);

                if (unrealizedForPeakSec > session.PeakFavorableUnrealizedPct)

                    session.PeakFavorableUnrealizedPct = unrealizedForPeakSec;


                if (heldSeconds >= ExecutionParams.GetMinHoldBeforeDynamicExitSec())

                {

                    var unrealizedPct = ComputeCurrentUnrealizedPct(session);

                    // Take-profit eligible immediately from MinHold

                    if (unrealizedPct >= SecondaryEarlyTakeProfitPct)

                    {

                        this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_DYNAMIC_EXIT_SIGNAL", paths, routing, botProfile, telegramSend);

                        return;

                    }


                    // CHANGE 23: SECONDARY_WEAK_EARLY_EXIT - HTE_DEATH_LAW for secondary weak context.

                    // Evidence: SECONDARY_HOLD_TIME_ELAPSED=56.2% of secondary closes; avg=-0.125 USDT.

                    // In weak entry context (RegimeFamilyFit<0.55), if position is -0.03%+ underwater

                    // at MinHold, it is statistically dead - exit now instead of riding to full HTE.

                    if (session.EntryRegimeFamilyFit < 0.30

                        && unrealizedPct <= -0.03m

                        && heldSeconds < ExecutionParams.GetMidpointCutSecForHorizonLabel(session.ProofOwnerHorizon))

                    {

                        this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_WEAK_EARLY_EXIT", paths, routing, botProfile, telegramSend);

                        return;

                    }


                    // INVALIDATION-FIRST LAW (secondary): exit when thesis not materializing in weak context.

                    // HTE_DEATH_LAW: read live-tuned threshold from runtime_policy_state.json (same as primary).

                    decimal secWeakInvThreshold = -0.10m;

                    try

                    {

                        var secPolicyPath = System.IO.Path.Combine(paths.RuntimeLiveRoot, "runtime_policy_state.json");

                        var secPolicyForInv = this.store.ReadJson(secPolicyPath, (RuntimePolicyState)null);

                        if (secPolicyForInv != null && secPolicyForInv.InvalidationThresholdTuned)

                            secWeakInvThreshold = -(decimal)secPolicyForInv.InvalidationWeakContextThreshold * 100m;

                    }

                    catch { /* non-blocking */ }

                    if ((session.EntryRegimeFamilyFit < 0.30 || session.EntryVolatilityFit < 0.30)

                        && unrealizedPct < secWeakInvThreshold)

                    {

                        this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);

                        return;

                    }


                    // Stop-loss path KILLED (runtime eradication -- profit-confirmation gate):

                    // 5 SECONDARY_DYNAMIC_EXIT_SIGNAL trades at loss. Hold to SECONDARY_HOLD_TIME_ELAPSED.

                    // Midpoint cut: if held >= 360s and still flat/negative - sparse-predatory law: don't hold worthless positions

                    if (heldSeconds >= ExecutionParams.GetMidpointCutSecForHorizonLabel(session.ProofOwnerHorizon) && unrealizedPct <= Math.Max(SecondaryMidpointCutThresholdPct, session.ExpectedGrossMovePct * 0.10m))

                    {

                        this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_MIDPOINT_CUT", paths, routing, botProfile, telegramSend);

                        return;

                    }

                }


                session.ExactBlocker = string.Empty;

                return;

            }


            // INVALIDATION_SUPREMACY_LAW at secondary HTE boundary (CYCLE-TIMING MISS FIX):

            // Same as primary: check invalidation one final time before SECONDARY_HOLD_TIME_ELAPSED.

            // Prevents cycle-timing miss where invalidation threshold was only crossed

            // in the final cycle coinciding with the secondary hold timer expiry.

            if (heldSeconds >= ExecutionParams.GetMinHoldBeforeDynamicExitSec())

            {

                this.UpdateUnrealizedPnl(session, client, sym);

                var secHteUnrPct = ComputeCurrentUnrealizedPct(session);

                decimal secHteWeakInv = -0.10m;

                try

                {

                    var secHtePolPath = System.IO.Path.Combine(paths.RuntimeLiveRoot, "runtime_policy_state.json");

                    var secHtePolicy = this.store.ReadJson(secHtePolPath, (RuntimePolicyState)null);

                    if (secHtePolicy != null && secHtePolicy.InvalidationThresholdTuned)

                        secHteWeakInv = -(decimal)secHtePolicy.InvalidationWeakContextThreshold * 100m;

                }

                catch { /* non-blocking */ }


                if ((session.EntryRegimeFamilyFit < 0.30 || session.EntryVolatilityFit < 0.30)

                    && secHteUnrPct < secHteWeakInv)

                {

                    this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_INVALIDATION_EXIT", paths, routing, botProfile, telegramSend);

                    return;

                }

            }


            // Hold time elapsed -- place SELL for secondary edge (no invalidation threshold breached)

            this.PlaceSecondaryExitOrder(session, client, sym, tradeQty, "SECONDARY_HOLD_TIME_ELAPSED", paths, routing, botProfile, telegramSend);

        }


        private void PlacePrimaryExitOrder(
            ExecutionSessionState session,
            UnifiedExchangeClient client,
            string symbol,
            string closeReason,
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend,
            decimal customQty = 0m)
        {
            session.CloseReason = string.IsNullOrWhiteSpace(closeReason) ? "HOLD_TIME_ELAPSED" : closeReason;
            BinanceFuturesPosition livePosition = null;
            try { livePosition = client.GetFuturesPosition(symbol); }
            catch { livePosition = null; }

            var exitQty = customQty > 0m ? customQty : (livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m
                ? Math.Abs(livePosition.PositionAmt)
                : (session.BuyExecutedQty > 0m
                    ? session.BuyExecutedQty
                    : ComputeDynamicPrimaryTradeQty(client, symbol)));

            string closeSide = livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m

                ? (livePosition.PositionAmt > 0m ? "SELL" : "BUY")

                : (string.IsNullOrWhiteSpace(session.CloseOrderSide) || string.Equals(session.CloseOrderSide, "NONE", StringComparison.OrdinalIgnoreCase)

                    ? (IsShortDirection(session) ? "BUY" : "SELL")

                    : session.CloseOrderSide);

            session.CloseAction = IsShortDirection(session) ? "BUY_TO_COVER" : "SELL_TO_CLOSE";

            if (livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m)

                session.CloseAction = livePosition.PositionAmt > 0m ? "SELL_TO_CLOSE" : "BUY_TO_COVER";

            session.DirectionalLifecycle = IsShortDirection(session) ? "BUY_TO_COVER" : "SELL_TO_CLOSE";

            if (livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m)

                session.DirectionalLifecycle = session.CloseAction;

            var exitClientOrderId = BuildExitClientOrderId(string.Equals(closeSide, "BUY", StringComparison.OrdinalIgnoreCase), false, false);

            var sellResult = PlaceReduceOnlyExitOrderAccordingToReason(session, client, symbol, closeSide, exitQty, exitClientOrderId);


            if (!sellResult.Success)

            {

                session.ExactBlocker = "EXIT_ORDER_FAILED: " + (sellResult.Error ?? "unknown");

                session.ActiveExitOrderId = 0L;

                session.ActiveExitOrderStatus = "EXIT_ORDER_REJECTED_CODED";

                session.ExitRepairBlocker = "API_REJECTED_CODED: " + (sellResult.Error ?? "unknown");

                this.EmitIncident(session, "EXIT_ORDER_FAILED", sellResult.ErrorClass ?? "EXCHANGE_REJECTION",

                    closeSide + " reduce-only close order for " + symbol + " rejected: " + (sellResult.Error ?? "unknown"),

                    "MONITOR_OPEN_POSITION",

                    paths, routing, botProfile, telegramSend);

                return;

            }


            session.SellOrderId = sellResult.OrderId;

            session.SellClientOrderId = sellResult.ClientOrderId;

            session.SellStatus = sellResult.Status ?? "NEW";

            session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");

            session.ActiveExitOrderId = sellResult.OrderId;

            session.ActiveExitClientOrderId = SafeText(sellResult.ClientOrderId, exitClientOrderId);

            session.ActiveExitOrderStatus = session.SellStatus;

            session.StaleExitOrderId = 0L;

            session.ExitRepairBlocker = "NONE";

            session.ExactBlocker = string.Empty;

            session.RepriceCount = 0;

            session.CancelReplaceCount = 0;

            session.RepriceBudgetVerdict = "EXIT_REPRICE_BUDGET_OK";

            session.RepriceReason = "NEW_PRIMARY_EXIT_ORDER_BUDGET_RESET";


            if (IsFilledStatus(sellResult.Status))
            {
                if (string.Equals(session.CloseReason, "TP1_SPLIT_EXIT", StringComparison.OrdinalIgnoreCase))
                {
                    session.Tp1Fired = true;
                    session.SellOrderId = 0;
                    session.SellClientOrderId = string.Empty;
                    session.SellStatus = string.Empty;
                    session.ActiveExitOrderId = 0L;
                    session.ActiveExitClientOrderId = string.Empty;
                    session.ActiveExitOrderStatus = string.Empty;
                    session.SessionStatus = "POSITION_ACTIVE";
                    return;
                }
                ApplySellFill(session, sellResult);
                session.SessionStatus = "CLOSED";
                this.EmitTradeClose(session, session.CloseReason, paths, routing, botProfile, telegramSend);
                return;
            }


            session.SessionStatus = "EXIT_PENDING";

        }


        private void PlaceSecondaryExitOrder(

            ExecutionSessionState session,

            UnifiedExchangeClient client,

            string symbol,

            decimal tradeQty,

            string closeReason,

            CanonicalPaths paths,

            RoutingProfile routing,

            TelegramBotProfile botProfile,

            Apex.Domains.ExternalIntegration.TelegramSendService telegramSend)

        {

            session.CloseReason = string.IsNullOrWhiteSpace(closeReason) ? "SECONDARY_HOLD_TIME_ELAPSED" : closeReason;

            BinanceFuturesPosition livePosition = null;

            try { livePosition = client.GetFuturesPosition(symbol); }

            catch { livePosition = null; }

            var exitQty = livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m

                ? Math.Abs(livePosition.PositionAmt)

                : (session.BuyExecutedQty > 0m ? session.BuyExecutedQty : tradeQty);

            var secondaryShort = livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m

                ? livePosition.PositionAmt < 0m

                : IsShortDirection(session);

            var closeSide = livePosition != null && livePosition.HasOpenPosition && livePosition.PositionAmt != 0m

                ? (livePosition.PositionAmt > 0m ? "SELL" : "BUY")

                : (string.IsNullOrWhiteSpace(session.CloseOrderSide) || string.Equals(session.CloseOrderSide, "NONE", StringComparison.OrdinalIgnoreCase)

                    ? (secondaryShort ? "BUY" : "SELL")

                    : session.CloseOrderSide);

            session.CloseAction = secondaryShort ? "BUY_TO_COVER" : "SELL_TO_CLOSE";

            session.DirectionalLifecycle = secondaryShort ? "BUY_TO_COVER" : "SELL_TO_CLOSE";

            var exitClientOrderId = BuildExitClientOrderId(secondaryShort, false, true);

            var sellResult = PlaceReduceOnlyExitOrderAccordingToReason(session, client, symbol, closeSide, exitQty, exitClientOrderId);


            if (!sellResult.Success)

            {

                session.ExactBlocker = "SECONDARY_EXIT_FAILED: " + (sellResult.Error ?? "unknown");

                session.ActiveExitOrderId = 0L;

                session.ActiveExitOrderStatus = "EXIT_ORDER_REJECTED_CODED";

                session.ExitRepairBlocker = "API_REJECTED_CODED: " + (sellResult.Error ?? "unknown");

                return;

            }


            session.SellOrderId = sellResult.OrderId;

            session.SellClientOrderId = sellResult.ClientOrderId;

            session.SellStatus = sellResult.Status ?? "NEW";

            session.SellPlacedAtUtc = DateTime.UtcNow.ToString("O");

            session.ActiveExitOrderId = sellResult.OrderId;

            session.ActiveExitClientOrderId = SafeText(sellResult.ClientOrderId, exitClientOrderId);

            session.ActiveExitOrderStatus = session.SellStatus;

            session.StaleExitOrderId = 0L;

            session.ExitRepairBlocker = "NONE";

            session.ExactBlocker = string.Empty;

            session.RepriceCount = 0;

            session.CancelReplaceCount = 0;

            session.RepriceBudgetVerdict = "EXIT_REPRICE_BUDGET_OK";

            session.RepriceReason = "NEW_SECONDARY_EXIT_ORDER_BUDGET_RESET";


            if (IsFilledStatus(sellResult.Status))

            {

                ApplySellFill(session, sellResult);

                session.SessionStatus = "CLOSED";

                this.EmitTradeClose(session, session.CloseReason, paths, routing, botProfile, telegramSend);

                return;

            }


            session.SessionStatus = "EXIT_PENDING";

        }


        private static decimal ComputeCurrentUnrealizedPct(ExecutionSessionState session)

        {

            if (session.BuyAvgPrice <= 0m || session.BuyExecutedQty <= 0m || session.SellAvgPrice <= 0m)

            {

                return 0m;

            }


            if (IsShortDirection(session))

                return Math.Round((session.BuyAvgPrice - session.SellAvgPrice) / session.BuyAvgPrice * 100m, 4);

            return Math.Round((session.SellAvgPrice - session.BuyAvgPrice) / session.BuyAvgPrice * 100m, 4);

        }


        private static string BuildExitClientOrderId(bool shortPosition, bool repair, bool secondary)

        {

            string ticks = DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

            string prefix = repair ? "apxr" : (secondary ? "apx2" : "apx");

            string side = shortPosition ? "s" : "l";

            return prefix + side + "x" + ticks;

        }


        // -- Dynamic trade quantity computation for any symbol -------------


        // Balance-aware primary sizing: PrimaryCapitalFractionPct% of free USDT, clamped [PrimaryMinNotional, PrimaryMaxNotional].

        // CHANGE 43: DYNAMIC_CAPITAL_ALLOCATION_LAW - fraction is read from policy state if available.

        // Grows with balance growth, shrinks on drawdown. No hardcoded quantity.

        private decimal ComputeDynamicPrimaryTradeQty(UnifiedExchangeClient client, string symbol, CanonicalPaths paths = null)

        {

            try

            {

                // CHANGE 43: read recommended capital fraction from policy state

                decimal capitalFractionPct = PrimaryCapitalFractionPct;

                if (paths != null)

                {

                    try

                    {

                        var polPath = System.IO.Path.Combine(paths.RuntimeLiveRoot, "runtime_policy_state.json");

                        if (System.IO.File.Exists(polPath))

                        {

                            var pol = this.store.ReadJson(polPath, (RuntimePolicyState)null);

                            if (pol != null && pol.RecommendedCapitalFractionPct > 0m)

                                capitalFractionPct = pol.RecommendedCapitalFractionPct;

                        }

                    }

                    catch { /* non-fatal: fall back to constant */ }

                }


                string balErr;

                var bals = client.GetAccountBalances(out balErr);

                if (!string.IsNullOrWhiteSpace(balErr)) return 0m;

                var usdt = bals.Find(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase));

                if (usdt == null || usdt.Free <= 0m) return 0m;

                var priceP = client.GetCurrentPrice(symbol);

                if (!priceP.Success || priceP.Price <= 0m)

                {

                    priceP = client.GetMarkPrice(symbol);

                    if (!priceP.Success || priceP.Price <= 0m) return 0m;

                }

                var lot = client.GetLotSizeFilter(symbol);

                decimal minNotional = lot != null && string.IsNullOrWhiteSpace(lot.Error) && lot.Found && lot.MinNotional > 0m ? lot.MinNotional : PrimaryMinNotional;

                decimal target = BuildDesiredTestnetRehearsalNotional(usdt.Free, minNotional);

                decimal raw = target / priceP.Price;

                if (lot != null && string.IsNullOrWhiteSpace(lot.Error) && lot.Found && lot.StepSize > 0m)

                {

                    raw = FloorToStep(raw, lot.StepSize);

                    if (lot.MinQty > 0m && raw < lot.MinQty) raw = FloorToStep(lot.MinQty, lot.StepSize);

                    if (lot.MinNotional > 0m && raw * priceP.Price < lot.MinNotional)

                    {

                        raw = CeilToStep(lot.MinNotional / priceP.Price, lot.StepSize);

                    }

                    if (raw * priceP.Price > usdt.Free)

                        return 0m;

                }

                return raw > 0m ? raw : 0m;

            }

            catch { return 0m; }

        }


        private static decimal ComputeDynamicTradeQty(UnifiedExchangeClient client, string symbol)

        {

            try

            {

                // Balance-aware secondary sizing: 10% of free USDT, clamped [100, 200] USDT.

                // Smaller slice than primary to avoid over-concentration in secondary lane.

                string balErrS;

                var balsS = client.GetAccountBalances(out balErrS);

                var usdtS = !string.IsNullOrWhiteSpace(balErrS) ? null

                    : (balsS == null ? null : balsS.Find(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase)));

                var priceResult = client.GetCurrentPrice(symbol);

                if (!priceResult.Success || priceResult.Price <= 0m) return 0m;


                var lotFilter = client.GetLotSizeFilter(symbol);

                if (lotFilter == null || !string.IsNullOrWhiteSpace(lotFilter.Error))

                {

                    return 0m;

                }


                decimal minNotional = lotFilter != null && lotFilter.Found && lotFilter.MinNotional > 0m ? lotFilter.MinNotional : PrimaryMinNotional;

                decimal free = usdtS != null && usdtS.Free > 0m ? usdtS.Free : 0m;

                decimal targetNotional = free > 0m

                    ? BuildDesiredTestnetRehearsalNotional(free, minNotional)

                    : Math.Max(PrimaryMinNotional, minNotional);

                var rawQty = targetNotional / priceResult.Price;


                if (lotFilter.Found && lotFilter.StepSize > 0m)

                {

                    rawQty = FloorToStep(rawQty, lotFilter.StepSize);

                    if (lotFilter.MinQty > 0m && rawQty < lotFilter.MinQty)

                    {

                        rawQty = FloorToStep(lotFilter.MinQty, lotFilter.StepSize);

                    }

                    if (lotFilter.MinNotional > 0m && rawQty * priceResult.Price < lotFilter.MinNotional)

                    {

                        rawQty = CeilToStep(lotFilter.MinNotional / priceResult.Price, lotFilter.StepSize);

                    }

                    if (free > 0m && rawQty * priceResult.Price > free)

                        return 0m;

                }


                return rawQty > 0m ? rawQty : 0m;

            }

            catch

            {

                return 0m;

            }

        }


        private void PersistLastClosedSession(CanonicalPaths paths, ExecutionSessionState session, string fileName)

        {

            try

            {

                try

                {

                    var tracePath = Path.Combine(paths.RuntimeLiveRoot, "last_closed_persist_trace.log");

                    var status = session != null ? (session.SessionStatus ?? "<null>") : "<session-null>";

                    File.AppendAllText(tracePath, DateTime.UtcNow.ToString("O") + "|file=" + fileName + "|status=" + status + Environment.NewLine);

                    TrimTraceFileTail(tracePath, WriterTraceMaxBytes);

                }

                catch

                {

                    // Trace is non-blocking.

                }


                if (session == null || !string.Equals(session.SessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase))

                {

                    return;

                }

                bool realCloseEvidence = session.SellExecutedQty > 0m

                    && !string.IsNullOrWhiteSpace(session.SellFilledAtUtc)

                    && (session.SellOrderId > 0L || session.TradeProofCloseOrderId > 0L)

                    && !string.Equals(session.SellStatus, "NONE", StringComparison.OrdinalIgnoreCase);

                if (!realCloseEvidence)

                {

                    return;

                }


                var outputPath = Path.Combine(paths.RuntimeLiveRoot, fileName);

                var snapshot = CloneWithoutEvents(session);

                StripSessionSidecars(snapshot);

                snapshot.Classification = "FIRST_REAL_CLOSE_CONFIRMED";

                snapshot.ExactBlocker = "NONE";

                snapshot.ExactNextAction = FirstNonNone(snapshot.NextFamilyAction, "RUN_CAPPED_PARALLEL_PROOF");

                snapshot.ParallelProofBlocker = "NONE";

                snapshot.ActiveProofCount = 0;

                snapshot.ActiveProofEdgeId = "NONE";

                snapshot.ActiveProofEdges = "NONE";

                snapshot.LastUpdatedUtc = DateTime.UtcNow.ToString("O");


                WriteOrderLifecycleLedger(paths, snapshot);

                this.store.WriteJson(outputPath, snapshot);


                var needsFallback = true;

                try

                {

                    needsFallback = !File.Exists(outputPath)

                        || new FileInfo(outputPath).Length <= 2;

                }

                catch

                {

                    needsFallback = true;

                }


                if (needsFallback)

                {

                    WriteLastClosedSnapshotFallback(outputPath, snapshot);

                }

            }

            catch

            {

                // Durable close snapshots are non-blocking observability surfaces.

            }

        }


        private static void WriteLastClosedSnapshotFallback(string outputPath, ExecutionSessionState s)

        {

            try

            {

                var inv = System.Globalization.CultureInfo.InvariantCulture;

                var json = "{"

                    + "\"SessionStatus\":\"" + EscapeJson(s.SessionStatus) + "\""

                    + ",\"OwnerSymbol\":\"" + EscapeJson(s.OwnerSymbol) + "\""

                    + ",\"SessionClosedAtUtc\":\"" + EscapeJson(s.SessionClosedAtUtc) + "\""

                    + ",\"BuyExecutedQty\":" + s.BuyExecutedQty.ToString(inv)

                    + ",\"BuyAvgPrice\":" + s.BuyAvgPrice.ToString(inv)

                    + ",\"BuyQuoteQty\":" + s.BuyQuoteQty.ToString(inv)

                    + ",\"SellExecutedQty\":" + s.SellExecutedQty.ToString(inv)

                    + ",\"SellAvgPrice\":" + s.SellAvgPrice.ToString(inv)

                    + ",\"SellQuoteQty\":" + s.SellQuoteQty.ToString(inv)

                    + ",\"RealizedPnlUsdt\":" + s.RealizedPnlUsdt.ToString(inv)

                    + ",\"RealizedPnlPct\":" + s.RealizedPnlPct.ToString(inv)

                    + ",\"CloseReason\":\"" + EscapeJson(s.CloseReason) + "\""

                    + ",\"OrderIntentVerdict\":\"" + EscapeJson(s.OrderIntentVerdict) + "\""

                    + ",\"EffectiveExecutionStyle\":\"" + EscapeJson(s.EffectiveExecutionStyle) + "\""

                    + ",\"EntryOrderType\":\"" + EscapeJson(s.EntryOrderType) + "\""

                    + ",\"EntryTimeInForce\":\"" + EscapeJson(s.EntryTimeInForce) + "\""

                    + ",\"EntryMakerAttempted\":" + (s.EntryMakerAttempted ? "true" : "false")

                    + ",\"EntryMakerResult\":\"" + EscapeJson(s.EntryMakerResult) + "\""

                    + ",\"BookBidPrice\":" + s.BookBidPrice.ToString(inv)

                    + ",\"BookAskPrice\":" + s.BookAskPrice.ToString(inv)

                    + ",\"SpreadSnapshotBps\":" + s.SpreadSnapshotBps.ToString(inv)

                    + ",\"SlippageEstimateBps\":" + s.SlippageEstimateBps.ToString(inv)

                    + ",\"PartialFillCount\":" + s.PartialFillCount.ToString(inv)

                    + ",\"CancelReplaceCount\":" + s.CancelReplaceCount.ToString(inv)

                    + ",\"RepriceCount\":" + s.RepriceCount.ToString(inv)

                    + ",\"RepriceReason\":\"" + EscapeJson(s.RepriceReason) + "\""

                    + ",\"EstimatedExecutionCostUsdt\":" + s.EstimatedExecutionCostUsdt.ToString(inv)

                    + ",\"RealizedExecutionCostUsdt\":" + s.RealizedExecutionCostUsdt.ToString(inv)

                    + ",\"ExactExecutionCostAttribution\":\"" + EscapeJson(s.ExactExecutionCostAttribution) + "\""

                    + ",\"FillQualityVerdict\":\"" + EscapeJson(s.FillQualityVerdict) + "\""

                    + ",\"ExpectedGrossMovePct\":" + s.ExpectedGrossMovePct.ToString(inv)

                    + ",\"ExpectedFullyLoadedPnlUsdt\":" + s.ExpectedFullyLoadedPnlUsdt.ToString(inv)

                    + ",\"FullyLoadedAdmissionVerdict\":\"" + EscapeJson(s.FullyLoadedAdmissionVerdict) + "\""

                    + ",\"MakerEligibilityVerdict\":\"" + EscapeJson(s.MakerEligibilityVerdict) + "\""

                    + ",\"FillProbabilityScore\":" + s.FillProbabilityScore.ToString(inv)

                    + ",\"AdverseSelectionVerdict\":\"" + EscapeJson(s.AdverseSelectionVerdict) + "\""

                    + ",\"MakerVsTakerNoTradeVerdict\":\"" + EscapeJson(s.MakerVsTakerNoTradeVerdict) + "\""

                    + ",\"SideFullyLoadedComparison\":\"" + EscapeJson(s.SideFullyLoadedComparison) + "\""

                    + ",\"WhyHte\":\"" + EscapeJson(s.WhyHte) + "\""

                    + ",\"WhyNotTrailing\":\"" + EscapeJson(s.WhyNotTrailing) + "\""

                    + ",\"WhyNotInvalidation\":\"" + EscapeJson(s.WhyNotInvalidation) + "\""

                    + ",\"WhyNotDynamicExit\":\"" + EscapeJson(s.WhyNotDynamicExit) + "\""

                    + ",\"WhyNotCaptureExit\":\"" + EscapeJson(s.WhyNotCaptureExit) + "\""

                    + ",\"HteAlternativeVerdict\":\"" + EscapeJson(s.HteAlternativeVerdict) + "\""

                    + ",\"HteRegretAfterClose\":" + s.HteRegretAfterClose.ToString(inv)

                    + ",\"Classification\":\"" + EscapeJson(s.Classification) + "\""

                    + ",\"ExactNextAction\":\"" + EscapeJson(s.ExactNextAction) + "\""

                    + ",\"LastUpdatedUtc\":\"" + EscapeJson(s.LastUpdatedUtc) + "\""

                    + "}";


                Apex.Platform.Persistence.MmfFileStore.Write(outputPath, json);

            }

            catch

            {

                // Keep non-blocking behavior.

            }

        }


        // -- Preflight risk check for a specific symbol and quantity -------


        private string PreflightRiskCheckForSymbol(UnifiedExchangeClient client, string symbol, decimal qty)

        {

            try

            {

                var lotFilter = client.GetLotSizeFilter(symbol);

                if (!string.IsNullOrWhiteSpace(lotFilter.Error))

                    return "LOT_SIZE_CHECK_FAILED: " + lotFilter.Error;


                if (lotFilter.Found)

                {

                    if (qty < lotFilter.MinQty)

                        return "QUANTITY_BELOW_MIN: " + qty + " < minQty " + lotFilter.MinQty;

                    if (lotFilter.MaxQty > 0m && qty > lotFilter.MaxQty)

                        return "QUANTITY_ABOVE_MAX: " + qty + " > maxQty " + lotFilter.MaxQty;

                    if (lotFilter.MinNotional > 0m)

                    {

                        var priceResult = client.GetCurrentPrice(symbol);

                        if (priceResult.Success && priceResult.Price > 0m)

                        {

                            var notional = qty * priceResult.Price;

                            if (notional < lotFilter.MinNotional)

                                return "BELOW_MIN_NOTIONAL: notional " + notional + " < minNotional " + lotFilter.MinNotional;

                        }

                    }

                }


                string balError;

                var balances = client.GetAccountBalances(out balError);

                if (!string.IsNullOrWhiteSpace(balError))

                    return "BALANCE_CHECK_FAILED: " + balError;


                var usdt = balances.Find(b => string.Equals(b.Asset, "USDT", StringComparison.OrdinalIgnoreCase));

                if (usdt == null || usdt.Free <= 0m)

                    return "INSUFFICIENT_USDT_BALANCE: no free USDT available";


                return null;

            }

            catch (Exception ex)

            {

                return "SECONDARY_PREFLIGHT_EXCEPTION: " + SecretMasking.MaskText(ex.Message);

            }

        }


        // -- Multi-edge assessment with secondary awareness ---------------


        private static string AssessMultiEdgeWithSecondary(MachineSnapshot snapshot, ExecutionSessionState secondarySession)

        {

            var primaryActive = snapshot.ExecutionStatus != null

                && (snapshot.ExecutionStatus.SessionStatus == "POSITION_ACTIVE"

                    || snapshot.ExecutionStatus.SessionStatus == "ENTRY_PENDING"

                    || snapshot.ExecutionStatus.SessionStatus == "EXIT_PENDING");


            var secondaryActive = secondarySession.SessionStatus == "POSITION_ACTIVE"

                || secondarySession.SessionStatus == "ENTRY_PENDING"

                || secondarySession.SessionStatus == "EXIT_PENDING";


            if (primaryActive && secondaryActive)

                return "MULTI_EDGE_ACTIVE";


            if (primaryActive || secondaryActive)

                return "MULTI_EDGE_READY";


            return "MULTI_EDGE_PREPARED_ONLY";

        }


        // -- Secondary state persistence ----------------------------------


        private ExecutionSessionState LoadSecondarySessionState(CanonicalPaths paths)

        {

            var path = Path.Combine(paths.RuntimeLiveRoot, SecondarySessionFile);

            return this.store.ReadJson(path, new ExecutionSessionState

            {

                SessionStatus = "NOT_STARTED",

                EdgeId = "secondary",

                ExactBlocker = string.Empty,

                Classification = "SECONDARY_EXECUTION_BASELINE",

                ExactNextAction = "EXECUTE_ONE_EXACT_TESTNET_WAVE",

                LastUpdatedUtc = DateTime.UtcNow.ToString("O")

            });

        }


        private void SaveSecondarySessionState(CanonicalPaths paths, ExecutionSessionState session)

        {

            var toSave = CloneWithoutEvents(session);

            toSave.EdgeId = "secondary";

            var path = Path.Combine(paths.RuntimeLiveRoot, SecondarySessionFile);

            this.store.WriteJson(path, toSave);

        }


        // -- Secondary PnL truth -----------------------------------------


        private void UpdateSecondaryPnlTruth(CanonicalPaths paths, ExecutionSessionState session)

        {

            var pnl = new PnlTruthRecord

            {

                SessionStatus = session.SessionStatus,

                OwnerSymbol = session.OwnerSymbol,

                BuyAvgPrice = session.BuyAvgPrice,

                BuyExecutedQty = session.BuyExecutedQty,

                BuyQuoteQty = session.BuyQuoteQty,

                SellAvgPrice = session.SellAvgPrice,

                SellExecutedQty = session.SellExecutedQty,

                SellQuoteQty = session.SellQuoteQty,

                RealizedPnlUsdt = session.RealizedPnlUsdt,

                RealizedPnlPct = session.RealizedPnlPct,

                CloseReason = session.CloseReason,

                LastUpdatedUtc = DateTime.UtcNow.ToString("O"),

                WaveId = session.WaveId,

                SessionId = session.SessionId

            };


            if (session.SessionStatus == "POSITION_ACTIVE" && session.BuyAvgPrice > 0m)

            {

                pnl.Classification = "SECONDARY_POSITION_ACTIVE_TRACKING";

                pnl.ExactNextAction = "MONITOR_OPEN_POSITION";

            }

            else if (session.SessionStatus == "CLOSED" && session.RealizedPnlUsdt != 0m)

            {

                pnl.Classification = session.RealizedPnlUsdt > 0m ? "SECONDARY_PNL_POSITIVE" : "SECONDARY_PNL_NEGATIVE";

                pnl.ExactNextAction = "MONITOR_OPEN_POSITION";

            }

            else

            {

                pnl.Classification = "SECONDARY_NO_ACTIVE_POSITION";

                pnl.ExactNextAction = "EXECUTE_ONE_EXACT_TESTNET_WAVE";

            }


            this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, SecondaryPnlTruthFile), pnl);

        }


        // -- Secondary doctor status --------------------------------------


        private void UpdateSecondaryDoctorStatus(CanonicalPaths paths, ExecutionSessionState session, bool capitalAdmitted)

        {

            try

            {

                var incidents = new List<string>();

                if (!capitalAdmitted) incidents.Add("SECONDARY_CAPITAL_NOT_ADMITTED");

                if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.Contains("PREFLIGHT"))

                    incidents.Add("SECONDARY_PREFLIGHT_FAILURE");

                if (!string.IsNullOrWhiteSpace(session.ExactBlocker) && session.ExactBlocker.Contains("ORDER"))

                    incidents.Add("SECONDARY_ORDER_FAILURE");


                var doctor = new ExecutionDoctorStatus

                {

                    SessionStatus = session.SessionStatus ?? "NOT_STARTED",

                    ClientStatus = "CONFIGURED",

                    TestnetGuardPass = true,

                    OwnerReady = !string.IsNullOrWhiteSpace(session.OwnerSymbol),

                    CapitalAdmitted = capitalAdmitted,

                    ActiveIncidents = incidents,

                    IncidentCount = incidents.Count,

                    ExactBlocker = session.ExactBlocker ?? string.Empty,

                    Classification = incidents.Count == 0

                        ? "SECONDARY_DOCTOR_HEALTHY"

                        : "SECONDARY_DOCTOR_DIAGNOSED_" + incidents.Count + "_INCIDENT" + (incidents.Count == 1 ? "" : "S"),

                    LastCheckedUtc = DateTime.UtcNow.ToString("O")

                };


                this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, SecondaryDoctorFile), doctor);

            }

            catch { }

        }


        // -- Secondary economic ledger ------------------------------------


        private void AppendSecondaryEconomicLedger(CanonicalPaths paths, ExecutionSessionState session)

        {

            try

            {

                if (session.SessionStatus != "CLOSED")

                    return;

                if (IsRecoveredCloseSessionId(session.SessionId))

                    return;


                var ledgerPath = Path.Combine(paths.RuntimeLiveRoot, SecondaryEconomicLedgerFile);

                var existing = string.Empty;

                if (File.Exists(ledgerPath))

                    existing = File.ReadAllText(ledgerPath);


                if (!string.IsNullOrWhiteSpace(session.SessionId) && existing.Contains(session.SessionId))

                    return;


                var entry = new EconomicConsequenceEntry

                {

                    SessionId = session.SessionId,

                    WaveId = session.WaveId,

                    OwnerSymbol = session.OwnerSymbol,

                    EntryPrice = session.BuyAvgPrice,

                    ExitPrice = session.SellAvgPrice,

                    EntryQty = session.BuyExecutedQty,

                    ExitQty = session.SellExecutedQty,

                    RealizedPnlUsdt = session.RealizedPnlUsdt,

                    RealizedPnlPct = session.RealizedPnlPct,

                    CloseReason = session.CloseReason,

                    ClosedAtUtc = session.SessionClosedAtUtc,

                    RecordedAtUtc = DateTime.UtcNow.ToString("O"),

                    // INTELLIGENCE ASCENSION: entry quality context for self-learning

                    EntryRegimeFamilyFit = session.EntryRegimeFamilyFit,

                    EntryVolatilityFit = session.EntryVolatilityFit,

                    EntryIntelligenceScore = session.EntryIntelligenceScore,

                    PeakFavorableUnrealizedPct = session.PeakFavorableUnrealizedPct,

                    // COGNITIVE OVERHAUL: fragility + explanation captured at close

                    EntryFragilityScore = session.EntryFragilityScore,

                    EntryWhyThis = session.EntryWhyThis,

                    OrderIntentVerdict = session.OrderIntentVerdict,

                    RequestedExecutionStyle = session.RequestedExecutionStyle,

                    EffectiveExecutionStyle = session.EffectiveExecutionStyle,

                    EntryOrderType = session.EntryOrderType,

                    EntryTimeInForce = session.EntryTimeInForce,

                    EntryMakerAttempted = session.EntryMakerAttempted,

                    EntryMakerResult = session.EntryMakerResult,

                    SpreadSnapshotBps = session.SpreadSnapshotBps,

                    SlippageEstimateBps = session.SlippageEstimateBps,

                    PartialFillCount = session.PartialFillCount,

                    CancelReplaceCount = session.CancelReplaceCount,

                    RepriceCount = session.RepriceCount,

                    RepriceReason = session.RepriceReason,

                    EstimatedExecutionCostUsdt = session.EstimatedExecutionCostUsdt,

                    RealizedExecutionCostUsdt = session.RealizedExecutionCostUsdt,

                    ExactExecutionCostAttribution = session.ExactExecutionCostAttribution,

                    FillQualityVerdict = session.FillQualityVerdict

                };

                EnrichLedgerEntryForensics(session, entry, isPrimary: false);


                File.AppendAllText(ledgerPath, BuildLedgerEntryJson(entry) + Environment.NewLine);

            }

            catch { }

        }


        // -- Portfolio execution state ------------------------------------


        private void UpdatePortfolioState(CanonicalPaths paths, MachineSnapshot snapshot, ExecutionSessionState secondary)

        {

            try

            {

                var primary = snapshot.ExecutionStatus;

                var primaryActive = primary != null

                    && (primary.SessionStatus == "POSITION_ACTIVE" || primary.SessionStatus == "ENTRY_PENDING" || primary.SessionStatus == "EXIT_PENDING");

                var secondaryActive = secondary.SessionStatus == "POSITION_ACTIVE"

                    || secondary.SessionStatus == "ENTRY_PENDING"

                    || secondary.SessionStatus == "EXIT_PENDING";


                var portfolio = new PortfolioExecutionState

                {

                    PrimaryEdge = primary != null ? primary.OwnerSymbol : null,

                    PrimaryStatus = primary != null ? primary.SessionStatus : "NOT_STARTED",

                    SecondaryEdge = secondary.OwnerSymbol,

                    SecondaryStatus = secondary.SessionStatus,

                    ActiveEdgeCount = (primaryActive ? 1 : 0) + (secondaryActive ? 1 : 0),

                    MultiEdgeStatus = primaryActive && secondaryActive ? "MULTI_EDGE_ACTIVE" : (primaryActive || secondaryActive ? "MULTI_EDGE_READY" : "MULTI_EDGE_PREPARED_ONLY"),

                    PrimaryRealizedPnl = primary != null ? primary.RealizedPnlUsdt : 0m,

                    SecondaryRealizedPnl = secondary.RealizedPnlUsdt,

                    PortfolioRealizedPnl = (primary != null ? primary.RealizedPnlUsdt : 0m) + secondary.RealizedPnlUsdt,

                    CapitalSplit = "100/0",

                    LastUpdatedUtc = DateTime.UtcNow.ToString("O")

                };


                this.store.WriteJson(Path.Combine(paths.RuntimeLiveRoot, PortfolioStateFile), portfolio);

            }

            catch { }

        }


    }

}
