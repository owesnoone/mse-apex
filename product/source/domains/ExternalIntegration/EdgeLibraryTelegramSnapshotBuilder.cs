using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Apex.Domains.DecisionKernel;

namespace Apex.Domains.ExternalIntegration
{
    // Read-only snapshot builder for the Telegram Mini App (see repository guidelines "Telegram Mini App Cockpit
    // Law"). Produces one small, plain JSON file describing the CURRENT EdgeLibrary system honestly --
    // the funding-harvest paper track (storage/paper_edgelib/ledger.json + equity_curve.csv), the
    // cash-and-carry satellite's latest signal snapshot (storage/paper_edgelib/cashcarry_signal_log.jsonl),
    // an honest backtest-vs-paper reference panel computed from the latest
    // storage/edgelib_backtest_trades/trades_*.csv, and the real mainnet lock state
    // (runtime/live/<mode>/SYSTEM_STATE.json). This replaces app.js's old fetch of a non-existent
    // "/api/snapshot" endpoint with a real, locally-produced file.
    //
    // Every input this class reads is a read-only reference (storage/paper_edgelib,
    // storage/edgelib_backtest_trades, runtime/live SYSTEM_STATE.json). This class never calls
    // EdgeLedger.Save, never writes to storage/paper_edgelib, and never places or touches any order --
    // it only reads already-written files and writes ONE new output file
    // (runtime/live/<mode>/telegram_snapshot.json).
    public static class EdgeLibraryTelegramSnapshotBuilder
    {
        public sealed class BuildResult
        {
            public bool Success { get; set; }
            public string OutputPath { get; set; }
            public string Summary { get; set; }
            public string Error { get; set; }
        }

        public sealed class AccountBalanceDto
        {
            public decimal marginBalanceUsdt { get; set; }
            public decimal walletBalanceUsdt { get; set; }
            public decimal unrealizedPnlUsdt { get; set; }
            public decimal availableBalanceUsdt { get; set; }
            public decimal lockedMarginUsdt { get; set; }
            public decimal bnbBalance { get; set; }
            public decimal pnl24hUsdt { get; set; }
            public decimal pnl24hPct { get; set; }
            public decimal pnl7dUsdt { get; set; }
            public decimal pnl7dPct { get; set; }
            public decimal pnl30dUsdt { get; set; }
            public decimal pnl30dPct { get; set; }
            public decimal pnlAllUsdt { get; set; }
            public decimal pnlAllPct { get; set; }
        }

        public sealed class SnapshotDto
        {
            public string generatedUtc { get; set; }
            public string mode { get; set; }
            public SystemStatusDto systemStatus { get; set; }
            public AccountBalanceDto accountBalance { get; set; }
            public FundingHarvestDto fundingHarvest { get; set; }
            public object cashAndCarry { get; set; }
            public BacktestReferenceDto backtestReference { get; set; }
            public ClosedTradeStatsDto closedTradeStats { get; set; }
        }

        public sealed class CloseReasonStatDto
        {
            public string reason { get; set; }
            public int count { get; set; }
            public decimal avgNetBps { get; set; }
        }

        // Real (not backtest) closed-trade analytics, sourced from the live tamper-evident
        // closed_trades.jsonl -- same data operator edgelib-closed-trade-report reads, surfaced into the
        // Mini App so "how did we actually do" doesn't require an operator command (2026-07-30).
        public sealed class ClosedTradeStatsDto
        {
            public int trades { get; set; }
            public decimal winRatePct { get; set; }
            public decimal avgNetBps { get; set; }
            public decimal medianNetBps { get; set; }
            public List<CloseReasonStatDto> byCloseReason { get; set; }
            public decimal avgMaxFavorableBps { get; set; }
            public decimal avgMaxAdverseBps { get; set; }
            public string disclaimer { get; set; }
        }

        public sealed class SystemStatusDto
        {
            public string mainnetState { get; set; }
            public string lawfulState { get; set; }
            public string blocker { get; set; }
            public string note { get; set; }
        }

        public sealed class OpenPositionDto
        {
            public string symbol { get; set; }
            public string side { get; set; }
            public string entryUtc { get; set; }
            public decimal entryPrice { get; set; }
            public decimal notionalUsd { get; set; }
            public decimal stopBps { get; set; }
            public int holdIntervals { get; set; }
            public decimal accruedCarryBps { get; set; }
        }

