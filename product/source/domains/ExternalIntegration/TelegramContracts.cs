using System.Collections.Generic;
using Apex.Contracts;

namespace Apex.Domains.ExternalIntegration
{
    public sealed class TelegramUpdatesResponse
    {
        public bool ok { get; set; }
        public TelegramUpdate[] result { get; set; }
    }

    public sealed class TelegramUpdate
    {
        public int update_id { get; set; }
        public TelegramMessage message { get; set; }
    }

    public sealed class TelegramMessage
    {
        public TelegramChat chat { get; set; }
        public string text { get; set; }
    }

    public sealed class TelegramChat
    {
        public long id { get; set; }
    }

    public sealed class TelegramSendState
    {
        public TelegramSendState()
        {
            this.TypeThrottles = new Dictionary<string, string>();
            this.RecentDeliveredMessages = new List<TelegramDeliveredMessageRecord>();
            this.TradeDeliveryIndex = new List<TelegramTradeDeliveryIndexRecord>();
            this.TgRecentDeliveredAudit = "recent_delivered:NOT_YET_PROJECTED";
            this.TgCommandReplyFullAudit = "command_replies:NOT_YET_PROJECTED";
            this.LastTradeOpenSuppressedUtc = "NONE";
            this.LastTradeCloseSuppressedUtc = "NONE";
            this.LastTradeOpenSuppressedSessionId = "NONE";
            this.LastTradeCloseSuppressedSessionId = "NONE";
            this.LastTradeOpenSuppressionReason = "NONE";
            this.LastTradeCloseSuppressionReason = "NONE";
            this.LastRecoveredCloseAudit = "NONE";
        }

        public string Classification { get; set; }
        public string LastAttemptUtc { get; set; }
        public string LastSentUtc { get; set; }
        public string LastMessageType { get; set; }
        public string LastOutcome { get; set; }
        public string TelegramLastSendUtc { get; set; }
        public string TelegramCacheUpdatedUtc { get; set; }
        public long TelegramQueueDelayMs { get; set; }
        public long TelegramBotApiLatencyMs { get; set; }
        public int TelegramRetryCount { get; set; }
        public string TelegramLastError { get; set; }
        public string TelegramBackoffState { get; set; }
        public string TelegramSendVerdict { get; set; }
        public string TgOutboxTransparency { get; set; }
        public string TgWillSendCommands { get; set; }
        public string TgPhantomTradeGuard { get; set; }
        public string TgLegacyLeakVerdict { get; set; }
        public string TgLastDeliveredPreview { get; set; }
        public string TgCurrentCachedTruthPreview { get; set; }
        public string TgLastDeliveredCurrentness { get; set; }
        public string TgCommandDeliveryAudit { get; set; }
        public string TgTradeDeliveryAudit { get; set; }
        public string TgSuppressionAudit { get; set; }
        public string TgRealDeliveryAudit { get; set; }
        public string TgRecentDeliveredAudit { get; set; }
        public string TgCommandReplyFullAudit { get; set; }
        public string TgExchangeLagAudit { get; set; }
        public string TgMissingTradeEventAudit { get; set; }
        public string tg_health_state { get; set; }
        public long tg_poll_age_sec { get; set; }
        public long tg_reply_age_sec { get; set; }
        public string tg_last_error { get; set; }
        public int tg_queue_depth { get; set; }
        public int tg_worker_restart_count { get; set; }
        public string tg_last_self_heal_utc { get; set; }
        public string tg_exact_owner { get; set; }
        public string tg_next_action { get; set; }
        public int TelegramQueueDepth { get; set; }
        public string LastDeliveredMachineVerdict { get; set; }
        public string LastDeliveredOwner { get; set; }
        public string LastDeliveredBlocker { get; set; }
        public string LastObservedMachineVerdict { get; set; }
        public string LastObservedOwner { get; set; }
        public string LastObservedBlocker { get; set; }
        public string LastObservedUtc { get; set; }
        public bool StartSent { get; set; }
        public int TotalSent { get; set; }
        public int TotalFailures { get; set; }
        public int ConsecutiveFailures { get; set; }
        public string RefreshedAtUtc { get; set; }
        public string RefreshedAtIsrael { get; set; }
        public string LocalTimeZone { get; set; }
        public Dictionary<string, string> TypeThrottles { get; set; }
        public int TradeOpenAttempts { get; set; }
        public int TradeOpenDelivered { get; set; }
        public int TradeOpenFailed { get; set; }
        public int TradeCloseAttempts { get; set; }
        public int TradeCloseDelivered { get; set; }
        public int TradeCloseFailed { get; set; }
        public int TradeOpenSuppressed { get; set; }
        public int TradeCloseSuppressed { get; set; }
        public string LastTradeOpenSessionId { get; set; }
        public string LastTradeCloseSessionId { get; set; }
        public string LastTradeOpenDeliveredUtc { get; set; }
        public string LastTradeCloseDeliveredUtc { get; set; }
        public string LastTradeOpenOutcome { get; set; }
        public string LastTradeCloseOutcome { get; set; }
        public string LastTradeOpenSuppressedUtc { get; set; }
        public string LastTradeCloseSuppressedUtc { get; set; }
        public string LastTradeOpenSuppressedSessionId { get; set; }
        public string LastTradeCloseSuppressedSessionId { get; set; }
        public string LastTradeOpenSuppressionReason { get; set; }
        public string LastTradeCloseSuppressionReason { get; set; }
        public int RecoveredCloseSuppressed { get; set; }
        public string LastRecoveredCloseAudit { get; set; }
        public int LastCommandUpdateId { get; set; }
        public string LastCommandPolledUtc { get; set; }
        public string CommandPollVerdict { get; set; }
        public int CommandReplyAttempts { get; set; }
        public int CommandReplyDelivered { get; set; }
        public int CommandReplyFailed { get; set; }
        public string LastCommand { get; set; }
        public string LastCommandReplyUtc { get; set; }
        public string LastCommandReplyPreview { get; set; }
        public long TgPollMs { get; set; }
        public long TgCommandLatencyMs { get; set; }
        public long TgSnapshotAgeSec { get; set; }
        public int TgQueueDepth { get; set; }
        public string TgLastCommand { get; set; }
        public string TgResponseStatus { get; set; }
        public string SnapshotCapturedUtc { get; set; }
        public string SnapshotCapturedIsrael { get; set; }
        public string SnapshotId { get; set; }
        public string CycleId { get; set; }
        public string SourceUpdatedAtUtc { get; set; }
        public string CommandGeneratedAtUtc { get; set; }
        public string CommandGeneratedAtIsrael { get; set; }
        public long SnapshotAgeSec { get; set; }
        public long AgeSec { get; set; }
        public long TelegramCacheAgeSec { get; set; }
        public string SnapshotConsistencyVerdict { get; set; }
        public string CachedStatusReply { get; set; }
        public string CachedProofReply { get; set; }
        public string CachedTierReply { get; set; }
        public string CachedEdgeReply { get; set; }
        public string CachedWorkersReply { get; set; }
        public string CachedEventsReply { get; set; }
        public string CachedRouterReply { get; set; }
        public string CachedHealthReply { get; set; }
        public string CachedRegimeReply { get; set; }
        public string CachedFactoryReply { get; set; }
        public string CachedShadowReply { get; set; }
        public string CachedQualityReply { get; set; }
        public string CachedWatchReplyPage1 { get; set; }
        public string CachedWatchReplyPage2 { get; set; }
        public string CachedAllReply { get; set; }
        public string CachedStrongReply { get; set; }
        public string CachedHistoryReply { get; set; }
        public string CachedHorizonReply { get; set; }
        public string CachedSetupReply { get; set; }
        public string CachedSidesReply { get; set; }
        public string CachedValidationReply { get; set; }
        public string CachedDistortionReply { get; set; }
        public string CachedOpsReply { get; set; }
        public string CachedTradeReply { get; set; }
        public string CachedPortfolioReply { get; set; }
        public string CachedRiskReply { get; set; }
        public string CachedMainnetReply { get; set; }
        public List<TelegramDeliveredMessageRecord> RecentDeliveredMessages { get; set; }
        public List<TelegramTradeDeliveryIndexRecord> TradeDeliveryIndex { get; set; }
    }

