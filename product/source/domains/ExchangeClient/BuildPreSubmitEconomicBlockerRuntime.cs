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
        /// BuildPreSubmitEconomicBlockerRuntime: 7 members, 385 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class BuildPreSubmitEconomicBlockerRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal BuildPreSubmitEconomicBlockerRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            internal static string BuildPreSubmitEconomicBlocker(ExecutionSessionState session, string readback, bool fastMakerPrecheckPass)
            {
                return BuildPreSubmitEconomicBlocker(session, readback, fastMakerPrecheckPass, null);
            }

            internal static string BuildPreSubmitEconomicBlocker(ExecutionSessionState session, string readback, bool fastMakerPrecheckPass, CanonicalPaths paths)
            {
                if (session == null)
                    return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
                string safeReadback = SafeText(readback, string.Empty);
                string noTradeBlocker = BuildNoTradeCourtBlocker(session, safeReadback, fastMakerPrecheckPass);
                if (!string.Equals(noTradeBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return noTradeBlocker;
                if (!fastMakerPrecheckPass)
                    return "FAST_MAKER_PRECHECK_NOT_PASSED";
                string precheckState = FirstNonNone(ExtractDelimitedValue(safeReadback, "fast_maker_precheck_state"), "UNKNOWN");
                string precheckBlocker = FirstNonNone(ExtractDelimitedValue(safeReadback, "fast_maker_precheck_blocker"), "NONE");
                if (!string.Equals(precheckState, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(precheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return string.Equals(precheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase) ? "FAST_MAKER_PRECHECK_NOT_PASSED" : precheckBlocker;
                string readbackSide = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "best_side"),
                    ExtractDelimitedValue(safeReadback, "side"),
                    ExtractTargetSide(ExtractDelimitedValue(safeReadback, "target")),
                    "NO_TRADE");
                string finalSide = fastMakerPrecheckPass
                    ? readbackSide
                    : FirstNonNone(
                        session.FinalSideDecision,
                        readbackSide,
                        "NO_TRADE");
                if (string.Equals(finalSide, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    return "NO_TRADE_CAPITAL_PROTECTION";

                string contextBlocker = BuildEntryContextBlocker(safeReadback);
                if (!string.Equals(contextBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return contextBlocker;

                string liveLedgerBlocker = BuildLiveLedgerAdmissionBlocker(paths, session, safeReadback);
                if (!string.Equals(liveLedgerBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return liveLedgerBlocker;

                string strictSessionEconomicsBlocker = BuildStrictSessionEconomicBlocker(session, readback, fastMakerPrecheckPass);
                if (!string.Equals(strictSessionEconomicsBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    return strictSessionEconomicsBlocker;

                decimal readbackNet = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "fully_loaded_net"), 0m),
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_net"), 0m));
                // Fallback: kernel emits expected_net_bps — convert to USDT via position size
                if (readbackNet == 0m)
                {
                    decimal netBps2 = FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_net_bps"), 0m),
                        ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "expected_net_bps"), 0m));
                    if (netBps2 > 0m)
                    {
                        decimal sizeUsdt2 = FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeReadback, "size_usdt"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "size_usdt"), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(session.RiskSizingTruth ?? string.Empty, "size_usdt"), 0m),
                                    ParseDecimal(ExtractDelimitedValue(session.DecisionCardTruth ?? string.Empty, "size_usdt"), 0m))));
                        if (sizeUsdt2 > 0m)
                            readbackNet = Math.Round(sizeUsdt2 * netBps2 / 10000m, 4);
                    }
                }
                decimal readbackMakerNet = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "long_maker_net"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeReadback, "short_maker_net"), 0m),
                        ParseDecimal(ExtractDelimitedValue(safeReadback, "maker_expected_net"), 0m)));
                readbackMakerNet = FirstNonZeroDecimal(readbackMakerNet, readbackNet);
                decimal expectedNet = fastMakerPrecheckPass
                    ? FirstNonZeroDecimal(readbackNet, session.ExpectedFullyLoadedPnlUsdt)
                    : FirstNonZeroDecimal(session.ExpectedFullyLoadedPnlUsdt, readbackNet);
                decimal makerNet = fastMakerPrecheckPass
                    ? FirstNonZeroDecimal(readbackMakerNet, FirstNonZeroDecimal(session.LongMakerExpectedNetUsdt, expectedNet))
                    : FirstNonZeroDecimal(
                        session.LongMakerExpectedNetUsdt,
                        FirstNonZeroDecimal(readbackMakerNet, expectedNet));
                decimal margin = Math.Max(0m, session.FullyLoadedSafetyMarginUsdt);
                decimal expectedMove = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_move"), 0m),
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "expected_gross"), 0m));
                decimal totalCost = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "total_cost"), 0m),
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "cost"), 0m));
                if (totalCost > 0m && expectedMove <= 0m)
                    return "ENTRY_EXPECTED_MOVE_NOT_PROVEN_OVER_COST";
                if (totalCost > 0m && expectedMove > 0m)
                {
                    decimal moveCostRatio = Math.Round(expectedMove / totalCost, 4);
                    if (moveCostRatio < MinFullyLoadedMoveToCostRatio)
                        return "ENTRY_EXPECTED_MOVE_BELOW_COST_BREAKEVEN";
                }
                string makerAdmissionBlocker = FirstNonNone(
                    session.MakerAdmissionBlocker,
                    ExtractDelimitedValue(safeReadback, "maker_admission_blocker"),
                    "NONE");
                decimal readbackCostGross = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "cost_gross"),
                    ExtractDelimitedValue(safeReadback, "long_cost_gross"),
                    ExtractDelimitedValue(safeReadback, "short_cost_gross"),
                    "0"), 0m);
                decimal mtcForCostGross = ParseDecimal(ExtractDelimitedValue(safeReadback, "move_to_cost_ratio"), 0m);
                decimal costGrossFromMtc = mtcForCostGross > 0m ? Math.Round(1m / mtcForCostGross, 4) : 0m;
                decimal costGross = FirstNonZeroDecimal(readbackCostGross, FirstNonZeroDecimal(costGrossFromMtc, session.CostGrossRatio));
                decimal maxCostGross = BuildStrictMaxCostGross(session);
                if (costGross <= 0m)
                    return "UNKNOWN_COST_BLOCK";
                if (maxCostGross <= 0m)
                    return "UNKNOWN_COST_CAP_BLOCK";
                bool fullyLoadedAdmitted = string.Equals(session.FullyLoadedAdmissionVerdict, "FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase)
                    || (fastMakerPrecheckPass && expectedNet > 0m);
                bool makerAdmitted = string.Equals(session.MakerAdmissionVerdict, "MAKER_FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase)
                    || (fastMakerPrecheckPass && makerNet > margin && expectedNet > 0m);
                bool explicitCostPass = costGross > 0m && maxCostGross > 0m && costGross <= maxCostGross;
                bool staleCostGateBlocked = string.Equals(session.CostGrossGateVerdict, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                    && !explicitCostPass;
                bool costBlocked = staleCostGateBlocked
                    || (costGross > maxCostGross && maxCostGross > 0m);
                string costSymbol = FirstNonNone(
                    ExtractDelimitedValue(safeReadback, "symbol"),
                    ExtractTargetSymbol(ExtractDelimitedValue(safeReadback, "target")),
                    session.OwnerSymbol,
                    "NONE").Trim().ToUpperInvariant();
                string costCard = SafeText(session.DecisionCardTruth, "NONE");
                string costSide = FirstNonNone(
                    ExtractDecisionTruthValue(costCard, "executable_side"),
                    ExtractDecisionTruthValue(costCard, "idea_side"),
                    ExtractDelimitedValue(safeReadback, "side"),
                    ExtractDelimitedValue(safeReadback, "best_stable_side"),
                    "NO_TRADE");
                string costHorizon = FirstNonNone(
                    ExtractDecisionTruthValue(costCard, "horizon"),
                    ExtractDelimitedValue(safeReadback, "horizon"),
                    ExtractDelimitedValue(safeReadback, "best_stable_horizon"),
                    "NONE");
                RuntimeCanonicalCostModel exactCostObject = BuildRuntimeCanonicalCostModel(session, costCard, string.Empty, safeReadback, costSymbol + "_" + NormalizeDecisionSide(costSide) + "_" + costHorizon);
                string exactCostBlocker = BuildCanonicalCostGateText(exactCostObject);

                decimal requiredMakerNet = Math.Max(margin, MinFastMakerPrecheckNetUsdt);
                if (costBlocked)
                    return IsExactCostGrossBlocker(exactCostBlocker) ? exactCostBlocker : "COST_OBJECT_INCOMPLETE";
                if (expectedNet <= requiredMakerNet && makerNet <= requiredMakerNet)
                    return fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_FAILED_NET" : "FULLY_LOADED_ENTRY_DENIED";
                if (!makerAdmitted)
                    return FirstNonNone(makerAdmissionBlocker, fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_FAILED_NET" : "MAKER_FULLY_LOADED_ENTRY_DENIED");
                if (fastMakerPrecheckPass && makerNet <= requiredMakerNet)
                    return "FAST_MAKER_PRECHECK_FAILED_NET";
                if (!fastMakerPrecheckPass && !fullyLoadedAdmitted)
                    return "FULLY_LOADED_ENTRY_DENIED";
                return "NONE";
            }

            private static string BuildLiveLedgerAdmissionBlocker(CanonicalPaths paths, ExecutionSessionState session, string readback)
            {
                if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                    return "NONE";
                string symbol = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.Symbol),
                    BuildSymbolFromTarget(ExtractDelimitedValue(readback, ReadbackKeys.Target)),
                    session == null ? null : session.OwnerSymbol,
                    "NONE").Trim().ToUpperInvariant();
                if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "EXECUTION_DIAGNOSTIC_INCOMPLETE";
                LiveLedgerAdmissionSummary summary = BuildLiveLedgerAdmissionSummary(paths, symbol);
                if (summary.GlobalCount <= 0)
                    return "LIVE_LEDGER_NOT_READY";
                string currentReadback = SafeText(session == null ? null : session.SurvivorProductReadbackBundle, readback);
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_symbol", symbol);
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_count", summary.SymbolCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_avg_fl", summary.SymbolAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_avg", summary.SymbolAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_total_fl", summary.SymbolFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "live_global_admission_count", summary.GlobalCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "live_global_admission_avg_fl", summary.GlobalAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "clean_regime_state", summary.CleanRegimeState);
                currentReadback = SetDelimitedValue(currentReadback, "clean_global_admission_count", summary.CleanGlobalCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "clean_global_admission_avg_fl", summary.CleanGlobalAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "clean_symbol_admission_count", summary.CleanSymbolCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "clean_symbol_admission_avg_fl", summary.CleanSymbolAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "legacy_symbol_admission_count", summary.SymbolCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                currentReadback = SetDelimitedValue(currentReadback, "legacy_symbol_admission_avg_fl", summary.SymbolAvgFullyLoaded.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                string verdict = "LIVE_SYMBOL_PROBATION_ALLOWED";
                string blocker = "NONE";

                decimal mtc = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MoveToCostRatio), 0m),
                    session != null ? session.MoveCostRatio : 0m);
                if (mtc <= 0m && session != null)
                {
                    string scan = SafeText(session.CandidateScanTruth, string.Empty);
                    mtc = ParseDecimal(ExtractDelimitedValue(scan, "mtc"), 0m);
                }

                decimal explicitNet = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.LongMakerNet), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ShortMakerNet), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.MakerExpectedNet), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.FullyLoadedNet), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNet), 0m),
                                    session != null ? FirstNonZeroDecimal(session.LongMakerExpectedNetUsdt, session.ExpectedFullyLoadedPnlUsdt) : 0m)))));
                decimal bpsFallbackNet = 0m;
                if (explicitNet == 0m && session != null)
                {
                    decimal netBps = FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.ExpectedNetBps), 0m),
                        ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "expected_net_bps"), 0m));
                    if (netBps > 0m)
                    {
                        decimal sizeUsdt = FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(readback, ReadbackKeys.SizeUsdt), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(session.CandidateScanTruth ?? string.Empty, "size_usdt"), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(session.RiskSizingTruth ?? string.Empty, "size_usdt"), 0m),
                                    ParseDecimal(ExtractDelimitedValue(session.DecisionCardTruth ?? string.Empty, "size_usdt"), 0m))));
                        if (sizeUsdt > 0m)
                            bpsFallbackNet = Math.Round(sizeUsdt * netBps / 10000m, 4);
                    }
                }
                decimal net = FirstNonZeroDecimal(explicitNet, bpsFallbackNet);
                bool strongProbationEdge = mtc >= MinLiveLedgerProbationMtc && net >= MinLiveLedgerAdmissionExpectancyUsdt;
                if (summary.CleanGlobalCount > 0 && summary.CleanSymbolCount > 0 && summary.CleanSymbolAvgFullyLoaded < MinLiveLedgerAdmissionExpectancyUsdt)
                {
                    verdict = "CLEAN_SYMBOL_EXPECTANCY_BELOW_FLOOR";
                    blocker = summary.CleanSymbolFullyLoaded <= -2.0000m || (summary.CleanSymbolCount >= 5 && summary.CleanSymbolAvgFullyLoaded < -0.1000m) ? "LIVE_SYMBOL_QUARANTINE" : "LIVE_SYMBOL_EXPECTANCY_BELOW_FLOOR";
                }
                else if (summary.CleanGlobalCount >= MinCleanRegimeAdmissionSamples && summary.CleanGlobalAvgFullyLoaded < MinLiveLedgerAdmissionExpectancyUsdt && summary.CleanSymbolCount == 0 && !strongProbationEdge)
                {
                    verdict = "CLEAN_LEDGER_PROBATION_NEEDS_STRONG_EDGE";
                    blocker = "LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE";
                }
                else if (summary.GlobalCount >= MinLiveLedgerGlobalPromotionSamples && summary.SymbolCount > 0 && summary.SymbolAvgFullyLoaded < MinLiveLedgerAdmissionExpectancyUsdt && !strongProbationEdge && summary.CleanSymbolCount <= 0)
                {
                    verdict = "LIVE_SYMBOL_LEGACY_DRAG_PROBATION";
                    blocker = summary.SymbolFullyLoaded <= -2.0000m || (summary.SymbolCount >= 5 && summary.SymbolAvgFullyLoaded < -0.1000m) ? "LIVE_SYMBOL_LEGACY_DRAG_NEEDS_STRONG_EDGE" : "LIVE_SYMBOL_EXPECTANCY_BELOW_FLOOR";
                }
                else if (summary.GlobalCount >= MinLiveLedgerGlobalPromotionSamples && summary.GlobalAvgFullyLoaded < MinLiveLedgerAdmissionExpectancyUsdt && summary.CleanGlobalCount <= 0 && summary.SymbolCount == 0 && !strongProbationEdge)
                {
                    verdict = "LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE";
                    blocker = "LIVE_LEDGER_PROBATION_NEEDS_STRONG_EDGE";
                }
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_verdict", verdict);
                currentReadback = SetDelimitedValue(currentReadback, "live_symbol_admission_blocker", blocker);
                if (session != null)
                    session.SurvivorProductReadbackBundle = SanitizeHotSessionLegacyPublicText(currentReadback);
                return blocker;
            }

            private static LiveLedgerAdmissionSummary BuildLiveLedgerAdmissionSummary(CanonicalPaths paths, string symbol)
            {
                var summary = new LiveLedgerAdmissionSummary();
                try
                {
                    DateTime cleanStartedUtc;
                    bool cleanMarkerFound = TryBuildPostFixCleanRegimeStartUtc(paths, out cleanStartedUtc);
                    summary.CleanRegimeState = cleanMarkerFound ? "POST_FIX_CLEAN_REGIME_COLLECTING" : "POST_FIX_CLEAN_REGIME_MARKER_MISSING";
                    summary.CleanRegimeStartedUtc = cleanMarkerFound ? cleanStartedUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture) : "NONE";
                    string path = Path.Combine(paths.RuntimeLiveRoot, "live_economic_consequence_ledger.jsonl");
                    if (!File.Exists(path))
                        return summary;
                    string[] lines = File.ReadAllLines(path);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i];
                        if (string.IsNullOrWhiteSpace(line))
                            continue;
                        string rowSymbol = ExtractFlatJsonValue(line, "OwnerSymbol");
                        decimal fl = ParseDecimal(ExtractFlatJsonValue(line, "FullyLoadedPnlUsdt"), 0m);
                        string hasCost = ExtractFlatJsonValue(line, "EstimatedFullCostUsdt");
                        if (string.IsNullOrWhiteSpace(hasCost))
                            continue;
                        summary.GlobalCount++;
                        summary.GlobalFullyLoaded += fl;
                        if (string.Equals(rowSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                        {
                            summary.SymbolCount++;
                            summary.SymbolFullyLoaded += fl;
                        }
                        if (cleanMarkerFound && IsCleanRegimeLedgerLine(line, cleanStartedUtc))
                        {
                            summary.CleanGlobalCount++;
                            summary.CleanGlobalFullyLoaded += fl;
                            if (string.Equals(rowSymbol, symbol, StringComparison.OrdinalIgnoreCase))
                            {
                                summary.CleanSymbolCount++;
                                summary.CleanSymbolFullyLoaded += fl;
                            }
                        }
                    }
                    if (summary.GlobalCount > 0)
                        summary.GlobalAvgFullyLoaded = Math.Round(summary.GlobalFullyLoaded / summary.GlobalCount, 4);
                    if (summary.SymbolCount > 0)
                        summary.SymbolAvgFullyLoaded = Math.Round(summary.SymbolFullyLoaded / summary.SymbolCount, 4);
                    if (summary.CleanGlobalCount > 0)
                    {
                        summary.CleanGlobalAvgFullyLoaded = Math.Round(summary.CleanGlobalFullyLoaded / summary.CleanGlobalCount, 4);
                        summary.CleanRegimeState = summary.CleanGlobalAvgFullyLoaded >= MinLiveLedgerAdmissionExpectancyUsdt ? "POST_FIX_CLEAN_REGIME_ABOVE_FLOOR" : "POST_FIX_CLEAN_REGIME_BELOW_FLOOR";
                    }
                    if (summary.CleanSymbolCount > 0)
                        summary.CleanSymbolAvgFullyLoaded = Math.Round(summary.CleanSymbolFullyLoaded / summary.CleanSymbolCount, 4);
                }
                catch
                {
                }
                return summary;
            }

            private static bool TryBuildPostFixCleanRegimeStartUtc(CanonicalPaths paths, out DateTime startUtc)
            {
                startUtc = DateTime.MinValue;
                if (paths == null || string.IsNullOrWhiteSpace(paths.RuntimeLiveRoot))
                    return false;
                try
                {
                    var liveDir = new DirectoryInfo(paths.RuntimeLiveRoot);
                    if (liveDir.Parent == null || liveDir.Parent.Parent == null)
                        return false;
                    string productRoot = Path.Combine(liveDir.Parent.Parent.FullName, "product");
                    string exePath = Path.Combine(productRoot, "publish", "current", "APEX.exe");
                    if (!File.Exists(exePath))
                        return false;
                    startUtc = File.GetLastWriteTimeUtc(exePath);
                    return startUtc > DateTime.MinValue;
                }
                catch
                {
                    return false;
                }
            }

            private static bool IsCleanRegimeLedgerLine(string line, DateTime startUtc)
            {
                DateTime rowUtc;
                if (!TryGetLedgerEvidenceUtc(line, out rowUtc))
                    return false;
                return rowUtc >= startUtc;
            }

            private static bool TryGetLedgerEvidenceUtc(string line, out DateTime utc)
            {
                utc = DateTime.MinValue;
                string value = FirstNonNone(
                    ExtractFlatJsonValue(line, "ClosedAtUtc"),
                    ExtractFlatJsonValue(line, "RecordedAtUtc"),
                    ExtractFlatJsonValue(line, "EvaluatedAtUtc"),
                    ExtractFlatJsonValue(line, "CreatedAtUtc"),
                    "");
                if (string.IsNullOrWhiteSpace(value))
                    return false;
                DateTime parsed;
                if (!DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out parsed))
                    return false;
                utc = parsed.ToUniversalTime();
                return true;
            }

            private static string BuildEntryContextBlocker(string readback)
            {
                string safeReadback = SafeText(readback, string.Empty);
                decimal rfFit = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "regime_fit"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeReadback, "family_regime_fit"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeReadback, "oos_confidence"), 0m),
                            ParseDecimal(ExtractDelimitedValue(safeReadback, "confidence_score"), 0m))));
                decimal vfFit = FirstNonZeroDecimal(
                    ParseDecimal(ExtractDelimitedValue(safeReadback, "volatility_fit"), 0m),
                    FirstNonZeroDecimal(
                        ParseDecimal(ExtractDelimitedValue(safeReadback, "volatility_score"), 0m),
                        FirstNonZeroDecimal(
                            ParseDecimal(ExtractDelimitedValue(safeReadback, "maker_fill_score"), 0m),
                            FirstNonZeroDecimal(
                                ParseDecimal(ExtractDelimitedValue(safeReadback, "maker_fill_probability"), 0m),
                                FirstNonZeroDecimal(
                                    ParseDecimal(ExtractDelimitedValue(safeReadback, "liquidity_score"), 0m),
                                    ParseDecimal(ExtractDelimitedValue(safeReadback, "confidence_score"), 0m))))));
                if (rfFit > 0m && rfFit < 0.3000m)
                    return "ENTRY_CONTEXT_RF_FIT_BELOW_FLOOR";
                if (vfFit > 0m && vfFit < 0.3000m)
                    return "ENTRY_CONTEXT_VF_FIT_BELOW_FLOOR";
                return "NONE";
            }
        }
    }
}
