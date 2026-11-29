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

        // MASTER TZ: SURVIVOR EDGE FACTORY ENDGAME builders


        private static string FirstNonEmpty(string primary, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(primary) && !string.Equals(primary, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(primary, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
                return primary;
            return string.IsNullOrWhiteSpace(fallback) ? "NONE" : fallback;
        }

        private static int ParseInt(string value)
        {
            int result;
            return int.TryParse(SafeText(value, "0"), out result) ? result : 0;
        }


        private sealed class NoLoopFamilyPlan
        {
            public NoLoopFamilyPlan(string family, string side, string horizon, string regime, string entry, string exit)
            {
                Family = family;
                Side = side;
                Horizon = horizon;
                Regime = regime;
                Entry = entry;
                Exit = exit;
            }

            public string Family { get; private set; }
            public string Side { get; private set; }
            public string Horizon { get; private set; }
            public string Regime { get; private set; }
            public string Entry { get; private set; }
            public string Exit { get; private set; }
        }


        // -- ENDGAME EDGE FACTORY: TRUE_STRONG_LABEL + COST_FIRST + TRADABILITY + OOS_DECAY_EXACT + CANONICAL_FUNNEL + AUTO_REARM --


        private static bool BuildMakerPossible(CandidateStrongSetupEvaluation target)
        {
            return target != null
                && target.EntryFillProbability >= MinMakerFillProbability
                && BuildMakerExpectedNet(target) > 0m;
        }

        private static decimal BuildMakerExpectedNet(CandidateStrongSetupEvaluation target)
        {
            if (target == null)
                return 0m;
            decimal makerNet = target.EntryExpectedGross - target.EntryCostGross;
            if (makerNet == 0m && target.EntryExpectedGross == 0m)
                makerNet = target.ExpectedNet;
            return Math.Round(makerNet, 4);
        }

        private static decimal BuildTakerExpectedNet(CandidateStrongSetupEvaluation target)
        {
            return target == null ? 0m : Math.Round(target.ExpectedNet, 4);
        }

    }
}
