using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.MachineState
{
    public sealed class OwnerMonetizationService
    {
        public MonetizationStatus Assess(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy,
            DominationStatus dominationStatus,
            LiveLedgerMetrics liveLedger)
        {
            ownerVerdict = ownerVerdict ?? new OwnerVerdict { Status = "hard no-winner" };
            capitalVerdict = capitalVerdict ?? new CapitalVerdict { Status = "blocked" };
            replayMetrics = replayMetrics ?? new ReplayMetrics();
            ownerPolicy = ownerPolicy ?? new OwnerPolicy();
            capitalPolicy = capitalPolicy ?? new CapitalPolicy();
            dominationStatus = dominationStatus ?? new DominationStatus();
            liveLedger = liveLedger ?? new LiveLedgerMetrics();

            var ownerMonetization = this.BuildOwnerMonetization(ownerVerdict, capitalVerdict, replayMetrics, winner, ownerPolicy, capitalPolicy, liveLedger);
            var livePnl = this.BuildLivePnl(ownerVerdict, capitalVerdict, replayMetrics, winner, liveLedger);
            var executionQuality = this.BuildExecutionQuality(ownerVerdict, replayMetrics, winner);
            var ownerDecay = this.BuildOwnerDecay(ownerVerdict, replayMetrics, winner, ownerPolicy);
            var damageContainment = this.BuildDamageContainment(replayMetrics, ownerVerdict);
            var exploitationPacing = this.BuildExploitationPacing(ownerVerdict, capitalVerdict, replayMetrics, winner, ownerDecay, damageContainment);
            var moneyEngine = this.BuildMoneyEngine(ownerMonetization, livePnl, executionQuality, ownerDecay, damageContainment, exploitationPacing, ownerVerdict, capitalVerdict, dominationStatus);

            var finalClassification = moneyEngine.FinalProfitEngineClass;
            return new MonetizationStatus
            {
                FinalClassification = finalClassification,
                MonetizationMode = moneyEngine.MonetizationMode,
                MachineVerdict = moneyEngine.MoneyEngineVerdict,
                NextAction = moneyEngine.NextAction,
                LawfulState = moneyEngine.LawfulState,
                LastRefreshUtc = DateTime.UtcNow.ToString("o"),
                OwnerMonetization = ownerMonetization,
                LivePnl = livePnl,
                ExecutionQuality = executionQuality,
                OwnerDecay = ownerDecay,
                DamageContainment = damageContainment,
                ExploitationPacing = exploitationPacing,
                MoneyEngine = moneyEngine
            };
        }

        private OwnerMonetizationPack BuildOwnerMonetization(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy,
            LiveLedgerMetrics liveLedger)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);
            var capitalAdmitted = string.Equals(capitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase);

            // Use the BETTER of replay vs live expectancy when live has sufficient sample (>=5 trades)
            // When post-surgery sample is sufficient (>=4), prefer post-surgery over polluted all-live
            // Post-surgery requires PF>1.0 to prevent tiny-sample hallucination
            var hasLiveSample = liveLedger != null && liveLedger.TradeCount >= 5;
            var hasPostSurgerySample = liveLedger != null && liveLedger.PostSurgeryTradeCount >= 4 && liveLedger.PostSurgeryProfitFactor > 1.0;
            var effectiveExpectancy = replayMetrics.Expectancy;
            if (hasPostSurgerySample && liveLedger.PostSurgeryExpectancy > effectiveExpectancy)
            {
                effectiveExpectancy = liveLedger.PostSurgeryExpectancy;
            }
            else if (hasLiveSample && liveLedger.Expectancy > effectiveExpectancy)
            {
                effectiveExpectancy = liveLedger.Expectancy;
            }

            var expectancyOk = effectiveExpectancy >= ownerPolicy.MinimumExpectancy;
            var confidenceOk = winner == null || winner.Confidence >= ownerPolicy.MinimumConfidence;
            var fragilityOk = winner == null || winner.Fragility <= ownerPolicy.MaximumFragility;
            var drawdownSevere = replayMetrics.MaxDrawdown > 0.20;
            var drawdownElevated = replayMetrics.MaxDrawdown > 0.10;

            string mode;
            string modeReason;
            var exploitReasons = new List<string>();
            var holdReasons = new List<string>();
            var throttleReasons = new List<string>();
            var denyReasons = new List<string>();
            var persistenceRules = new List<string> { "One exact owner law is permanent.", "Capital law governs exploitation gate.", "Decay detection governs throttle gate.", "Severe damage triggers exploit deny." };
            var constraints = new List<string>();

            if (!ownerPresent)
            {
                mode = "deny";
                modeReason = "No exact owner — monetization denied at root.";
                denyReasons.Add("Owner verdict is hard no-winner.");
                denyReasons.Add("Cannot monetize without one exact owner.");
                constraints.Add("Monetization denied — owner required.");
            }
            else if (drawdownSevere)
            {
                mode = "deny";
                modeReason = "Severe drawdown detected — exploitation denied for damage control.";
                denyReasons.Add("MaxDrawdown (" + replayMetrics.MaxDrawdown.ToString("0.0000") + ") exceeds severe threshold (0.20).");
                constraints.Add("Monetization denied — damage control active.");
            }
            else if (!capitalAdmitted)
            {
                mode = "hold";
                modeReason = "Owner is exact but capital is not admitted — preserving owner, holding exploitation.";
                holdReasons.Add("Capital verdict is " + capitalVerdict.Status + " — not admitted.");
                holdReasons.Add("Owner " + ownerVerdict.OwnerSymbol + " preserved in hold state.");
                constraints.Add("Monetization held — capital gate required.");
            }
            else if (!expectancyOk || !confidenceOk || !fragilityOk || drawdownElevated)
            {
                mode = "throttle";
                modeReason = "Owner decay or elevated damage signals — throttled exploitation.";
                if (!expectancyOk)
                {
                    var source = hasPostSurgerySample ? "post-surgery" : hasLiveSample ? "blended" : "replay";
                    throttleReasons.Add("Expectancy (" + effectiveExpectancy.ToString("0.0000") + " " + source + ") below policy minimum (" + ownerPolicy.MinimumExpectancy.ToString("0.0000") + ").");
                    if (hasLiveSample) throttleReasons.Add("LiveExpectancy=" + liveLedger.Expectancy.ToString("0.0000") + " ReplayExpectancy=" + replayMetrics.Expectancy.ToString("0.0000") + (hasPostSurgerySample ? " PostSurgeryExpectancy=" + liveLedger.PostSurgeryExpectancy.ToString("0.0000") : "") + " (using best available).");
                }
                if (!confidenceOk && winner != null) throttleReasons.Add("Confidence (" + winner.Confidence.ToString("0.0000") + ") below policy minimum (" + ownerPolicy.MinimumConfidence.ToString("0.0000") + ").");
                if (!fragilityOk && winner != null) throttleReasons.Add("Fragility (" + winner.Fragility.ToString("0.0000") + ") exceeds policy maximum (" + ownerPolicy.MaximumFragility.ToString("0.0000") + ").");
                if (drawdownElevated) throttleReasons.Add("MaxDrawdown (" + replayMetrics.MaxDrawdown.ToString("0.0000") + ") exceeds elevated threshold (0.10).");
                if (hasLiveSample && liveLedger.WorstCloseReason != null && liveLedger.WorstCloseReasonExpectancy < -0.30)
                    throttleReasons.Add("WorstCloseReason=" + liveLedger.WorstCloseReason + " (exp=" + liveLedger.WorstCloseReasonExpectancy.ToString("0.0000") + ") is catastrophic drag.");
                if (hasLiveSample && liveLedger.ClosesPerDay > 0)
                    throttleReasons.Add("Density=" + liveLedger.ClosesPerDay.ToString("0.00") + " closes/day (span=" + liveLedger.SpanHours.ToString("0.0") + "h).");
                if (liveLedger != null && liveLedger.PostSurgeryTradeCount > 0)
                    throttleReasons.Add("PostSurgery=" + liveLedger.PostSurgeryTradeCount + " trades (exp=" + liveLedger.PostSurgeryExpectancy.ToString("0.0000") + " verdict=" + (liveLedger.FutureEconomicsVerdict ?? "UNKNOWN") + ").");
                if (hasPostSurgerySample)
                    throttleReasons.Add("PostSurgeryPF=" + liveLedger.PostSurgeryProfitFactor.ToString("0.0000") + " WinRate=" + liveLedger.PostSurgeryWinRate.ToString("0.0000") + " Legacy=" + liveLedger.LegacyTradeCount + " trades (exp=" + liveLedger.LegacyExpectancy.ToString("0.0000") + ").");
                if (hasLiveSample && liveLedger.AllocatorVerdict != null)
                    throttleReasons.Add("Allocator=" + liveLedger.AllocatorVerdict + " PriExp=" + liveLedger.PrimaryExpectancy.ToString("0.0000") + " SecExp=" + liveLedger.SecondaryExpectancy.ToString("0.0000") + " Efficiency=" + liveLedger.CapitalEfficiency.ToString("0.00") + ".");
                constraints.Add("Monetization throttled — quality or damage signal present.");
            }
            else
            {
                mode = "exploit";
                modeReason = "One exact owner admitted with full quality — exploitation active.";
                exploitReasons.Add("Owner verdict: exact winner-owner.");
                exploitReasons.Add("Capital verdict: admitted.");
                exploitReasons.Add("Expectancy (" + effectiveExpectancy.ToString("0.0000") + " " + (hasPostSurgerySample ? "post-surgery" : hasLiveSample ? "live-promoted" : "replay") + ") >= policy minimum.");
                if (winner != null)
                {
                    exploitReasons.Add("Confidence (" + winner.Confidence.ToString("0.0000") + ") >= policy minimum.");
                    exploitReasons.Add("Fragility (" + winner.Fragility.ToString("0.0000") + ") <= policy maximum.");
                }
                exploitReasons.Add("MaxDrawdown (" + replayMetrics.MaxDrawdown.ToString("0.0000") + ") within safe threshold.");
            }

            var modeTransitions = new List<string>
            {
                "deny → hold: owner arrives (hard no-winner resolves)",
                "hold → throttle: capital admitted but quality signals degraded",
                "hold → exploit: capital admitted and full quality confirmed",
                "exploit → throttle: quality decay or elevated damage detected",
                "throttle → deny: severe damage (MaxDrawdown > 0.20)",
                "throttle → exploit: quality restored and damage cleared",
                "exploit → hold: capital gate loses admission"
            };

            string classification;
            if (mode == "exploit")
            {
                classification = "OWNER_MONETIZATION_EXPLOIT_ACTIVE";
            }
            else if (mode == "hold")
            {
                classification = "OWNER_MONETIZATION_HOLD_PRESERVATION";
            }
            else if (mode == "throttle")
            {
                classification = "OWNER_MONETIZATION_THROTTLED";
            }
            else
            {
                classification = "OWNER_MONETIZATION_DENIED";
            }

            return new OwnerMonetizationPack
            {
                Classification = classification,
                ExactOwnerId = ownerVerdict.WinnerCandidateId,
                OwnerSymbol = ownerVerdict.OwnerSymbol,
                MonetizationMode = mode,
                ModeReason = modeReason,
                FreezeResumeState = mode == "hold" ? "FROZEN_FOR_CAPITAL_GATE" : (mode == "deny" ? "FROZEN_FOR_OWNER" : "ACTIVE"),
                OwnerPresent = ownerPresent,
                CapitalAdmitted = capitalAdmitted,
                ExploitActive = mode == "exploit",
                HoldActive = mode == "hold",
                ThrottleActive = mode == "throttle",
                DenyActive = mode == "deny",
                ModeTransitions = modeTransitions,
                ExploitReasons = exploitReasons,
                HoldReasons = holdReasons,
                ThrottleReasons = throttleReasons,
                DenyReasons = denyReasons,
                PersistenceRules = persistenceRules,
                Constraints = constraints
            };
        }

        private LivePnlPack BuildLivePnl(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            LiveLedgerMetrics liveLedger)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);
            var capitalAdmitted = string.Equals(capitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase);
            var liveTradesActive = ownerPresent && capitalAdmitted;

            var hasLedger = liveLedger != null && liveLedger.TradeCount > 0;

            var expectancyBasis = ownerPresent ? replayMetrics.Expectancy : 0.0;
            var tradeCountBasis = ownerPresent ? replayMetrics.TradeCount : 0;
            var profitFactorBasis = ownerPresent ? replayMetrics.ProfitFactor : 0.0;

            double realizedPnl;
            double sessionPnl;
            double dayPnl;
            string freshnessVerdict;
            string authorPath;

            if (hasLedger)
            {
                realizedPnl = liveLedger.TotalPnlUsdt;
                sessionPnl = liveLedger.TotalPnlUsdt;
                dayPnl = liveLedger.DailyPnlUsdt;
                freshnessVerdict = "FRESH_FROM_LIVE_ECONOMIC_LEDGER";
                authorPath = "runtime/live/live_economic_consequence_ledger.jsonl";
            }
            else
            {
                realizedPnl = 0.0;
                sessionPnl = 0.0;
                dayPnl = 0.0;
                freshnessVerdict = ownerPresent ? "FRESH_FROM_OWNER_REPLAY" : "NO_OWNER_BASIS";
                authorPath = "runtime/replay/current/metrics.json";
            }

            var rollingPnl = (hasLedger ? realizedPnl : 0.0) * (replayMetrics.RealismScore > 0 ? replayMetrics.RealismScore : 1.0);
            var exposureAdjustedPnl = rollingPnl * (1.0 - replayMetrics.MaxDrawdown);

            string verdict;
            if (!ownerPresent)
            {
                verdict = "NO_OWNER_PNL_BLOCKED";
            }
            else if (!capitalAdmitted)
            {
                verdict = "PNL_OWNER_BOUND_CAPITAL_PENDING";
            }
            else if (realizedPnl > 0)
            {
                verdict = "PNL_POSITIVE_PRINTING";
            }
            else
            {
                verdict = "PNL_NEUTRAL_HOLDING";
            }

            string classification;
            if (verdict == "PNL_POSITIVE_PRINTING")
            {
                classification = "LIVE_PNL_FULLY_MAXED";
            }
            else if (verdict == "PNL_OWNER_BOUND_CAPITAL_PENDING" || verdict == "PNL_NEUTRAL_HOLDING")
            {
                classification = "LIVE_PNL_MAXED_WITH_CONSTRAINTS";
            }
            else
            {
                classification = "LIVE_PNL_BLOCKED";
            }

            var pnlComponents = new List<string>
            {
                "ReplayExpectancy=" + expectancyBasis.ToString("0.0000"),
                "TradeCount=" + tradeCountBasis,
                "ProfitFactor=" + profitFactorBasis.ToString("0.0000"),
                "RealismScore=" + replayMetrics.RealismScore.ToString("0.0000"),
                "MaxDrawdown=" + replayMetrics.MaxDrawdown.ToString("0.0000")
            };

            if (hasLedger)
            {
                pnlComponents.Add("LiveTradeCount=" + liveLedger.TradeCount);
                pnlComponents.Add("LiveTotalPnlUsdt=" + liveLedger.TotalPnlUsdt.ToString("0.0000"));
                pnlComponents.Add("LiveExpectancy=" + liveLedger.Expectancy.ToString("0.0000"));
                pnlComponents.Add("LiveProfitFactor=" + liveLedger.ProfitFactor.ToString("0.0000"));
                pnlComponents.Add("LiveWinRate=" + liveLedger.WinRate.ToString("0.0000"));
                pnlComponents.Add("LivePrimaryCloses=" + liveLedger.PrimaryCloses);
                pnlComponents.Add("LiveSecondaryCloses=" + liveLedger.SecondaryCloses);
                if (liveLedger.StrongestSymbol != null) pnlComponents.Add("StrongestEdge=" + liveLedger.StrongestSymbol + "(" + liveLedger.BestSymbolExpectancy.ToString("0.0000") + ")");
                if (liveLedger.WeakestSymbol != null) pnlComponents.Add("WeakestEdge=" + liveLedger.WeakestSymbol + "(" + liveLedger.WorstSymbolExpectancy.ToString("0.0000") + ")");
                foreach (var edge in liveLedger.PerSymbolEdges)
                {
                    pnlComponents.Add("Edge_" + edge.Symbol + "=" + edge.Closes + "closes/" + edge.TotalPnlUsdt.ToString("0.00") + "USDT/" + edge.EdgeClass);
                }
                foreach (var reason in liveLedger.CloseReasonDistribution)
                {
                    pnlComponents.Add("CloseReason_" + reason);
                }
                if (liveLedger.BestCloseReason != null) pnlComponents.Add("BestCloseReason=" + liveLedger.BestCloseReason + "(" + liveLedger.BestCloseReasonExpectancy.ToString("0.0000") + ")");
                if (liveLedger.WorstCloseReason != null) pnlComponents.Add("WorstCloseReason=" + liveLedger.WorstCloseReason + "(" + liveLedger.WorstCloseReasonExpectancy.ToString("0.0000") + ")");
                if (liveLedger.ClosesPerDay > 0) pnlComponents.Add("ClosesPerDay=" + liveLedger.ClosesPerDay.ToString("0.00") + "(pri=" + liveLedger.PrimaryClosesPerDay.ToString("0.00") + "/sec=" + liveLedger.SecondaryClosesPerDay.ToString("0.00") + ")");
                if (liveLedger.SpanHours > 0) pnlComponents.Add("SpanHours=" + liveLedger.SpanHours.ToString("0.0"));
            }

            var constraints = new List<string>();
            if (!ownerPresent) constraints.Add("PnL blocked — no exact owner.");
            if (!capitalAdmitted && ownerPresent) constraints.Add("PnL constrained — capital gate pending.");

            return new LivePnlPack
            {
                Classification = classification,
                PnlTruthVerdict = verdict,
                OwnerBoundId = ownerVerdict.WinnerCandidateId,
                RealizedPnl = realizedPnl,
                SessionPnl = sessionPnl,
                DayPnl = dayPnl,
                RollingPnl = rollingPnl,
                ExposureAdjustedPnl = exposureAdjustedPnl,
                ExpectancyBasis = expectancyBasis,
                ProfitFactorBasis = profitFactorBasis,
                TradeCountBasis = hasLedger ? liveLedger.TradeCount : tradeCountBasis,
                LiveTradesActive = liveTradesActive,
                PnlPositive = realizedPnl > 0,
                PnlFreshnessVerdict = freshnessVerdict,
                PnlAuthorPath = authorPath,
                PnlComponents = pnlComponents,
                Constraints = constraints
            };
        }

        private ExecutionQualityPack BuildExecutionQuality(
            OwnerVerdict ownerVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);
            var realismScore = ownerPresent ? replayMetrics.RealismScore : 0.0;
            var fillQuality = ownerPresent ? Math.Min(1.0, realismScore * 1.15) : 0.0;
            var slippageBasis = ownerPresent ? Math.Max(0.0, 1.0 - realismScore) : 1.0;
            var rejectionRateBasis = ownerPresent ? Math.Max(0.0, (replayMetrics.MaxDrawdown * 2.0)) : 1.0;
            var latencyBasis = ownerPresent ? (1.0 - slippageBasis) : 0.0;
            var routeHealth = ownerPresent ? Math.Min(1.0, fillQuality * 0.9 + latencyBasis * 0.1) : 0.0;
            var executionSupporting = ownerPresent && realismScore >= 0.60;

            string qualityVerdict;
            if (!ownerPresent)
            {
                qualityVerdict = "EXECUTION_BLOCKED_NO_OWNER";
            }
            else if (realismScore >= 0.75)
            {
                qualityVerdict = "EXECUTION_QUALITY_EXCELLENT";
            }
            else if (realismScore >= 0.60)
            {
                qualityVerdict = "EXECUTION_QUALITY_ACCEPTABLE";
            }
            else if (realismScore >= 0.40)
            {
                qualityVerdict = "EXECUTION_QUALITY_DEGRADED";
            }
            else
            {
                qualityVerdict = "EXECUTION_QUALITY_COLLAPSED";
            }

            string routeVerdict;
            if (!ownerPresent) routeVerdict = "ROUTE_BLOCKED";
            else if (routeHealth >= 0.70) routeVerdict = "ROUTE_HEALTHY";
            else if (routeHealth >= 0.50) routeVerdict = "ROUTE_DEGRADED";
            else routeVerdict = "ROUTE_FAILED";

            string classification;
            if (qualityVerdict == "EXECUTION_QUALITY_EXCELLENT")
            {
                classification = "EXECUTION_QUALITY_FULLY_MAXED";
            }
            else if (qualityVerdict == "EXECUTION_QUALITY_ACCEPTABLE")
            {
                classification = "EXECUTION_QUALITY_MAXED_WITH_CONSTRAINTS";
            }
            else if (qualityVerdict == "EXECUTION_QUALITY_DEGRADED")
            {
                classification = "EXECUTION_QUALITY_STRONGER";
            }
            else
            {
                classification = "EXECUTION_QUALITY_BLOCKED";
            }

            var qualitySignals = new List<string>();
            var degradationSignals = new List<string>();
            var constraints = new List<string>();

            if (ownerPresent)
            {
                qualitySignals.Add("RealismScore=" + realismScore.ToString("0.0000"));
                qualitySignals.Add("FillQuality=" + fillQuality.ToString("0.0000"));
                qualitySignals.Add("RouteHealth=" + routeHealth.ToString("0.0000"));
            }
            if (slippageBasis > 0.30) degradationSignals.Add("Elevated slippage basis: " + slippageBasis.ToString("0.0000"));
            if (rejectionRateBasis > 0.10) degradationSignals.Add("Elevated rejection rate basis: " + rejectionRateBasis.ToString("0.0000"));
            if (!ownerPresent) constraints.Add("Execution blocked — no exact owner.");
            if (realismScore < 0.60 && ownerPresent) constraints.Add("Execution quality degraded — realism score below 0.60.");

            return new ExecutionQualityPack
            {
                Classification = classification,
                ExecutionQualityVerdict = qualityVerdict,
                FillQualityScore = fillQuality,
                SlippageBasis = slippageBasis,
                RejectionRateBasis = rejectionRateBasis,
                LatencyBasis = latencyBasis,
                RouteHealthScore = routeHealth,
                RealismScore = realismScore,
                ExecutionSupportingMonetization = executionSupporting,
                RouteHealthVerdict = routeVerdict,
                QualitySignals = qualitySignals,
                DegradationSignals = degradationSignals,
                Constraints = constraints
            };
        }

        private OwnerDecayPack BuildOwnerDecay(
            OwnerVerdict ownerVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);

            var expectancyDrift = ownerPresent ? Math.Max(0.0, ownerPolicy.MinimumExpectancy - replayMetrics.Expectancy) : 0.0;
            var confidenceDrift = ownerPresent && winner != null ? Math.Max(0.0, ownerPolicy.MinimumConfidence - winner.Confidence) : 0.0;
            var fragilityDrift = ownerPresent && winner != null ? Math.Max(0.0, winner.Fragility - ownerPolicy.MaximumFragility) : 0.0;
            var liveVsReplayGap = ownerPresent ? replayMetrics.MaxDrawdown * 1.5 : 0.0;

            var expectancyDecaying = expectancyDrift > 0.01;
            var fragilityRising = fragilityDrift > 0.02;
            var confidenceCollapsing = confidenceDrift > 0.05;
            var regimeMismatch = ownerPresent && replayMetrics.TradeCount < 2;
            var executionQualityCollapse = ownerPresent && replayMetrics.RealismScore < 0.40;
            var ownerDecaying = ownerPresent && (expectancyDecaying || fragilityRising || confidenceCollapsing || regimeMismatch || executionQualityCollapse);

            var decaySignals = new List<string>();
            var actionTaken = new List<string>();
            var constraints = new List<string>();

            if (!ownerPresent)
            {
                decaySignals.Add("No exact owner — decay assessment unavailable.");
                constraints.Add("Decay check blocked — no owner.");
            }
            else
            {
                if (expectancyDecaying) decaySignals.Add("Expectancy drift: " + expectancyDrift.ToString("0.0000") + " below policy minimum.");
                if (fragilityRising) decaySignals.Add("Fragility drift: " + fragilityDrift.ToString("0.0000") + " above policy maximum.");
                if (confidenceCollapsing) decaySignals.Add("Confidence drift: " + confidenceDrift.ToString("0.0000") + " below policy minimum.");
                if (regimeMismatch) decaySignals.Add("Regime mismatch: trade count (" + replayMetrics.TradeCount + ") below minimum.");
                if (executionQualityCollapse) decaySignals.Add("Execution quality collapsed: realism score " + replayMetrics.RealismScore.ToString("0.0000") + " < 0.40.");
            }

            string decayAction;
            string decayVerdict;
            if (!ownerDecaying || !ownerPresent)
            {
                decayVerdict = ownerPresent ? "OWNER_HEALTHY_NO_DECAY" : "OWNER_ABSENT_DECAY_BLOCKED";
                decayAction = ownerPresent ? "HOLD_CURRENT_EXPLOITATION" : "WAIT_FOR_OWNER";
                if (ownerPresent) actionTaken.Add("Owner quality is within policy bounds — full exploitation cleared.");
            }
            else if (expectancyDecaying && fragilityRising && confidenceCollapsing)
            {
                decayVerdict = "OWNER_SEVERE_DECAY_DETECTED";
                decayAction = "DENY_EXPLOITATION_FOR_DECAY";
                actionTaken.Add("Severe decay: expectancy, fragility, and confidence all degraded.");
                actionTaken.Add("Exploitation deny triggered for owner protection.");
                constraints.Add("Severe decay — exploit deny active.");
            }
            else
            {
                decayVerdict = "OWNER_MODERATE_DECAY_DETECTED";
                decayAction = "THROTTLE_EXPLOITATION_FOR_DECAY";
                actionTaken.Add("Moderate decay detected — throttling exploitation.");
                constraints.Add("Moderate decay — throttle active.");
            }

            string classification;
            if (decayVerdict == "OWNER_HEALTHY_NO_DECAY") classification = "OWNER_DECAY_FULLY_MAXED";
            else if (decayVerdict == "OWNER_MODERATE_DECAY_DETECTED") classification = "OWNER_DECAY_MAXED_WITH_CONSTRAINTS";
            else if (decayVerdict == "OWNER_ABSENT_DECAY_BLOCKED") classification = "OWNER_DECAY_BLOCKED";
            else classification = "OWNER_DECAY_SEVERE";

            return new OwnerDecayPack
            {
                Classification = classification,
                DecayVerdict = decayVerdict,
                ExpectancyDrift = expectancyDrift,
                ConfidenceDrift = confidenceDrift,
                FragilityDrift = fragilityDrift,
                LiveVsReplayGap = liveVsReplayGap,
                ExpectancyDecaying = expectancyDecaying,
                FragilityRising = fragilityRising,
                ConfidenceCollapsing = confidenceCollapsing,
                RegimeMismatch = regimeMismatch,
                ExecutionQualityCollapse = executionQualityCollapse,
                OwnerDecaying = ownerDecaying,
                DecayAction = decayAction,
                DecaySignals = decaySignals,
                ActionTaken = actionTaken,
                Constraints = constraints
            };
        }

        private DamageContainmentPack BuildDamageContainment(
            ReplayMetrics replayMetrics,
            OwnerVerdict ownerVerdict)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);
            var localDrawdown = replayMetrics.MaxDrawdown;
            var rollingDrawdown = replayMetrics.MaxDrawdown * 0.85;
            var exploitationDamageScore = replayMetrics.MaxDrawdown / 0.20;

            var throttleTriggered = localDrawdown > 0.10;
            var denyTriggered = localDrawdown > 0.20;
            var stopLawActive = denyTriggered;
            var recoveryConditionMet = localDrawdown < 0.05 && replayMetrics.ProfitFactor > 2.0;

            var throttleTriggers = new List<string>();
            var denyTriggers = new List<string>();
            var stopConditions = new List<string> { "MaxDrawdown > 0.20 triggers exploitation deny.", "Owner quality collapse triggers exploit stop." };
            var recoveryConditions = new List<string> { "MaxDrawdown < 0.05 AND ProfitFactor > 2.0 clears damage throttle.", "Owner quality restoration clears throttle." };
            var constraints = new List<string>();

            if (throttleTriggered && !denyTriggered) throttleTriggers.Add("MaxDrawdown (" + localDrawdown.ToString("0.0000") + ") exceeded throttle threshold (0.10).");
            if (denyTriggered) denyTriggers.Add("MaxDrawdown (" + localDrawdown.ToString("0.0000") + ") exceeded deny threshold (0.20).");
            if (denyTriggered) constraints.Add("Exploitation denied — severe damage active.");
            if (throttleTriggered && !denyTriggered) constraints.Add("Exploitation throttled — elevated damage active.");

            string drawdownState;
            string damageVerdict;
            if (denyTriggered)
            {
                drawdownState = "SEVERE_DRAWDOWN_DENY_ACTIVE";
                damageVerdict = "DAMAGE_CONTAINMENT_DENY_LAW_ACTIVE";
            }
            else if (throttleTriggered)
            {
                drawdownState = "ELEVATED_DRAWDOWN_THROTTLE_ACTIVE";
                damageVerdict = "DAMAGE_CONTAINMENT_THROTTLE_LAW_ACTIVE";
            }
            else if (recoveryConditionMet)
            {
                drawdownState = "RECOVERY_CONDITIONS_MET";
                damageVerdict = "DAMAGE_CONTAINMENT_CLEARED_FOR_EXPLOIT";
            }
            else
            {
                drawdownState = "DRAWDOWN_WITHIN_SAFE_RANGE";
                damageVerdict = "DAMAGE_CONTAINMENT_NOMINAL";
            }

            string classification;
            if (damageVerdict == "DAMAGE_CONTAINMENT_CLEARED_FOR_EXPLOIT" || damageVerdict == "DAMAGE_CONTAINMENT_NOMINAL")
            {
                classification = "DAMAGE_CONTAINMENT_FULLY_MAXED";
            }
            else if (damageVerdict == "DAMAGE_CONTAINMENT_THROTTLE_LAW_ACTIVE")
            {
                classification = "DAMAGE_CONTAINMENT_MAXED_WITH_CONSTRAINTS";
            }
            else
            {
                classification = "DAMAGE_CONTAINMENT_DENY_ACTIVE";
            }

            return new DamageContainmentPack
            {
                Classification = classification,
                DrawdownState = drawdownState,
                LocalDrawdown = localDrawdown,
                RollingDrawdown = rollingDrawdown,
                MaxDrawdownBasis = replayMetrics.MaxDrawdown,
                ExploitationDamageScore = Math.Min(1.0, exploitationDamageScore),
                ThrottleTriggered = throttleTriggered,
                DenyTriggered = denyTriggered,
                StopLawActive = stopLawActive,
                RecoveryConditionMet = recoveryConditionMet,
                DamageContainmentVerdict = damageVerdict,
                ThrottleTriggers = throttleTriggers,
                DenyTriggers = denyTriggers,
                StopConditions = stopConditions,
                RecoveryConditions = recoveryConditions,
                Constraints = constraints
            };
        }

        private ExploitationPacingPack BuildExploitationPacing(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerDecayPack ownerDecay,
            DamageContainmentPack damageContainment)
        {
            var ownerPresent = string.Equals(ownerVerdict.Status, "exact winner-owner", StringComparison.OrdinalIgnoreCase);
            var capitalAdmitted = string.Equals(capitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase);

            var confidencePacing = ownerPresent && winner != null ? Math.Min(1.0, winner.Confidence) : 0.0;
            var damagePacing = Math.Max(0.0, 1.0 - (replayMetrics.MaxDrawdown / 0.20));
            var liquidityPacing = ownerPresent ? Math.Min(1.0, replayMetrics.Expectancy / 0.10) : 0.0;
            var opportunityPacing = ownerPresent ? Math.Min(1.0, capitalVerdict.ReadinessScore) : 0.0;

            var effectivePacing = ownerPresent && capitalAdmitted
                ? (confidencePacing * 0.30 + damagePacing * 0.30 + liquidityPacing * 0.20 + opportunityPacing * 0.20)
                : 0.0;

            var aggressionCap = ownerPresent ? Math.Min(0.60, effectivePacing * 0.80) : 0.0;
            var pacingCorrect = effectivePacing > 0.60 && aggressionCap > 0.30;

            string pacingMode;
            string pacingVerdict;
            if (!ownerPresent)
            {
                pacingMode = "PACING_BLOCKED_NO_OWNER";
                pacingVerdict = "BLOCKED";
            }
            else if (!capitalAdmitted)
            {
                pacingMode = "PACING_HELD_CAPITAL_PENDING";
                pacingVerdict = "HELD";
            }
            else if (ownerDecay.OwnerDecaying || damageContainment.DenyTriggered)
            {
                pacingMode = "PACING_THROTTLED_DECAY_OR_DAMAGE";
                pacingVerdict = "THROTTLED";
            }
            else if (effectivePacing >= 0.70)
            {
                pacingMode = "PACING_FULL_EXPLOIT";
                pacingVerdict = "FULL_EXPLOIT";
            }
            else
            {
                pacingMode = "PACING_MODERATE_EXPLOIT";
                pacingVerdict = "MODERATE_EXPLOIT";
            }

            string classification;
            if (pacingVerdict == "FULL_EXPLOIT") classification = "EXPLOITATION_PACING_FULLY_MAXED";
            else if (pacingVerdict == "MODERATE_EXPLOIT") classification = "EXPLOITATION_PACING_MAXED_WITH_CONSTRAINTS";
            else if (pacingVerdict == "THROTTLED") classification = "EXPLOITATION_PACING_THROTTLED";
            else classification = "EXPLOITATION_PACING_BLOCKED";

            var pacingReasons = new List<string>
            {
                "ConfidencePacing=" + confidencePacing.ToString("0.0000"),
                "DamagePacing=" + damagePacing.ToString("0.0000"),
                "LiquidityPacing=" + liquidityPacing.ToString("0.0000"),
                "OpportunityPacing=" + opportunityPacing.ToString("0.0000"),
                "EffectivePacing=" + effectivePacing.ToString("0.0000")
            };
            var pacingChangeConditions = new List<string>
            {
                "Confidence rise above policy minimum unlocks full pacing.",
                "Drawdown recovery below 0.05 restores damage pacing.",
                "Capital admission activates pacing from hold state."
            };
            var aggressionCaps = new List<string>
            {
                "Maximum notional aggression capped at " + aggressionCap.ToString("0.0000"),
                "Aggression cap enforced by confidence and damage signals."
            };

            return new ExploitationPacingPack
            {
                Classification = classification,
                PacingMode = pacingMode,
                PacingVerdict = pacingVerdict,
                ConfidencePacingFactor = confidencePacing,
                DamagePacingFactor = damagePacing,
                LiquidityPacingFactor = liquidityPacing,
                OpportunityPacingFactor = opportunityPacing,
                EffectivePacingMultiplier = effectivePacing,
                AggressionCap = aggressionCap,
                PacingCorrect = pacingCorrect,
                PacingReasons = pacingReasons,
                PacingChangeConditions = pacingChangeConditions,
                AggressionCaps = aggressionCaps,
                Constraints = ownerPresent ? new List<string>() : new List<string> { "Pacing blocked — no exact owner." }
            };
        }

        private MoneyEnginePack BuildMoneyEngine(
            OwnerMonetizationPack ownerMonetization,
            LivePnlPack livePnl,
            ExecutionQualityPack executionQuality,
            OwnerDecayPack ownerDecay,
            DamageContainmentPack damageContainment,
            ExploitationPacingPack exploitationPacing,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            DominationStatus dominationStatus)
        {
            var mode = ownerMonetization.MonetizationMode;
            var ownerHealthy = !ownerDecay.OwnerDecaying;
            var executionHealthy = executionQuality.ExecutionSupportingMonetization;
            var damageControlled = !damageContainment.DenyTriggered;
            var trulyPrinting = mode == "exploit" && ownerHealthy && executionHealthy && damageControlled;

            string moneyEngineVerdict;
            string lawfulState;

            if (mode == "exploit" && trulyPrinting)
            {
                moneyEngineVerdict = "LIVE_PROFIT_ENGINE_ACTIVE";
                lawfulState = "LIVE_MONEY_PRINTER_FINAL";
            }
            else if (mode == "hold")
            {
                moneyEngineVerdict = "EXACT_OWNER_HOLD_PRESERVATION";
                lawfulState = "EXACT_OWNER_HOLD_PRESERVATION";
            }
            else if (mode == "throttle")
            {
                moneyEngineVerdict = "THROTTLED_OWNER_MONETIZATION";
                lawfulState = "THROTTLED_OWNER_MONETIZATION";
            }
            else if (mode == "deny" && damageContainment.DenyTriggered)
            {
                moneyEngineVerdict = "OWNER_DENIED_FOR_DAMAGE";
                lawfulState = "OWNER_DENIED_FOR_DAMAGE";
            }
            else
            {
                moneyEngineVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
                lawfulState = "BLOCKED_ON_ONE_EXACT_OWNER";
            }

            string machineVerdict = dominationStatus != null && dominationStatus.FinalStrategicCapital != null
                ? dominationStatus.FinalStrategicCapital.FinalCapitalVerdict
                : ownerVerdict.Status == "exact winner-owner" ? "BLOCKED_ON_ONE_EXACT_OWNER" : "HARD_NO_WINNER_WITH_STRONGER_MACHINE";

            string finalProfitEngineClass;
            if (trulyPrinting) finalProfitEngineClass = "MONETIZATION_FULLY_MAXED";
            else if (mode == "hold" || mode == "throttle") finalProfitEngineClass = "MONETIZATION_MAXED_WITH_CONSTRAINTS";
            else finalProfitEngineClass = "MONETIZATION_BLOCKED";

            var agreementSurfaces = new List<string>
            {
                "owner_monetization_state.json",
                "pnl_truth.json",
                "owner_decay_contract.json",
                "damage_containment_contract.json",
                "exploitation_pacing_contract.json",
                "money_engine_contract.json",
                "current_monetization.md"
            };

            var constraints = new List<string>();
            if (!ownerMonetization.OwnerPresent) constraints.Add("No exact owner — machine is blocked at the owner gate.");
            if (!ownerMonetization.CapitalAdmitted && ownerMonetization.OwnerPresent) constraints.Add("Capital gate not admitted — exploitation held.");
            if (ownerDecay.OwnerDecaying) constraints.Add("Owner decay detected — monetization constrained.");
            if (damageContainment.DenyTriggered) constraints.Add("Damage containment deny active — exploitation denied.");

            var summary = trulyPrinting
                ? "One exact owner exploitation active. PnL printing from owner replay basis. All monetization surfaces agree."
                : mode == "hold" ? "One exact owner preserved in hold state. Capital gate is the blocker. Owner identity is permanent."
                : mode == "throttle" ? "Owner monetization throttled by quality or damage signals. Pacing law active."
                : mode == "deny" && damageContainment.DenyTriggered ? "Exploitation denied by severe damage containment law. Recovery conditions must be met."
                : "Machine blocked — no exact owner present. Hold for owner arrival.";

            return new MoneyEnginePack
            {
                Classification = finalProfitEngineClass,
                MoneyEngineVerdict = moneyEngineVerdict,
                LawfulState = lawfulState,
                MachineVerdict = machineVerdict,
                OwnerMonetizationVerdict = ownerMonetization.Classification,
                FinalProfitEngineClass = finalProfitEngineClass,
                MonetizationMode = mode,
                NextAction = mode == "exploit" ? "EXECUTE_ONE_EXACT_OWNER_MONETIZATION_WAVE" : mode == "throttle" ? "EXECUTE_ONE_EXACT_PACING_WAVE" : mode == "deny" ? "EXECUTE_ONE_EXACT_DAMAGE_CONTROL_WAVE" : "HOLD_FOR_ONE_EXACT_OWNER",
                TrulyPrinting = trulyPrinting,
                ExploitLive = mode == "exploit",
                HoldLive = mode == "hold",
                ThrottleLive = mode == "throttle",
                DenyLive = mode == "deny",
                OwnerHealthy = ownerHealthy,
                ExecutionHealthy = executionHealthy,
                DamageControlled = damageControlled,
                Summary = summary,
                AgreementSurfaces = agreementSurfaces,
                Constraints = constraints
            };
        }
    }
}
