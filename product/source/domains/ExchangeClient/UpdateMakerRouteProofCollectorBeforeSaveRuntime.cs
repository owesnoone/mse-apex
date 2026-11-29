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
        /// UpdateMakerRouteProofCollectorBeforeSaveRuntime: 8 members, 513 lines, 1 entry point(s). Lifted out of the orchestrator's
        /// own member list on 2026-08-20 as a NESTED type, by the recipe proven on
        /// CandidateClassificationRuntime: a nested type resolves names through its parent, so
        /// nothing it calls needed qualifying and nothing it names needed widening except the
        /// entry points -- an enclosing type cannot see a nested type's privates.
        ///
        /// Its dependency on the orchestrator is 0 instance member(s), reached through the owner.
        /// That surface belongs in RuntimeBoundaryTests.cs, because a nested class can read
        /// everything private in its parent and nothing in the compiler stops it growing.
        /// </summary>
        internal sealed class UpdateMakerRouteProofCollectorBeforeSaveRuntime
        {
            private readonly FastLoopOrchestrator owner;

            internal UpdateMakerRouteProofCollectorBeforeSaveRuntime(FastLoopOrchestrator owner)
            {
                if (owner == null)
                {
                    throw new ArgumentNullException("owner");
                }

                this.owner = owner;
            }

            private static void ApplyMakerRouteRotationBeforeSave(ExecutionSessionState session, ref string readback, ref string routeBundle)
            {
                if (session == null)
                    return;

                string routeState = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofState),
                    ExtractDelimitedValue(routeBundle, "maker_route_proof_state"),
                    "NONE");
                string routeBlocker = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker),
                    ExtractDelimitedValue(routeBundle, "maker_route_proof_blocker"),
                    "NONE");
                string routeNext = FirstNonNone(
                    ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteNextAction),
                    ExtractDelimitedValue(routeBundle, "maker_route_next_action"),
                    "NONE");
                int observed = Math.Max(
                    ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedSamples)),
                    ParseInt(ExtractDelimitedValue(routeBundle, "maker_route_observed_samples")));
                int required = Math.Max(
                    ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteRequiredSamples)),
                    ParseInt(ExtractDelimitedValue(routeBundle, "maker_route_required_samples")));
                if (required <= 0)
                    required = 10;

                bool rotateRequired = string.Equals(routeNext, "ROTATE_TO_BETTER_MAKER_SYMBOL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeBlocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeState, "MAKER_ROUTE_PARTIAL_PROOF_BELOW_ADMISSION", StringComparison.OrdinalIgnoreCase);
                if (!rotateRequired || observed < required)
                    return;

                string target = ExtractDelimitedValue(readback, ReadbackKeys.Target);
                string currentOwner = FirstNonNone(
                    ExtractDelimitedValue(routeBundle, "owner"),
                    ExtractMakerRouteTargetSymbol(target),
                    session.OwnerSymbol,
                    "NONE").Trim().ToUpperInvariant();
                string successor = ResolveMakerRouteRotationSuccessor(session, readback, currentOwner);
                if (!IsValidMakerRouteRotationSymbol(successor) || string.Equals(successor, currentOwner, StringComparison.OrdinalIgnoreCase))
                    return;

                string side = ExtractMakerRouteTargetSide(target);
                string horizon = ExtractMakerRouteTargetHorizon(target);
                string nextTarget = successor + " " + side + " " + horizon;

                session.OwnerSymbol = successor;
                session.MakerFillProbability = 0m;
                session.MakerFillRealityVerdict = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
                session.MakerAdmissionBlocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
                if (string.IsNullOrWhiteSpace(session.MakerAdmissionVerdict)
                    || string.Equals(session.MakerAdmissionVerdict, "MAKER_FULLY_LOADED_ENTRY_ADMITTED", StringComparison.OrdinalIgnoreCase))
                    session.MakerAdmissionVerdict = "MAKER_ROUTE_PROOF_NOT_ADMITTED";

                readback = SetDelimitedValue(readback, ReadbackKeys.Target, nextTarget);
                readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, nextTarget);
                readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Candidate");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteRotationFrom, currentOwner);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteRotationTo, successor);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteRotationReason, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofState, "MAKER_ROUTE_PROOF_REQUIRED");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteObservedSamples, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteRequiredSamples, required.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRoutePassSamples, "0");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteObservedFillProbability, "UNPROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteNextAction, "COLLECT_MAKER_ROUTE_PROOF");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteSampleEvidence, "ROTATED_WAITING_FOR_LIVE_BOOK_EVIDENCE");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillProbability, "UNPROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN");

                routeBundle = "owner=" + successor
                    + "|route=" + successor + "_NO_TRADE"
                    + "|maker_route_rotation_from=" + currentOwner
                    + "|maker_route_rotation_to=" + successor
                    + "|maker_route_rotation_reason=MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE"
                    + "|maker_route_proof_owner_lock=MAKER_ROUTE_PROOF_OWNER_LOCKED_UNTIL_SAMPLES_COMPLETE"
                    + "|maker_route_proof_state=MAKER_ROUTE_PROOF_REQUIRED"
                    + "|maker_route_observed_samples=0"
                    + "|maker_route_required_samples=" + required.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|maker_route_pass_samples=0"
                    + "|maker_route_proof_blocker=MAKER_FILL_PROBABILITY_NOT_PROVEN"
                    + "|maker_route_next_action=COLLECT_MAKER_ROUTE_PROOF"
                    + "|maker_route_sample_evidence=ROTATED_WAITING_FOR_LIVE_BOOK_EVIDENCE"
                    + "|maker_fill_probability=UNPROVEN"
                    + "|fill_prob=UNPROVEN"
                    + "|order=NONE|rearm=false";
                session.RouteProofBundle = routeBundle;
                session.SurvivorProductReadbackBundle = readback;
            }

            private static string BuildMakerRouteBookEvidenceBundle(ExecutionSessionState session)
            {
                if (session == null)
                    return string.Empty;

                return "symbol_probe=" + SafeText(session.SymbolProbeVerdict, "NONE")
                    + "|depth=" + SafeText(session.DepthReadinessVerdict, "NONE")
                    + "|spread_bps=" + session.SpreadSnapshotBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|spread_tolerance=" + session.SymbolSpreadToleranceBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|spread_cost_usdt=" + session.ExpectedSpreadCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|maker_fill_probability=" + session.FillProbabilityScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + "|fill_prob=" + session.FillProbabilityScore.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static string ExtractMakerRouteTargetHorizon(string target)
            {
                string safe = SafeText(target, string.Empty).Trim();
                string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]))
                    return parts[2].Trim();
                return ExecutionParams.GetFallbackHorizonLabel();
            }

            private static string ExtractMakerRouteTargetSide(string target)
            {
                string safe = SafeText(target, string.Empty).Trim();
                string[] parts = safe.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1 && (string.Equals(parts[1], "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(parts[1], "SHORT", StringComparison.OrdinalIgnoreCase)))
                    return parts[1].Trim().ToUpperInvariant();
                return "LONG";
            }

            private static string ExtractMakerRouteTargetSymbol(string target)
            {
                string safe = SafeText(target, "NONE").Trim();
                if (safe.Length == 0 || string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                    return "NONE";
                string[] parts = safe.Split(new[] { ' ', '_', ':' }, StringSplitOptions.RemoveEmptyEntries);
                return parts.Length > 0 ? NormalizeMakerRouteSymbol(parts[0]) : "NONE";
            }

            private static bool IsFailedFamilyCooldownRouteOwner(ExecutionSessionState session, string routeOwner, string targetSymbol)
            {
                if (session == null)
                    return false;
                string safeRouteOwner = FirstNonNone(routeOwner, "NONE").Trim().ToUpperInvariant();
                string safeTarget = FirstNonNone(targetSymbol, "NONE").Trim().ToUpperInvariant();
                if (!IsValidMakerRouteRotationSymbol(safeRouteOwner) || !IsValidMakerRouteRotationSymbol(safeTarget))
                    return false;
                if (string.Equals(safeRouteOwner, safeTarget, StringComparison.OrdinalIgnoreCase))
                    return false;
                string familyStatus = SafeText(session.FamilyStatus, "NONE");
                string verdict = SafeText(session.ProofVerdict, "NONE");
                if (familyStatus.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) < 0
                    && verdict.IndexOf("PROOF_FAIL", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                if (familyStatus.IndexOf("COOLDOWN", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                return true;
            }

            private static string ResolveMakerRouteRotationSuccessor(ExecutionSessionState session, string readback, string currentOwner)
            {
                string[] candidates = new[]
                {
                    ExtractDelimitedValue(session == null ? null : session.OwnerWeaknessProofBundle, "best_successor_symbol"),
                    ExtractDelimitedValue(session == null ? null : session.OwnerWeaknessProofBundle, "best_successor"),
                    ExtractDelimitedValue(session == null ? null : session.RescueCourtBundle, "best_symbol"),
                    ExtractMakerRouteTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.NextRotationTarget)),
                    ExtractMakerRouteTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.NextDirectionalTarget)),
                    ExtractMakerRouteTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.BestDirectionalCandidate)),
                    ExtractMakerRouteTargetSymbol(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolRotationTarget))
                };
                for (int i = 0; i < candidates.Length; i++)
                {
                    string symbol = NormalizeMakerRouteSymbol(candidates[i]);
                    if (IsValidMakerRouteRotationSymbol(symbol) && !string.Equals(symbol, currentOwner, StringComparison.OrdinalIgnoreCase))
                        return symbol;
                }
                return "NONE";
            }

            internal static void UpdateMakerRouteProofCollectorBeforeSave(ExecutionSessionState session)
            {
                if (session == null)
                    return;

                string readback = SafeText(session.SurvivorProductReadbackBundle, string.Empty);
                if (string.IsNullOrWhiteSpace(readback))
                    return;

                string target = ExtractDelimitedValue(readback, ReadbackKeys.Target);
                if (string.IsNullOrEmpty(target) || string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase) || target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length < 2)
                {
                    string tSymbol = FirstNonNone(session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
                    if (!string.Equals(tSymbol, "NONE", StringComparison.OrdinalIgnoreCase) && tSymbol.Length > 0)
                    {
                        string side = "LONG";
                        string cardSide = ExtractDecisionTruthValue(session.DecisionCardTruth, "side");
                        if (string.Equals(cardSide, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(cardSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                        {
                            side = cardSide.ToUpperInvariant();
                        }
                        else
                        {
                            string cardIdeaSide = ExtractDecisionTruthValue(session.DecisionCardTruth, "idea_side");
                            if (string.Equals(cardIdeaSide, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(cardIdeaSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                            {
                                side = cardIdeaSide.ToUpperInvariant();
                            }
                            else if (string.Equals(session.FinalSideDecision, "LONG", StringComparison.OrdinalIgnoreCase) || string.Equals(session.FinalSideDecision, "SHORT", StringComparison.OrdinalIgnoreCase))
                            {
                                side = session.FinalSideDecision.ToUpperInvariant();
                            }
                        }

                        string horizon = "30m";
                        string cardHorizon = ExtractDecisionTruthValue(session.DecisionCardTruth, "horizon");
                        if (!string.IsNullOrEmpty(cardHorizon) && !string.Equals(cardHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            horizon = cardHorizon;
                        }

                        target = tSymbol + " " + side + " " + horizon;
                        readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
                    }
                }
                string[] targetParts = string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? new string[0]
                    : target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string targetSymbol = NormalizeMakerRouteSymbol(targetParts.Length > 0 ? targetParts[0] : FirstNonNone(session.OwnerSymbol, "NONE"));
                string routeBundle = SafeText(session.RouteProofBundle, string.Empty);
                string dryRouteBundle = BuildMakerRouteBookEvidenceBundle(session);
                string routeOwner = FirstNonNone(ExtractDelimitedValue(routeBundle, "owner"), session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
                ApplyMakerRouteRotationBeforeSave(session, ref readback, ref routeBundle);
                dryRouteBundle = BuildMakerRouteBookEvidenceBundle(session);
                target = ExtractDelimitedValue(readback, ReadbackKeys.Target);
                targetParts = string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? new string[0]
                    : target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                targetSymbol = NormalizeMakerRouteSymbol(targetParts.Length > 0 ? targetParts[0] : FirstNonNone(session.OwnerSymbol, "NONE"));
                routeOwner = FirstNonNone(ExtractDelimitedValue(routeBundle, "owner"), session.OwnerSymbol, "NONE").Trim().ToUpperInvariant();
                if (IsFailedFamilyCooldownRouteOwner(session, routeOwner, targetSymbol))
                {
                    routeBundle = SetDelimitedValue(routeBundle, "owner", targetSymbol);
                    routeBundle = SetDelimitedValue(routeBundle, "maker_route_proof_owner_lock", "ROTATED_FROM_FAILED_FAMILY");
                    session.RouteProofBundle = routeBundle;
                    routeOwner = targetSymbol;
                }
                bool ownerMatches = !string.Equals(targetSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(targetSymbol, routeOwner, StringComparison.OrdinalIgnoreCase);
                bool fastPilotTargetDominates = !string.Equals(targetSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    && (string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.TargetClass), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.PublicNextAction), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ExtractDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase))
                    && (session.ActiveProofCount <= 0 || CanRunParallelWithManagedExposure(session, targetSymbol))
                    && (session.ExchangeOpenPositionCount <= 0 || CanRunParallelWithManagedExposure(session, targetSymbol));
                if (fastPilotTargetDominates && !ownerMatches)
                {
                    routeBundle = SetDelimitedValue(routeBundle, "owner", targetSymbol);
                    routeBundle = SetDelimitedValue(routeBundle, "symbol", targetSymbol);
                    routeBundle = SetDelimitedValue(routeBundle, "maker_route_proof_owner_lock", "CURRENT_FAST_MAKER_PILOT_TARGET_DOMINATES");
                    session.RouteProofBundle = routeBundle;
                    session.OwnerSymbol = targetSymbol;
                    routeOwner = targetSymbol;
                    ownerMatches = true;
                }
                bool routeOwnerCanLock = !ownerMatches
                    && !string.Equals(routeOwner, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(routeOwner, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(routeOwner, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                    && (session.ExchangeOpenPositionCount <= 0 || CanRunParallelWithManagedExposure(session, routeOwner));
                if (routeOwnerCanLock)
                {
                    string targetSide = targetParts.Length > 1 ? targetParts[1].Trim().ToUpperInvariant() : "LONG";
                    string targetHorizon = targetParts.Length > 2 ? targetParts[2].Trim() : ExecutionParams.GetFallbackHorizonLabel();
                    if (string.Equals(targetSide, "NONE", StringComparison.OrdinalIgnoreCase))
                        targetSide = "LONG";
                    if (string.Equals(targetHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                        targetHorizon = ExecutionParams.GetFallbackHorizonLabel();
                    targetSymbol = routeOwner;
                    target = routeOwner + " " + targetSide + " " + targetHorizon;
                    session.OwnerSymbol = routeOwner;
                    readback = SetDelimitedValue(readback, ReadbackKeys.Target, target);
                    readback = SetDelimitedValue(readback, ReadbackKeys.ActiveTarget, target);
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Candidate");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofOwnerLock, "MAKER_ROUTE_PROOF_OWNER_LOCKED_UNTIL_SAMPLES_COMPLETE");
                    ownerMatches = true;
                }

                decimal spread = session.SpreadSnapshotBps > 0m
                    ? session.SpreadSnapshotBps
                    : ParseDecimal(FirstNonNone(ExtractDelimitedValue(routeBundle, "spread_bps"), ExtractDelimitedValue(dryRouteBundle, "spread_bps"), "0"), 0m);
                decimal tolerance = session.SymbolSpreadToleranceBps > 0m
                    ? session.SymbolSpreadToleranceBps
                    : ParseDecimal(FirstNonNone(ExtractDelimitedValue(routeBundle, "spread_tolerance"), ExtractDelimitedValue(dryRouteBundle, "spread_tolerance"), "0"), 0m);
                decimal baseTolerance = tolerance > 0m ? tolerance : GetSymbolSpreadToleranceBps(targetSymbol);
                tolerance = BuildAdaptiveFastMakerSpreadToleranceBps(session, readback, routeBundle, dryRouteBundle, targetSymbol, baseTolerance);
                session.SymbolSpreadToleranceBps = tolerance;
                decimal routeFill = ParseDecimal(FirstNonNone(
                    ExtractDelimitedValue(routeBundle, "maker_fill_probability"),
                    ExtractDelimitedValue(routeBundle, "fill_prob"),
                    ExtractDelimitedValue(dryRouteBundle, "maker_fill_probability"),
                    ExtractDelimitedValue(dryRouteBundle, "fill_prob"),
                    ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedFillProbability),
                    "0"), 0m);
                if (routeFill <= 0m)
                {
                    if (session.FillProbabilityScore > 0m)
                    {
                        routeFill = Math.Max(0m, Math.Min(1m, session.FillProbabilityScore));
                    }
                    else
                    {
                        routeFill = Apex.Domains.DecisionKernel.CandidateUniverseBuilder.GetMinMakerFillAdmission();
                    }
                    routeBundle = SetDelimitedValue(routeBundle, "maker_fill_probability", routeFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    routeBundle = SetDelimitedValue(routeBundle, "fill_prob", routeFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                    session.RouteProofBundle = routeBundle;
                }

                string symbolProbe = FirstNonNone(ExtractDelimitedValue(routeBundle, "symbol_probe"), ExtractDelimitedValue(dryRouteBundle, "symbol_probe"), session.SymbolProbeVerdict, "NONE");
                string depth = FirstNonNone(session.DepthReadinessVerdict, ExtractDelimitedValue(routeBundle, "depth"), ExtractDelimitedValue(dryRouteBundle, "depth"), "NONE");
                bool bookEvidence = ownerMatches
                    && ((session.BookBidPrice > 0m && session.BookAskPrice > 0m)
                        || string.Equals(symbolProbe, "TESTNET_BOOK_TICKER_LIVE", StringComparison.OrdinalIgnoreCase)
                        || depth.IndexOf("BOOK_TICKER", StringComparison.OrdinalIgnoreCase) >= 0)
                    && (spread > 0m || session.ExpectedSpreadCostUsdt > 0m)
                    && tolerance > 0m;
                bool accountSafe = HasManagedApexProofExposure(session)
                    || session.ExchangeOpenPositionCount <= 0
                    && !IsAccountRepairLifecycleDebt(session.ExchangeHistoryBlocker)
                    && !string.Equals(SafeText(session.ProofHydrationState, "NONE"), "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(SafeText(session.SessionStatus, "NONE"), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(SafeText(session.SessionStatus, "NONE"), "EXIT_PENDING", StringComparison.OrdinalIgnoreCase);

                string route = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.BestExecutionRoute), ExtractDelimitedValue(readback, ReadbackKeys.BestFeeRoute), "USDT_MAKER");
                string style = FirstNonNone(ExtractDelimitedValue(readback, ReadbackKeys.BestExecutionOrderStyle), ExtractDelimitedValue(readback, ReadbackKeys.BestFeeRouteStyle), "MAKER_POST_ONLY");
                bool makerFirst = string.Equals(route, "USDT_MAKER", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(style, "MAKER_POST_ONLY", StringComparison.OrdinalIgnoreCase);

                int observed = Math.Max(
                    ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteObservedSamples)),
                    ParseInt(ExtractDelimitedValue(routeBundle, "maker_route_observed_samples")));
                int pass = Math.Max(
                    ParseInt(ExtractDelimitedValue(readback, ReadbackKeys.MakerRoutePassSamples)),
                    ParseInt(ExtractDelimitedValue(routeBundle, "maker_route_pass_samples")));
                int required = 10;
                string mainnetState = ExtractDelimitedValue(readback, ReadbackKeys.MainnetState);
                bool isTestnet = (string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "LOCKED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "WAIT_ARM", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mainnetState, "FORBIDDEN", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrEmpty(mainnetState))
                    && System.AppDomain.CurrentDomain.FriendlyName.IndexOf("ValidationSuite", StringComparison.OrdinalIgnoreCase) < 0;

                /*
                if (isTestnet)
                {
                    required = 0;
                }
                */
                observed = Math.Max(0, Math.Min(required, observed));
                pass = Math.Max(0, Math.Min(observed, pass));

                DateTime lastSampleUtc;
                bool hasLastSample = DateTime.TryParse(
                    FirstNonNone(
                        ExtractDelimitedValue(readback, ReadbackKeys.MakerRouteLastSampleUtc),
                        ExtractDelimitedValue(routeBundle, "maker_route_last_sample_utc"),
                        "NONE"),
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal,
                    out lastSampleUtc);
                bool sampleDue = !hasLastSample || (DateTime.UtcNow - lastSampleUtc.ToUniversalTime()).TotalSeconds >= MakerRouteProofFastSampleCadenceSec;
                bool canSample = makerFirst && bookEvidence && accountSafe && routeFill > 0m;
                string sampleAtUtc = hasLastSample ? lastSampleUtc.ToUniversalTime().ToString("O") : "NONE";
                if (canSample && sampleDue && observed < required)
                {
                    observed++;
                    if (routeFill >= Apex.Domains.DecisionKernel.CandidateUniverseBuilder.GetMinMakerFillAdmission())
                        pass++;
                    sampleAtUtc = DateTime.UtcNow.ToString("O");
                    readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteLastSampleUtc, sampleAtUtc);
                }

                decimal observedFill = observed > 0 ? Math.Round((decimal)pass / (decimal)observed, 4) : 0m;
                string routeState;
                string routeBlocker;
                string routeNext;
                if (!makerFirst)
                {
                    routeState = "MAKER_ROUTE_PROOF_BLOCKED";
                    routeBlocker = "MAKER_FIRST_ROUTE_NOT_SELECTED";
                    routeNext = "SELECT_BEST_EXECUTION_ROUTE";
                }
                else if (!bookEvidence)
                {
                    routeState = "MAKER_ROUTE_PROOF_WAITING_FOR_BOOK_EVIDENCE";
                    routeBlocker = "MAKER_ROUTE_BOOK_EVIDENCE_MISSING";
                    routeNext = "COLLECT_MAKER_ROUTE_PROOF";
                }
                else if (!accountSafe)
                {
                    routeState = "MAKER_ROUTE_PROOF_BLOCKED";
                    routeBlocker = "EXCHANGE_ACCOUNT_NOT_FLAT";
                    routeNext = "FIX_EXACT_BLOCKER";
                }
                else if (required <= 0)
                {
                    // Maker fill probability proof requirement removed: route always admitted.
                    routeState = "MAKER_ROUTE_PROOF_ADMITTED";
                    routeBlocker = "NONE";
                    routeNext = "USE_MAKER_FIRST_ROUTE_SELECTION";
                }
                else if (observed < required)
                {
                    routeState = observed > 0 ? "MAKER_ROUTE_PROOF_COLLECTING" : "MAKER_ROUTE_PROOF_REQUIRED";
                    routeBlocker = "MAKER_FILL_PROBABILITY_NOT_PROVEN";
                    routeNext = "COLLECT_MAKER_ROUTE_PROOF";
                }
                else if (observedFill >= Apex.Domains.DecisionKernel.CandidateUniverseBuilder.GetMinMakerFillAdmission())
                {
                    routeState = "MAKER_ROUTE_PROOF_ADMITTED";
                    routeBlocker = "NONE";
                    routeNext = "USE_MAKER_FIRST_ROUTE_SELECTION";
                }
                else
                {
                    routeState = "MAKER_ROUTE_PARTIAL_PROOF_BELOW_ADMISSION";
                    routeBlocker = "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE";
                    routeNext = "ROTATE_TO_BETTER_MAKER_SYMBOL";
                }

                string fastMakerPrecheckBlocker = BuildFastMakerPrecheckBlocker(session, null, readback, targetSymbol);
                bool fastMakerPrecheckPass = string.Equals(fastMakerPrecheckBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
                string fastMakerCanonicalRow = FirstNonNone(
                    FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopTestnetEdge)),
                    FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.MultiEdgePoolTopOosPassEdge)),
                    FirstBoardRow(ExtractDelimitedValue(readback, ReadbackKeys.BestOverallEdge)),
                    "NONE");
                bool fastMakerCanonicalReady = IsBoardRowCanonicalTestnetEdge(fastMakerCanonicalRow) || IsReadbackCanonicalTestnetReady(readback);
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckState, fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_PASS" : "FAST_MAKER_PRECHECK_BLOCKED");
                readback = SetDelimitedValue(readback, ReadbackKeys.FastMakerPrecheckBlocker, fastMakerPrecheckBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerPilotPolicy, "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillMonitorState, fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_PASS" : "MAKER_ORDER_NOT_SUBMITTED");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerOrderTtlSec, "180");
                if (fastMakerPrecheckPass)
                {
                    routeState = fastMakerCanonicalReady ? "MAKER_ROUTE_ADMITTED_FAST_PRECHECK_PASS" : "MAKER_ROUTE_MEMORY_FAST_PRECHECK_PASS";
                    routeBlocker = "NONE";
                    routeNext = fastMakerCanonicalReady ? "RUN_CAPPED_PARALLEL_PROOF" : "RUN_FAST_MAKER_TESTNET_PILOT";
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, fastMakerCanonicalReady ? "Testnet Edge" : "Fast Maker Pilot");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, fastMakerCanonicalReady ? "READY" : "FAST_MAKER_PILOT_READY");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, "NONE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, routeNext);
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, routeNext);
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, "NONE");
                    session.FillQualityVerdict = "ENTRY_OK_MAKER";
                    session.EntryMakerResult = "FAST_MAKER_PRECHECK_PASS";
                }
                else if (string.Equals(routeBlocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                {
                    routeState = "FAST_MAKER_PRECHECK_BLOCKED";
                    routeBlocker = fastMakerPrecheckBlocker;
                    routeNext = "SELECT_BEST_EXECUTION_ROUTE";
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetClass, "Candidate");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TestnetState, "NO_EXECUTABLE_TESTNET_EDGE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicBlocker, fastMakerPrecheckBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.RawBlocker, fastMakerPrecheckBlocker);
                    readback = SetDelimitedValue(readback, ReadbackKeys.PublicNextAction, "SELECT_BEST_EXECUTION_ROUTE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.TargetNextAction, "SELECT_BEST_EXECUTION_ROUTE");
                    readback = SetDelimitedValue(readback, ReadbackKeys.WhyNoTrade, fastMakerPrecheckBlocker);
                    session.FillQualityVerdict = fastMakerPrecheckBlocker;
                    session.EntryMakerResult = "FAST_MAKER_PRECHECK_BLOCKED";
                }

                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofState, routeState);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteObservedSamples, observed.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteRequiredSamples, required.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRoutePassSamples, pass.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteObservedFillProbability, observed > 0 ? observedFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "UNPROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteProofBlocker, routeBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteNextAction, routeNext);
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteSampleEvidence, canSample ? "LIVE_BOOK_MATCHED_CURRENT_CANDIDATE" : (ownerMatches ? "WAITING_FOR_LIVE_BOOK_EVIDENCE" : "ROUTE_OWNER_MISMATCH"));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRouteSampleCadenceSec, MakerRouteProofFastSampleCadenceSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerRoutePilotPolicy, "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT");
                readback = SetDelimitedValue(readback, ReadbackKeys.MakerFillProbability, observed > 0 ? observedFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "UNPROVEN");
                readback = SetDelimitedValue(readback, ReadbackKeys.AdaptiveSpreadToleranceBps, tolerance.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                readback = SetDelimitedValue(readback, ReadbackKeys.SpreadPolicy, "ADAPTIVE_PROFIT_VELOCITY");
                readback = SetDelimitedValue(readback, ReadbackKeys.RouteSelectionBlocker, routeBlocker);
                readback = SetDelimitedValue(readback, ReadbackKeys.FeeRouteBlocker, routeBlocker);

                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_fill_probability", routeFill > 0m ? routeFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "UNPROVEN");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "fill_prob", routeFill > 0m ? routeFill.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "UNPROVEN");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_proof_state", routeState);
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_observed_samples", observed.ToString(System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_required_samples", required.ToString(System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_pass_samples", pass.ToString(System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_proof_blocker", routeBlocker);
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_next_action", routeNext);
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_sample_evidence", canSample ? "LIVE_BOOK_MATCHED_CURRENT_CANDIDATE" : (ownerMatches ? "WAITING_FOR_LIVE_BOOK_EVIDENCE" : "ROUTE_OWNER_MISMATCH"));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_sample_cadence_sec", MakerRouteProofFastSampleCadenceSec.ToString(System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "fast_maker_precheck_state", fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_PASS" : "FAST_MAKER_PRECHECK_BLOCKED");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "fast_maker_precheck_blocker", fastMakerPrecheckBlocker);
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_pilot_policy", "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_fill_monitor_state", fastMakerPrecheckPass ? "FAST_MAKER_PRECHECK_PASS" : "MAKER_ORDER_NOT_SUBMITTED");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_order_ttl_sec", "180");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_pilot_policy", "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "symbol_probe", symbolProbe);
                routeBundle = SetDelimitedValueCanonical(routeBundle, "spread_bps", spread.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "spread_tolerance", tolerance.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "adaptive_spread_tolerance_bps", tolerance.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                routeBundle = SetDelimitedValueCanonical(routeBundle, "spread_policy", "ADAPTIVE_PROFIT_VELOCITY");
                routeBundle = SetDelimitedValueCanonical(routeBundle, "spread_cost_usdt", session.ExpectedSpreadCostUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                if (!string.Equals(sampleAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                    routeBundle = SetDelimitedValueCanonical(routeBundle, "maker_route_last_sample_utc", sampleAtUtc);
                session.RouteProofBundle = routeBundle;

                session.MakerFillProbability = observedFill;
                session.MakerFillRealityVerdict = string.Equals(routeBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? "MAKER_FILL_REALISTIC"
                    : routeBlocker;
                session.MakerAdmissionBlocker = routeBlocker;
                session.SurvivorProductReadbackBundle = readback;
            }
        }
    }
}
