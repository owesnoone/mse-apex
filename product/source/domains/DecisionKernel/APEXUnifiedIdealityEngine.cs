using System;

namespace Apex.Domains.DecisionKernel
{
    public static class APEXUnifiedIdealityEngine
    {
        public const string REGIME_ORGANIC_SUPPORT = "REGIME_ORGANIC_SUPPORT";
        public const string REGIME_PREDATOR_TRAP = "REGIME_PREDATOR_TRAP";
        public const string REGIME_TOXIC_CHAOS = "REGIME_TOXIC_CHAOS";

        public static string ClassifyRegime(string symbol, Apex.Domains.ExchangeClient.MarketStateSnapshot snapshot)
        {
            decimal vpinThreshold = 0.70m;
            decimal decayThreshold = 0.40m;
            Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.GetDynamicVpinAndDecayThresholds(symbol, out vpinThreshold, out decayThreshold);

            if (snapshot.VPIN > vpinThreshold || snapshot.DepthDecay > decayThreshold)
            {
                return REGIME_TOXIC_CHAOS;
            }

            if (snapshot.LiquidationVelocity > 0m)
            {
                return REGIME_PREDATOR_TRAP;
            }

            return REGIME_ORGANIC_SUPPORT;
        }
    }
}
