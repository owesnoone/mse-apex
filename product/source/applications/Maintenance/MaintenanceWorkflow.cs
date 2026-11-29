using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Platform.DiskLayout;

namespace Maintenance
{
    public sealed class MaintenanceWorkflow
    {
        private readonly CanonicalLayoutService layoutService;

        public MaintenanceWorkflow(CanonicalLayoutService layoutService)
        {
            this.layoutService = layoutService;
        }

        public OperationReport DeleteForbiddenRoots(CanonicalPaths paths, AllowlistPolicy allowlist, bool execute)
        {
            var report = new OperationReport
            {
                Success = true,
                Summary = execute ? "forbidden-root cleanup executed" : "forbidden-root cleanup planned"
            };

            foreach (var root in this.layoutService.EnumerateForbiddenRoots(paths, allowlist))
            {
                report.Steps.Add((execute ? "delete " : "would delete ") + root);
                if (!execute)
                {
                    continue;
                }

                try
                {
                    if (Directory.Exists(root))
                    {
                        Directory.Delete(root, true);
                    }
                    else if (File.Exists(root))
                    {
                        File.Delete(root);
                    }
                }
                catch (Exception ex)
                {
                    report.Success = false;
                    report.Violations.Add(ex.Message);
                }
            }

            return report;
        }

        public OperationReport PruneRuntime(CanonicalPaths paths)
        {
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                return this.PruneRuntime(paths, new RetentionPolicy { MaxLogFilesPerChannel = 1000, MaxProofFiles = 1000, MaxReportFiles = 1000, MaxReplaySnapshots = 1000, MaxDiscoverySnapshots = 1000, MaxTmpEntries = 1000 });
            }
            return this.PruneRuntime(paths, new RetentionPolicy { MaxLogFilesPerChannel = 3, MaxProofFiles = 16, MaxReportFiles = 8, MaxReplaySnapshots = 2, MaxDiscoverySnapshots = 7, MaxTmpEntries = 16 });
        }

