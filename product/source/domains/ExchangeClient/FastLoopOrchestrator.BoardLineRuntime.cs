using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apex.Contracts;
using Apex.Domains.ExchangeClient;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExecutionRuntime
{
    public sealed partial class FastLoopOrchestrator
    {
        private static string BuildLiquidityFirstOosMinerBoardLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient)
        {
            int scanned = 0;
            int liquid = 0;
            int majors = 0;
            int microShadow = 0;
            string top = "NONE";
            decimal topSpread = 999999m;
            try
            {
                if (testnetClient != null)
                {
                    List<BinanceBookTickerResult> tickers = testnetClient.GetAllBookTickers();
                    if (tickers != null)
                    {
                        for (int i = 0; i < tickers.Count; i++)
                        {
                            BinanceBookTickerResult ticker = tickers[i];
                            if (ticker == null || !ticker.Success || string.IsNullOrWhiteSpace(ticker.Symbol))
                                continue;
                            if (!ticker.Symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (IsStableStableUsdtPair(ticker.Symbol))
                                continue;
                            if (ticker.BidPrice <= 0m || ticker.AskPrice <= 0m || ticker.AskPrice < ticker.BidPrice)
                                continue;
                            scanned++;
                            if (ticker.Symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                                microShadow++;
                            if (IsMajorLiquidSymbol(ticker.Symbol))
                                majors++;
                            decimal mid = (ticker.BidPrice + ticker.AskPrice) / 2m;
                            decimal spreadBps = mid > 0m ? Math.Round((ticker.AskPrice - ticker.BidPrice) / mid * 10000m, 4) : 999999m;
                            bool liquidCandidate = spreadBps <= MaxFullyLoadedEntrySpreadBps || IsMajorLiquidSymbol(ticker.Symbol);
                            if (liquidCandidate && ticker.Symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) < 0)
                                liquid++;
                            if (liquidCandidate && ticker.Symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) < 0 && spreadBps < topSpread)
                            {
                                topSpread = spreadBps;
                                top = ticker.Symbol;
                            }
                        }
                    }
                }
            }
            catch
            {
                top = "BOOK_TICKER_UNAVAILABLE";
            }
            if (scanned <= 0)
            {
                string radar = SafeText(session == null ? null : session.MarketRadarBoard, string.Empty);
                scanned = ParseInt(ExtractDelimitedValue(radar, "symbols_scanned"), 0);
                liquid = ParseInt(ExtractDelimitedValue(radar, "cheap_filter_passed"), 0);
                top = FirstNonNone(ExtractDelimitedValue(radar, "top_trigger"), top, "NONE");
                topSpread = ParseDecimal(FirstNonNone(ExtractDelimitedValue(radar, "top_spread_bps"), "0"), 0m);
            }
            int nearMtc = CountOosPassNearMtcRows(session);
            int falseNegativeReview = ParseInt(ExtractDelimitedValue(session == null ? null : session.OosFalseNegativeTruth, "readmission_candidates"), 0);
            string state = liquid > 0 || nearMtc > 0 ? "LIQUIDITY_FIRST_OOS_MINER_READY" : "LIQUIDITY_FIRST_OOS_MINER_WAITING";
            return "state=" + SafeRuntimeToken(state)
                + "|scanned=" + scanned.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|liquid_candidates=" + liquid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|major_symbols=" + majors.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|micro_1000_shadow=" + microShadow.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_pass_near_mtc=" + nearMtc.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|false_negative_review=" + falseNegativeReview.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 48))
                + "|top_spread_bps=" + FormatRuntimeDecimal(topSpread >= 999999m ? 0m : topSpread, 4)
                + "|priority=LIQUID_EVENT_THEN_OOS_PASS_THEN_FALSE_NEGATIVE_THEN_MICRO_SHADOW"
                + "|heavy_policy=EVENT_TRIGGERED_NOT_BRUTE_FORCE"
                + "|proof=false";
        }

        private static string BuildFalseNegativeProbationQueueLine(string ledgerPath, ExecutionSessionState session)
        {
            string falseNegative = SafeText(session == null ? null : session.OosFalseNegativeTruth, string.Empty);
            string missed = SafeText(session == null ? null : session.MissedOpportunityTruth, string.Empty);
            string top = FirstNonNone(
                ExtractDelimitedValue(falseNegative, "best_symbol"),
                ExtractDelimitedValue(missed, "best_symbol"),
                ExtractDelimitedValue(missed, "symbol"),
                "NONE");
            decimal bestBps = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(falseNegative, "best_bps"),
                ExtractDelimitedValue(missed, "missed_after_cost_bps"),
                ExtractDelimitedValue(missed, "best_bps"),
                "0"), 0m);
            int readmission = ParseInt(ExtractDelimitedValue(falseNegative, "readmission_candidates"), 0);
            int high = ParseInt(ExtractDelimitedValue(falseNegative, "false_negative_high"), 0);
            int sampleCount = Math.Max(readmission, ParseInt(ExtractDelimitedValue(falseNegative, "suspects"), 0));
            decimal makerRate = 0m;
            if (falseNegative.IndexOf("maker_fill_verified=", StringComparison.OrdinalIgnoreCase) >= 0)
                makerRate = ParseDecimal(ExtractDelimitedValue(falseNegative, "maker_fill_verified"), 0m);
            else if (falseNegative.IndexOf("would_maker_fill=true", StringComparison.OrdinalIgnoreCase) >= 0
                || missed.IndexOf("maker_fill_possible=true", StringComparison.OrdinalIgnoreCase) >= 0)
                makerRate = 1m;
            string priority = high > 0 || bestBps > 0m ? "HIGH" : "NORMAL";
            string nextAction = "WAIT_MORE_OUTCOMES";
            if (top.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0)
                nextAction = "KEEP_1000_TOKEN_SHADOW_UNTIL_SCALE_DEPTH_COST_OOS_PASS";
            else if (high > 0 || readmission > 0)
                nextAction = "RUN_PROBATION_EVENT_OOS_RETEST";
            string state = high > 0 || readmission > 0 || bestBps > 0m ? "FALSE_NEGATIVE_PROBATION_READY" : "FALSE_NEGATIVE_PROBATION_EMPTY";
            return "state=" + SafeRuntimeToken(state)
                + "|top=" + SafeRuntimeToken(top)
                + "|best_bps=" + FormatRuntimeDecimal(bestBps, 4)
                + "|sample_count=" + sampleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|maker_fill_rate=" + FormatRuntimeDecimal(makerRate, 4)
                + "|review_priority=" + SafeRuntimeToken(priority)
                + "|next_action=" + SafeRuntimeToken(nextAction)
                + "|filters=PRICE_SCALE_SANE_UNIT_OK_MAKER_FILL_POSSIBLE_AFTER_COST_POSITIVE"
                + "|probation=PROBATION_REVIEW"
                + "|live_unlock=false"
                + "|proof=false";
        }


        private static string BuildMarketRadarBoardLine(ExecutionSessionState session, string ledgerPath, UnifiedExchangeClient testnetClient)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int universeCount = ResolveFullUniverseCount(testnetClient);
            CheapRadarStats cheapRadar = BuildFullUniverseCheapRadarStats(testnetClient);
            int scanned = 0;
            int oosPass = 0;
            int cheap = 0;
            int sideCourt = 0;
            int shadow = 0;
            int suppress = 0;
            int healthBlock = 0;
            int healthKill = 0;
            int healthSuppress = 0;
            int healthShadowOnly = 0;
            int healthPriceBlock = 0;
            int healthUnitBlock = 0;
            int healthMakerBlock = 0;
            int healthExitBlock = 0;
            int healthEconDead = 0;
            int healthUnknown = 0;
            int makerBookMissing = 0;
            int makerPostOnlyCross = 0;
            int makerSpreadDepth = 0;
            int makerFilterMissing = 0;
            int makerUnitNotOk = 0;
            int makerOosNotPass = 0;
            int legalHot = 0;
            string best = "NONE";
            decimal bestGap = 999999m;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                scanned++;
                string lane = FirstNonNone(ExtractDelimitedValue(body, "lane"), "UNKNOWN");
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
                string maker = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                string health = FirstNonNone(ExtractDelimitedValue(body, "health"), "UNKNOWN");
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                bool pass = IsOosPassForLegal(oos);
                if (pass)
                    oosPass++;
                if (pass
                    && string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase)
                    && price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0
                    && gap <= 5.0000m)
                    cheap++;
                string repair = FirstNonNone(ExtractDelimitedValue(body, "repair_action"), "NONE");
                decimal sideGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "side_gap"), "0"), 0m);
                if (string.Equals(lane, "SIDE_STABILITY_COURT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || repair.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0
                    || sideGap > 0m)
                    sideCourt++;
                else if (string.Equals(lane, "SHADOW_LEARNING", StringComparison.OrdinalIgnoreCase))
                    shadow++;
                else if (string.Equals(lane, "SUPPRESS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(lane, "KILL", StringComparison.OrdinalIgnoreCase))
                    suppress++;
                string healthBucket = BuildHealthBlockBucket(body, lane, health, price, maker, unit, mtc);
                if (!string.Equals(healthBucket, "none", StringComparison.OrdinalIgnoreCase))
                {
                    healthBlock++;
                    if (string.Equals(healthBucket, "kill", StringComparison.OrdinalIgnoreCase))
                        healthKill++;
                    else if (string.Equals(healthBucket, "suppress", StringComparison.OrdinalIgnoreCase))
                        healthSuppress++;
                    else if (string.Equals(healthBucket, "shadow_only", StringComparison.OrdinalIgnoreCase))
                        healthShadowOnly++;
                    else if (string.Equals(healthBucket, "price_block", StringComparison.OrdinalIgnoreCase))
                        healthPriceBlock++;
                    else if (string.Equals(healthBucket, "unit_block", StringComparison.OrdinalIgnoreCase))
                        healthUnitBlock++;
                    else if (string.Equals(healthBucket, "maker_block", StringComparison.OrdinalIgnoreCase))
                    {
                        healthMakerBlock++;
                        string makerDetail = BuildMakerBlockDetailBucket(body, oos, unit, price, maker);
                        if (string.Equals(makerDetail, "maker_book_missing", StringComparison.OrdinalIgnoreCase))
                            makerBookMissing++;
                        else if (string.Equals(makerDetail, "maker_post_only_cross", StringComparison.OrdinalIgnoreCase))
                            makerPostOnlyCross++;
                        else if (string.Equals(makerDetail, "maker_spread_depth", StringComparison.OrdinalIgnoreCase))
                            makerSpreadDepth++;
                        else if (string.Equals(makerDetail, "maker_filter_missing", StringComparison.OrdinalIgnoreCase))
                            makerFilterMissing++;
                        else if (string.Equals(makerDetail, "maker_unit_not_ok", StringComparison.OrdinalIgnoreCase))
                            makerUnitNotOk++;
                        else if (string.Equals(makerDetail, "maker_oos_not_pass", StringComparison.OrdinalIgnoreCase))
                            makerOosNotPass++;
                    }
                    else if (string.Equals(healthBucket, "exit_block", StringComparison.OrdinalIgnoreCase))
                        healthExitBlock++;
                    else if (string.Equals(healthBucket, "econ_dead", StringComparison.OrdinalIgnoreCase))
                        healthEconDead++;
                    else
                        healthUnknown++;
                }
                if (string.Equals(BuildSpeedLaneNameFromGap(lane, oos, unit, maker, price, gap, mtc), "HOT_NEAR_LEGAL", StringComparison.OrdinalIgnoreCase))
                    legalHot++;
                if (pass && gap < bestGap)
                {
                    bestGap = gap;
                    best = body;
                }
            }
            int due = CountOutstandingDueOutcomes(ledgerPath);
            int outcomes = CountLedgerRowsByRecordType(ledgerPath, "SHADOW_OUTCOME", 520);
            string reason = BuildOosPassLowCostEmptyReason(ranked);
            string state = oosPass > 0 ? "RADAR_HAS_OOS_PASS" : "RADAR_NO_OOS_PASS";
            return "state=" + SafeRuntimeToken(state)
                + "|universe_count=" + Math.Max(universeCount, cheapRadar.UniverseCount).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|symbols_scanned=" + Math.Max(scanned, cheapRadar.Scanned).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|ranked_candidates=" + scanned.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|cheap_filter_passed=" + Math.Max(cheap, cheapRadar.CheapPass).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|event_triggers=" + cheapRadar.EventTriggers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|stable_skipped=" + cheapRadar.StableSkipped.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|radar_signal_hot=" + cheapRadar.Hot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|radar_signal_warm=" + cheapRadar.Warm.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|legal_hot_count=" + legalHot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|shadow=" + Math.Max(shadow, cheapRadar.Shadow).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|micro_shadow=" + cheapRadar.MicroShadow.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_pass=" + oosPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|side_court_jobs=" + sideCourt.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|shadow_jobs=" + shadow.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|suppressed=" + Math.Max(suppress, cheapRadar.Suppressed).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|health_blocks=" + healthBlock.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|health_top_root=" + SafeRuntimeToken(BuildTopHealthBlockRoot(healthKill, healthSuppress, healthShadowOnly, healthPriceBlock, healthUnitBlock, healthMakerBlock, healthExitBlock, healthEconDead, healthUnknown))
                + "|health_roots=kill:" + healthKill.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/suppress:" + healthSuppress.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/shadow_only:" + healthShadowOnly.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/price_block:" + healthPriceBlock.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/unit_block:" + healthUnitBlock.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_block:" + healthMakerBlock.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/exit_block:" + healthExitBlock.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/econ_dead:" + healthEconDead.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/unknown:" + healthUnknown.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|maker_block_detail=maker_book_missing:" + makerBookMissing.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_post_only_cross:" + makerPostOnlyCross.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_spread_depth:" + makerSpreadDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_filter_missing:" + makerFilterMissing.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_unit_not_ok:" + makerUnitNotOk.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "/maker_oos_not_pass:" + makerOosNotPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|due_outcomes=" + due.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|evaluated_outcomes=" + outcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top_trigger=" + SafeRuntimeToken(cheapRadar.TopTrigger)
                + "|top_strength=" + FormatRuntimeDecimal(cheapRadar.TopStrength, 4)
                + "|normalized_idea_contract=symbol_side_horizon_set_event_type_event_strength_signature_first_seen_utc"
                + "|horizon_set=" + string.Join(",", Apex.Domains.DecisionKernel.ExecutionParams.GetHorizonMenu())
                + "|radar_signature=" + SafeRuntimeToken(BuildMarketRadarSignature(best, state, cheapRadar.TopTrigger))
                + "|duplicate_rule=symbol_side_horizon_signature_requires_changed_blocker_or_terminal_sink"
                + "|cost_first_policy=hard_reject_cost_dead_before_hot_oos"
                + "|cheap_scope=FULL_UNIVERSE_BOOK_TICKER"
                + "|heavy_policy=EVENT_TRIGGERED_NOT_BRUTE_FORCE"
                + "|top_oos_pass=" + SafeRuntimeToken(CompactTruthToken(best, 72))
                + "|empty_reason=" + SafeRuntimeToken(reason);
        }

        private static string BuildMarketRadarSignature(string topRow, string state, string trigger)
        {
            string body = FirstNonNone(topRow, "NONE");
            string symbol = FirstNonNone(ExtractDelimitedValue(body, "symbol"), ExtractDelimitedValue(body, "s"), "NONE");
            string side = FirstNonNone(ExtractDelimitedValue(body, "side"), "NONE");
            string horizon = FirstNonNone(ExtractDelimitedValue(body, "horizon"), ExtractDelimitedValue(body, "h"), "NONE");
            string raw = symbol + "_" + side + "_" + horizon + "_" + FirstNonNone(trigger, state, "NONE");
            return CompactTruthToken(raw.Replace('|', '_').Replace(',', '_').Replace('=', '_').Replace('~', '_'), 72);
        }

        private static string BuildHealthBlockBucket(string body, string lane, string health, string price, string maker, string unit, decimal mtc)
        {
            string safeBody = SafeText(body, string.Empty);
            string safeLane = FirstNonNone(lane, "UNKNOWN");
            string safeHealth = FirstNonNone(health, "UNKNOWN");
            string safePrice = FirstNonNone(price, "UNKNOWN");
            string safeMaker = FirstNonNone(maker, "UNKNOWN");
            string safeUnit = FirstNonNone(unit, "UNKNOWN");
            string exit = FirstNonNone(ExtractDelimitedValue(safeBody, "packet_exit_feasibility"), "UNKNOWN");
            bool probationCheck = safeHealth.IndexOf("PROBATION_OR_FORBIDDEN_CHECK_REQUIRED", StringComparison.OrdinalIgnoreCase) >= 0;
            if (safeHealth.IndexOf("KILL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "kill";
            if (safeHealth.IndexOf("SUPPRESS", StringComparison.OrdinalIgnoreCase) >= 0
                || (safeHealth.IndexOf("FORBIDDEN", StringComparison.OrdinalIgnoreCase) >= 0 && !probationCheck))
                return "suppress";
            if (safeHealth.IndexOf("SHADOW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "shadow_only";
            if (string.Equals(safeLane, "OOS_PASS_ECON_DEAD", StringComparison.OrdinalIgnoreCase)
                || (IsOosPassForLegal(FirstNonNone(ExtractDelimitedValue(safeBody, "oos"), "UNKNOWN")) && mtc > 0m && mtc < 2.0000m))
                return "econ_dead";
            if (safePrice.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0
                || safePrice.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                || safePrice.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                || safePrice.IndexOf("REJECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safePrice.IndexOf("SUSPECT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "price_block";
            if (!string.Equals(safeUnit, "OK", StringComparison.OrdinalIgnoreCase))
                return "unit_block";
            if (safeMaker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0)
                return "maker_block";
            if (exit.IndexOf("NOT_PROVEN", StringComparison.OrdinalIgnoreCase) >= 0
                || exit.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "exit_block";
            if (safeHealth.IndexOf("UNKNOWN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "unknown";
            return "none";
        }

        private static string BuildMakerBlockDetailBucket(string body, string oos, string unit, string price, string maker)
        {
            string safeBody = SafeText(body, string.Empty);
            string safeOos = FirstNonNone(oos, ExtractDelimitedValue(safeBody, "oos"), "UNKNOWN");
            string safeUnit = FirstNonNone(unit, ExtractDelimitedValue(safeBody, "unit_verdict"), "UNKNOWN");
            string safePrice = FirstNonNone(price, ExtractDelimitedValue(safeBody, "packet_price_status"), ExtractDelimitedValue(safeBody, "price"), "UNKNOWN");
            string safeMaker = FirstNonNone(maker, ExtractDelimitedValue(safeBody, "packet_maker_precheck"), ExtractDelimitedValue(safeBody, "maker"), "UNKNOWN");
            string root = FirstNonNone(ExtractDelimitedValue(safeBody, "packet_root"), ExtractDelimitedValue(safeBody, "root"), ExtractDelimitedValue(safeBody, "final"), "UNKNOWN");
            string depth = FirstNonNone(ExtractDelimitedValue(safeBody, "packet_depth"), ExtractDelimitedValue(safeBody, "depth"), ExtractDelimitedValue(safeBody, "packet_exit_feasibility"), "UNKNOWN");
            if (!IsOosPassForLegal(safeOos))
                return "maker_oos_not_pass";
            if (!string.Equals(safeUnit, "OK", StringComparison.OrdinalIgnoreCase))
                return "maker_unit_not_ok";
            if (safePrice.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0
                || safePrice.IndexOf("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) >= 0
                || root.IndexOf("BOOK_TICKER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "maker_book_missing";
            if (safeMaker.IndexOf("POST_ONLY_CROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMaker.IndexOf("WOULD_TAKE", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMaker.IndexOf("CROSS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "maker_post_only_cross";
            if (safeMaker.IndexOf("FILTER", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMaker.IndexOf("LOT", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMaker.IndexOf("MIN_NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return "maker_filter_missing";
            if (safeMaker.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                || safeMaker.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                || depth.IndexOf("NOT_PROVEN", StringComparison.OrdinalIgnoreCase) >= 0
                || depth.IndexOf("BLOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "maker_spread_depth";
            return "maker_spread_depth";
        }

        private static string BuildTopHealthBlockRoot(int kill, int suppress, int shadowOnly, int priceBlock, int unitBlock, int makerBlock, int exitBlock, int econDead, int unknown)
        {
            string top = "none";
            int count = 0;
            if (kill > count) { top = "kill"; count = kill; }
            if (suppress > count) { top = "suppress"; count = suppress; }
            if (shadowOnly > count) { top = "shadow_only"; count = shadowOnly; }
            if (priceBlock > count) { top = "price_block"; count = priceBlock; }
            if (unitBlock > count) { top = "unit_block"; count = unitBlock; }
            if (makerBlock > count) { top = "maker_block"; count = makerBlock; }
            if (exitBlock > count) { top = "exit_block"; count = exitBlock; }
            if (econDead > count) { top = "econ_dead"; count = econDead; }
            if (unknown > count) { top = "unknown"; count = unknown; }
            return top;
        }

        private sealed class CheapRadarStats
        {
            public int UniverseCount { get; set; }
            public int Scanned { get; set; }
            public int CheapPass { get; set; }
            public int EventTriggers { get; set; }
            public int Hot { get; set; }
            public int Warm { get; set; }
            public int Shadow { get; set; }
            public int Suppressed { get; set; }
            public int StableSkipped { get; set; }
            public int MicroShadow { get; set; }
            public decimal TopStrength { get; set; }
            public string TopTrigger { get; set; }
        }

        private sealed class RadarEventRejectRow
        {
            public decimal Strength { get; set; }
            public string Row { get; set; }
        }

        private static decimal BuildBookEventStrength(string symbol, decimal spreadBps, bool micro)
        {
            decimal spreadScore = Math.Max(0m, MaxFullyLoadedEntrySpreadBps - Math.Max(0m, spreadBps));
            decimal liquidityTier = IsMajorLiquidSymbol(symbol) ? 8m : 3m;
            decimal compressionBonus = spreadBps <= 1.0000m ? 8m : (spreadBps <= 2.0000m ? 5m : (spreadBps <= 4.0000m ? 2m : 0m));
            decimal impulseScore = spreadBps <= 4.0000m ? 4m : 0m;
            decimal volatilityScore = spreadBps <= MaxFullyLoadedEntrySpreadBps ? 2m : 0m;
            decimal microPenalty = micro ? 12m : 0m;
            decimal stablePenalty = IsStableStableUsdtPair(symbol) ? 30m : 0m;
            return Math.Round(spreadScore + compressionBonus + impulseScore + volatilityScore + liquidityTier - microPenalty - stablePenalty, 4);
        }


        private static int ResolveFullUniverseCount(UnifiedExchangeClient testnetClient)
        {
            try
            {
                if (testnetClient == null)
                    return 0;
                List<BinanceFuturesSymbolInfo> universe = testnetClient.GetTestnetFuturesUniverse();
                if (universe == null)
                    return 0;
                int count = 0;
                for (int i = 0; i < universe.Count; i++)
                {
                    BinanceFuturesSymbolInfo info = universe[i];
                    if (info != null && info.Success && !string.IsNullOrWhiteSpace(info.Symbol)
                        && info.Symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        count++;
                }
                return count;
            }
            catch
            {
                return 0;
            }
        }

        private static CheapRadarStats BuildFullUniverseCheapRadarStats(UnifiedExchangeClient testnetClient)
        {
            var stats = new CheapRadarStats();
            stats.TopTrigger = "NONE";
            try
            {
                if (testnetClient == null)
                    return stats;
                List<BinanceBookTickerResult> tickers = testnetClient.GetAllBookTickers();
                if (tickers == null)
                    return stats;
                stats.UniverseCount = tickers.Count;
                decimal bestStrength = decimal.MinValue;
                decimal bestSpread = decimal.MaxValue;
                string bestSymbol = "NONE";
                for (int i = 0; i < tickers.Count; i++)
                {
                    BinanceBookTickerResult ticker = tickers[i];
                    if (ticker == null || !ticker.Success || string.IsNullOrWhiteSpace(ticker.Symbol))
                        continue;
                    if (!ticker.Symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (IsStableStableUsdtPair(ticker.Symbol))
                    {
                        stats.StableSkipped++;
                        continue;
                    }
                    if (ticker.BidPrice <= 0m || ticker.AskPrice <= 0m || ticker.AskPrice < ticker.BidPrice)
                        continue;
                    stats.Scanned++;
                    bool micro = ticker.Symbol.IndexOf("1000", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (micro)
                        stats.MicroShadow++;
                    decimal mid = (ticker.BidPrice + ticker.AskPrice) / 2m;
                    decimal spreadBps = mid > 0m ? Math.Round((ticker.AskPrice - ticker.BidPrice) / mid * 10000m, 4) : 999999m;
                    if (spreadBps <= MaxFullyLoadedEntrySpreadBps)
                        stats.CheapPass++;
                    if (!micro && spreadBps <= 4.0000m)
                    {
                        stats.EventTriggers++;
                        stats.Hot++;
                    }
                    else if (spreadBps <= MaxFullyLoadedEntrySpreadBps)
                    {
                        stats.Warm++;
                    }
                    else
                    {
                        stats.Shadow++;
                    }
                    decimal strength = BuildBookEventStrength(ticker.Symbol, spreadBps, micro);
                    if (!micro && strength > bestStrength)
                    {
                        bestStrength = strength;
                        bestSpread = spreadBps;
                        bestSymbol = ticker.Symbol;
                    }
                }
                stats.TopStrength = bestStrength == decimal.MinValue ? 0m : bestStrength;
                stats.TopTrigger = string.Equals(bestSymbol, "NONE", StringComparison.OrdinalIgnoreCase)
                    ? "NONE"
                    : "EVENT_STRENGTH:" + bestSymbol + ":" + FormatRuntimeDecimal(stats.TopStrength, 4) + ":spread=" + FormatRuntimeDecimal(bestSpread, 4) + "bps";
                return stats;
            }
            catch
            {
                stats.TopTrigger = "RADAR_BOOK_TICKER_UNAVAILABLE";
                return stats;
            }
        }

        private static string BuildEventTriggerBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int spreadCompressed = 0;
            int priceImpulse = 0;
            int volExpansion = 0;
            int volumeSpike = 0;
            int regimeShift = 0;
            int nearLegal = 0;
            string top = "NONE";
            string topTrigger = "NO_EVENT_TRIGGER";
            decimal topStrength = decimal.MinValue;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                bool pass = IsOosPassForLegal(oos);
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal move = Math.Abs(ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "move_bps"), "0"), 0m));
                decimal net = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                decimal totalCost = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "total_cost_bps"), "0"), 0m);
                decimal minutes = BuildHorizonMinutes(FirstNonNone(ExtractDelimitedValue(body, "horizon"), "15m"));
                decimal volSpeed = minutes > 0m ? Math.Round(move / minutes, 4) : 0m;
                string horizonAction = FirstNonNone(ExtractDelimitedValue(body, "horizon_action"), "NONE");
                string costAction = FirstNonNone(ExtractDelimitedValue(body, "cost_action"), "NONE");
                string trigger = "NO_EVENT_TRIGGER";
                decimal strength = net - gap;
                if (pass && gap <= EventCostGapHotBps)
                {
                    nearLegal++;
                    trigger = "NEAR_LEGAL_RECHECK";
                    strength += 30m;
                }
                else if (costAction.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0 && gap <= EventCostGapWarmBps)
                {
                    spreadCompressed++;
                    trigger = "SPREAD_COMPRESSED";
                    strength += 20m;
                }
                else if (move >= EventPriceImpulseBps)
                {
                    priceImpulse++;
                    trigger = "PRICE_IMPULSE";
                    strength += 12m;
                }
                else if (volSpeed >= 0.5000m)
                {
                    volExpansion++;
                    trigger = "VOL_EXPANSION";
                    strength += 8m;
                }
                else if (totalCost > 0m && move >= totalCost * 2m)
                {
                    volumeSpike++;
                    trigger = "VOLUME_SPIKE";
                    strength += 6m;
                }
                else if (horizonAction.IndexOf("PROMOTE", StringComparison.OrdinalIgnoreCase) >= 0
                    || string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                {
                    regimeShift++;
                    trigger = "REGIME_SHIFT";
                    strength += 4m;
                }
                if (!string.Equals(trigger, "NO_EVENT_TRIGGER", StringComparison.OrdinalIgnoreCase) && strength > topStrength)
                {
                    topStrength = strength;
                    top = key;
                    topTrigger = trigger;
                }
            }
            int triggers = spreadCompressed + priceImpulse + volExpansion + volumeSpike + regimeShift + nearLegal;
            string state = triggers > 0 ? "EVENT_TRIGGER_READY" : "EVENT_TRIGGER_EMPTY";
            return "state=" + SafeRuntimeToken(state)
                + "|triggers=" + triggers.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|SPREAD_COMPRESSED=" + spreadCompressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|PRICE_IMPULSE=" + priceImpulse.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|VOL_EXPANSION=" + volExpansion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|VOLUME_SPIKE=" + volumeSpike.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|REGIME_SHIFT=" + regimeShift.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|NEAR_LEGAL_RECHECK=" + nearLegal.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 48))
                + "|top_trigger=" + SafeRuntimeToken(topTrigger)
                + "|heavy_policy=EVENT_TRIGGERED_NOT_BRUTE_FORCE"
                + "|max_horizons_per_event=2"
                + "|full_bruteforce=false";
        }

        private static int BuildEventOosBudget(ExecutionSessionState session)
        {
            string radar = SafeText(session == null ? null : session.MarketRadarBoard, string.Empty);
            int triggers = ParseInt(ExtractDelimitedValue(radar, "event_triggers"), 0);
            if (triggers <= 0)
                return 0;
            if (triggers >= EventOosBudgetMax)
                return EventOosBudgetMax;
            if (triggers >= EventOosBudgetMin)
                return EventOosBudgetTarget;
            return Math.Min(EventOosBudgetTarget, Math.Max(1, triggers));
        }


        private static string BuildNeighborHorizon(string horizon)
        {
            string safe = BuildNormalizeCostHorizon(horizon).ToLowerInvariant();
            string[] allowed = ExecutionParams.GetHorizonMenu();
            List<string> sortedAllowed = new List<string>(allowed);
            for (int i = 0; i < sortedAllowed.Count; i++)
            {
                for (int j = i + 1; j < sortedAllowed.Count; j++)
                {
                    if (ExecutionParams.HorizonLabelToHours(sortedAllowed[i]) > ExecutionParams.HorizonLabelToHours(sortedAllowed[j]))
                    {
                        string temp = sortedAllowed[i];
                        sortedAllowed[i] = sortedAllowed[j];
                        sortedAllowed[j] = temp;
                    }
                }
            }

            int index = sortedAllowed.IndexOf(safe);
            if (index >= 0)
            {
                if (index < sortedAllowed.Count - 1)
                {
                    return sortedAllowed[index + 1];
                }
                if (index > 0)
                {
                    return sortedAllowed[index - 1];
                }
            }
            return sortedAllowed.Count > 0 ? sortedAllowed[0] : "15m";
        }

        private static string BuildCanonicalTop2Horizon(ExecutionSessionState session, CanonicalExecutionCandidate canonical)
        {
            if (session == null || canonical == null || !canonical.HasCandidate)
                return canonical == null ? "NONE" : BuildNeighborHorizon(canonical.Horizon);
            string ranked = SafeText(session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string secondHorizon = "NONE";
            decimal secondScore = decimal.MinValue;
            decimal secondNetPerHour = decimal.MinValue;
            decimal secondMakerFill = decimal.MinValue;
            decimal secondCostGap = decimal.MaxValue;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                string normalizedHorizon = NormalizeDecisionHorizon(horizon);
                if (!string.Equals(symbol, canonical.Symbol, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(NormalizeDecisionSide(side), canonical.Side, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedHorizon, canonical.Horizon, StringComparison.OrdinalIgnoreCase))
                    continue;
                decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal makerFill = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_maker_fill_probability"), ExtractDelimitedValue(body, "maker_fill_probability"), ExtractDelimitedValue(body, "fill_prob"), "1.0000"), 1m);
                decimal confidence = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "confidence"), ExtractDelimitedValue(body, "packet_confidence"), "0.5000"), 0.5m);
                decimal score = Math.Round(expectedNet * makerFill * confidence - Math.Max(0m, costGap) - BuildHorizonRiskPenalty(normalizedHorizon, mtc), 4);
                decimal netPerHour = BuildExpectedNetBpsPerHour(expectedNet, normalizedHorizon);
                bool better = score > secondScore;
                if (!better && score == secondScore)
                    better = netPerHour > secondNetPerHour;
                if (!better && score == secondScore && netPerHour == secondNetPerHour)
                    better = makerFill > secondMakerFill;
                if (!better && score == secondScore && netPerHour == secondNetPerHour && makerFill == secondMakerFill)
                    better = costGap < secondCostGap;
                if (!better)
                    continue;
                secondHorizon = normalizedHorizon;
                secondScore = score;
                secondNetPerHour = netPerHour;
                secondMakerFill = makerFill;
                secondCostGap = costGap;
            }
            if (string.Equals(secondHorizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return BuildNeighborHorizon(canonical.Horizon);
            return secondHorizon;
        }

        private static string BuildEvRankingBoardLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate)
            {
                string blocker = ResolvePublishedCanonicalBlocker(session, canonical);
                string action = canonical.IsExecutable ? "RUN_LEGAL_DRY_PASS" : ResolvePublishedCanonicalNextAction(session, canonical);
                return "state=EV_RANKING_READY"
                    + "|best=" + SafeRuntimeToken(CompactTruthToken(canonical.Key, 64))
                    + "|oos_pass_count=" + canonical.OosPassCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|ev_bps=" + FormatRuntimeDecimal(canonical.LegalProfitScore, 4)
                    + "|expected_net_bps=" + FormatRuntimeDecimal(canonical.ExpectedNetBps, 4)
                    + "|expected_net_bps_per_hour=" + FormatRuntimeDecimal(canonical.ExpectedNetBpsPerHour, 4)
                    + "|mtc=" + FormatRuntimeDecimal(canonical.MoveToCostRatio, 4)
                    + "|cost_gap_bps=" + FormatRuntimeDecimal(canonical.CostGapBps, 4)
                    + "|decision_basis=canonical_legal_profit_score"
                    + "|usdt=display_risk_derivative"
                    + "|policy_allowed_candidates=" + canonical.PolicyAllowedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_blocked_candidates=" + canonical.PolicyBlockedCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|policy_demotion_applied=" + canonical.PolicyDemotionApplied.ToString().ToLowerInvariant()
                    + "|policy_rotation_target=" + SafeRuntimeToken(FirstNonNone(canonical.PolicyRotationTarget, "NONE"))
                    + "|global_opportunity_candidates=" + canonical.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|legal_executable_candidates=" + canonical.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|opportunity_rotation_decision=" + SafeRuntimeToken(FirstNonNone(canonical.OpportunityRotationDecision, "NONE"))
                    + "|next_opportunity_target=" + SafeRuntimeToken(FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                    + "|best_opportunity_blocker=" + SafeRuntimeToken(FirstNonNone(canonical.BestOpportunityBlocker, "NONE"))
                    + "|best_opportunity_mtc=" + FormatRuntimeDecimal(canonical.BestOpportunityMtc, 4)
                    + "|best_top2_mtc=" + FormatRuntimeDecimal(canonical.BestTop2Mtc, 4)
                    + "|blocker=" + SafeRuntimeToken(blocker)
                    + "|next_action=" + SafeRuntimeToken(action);
            }
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string bestKey = "NONE";
            string bestAction = "WAIT_FOR_OOS_PASS";
            decimal bestEv = decimal.MinValue;
            decimal bestNet = 0m;
            decimal bestMtc = 0m;
            decimal bestCostGap = 0m;
            int oosPass = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                bool pass = IsOosPassForLegal(oos);
                if (!pass)
                    continue;
                oosPass++;
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "price"), "UNKNOWN");
                if (!string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase) || price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                decimal expectedNet = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_expected_net_bps"), ExtractDelimitedValue(body, "expected_net_bps"), "0"), 0m);
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal costGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999"), 999m);
                decimal makerFill = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "maker_fill_probability"), "1"), 1m);
                if (makerFill <= 0m)
                    makerFill = 1m;
                decimal ev = Math.Round(expectedNet * makerFill + mtc - costGap, 4);
                if (ev > bestEv)
                {
                    bestEv = ev;
                    bestKey = key;
                    bestNet = expectedNet;
                    bestMtc = mtc;
                    bestCostGap = costGap;
                    bestAction = expectedNet > 0m && mtc >= MinFullyLoadedMoveToCostRatio && costGap <= 0m ? "RUN_LEGAL_DRY_PASS" : "WAIT_COST_COMPRESSION_OR_BIGGER_MOVE";
                }
            }
            string state = string.Equals(bestKey, "NONE", StringComparison.OrdinalIgnoreCase)
                ? (oosPass > 0 ? "EV_PRICE_OR_UNIT_BLOCK" : "EV_NO_OOS_PASS")
                : "EV_RANKING_READY";
            return "state=" + SafeRuntimeToken(state)
                + "|best=" + SafeRuntimeToken(CompactTruthToken(bestKey, 64))
                + "|oos_pass_count=" + oosPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|ev_bps=" + FormatRuntimeDecimal(bestEv == decimal.MinValue ? 0m : bestEv, 4)
                + "|expected_net_bps=" + FormatRuntimeDecimal(bestNet, 4)
                + "|mtc=" + FormatRuntimeDecimal(bestMtc, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(bestCostGap, 4)
                + "|decision_basis=bps_first"
                + "|usdt=display_risk_derivative"
                + "|next_action=" + SafeRuntimeToken(bestAction);
        }

        private static string BuildExpectedMoveRealityBoardLine(ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string bestKey = "NONE";
            string source = "EXPECTED_MOVE_SOURCE_EMPTY";
            decimal bestStrength = decimal.MinValue;
            decimal rawMove = 0m;
            decimal p50 = 0m;
            decimal p70 = 0m;
            decimal p90 = 0m;
            decimal selected = 0m;
            string confidence = "NONE";
            string blocker = "NO_RANKED_REJECT";
            string sourceVerdict = "EXPECTED_MOVE_SOURCE_MISSING_BLOCK";
            bool shrinkApplied = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                decimal strength = BuildCandidateEventStrength(body);
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                bool pass = IsOosPassForLegal(oos);
                decimal priority = strength + (pass ? 1000m : 0m);
                if (priority <= bestStrength)
                    continue;
                RuntimeCanonicalCostModel cost = BuildRuntimeCanonicalCostModel(session, session == null ? null : session.DecisionCardTruth, body, session == null ? null : session.SurvivorProductReadbackBundle, key);
                rawMove = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "move_bps"), cost == null ? null : cost.ExpectedMoveBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture), "0"), 0m);
                p50 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_p50_move_bps"), ExtractDelimitedValue(body, "p50_move_bps"), BuildExpectedMoveP50(cost, oos).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)), 0m);
                p70 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_p70_move_bps"), ExtractDelimitedValue(body, "p70_move_bps"), BuildExpectedMoveP70(cost, oos).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)), 0m);
                p90 = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_p90_move_bps"), ExtractDelimitedValue(body, "p90_move_bps"), BuildExpectedMoveP90(cost, oos).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)), 0m);
                selected = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_selected_expected_move_bps"), ExtractDelimitedValue(body, "selected_expected_move_bps"), BuildSelectedExpectedMoveBps(cost, oos).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)), 0m);
                string shrinkText = FirstNonNone(ExtractDelimitedValue(body, "packet_thin_sample_shrink"), ExtractDelimitedValue(body, "thin_sample_shrink"), "NONE");
                shrinkApplied = string.Equals(shrinkText, "NONE", StringComparison.OrdinalIgnoreCase) ? BuildExpectedMoveThinSampleShrink(cost, oos) : string.Equals(shrinkText, "true", StringComparison.OrdinalIgnoreCase);
                confidence = pass && !shrinkApplied ? "NORMAL_OOS_CONFIDENCE" : "THIN_SAMPLE_SHRINK";
                source = FirstNonNone(ExtractDelimitedValue(body, "packet_expected_move_source"), ExtractDelimitedValue(body, "expected_move_source"), BuildExpectedMoveSource(cost, oos));
                sourceVerdict = FirstNonNone(ExtractDelimitedValue(body, "packet_expected_move_source_verdict"), ExtractDelimitedValue(body, "source_verdict"), BuildExpectedMoveSourceVerdict(cost, oos));
                blocker = string.Equals(sourceVerdict, "OK", StringComparison.OrdinalIgnoreCase) ? "NONE" : sourceVerdict;
                bestKey = key;
                bestStrength = priority;
            }
            string state = string.Equals(bestKey, "NONE", StringComparison.OrdinalIgnoreCase) ? "EXPECTED_MOVE_REALITY_EMPTY" : "EXPECTED_MOVE_REALITY_READY";
            return "state=" + SafeRuntimeToken(state)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(bestKey, 64))
                + "|expected_move_source=" + SafeRuntimeToken(source)
                + "|source_verdict=" + SafeRuntimeToken(sourceVerdict)
                + "|raw_move_bps=" + FormatRuntimeDecimal(rawMove, 4)
                + "|p50_move_bps=" + FormatRuntimeDecimal(p50, 4)
                + "|p70_move_bps=" + FormatRuntimeDecimal(p70, 4)
                + "|p90_move_bps=" + FormatRuntimeDecimal(p90, 4)
                + "|selected_expected_move_bps=" + FormatRuntimeDecimal(selected, 4)
                + "|confidence=" + SafeRuntimeToken(confidence)
                + "|thin_sample_shrink=" + (shrinkApplied ? "true" : "false")
                + "|blocker=" + SafeRuntimeToken(blocker)
                + "|decision_basis=bps_distribution";
        }

        private static string BuildOosNearPassQueueLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string top = "NONE";
            string reason = "NO_NEAR_PASS";
            string topSide = "NONE";
            string topHorizon = "NONE";
            decimal bestScore = decimal.MinValue;
            decimal bestGap = 0m;
            decimal bestStrength = 0m;
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (IsOosPassForLegal(oos)
                    || string.Equals(oos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                if (IsStableStableUsdtPair(symbol))
                    continue;
                decimal strength = BuildCandidateEventStrength(body);
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "mtc_cost_reduce_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                decimal score = strength - Math.Max(0m, gap);
                count++;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestGap = gap >= 999999m ? 0m : gap;
                    bestStrength = strength;
                    top = key;
                    topSide = side;
                    topHorizon = horizon;
                    reason = string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) ? "SIDE_STABILITY_REVIEW" : "EVENT_OOS_NEAR_PASS_REVIEW";
                }
            }
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate && !IsOosPassForLegal(canonical.Oos))
            {
                top = canonical.Key;
                topSide = canonical.Side;
                topHorizon = canonical.Horizon;
                bestGap = canonical.CostGapBps >= 999999m ? 0m : canonical.CostGapBps;
                bestStrength = canonical.EventStrength;
                reason = string.Equals(canonical.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || canonical.SideGap > 0m
                    || FirstNonNone(canonical.RepairNextAction, string.Empty).IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "SIDE_STABILITY_REVIEW"
                    : "EVENT_OOS_NEAR_PASS_REVIEW";
            }
            string state = count > 0 ? "OOS_NEAR_PASS_QUEUE_READY" : "OOS_NEAR_PASS_QUEUE_EMPTY";
            string alignedKey = BuildCanonicalBoardAlignmentKey(session);
            if (!string.Equals(alignedKey, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string alignedSymbol;
                string alignedSide;
                string alignedHorizon;
                SplitRejectKey(alignedKey, out alignedSymbol, out alignedSide, out alignedHorizon);
                top = alignedKey;
                topSide = alignedSide;
                topHorizon = alignedHorizon;
                reason = "CANONICAL_REPAIR_TARGET_ALIGNMENT";
                state = "OOS_NEAR_PASS_QUEUE_ALIGNED";
            }
            return "state=" + SafeRuntimeToken(state)
                + "|count=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 64))
                + "|gap=" + FormatRuntimeDecimal(bestGap, 4)
                + "|reason=" + SafeRuntimeToken(reason)
                + "|side=" + SafeRuntimeToken(topSide)
                + "|horizon=" + SafeRuntimeToken(topHorizon)
                + "|event_strength=" + FormatRuntimeDecimal(bestStrength, 4)
                + "|canonical_repair_score=" + FormatRuntimeDecimal(canonical == null ? 0m : canonical.RepairScore, 4)
                + "|hot_oos=" + (canonical != null && canonical.HotOosEligible).ToString().ToLowerInvariant()
                + "|hot_oos_verdict=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.HotOosVerdict, "NONE"))
                + "|cycle_demoted=" + (canonical != null && canonical.CycleDemoted).ToString().ToLowerInvariant()
                + "|cycle_demotion_reason=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.CycleDemotionReason, "NONE"))
                + "|rotation_target=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                + "|live_unlock=false"
                + "|next_action=" + SafeRuntimeToken(BuildCanonicalBoardAlignmentNextAction(session, canonical != null && canonical.HasCandidate ? canonical.NextAction : (count > 0 ? "RUN_SIDE_OR_EVENT_OOS_REVIEW" : "WAIT_MORE_EVENT_EVIDENCE")));
        }

        private static string BuildCanonicalBoardAlignmentKey(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            string top = FirstNonNone(ExtractDelimitedValue(SafeText(session.OosPassMtcProximityBoard, string.Empty), "top"), "NONE");
            if (!string.Equals(top, "NONE", StringComparison.OrdinalIgnoreCase))
                return top;
            string card = SafeText(session.DecisionCardTruth, string.Empty);
            string symbol = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), "NONE");
            string side = FirstNonNone(ExtractDecisionTruthValue(card, "side"), ExtractDecisionTruthValue(card, "idea_side"), "NO_TRADE");
            string horizon = FirstNonNone(ExtractDecisionTruthValue(card, "horizon"), "NONE");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return symbol + "_" + NormalizeDecisionSide(side) + "_" + NormalizeDecisionHorizon(horizon);
        }

        private static string BuildCanonicalBoardAlignmentNextAction(ExecutionSessionState session, string fallback)
        {
            if (session == null)
                return FirstNonNone(fallback, "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
            string board = SafeText(session.OosPassMtcProximityBoard, string.Empty);
            string unlock = FirstNonNone(ExtractDelimitedValue(board, "unlock"), "NONE");
            if (!string.Equals(unlock, "NONE", StringComparison.OrdinalIgnoreCase))
                return unlock;
            string card = SafeText(session.DecisionCardTruth, string.Empty);
            string repair = FirstNonNone(ExtractDecisionTruthValue(card, "canonical_repair_next_action"), "NONE");
            if (!string.Equals(repair, "NONE", StringComparison.OrdinalIgnoreCase))
                return repair;
            return FirstNonNone(fallback, "ROTATE_TO_NEXT_LEGAL_MAKER_SLOT");
        }

        private static string BuildOosNearPassRepairBoardLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string top = "NONE";
            string root = "NO_NEAR_PASS";
            string repair = "WAIT_MORE_EVENT_EVIDENCE";
            string queue = "NONE";
            decimal bestScore = decimal.MinValue;
            decimal bestNearScore = 0m;
            decimal bestPassGap = 0m;
            decimal bestMissingSamples = 0m;
            decimal bestSideGap = 0m;
            decimal bestRegimeGap = 0m;
            decimal bestHorizonGap = 0m;
            decimal bestEventStrength = 0m;
            int count = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (IsOosPassForLegal(oos)
                    || string.Equals(oos, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oos, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string side;
                string horizon;
                SplitRejectKey(key, out symbol, out side, out horizon);
                if (IsStableStableUsdtPair(symbol))
                    continue;
                decimal nearScore = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_near_pass_score"), "0"), 0m);
                decimal passGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "pass_gap"), "999999"), 999999m);
                string missingText = FirstNonNone(ExtractDelimitedValue(body, "missing_samples"), ExtractDelimitedValue(body, "oos_missing"), "0");
                decimal missingSamples = ParseDecimal(missingText, 0m);
                decimal sideGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "side_gap"), "0"), 0m);
                decimal regimeGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "regime_gap"), "0"), 0m);
                decimal horizonGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "horizon_gap"), "0"), 0m);
                decimal eventStrength = BuildCandidateEventStrength(body);
                decimal score = nearScore + eventStrength - Math.Max(0m, passGap) - Math.Max(0m, missingSamples) * 0.0500m;
                count++;
                if (score <= bestScore)
                    continue;
                bestScore = score;
                bestNearScore = nearScore;
                bestPassGap = passGap >= 999999m ? 0m : passGap;
                bestMissingSamples = missingSamples;
                bestSideGap = sideGap;
                bestRegimeGap = regimeGap;
                bestHorizonGap = horizonGap;
                bestEventStrength = eventStrength;
                top = key;
                root = FirstNonNone(ExtractDelimitedValue(body, "root"), ExtractDelimitedValue(body, "final"), oos);
                repair = FirstNonNone(ExtractDelimitedValue(body, "repair_action"), BuildOosRepairAction(oos, root, missingText, FirstNonNone(ExtractDelimitedValue(body, "cost_action"), "NONE")));
                if (string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) || sideGap > 0m || repair.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "SIDE_STABILITY_COURT";
                else if (missingSamples > 0m || string.Equals(oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase) || repair.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "WAIT_MORE_SAMPLES_OR_SHADOW_DUE";
                else if (regimeGap > 0m || repair.IndexOf("REGIME", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "REGIME_RECHECK";
                else if (horizonGap > 0m || repair.IndexOf("HORIZON", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "ADAPTIVE_HORIZON_REPAIR";
                else if (root.IndexOf("PRICE", StringComparison.OrdinalIgnoreCase) >= 0 || root.IndexOf("SCALE", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "PRICE_SCALE_REPAIR";
                else
                    queue = "EVENT_ALPHA_RECHECK";
            }
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate && !IsOosPassForLegal(canonical.Oos))
            {
                top = canonical.Key;
                root = FirstNonNone(canonical.RepairRoot, canonical.BlockerDetail, canonical.Oos);
                repair = FirstNonNone(canonical.RepairNextAction, canonical.NextAction);
                bestNearScore = canonical.NearPassScore;
                bestPassGap = canonical.PassGap >= 999999m ? 0m : canonical.PassGap;
                bestMissingSamples = canonical.MissingSamples;
                bestSideGap = canonical.SideGap;
                bestRegimeGap = canonical.RegimeGap;
                bestHorizonGap = canonical.HorizonGap;
                bestEventStrength = canonical.EventStrength;
                if (string.Equals(canonical.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || canonical.SideGap > 0m
                    || repair.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0)
                    queue = "SIDE_STABILITY_COURT";
                else if (!canonical.DataReady || string.Equals(canonical.Oos, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                    queue = "WAIT_MORE_SAMPLES_OR_SHADOW_DUE";
                else if (canonical.RegimeGap > 0m)
                    queue = "REGIME_RECHECK";
                else if (canonical.HorizonGap > 0m)
                    queue = "ADAPTIVE_HORIZON_REPAIR";
                else if (!canonical.BookReady)
                    queue = "PRICE_SCALE_REPAIR";
                else
                    queue = "EVENT_ALPHA_RECHECK";
            }
            string state = count > 0 ? "OOS_NEAR_PASS_REPAIR_READY" : "OOS_NEAR_PASS_REPAIR_EMPTY";
            string next = canonical != null && canonical.HasCandidate ? canonical.NextAction : (count > 0 ? "RUN_OOS_NEAR_PASS_REPAIR" : "WAIT_MORE_EVENT_EVIDENCE");
            string alignedKey = BuildCanonicalBoardAlignmentKey(session);
            if (!string.Equals(alignedKey, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                top = alignedKey;
                root = FirstNonNone(ExtractDelimitedValue(SafeText(session == null ? null : session.OosPassMtcProximityBoard, string.Empty), "root"), root);
                repair = BuildCanonicalBoardAlignmentNextAction(session, repair);
                queue = "CANONICAL_REPAIR_TARGET";
                next = BuildCanonicalBoardAlignmentNextAction(session, next);
                state = "OOS_NEAR_PASS_REPAIR_ALIGNED";
            }
            return "state=" + SafeRuntimeToken(state)
                + "|count=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 64))
                + "|canonical_repair_score=" + FormatRuntimeDecimal(canonical == null ? 0m : canonical.RepairScore, 4)
                + "|global_opportunity_candidates=" + (canonical == null ? "0" : canonical.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|legal_executable_candidates=" + (canonical == null ? "0" : canonical.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|opportunity_rotation_decision=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.OpportunityRotationDecision, "NONE"))
                + "|next_opportunity_target=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                + "|oos_near_pass_score=" + FormatRuntimeDecimal(bestNearScore, 4)
                + "|pass_gap=" + FormatRuntimeDecimal(bestPassGap, 4)
                + "|missing_samples=" + FormatRuntimeDecimal(bestMissingSamples, 4)
                + "|side_gap=" + FormatRuntimeDecimal(bestSideGap, 4)
                + "|regime_gap=" + FormatRuntimeDecimal(bestRegimeGap, 4)
                + "|horizon_gap=" + FormatRuntimeDecimal(bestHorizonGap, 4)
                + "|event_strength=" + FormatRuntimeDecimal(bestEventStrength, 4)
                + "|root=" + SafeRuntimeToken(root)
                + "|repair=" + SafeRuntimeToken(repair)
                + "|queue=" + SafeRuntimeToken(queue)
                + "|side_court_verdict=" + SafeRuntimeToken(canonical == null ? "NONE" : canonical.SideCourtVerdict)
                + "|side_court_demoted=" + (canonical != null && canonical.SideCourtDemoted).ToString().ToLowerInvariant()
                + "|side_court_demote_reason=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.SideCourtDemotionReason, "NONE"))
                + "|hot_oos=" + (canonical != null && canonical.HotOosEligible).ToString().ToLowerInvariant()
                + "|hot_oos_verdict=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.HotOosVerdict, "NONE"))
                + "|cycle_demoted=" + (canonical != null && canonical.CycleDemoted).ToString().ToLowerInvariant()
                + "|cycle_demotion_reason=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.CycleDemotionReason, "NONE"))
                + "|rotation_target=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                + "|floor_gap_driver=" + SafeRuntimeToken(canonical == null ? "UNKNOWN" : FirstNonNone(canonical.FloorGapDriver, "UNKNOWN"))
                + "|fastest_clean_proof_path=" + SafeRuntimeToken(canonical == null ? "WAIT_FOR_CLEAN_TESTNET_PROOF" : FirstNonNone(canonical.FastestCleanProofPath, "WAIT_FOR_CLEAN_TESTNET_PROOF"))
                + "|submit_unlock=false"
                + "|proof=false"
                + "|next_action=" + SafeRuntimeToken(next);
        }

        private static string BuildSideCourtExecutionQueueLine(ExecutionSessionState session, UnifiedExchangeClient testnetClient = null)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string top = "NONE";
            string side = "NONE";
            string horizon = "NONE";
            string regime = "UNKNOWN";
            string eventEpoch = "UNKNOWN";
            string verdict = "NONE";
            string reason = "NO_SIDE_INSTABILITY";
            decimal bestScore = decimal.MinValue;
            decimal bestSideGap = 0m;
            decimal bestPassGap = 0m;
            decimal pUp = 0m;
            decimal pDown = 0m;
            decimal pNoTrade = 0m;
            int jobs = 0;
            int processed = 0;
            int stablePass = 0;
            int noTradeDominates = 0;
            int flipRisk = 0;
            int dataLimited = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                string repair = FirstNonNone(ExtractDelimitedValue(body, "repair_action"), "NONE");
                decimal sideGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "side_gap"), "0"), 0m);
                if (!string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    && sideGap <= 0m
                    && repair.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string key = body;
                int pipe = key.IndexOf('|');
                if (pipe >= 0)
                    key = key.Substring(0, pipe);
                string symbol;
                string rowSide;
                string rowHorizon;
                SplitRejectKey(key, out symbol, out rowSide, out rowHorizon);
                if (IsStableStableUsdtPair(symbol))
                    continue;
                decimal nearScore = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_near_pass_score"), "0"), 0m);
                decimal passGap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "pass_gap"), "999999"), 999999m);
                decimal eventStrength = BuildCandidateEventStrength(body);
                decimal score = nearScore + eventStrength + sideGap - Math.Max(0m, passGap);
                jobs++;
                if (processed < 8)
                {
                    processed++;
                    string rowVerdict = BuildSideStabilityCourtVerdict(oos, FirstNonNone(ExtractDelimitedValue(body, "final"), ExtractDelimitedValue(body, "root"), "UNKNOWN"), rowSide);
                    if (string.Equals(rowVerdict, "SIDE_STABLE_PASS", StringComparison.OrdinalIgnoreCase))
                        stablePass++;
                    else if (string.Equals(rowVerdict, "SIDE_NO_TRADE_DOMINATES", StringComparison.OrdinalIgnoreCase))
                        noTradeDominates++;
                    else if (string.Equals(rowVerdict, "SIDE_FLIP_RISK", StringComparison.OrdinalIgnoreCase))
                        flipRisk++;
                    else
                        dataLimited++;
                }
                if (score <= bestScore)
                    continue;
                bestScore = score;
                top = key;
                side = rowSide;
                horizon = rowHorizon;
                regime = FirstNonNone(ExtractDelimitedValue(body, "regime"), ExtractDelimitedValue(body, "packet_regime"), "UNKNOWN");
                eventEpoch = FirstNonNone(ExtractDelimitedValue(body, "event_epoch"), ExtractDelimitedValue(body, "packet_event_epoch"), "CURRENT");
                bestSideGap = sideGap;
                bestPassGap = passGap >= 999999m ? 0m : passGap;
                verdict = "SIDE_COURT_REQUIRED";
                reason = string.Equals(oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) ? "OOS_SIDE_INSTABILITY" : "SIDE_GAP_REPAIR";
                decimal edge = Math.Abs(ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_edge"), ExtractDelimitedValue(body, "move_bps"), "0"), 0m));
                decimal bias = Math.Min(0.2500m, edge / 200m);
                if (string.Equals(rowSide, "LONG", StringComparison.OrdinalIgnoreCase))
                {
                    pUp = 0.5000m + bias;
                    pDown = Math.Max(0m, 0.5000m - bias);
                }
                else if (string.Equals(rowSide, "SHORT", StringComparison.OrdinalIgnoreCase))
                {
                    pDown = 0.5000m + bias;
                    pUp = Math.Max(0m, 0.5000m - bias);
                }
                else
                {
                    pUp = 0.3333m;
                    pDown = 0.3333m;
                }
                pNoTrade = Math.Max(0m, 1.0000m - Math.Min(1.0000m, pUp + pDown));
            }
            CanonicalExecutionCandidate canonical = ResolveCanonicalExecutionCandidateRuntime.ResolveCanonicalExecutionCandidate(session, testnetClient);
            if (canonical != null && canonical.HasCandidate && !IsOosPassForLegal(canonical.Oos)
                && (string.Equals(canonical.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase)
                    || canonical.SideGap > 0m
                    || FirstNonNone(canonical.RepairNextAction, string.Empty).IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                top = canonical.Key;
                side = canonical.Side;
                horizon = canonical.Horizon;
                bestSideGap = canonical.SideGap;
                bestPassGap = canonical.PassGap >= 999999m ? 0m : canonical.PassGap;
                verdict = FirstNonNone(canonical.SideCourtVerdict, "SIDE_COURT_REQUIRED");
                reason = string.Equals(canonical.Oos, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase) ? "OOS_SIDE_INSTABILITY" : "SIDE_GAP_REPAIR";
                if (string.Equals(side, "LONG", StringComparison.OrdinalIgnoreCase))
                {
                    pUp = 0.5000m;
                    pDown = 0.5000m;
                }
                else if (string.Equals(side, "SHORT", StringComparison.OrdinalIgnoreCase))
                {
                    pDown = 0.5000m;
                    pUp = 0.5000m;
                }
                pNoTrade = 0m;
            }
            string state = jobs > 0 ? "SIDE_COURT_EXECUTION_READY" : "SIDE_COURT_EXECUTION_EMPTY";
            string alignedKey = BuildCanonicalBoardAlignmentKey(session);
            if (!string.Equals(alignedKey, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string alignedSymbol;
                string alignedSide;
                string alignedHorizon;
                SplitRejectKey(alignedKey, out alignedSymbol, out alignedSide, out alignedHorizon);
                top = alignedKey;
                side = alignedSide;
                horizon = alignedHorizon;
                string alignedNext = BuildCanonicalBoardAlignmentNextAction(session, "WAIT_EVENT_SIDE_EVIDENCE");
                bool alignedSideCourt = string.Equals(alignedNext, "RUN_SIDE_STABILITY_COURT", StringComparison.OrdinalIgnoreCase);
                verdict = alignedSideCourt ? "SIDE_COURT_REQUIRED" : "SIDE_COURT_NOT_REQUIRED";
                reason = alignedSideCourt ? "CANONICAL_SIDE_REPAIR_TARGET" : "CANONICAL_NON_SIDE_REPAIR_TARGET";
                state = alignedSideCourt ? "SIDE_COURT_EXECUTION_ALIGNED" : "SIDE_COURT_EXECUTION_ALIGNED_NO_SIDE_JOB";
            }
            string cacheKey = SafeRuntimeToken(CompactTruthToken(top, 48)) + "_" + SafeRuntimeToken(side) + "_" + SafeRuntimeToken(horizon) + "_" + SafeRuntimeToken(regime) + "_" + SafeRuntimeToken(eventEpoch);
            return "state=" + SafeRuntimeToken(state)
                + "|jobs=" + jobs.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|processed=" + processed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|stable_pass=" + stablePass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|no_trade_dominates=" + noTradeDominates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|flip_risk=" + flipRisk.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|data_limited=" + dataLimited.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top=" + SafeRuntimeToken(CompactTruthToken(top, 64))
                + "|side=" + SafeRuntimeToken(side)
                + "|horizon=" + SafeRuntimeToken(horizon)
                + "|canonical_repair_score=" + FormatRuntimeDecimal(canonical == null ? 0m : canonical.RepairScore, 4)
                + "|global_opportunity_candidates=" + (canonical == null ? "0" : canonical.GlobalOpportunityCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|legal_executable_candidates=" + (canonical == null ? "0" : canonical.LegalExecutableCandidateCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "|opportunity_rotation_decision=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.OpportunityRotationDecision, "NONE"))
                + "|next_opportunity_target=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                + "|verdict=" + SafeRuntimeToken(verdict)
                + "|reason=" + SafeRuntimeToken(reason)
                + "|side_court_demoted=" + (canonical != null && canonical.SideCourtDemoted).ToString().ToLowerInvariant()
                + "|side_court_demote_reason=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.SideCourtDemotionReason, "NONE"))
                + "|hot_oos=" + (canonical != null && canonical.HotOosEligible).ToString().ToLowerInvariant()
                + "|hot_oos_verdict=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.HotOosVerdict, "NONE"))
                + "|cycle_demoted=" + (canonical != null && canonical.CycleDemoted).ToString().ToLowerInvariant()
                + "|cycle_demotion_reason=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.CycleDemotionReason, "NONE"))
                + "|rotation_target=" + SafeRuntimeToken(canonical == null ? "NONE" : FirstNonNone(canonical.NextOpportunityTarget, "NONE"))
                + "|P_up=" + FormatRuntimeDecimal(pUp, 4)
                + "|P_down=" + FormatRuntimeDecimal(pDown, 4)
                + "|P_no_trade=" + FormatRuntimeDecimal(pNoTrade, 4)
                + "|side_gap=" + FormatRuntimeDecimal(bestSideGap, 4)
                + "|pass_gap=" + FormatRuntimeDecimal(bestPassGap, 4)
                + "|cache_key=" + SafeRuntimeToken(CompactTruthToken(cacheKey, 72))
                + "|recheck_sec=15"
                + "|submit_unlock=false"
                + "|proof=false"
                + "|next_action=" + SafeRuntimeToken(BuildCanonicalBoardAlignmentNextAction(session, canonical != null && canonical.HasCandidate ? canonical.NextAction : (jobs > 0 ? "RUN_SIDE_STABILITY_COURT" : "WAIT_EVENT_SIDE_EVIDENCE")));
        }

        private static string BuildOosFailOutcomeAuditBoardLine(string path, ExecutionSessionState session)
        {
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int nearPass = 0;
            int trueFail = 0;
            int overfit = 0;
            int sideInstability = 0;
            int dataLimited = 0;
            string topReview = "NONE";
            decimal bestReviewScore = decimal.MinValue;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                if (string.IsNullOrWhiteSpace(body))
                    continue;
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                string eventOos = BuildEventOosVerdict(oos);
                if (string.Equals(eventOos, "EVENT_OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase))
                    trueFail++;
                else if (string.Equals(eventOos, "EVENT_OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase))
                    overfit++;
                else if (string.Equals(eventOos, "EVENT_OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                    sideInstability++;
                else if (!IsOosPassForLegal(oos))
                    dataLimited++;
                decimal nearScore = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "oos_near_pass_score"), "0"), 0m);
                if (nearScore > 0m)
                    nearPass++;
                decimal eventStrength = BuildCandidateEventStrength(body);
                decimal reviewScore = nearScore + eventStrength;
                if (reviewScore > bestReviewScore)
                {
                    bestReviewScore = reviewScore;
                    string key = body;
                    int pipe = key.IndexOf('|');
                    if (pipe >= 0)
                        key = key.Substring(0, pipe);
                    topReview = key;
                }
            }
            int tooStrictBins = CountLedgerRowsContaining(path, "OOS_TOO_STRICT_BIN", 520);
            int falsePositiveBins = CountLedgerRowsContaining(path, "OOS_FALSE_POSITIVE_BIN", 520);
            int readmission = CountLedgerRowsContaining(path, "PROBATION_REVIEW", 520);
            int noTradeRegret = CountLedgerRowsContaining(path, "NO_TRADE_REGRET_BIN", 520);
            int oosFailOutcomes = CountLedgerRowsContaining(path, "OOS_FAIL", 520);
            string nextAction = "SCHEDULE_OOS_FAIL_OUTCOME_AUDIT";
            if (tooStrictBins > 0 || readmission > 0)
                nextAction = "REVIEW_FALSE_NEGATIVE_PROBATION";
            else if (falsePositiveBins > 0)
                nextAction = "DEMOTE_FALSE_POSITIVE_OOS_PASS_BINS";
            else if (nearPass > 0)
                nextAction = "CREATE_SHADOW_DUE_FOR_OOS_NEAR_PASS";
            else if (sideInstability > 0)
                nextAction = "RUN_SIDE_STABILITY_COURT";
            string state = (nearPass + oosFailOutcomes + tooStrictBins + falsePositiveBins + readmission) > 0 ? "OOS_FAIL_OUTCOME_AUDIT_READY" : "OOS_FAIL_OUTCOME_AUDIT_EMPTY";
            return "state=" + SafeRuntimeToken(state)
                + "|near_pass=" + nearPass.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|true_fail=" + trueFail.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|overfit=" + overfit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|side_instability=" + sideInstability.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|data_limited=" + dataLimited.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_fail_outcomes=" + oosFailOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_too_strict_bins=" + tooStrictBins.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_false_positive_bins=" + falsePositiveBins.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|no_trade_regret_bins=" + noTradeRegret.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|readmission_candidates=" + readmission.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|top_review=" + SafeRuntimeToken(CompactTruthToken(topReview, 64))
                + "|next_action=" + SafeRuntimeToken(nextAction)
                + "|submit_unlock=false"
                + "|proof=false";
        }

        private static string BuildCostCompressionWatchlistLine(ExecutionSessionState session)
        {
            List<string> rows = BuildCostCompressionCandidateRows(session);
            string top = "NONE";
            string topSide = "NONE";
            string topHorizon = "NONE";
            decimal bestGap = 999999m;
            decimal bestMtc = 0m;
            decimal spreadNow = 0m;
            decimal spreadTarget = 0m;
            string bestComponent = "NONE";
            string bestRepairPath = "NONE";
            int recheck = 60;
            int count = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                string row = SafeText(rows[i], string.Empty);
                int eq = row.IndexOf('=');
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                bool compactEdgeFactory = string.Equals(ExtractDelimitedValue(body, "source"), "EDGE_FACTORY", StringComparison.OrdinalIgnoreCase);
                string oos = FirstNonNone(ExtractDelimitedValue(body, "oos"), "UNKNOWN");
                if (!IsOosPassForLegal(oos))
                    continue;
                string unit = FirstNonNone(ExtractDelimitedValue(body, "unit_verdict"), ExtractDelimitedValue(body, "unit"), "UNKNOWN");
                string maker = FirstNonNone(ExtractDelimitedValue(body, "packet_maker_precheck"), ExtractDelimitedValue(body, "maker"), "UNKNOWN");
                string price = FirstNonNone(ExtractDelimitedValue(body, "packet_price_status"), ExtractDelimitedValue(body, "price"), "UNKNOWN");
                string book = FirstNonNone(ExtractDelimitedValue(body, "book"), "UNKNOWN");
                string filters = FirstNonNone(ExtractDelimitedValue(body, "filter"), ExtractDelimitedValue(body, "filters"), "UNKNOWN");
                string entryFeasibility = FirstNonNone(ExtractDelimitedValue(body, "packet_entry_feasibility"), "UNKNOWN");
                string exitFeasibility = FirstNonNone(ExtractDelimitedValue(body, "packet_exit_feasibility"), "UNKNOWN");
                decimal mtc = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_mtc"), ExtractDelimitedValue(body, "mtc"), "0"), 0m);
                decimal gap = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "packet_cost_gap_bps"), ExtractDelimitedValue(body, "cost_gap_bps"), "999999"), 999999m);
                string cost = FirstNonNone(ExtractDelimitedValue(body, "cost"), ExtractDelimitedValue(body, "cost_blocker"), "NONE");
                string component = FirstNonNone(ExtractDelimitedValue(body, "dominant_cost_component"), ExtractDelimitedValue(body, "adaptive_dominant_cost_component"), cost, "NONE");
                string repairPath = FirstNonNone(ExtractDelimitedValue(body, "cost_repair_path"), ExtractDelimitedValue(body, "adaptive_cost_repair_path"), "FIX_COST_FACTORY");
                bool unitOk = string.Equals(unit, "OK", StringComparison.OrdinalIgnoreCase);
                bool makerOk = maker.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || maker.IndexOf("PACKET_MAKER_PRECHECK_PA", StringComparison.OrdinalIgnoreCase) >= 0;
                bool bookReady = book.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0;
                bool filterReady = filters.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0;
                bool priceOk = price.IndexOf("OK", StringComparison.OrdinalIgnoreCase) >= 0 || (bookReady && filterReady);
                bool entryOk = entryFeasibility.IndexOf("FEASIBLE", StringComparison.OrdinalIgnoreCase) >= 0 || (compactEdgeFactory && bookReady && filterReady);
                bool exitOk = exitFeasibility.IndexOf("FEASIBLE", StringComparison.OrdinalIgnoreCase) >= 0 || (compactEdgeFactory && bookReady && filterReady);
                bool costBlocked = cost.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || cost.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                    || component.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || component.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || component.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                    || component.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0;
                if (gap >= 999999m && compactEdgeFactory && costBlocked)
                    gap = 0m;
                if (!unitOk || !makerOk || !priceOk || !entryOk || !exitOk || mtc < 2.7000m || gap > EventCostGapHotBps || !costBlocked)
                    continue;
                count++;
                if (gap < bestGap)
                {
                    string key = body;
                    int pipe = key.IndexOf('|');
                    if (pipe >= 0)
                        key = key.Substring(0, pipe);
                    string symbol;
                    string side;
                    string horizon;
                    SplitRejectKey(key, out symbol, out side, out horizon);
                    bestGap = gap;
                    top = symbol;
                    topSide = side;
                    topHorizon = horizon;
                    bestMtc = mtc;
                    spreadNow = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "spread_bps"), "0"), 0m);
                    spreadTarget = ParseDecimal(FirstNonNone(ExtractDelimitedValue(body, "required_spread_bps"), ExtractDelimitedValue(body, "packet_required_spread_bps"), "0"), 0m);
                    bestComponent = component;
                    bestRepairPath = repairPath;
                    recheck = 5;
                }
            }
            if (count <= 0)
            {
                string card = SafeText(session == null ? null : session.DecisionCardTruth, string.Empty);
                string finalBlocker = FirstNonNone(
                    ExtractDecisionTruthValue(card, "final_blocker"),
                    ExtractDecisionTruthValue(card, "canonical_execution_blocker"),
                    ExtractDecisionTruthValue(card, "blocker"),
                    "NONE");
                string cardComponent = FirstNonNone(
                    ExtractDecisionTruthValue(card, "dominant_cost_component"),
                    ExtractDecisionTruthValue(card, "cost_component"),
                    "NONE");
                string cardRepairPath = FirstNonNone(ExtractDecisionTruthValue(card, "cost_repair_path"), "NONE");
                bool finalCostBlocked = string.Equals(finalBlocker, "NO_COST_ELIGIBLE_CANDIDATE", StringComparison.OrdinalIgnoreCase)
                    || finalBlocker.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardComponent.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardComponent.IndexOf("FEE", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardComponent.IndexOf("DEPTH", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardComponent.IndexOf("SLIPPAGE", StringComparison.OrdinalIgnoreCase) >= 0
                    || cardRepairPath.IndexOf("SPREAD", StringComparison.OrdinalIgnoreCase) >= 0;
                if (finalCostBlocked)
                {
                    count = 1;
                    top = FirstNonNone(ExtractDecisionTruthValue(card, "symbol"), session == null ? null : session.OwnerSymbol, "NONE");
                    topSide = FirstNonNone(ExtractDecisionTruthValue(card, "side"), ExtractDecisionTruthValue(card, "idea_side"), "NONE");
                    topHorizon = FirstNonNone(ExtractDecisionTruthValue(card, "selected_horizon"), ExtractDecisionTruthValue(card, "horizon"), "NONE");
                    bestMtc = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(card, "mtc"), ExtractDecisionTruthValue(card, "move_to_cost_ratio"), "0"), 0m);
                    bestGap = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(card, "cost_gap_bps"), "0"), 0m);
                    spreadNow = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(card, "spread_now_bps"), ExtractDecisionTruthValue(card, "spread_bps"), "0"), 0m);
                    spreadTarget = ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(card, "spread_target_bps"), "0"), 0m);
                    bestComponent = cardComponent;
                    bestRepairPath = FirstNonNone(cardRepairPath, "WAIT_SPREAD_COMPRESSION_OR_PROMOTE_LONGER_HORIZON");
                    recheck = 5;
                }
            }
            string state = count > 0 ? "COST_COMPRESSION_WATCHLIST_READY" : "COST_COMPRESSION_WATCHLIST_EMPTY";
            return "state=" + SafeRuntimeToken(state)
                + "|count=" + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|symbol=" + SafeRuntimeToken(top)
                + "|side=" + SafeRuntimeToken(topSide)
                + "|horizon=" + SafeRuntimeToken(topHorizon)
                + "|mtc=" + FormatRuntimeDecimal(bestMtc, 4)
                + "|cost_gap_bps=" + FormatRuntimeDecimal(bestGap >= 999999m ? 0m : bestGap, 4)
                + "|spread_now=" + FormatRuntimeDecimal(spreadNow, 4)
                + "|spread_target=" + FormatRuntimeDecimal(spreadTarget, 4)
                + "|dominant_cost_component=" + SafeRuntimeToken(bestComponent)
                + "|cost_repair_path=" + SafeRuntimeToken(bestRepairPath)
                + "|recheck_sec=" + recheck.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|next_action=" + (count > 0 ? "FAST_COST_FACTORY_RECHECK" : "WAIT_REAL_NEAR_LEGAL_COST_COMPRESSION")
                + "|submit_unlock=false";
        }

        private static List<string> BuildCostCompressionCandidateRows(ExecutionSessionState session)
        {
            List<string> rows = new List<string>();
            string ranked = SafeText(session == null ? null : session.NoLegalSlotRankedRejects, string.Empty);
            string[] rankedRows = ranked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rankedRows.Length; i++)
                rows.Add(rankedRows[i]);
            string proximity = SafeText(session == null ? null : session.OosPassMtcProximityBoard, string.Empty);
            string edgeRows = ExtractDelimitedValue(proximity, "edge_factory_rows");
            string adaptive = SafeText(session == null ? null : session.AdaptiveHorizonBoard, string.Empty);
            string adaptiveComponent = FirstNonNone(ExtractDelimitedValue(adaptive, "dominant_cost_component"), "NONE");
            string adaptiveRepairPath = FirstNonNone(ExtractDelimitedValue(adaptive, "cost_repair_path"), "FIX_COST_FACTORY");
            string adaptiveSpreadNow = FirstNonNone(ExtractDelimitedValue(adaptive, "spread_now_bps"), "0");
            string adaptiveSpreadTarget = FirstNonNone(ExtractDelimitedValue(adaptive, "spread_target_bps"), "0");
            string[] compactRows = edgeRows.Split(new[] { '~' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < compactRows.Length; i++)
            {
                string row = SafeText(compactRows[i], string.Empty);
                if (row.Length <= 0)
                    continue;
                int eq = row.IndexOf('=');
                string prefix = eq >= 0 ? row.Substring(0, eq + 1) : "edge" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "=";
                string body = eq >= 0 ? row.Substring(eq + 1) : row;
                body = body.Replace('/', '|');
                body = body + "|source=EDGE_FACTORY"
                    + "|adaptive_dominant_cost_component=" + SafeRuntimeToken(adaptiveComponent)
                    + "|adaptive_cost_repair_path=" + SafeRuntimeToken(adaptiveRepairPath)
                    + "|spread_bps=" + SafeRuntimeToken(adaptiveSpreadNow)
                    + "|required_spread_bps=" + SafeRuntimeToken(adaptiveSpreadTarget);
                rows.Add(prefix + body);
            }
            return rows;
        }

        private static string BuildOutcomeLearningBoardLine(string path)
        {
            int due = CountLedgerRowsByRecordType(path, "SHADOW_DUE", 520);
            int pendingDue = CountOutstandingDueOutcomes(path);
            int outcomes = CountLedgerRowsByRecordType(path, "SHADOW_OUTCOME", 520);
            int calibration = CountLedgerRowsByRecordType(path, "CALIBRATION_UPDATE", 520);
            int rollups = CountLedgerRowsByRecordType(path, "SCOREBOARD_ROLLUP", 520);
            int useful = CountLedgerRowsContaining(path, "SHADOW_OUTCOME_USEFUL", 520);
            int blocked = CountLedgerRowsContaining(path, "SHADOW_OUTCOME_BLOCKED_PRICE_DATA", 520);
            int eventOosSamples = CountLedgerRowsContaining(path, "EVENT_OOS_", 520);
            int readmissionReview = CountLedgerRowsContaining(path, "PROBATION_REVIEW", 520);
            int oosFailOutcomes = CountLedgerRowsContaining(path, "OOS_FAIL", 520);
            int oosTooStrictBins = CountLedgerRowsContaining(path, "OOS_TOO_STRICT_BIN", 520);
            int oosFalsePositiveBins = CountLedgerRowsContaining(path, "OOS_FALSE_POSITIVE_BIN", 520);
            int noTradeRegretBins = CountLedgerRowsContaining(path, "NO_TRADE_REGRET_BIN", 520);
            int oosPassFailOutcomes = CountLedgerRowsContaining(path, "EVENT_OOS_PASS", 520) + CountLedgerRowsContaining(path, "OOS_PASS", 520);
            int expectedMoveWeakOutcomes = CountLedgerRowsContaining(path, "EXPECTED_MOVE_SOURCE_WEAK", 520) + CountLedgerRowsContaining(path, "EXPECTED_MOVE_SOURCE_MISSING_BLOCK", 520);
            int costSourceMissingOutcomes = CountLedgerRowsContaining(path, "COST_SOURCE_MISSING_BLOCK", 520);
            int cardMissingOutcomes = CountLedgerRowsContaining(path, "CARD_SOURCE_MISSING_BLOCK", 520) + CountLedgerRowsContaining(path, "CARD_INCOMPLETE_NON_EXECUTABLE", 520);
            int readmissionCandidates = Math.Max(readmissionReview, CountLedgerRowsContaining(path, "readmission_candidates", 520));
            string state = outcomes > 0 ? "OUTCOME_LEARNING_ACTIVE" : (due > 0 ? "OUTCOME_LEARNING_WAITING_HORIZON" : "OUTCOME_LEARNING_EMPTY");
            string blocker = "NONE";
            if (outcomes <= 0 && due <= 0)
                blocker = "NO_SHADOW_DUE_CREATED";
            else if (pendingDue > 0)
                blocker = "WAIT_HORIZON_DUE";
            else if (blocked > 0 && useful <= 0)
                blocker = "PRICE_SOURCE_OR_SCALE_BLOCK";
            return "state=" + SafeRuntimeToken(state)
                + "|shadow_due_created=" + due.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|due_created=" + due.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|due_now=" + pendingDue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|matured=" + outcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|outcomes_evaluated=" + outcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|useful=" + useful.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|useful_outcomes=" + useful.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|blocked_price=" + blocked.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|event_oos_samples=" + eventOosSamples.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|readmission_review=" + readmissionReview.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_fail_outcomes=" + oosFailOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_too_strict_bins=" + oosTooStrictBins.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_false_positive_bins=" + oosFalsePositiveBins.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|no_trade_regret_bins=" + noTradeRegretBins.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|oos_pass_fail_outcomes=" + oosPassFailOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|expected_move_weak_outcomes=" + expectedMoveWeakOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|cost_source_missing_outcomes=" + costSourceMissingOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|card_missing_outcomes=" + cardMissingOutcomes.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|readmission_candidates=" + readmissionCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|calibration_updates=" + calibration.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|scoreboard_rollups=" + rollups.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|proof=false"
                + "|blocker=" + SafeRuntimeToken(blocker);
        }

        private static int CountLedgerRowsByRecordType(string path, string recordType, int lookback)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || string.IsNullOrWhiteSpace(recordType))
                return 0;
            string[] lines = File.ReadAllLines(path);
            int count = 0;
            int start = Math.Max(0, lines.Length - Math.Max(1, lookback));
            string token = "\"record_type\":\"" + recordType + "\"";
            for (int i = start; i < lines.Length; i++)
            {
                if (SafeText(lines[i], string.Empty).IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    count++;
            }
            return count;
        }

        private static int CountLedgerRowsContaining(string path, string token, int lookback)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || string.IsNullOrWhiteSpace(token))
                return 0;
            string[] lines = File.ReadAllLines(path);
            int count = 0;
            int start = Math.Max(0, lines.Length - Math.Max(1, lookback));
            for (int i = start; i < lines.Length; i++)
            {
                if (SafeText(lines[i], string.Empty).IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    count++;
            }
            return count;
        }


        private static decimal ExtractGapDecimal(string gapText, string key, decimal fallback)
        {
            string safe = SafeText(gapText, string.Empty);
            if (string.IsNullOrWhiteSpace(safe) || string.IsNullOrWhiteSpace(key))
                return fallback;
            string[] parts = safe.Split(new[] { '/', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            string prefix = key + "=";
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return ParseDecimal(part.Substring(prefix.Length), fallback);
            }
            return fallback;
        }

        private static decimal GetMoneyPrinterPolicyFloor(CanonicalPaths paths)
        {
            decimal policyFloor = 0.0600m;
            try
            {
                string controlRoot = paths != null ? paths.RuntimeControlRoot : null;
                if (string.IsNullOrEmpty(controlRoot))
                {
                    string root = Environment.GetEnvironmentVariable("APEX_PRODUCT_ROOT");
                    if (string.IsNullOrEmpty(root))
                    {
                        root = @"C:\APEX";
                    }
                    controlRoot = Path.Combine(root, @"runtime\control");
                }
                string policyPath = Path.Combine(controlRoot, "runtime_policy.json");
                if (File.Exists(policyPath))
                {
                    string jsonText = File.ReadAllText(policyPath);
                    var match = System.Text.RegularExpressions.Regex.Match(jsonText, @"""MoneyPrinterPolicyFloor""\s*:\s*([0-9.]+)");
                    decimal parsed;
                    if (match.Success && decimal.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                    {
                        policyFloor = parsed;
                    }
                }
            }
            catch
            {
                // ignored
            }
            return policyFloor;
        }

        private static string BuildMoneyPrinterReadinessTruthLine(CanonicalPaths paths, ExecutionSessionState session, string ledgerPath)
        {
            int ledgerProofCount = CountCleanProofLedgerRows(ledgerPath);
            int cleanProofCount = Math.Max(session == null ? 0 : session.EvaluatedProofCount, ledgerProofCount);
            decimal policyFloor = GetMoneyPrinterPolicyFloor(paths);
            decimal cleanExpectancy = ExtractReadinessExpectancy(session, ledgerPath);
            decimal gap = Math.Max(0m, policyFloor - cleanExpectancy);
            string binanceParity = session != null && session.ExchangeOpenPositionCount == 0 && session.ExchangeOpenOrderCount == 0
                ? "BINANCE_FLAT"
                : "BINANCE_KNOWN_OWN_REQUIRED";
            string proofLifecycle = FirstNonNone(session == null ? null : session.ProofLifecycleHealth, "PROOF_LIFECYCLE_NOT_PROVEN");
            string telegramParity = "TRADE_OPEN_CLOSE_ONLY_WAITING_REAL_TRADE";
            string card = SafeText(session == null ? null : session.DecisionCardTruth, string.Empty);
            string floorGapDriver = FirstNonNone(
                ExtractDecisionTruthValue(card, "floor_gap_driver"),
                ExtractDelimitedValue(session == null ? null : session.SurvivorProductReadbackBundle, "floor_gap_driver"),
                gap > 0m ? "CLEAN_PROOF_SAMPLE_GAP" : "NONE");
            string fastestCleanProofPath = FirstNonNone(
                ExtractDecisionTruthValue(card, "fastest_clean_proof_path"),
                ExtractDelimitedValue(session == null ? null : session.SurvivorProductReadbackBundle, "fastest_clean_proof_path"),
                "RUN_HOT_OOS_PRIORITY_BATCH");
            decimal expectedFloorUplift = Math.Round(Math.Max(0m, Math.Min(gap, Math.Max(0m, ParseDecimal(FirstNonNone(ExtractDecisionTruthValue(card, "expected_net_bps"), "0"), 0m) / 10000m))), 4);
            string verdict = cleanProofCount > 0 && cleanExpectancy >= policyFloor
                && proofLifecycle.IndexOf("EVALUATED", StringComparison.OrdinalIgnoreCase) >= 0
                ? "MAINNET_EDGE_WAIT_OWNER_ARM_READY"
                : "MONEY_PRINTER_LOCKED_POLICY_FLOOR_GAP";
            return "state=" + SafeRuntimeToken(verdict)
                + "|clean_proof_count=" + cleanProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|clean_expectancy=" + FormatRuntimeDecimal(cleanExpectancy, 4)
                + "|policy_floor=" + FormatRuntimeDecimal(policyFloor, 4)
                + "|gap=" + FormatRuntimeDecimal(gap, 4)
                + "|floor_gap_driver=" + SafeRuntimeToken(floorGapDriver)
                + "|expected_floor_uplift=" + FormatRuntimeDecimal(expectedFloorUplift, 4)
                + "|fastest_clean_proof_path=" + SafeRuntimeToken(fastestCleanProofPath)
                + "|incidents=CHECK_SYSTEM_INCIDENTS"
                + "|binance_parity=" + SafeRuntimeToken(binanceParity)
                + "|telegram_parity=" + SafeRuntimeToken(telegramParity)
                + "|proof_lifecycle=" + SafeRuntimeToken(proofLifecycle)
                + "|mainnet=LOCKED_NO_PROOF";
        }

        private static int CountCleanProofLedgerRows(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return 0;
            string[] lines = File.ReadAllLines(path);
            int count = 0;
            for (int i = Math.Max(0, lines.Length - 500); i < lines.Length; i++)
            {
                string row = SafeText(lines[i], string.Empty);
                if (row.IndexOf("\"proof\":\"true\"", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (row.IndexOf("\"record_type\":\"SHADOW_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (row.IndexOf("\"record_type\":\"MAINNET_SIM\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                count++;
            }
            return count;
        }

        private static decimal ExtractReadinessExpectancy(ExecutionSessionState session, string ledgerPath)
        {
            decimal scoreboardExpectancy = ParseDecimal(FirstNonNone(
                ExtractDelimitedValue(session == null ? null : session.CleanScoreboardTruth, "fully_loaded_expectancy"),
                ExtractDelimitedValue(session == null ? null : session.CleanScoreboardByHorizon, "fully_loaded_expectancy"),
                "0"), 0m);
            if (scoreboardExpectancy > 0m)
                return scoreboardExpectancy;
            if (session != null && session.EvaluatedProofCount > 0)
                return Math.Round(session.RealizedPnlUsdt, 4);
            if (string.IsNullOrWhiteSpace(ledgerPath) || !File.Exists(ledgerPath))
                return 0m;
            string[] lines = File.ReadAllLines(ledgerPath);
            decimal total = 0m;
            int count = 0;
            for (int i = Math.Max(0, lines.Length - 500); i < lines.Length; i++)
            {
                string row = SafeText(lines[i], string.Empty);
                if (row.IndexOf("\"proof\":\"true\"", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                decimal net = ParseDecimal(FirstNonNone(
                    ExtractJsonStringValue(row, "fully_loaded_net"),
                    ExtractJsonStringValue(row, "realized_net"),
                    ExtractJsonStringValue(row, "pnl"),
                    "0"), 0m);
                total += net;
                count++;
            }
            return count <= 0 ? 0m : Math.Round(total / count, 4);
        }


        private static decimal BuildPercentile(List<decimal> values, decimal percentile)
        {
            if (values == null || values.Count <= 0)
                return 0m;
            if (values.Count == 1)
                return values[0];
            double pct = (double)percentile;
            int index = (int)Math.Floor((values.Count - 1) * pct);
            if (index < 0)
                index = 0;
            if (index >= values.Count)
                index = values.Count - 1;
            return values[index];
        }


        private sealed class ExpectationBucketStats
        {
            public string Name { get; set; }
            public int Count { get; set; }
            public int DirectionHits { get; set; }
            public int AfterCostHits { get; set; }
            public int MakerFillPossible { get; set; }
            public decimal RealizedNetSumBps { get; set; }
        }


    }
}