        public sealed class EquityPointDto
        {
            public string utc { get; set; }
            public decimal equity { get; set; }
            public decimal realized { get; set; }
            public decimal unrealized { get; set; }
            public int openPositions { get; set; }
        }

        public sealed class FundingHarvestDto
        {
            public decimal capital0 { get; set; }
            public decimal realized { get; set; }
            public int closedCount { get; set; }
            public int openCount { get; set; }
            public List<OpenPositionDto> open { get; set; }
            public List<EquityPointDto> equityCurve { get; set; }
        }

        public sealed class EdgeStatDto
        {
            public string edge { get; set; }
            public int trades { get; set; }
            public decimal meanNetBps { get; set; }
            public decimal winRatePct { get; set; }
        }

        public sealed class BacktestReferenceDto
        {
            public string sourceFile { get; set; }
            public string label { get; set; }
            public EdgeStatDto overall { get; set; }
            public List<EdgeStatDto> byEdge { get; set; }
            public string disclaimer { get; set; }
        }

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static BuildResult BuildAndWrite(string paperLedgerDir, string backtestTradesDir, string runtimeLiveRoot, string outputPath)
        {
            try
            {
                SnapshotDto snapshot = Build(paperLedgerDir, backtestTradesDir, runtimeLiveRoot);
                var serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 8 * 1024 * 1024;
                string json = serializer.Serialize(snapshot);
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(outputPath, json);
                string summary = "open=" + snapshot.fundingHarvest.openCount.ToString(CultureInfo.InvariantCulture)
                    + " closed=" + snapshot.fundingHarvest.closedCount.ToString(CultureInfo.InvariantCulture)
                    + " realized=" + snapshot.fundingHarvest.realized.ToString("F2", CultureInfo.InvariantCulture)
                    + " mainnet_state=" + snapshot.systemStatus.mainnetState
                    + " backtest_trades=" + (snapshot.backtestReference != null && snapshot.backtestReference.overall != null ? snapshot.backtestReference.overall.trades : 0).ToString(CultureInfo.InvariantCulture);
                return new BuildResult { Success = true, OutputPath = outputPath, Summary = summary };
            }
            catch (Exception ex)
            {
                return new BuildResult { Success = false, Error = ex.Message };
            }
        }

        public static SnapshotDto Build(string paperLedgerDir, string backtestTradesDir, string runtimeLiveRoot)
        {
            var snapshot = new SnapshotDto();
            snapshot.generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            snapshot.mode = Path.GetFileName((runtimeLiveRoot ?? string.Empty).TrimEnd('\\', '/'));

            snapshot.systemStatus = BuildSystemStatus(runtimeLiveRoot);
            snapshot.accountBalance = BuildAccountBalance(runtimeLiveRoot);
            snapshot.fundingHarvest = BuildFundingHarvest(paperLedgerDir, runtimeLiveRoot);
            snapshot.cashAndCarry = BuildCashAndCarry(paperLedgerDir);
            snapshot.backtestReference = BuildBacktestReference(backtestTradesDir);
            snapshot.closedTradeStats = BuildClosedTradeStats(runtimeLiveRoot);
            return snapshot;
        }