        public OperationReport PruneRuntime(CanonicalPaths paths, RetentionPolicy policy)
        {
            var report = new OperationReport
            {
                Success = true,
                Summary = "runtime retention applied"
            };

            Prune(paths.RuntimeLiveRoot, new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SYSTEM_STATE.json",
                "SYSTEM_EVENTS.jsonl",
                "SYSTEM_INCIDENTS.json",
                "SYSTEM_REPORT.md",
                "next_action.json",
                "strategic_state.json",
                "post_deletion_trust_state.json",
                "current_owner.json",
                "current_tier_state.json",
                "service_state.json",
                "firewall_state.json",
                "machine_verdict.json",
                "autonomy_status.json",
                "scm_privilege.json",
                "canonical_service.json",
                "last_operation_report.json",
                "last_service_operation.json",
                "install_service_operation.json",
                "start_service_operation.json",
                "stop_service_operation.json",
                "uninstall_service_operation.json",
                "live_topology.json",
                "self_heal_state.json",
                "retention_state.json",
                "live_update_state.json",
                "execution_session_state.json",
                "execution_session_state.secondary.json",
                "owner_continuity.txt",
                "execution_client_state.json",
                "simulated_exchange.json",
                "live_execution_doctor_status.json",
                "live_execution_doctor_status.secondary.json",
                "testnet_execution_pnl_state.json",
                "testnet_execution_pnl_state.secondary.json",
                "live_economic_consequence_ledger.jsonl",
                "live_economic_consequence_ledger.secondary.jsonl",
                "portfolio_execution_state.json",
                "pnl_truth.json",
                "telegram_send_state.json",
                "external_integration_state.json",
                "total_system_audit_state.json",
                "domination_baseline_event.json",
                "owner_monetization_state.json",
                "first_real_market_session_court.json",
                "final_first_real_session_freeze.json",
                "post_first_session_go_no_go.json",
                "session_economics_cockpit.json",
                "session_execution_governor_status.json",
                "session_telegram_operations_state.json",
                "session_telegram_parity.json",
                "live_telegram_parity_state.json",
                "telegram_live_operations_state.json",
                "first_market_session_state.json",
                "session_operator_parity.json",
                "session_operator_operations_state.json",
                "session_money_truth_state.json",
                "session_opportunity_ledger.jsonl",
                "session_order_lifecycle_ledger.jsonl",
                "session_interruption_recovery_ledger.jsonl",
                "session_contradiction_state.json",
                "session_closeout_report.json",
                "live_operator_parity_state.json",
                "live_contradiction_state.json",
                "execution_session_state.last_closed.json",
                "execution_session_state.secondary.last_closed.json",
                "last_closed_persist_trace.log",
                "execution_session_writer_trace.jsonl",
                "execution_session_writer_authority.json",
                "policy_maturity_state.json",
                "ui_minimal_projection.json",
                "execution_session_state.classification.bundle.json",
                "execution_session_state.factory_debug.bundle.json",
                "execution_session_state.large_debug.bundle.json",
                "deploy_last.log",
                "deploy_status.json",
                "balance_debug.txt",
                "live_opportunity_ledger.jsonl",
                "live_order_ledger.jsonl",
                "runtime_policy_state.json",
                "network_diagnostics.log",
                "network_optimization_report.md",
                "alpha_vs_execution_report.md",
                "alpha_strengthening_analysis.md",
                "goal_diagnostic_anomalies.md",
                "anomalies_resolution_proof.md",
                "realized_slippage.json",
                // Written daily by Run-DailyConvergence.ps1 (APEX-ConvergenceDaemon scheduled task) --
                // added 2026-07-18 (second-round audit): missing from this allowlist meant it was deleted
                // a few minutes after every daily run, before anyone downstream could read "today's"
                // file at this path -- the same missing-allowlist-entry bug class as simulated_exchange.json
                // earlier today. Archived daily copies under runtime/logs/convergence/ were unaffected
                // (different directory, not covered by this prune call).
                "convergence_daily.md",
                // Written every live decision cycle by FastLoopOrchestrator.ExecuteEdgeLibraryOrders
                // (runtime/live/<mode>/edge_library_execution_state.json -- the live service's OWN
                // EdgeLibrary paper-track ledger, via EdgeLedger.Save) -- added 2026-07-18 (third-round
                // audit): missing from this allowlist meant it was deleted by the very next PruneRuntime
                // sweep after every write, since EdgeLedger.Save releases the file handle immediately and
                // this loop runs on the same cadence as the write. Confirmed live: circuit_breaker_state_
                // live_edgelib.json (a sibling file written moments later in the same code path) was
                // present and fresh, but this file was completely absent from runtime/live/mainnet_paper/
                // despite the live cycle reaching and executing EdgeLedger.Save every tick -- the exact
                // same missing-allowlist-entry bug class as simulated_exchange.json and convergence_daily.md.
                "edge_library_execution_state.json",
                // Appended by ExecuteEdgeLibraryOrders via EdgeLedger.AppendFillEvent -- the ONLY
                // persistent record of maker-entry fill vs cancel (simulated_exchange.json is ephemeral).
                // Added 2026-07-20 with the fill-rate telemetry itself, deliberately allowlisted in the
                // same change so it never joins the long list of files this prune silently deleted before
                // anyone noticed they were on no allowlist.
                "el_fill_events.jsonl",
                // Appended by ExecuteEdgeLibraryOrders via EdgeLedger.AppendClosedTrade -- the tamper-evident,
                // hash-chained per-trade audit log (entry/exit price, realized PnL, close reason). Same
                // missing-allowlist-entry bug class as every entry above, found 2026-07-30: confirmed live
                // that AppendClosedTrade itself works correctly (a direct call created the file immediately),
                // but 6 real mainnet closes over several hours left zero trace of it in runtime/live/mainnet
                // -- the very next PruneRuntime sweep after each write deleted it before anyone could read it,
                // identical to the edge_library_execution_state.json bug two entries above. This was the
                // ONLY durable source of real per-trade economics (win rate, bps/trade, stop-vs-hold-vs-
                // trailing split) on live money; it was silently discarding every one.
                "closed_trades.jsonl",
                // The operator's mainnet burn-in ARM FILE (contains the I_ACCEPT_REAL_MONEY_RISK token).
                // Same missing-allowlist bug class as every entry above -- found LIVE 2026-07-22: the
                // operator armed real-money burn-in, started the services, and the very first PruneRuntime
                // cycle DELETED the arm file, so the burn-in silently never armed. A deliberate real-money
                // authorization must survive the prune; disarming has to be an explicit operator delete,
                // never a retention side effect. This is the highest-consequence instance of this bug class
                // yet -- it silently keeps real money from trading when the operator intends it to.
                "MAINNET_BURN_IN_ARMED.json",
                // Written by `operator.exe telegram-snapshot` (EdgeLibraryTelegramSnapshotBuilder.cs) --
                // the ONE file the reworked Telegram Mini App (product/source/applications/TelegramMiniApp/)
                // fetches to show real data. Added 2026-07-18 (fifth-round audit): caught live while
                // manually verifying the Mini App renders correctly -- the file was confirmed written, then
                // vanished within the same second (before it could even be copied out for a browser test),
                // deleted by the live service's own concurrent PruneRuntime cycle. Same missing-allowlist-
                // entry bug class as the four prior instances today; this one directly undermined the
                // day's own Telegram/Mini-App rework.
                "telegram_snapshot.json",
                // The following 12 were added 2026-07-18 (fifth-round audit) via a systematic sweep --
                // rather than keep finding this bug class one file at a time, every literal filename
                // combined with RuntimeLiveRoot anywhere in product/source was extracted and diffed
                // against this allowlist. All 12 are written by classes already implicated in the prior
                // five instances (AutonomyCoordinator.cs, MachineTruthService.cs,
                // FastLoopOrchestrator.*.cs, Program.cs's publish-current path) -- almost certainly the
                // same silent-deletion pattern, not individually root-caused one by one, but added on the
                // same "written by live/active code, absent from this list = probable bug" evidence
                // standard as the confirmed instances above.
                "entry_denials.jsonl",
                "final_ideality_state.json",
                "first_live_day_freeze.json",
                "first_live_day_operating_court.json",
                "hang_diag.log",
                "last_publish_result.json",
                "live_money_truth_state.json",
                "live_trade_analytics.jsonl",
                "money_proof_state.json",
                "operator_live_operations_state.json",
                "post_live_day_next_step.json"
            }, new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                // Directory-level allowlist (new parameter, added 2026-07-18): Prune()'s subdirectory loop
                // previously had NO allowlist mechanism at all -- every subdirectory under RuntimeLiveRoot
                // was deleted unconditionally on every sweep. Caught live: telemetry_capture/ (written by
                // LiveServiceHost's 30-second market-telemetry loop, TelemetryCaptureService.cs -- one
                // real .jsonl file per day meant to accumulate across the whole day) was being wiped
                // wholesale every cycle since the feature was first built, worse than any single-file
                // instance since it destroyed an entire accumulating directory, not one file.
                "telemetry_capture",
                // Added 2026-07-19: archive directory for edge_library_execution_state.json's
                // pre-honest-fill-check history (see repository guidelines "Fixed 2026-07-19: EL_ENTRY orders
                // recorded as open paper positions on mere placement"). Same failure shape as
                // telemetry_capture above -- a subdirectory created directly under RuntimeLiveRoot would
                // otherwise be silently wiped whole by the very next retention sweep, exactly the
                // missing-allowlist-entry bug class this whole allowlist exists to prevent.
                "archive_pending_fill_bug_2026-07-19"
            }, report);
            Prune(Path.Combine(paths.RuntimeLogsRoot, "launcher"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "current.log", "previous.log", "error.log" }, report);
            Prune(Path.Combine(paths.RuntimeLogsRoot, "operator"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "current.log", "previous.log", "error.log" }, report);
            Prune(Path.Combine(paths.RuntimeLogsRoot, "services"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "prod.log", "live.log", "current.log", "previous.log", "error.log" }, report);
            Prune(paths.RuntimeProofsRoot, new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "execution_refinement_proof.md",
                "service_root_firewall.json",
                "owner_court_proof.json",
                "successor_court_proof.json",
                "capital_gate_proof.json",
                "whole_market_domination_contract.json",
                "owner_surface_money_truth_contract.json",
                "owner_exploitation_law_contract.json",
                "owner_exploitation_contract.json",
                "successor_factory_industrialization_contract.json",
                "successor_factory_contract.json",
                "second_owner_admission_court.json",
                "multi_edge_capital_legality_contract.json",
                "capital_empire_state_machine.json",
                "capital_empire_admission_contract.json",
                "multi_edge_legality_contract.json",
                "capital_ascension_contract.json",
                "permanent_single_owner_law_contract.json",
                "final_strategic_capital_contract.json",
                "anti_zombie_continuity_contract.json",
                "anti_zombie_local_maxima_contract.json",
                "rebuilt_capability_inventory_contract.json",
                "source_runtime_convergence_contract.json",
                "source_authority_contract.json",
                "source_publish_parity_contract.json",
                "live_binary_parity_contract.json",
                "publish_pipeline_court.json",
                "service_authored_capital_truth_contract.json",
                "stale_overwrite_death_contract.json",
                "live_money_printer_finality_contract.json",
                "final_constraint_death_contract.json",
                "validation_freshness_contract.json",
                "finality_coherence_contract.json",
                "steady_state_next_action_contract.json",
                "hard_single_owner_forever_contract.json",
                "no_regression_finality_contract.json",
                "forever_247_operation_contract.json",
                "live_money_printer_final_seal_contract.json",
                "telegram_truth_contract.json",
                "user_facing_coherence_contract.json",
                "proof_supremacy_contract.json",
                "forever_audit_contract.json",
                "anti_regression_contract.json",
                "operator_dominion_contract.json",
                "long_run_self_rule_contract.json",
                "total_system_contract.json",
                "master_baseline_contract.json",
                "secret_vault_final_contract.json",
                "binance_readiness_final_contract.json",
                "telegram_readiness_final_contract.json",
                "deployment_closure_final_contract.json",
                "next_action_unity_contract.json",
                "owner_monetization_reality_contract.json",
                "owner_monetization_contract.json",
                "live_pnl_contract.json",
                "execution_quality_contract.json",
                "owner_decay_contract.json",
                "damage_containment_contract.json",
                "exploitation_pacing_contract.json",
                "money_engine_contract.json",
                "proof_audit_dominion_final_contract.json",
                "forever_law_final_contract.json",
                "total_system_final_court_contract.json",
                "master_endgame_contract.json",                 "master_final_baseline_contract.json",
                 "secret_vault_realization_contract.json",
                 "binance_testnet_contract.json",
                 "telegram_delivery_contract.json",
                 "deployment_body_contract.json",
                 "routing_law_contract.json",
                 "testnet_execution_contract.json",
                 "monetization_external_contract.json",
                 "final_master_truth_contract.json",
                 "execution_baseline_contract.json",
                 "scm_cutover_contract.json",
                 "live_body_convergence_contract.json",
                 "service_topology_closure_contract.json",
                 "binance_testnet_execution_contract.json",
                 "telegram_delivery_real_contract.json",
                 "external_owner_monetization_contract.json",
                 "total_system_ascension_contract.json",
                 "final_end_to_end_contract.json",
                 "execution_master_baseline_contract.json",
                 "external_secret_final_contract.json",
                 "post_testnet_truth_contract.json",
                 "portfolio_ascension_contract.json",
                 "second_owner_multi_edge_final_contract.json",
                 "forever_law_max_contract.json",
                 "final_master_full_contract.json",
                "findom_baseline_contract.json",
                "findom_real_secret_finality_contract.json",
                "findom_routing_finality_contract.json",
                "findom_live_convergence_contract.json",
                "findom_stable_testnet_loop_contract.json",
                "findom_execution_quality_contract.json",
                "findom_owner_monetization_contract.json",
                "findom_second_owner_contract.json",
                "findom_multi_edge_contract.json",
                "findom_telegram_analytics_contract.json",
                "findom_operator_dominion_contract.json",
                "findom_mainnet_ready_contract.json",
                "findom_forever_law_contract.json",
                "findom_total_truth_unity_contract.json",
                "findom_total_court_contract.json",
                "findom_final_omega_freeze_contract.json",
                "domclosure_baseline_contract.json",
                "domclosure_real_secret_finality_contract.json",
                "domclosure_routing_finality_contract.json",
                "domclosure_live_convergence_contract.json",
                "domclosure_stable_testnet_loop_contract.json",
                "domclosure_execution_quality_contract.json",
                "domclosure_owner_monetization_contract.json",
                "domclosure_second_owner_contract.json",
                "domclosure_multi_edge_contract.json",
                "domclosure_telegram_analytics_contract.json",
                "domclosure_operator_dominion_contract.json",
                "domclosure_mainnet_ready_contract.json",
                "domclosure_forever_law_contract.json",
                "domclosure_total_truth_unity_contract.json",
                "domclosure_total_court_contract.json",
                "domclosure_final_omega_freeze_contract.json",
                "totalasc_baseline_contract.json",
                "totalasc_real_secret_finality_contract.json",
                "totalasc_routing_finality_contract.json",
                "totalasc_live_convergence_contract.json",
                "totalasc_stable_testnet_loop_contract.json",
                "totalasc_execution_quality_contract.json",
                "totalasc_owner_monetization_contract.json",
                "totalasc_second_owner_contract.json",
                "totalasc_multi_edge_contract.json",
                "totalasc_telegram_analytics_contract.json",
                "totalasc_operator_dominion_contract.json",
                "totalasc_mainnet_ready_contract.json",
                "totalasc_forever_law_contract.json",
                "totalasc_total_truth_unity_contract.json",
                "totalasc_total_court_contract.json",
                "totalasc_final_omega_freeze_contract.json",
                "universaldom_baseline_contract.json",
                "universaldom_real_secret_finality_contract.json",
                "universaldom_routing_finality_contract.json",
                "universaldom_live_convergence_contract.json",
                "universaldom_stable_testnet_loop_contract.json",
                "universaldom_execution_quality_contract.json",
                "universaldom_owner_monetization_contract.json",
                "universaldom_second_owner_contract.json",
                "universaldom_multi_edge_contract.json",
                "universaldom_telegram_analytics_contract.json",
                "universaldom_operator_dominion_contract.json",
                "universaldom_mainnet_ready_contract.json",
                "universaldom_forever_law_contract.json",
                "universaldom_total_truth_unity_contract.json",
                "universaldom_total_court_contract.json",
                "universaldom_final_omega_freeze_contract.json",
                "finalmaster_baseline_contract.json",
                "finalmaster_real_secret_finality_contract.json",
                "finalmaster_routing_finality_contract.json",
                "finalmaster_live_convergence_contract.json",
                "finalmaster_stable_testnet_loop_contract.json",
                "finalmaster_execution_quality_contract.json",
                "finalmaster_owner_monetization_contract.json",
                "finalmaster_second_owner_contract.json",
                "finalmaster_multi_edge_contract.json",
                "finalmaster_telegram_analytics_contract.json",
                "finalmaster_operator_dominion_contract.json",
                "finalmaster_mainnet_ready_contract.json",
                "finalmaster_forever_law_contract.json",
                "finalmaster_total_truth_unity_contract.json",
                "finalmaster_total_court_contract.json",
                "finalmaster_final_omega_freeze_contract.json",
                "practicalmaster_baseline_contract.json",
                "practicalmaster_real_secret_finality_contract.json",
                "practicalmaster_routing_finality_contract.json",
                "practicalmaster_live_convergence_contract.json",
                "practicalmaster_stable_testnet_loop_contract.json",
                "practicalmaster_execution_quality_contract.json",
                "practicalmaster_owner_monetization_contract.json",
                "practicalmaster_second_owner_contract.json",
                "practicalmaster_multi_edge_contract.json",
                "practicalmaster_telegram_analytics_contract.json",
                "practicalmaster_operator_dominion_contract.json",
                "practicalmaster_mainnet_ready_contract.json",
                "practicalmaster_forever_law_contract.json",
                "practicalmaster_total_truth_unity_contract.json",
                "practicalmaster_total_court_contract.json",
                "practicalmaster_final_omega_freeze_contract.json",
                "externalunlock_baseline_contract.json",
                "externalunlock_real_secret_finality_contract.json",
                "externalunlock_routing_finality_contract.json",
                "externalunlock_live_convergence_contract.json",
                "externalunlock_stable_testnet_loop_contract.json",
                "externalunlock_execution_quality_contract.json",
                "externalunlock_owner_monetization_contract.json",
                "externalunlock_second_owner_contract.json",
                "externalunlock_multi_edge_contract.json",
                "externalunlock_telegram_analytics_contract.json",
                "externalunlock_operator_dominion_contract.json",
                "externalunlock_mainnet_ready_contract.json",
                "externalunlock_forever_law_contract.json",
                "externalunlock_total_truth_unity_contract.json",
                "externalunlock_total_court_contract.json",
                "externalunlock_final_omega_freeze_contract.json",
                "lastgatemaster_baseline_contract.json",
                "lastgatemaster_real_secret_finality_contract.json",
                "lastgatemaster_routing_finality_contract.json",
                "lastgatemaster_live_convergence_contract.json",
                "lastgatemaster_stable_testnet_loop_contract.json",
                "lastgatemaster_execution_quality_contract.json",
                "lastgatemaster_owner_monetization_contract.json",
                "lastgatemaster_second_owner_contract.json",
                "lastgatemaster_multi_edge_contract.json",
                "lastgatemaster_telegram_analytics_contract.json",
                "lastgatemaster_operator_dominion_contract.json",
                "lastgatemaster_mainnet_ready_contract.json",
                "lastgatemaster_forever_law_contract.json",
                "lastgatemaster_total_truth_unity_contract.json",
                "lastgatemaster_total_court_contract.json",
                "lastgatemaster_final_omega_freeze_contract.json",
                "scmdominion_baseline_contract.json",
                "scmdominion_scm_ownership_contract.json",
                "scmdominion_service_topology_contract.json",
                "scmdominion_live_convergence_contract.json",
                "scmdominion_elevation_eradication_contract.json",
                "scmdominion_stable_testnet_loop_contract.json",
                "scmdominion_real_secret_finality_contract.json",
                "scmdominion_routing_finality_contract.json",
                "scmdominion_execution_quality_contract.json",
                "scmdominion_telegram_analytics_contract.json",
                "scmdominion_operator_dominion_contract.json",
                "scmdominion_mainnet_ready_contract.json",
                "scmdominion_forever_law_contract.json",
                "scmdominion_total_truth_unity_contract.json",
                "scmdominion_second_owner_contract.json",
                "scmdominion_multi_edge_contract.json",
                "scmdominion_total_court_contract.json",
                "scmdominion_final_omega_freeze_contract.json",
                "externalascension_baseline_contract.json",
                "externalascension_real_secret_finality_contract.json",
                "externalascension_routing_finality_contract.json",
                "externalascension_execution_quality_contract.json",
                "externalascension_telegram_analytics_contract.json",
                "externalascension_operator_dominion_contract.json",
                "externalascension_second_owner_contract.json",
                "externalascension_multi_edge_capital_contract.json",
                "externalascension_mainnet_ready_contract.json",
                "externalascension_forever_law_contract.json",
                "externalascension_total_truth_unity_contract.json",
                "externalascension_total_court_contract.json",
                "externalascension_final_omega_freeze_contract.json",
                "realworldascension_baseline_contract.json",
                "realworldascension_real_secret_finality_contract.json",
                "realworldascension_routing_finality_contract.json",
                "realworldascension_execution_quality_contract.json",
                "realworldascension_telegram_analytics_contract.json",
                "realworldascension_operator_dominion_contract.json",
                "realworldascension_second_owner_contract.json",
                "realworldascension_multi_edge_capital_contract.json",
                "realworldascension_mainnet_ready_contract.json",
                "realworldascension_forever_law_contract.json",
                "realworldascension_total_truth_unity_contract.json",
                "realworldascension_total_court_contract.json",
                "realworldascension_final_omega_freeze_contract.json",
                "groundtruthcensus_total_baseline_contract.json",
                "groundtruthcensus_repository_shape_contract.json",
                "groundtruthcensus_subsystem_contract.json",
                "groundtruthcensus_coin_symbol_contract.json",
                "groundtruthcensus_discovery_edge_contract.json",
                "groundtruthcensus_external_reality_contract.json",
                "groundtruthcensus_operator_experience_contract.json",
                "groundtruthcensus_telegram_experience_contract.json",
                "groundtruthcensus_court_law_contract.json",
                "groundtruthcensus_ideal_model_contract.json",
                "groundtruthcensus_gap_map_contract.json",
                "groundtruthcensus_completion_action_contract.json",
                "groundtruthcensus_final_total_court_contract.json",
                "groundtruthcensus_final_omega_freeze_contract.json",
                "finalownerunlock_baseline_contract.json",
                "finalownerunlock_real_secret_finality_contract.json",
                "finalownerunlock_real_routing_finality_contract.json",
                "finalownerunlock_real_binance_execution_contract.json",
                "finalownerunlock_real_telegram_analytics_contract.json",
                "finalownerunlock_execution_quality_final_court_contract.json",
                "finalownerunlock_second_owner_final_court_contract.json",
                "finalownerunlock_multi_edge_capital_final_court_contract.json",
                "finalownerunlock_mainnet_ready_final_court_contract.json",
                "finalownerunlock_forever_law_preservation_contract.json",
                "finalownerunlock_total_truth_unity_final_court_contract.json",
                "finalownerunlock_total_ten_out_of_ten_final_court_contract.json",
                "finalownerunlock_final_omega_freeze_contract.json",
                "owneractivation_baseline_refreeze_contract.json",
                "owneractivation_owner_material_state_contract.json",
                "owneractivation_owner_material_validation_contract.json",
                "owneractivation_activation_ready_contract.json",
                "owneractivation_real_binance_activation_contract.json",
                "owneractivation_real_telegram_activation_contract.json",
                "owneractivation_real_route_activation_contract.json",
                "owneractivation_execution_quality_final_court_contract.json",
                "owneractivation_second_owner_final_court_contract.json",
                "owneractivation_multi_edge_final_court_contract.json",
                "owneractivation_mainnet_ready_final_court_contract.json",
                "owneractivation_total_truth_unity_final_court_contract.json",
                "owneractivation_total_ten_out_of_ten_final_court_contract.json",
                "owneractivation_final_omega_freeze_contract.json",
                "liveburnin_baseline_refreeze_contract.json",
                "liveburnin_live_activation_stability_contract.json",
                "liveburnin_real_binance_burn_in_contract.json",
                "liveburnin_real_telegram_persistence_contract.json",
                "liveburnin_operator_live_dominion_contract.json",
                "liveburnin_execution_quality_final_court_contract.json",
                "liveburnin_second_owner_final_court_contract.json",
                "liveburnin_multi_edge_capital_final_court_contract.json",
                "liveburnin_mainnet_promotion_final_court_contract.json",
                "liveburnin_forever_law_preservation_contract.json",
                "liveburnin_total_truth_unity_final_court_contract.json",
                "liveburnin_total_ten_out_of_ten_final_court_contract.json",
                "liveburnin_final_absolute_freeze_contract.json",
                "sovereign24h_baseline_refreeze_contract.json",
                "sovereign24h_orchestration_contract.json",
                "sovereign24h_restart_resilience_contract.json",
                "sovereign24h_binance_sovereign_stability_contract.json",
                "sovereign24h_telegram_continuity_contract.json",
                "sovereign24h_operator_sovereign_dominion_contract.json",
                "sovereign24h_execution_quality_sovereign_court_contract.json",
                "sovereign24h_second_owner_rejudgment_contract.json",
                "sovereign24h_multi_edge_rejudgment_contract.json",
                "sovereign24h_mainnet_promotion_rejudgment_contract.json",
                "sovereign24h_forever_law_preservation_contract.json",
                "sovereign24h_total_truth_unity_final_court_contract.json",
                "sovereign24h_total_ten_out_of_ten_final_court_contract.json",
                "sovereign24h_final_absolute_dominion_freeze_contract.json",
                "sevenday_baseline_refreeze_contract.json",
                "sevenday_orchestration_contract.json",
                "sevenday_daily_boundary_resilience_contract.json",
                "sevenday_restart_resume_immunity_contract.json",
                "sevenday_binance_weekly_stability_contract.json",
                "sevenday_telegram_weekly_continuity_contract.json",
                "sevenday_operator_weekly_dominion_contract.json",
                "sevenday_execution_quality_weekly_court_contract.json",
                "sevenday_second_owner_weekly_rejudgment_contract.json",
                "sevenday_multi_edge_weekly_rejudgment_contract.json",
                "sevenday_mainnet_weekly_promotion_contract.json",
                "sevenday_forever_law_preservation_contract.json",
                "sevenday_total_truth_unity_weekly_court_contract.json",
                "sevenday_total_ten_out_of_ten_final_court_contract.json",
                "sevenday_final_weekly_absolute_dominion_freeze_contract.json",
                "thirtyday_baseline_refreeze_contract.json",
                "thirtyday_orchestration_contract.json",
                "thirtyday_boundary_resilience_contract.json",
                "thirtyday_restart_resume_immunity_contract.json",
                "thirtyday_binance_monthly_stability_contract.json",
                "thirtyday_telegram_monthly_continuity_contract.json",
                "thirtyday_operator_monthly_dominion_contract.json",
                "thirtyday_execution_quality_monthly_court_contract.json",
                "thirtyday_second_owner_monthly_rejudgment_contract.json",
                "thirtyday_multi_edge_monthly_rejudgment_contract.json",
                "thirtyday_fleet_governance_monthly_contract.json",
                "thirtyday_capital_scaling_monthly_contract.json",
                "thirtyday_mainnet_monthly_promotion_contract.json",
                "thirtyday_forever_law_preservation_contract.json",
                "thirtyday_total_truth_unity_monthly_court_contract.json",
                "thirtyday_total_ten_out_of_ten_final_court_contract.json",
                "thirtyday_final_monthly_absolute_dominion_freeze_contract.json",
                "ninetyday_baseline_refreeze_contract.json",
                "ninetyday_orchestration_contract.json",
                "ninetyday_boundary_resilience_contract.json",
                "ninetyday_restart_resume_immunity_contract.json",
                "ninetyday_binance_quarterly_stability_contract.json",
                "ninetyday_telegram_quarterly_continuity_contract.json",
                "ninetyday_operator_quarterly_dominion_contract.json",
                "ninetyday_execution_quality_quarterly_court_contract.json",
                "ninetyday_second_owner_quarterly_rejudgment_contract.json",
                "ninetyday_multi_edge_quarterly_rejudgment_contract.json",
                "ninetyday_fleet_governance_quarterly_contract.json",
                "ninetyday_capital_scaling_quarterly_contract.json",
                "ninetyday_self_governance_quarterly_contract.json",
                "ninetyday_mainnet_quarterly_promotion_contract.json",
                "ninetyday_forever_law_preservation_contract.json",
                "ninetyday_total_truth_unity_quarterly_court_contract.json",
                "ninetyday_total_ten_out_of_ten_final_court_contract.json",
                "ninetyday_final_quarterly_absolute_dominion_freeze_contract.json",
                "rc_baseline_refreeze_contract.json",
                "rc_reality_overlay_full_max_contract.json",
                "rc_owner_material_state_full_max_contract.json",
                "rc_owner_material_validation_full_max_contract.json",
                "rc_real_24h_timer_run_orchestration_contract.json",
                "rc_real_binance_execution_full_max_contract.json",
                "rc_real_telegram_live_full_max_contract.json",
                "rc_heartbeat_timer_proof_full_max_contract.json",
                "rc_interruption_resume_resilience_full_max_contract.json",
                "rc_real_first_24h_final_court_contract.json",
                "rc_post_24h_ideal_gap_map_contract.json",
                "rc_final_reality_corrected_omega_freeze_contract.json",
                "rl_baseline_refreeze_contract.json",
                "rl_owner_onboarding_absolute_contract.json",
                "rl_owner_material_validation_contract.json",
                "rl_one_button_ladder_entrypoint_contract.json",
                "rl_real_24h_orchestration_contract.json",
                "rl_real_7d_continuation_contract.json",
                "rl_real_30d_continuation_contract.json",
                "rl_real_90d_continuation_contract.json",
                "rl_long_horizon_execution_dominion_contract.json",
                "rl_long_horizon_telegram_dominion_contract.json",
                "rl_long_horizon_operator_dominion_contract.json",
                "rl_long_horizon_portfolio_capital_selfgov_contract.json",
                "rl_post_horizon_gap_map_contract.json",
                "rl_absolute_ideal_final_court_contract.json",
                "rl_final_absolute_ideal_freeze_contract.json",
                "ro_baseline_refreeze_contract.json",
                "ro_owner_onboarding_absolute_contract.json",
                "ro_owner_material_validation_contract.json",
                "ro_one_button_ladder_entrypoint_contract.json",
                "ro_real_24h_orchestration_contract.json",
                "ro_real_7d_continuation_contract.json",
                "ro_real_30d_continuation_contract.json",
                "ro_real_90d_continuation_contract.json",
                "ro_long_horizon_execution_dominion_contract.json",
                "ro_long_horizon_telegram_dominion_contract.json",
                "ro_long_horizon_operator_dominion_contract.json",
                "ro_long_horizon_portfolio_capital_selfgov_contract.json",
                "ro_post_horizon_gap_map_contract.json",
                "ro_absolute_ideal_final_court_contract.json",
                "ro_final_absolute_ideal_freeze_contract.json",
                "sw_total_superwave_baseline_refreeze_contract.json",
                "sw_owner_onboarding_absolute_contract.json",
                "sw_owner_material_validation_contract.json",
                "sw_one_button_real_ladder_contract.json",
                "sw_real_horizon_clock_contract.json",
                "sw_discovery_intelligence_dominion_contract.json",
                "sw_execution_quality_dominion_contract.json",
                "sw_telegram_final_product_contract.json",
                "sw_operator_final_product_contract.json",
                "sw_board_coverage_active_set_truth_contract.json",
                "sw_second_owner_multi_edge_law_contract.json",
                "sw_fleet_governance_contract.json",
                "sw_capital_scaling_contract.json",
                "sw_self_governance_contract.json",
                "sw_raw_money_prep_contract.json",
                "sw_file_runtime_proof_hygiene_contract.json",
                "sw_total_truth_unity_contract.json",
                "sw_absolute_ideal_final_court_contract.json",
                "sw_final_absolute_ideal_freeze_contract.json",
                "sw_total_superwave_baseline_refreeze_contract.json",
                "sw_owner_onboarding_absolute_contract.json",
                "sw_owner_material_validation_contract.json",
                "sw_one_button_real_ladder_contract.json",
                "sw_real_horizon_clock_contract.json",
                "sw_discovery_intelligence_dominion_contract.json",
                "sw_execution_quality_dominion_contract.json",
                "sw_telegram_final_product_contract.json",
                "sw_operator_final_product_contract.json",
                "sw_board_coverage_active_set_truth_contract.json",
                "sw_second_owner_multi_edge_law_contract.json",
                "sw_fleet_governance_contract.json",
                "sw_capital_scaling_contract.json",
                "sw_self_governance_contract.json",
                "sw_raw_money_prep_contract.json",
                "sw_file_runtime_proof_hygiene_contract.json",
                "sw_total_truth_unity_contract.json",
                "sw_absolute_ideal_final_court_contract.json",
                "sw_final_absolute_ideal_freeze_contract.json",
                "tw_total_war_baseline_refreeze_contract.json",
                "tw_owner_onboarding_absolute_contract.json",
                "tw_owner_material_validation_contract.json",
                "tw_one_button_real_ladder_contract.json",
                "tw_real_horizon_clock_contract.json",
                "tw_discovery_intelligence_dominion_contract.json",
                "tw_execution_quality_dominion_contract.json",
                "tw_telegram_final_product_contract.json",
                "tw_operator_final_product_contract.json",
                "tw_board_coverage_active_set_truth_contract.json",
                "tw_second_owner_multi_edge_law_contract.json",
                "tw_fleet_governance_contract.json",
                "tw_capital_scaling_contract.json",
                "tw_self_governance_contract.json",
                "tw_raw_money_prep_contract.json",
                "tw_file_runtime_proof_hygiene_contract.json",
                "tw_total_truth_unity_contract.json",
                "tw_absolute_ideal_final_court_contract.json",
                "tw_final_absolute_ideal_freeze_contract.json",
                "ut_total_ultra_baseline_refreeze_contract.json",
                "ut_total_current_state_transparency_contract.json",
                "ut_decision_transparency_contract.json",
                "ut_discovery_edge_analytics_contract.json",
                "ut_execution_materialization_analytics_contract.json",
                "ut_economics_money_pnl_analytics_contract.json",
                "ut_portfolio_analytics_contract.json",
                "ut_capital_analytics_contract.json",
                "ut_self_governance_analytics_contract.json",
                "ut_runtime_ladder_time_continuity_analytics_contract.json",
                "ut_telegram_final_product_contract.json",
                "ut_operator_final_product_contract.json",
                "ut_board_coverage_active_set_truth_contract.json",
                "ut_file_runtime_proof_hygiene_contract.json",
                "ut_launcher_service_packaging_coherence_contract.json",
                "ut_total_truth_unity_supercourt_contract.json",
                "ut_absolute_ideal_supercourt_contract.json",
                "ut_final_absolute_freeze_contract.json",
                "op_baseline_refreeze_contract.json",
                "op_total_current_state_transparency_contract.json",
                "op_decision_transparency_contract.json",
                "op_discovery_edge_analytics_contract.json",
                "op_execution_materialization_analytics_contract.json",
                "op_economics_money_pnl_analytics_contract.json",
                "op_portfolio_analytics_contract.json",
                "op_capital_analytics_contract.json",
                "op_self_governance_analytics_contract.json",
                "op_runtime_ladder_continuity_analytics_contract.json",
                "op_telegram_final_product_contract.json",
                "op_operator_final_product_contract.json",
                "op_board_coverage_active_set_truth_contract.json",
                "op_file_runtime_proof_hygiene_contract.json",
                "op_launcher_service_packaging_coherence_contract.json",
                "op_total_truth_unity_supercourt_contract.json",
                "op_absolute_ideal_supercourt_contract.json",
                "op_final_absolute_freeze_contract.json",
                "gd_baseline_refreeze_contract.json",
                "gd_total_current_state_transparency_contract.json",
                "gd_decision_transparency_contract.json",
                "gd_discovery_edge_panopticon_contract.json",
                "gd_execution_materialization_panopticon_contract.json",
                "gd_economic_intelligence_contract.json",
                "gd_portfolio_intelligence_contract.json",
                "gd_capital_intelligence_contract.json",
                "gd_self_governance_intelligence_contract.json",
                "gd_runtime_ladder_continuity_panopticon_contract.json",
                "gd_telegram_product_dominion_contract.json",
                "gd_operator_product_dominion_contract.json",
                "gd_board_coverage_active_set_truth_contract.json",
                "gd_file_runtime_proof_hygiene_contract.json",
                "gd_launcher_service_packaging_coherence_contract.json",
                "gd_contradiction_supersystem_contract.json",
                "gd_total_truth_unity_supercourt_contract.json",
                "gd_absolute_ideal_supercourt_contract.json",
                "gd_final_absolute_freeze_contract.json",
                "omr_baseline_refreeze_contract.json",
                "omr_external_root_discovery_contract.json",
                "omr_filename_alias_resolution_contract.json",
                "omr_binance_testnet_validation_contract.json",
                "omr_telegram_bot_validation_contract.json",
                "omr_routing_validation_contract.json",
                "omr_owner_material_canonicalization_contract.json",
                "omr_owner_doctor_product_contract.json",
                "omr_owner_blocker_stack_contract.json",
                "omr_ladder_owner_readiness_gate_contract.json",
                "omr_real_testnet_launch_precheck_contract.json",
                "omr_telegram_operator_visibility_contract.json",
                "omr_no_secret_leak_contract.json",
                "omr_legacy_compatibility_contract.json",
                "omr_final_owner_resolution_freeze_contract.json",
                "rltl_baseline_refreeze_contract.json",
                "rltl_owner_launch_transition_contract.json",
                "rltl_launch_doctor_contract.json",
                "rltl_testnet_precheck_contract.json",
                "rltl_24h_ladder_state_machine_contract.json",
                "rltl_live_heartbeat_dominion_contract.json",
                "rltl_live_execution_dominion_contract.json",
                "rltl_live_economic_honesty_contract.json",
                "rltl_telegram_live_product_contract.json",
                "rltl_operator_live_product_contract.json",
                "rltl_interruption_recovery_contract.json",
                "rltl_24h_live_dominion_court_contract.json",
                "rltl_post24h_next_step_logic_contract.json",
                "rltl_final_real24h_freeze_contract.json",
                "rltl_broad_validation_contract.json",
                "fre_baseline_refreeze_contract.json",
                "fre_live_opportunity_ledger_contract.json",
                "fre_live_order_ledger_contract.json",
                "fre_live_execution_doctor_contract.json",
                "fre_live_economic_consequence_contract.json",
                "fre_live_money_truth_contract.json",
                "fre_telegram_live_operations_contract.json",
                "fre_operator_live_operations_contract.json",
                "fre_telegram_operator_parity_contract.json",
                "fre_interruption_recovery_os_contract.json",
                "fre_live_contradiction_system_contract.json",
                "fre_first_live_day_court_contract.json",
                "fre_post_day_next_step_contract.json",
                "fre_final_first_live_day_freeze_contract.json",
                "fre_broad_validation_contract.json",
                "missing_layer_court.json",
                "false_green_rejection_court.json",
                "surface_completeness_court.json",
                "contract_policy_completeness_court.json",
                "test_completeness_court.json",
                "command_completeness_court.json",
                "post_deletion_trust_pack.json",
                "final_rebuild_closure_pack.json",
                "disk_ownership_proof.json",
                "validation_summary.json",
                "autonomy_status.json",
                "scm_privilege_contract.json",
                "canonical_service_contract.json",
                "live_service_topology.json",
                "zero_touch_operation.json",
                "self_heal_law.json",
                "self_truth_law.json",
                "retention_law.json",
                "live_update_law.json",
                "control_plane_law.json",
                "publish_verification.json",
                "multi_edge_product_domination_proof.json",
                "edge_strength_analytics.json",
                "intelligence_ascension_proof.json",
                "frms_baseline_refreeze_contract.json",
                "frms_session_opportunity_system_contract.json",
                "frms_session_order_lifecycle_contract.json",
                "frms_session_execution_governor_contract.json",
                "frms_session_economics_system_contract.json",
                "frms_session_money_truth_contract.json",
                "frms_session_telegram_operations_contract.json",
                "frms_session_operator_operations_contract.json",
                "frms_session_parity_contract.json",
                "frms_session_interruption_recovery_contract.json",
                "frms_session_contradiction_system_contract.json",
                "frms_session_closeout_system_contract.json",
                "frms_first_real_market_session_court_contract.json",
                "frms_post_first_session_go_no_go_governor_contract.json",
                "frms_final_first_real_session_freeze_contract.json",
                "frms_broad_validation_contract.json",
                "go_live_baseline_contract.json",
                "real_secret_go_live_contract.json",
                "routing_go_live_contract.json",
                "binance_go_live_contract.json",
                "telegram_go_live_contract.json",
                "external_monetization_go_live_contract.json",
                "post_go_live_truth_contract.json",
                "final_go_live_proof_court_contract.json",
                "final_go_live_freeze_contract.json",
                "operational_baseline_contract.json",
                "operator_runbook_contract.json",
                "real_secret_operational_contract.json",
                "routing_activation_contract.json",
                "binance_execution_contract.json",
                "telegram_telemetry_contract.json",
                "owner_execution_classification_contract.json",
                "short_repeatability_contract.json",
                "post_execution_truth_contract.json",
                "final_testnet_operation_court_contract.json",
                "final_testnet_operation_freeze_contract.json",
                "testnet_baseline_contract.json",
                "external_credential_reality_contract.json",
                "routing_law_final_contract.json",
                "final_testnet_ascension_contract.json",
                "final_testnet_freeze_contract.json",
                "live_proof_baseline_contract.json",
                "real_contact_baseline_contract.json",
                "real_secret_contract.json",
                "real_secret_insertion_contract.json",
                "routing_binding_contract.json",
                "binance_live_contact_contract.json",
                "telegram_live_contact_contract.json",
                "external_monetization_proof_contract.json",
                "post_proof_truth_contract.json",
                "final_first_live_proof_court_contract.json",
                "final_live_proof_freeze_contract.json",
                "perfect_trades_victory_report.md"
            }, report);
            Prune(paths.RuntimeReportsRoot, new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "current_acceptance.md",
                "current_discovery.md",
                "current_owner_court.md",
                "current_capital.md",
                "current_domination.md",
                "current_rebuild_audit.md",
                "current_health.md",
                "current_operation_report.md",
                "current_service_operation.md",
                "current_install_service_operation.md",
                "current_start_service_operation.md",
                "current_stop_service_operation.md",
                "current_uninstall_service_operation.md",
                "current_scm_privilege.md",
                "current_canonical_service.md",
                "current_operation_report.md",
                "current_service_topology.md",
                "current_zero_touch.md",
                "current_self_heal.md",
                "current_self_truth.md",
                "current_retention.md",
                "current_live_update.md",
                "current_control_plane.md",
                "current_autonomy.md",
                "current_multi_edge_product_domination.md",
                "current_monetization.md",
                "current_external_integration.md",
                "current_total_system_audit.md",
                "first_market_session_state.md",
                "session_execution_governor_status.md",
                "session_economics_cockpit.md",
                "session_money_truth_state.md",
                "session_contradiction_state.md",
                "session_closeout_report.md",
                "first_real_market_session_court.md",
                "current_first_real_market_session.md"
            }, report);
            Prune(paths.RuntimeExportsRoot, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PROJECT_TREE.txt", "FILE_COUNT_SUMMARY.json", "TOP_OFFENDER_SUMMARY.json", "FULL_DISK_SUMMARY.json", "MACHINE_STATUS.md" }, report);
            Prune(Path.Combine(paths.RuntimeReplayRoot, "current"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "trades.csv", "equity.csv", "metrics.json", "summary.md" }, report);
            Prune(Path.Combine(paths.RuntimeReplayRoot, "baseline"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "golden_reference.json" }, report);
            Prune(paths.RuntimeDiscoveryRoot, new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "universe.json",
                "branch_factory_state.json",
                "candidate_queue.json",
                "predator_court.json",
                "tier_list.json",
                "successor_court.json",
                "owner_or_no_owner_verdict.json"
            }, report);
            PruneOverflow(paths.RuntimeTmpRoot, policy.MaxTmpEntries, report);
            PruneRepoRootArtifacts(paths, report);
            return report;
        }

        private static void PruneRepoRootArtifacts(CanonicalPaths paths, OperationReport report)
        {
            string repoRoot = paths != null && !string.IsNullOrWhiteSpace(paths.ProductRoot)
                ? Path.GetDirectoryName(paths.ProductRoot)
                : string.Empty;
            if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
            {
                return;
            }

            string buildArchiveRoot = Path.Combine(paths.ArchivesRoot, "build");
            string validationArchiveRoot = Path.Combine(paths.ArchivesRoot, "validation");
            Directory.CreateDirectory(buildArchiveRoot);
            Directory.CreateDirectory(validationArchiveRoot);

            ArchiveRootPattern(repoRoot, buildArchiveRoot, "build_*.txt", report);
            ArchiveRootPattern(repoRoot, buildArchiveRoot, "build_*.md", report);
            ArchiveRootPattern(repoRoot, buildArchiveRoot, "*.old", report);
            ArchiveRootPattern(repoRoot, buildArchiveRoot, "publish_log.txt", report);
            ArchiveRootPattern(repoRoot, buildArchiveRoot, "*_output.txt", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "val_*.txt", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "val_*.md", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "tasklist_validation*.txt", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "*_REPORT.md", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "*_SUMMARY.md", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "*_VERDICT.md", report);
            ArchiveRootPattern(repoRoot, validationArchiveRoot, "*.tmp", report);
        }

        private static void ArchiveRootPattern(string repoRoot, string archiveRoot, string pattern, OperationReport report)
        {
            foreach (var file in Directory.GetFiles(repoRoot, pattern, SearchOption.TopDirectoryOnly))
            {
                try
                {
                    string destination = Path.Combine(archiveRoot, Path.GetFileName(file));
                    if (File.Exists(destination))
                    {
                        destination = Path.Combine(
                            archiveRoot,
                            Path.GetFileNameWithoutExtension(file)
                            + "_"
                            + DateTime.UtcNow.ToString("yyyyMMddHHmmss")
                            + Path.GetExtension(file));
                    }

                    File.Move(file, destination);
                    report.Steps.Add("archived " + file + " -> " + destination);
                }
                catch (Exception ex)
                {
                    report.Success = false;
                    report.Violations.Add(ex.Message);
                }
            }
        }

        private static void Prune(string root, HashSet<string> allowlist, OperationReport report)
        {
            Prune(root, allowlist, null, report);
        }

        // directoryAllowlist (added 2026-07-18, fifth-round audit): the file-level allowlist above had
        // five real, silent-data-loss instances found today (simulated_exchange.json,
        // convergence_daily.md, edge_library_execution_state.json, telegram_snapshot.json, plus this
        // fix's own trigger) -- but subdirectories under `root` had NO allowlist mechanism at ALL: every
        // call site's directory loop below deleted every subdirectory unconditionally, every single
        // sweep. Caught live: `runtime/live/<mode>/telemetry_capture/` (LiveServiceHost's 30-second
        // market-telemetry snapshot loop, TelemetryCaptureService.cs, one real .jsonl file per day meant
        // to accumulate across the whole day) was being wiped wholesale on every retention cycle since
        // whenever that feature was first built -- worse than the five file-level instances, since it
        // destroyed an entire accumulating directory, not one file. directoryAllowlist defaults to null
        // (existing behavior, all other Prune() call sites: RuntimeLogsRoot/launcher/operator/services,
        // RuntimeProofsRoot, etc. genuinely do want every subdirectory swept, e.g. timestamped snapshot
        // dirs) -- only RuntimeLiveRoot's own call passes one.
        private static void Prune(string root, HashSet<string> allowlist, HashSet<string> directoryAllowlist, OperationReport report)
        {
            if (!Directory.Exists(root))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(root))
            {
                var name = Path.GetFileName(file);
                if (!allowlist.Contains(name))
                {
                    if (TryDeleteFile(file, report))
                    {
                        report.Steps.Add("pruned " + file);
                    }
                }
            }

            foreach (var directory in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(directory);
                if (directoryAllowlist != null && directoryAllowlist.Contains(name))
                {
                    continue;
                }
                if (TryDeleteDirectory(directory, report))
                {
                    report.Steps.Add("pruned " + directory);
                }
            }
        }

        private static bool TryDeleteFile(string path, OperationReport report)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (IOException ex)
            {
                report.Steps.Add("skipped locked file " + path + " :: " + ex.Message);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                report.Steps.Add("skipped inaccessible file " + path + " :: " + ex.Message);
                return false;
            }
        }

        private static bool TryDeleteDirectory(string path, OperationReport report)
        {
            try
            {
                Directory.Delete(path, true);
                return true;
            }
            catch (IOException ex)
            {
                report.Steps.Add("skipped locked directory " + path + " :: " + ex.Message);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                report.Steps.Add("skipped inaccessible directory " + path + " :: " + ex.Message);
                return false;
            }
        }

        private static void PruneOverflow(string root, int maxEntries, OperationReport report)
        {
            if (!Directory.Exists(root))
            {
                return;
            }

            var entries = Directory.GetFileSystemEntries(root)
                .Select(path => new FileSystemInfoWrapper(path))
                .OrderByDescending(item => item.LastWriteTimeUtc)
                .ToList();

            for (var index = maxEntries; index < entries.Count; index++)
            {
                entries[index].Delete();
                report.Steps.Add("pruned " + entries[index].FullName);
            }
        }

        private sealed class FileSystemInfoWrapper
        {
            public FileSystemInfoWrapper(string path)
            {
                this.FullName = path;
                this.LastWriteTimeUtc = Directory.Exists(path)
                    ? Directory.GetLastWriteTimeUtc(path)
                    : File.GetLastWriteTimeUtc(path);
            }

            public string FullName { get; private set; }

            public DateTime LastWriteTimeUtc { get; private set; }

            public void Delete()
            {
                if (Directory.Exists(this.FullName))
                {
                    Directory.Delete(this.FullName, true);
                }
                else if (File.Exists(this.FullName))
                {
                    File.Delete(this.FullName);
                }
            }
        }
    }
}
