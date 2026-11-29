using Apex.Domains.DecisionKernel;

namespace Apex.Domains.MakerExecution
{
    public sealed class MakerTradeIntent
    {
        public string CandidateId { get; set; }
        public string Symbol { get; set; }
        public string ExecutableSide { get; set; }
        public string Horizon { get; set; }
        public string Route { get; set; }
        public string Style { get; set; }
        public string OrderType { get; set; }
        public string TimeInForce { get; set; }
        public decimal EntryLimitPrice { get; set; }
        public decimal Quantity { get; set; }
        public decimal SizeUsdt { get; set; }
        public int Leverage { get; set; }
        public bool ReduceOnly { get; set; }

        public MakerTradeIntent()
        {
            CandidateId = "NONE";
            Symbol = "NONE";
            ExecutableSide = "NO_TRADE";
            Horizon = "NONE";
            Route = "USDT_MAKER";
            Style = "MAKER_POST_ONLY";
            OrderType = "LIMIT";
            TimeInForce = "GTX";
        }

        public static MakerTradeIntent FromCard(DecisionCard card)
        {
            var intent = new MakerTradeIntent();
            if (card == null)
                return intent;
            intent.CandidateId = card.Id;
            intent.Symbol = card.Symbol;
            intent.ExecutableSide = card.ExecutableSide;
            intent.Horizon = card.Horizon;
            intent.Route = card.Route;
            intent.Style = card.Style;
            intent.EntryLimitPrice = card.EntryLimitPrice;
            intent.Quantity = card.Quantity;
            intent.SizeUsdt = card.SizeUsdt;
            intent.Leverage = card.Leverage;
            intent.ReduceOnly = false;
            return intent;
        }
    }
}
