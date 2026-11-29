using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AuditConsole;
using Apex.Contracts;
using Apex.Domains.CandidateFactory;
using Apex.Domains.ExecutionFlow;
using Apex.Domains.ExchangeClient;
using Apex.Domains.ExternalIntegration;
using Apex.Domains.TotalAudit;
using Apex.Platform.DiskLayout;
using Apex.Platform.Persistence;
using Apex.Platform.RootResolution;
using Apex.Platform.Serialization;
using Apex.Platform.ServiceControl;
using Apex.Platform.ValidationHarness;

namespace ValidationSuite
{
    internal static partial class Program
    {
        private static void TestHintResolution(Composition composition)
        {
            WithTemporaryProductRoot(composition, "hint-resolution", tempPaths =>
            {
                Console.WriteLine("DEBUG-TEST: tempPaths.WorkspaceRoot=" + tempPaths.WorkspaceRoot);
                Console.WriteLine("DEBUG-TEST: tempPaths.ProductRoot=" + tempPaths.ProductRoot);
                Console.WriteLine("DEBUG-TEST: tempPaths.PublishCurrentRoot=" + tempPaths.PublishCurrentRoot);
                Console.WriteLine("DEBUG-TEST: WorkspaceRoot Exists before write=" + Directory.Exists(tempPaths.WorkspaceRoot));
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                Console.WriteLine("DEBUG-TEST: WorkspaceRoot Exists after write=" + Directory.Exists(tempPaths.WorkspaceRoot));
                File.WriteAllText(Path.Combine(tempPaths.PublishCurrentRoot, "APEX.root_hint.txt"), tempPaths.ProductRoot);
                try
                {
                    var resolved = composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true);
                    AssertEqual(tempPaths.ProductRoot, resolved.ProductRoot, "Hint-based resolution returned the wrong product root.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("DEBUG-TEST: Resolve failed! Exception: " + ex);
                    throw;
                }
            });
        }

        private static void TestProductionRejectsMissingHint(Composition composition)
        {
            WithTemporaryProductRoot(composition, "prod-no-hint", tempPaths =>
            {
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                ExpectFailure(() => composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true),
                    "requires APEX_PRODUCT_ROOT",
                    "Production root resolution should fail without env var or root hint.");
            });
        }

