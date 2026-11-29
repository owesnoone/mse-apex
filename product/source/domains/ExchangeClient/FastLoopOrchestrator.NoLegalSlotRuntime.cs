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
    public sealed partial class FastLoopOrchestrator
    {


        private static string NormalizeRejectRowForFields(string row)
        {
            return SafeText(row, string.Empty)
                .Replace(";", "|")
                .Replace(",", "|")
                .Replace(":", "|");
        }


    }
}