namespace Apex.Domains.MakerExecution
{
    public sealed class MakerOrderMonitor
    {
        public string OrderId { get; set; }
        public string ClientOrderId { get; set; }
        public string Status { get; set; }

        public MakerOrderMonitor()
        {
            OrderId = "NONE";
            ClientOrderId = "NONE";
            Status = "NO_ORDER";
        }
    }
}