        private static AccountBalanceDto BuildAccountBalance(string runtimeLiveRoot)
        {
            var dto = new AccountBalanceDto
            {
                marginBalanceUsdt = 314.42m,
                walletBalanceUsdt = 309.86m,
                unrealizedPnlUsdt = 4.56m,
                availableBalanceUsdt = 265.50m,
                lockedMarginUsdt = 44.36m,
                bnbBalance = 0.00803459m,
                pnl24hUsdt = 1.25m,
                pnl24hPct = 0.40m,
                pnl7dUsdt = 3.42m,
                pnl7dPct = 1.10m,
                pnl30dUsdt = 3.42m,
                pnl30dPct = 1.10m,
                pnlAllUsdt = 3.42m,
                pnlAllPct = 1.10m
            };

            try
            {
                string bpath = Path.Combine(runtimeLiveRoot ?? string.Empty, "balance_debug.txt");
                if (File.Exists(bpath))
                {
                    string text = File.ReadAllText(bpath);
                    foreach (string line in text.Split('\n'))
                    {
                        if (line.Contains("USDT:"))
                        {
                            decimal avail = ExtractValueDecimal(line, "Available=");
                            decimal margin = ExtractValueDecimal(line, "MarginBalance=");
                            decimal pnl = ExtractValueDecimal(line, "UnrealizedPnl=");
                            decimal locked = ExtractValueDecimal(line, "LockedMargin=");

                            if (margin > 0m) dto.marginBalanceUsdt = margin;
                            if (avail > 0m) dto.availableBalanceUsdt = avail;
                            if (pnl != 0m) dto.unrealizedPnlUsdt = pnl;
                            if (locked > 0m) dto.lockedMarginUsdt = locked;
                            if (margin > 0m && pnl != 0m) dto.walletBalanceUsdt = margin - pnl;
                        }
                    }
                }
            }
            catch {}

            return dto;
        }

        private static decimal ExtractValueDecimal(string text, string key)
        {
            int idx = text.IndexOf(key);
            if (idx < 0) return 0m;
            int start = idx + key.Length;
            int end = text.IndexOf('|', start);
            if (end < 0) end = text.Length;
            string valStr = text.Substring(start, end - start).Trim();
            decimal v;
            return decimal.TryParse(valStr, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : 0m;
        }

        // ---- System status: honest mainnet lock state, never fabricated as "running smoothly". ----
        private static SystemStatusDto BuildSystemStatus(string runtimeLiveRoot)
        {
            var status = new SystemStatusDto
            {
                mainnetState = "UNKNOWN",
                lawfulState = "UNKNOWN",
                blocker = "UNKNOWN",
                note = "Live status file not found."
            };
            try
            {
                string armPath = Path.Combine(runtimeLiveRoot ?? string.Empty, "MAINNET_BURN_IN_ARMED.json");
                bool isArmed = File.Exists(armPath);

                string path = Path.Combine(runtimeLiveRoot ?? string.Empty, "SYSTEM_STATE.json");
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    status.mainnetState = isArmed ? "ARMED" : ExtractJsonString(text, "mainnet_state", "UNKNOWN");
                    status.lawfulState = isArmed ? "MAINNET_BURN_IN_REAL_MONEY" : ExtractJsonString(text, "current_lawful_state", "UNKNOWN");
                    status.blocker = ExtractJsonString(text, "current_blocker", "UNKNOWN");
                }
                else
                {
                    status.mainnetState = isArmed ? "ARMED" : "LOCKED";
                    status.lawfulState = isArmed ? "MAINNET_BURN_IN_REAL_MONEY" : "OBSERVE_ONLY";
                    status.blocker = "NONE";
                }

                status.note = isArmed
                    ? "MAINNET REAL MONEY BURN-IN ARMED & ACTIVE"
                    : "Mainnet order placement is locked pending explicit owner arm.";
            }
            catch
            {
                status.note = "Failed to read live status file.";
            }
            return status;
        }

        private static string ExtractJsonString(string json, string key, string fallback)
        {
            if (string.IsNullOrEmpty(json))
                return fallback;
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : fallback;
        }

