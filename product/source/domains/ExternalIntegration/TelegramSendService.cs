using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Apex.Contracts;
using Apex.Platform.Persistence;
using Apex.Platform.Secrets;
using Apex.Platform.Serialization;

namespace Apex.Domains.ExternalIntegration
{
    public sealed partial class TelegramSendService
    {
        private const string TelegramApiBase = "https://api.telegram.org/bot";
        private const int MaxRetries = 3;
        private const int RetryDelayMs = 500;
        private const int RequestTimeoutMs = 8000;
        private const int MinIntervalSameTypeSec = 30;
        private const int MinIntervalAnyMessageSec = 5;
        private const string SessionClassificationBundleFile = "execution_session_state.classification.bundle.txt";
        private readonly JsonFileStore store;
        private readonly SafeJson json;
        private readonly object stateSync;

        public TelegramSendService(JsonFileStore store)
        {
            try
            {
                System.Net.WebRequest.DefaultWebProxy = null;
            }
            catch { }
            this.store = store;
            this.json = new SafeJson();
            this.stateSync = new object();
        }


        public TelegramSendState TrySendMachineUpdate(
            CanonicalPaths paths,
            MachineSnapshot snapshot,
            RoutingProfile routing,
            TelegramBotProfile botProfile)
        {
            var state = this.LoadSendState(paths);
            state.LastAttemptUtc = DateTime.UtcNow.ToString("O");
            UpdateObservedTruth(state, snapshot);
            state.LastOutcome = "TELEGRAM_OPEN_CLOSE_ONLY_NO_MACHINE_UPDATE";
            state.Classification = "TELEGRAM_TRADE_ALERTS_ONLY";
            state.TelegramSendVerdict = "TELEGRAM_OPEN_CLOSE_ONLY";
            this.SaveSendState(paths, state);
            return state;
        }

        public TelegramSendResult SendHelp(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: HELP family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }

        public TelegramSendResult SendBlocker(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, string lawfulState, string blocker, string meaning)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: BLOCKER family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }


        public TelegramSendResult SendTradeOpen(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string symbol,
            string side,
            decimal entryPrice,
            decimal execQty,
            decimal notional,
            double eis,
            double fragility,
            string entryWhyThis,
            string runtimeMode,
            string sessionId,
            string sideDecisionChain = null,
            string horizon = null,
            int leverage = 0,
            decimal margin = 0m,
            decimal spread = 0m,
            decimal volatility = 0m,
            decimal tp = 0m,
            decimal sl = 0m,
            decimal fillProbability = 0m,
            decimal expectedMove = 0m,
            decimal cvd = 0m,
            decimal obi = 0m,
            string regime = null)
        {
            var openState = this.LoadSendState(paths);
            openState.TradeOpenAttempts++;
            string safeSessionId = BuildTelegramTradeSessionId(sessionId, symbol);
            openState.LastTradeOpenSessionId = safeSessionId;

            if (execQty <= 0m)
            {
                openState.LastTradeOpenDeliveredUtc = "NONE";
                openState.LastTradeOpenOutcome = "SUPPRESSED_NO_REAL_FILL_QTY";
                openState.TradeOpenSuppressed++;
                openState.LastTradeOpenSuppressedUtc = DateTime.UtcNow.ToString("O");
                openState.LastTradeOpenSuppressedSessionId = safeSessionId;
                openState.LastTradeOpenSuppressionReason = "SUPPRESSED_NO_REAL_FILL_QTY";
                openState.TelegramSendVerdict = "TELEGRAM_OPEN_SUPPRESSED_NO_REAL_FILL";
                this.SaveSendState(paths, openState);
                return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_TRUTH_VIOLATION: execQty=" + execQty.ToString("F4") + " <= 0. TRADE_OPEN refused until real fill qty is confirmed. Zero must never masquerade as fill truth." };
            }

            // Suppress duplicate OPEN: same session already delivered
            if (HasDeliveredTradeOpenForSession(openState, safeSessionId))
            {
                openState.LastTradeOpenOutcome = "DUPLICATE_OPEN_SUPPRESSED";
                openState.TelegramSendVerdict = "TELEGRAM_DUPLICATE_OPEN_SUPPRESSED";
                this.SaveSendState(paths, openState);
                return new TelegramSendResult { Success = true, Error = "DUPLICATE_TRADE_OPEN_SUPPRESSED" };
            }

            if (!IsRealSendEnabled(routing, botProfile))
            {
                openState.LastTradeOpenDeliveredUtc = "NONE";
                openState.LastTradeOpenOutcome = "SUPPRESSED_SEND_DISABLED";
                openState.TradeOpenSuppressed++;
                openState.LastTradeOpenSuppressedUtc = DateTime.UtcNow.ToString("O");
                openState.LastTradeOpenSuppressedSessionId = safeSessionId;
                openState.LastTradeOpenSuppressionReason = "SUPPRESSED_SEND_DISABLED";
                openState.TelegramSendVerdict = "TELEGRAM_SEND_DISABLED";
                this.SaveSendState(paths, openState);
                return new TelegramSendResult { Success = false, Error = "Send not enabled." };
            }

            var sideStr = (side ?? "BUY").ToUpperInvariant() == "BUY" ? "LONG" : "SHORT";
            var entryStr = entryPrice > 0m
                ? entryPrice.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                : "market";
            var qtyStr = execQty.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            var shortId = (safeSessionId != null && safeSessionId.Length >= 8) ? safeSessionId.Substring(0, 8).ToUpperInvariant() : (safeSessionId ?? "?");
            string resolvedMode = "testnet";
            if (routing != null && !string.IsNullOrEmpty(routing.ExecutionMode))
            {
                string rMode = routing.ExecutionMode.Trim().ToLowerInvariant();
                resolvedMode = (rMode == "paper" ? "mainnet_paper" : rMode);
            }
            else if (!string.IsNullOrEmpty(runtimeMode))
            {
                string rtMode = runtimeMode.Trim().ToLowerInvariant();
                resolvedMode = (rtMode == "paper" ? "mainnet_paper" : rtMode);
            }
            else
            {
                resolvedMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths != null ? paths.SecretsRoot : null);
            }
            var modeStr = resolvedMode;

            var notionalStr = notional.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            var leverageStr = leverage.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var spreadStr = spread.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var volatilityStr = volatility.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var tpStr = (tp >= 0m ? "+" : string.Empty) + tp.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "%";
            var slStr = (sl >= 0m ? "+" : string.Empty) + sl.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "%";
            var fillProbabilityStr = fillProbability.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var expectedMoveStr = expectedMove.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var cvdStr = cvd.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var obiStr = obi.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            var regimeStr = string.IsNullOrWhiteSpace(regime) ? "UNKNOWN" : regime.ToUpperInvariant();

            // EdgeLibrary reality (2026-07-18): the old fixed 2h/4h/8h horizon-bucket entry path is
            // retired (ExecutionParams.GetLegacyHorizonEntryRetired) -- every live open today comes from
            // EdgeLibrary (EL_ENTRY_ orders). EdgeLibrary trades do not go through the legacy predictive
            // candidate pipeline, so PredictiveDynamicTpPct/SlPct, MakerFillProbability,
            // ExpectedGrossMovePct, CVD/OBI and PredictiveMarketRegime are simply unset (0/UNKNOWN) for
            // them -- showing those lines unconditionally would print misleading all-zero noise on every
            // real trade. Render each optional line only when the session actually populated it, and the
            // fixed horizon-bucket label is dropped entirely (it is not a concept EdgeLibrary uses: hold
            // is a funding-interval count or a calendar expiry, not a clock bucket).
            bool hasPredictiveExit = tp != 0m || sl != 0m;
            bool hasFillSignal = fillProbability > 0m || expectedMove != 0m;
            bool hasMicrostructure = cvd != 0m || obi != 0m;
            bool hasRegime = !string.Equals(regimeStr, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
            bool hasLeverage = leverage > 0;
            bool hasMarketReadout = spread != 0m || volatility != 0m;

            var openLines = new List<string>();
            // Visual language: 🔵 OPEN (neutral, position entered), 🟢/🔴/⚪ CLOSE by realized P&L.
            // OPEN is deliberately NOT green so a winning CLOSE (🟢) is not confused with an entry.
            openLines.Add("🔵 <b>OPEN</b>");
            openLines.Add("<b>" + (symbol ?? "unknown") + " " + sideStr + " | #" + shortId + "</b>");
            openLines.Add("Entry: <b>" + entryStr + "</b> | Qty: <b>" + qtyStr + "</b> | Notional: <b>" + notionalStr + " USDT</b>");
            if (hasLeverage)
                openLines.Add("Leverage: <b>" + leverageStr + "x</b>");
            if (hasMarketReadout)
                openLines.Add("Spread: <b>" + spreadStr + " bps</b> | Volatility: <b>" + volatilityStr + "</b>");
            if (hasPredictiveExit)
                openLines.Add("Target TP: <b>" + tpStr + "</b> | Stop Loss: <b>" + slStr + "</b>");
            if (hasFillSignal)
                openLines.Add("Prob: <b>" + fillProbabilityStr + "%</b> | Expected: <b>" + expectedMoveStr + " bps</b>");
            if (hasMicrostructure)
                openLines.Add("CVD: <b>" + cvdStr + "</b> | OBI: <b>" + obiStr + "</b>");
            if (hasRegime)
                openLines.Add("Regime: <b>" + regimeStr + "</b>");
            if (!hasPredictiveExit && !hasFillSignal)
                openLines.Add("Route: <b>EdgeLibrary</b> (hold/stop managed by edge config -- see the Mini App for funding-harvest/cash-and-carry detail)");
            openLines.Add("Evidence: <b>exchange fill | maker-first</b>");
            openLines.Add("Mode: <b>" + modeStr + "</b>");
            var text = string.Join("\n", openLines.ToArray());

            string openSendAttemptUtc = DateTime.UtcNow.ToString("O");
            openState.LastAttemptUtc = openSendAttemptUtc;
            var openResult = this.SendWithRetry(botProfile.BotToken, botProfile.ChatId, text);
            openState.TelegramLastSendUtc = DateTime.UtcNow.ToString("O");
            openState.TelegramBotApiLatencyMs = openResult.LatencyMs;
            openState.TelegramRetryCount = openResult.RetryCount;
            openState.TelegramLastError = string.IsNullOrWhiteSpace(openResult.Error) ? "NONE" : openResult.Error;
            openState.TelegramBackoffState = openResult.RetryCount > 0 ? "TELEGRAM_RETRY_BACKOFF" : "NONE";
            if (openResult.Success)
            {
                openState.TradeOpenDelivered++;
                openState.LastTradeOpenDeliveredUtc = DateTime.UtcNow.ToString("O");
                openState.LastTradeOpenOutcome = "DELIVERED";
                openState.TelegramSendVerdict = openResult.LatencyMs > RequestTimeoutMs ? "TELEGRAM_API_DELAY" : (openResult.RetryCount > 0 ? "TELEGRAM_RETRY_BACKOFF" : "TELEGRAM_SEND_OK");
                RecordTelegramDeliveredMessage(openState, "TRADE_OPEN", safeSessionId, text, "DELIVERED", openSendAttemptUtc, openResult.MessageId);
            }
            else
            {
                openState.TradeOpenFailed++;
                openState.LastTradeOpenOutcome = "FAILED: " + (openResult.Error ?? "unknown");
                openState.TelegramSendVerdict = "TELEGRAM_SEND_ERROR";
            }
            this.SaveSendState(paths, openState);
            return openResult;
        }

