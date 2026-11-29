using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.MachineState
{
    // TRUST-LAYER DEMOLITION (2026-08-06), the two builders that kept a real consumer.
    //
    // MultiEdgeProductDomination reads commandCompleteness.Classification,
    // surfaceCompleteness.Classification and surfaceCompleteness.StaleSurfaces. Nothing else anywhere
    // reads anything else from either pack.
    //
    // They now report NOT_ASSESSED, and that is the point. The tempting alternative was to hardcode
    // FULLY_MAXED so every downstream flag stayed true and nothing visibly changed -- a permanent
    // claim, compiled into the binary, that the machine had verified itself, made by code that
    // verifies nothing. This codebase has already paid once for an instrument reporting confident
    // numbers it had not earned: SimulateEdgeLib showed Sharpe 10.79 and real money was lost against
    // it. A surface that no longer measures anything must SAY it no longer measures anything.
    //
    // Downstream this makes MultiEdgeProductDomination's CommandCompleteness/SurfaceCompleteness
    // booleans false. That is the honest reading: nobody asserts completeness any more.
    public sealed partial class RebuiltTrustAssessmentService
    {
        private const string NotAssessed = "NOT_ASSESSED";

        private const string NotAssessedReason =
            "Trust-layer evaluation removed 2026-08-06. It produced a verdict about the machine that " +
            "no test meaningfully asserted on, that never gated trading, and that was partly derived " +
            "from ValidationSuite's own leftovers in runtime/live. Deployed-binary integrity is " +
            "verified for real by Verify-APEXRuntime.ps1 :: publish_parity (SHA256). Trading risk " +
            "limits live in edge_library.json and are applied by FastLoopOrchestrator.";

        private CommandCompletenessPack BuildCommandCompleteness(
            CanonicalPaths paths, ValidationSummary validationSummary, string operatorSource)
        {
            var pack = new CommandCompletenessPack { Classification = NotAssessed };
            pack.Constraints.Add(NotAssessedReason);
            return pack;
        }

        private SurfaceCompletenessPack BuildSurfaceCompleteness(
            CanonicalPaths paths, PolicyBundle policies, ServiceState serviceState)
        {
            var pack = new SurfaceCompletenessPack { Classification = NotAssessed };
            pack.Constraints.Add(NotAssessedReason);
            return pack;
        }
    }
}
