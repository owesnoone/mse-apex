using System;
using Apex.Contracts;

namespace Apex.Domains.ExternalIntegration
{
    public static class TelegramViewComposer
    {
        public const string HelpText = "TELEGRAM_COMMANDS_DISABLED_BY_POLICY: APEX Telegram is trade-alert only. Commands are disabled by policy.";
        private const int RequestTimeoutMs = 8000;

        public static string ToCanonicalCommand(string command)
        {
            return string.Empty;
        }

        public static bool IsAllowedPublicCommand(string command)
        {
            return false;
        }

        public static void ApplyMinimalSnapshot(TelegramSendState state, TelegramCommandSnapshot snapshot)
        {
            if (state == null || snapshot == null)
                return;

            state.CachedStatusReply = HelpText;
            state.CachedTradeReply = HelpText;
            state.CachedEdgeReply = HelpText;
            NormalizeOwnerTruth(state);
            RetireLegacyCaches(state);
        }

        public static void ApplyObservedTruth(TelegramSendState state, MachineSnapshot snapshot)
        {
            if (state == null)
                return;

            state.LastObservedOwner = GetCurrentOwner(snapshot);
            state.LastObservedBlocker = GetCurrentBlocker(snapshot);
            state.LastObservedUtc = DateTime.UtcNow.ToString("O");
            NormalizeOwnerTruth(state);
        }

        public static string GetCurrentOwner(MachineSnapshot snapshot)
        {
            if (snapshot == null)
                return string.Empty;

            if (snapshot.ExecutionStatus != null)
            {
                string managedProofOwner = GetManagedActiveProofOwner(snapshot.ExecutionStatus);
                if (!string.IsNullOrWhiteSpace(managedProofOwner))
                    return managedProofOwner;

                if (snapshot.ExecutionStatus.ExchangeOpenPositionCount > 0)
                    return "EXCHANGE_ACCOUNT";

                string proofOwner = SafeField(snapshot.ExecutionStatus.ProofOwnerSymbol);
                if (!string.Equals(proofOwner, "NONE", StringComparison.OrdinalIgnoreCase))
                    return proofOwner;

                string proofEdge = SafeField(snapshot.ExecutionStatus.ProofOwnerEdgeId);
                if (!string.Equals(proofEdge, "NONE", StringComparison.OrdinalIgnoreCase))
                    return ExtractSymbolFromEdgeId(proofEdge);

                string ownerSymbol = SafeField(snapshot.ExecutionStatus.OwnerSymbol);
                if (!string.Equals(ownerSymbol, "NONE", StringComparison.OrdinalIgnoreCase) && HasOpenProof(snapshot.ExecutionStatus))
                    return ownerSymbol;

                return "none";
            }

            if (snapshot.OwnerVerdict != null && !string.IsNullOrWhiteSpace(snapshot.OwnerVerdict.OwnerSymbol))
                return snapshot.OwnerVerdict.OwnerSymbol;

            return "none";
        }