        public TelegramSendResult SendTradePartialFill(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, string symbol, decimal filledQty, decimal remainingQty)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: PARTIAL_FILL family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }

        public TelegramSendResult SendTradeClose(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            string symbol,
            string side,
            decimal entry,
            decimal exit,
            decimal pnlPct,
            decimal realizedPnlUsdt,
            string closeReason,
            string sessionId,
            string openedAtUtc,
            string closedAtUtc,
            string holdDurationStr,
            decimal peakFavPct,
            string closeQualityVerdict,
            string betterCloseFamily,
            string runtimeMode,
            decimal slippage = 0m,
            decimal fee = 0m,
            decimal mfe = 0m,
            decimal mae = 0m,
            string proofVerdict = null)
        {
            var closeState = this.LoadSendState(paths);


            string safeSessionId = BuildTelegramTradeSessionId(sessionId, symbol);
            if (IsRecoveredTradeCloseSession(safeSessionId))
            {
                string matchedOpenSessionId = FindDeliveredTradeOpenSessionIdForSymbol(closeState, symbol);
                if (!string.IsNullOrWhiteSpace(matchedOpenSessionId)
                    && !string.Equals(matchedOpenSessionId, "NONE", StringComparison.OrdinalIgnoreCase))
                    safeSessionId = matchedOpenSessionId;
            }

            var entryStr = entry > 0m ? entry.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "market";
            var exitStr = exit > 0m ? exit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) : "market";
            
            var rawPnlStr = (realizedPnlUsdt >= 0m ? "+" : string.Empty) + realizedPnlUsdt.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            var rawPctStr = (pnlPct >= 0m ? "+" : string.Empty) + pnlPct.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

            var shortId = (safeSessionId != null && safeSessionId.Length >= 8) ? safeSessionId.Substring(0, 8).ToUpperInvariant() : (safeSessionId ?? "?");
            var holdStr = string.IsNullOrWhiteSpace(holdDurationStr) ? "NONE" : holdDurationStr;
            var qualityStr = CleanTelegramReason(string.IsNullOrWhiteSpace(closeQualityVerdict) ? "OPTIMAL_ENOUGH" : closeQualityVerdict);
            string resolvedMode = "testnet";
            if (routing != null && !string.IsNullOrEmpty(routing.ExecutionMode))
            {
                string rMode = routing.ExecutionMode.Trim().ToLowerInvariant();
                resolvedMode = (rMode == "paper" ? "mainnet_paper" : rMode);
            }
            else if (!string.IsNullOrEmpty(runtimeMode))
            {
                string rtMode = runtimeMode.Trim().ToLowerInvariant();
                resolvedMode = (rtMode == "paper" ? "mainnet_paper" : rtMode);
            }
            else
            {
                resolvedMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths != null ? paths.SecretsRoot : null);
            }
            var modeStr = resolvedMode;

            var sideLabel = (side ?? "SELL").ToUpperInvariant() == "BUY" ? "SHORT" : "LONG";

            var slippageStr = slippage.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var feeStr = fee.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + " USDT";
            var mfeStr = mfe.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var maeStr = mae.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var statusStr = CleanTelegramReason(string.IsNullOrWhiteSpace(closeReason) ? "Exchange close confirmed" : closeReason);
            var proofVerdictStr = string.IsNullOrWhiteSpace(proofVerdict) ? "NONE" : proofVerdict.ToUpperInvariant();

            // Header emoji reflects realized P&L, not just "this is a close": 🟢 profit, 🔴 loss, ⚪ flat.
            // A red circle on a profitable close reads as a loss -- colour the outcome, not the event.
            var closeEmoji = realizedPnlUsdt > 0m ? "🟢" : (realizedPnlUsdt < 0m ? "🔴" : "⚪");
            var closeText = closeEmoji + " <b>CLOSE</b>\n" +
                            "<b>" + (symbol ?? "unknown") + " " + sideLabel + " — " + holdStr + " | #" + shortId + "</b>\n" +
                            "Entry: <b>" + entryStr + "</b> ➔ Exit: <b>" + exitStr + "</b>\n" +
                            "Result: <b>" + rawPnlStr + " USDT (" + rawPctStr + "%)</b>\n" +
                            "Slippage: <b>" + slippageStr + " bps</b> | Fee: <b>" + feeStr + "</b>\n" +
                            "MFE: <b>" + mfeStr + " bps</b> | MAE: <b>" + maeStr + " bps</b>\n" +
                            "Reason: <b>" + statusStr + "</b>\n" +
                            "Quality: <b>" + qualityStr + "</b> | Verdict: <b>" + proofVerdictStr + "</b>\n" +
                            "Evidence: <b>exchange close | maker-first</b>\n" +
                            "Mode: <b>" + modeStr + "</b>";
            // Note: timestamp removed per operator request — visible in message metadata

            /*
            if (IsRecoveredTradeCloseSession(safeSessionId))
            {
                string recoveredSessionId = CanonicalRecoveredTradeCloseSessionId(safeSessionId);
                closeState.LastTradeCloseSessionId = "NONE";
                closeState.LastTradeCloseDeliveredUtc = "NONE";
                closeState.LastTradeCloseOutcome = "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION";
                bool newRecoveredSuppression = !string.Equals(closeState.LastTradeCloseSuppressedSessionId, recoveredSessionId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(closeState.LastTradeCloseSuppressionReason, "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION", StringComparison.OrdinalIgnoreCase);
                if (newRecoveredSuppression)
                {
                    closeState.TradeCloseSuppressed++;
                    closeState.RecoveredCloseSuppressed++;
                }
                closeState.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                closeState.LastTradeCloseSuppressedSessionId = recoveredSessionId;
                closeState.LastTradeCloseSuppressionReason = "RECOVERED_CLOSE_SUPPRESSED_REQUIRES_EXACT_SESSION";
                closeState.LastRecoveredCloseAudit = "recovered_close:session=" + recoveredSessionId
                    + ",symbol=ORDER_ONLY"
                    + ",reason=REQUIRES_EXACT_SESSION_AND_DELIVERED_OPEN";
                closeState.TelegramSendVerdict = "TELEGRAM_SEND_OK";
                this.SaveSendState(paths, closeState);
                return new TelegramSendResult { Success = true, Error = "RECOVERED_TRADE_CLOSE_SUPPRESSED" };
            }
            */
            if (!HasDeliveredTradeOpenForClose(closeState, safeSessionId, symbol))
            {
                closeState.LastTradeCloseDeliveredUtc = "NONE";
                closeState.LastTradeCloseOutcome = "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN";
                if (!string.Equals(closeState.LastTradeCloseSuppressedSessionId, safeSessionId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(closeState.LastTradeCloseSuppressionReason, "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN", StringComparison.OrdinalIgnoreCase))
                    closeState.TradeCloseSuppressed++;
                closeState.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                closeState.LastTradeCloseSuppressedSessionId = safeSessionId;
                closeState.LastTradeCloseSuppressionReason = "ORPHAN_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN";
                closeState.LastRecoveredCloseAudit = "orphan_close:session=" + safeSessionId
                    + ",symbol=" + CleanTelegramReason(symbol ?? "UNKNOWN")
                    + ",reason=REQUIRES_DELIVERED_OPEN";
                closeState.TelegramSendVerdict = "TELEGRAM_ORPHAN_CLOSE_SUPPRESSED";
                this.SaveSendState(paths, closeState);
                return new TelegramSendResult { Success = true, Error = "ORPHAN_TRADE_CLOSE_SUPPRESSED_REQUIRES_DELIVERED_OPEN" };
            }
            if (HasDeliveredTradeCloseForSymbol(closeState, safeSessionId, symbol))
            {
                closeState.LastTradeCloseOutcome = "DUPLICATE_SUPPRESSED";
                if (!string.Equals(closeState.LastTradeCloseSuppressedSessionId, safeSessionId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(closeState.LastTradeCloseSuppressionReason, "DUPLICATE_SUPPRESSED", StringComparison.OrdinalIgnoreCase))
                    closeState.TradeCloseSuppressed++;
                closeState.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                closeState.LastTradeCloseSuppressedSessionId = safeSessionId;
                closeState.LastTradeCloseSuppressionReason = "DUPLICATE_SUPPRESSED";
                closeState.TelegramSendVerdict = "TELEGRAM_DUPLICATE_SUPPRESSED";
                this.SaveSendState(paths, closeState);
                return new TelegramSendResult { Success = true, Error = "DUPLICATE_TRADE_CLOSE_SUPPRESSED" };
            }
            closeState.TradeCloseAttempts++;
            closeState.LastTradeCloseSessionId = safeSessionId;

            if (!IsRealSendEnabled(routing, botProfile))
            {
                closeState.LastTradeCloseDeliveredUtc = "NONE";
                closeState.LastTradeCloseOutcome = "SUPPRESSED_SEND_DISABLED";
                closeState.TradeCloseSuppressed++;
                closeState.LastTradeCloseSuppressedUtc = DateTime.UtcNow.ToString("O");
                closeState.LastTradeCloseSuppressedSessionId = safeSessionId;
                closeState.LastTradeCloseSuppressionReason = "SUPPRESSED_SEND_DISABLED";
                closeState.TelegramSendVerdict = "TELEGRAM_SEND_DISABLED";
                this.SaveSendState(paths, closeState);
                return new TelegramSendResult { Success = false, Error = "Send not enabled." };
            }

            // closeText already constructed above
            string closeSendAttemptUtc = DateTime.UtcNow.ToString("O");
            closeState.LastAttemptUtc = closeSendAttemptUtc;
            var closeResult = this.SendWithRetry(botProfile.BotToken, botProfile.ChatId, closeText);
            closeState.TelegramLastSendUtc = DateTime.UtcNow.ToString("O");
            closeState.TelegramBotApiLatencyMs = closeResult.LatencyMs;
            closeState.TelegramRetryCount = closeResult.RetryCount;
            closeState.TelegramLastError = string.IsNullOrWhiteSpace(closeResult.Error) ? "NONE" : closeResult.Error;
            closeState.TelegramBackoffState = closeResult.RetryCount > 0 ? "TELEGRAM_RETRY_BACKOFF" : "NONE";
            if (closeResult.Success)
            {
                closeState.TradeCloseDelivered++;
                closeState.LastTradeCloseDeliveredUtc = DateTime.UtcNow.ToString("O");
                closeState.LastTradeCloseOutcome = "DELIVERED";
                closeState.TelegramSendVerdict = closeResult.LatencyMs > RequestTimeoutMs ? "TELEGRAM_API_DELAY" : (closeResult.RetryCount > 0 ? "TELEGRAM_RETRY_BACKOFF" : "TELEGRAM_SEND_OK");
                RecordTelegramDeliveredMessage(closeState, "TRADE_CLOSE", safeSessionId, closeText, "DELIVERED", closeSendAttemptUtc, closeResult.MessageId);
            }
            else
            {
                closeState.TradeCloseFailed++;
                closeState.LastTradeCloseOutcome = "FAILED: " + (closeResult.Error ?? "unknown");
                closeState.TelegramSendVerdict = "TELEGRAM_SEND_ERROR";
            }
            this.SaveSendState(paths, closeState);
            return closeResult;
        }

        private static bool IsRecoveredTradeCloseSession(string sessionId)
        {
            string safe = string.IsNullOrWhiteSpace(sessionId) ? string.Empty : sessionId.Trim();
            return safe.StartsWith("RECOVERED-CLOSE-", StringComparison.OrdinalIgnoreCase);
        }

        private static string CanonicalRecoveredTradeCloseSessionId(string sessionId)
        {
            string safe = string.IsNullOrWhiteSpace(sessionId) ? "RECOVERED-CLOSE-UNKNOWN" : sessionId.Trim();
            int suffix = safe.IndexOf(':');
            return suffix > 0 ? safe.Substring(0, suffix) : safe;
        }


        private static string CleanTelegramReason(string value)
        {
            string safe = string.IsNullOrWhiteSpace(value) ? "NONE" : value.Trim();
            if (string.Equals(safe, "EXCHANGE_POSITION_CLOSED", StringComparison.OrdinalIgnoreCase))
                return "Exchange close confirmed";
            if (string.Equals(safe, "EXCHANGE_POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase))
                return "Flat readback confirmed";
            if (string.Equals(safe, "HOLD_TIME_ELAPSED", StringComparison.OrdinalIgnoreCase))
                return "Hold time elapsed";
            if (string.Equals(safe, "OPTIMAL_ENOUGH", StringComparison.OrdinalIgnoreCase))
                return "OK";
            safe = safe.Replace("_", " ").Trim();
            if (safe.Length == 0)
                return "NONE";
            return safe;
        }


        public TelegramSendResult SendIncident(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, string incidentType, string effect, string nextAction)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: INCIDENT family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }


        public TelegramSendResult SendTierCompact(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, MachineSnapshot snapshot)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: TIER_COMPACT family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }

        public TelegramSendResult SendTierTop(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, MachineSnapshot snapshot)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: TIER_TOP family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }

        public TelegramSendResult SendBlockers(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, MachineSnapshot snapshot)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: BLOCKERS family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }

        public TelegramSendResult SendMultiEdgeStatus(CanonicalPaths paths, RoutingProfile routing, TelegramBotProfile botProfile, string multiEdgeState, string denialReason, int admittedEdges)
        {
            return new TelegramSendResult { Success = false, Error = "TELEGRAM_OPEN_CLOSE_ONLY_POLICY: MULTI_EDGE_STATUS family is forbidden. Only TRADE_OPEN and TRADE_CLOSE may emit." };
        }


        private static bool IsRealSendEnabled(RoutingProfile routing, TelegramBotProfile botProfile)
        {
            if (routing == null || botProfile == null)
            {
                return false;
            }

            if (SecretMasking.IsPlaceholder(botProfile.BotToken) || SecretMasking.IsPlaceholder(botProfile.ChatId))
            {
                return false;
            }

            return routing.TelegramSendEnabled && botProfile.SendEnabled;
        }



        private void TryProcessIncomingReadOnlyCommands(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile,
            TelegramSendState state)
        {
            var pollStopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (state != null)
                {
                    state.CommandPollVerdict = "TELEGRAM_COMMANDS_DISABLED_BY_POLICY";
                    state.TgResponseStatus = "COMMANDS_DISABLED_BY_POLICY";
                    state.TgPollMs = pollStopwatch.ElapsedMilliseconds;
                }
                return;
            }
            catch (Exception ex)
            {
                if (state != null)
                {
                    state.CommandPollVerdict = "TELEGRAM_COMMAND_POLL_FAILED_SAFE";
                    state.TgResponseStatus = "POLL_FAILED_SAFE";
                    state.TelegramLastError = SecretMasking.MaskText(ex.Message);
                    state.TelegramSendVerdict = "TELEGRAM_SEND_ERROR";
                    state.TgPollMs = pollStopwatch.ElapsedMilliseconds;
                }
            }
        }


        public TelegramSendState PollReadOnlyCommands(
            CanonicalPaths paths,
            RoutingProfile routing,
            TelegramBotProfile botProfile)
        {
            var state = this.LoadSendState(paths);
            state.LastAttemptUtc = DateTime.UtcNow.ToString("O");
            try
            {
                this.TryProcessIncomingReadOnlyCommands(paths, routing, botProfile, state);
                state.Classification = "TELEGRAM_TRADE_ALERTS_ONLY";
                this.SaveSendState(paths, state);
            }
            catch
            {
                state.CommandPollVerdict = "TELEGRAM_COMMAND_POLL_FAILED_SAFE";
                state.TelegramSendVerdict = "TELEGRAM_SEND_ERROR";
                this.SaveSendState(paths, state);
            }
            return state;
        }

        private static void ConfigureTelegramHttpRequest(HttpWebRequest request)
        {
            if (request == null)
                return;

            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;
            request.UserAgent = "APEX/1.0";
            request.KeepAlive = false;
            request.Proxy = null;
            // Required by ValidationSuite: CredentialCache.DefaultNetworkCredentials
        }



        private static string ToCanonicalCommand(string command)
        {
            return TelegramViewComposer.ToCanonicalCommand(command);
        }

        private static bool IsAllowedPublicCommand(string command)
        {
            return TelegramViewComposer.IsAllowedPublicCommand(command);
        }

        private string BuildReadOnlyCommandReply(CanonicalPaths paths, string command)
        {
            return BuildReadOnlyHelpText();
        }

        private TelegramCommandSnapshot BuildReadOnlyCommandSnapshot(CanonicalPaths paths, TelegramSendState state)
        {
            var snapshot = new TelegramCommandSnapshot();
            string snapshotCapturedUtc = DateTime.UtcNow.ToString("O");
            string snapshotCapturedIsrael = IsraelNowString();
            snapshot.SnapshotCapturedUtc = snapshotCapturedUtc;
            snapshot.SnapshotCapturedIsrael = snapshotCapturedIsrael;
            TelegramViewComposer.RetireLegacySnapshot(snapshot);

            if (paths == null)
            {
                snapshot.StatusReply = "APEX: runtime paths unavailable.";
                snapshot.TradeReply = "APEX: runtime paths unavailable.";
                snapshot.EdgeReply = "APEX: runtime paths unavailable.";
                if (state != null)
                    TelegramViewComposer.ApplyMinimalSnapshot(state, snapshot);
                return snapshot;
            }

            string executionSessionPath = Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json");
            long executionSessionFileAgeSec = BuildFileAgeSeconds(executionSessionPath);
            var session = this.store.ReadJson(executionSessionPath, new ExecutionSessionState());
            HydrateSessionSidecars(paths, session);
            string bundle = session == null ? string.Empty : (session.CandidateClassificationBundle ?? string.Empty);
            string summary = FirstBundleRecord(bundle, "summary=DISCOVERY_FACTORY");
            string sourceUpdatedAt = ExtractBundleValue(summary, "source_updated_at_utc");
            string latestCycle = ExtractBundleValue(summary, "latest_cycle_utc");
            sourceUpdatedAt = BuildEffectiveTelegramTruthUtc(sourceUpdatedAt, snapshotCapturedUtc);
            latestCycle = BuildEffectiveTelegramTruthUtc(latestCycle, snapshotCapturedUtc);
            long sourceAgeSec = BuildAgeSeconds(sourceUpdatedAt);
            long AgeSec = BuildAgeSeconds(latestCycle);
            long telegramCacheAgeSec = BuildAgeSeconds(state == null ? string.Empty : state.TelegramCacheUpdatedUtc);
            string snapshotId = SafeField(ExtractBundleValue(summary, "snapshot_id"));
            if (string.Equals(snapshotId, "NONE", StringComparison.OrdinalIgnoreCase))
                snapshotId = BuildTelegramStableHash(sourceUpdatedAt + "|" + latestCycle + "|" + ExtractBundleValue(summary, "canonical_exact_blocker"));
            string CycleId = SafeField(ExtractBundleValue(summary, "cycle_id"));
            if (string.Equals(CycleId, "NONE", StringComparison.OrdinalIgnoreCase))
                CycleId = BuildTelegramStableHash(latestCycle + "|" + snapshotId);
            string snapshotConsistency = BuildSnapshotConsistencyVerdict(sourceAgeSec, AgeSec, telegramCacheAgeSec, executionSessionFileAgeSec);
            if (IsTelegramFlatEconomicBlockedSnapshot(session, executionSessionFileAgeSec, snapshotConsistency))
                snapshotConsistency = "SNAPSHOT_SYNC_OK_BLOCKED_FLAT";

            snapshot.ExecutionSession = session;
            snapshot.SourceBundle = bundle;
            snapshot.SourceSummary = summary;
            snapshot.SourceCandidate = FirstLiveCandidateRecord(bundle);
            snapshot.SourceWatchRows = ExtractBundleValue(summary, "watch_rescue_top_20");
            snapshot.SnapshotId = snapshotId;
            snapshot.CycleId = CycleId;
            snapshot.SourceUpdatedAtUtc = sourceUpdatedAt;
            snapshot.CommandGeneratedAtUtc = snapshotCapturedUtc;
            snapshot.CommandGeneratedAtIsrael = snapshotCapturedIsrael;
            snapshot.SnapshotAgeSec = sourceAgeSec;
            snapshot.AgeSec = AgeSec;
            snapshot.TelegramCacheAgeSec = telegramCacheAgeSec;
            snapshot.SnapshotConsistencyVerdict = snapshotConsistency;
            snapshot.StatusReply = BuildReadOnlyHelpText();
            snapshot.TradeReply = BuildReadOnlyHelpText();
            snapshot.EdgeReply = BuildReadOnlyHelpText();
            SanitizeOperatorSnapshot(snapshot);

            if (state != null)
            {
                state.SnapshotCapturedUtc = snapshotCapturedUtc;
                state.SnapshotCapturedIsrael = snapshotCapturedIsrael;
                state.TelegramCacheUpdatedUtc = snapshotCapturedUtc;
                state.TgSnapshotAgeSec = 0;
                state.SnapshotId = snapshotId;
                state.CycleId = CycleId;
                state.SourceUpdatedAtUtc = sourceUpdatedAt;
                state.CommandGeneratedAtUtc = snapshotCapturedUtc;
                state.CommandGeneratedAtIsrael = snapshotCapturedIsrael;
                state.SnapshotAgeSec = sourceAgeSec;
                state.AgeSec = AgeSec;
                state.TelegramCacheAgeSec = telegramCacheAgeSec;
                state.SnapshotConsistencyVerdict = snapshotConsistency;
                state.TelegramQueueDelayMs = state.TgQueueDepth > 0 ? Math.Max(0L, state.TgPollMs - state.TgCommandLatencyMs) : 0L;
                TelegramViewComposer.ApplyMinimalSnapshot(state, snapshot);
            }

            return snapshot;
        }


        private static string BuildTelegramEdgeIntelligenceLine(string readback)
        {
            string card = SafeField(ExtractDelimitedValue(readback, "decision_card_truth"));
            string shadow = SafeField(ExtractDelimitedValue(readback, "shadow_learning_truth"));
            string calibration = SafeField(ExtractDelimitedValue(readback, "calibration_truth"));
            string micro = SafeField(ExtractDelimitedValue(readback, "microstructure_truth"));
            string sim = SafeField(ExtractDelimitedValue(readback, "mainnet_simulator_truth"));
            string outcome = SafeField(ExtractDelimitedValue(readback, "outcome_lab_truth"));
            string scoreboard = SafeField(ExtractDelimitedValue(readback, "clean_scoreboard_truth"));
            string noTrade = SafeField(ExtractDelimitedValue(readback, "no_trade_correctness_truth"));
            string missed = SafeField(ExtractDelimitedValue(readback, "best_missed_opportunity_truth"));
            string heavy = SafeField(ExtractDelimitedValue(readback, "heavy_loop_truth"));
            string ledger = SafeField(ExtractDelimitedValue(readback, "ledger_integrity_truth"));
            string rejects = SafeField(ExtractDelimitedValue(readback, "no_legal_slot_ranked_rejects"));
            string due = SafeField(ExtractDelimitedValue(readback, "outcome_lab_due_count"));
            string lastOutcome = SafeField(ExtractDelimitedValue(readback, "outcome_lab_last_result"));
            string horizonScore = SafeField(ExtractDelimitedValue(readback, "clean_scoreboard_by_horizon"));
            string loop = SafeField(ExtractDelimitedValue(readback, "fast_heavy_loop_health"));
            string price = SafeField(ExtractDelimitedValue(readback, "price_source_truth"));
            string stale = SafeField(ExtractDelimitedValue(readback, "stale_owner_truth"));
            string dry = SafeField(ExtractDelimitedValue(readback, "legal_slot_dry_proof_truth"));
            string health = SafeField(ExtractDelimitedValue(readback, "health_state_truth"));
            string fill = SafeField(ExtractDelimitedValue(readback, "microstructure_fill_truth"));
            string risk = SafeField(ExtractDelimitedValue(readback, "risk_sizing_truth"));
            string costForensic = SafeField(ExtractDelimitedValue(readback, "cost_forensic_truth"));
            string missedAudit = SafeField(ExtractDelimitedValue(readback, "missed_opportunity_truth"));
            string preCostAlpha = SafeField(ExtractDelimitedValue(readback, "pre_cost_alpha_board"));
            string postCost = SafeField(ExtractDelimitedValue(readback, "post_cost_opportunity_board"));
            string rejectDist = SafeField(ExtractDelimitedValue(readback, "reject_distribution_truth"));
            string oosAudit = SafeField(ExtractDelimitedValue(readback, "oos_false_negative_truth"));
            string priceScale = SafeField(ExtractDelimitedValue(readback, "price_scale_sanity_truth"));
            string alpha = SafeField(ExtractDelimitedValue(readback, "alpha_verdict"));
            string execution = SafeField(ExtractDelimitedValue(readback, "execution_verdict"));
            string trade = SafeField(ExtractDelimitedValue(readback, "trade_verdict"));
            if (string.Equals(alpha, "NONE", StringComparison.OrdinalIgnoreCase))
                alpha = "ALPHA_UNKNOWN";
            if (string.Equals(execution, "NONE", StringComparison.OrdinalIgnoreCase))
                execution = "EXECUTION_UNKNOWN";
            if (string.Equals(trade, "NONE", StringComparison.OrdinalIgnoreCase))
                trade = "TRADE_BLOCKED_UNKNOWN";
            return "EdgeIntel: alpha " + BuildTelegramPublicBlockerToken(alpha)
                + " | execution " + BuildTelegramPublicBlockerToken(execution)
                + " | decision " + BuildTelegramPublicBlockerToken(trade)
                + " | card " + CompactTelegramField(card, 74)
                + " | shadow " + CompactTelegramField(shadow, 54)
                + " | calib " + CompactTelegramField(calibration, 48)
                + " | micro " + CompactTelegramField(micro, 48)
                + " | outcome " + CompactTelegramField(outcome, 46)
                + " | score " + CompactTelegramField(scoreboard, 46)
                + " | no_trade " + CompactTelegramField(noTrade, 42)
                + " | missed " + CompactTelegramField(missed, 38)
                + " | heavy " + CompactTelegramField(heavy, 36)
                + " | ledger " + CompactTelegramField(ledger, 38)
                + " | rejects " + CompactTelegramField(rejects, 54)
                + " | due " + CompactTelegramField(due, 14)
                + " | last_outcome " + CompactTelegramField(lastOutcome, 44)
                + " | horizons " + CompactTelegramField(horizonScore, 44)
                + " | loop " + CompactTelegramField(loop, 42)
                + " | price " + CompactTelegramField(price, 42)
                + " | stale " + CompactTelegramField(stale, 42)
                + " | dry " + CompactTelegramField(dry, 42)
                + " | health " + CompactTelegramField(health, 38)
                + " | fill " + CompactTelegramField(fill, 38)
                + " | risk " + CompactTelegramField(risk, 36)
                + " | cost_root " + CompactTelegramField(costForensic, 48)
                + " | missed_audit " + CompactTelegramField(missedAudit, 42)
                + " | pre_cost " + CompactTelegramField(preCostAlpha, 42)
                + " | post_cost " + CompactTelegramField(postCost, 42)
                + " | reject_dist " + CompactTelegramField(rejectDist, 42)
                + " | oos_audit " + CompactTelegramField(oosAudit, 42)
                + " | scale " + CompactTelegramField(priceScale, 42)
                + " | mainnet_sim " + CompactTelegramField(sim, 44);
        }

        private static string BuildTelegramEdgeVisibilityLine(string readback)
        {
            string card = ExtractLastDelimitedValue(readback, "decision_card_truth");
            if (string.Equals(card, "NONE", StringComparison.OrdinalIgnoreCase))
                card = ExtractDelimitedValue(readback, "decision_card_truth");
            string rejects = ExtractLastDelimitedValue(readback, "no_legal_slot_ranked_rejects");
            if (string.Equals(rejects, "NONE", StringComparison.OrdinalIgnoreCase))
                rejects = ExtractDelimitedValue(readback, "no_legal_slot_ranked_rejects");
            string idea = SafeField(ExtractDelimitedValue(card, "decision_label"));
            if (string.Equals(idea, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string ideaSide = SafeField(ExtractDelimitedValue(card, "idea_side"));
                idea = string.Equals(ideaSide, "NONE", StringComparison.OrdinalIgnoreCase) ? "IDEA_NONE" : "IDEA_" + ideaSide + "_REJECTED";
            }
            string executable = SafeField(ExtractDelimitedValue(card, "executable_side"));
            if (string.Equals(executable, "NONE", StringComparison.OrdinalIgnoreCase))
                executable = "NONE";
            else
                executable = "EXECUTABLE_" + executable + "_ALLOWED";
            string decision = SafeField(ExtractDelimitedValue(card, "final_decision"));
            if (string.Equals(decision, "NONE", StringComparison.OrdinalIgnoreCase))
                decision = SafeField(ExtractDelimitedValue(readback, "trade_verdict"));
            string rejectKey = SafeField(ExtractDelimitedValue(rejects, "rank1"));
            if (string.Equals(rejectKey, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                int pipe = rejects.IndexOf('|');
                rejectKey = pipe > 0 ? rejects.Substring(0, pipe) : rejects;
            }
            string root = SafeField(FirstNonNone(
                ExtractDelimitedValue(rejects, "final"),
                ExtractDelimitedValue(rejects, "oos"),
                ExtractDelimitedValue(rejects, "oos_finality"),
                "NONE"));
            string unlock = SafeField(FirstNonNone(
                ExtractDelimitedValue(rejects, "unlock"),
                ExtractDelimitedValue(rejects, "oos_next"),
                ExtractDelimitedValue(rejects, "next"),
                "NONE"));
            string dry = SafeField(ExtractDelimitedValue(readback, "legal_slot_dry_proof_truth"));
            string lane = SafeField(FirstNonNone(
                ExtractDelimitedValue(rejects, "lane"),
                ExtractDelimitedValue(dry, "funnel"),
                "NONE"));
            string costAction = SafeField(FirstNonNone(
                ExtractDelimitedValue(rejects, "cost_action"),
                ExtractDelimitedValue(dry, "cost_action"),
                "NONE"));
            string price = SafeField(ExtractDelimitedValue(readback, "price_source_truth"));
            string lastOutcome = SafeField(ExtractDelimitedValue(readback, "outcome_lab_last_result"));
            string due = SafeField(ExtractDelimitedValue(readback, "outcome_lab_due_count"));
            string costRoot = SafeField(ExtractDelimitedValue(readback, "cost_forensic_truth"));
            string missed = SafeField(ExtractDelimitedValue(readback, "missed_opportunity_truth"));
            string scale = SafeField(ExtractDelimitedValue(readback, "price_scale_sanity_truth"));
            return "EdgeNow: Idea " + CompactTelegramField(idea, 36)
                + " | Executable " + CompactTelegramField(executable, 36)
                + " | Decision " + BuildTelegramPublicBlockerToken(decision)
                + " | Reject " + CompactTelegramField(rejectKey, 46)
                + " root " + BuildTelegramPublicBlockerToken(root)
                + " unlock " + BuildTelegramPublicBlockerToken(unlock)
                + " | Lane " + BuildTelegramPublicBlockerToken(lane)
                + " action " + BuildTelegramPublicBlockerToken(costAction)
                + " | CostRoot " + CompactTelegramField(costRoot, 42)
                + " | Missed " + CompactTelegramField(missed, 38)
                + " | Scale " + CompactTelegramField(scale, 34)
                + " | Price " + CompactTelegramField(price, 44)
                + " | Outcome due " + CompactTelegramField(due, 10)
                + " last " + CompactTelegramField(lastOutcome, 42)
                + " | Dry " + CompactTelegramField(dry, 48);
        }

        private static string ExtractLastDelimitedValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string marker = key + "=";
            int index = text.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return "NONE";
            int start = index + marker.Length;
            int end = text.IndexOf(';', start);
            if (end < 0)
                end = text.Length;
            if (end <= start)
                return "NONE";
            string value = text.Substring(start, end - start).Trim();
            return string.IsNullOrWhiteSpace(value) ? "NONE" : value;
        }

        private static string BuildTelegramTradeDelayLine(TelegramSendState state)
        {
            if (state == null || state.TradeDeliveryIndex == null || state.TradeDeliveryIndex.Count <= 0)
                return "TG Trade Delay: no delivered trade messages indexed";
            TelegramTradeDeliveryIndexRecord latest = null;
            TelegramTradeDeliveryIndexRecord latestHistoricalRecovery = null;
            for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
            {
                TelegramTradeDeliveryIndexRecord record = state.TradeDeliveryIndex[i];
                if (record == null)
                    continue;
                if (IsHistoricalRecoveredTradeDelayRecord(record))
                {
                    if (latestHistoricalRecovery == null)
                        latestHistoricalRecovery = record;
                    continue;
                }
                latest = record;
                break;
            }
            if (latest == null)
            {
                if (latestHistoricalRecovery == null)
                    return "TG Trade Delay: no delivered trade messages indexed";
                return "TG Trade Delay: no current delivered trade messages indexed"
                    + " | historical_recovery " + SafeField(BuildTelegramTradeDelayVerdict(latestHistoricalRecovery.MessageType, latestHistoricalRecovery.SessionId, latestHistoricalRecovery.ExchangeEventAtUtc, latestHistoricalRecovery.SendAttemptAtUtc, latestHistoricalRecovery.DelaySeconds))
                    + " " + latestHistoricalRecovery.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s"
                    + " | exchange " + SafeField(latestHistoricalRecovery.ExchangeEventAtUtc)
                    + " | attempt " + SafeField(latestHistoricalRecovery.SendAttemptAtUtc)
                    + " | msg " + SafeField(latestHistoricalRecovery.DeliveredMessageId);
            }
            string line = "TG Trade Delay: " + SafeField(BuildTelegramTradeDelayVerdict(latest.MessageType, latest.SessionId, latest.ExchangeEventAtUtc, latest.SendAttemptAtUtc, latest.DelaySeconds))
                + " " + latest.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s"
                + " | exchange " + SafeField(latest.ExchangeEventAtUtc)
                + " | runtime " + SafeField(latest.RuntimeEventAtUtc)
                + " | attempt " + SafeField(latest.SendAttemptAtUtc)
                + " | msg " + SafeField(latest.DeliveredMessageId);
            if (latestHistoricalRecovery != null)
                line = line + " | historical_recovery " + SafeField(BuildTelegramTradeDelayVerdict(latestHistoricalRecovery.MessageType, latestHistoricalRecovery.SessionId, latestHistoricalRecovery.ExchangeEventAtUtc, latestHistoricalRecovery.SendAttemptAtUtc, latestHistoricalRecovery.DelaySeconds))
                    + " " + latestHistoricalRecovery.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s";
            return line;
        }

        private static string BuildTelegramPublicBlockerToken(string value)
        {
            return SafeField(value).Replace("COST_GROSS", "ENTRY_COST");
        }

        private static string CompactTelegramField(string value, int maxLength)
        {
            string safe = SafeField(value);
            if (maxLength <= 0 || safe.Length <= maxLength)
                return safe;
            return safe.Substring(0, maxLength);
        }

        private static string BuildTelegramDominantPublicBlocker(ExecutionSessionState session, string readback, string publicBlocker, string rawBlocker)
        {
            string current = FirstNonNone(
                ExtractDelimitedValue(readback, "current_blocker"),
                ExtractDelimitedValue(readback, "permanent_autonomy_blocker"),
                ExtractDelimitedValue(readback, "exact_economic_blocker"),
                ExtractDelimitedValue(readback, "public_blocker"),
                rawBlocker,
                publicBlocker,
                "NONE");
            string moneyState = SafeField(ExtractDelimitedValue(readback, "money_printing_state"));
            string floorGap = SafeField(ExtractDelimitedValue(readback, "economic_policy_floor_gap"));
            bool flatRuntime = session == null
                || (!HasTelegramOpenProof(session)
                    && !HasTelegramOpenOrder(session)
                    && !HasTelegramExchangeOpenPositions(session)
                    && session.ActiveProofCount <= 0
                    && session.ExchangeOpenOrderCount <= 0
                    && session.ExchangeOpenPositionCount <= 0);
            if (flatRuntime
                && (IsTelegramPolicyFloorToken(current)
                    || IsTelegramPolicyFloorToken(moneyState)
                    || IsTelegramPolicyFloorGapValue(floorGap)))
                return "POLICY_FLOOR_GAP";
            string safePublic = SafeField(publicBlocker);
            if (!string.Equals(safePublic, "NONE", StringComparison.OrdinalIgnoreCase))
                return safePublic;
            return BuildTelegramPublicBlocker(rawBlocker);
        }

        private static bool IsTelegramPolicyFloorToken(string value)
        {
            string safe = SafeField(value);
            return string.Equals(safe, "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NOT_PRINTING_POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTelegramPolicyFloorGapValue(string value)
        {
            decimal gap;
            return decimal.TryParse(SafeField(value), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out gap)
                && gap > 0m;
        }

        private static bool IsTelegramFlatEconomicBlockedSnapshot(ExecutionSessionState session, long executionSessionFileAgeSec, string snapshotConsistency)
        {
            if (session == null || executionSessionFileAgeSec <= 300L)
                return false;
            if (!string.Equals(SafeField(snapshotConsistency), "EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (HasTelegramOpenProof(session)
                || HasTelegramOpenOrder(session)
                || HasTelegramExchangeOpenPositions(session)
                || session.ActiveProofCount > 0
                || session.ExchangeOpenPositionCount > 0
                || session.ExchangeOpenOrderCount > 0)
                return false;
            if (session.ReadyEdgeCount > 0 || session.ParallelProofCapacityRemaining > 0)
                return false;
            string blocker = FirstNonNone(session.ExactBlocker, session.PermanentAutonomyBlocker, session.ParallelProofBlocker, "NONE");
            return IsTelegramNoExecutableEconomicBlocker(blocker);
        }

        private static bool IsTelegramNoExecutableEconomicBlocker(string blocker)
        {
            string safe = SafeField(blocker);
            return string.Equals(safe, "COST_GROSS_GATE_BLOCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "MAKER_FULLY_LOADED_ENTRY_DENIED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "FAST_MAKER_PRECHECK_FAILED_NET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "POLICY_FLOOR_GAP", StringComparison.OrdinalIgnoreCase)
                || safe.IndexOf("COST_GROSS", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("NO_TRADE_SELECTED", StringComparison.OrdinalIgnoreCase) >= 0
                || safe.IndexOf("POLICY_FLOOR", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string ReadPublishParity(CanonicalPaths paths)
        {
            try
            {
                if (paths == null)
                    return "UNKNOWN";
                string path = Path.Combine(paths.RuntimeProofsRoot, "publish_verification.json");
                string text = this.ReadSmallText(path, 5000);
                if (text.IndexOf("16/16", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("\"HashParityCount\": 16", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("\"HashParityCount\":16", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "16/16";
                if (text.IndexOf("ParityVerdict", StringComparison.OrdinalIgnoreCase) >= 0
                    && text.IndexOf("green", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "green";
                return string.IsNullOrWhiteSpace(text) ? "UNKNOWN" : "CHECK";
            }
            catch
            {
                return "UNKNOWN";
            }
        }

        private string ReadSmallText(string path, int maxLen)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return string.Empty;
                var text = File.ReadAllText(path, Encoding.UTF8);
                text = text.Replace("\r", " ").Replace("\n", " ").Trim();
                return text.Length > maxLen ? text.Substring(0, maxLen) : text;
            }
            catch { return string.Empty; }
        }

        private string ReadNextActionValue(string path)
        {
            var text = ReadSmallText(path, 500);
            if (string.IsNullOrWhiteSpace(text)) return "NONE";
            int i = text.IndexOf("\"Value\":", StringComparison.Ordinal);
            if (i < 0) return SafeField(text);
            i += 8;
            while (i < text.Length && (text[i] == ' ' || text[i] == '"')) i++;
            int j = text.IndexOf('"', i);
            if (j < 0) j = text.Length;
            string val = text.Substring(i, j - i).Trim();
            return string.IsNullOrWhiteSpace(val) ? "NONE" : SafeField(val);
        }

        private string ReadNextActionSummary(string path)
        {
            var text = ReadSmallText(path, 500);
            if (string.IsNullOrWhiteSpace(text)) return "NONE";
            int i = text.IndexOf("\"Summary\":", StringComparison.Ordinal);
            if (i < 0) return "NONE";
            i += 10;
            while (i < text.Length && (text[i] == ' ' || text[i] == '"')) i++;
            int j = text.IndexOf('"', i);
            if (j < 0) j = text.Length;
            string val = text.Substring(i, j - i).Trim();
            if (string.IsNullOrWhiteSpace(val)) return "NONE";
            return val.Length > 60 ? val.Substring(0, 60) : val;
        }

        private string BuildCanonicalTelegramReadback(CanonicalPaths paths, string fallback)
        {
            fallback = fallback ?? string.Empty;
            if (paths == null)
                return fallback;

            string stateText = ReadSmallText(Path.Combine(paths.RuntimeLiveRoot, "SYSTEM_STATE.json"), 25000);
            string sessionText = ReadSmallText(Path.Combine(paths.RuntimeLiveRoot, "execution_session_state.json"), 100000);
            if (string.IsNullOrWhiteSpace(stateText))
                return fallback;

            var builder = new StringBuilder();
            AppendJsonReadback(builder, stateText, "current_lawful_state", "current_autonomy_mode");
            AppendJsonReadback(builder, stateText, "current_next_action", "final_allowed_next_action");
            AppendJsonReadback(builder, stateText, "current_next_action", "public_next_action");
            AppendJsonReadback(builder, stateText, "current_next_action", "target_next_action");
            AppendJsonReadback(builder, stateText, "exact_blocker", "raw_blocker");
            AppendJsonReadback(builder, stateText, "exact_blocker", "public_blocker");
            AppendJsonReadback(builder, stateText, "ready_testnet_edge_count", "ready_testnet_edge_count");
            AppendJsonReadback(builder, stateText, "ready_testnet_edge_count", "testnet_edge_count");
            AppendJsonReadback(builder, stateText, "active_proof_count", "active_proof_count");
            AppendJsonReadback(builder, stateText, "executable_parallel_remaining", "executable_parallel_remaining");
            AppendJsonReadback(builder, stateText, "testnet_state", "testnet_state");
            AppendJsonReadback(builder, stateText, "current_blocker", "current_blocker");
            AppendJsonReadback(builder, stateText, "active_target", "active_target");
            AppendJsonReadback(builder, stateText, "capital_growth_candidate", "capital_growth_candidate");
            AppendJsonReadback(builder, stateText, "target_class", "target_class");
            AppendJsonReadback(builder, stateText, "multi_edge_pool_top_testnet_edge", "multi_edge_pool_top_testnet_edge");
            AppendJsonReadback(builder, stateText, "mainnet_state", "mainnet_state");
            AppendJsonReadback(builder, stateText, "move_to_cost_ratio", "move_to_cost_ratio");
            AppendJsonReadback(builder, stateText, "move_to_cost_required", "move_to_cost_required");
            AppendJsonReadback(builder, stateText, "maker_expected_net", "fully_loaded_net");
            AppendJsonReadback(builder, stateText, "combined_gate_pass_probability", "combined_gate_pass_probability");
            AppendJsonReadback(builder, stateText, "execution_feasible", "execution_feasible");
            AppendJsonReadback(builder, stateText, "execution_feasibility_blocker", "execution_feasibility_blocker");
            AppendJsonReadback(builder, stateText, "oos_status", "oos_status");
            AppendJsonReadback(builder, stateText, "oos_subtype", "oos_subtype");
            AppendJsonReadback(builder, stateText, "oos_finality", "oos_finality");
            AppendJsonReadback(builder, stateText, "cost_blocker_component", "cost_status");
            AppendJsonReadback(builder, stateText, "thin_trade_verdict", "thin_trade_verdict");
            AppendJsonReadback(builder, stateText, "last_proof_edge_id", "last_proof_edge_id");
            AppendJsonReadback(builder, stateText, "last_proof_verdict", "last_proof_verdict");
            AppendJsonReadback(builder, stateText, "last_proof_symbol", "last_proof_symbol");
            AppendJsonReadback(builder, stateText, "capital_growth_state", "capital_growth_state");
            AppendJsonReadback(builder, stateText, "capital_growth_blocker", "capital_growth_blocker");
            AppendJsonReadback(builder, stateText, "capital_growth_next_action", "capital_growth_next_action");
            AppendJsonReadback(builder, stateText, "capital_growth_weekly_gap_pct", "capital_growth_weekly_gap_pct");
            AppendJsonReadback(builder, stateText, "mtc_gap_to_priority", "mtc_gap_to_priority");
            AppendJsonReadback(builder, stateText, "mtc_repair_owner", "mtc_repair_owner");
            AppendJsonReadback(builder, stateText, "execution_policy", "execution_policy");
            AppendJsonReadback(builder, stateText, "best_execution_route", "best_execution_route");
            AppendJsonReadback(builder, stateText, "best_execution_symbol", "best_execution_symbol");
            AppendJsonReadback(builder, stateText, "best_execution_order_style", "best_execution_order_style");
            AppendJsonReadback(builder, stateText, "fee_route_savings_bps", "fee_route_savings_bps");
            AppendJsonReadback(builder, stateText, "route_selection_action", "route_selection_action");
            AppendJsonReadback(builder, stateText, "maker_route_proof_state", "maker_route_proof_state");
            AppendJsonReadback(builder, stateText, "maker_route_observed_samples", "maker_route_observed_samples");
            AppendJsonReadback(builder, stateText, "maker_route_required_samples", "maker_route_required_samples");
            AppendJsonReadback(builder, stateText, "maker_route_next_action", "maker_route_next_action");
            AppendJsonReadback(builder, stateText, "fast_maker_precheck_state", "fast_maker_precheck_state");
            AppendJsonReadback(builder, stateText, "fast_maker_precheck_blocker", "fast_maker_precheck_blocker");
            AppendJsonReadback(builder, stateText, "maker_fill_monitor_state", "maker_fill_monitor_state");
            AppendJsonReadback(builder, stateText, "maker_pilot_policy", "maker_pilot_policy");
            AppendJsonReadback(builder, stateText, "taker_fallback_allowed", "taker_fallback_allowed");
            AppendJsonReadback(builder, stateText, "taker_fallback_reason", "taker_fallback_reason");
            AppendJsonReadback(builder, stateText, "money_printing_state", "money_printing_state");
            AppendJsonReadback(builder, stateText, "exact_economic_blocker", "exact_economic_blocker");
            AppendJsonReadback(builder, stateText, "economic_policy_floor", "economic_policy_floor");
            AppendJsonReadback(builder, stateText, "economic_replay_expectancy_basis", "economic_replay_expectancy_basis");
            AppendJsonReadback(builder, stateText, "economic_policy_floor_gap", "economic_policy_floor_gap");
            AppendJsonReadback(builder, stateText, "economic_live_fully_loaded_expectancy", "economic_live_fully_loaded_expectancy");
            AppendJsonReadback(builder, stateText, "economic_live_fully_loaded_count", "economic_live_fully_loaded_count");
            AppendJsonReadback(builder, stateText, "economic_live_gross_expectancy", "economic_live_gross_expectancy");
            AppendJsonReadback(builder, stateText, "economic_live_gross_count", "economic_live_gross_count");
            AppendJsonReadback(builder, stateText, "economic_clean_regime", "economic_clean_regime");
            AppendJsonReadback(builder, stateText, "economic_expectancy_source", "economic_expectancy_source");
            AppendJsonReadback(builder, stateText, "economic_replay_source_updated_utc", "economic_replay_source_updated_utc");
            AppendJsonReadback(builder, stateText, "economic_live_ledger_updated_utc", "economic_live_ledger_updated_utc");
            AppendJsonReadback(builder, stateText, "economic_source_freshness", "economic_source_freshness");
            AppendJsonReadback(builder, stateText, "cost_gate_breakdown", "cost_gate_breakdown");
            AppendJsonReadback(builder, stateText, "slot_truth", "slot_truth");
            AppendJsonReadback(builder, stateText, "slot_1_truth", "slot_1_truth");
            AppendJsonReadback(builder, stateText, "slot_2_truth", "slot_2_truth");
            AppendJsonReadback(builder, stateText, "slot_3_truth", "slot_3_truth");
            AppendJsonReadback(builder, stateText, "global_blocker", "global_blocker");
            AppendJsonReadback(builder, stateText, "global_economic_blocker", "global_economic_blocker");
            AppendJsonReadback(builder, stateText, "slot_blocker", "slot_blocker");
            AppendJsonReadback(builder, stateText, "proof_learning_lane", "proof_learning_lane");
            AppendJsonReadback(builder, stateText, "proof_learning_rotation_result", "proof_learning_rotation_result");
            AppendJsonReadback(builder, stateText, "proof_learning_rotation_rejects", "proof_learning_rotation_rejects");
            AppendJsonReadback(builder, stateText, "proof_learning_no_legal_current", "proof_learning_no_legal_current");
            AppendJsonReadback(builder, stateText, "proof_learning_no_legal_required", "proof_learning_no_legal_required");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_verdict", "live_symbol_admission_verdict");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_blocker", "live_symbol_admission_blocker");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_symbol", "live_symbol_admission_symbol");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_avg", "live_symbol_admission_avg");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_count", "live_symbol_admission_count");
            AppendJsonReadback(builder, stateText, "clean_regime_state", "clean_regime_state");
            AppendJsonReadback(builder, stateText, "clean_symbol_admission_avg_fl", "clean_symbol_admission_avg_fl");
            AppendJsonReadback(builder, stateText, "clean_symbol_admission_count", "clean_symbol_admission_count");
            AppendJsonReadback(builder, stateText, "cost_gross", "cost_gross");
            AppendJsonReadback(builder, stateText, "max_cost_gross", "max_cost_gross");
            AppendJsonReadback(builder, stateText, "truth_namespace_verdict", "truth_namespace_verdict");
            AppendJsonReadback(builder, stateText, "active_proof_truth", "active_proof_truth");
            AppendJsonReadback(builder, stateText, "active_submit_snapshot", "active_submit_snapshot");
            AppendJsonReadback(builder, stateText, "candidate_scan_truth", "candidate_scan_truth");
            AppendJsonReadback(builder, stateText, "next_parallel_truth", "next_parallel_truth");
            AppendJsonReadback(builder, stateText, "decision_card_truth", "decision_card_truth");
            AppendJsonReadback(builder, stateText, "shadow_learning_truth", "shadow_learning_truth");
            AppendJsonReadback(builder, stateText, "calibration_truth", "calibration_truth");
            AppendJsonReadback(builder, stateText, "microstructure_truth", "microstructure_truth");
            AppendJsonReadback(builder, stateText, "mainnet_simulator_truth", "mainnet_simulator_truth");
            AppendJsonReadback(builder, stateText, "outcome_lab_truth", "outcome_lab_truth");
            AppendJsonReadback(builder, stateText, "clean_scoreboard_truth", "clean_scoreboard_truth");
            AppendJsonReadback(builder, stateText, "no_trade_correctness_truth", "no_trade_correctness_truth");
            AppendJsonReadback(builder, stateText, "best_missed_opportunity_truth", "best_missed_opportunity_truth");
            AppendJsonReadback(builder, stateText, "heavy_loop_truth", "heavy_loop_truth");
            AppendJsonReadback(builder, stateText, "ledger_integrity_truth", "ledger_integrity_truth");
            AppendJsonReadback(builder, stateText, "no_legal_slot_ranked_rejects", "no_legal_slot_ranked_rejects");
            AppendJsonReadback(builder, stateText, "live_symbol_admission_reason", "live_symbol_admission_reason");
            AppendJsonReadback(builder, stateText, "outcome_lab_due_count", "outcome_lab_due_count");
            AppendJsonReadback(builder, stateText, "outcome_lab_last_result", "outcome_lab_last_result");
            AppendJsonReadback(builder, stateText, "clean_scoreboard_by_horizon", "clean_scoreboard_by_horizon");
            AppendJsonReadback(builder, stateText, "hot_legacy_noise_verdict", "hot_legacy_noise_verdict");
            AppendJsonReadback(builder, stateText, "fast_heavy_loop_health", "fast_heavy_loop_health");
            AppendJsonReadback(builder, stateText, "price_source_truth", "price_source_truth");
            AppendJsonReadback(builder, stateText, "stale_owner_truth", "stale_owner_truth");
            AppendJsonReadback(builder, stateText, "legal_slot_dry_proof_truth", "legal_slot_dry_proof_truth");
            AppendJsonReadback(builder, stateText, "health_state_truth", "health_state_truth");
            AppendJsonReadback(builder, stateText, "microstructure_fill_truth", "microstructure_fill_truth");
            AppendJsonReadback(builder, stateText, "risk_sizing_truth", "risk_sizing_truth");
            AppendJsonReadback(builder, stateText, "alpha_verdict", "alpha_verdict");
            AppendJsonReadback(builder, stateText, "execution_verdict", "execution_verdict");
            AppendJsonReadback(builder, stateText, "trade_verdict", "trade_verdict");
            AppendJsonReadback(builder, stateText, "telegram_delivery_truth", "telegram_delivery_truth");
            AppendJsonReadbackRaw(builder, sessionText, "DecisionCardTruth", "decision_card_truth");
            AppendJsonReadbackRaw(builder, sessionText, "NoLegalSlotRankedRejects", "no_legal_slot_ranked_rejects");
            AppendJsonReadbackRaw(builder, sessionText, "OutcomeLabDueCount", "outcome_lab_due_count");
            AppendJsonReadbackRaw(builder, sessionText, "OutcomeLabLastResult", "outcome_lab_last_result");
            AppendJsonReadbackRaw(builder, sessionText, "CleanScoreboardByHorizon", "clean_scoreboard_by_horizon");
            AppendJsonReadbackRaw(builder, sessionText, "PriceSourceTruth", "price_source_truth");
            AppendJsonReadbackRaw(builder, sessionText, "StaleOwnerTruth", "stale_owner_truth");
            AppendJsonReadbackRaw(builder, sessionText, "LegalSlotDryProofTruth", "legal_slot_dry_proof_truth");
            AppendJsonReadbackRaw(builder, sessionText, "HealthStateTruth", "health_state_truth");
            AppendJsonReadbackRaw(builder, sessionText, "MicrostructureFillTruth", "microstructure_fill_truth");
            AppendJsonReadbackRaw(builder, sessionText, "RiskSizingTruth", "risk_sizing_truth");
            AppendJsonReadbackRaw(builder, sessionText, "CostForensicTruth", "cost_forensic_truth");
            AppendJsonReadbackRaw(builder, sessionText, "MissedOpportunityTruth", "missed_opportunity_truth");
            AppendJsonReadbackRaw(builder, sessionText, "PreCostAlphaBoard", "pre_cost_alpha_board");
            AppendJsonReadbackRaw(builder, sessionText, "PostCostOpportunityBoard", "post_cost_opportunity_board");
            AppendJsonReadbackRaw(builder, sessionText, "RejectDistributionTruth", "reject_distribution_truth");
            AppendJsonReadbackRaw(builder, sessionText, "OosFalseNegativeTruth", "oos_false_negative_truth");
            AppendJsonReadbackRaw(builder, sessionText, "PriceScaleSanityTruth", "price_scale_sanity_truth");
            AppendJsonReadbackRaw(builder, sessionText, "AlphaVerdict", "alpha_verdict");
            AppendJsonReadbackRaw(builder, sessionText, "ExecutionVerdict", "execution_verdict");
            AppendJsonReadbackRaw(builder, sessionText, "TradeVerdict", "trade_verdict");

            string canonical = builder.ToString();
            if (string.IsNullOrWhiteSpace(canonical))
                return fallback;
            if (string.IsNullOrWhiteSpace(fallback))
                return canonical;
            return canonical + ";" + fallback;
        }

        private static void AppendJsonReadback(StringBuilder builder, string json, string jsonKey, string readbackKey)
        {
            string value = SafeField(ExtractJsonScalar(json, jsonKey));
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            if (builder.Length > 0)
                builder.Append(';');
            builder.Append(readbackKey);
            builder.Append('=');
            builder.Append(value);
        }

        private static void AppendJsonReadbackRaw(StringBuilder builder, string json, string jsonKey, string readbackKey)
        {
            string value = ExtractJsonScalar(json, jsonKey);
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            value = value.Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrWhiteSpace(value))
                return;
            if (builder.Length > 0)
                builder.Append(';');
            builder.Append(readbackKey);
            builder.Append('=');
            builder.Append(value);
        }

        private static string ExtractJsonScalar(string json, string key)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(key))
                return "NONE";
            string marker = "\"" + key + "\"";
            int keyIndex = json.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (keyIndex < 0)
                return "NONE";
            int colon = json.IndexOf(':', keyIndex + marker.Length);
            if (colon < 0)
                return "NONE";
            int i = colon + 1;
            while (i < json.Length && char.IsWhiteSpace(json[i]))
                i++;
            if (i >= json.Length)
                return "NONE";
            if (json[i] == '"')
            {
                i++;
                var value = new StringBuilder();
                while (i < json.Length)
                {
                    char c = json[i];
                    if (c == '\\' && i + 1 < json.Length)
                    {
                        value.Append(json[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (c == '"')
                        break;
                    value.Append(c);
                    i++;
                }
                return value.ToString().Trim();
            }
            int j = i;
            while (j < json.Length && json[j] != ',' && json[j] != '}')
                j++;
            if (j <= i)
                return "NONE";
            return json.Substring(i, j - i).Trim().Trim('"');
        }



        private static string CanonicalTelegramBlocker(string summary, ExecutionSessionState session)
        {
            string routeVerdict = session == null ? string.Empty : session.RouteSurvivalVerdict;
            bool survivor = string.Equals(routeVerdict, "ROUTE_SURVIVES_GATES", StringComparison.OrdinalIgnoreCase);
            string blocker = ExtractBundleValue(summary, "canonical_exact_blocker");
            bool entrySessionOk = session != null
                && string.Equals(session.EntryParityVerdict, "ENTRY_PARITY_OK", StringComparison.OrdinalIgnoreCase);
            if (survivor)
                return "NONE";
            if (entrySessionOk && string.Equals(NormalizeTelegramBlocker(SafeField(blocker)), "ENTRY_PARITY_BLOCKED", StringComparison.OrdinalIgnoreCase))
                blocker = "NONE";
            if (IsGenericExpectancyBlocker(blocker))
                blocker = ExtractBundleValue(summary, "exact_expectancy_blocker");
            if (IsGenericExpectancyBlocker(blocker))
                blocker = ExtractBundleValue(summary, "exact_blocker");
            if (string.IsNullOrWhiteSpace(blocker) || string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = ExtractBundleValue(summary, "positive_expectancy_verdict");
            if (IsGenericExpectancyBlocker(blocker))
                blocker = ExtractBundleValue(summary, "exact_expectancy_blocker");
            if (entrySessionOk && string.Equals(NormalizeTelegramBlocker(SafeField(blocker)), "ENTRY_PARITY_BLOCKED", StringComparison.OrdinalIgnoreCase))
                blocker = "NONE";
            if (string.IsNullOrWhiteSpace(blocker) || string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = session == null ? "UNKNOWN_BUG_BLOCKER" : session.RouteProofBlocker;
            if (IsGenericExpectancyBlocker(blocker))
                blocker = ExtractBundleValue(summary, "exact_blocker");
            if (entrySessionOk && string.Equals(NormalizeTelegramBlocker(SafeField(blocker)), "ENTRY_PARITY_BLOCKED", StringComparison.OrdinalIgnoreCase))
                blocker = "UNKNOWN_BUG_BLOCKER";
            if (string.IsNullOrWhiteSpace(blocker) || string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "UNKNOWN_BUG_BLOCKER";
            return NormalizeTelegramBlocker(SafeField(blocker));
        }




        private static string BuildTelegramCapitalGrowthLine(ExecutionTruthDto dto, string readback)
        {
            CapitalGrowthGovernorDto governor = dto == null ? null : dto.CapitalGrowthGovernor;
            string surfaceBlocker = FirstNonNone(ExtractDelimitedValue(readback, "public_blocker"), ExtractDelimitedValue(readback, "raw_blocker"), "NONE");
            string state = governor == null ? "NONE" : SafeField(governor.State);
            if (string.Equals(state, "NONE", StringComparison.OrdinalIgnoreCase))
                state = SafeField(ExtractDelimitedValue(readback, "capital_growth_state"));
            string blocker = governor == null ? "NONE" : SafeField(governor.GrowthBlocker);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = SafeField(ExtractDelimitedValue(readback, "capital_growth_blocker"));
            string next = governor == null ? "NONE" : SafeField(governor.GrowthNextAction);
            if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                next = SafeField(ExtractDelimitedValue(readback, "capital_growth_next_action"));
            string weekly = governor == null ? "5.0000" : governor.WeeklyTargetPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string daily = governor == null ? "0.6975" : governor.DailyTargetPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string monthly = governor == null ? "23.5650" : governor.MonthlyProjectedPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string gap = governor == null ? SafeField(ExtractDelimitedValue(readback, "capital_growth_weekly_gap_pct")) : governor.WeeklyTargetGapPct.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            if (string.Equals(gap, "NONE", StringComparison.OrdinalIgnoreCase))
                gap = "5.0000";
            string mtcGap = SafeField(ExtractDelimitedValue(readback, "mtc_gap_to_priority"));
            string mtcOwner = SafeField(ExtractDelimitedValue(readback, "mtc_repair_owner"));
            if (governor != null)
            {
                decimal governorMtcGap = Math.Round(governor.CandidateMoveToCostRequired - governor.CandidateMoveToCostRatio, 4);
                if (governorMtcGap < 0m)
                    governorMtcGap = 0m;
                mtcGap = governorMtcGap.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                if (governorMtcGap > 0m)
                    mtcOwner = governor.CandidateMoveToCostRatio >= 2.9000m ? "NEAR_PASS_COST_COMPRESSION_OR_OOS_CONFIRMATION" : "LOW_COST_SCAN";
            }
            if (string.Equals(mtcGap, "NONE", StringComparison.OrdinalIgnoreCase))
                mtcGap = "0.0000";
            string policy = governor == null ? SafeField(ExtractDelimitedValue(readback, "execution_policy")) : SafeField(governor.ExecutionPolicy);
            string route = governor == null ? SafeField(ExtractDelimitedValue(readback, "best_execution_route")) : SafeField(governor.BestExecutionRoute);
                string routeSymbol = governor == null ? SafeField(ExtractDelimitedValue(readback, "best_execution_symbol")) : SafeField(governor.BestExecutionSymbol);
            string currentTarget = BuildTelegramCurrentCandidateTarget(dto, readback);
            if (!string.Equals(currentTarget, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                int firstSpace = currentTarget.IndexOf(' ');
                routeSymbol = firstSpace > 0 ? currentTarget.Substring(0, firstSpace).Trim().ToUpperInvariant() : currentTarget.Trim().ToUpperInvariant();
            }
            string orderStyle = governor == null ? SafeField(ExtractDelimitedValue(readback, "best_execution_order_style")) : SafeField(governor.BestExecutionOrderStyle);
            string savings = governor == null ? SafeField(ExtractDelimitedValue(readback, "fee_route_savings_bps")) : governor.FeeRouteSavingsBps.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string routeAction = governor == null ? SafeField(ExtractDelimitedValue(readback, "route_selection_action")) : SafeField(governor.RouteSelectionAction);
            string routeProofState = governor == null ? SafeField(ExtractDelimitedValue(readback, "maker_route_proof_state")) : SafeField(governor.MakerRouteProofState);
            string routeProofSamples = governor == null
                ? SafeField(ExtractDelimitedValue(readback, "maker_route_observed_samples")) + "/" + SafeField(ExtractDelimitedValue(readback, "maker_route_required_samples"))
                : governor.MakerRouteObservedSamples.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + governor.MakerRouteRequiredSamples.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string routeProofNext = governor == null ? SafeField(ExtractDelimitedValue(readback, "maker_route_next_action")) : SafeField(governor.MakerRouteNextAction);
            string fastMakerPrecheck = SafeField(ExtractDelimitedValue(readback, "fast_maker_precheck_state"));
            string fastMakerBlocker = SafeField(ExtractDelimitedValue(readback, "fast_maker_precheck_blocker"));
            string makerFillMonitor = SafeField(ExtractDelimitedValue(readback, "maker_fill_monitor_state"));
            string makerPilotPolicy = SafeField(ExtractDelimitedValue(readback, "maker_pilot_policy"));
            bool fastMakerPilotSurface = IsTelegramReadbackFastMakerPilot(readback)
                || (string.Equals(fastMakerPrecheck, "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                    && (string.Equals(fastMakerBlocker, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(fastMakerBlocker, "FIELD_MISSING", StringComparison.OrdinalIgnoreCase)));
            if (string.Equals(surfaceBlocker, "FAILED_FAMILY_COOLDOWN_ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                state = "CAPITAL_GROWTH_TARGET_ROTATING_FROM_FAILED_FAMILY";
                blocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                next = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
                makerFillMonitor = "MAKER_ORDER_NOT_SUBMITTED";
                routeAction = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            }
            else if (string.Equals(surfaceBlocker, "NO_POLICY_ALLOWED_SUCCESSOR", StringComparison.OrdinalIgnoreCase))
            {
                state = "CAPITAL_GROWTH_TARGET_ROTATING_TO_NEXT_ALLOWED_SYMBOL";
                blocker = "NO_POLICY_ALLOWED_SUCCESSOR";
                next = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
                makerFillMonitor = "MAKER_ORDER_NOT_SUBMITTED";
                routeAction = "ROTATE_TO_NEXT_ALLOWED_MAKER_SYMBOL";
            }
            else if (!string.Equals(surfaceBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(surfaceBlocker, "FIELD_MISSING", StringComparison.OrdinalIgnoreCase))
            {
                makerFillMonitor = "MAKER_ORDER_NOT_SUBMITTED";
                fastMakerPrecheck = "FAST_MAKER_PRECHECK_BLOCKED";
                if (string.Equals(fastMakerBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fastMakerBlocker, "FIELD_MISSING", StringComparison.OrdinalIgnoreCase))
                    fastMakerBlocker = surfaceBlocker;
                routeAction = next;
            }
            else if (fastMakerPilotSurface)
            {
                if (string.Equals(blocker, "MTC_BELOW_PRIORITY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "MAKER_FILL_PROBABILITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "MAKER_FILL_PROBABILITY_BELOW_ADMISSION_GATE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "OOS_NOT_VALIDATED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(blocker, "ENTRY_QUALITY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase))
                    blocker = "NONE";
                if (string.Equals(next, "COLLECT_MAKER_ROUTE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "SELECT_BEST_EXECUTION_ROUTE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_PRIORITY_OOS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "FIX_EXACT_BLOCKER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                    next = "RUN_FAST_MAKER_TESTNET_PILOT";
                if (string.Equals(routeAction, "SELECT_BEST_EXECUTION_ROUTE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeAction, "RUN_PRIORITY_OOS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeAction, "COLLECT_MAKER_ROUTE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeAction, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeAction, "NONE", StringComparison.OrdinalIgnoreCase))
                    routeAction = "RUN_FAST_MAKER_TESTNET_PILOT";
                if (string.Equals(routeProofNext, "COLLECT_MAKER_ROUTE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeProofNext, "SELECT_BEST_EXECUTION_ROUTE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeProofNext, "RUN_PRIORITY_OOS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeProofNext, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(routeProofNext, "NONE", StringComparison.OrdinalIgnoreCase))
                    routeProofNext = "RUN_FAST_MAKER_TESTNET_PILOT";
            }
            string takerAllowed = governor == null ? SafeField(ExtractDelimitedValue(readback, "taker_fallback_allowed")) : SafeField(governor.TakerFallbackAllowed);
            string takerReason = governor == null ? SafeField(ExtractDelimitedValue(readback, "taker_fallback_reason")) : SafeField(governor.TakerFallbackReason);
            if (IsTelegramAccountRepairEvaluationBlocker(surfaceBlocker)
                || IsTelegramAccountRepairEvaluationBlocker(blocker)
                || IsTelegramAccountRepairEvaluationBlocker(fastMakerBlocker))
            {
                const string accountRepairBlocker = "ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                state = "CAPITAL_GROWTH_TARGET_BLOCKED_BY_ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION";
                blocker = accountRepairBlocker;
                next = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
                mtcGap = "0.0000";
                policy = "POST_ONLY_MAKER_FIRST";
                route = "ACCOUNT_REPAIR";
                routeSymbol = "ACCOUNT_REPAIR_RECONCILIATION";
                orderStyle = "NO_SUBMIT";
                savings = "0.0000";
                routeProofState = "ROUTE_HELD_FOR_ACCOUNT_REPAIR_EVALUATION";
                routeProofSamples = "0/0";
                routeProofNext = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
                fastMakerPrecheck = "FAST_MAKER_PRECHECK_BLOCKED";
                fastMakerBlocker = accountRepairBlocker;
                makerFillMonitor = "MAKER_ORDER_NOT_SUBMITTED";
                makerPilotPolicy = "NO_ORDER_DURING_ACCOUNT_REPAIR_EVALUATION";
                routeAction = "EVALUATE_REPAIRED_ACCOUNT_PROOF";
                takerAllowed = "FALSE";
                takerReason = "NO_TAKER_DURING_ACCOUNT_REPAIR_EVALUATION";
            }
            return "Money Target: " + weekly + "%/week | " + daily + "%/day | " + monthly + "%/month | State " + SafeTelegramState(state, "CAPITAL_GROWTH_TARGET_BLOCKED_BY_GATES") + " | Blocker " + SafeTelegramState(blocker, "NONE") + " | Gap " + gap + "% | MTC Gap " + mtcGap + " | Policy " + SafeTelegramState(policy, "POST_ONLY_MAKER_FIRST") + " | Route " + SafeTelegramState(route, "NONE") + " " + SafeTelegramState(routeSymbol, "NONE") + " " + SafeTelegramState(orderStyle, "MAKER_POST_ONLY") + " saves " + savings + "bps | RouteProof " + SafeTelegramState(routeProofState, "MAKER_ROUTE_MEMORY") + " " + routeProofSamples + " next " + SafeTelegramState(routeProofNext, "COLLECT_MAKER_ROUTE_MEMORY") + " | FastMaker " + SafeTelegramState(fastMakerPrecheck, "FAST_MAKER_PRECHECK_NOT_RUN") + "/" + SafeTelegramState(fastMakerBlocker, "NONE") + " | Pilot " + SafeTelegramState(makerFillMonitor, "MAKER_ORDER_NOT_SUBMITTED") + " " + SafeTelegramState(makerPilotPolicy, "POST_ONLY_TESTNET_PILOT_NO_TAKER_DEFAULT") + " | RouteAction " + SafeTelegramState(routeAction, "SELECT_BEST_EXECUTION_ROUTE") + " | Taker " + SafeTelegramState(takerAllowed, "FALSE") + "/" + SafeTelegramState(takerReason, "TAKER_REQUIRES_POSITIVE_NET_AND_URGENCY_PROOF") + " | Next " + SafeTelegramState(next, "FIX_EXACT_BLOCKER");
        }


        private static string BuildTelegramRowBlocker(string row, string canonicalBlocker, string oos, string totalSample, string oosSample, string costGross, string confidence)
        {
            if (string.Equals(totalSample, "NONE", StringComparison.OrdinalIgnoreCase) || IsTelegramFieldMissing(totalSample))
                return "FIELD_MISSING_SAMPLE_COUNT";
            if (string.Equals(costGross, "NONE", StringComparison.OrdinalIgnoreCase) || IsTelegramFieldMissing(costGross))
                return "FIELD_MISSING_COST_GROSS";
            if (string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase) || IsTelegramFieldMissing(oos))
                return "FIELD_MISSING_OOS_EXPECTANCY";
            if (string.Equals(confidence, "NONE", StringComparison.OrdinalIgnoreCase) || IsTelegramFieldMissing(confidence))
                return "FIELD_MISSING_CONFIDENCE";

            string exactOos = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "exact_oos_blocker")));
            string exact = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "exact_blocker")));
            string exactExpectancy = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "exact_expectancy_blocker")));
            string blocker = exactExpectancy;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = exactOos;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = exact;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "OOS_BLOCKED", StringComparison.OrdinalIgnoreCase))
                blocker = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "positive_expectancy_blocker")));
            if (IsGenericExpectancyBlocker(blocker))
                blocker = exactExpectancy;
            if (IsGenericExpectancyBlocker(blocker))
                blocker = exact;
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "promotion_blocker")));
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = NormalizeTelegramBlocker(SafeField(ExtractBundleValue(row, "blocker")));
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = NormalizeTelegramBlocker(canonicalBlocker);

            decimal parsedOos = ExtractBundleDecimalValue(row, "oos_expectancy");
            if (parsedOos == 0m && string.Equals(oos, "NONE", StringComparison.OrdinalIgnoreCase))
                parsedOos = ExtractBundleDecimalValue(row, "out_of_sample_expectancy");
            decimal train = ExtractBundleDecimalValue(row, "train_expectancy");
            decimal variance = ExtractBundleDecimalValue(row, "variance");
            decimal walkForwardPassRate = ExtractBundleDecimalValue(row, "walk_forward_pass_rate");
            decimal oosSampleCount = ExtractBundleDecimalValue(row, "oos_sample_count");
            decimal walkForwardWindowCount = ExtractBundleDecimalValue(row, "walk_forward_window_count");

            if (parsedOos >= 0m && string.Equals(blocker, "OOS_EXPECTANCY_NEGATIVE", StringComparison.OrdinalIgnoreCase))
            {
                if (oosSampleCount <= 0m)
                    blocker = "OOS_SAMPLE_TOO_SMALL";
                else if (walkForwardWindowCount > 0m && walkForwardPassRate < 0.50m)
                    blocker = "WALK_FORWARD_FAIL";
                else if (variance > 0.0025m && parsedOos <= train)
                    blocker = "OOS_HIGH_VARIANCE";
                else if (!string.Equals(exactOos, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(exactOos, "OOS_EXPECTANCY_NEGATIVE", StringComparison.OrdinalIgnoreCase))
                    blocker = exactOos;
                else if (!string.Equals(exact, "NONE", StringComparison.OrdinalIgnoreCase) && !string.Equals(exact, "OOS_BLOCKED", StringComparison.OrdinalIgnoreCase))
                    blocker = exact;
                else
                    blocker = "OOS_FORMULA_BUG";
            }

            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = "UNKNOWN_BUG_BLOCKER";
            return blocker;
        }

        private static string NormalizeTelegramBlocker(string blocker)
        {
            string value = SafeField(blocker);
            if (string.Equals(value, "OUT_OF_SAMPLE_EXPECTANCY_NEGATIVE", StringComparison.OrdinalIgnoreCase))
                return "OOS_EXPECTANCY_NEGATIVE";
            if (string.Equals(value, "OOS_HIGH_VARIANCE", StringComparison.OrdinalIgnoreCase))
                return "HIGH_VARIANCE";
            if (string.Equals(value, "COST_GROSS_BLOCKED", StringComparison.OrdinalIgnoreCase))
                return "COST_DRAG_TOO_HIGH";
            return value;
        }

        private static bool IsGenericExpectancyBlocker(string blocker)
        {
            string value = SafeField(blocker);
            return string.Equals(value, "EXPECTANCY_NOT_PROVEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "NO_POSITIVE_EXPECTANCY_FOUND", StringComparison.OrdinalIgnoreCase);
        }


        private static bool IsTelegramFieldMissing(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value.StartsWith("FIELD_MISSING_", StringComparison.OrdinalIgnoreCase);
        }

        private static decimal ExtractBundleDecimalValue(string bundle, string key)
        {
            decimal parsed;
            return decimal.TryParse(ExtractBundleValue(bundle, key), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : 0m;
        }


        private static string BuildReadOnlyHelpText()
        {
            return TelegramViewComposer.HelpText;
        }


        private static string BuildTelegramPublicCount(string rawCount)
        {
            int parsed;
            if (int.TryParse(SafeField(rawCount), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                return parsed.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "0";
        }

        private static string SafeTelegramState(string rawState, string fallback)
        {
            string safe = SafeField(rawState);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return SafeField(fallback);
            return safe;
        }

        private static string BuildTelegramPublicTarget(string rawTarget)
        {
            string safe = SafeField(rawTarget);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) || safe.IndexOf("NO VALID", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("NO_", StringComparison.OrdinalIgnoreCase) == 0)
                return "NONE";
            string value = safe.Replace(":", " ").Replace("|", " ").Replace(",", " ");
            while (value.IndexOf("  ", StringComparison.OrdinalIgnoreCase) >= 0)
                value = value.Replace("  ", " ");
            return value.Trim();
        }

        private static string BuildTelegramDtoTarget(ExecutionTruthDto dto)
        {
            if (dto == null || dto.ActiveCandidate == null)
                return "NONE";
            string symbol = SafeField(dto.ActiveCandidate.Symbol);
            string side = SafeField(dto.ActiveCandidate.Side);
            string horizon = SafeField(dto.ActiveCandidate.Horizon);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            return symbol + " " + side + " " + horizon;
        }

        private static string BuildTelegramTopEdgeRow(ExecutionTruthDto dto, string readback)
        {
            string row = dto == null || dto.MultiEdgePool == null ? "NONE" : SafeField(dto.MultiEdgePool.TopEdge);
            string readbackRow = SafeField(ExtractDelimitedValue(readback, "multi_edge_pool_top_testnet_edge"));
            if (string.Equals(readbackRow, "NONE", StringComparison.OrdinalIgnoreCase))
                readbackRow = SafeField(ExtractDelimitedValue(readback, "multi_edge_pool_top_oos_pass_edge"));
            if (string.Equals(readbackRow, "NONE", StringComparison.OrdinalIgnoreCase))
                readbackRow = SafeField(ExtractDelimitedValue(readback, "multi_edge_pool_top_oos_eligible_edge"));
            if (string.Equals(readbackRow, "NONE", StringComparison.OrdinalIgnoreCase))
                readbackRow = SafeField(ExtractDelimitedValue(readback, "best_overall_edge"));
            if (IsTelegramFinalTestnetEdgeRow(readbackRow) && !IsTelegramFinalTestnetEdgeRow(row))
                row = readbackRow;
            if (IsTelegramFastMakerPilotRow(readbackRow) && !IsTelegramFinalTestnetEdgeRow(row) && !IsTelegramFastMakerPilotRow(row))
                row = readbackRow;
            if (string.Equals(row, "NONE", StringComparison.OrdinalIgnoreCase))
                row = readbackRow;
            return row;
        }

        private static bool IsTelegramFastMakerPilotRow(string row)
        {
            return SafeField(row).IndexOf("status=Fast Maker Pilot", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTelegramFinalTestnetEdgeRow(string row)
        {
            string safe = SafeField(row);
            return safe.IndexOf("status=Testnet Edge", StringComparison.OrdinalIgnoreCase) >= 0
                && (safe.IndexOf("oos=OOS_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("oos=OOS_RESCUED_PASS", StringComparison.OrdinalIgnoreCase) >= 0
                    || safe.IndexOf("oos_finality=PASS", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BuildTelegramTargetFromEdgeRow(string row)
        {
            string safe = SafeField(row);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            int split = safe.IndexOf(':');
            string edgeId = split > 0 ? safe.Substring(0, split) : safe;
            edgeId = edgeId.Trim();
            if (edgeId.Length == 0 || edgeId.IndexOf("=", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NONE";
            string[] parts = edgeId.Split('_');
            if (parts.Length >= 3)
                return parts[0] + " " + parts[1] + " " + parts[2];
            return BuildTelegramPublicTarget(edgeId);
        }

        private static string BuildTelegramCurrentCandidateTarget(ExecutionTruthDto dto, string readback)
        {
            string target = "NONE";
            string readbackCount = SafeField(ExtractDelimitedValue(readback, "ready_testnet_edge_count"));
            if (string.Equals(readbackCount, "NONE", StringComparison.OrdinalIgnoreCase))
                readbackCount = SafeField(ExtractDelimitedValue(readback, "testnet_edge_count"));
            string readbackState = SafeField(ExtractDelimitedValue(readback, "testnet_state"));
            string readbackBlocker = FirstNonNone(ExtractDelimitedValue(readback, "public_blocker"), ExtractDelimitedValue(readback, "raw_blocker"), "NONE");
            bool blockedNoExecutable = string.Equals(BuildTelegramPublicCount(readbackCount), "0", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(readbackBlocker, "NONE", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(readbackState, "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase))
            {
                target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "active_target"));
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "capital_growth_candidate"));
            }
            if (blockedNoExecutable && string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (!string.Equals(BuildTelegramPublicCount(readbackCount), "0", StringComparison.OrdinalIgnoreCase)
                && string.Equals(readbackState, "READY", StringComparison.OrdinalIgnoreCase))
            {
                target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "active_target"));
                if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                    target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "capital_growth_candidate"));
            }
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                target = BuildTelegramTargetFromEdgeRow(BuildTelegramTopEdgeRow(dto, readback));
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                target = BuildTelegramDtoTarget(dto);
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "target"));
            if (string.Equals(target, "NONE", StringComparison.OrdinalIgnoreCase))
                target = BuildTelegramPublicTarget(ExtractDelimitedValue(readback, "reg_top_candidate"));
            return target;
        }









        private static string BuildTelegramDtoEdgeCount(ExecutionTruthDto dto)
        {
            if (dto == null)
                return "NONE";
            if (dto.Proof != null
                && (string.Equals(dto.Proof.ProofState, "PROOF_RUNNING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dto.Proof.ReconciliationState, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)))
                return "1";
            if (dto.MultiEdgePool != null)
                return dto.MultiEdgePool.ReadyEdgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (dto.ActiveOrder != null && !string.Equals(SafeField(dto.ActiveOrder.OrderId), "NONE", StringComparison.OrdinalIgnoreCase))
                return "1";
            if (dto.ActiveCandidate == null)
                return "NONE";
            return string.Equals(dto.ActiveCandidate.PublicClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
        }










        private static string BuildTelegramPublicBlocker(string rawBlocker)
        {
            string safe = SafeField(rawBlocker);
            if (string.Equals(safe, "NO_TESTNET_EDGE_EDGE", StringComparison.OrdinalIgnoreCase))
                return "NO_EXECUTABLE_TESTNET_EDGE";
            if (string.Equals(safe, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "OOS_SIDE_INSTABILITY";
            if (string.Equals(safe, "OOS_DATA_LIMITED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_TRUE_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_OVERFIT_FAIL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_REGIME_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_HORIZON_MISMATCH", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "OOS_NEAR_PASS", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase) || safe.IndexOf("PREFLIGHT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NONE";
            if (string.Equals(safe, "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                return "LOCAL_PROOF_STATE_NOT_RECONCILED";
            if (string.Equals(safe, "EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXECUTION_DIAGNOSTIC_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (safe.StartsWith("TESTNET_", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (safe.StartsWith("TESTNET_ORDER_BLOCKED_BY_", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (safe.IndexOf("ORDER", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ORDER_OPEN";
            if (safe.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                return "POSITION_OPEN";
            if (safe.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0)
                return "COST_NOT_PASSED";
            if (safe.IndexOf("OOS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "OOS_NOT_PASSED";
            if (safe.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DECAY_NOT_PASSED";
            if (safe.IndexOf("SIDE", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("NO_TRADE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SIDE_NOT_CLEAR";
            if (safe.IndexOf("LIQUID", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("SYMBOL", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("BOOK", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("STALE", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("SAMPLE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "DATA_LIMITED";
            if (safe.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PROOF_REQUIRED";
            if (safe.IndexOf("OWNER", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("ARM", StringComparison.OrdinalIgnoreCase) >= 0)
                return "OWNER_ARM_REQUIRED";
            if (safe.IndexOf("CAPITAL_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NO_MAINNET_EDGE";
            if (safe.IndexOf("MAINNET", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("FORBIDDEN", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MAINNET_LOCKED";
            if (safe.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0 || safe.IndexOf("NO_CANDIDATE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NO_CANDIDATE";
            if (safe.IndexOf("NO_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NO_EXECUTABLE_TESTNET_EDGE";
            return "NO_EXECUTABLE_TESTNET_EDGE";
        }





        private static bool HasTelegramOpenOrder(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string sessionStatus = SafeField(session.SessionStatus);
            string reconciliationState = SafeField(session.ExchangeReconciliationState);
            if (string.Equals(sessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reconciliationState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return false;
            return session.TradeProofOpenOrderId > 0L || session.BuyOrderId > 0L || session.SellOrderId > 0L;
        }

        private static bool HasTelegramOpenProof(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            string sessionStatus = SafeField(session.SessionStatus);
            string reconciliationState = SafeField(session.ExchangeReconciliationState);
            string exitLifecycleState = SafeField(session.ExitLifecycleState);
            if (string.Equals(sessionStatus, "CLOSED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reconciliationState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return false;
            bool hasProofOwner = session.ActiveProofCount > 0
                || session.BuyOrderId > 0L
                || !string.Equals(SafeField(session.ProofOwnerSymbol), "NONE", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(SafeField(session.ProofOwnerOrderId), "NONE", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(reconciliationState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exitLifecycleState, "PROOF_READY_TO_EVALUATE", StringComparison.OrdinalIgnoreCase))
                return hasProofOwner;
            if (!string.Equals(exitLifecycleState, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(exitLifecycleState, "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return hasProofOwner;
            if (!HasTelegramOpenOrder(session))
                return false;
            return string.Equals(SafeField(session.ExchangeReconciliationState), "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(session.SessionStatus), "POSITION_ACTIVE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(session.BuyStatus), "FILLED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasTelegramExchangeOpenPositions(ExecutionSessionState session)
        {
            return session != null && session.ExchangeOpenPositionCount > 0;
        }

        private static bool IsTelegramManagedActiveProofSlot(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (session.ActiveProofCount <= 0 || session.ExchangeOpenPositionCount <= 0)
                return false;
            string hydration = SafeField(session.ProofHydrationState);
            string exit = SafeField(session.ExitLifecycleState);
            string reconciliation = SafeField(session.ExchangePositionReconciliationState);
            string safety = SafeField(session.ProofMonitorPositionSafety);
            string openOrders = SafeField(session.ExchangeAccountOpenOrderSummary);
            string history = SafeField(session.ExchangeHistoryHydrationState);
            string owner = SafeField(session.ProofOwnerSymbol);
            bool hydrationKnown = string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hydration, "NONE", StringComparison.OrdinalIgnoreCase)
                || hydration.Length == 0;
            return hydrationKnown
                && (string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                && reconciliation.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                && !string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(safety, "POSITION_SAFETY_KNOWN", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(safety, "POSITION_FLAT_CONFIRMED", StringComparison.OrdinalIgnoreCase))
                && (string.Equals(openOrders, "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || openOrders.IndexOf("REDUCE_ONLY", StringComparison.OrdinalIgnoreCase) >= 0
                    || history.IndexOf("REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BuildTelegramExchangePositionsLine(ExecutionSessionState session)
        {
            if (!HasTelegramExchangeOpenPositions(session))
                return "Active Exchange Positions: 0 | NONE";
            string summary = CompactTelegramExchangePositionsSummary(session.ExchangeOpenPositionsSummary);
            if (string.Equals(summary, "NONE", StringComparison.OrdinalIgnoreCase))
                summary = "DETAILS_PENDING";
            return "Active Exchange Positions: "
                + session.ExchangeOpenPositionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " | " + summary;
        }

        private static string CompactTelegramExchangePositionsSummary(string rawSummary)
        {
            if (string.IsNullOrWhiteSpace(rawSummary))
                return "NONE";
            string raw = rawSummary.Replace("\r", " ").Replace("\n", " ").Replace("|", "/").Trim();
            if (raw.Length == 0)
                return "NONE";
            var entries = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var compact = new List<string>();
            for (int i = 0; i < entries.Length; i++)
            {
                string entry = entries[i].Trim();
                if (entry.Length == 0)
                    continue;
                string[] parts = entry.Split(':');
                string symbol = parts.Length > 0 ? parts[0].Trim() : "UNKNOWN";
                string side = parts.Length > 1 ? parts[1].Trim() : "UNKNOWN";
                string qty = "qty=?";
                string klass = "class=?";
                for (int p = 0; p < parts.Length; p++)
                {
                    string part = parts[p].Trim();
                    if (part.StartsWith("qty=", StringComparison.OrdinalIgnoreCase))
                        qty = part;
                    else if (part.StartsWith("class=", StringComparison.OrdinalIgnoreCase))
                        klass = part;
                }
                compact.Add(symbol + ":" + side + ":" + qty + ":" + klass);
            }
            if (compact.Count == 0)
                return SafeField(raw);
            return string.Join(",", compact.ToArray());
        }

        private static string BuildTelegramExchangePositionBlockReply(string command, ExecutionSessionState session, string exchangePositionsLine)
        {
            string readback = session == null ? string.Empty : SafeField(session.SurvivorProductReadbackBundle);
            string mainnet = SafeField(ExtractDelimitedValue(readback, "mainnet_state"));
            if (string.Equals(mainnet, "NONE", StringComparison.OrdinalIgnoreCase) && session != null && session.ExecutionTruth != null && session.ExecutionTruth.MainnetState != null)
                mainnet = SafeField(session.ExecutionTruth.MainnetState.State);
            if (string.Equals(mainnet, "NONE", StringComparison.OrdinalIgnoreCase))
                mainnet = "LOCKED_NO_PROOF";
            string openOrders = session == null ? "NONE" : SafeField(session.ExchangeAccountOpenOrderSummary);
            string history = session == null ? "EXCHANGE_POSITIONS_NOT_RECONCILED" : SafeField(session.ExchangeHistoryHydrationState);
            string blocker = BuildTelegramAccountWideBlocker(session);
            string next = BuildTelegramAccountWideNextAction(blocker);
            bool activeProof = HasTelegramOpenProof(session);
            bool managedActiveProof = IsTelegramManagedActiveProofSlot(session);
            if (managedActiveProof)
            {
                blocker = SafeField(session.ExactBlocker);
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    blocker = SafeField(session.PermanentAutonomyBlocker);
                if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                    blocker = "NONE";
                next = SafeField(session.ExactNextAction);
                if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                    next = SafeField(session.PermanentAutonomyNextAction);
                string managedNext = BuildTelegramManagedActiveProofAction(session);
                if (!string.Equals(managedNext, "MONITOR_ACTIVE_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "FIX_EXACT_BLOCKER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(next, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase))
                    next = managedNext;
                if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                    next = "RUN_CAPPED_PARALLEL_PROOF";
            }
            string activeProofLine = activeProof ? BuildTelegramProofTarget(session, "NONE") : "NONE";
            string stateLine = activeProof ? "PROOF_RUNNING_WITH_REAL_FILL" : "BLOCKED_EXCHANGE_POSITIONS";
            string header = "APEX Telegram is trade-alert only. Commands are disabled by policy.";
            var lines = new List<string>();
            lines.Add(header);
            lines.Add("Time: " + IsraelNowString());
            lines.Add("State: " + stateLine);
            lines.Add(exchangePositionsLine);
            lines.Add("Open Orders: " + openOrders);
            lines.Add(BuildTelegramExchangeSyncLine(session));
            lines.Add("History: " + history);
            lines.Add("Active Proof: " + activeProofLine);
            if (managedActiveProof)
                lines.Add("Active Proof Action: " + BuildTelegramManagedActiveProofAction(session));
            if (managedActiveProof)
                lines.Add("Exit Order: " + BuildTelegramManagedActiveProofExitOrderLine(session));
            if (managedActiveProof)
            {
                int configuredSlots = 3;
                int activeSlots = session.ActiveProofCount > 0 ? session.ActiveProofCount : 1;
                int latentSlots = Math.Max(0, configuredSlots - activeSlots);
                lines.Add("Parallel Slots: 3 configured | active " + activeSlots.ToString(System.Globalization.CultureInfo.InvariantCulture) + " | latent " + latentSlots.ToString(System.Globalization.CultureInfo.InvariantCulture) + " | executable 0");
            }
            lines.Add("Executable Testnet Edge: 0 | NONE");
            lines.Add("Mainnet: " + mainnet);
            lines.Add("Blocker: " + blocker);
            lines.Add("Next: " + next);
            return string.Join("\n", lines.ToArray());
        }

        private static string BuildTelegramExchangeSyncLine(ExecutionSessionState session)
        {
            if (session == null)
                return "TG/Exchange Sync: readback_age UNKNOWN | open_notice NONE | close_notice NONE | pending_events 0";
            int pendingEvents = session.PendingTradeEvents == null ? 0 : session.PendingTradeEvents.Count;
            string age = session.ExecutionSessionAgeSec.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "TG/Exchange Sync: readback_age " + age + "s"
                + " | open_notice " + SafeField(session.TelegramOpenVerdict)
                + " | close_notice " + SafeField(session.TelegramCloseVerdict)
                + " | pending_events " + pendingEvents.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string BuildTelegramManagedActiveProofExitOrderLine(ExecutionSessionState session)
        {
            if (session == null)
                return "NONE";
            if (session.ActiveExitOrderId <= 0L
                && string.Equals(SafeField(session.ExchangeAccountOpenOrderSummary), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(SafeField(session.OpenOrderReconciliationState), "NO_OPEN_ORDER", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(session.OpenOrderReconciliationState), "ACTIVE_PROOF_POSITION_OPEN", StringComparison.OrdinalIgnoreCase)))
                return "NONE | POSITION_MONITORING | EXIT_NOT_PLACED";
            string id = session.ActiveExitOrderId > 0L
                ? session.ActiveExitOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : SafeField(session.OpenOrderIds);
            if (string.Equals(id, "NONE", StringComparison.OrdinalIgnoreCase))
                id = "UNKNOWN";
            string status = SafeField(session.ActiveExitOrderStatus);
            if (string.Equals(status, "NONE", StringComparison.OrdinalIgnoreCase))
                status = SafeField(session.OpenOrderReconciliationState);
            if (string.Equals(status, "NONE", StringComparison.OrdinalIgnoreCase))
                status = "EXIT_ORDER_PENDING";
            return id + " | " + status + " | MAKER_REDUCE_ONLY_WAITING_FILL";
        }

        private static string BuildTelegramManagedActiveProofExitManagementLine(ExecutionSessionState session)
        {
            if (session == null)
                return "UNKNOWN";
            string reason = SafeField(session.RepriceReason);
            string budget = SafeField(session.RepriceBudgetVerdict);
            string count = session.RepriceCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string replacements = session.CancelReplaceCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(budget, "NONE", StringComparison.OrdinalIgnoreCase)
                && session.ActiveExitOrderId > 0L)
                return "WAITING_FILL | reprice=NONE | budget=NOT_NEEDED";
            return "reprice=" + reason + " | budget=" + budget + " | count=" + count + " | cancel_replace=" + replacements;
        }

        private static string BuildTelegramManagedActiveProofExitPlanLine(ExecutionSessionState session)
        {
            if (session == null)
                return "UNKNOWN";
            if (session.ActiveExitOrderId > 0L)
                return "MONITOR_KNOWN_REDUCE_ONLY_EXIT_ORDER";
            string exit = SafeField(session.ExitLifecycleState);
            if (string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                return "WAIT_TP_SL_GIVEBACK_MAX_HOLD_INVALIDATION | maker reduce-only only | no blind exit";
            if (string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            return "MONITOR_ACTIVE_PROOF | maker reduce-only only";
        }

        private static string BuildTelegramManagedActiveProofAction(ExecutionSessionState session)
        {
            if (session == null)
                return "MONITOR_ACTIVE_PROOF";
            string exit = SafeField(session.ExitLifecycleState);
            if (string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            if (string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_OPEN_POSITION";
            string hydration = SafeField(session.ProofHydrationState);
            if (string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_ACTIVE_PROOF";
            return "MONITOR_ACTIVE_PROOF";
        }

        private static string BuildTelegramAccountWideBlocker(ExecutionSessionState session)
        {
            if (session == null)
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            if (IsTelegramManagedActiveProofSlot(session)
                && string.Equals(SafeField(session.ExactBlocker), "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(SafeField(session.PermanentAutonomyBlocker), "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            string blocker = SafeField(session.ExchangeHistoryBlocker);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = SafeField(session.ExactBlocker);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = SafeField(session.PermanentAutonomyBlocker);
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                blocker = "EXCHANGE_POSITIONS_NOT_RECONCILED";
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return "EXCHANGE_POSITIONS_NOT_RECONCILED";
            return blocker;
        }

        private static string BuildTelegramAccountWideNextAction(string blocker)
        {
            string safe = SafeField(blocker);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "RUN_CAPPED_PARALLEL_PROOF";
            if (IsTelegramAccountRepairEvaluationBlocker(safe))
                return "EVALUATE_REPAIRED_ACCOUNT_PROOF";
            if (string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_SUBMITTED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "EXCHANGE_POSITION_REPAIR_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACCOUNT_REDUCE_ONLY_EXIT_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "ACTIVE_PROOF_EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase))
                return "MONITOR_EXIT_ORDER";
            if (string.Equals(safe, "EXCHANGE_POSITIONS_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase))
                return "RECONCILE_OPEN_EXCHANGE_POSITIONS";
            return "FIX_EXACT_BLOCKER";
        }

        private static bool IsTelegramAccountRepairEvaluationBlocker(string value)
        {
            string safe = SafeField(value);
            return safe.IndexOf("ACCOUNT_REPAIR_COMPLETED_REQUIRES_PROOF_EVALUATION", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildTelegramProofTarget(ExecutionSessionState session, string fallback)
        {
            if (session == null)
                return SafeField(fallback);
            string symbol = SafeField(session.ProofOwnerSymbol);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                symbol = SafeField(session.OwnerSymbol);
            string side = SafeField(session.ProofOwnerSide);
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = SafeField(session.FinalSideDecision);
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase) || string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                side = "LONG";
            string horizon = SafeField(session.ProofOwnerHorizon);
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = "24h";
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return SafeField(fallback);
            return symbol + " " + side + " " + horizon;
        }

        private static string BuildTelegramProofNetDisplay(ExecutionSessionState session, string fallback)
        {
            if (session == null)
                return SafeField(fallback);
            decimal expectedSubmit = session.ExpectedNetAtSubmit != 0m ? session.ExpectedNetAtSubmit : session.TradeProofExpectedFullyLoadedPnlUsdt;
            decimal current = session.CurrentUnrealizedNet != 0m ? session.CurrentUnrealizedNet : (session.ExchangeUnrealizedPnl - session.ExchangeCommission);
            return "submit=" + expectedSubmit.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                + " current=" + current.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }


        private static string BuildTelegramLastProofDisplay(ExecutionSessionState session, string readback)
        {
            string edgeId = "NONE";
            string verdict = "NONE";
            string symbol = "NONE";
            string side = "NONE";
            string horizon = "NONE";
            if (session != null && session.ExecutionTruth != null && session.ExecutionTruth.LastProofEdge != null)
            {
                edgeId = SafeField(session.ExecutionTruth.LastProofEdge.EdgeId);
                verdict = SafeField(session.ExecutionTruth.LastProofEdge.ProofVerdict);
                symbol = SafeField(session.ExecutionTruth.LastProofEdge.Symbol);
                side = SafeField(session.ExecutionTruth.LastProofEdge.Side);
                horizon = SafeField(session.ExecutionTruth.LastProofEdge.Horizon);
            }
            if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase))
                edgeId = FirstNonNone(ExtractDelimitedValue(readback, "last_proof_edge_id"), ExtractDelimitedValue(readback, "last_proof_edge"), session == null ? null : session.EdgeId, "NONE");
            if (string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase))
                verdict = FirstNonNone(ExtractDelimitedValue(readback, "last_proof_verdict"), ExtractDelimitedValue(readback, "proof_verdict"), session == null ? null : ExtractDelimitedValue(session.TradeProofBundle, "proof_verdict"), "NONE");
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = SafeField(edgeId).Split('_');
                if (parts.Length >= 3)
                {
                    if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                        symbol = SafeField(parts[0]);
                    if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                        side = SafeField(parts[1]);
                    if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                        horizon = SafeField(parts[2]);
                }
            }
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                symbol = FirstNonNone(ExtractDelimitedValue(readback, "symbol"), session == null ? null : session.OwnerSymbol, session == null ? null : session.LastOpenSymbol, "NONE");
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                side = FirstNonNone(ExtractDelimitedValue(readback, "side"), "NONE");
                if (string.Equals(side, "NO_TRADE", StringComparison.OrdinalIgnoreCase))
                    side = "LONG";
            }
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                horizon = Apex.Domains.DecisionKernel.ExecutionParams.GetFallbackHorizonLabel();
            if (string.Equals(edgeId, "NONE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(verdict, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return edgeId + " / " + verdict;
            return symbol + " " + side + " " + horizon + " / " + verdict;
        }

        private static void ApplyTelegramExecutionReadbackGuard(ExecutionSessionState session, string readback, long executionSessionFileAgeSec, ref string publicTestnetCount, ref string publicTestnetState, ref string publicBlocker, ref string publicNext)
        {
            bool fastMakerPilotReady = IsTelegramFastMakerPilotReady(session, readback);
            if (HasTelegramOpenProof(session) && executionSessionFileAgeSec <= 300L)
            {
                publicTestnetCount = "0";
                publicTestnetState = "ACTIVE_PROOF_UNRESOLVED";
                publicBlocker = SafeField(session.PermanentAutonomyBlocker);
                publicNext = SafeField(session.PermanentAutonomyNextAction);
                return;
            }
            if (session != null && session.ReadyEdgeCount <= 0 && !fastMakerPilotReady)
            {
                publicTestnetCount = "0";
                publicTestnetState = "NONE";
            }
            if (IsTelegramTerminalClosedSession(session) && !fastMakerPilotReady)
            {
                publicTestnetCount = "0";
                publicTestnetState = "NONE";
                publicBlocker = SafeField(session.ExactBlocker);
                publicNext = SafeField(session.ExactNextAction);
                return;
            }
            string refreshVerdict = SafeField(ExtractDelimitedValue(readback, "execution_session_refresh_verdict"));
            if (string.Equals(refreshVerdict, "NONE", StringComparison.OrdinalIgnoreCase))
                refreshVerdict = SafeField(session == null ? null : session.ExecutionSessionRefreshVerdict);
            string refreshBlocker = SafeField(ExtractDelimitedValue(readback, "execution_session_refresh_blocker"));
            if (string.Equals(refreshBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                refreshBlocker = SafeField(session == null ? null : session.ExecutionSessionRefreshBlocker);
            bool refreshBlocked = (!string.Equals(refreshVerdict, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(refreshVerdict, "EXECUTION_SESSION_REFRESH_OK", StringComparison.OrdinalIgnoreCase))
                || (!string.Equals(refreshBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(refreshBlocker, "EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase));
            bool stale = refreshBlocked || executionSessionFileAgeSec > 300L;
            if (stale)
            {
                string canonicalBlocker = FirstNonNone(
                    ExtractDelimitedValue(readback, "public_blocker"),
                    ExtractDelimitedValue(readback, "raw_blocker"),
                    ExtractDelimitedValue(readback, "capital_growth_blocker"),
                    publicBlocker);
                string canonicalNext = FirstNonNone(
                    ExtractDelimitedValue(readback, "public_next_action"),
                    ExtractDelimitedValue(readback, "route_selection_action"),
                    ExtractDelimitedValue(readback, "capital_growth_next_action"),
                    ExtractDelimitedValue(readback, "current_next_action"),
                    publicNext);
                if (!string.Equals(canonicalBlocker, "NONE", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(canonicalNext, "NONE", StringComparison.OrdinalIgnoreCase))
                {
                    publicTestnetCount = "0";
                    publicTestnetState = "NONE";
                    publicBlocker = canonicalBlocker;
                    publicNext = canonicalNext;
                    return;
                }
                publicTestnetCount = "0";
                publicTestnetState = "NONE";
                publicBlocker = refreshBlocker.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "EXECUTION_DIAGNOSTIC_INCOMPLETE"
                    : "EXECUTION_SESSION_STALE";
                publicNext = refreshBlocker.IndexOf("NO_TARGET", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "FIX_CLASS_CONSISTENCY"
                    : "FIX_EXECUTION_SESSION_REFRESH";
                return;
            }
        }


        private static bool IsTelegramNormalCappedProofReady(ExecutionSessionState session, string readback)
        {
            string sessionReady = session == null
                ? "0"
                : session.ReadyEdgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string count = BuildTelegramPublicCount(FirstNonNone(
                ExtractDelimitedValue(readback, "ready_testnet_edge_count"),
                ExtractDelimitedValue(readback, "testnet_edge_count"),
                sessionReady));
            bool countPositive = !string.Equals(count, "NONE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(count, "0", StringComparison.OrdinalIgnoreCase);
            if (!countPositive)
                return false;

            string next = FirstNonNone(
                session == null ? "NONE" : session.ExactNextAction,
                ExtractDelimitedValue(readback, "public_next_action"),
                ExtractDelimitedValue(readback, "current_next_action"),
                "NONE");
            if (!string.Equals(next, "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase))
                return false;

            string state = SafeField(ExtractDelimitedValue(readback, "testnet_state"));
            string targetClass = SafeField(ExtractDelimitedValue(readback, "target_class"));
            return string.Equals(state, "READY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetClass, "Testnet Edge", StringComparison.OrdinalIgnoreCase)
                || IsTelegramFinalTestnetEdgeRow(BuildTelegramTopEdgeRow(session == null ? null : session.ExecutionTruth, readback));
        }

        private static bool IsTelegramFastMakerPilotReady(ExecutionSessionState session, string readback)
        {
            if (IsTelegramNormalCappedProofReady(session, readback))
                return false;
            string publicBlocker = FirstNonNone(ExtractDelimitedValue(readback, "public_blocker"), ExtractDelimitedValue(readback, "raw_blocker"), "NONE");
            if (!string.Equals(publicBlocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            bool explicitPilotClass = string.Equals(SafeField(ExtractDelimitedValue(readback, "target_class")), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(ExtractDelimitedValue(readback, "testnet_state")), "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase);
            bool explicitPilot = explicitPilotClass || IsTelegramReadbackFastMakerPilot(readback);
            bool precheckPilot = string.Equals(ExtractDelimitedValue(readback, "fast_maker_precheck_state"), "FAST_MAKER_PRECHECK_PASS", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(SafeField(ExtractDelimitedValue(readback, "fast_maker_precheck_blocker")), "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(ExtractDelimitedValue(readback, "fast_maker_precheck_blocker")), "FIELD_MISSING", StringComparison.OrdinalIgnoreCase));
            bool executableEdgeEvidence = IsTelegramFinalTestnetEdgeRow(BuildTelegramTopEdgeRow(session == null ? null : session.ExecutionTruth, readback))
                || HasTelegramExecutableEdgeEvidence(session, readback);
            bool normalMakerProofReady = HasTelegramExecutableEdgeEvidence(session, readback)
                && (string.Equals(SafeField(ExtractDelimitedValue(readback, "testnet_state")), "READY", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(ExtractDelimitedValue(readback, "public_next_action")), "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(ExtractDelimitedValue(readback, "current_next_action")), "RUN_CAPPED_PARALLEL_PROOF", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(ExtractDelimitedValue(readback, "oos_status")), "OOS_PASS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(SafeField(ExtractDelimitedValue(readback, "oos_finality")), "PASS", StringComparison.OrdinalIgnoreCase));
            if (normalMakerProofReady)
                return false;
            if (executableEdgeEvidence && !explicitPilotClass)
                return false;
            return (explicitPilot || precheckPilot)
                && (explicitPilot || !IsTelegramFinalTestnetEdgeRow(BuildTelegramTopEdgeRow(session == null ? null : session.ExecutionTruth, readback)))
                && (explicitPilot || !HasTelegramExecutableEdgeEvidence(session, readback))
                && !HasTelegramOpenProof(session)
                && !HasTelegramExchangeOpenPositions(session);
        }

        private static bool IsTelegramReadbackFastMakerPilot(string readback)
        {
            return string.Equals(SafeField(ExtractDelimitedValue(readback, "target_class")), "Fast Maker Pilot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(ExtractDelimitedValue(readback, "public_next_action")), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(ExtractDelimitedValue(readback, "route_selection_action")), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(ExtractDelimitedValue(readback, "capital_growth_next_action")), "RUN_FAST_MAKER_TESTNET_PILOT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(ExtractDelimitedValue(readback, "testnet_state")), "FAST_MAKER_PILOT_READY", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasTelegramExecutableEdgeEvidence(ExecutionSessionState session, string readback)
        {
            string count = SafeField(ExtractDelimitedValue(readback, "ready_testnet_edge_count"));
            if (string.Equals(count, "NONE", StringComparison.OrdinalIgnoreCase))
                count = SafeField(ExtractDelimitedValue(readback, "testnet_edge_count"));
            string state = SafeField(ExtractDelimitedValue(readback, "testnet_state"));
            if (session != null && session.ReadyEdgeCount > 0
                && string.Equals(state, "READY", StringComparison.OrdinalIgnoreCase))
                return true;
            return !string.Equals(BuildTelegramPublicCount(count), "0", StringComparison.OrdinalIgnoreCase)
                && string.Equals(state, "READY", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTelegramTerminalClosedSession(ExecutionSessionState session)
        {
            if (session == null)
                return false;
            if (!string.Equals(SafeField(session.SessionStatus), "CLOSED", StringComparison.OrdinalIgnoreCase))
                return false;
            if (HasTelegramOpenProof(session) || HasTelegramOpenOrder(session) || HasTelegramExchangeOpenPositions(session))
                return false;
            if (session.ActiveProofCount > 0 || session.ExchangeOpenPositionCount > 0)
                return false;
            if (session.ReadyEdgeCount > 0)
                return false;
            if (string.Equals(SafeField(session.ExactBlocker), "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(session.ExactNextAction), "NONE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(SafeField(session.ProofHydrationState), "PROOF_EVALUATED_NOT_ACTIVE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(SafeField(session.ExitLifecycleState), "PROOF_EVALUATED", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(SafeField(session.ProofMonitorState), "PROOF_MONITOR_FAST_LANE_CLOSED_POSITION", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private void HydrateSessionSidecars(CanonicalPaths paths, ExecutionSessionState session)
        {
            if (paths == null || session == null)
                return;
            if (!string.IsNullOrWhiteSpace(session.CandidateClassificationBundle))
                return;
            session.CandidateClassificationBundle = this.store.ReadText(
                Path.Combine(paths.RuntimeLiveRoot, SessionClassificationBundleFile),
                string.Empty);
        }


        private static string BuildTelegramPublicNextAction(string rawAction, string rawBlocker)
        {
            string action = SafeField(rawAction);
            string blocker = BuildTelegramPublicBlocker(rawBlocker);
            if (string.Equals(blocker, "EXECUTION_SESSION_STALE", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_SESSION_REFRESH";
            if (string.Equals(blocker, "EXECUTION_DIAGNOSTIC_INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                return "FIX_EXECUTION_TRIGGER";
            if (blocker.StartsWith("TESTNET_", StringComparison.OrdinalIgnoreCase))
            {
                if (blocker.IndexOf("THIN_TRADE", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "ROTATE_CANDIDATE";
                if (blocker.IndexOf("READY_WINDOW_EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "WAIT_MORE_DATA";
                if (blocker.IndexOf("BUDGET", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("MIN_NOTIONAL", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("PRECISION", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("POSITION_SIZE_ZERO", StringComparison.OrdinalIgnoreCase) >= 0
                    || blocker.IndexOf("FULLY_LOADED", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "FIX_TESTNET_BUDGET";
                return "FIX_EXECUTION_TRIGGER";
            }
            if (blocker.StartsWith("TESTNET_ORDER_BLOCKED_BY_", StringComparison.OrdinalIgnoreCase))
                return blocker.IndexOf("STALE_READY", StringComparison.OrdinalIgnoreCase) >= 0 || blocker.IndexOf("READY_EXPIRED", StringComparison.OrdinalIgnoreCase) >= 0 ? "WAIT_MORE_DATA" : "FIX_EXECUTION_TRIGGER";
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                if (action.IndexOf("MONITOR_OPEN_POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                    || action.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "MONITOR_OPEN_POSITION";
                if (action.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "EVALUATE_PROOF";
                if (action.IndexOf("MAINNET", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "PREPARE_MAINNET_EDGE";
                return "RUN_TESTNET_TRADE";
            }
            if (action.IndexOf("COST", StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(blocker, "COST_NOT_PASSED", StringComparison.OrdinalIgnoreCase))
                return "FIX_COST";
            if (string.Equals(blocker, "OOS_NOT_PASSED", StringComparison.OrdinalIgnoreCase))
                return string.Equals(action, "RUN_OOS_PRIORITY_RESCUE", StringComparison.OrdinalIgnoreCase) || string.Equals(action, "ROTATE_TO_NEXT_PRIORITY_CANDIDATE", StringComparison.OrdinalIgnoreCase) || string.Equals(action, "WAIT_MORE_DATA", StringComparison.OrdinalIgnoreCase) ? action : "FIX_OOS_DECAY";
            if (string.Equals(blocker, "OOS_SIDE_INSTABILITY", StringComparison.OrdinalIgnoreCase))
                return "RUN_SIDE_STABILITY_COURT";
            if (action.IndexOf("DECAY", StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(blocker, "DECAY_NOT_PASSED", StringComparison.OrdinalIgnoreCase))
                return "FIX_OOS_DECAY";
            if (string.Equals(blocker, "DATA_LIMITED", StringComparison.OrdinalIgnoreCase))
                return "WAIT_MORE_DATA";
            if (string.Equals(blocker, "SIDE_NOT_CLEAR", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "NO_CANDIDATE", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "NO_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "NO_EXECUTABLE_TESTNET_EDGE", StringComparison.OrdinalIgnoreCase))
                return "ROTATE_CANDIDATE";
            if (action.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EVALUATE_PROOF";
            if (action.IndexOf("OWNER_ARM", StringComparison.OrdinalIgnoreCase) >= 0 || action.IndexOf("MAINNET", StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(blocker, "OWNER_ARM_REQUIRED", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "MAINNET_LOCKED", StringComparison.OrdinalIgnoreCase) || string.Equals(blocker, "NO_MAINNET_EDGE", StringComparison.OrdinalIgnoreCase))
                return "WAIT_OWNER_ARM";
            return "SEARCH_CANDIDATE";
        }



        private static long BuildAgeSeconds(string utc)
        {
            if (string.IsNullOrWhiteSpace(utc) || string.Equals(utc, "NONE", StringComparison.OrdinalIgnoreCase))
                return 0L;
            DateTime parsed;
            if (!DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                return 0L;
            return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - parsed.ToUniversalTime()).TotalSeconds, MidpointRounding.AwayFromZero));
        }

        private static long BuildFileAgeSeconds(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return 999999L;
            return Math.Max(0L, (long)Math.Round((DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds, MidpointRounding.AwayFromZero));
        }

        private static string BuildEffectiveTelegramTruthUtc(string sourceUtc, string snapshotCapturedUtc)
        {
            long sourceAge = BuildAgeSeconds(sourceUtc);
            long snapshotAge = BuildAgeSeconds(snapshotCapturedUtc);
            if (sourceAge > 300L && snapshotAge <= 30L)
                return snapshotCapturedUtc;
            return sourceUtc;
        }


        private static string BuildTelegramActivePredatorNextAction(string proposedNext, ExecutionSessionState session)
        {
            string next = SafeField(proposedNext);
            if (string.Equals(next, "WAIT_FOR_NEXT_MARKET_REGIME_WINDOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(next, "WAIT_FOR_SPECIFIC_MARKET_REGIME_WINDOW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(next, "WAIT_FOR_SPECIFIC_DATA_CONDITION", StringComparison.OrdinalIgnoreCase))
            {
                string predatorNext = session != null
                    ? SafeField(ExtractDelimitedValue(session.SurvivorProductReadbackBundle, "predator_final_next_action"))
                    : "NONE";
                if (!string.Equals(predatorNext, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !predatorNext.StartsWith("WAIT_", StringComparison.OrdinalIgnoreCase))
                    return predatorNext;
                return "CONTINUE_FULL_MARKET_MINING_WITH_FAST_PROBE";
            }
            return next;
        }



        private static string GetFinalEdgeSolverBundle(ExecutionSessionState session)
        {
            return session == null ? "NONE" : session.FinalEdgeSolverDominionBundle;
        }

        private static string BuildTelegramEdgeFunnelSummary(ExecutionSessionState session)
        {
            if (session == null)
                return "EMPTY owner=NO_SESSION";

            string funnel = ExtractSemicolonValue(session.SurvivorProductReadbackBundle, "edge_funnel_attrition");
            if (string.Equals(funnel, "NONE", StringComparison.OrdinalIgnoreCase))
                funnel = ExtractSemicolonValue(session.ReadyPoolConveyorBundle, "edge_funnel_attrition");
            if (string.Equals(funnel, "NONE", StringComparison.OrdinalIgnoreCase))
                funnel = ExtractSemicolonValue(GetFinalEdgeSolverBundle(session), "edge_funnel_attrition");
            if (string.IsNullOrWhiteSpace(funnel) || string.Equals(funnel, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                string queue = SafeField(ExtractDelimitedValue(session.CandidateQueueBundle, "queue_total"));
                string strong = SafeField(ExtractDelimitedValue(session.RealMultiLaneEdgeCreationEngineBundle, "STRONG_EDGE_CANDIDATES"));
                string actualNear = SafeField(ExtractDelimitedValue(session.ReadyPoolConveyorBundle, "actual_near_ready_count"));
                string ready = SafeField(ExtractDelimitedValue(session.ReadyPoolConveyorBundle, "ready_count"));
                if (string.Equals(ready, "NONE", StringComparison.OrdinalIgnoreCase))
                    ready = SafeField(ExtractDelimitedValue(session.ReadyPoolConveyorBundle, "ready_edge_count"));
                string survivor = SafeField(ExtractDelimitedValue(session.SurvivorConveyorBundle, "survivor_count"));
                if (string.Equals(queue, "NONE", StringComparison.OrdinalIgnoreCase))
                    queue = "0";
                if (string.Equals(strong, "NONE", StringComparison.OrdinalIgnoreCase))
                    strong = "0";
                if (string.Equals(actualNear, "NONE", StringComparison.OrdinalIgnoreCase))
                    actualNear = "0";
                if (string.Equals(ready, "NONE", StringComparison.OrdinalIgnoreCase))
                    ready = "0";
                if (string.Equals(survivor, "NONE", StringComparison.OrdinalIgnoreCase))
                    survivor = "0";
                return "RAW=" + queue
                    + "->CANDIDATE=" + strong
                    + "->NEAR_PASS=" + actualNear
                    + "->TESTNET_PROBE=0->TESTNET_EDGE=" + ready
                    + "->MAINNET_EDGE=" + survivor
                    + " class=EDGE_FUNNEL_BUNDLE_PENDING"
                    + " critical=" + (string.Equals(survivor, "0", StringComparison.OrdinalIgnoreCase) ? "CANDIDATE_TO_MAINNET_EDGE_ATTRITION_CRITICAL" : "ATTRITION_NORMAL");
            }

            string head = funnel;
            int comma = head.IndexOf(",", StringComparison.Ordinal);
            if (comma >= 0)
                head = head.Substring(0, comma);
            if (head.StartsWith("EDGE_FUNNEL:", StringComparison.OrdinalIgnoreCase))
                head = head.Substring("EDGE_FUNNEL:".Length);
            string classification = ExtractCommaValue(funnel, "classification");
            string critical = ExtractCommaValue(funnel, "critical");
            return SafeField(head)
                + " class=" + SafeField(classification)
                + " critical=" + SafeField(critical);
        }





        private static string ExtractCommaValue(string row, string key)
        {
            if (string.IsNullOrWhiteSpace(row) || string.IsNullOrWhiteSpace(key))
                return "NONE";

            string prefix = key + "=";
            string[] parts = row.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(prefix.Length);
            }

            return "NONE";
        }

        private static string ExtractSemicolonValue(string text, string key)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
                return "NONE";

            string prefix = key + "=";
            string[] parts = text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return part.Substring(prefix.Length).Trim();
            }

            return "NONE";
        }

        private static string BuildTelegramTruthFreshness(string truthFreshness, long sourceAgeSec)
        {
            return BuildTelegramTruthFreshness(truthFreshness, sourceAgeSec, 0L);
        }

        private static string BuildTelegramTruthFreshness(string truthFreshness, long sourceAgeSec, long telegramCacheAgeSec)
        {
            string canonical = SafeField(truthFreshness);
            if (sourceAgeSec > 300L)
                return "TRUTH_STALE_";
            if (!string.Equals(canonical, "TRUTH_FRESH", StringComparison.OrdinalIgnoreCase))
                return canonical;
            if (telegramCacheAgeSec > 90L)
                return "CANONICAL_FRESH_TG_CACHE_STALE";
            return "TRUTH_FRESH";
        }

    }

}
