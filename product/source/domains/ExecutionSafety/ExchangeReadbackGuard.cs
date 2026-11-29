using Apex.Contracts;

namespace Apex.Domains.ExecutionSafety
{
    public static class ExchangeReadbackGuard
    {
        public static string ClassifyExposure(ExecutionSessionState session)
        {
            if (session == null)
                return "NO_SESSION";
            bool flat = session.ExchangeOpenOrderCount <= 0
                && session.ExchangeOpenPositionCount <= 0
                && session.ActiveProofCount <= 0
                && session.TradeProofOpenOrderId <= 0L
                && session.EntryOrderId <= 0L
                && session.BuyOrderId <= 0L
                && session.SellOrderId <= 0L;
            if (flat)
                return "FLAT_OR_NONE";

            int maxSlots = Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.MaxParallelSlots;
            if (maxSlots <= 0)
                maxSlots = 3;

            int activeSlots = session.ActiveProofCount;
            if (activeSlots <= 0)
            {
                activeSlots = session.ExchangeOpenPositionCount;
            }

            if (activeSlots < maxSlots)
            {
                return "KNOWN_OWN_MANAGED";
            }
            return "EXCHANGE_EXPOSURE_NOT_FLAT_OR_KNOWN_OWN";
        }
    }
}