        private static string GetManagedActiveProofOwner(ExecutionSessionState executionStatus)
        {
            if (executionStatus == null)
                return string.Empty;
            if (executionStatus.ActiveProofCount <= 0 && executionStatus.ExchangeOpenPositionCount <= 0)
                return string.Empty;
            string reconciliation = SafeField(executionStatus.ExchangePositionReconciliationState);
            string hydration = SafeField(executionStatus.ProofHydrationState);
            string exit = SafeField(executionStatus.ExitLifecycleState);
            bool knownApexPosition = reconciliation.IndexOf("KNOWN_APEX_POSITION", StringComparison.OrdinalIgnoreCase) >= 0;
            bool activeProofState = string.Equals(hydration, "PROOF_RUNNING_WITH_REAL_FILL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "EXIT_ORDER_PENDING", StringComparison.OrdinalIgnoreCase)
                || string.Equals(exit, "POSITION_MONITORING", StringComparison.OrdinalIgnoreCase);
            if (!knownApexPosition || !activeProofState)
                return string.Empty;
            return FirstNonNone(
                executionStatus.ProofOwnerEdgeId,
                executionStatus.ActiveProofEdges,
                executionStatus.ActiveProofEdgeId,
                BuildProofOwnerEdgeId(executionStatus),
                executionStatus.ProofOwnerSymbol);
        }

        private static string BuildProofOwnerEdgeId(ExecutionSessionState executionStatus)
        {
            if (executionStatus == null)
                return string.Empty;
            string symbol = SafeField(executionStatus.ProofOwnerSymbol);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                symbol = SafeField(executionStatus.OwnerSymbol);
            if (string.Equals(symbol, "NONE", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            string side = SafeField(executionStatus.ProofOwnerSide);
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = SafeField(executionStatus.FinalSideDecision);
            if (string.Equals(side, "NONE", StringComparison.OrdinalIgnoreCase))
                side = "LONG";
            string horizon = SafeField(executionStatus.ProofOwnerHorizon);
            if (string.Equals(horizon, "NONE", StringComparison.OrdinalIgnoreCase))
                return symbol;
            return symbol + "_" + side + "_" + horizon;
        }

        public static string GetCurrentBlocker(MachineSnapshot snapshot)
        {
            if (snapshot == null)
                return string.Empty;

            if (snapshot.ExecutionStatus != null && !string.IsNullOrWhiteSpace(snapshot.ExecutionStatus.ExactBlocker))
                return snapshot.ExecutionStatus.ExactBlocker;

            if (snapshot.ServiceState != null && !string.IsNullOrWhiteSpace(snapshot.ServiceState.CurrentBlocker))
                return snapshot.ServiceState.CurrentBlocker;

            if (snapshot.OwnerVerdict != null && snapshot.OwnerVerdict.Status == "hard no-winner")
                return "NO_EXACT_OWNER";

            // NEW ARCHITECTURE MIGRATION (2026-07-25): CapitalVerdict.Status is a permanent constant
            // ("blocked", CapitalGateService.cs) since the legacy capital gate's retirement -- it no
            // longer carries live information, so a fallback branch checking it would always report
            // CAPITAL_BLOCKED regardless of real system state, which is actively misleading rather than
            // merely stale. Removed rather than kept as dead code, matching product/docs/history/plans/architecture-transition-2026-07-25.md
            // stage C. snapshot.ExecutionStatus.ExactBlocker/snapshot.ServiceState.CurrentBlocker above
            // are the real, live blocker sources and are unaffected.
            return string.Empty;
        }

        public static void NormalizeOwnerTruth(TelegramSendState state)
        {
            if (state == null)
                return;

            string active = FirstNonNone(ExtractActiveProofSymbol(state.CachedStatusReply), ExtractActiveProofSymbol(state.CachedTradeReply), ExtractActiveProofSymbol(state.CachedEdgeReply));
            if (string.IsNullOrWhiteSpace(active))
                active = FirstNonNone(ExtractExecutableTestnetSymbol(state.CachedEdgeReply), ExtractExecutableTestnetSymbol(state.CachedTradeReply), ExtractExecutableTestnetSymbol(state.CachedStatusReply));
            if (string.IsNullOrWhiteSpace(active))
                active = FirstNonNone(ExtractCurrentPilotSymbol(state.CachedStatusReply), ExtractCurrentPilotSymbol(state.CachedTradeReply), ExtractCurrentPilotSymbol(state.CachedEdgeReply));
            if (string.IsNullOrWhiteSpace(active))
                active = FirstNonNone(ExtractCandidateSymbol(state.CachedStatusReply), ExtractCandidateSymbol(state.CachedTradeReply), ExtractCandidateSymbol(state.CachedEdgeReply));
            if (string.IsNullOrWhiteSpace(active))
                active = FirstNonNone(ExtractExchangeAccountOwner(state.CachedStatusReply), ExtractExchangeAccountOwner(state.CachedTradeReply), ExtractExchangeAccountOwner(state.CachedEdgeReply));
            if (string.IsNullOrWhiteSpace(active)
                && RepliesShowNoCurrentOwner(state.CachedStatusReply, state.CachedTradeReply, state.CachedEdgeReply))
            {
                state.LastObservedOwner = "none";
                state.LastDeliveredOwner = "none";
                return;
            }
            if (string.IsNullOrWhiteSpace(active))
                return;

            state.LastObservedOwner = active;
        }

        private static bool RepliesShowNoCurrentOwner(params string[] replies)
        {
            bool sawNoProof = false;
            bool sawNoEdge = false;
            for (int i = 0; replies != null && i < replies.Length; i++)
            {
                string reply = replies[i] ?? string.Empty;
                if (reply.IndexOf("Active Proof: NONE", StringComparison.OrdinalIgnoreCase) >= 0)
                    sawNoProof = true;
                if (reply.IndexOf("Executable Testnet Edge: NONE", StringComparison.OrdinalIgnoreCase) >= 0
                    || reply.IndexOf("Executable Testnet Edge: 0 | NONE", StringComparison.OrdinalIgnoreCase) >= 0)
                    sawNoEdge = true;
                if (reply.IndexOf("Active Exchange Positions:", StringComparison.OrdinalIgnoreCase) >= 0
                    && reply.IndexOf("Active Exchange Positions: 0", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }
            return sawNoProof && sawNoEdge;
        }

        public static void RetireLegacySnapshot(TelegramCommandSnapshot snapshot)
        {
            if (snapshot == null)
                return;

            string retired = HelpText;
            snapshot.ProofReply = retired;
            snapshot.TierReply = retired;
            snapshot.WorkersReply = retired;
            snapshot.EventsReply = retired;
            snapshot.RouterReply = retired;
            snapshot.HealthReply = retired;
            snapshot.RegimeReply = retired;
            snapshot.FactoryReply = retired;
            snapshot.ShadowReply = retired;
            snapshot.QualityReply = retired;
            snapshot.WatchReplyPage1 = retired;
            snapshot.WatchReplyPage2 = retired;
            snapshot.AllReply = retired;
            snapshot.StrongReply = retired;
            snapshot.HistoryReply = retired;
            snapshot.HorizonReply = retired;
            snapshot.SetupReply = retired;
            snapshot.SidesReply = retired;
            snapshot.ValidationReply = retired;
            snapshot.DistortionReply = retired;
            snapshot.OpsReply = retired;
            snapshot.PortfolioReply = retired;
            snapshot.RiskReply = retired;
            snapshot.MainnetReply = retired;
        }

        public static void RetireLegacyCaches(TelegramSendState state)
        {
            if (state == null)
                return;

            string retired = HelpText;
            state.LastCommandReplyPreview = SanitizeOperatorReply(state.LastCommandReplyPreview);
            state.CachedStatusReply = SanitizeOperatorReply(state.CachedStatusReply);
            state.CachedTradeReply = SanitizeOperatorReply(state.CachedTradeReply);
            state.CachedEdgeReply = SanitizeOperatorReply(state.CachedEdgeReply);
            state.CachedProofReply = retired;
            state.CachedTierReply = retired;
            state.CachedWorkersReply = retired;
            state.CachedEventsReply = retired;
            state.CachedRouterReply = retired;
            state.CachedHealthReply = retired;
            state.CachedRegimeReply = retired;
            state.CachedFactoryReply = retired;
            state.CachedShadowReply = retired;
            state.CachedQualityReply = retired;
            state.CachedWatchReplyPage1 = retired;
            state.CachedWatchReplyPage2 = retired;
            state.CachedAllReply = retired;
            state.CachedStrongReply = retired;
            state.CachedHistoryReply = retired;
            state.CachedHorizonReply = retired;
            state.CachedSetupReply = retired;
            state.CachedSidesReply = retired;
            state.CachedValidationReply = retired;
            state.CachedDistortionReply = retired;
            state.CachedOpsReply = retired;
            state.CachedPortfolioReply = retired;
            state.CachedRiskReply = retired;
            state.CachedMainnetReply = retired;
            ApplyTransparencyAudit(state);
        }

        public static void ApplyTransparencyAudit(TelegramSendState state)
        {
            if (state == null)
                return;

            string status = SafeField(state.CachedStatusReply);
            string trade = SafeField(state.CachedTradeReply);
            string edge = SafeField(state.CachedEdgeReply);
            string leaked = BuildLegacyLeakVerdict(status, trade, edge, SafeField(state.LastCommandReplyPreview));
            string lastDelivered = "NONE";
            string lastDeliveredOwner = string.Empty;
            if (state.RecentDeliveredMessages != null && state.RecentDeliveredMessages.Count > 0)
            {
                var record = state.RecentDeliveredMessages[state.RecentDeliveredMessages.Count - 1];
                if (record != null && !string.IsNullOrWhiteSpace(record.Preview))
                {
                    lastDelivered = CompactAuditText(record.MessageType + ":" + record.Preview, 360);
                    lastDeliveredOwner = ExtractCurrentOwnerFromReplies(record.Preview);
                }
            }

            string currentCachedOwner = ExtractCurrentOwnerFromReplies(status, trade, edge);
            string currentCachedBlocker = ExtractCurrentBlockerFromReplies(status, trade, edge);
            string currentCachedTruth = BuildCurrentCachedTruthPreview(status, trade, edge);
            string deliveredCurrentness = BuildDeliveredCurrentness(currentCachedOwner, lastDeliveredOwner);
            if (!string.IsNullOrWhiteSpace(lastDeliveredOwner))
                state.LastDeliveredOwner = lastDeliveredOwner;
            if (!string.IsNullOrWhiteSpace(currentCachedBlocker))
                state.LastObservedBlocker = currentCachedBlocker;
            string deliveredBlocker = ExtractLineValue(lastDelivered, "Blocker:");
            if (!string.IsNullOrWhiteSpace(deliveredBlocker))
                state.LastDeliveredBlocker = deliveredBlocker;
            state.TgOutboxTransparency = "TG_OUTBOX_TRANSPARENT";
            state.TgWillSendCommands = "commands=DISABLED_BY_POLICY|trade_alerts=OPEN_CLOSE_ONLY";
            state.TgPhantomTradeGuard = "OPEN_CLOSE_REAL_EVIDENCE_ONLY|open_attempts="
                + state.TradeOpenAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|open_delivered=" + state.TradeOpenDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|close_attempts=" + state.TradeCloseAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|close_delivered=" + state.TradeCloseDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture);
            state.TgLegacyLeakVerdict = leaked;
            state.TgCurrentCachedTruthPreview = currentCachedTruth;
            state.TgLastDeliveredCurrentness = deliveredCurrentness;
            state.TgLastDeliveredPreview = PrefixDeliveredPreview(deliveredCurrentness, lastDelivered);
            state.TgCommandDeliveryAudit = BuildCommandDeliveryAudit(state);
            state.TgTradeDeliveryAudit = BuildTradeDeliveryAudit(state);
            state.TgSuppressionAudit = BuildSuppressionAudit(state);
            state.TgRealDeliveryAudit = BuildRealDeliveryAudit(state, state.TgLastDeliveredPreview);
            state.TgRecentDeliveredAudit = BuildRecentDeliveredAudit(state);
            state.TgCommandReplyFullAudit = BuildCommandReplyFullAudit(state);
            state.TgExchangeLagAudit = BuildExchangeLagAudit(state);
            state.TgMissingTradeEventAudit = BuildMissingTradeEventAudit(state, status, trade, edge, currentCachedOwner);
            ApplyMissingTradeEventHealth(state);
            state.TgOutboxTransparency = "TG_OUTBOX_TRANSPARENT|"
                + state.TgCommandDeliveryAudit + "|"
                + state.TgTradeDeliveryAudit + "|"
                + state.TgSuppressionAudit + "|"
                + state.TgExchangeLagAudit + "|"
                + state.TgMissingTradeEventAudit + "|"
                + "recent=" + CompactAuditText(SafeField(state.TgRecentDeliveredAudit), 260);
        }

        private static void ApplyMissingTradeEventHealth(TelegramSendState state)
        {
            if (state == null)
                return;
            string audit = SafeField(state.TgMissingTradeEventAudit);
            if (audit.IndexOf("MISSING_OR_STALE_TRADE_OPEN_DELIVERY", StringComparison.OrdinalIgnoreCase) < 0
                && audit.IndexOf("ACTIVE_POSITION_OWNER_UNKNOWN", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            string health = SafeField(state.tg_health_state);
            if (string.Equals(health, "TG_OK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(health, "TG_RECOVERED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(health, "TG_DEGRADED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(health, "NONE", StringComparison.OrdinalIgnoreCase))
                state.tg_health_state = "TG_DEGRADED_ACTIVE_PROOF_NOTICE_MISSING";
        }

        private static string BuildExchangeLagAudit(TelegramSendState state)
        {
            if (state == null)
                return "exchange_lag=UNKNOWN";
            long cacheAge = BuildAgeSeconds(state.TelegramCacheUpdatedUtc);
            long snapshotAge = state.SnapshotAgeSec > 0L ? state.SnapshotAgeSec : BuildAgeSeconds(state.SnapshotCapturedUtc);
            long generatedAge = BuildAgeSeconds(state.CommandGeneratedAtUtc);
            long pollAge = state.tg_poll_age_sec;
            long worstAge = MaxKnownAge(cacheAge, snapshotAge, generatedAge, pollAge);
            string verdict = worstAge <= 30L ? "EXCHANGE_TG_FRESH" : (worstAge <= 120L ? "EXCHANGE_TG_LAG_WATCH" : "EXCHANGE_TG_LAGGING");
            return "exchange_lag:cache_age_sec=" + FormatKnownAge(cacheAge)
                + ",snapshot_age_sec=" + FormatKnownAge(snapshotAge)
                + ",generated_age_sec=" + FormatKnownAge(generatedAge)
                + ",poll_age_sec=" + FormatKnownAge(pollAge)
                + ",worst_age_sec=" + FormatKnownAge(worstAge)
                + ",verdict=" + verdict;
        }

        private static string BuildMissingTradeEventAudit(TelegramSendState state, string status, string trade, string edge, string currentCachedOwner)
        {
            if (state == null)
                return "missing_trade_events=UNKNOWN";
            int activeExchangePositions = ExtractActiveExchangePositionCount(status, trade, edge);
            string exchangeOwner = ExtractFirstExchangePositionSymbol(status, trade, edge);
            string owner = FirstNonNone(currentCachedOwner, exchangeOwner, "NONE");
            if (activeExchangePositions <= 0)
                return "missing_trade_events:NO_ACTIVE_EXCHANGE_POSITION";
            if (string.Equals(owner, "EXCHANGE_ACCOUNT", StringComparison.OrdinalIgnoreCase))
                owner = exchangeOwner;
            if (string.IsNullOrWhiteSpace(owner) || string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                return "missing_trade_events:ACTIVE_POSITION_OWNER_UNKNOWN|active_positions=" + activeExchangePositions.ToString(System.Globalization.CultureInfo.InvariantCulture);

            string openUtc;
            string closeUtc;
            bool covered = HasRecentOpenWithoutLaterCloseForOwner(state, owner, out openUtc, out closeUtc);
            string verdict = covered ? "TRADE_OPEN_DELIVERY_COVERED" : "MISSING_OR_STALE_TRADE_OPEN_DELIVERY";
            return "missing_trade_events:owner=" + owner
                + ",active_positions=" + activeExchangePositions.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",last_open_utc=" + CompactAuditText(SafeField(openUtc), 48)
                + ",last_close_utc=" + CompactAuditText(SafeField(closeUtc), 48)
                + ",open_age_sec=" + FormatKnownAge(BuildAgeSeconds(openUtc))
                + ",verdict=" + verdict;
        }

        private static string BuildCommandDeliveryAudit(TelegramSendState state)
        {
            if (state == null)
                return "commands=UNKNOWN";
            long deliveredAge = BuildAgeSeconds(state.LastCommandReplyUtc);
            long effectiveAge = BuildEffectiveCommandReplyAgeSeconds(state);
            string currentness = effectiveAge < deliveredAge ? "CACHE_FRESH_NO_NEW_COMMAND_DELIVERY" : "DELIVERED_REPLY_CURRENT";
            return "commands:attempts=" + state.CommandReplyAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",delivered=" + state.CommandReplyDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",failed=" + state.CommandReplyFailed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",last=" + CompactAuditText(SafeField(state.LastCommand), 40)
                + ",reply_utc=" + CompactAuditText(SafeField(state.LastCommandReplyUtc), 48)
                + ",reply_age_sec=" + effectiveAge.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",delivered_reply_age_sec=" + deliveredAge.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",reply_currentness=" + currentness
                + ",cache_utc=" + CompactAuditText(SafeField(state.TelegramCacheUpdatedUtc), 48)
                + ",cache_age_sec=" + BuildAgeSeconds(state.TelegramCacheUpdatedUtc).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",generated_utc=" + CompactAuditText(SafeField(state.CommandGeneratedAtUtc), 48)
                + ",poll=" + CompactAuditText(SafeField(state.CommandPollVerdict), 64)
                + ",response=" + CompactAuditText(SafeField(state.TgResponseStatus), 48);
        }

        private static long BuildEffectiveCommandReplyAgeSeconds(TelegramSendState state)
        {
            if (state == null)
                return 2147483647L;
            long replyAge = BuildAgeSeconds(state.LastCommandReplyUtc);
            long generatedAge = BuildAgeSeconds(state.CommandGeneratedAtUtc);
            long cacheAge = BuildAgeSeconds(state.TelegramCacheUpdatedUtc);
            long effective = replyAge;
            if (generatedAge < effective)
                effective = generatedAge;
            if (cacheAge < effective)
                effective = cacheAge;
            return effective;
        }

        private static string BuildTradeDeliveryAudit(TelegramSendState state)
        {
            if (state == null)
                return "trades=UNKNOWN";
            TelegramTradeDeliveryIndexRecord latestHistoricalRecovery;
            TelegramTradeDeliveryIndexRecord latest = LatestCurrentTradeDeliveryIndexRecord(state, out latestHistoricalRecovery);
            string latestDelay = latest == null ? "UNKNOWN" : latest.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string latestDelayVerdict = latest == null ? "TG_TRADE_DELAY_UNKNOWN" : SafeField(BuildTelegramTradeDelayVerdict(latest.MessageType, latest.SessionId, latest.ExchangeEventAtUtc, latest.SendAttemptAtUtc, latest.DelaySeconds));
            string latestExchangeUtc = latest == null ? "NONE" : SafeField(latest.ExchangeEventAtUtc);
            string latestRuntimeUtc = latest == null ? "NONE" : SafeField(latest.RuntimeEventAtUtc);
            string latestAttemptUtc = latest == null ? "NONE" : SafeField(latest.SendAttemptAtUtc);
            string latestMessageId = latest == null ? "NONE" : SafeField(latest.DeliveredMessageId);
            string historicalRecovery = latestHistoricalRecovery == null ? "NONE" : SafeField(BuildTelegramTradeDelayVerdict(latestHistoricalRecovery.MessageType, latestHistoricalRecovery.SessionId, latestHistoricalRecovery.ExchangeEventAtUtc, latestHistoricalRecovery.SendAttemptAtUtc, latestHistoricalRecovery.DelaySeconds))
                + ":" + latestHistoricalRecovery.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "s:" + CompactAuditText(SafeField(latestHistoricalRecovery.SessionId), 32);
            return "trades:open_attempts=" + state.TradeOpenAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_delivered=" + state.TradeOpenDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_failed=" + state.TradeOpenFailed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_suppressed=" + state.TradeOpenSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_unaccounted=" + BuildUnaccountedCount(state.TradeOpenAttempts, state.TradeOpenDelivered, state.TradeOpenFailed, state.TradeOpenSuppressed).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_total=" + (state.TradeOpenAttempts + state.TradeOpenSuppressed).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",open_outcome=" + CompactAuditText(SafeField(state.LastTradeOpenOutcome), 72)
                + ",open_session=" + CompactAuditText(SafeField(state.LastTradeOpenSessionId), 48)
                + ",open_utc=" + CompactAuditText(SafeField(state.LastTradeOpenDeliveredUtc), 48)
                + ",close_attempts=" + state.TradeCloseAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_delivered=" + state.TradeCloseDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_failed=" + state.TradeCloseFailed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_suppressed=" + state.TradeCloseSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_unaccounted=" + BuildUnaccountedCount(state.TradeCloseAttempts, state.TradeCloseDelivered, state.TradeCloseFailed, state.TradeCloseSuppressed).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_total=" + (state.TradeCloseAttempts + state.TradeCloseSuppressed).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",close_outcome=" + CompactAuditText(SafeField(state.LastTradeCloseOutcome), 72)
                + ",close_session=" + CompactAuditText(SafeField(state.LastTradeCloseSessionId), 48)
                + ",close_utc=" + CompactAuditText(SafeField(state.LastTradeCloseDeliveredUtc), 48)
                + ",exchange_event_utc=" + CompactAuditText(latestExchangeUtc, 48)
                + ",runtime_event_utc=" + CompactAuditText(latestRuntimeUtc, 48)
                + ",send_attempt_utc=" + CompactAuditText(latestAttemptUtc, 48)
                + ",delivered_message_id=" + CompactAuditText(latestMessageId, 32)
                + ",delay_seconds=" + latestDelay
                + ",delay_verdict=" + latestDelayVerdict
                + ",historical_recovery=" + CompactAuditText(historicalRecovery, 72);
        }

        private static TelegramTradeDeliveryIndexRecord LatestCurrentTradeDeliveryIndexRecord(TelegramSendState state, out TelegramTradeDeliveryIndexRecord latestHistoricalRecovery)
        {
            latestHistoricalRecovery = null;
            if (state == null || state.TradeDeliveryIndex == null || state.TradeDeliveryIndex.Count <= 0)
                return null;
            for (int i = state.TradeDeliveryIndex.Count - 1; i >= 0; i--)
            {
                var record = state.TradeDeliveryIndex[i];
                if (record == null)
                    continue;
                if (IsHistoricalRecoveredTradeDelayRecord(record))
                {
                    if (latestHistoricalRecovery == null)
                        latestHistoricalRecovery = record;
                    continue;
                }
                return record;
            }
            return null;
        }

        private static string BuildTelegramTradeDelayVerdict(string messageType, string sessionId, string exchangeEventAtUtc, string sendAttemptAtUtc, long delaySeconds)
        {
            if (delaySeconds < 0L)
                return "TG_TRADE_DELAY_UNKNOWN";
            if (IsHistoricalRecoveredTradeDelayRecord(messageType, sessionId, exchangeEventAtUtc, sendAttemptAtUtc, delaySeconds))
                return "TG_TRADE_DELAY_HISTORICAL_RECOVERY";
            if (delaySeconds <= 30L)
                return "TG_TRADE_DELAY_OK";
            if (delaySeconds <= 120L)
                return "TG_TRADE_DELAY_WATCH";
            return "TG_TRADE_DELAYED";
        }

        private static bool IsHistoricalRecoveredTradeDelayRecord(TelegramTradeDeliveryIndexRecord record)
        {
            if (record == null)
                return false;
            return IsHistoricalRecoveredTradeDelayRecord(record.MessageType, record.SessionId, record.ExchangeEventAtUtc, record.SendAttemptAtUtc, record.DelaySeconds);
        }

        private static bool IsHistoricalRecoveredTradeDelayRecord(string messageType, string sessionId, string exchangeEventAtUtc, string sendAttemptAtUtc, long delaySeconds)
        {
            if (!string.Equals(string.IsNullOrWhiteSpace(messageType) ? "UNKNOWN" : messageType.Trim(), "TRADE_CLOSE", StringComparison.OrdinalIgnoreCase))
                return false;
            if (delaySeconds <= 120L)
                return false;
            string safeSession = string.IsNullOrWhiteSpace(sessionId) ? "NONE" : sessionId.Trim();
            if (safeSession.StartsWith("RECOVERED-", StringComparison.OrdinalIgnoreCase))
                return true;
            long attemptLag = BuildTelegramTradeAttemptLagSeconds(exchangeEventAtUtc, sendAttemptAtUtc);
            return attemptLag > 600L;
        }

        private static long BuildTelegramTradeAttemptLagSeconds(string exchangeEventAtUtc, string sendAttemptAtUtc)
        {
            if (string.IsNullOrWhiteSpace(exchangeEventAtUtc) || string.Equals(exchangeEventAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                return -1L;
            if (string.IsNullOrWhiteSpace(sendAttemptAtUtc) || string.Equals(sendAttemptAtUtc, "NONE", StringComparison.OrdinalIgnoreCase))
                return -1L;
            DateTime exchangeEvent;
            DateTime sendAttempt;
            if (!DateTime.TryParse(exchangeEventAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out exchangeEvent))
                return -1L;
            if (!DateTime.TryParse(sendAttemptAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out sendAttempt))
                return -1L;
            long seconds = Convert.ToInt64(Math.Round((sendAttempt.ToUniversalTime() - exchangeEvent.ToUniversalTime()).TotalSeconds, 0));
            return seconds < 0L ? 0L : seconds;
        }

        private static int BuildUnaccountedCount(int attempts, int delivered, int failed, int suppressed)
        {
            int unaccounted = attempts - delivered - failed - suppressed;
            return unaccounted > 0 ? unaccounted : 0;
        }

        private static string BuildSuppressionAudit(TelegramSendState state)
        {
            if (state == null)
                return "suppression=UNKNOWN";
            string open = SafeField(state.LastTradeOpenOutcome);
            string close = SafeField(state.LastTradeCloseOutcome);
            string send = SafeField(state.TelegramSendVerdict);
            string reason = "NONE";
            if (open.IndexOf("SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0)
                reason = "OPEN:" + open;
            if (close.IndexOf("SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0)
                reason = string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase) ? "CLOSE:" + close : reason + ",CLOSE:" + close;
            if (send.IndexOf("SUPPRESSED", StringComparison.OrdinalIgnoreCase) >= 0)
                reason = string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase) ? "SEND:" + send : reason + ",SEND:" + send;
            if (send.IndexOf("DISABLED", StringComparison.OrdinalIgnoreCase) >= 0)
                reason = string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase) ? "SEND_DISABLED" : reason + ",SEND_DISABLED";
            if (state.TradeOpenSuppressed > 0 || state.TradeCloseSuppressed > 0)
            {
                string counters = "open=" + state.TradeOpenSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",close=" + state.TradeCloseSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",recovered_close=" + state.RecoveredCloseSuppressed.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",last_open=" + CompactAuditText(SafeField(state.LastTradeOpenSuppressionReason), 48)
                    + ",last_close=" + CompactAuditText(SafeField(state.LastTradeCloseSuppressionReason), 48)
                    + ",last_recovered=" + CompactAuditText(SafeField(state.LastRecoveredCloseAudit), 80);
                reason = string.Equals(reason, "NONE", StringComparison.OrdinalIgnoreCase) ? counters : reason + "," + counters;
            }
            return "suppression:" + CompactAuditText(reason, 220);
        }

        private static string BuildRealDeliveryAudit(TelegramSendState state, string lastDelivered)
        {
            if (state == null)
                return "real_delivery=UNKNOWN";
            int recentCount = state.RecentDeliveredMessages == null ? 0 : state.RecentDeliveredMessages.Count;
            return "real_delivery:machine_total_sent=" + state.TotalSent.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",command_delivered=" + state.CommandReplyDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",trade_open_delivered=" + state.TradeOpenDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",trade_close_delivered=" + state.TradeCloseDelivered.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",recent_count=" + recentCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",last_sent=" + CompactAuditText(SafeField(state.TelegramLastSendUtc), 48)
                + ",last_command_reply=" + CompactAuditText(SafeField(state.LastCommandReplyUtc), 48)
                + ",last_open=" + CompactAuditText(SafeField(state.LastTradeOpenDeliveredUtc), 48)
                + ",last_close=" + CompactAuditText(SafeField(state.LastTradeCloseDeliveredUtc), 48)
                + ",current_cached=" + CompactAuditText(SafeField(state.TgCurrentCachedTruthPreview), 120)
                + ",delivered_currentness=" + CompactAuditText(SafeField(state.TgLastDeliveredCurrentness), 80)
                + ",recent=" + CompactAuditText(lastDelivered, 180);
        }

        private static string BuildRecentDeliveredAudit(TelegramSendState state)
        {
            if (state == null || state.RecentDeliveredMessages == null || state.RecentDeliveredMessages.Count == 0)
                return "recent_delivered:NONE";
            var parts = new System.Collections.Generic.List<string>();
            int start = Math.Max(0, state.RecentDeliveredMessages.Count - 12);
            for (int i = start; i < state.RecentDeliveredMessages.Count; i++)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                string preview = SafeField(record.Preview).Replace("\n", " | ");
                parts.Add(CompactAuditText(SafeField(record.DeliveredAtUtc), 24)
                    + ":" + CompactAuditText(SafeField(record.MessageType), 18)
                    + ":" + CompactAuditText(SafeField(record.SessionId), 32)
                    + ":" + CompactAuditText(SafeField(record.Outcome), 16)
                    + ":" + CompactAuditText(preview, 140));
            }
            return "recent_delivered:" + string.Join(" || ", parts.ToArray());
        }

        private static string BuildCommandReplyFullAudit(TelegramSendState state)
        {
            if (state == null)
                return "command_replies=UNKNOWN";
            return "command_replies:"
                + "status=" + CompactAuditText(SafeField(state.CachedStatusReply).Replace("\n", " | "), 420)
                + "||trade=" + CompactAuditText(SafeField(state.CachedTradeReply).Replace("\n", " | "), 420)
                + "||edge=" + CompactAuditText(SafeField(state.CachedEdgeReply).Replace("\n", " | "), 420)
                + "||help=" + CompactAuditText(SafeField(state.CachedProofReply).Replace("\n", " | "), 120);
        }

        private static bool HasRecentOpenWithoutLaterCloseForOwner(TelegramSendState state, string owner, out string openUtc, out string closeUtc)
        {
            openUtc = "NONE";
            closeUtc = "NONE";
            if (state == null || state.RecentDeliveredMessages == null)
                return false;
            string safeOwner = SafeField(owner).ToUpperInvariant();
            DateTime latestOpen = DateTime.MinValue;
            DateTime latestClose = DateTime.MinValue;
            for (int i = 0; i < state.RecentDeliveredMessages.Count; i++)
            {
                var record = state.RecentDeliveredMessages[i];
                if (record == null)
                    continue;
                string recordSymbol = ExtractDeliveredRecordSymbol(record);
                if (!string.Equals(recordSymbol, safeOwner, StringComparison.OrdinalIgnoreCase))
                    continue;
                DateTime deliveredAt;
                if (!DateTime.TryParse(record.DeliveredAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out deliveredAt))
                    continue;
                string type = SafeField(record.MessageType);
                if (type.IndexOf("TRADE_OPEN", StringComparison.OrdinalIgnoreCase) >= 0 && deliveredAt > latestOpen)
                {
                    latestOpen = deliveredAt;
                    openUtc = record.DeliveredAtUtc;
                }
                if (type.IndexOf("TRADE_CLOSE", StringComparison.OrdinalIgnoreCase) >= 0 && deliveredAt > latestClose)
                {
                    latestClose = deliveredAt;
                    closeUtc = record.DeliveredAtUtc;
                }
            }
            return latestOpen != DateTime.MinValue && (latestClose == DateTime.MinValue || latestOpen >= latestClose);
        }

        private static string ExtractDeliveredRecordSymbol(TelegramDeliveredMessageRecord record)
        {
            if (record == null)
                return string.Empty;
            string session = SafeField(record.SessionId);
            int colon = session.LastIndexOf(':');
            if (colon >= 0 && colon + 1 < session.Length)
            {
                string fromSession = session.Substring(colon + 1).Trim().ToUpperInvariant();
                if (fromSession.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                    return fromSession;
            }
            return ExtractTradeNoticeSymbol(SafeField(record.Preview)).ToUpperInvariant();
        }

        private static string BuildCurrentCachedTruthPreview(string status, string trade, string edge)
        {
            string owner = ExtractCurrentOwnerFromReplies(status, trade, edge);
            string blocker = ExtractCurrentBlockerFromReplies(status, trade, edge);
            string next = ExtractCurrentNextActionFromReplies(status, trade, edge);
            if (string.IsNullOrWhiteSpace(owner))
                owner = "NONE";
            if (string.IsNullOrWhiteSpace(blocker))
                blocker = "NONE";
            if (string.IsNullOrWhiteSpace(next))
                next = "NONE";
            return CompactAuditText("current_cached_owner=" + owner + "|blocker=" + blocker + "|next=" + next, 180);
        }

        private static string ExtractCurrentBlockerFromReplies(string status, string trade, string edge)
        {
            string blocker = FirstNonNone(
                ExtractLineValue(status, "Blocker:"),
                ExtractLineValue(trade, "Blocker:"),
                ExtractLineValue(edge, "Blocker:"));
            if (string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return blocker;
        }

        private static string ExtractCurrentNextActionFromReplies(string status, string trade, string edge)
        {
            string next = FirstNonNone(
                ExtractLineValue(status, "Next:"),
                ExtractLineValue(trade, "Next:"),
                ExtractLineValue(edge, "Next:"));
            if (string.Equals(next, "NONE", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return next;
        }

        private static string BuildDeliveredCurrentness(string currentCachedOwner, string lastDeliveredOwner)
        {
            string current = SafeField(currentCachedOwner);
            string delivered = SafeField(lastDeliveredOwner);
            if (string.IsNullOrWhiteSpace(delivered) || string.Equals(delivered, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NO_REAL_DELIVERY_HISTORY";
            if (string.IsNullOrWhiteSpace(current) || string.Equals(current, "NONE", StringComparison.OrdinalIgnoreCase))
                return "LAST_DELIVERED_HISTORICAL_CURRENT_NONE";
            if (string.Equals(current, delivered, StringComparison.OrdinalIgnoreCase))
                return "LAST_DELIVERED_MATCHES_CURRENT";
            return "LAST_DELIVERED_HISTORICAL_NOT_CURRENT:delivered=" + delivered + ",current=" + current;
        }

        private static string PrefixDeliveredPreview(string deliveredCurrentness, string lastDelivered)
        {
            string verdict = SafeField(deliveredCurrentness);
            string preview = SafeField(lastDelivered);
            if (verdict.IndexOf("HISTORICAL", StringComparison.OrdinalIgnoreCase) >= 0)
                return CompactAuditText(verdict + "|" + preview, 360);
            return preview;
        }

        private static string ExtractCurrentOwnerFromReplies(params string[] replies)
        {
            string active = FirstNonNone(
                ExtractActiveProofSymbol(replies != null && replies.Length > 0 ? replies[0] : string.Empty),
                ExtractActiveProofSymbol(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractActiveProofSymbol(replies != null && replies.Length > 2 ? replies[2] : string.Empty));
            if (!string.IsNullOrWhiteSpace(active))
                return active;
            active = FirstNonNone(
                ExtractExecutableTestnetSymbol(replies != null && replies.Length > 2 ? replies[2] : string.Empty),
                ExtractExecutableTestnetSymbol(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractExecutableTestnetSymbol(replies != null && replies.Length > 0 ? replies[0] : string.Empty));
            if (!string.IsNullOrWhiteSpace(active))
                return active;
            active = FirstNonNone(
                ExtractCurrentPilotSymbol(replies != null && replies.Length > 0 ? replies[0] : string.Empty),
                ExtractCurrentPilotSymbol(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractCurrentPilotSymbol(replies != null && replies.Length > 2 ? replies[2] : string.Empty));
            if (!string.IsNullOrWhiteSpace(active))
                return active;
            active = FirstNonNone(
                ExtractCandidateSymbol(replies != null && replies.Length > 0 ? replies[0] : string.Empty),
                ExtractCandidateSymbol(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractCandidateSymbol(replies != null && replies.Length > 2 ? replies[2] : string.Empty));
            if (!string.IsNullOrWhiteSpace(active))
                return active;
            active = FirstNonNone(
                ExtractTradeNoticeSymbol(replies != null && replies.Length > 0 ? replies[0] : string.Empty),
                ExtractTradeNoticeSymbol(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractTradeNoticeSymbol(replies != null && replies.Length > 2 ? replies[2] : string.Empty));
            if (!string.IsNullOrWhiteSpace(active))
                return active;
            return FirstNonNone(
                ExtractExchangeAccountOwner(replies != null && replies.Length > 0 ? replies[0] : string.Empty),
                ExtractExchangeAccountOwner(replies != null && replies.Length > 1 ? replies[1] : string.Empty),
                ExtractExchangeAccountOwner(replies != null && replies.Length > 2 ? replies[2] : string.Empty));
        }

        private static string ExtractTradeNoticeSymbol(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            string normalized = text.Replace("\r", string.Empty);
            string[] lines = normalized.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
                return string.Empty;
            string header = lines[0].Trim();
            bool tradeNotice = header.IndexOf("TRADE OPEN", StringComparison.OrdinalIgnoreCase) >= 0
                || header.IndexOf("TRADE CLOSE", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(header, "OPEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(header, "CLOSE", StringComparison.OrdinalIgnoreCase)
                || header.EndsWith(" OPEN", StringComparison.OrdinalIgnoreCase)
                || header.EndsWith(" CLOSE", StringComparison.OrdinalIgnoreCase);
            if (!tradeNotice)
                return string.Empty;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                string[] parts = line.Split(new[] { ' ', '|', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string symbol = parts[p].Trim().Trim(':', ',', ';').ToUpperInvariant();
                    if (symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                        return symbol;
                }
            }
            return string.Empty;
        }

        private static string ExtractLineValue(string text, string marker)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(marker))
                return string.Empty;
            int start = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return string.Empty;
            start += marker.Length;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                start++;
            int end = text.IndexOf('\n', start);
            if (end < 0)
                end = text.Length;
            string value = text.Substring(start, end - start).Trim();
            int pipe = value.IndexOf('|');
            if (pipe >= 0)
                value = value.Substring(0, pipe).Trim();
            return value;
        }

        private static string BuildLegacyLeakVerdict(params string[] replies)
        {
            string[] forbidden = new[] { "", "MicroTarget", "cost_gross", "Strong", "Survivor", "NO_TESTNET_EDGE" };
            var hits = new System.Collections.Generic.List<string>();
            for (int r = 0; replies != null && r < replies.Length; r++)
            {
                string reply = replies[r] ?? string.Empty;
                for (int i = 0; i < forbidden.Length; i++)
                {
                    if (reply.IndexOf(forbidden[i], StringComparison.OrdinalIgnoreCase) >= 0
                        && !ContainsAuditToken(hits, forbidden[i]))
                        hits.Add(forbidden[i]);
                }
            }
            if (hits.Count == 0)
                return "NO_PUBLIC_LEGACY_LEAK";
            return "PUBLIC_LEGACY_LEAK_BLOCKED:" + string.Join(",", hits.ToArray());
        }

        private static bool ContainsAuditToken(System.Collections.Generic.List<string> values, string token)
        {
            if (values == null)
                return false;
            for (int i = 0; i < values.Count; i++)
            {
                if (string.Equals(values[i], token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string CompactAuditText(string value, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "NONE";
            string compact = value.Replace("\r", string.Empty).Replace("\n", " | ").Trim();
            if (compact.Length > maxLen)
                compact = compact.Substring(0, maxLen);
            return SanitizeOperatorReply(compact);
        }

        public static string SanitizeOperatorReply(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return reply;
            string owner = OperatorReplyBlockerOwner(reply);
            reply = reply.Replace("no=NONE", "no=" + owner);
            reply = reply.Replace("NoReady: NONE", "NoReady: " + owner);
            reply = reply.Replace("no_survivor=NONE", "no_survivor=" + owner);
            reply = reply.Replace("weak=NONE", "weak=" + owner);
            reply = reply.Replace("RUNTIME_SOURCE_STALE", "STALE_OWNER=RUNTIME_SOURCE_AGE_GT_300S");
            reply = reply.Replace("TRUTH_STALE_", "STALE_OWNER=TRUTH_AGE_GT_300S");
            reply = reply.Replace("RUNTIME_SNAPSHOT_STALE", "STALE_OWNER=RUNTIME_SNAPSHOT_AGE_GT_300S");
            reply = reply.Replace("SNAPSHOT_STALE", "STALE_OWNER=SNAPSHOT_AGE_GT_300S");
            reply = reply.Replace("TELEGRAM_CACHE_STALE", "STALE_OWNER=TELEGRAM_CACHE_AGE_GT_90S");
            return SanitizeOperatorPublicVocabulary(reply);
        }

        public static string SanitizeOperatorPublicVocabulary(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return reply;
            reply = reply.Replace("MICRO", "Testnet Edge Gate");
            reply = reply.Replace("NORMAL", "Testnet Edge Gate");
            reply = reply.Replace("CAPITAL_BLOCKED_NO_SURVIVOR", "NO_EXECUTABLE_TESTNET_EDGE");
            reply = reply.Replace("FIX_SPEED_EXACT_OWNER", "FIX_COST_FACTORY");
            reply = reply.Replace("FULL_SURVIVOR", "Candidate");
            reply = reply.Replace("SURVIVOR", "CANDIDATE");
            reply = reply.Replace("MICRO", "TESTNET_EDGE");
            reply = reply.Replace("SMALL", "CANDIDATE");
            reply = reply.Replace("STRONG", "CANDIDATE");
            reply = reply.Replace("TrueStrong", "Candidate");
            reply = reply.Replace("StrongNear", "CandidateNear");
            reply = reply.Replace("TopReady", "TopEdge");
            reply = reply.Replace("TopMicro", "TopTestnet");
            reply = reply.Replace("MicroTarget", "TestnetEdgeTarget");
            // reply = reply.Replace("", "Testnet Edge Gate");
            reply = reply.Replace("Survivor", "Candidate");
            reply = reply.Replace("survivor", "candidate");
            reply = reply.Replace("Strong", "Candidate");
            reply = reply.Replace("strong", "candidate");
            reply = reply.Replace("Small", "Candidate");
            reply = reply.Replace("small", "candidate");
            reply = reply.Replace("Micro", "Testnet Edge");
            reply = reply.Replace("micro", "testnet edge");
            reply = reply.Replace("Portfolio", "Allocation");
            reply = reply.Replace("portfolio", "allocation");
            reply = reply.Replace("NO_TESTNET_EDGE_READY", "NO_EXECUTABLE_TESTNET_EDGE");
            reply = reply.Replace("NO_TESTNET_EDGE_EDGE", "NO_EXECUTABLE_TESTNET_EDGE");
            reply = reply.Replace("NO_TESTNET_EDGE", "NO_EXECUTABLE_TESTNET_EDGE");
            reply = reply.Replace("OOS_SIDE_INSTABILITY OOS_SIDE_INSTABILITY", "OOS_SIDE_INSTABILITY");
            return reply;
        }

        public static void ApplyTelegramWatchdogState(TelegramSendState state)
        {
            if (state == null)
                return;
            long pollAge = BuildAgeSeconds(state.LastCommandPolledUtc);
            long replyAge = BuildAgeSeconds(state.LastCommandReplyUtc);
            long generatedAge = BuildAgeSeconds(state.CommandGeneratedAtUtc);
            if (generatedAge < replyAge)
                replyAge = generatedAge;
            NormalizeRecoveredTelegramTransientError(state, pollAge);
            state.tg_poll_age_sec = pollAge;
            state.tg_reply_age_sec = replyAge;
            state.tg_last_error = string.IsNullOrWhiteSpace(state.TelegramLastError) ? "NONE" : state.TelegramLastError;
            state.tg_queue_depth = state.TgQueueDepth;
            state.TelegramQueueDepth = state.TgQueueDepth;
            state.tg_exact_owner = BuildTelegramExactOwner(state, pollAge, replyAge);
            state.tg_next_action = BuildTelegramWatchdogNextAction(state.tg_exact_owner);
            state.tg_health_state = BuildTelegramHealthState(state);
            bool needsSelfHeal = string.Equals(state.tg_health_state, "TG_POLL_STUCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.tg_health_state, "TG_SEND_STUCK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.tg_health_state, "TG_API_BLOCKED", StringComparison.OrdinalIgnoreCase);
            if (needsSelfHeal && (string.IsNullOrWhiteSpace(state.tg_last_self_heal_utc) || BuildAgeSeconds(state.tg_last_self_heal_utc) > 120L))
            {
                state.tg_health_state = "TG_SELF_HEALING";
                state.tg_worker_restart_count++;
                state.tg_last_self_heal_utc = DateTime.UtcNow.ToString("O");
                if (string.Equals(state.tg_exact_owner, "TG_UPDATE_OFFSET_STUCK", StringComparison.OrdinalIgnoreCase) && state.TgQueueDepth > 0)
                    state.LastCommandUpdateId = Math.Max(0, state.LastCommandUpdateId);
            }
            if (!needsSelfHeal && state.tg_worker_restart_count > 0 && string.Equals(state.tg_exact_owner, "NONE", StringComparison.OrdinalIgnoreCase))
                state.tg_health_state = "TG_RECOVERED";
        }

        public static string BuildTelegramHealthState(TelegramSendState state)
        {
            string owner = state == null ? "TG_UNKNOWN_OWNER" : SafeField(state.tg_exact_owner);
            if (string.Equals(owner, "NONE", StringComparison.OrdinalIgnoreCase))
                return "TG_OK";
            if (string.Equals(owner, "TG_POLL_LOOP_DEAD", StringComparison.OrdinalIgnoreCase) || string.Equals(owner, "TG_UPDATE_OFFSET_STUCK", StringComparison.OrdinalIgnoreCase))
                return "TG_POLL_STUCK";
            if (string.Equals(owner, "TG_SEND_LOOP_DEAD", StringComparison.OrdinalIgnoreCase) || string.Equals(owner, "TG_QUEUE_STUCK", StringComparison.OrdinalIgnoreCase))
                return "TG_SEND_STUCK";
            if (string.Equals(owner, "TG_BOT_API_TIMEOUT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "TG_SERVICE_CONTEXT_DNS_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "TG_SERVICE_ROUTE_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "TG_TOKEN_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, "TG_CHAT_ID_INVALID", StringComparison.OrdinalIgnoreCase))
                return "TG_API_BLOCKED";
            if (string.Equals(owner, "TG_SNAPSHOT_STALE", StringComparison.OrdinalIgnoreCase))
                return "TG_DEGRADED";
            return "TG_FAILED_EXACT_OWNER";
        }

        public static string BuildTelegramWatchdogNextAction(string owner)
        {
            string safe = SafeField(owner);
            if (string.Equals(safe, "NONE", StringComparison.OrdinalIgnoreCase))
                return "NONE";
            if (string.Equals(safe, "TG_POLL_LOOP_DEAD", StringComparison.OrdinalIgnoreCase) || string.Equals(safe, "TG_UPDATE_OFFSET_STUCK", StringComparison.OrdinalIgnoreCase) || string.Equals(safe, "TG_COMMAND_ROUTER_BROKEN", StringComparison.OrdinalIgnoreCase))
                return "FIX_TG_COMMAND_LOOP";
            if (string.Equals(safe, "TG_SEND_LOOP_DEAD", StringComparison.OrdinalIgnoreCase) || string.Equals(safe, "TG_QUEUE_STUCK", StringComparison.OrdinalIgnoreCase))
                return "FIX_TG_SEND_LOOP";
            if (string.Equals(safe, "TG_BOT_API_TIMEOUT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TG_SERVICE_CONTEXT_DNS_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TG_SERVICE_ROUTE_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TG_TOKEN_INVALID", StringComparison.OrdinalIgnoreCase)
                || string.Equals(safe, "TG_CHAT_ID_INVALID", StringComparison.OrdinalIgnoreCase))
                return "FIX_TG_SEND_LOOP";
            if (string.Equals(safe, "TG_SNAPSHOT_STALE", StringComparison.OrdinalIgnoreCase))
                return "FIX_TG_COMMAND_LOOP";
            return "FIX_TG_COMMAND_LOOP";
        }

        private static bool HasOpenProof(ExecutionSessionState executionStatus)
        {
            string activeCount = executionStatus.ActiveProofCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(activeCount, "0", StringComparison.OrdinalIgnoreCase) && !string.Equals(activeCount, "NONE", StringComparison.OrdinalIgnoreCase))
                return true;

            string sessionState = SafeField(executionStatus.SessionStatus);
            return sessionState.IndexOf("PROOF", StringComparison.OrdinalIgnoreCase) >= 0
                || sessionState.IndexOf("POSITION", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(SafeField(executionStatus.ProofHydrationState), "LOCAL_PROOF_STATE_NOT_RECONCILED", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractSymbolFromEdgeId(string edgeId)
        {
            string value = SafeField(edgeId);
            int idx = value.IndexOf('_');
            return idx > 0 ? value.Substring(0, idx) : value;
        }

        private static string ExtractActiveProofSymbol(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            const string marker = "Active Proof:";
            int start = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return string.Empty;
            start += marker.Length;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                start++;
            int end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
                end++;
            return end > start ? text.Substring(start, end - start).Trim() : string.Empty;
        }

        private static string ExtractExchangeAccountOwner(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            if (text.IndexOf("Active Exchange Positions:", StringComparison.OrdinalIgnoreCase) >= 0)
                return "EXCHANGE_ACCOUNT";
            return string.Empty;
        }

        private static int ExtractActiveExchangePositionCount(params string[] replies)
        {
            string line = ExtractFirstLineContaining("Active Exchange Positions:", replies);
            if (string.IsNullOrWhiteSpace(line))
                return 0;
            const string marker = "Active Exchange Positions:";
            int start = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return 0;
            start += marker.Length;
            while (start < line.Length && char.IsWhiteSpace(line[start]))
                start++;
            int end = start;
            while (end < line.Length && char.IsDigit(line[end]))
                end++;
            int count;
            if (end <= start || !int.TryParse(line.Substring(start, end - start), out count))
                return 0;
            return count;
        }

        private static string ExtractFirstExchangePositionSymbol(params string[] replies)
        {
            string line = ExtractFirstLineContaining("Active Exchange Positions:", replies);
            if (string.IsNullOrWhiteSpace(line))
                return string.Empty;
            int pipe = line.IndexOf('|');
            if (pipe < 0 || pipe + 1 >= line.Length)
                return string.Empty;
            string rest = line.Substring(pipe + 1).Trim();
            string[] entries = rest.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length == 0)
                return string.Empty;
            string[] parts = entries[0].Trim().Split(':');
            if (parts.Length == 0)
                return string.Empty;
            string symbol = parts[0].Trim().ToUpperInvariant();
            return symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase) ? symbol : string.Empty;
        }

        private static string ExtractFirstLineContaining(string marker, params string[] replies)
        {
            if (replies == null || string.IsNullOrWhiteSpace(marker))
                return string.Empty;
            for (int i = 0; i < replies.Length; i++)
            {
                string text = replies[i];
                if (string.IsNullOrWhiteSpace(text))
                    continue;
                string normalized = text.Replace("\r", string.Empty);
                string[] lines = normalized.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int j = 0; j < lines.Length; j++)
                {
                    if (lines[j].IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                        return lines[j].Trim();
                }
            }
            return string.Empty;
        }

        private static string ExtractCurrentPilotSymbol(string text)
        {
            string value = ExtractSymbolFromLineMarker(text, "Current Pilot:");
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return value;
        }

        private static string ExtractCandidateSymbol(string text)
        {
            string value = FirstNonNone(
                ExtractSymbolFromLineMarker(text, "Candidate:"),
                ExtractSymbolFromLineMarker(text, "Target:"));
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return value;
        }

        private static string ExtractSymbolFromLineMarker(string text, string marker)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(marker))
                return string.Empty;
            int start = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return string.Empty;
            start += marker.Length;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                start++;
            int end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '|')
                end++;
            if (end <= start)
                return string.Empty;
            string value = text.Substring(start, end - start).Trim().ToUpperInvariant();
            if (!value.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return value;
        }

        private static string ExtractExecutableTestnetSymbol(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            const string marker = "Executable Testnet Edge:";
            int start = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return string.Empty;
            start += marker.Length;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                start++;
            int end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '|')
                end++;
            string value = end > start ? text.Substring(start, end - start).Trim() : string.Empty;
            if (string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "EDGE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "READY", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return value;
        }

        private static string OperatorReplyBlockerOwner(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return "NO_READY_EDGE_EXACT_BLOCKER_REQUIRED";
            string[] owners = new string[]
            {
                "OOS_EXPECTANCY_NEGATIVE",
                "WALK_FORWARD_FAIL",
                "CONFIDENCE_TOO_LOW",
                "SIDE_MARGIN_BLOCKED",
                "REAL_EDGE_DECAY",
                "OOS_WF_OVERFIT_RISK",
                "CONFIDENCE_BLOCKED_BY_OOS",
                "NO_READY_EDGE_REAL_EDGE_DECAY",
                "NO_READY_EDGE_CONFIDENCE_BLOCKED",
                "NO_READY_EDGE_OOS_NEGATIVE",
                "NO_READY_EDGE_WF_FAIL",
                "NO_SURVIVOR_EDGE_DECAY",
                "NO_SURVIVOR_CONFIDENCE",
                "NO_SURVIVOR_BLOCKED",
                "NO_SURVIVOR_COST_GROSS",
                "NO_SURVIVOR_SIDE_MARGIN",
                "CAPITAL_BLOCKED_WALK_FORWARD_FAIL",
                "CAPITAL_BLOCKED_REAL_EDGE_DECAY",
                "ROUTE_BLOCKED_BOTH_SIDES_WEAK",
                "BOTTLENECK_COURT"
            };
            for (int i = 0; i < owners.Length; i++)
            {
                if (reply.IndexOf(owners[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return owners[i];
            }
            return "NO_READY_EDGE_EXACT_BLOCKER_REQUIRED";
        }

        private static void NormalizeRecoveredTelegramTransientError(TelegramSendState state, long pollAge)
        {
            if (state == null)
                return;
            string error = SafeField(state.TelegramLastError);
            if (string.Equals(error, "NONE", StringComparison.OrdinalIgnoreCase))
                return;
            bool transientRuntimeLock = error.IndexOf("current_tier_state.json", StringComparison.OrdinalIgnoreCase) >= 0
                && (error.IndexOf("being used by another process", StringComparison.OrdinalIgnoreCase) >= 0
                    || error.IndexOf("cannot access the file", StringComparison.OrdinalIgnoreCase) >= 0);
            bool transientTelegramRoute = error.IndexOf("Unable to connect to the remote server", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("remote name could not be resolved", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("api.telegram.org", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("could not connect", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!transientRuntimeLock && !transientTelegramRoute)
                return;
            string pollVerdict = SafeField(state.CommandPollVerdict);
            bool pollRecovered = pollAge >= 0L && pollAge <= 60L
                && (pollVerdict.IndexOf("READY", StringComparison.OrdinalIgnoreCase) >= 0
                    || pollVerdict.IndexOf("THROTTLED", StringComparison.OrdinalIgnoreCase) >= 0
                    || pollVerdict.IndexOf("DELIVERED", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!pollRecovered || state.TgQueueDepth != 0)
                return;
            if (state.CommandReplyFailed > state.CommandReplyDelivered && state.CommandReplyFailed > 0)
                return;
            state.TelegramLastError = "NONE";
            state.TelegramBackoffState = "NONE";
            state.TelegramSendVerdict = "TELEGRAM_IDLE_NO_CHANGE";
            state.TgResponseStatus = string.Equals(SafeField(state.TgResponseStatus), "SEND_BLOCKED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(SafeField(state.TgResponseStatus), "POLL_FAILED_SAFE", StringComparison.OrdinalIgnoreCase)
                ? "POLL_RECOVERED_IDLE"
                : SafeField(state.TgResponseStatus);
        }

        private static string BuildTelegramExactOwner(TelegramSendState state, long pollAge, long replyAge)
        {
            if (state == null)
                return "TG_UNKNOWN_OWNER";
            string verdict = SafeField(state.CommandPollVerdict);
            string send = SafeField(state.TelegramSendVerdict);
            string error = SafeField(state.TelegramLastError);
            if (verdict.IndexOf("DISABLED", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool tradeAlertOnlyPolicy = SafeField(state.TgWillSendCommands).IndexOf("commands=DISABLED_BY_POLICY", StringComparison.OrdinalIgnoreCase) >= 0
                    && SafeField(state.TgWillSendCommands).IndexOf("trade_alerts=OPEN_CLOSE_ONLY", StringComparison.OrdinalIgnoreCase) >= 0;
                bool tradeDeliveryHealthy = state.TgQueueDepth == 0
                    && state.TradeOpenFailed == 0
                    && state.TradeCloseFailed == 0
                    && state.ConsecutiveFailures == 0
                    && string.Equals(error, "NONE", StringComparison.OrdinalIgnoreCase);
                if (tradeAlertOnlyPolicy && tradeDeliveryHealthy)
                    return "NONE";
                return "TG_SEND_LOOP_DEAD";
            }
            if (error.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_TOKEN_INVALID";
            if (verdict.IndexOf("CHAT_ID_NOT_ALLOWED", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("chat", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_CHAT_ID_INVALID";
            if (error.IndexOf("remote name could not be resolved", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("name could not be resolved", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("DNS", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_SERVICE_CONTEXT_DNS_BLOCKED";
            if (error.IndexOf("Unable to connect to the remote server", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("could not connect", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("connection attempt failed", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_SERVICE_ROUTE_BLOCKED";
            if (error.IndexOf("api.telegram.org", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_BOT_API_TIMEOUT";
            if (error.IndexOf("No route", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("actively refused", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("connection refused", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("network is unreachable", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_SERVICE_ROUTE_BLOCKED";
            if (error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_BOT_API_TIMEOUT";
            if (verdict.IndexOf("LOCK", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_DUPLICATE_WORKER_LOCK";
            if (verdict.IndexOf("HANDLER_MISSING", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_COMMAND_ROUTER_BROKEN";
            if (pollAge > 300L)
                return "TG_POLL_LOOP_DEAD";
            if (state.TgQueueDepth >= 10)
                return "TG_UPDATE_OFFSET_STUCK";
            if (send.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                && string.Equals(error, "NONE", StringComparison.OrdinalIgnoreCase)
                && state.TgQueueDepth == 0
                && state.TotalFailures == 0
                && !string.IsNullOrWhiteSpace(state.LastOutcome)
                && state.LastOutcome.IndexOf("THROTTLED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "NONE";
            if (send.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0 || verdict.IndexOf("SEND_BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                return "TG_SEND_LOOP_DEAD";
            if (state.CommandReplyFailed > state.CommandReplyDelivered && state.CommandReplyFailed > 0)
                return "TG_QUEUE_STUCK";
            if (string.Equals(state.SnapshotConsistencyVerdict, "TELEGRAM_CACHE_STALE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.SnapshotConsistencyVerdict, "RUNTIME_SOURCE_STALE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state.SnapshotConsistencyVerdict, "SNAPSHOT_STALE", StringComparison.OrdinalIgnoreCase))
                return "TG_SNAPSHOT_STALE";
            return "NONE";
        }

        private static long BuildAgeSeconds(string utc)
        {
            if (string.IsNullOrWhiteSpace(utc) || string.Equals(utc, "NONE", StringComparison.OrdinalIgnoreCase))
                return long.MaxValue;
            DateTime parsed;
            if (!DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed))
                return long.MaxValue;
            return Math.Max(0L, (long)(DateTime.UtcNow - parsed.ToUniversalTime()).TotalSeconds);
        }

        private static long MaxKnownAge(params long[] ages)
        {
            long max = 0L;
            bool seen = false;
            if (ages == null)
                return long.MaxValue;
            for (int i = 0; i < ages.Length; i++)
            {
                long age = ages[i];
                if (age == long.MaxValue)
                    continue;
                if (!seen || age > max)
                    max = age;
                seen = true;
            }
            return seen ? max : long.MaxValue;
        }

        private static string FormatKnownAge(long age)
        {
            if (age == long.MaxValue)
                return "UNKNOWN";
            return age.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FirstNonNone(params string[] values)
        {
            if (values == null)
                return string.Empty;
            for (int i = 0; i < values.Length; i++)
            {
                string value = SafeField(values[i]);
                if (!string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase))
                    return value;
            }
            return string.Empty;
        }

        private static string SafeField(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "NONE" : value.Trim();
        }
    }
}
