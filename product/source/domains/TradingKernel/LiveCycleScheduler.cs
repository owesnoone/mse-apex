namespace Apex.Domains.TradingKernel
{
    public sealed class LiveCycleScheduler
    {
        public string Mode { get; private set; }

        public LiveCycleScheduler()
        {
            Mode = "FAST_LIVE_LOOP_ONLY_ACTIVE_ORDER_AND_DECISION_KERNEL";
        }
    }
}