    public sealed class TelegramDeliveredMessageRecord
    {
        public string DeliveredAtUtc { get; set; }
        public string MessageType { get; set; }
        public string SessionId { get; set; }
        public string Outcome { get; set; }
        public string Preview { get; set; }
    }

    public sealed class TelegramTradeDeliveryIndexRecord
    {
        public string DeliveredAtUtc { get; set; }
        public string SendAttemptAtUtc { get; set; }
        public string RuntimeEventAtUtc { get; set; }
        public string ExchangeEventAtUtc { get; set; }
        public string DeliveredMessageId { get; set; }
        public long DelaySeconds { get; set; }
        public string DelayVerdict { get; set; }
        public string MessageType { get; set; }
        public string SessionId { get; set; }
        public string Symbol { get; set; }
        public string Outcome { get; set; }
    }

    public sealed class TelegramCommandRequest
    {
        public string Command { get; set; }
        public string Argument { get; set; }
    }

    public sealed class TelegramCommandSnapshot
    {
        public string SnapshotCapturedUtc { get; set; }
        public string SnapshotCapturedIsrael { get; set; }
        public ExecutionSessionState ExecutionSession { get; set; }
        public string StatusReply { get; set; }
        public string ProofReply { get; set; }
        public string TierReply { get; set; }
        public string EdgeReply { get; set; }
        public string WorkersReply { get; set; }
        public string EventsReply { get; set; }
        public string RouterReply { get; set; }
        public string HealthReply { get; set; }
        public string RegimeReply { get; set; }
        public string FactoryReply { get; set; }
        public string ShadowReply { get; set; }
        public string QualityReply { get; set; }
        public string WatchReplyPage1 { get; set; }
        public string WatchReplyPage2 { get; set; }
        public string AllReply { get; set; }
        public string StrongReply { get; set; }
        public string HistoryReply { get; set; }
        public string HorizonReply { get; set; }
        public string SetupReply { get; set; }
        public string SidesReply { get; set; }
        public string ValidationReply { get; set; }
        public string DistortionReply { get; set; }
        public string OpsReply { get; set; }
        public string TradeReply { get; set; }
        public string PortfolioReply { get; set; }
        public string RiskReply { get; set; }
        public string MainnetReply { get; set; }
        public string SourceBundle { get; set; }
        public string SourceSummary { get; set; }
        public string SourceCandidate { get; set; }
        public string SourceWatchRows { get; set; }
        public string SnapshotId { get; set; }
        public string CycleId { get; set; }
        public string SourceUpdatedAtUtc { get; set; }
        public string CommandGeneratedAtUtc { get; set; }
        public string CommandGeneratedAtIsrael { get; set; }
        public long SnapshotAgeSec { get; set; }
        public long AgeSec { get; set; }
        public long TelegramCacheAgeSec { get; set; }
        public string SnapshotConsistencyVerdict { get; set; }
    }

    public sealed class TelegramSendResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public int RetryCount { get; set; }
        public long LatencyMs { get; set; }
        public string MessageId { get; set; }
    }
}
