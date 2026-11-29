using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace Apex.Domains.DecisionKernel
{
    /// <summary>
    /// PNL-OPT G1-G3: Compound growth policy that tracks equity curve,
    /// progressive Kelly unlocking by maturity, and profit reinvestment.
    /// </summary>
    public static class CompoundGrowthPolicy
    {
        private static readonly object fileLock = new object();
        private static string StatePath
        {
            get
            {
                string combined = Apex.Platform.RootResolution.ActiveModeResolver.ResolveRuntimeLiveRoot();
                if (!Directory.Exists(combined))
                {
                    try { Directory.CreateDirectory(combined); } catch { }
                }
                return Path.Combine(combined, "compound_growth_state.json");
            }
        }

        // Maturity levels determine max Kelly fraction
        public const string MaturityEmbryonic = "EMBRYONIC";   // 0-9 trades
        public const string MaturityLearning = "LEARNING";     // 10-29 trades
        public const string MaturityProven = "PROVEN";         // 30-99 trades with WR >= 55%
        public const string MaturityElite = "ELITE";           // 100+ trades with WR >= 60%

        /// <summary>
        /// Returns max Kelly fraction based on maturity level.
        /// EMBRYONIC: 2%, LEARNING: 5%, PROVEN: 10%, ELITE: 15%
        /// </summary>
        public static decimal GetMaxKellyFraction(string maturity)
        {
            if (string.Equals(maturity, MaturityElite, StringComparison.OrdinalIgnoreCase)) return 0.15m;
            if (string.Equals(maturity, MaturityProven, StringComparison.OrdinalIgnoreCase)) return 0.10m;
            if (string.Equals(maturity, MaturityLearning, StringComparison.OrdinalIgnoreCase)) return 0.05m;
            return 0.02m; // EMBRYONIC default
        }

        /// <summary>
        /// Determines maturity based on completed trade count and win rate.
        /// </summary>
        public static string DetermineMaturity(int completedTrades, decimal winRate)
        {
            if (completedTrades >= 100 && winRate >= 0.60m) return MaturityElite;
            if (completedTrades >= 30 && winRate >= 0.55m) return MaturityProven;
            if (completedTrades >= 10) return MaturityLearning;
            return MaturityEmbryonic;
        }

        /// <summary>
        /// Computes equity multiplier for compound growth.
        /// If equity > initial balance, scales size proportionally.
        /// If equity < initial balance (drawdown), reduces size.
        /// Floor: 0.50 (never size below 50% of base).
        /// Ceiling: 2.00 (never size above 200% of base).
        /// </summary>
        public static decimal ComputeEquityMultiplier(decimal currentEquity, decimal initialBalance)
        {
            if (initialBalance <= 0m || currentEquity <= 0m) return 1.0m;
            decimal ratio = currentEquity / initialBalance;
            // Smooth growth: sqrt of ratio for conservative compounding
            decimal multiplier = (decimal)Math.Sqrt((double)ratio);
            if (multiplier < 0.50m) multiplier = 0.50m;
            if (multiplier > 2.00m) multiplier = 2.00m;
            return Math.Round(multiplier, 4);
        }

        /// <summary>
        /// Computes win-streak bonus for reinforcement sizing.
        /// Each consecutive win adds 5% up to max 20% bonus.
        /// Any loss resets streak to 0.
        /// </summary>
        public static decimal ComputeStreakBonus(int consecutiveWins)
        {
            if (consecutiveWins <= 0) return 1.0m;
            decimal bonus = 1.0m + System.Math.Min(consecutiveWins * 0.05m, 0.20m);
            return bonus;
        }

        /// <summary>
        /// Applies compound growth policy to a raw Kelly-sized position.
        /// size_final = baseSize * equityMultiplier * streakBonus
        /// Capped by maxKelly * equity.
        /// </summary>
        public static decimal ApplyGrowthPolicy(
            decimal baseKellySize,
            decimal currentEquity,
            decimal initialBalance,
            int completedTrades,
            int winCount,
            int consecutiveWins)
        {
            if (baseKellySize <= 0m || currentEquity <= 0m) return baseKellySize;

            decimal winRate = completedTrades > 0 ? (decimal)winCount / completedTrades : 0m;
            string maturity = DetermineMaturity(completedTrades, winRate);
            decimal maxKelly = GetMaxKellyFraction(maturity);
            decimal equityMultiplier = ComputeEquityMultiplier(currentEquity, initialBalance);
            decimal streakBonus = ComputeStreakBonus(consecutiveWins);

            decimal adjustedSize = baseKellySize * equityMultiplier * streakBonus;

            // Hard cap: never exceed maxKelly fraction of current equity
            decimal maxSize = currentEquity * maxKelly;
            if (adjustedSize > maxSize)
                adjustedSize = maxSize;

            // Floor: never go below 50% of base kelly size (anti-tilt)
            decimal floor = baseKellySize * 0.50m;
            if (adjustedSize < floor)
                adjustedSize = floor;

            return System.Math.Round(adjustedSize, 4);
        }

        /// <summary>
        /// Loads compound growth state from disk. Returns defaults on cold start.
        /// </summary>
        public static CompoundGrowthState LoadState()
        {
            var defaultState = new CompoundGrowthState();
            try
            {
                lock (fileLock)
                {
                    if (!File.Exists(StatePath))
                        return defaultState;
                    string json;
                    try
                    {
                        json = File.ReadAllText(StatePath);
                    }
                    catch
                    {
                        // File exists but could not be read (locked/permissions/disk) -- NOT the same
                        // as a fresh account. See CompoundGrowthState.LoadFailed.
                        return new CompoundGrowthState { LoadFailed = true };
                    }
                    if (string.IsNullOrWhiteSpace(json))
                        return defaultState;
                    try
                    {
                        var serializer = new JavaScriptSerializer();
                        var dict = serializer.Deserialize<Dictionary<string, object>>(json);
                        if (dict == null) return defaultState;

                        if (dict.ContainsKey("InitialBalance"))
                            defaultState.InitialBalance = Convert.ToDecimal(dict["InitialBalance"]);
                        if (dict.ContainsKey("CurrentEquity"))
                            defaultState.CurrentEquity = Convert.ToDecimal(dict["CurrentEquity"]);
                        if (dict.ContainsKey("HighWaterMark"))
                            defaultState.HighWaterMark = Convert.ToDecimal(dict["HighWaterMark"]);
                        if (dict.ContainsKey("CompletedTrades"))
                            defaultState.CompletedTrades = Convert.ToInt32(dict["CompletedTrades"]);
                        if (dict.ContainsKey("WinCount"))
                            defaultState.WinCount = Convert.ToInt32(dict["WinCount"]);
                        if (dict.ContainsKey("LossCount"))
                            defaultState.LossCount = Convert.ToInt32(dict["LossCount"]);
                        if (dict.ContainsKey("ConsecutiveWins"))
                            defaultState.ConsecutiveWins = Convert.ToInt32(dict["ConsecutiveWins"]);
                        if (dict.ContainsKey("ConsecutiveLosses"))
                            defaultState.ConsecutiveLosses = Convert.ToInt32(dict["ConsecutiveLosses"]);
                        if (dict.ContainsKey("TotalRealizedPnl"))
                            defaultState.TotalRealizedPnl = Convert.ToDecimal(dict["TotalRealizedPnl"]);
                    }
                    catch
                    {
                        // File existed and had content, but parsing it failed (truncated/corrupt --
                        // SaveState below is a plain File.WriteAllText, not an atomic write, so a
                        // service kill mid-write, which "Stop-Service -Force" during every deploy can
                        // cause, is a real way to get here). Same rule as an unreadable file: this is
                        // not a fresh account, do not let the caller treat it as one.
                        return new CompoundGrowthState { LoadFailed = true };
                    }
                }
            }
            catch { }
            return defaultState;
        }

        /// <summary>
        /// Saves compound growth state to disk.
        /// </summary>
        public static void SaveState(CompoundGrowthState state)
        {
            if (state == null) return;
            try
            {
                lock (fileLock)
                {
                    string dir = Path.GetDirectoryName(StatePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    var serializer = new JavaScriptSerializer();
                    var dict = new Dictionary<string, object>();
                    dict["InitialBalance"] = state.InitialBalance;
                    dict["CurrentEquity"] = state.CurrentEquity;
                    dict["HighWaterMark"] = state.HighWaterMark;
                    dict["CompletedTrades"] = state.CompletedTrades;
                    dict["WinCount"] = state.WinCount;
                    dict["LossCount"] = state.LossCount;
                    dict["ConsecutiveWins"] = state.ConsecutiveWins;
                    dict["ConsecutiveLosses"] = state.ConsecutiveLosses;
                    dict["TotalRealizedPnl"] = state.TotalRealizedPnl;
                    dict["Maturity"] = DetermineMaturity(state.CompletedTrades,
                        state.CompletedTrades > 0 ? (decimal)state.WinCount / state.CompletedTrades : 0m);
                    dict["UpdatedUtc"] = DateTime.UtcNow.ToString("O");
                    string json = serializer.Serialize(dict);
                    File.WriteAllText(StatePath, json);
                }
            }
            catch { }
        }

        /// <summary>
        /// Records a completed trade and updates the growth state.
        /// </summary>
        public static void RecordTradeResult(decimal pnlUsdt, decimal currentBalance)
        {
            var state = LoadState();
            if (state.LoadFailed)
            {
                // Do NOT increment from a blind reset and save over the real history -- that would
                // permanently demote live position sizing back to EMBRYONIC on one transient read
                // failure. Skip this update; the next successful RecordTradeResult call still has the
                // real state on disk to load and update correctly. Losing one trade's worth of stats
                // update is the honest cost of not knowing the real prior state, not a free choice.
                return;
            }
            if (state.InitialBalance <= 0m)
                state.InitialBalance = currentBalance > 0m ? currentBalance - pnlUsdt : 5000m;

            state.CompletedTrades++;
            state.TotalRealizedPnl += pnlUsdt;
            state.CurrentEquity = currentBalance;

            if (pnlUsdt > 0m)
            {
                state.WinCount++;
                state.ConsecutiveWins++;
                state.ConsecutiveLosses = 0;
            }
            else
            {
                state.LossCount++;
                state.ConsecutiveLosses++;
                state.ConsecutiveWins = 0;
            }

            if (currentBalance > state.HighWaterMark)
                state.HighWaterMark = currentBalance;

            SaveState(state);
        }
    }

    /// <summary>
    /// Persistent state for compound growth tracking.
    /// </summary>
    public class CompoundGrowthState
    {
        public decimal InitialBalance;
        public decimal CurrentEquity;
        public decimal HighWaterMark;
        public int CompletedTrades;
        public int WinCount;
        public int LossCount;
        public int ConsecutiveWins;
        public int ConsecutiveLosses;
        public decimal TotalRealizedPnl;

        // TRUE when LoadState() found compound_growth_state.json present but could not read/parse it
        // (2026-08-11, same class of bug as CircuitBreakerLatch's LoadFailed / EdgeLedger's own flag).
        // An empty CompoundGrowthState is indistinguishable from a real one with zero trades, so
        // without this flag, RecordTradeResult would treat a transient read failure (locked file, one
        // bad moment) as "this account has never traded" -- incrementing from CompletedTrades=0 and
        // SAVING that reset over whatever real history (potentially 100+ trades' worth of maturity)
        // was actually on disk, permanently and irreversibly demoting live position sizing back to
        // the most conservative EMBRYONIC tier (2% max Kelly) with no way to recover it. Absent still
        // means a genuinely fresh policy; unreadable now means "do not overwrite, skip this update".
        public bool LoadFailed;
    }
}
