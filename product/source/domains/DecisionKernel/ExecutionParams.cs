namespace Apex.Domains.DecisionKernel
{
    using System;
    using System.IO;
    using System.Collections.Generic;
    using System.Web.Script.Serialization;

    // Flat execution-calibration config holder. Born in the horizon-removal teardown
    // (see architecture design docs, step 1): these values
    // used to live keyed-by-horizon inside the (now-deleted) legacy horizon optimizer, but they are not actually
    // horizon logic -- they are general sizing/maker-timing/exit-calibration constants
    // the funding-edge live executor still needs regardless of which edge is trading.
    // Sourced from edge_library.json's top-level "execution" block (a sibling of "risk",
    // not nested inside an edges[] entry -- EdgeLibrary.FromJsonString's edge splitter is a
    // naive non-nested-brace regex, so nesting a sub-object inside an edge block would break
    // edge parsing). Global for now, same as "risk"; not yet split per-edge.
    public static class ExecutionParams
    {
        private static readonly object lockObj = new object();
        private static bool loaded = false;

        private static int minHoldBeforeDynamicExitSec = 30;
        private static int primaryEntryPendingMaxAgeSec = 60;
        private static int passiveMakerMaxPendingAgeSec = 25;
        // EdgeLibrary-specific maker-entry patience (added 2026-07-19, execution-quality investigation):
        // deliberately separate from passiveMakerMaxPendingAgeSec (25s) above, which also gates the
        // LEGACY horizon session's entry re-price loop (FastLoopOrchestrator.SessionStateMachine.cs) --
        // widening the shared constant would have silently changed legacy timing behavior too, even
        // though legacy new-entries are retired (ExecutionParams.GetLegacyHorizonEntryRetired), out of
        // caution for any code path that might still read session.BuyPlacedAtUtc. EdgeLibrary's
        // funding-harvest edge holds positions ~48h -- a few extra minutes to let a passive maker order
        // actually get touched costs nothing material to the edge's alpha window, but 25s was observed
        // live to cancel maker entries on the vast majority of altcoin symbols before the market ever
        // traded through the resting price (confirmed: 22 real EL_ENTRY_* orders, 0 FILLED, 19 CANCELED
        // by this exact TTL sweep). 300s (5min) is a deliberately conservative first widening, not a
        // final answer -- extend further only with real observed fill-rate data justifying it.
        private static int elEntryMaxPendingAgeSec = 300;
        // How far to place the EdgeLibrary maker entry/exit INTO the spread, as a fraction from the passive
        // touch toward the far touch (0 = passive bid/ask like before; ~0.95 clamp = just inside the far
        // touch = most aggressive placement that still rests as a post-only maker and never crosses).
        // Added 2026-07-20: passive-touch entries measured 0% fill (237/237 cancelled at the 300s TTL,
        // priceTouched=false -- the market never traded down to a resting passive bid). For a 48h carry
        // edge with a ~185-270bps/trade cushion, fill CERTAINTY dwarfs a few bps of entry price, so placing
        // nearer the market is the correct trade. Default 0 keeps old behavior; config sets the live value.
        private static decimal elEntryAggressionPct = 0m;
        // POST-ONLY SAFETY MARGIN, in TICKS from the far touch (2026-08-04, real-money finding: 58% of
        // live entry attempts were rejected by Binance with -5022 "Due to the order could not be executed
        // as maker, the Post Only order will be rejected" -- 68 of 138 attempts in 24h). Root cause is a
        // race, not a formula error: elEntryAggressionPct is clamped to 0.95 inside AggressiveMakerPrice,
        // which parks the limit roughly one tick from the OPPOSITE touch, so any ordinary book movement
        // during the quote->place round trip (~100-300ms) makes the order marketable and post-only kills
        // it. Worse than the lost throughput is the SELECTION it induces: the attempts that survive are
        // disproportionately the ones where the book moved away from us, i.e. systematic adverse selection
        // on every real entry. Expressing the buffer in ticks (not as a fraction of spread) is what makes
        // it robust across both 1-tick and wide-spread symbols -- see ClampMakerPriceForPostOnly.
        private static int elMakerSafetyTicks = 2;
        private static int reduceOnlyExitRepriceAgeSec = 5;
        private static int maxMakerEntryWaitSecForAdmission = 60;
        private static int makerRouteProofFastSampleCadenceSec = 5;
        private static int fastScanCadenceSec = 90;
        private static int shadowScanCadenceSec = 75;

        private static decimal atrOffsetScale = 0.4m;
        private static decimal slRatio = 0.2m;
        private static decimal kellyScale = 0.6m;
        private static decimal atrTpGradientScale = 0.6m;
        private static decimal vpinThreshold = 999.0m;
        private static decimal decayThreshold = 99999.0m;
        private static decimal exitTouchLockDurationSec = 3.0m;
        private static decimal fallbackTpPct = 0.10m;
        private static decimal fallbackAtrBps = 15.0m;

        // REMOVED 2026-07-29: stallCheckTimeRatio/trailingArmRatio/maxHoldTimeMultiplier/minHoldTimeRatio/
        // maxHoldCeilingRatio/minCeilingRatio/fallbackTimeToTargetRatio confirmed dead -- parsed from config
        // but never read by any getter call anywhere in the codebase (grep audit). The real dynamic-exit
        // mechanism is EdgeLedger's trailing-MFE giveback (see edge-registry.md); these fields predated it
        // and were never wired to anything. Deleted rather than left as misleading config that looks live.
        private static decimal primaryMidpointCutThresholdPct = 0.01m;

        // Horizon-removal teardown, legacy-engine retirement (2026-07-15, operator-approved --
        // see architecture design docs and plan_v6 task #9/#10).
        // When true, the legacy horizon-vector engine's NEW-entry surfaces refuse to open any
        // new position -- EdgeLibrary (FastLoopOrchestrator.MultiEdgePoolRuntime.cs,
        // ExecuteEdgeLibraryOrders) becomes the sole live decision source for new entries.
        // This does NOT touch exit handling for positions the legacy engine already has open --
        // HandleEntryPending/HandlePositionActive/HandleExitPending and the legacy horizon-optimizer-derived
        // hold/stop timing keep running for those until they close naturally.
        //
        // UNCONDITIONAL since 2026-07-21 (legacy teardown, stage 1). This was a mutable field with a
        // config override kept "as an operational rollback escape hatch". That escape hatch was a live
        // re-arm switch: a single JSON key -- execution.legacyHorizonEntryRetired: false -- would put the
        // legacy entry engine back on the exchange, and nothing in the config surface said so. No config
        // in the repo or the runtime ever set it, so the rollback path was never exercised and never
        // tested, while the risk it carried grew with every step toward real money: re-arming a second,
        // unproven decision source on mainnet is exactly the failure nobody would choose deliberately.
        // Now a const -- the retirement cannot be undone by configuration, only by a code change that
        // goes through the build and the suite. Rollback is a deploy, not a JSON edit, which is the
        // correct cost for putting a retired trading engine back on the exchange.
        private const bool legacyHorizonEntryRetired = true;

        public static void Initialize(string customPath = null)
        {
            lock (lockObj)
            {
                // Reset to defaults, then overlay from config if present.
                minHoldBeforeDynamicExitSec = 30;
                primaryEntryPendingMaxAgeSec = 60;
                passiveMakerMaxPendingAgeSec = 25;
                elEntryMaxPendingAgeSec = 300;
                elEntryAggressionPct = 0m;
                elMakerSafetyTicks = 2;
                reduceOnlyExitRepriceAgeSec = 5;
                maxMakerEntryWaitSecForAdmission = 60;
                makerRouteProofFastSampleCadenceSec = 5;
                fastScanCadenceSec = 90;
                shadowScanCadenceSec = 75;

                atrOffsetScale = 0.4m;
                slRatio = 0.2m;
                kellyScale = 0.6m;
                atrTpGradientScale = 0.6m;
                vpinThreshold = 999.0m;
                decayThreshold = 99999.0m;
                exitTouchLockDurationSec = 3.0m;
                fallbackTpPct = 0.10m;
                fallbackAtrBps = 15.0m;

                primaryMidpointCutThresholdPct = 0.01m;

                string configPath = null;
                if (customPath != null && File.Exists(customPath))
                {
                    configPath = customPath;
                }
                else
                {
                    string controlPath = Path.Combine(Apex.Platform.RootResolution.ActiveModeResolver.ResolveCanonicalRoot(), "runtime", "control", "edge_library.json");
                    string defaultsPath = Path.Combine(Apex.Platform.RootResolution.ActiveModeResolver.ResolveCanonicalRoot(), "product", "configuration", "defaults", "edge_library.json");
                    if (File.Exists(controlPath))
                    {
                        configPath = controlPath;
                    }
                    else if (File.Exists(defaultsPath))
                    {
                        configPath = defaultsPath;
                    }
                }

                if (configPath != null)
                {
                    try
                    {
                        string jsonText = File.ReadAllText(configPath);
                        JavaScriptSerializer serializer = new JavaScriptSerializer();
                        serializer.MaxJsonLength = int.MaxValue;
                        Dictionary<string, object> config = serializer.Deserialize<Dictionary<string, object>>(jsonText);
                        if (config != null && config.ContainsKey("execution"))
                        {
                            Dictionary<string, object> execBlock = config["execution"] as Dictionary<string, object>;
                            if (execBlock != null)
                            {
                                ApplyExecutionBlock(execBlock);
                            }
                        }
                    }
                    catch
                    {
                        // Fall back to defaults on parsing error.
                    }
                }

                loaded = true;
            }
        }

        private static void ApplyExecutionBlock(Dictionary<string, object> execBlock)
        {
            if (execBlock.ContainsKey("minHoldBeforeDynamicExitSec")) minHoldBeforeDynamicExitSec = Convert.ToInt32(execBlock["minHoldBeforeDynamicExitSec"]);
            if (execBlock.ContainsKey("primaryEntryPendingMaxAgeSec")) primaryEntryPendingMaxAgeSec = Convert.ToInt32(execBlock["primaryEntryPendingMaxAgeSec"]);
            if (execBlock.ContainsKey("passiveMakerMaxPendingAgeSec")) passiveMakerMaxPendingAgeSec = Convert.ToInt32(execBlock["passiveMakerMaxPendingAgeSec"]);
            if (execBlock.ContainsKey("elEntryMaxPendingAgeSec")) elEntryMaxPendingAgeSec = Convert.ToInt32(execBlock["elEntryMaxPendingAgeSec"]);
            if (execBlock.ContainsKey("elEntryAggressionPct")) elEntryAggressionPct = Convert.ToDecimal(execBlock["elEntryAggressionPct"]);
            if (execBlock.ContainsKey("elMakerSafetyTicks")) elMakerSafetyTicks = Convert.ToInt32(execBlock["elMakerSafetyTicks"]);
            if (execBlock.ContainsKey("reduceOnlyExitRepriceAgeSec")) reduceOnlyExitRepriceAgeSec = Convert.ToInt32(execBlock["reduceOnlyExitRepriceAgeSec"]);
            if (execBlock.ContainsKey("maxMakerEntryWaitSecForAdmission")) maxMakerEntryWaitSecForAdmission = Convert.ToInt32(execBlock["maxMakerEntryWaitSecForAdmission"]);
            if (execBlock.ContainsKey("makerRouteProofFastSampleCadenceSec")) makerRouteProofFastSampleCadenceSec = Convert.ToInt32(execBlock["makerRouteProofFastSampleCadenceSec"]);
            if (execBlock.ContainsKey("fastScanCadenceSec")) fastScanCadenceSec = Convert.ToInt32(execBlock["fastScanCadenceSec"]);
            if (execBlock.ContainsKey("shadowScanCadenceSec")) shadowScanCadenceSec = Convert.ToInt32(execBlock["shadowScanCadenceSec"]);

            if (execBlock.ContainsKey("atrOffsetScale")) atrOffsetScale = Convert.ToDecimal(execBlock["atrOffsetScale"]);
            if (execBlock.ContainsKey("slRatio")) slRatio = Convert.ToDecimal(execBlock["slRatio"]);
            if (execBlock.ContainsKey("kellyScale")) kellyScale = Convert.ToDecimal(execBlock["kellyScale"]);
            if (execBlock.ContainsKey("atrTpGradientScale")) atrTpGradientScale = Convert.ToDecimal(execBlock["atrTpGradientScale"]);
            if (execBlock.ContainsKey("vpinThreshold")) vpinThreshold = Convert.ToDecimal(execBlock["vpinThreshold"]);
            if (execBlock.ContainsKey("decayThreshold")) decayThreshold = Convert.ToDecimal(execBlock["decayThreshold"]);
            if (execBlock.ContainsKey("exitTouchLockDurationSec")) exitTouchLockDurationSec = Convert.ToDecimal(execBlock["exitTouchLockDurationSec"]);
            if (execBlock.ContainsKey("fallbackTpPct")) fallbackTpPct = Convert.ToDecimal(execBlock["fallbackTpPct"]);
            if (execBlock.ContainsKey("fallbackAtrBps")) fallbackAtrBps = Convert.ToDecimal(execBlock["fallbackAtrBps"]);

            if (execBlock.ContainsKey("primaryMidpointCutThresholdPct")) primaryMidpointCutThresholdPct = Convert.ToDecimal(execBlock["primaryMidpointCutThresholdPct"]);
        }

        public static void ForceReinitialize()
        {
            lock (lockObj)
            {
                loaded = false;
                Initialize();
            }
        }

        private static void EnsureLoaded()
        {
            if (!loaded) Initialize();
        }

        public static int GetMinHoldBeforeDynamicExitSec() { EnsureLoaded(); return minHoldBeforeDynamicExitSec; }
        public static int GetPrimaryEntryPendingMaxAgeSec() { EnsureLoaded(); return primaryEntryPendingMaxAgeSec; }
        public static int GetPassiveMakerMaxPendingAgeSec() { EnsureLoaded(); return passiveMakerMaxPendingAgeSec; }
        public static int GetElEntryMaxPendingAgeSec() { EnsureLoaded(); return elEntryMaxPendingAgeSec; }
        public static decimal GetElEntryAggressionPct() { EnsureLoaded(); return elEntryAggressionPct; }
        public static int GetElMakerSafetyTicks() { EnsureLoaded(); return elMakerSafetyTicks; }
        public static int GetReduceOnlyExitRepriceAgeSec() { EnsureLoaded(); return reduceOnlyExitRepriceAgeSec; }
        public static int GetMaxMakerEntryWaitSecForAdmission() { EnsureLoaded(); return maxMakerEntryWaitSecForAdmission; }
        public static int GetMakerRouteProofFastSampleCadenceSec() { EnsureLoaded(); return makerRouteProofFastSampleCadenceSec; }
        public static int GetFastScanCadenceSec() { EnsureLoaded(); return fastScanCadenceSec; }
        public static int GetShadowScanCadenceSec() { EnsureLoaded(); return shadowScanCadenceSec; }

        public static decimal GetAtrOffsetScale() { EnsureLoaded(); return atrOffsetScale; }
        public static decimal GetSlRatio() { EnsureLoaded(); return slRatio; }
        public static decimal GetKellyScale() { EnsureLoaded(); return kellyScale; }
        public static decimal GetAtrTpGradientScale() { EnsureLoaded(); return atrTpGradientScale; }
        public static decimal GetVpinThreshold() { EnsureLoaded(); return vpinThreshold; }
        public static decimal GetDecayThreshold() { EnsureLoaded(); return decayThreshold; }
        public static decimal GetExitTouchLockDurationSec() { EnsureLoaded(); return exitTouchLockDurationSec; }
        public static decimal GetFallbackTpPct() { EnsureLoaded(); return fallbackTpPct; }
        public static decimal GetFallbackAtrBps() { EnsureLoaded(); return fallbackAtrBps; }

        public static decimal GetPrimaryMidpointCutThresholdPct() { EnsureLoaded(); return primaryMidpointCutThresholdPct; }
        public static bool GetLegacyHorizonEntryRetired() { EnsureLoaded(); return legacyHorizonEntryRetired; }

        // ---------------------------------------------------------------------------------
        // Horizon-removal teardown, stage 2 (2026-07-16, operator-approved override of the
        // closedCount>=30 gate in plan_v7_ideal_system.md -- see horizon_removal_manifest.md
        // Section B/C). The legacy horizon optimizer's SELECTION policy (which horizons are tradeable,
        // ActiveHorizons config, discovery_policy.json loading, ForceReinitialize) is dead:
        // the legacy engine can no longer open new positions (GetLegacyHorizonEntryRetired
        // above), so there is nothing left to select among. What survives here is pure DATA,
        // not policy -- a label->duration lookup so any legacy session/readback still carrying
        // an old horizon label (e.g. persisted "session.ProofOwnerHorizon") keeps working
        // identically until it naturally closes, plus a single fallback label used everywhere
        // the legacy engine previously needed "some horizon string" for IDs/telemetry.
        private const string FallbackHorizonLabel = "4h";

        public static string GetFallbackHorizonLabel() { return FallbackHorizonLabel; }

        // The genuinely "dumb" part that died: config-driven ActiveHorizons selection
        // (discovery_policy.json's "StrategyParameters.ActiveHorizons", ForceReinitialize,
        // the APEX_VALIDATION env-var branch that widened/narrowed which horizons were
        // "active"). Nothing selects among horizons to trade anymore -- EdgeLibrary has no
        // horizon concept, and the legacy engine can't open new positions. What's left here
        // is a constant, unconfigurable set of RECOGNIZED horizon label strings -- pure data,
        // not policy -- because legacy candidate-token parsing (compatibility board rows like
        // "SYMBOL_SIDE_30m") and straggler session readback still carry these labels and need
        // to recognize them as well-formed, regardless of which (if any) were ever "active".
        private static readonly string[] RecognizedHorizonLabelsArray = new[] { "5m", "15m", "30m", "1h", "2h", "4h", "8h" };
        private static readonly HashSet<string> RecognizedHorizonLabelsSet = new HashSet<string>(RecognizedHorizonLabelsArray, StringComparer.OrdinalIgnoreCase);

        public static string[] GetHorizonMenu() { return (string[])RecognizedHorizonLabelsArray.Clone(); }

        public static bool IsRecognizedHorizonLabel(string horizon)
        {
            return RecognizedHorizonLabelsSet.Contains(NormalizeHorizonLabel(horizon));
        }

        public static string NormalizeHorizonLabel(string horizon) { return KernelText.NormalizeHorizon(horizon); }

        public static decimal HorizonLabelToHours(string horizon)
        {
            string normalized = NormalizeHorizonLabel(horizon);
            if (string.IsNullOrEmpty(normalized) || normalized == "none")
            {
                return 1.0m;
            }
            try
            {
                int val = 0;
                char unit = 'm';
                for (int i = 0; i < normalized.Length; i++)
                {
                    if (char.IsDigit(normalized[i]))
                    {
                        val = val * 10 + (normalized[i] - '0');
                    }
                    else
                    {
                        unit = normalized[i];
                        break;
                    }
                }
                if (val > 0)
                {
                    if (unit == 'm')
                    {
                        return (decimal)val / 60m;
                    }
                    if (unit == 'h')
                    {
                        return (decimal)val;
                    }
                }
            }
            catch { }
            return 1.0m;
        }

        private static readonly Dictionary<string, int> legacyBaseHoldTimeSecMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "5m", 300 }, { "15m", 600 }, { "30m", 1200 }, { "1h", 2400 }, { "2h", 3600 }, { "4h", 7200 }, { "8h", 14400 },
        };

        private static readonly Dictionary<string, int> legacyMidpointCutSecMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "5m", 150 }, { "15m", 300 }, { "30m", 600 }, { "1h", 1200 }, { "2h", 1800 }, { "4h", 3600 }, { "8h", 7200 },
        };

        // Pure data lookup (not selection policy) -- preserves exact legacy numeric behavior
        // for any straggler session that still carries an old horizon label.
        public static int GetHoldTimeSecForHorizonLabel(string horizon)
        {
            string norm = NormalizeHorizonLabel(horizon);
            int val;
            if (legacyBaseHoldTimeSecMap.TryGetValue(norm, out val))
            {
                return val;
            }
            return (int)(HorizonLabelToHours(norm) * 3600m);
        }

        public static int GetMidpointCutSecForHorizonLabel(string horizon)
        {
            string norm = NormalizeHorizonLabel(horizon);
            int val;
            if (legacyMidpointCutSecMap.TryGetValue(norm, out val))
            {
                return val;
            }
            return Math.Max(180, (int)(HorizonLabelToHours(norm) * 1800m));
        }
    }
}