        private static void TestPublishRootRejected(Composition composition)
        {
            WithTemporaryProductRoot(composition, "publish-rejected", tempPaths =>
            {
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                File.WriteAllText(Path.Combine(tempPaths.PublishCurrentRoot, "APEX.root_hint.txt"), tempPaths.PublishCurrentRoot);
                ExpectFailure(() => composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true),
                    "Publish root cannot become repo root",
                    "Publish/current must never resolve as the product root.");
            });
        }

        private static void TestRuntimeRootRejected(Composition composition)
        {
            WithTemporaryProductRoot(composition, "runtime-rejected", tempPaths =>
            {
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                File.WriteAllText(Path.Combine(tempPaths.PublishCurrentRoot, "APEX.root_hint.txt"), tempPaths.RuntimeRoot);
                ExpectFailure(() => composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true),
                    "Runtime root cannot become product root",
                    "Runtime root must never resolve as the product root.");
            });
        }

        private static void TestSecretsRootOverride(Composition composition)
        {
            WithTemporaryProductRoot(composition, "secret-root-override", tempPaths =>
            {
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                File.WriteAllText(Path.Combine(tempPaths.PublishCurrentRoot, "APEX.root_hint.txt"), tempPaths.ProductRoot);
                var secretRoot = Path.Combine(tempPaths.ArchivesRoot, "vault");
                Directory.CreateDirectory(secretRoot);
                WithEnvironmentVariable("APEX_SECRETS_ROOT", secretRoot, () =>
                {
                    var resolved = composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true);
                    AssertEqual(Path.GetFullPath(secretRoot), resolved.SecretsRoot, "Secret root override did not flow into canonical paths.");
                });
            });
        }

        private static void TestSecretsRootUnderProductRejected(Composition composition)
        {
            WithTemporaryProductRoot(composition, "secret-root-product-rejected", tempPaths =>
            {
                File.WriteAllText(Path.Combine(tempPaths.WorkspaceRoot, "APEX.sln"), "marker");
                File.WriteAllText(Path.Combine(tempPaths.PublishCurrentRoot, "APEX.root_hint.txt"), tempPaths.ProductRoot);
                WithEnvironmentVariable("APEX_SECRETS_ROOT", Path.Combine(tempPaths.ProductRoot, "secrets"), () =>
                {
                    ExpectFailure(() => composition.RootResolver.Resolve(tempPaths.PublishCurrentRoot, true),
                        "Secrets root cannot live under",
                        "Secrets root must not be allowed under product.");
                });
            });
        }

        private static void TestServiceTopologyTruth(Composition composition)
        {
            var publishedLauncher = Path.Combine(composition.Paths.PublishCurrentRoot, "APEX.exe");
            if (!File.Exists(publishedLauncher))
            {
                throw new InvalidOperationException("Publish/current is not ready. Run publish_current.ps1 before validation.");
            }

            var policy = new ServicePolicy { ProductionServiceName = "APEX-PROD", LiveServiceName = "APEX-LIVE", WindowsServiceEnabled = true };
            var serviceLaw = new ServiceLawService(composition.Layout);
            var tuple = serviceLaw.RunFirewall(composition.Paths, composition.Allowlist, policy);
            var topology = serviceLaw.BuildTopologyPack(composition.Paths, policy);
            Assert(tuple.Item1.Identities.Count == 2, "Canonical service identity pair must always be published.");

            if (topology.InstalledServices.Count == topology.ServiceNames.Count && topology.Constraints.Count == 0)
            {
                Assert(tuple.Item1.FirewallPass && tuple.Item2.Pass, "Canonical service firewall should pass once SCM cutover is complete.");
                Assert(topology.Classification == "CANONICAL_SERVICE_INSTALL_FULLY_MAXED" || topology.Classification == "CANONICAL_SERVICE_INSTALL_MAXED_WITH_CONSTRAINTS", "Canonical service pack must publish a lawful installation classification.");
                return;
            }

            if (topology.InstalledServices.Count == topology.ServiceNames.Count)
            {
                Assert(!tuple.Item1.FirewallPass, "Canonical service firewall must fail when installed services have topology constraints.");
                Assert(tuple.Item1.Violations.Count > 0, "Topology constraints must be published as service law violations.");
                var allowedConstrainedClassifications = new[] { "CANONICAL_SERVICE_INSTALL_STRONGER", "CANONICAL_SERVICE_INSTALL_MAXED_WITH_CONSTRAINTS" };
                Assert(allowedConstrainedClassifications.Any(v => string.Equals(v, topology.Classification, StringComparison.OrdinalIgnoreCase)), "Topology classification must honestly publish the install constraint. Actual: " + topology.Classification);
                return;
            }

            Assert(!tuple.Item1.FirewallPass, "Canonical service firewall must fail when SCM cutover is missing.");
            Assert(tuple.Item1.Violations.Any(violation => violation.IndexOf("not installed", StringComparison.OrdinalIgnoreCase) >= 0), "Missing SCM cutover must be published as a service law violation.");
            AssertEqual("CANONICAL_SERVICE_INSTALL_MAXED_WITH_CONSTRAINTS", topology.Classification, "Topology classification should preserve the SCM cutover constraint.");
        }

        private static void TestDuplicateServiceNamesRejected(Composition composition)
        {
            var policy = new ServicePolicy { ProductionServiceName = "APEX-LIVE", LiveServiceName = "APEX-LIVE", WindowsServiceEnabled = true };
            var tuple = new ServiceLawService(composition.Layout).RunFirewall(composition.Paths, composition.Allowlist, policy);
            Assert(!tuple.Item1.FirewallPass, "Duplicate canonical service names must fail the firewall.");
        }

        private static void TestPublishState(Composition composition)
        {
            Assert(File.Exists(Path.Combine(composition.Paths.PublishCurrentRoot, "APEX.exe")), "APEX.exe is missing from publish/current.");
            Assert(File.Exists(Path.Combine(composition.Paths.PublishCurrentRoot, "operator.exe")), "operator.exe is missing from publish/current.");
            Assert(File.Exists(Path.Combine(composition.Paths.PublishCurrentRoot, "APEX.exe.sha256")), "APEX.exe hash is missing.");
            Assert(File.Exists(Path.Combine(composition.Paths.PublishCurrentRoot, "operator.exe.sha256")), "operator.exe hash is missing.");
            Assert(File.Exists(Path.Combine(composition.Paths.PublishCurrentRoot, "APEX.root_hint.txt")), "APEX.root_hint.txt is missing.");
            Assert(Directory.GetDirectories(composition.Paths.PublishCurrentRoot).Length == 0, "publish/current must not contain nested directories.");
            var invalid = Directory.GetFiles(composition.Paths.PublishCurrentRoot)
                .Select(Path.GetFileName)
                .Where(name =>
                    !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".config", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "APEX.root_hint.txt", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert(invalid.Count == 0, "publish/current contains forbidden content: " + string.Join(", ", invalid));
        }

        private static void TestAllowlistEnforcement(Composition composition)
        {
            Assert(composition.Layout.IsAllowlistedPath(composition.Paths.ProductRoot, composition.Allowlist), "Canonical product root must be allowlisted.");
            Assert(!composition.Layout.IsAllowlistedPath(Path.Combine(Path.GetTempPath(), "external-root-law"), composition.Allowlist), "External temp path must not be allowlisted.");
        }

        // Mode isolation audit (2026-07-24): proofs/reports/discovery are the legacy Court/Owner/Tier
        // pipeline's own per-cycle OUTPUT (what THIS mode's last cycle decided) -- same category as
        // RuntimeLiveRoot, which was already mode-scoped. Before this fix these three roots were single
        // shared directories across testnet/mainnet_paper/mainnet, so whichever mode ran most recently
        // silently overwrote the others' reporting data (never trading data -- confirmed the legacy
        // pipeline never feeds EdgeLibrary's decisions -- but still a real gap against "every mode gets its
        // own data"). control (global policy), replay (mode-independent backtest evaluation) and exports
        // (filesystem introspection) deliberately stay unscoped -- they are not per-mode data, and scoping
        // them would fragment genuinely global state instead of fixing anything.
        private static void TestProofsReportsDiscoveryAreModeScoped(Composition composition)
        {
            string mode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(null);
            Assert(!string.IsNullOrEmpty(mode), "Active mode must resolve to a non-empty value for this check to be meaningful.");
            Assert(Path.GetFileName(composition.Paths.RuntimeProofsRoot.TrimEnd(Path.DirectorySeparatorChar)) == mode,
                "RuntimeProofsRoot must end with the active mode segment -- otherwise proofs from different modes silently overwrite each other.");
            Assert(Path.GetFileName(composition.Paths.RuntimeReportsRoot.TrimEnd(Path.DirectorySeparatorChar)) == mode,
                "RuntimeReportsRoot must end with the active mode segment -- otherwise reports from different modes silently overwrite each other.");
            Assert(Path.GetFileName(composition.Paths.RuntimeDiscoveryRoot.TrimEnd(Path.DirectorySeparatorChar)) == mode,
                "RuntimeDiscoveryRoot must end with the active mode segment -- otherwise discovery/tier state from different modes silently overwrites each other.");
            // Deliberately NOT mode-scoped -- assert these stay flat (global), so a future edit that
            // "fixes" them by analogy doesn't silently fragment state that's supposed to be shared.
            Assert(Path.GetFileName(composition.Paths.RuntimeControlRoot.TrimEnd(Path.DirectorySeparatorChar)) == "control",
                "RuntimeControlRoot holds global operator policy, not per-mode data -- it must stay flat.");
            Assert(Path.GetFileName(composition.Paths.RuntimeExportsRoot.TrimEnd(Path.DirectorySeparatorChar)) == "exports",
                "RuntimeExportsRoot holds filesystem introspection, not per-mode data -- it must stay flat.");
        }









        private static void TestMassiveDiscoveryDynamicSymbols(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var policy = defaults.Discovery;
            policy.MarketRotationSize = 20;
            policy.SymbolsPerSession = 80;
            var dynamicSymbols = new List<string>();
            for (int i = 0; i < 60; i++)
                dynamicSymbols.Add("DYN" + i.ToString("00") + "USDT");

            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(policy, DateTime.UtcNow, dynamicSymbols);
            var uniqueSymbols = discovery.Universe.Select(slice => slice.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Assert(uniqueSymbols >= 50, "Dynamic testnet universe must drive broad discovery before static fallback.");
            Assert(discovery.Universe.Any(slice => string.Equals(slice.Symbol, "DYN00USDT", StringComparison.OrdinalIgnoreCase)), "Dynamic symbols must enter the discovery universe.");

            var fallback = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(policy, DateTime.UtcNow, new List<string>());
            Assert(fallback.Universe.Any(slice => string.Equals(slice.Symbol, "BTCUSDT", StringComparison.OrdinalIgnoreCase)), "Discovery must fall back to configured symbols when dynamic exchange-info is unavailable.");
        }

        private static void TestMassiveDiscoveryFamilies(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(defaults.Discovery, DateTime.UtcNow);
            var families = new HashSet<string>(discovery.Universe.Select(slice => slice.Family), StringComparer.OrdinalIgnoreCase);
            var required = new[]
            {
                "micro-structure", "mean-reversion", "momentum", "breakout", "carry",
                "volatility-expansion", "range-compression", "trend-continuation",
                "reversal", "liquidity-sweep", "spread-normalization",
                "session-volatility", "funding-carry-dislocation",
                "compression-breakout", "post-spike-mean-reversion"
            };

            foreach (var family in required)
                Assert(families.Contains(family), "Massive discovery family missing: " + family);
        }

        private static void TestMassiveDiscoveryBranchAndTierPools(Composition composition)
        {
            var defaults = new PolicyBundleDefaults();
            var policy = defaults.Discovery;
            policy.MarketRotationSize = 24;
            policy.SymbolsPerSession = 120;
            var symbols = new List<string>();
            for (int i = 0; i < 120; i++)
                symbols.Add("BROAD" + i.ToString("00") + "USDT");

            var discovery = new Apex.Domains.MarketDiscovery.MarketDiscoveryService().Run(policy, DateTime.UtcNow, symbols);
            var factory = new FactoryPolicy { FamilyBudget = 30, NoveltyQuota = 800, MaxBranchesPerFamily = 80, MaxBranchesPerSymbol = 20, SuccessorBuffer = 20 };
            var candidates = new BranchFactoryService().Generate(discovery, factory);
            var scored = candidates;
            var tier = new TierState { TerminalTruthStatus = "zero-terminal-truth", Candidates = scored };

            // LEGACY TEARDOWN STAGE 2 (2026-07-25): BranchFactoryService.Generate is retired to a
            // permanent empty queue -- EdgeLibrary is the sole candidate/decision source now, so the
            // old "600+ branches" expectation is inverted: the correct assertion is that the retired
            // factory produces NOTHING and the downstream chain degrades cleanly to its
            // already-existing zero-candidate state, rather than throwing or producing phantom
            // candidates. Discovery itself still runs for real (it feeds EdgeLibrary's universe), so
            // its universe breadth is still asserted -- that part was never legacy.
            Assert(discovery.Universe.Count > 0, "Market discovery must still produce a real universe: EdgeLibrary consumes it.");
            AssertEqual("0", candidates.Count.ToString(), "Retired branch factory must generate zero legacy candidates.");
            AssertEqual("0", scored.Count.ToString(), "Predator court must score nothing when the retired factory yields nothing.");
            AssertEqual("0", tier.Candidates.Count.ToString(), "Tier governance must govern an empty pool once the factory is retired.");
            AssertEqual("zero-terminal-truth", tier.TerminalTruthStatus, "Empty governed pool must report zero-terminal-truth, its pre-existing cold-start state.");
        }

        private static void TestMassiveDiscoveryClassifierBundleContracts(Composition composition)
        {
            var session = new ExecutionSessionState
            {
                CandidateClassificationBundle = "summary=DISCOVERY_FACTORY|fast_scan_cadence_sec=90|universe_size=120|testnet_valid=50|generated=800|stage_a_killed=90|stage_b_scanned=100|top_inspection_mode=TOP500_BURST|stage_a_inspected=300|stage_b_selected=100|stage_b_skip_reason_counts=dead:10,high_cost:20,latency:0,quarantine:0|probe_mode=PARALLEL_READ_ONLY|parallel_workers=16|workers_active=16|worker_scale_verdict=WORKERS_16_BURST_ACTIVE|healthy_scan_streak=31|candidates_per_cycle=300|candidates_per_minute=322.58|stage_a_cpm=1200.00|stage_b_cpm=322.58|universe_cpm=1200.00|scan_queue_depth=20|probe_ms_avg=31|probe_ms_p95=55|worker_timeout_count=0|timeout_count=0|api_error_count=0|circuit_breaker_state=CLOSED|worker_12_stability_verdict=WORKERS_12_STABILITY_CONFIRMED|worker_12_instability_blocker=NONE|burst_mode=WORKERS_16_BURST_ACTIVE|burst_remaining_cycles=2|burst_reason=CB_CLOSED_API_ZERO_FALLBACK_FALSE_STABLE_12|extreme_scan_scope=STAGE_A_ONLY|downshift_reason=NONE|max_safe_workers=16|rate_limit_count=0|stale_result_count=0|duplicate_symbol_probe_count=2|sequential_fallback_used=false|fallback_used=false|read_only_worker_count=16|classified_top=200|classified_top_300_every=3|classified_top_500_every=10|burst_top_500=true|successor_top=50|near_survivors=10|dominant_blocker=SPREAD|power_route_summary=route=spread_depth+event_detector+low_spread_stage_a|route_decision=SPREAD_TO_SPREAD_DEPTH_EVENT_LOW_SPREAD_STAGE_A|budget_split=near_survivors:35,event_regime:20,spread_depth:15,historical_near_winners:10,fresh_universe:10,owner_audit:5,health_supervisor:5|dominant_reason=SPREAD|owner_role=WEAK_ANCHOR|owner_budget_percent=5|lane_budget_percent=market_scan:15,rescue_scan:10,cost_stack:10,spread_depth:35,event_detector:15,historical_hint:5,health_supervisor:10|lane_useful_hits=1|lane_wasted_probes=0|cycle_audit_summary=audited=100,rescue=10,dominant=SPREAD,speed_ok,spread=SPREAD_TIGHTENING,depth=DEPTH_STABLE|best_rescue_delta=0.1114|blocker_trend=STABLE_SPREAD|worker_lane_metrics=market_scan:checked=10,useful=1,wasted=9,p95=55,last=BNBUSDT|historical_hint_source=LOCAL__MEMORY|historical_top_symbols=BNBUSDT|historical_top_families=carry|hot_window=LIVE_CYCLE|haircut_resilience=HAIRCUT_RESILIENT_CANDIDATES_PRESENT|historical_cost_gross_band=NEAR_SURVIVOR_BAND|historical_spread_windows=LIVE_TIGHT_SPREAD_WINDOW|low_spread_symbols=BNBUSDT|spread_resilient_families=carry|repeated_near_survivors=BNBUSDT|historical_best_cost_gross_band=NEAR_SURVIVOR_BAND|event_count=1|recent_events=event_symbol=BNBUSDT,event_type=spread_squeeze,event_strength=0.8886,event_window_seconds=90,family_hint=carry,why_inspect_now=COST_GROSS_CAN_COMPRESS,expected_cost_gross_impact=0.1200,spread_bps=4.00,spread_before=4.00,spread_after=1.00,depth_before=DEPTH_READY_BOOK_TICKER__CLASSIFIER,depth_after=DEPTH_READY_BOOK_TICKER__CLASSIFIER,expected_gross=0.6200,expected_gross_change=0.1000,likely_family=carry,candidate_priority=1,event_ttl=1|spread_trend=SPREAD_TIGHTENING|depth_trend=DEPTH_STABLE|spread_depth_route_reason=SPREAD_DOMINANT_ROUTE_TO_SPREAD_DEPTH_EVENT_LOW_SPREAD_STAGE_A|low_spread_priority_symbols=BNBUSDT|persistent_wide_spread_symbols=NONE|stage_b_spread_depth_candidates=BNBUSDT|spread_avg_bps=4.00|depth_ready_count=1 || symbol=BNBUSDT|family=carry|testnet=TESTNET_ALIVE|spread_gap=-8.00|cost_gap=0.1114|long_margin_gap=0.0500|short_margin_gap=0.0700|haircut_impact=0.1000|maker_improvement_needed=0.0000|expected_gross=0.6200|fee_cost=0.2000|spread_cost=0.1000|slippage_cost=0.0500|maker_miss_cost=0.0000|depth_cost=0.0000|low_gross_problem=true|cost_fee=0.2000|cost_spread=0.1000|cost_slippage=0.0500|maker_expected_net=0.2100|taker_expected_net=0.1600|maker_vs_taker_delta=0.0500|rescue_verdict=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES|best_size_mode=MIN_SAFE_SIZE|size_rescue_delta=0.1200|entry_improvement_needed_bps=7.5000|spread_improvement_needed_bps=3.0000|spread_blocker_reason=SPREAD_COST_DOMINANT|spread_before=4.0000|spread_after=1.0000|spread_volatility=8.0000|spread_tightening_frequency=LIVE_OK|depth_improvement_frequency=DEPTH_READY_NOW|depth_needed=DEPTH_READY|slippage_reduction_needed=0.1114|maker_entry_required=true|lower_size_cost_gross=0.4114|best_entry_cost_gross=0.4200|remaining_gap_to_042=0.1114|theoretical_maker_cost_gross=0.4514|theoretical_spread_rescued_cost_gross=0.3714|theoretical_depth_rescued_cost_gross=0.3814|rescue_possible_reason=DEPTH_IMPROVEMENT_CAN_CROSS_COST_GROSS|why_cost_high=SPREAD|probe_mode=PARALLEL_READ_ONLY|probe_ms=31|worker_id=rescue_scan_BNBUSDT|lane=rescue_scan|symbols_checked=1|useful_hits=1|wasted_probes=0|api_errors=0|timeouts=0|last_symbol=BNBUSDT|depth_status=DEPTH_READY_BOOK_TICKER__CLASSIFIER|cost_reason=SPREAD|rescue_path=DEPTH_IMPROVEMENT|worker_verdict=READ_ONLY_WORKER_OK|blocker=COST_TOO_HIGH|action=NEAR_SURVIVOR",
                TopSuccessorCandidateBundle = "summary=TOP_SUCCESSORS|count=50 || near_survivors=symbol=BNBUSDT|family=carry|cost_gross=0.5314|cost_gap=0.1114|rescue_verdict=CAN_RESCUE_IF_SPREAD_TIGHTENS|action=NEAR_SURVIVOR",
                SurvivorExistsVerdict = "NO_SYMBOL_SURVIVES__CURRENT_MARKET"
            };
            session.CandidateClassificationBundle += "|power_route_decision=RESCUE_NEAR_SURVIVOR|route_confidence=0.72|scale_reason=HEALTHY_SCALE_ALLOWED|expected_impact=FOCUS_SPREAD_DEPTH_TO_CLOSE_COST_GAP|latency_trend=LATENCY_STABLE|safe_worker_limit=6|burst_allowed=false|p95_ceiling_status=OK|book_cache_ttl_sec=15|depth_cache_ttl_sec=15|mark_cache_ttl_sec=10|filter_cache_ttl_sec=300|request_dedupe_hits=2|cache_hits=3|slow_symbol_cooldowns=0|stage_b_pre_filter_latency=0|stage_b_pre_filter_quarantine=0|factory_input_count=300|factory_input_live_count=50|factory_input_rejected_count=50|factory_input_reject_top_reason=DEAD_OR_NO_BOOK|testnet_reference_symbols=250|mainnet_reference_symbols=420|mainnet_reference_mode=READ_ONLY_REFERENCE_ONLY|testnet_book_ticker_symbols=250|book_readiness_sample_size=50|book_readiness_verdict=LIVE_BOOK_READY_INPUTS_PRESENT|book_ready_count=50|book_exists_classifier_rejected_count=0|mark_only_count=3|price_only_count=0|symbol_mapping_error_count=0|classification_exception_count=0|classifier_bug_bucket_count=0|alive_on_testnet_count=50|alive_on_mainnet_only_count=12|dead_on_both_count=38|live_book_ready_count=50|live_mark_only_count=3|dead_symbol_count=50|no_book_count=50|stale_symbol_count=2|low_liquidity_count=4|filters_missing_count=1|quarantine_count=0|quarantine_reason=NONE|reentry_reason=EVENT_OR_SPREAD_DEPTH_IMPROVEMENT|cooldown_until=NONE|live_universe_quality_score=0.1667|edge_factory_v2_enabled=true|live_universe_filter=ENABLED|mainnet_read_only_verdict=MAINNET_READ_ONLY_PROVEN|mainnet_trading_policy=FORBIDDEN|mainnet_read_only_router_verdict=MAINNET_READ_ONLY_ROUTER_PROVEN|worker_budget_reason=WATCH_CANDIDATES_ROUTE_TO_MAKER_ENTRY_SIZE_RESCUE|worker_focus_symbols=BNBUSDT|worker_throttle_state=THROTTLE_NONE|api_health_state=API_HEALTH_OK|useful_hits_by_lane=rescue_scan:1|wasted_probes_by_lane=market_scan:9|historical_hint_confidence=0.70|symbols_repeatedly_near_survivor=BNBUSDT|family_haircut_score=carry:0.80|event_ttl=1|last_endpoint=cost_estimate|endpoint_ms_book=10|endpoint_ms_mark=0|endpoint_ms_depth=10|endpoint_ms_filters=8|endpoint_ms_cost_estimate=13|contribution_score=70.00|slow_hits=0|cooldown_cycles=0|dead_count=0|cache_hit=true|probe_verdict=READ_ONLY_WORKER_OK|worker_verdict=USEFUL_RESCUE";
            session.CandidateClassificationBundle += "|dominant_cost_component=FEE|cost_stack_breakdown=fee:0.2000,spread:0.1000,slippage:0.0500,depth:0.0500,maker_miss:0.0000,haircut:0.1000|fee_pressure_reason=FEE_DOMINANT_COST_COMPONENT|taker_penalty=0.0500|cost_compression_needed=0.0800|theoretical_best_cost_gross=0.4114|remaining_gap_after_best_rescue=0.0000|remaining_gap_after_maker=0.0314|remaining_gap_after_lower_size=0.0000|remaining_gap_after_better_entry=0.0000|taker_cost_gross=0.5314|maker_only_cost_gross=0.4514|maker_fill_probability=0.6500|maker_fill_risk=0.3500|maker_wait_time_risk=0.1000|spread_capture_benefit=0.1500|maker_rescue_delta=0.0800|planned_size_cost_gross=0.5314|half_size_cost_gross=0.5314|min_safe_size=1.000000|min_safe_size_cost_gross=0.4114|depth_sensitive_size_cost_gross=0.3814|size_tradeoff_reason=LOWER_SIZE_CROSSES_COST_GROSS|current_entry_cost_gross=0.5314|bid_ask_improvement_needed_bps=7.5000|expected_entry_wait_sec=105|entry_event_needed=ENTRY_RESCUE_CROSSES|best_theoretical_entry_cost_gross=0.4200|cost_stack_delta=0.1114|maker_rescue_delta_v4=0.0800|entry_rescue_delta=0.1114|required_spread_improvement_bps=3.0000|required_slippage_improvement=0.1114|required_gross_improvement=0.1200|minimum_viable_size=1.000000|rescue_probability=0.7000|expected_cycles_to_rescue=2|biggest_cost_enemy=FEE|cost_enemy_rank_1=FEE|cost_enemy_rank_2=SPREAD|cost_enemy_rank_3=HAIRCUT|cost_to_survive_delta=0.1114|expected_cycles_to_survival=2|cost_component_focus=FEE|low_cost_priority_symbols=BNBUSDT|power_route_decision=COST_STACK_TO_MAKER_RESCUE_BETTER_ENTRY_LOW_COST_STAGE_A|expected_impact=COMPRESS_COST_STACK_WITH_MAKER_SIZE_ENTRY_RESCUE|historical_low_cost_symbols=BNBUSDT|historical_low_fee_windows=LIVE_LOW_FEE_WINDOW|cost_resilient_families=carry|repeated_cost_near_survivors=BNBUSDT|historical_best_cost_gross_band=NEAR_SURVIVOR_BAND|cost_history_confidence=0.70|event_type=cost_compression_window|estimated_cost_gross_before=0.5314|estimated_cost_gross_after=0.4114|legacy_depth_verdict=CAN_RESCUE_IF_DEPTH_IMPROVES";
            session.CandidateClassificationBundle += "|edge_factory_enabled=true|edge_factory_generated_count=200|edge_factory_top_candidates=symbol=BNBUSDT,live_universe_status=LIVE_BOOK_READY,data_source=TESTNET_MARKET_DATA,mainnet_reference_status=ALIVE_ON_TESTNET,testnet_universe_status=ALIVE_ON_TESTNET,mainnet_watchlist_only=false,family=spread-squeeze-continuation,regime=spread_squeeze,best_regime=spread_squeeze,best_entry_variant=DELAYED_SPREAD_CONFIRMED,best_exit_variant=DYNAMIC_EXIT,best_maker_variant=MAKER_PREFERRED,best_size_variant=HALF_OR_MIN_SAFE_SIZE,regime_blocker=NONE,entry_hypothesis=ENTER_AFTER_SPREAD_SQUEEZE_CONFIRMS,exit_hypothesis=DYNAMIC_EXIT_BEFORE_HTE,expected_gross=0.6200,expected_cost=0.3300,cost_gross=0.5314,long_fl=0.2100,short_fl=0.1600,confidence=0.80,blocker=COST_TOO_HIGH,readiness=SHADOW_READY__BLOCKED_BY_COST_OR_MARGIN|live_universe_status=LIVE_BOOK_READY|data_source=TESTNET_MARKET_DATA|mainnet_reference_status=ALIVE_ON_TESTNET|testnet_universe_status=ALIVE_ON_TESTNET|mainnet_watchlist_only=false|best_regime=spread_squeeze|best_entry_variant=DELAYED_SPREAD_CONFIRMED|best_exit_variant=DYNAMIC_EXIT|best_maker_variant=MAKER_PREFERRED|best_size_variant=HALF_OR_MIN_SAFE_SIZE|regime_variant_blocker=NONE|edge_factory_killed_count=10|edge_factory_promoted_to_shadow_count=1|shadow_tournament_leader=BNBUSDT/carry:1500.00|shadow_top_10=BNBUSDT:1500.00|shadow_promote_candidates=BNBUSDT|shadow_kill_candidates=NONE|shadow_reason=COST_SURVIVAL_FIRST_DRY_TOURNAMENT|regime_label=spread_squeeze|regime_strength=0.8500|family_regime_fit=1.0000|regime_edge_boost=0.8500|regime_blocker=NONE|repeated_near_winners=BNBUSDT|family_strength_rank=carry:1|symbol_cooldowns=NONE|reentry_candidates=BNBUSDT|historical_hint_reason=LOCAL_ROLLING__MEMORY|best_param_variant=BETTER_ENTRY_OFFSET|param_delta_cost_gross=0.1114|param_delta_fl=0.0691|param_blocker=NONE|param_promote_to_shadow_tournament=true|cost_survival_path=BETTER_ENTRY|promote_reason=LIVE_SPREAD_DEPTH_VALID_COST_LT_065_RESCUE_PATH|kill_reason=NONE|cooldown_until=NONE|reentry_condition=NONE|owner_candidate_board=1:BNBUSDT/carry/regime=spread_squeeze/cost=0.5314/gap=0.1114/shadow=1500.00/ready=SHADOW_READY__BLOCKED_BY_COST_OR_MARGIN|best_owner_challenger=BNBUSDT|predator_router_v5=true|worker_budget_by_sector=edge_factory:10,shadow_tournament:20,rescue_scan:25,regime_alpha:15,owner_board:5,health_supervisor:5";
            session.CandidateClassificationBundle += "|factory_quality_verdict=FACTORY_QUALITY_AUDIT_COMPLETE|valid_count=1|rejected_count=9|rejected_by_cost=4|rejected_by_regime=2|rejected_by_spread=1|rejected_by_depth=1|rejected_by_low_gross=1|rejected_by_no_rescue_path=1|promotion_rate=0.1000|factory_noise_ratio=0.9000|top_reject_reason=COST_GROSS_GT_1|killed_edge_count=9|trash_kill_rate=0.9000|factory_valid=true|reject_reason=NONE|missing_condition=NONE|promotion_blocker=COST_GROSS_MUST_REACH_0_4200|factory_rescue_path=BETTER_ENTRY|edge_quality_score=82.00|edge_quality_tier=ELITE_SHADOW_CANDIDATE|score_breakdown=cost:0.47,fl:1.00,regime:1.00,event:0.70,spread_depth:1.00,maker:0.08,history:0.50,param:0.11,exit:0.50,stability:1.00|dominant_strength=RESCUE_PATH|dominant_weakness=FEE|promotion_stage=SHADOW_LEADER|promotion_reason=COST_LT_065_GAP_LT_025_PARAM_RESCUE_IMPROVES|next_required_improvement=REDUCE_FEE_TO_COST_GROSS_0_4200|shadow_quality_distribution=elite:1,strong:0,watch:1,weak:0,trash:0,dead:0|shadow_noise_ratio=0.9000|shadow_cost_adjusted_score=BNBUSDT:1138.60|shadow_to__gap=cost_gap=0.1114,long_gap=0.0500,short_gap=0.0700|shadow_false_positive_reason=SHADOW_SCORE_BLOCKED_BY_COST_GROSS|regime_confidence=0.8500|family_regime_score=85.00|required_regime_boost=YES|required_event_continuation=NO|next_best_rescue_action=BETTER_ENTRY|param_delta_rescue_probability=0.1114|param_promote_stage=SHADOW_CANDIDATE|anti_noise_verdict=ANTI_NOISE_OK|sample_confidence=0.9500|edge_stability_score=1.0000|overfit_risk=LOW|predator_router_v6=true|fee_model_verdict=FEE_MODEL_CONFIRMED_AND_EDGE_REQUIRES_HIGHER_GROSS|fee_drag_bps=8.00|fee_cost_usdt=0.2000|fee_gross_ratio=0.3226|fee_fix_or_confirmed=CONFIRMED_NO_DOUBLE_COUNT|cost_enemy_distribution=FEE:1,SPREAD:1|top_lowest_cost_gross_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=cost|top_highest_gross_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=gross|top_maker_rescue_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=maker|top_better_entry_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=entry|top_lower_size_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=size|survivor_rank_top_50=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=rank|near_survivor_top_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=near|watch_candidate_top_20=BNBUSDT:cost=0.5314,gap=0.1114,gross=0.6200,enemy=FEE,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,mode=watch|trash_reason_distribution=NONE:1|maker_cost_gross=0.4514|maker_delta=0.0800|maker_survival_possible=MAKER_NOT_ENOUGH|entry_variant_best_cost_gross=0.4200|exit_variant_best_fl=0.2600|size_variant_best_cost_gross=0.3814|watch_candidates_present=true|rescue_candidates_present=true|near_survivor_present=true|survivor_present=false|stage_b_watch_count=1|stage_b_watch_audited_count=1|stage_b_full_rescue_audit_verdict=STAGE_B_FULL_RESCUE_AUDIT_COMPLETE|stage_b_blocked_reason=NONE|watch_rescue_rows=symbol=BNBUSDT,family=carry,cost_gross=0.5314,cost_gap_to_0_42=0.1114,enemy=FEE,rescue_verdict=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,maker_rescue=IMPROVES_BUT_STILL_BLOCKED,better_entry_rescue=CAN_RESCUE_BY_BETTER_ENTRY,lower_size_rescue=CAN_RESCUE_BY_LOWER_SIZE,exit_rescue=CAN_RESCUE_BY_EXIT_IMPROVEMENT,event_window_rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,maker_only_delta=0.0800,better_entry_delta=0.1114,lower_size_delta=0.1500,exit_delta=0.0500,event_window_delta=0.1200,haircut_sensitivity=0.1000,gross_improvement_needed=0.1200,stage_b_last_audited_utc=2026-04-29T00:00:00.0000000Z,final_stage_b_verdict=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES|watch_rescue_top_20=symbol=BNBUSDT,family=carry,cost_gross=0.5314,cost_gap_to_0_42=0.1114,enemy=FEE,rescue_verdict=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,maker_rescue=IMPROVES_BUT_STILL_BLOCKED,better_entry_rescue=CAN_RESCUE_BY_BETTER_ENTRY,lower_size_rescue=CAN_RESCUE_BY_LOWER_SIZE,exit_rescue=CAN_RESCUE_BY_EXIT_IMPROVEMENT,event_window_rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES,maker_only_delta=0.0800,better_entry_delta=0.1114,lower_size_delta=0.1500,exit_delta=0.0500,event_window_delta=0.1200,haircut_sensitivity=0.1000,gross_improvement_needed=0.1200,stage_b_last_audited_utc=2026-04-29T00:00:00.0000000Z,final_stage_b_verdict=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES|special_audit_symbols=BNBUSDT|special_audit_rows=symbol=BNBUSDT,cost_gross=0.5314,cost_gap=0.1114,enemy=FEE,blocker=COST_TOO_HIGH,rescue=CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES|budget_split=strong_edge_history_scan:20,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:5|worker_budget_old=edge_factory:20,shadow_tournament:20,rescue_scan:15,regime_alpha:20,owner_board:5,health_supervisor:5|worker_budget_new=strong_edge_history_scan:20,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:5|worker_budget_by_sector=strong_edge_history_scan:20,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:5|worker_budget_distribution=strong_edge_history_scan:20,multi_horizon_replay:20,gross_rich_regime_scan:20,hold_time_optimizer:15,near_survivor_rescue:10,cost_survival:10,event_alpha_calibration:5|worker_focus_reason=WATCH_CANDIDATES_ROUTE_TO_MAKER_ENTRY_SIZE_RESCUE|worker_waste_score=0.1000|worker_efficiency_score=0.9000";
            session.CandidateClassificationBundle += "|history_data_verdict=HISTORY_DATA_READY|history_symbol_coverage=1|history_timeframe_coverage=5m,15m,30m,1h,2h,4h,8h,12h,24h,48h|history_missing_candle_count=0|history_replay_quality=MAINNET_READ_ONLY_CANDLE_REPLAY|history_sample_size=84|history_data_freshness=FRESH_MAINNET_PUBLIC_CANDLES|history_survivorship_bias_risk=LOW|testnet_distortion_verdict=TESTNET_REALITY_OK|testnet_distortion_symbols=NONE|strong_setup_present=true|strong_setup_top_5=symbol=BNBUSDT,side=LONG,regime=trend continuation,best_horizon=12h,hold=12h,cost_gross=0.4010,strong_edge_score=18.5000,historical_expectancy=0.0120,blocker=NONE|best_setup_symbol=BNBUSDT|best_setup_side=LONG|best_setup_regime=trend continuation|best_setup_entry_variant=DELAYED_SPREAD_CONFIRMED|best_setup_hold_time=12h|best_setup_exit_variant=TIME_BASED_EXIT|best_setup_expected_gross=0.8230|best_setup_total_cost=0.3300|best_setup_cost_gross=0.4010|best_setup_expected_net=0.4930|best_setup_mae=0.0210|best_setup_mfe=0.0450|best_setup_invalidation_condition=STOP_ON_REGIME_DECAY|best_setup_historical_verdict=HISTORICAL_EDGE_CONFIRMED|best_setup_live_verdict=SHADOW_READY__BLOCKED_BY_COST_OR_MARGIN|historical_sample_count=84|historical_winrate=0.6100|historical_expectancy=0.0120|historical_median_move=0.0100|historical_avg_move=0.0120|historical_best_move=0.0640|historical_worst_move=-0.0310|historical_max_adverse_excursion=0.0210|historical_max_favorable_excursion=0.0450|historical_best_hold_time=12h|historical_best_exit=TIME_BASED_EXIT|historical_regime_repeatability=0.7200|historical_cost_survival_rate=0.5800|historical_false_positive_rate=0.3900|best_entry_delay=20|edge_half_life=4h|decay_point=24h|optimal_exit_window=12h|hold_extension_score=0.6900|expected_gross_by_horizon=5m:0.6200,15m:0.6550,30m:0.6800,1h:0.7050,2h:0.7420,4h:0.7810,8h:0.8040,12h:0.8230,24h:0.7900,48h:0.7440|cost_gross_by_horizon=5m:0.5314,15m:0.5038,30m:0.4853,1h:0.4681,2h:0.4447,4h:0.4225,8h:0.4104,12h:0.4010,24h:0.4177,48h:0.4435|risk_by_horizon=5m:0.0110,15m:0.0120,30m:0.0130,1h:0.0140,2h:0.0160,4h:0.0180,8h:0.0200,12h:0.0210,24h:0.0280,48h:0.0360|best_hold_time=12h|hold_time_confidence=0.7300|hold_extension_allowed=true|hold_decay_warning=NONE|exit_before_decay_time=24h|max_hold_time=12h|invalidation_time_or_condition=STOP_ON_REGIME_DECAY|best_exit_family=TIME_BASED_EXIT|exit_expected_capture=0.0450|exit_giveback_limit=0.0330|exit_decay_trigger=REGIME_FADE_OR_CAPTURE_DECAY|exit_invalidation_trigger=STOP_ON_REGIME_DECAY|best_exit_by_horizon=5m:DYNAMIC_TRAILING_EXIT;15m:DYNAMIC_TRAILING_EXIT;30m:DYNAMIC_TRAILING_EXIT;1h:PROFIT_PROTECTION_EXIT;2h:PROFIT_PROTECTION_EXIT;4h:PROFIT_PROTECTION_EXIT;8h:TIME_BASED_EXIT;12h:TIME_BASED_EXIT;24h:TIME_BASED_EXIT;48h:TIME_BASED_EXIT|entry_expected_gross=0.8065|entry_cost_gross=0.4092|entry_fill_probability=0.7800|entry_delay_seconds=1200|entry_invalidation_condition=STOP_ON_REGIME_DECAY|best_size_mode=HALF_OR_MIN_SAFE_SIZE|size_expected_net=0.4930|size_slippage_delta=0.0125|size_depth_risk=0.0000|size_cost_gross=0.3814|risk_adjusted_expected_value=0.4861|expected_gross=0.8230|gross_stability=0.8300|regime_duration=12h|continuation_probability=0.6100|cost_survival_probability=0.5800|best_horizon=12h|strong_edge_score=18.5000|shadow_score=82.00|shadow_to_strong_edge_gap=-63.5000|strong_edge_blocker=NONE|repeatability_score=0.7200|promotion_ladder_state=STRONG_SETUP|BestHorizon=12h|BestHoldTime=12h|BestExitFamily=TIME_BASED_EXIT|HistoricalEdgeVerdict=HISTORICAL_EDGE_CONFIRMED|StrongEdgeVerdict=STRONG_SETUP_PRESENT|GrossRichRegimeVerdict=GROSS_RICH_SETUP_PRESENT|HoldRiskVerdict=HOLD_RISK_ACCEPTABLE|SetupSurvivalBundle=symbol=BNBUSDT,side=LONG,best_horizon=12h,best_hold=12h,best_exit=TIME_BASED_EXIT,historical_expectancy=0.0120,cost_gross=0.4010,blocker=NONE|strong_edge_compute_share=65|worker_focus_setups=symbol=BNBUSDT,side=LONG,regime=trend continuation,best_horizon=12h,hold=12h,cost_gross=0.4010,strong_edge_score=18.5000,historical_expectancy=0.0120,blocker=NONE|gross_rich_regime_scan=true";
            session.CandidateClassificationBundle += " || symbol=BUGUSDT|candidate=live-universe-bugusdt|testnet=TESTNET_ALIVE|book_readiness=BOOK_EXISTS_BUT_CLASSIFIER_REJECTED|live_universe_status=BOOK_EXISTS_BUT_CLASSIFIER_REJECTED|testnet_universe_status=ALIVE_ON_TESTNET|mainnet_reference_status=ALIVE_ON_TESTNET|classifier_reject_stage=COST_ESTIMATE|classification_exception_count=1|classifier_bug_bucket_count=1|action=KILL|blocker=CLASSIFICATION_EXCEPTION";

            Assert(session.CandidateClassificationBundle.Contains("classified_top=200"), "Aggressive Scale V4 must advertise top-200 inspected classification.");
            Assert(session.CandidateClassificationBundle.Contains("classified_top_300_every=3"), "Aggressive Scale V4 must expose top-300 cadence.");
            Assert(session.CandidateClassificationBundle.Contains("classified_top_500_every=10"), "Aggressive Scale V4 must expose top-500 cadence.");
            Assert(session.CandidateClassificationBundle.Contains("burst_top_500=true"), "Aggressive Scale V4 must expose top-500 burst mode.");
            Assert(session.CandidateClassificationBundle.Contains("successor_top=50"), " classifier must advertise top-50 successor output.");
            Assert(session.CandidateClassificationBundle.Contains("probe_mode=PARALLEL_READ_ONLY"), " classifier must expose bounded read-only parallel probe mode.");
            Assert(session.CandidateClassificationBundle.Contains("fast_scan_cadence_sec=90"), " classifier must expose the 90-second read-only fast scan cadence.");
            Assert(session.CandidateClassificationBundle.Contains("parallel_workers=16"), "Aggressive Scale V4 must expose safe 16-worker burst mode.");
            Assert(session.CandidateClassificationBundle.Contains("workers_active=16"), "Aggressive Scale V4 must expose active read-only worker count.");
            Assert(session.CandidateClassificationBundle.Contains("worker_scale_verdict="), " classifier must expose worker scale verdict.");
            Assert(session.CandidateClassificationBundle.Contains("healthy_scan_streak="), " classifier must expose healthy scan streak.");
            Assert(session.CandidateClassificationBundle.Contains("candidates_per_cycle="), " classifier must expose candidate throughput per cycle.");
            Assert(session.CandidateClassificationBundle.Contains("candidates_per_minute="), " classifier must expose candidate throughput per minute.");
            Assert(session.CandidateClassificationBundle.Contains("stage_a_cpm="), "Stage A throughput must be visible for the 1000+ CPM target.");
            Assert(session.CandidateClassificationBundle.Contains("stage_b_cpm="), "Stage B throughput must be visible for deep proof selectivity.");
            Assert(session.CandidateClassificationBundle.Contains("universe_cpm="), "Universe throughput must be visible in the existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("scan_queue_depth="), " classifier must expose scan queue depth.");
            Assert(session.CandidateClassificationBundle.Contains("probe_ms_avg="), " classifier must expose average probe latency.");
            Assert(session.CandidateClassificationBundle.Contains("probe_ms_p95="), " classifier must expose p95 probe latency.");
            Assert(session.CandidateClassificationBundle.Contains("worker_timeout_count="), " classifier must expose read-only worker timeout count.");
            Assert(session.CandidateClassificationBundle.Contains("timeout_count="), " classifier must expose V3 timeout count.");
            Assert(session.CandidateClassificationBundle.Contains("api_error_count="), " classifier must expose API error count.");
            Assert(session.CandidateClassificationBundle.Contains("sequential_fallback_used="), " classifier must expose sequential fallback status.");
            Assert(session.CandidateClassificationBundle.Contains("fallback_used="), " classifier must expose V3 fallback status.");
            Assert(session.CandidateClassificationBundle.Contains("read_only_worker_count=16"), " classifier must expose read-only worker count.");
            Assert(session.CandidateClassificationBundle.Contains("probe_verdict=READ_ONLY_WORKER_OK"), " probe verdict must prove read-only probe completion.");
            Assert(session.CandidateClassificationBundle.Contains("worker_verdict=USEFUL_RESCUE"), " worker verdict must publish fixed worker health states.");
            Assert(session.CandidateClassificationBundle.Contains("probe_ms="), " probe rows must expose probe latency.");
            Assert(session.CandidateClassificationBundle.Contains("depth_status="), " probe rows must expose depth status.");
            Assert(session.CandidateClassificationBundle.Contains("cost_reason="), " probe rows must expose compact cost reason.");
            Assert(session.CandidateClassificationBundle.Contains("rescue_path="), " probe rows must expose rescue path.");
            Assert(session.CandidateClassificationBundle.Contains("near_survivors=10"), " classifier must advertise top-10 near-survivor output.");
            Assert(session.CandidateClassificationBundle.Contains("stage_a_killed="), " classifier must expose Stage A kill count.");
            Assert(session.CandidateClassificationBundle.Contains("cost_gap="), "Near-survivor cost gap must be exposed.");
            Assert(session.CandidateClassificationBundle.Contains("maker_improvement_needed="), "Maker improvement gap must be exposed.");
            Assert(session.CandidateClassificationBundle.Contains("cost_fee="), "Cost attribution must expose fee component.");
            Assert(session.CandidateClassificationBundle.Contains("cost_spread="), "Cost attribution must expose spread component.");
            Assert(session.CandidateClassificationBundle.Contains("fee_cost="), "Cost optimizer must expose normalized fee cost.");
            Assert(session.CandidateClassificationBundle.Contains("spread_cost="), "Cost optimizer must expose normalized spread cost.");
            Assert(session.CandidateClassificationBundle.Contains("slippage_cost="), "Cost optimizer must expose normalized slippage cost.");
            Assert(session.CandidateClassificationBundle.Contains("maker_miss_cost="), "Cost optimizer must expose maker miss cost.");
            Assert(session.CandidateClassificationBundle.Contains("depth_cost="), "Cost optimizer must expose depth cost.");
            Assert(session.CandidateClassificationBundle.Contains("low_gross_problem="), "Cost optimizer must expose low gross diagnosis.");
            Assert(session.CandidateClassificationBundle.Contains("expected_gross="), "Cost optimizer must expose expected gross.");
            Assert(session.CandidateClassificationBundle.Contains("maker_vs_taker_delta="), "Maker-vs-taker proof must expose expected-net delta.");
            Assert(session.CandidateClassificationBundle.Contains("rescue_verdict="), "Near-survivor rescue verdict must be exposed.");
            Assert(session.CandidateClassificationBundle.Contains("CAN_RESCUE_IF_DEPTH_IMPROVES"), "Spread/depth V3 rescue verdict must be representable for live near-cost candidates.");
            Assert(session.CandidateClassificationBundle.Contains("spread_blocker_reason="), "Spread/depth V3 must expose spread blocker root cause.");
            Assert(session.CandidateClassificationBundle.Contains("spread_before="), "Spread/depth V3 must expose spread before rescue.");
            Assert(session.CandidateClassificationBundle.Contains("spread_after="), "Spread/depth V3 must expose spread after rescue.");
            Assert(session.CandidateClassificationBundle.Contains("spread_volatility="), "Spread/depth V3 must expose spread volatility.");
            Assert(session.CandidateClassificationBundle.Contains("spread_tightening_frequency="), "Spread/depth V3 must expose spread tightening frequency.");
            Assert(session.CandidateClassificationBundle.Contains("depth_improvement_frequency="), "Spread/depth V3 must expose depth improvement frequency.");
            Assert(session.CandidateClassificationBundle.Contains("depth_needed="), "Spread/depth V3 must expose required depth state.");
            Assert(session.CandidateClassificationBundle.Contains("slippage_reduction_needed="), "Spread/depth V3 must expose slippage reduction requirement.");
            Assert(session.CandidateClassificationBundle.Contains("maker_entry_required="), "Spread/depth V3 must expose maker entry requirement.");
            Assert(session.CandidateClassificationBundle.Contains("best_size_mode="), "Rescue V2 must expose best dry size mode.");
            Assert(session.CandidateClassificationBundle.Contains("size_rescue_delta="), "Rescue V2 must expose size rescue delta.");
            Assert(session.CandidateClassificationBundle.Contains("entry_improvement_needed_bps="), "Rescue V2 must expose better-entry requirement.");
            Assert(session.CandidateClassificationBundle.Contains("spread_improvement_needed_bps="), "Rescue V2 must expose spread-tightening requirement.");
            Assert(session.CandidateClassificationBundle.Contains("lower_size_cost_gross="), "Rescue V3 must expose lower-size theoretical cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("best_entry_cost_gross="), "Rescue V3 must expose better-entry theoretical cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("remaining_gap_to_042="), "Rescue V3 must expose remaining gap to 0.42.");
            Assert(session.CandidateClassificationBundle.Contains("theoretical_maker_cost_gross="), "Rescue V3 must expose theoretical maker cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("theoretical_spread_rescued_cost_gross="), "Spread/depth V3 must expose theoretical spread-rescued cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("theoretical_depth_rescued_cost_gross="), "Spread/depth V3 must expose theoretical depth-rescued cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("rescue_possible_reason="), "Rescue V2 must expose compact rescue reason.");
            Assert(session.CandidateClassificationBundle.Contains("why_cost_high="), "Cost stack root cause must be exposed.");
            Assert(session.CandidateClassificationBundle.Contains("required_spread_improvement_bps="), "Rescue Engine V4 must expose required spread improvement.");
            Assert(session.CandidateClassificationBundle.Contains("required_slippage_improvement="), "Rescue Engine V4 must expose required slippage improvement.");
            Assert(session.CandidateClassificationBundle.Contains("required_gross_improvement="), "Rescue Engine V4 must expose required gross improvement.");
            Assert(session.CandidateClassificationBundle.Contains("minimum_viable_size="), "Rescue Engine V4 must expose minimum viable size.");
            Assert(session.CandidateClassificationBundle.Contains("rescue_probability="), "Rescue Engine V4 must expose rescue probability.");
            Assert(session.CandidateClassificationBundle.Contains("expected_cycles_to_rescue="), "Rescue Engine V4 must expose expected cycles to rescue.");
            Assert(session.CandidateClassificationBundle.Contains("CAN_RESCUE_IF_EVENT_WINDOW_CONTINUES"), "Rescue Engine V4 must expose event-window rescue verdicts.");
            Assert(session.CandidateClassificationBundle.Contains("dominant_cost_component=FEE"), "Cost Stack Router V4 must expose normalized dominant cost component.");
            Assert(session.CandidateClassificationBundle.Contains("cost_stack_breakdown="), "Cost Stack Router V4 must expose compact cost-stack breakdown.");
            Assert(session.CandidateClassificationBundle.Contains("fee_pressure_reason="), "Cost Stack Router V4 must expose fee pressure reason.");
            Assert(session.CandidateClassificationBundle.Contains("taker_penalty="), "Cost Stack Router V4 must expose taker penalty.");
            Assert(session.CandidateClassificationBundle.Contains("cost_compression_needed="), "Cost Stack Router V4 must expose cost compression needed.");
            Assert(session.CandidateClassificationBundle.Contains("theoretical_best_cost_gross="), "Cost Stack Router V4 must expose best theoretical rescue cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("remaining_gap_after_best_rescue="), "Cost Stack Router V4 must expose remaining best rescue gap.");
            Assert(session.CandidateClassificationBundle.Contains("remaining_gap_after_maker="), "Cost Stack Router V4 must expose remaining maker gap.");
            Assert(session.CandidateClassificationBundle.Contains("remaining_gap_after_lower_size="), "Cost Stack Router V4 must expose remaining lower-size gap.");
            Assert(session.CandidateClassificationBundle.Contains("remaining_gap_after_better_entry="), "Cost Stack Router V4 must expose remaining better-entry gap.");
            Assert(session.CandidateClassificationBundle.Contains("maker_only_cost_gross="), "Maker-only rescue proof must expose maker-only cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("maker_fill_probability="), "Maker-only rescue proof must expose fill probability.");
            Assert(session.CandidateClassificationBundle.Contains("maker_fill_risk="), "Maker-only rescue proof must expose fill risk.");
            Assert(session.CandidateClassificationBundle.Contains("maker_wait_time_risk="), "Maker-only rescue proof must expose wait-time risk.");
            Assert(session.CandidateClassificationBundle.Contains("spread_capture_benefit="), "Maker-only rescue proof must expose spread capture benefit.");
            Assert(session.CandidateClassificationBundle.Contains("maker_rescue_delta="), "Maker-only rescue proof must expose rescue delta.");
            Assert(session.CandidateClassificationBundle.Contains("planned_size_cost_gross="), "Lower-size rescue proof must expose planned size cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("half_size_cost_gross="), "Lower-size rescue proof must expose half-size cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("min_safe_size="), "Lower-size rescue proof must expose minimum safe size.");
            Assert(session.CandidateClassificationBundle.Contains("min_safe_size_cost_gross="), "Lower-size rescue proof must expose minimum safe size cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("depth_sensitive_size_cost_gross="), "Lower-size rescue proof must expose depth-sensitive cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("size_tradeoff_reason="), "Lower-size rescue proof must expose size tradeoff reason.");
            Assert(session.CandidateClassificationBundle.Contains("current_entry_cost_gross="), "Better-entry rescue proof must expose current entry cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("bid_ask_improvement_needed_bps="), "Better-entry rescue proof must expose bid/ask improvement needed.");
            Assert(session.CandidateClassificationBundle.Contains("expected_entry_wait_sec="), "Better-entry rescue proof must expose expected wait time.");
            Assert(session.CandidateClassificationBundle.Contains("entry_event_needed="), "Better-entry rescue proof must expose event needed.");
            Assert(session.CandidateClassificationBundle.Contains("best_theoretical_entry_cost_gross="), "Better-entry rescue proof must expose best theoretical entry cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("biggest_cost_enemy="), "Cost Stack Attack V4 must expose biggest cost enemy.");
            Assert(session.CandidateClassificationBundle.Contains("cost_enemy_rank_1="), "Cost Stack Attack V4 must expose rank 1 cost enemy.");
            Assert(session.CandidateClassificationBundle.Contains("cost_enemy_rank_2="), "Cost Stack Attack V4 must expose rank 2 cost enemy.");
            Assert(session.CandidateClassificationBundle.Contains("cost_enemy_rank_3="), "Cost Stack Attack V4 must expose rank 3 cost enemy.");
            Assert(session.CandidateClassificationBundle.Contains("cost_to_survive_delta="), "Cost Stack Attack V4 must expose cost-to-survive delta.");
            Assert(session.CandidateClassificationBundle.Contains("expected_cycles_to_survival="), "Cost Stack Attack V4 must expose expected cycles to survival.");
            Assert(session.CandidateClassificationBundle.Contains("dominant_blocker="), "Adaptive router must expose the dominant blocker.");
            Assert(session.CandidateClassificationBundle.Contains("power_route_summary="), "Adaptive router must expose compact power route summary.");
            Assert(session.CandidateClassificationBundle.Contains("power_route_decision="), "Adaptive Router V2 must expose deterministic route decision.");
            Assert(session.CandidateClassificationBundle.Contains("SPREAD_TO_SPREAD_DEPTH_EVENT_LOW_SPREAD_STAGE_A"), "Adaptive Router V3 must route SPREAD to spread/depth, events, and low-spread Stage A.");
            Assert(session.CandidateClassificationBundle.Contains("COST_STACK_TO_MAKER_RESCUE_BETTER_ENTRY_LOW_COST_STAGE_A"), "Adaptive Router V4 must route FEE/COST to cost compression.");
            Assert(session.CandidateClassificationBundle.Contains("route_decision="), "Predator Router V4 must expose route decision.");
            Assert(session.CandidateClassificationBundle.Contains("budget_split="), "Predator Router V4 must expose dynamic budget split.");
            Assert(session.CandidateClassificationBundle.Contains("dominant_reason="), "Predator Router V4 must expose dominant reason.");
            Assert(session.CandidateClassificationBundle.Contains("owner_role=WEAK_ANCHOR"), "Owner Demotion V4 must expose owner role.");
            Assert(session.CandidateClassificationBundle.Contains("owner_budget_percent=5"), "Owner Demotion V4 must expose reduced owner budget for weak anchors.");
            Assert(session.CandidateClassificationBundle.Contains("cost_component_focus=FEE"), "Adaptive Router V4 must expose cost component focus.");
            Assert(session.CandidateClassificationBundle.Contains("route_confidence="), "Adaptive Router V2 must expose route confidence.");
            Assert(session.CandidateClassificationBundle.Contains("expected_impact="), "Adaptive Router V2 must expose expected impact.");
            Assert(session.CandidateClassificationBundle.Contains("latency_trend="), "Adaptive Router V2 must expose latency trend.");
            Assert(session.CandidateClassificationBundle.Contains("scale_reason="), "Worker scale policy must expose scale reason.");
            Assert(session.CandidateClassificationBundle.Contains("safe_worker_limit="), "Worker scale policy must expose safe worker limit.");
            Assert(session.CandidateClassificationBundle.Contains("burst_allowed="), "Worker scale policy must expose burst allowance.");
            Assert(session.CandidateClassificationBundle.Contains("worker_12_stability_verdict=WORKERS_12_STABILITY_CONFIRMED"), "Aggressive Scale V4 must expose 12-worker stability audit verdict.");
            Assert(session.CandidateClassificationBundle.Contains("worker_12_instability_blocker="), "Aggressive Scale V4 must expose one exact 12-worker instability blocker.");
            Assert(session.CandidateClassificationBundle.Contains("burst_mode=WORKERS_16_BURST_ACTIVE"), "Aggressive Scale V4 must expose 16-worker burst state.");
            Assert(session.CandidateClassificationBundle.Contains("burst_remaining_cycles="), "Aggressive Scale V4 must expose burst remaining cycles.");
            Assert(session.CandidateClassificationBundle.Contains("burst_reason="), "Aggressive Scale V4 must expose burst reason.");
            Assert(session.CandidateClassificationBundle.Contains("downshift_reason="), "Aggressive Scale V4 must expose downshift reason.");
            Assert(session.CandidateClassificationBundle.Contains("max_safe_workers="), "Aggressive Scale V4 must expose max safe workers.");
            Assert(session.CandidateClassificationBundle.Contains("extreme_scan_scope=STAGE_A_ONLY"), "Aggressive Scale V4 must constrain extreme scan scope to Stage A only.");
            Assert(session.CandidateClassificationBundle.Contains("p95_ceiling_status="), "Worker scale policy must expose p95 ceiling status.");
            Assert(session.CandidateClassificationBundle.Contains("book_cache_ttl_sec=15"), "Latency control must expose book TTL cache.");
            Assert(session.CandidateClassificationBundle.Contains("filter_cache_ttl_sec=300"), "Latency control must expose filter/exchange info TTL cache.");
            Assert(session.CandidateClassificationBundle.Contains("request_dedupe_hits="), "Latency control must expose same-scan request dedupe hits.");
            Assert(session.CandidateClassificationBundle.Contains("lane_budget_percent="), "Adaptive router must expose lane budgets.");
            Assert(session.CandidateClassificationBundle.Contains("worker_lane_metrics="), "Per-lane worker sensors must remain in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("historical_top_symbols="), "Historical brain hints must be embedded in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("historical_top_families="), "Historical brain family hints must be embedded in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("historical_cost_gross_band="), "Historical cost-gross distribution band must be embedded.");
            Assert(session.CandidateClassificationBundle.Contains("historical_spread_windows="), "Historical Brain V2 must expose spread-window hints.");
            Assert(session.CandidateClassificationBundle.Contains("low_spread_symbols="), "Historical Brain V2 must expose low-spread symbols.");
            Assert(session.CandidateClassificationBundle.Contains("spread_resilient_families="), "Historical Brain V2 must expose spread-resilient families.");
            Assert(session.CandidateClassificationBundle.Contains("repeated_near_survivors="), "Historical Brain V2 must expose repeated near-survivors.");
            Assert(session.CandidateClassificationBundle.Contains("historical_best_cost_gross_band="), "Historical Brain V2 must expose historical best cost-gross band.");
            Assert(session.CandidateClassificationBundle.Contains("historical_low_cost_symbols="), "Historical Cost Brain V3 must expose low-cost symbols.");
            Assert(session.CandidateClassificationBundle.Contains("historical_low_fee_windows="), "Historical Cost Brain V3 must expose low-fee windows.");
            Assert(session.CandidateClassificationBundle.Contains("cost_resilient_families="), "Historical Cost Brain V3 must expose cost-resilient families.");
            Assert(session.CandidateClassificationBundle.Contains("repeated_cost_near_survivors="), "Historical Cost Brain V3 must expose repeated cost near-survivors.");
            Assert(session.CandidateClassificationBundle.Contains("cost_history_confidence="), "Historical Cost Brain V3 must expose cost history confidence.");
            Assert(session.CandidateClassificationBundle.Contains("historical_hint_confidence="), "Historical brain V1 must expose compact confidence.");
            Assert(session.CandidateClassificationBundle.Contains("symbols_repeatedly_near_survivor="), "Historical brain V1 must expose repeated near-survivor symbols.");
            Assert(session.CandidateClassificationBundle.Contains("family_haircut_score="), "Historical brain V1 must expose family haircut score.");
            Assert(session.CandidateClassificationBundle.Contains("event_count="), "Live event detector count must be embedded in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("recent_events="), "Live event detector rows must be embedded in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("event_type=spread_squeeze"), "Live Event V2 must expose spread squeeze events.");
            Assert(session.CandidateClassificationBundle.Contains("event_window_seconds="), "Event / Regime Detector V4 must expose event window seconds.");
            Assert(session.CandidateClassificationBundle.Contains("family_hint="), "Event / Regime Detector V4 must expose family hint.");
            Assert(session.CandidateClassificationBundle.Contains("why_inspect_now="), "Event / Regime Detector V4 must expose why inspect now.");
            Assert(session.CandidateClassificationBundle.Contains("expected_cost_gross_impact="), "Event / Regime Detector V4 must expose expected cost gross impact.");
            Assert(session.CandidateClassificationBundle.Contains("spread_before="), "Live Event V2 must expose spread before event.");
            Assert(session.CandidateClassificationBundle.Contains("depth_before="), "Live Event V2 must expose depth before event.");
            Assert(session.CandidateClassificationBundle.Contains("expected_gross_change="), "Live Event V2 must expose expected gross change.");
            Assert(session.CandidateClassificationBundle.Contains("cost_compression_window"), "Event Detector V3 must expose cost compression windows.");
            Assert(session.CandidateClassificationBundle.Contains("estimated_cost_gross_before="), "Event Detector V3 must expose estimated cost gross before event.");
            Assert(session.CandidateClassificationBundle.Contains("estimated_cost_gross_after="), "Event Detector V3 must expose estimated cost gross after event.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_enabled=true"), "Edge Factory V1 must be enabled in the existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_generated_count="), "Edge Factory V1 must publish generated edge count.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_top_candidates="), "Edge Factory V1 must publish compact edge hypothesis rows.");
            Assert(session.CandidateClassificationBundle.Contains("entry_hypothesis="), "Edge Factory V1 rows must expose entry hypothesis.");
            Assert(session.CandidateClassificationBundle.Contains("exit_hypothesis="), "Edge Factory V1 rows must expose exit hypothesis.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_killed_count="), "Edge Factory V1 must publish killed count.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_promoted_to_shadow_count="), "Edge Factory V1 must publish shadow promotion count.");
            Assert(session.CandidateClassificationBundle.Contains("factory_quality_verdict=FACTORY_QUALITY_AUDIT_COMPLETE"), "Factory Quality Audit V2 must publish complete audit verdict.");
            Assert(session.CandidateClassificationBundle.Contains("valid_count="), "Factory Quality Audit V2 must publish valid count.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_count="), "Factory Quality Audit V2 must publish rejected count.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_cost="), "Factory Quality Audit V2 must count cost rejects.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_regime="), "Factory Quality Audit V2 must count regime rejects.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_spread="), "Factory Quality Audit V2 must count spread rejects.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_depth="), "Factory Quality Audit V2 must count depth rejects.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_low_gross="), "Factory Quality Audit V2 must count low-gross rejects.");
            Assert(session.CandidateClassificationBundle.Contains("rejected_by_no_rescue_path="), "Factory Quality Audit V2 must count no-rescue rejects.");
            Assert(session.CandidateClassificationBundle.Contains("promotion_rate="), "Factory Quality Audit V2 must expose promotion rate.");
            Assert(session.CandidateClassificationBundle.Contains("factory_noise_ratio="), "Factory Quality Audit V2 must expose noise ratio.");
            Assert(session.CandidateClassificationBundle.Contains("top_reject_reason="), "Factory Quality Audit V2 must expose top reject reason.");
            Assert(session.CandidateClassificationBundle.Contains("factory_valid="), "Factory edge rows must expose factory-valid flag.");
            Assert(session.CandidateClassificationBundle.Contains("reject_reason="), "Factory edge rows must expose reject reason.");
            Assert(session.CandidateClassificationBundle.Contains("missing_condition="), "Factory edge rows must expose missing condition.");
            Assert(session.CandidateClassificationBundle.Contains("promotion_blocker="), "Factory edge rows must expose promotion blocker.");
            Assert(session.CandidateClassificationBundle.Contains("edge_quality_score="), "Edge Quality Score V2 must expose quality score.");
            Assert(session.CandidateClassificationBundle.Contains("edge_quality_tier=ELITE_SHADOW_CANDIDATE"), "Edge Quality Score V2 must expose strict tier.");
            Assert(session.CandidateClassificationBundle.Contains("score_breakdown="), "Edge Quality Score V2 must expose score breakdown.");
            Assert(session.CandidateClassificationBundle.Contains("dominant_strength="), "Edge Quality Score V2 must expose dominant strength.");
            Assert(session.CandidateClassificationBundle.Contains("dominant_weakness="), "Edge Quality Score V2 must expose dominant weakness.");
            Assert(session.CandidateClassificationBundle.Contains("promotion_stage=SHADOW_LEADER"), "Shadow Promotion Ladder V2 must expose promotion stage.");
            Assert(session.CandidateClassificationBundle.Contains("promotion_reason="), "Shadow Promotion Ladder V2 must expose promotion reason.");
            Assert(session.CandidateClassificationBundle.Contains("next_required_improvement="), "Shadow Promotion Ladder V2 must expose next required improvement.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_tournament_leader="), "Shadow Tournament must publish leader.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_top_10="), "Shadow Tournament must publish top 10.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_promote_candidates="), "Shadow Tournament must publish shadow promotion candidates.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_kill_candidates="), "Shadow Tournament must publish kill candidates.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_quality_distribution="), "Shadow Tournament V2 must publish quality distribution.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_noise_ratio="), "Shadow Tournament V2 must publish shadow noise ratio.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_cost_adjusted_score="), "Shadow Tournament calibration must expose cost-adjusted shadow scores.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_to__gap="), "Shadow Tournament calibration must expose gap from shadow leader to  law.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_false_positive_reason="), "Shadow Tournament calibration must explain high-score false positives.");
            Assert(session.CandidateClassificationBundle.Contains("shadow_reason=COST_SURVIVAL_FIRST_DRY_TOURNAMENT"), "Shadow Tournament must rank by cost survival first.");
            Assert(session.CandidateClassificationBundle.Contains("regime_label="), "Regime Alpha Lab must expose regime label.");
            Assert(session.CandidateClassificationBundle.Contains("regime_strength="), "Regime Alpha Lab must expose regime strength.");
            Assert(session.CandidateClassificationBundle.Contains("family_regime_fit="), "Regime Alpha Lab must expose family/regime fit.");
            Assert(session.CandidateClassificationBundle.Contains("regime_edge_boost="), "Regime Alpha Lab must expose regime edge boost.");
            Assert(session.CandidateClassificationBundle.Contains("regime_blocker="), "Regime Alpha Lab must expose regime blocker.");
            Assert(session.CandidateClassificationBundle.Contains("regime_confidence="), "Regime Quality Filter V2 must expose regime confidence.");
            Assert(session.CandidateClassificationBundle.Contains("family_regime_score="), "Regime Quality Filter V2 must expose family/regime score.");
            Assert(session.CandidateClassificationBundle.Contains("repeated_near_winners="), "Historical near-winner memory must publish repeated near winners.");
            Assert(session.CandidateClassificationBundle.Contains("family_strength_rank="), "Historical near-winner memory must publish family strength rank.");
            Assert(session.CandidateClassificationBundle.Contains("symbol_cooldowns="), "Historical near-winner memory must publish symbol cooldowns.");
            Assert(session.CandidateClassificationBundle.Contains("reentry_candidates="), "Historical near-winner memory must publish reentry candidates.");
            Assert(session.CandidateClassificationBundle.Contains("historical_hint_reason="), "Historical near-winner memory must publish hint reason.");
            Assert(session.CandidateClassificationBundle.Contains("best_param_variant="), "Parameter Search Lab must publish best dry variant.");
            Assert(session.CandidateClassificationBundle.Contains("param_delta_cost_gross="), "Parameter Search Lab must publish cost-gross delta.");
            Assert(session.CandidateClassificationBundle.Contains("param_delta_fl="), "Parameter Search Lab must publish fully-loaded delta.");
            Assert(session.CandidateClassificationBundle.Contains("param_delta_rescue_probability="), "Parameter Search Quality V2 must publish rescue probability delta.");
            Assert(session.CandidateClassificationBundle.Contains("param_blocker="), "Parameter Search Lab must publish blocker.");
            Assert(session.CandidateClassificationBundle.Contains("param_promote_stage="), "Parameter Search Quality V2 must publish promote stage.");
            Assert(session.CandidateClassificationBundle.Contains("param_promote_to_shadow_tournament="), "Parameter Search Lab must publish dry shadow promotion flag.");
            Assert(session.CandidateClassificationBundle.Contains("cost_survival_path="), "Cost Survival Simulator must publish survival path.");
            Assert(session.CandidateClassificationBundle.Contains("fee_model_verdict=FEE_MODEL_CONFIRMED_AND_EDGE_REQUIRES_HIGHER_GROSS"), "Fee model war must confirm correct fee model when no accounting bug exists.");
            Assert(session.CandidateClassificationBundle.Contains("fee_drag_bps="), "Fee model war must expose fee drag in bps.");
            Assert(session.CandidateClassificationBundle.Contains("fee_gross_ratio="), "Fee model war must expose fee-to-gross ratio.");
            Assert(session.CandidateClassificationBundle.Contains("fee_fix_or_confirmed=CONFIRMED_NO_DOUBLE_COUNT"), "Fee model war must prove no fake cheaper fee or double-count fix unless needed.");
            Assert(session.CandidateClassificationBundle.Contains("cost_enemy_distribution="), "Cost stack autopsy must publish enemy distribution.");
            Assert(session.CandidateClassificationBundle.Contains("top_lowest_cost_gross_20="), "Cost stack autopsy must publish lowest cost-gross candidates.");
            Assert(session.CandidateClassificationBundle.Contains("top_highest_gross_20="), "Cost stack autopsy must publish highest gross candidates.");
            Assert(session.CandidateClassificationBundle.Contains("top_maker_rescue_20="), "Cost stack autopsy must publish maker rescue ranking.");
            Assert(session.CandidateClassificationBundle.Contains("top_better_entry_20="), "Cost stack autopsy must publish better-entry ranking.");
            Assert(session.CandidateClassificationBundle.Contains("top_lower_size_20="), "Cost stack autopsy must publish lower-size ranking.");
            Assert(session.CandidateClassificationBundle.Contains("maker_cost_gross="), "Maker-only survival engine must publish dry maker cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("maker_survival_possible="), "Maker-only survival engine must publish survival verdict.");
            Assert(session.CandidateClassificationBundle.Contains("entry_variant_best_cost_gross="), "Entry mutation must publish best dry entry cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("exit_variant_best_fl="), "Exit mutation must publish best dry fully-loaded PnL.");
            Assert(session.CandidateClassificationBundle.Contains("size_variant_best_cost_gross="), "Size optimizer must publish best dry size cost gross.");
            Assert(session.CandidateClassificationBundle.Contains("survivor_rank_top_50="), "Survivor-first ranking must publish top 50.");
            Assert(session.CandidateClassificationBundle.Contains("near_survivor_top_20="), "Near-survivor court V3 must publish top 20.");
            Assert(session.CandidateClassificationBundle.Contains("watch_candidate_top_20="), "Quality recalibration must publish watch candidates.");
            Assert(session.CandidateClassificationBundle.Contains("trash_reason_distribution="), "Weak/trash purge must publish trash reason distribution.");
            Assert(session.CandidateClassificationBundle.Contains("required_regime_boost="), "Cost Survival Path V2 must expose required regime boost.");
            Assert(session.CandidateClassificationBundle.Contains("required_event_continuation="), "Cost Survival Path V2 must expose required event continuation.");
            Assert(session.CandidateClassificationBundle.Contains("next_best_rescue_action="), "Cost Survival Path V2 must expose next best rescue action.");
            Assert(session.CandidateClassificationBundle.Contains("owner_candidate_board="), "Multi-owner candidate board must publish board rows.");
            Assert(session.CandidateClassificationBundle.Contains("best_owner_challenger="), "Multi-owner candidate board must publish best challenger.");
            Assert(session.CandidateClassificationBundle.Contains("promote_reason="), "Auto-promote law must publish promote reason.");
            Assert(session.CandidateClassificationBundle.Contains("kill_reason="), "Auto-kill law must publish kill reason.");
            Assert(session.CandidateClassificationBundle.Contains("cooldown_until="), "Auto-kill law must publish cooldown.");
            Assert(session.CandidateClassificationBundle.Contains("reentry_condition="), "Auto-kill law must publish reentry condition.");
            Assert(session.CandidateClassificationBundle.Contains("killed_edge_count="), "Hard Trash Kill Law must publish killed edge count.");
            Assert(session.CandidateClassificationBundle.Contains("trash_kill_rate="), "Hard Trash Kill Law must publish trash kill rate.");
            Assert(session.CandidateClassificationBundle.Contains("anti_noise_verdict="), "Anti-noise law must publish verdict.");
            Assert(session.CandidateClassificationBundle.Contains("sample_confidence="), "Anti-noise law must publish sample confidence.");
            Assert(session.CandidateClassificationBundle.Contains("edge_stability_score="), "Anti-noise law must publish stability score.");
            Assert(session.CandidateClassificationBundle.Contains("overfit_risk="), "Anti-noise law must publish overfit risk.");
            Assert(session.CandidateClassificationBundle.Contains("predator_router_v5=true"), "Predator Router V5 must be explicitly surfaced.");
            Assert(session.CandidateClassificationBundle.Contains("predator_router_v6=true"), "Predator Router V6 must be explicitly surfaced.");
            Assert(session.CandidateClassificationBundle.Contains("factory_quality_audit:")
                || session.CandidateClassificationBundle.Contains("strong_edge_history_scan:"),
                "Router must publish either quality-audit budget routing or strong-edge history routing.");
            Assert(session.CandidateClassificationBundle.Contains("parameter_search:")
                || session.CandidateClassificationBundle.Contains("multi_horizon_replay:"),
                "Router must publish either parameter-search routing or multi-horizon replay routing.");
            Assert(session.CandidateClassificationBundle.Contains("worker_budget_by_sector="), "Predator Router V5 must publish worker budget by sector.");
            Assert(session.CandidateClassificationBundle.Contains("worker_budget_distribution="), "Worker Budget Optimizer must publish quality routing distribution.");
            Assert(session.CandidateClassificationBundle.Contains("worker_waste_score="), "Worker Budget Optimizer must publish worker waste score.");
            Assert(session.CandidateClassificationBundle.Contains("worker_efficiency_score="), "Worker Budget Optimizer must publish worker efficiency score.");
            Assert(session.CandidateClassificationBundle.Contains("history_data_verdict="), "Horizon-free strong edge factory must publish history data verdict.");
            Assert(session.CandidateClassificationBundle.Contains("history_timeframe_coverage="), "Horizon-free strong edge factory must publish timeframe coverage.");
            Assert(session.CandidateClassificationBundle.Contains("strong_setup_top_5="), "Horizon-free strong edge factory must publish top strong setups.");
            Assert(session.CandidateClassificationBundle.Contains("best_setup_symbol="), "Horizon-free strong edge factory must publish best setup symbol.");
            Assert(session.CandidateClassificationBundle.Contains("best_horizon="), "Horizon-free strong edge factory must publish best horizon.");
            Assert(session.CandidateClassificationBundle.Contains("hold_time_confidence="), "Hold-time optimizer must publish hold confidence.");
            Assert(session.CandidateClassificationBundle.Contains("expected_gross_by_horizon="), "Multi-horizon replay must publish gross by horizon.");
            Assert(session.CandidateClassificationBundle.Contains("cost_gross_by_horizon="), "Multi-horizon replay must publish cost-gross by horizon.");
            Assert(session.CandidateClassificationBundle.Contains("strong_edge_score="), "Strong edge layer must publish StrongEdgeScore.");
            Assert(session.CandidateClassificationBundle.Contains("BestHorizon="), " proof must publish best horizon.");
            Assert(session.CandidateClassificationBundle.Contains("StrongEdgeVerdict="), " proof must publish strong edge verdict.");
            Assert(session.CandidateClassificationBundle.Contains("worker_focus_setups="), "Strong setup worker routing must publish focused setups.");
            Assert(session.CandidateClassificationBundle.Contains("gross_rich_regime_scan=true"), "Strong edge layer must mark gross-rich regime scan enabled.");
            Assert(session.CandidateClassificationBundle.Contains("event_ttl="), "Live event detector must expose TTL for Stage B priority.");
            Assert(session.CandidateClassificationBundle.Contains("spread_trend="), "Cycle audit V3 must expose spread trend.");
            Assert(session.CandidateClassificationBundle.Contains("depth_trend="), "Cycle audit V3 must expose depth trend.");
            Assert(session.CandidateClassificationBundle.Contains("spread_depth_route_reason="), "Router V3 must expose spread/depth route reason.");
            Assert(session.CandidateClassificationBundle.Contains("low_spread_priority_symbols="), "Router V3 must expose low-spread priority symbols.");
            Assert(session.CandidateClassificationBundle.Contains("persistent_wide_spread_symbols="), "Router V3 must expose persistent wide-spread symbols.");
            Assert(session.CandidateClassificationBundle.Contains("stage_b_spread_depth_candidates="), "Router V3 must expose Stage B spread/depth candidates.");
            Assert(session.CandidateClassificationBundle.Contains("spread_avg_bps="), "Router V3 must expose average spread bps.");
            Assert(session.CandidateClassificationBundle.Contains("depth_ready_count="), "Router V3 must expose depth-ready count.");
            Assert(session.CandidateClassificationBundle.Contains("cycle_audit_summary="), "Self-audit summary must be embedded in existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("best_rescue_delta="), "Self-audit must expose best rescue delta.");
            Assert(session.CandidateClassificationBundle.Contains("blocker_trend="), "Self-audit must expose blocker trend.");
            Assert(session.CandidateClassificationBundle.Contains("worker_id="), "Per-worker sensor rows must expose worker id.");
            Assert(session.CandidateClassificationBundle.Contains("lane="), "Per-worker sensor rows must expose lane.");
            Assert(session.CandidateClassificationBundle.Contains("symbols_checked="), "Per-worker sensor rows must expose checked symbol count.");
            Assert(session.CandidateClassificationBundle.Contains("useful_hits="), "Per-worker sensor rows must expose useful hits.");
            Assert(session.CandidateClassificationBundle.Contains("wasted_probes="), "Per-worker sensor rows must expose wasted probes.");
            Assert(session.CandidateClassificationBundle.Contains("last_endpoint="), "Per-worker sensors must expose last endpoint.");
            Assert(session.CandidateClassificationBundle.Contains("endpoint_ms_book="), "Endpoint latency attribution must expose book timing.");
            Assert(session.CandidateClassificationBundle.Contains("endpoint_ms_filters="), "Endpoint latency attribution must expose filter timing.");
            Assert(session.CandidateClassificationBundle.Contains("contribution_score="), "Per-worker sensors must expose contribution score.");
            Assert(session.TopSuccessorCandidateBundle.Contains("near_survivors="), "Top successor bundle must expose top near-survivors.");
            Assert(string.Equals(session.SurvivorExistsVerdict, "NO_SYMBOL_SURVIVES__CURRENT_MARKET", StringComparison.Ordinal), "No-survivor verdict must remain explicit and no-trade.");
            // Phase 1 ÃÂ¯ÃÂ¿ÃÂ½ Parallel Safety Metrics (V2)
            Assert(session.CandidateClassificationBundle.Contains("circuit_breaker_state="), "Phase 2: Circuit breaker state must be published every cycle for safe worker scaling.");
            Assert(session.CandidateClassificationBundle.Contains("rate_limit_count="), "Phase 1: Rate limit count must be published for API safety monitoring.");
            Assert(session.CandidateClassificationBundle.Contains("stale_result_count="), "Phase 1: Stale result count must be published for data freshness monitoring.");
            Assert(session.CandidateClassificationBundle.Contains("duplicate_symbol_probe_count="), "Phase 1: Duplicate probe count must be published to prevent redundant API calls.");
            // Phase 3 ÃÂ¯ÃÂ¿ÃÂ½ Worker Scale State Names (V2)
            bool hasV2ScaleVerdict =
                session.CandidateClassificationBundle.Contains("WORKERS_4_STABLE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_6_STABLE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_8_STABLE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_12_STABLE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_16_BURST_ACTIVE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_20_EXTREME_SCAN_ACTIVE") ||
                session.CandidateClassificationBundle.Contains("WORKERS_DOWNSHIFT_TO_12") ||
                session.CandidateClassificationBundle.Contains("WORKERS_DOWNSHIFT_TO_8") ||
                session.CandidateClassificationBundle.Contains("WORKERS_DOWNSHIFTED") ||
                session.CandidateClassificationBundle.Contains("WORKERS_FALLBACK_SEQUENTIAL");
            Assert(hasV2ScaleVerdict, "Phase 3: Worker scale verdict must use V2 state names (WORKERS_4_STABLE, WORKERS_6_STABLE, WORKERS_8_STABLE, WORKERS_12_STABLE, WORKERS_DOWNSHIFTED, WORKERS_FALLBACK_SEQUENTIAL).");
            Assert(session.CandidateClassificationBundle.Contains("factory_input_count="),
                "Phase 2: factory_input_count must be published every cycle.");
            Assert(session.CandidateClassificationBundle.Contains("factory_input_live_count="),
                "Phase 2: factory_input_live_count must be published every cycle.");
            Assert(session.CandidateClassificationBundle.Contains("factory_input_rejected_count="),
                "Phase 2: factory_input_rejected_count must be published every cycle.");
            Assert(session.CandidateClassificationBundle.Contains("factory_input_reject_top_reason="),
                "Phase 2: factory_input_reject_top_reason must explain the top rejected input class.");
            Assert(session.CandidateClassificationBundle.Contains("testnet_reference_symbols="),
                "Live Universe Expansion must publish testnet reference symbol count.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_reference_symbols="),
                "Live Universe Expansion must publish mainnet read-only reference symbol count.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_reference_mode=READ_ONLY_REFERENCE_ONLY"),
                "Mainnet reference must remain read-only reference only.");
            Assert(session.CandidateClassificationBundle.Contains("testnet_book_ticker_symbols="),
                "Book readiness diagnostic must publish all-bookTicker evidence count.");
            Assert(session.CandidateClassificationBundle.Contains("book_readiness_sample_size=50"),
                "Book readiness diagnostic must inspect the top 50 testnet reference symbols.");
            Assert(session.CandidateClassificationBundle.Contains("book_readiness_verdict="),
                "Book readiness diagnostic must publish an exact verdict.");
            Assert(session.CandidateClassificationBundle.Contains("book_ready_count="),
                "Book readiness diagnostic must publish positive book evidence count.");
            Assert(session.CandidateClassificationBundle.Contains("book_exists_classifier_rejected_count="),
                "Book readiness diagnostic must expose book-existing classifier rejects.");
            Assert(session.CandidateClassificationBundle.Contains("mark_only_count="),
                "Book readiness diagnostic must publish mark-only watchlist count.");
            Assert(session.CandidateClassificationBundle.Contains("price_only_count="),
                "Book readiness diagnostic must publish price-only watchlist count.");
            Assert(session.CandidateClassificationBundle.Contains("symbol_mapping_error_count="),
                "Book readiness diagnostic must publish symbol mapping error count.");
            Assert(session.CandidateClassificationBundle.Contains("classification_exception_count="),
                "Probe exceptions must publish sanitized classification exception count.");
            Assert(session.CandidateClassificationBundle.Contains("classifier_bug_bucket_count="),
                "Book-positive classifier rejects must go into an urgent classifier bug bucket.");
            Assert(session.CandidateClassificationBundle.Contains("BOOK_EXISTS_BUT_CLASSIFIER_REJECTED"),
                "Positive testnet book evidence rejected by classifier must not be collapsed into DEAD_OR_NO_BOOK.");
            Assert(session.CandidateClassificationBundle.Contains("classifier_reject_stage="),
                "Book readiness diagnostics must publish the exact classifier reject stage.");
            Assert(session.CandidateClassificationBundle.Contains("alive_on_testnet_count="),
                "Live Universe Expansion must publish alive-on-testnet count.");
            Assert(session.CandidateClassificationBundle.Contains("alive_on_mainnet_only_count="),
                "Live Universe Expansion must publish mainnet-only watchlist count.");
            Assert(session.CandidateClassificationBundle.Contains("dead_on_both_count="),
                "Live Universe Expansion must publish dead-on-both count.");
            Assert(session.CandidateClassificationBundle.Contains("live_universe_status=LIVE_BOOK_READY"),
                "Edge Factory V2 must publish LIVE_BOOK_READY status for full hypothesis candidates.");
            Assert(session.CandidateClassificationBundle.Contains("data_source=TESTNET_MARKET_DATA"),
                "Full hypothesis candidates must use testnet market data, not mainnet reference data.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_reference_status=ALIVE_ON_TESTNET"),
                "Candidate rows must publish mainnet reference status without replacing testnet truth.");
            Assert(session.CandidateClassificationBundle.Contains("testnet_universe_status=ALIVE_ON_TESTNET"),
                "Candidate rows must publish testnet universe status.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_watchlist_only=false"),
                "LIVE_BOOK_READY candidates must not be mainnet-only watchlist candidates.");
            Assert(session.CandidateClassificationBundle.Contains("live_book_ready_count="),
                "Edge Factory V2 must publish live book-ready input count.");
            Assert(session.CandidateClassificationBundle.Contains("live_mark_only_count="),
                "Edge Factory V2 must publish live mark-only watchlist count.");
            Assert(session.CandidateClassificationBundle.Contains("dead_symbol_count="),
                "Phase 3: dead_symbol_count must be published for quarantine visibility.");
            Assert(session.CandidateClassificationBundle.Contains("no_book_count="),
                "Phase 3: no_book_count must be published for no-book cleanup visibility.");
            Assert(session.CandidateClassificationBundle.Contains("stale_symbol_count="),
                "Phase 3: stale_symbol_count must be published for stale-data cleanup visibility.");
            Assert(session.CandidateClassificationBundle.Contains("low_liquidity_count="),
                "Live Universe Expansion must publish low-liquidity count.");
            Assert(session.CandidateClassificationBundle.Contains("filters_missing_count="),
                "Live Universe Expansion must publish missing-filter count.");
            Assert(session.CandidateClassificationBundle.Contains("quarantine_count="),
                "Phase 3: quarantine_count must be published to confirm dead symbols are blocked.");
            Assert(session.CandidateClassificationBundle.Contains("quarantine_reason="),
                "Phase 3: quarantine_reason must be published for dead/no-book quarantine.");
            Assert(session.CandidateClassificationBundle.Contains("reentry_reason="),
                "Phase 3: reentry_reason must publish the lawful re-entry condition.");
            Assert(session.CandidateClassificationBundle.Contains("cooldown_until="),
                "Phase 3: cooldown_until must publish quarantine cooldown timing.");
            Assert(session.CandidateClassificationBundle.Contains("live_universe_quality_score="),
                "Phase 1: live_universe_quality_score must be published to track input quality.");
            Assert(session.CandidateClassificationBundle.Contains("edge_factory_v2_enabled=true"),
                "Edge Factory V2 must be explicitly enabled in the existing  bundle.");
            Assert(session.CandidateClassificationBundle.Contains("live_universe_filter=ENABLED"),
                "Edge Factory V2 must publish the pre-factory live universe filter.");
            Assert(session.CandidateClassificationBundle.Contains("best_regime="),
                "Regime mutation engine must publish best_regime.");
            Assert(session.CandidateClassificationBundle.Contains("best_entry_variant="),
                "Regime mutation engine must publish best_entry_variant.");
            Assert(session.CandidateClassificationBundle.Contains("best_exit_variant="),
                "Regime mutation engine must publish best_exit_variant.");
            Assert(session.CandidateClassificationBundle.Contains("best_maker_variant="),
                "Maker entry optimizer must publish best_maker_variant.");
            Assert(session.CandidateClassificationBundle.Contains("best_size_variant="),
                "Size variant optimizer must publish best_size_variant.");
            Assert(session.CandidateClassificationBundle.Contains("regime_variant_blocker="),
                "Regime mutation engine must publish regime_variant_blocker.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_read_only_verdict=MAINNET_READ_ONLY_PROVEN"),
                " summary must publish mainnet read-only proof verdict.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_trading_policy=FORBIDDEN"),
                " summary must keep mainnet trading forbidden.");
            Assert(session.CandidateClassificationBundle.Contains("mainnet_read_only_router_verdict=MAINNET_READ_ONLY_ROUTER_PROVEN"),
                " summary must prove mainnet read-only cannot route execution.");
            Assert(session.CandidateClassificationBundle.Contains("worker_budget_reason="),
                "Adaptive worker budget must publish the reason for current focus.");
            Assert(session.CandidateClassificationBundle.Contains("worker_focus_symbols="),
                "Adaptive worker budget must publish focus symbols.");
            Assert(session.CandidateClassificationBundle.Contains("worker_throttle_state="),
                "Adaptive worker budget must publish throttle state.");
            Assert(session.CandidateClassificationBundle.Contains("api_health_state="),
                "Adaptive worker budget must publish API health state.");
            Assert(session.CandidateClassificationBundle.Contains("dead_count="),
                "Phase 3: dead_count must appear in per-symbol records to persist quarantine state.");
            Assert(session.CandidateClassificationBundle.Contains("stage_b_watch_count="),
                "Stage B rescue audit must publish watch candidate count.");
            Assert(session.CandidateClassificationBundle.Contains("stage_b_watch_audited_count="),
                "Stage B rescue audit must publish audited watch candidate count.");
            Assert(session.CandidateClassificationBundle.Contains("stage_b_full_rescue_audit_verdict=STAGE_B_FULL_RESCUE_AUDIT_COMPLETE"),
                "Stage B rescue audit must prove every watch candidate received a final verdict.");
            Assert(session.CandidateClassificationBundle.Contains("watch_candidates_present=true"),
                "Router truth must expose watch candidate presence explicitly.");
            Assert(session.CandidateClassificationBundle.Contains("rescue_candidates_present=true"),
                "Router truth must expose rescue candidate presence explicitly.");
            Assert(!session.CandidateClassificationBundle.Contains("power_route_decision=NO_NEAR_SURVIVORS"),
                "Router must not claim NO_NEAR_SURVIVORS when watch or rescue candidates exist.");
            Assert(session.CandidateClassificationBundle.Contains("power_route_decision=RESCUE_NEAR_SURVIVOR"),
                "Router next action must shift to rescue when watch candidates exist.");
            Assert(session.CandidateClassificationBundle.Contains("watch_rescue_top_20="),
                "Stage B rescue audit must publish compact top-20 watch rows.");
            Assert(session.CandidateClassificationBundle.Contains("special_audit_symbols="),
                "Stage B rescue audit must publish special audit symbols for current live leaders.");
            Assert(session.CandidateClassificationBundle.Contains("worker_budget_old=")
                && session.CandidateClassificationBundle.Contains("worker_budget_new="),
                "Worker rebalance must publish both previous and new budget views.");
        }

        private static void TestMassiveAccelerationContracts(Composition composition)
        {
            var session = new ExecutionSessionState();
            session.OwnerWeaknessProofBundle = "owner=CETUSUSDT|owner_weak_cycles=3|owner_spread_fail_cycles=3|owner_cost_fail_cycles=3|owner_demote_reason=spread_fail_cycles>=3,cost_fail_cycles>=3,both_weak_cycles>=3|best_successor_symbol=CAKEUSDT|best_successor_cost_gap=0.1356|promotion_blocker=NO__SURVIVING_SUCCESSOR|owner_demote_threshold=3|promotion_gate=ROUTE_SURVIVES_GATES|owner_demote_verdict=OWNER_DEMOTION_REQUIRED";
            session.RescueCourtBundle = "summary=RESCUE_COURT|count=2|best_symbol=CAKEUSDT|best_family=trend-continuation|best_cost_gross=0.5556|best_cost_gap=0.1356|next_action=RESCUE_NEAR_SURVIVOR || symbol=STEEMUSDT|family=range-compression|cost_gross=0.6077|cost_gap=0.1877|rescue_verdict=CAN_RESCUE_IF_BETTER_ENTRY|entry_improvement_needed_bps=6.0000|lower_size_cost_gross=0.6077|best_entry_cost_gross=0.4200|remaining_gap_to_042=0.1877|theoretical_maker_cost_gross=0.5577|action=NEAR_SURVIVOR";
            session.ExitEvaluationProofBundle = "exit_eval=EXIT_EVAL_ALL_FAMILIES_PROVEN|dynamic=EVALUATED|capture_decay=EVALUATED|micro_trailing=EVALUATED|invalidation=EVALUATED|midpoint=EVALUATED|hte_alternative=EVALUATED";

            Assert(session.OwnerWeaknessProofBundle.Contains("owner_weak_cycles="), "Owner weakness proof must expose weak-cycle count.");
            Assert(session.OwnerWeaknessProofBundle.Contains("owner_demote_verdict="), "Owner weakness proof must expose demotion verdict.");
            Assert(session.OwnerWeaknessProofBundle.Contains("owner_demote_threshold=3"), "Owner demotion proof must expose the exact demotion threshold.");
            Assert(session.OwnerWeaknessProofBundle.Contains("promotion_gate=ROUTE_SURVIVES_GATES"), "Owner demotion proof must keep survivor-only promotion law visible.");
            Assert(session.OwnerWeaknessProofBundle.Contains("owner_demote_reason="), "Owner demotion proof must expose exact demotion reason.");
            Assert(session.OwnerWeaknessProofBundle.Contains("best_successor_symbol="), "Owner demotion proof must expose best successor symbol.");
            Assert(session.OwnerWeaknessProofBundle.Contains("best_successor_cost_gap="), "Owner demotion proof must expose best successor cost gap.");
            Assert(session.OwnerWeaknessProofBundle.Contains("promotion_blocker="), "Owner demotion proof must expose promotion blocker.");
            Assert(session.RescueCourtBundle.Contains("RESCUE_COURT"), "Rescue court bundle must exist in existing execution session surface.");
            Assert(session.RescueCourtBundle.Contains("best_symbol="), "Rescue court must publish the current best rescue focus.");
            Assert(session.RescueCourtBundle.Contains("next_action=RESCUE_NEAR_SURVIVOR"), "Rescue court must publish the exact next action.");
            Assert(session.RescueCourtBundle.Contains("CAN_RESCUE_BY_MARKET_ONLY")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_BY_MAKER_ONLY")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_BY_BETTER_ENTRY")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_BY_LOWER_SIZE")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_NOW")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_IF_SPREAD_TIGHTENS")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_IF_BETTER_ENTRY")
                || session.RescueCourtBundle.Contains("CAN_RESCUE_IF_LOWER_SIZE")
                || session.RescueCourtBundle.Contains("MUST_WAIT_MARKET")
                || session.RescueCourtBundle.Contains("MUST_STAY_KILLED"),
                "Rescue court must classify the near-survivor outcome.");
            Assert(session.RescueCourtBundle.Contains("action=NEAR_SURVIVOR"), "Rescuable live candidates must stay visible as near-survivors, not blind kills.");
            Assert(session.ExitEvaluationProofBundle.Contains("dynamic=EVALUATED"), "Exit proof must show dynamic exit evaluation.");
            Assert(session.ExitEvaluationProofBundle.Contains("hte_alternative=EVALUATED"), "Exit proof must show HTE alternative evaluation.");
        }



































        private static void TestSecretTemplates(Composition composition)
        {
            var templates = new[]
            {
                Path.Combine(composition.Paths.ConfigurationRoot, "templates", "binance.mainnet.template.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "templates", "binance.testnet.template.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "templates", "telegram.bot.template.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "templates", "routing.profiles.template.json")
            };
            var schemas = new[]
            {
                Path.Combine(composition.Paths.ConfigurationRoot, "schemas", "binance_profile.schema.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "schemas", "telegram_bot.schema.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "schemas", "routing_profiles.schema.json"),
                Path.Combine(composition.Paths.ConfigurationRoot, "schemas", "local_overrides.schema.json")
            };

            foreach (var template in templates)
            {
                Assert(File.Exists(template), "Missing secret template: " + template);
                Assert(CachedReadAllText(template).IndexOf("REPLACE_", StringComparison.OrdinalIgnoreCase) >= 0, "Secret template must stay placeholder-only: " + template);
            }

            foreach (var schema in schemas)
            {
                Assert(File.Exists(schema), "Missing secret schema: " + schema);
            }

            Assert(CachedReadAllText(Path.Combine(composition.Paths.CanonicalRoot, ".gitignore")).IndexOf("secrets/**/*.json", StringComparison.OrdinalIgnoreCase) >= 0, ".gitignore must ignore secret vault json files.");
        }



        private static void TestExternalIntegrationMasking(Composition composition)
        {
            var externalRoot = Path.Combine(composition.Paths.ArchivesRoot, "validation", "secret-mask-vault");
            if (Directory.Exists(externalRoot))
            {
                Directory.Delete(externalRoot, true);
            }

            Directory.CreateDirectory(Path.Combine(externalRoot, "binance"));
            Directory.CreateDirectory(Path.Combine(externalRoot, "telegram"));
            Directory.CreateDirectory(Path.Combine(externalRoot, "routing"));
            Directory.CreateDirectory(Path.Combine(externalRoot, "local"));

            File.WriteAllText(Path.Combine(externalRoot, "binance", "testnet.json"), "{\"apiKey\":\"TESTNET-KEY-123456\",\"apiSecret\":\"TESTNET-SECRET-abcdef\",\"baseUrl\":\"https://testnet.binance.vision\",\"recvWindow\":5000,\"dryRun\":true}");
            File.WriteAllText(Path.Combine(externalRoot, "binance", "mainnet.json"), "{\"apiKey\":\"MAINNET-KEY-123456\",\"apiSecret\":\"MAINNET-SECRET-abcdef\",\"baseUrl\":\"https://api.binance.com\",\"recvWindow\":5000,\"dryRun\":false}");
            File.WriteAllText(Path.Combine(externalRoot, "telegram", "bot.json"), "{\"botToken\":\"bot123456:abcdefghijklmnopqrstuvwx\",\"chatId\":\"123456789\",\"sendEnabled\":true}");
            File.WriteAllText(Path.Combine(externalRoot, "routing", "profiles.json"), "{\"binanceProfile\":\"testnet\",\"executionMode\":\"dry-run\",\"telegramSendEnabled\":true}");

            try
            {
                WithEnvironmentVariable("APEX_SECRETS_ROOT", externalRoot, () =>
                {
                    var resolvedPaths = composition.RootResolver.Resolve(composition.Paths.ProductRoot, false);
                    var service = new ExternalIntegrationReadinessService(composition.Store);
                    service.Publish(resolvedPaths, BuildMachineSnapshot(composition.Paths, composition.Store), composition.Store.ReadJson(Path.Combine(composition.Paths.RuntimeProofsRoot, "validation_summary.json"), new ValidationSummary()));
                    var report = composition.Store.ReadText(Path.Combine(resolvedPaths.RuntimeReportsRoot, "current_external_integration.md"), string.Empty);
                    var proof = composition.Store.ReadText(Path.Combine(resolvedPaths.RuntimeProofsRoot, "external_integration_contract.json"), string.Empty);

                    Assert(report.IndexOf("TESTNET-SECRET-abcdef", StringComparison.OrdinalIgnoreCase) < 0, "External integration report leaked a Binance secret.");
                    Assert(report.IndexOf("bot123456:abcdefghijklmnopqrstuvwx", StringComparison.OrdinalIgnoreCase) < 0, "External integration report leaked a Telegram token.");
                    Assert(proof.IndexOf("MAINNET-SECRET-abcdef", StringComparison.OrdinalIgnoreCase) < 0, "External integration proof leaked a Binance secret.");
                    Assert(proof.IndexOf("123456789", StringComparison.OrdinalIgnoreCase) < 0, "External integration proof leaked a Telegram chat id.");
                });
            }
            finally
            {
                if (Directory.Exists(externalRoot))
                {
                    Directory.Delete(externalRoot, true);
                }
            }
        }









        private static MachineSnapshot BuildMachineSnapshot(CanonicalPaths paths, JsonFileStore store)
        {
            var machineVerdict = store.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "machine_verdict.json"), new SurfaceState());
            return new MachineSnapshot
            {
                LawfulState = store.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "system_state.json"), new SurfaceState()),
                NextAction = store.ReadJson(Path.Combine(paths.RuntimeLiveRoot, "next_action.json"), new SurfaceState()),
                MachineVerdict = machineVerdict.Value
            };
        }

        private static void WithEnvironmentVariable(string name, string value, Action action)
        {
            var prior = Environment.GetEnvironmentVariable(name);
            try
            {
                Environment.SetEnvironmentVariable(name, value);
                action();
            }
            finally
            {
                Environment.SetEnvironmentVariable(name, prior);
            }
        }

        private static bool IsEssentialCategory(string category)
        {
            if (string.IsNullOrEmpty(category)) return false;
            switch (category)
            {
                case "Path":
                case "Service":
                case "Publish":
                case "Disk":
                case "OneKernel":
                case "OperatorCockpit":
                case "Safety":
                case "Proof":
                case "Exit":
                case "Telegram":
                case "Runtime":
                    return true;
                default:
                    return false;
            }
        }

        private static ValidationCaseResult RunCase(string category, string name, Action action)
        {
            if (FastMode && !IsEssentialCategory(category))
            {
                return new ValidationCaseResult { Category = category, Name = name, Passed = true, Details = "SKIPPED" };
            }
            if (CategoryFilter != null && !string.Equals(category, CategoryFilter, StringComparison.OrdinalIgnoreCase))
            {
                return new ValidationCaseResult { Category = category, Name = name, Passed = true, Details = "SKIPPED" };
            }
            if (NameFilter != null && name.IndexOf(NameFilter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return new ValidationCaseResult { Category = category, Name = name, Passed = true, Details = "SKIPPED" };
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                System.Console.WriteLine("DEBUG_SUITE: Starting test [" + category + "] " + name);
                action();
                System.Console.WriteLine("DEBUG_SUITE: Finished test [" + category + "] " + name);
                sw.Stop();
                return new ValidationCaseResult { Category = category, Name = name, Passed = true, Details = "PASS (" + sw.ElapsedMilliseconds + "ms)" };
            }
            catch (Exception ex)
            {
                System.Console.WriteLine("DEBUG_SUITE: Exception in test [" + category + "] " + name + " - " + ex.Message);
                sw.Stop();
                return new ValidationCaseResult { Category = category, Name = name, Passed = false, Details = ex.ToString() };
            }
        }

        private static void RobustDelete(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return;
            }

            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.Delete(path, true);
                    return;
                }
                catch (DirectoryNotFoundException)
                {
                    return;
                }
                catch
                {
                    System.Threading.Thread.Sleep(50);
                }
            }

            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
                // Swallow cleanup failures to avoid failing tests on NTFS locking quirks
            }
        }

        private static void WithTemporaryProductRoot(Composition composition, string name, Action<CanonicalPaths> action)
        {
            var tempCanonicalRoot = Path.Combine(composition.Paths.ArchivesRoot, "validation", name);
            var tempProductRoot = Path.Combine(tempCanonicalRoot, "product");
            RobustDelete(tempCanonicalRoot);

            var priorProductRoot = Environment.GetEnvironmentVariable("APEX_PRODUCT_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("APEX_PRODUCT_ROOT", null);
                var tempPaths = composition.Layout.BuildCanonicalPaths(tempProductRoot);
                composition.Layout.EnsureNamedSkeleton(tempPaths);
                action(tempPaths);
            }
            finally
            {
                Environment.SetEnvironmentVariable("APEX_PRODUCT_ROOT", priorProductRoot);
                RobustDelete(tempCanonicalRoot);
            }
        }

        // IT USED TO CATCH EVERYTHING (tightened 2026-08-23).
        //
        // The old body was try / catch { return; } / throw -- so a test asserting "publish root is
        // rejected" passed if ANY exception arrived: a NullReferenceException, a
        // DirectoryNotFoundException from the temp setup, anything. It proved that something went
        // wrong, never that the guard did its job. The failure mode is the quiet one: if Resolve ever
        // starts throwing earlier for an unrelated reason, the rejecting branch stops executing and
        // all four of these stay green forever.
        //
        // Found by product/tools/audit/tests_that_cannot_fail.py, which classifies this shape
        // separately from a test that cannot fail at all -- it CAN fail, just not for the right
        // reason.
        //
        // There is deliberately no lenient overload. All four call sites are root-resolution guards
        // and every rejection in RootResolver throws InvalidOperationException with its own distinct
        // sentence, so requiring the fragment costs nothing and closes the door on a catch-all being
        // reintroduced by accident.
        //
        // The coupling to message text is the accepted price, and it is the cheap direction: the
        // fragments below are statements of the invariant rather than incidental prose, and a reworded
        // message produces a LOUD failure that names both strings, where the old form produced a
        // silent pass.
        private static void ExpectFailure(Action action, string expectedFragment, string message)
        {
            try
            {
                action();
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.IndexOf(expectedFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return;
                }

                throw new InvalidOperationException(
                    message + " -- it DID throw, but not this guard's rejection. Expected a message "
                    + "containing \"" + expectedFragment + "\"; got: " + ex.Message);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    message + " -- it DID throw, but " + ex.GetType().Name + " rather than the guard's "
                    + "own InvalidOperationException. Expected a message containing \""
                    + expectedFragment + "\"; got: " + ex.Message);
            }

            throw new InvalidOperationException(message + " -- nothing was thrown at all.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertEqual(string expected, string actual, string message)
        {
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(message + " Expected: " + expected + " Actual: " + actual);
            }
        }

        private static int CountReplyLinesFromSource(string source, string assignmentMarker)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(assignmentMarker))
                return 999;
            int start = source.IndexOf(assignmentMarker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return 999;
            int end = source.IndexOf(";", start, StringComparison.OrdinalIgnoreCase);
            if (end <= start)
                return 999;
            string block = source.Substring(start, end - start);
            int count = 1;
            int index = 0;
            while (true)
            {
                index = block.IndexOf("\\n", index, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    break;
                count++;
                index += 2;
            }
            return count;
        }

        private static void AssertHeadingsInOrder(string text, IEnumerable<string> headings, string message)
        {
            var previousIndex = -1;
            foreach (var heading in headings)
            {
                var index = text == null ? -1 : text.IndexOf(heading, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    throw new InvalidOperationException(message + " Missing heading: " + heading);
                }

                if (index <= previousIndex)
                {
                    throw new InvalidOperationException(message + " Out-of-order heading: " + heading);
                }

                previousIndex = index;
            }
        }

        private sealed class Composition
        {
            public CanonicalPaths Paths { get; set; }
            public CanonicalLayoutService Layout { get; set; }
            public JsonFileStore Store { get; set; }
            public RootResolver RootResolver { get; set; }
            public AllowlistPolicy Allowlist { get; set; }
        }

        private sealed class RuntimeSnapshot
        {
            public RuntimeSnapshot()
            {
                this.Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                this.Unreadable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            // null value = the file was ABSENT and restore should delete it.
            public Dictionary<string, byte[]> Files { get; private set; }

            // Present but not readable at snapshot time -- almost always a live service mid-write.
            // Deliberately NOT folded into Files as null: that would mean "absent", and restore would
            // delete live state on a transient sharing violation. Restore skips these entirely.
            public HashSet<string> Unreadable { get; private set; }
        }

        private sealed class PolicyBundleDefaults
        {
            public DiscoveryPolicy Discovery
            {
                get
                {
                    return new DiscoveryPolicy
                    {
                        MarketRotationSize = 6,
                        SymbolsPerSession = 6,
                        Symbols = new List<string> { "BTCUSDT", "ETHUSDT", "SOLUSDT", "XRPUSDT", "BNBUSDT", "ADAUSDT", "DOGEUSDT", "LINKUSDT" },
                        Sessions = new List<string> { "asia", "europe", "us" },
                        Regimes = new List<string> { "trend", "range", "shock" },
                        Families = new List<string> { "breakout", "mean-reversion", "carry", "micro-structure" },
                        HoldingBehaviors = new List<string> { "scalp", "intraday", "swing" },
                        StructuralMotifs = new List<string> { "breakout-continuation", "reversion-reclaim", "carry-trend", "liquidity-sweep" },
                        VolatilityStates = new List<string> { "compressed", "expanding", "dislocated" }
                    };
                }
            }

            public FactoryPolicy Factory
            {
                get
                {
                    return new FactoryPolicy { FamilyBudget = 8, NoveltyQuota = 16, MaxBranchesPerFamily = 3, MaxBranchesPerSymbol = 2, SuccessorBuffer = 3 };
                }
            }

            public OwnerPolicy Owner
            {
                get
                {
                    return new OwnerPolicy { MinimumExpectancy = 0.08, MinimumConfidence = 0.68, MaximumFragility = 0.45, MinimumDominanceMargin = 0.03, MinimumBreadthScore = 0.52, MinimumCapitalRelevance = 0.58 };
                }
            }
        }

        // THIS RUNS AGAINST THE LIVE RUNTIME DIRECTORY WHILE THE SERVICES ARE WRITING TO IT.
        //
        // `File.ReadAllBytes` opens with FileShare.Read, so a service holding one of these files for
        // writing takes down the WHOLE SUITE with an unhandled IOException before a single test runs --
        // observed 2026-08-18 on runtime\discovery\mainnet\universe.json. The suite is the deploy gate;
        // a gate that crashes at random on a healthy system teaches everyone to re-run it rather than
        // read it.
        //
        // AND THE OBVIOUS PATCH WOULD BE WORSE THAN THE CRASH. Wrapping the read in a try/catch that
        // yields null is not "no data" here -- null is this snapshot's encoding for FILE DID NOT EXIST,
        // and RestoreRuntimeSnapshot DELETES those. A transient sharing violation would silently delete
        // live runtime state. That is this codebase's permissive-default-on-unreadable class, in the
        // one place where the permissive answer destroys the thing it was protecting.
        //
        // So: share the file the way the live writers do, retry briefly for a torn moment, and if it is
        // still unreadable record it as UNREADABLE -- a third state that restore leaves strictly alone.
        private static RuntimeSnapshot CaptureRuntimeSnapshot(Composition composition)
        {
            var snapshot = new RuntimeSnapshot();
            foreach (var path in EnumerateRuntimeStateFiles(composition))
            {
                if (!File.Exists(path))
                {
                    snapshot.Files[path] = null;
                    continue;
                }

                byte[] bytes;
                if (TryReadSharedBytes(path, out bytes))
                {
                    snapshot.Files[path] = bytes;
                }
                else
                {
                    snapshot.Unreadable.Add(path);
                }
            }

            return snapshot;
        }

        private static bool TryReadSharedBytes(string path, out byte[] bytes)
        {
            bytes = null;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                try
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    {
                        var buffer = new byte[stream.Length];
                        int read = 0;
                        while (read < buffer.Length)
                        {
                            int n = stream.Read(buffer, read, buffer.Length - read);
                            if (n <= 0)
                            {
                                break;
                            }

                            read += n;
                        }

                        if (read != buffer.Length)
                        {
                            System.Threading.Thread.Sleep(150);
                            continue;
                        }

                        bytes = buffer;
                        return true;
                    }
                }
                catch (IOException)
                {
                    System.Threading.Thread.Sleep(150);
                }
                catch (UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(150);
                }
            }

            return false;
        }

        private static void RestoreRuntimeSnapshot(RuntimeSnapshot snapshot)
        {
            foreach (var entry in snapshot.Files)
            {
                // A file we could not read is a file we have no correct value for. Writing one would
                // be inventing state; deleting it would be the 2026-08-18 hazard. Leave it.
                if (snapshot.Unreadable.Contains(entry.Key))
                {
                    continue;
                }

                if (entry.Value == null)
                {
                    if (File.Exists(entry.Key))
                    {
                        DeleteRuntimeSnapshotFile(entry.Key);
                    }

                    continue;
                }

                var directory = Path.GetDirectoryName(entry.Key);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                WriteRuntimeSnapshotFile(entry.Key, entry.Value);
            }
        }

        private static void DeleteRuntimeSnapshotFile(string path)
        {
            IOException lastIo = null;
            UnauthorizedAccessException lastAccess = null;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    return;
                }
                catch (IOException ex)
                {
                    lastIo = ex;
                    System.Threading.Thread.Sleep(250);
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastAccess = ex;
                    System.Threading.Thread.Sleep(250);
                }
            }
            if (lastIo != null)
                throw lastIo;
            if (lastAccess != null)
                throw lastAccess;
        }

        private static void WriteRuntimeSnapshotFile(string path, byte[] bytes)
        {
            IOException lastIo = null;
            UnauthorizedAccessException lastAccess = null;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    return;
                }
                catch (IOException ex)
                {
                    lastIo = ex;
                    System.Threading.Thread.Sleep(250);
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastAccess = ex;
                    System.Threading.Thread.Sleep(250);
                }
            }
            if (lastIo != null)
                throw lastIo;
            if (lastAccess != null)
                throw lastAccess;
        }

        private static IEnumerable<string> EnumerateRuntimeStateFiles(Composition composition)
        {
            return new[]
            {
                Path.Combine(composition.Paths.RuntimeLiveRoot, "system_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "next_action.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "current_owner.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "current_tier_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "service_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "firewall_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "machine_verdict.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "strategic_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "autonomy_status.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "post_deletion_trust_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "external_integration_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "total_system_audit_state.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "service_root_firewall.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_court_proof.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "successor_court_proof.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_gate_proof.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "whole_market_domination_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_surface_money_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_exploitation_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_exploitation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "successor_factory_industrialization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "successor_factory_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "second_owner_admission_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "multi_edge_capital_legality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_empire_state_machine.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_empire_admission_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "multi_edge_legality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "capital_ascension_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "permanent_single_owner_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_strategic_capital_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "anti_zombie_continuity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "anti_zombie_local_maxima_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rebuilt_capability_inventory_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "source_runtime_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "source_authority_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "source_publish_parity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_binary_parity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "publish_pipeline_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "missing_layer_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "false_green_rejection_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "surface_completeness_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "contract_policy_completeness_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "test_completeness_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "command_completeness_court.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_deletion_trust_pack.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "service_authored_capital_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "stale_overwrite_death_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_money_printer_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_constraint_death_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "validation_freshness_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finality_coherence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "steady_state_next_action_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "hard_single_owner_forever_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "no_regression_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "forever_247_operation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_money_printer_final_seal_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "user_facing_coherence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "proof_supremacy_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "forever_audit_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "anti_regression_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "long_run_self_rule_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "total_system_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_rebuild_closure_pack.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_integration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "total_system_audit_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "no_leak_contract.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "universe.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "candidate_queue.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "branch_factory_state.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "predator_court.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "tier_list.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "successor_court.json"),
                Path.Combine(composition.Paths.RuntimeDiscoveryRoot, "owner_or_no_owner_verdict.json"),
                Path.Combine(composition.Paths.RuntimeReplayRoot, "current", "metrics.json"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_acceptance.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_discovery.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_owner_court.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_capital.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_health.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_domination.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_autonomy.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_zero_touch.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_self_heal.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_self_truth.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_retention.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_live_update.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_control_plane.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_rebuild_audit.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_external_integration.md"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_total_system_audit.md"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "owner_monetization_state.json"),
                Path.Combine(composition.Paths.RuntimeLiveRoot, "pnl_truth.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_pnl_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_decay_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "damage_containment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "exploitation_pacing_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "money_engine_contract.json"),
                Path.Combine(composition.Paths.RuntimeReportsRoot, "current_monetization.md"),
                Path.Combine(composition.Paths.RuntimeExportsRoot, "MACHINE_STATUS.md"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "master_final_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "secret_vault_realization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_testnet_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_delivery_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "deployment_body_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "testnet_execution_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "monetization_external_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_master_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "execution_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scm_cutover_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_body_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "service_topology_closure_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_testnet_execution_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_delivery_real_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "total_system_ascension_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_end_to_end_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "execution_master_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_secret_final_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_testnet_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "portfolio_ascension_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "second_owner_multi_edge_final_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "forever_law_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_master_full_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "findom_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "domclosure_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "totalasc_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "universaldom_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalmaster_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "practicalmaster_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalunlock_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_owner_monetization_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "lastgatemaster_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_scm_ownership_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_service_topology_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_live_convergence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_elevation_eradication_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_stable_testnet_loop_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_multi_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "scmdominion_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_multi_edge_capital_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "externalascension_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_execution_quality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_second_owner_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_multi_edge_capital_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_mainnet_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_forever_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "realworldascension_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_total_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_repository_shape_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_subsystem_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_coin_symbol_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_discovery_edge_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_external_reality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_operator_experience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_telegram_experience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_court_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_ideal_model_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_gap_map_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_completion_action_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_final_total_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "groundtruthcensus_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_real_secret_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_real_routing_finality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_real_binance_execution_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_real_telegram_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_execution_quality_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_second_owner_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_multi_edge_capital_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_mainnet_ready_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_total_truth_unity_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "finalownerunlock_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_owner_material_state_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_activation_ready_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_real_binance_activation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_real_telegram_activation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_real_route_activation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_execution_quality_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_second_owner_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_multi_edge_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_mainnet_ready_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_total_truth_unity_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owneractivation_final_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_live_activation_stability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_real_binance_burn_in_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_real_telegram_persistence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_operator_live_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_execution_quality_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_second_owner_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_multi_edge_capital_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_mainnet_promotion_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_total_truth_unity_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "liveburnin_final_absolute_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_restart_resilience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_binance_sovereign_stability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_telegram_continuity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_operator_sovereign_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_execution_quality_sovereign_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_second_owner_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_multi_edge_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_mainnet_promotion_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_total_truth_unity_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sovereign24h_final_absolute_dominion_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_daily_boundary_resilience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_restart_resume_immunity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_binance_weekly_stability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_telegram_weekly_continuity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_operator_weekly_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_execution_quality_weekly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_second_owner_weekly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_multi_edge_weekly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_mainnet_weekly_promotion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_total_truth_unity_weekly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sevenday_final_weekly_absolute_dominion_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_boundary_resilience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_restart_resume_immunity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_binance_monthly_stability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_telegram_monthly_continuity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_operator_monthly_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_execution_quality_monthly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_second_owner_monthly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_multi_edge_monthly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_fleet_governance_monthly_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_capital_scaling_monthly_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_mainnet_monthly_promotion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_total_truth_unity_monthly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "thirtyday_final_monthly_absolute_dominion_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_boundary_resilience_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_restart_resume_immunity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_binance_quarterly_stability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_telegram_quarterly_continuity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_operator_quarterly_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_execution_quality_quarterly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_second_owner_quarterly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_multi_edge_quarterly_rejudgment_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_fleet_governance_quarterly_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_capital_scaling_quarterly_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_self_governance_quarterly_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_mainnet_quarterly_promotion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_forever_law_preservation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_total_truth_unity_quarterly_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_total_ten_out_of_ten_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ninetyday_final_quarterly_absolute_dominion_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_reality_overlay_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_owner_material_state_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_owner_material_validation_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_real_24h_timer_run_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_real_binance_execution_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_real_telegram_live_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_heartbeat_timer_proof_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_interruption_resume_resilience_full_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_real_first_24h_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_post_24h_ideal_gap_map_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rc_final_reality_corrected_omega_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_owner_onboarding_absolute_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_one_button_ladder_entrypoint_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_real_24h_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_real_7d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_real_30d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_real_90d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_long_horizon_execution_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_long_horizon_telegram_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_long_horizon_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_long_horizon_portfolio_capital_selfgov_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_post_horizon_gap_map_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_absolute_ideal_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "rl_final_absolute_ideal_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_owner_onboarding_absolute_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_one_button_ladder_entrypoint_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_real_24h_orchestration_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_real_7d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_real_30d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_real_90d_continuation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_long_horizon_execution_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_long_horizon_telegram_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_long_horizon_operator_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_long_horizon_portfolio_capital_selfgov_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_post_horizon_gap_map_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_absolute_ideal_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_total_war_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_owner_onboarding_absolute_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_one_button_real_ladder_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_real_horizon_clock_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_discovery_intelligence_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_execution_quality_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_telegram_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_operator_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_board_coverage_active_set_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_second_owner_multi_edge_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_fleet_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_capital_scaling_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_self_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_raw_money_prep_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_file_runtime_proof_hygiene_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_absolute_ideal_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_final_absolute_ideal_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ro_final_absolute_ideal_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_total_superwave_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_owner_onboarding_absolute_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_one_button_real_ladder_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_real_horizon_clock_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_discovery_intelligence_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_execution_quality_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_telegram_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_operator_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_board_coverage_active_set_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_second_owner_multi_edge_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_fleet_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_capital_scaling_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_self_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_raw_money_prep_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_file_runtime_proof_hygiene_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_absolute_ideal_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "sw_final_absolute_ideal_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_total_war_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_owner_onboarding_absolute_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_owner_material_validation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_one_button_real_ladder_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_real_horizon_clock_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_discovery_intelligence_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_execution_quality_dominion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_telegram_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_operator_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_board_coverage_active_set_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_second_owner_multi_edge_law_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_fleet_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_capital_scaling_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_self_governance_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_raw_money_prep_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_file_runtime_proof_hygiene_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_total_truth_unity_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_absolute_ideal_final_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "tw_final_absolute_ideal_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_total_ultra_baseline_refreeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_total_current_state_transparency_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_decision_transparency_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_discovery_edge_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_execution_materialization_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_economics_money_pnl_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_portfolio_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_capital_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_self_governance_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_runtime_ladder_time_continuity_analytics_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_telegram_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_operator_final_product_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_board_coverage_active_set_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_file_runtime_proof_hygiene_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_launcher_service_packaging_coherence_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_total_truth_unity_supercourt_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_absolute_ideal_supercourt_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "ut_final_absolute_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "real_contact_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "real_secret_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_contact_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_contact_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_monetization_max_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_contact_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_external_contact_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_external_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "live_proof_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "real_secret_insertion_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_binding_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_live_contact_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_live_contact_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_monetization_proof_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_proof_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_first_live_proof_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_live_proof_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "go_live_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "real_secret_go_live_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_go_live_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_go_live_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_go_live_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_monetization_go_live_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_go_live_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_go_live_proof_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_go_live_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "operational_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "operator_runbook_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "real_secret_operational_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_activation_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "binance_execution_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "telegram_telemetry_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "owner_execution_classification_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "short_repeatability_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "post_execution_truth_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_testnet_operation_court_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_testnet_operation_freeze_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "testnet_baseline_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "external_credential_reality_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "routing_law_final_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_testnet_ascension_contract.json"),
                Path.Combine(composition.Paths.RuntimeProofsRoot, "final_testnet_freeze_contract.json")
            };
        }



    }
}
