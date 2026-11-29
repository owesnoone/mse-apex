using System;

namespace Apex.Domains.DecisionKernel
{
    /// <summary>
    /// Holds per-trade computed exit parameters. Immutable after construction; use the
    /// constructor or CreateFallback factory.
    /// </summary>
    public sealed class TradePredictionCard
    {
        // ── Identity ──────────────────────────────────────────────
        public string Symbol { get; set; }
        public string Side { get; set; }
        public string Horizon { get; set; }

        // ── Regime ────────────────────────────────────────────────
        public string MarketRegime { get; set; }

        // ── Structure Levels ──────────────────────────────────────
        public decimal TargetPrice { get; set; }
        public decimal InvalidationPrice { get; set; }
        public decimal EntryPrice { get; set; }

        // ── Distance Metrics ──────────────────────────────────────
        public decimal TargetDistanceBps { get; set; }
        public decimal InvalidationDistanceBps { get; set; }
        public decimal RiskRewardRatio { get; set; }

        // ── Time Predictions (ATR-velocity based) ─────────────────
        public int PredictedMaxHoldSec { get; set; }
        public int PredictedTimeToTargetSec { get; set; }
        public int StallCheckTimeSec { get; set; }

        // ── Adaptive Thresholds ───────────────────────────────────
        public decimal StallThresholdBps { get; set; }
        public decimal TrailingArmBps { get; set; }
        public decimal TrailingRetainRatio { get; set; }

        // ── Dynamic TP / SL ───────────────────────────────────────
        public decimal DynamicTpPct { get; set; }
        public decimal DynamicSlPct { get; set; }
        public decimal Tp1Pct { get; set; }
        public decimal Tp2Pct { get; set; }
        public decimal Tp3Pct { get; set; }


        // ── Market Context ────────────────────────────────────────
        public decimal AtrBps { get; set; }
        public decimal ObiBias { get; set; }
        public decimal CvdBias { get; set; }

        // ── Quality ───────────────────────────────────────────────
        public decimal Confidence { get; set; }
        public string PredictionQuality { get; set; }

        // ── Meta ──────────────────────────────────────────────────
        public string ComputedAtUtc { get; set; }
        public string Source { get; set; }
        public bool IsValid { get; set; }

        public TradePredictionCard()
        {
            Symbol = "NONE";
            Side = "NONE";
            Horizon = "UNKNOWN";
            MarketRegime = "UNKNOWN";

            TargetPrice = 0m;
            InvalidationPrice = 0m;
            EntryPrice = 0m;

            TargetDistanceBps = 0m;
            InvalidationDistanceBps = 0m;
            RiskRewardRatio = 0m;

            PredictedMaxHoldSec = 0;
            PredictedTimeToTargetSec = 0;
            StallCheckTimeSec = 0;

            StallThresholdBps = 0m;
            TrailingArmBps = 0m;
            TrailingRetainRatio = 0m;

            DynamicTpPct = 0m;
            DynamicSlPct = 0m;
            Tp1Pct = 0m;
            Tp2Pct = 0m;
            Tp3Pct = 0m;


            AtrBps = 0m;
            ObiBias = 0m;
            CvdBias = 0m;

            Confidence = 0m;
            PredictionQuality = "UNKNOWN";

            ComputedAtUtc = "UNKNOWN";
            Source = "NONE";
            IsValid = false;
        }

        /// <summary>
        /// Creates a minimal valid card using hard-coded fallback constants
        /// when the predictive engine cannot compute structure-based parameters.
        /// </summary>
        public static TradePredictionCard CreateFallback(int fallbackHoldTimeSec, decimal fallbackTpPct)
        {
            var card = new TradePredictionCard();
            card.IsValid = true;
            card.PredictionQuality = "FALLBACK";
            card.PredictedMaxHoldSec = fallbackHoldTimeSec;
            card.PredictedTimeToTargetSec = fallbackHoldTimeSec;
            card.StallCheckTimeSec = (int)(fallbackHoldTimeSec * 0.60);
            card.StallThresholdBps = 0m;
            card.DynamicTpPct = fallbackTpPct;
            card.DynamicSlPct = -fallbackTpPct;
            card.Tp1Pct = fallbackTpPct * 0.33m;
            card.Tp2Pct = fallbackTpPct * 0.66m;
            card.Tp3Pct = fallbackTpPct;

            card.TrailingRetainRatio = 0.50m;
            card.Source = "STATIC_EDGE_EXIT_CARD";
            card.ComputedAtUtc = DateTime.UtcNow.ToString("o");
            return card;
        }
    }
}
