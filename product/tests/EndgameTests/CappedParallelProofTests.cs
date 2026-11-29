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
        private static string NormalizeRltlPermanentAutonomyClassification(string value)
        {
            if (string.Equals(value, "RLTL_24H_LADDER_STATE_MACHINE_CONFIRMED", StringComparison.OrdinalIgnoreCase))
            {
                return "RLTL_PERMANENT_AUTONOMY_LADDER_STATE_MACHINE_CONFIRMED";
            }

            return value;
        }









































    }
}