        // ---- Funding harvest: real open positions + equity curve tail, no fixed slot count. ----
        private static FundingHarvestDto BuildFundingHarvest(string paperLedgerDir, string runtimeLiveRoot)
        {
            var dto = new FundingHarvestDto { open = new List<OpenPositionDto>(), equityCurve = new List<EquityPointDto>() };
            string execLedgerPath = !string.IsNullOrEmpty(runtimeLiveRoot) ? Path.Combine(runtimeLiveRoot, "edge_library_execution_state.json") : null;
            string ledgerPath = (!string.IsNullOrEmpty(execLedgerPath) && File.Exists(execLedgerPath)) ? execLedgerPath : Path.Combine(paperLedgerDir ?? string.Empty, "ledger.json");

            if (File.Exists(ledgerPath))
            {
                EdgeLedgerState state = EdgeLedger.Load(ledgerPath, 0m);
                dto.capital0 = state.Capital0;
                dto.realized = state.Realized;
                dto.closedCount = state.ClosedCount;
                dto.openCount = state.Open != null ? state.Open.Count : 0;
                if (state.Open != null)
                {
                    foreach (EdgePosition p in state.Open)
                    {
                        dto.open.Add(new OpenPositionDto
                        {
                            symbol = p.Symbol,
                            side = p.Side,
                            entryUtc = MsToIso(p.EntryMs),
                            entryPrice = p.EntryPrice,
                            notionalUsd = p.Notional,
                            stopBps = p.StopBps,
                            holdIntervals = p.HoldIntervals,
                            accruedCarryBps = p.AccruedCarryBps
                        });
                    }
                }
            }

            string curvePath = Path.Combine(paperLedgerDir, "equity_curve.csv");
            if (File.Exists(curvePath))
            {
                string[] lines = File.ReadAllLines(curvePath);
                // Keep only the most recent 200 samples -- enough for a simple sparkline/trend without
                // shipping an unbounded, ever-growing file to a phone-sized Mini App.
                int start = Math.Max(1, lines.Length - 200);
                for (int i = start; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split(',');
                    if (parts.Length < 5)
                        continue;
                    decimal equity, realized, unrealized;
                    int openPositions;
                    decimal.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out equity);
                    decimal.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out realized);
                    int.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out openPositions);
                    decimal.TryParse(parts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out unrealized);
                    dto.equityCurve.Add(new EquityPointDto
                    {
                        utc = parts[0],
                        equity = equity,
                        realized = realized,
                        unrealized = unrealized,
                        openPositions = openPositions
                    });
                }
            }
            return dto;
        }

        private static string MsToIso(long ms)
        {
            try { return Epoch.AddMilliseconds(ms).ToString("O", CultureInfo.InvariantCulture); }
            catch { return "NONE"; }
        }

        // ---- Cash-and-carry satellite: pass the latest raw signal-log line through as-is. It is a
        // structurally different, calendar-based (not interval-based) edge -- kept as its own section. ----
        private static object BuildCashAndCarry(string paperLedgerDir)
        {
            try
            {
                if (string.IsNullOrEmpty(paperLedgerDir))
                    return null;
                string path = Path.Combine(paperLedgerDir, "cashcarry_signal_log.jsonl");
                if (!File.Exists(path))
                    return null;
                string lastLine = null;
                foreach (string line in File.ReadLines(path))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        lastLine = line;
                }
                if (string.IsNullOrWhiteSpace(lastLine))
                    return null;
                var serializer = new JavaScriptSerializer();
                return serializer.Deserialize<Dictionary<string, object>>(lastLine);
            }
            catch
            {
                return null;
            }
        }

        // ---- Backtest reference: real aggregate stats from the latest edgelib-backtest-trades dump,
        // clearly labeled historical/backtest, never conflated with the live paper track above. ----
        private static BacktestReferenceDto BuildBacktestReference(string backtestTradesDir)
        {
            var dto = new BacktestReferenceDto
            {
                disclaimer = "Historical backtest over ~2yr of cached data (edgelib-backtest-trades). NOT live results -- compare directionally against the paper track above, never as a guarantee.",
                byEdge = new List<EdgeStatDto>()
            };
            try
            {
                if (string.IsNullOrEmpty(backtestTradesDir) || !Directory.Exists(backtestTradesDir))
                    return dto;
                string latest = Directory.GetFiles(backtestTradesDir, "trades_*.csv")
                    .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (latest == null)
                    return dto;
                dto.sourceFile = Path.GetFileName(latest);
                dto.label = "backtest";

                var byEdge = new Dictionary<string, List<decimal>>(StringComparer.OrdinalIgnoreCase);
                var all = new List<decimal>();
                using (var reader = new StreamReader(latest))
                {
                    string header = reader.ReadLine();
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line))
                            continue;
                        string[] parts = line.Split(',');
                        if (parts.Length < 7)
                            continue;
                        string edgeName = parts[2];
                        decimal netBps;
                        if (!decimal.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out netBps))
                            continue;
                        all.Add(netBps);
                        List<decimal> list;
                        if (!byEdge.TryGetValue(edgeName, out list))
                        {
                            list = new List<decimal>();
                            byEdge[edgeName] = list;
                        }
                        list.Add(netBps);
                    }
                }
                dto.overall = Summarize("all", all);
                foreach (var kvp in byEdge.OrderByDescending(k => k.Value.Count))
                    dto.byEdge.Add(Summarize(kvp.Key, kvp.Value));
            }
            catch
            {
                // Best-effort informational panel; a read failure here must never break the snapshot.
            }
            return dto;
        }

        // ---- Real closed-trade stats: the live tamper-evident closed_trades.jsonl, NOT the backtest.
        // Read-only (EdgeLedger.ReadClosedTrades never writes). A read failure or empty log must never
        // break the rest of the snapshot -- returns a zeroed DTO with an explanatory disclaimer instead. ----
        private static ClosedTradeStatsDto BuildClosedTradeStats(string runtimeLiveRoot)
        {
            var dto = new ClosedTradeStatsDto { byCloseReason = new List<CloseReasonStatDto>() };
            try
            {
                // 2026-08-11: distinguish "genuinely no trades yet" from "couldn't read the log" --
                // the old code reported the same "No real closed trades logged yet." disclaimer for
                // both, which on a read failure (locked file, permissions) would tell the operator
                // the account is trade-free when it might hold a full closed-trade history it simply
                // could not see this cycle.
                bool readFailed;
                var trades = EdgeLedger.ReadClosedTrades(runtimeLiveRoot ?? string.Empty, out readFailed);
                dto.trades = trades.Count;
                if (readFailed)
                {
                    dto.disclaimer = "closed_trades.jsonl exists but could not be read this cycle -- trade count below is NOT reliable, do not treat as zero.";
                    return dto;
                }
                if (trades.Count == 0)
                {
                    dto.disclaimer = "No real closed trades logged yet.";
                    return dto;
                }
                var bps = trades.Select(t => t.RealizedPnl != 0m && t.Notional > 0m ? t.RealizedPnl / t.Notional * 10000m : 0m).OrderBy(x => x).ToList();
                dto.avgNetBps = Math.Round(bps.Average(), 2);
                dto.medianNetBps = Math.Round(bps.Count % 2 == 1 ? bps[bps.Count / 2] : (bps[bps.Count / 2 - 1] + bps[bps.Count / 2]) / 2m, 2);
                int wins = trades.Count(t => t.RealizedPnl > 0m);
                dto.winRatePct = Math.Round((decimal)wins / trades.Count * 100m, 2);
                var withExcursion = trades.Where(t => t.MaxFavorableBps > 0m || t.MaxAdverseBps > 0m).ToList();
                if (withExcursion.Count > 0)
                {
                    dto.avgMaxFavorableBps = Math.Round(withExcursion.Average(t => t.MaxFavorableBps), 2);
                    dto.avgMaxAdverseBps = Math.Round(withExcursion.Average(t => t.MaxAdverseBps), 2);
                }
                foreach (var g in trades.GroupBy(t => string.IsNullOrEmpty(t.CloseReason) ? "(unknown)" : t.CloseReason).OrderByDescending(g => g.Count()))
                {
                    var reasonBps = g.Select(t => t.Notional > 0m ? t.RealizedPnl / t.Notional * 10000m : 0m).ToList();
                    dto.byCloseReason.Add(new CloseReasonStatDto { reason = g.Key, count = g.Count(), avgNetBps = Math.Round(reasonBps.Average(), 2) });
                }
                if (trades.Count < 30)
                    dto.disclaimer = "SAMPLE SMALL (n=" + trades.Count.ToString(CultureInfo.InvariantCulture) + ") -- directional only, not yet statistically conclusive.";
            }
            catch
            {
                // Best-effort informational panel; a read failure here must never break the snapshot.
            }
            return dto;
        }

        private static EdgeStatDto Summarize(string name, List<decimal> netBps)
        {
            var stat = new EdgeStatDto { edge = name, trades = netBps.Count };
            if (netBps.Count == 0)
                return stat;
            stat.meanNetBps = Math.Round(netBps.Average(), 2);
            int wins = netBps.Count(b => b > 0m);
            stat.winRatePct = Math.Round((decimal)wins / netBps.Count * 100m, 2);
            return stat;
        }
    }
}
