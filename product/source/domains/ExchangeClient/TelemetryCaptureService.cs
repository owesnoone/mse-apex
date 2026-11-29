using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Apex.Domains.ExchangeClient
{
    // Shadow Replay capture (Phase 2B, architecture design docs): periodically
    // snapshots the already-in-memory L2 book mirror state to disk so a later benchmark run can replay
    // the EXACT same tape the live/paper loop saw, instead of independently re-fetching REST klines that
    // may not line up second-for-second with what paper trading actually observed. Read-only against
    // LocalL2BookMirror -- this never touches order placement or the fast decision loop (Fast/Heavy Loop
    // Law: heavy/passive telemetry work must live outside the hot path).
    public static class TelemetryCaptureService
    {
        private static readonly object writeLock = new object();
        private const int RetentionDays = 14;

        public static void CaptureSnapshot(string captureRoot)
        {
            if (string.IsNullOrEmpty(captureRoot)) return;

            try
            {
                if (!Directory.Exists(captureRoot))
                {
                    Directory.CreateDirectory(captureRoot);
                }

                DateTime nowUtc = DateTime.UtcNow;
                string fileName = nowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl";
                string filePath = Path.Combine(captureRoot, fileName);

                var tickers = LocalL2BookMirror.Instance.GetAllBookTickers();
                if (tickers == null || tickers.Count == 0) return;

                var sb = new StringBuilder();
                foreach (var t in tickers)
                {
                    if (t == null || !t.Success || t.BidPrice <= 0m || t.AskPrice <= 0m) continue;

                    decimal obi = 0m, cvd = 0m;
                    LocalL2BookMirror.Instance.TryGetMicrostructure(t.Symbol, out obi, out cvd);

                    sb.Append("{\"TimestampUtc\":\"").Append(nowUtc.ToString("O", CultureInfo.InvariantCulture)).Append("\"");
                    sb.Append(",\"Symbol\":\"").Append(t.Symbol).Append("\"");
                    sb.Append(",\"Bid\":").Append(t.BidPrice.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"Ask\":").Append(t.AskPrice.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"Obi\":").Append(obi.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"Cvd\":").Append(cvd.ToString(CultureInfo.InvariantCulture));
                    sb.Append("}\n");
                }

                if (sb.Length == 0) return;

                lock (writeLock)
                {
                    File.AppendAllText(filePath, sb.ToString(), Encoding.UTF8);
                }

                PruneOldCaptures(captureRoot, nowUtc);
            }
            catch
            {
                // Telemetry capture is best-effort diagnostics; it must never affect live/paper trading.
            }
        }

        private static void PruneOldCaptures(string captureRoot, DateTime nowUtc)
        {
            try
            {
                DateTime cutoff = nowUtc.AddDays(-RetentionDays);
                foreach (var file in Directory.GetFiles(captureRoot, "*.jsonl"))
                {
                    string baseName = Path.GetFileNameWithoutExtension(file);
                    DateTime fileDate;
                    if (DateTime.TryParseExact(baseName, "yyyy-MM-dd", CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out fileDate))
                    {
                        if (fileDate < cutoff.Date)
                        {
                            File.Delete(file);
                        }
                    }
                }
            }
            catch
            {
            }
        }
    }
}
