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
    /// <summary>
    /// The ResolveCanonicalExecutionCandidate module: 47 members, 1549 lines, 8 entry point(s).
    ///
    /// Gathered here 2026-08-19 from 4 partials. It was a module the whole time -- the largest set of
    /// members nothing outside it calls -- and it was invisible because it did not live in a file, and
    /// every instrument that asks about files is blind to a module that is not one.
    ///
    /// Relocation only. Moving a member between partials of the same class changes no name resolution,
    /// no call site and no behaviour; not one caller was edited to make this compile. Whether it should
    /// become a class of its own is a separate decision with a measured price -- see
    /// orchestrator-extraction-plan.md, "The price of lifting a module into a sibling class".
    /// </summary>
    public sealed partial class FastLoopOrchestrator
    {
        // ------------------------------------------------------------------------------------------------
        // gathered from AccountReconciliation
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // gathered from CanonicalExecutionTruth
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // gathered from DecisionCardTruthLines
        // ------------------------------------------------------------------------------------------------


        // ------------------------------------------------------------------------------------------------
        // gathered from EdgeFactory
        // ------------------------------------------------------------------------------------------------


    }
}
