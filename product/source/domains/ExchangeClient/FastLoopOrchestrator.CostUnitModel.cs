using System;
using System.Collections.Generic;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {


        private static string BuildCanonicalCostScopeKey(string symbol, string side, string horizon, decimal entry, decimal qty, decimal size, string bookTime, string missingFields)
        {
            return "symbol=" + SafeRuntimeToken(FirstNonNone(symbol, "NONE"))
                + ",side=" + SafeRuntimeToken(NormalizeDecisionSide(side))
                + ",horizon=" + SafeRuntimeToken(BuildNormalizeCostHorizon(horizon))
                + ",entry_price=" + entry.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + ",qty=" + qty.ToString("F8", System.Globalization.CultureInfo.InvariantCulture)
                + ",size_usdt=" + size.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + ",book_time=" + SafeRuntimeToken(FirstNonNone(bookTime, "NONE"))
                + ",missing=" + SafeRuntimeToken(FirstNonNone(missingFields, "NONE"));
        }


    }
}
