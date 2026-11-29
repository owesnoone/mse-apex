namespace Apex.Domains.ExecutionSafety
{
    public sealed class ParallelProofSlotGate
    {
        public int ConfiguredSlots { get; set; }
        public int ActiveSlots { get; set; }
        public int RemainingSlots { get; set; }
        public string Blocker { get; set; }

        public ParallelProofSlotGate()
        {
            ConfiguredSlots = 3;
            Blocker = "NONE";
        }
    }
}
