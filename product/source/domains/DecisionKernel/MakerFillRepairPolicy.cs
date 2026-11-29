namespace Apex.Domains.DecisionKernel
{
    public sealed class MakerFillRepairResult
    {
        public string CandidateId { get; set; }
        public decimal BeforeAdmission { get; set; }
        public decimal AfterAdmission { get; set; }
        public decimal AdmissionGap { get; set; }
        public decimal SpreadBps { get; set; }
        public string Action { get; set; }
        public string Result { get; set; }
        public string Detail { get; set; }
        public string RepairLadder { get; set; }
        public string Urgency { get; set; }
        public decimal CurrentEntryPrice { get; set; }
        public decimal BestLegalEntryPrice { get; set; }
        public bool PriceRepairApplied { get; set; }

        public MakerFillRepairResult()
        {
            CandidateId = "NONE";
            Action = "NONE";
            Result = "NOT_EVALUATED";
            Detail = "NONE";
            RepairLadder = "NONE";
            Urgency = "NONE";
            CurrentEntryPrice = 0m;
            BestLegalEntryPrice = 0m;
            PriceRepairApplied = false;
        }
    }

    public static class MakerFillRepairPolicy
    {
        public static decimal MinimumAdmission
        {
            get { return CandidateUniverseBuilder.GetMinMakerFillAdmission(); }
        }

        public static bool CanReachAdmission(CandidateSnapshot candidate)
        {
            MakerFillRepairResult result = Evaluate(candidate);
            return string.Equals(result.Result, "MAKER_FILL_ALREADY_ADMITTED", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.Result, "PASSIVE_PRICE_REPAIR_APPLIED", System.StringComparison.OrdinalIgnoreCase);
        }

        public static bool EarlierGatesPassForRepair(CandidateSnapshot candidate)
        {
            return EarlierGatesPass(candidate);
        }

        public static MakerFillRepairResult Apply(CandidateSnapshot candidate)
        {
            var result = Evaluate(candidate);
            if (candidate == null)
                return result;
            if (string.Equals(result.Result, "PASSIVE_PRICE_REPAIR_APPLIED", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.Result, "MAKER_FILL_ALREADY_ADMITTED", System.StringComparison.OrdinalIgnoreCase))
            {
                if (result.BestLegalEntryPrice > 0m)
                    candidate.EntryLimitPrice = result.BestLegalEntryPrice;
                candidate.MakerFillAdmission = result.AfterAdmission;
                candidate.MakerFillAdmissionGap = result.AdmissionGap;
                candidate.MakerFillRepairLadder = result.RepairLadder;
                candidate.MakerFillRepairUrgency = result.Urgency;
                if (string.Equals(candidate.CurrentBlocker, "MAKER_FILL_ADMISSION_TOO_LOW", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.CurrentBlocker, "MAKER_PRECHECK_NOT_RUN", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.CurrentBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.CurrentBlocker, "OOS_NOT_VALIDATED", System.StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.CurrentBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", System.StringComparison.OrdinalIgnoreCase))
                {
                    candidate.CurrentBlocker = "NONE";
                    candidate.GateBlocker = "NONE";
                }
                candidate.NextAction = "RUN_FAST_MAKER_PRECHECK";
                CandidateVectorPolicy.Apply(candidate);
            }
            else if (string.Equals(result.Result, "ROTATE_REQUIRED_MAKER_FILL_STILL_LOW", System.StringComparison.OrdinalIgnoreCase))
            {
                candidate.MakerFillAdmissionGap = result.AdmissionGap;
                candidate.MakerFillRepairLadder = result.RepairLadder;
                candidate.MakerFillRepairUrgency = result.Urgency;
                if (string.Equals(candidate.CurrentBlocker, "NONE", System.StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.CurrentBlocker, "MAKER_PRECHECK_NOT_RUN", System.StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.CurrentBlocker, "OOS_NOT_VALIDATED", System.StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.CurrentBlocker, "NO_OOS_ELIGIBLE_REPAIR_CANDIDATE", System.StringComparison.OrdinalIgnoreCase))
                {
                    candidate.CurrentBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
                    // candidate.GateBlocker = "MAKER_FILL_ADMISSION_TOO_LOW";
                }
                candidate.NextAction = "REFRESH_BOOK_DEPTH_OR_ROTATE";
                CandidateVectorPolicy.Apply(candidate);
            }
            return result;
        }

        public static MakerFillRepairResult Evaluate(CandidateSnapshot candidate)
        {
            var result = new MakerFillRepairResult();
            if (candidate == null)
            {
                result.Result = "NO_CANDIDATE";
                result.Detail = "CandidateSnapshot missing.";
                return result;
            }
            result.CandidateId = candidate.Id;
            result.BeforeAdmission = candidate.MakerFillAdmission;
            result.AfterAdmission = candidate.MakerFillAdmission;
            result.CurrentEntryPrice = candidate.EntryLimitPrice;
            result.BestLegalEntryPrice = BuildBestLegalEntryPrice(candidate);
            result.PriceRepairApplied = result.BestLegalEntryPrice > 0m
                && candidate.EntryLimitPrice > 0m
                && candidate.EntryLimitPrice != result.BestLegalEntryPrice;
            result.SpreadBps = ComputeSpreadBps(candidate);
            result.AdmissionGap = BuildAdmissionGap(candidate, candidate.MakerFillAdmission);
            result.RepairLadder = BuildRepairLadder(candidate, result.BestLegalEntryPrice);
            result.Urgency = BuildUrgency(candidate, candidate.MakerFillAdmission, result.SpreadBps);
            if (candidate.MakerFillAdmission >= candidate.MinMakerFillAdmissionRequired)
            {
                result.Result = "MAKER_FILL_ALREADY_ADMITTED";
                result.Action = "NONE";
                result.Detail = "maker_fill_admission already passes.";
                result.AdmissionGap = 0m;
                return result;
            }
            if (!EarlierGatesPass(candidate))
            {
                result.Result = "REPAIR_BLOCKED_BY_EARLIER_GATE";
                result.Action = "RESOLVE_EARLIER_GATE";
                result.Detail = KernelText.BuildGateBlocker(candidate);
                return result;
            }
            result.Action = "REFRESH_BOOK_DEPTH_OR_ROTATE";
            decimal estimate = EstimateAfterPassiveBookRefresh(candidate, result.SpreadBps);
            result.AfterAdmission = estimate;
            result.AdmissionGap = BuildAdmissionGap(candidate, estimate);
            if (estimate >= candidate.MinMakerFillAdmissionRequired)
            {
                result.Result = "PASSIVE_PRICE_REPAIR_APPLIED";
                result.Action = "RUN_FAST_MAKER_PRECHECK";
                result.Detail = "tight_book_passive_gtx_price_keeps_post_only_law";
                result.AfterAdmission = estimate;
                result.AdmissionGap = 0m;
                return result;
            }
            result.Result = "ROTATE_REQUIRED_MAKER_FILL_STILL_LOW";
            result.Detail = "refresh_depth_then_rotate_best_lawful_symbol_side_horizon";
            return result;
        }

        private static decimal BuildAdmissionGap(CandidateSnapshot candidate, decimal admission)
        {

            decimal minAdmission = candidate == null ? CandidateUniverseBuilder.GetMinMakerFillAdmission() : candidate.MinMakerFillAdmissionRequired;
            decimal gap = minAdmission - admission;
            if (gap < 0m)
                gap = 0m;
            return System.Math.Round(gap, 4);
        }

        private static string BuildRepairLadder(CandidateSnapshot candidate, decimal bestLegalEntryPrice)
        {
            if (candidate == null)
                return "NONE";
            decimal current = candidate.EntryLimitPrice;
            decimal bid = candidate.BookBidPrice;
            decimal ask = candidate.BookAskPrice;
            decimal tick = candidate.TickSize > 0m ? candidate.TickSize : BuildFallbackTick(candidate);
            return "current_entry:" + KernelText.Format(current)
                + ">book_bid:" + KernelText.Format(bid)
                + ">book_ask:" + KernelText.Format(ask)
                + ">tick:" + KernelText.Format(tick)
                + ">best_post_only_entry:" + KernelText.Format(bestLegalEntryPrice)
                + ">refresh_depth:REQUIRED"
                + ">recheck_queue_admission:REQUIRED"
                + ">rotate_if_below_0_3500:REQUIRED";
        }

        private static string BuildUrgency(CandidateSnapshot candidate, decimal admission, decimal spreadBps)
        {
            decimal gap = BuildAdmissionGap(candidate, admission);
            if (gap >= 0.3000m)
                return "URGENT_ROTATE_AFTER_ONE_DEPTH_REFRESH";
            if (spreadBps > 8.0000m)
                return "URGENT_WAIT_FOR_SPREAD_COMPRESSION_OR_ROTATE";
            if (gap >= 0.1200m)
                return "FAST_REFRESH_THEN_ROTATE";
            return "FAST_REPRICE_RECHECK";
        }

        private static bool EarlierGatesPass(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            if (!string.Equals(candidate.ExposureVerdict, "FLAT_OR_NONE", System.StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate.ExposureVerdict, "KNOWN_OWN_MANAGED", System.StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(candidate.Route, "USDT_MAKER", System.StringComparison.OrdinalIgnoreCase)
                || !string.Equals(candidate.Style, "MAKER_POST_ONLY", System.StringComparison.OrdinalIgnoreCase))
                return false;
            if (candidate.IsPlaceholder)
                return false;
            if (string.Equals(candidate.RiskSizingVerdict, "RISK_SIZE_NOT_DERIVABLE", System.StringComparison.OrdinalIgnoreCase))
                return false;
            if (candidate.EntryLimitPrice <= 0m || candidate.Quantity <= 0m || candidate.SizeUsdt <= 0m || candidate.Leverage <= 0)
                return false;
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return false;
            if (string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase)
                && candidate.EntryLimitPrice >= candidate.BookAskPrice)
                return false;
            if (string.Equals(candidate.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase)
                && candidate.EntryLimitPrice <= candidate.BookBidPrice)
                return false;
            if (candidate.ExpectedNetBps <= 0m)
                return false;
            if (candidate.MoveToCostRatio < CandidateVectorPolicy.MinFullyLoadedMoveToCostRatio)
                return false;
            if (candidate.CostGapBps > 0m)
                return false;
            return true;
        }

        private static decimal EstimateAfterPassiveBookRefresh(CandidateSnapshot candidate, decimal spreadBps)
        {
            decimal estimate = candidate.MakerFillAdmission;
            if (spreadBps > 0m && spreadBps <= 3.0000m)
                estimate += 0.0800m;
            if (candidate.SideStability >= 0.7000m)
                estimate += 0.0400m;
            if (candidate.LevelQuality >= 0.5000m)
                estimate += 0.0300m;
            decimal bestLegalEntry = BuildBestLegalEntryPrice(candidate);
            if (bestLegalEntry > 0m && candidate.EntryLimitPrice > 0m && bestLegalEntry != candidate.EntryLimitPrice)
                estimate += 0.0500m;
            if (IsPassiveAtBestBook(candidate))
                estimate += 0.0300m;
            if (estimate > 1.0000m)
                estimate = 1.0000m;
            return System.Math.Round(estimate, 4);
        }

        private static decimal BuildBestLegalEntryPrice(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return 0m;
            if (candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return 0m;
            decimal tick = candidate.TickSize > 0m ? candidate.TickSize : BuildFallbackTick(candidate);
            if (string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase))
            {
                decimal entry = candidate.BookBidPrice;
                if (entry >= candidate.BookAskPrice)
                    entry = candidate.BookAskPrice - tick;
                return RoundPrice(entry);
            }
            if (string.Equals(candidate.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase))
            {
                decimal entry = candidate.BookAskPrice;
                if (entry <= candidate.BookBidPrice)
                    entry = candidate.BookBidPrice + tick;
                return RoundPrice(entry);
            }
            return 0m;
        }

        private static decimal BuildFallbackTick(CandidateSnapshot candidate)
        {
            decimal reference = candidate == null ? 0m : candidate.PriceReference;
            if (reference <= 0m && candidate != null && candidate.BookBidPrice > 0m && candidate.BookAskPrice > 0m)
                reference = (candidate.BookBidPrice + candidate.BookAskPrice) / 2m;
            if (reference <= 0m)
                return 0.0001m;
            decimal tick = reference / 1000000m;
            if (tick < 0.00000001m)
                tick = 0.00000001m;
            return tick;
        }

        private static decimal RoundPrice(decimal value)
        {
            if (value <= 0m)
                return 0m;
            return System.Math.Round(value, 8);
        }

        private static bool IsPassiveAtBestBook(CandidateSnapshot candidate)
        {
            if (candidate == null)
                return false;
            if (string.Equals(candidate.ExecutableSide, "LONG", System.StringComparison.OrdinalIgnoreCase))
                return candidate.BookBidPrice > 0m && candidate.EntryLimitPrice <= candidate.BookBidPrice;
            if (string.Equals(candidate.ExecutableSide, "SHORT", System.StringComparison.OrdinalIgnoreCase))
                return candidate.BookAskPrice > 0m && candidate.EntryLimitPrice >= candidate.BookAskPrice;
            return false;
        }

        private static decimal ComputeSpreadBps(CandidateSnapshot candidate)
        {
            if (candidate == null || candidate.BookBidPrice <= 0m || candidate.BookAskPrice <= 0m)
                return 0m;
            decimal reference = candidate.PriceReference > 0m ? candidate.PriceReference : ((candidate.BookBidPrice + candidate.BookAskPrice) / 2m);
            if (reference <= 0m)
                return 0m;
            return System.Math.Round(((candidate.BookAskPrice - candidate.BookBidPrice) / reference) * 10000m, 4);
        }
    }
}
