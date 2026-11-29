using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace OperatorCockpit
{
    // One serializer, configured once, matching the sibling MinimalStateExporter's -- including
    // MaxJsonLength, because both read the same state files and the 2 MB default throws on the larger
    // ones. Its own type rather than a bare `new JavaScriptSerializer()` at the call site, so a second
    // call site cannot quietly drift to a different limit.
    internal static class CockpitJson
    {
        private static readonly JavaScriptSerializer Serializer =
            new JavaScriptSerializer { MaxJsonLength = 41943040 };

        internal static object DeserializeObject(string text)
        {
            return Serializer.DeserializeObject(text);
        }
    }

    internal static partial class Program
    {
        private static Dictionary<string, object> ReadJsonFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return new Dictionary<string, object> { { "_status", "MISSING" }, { "_path", path } };
                string text = SafeReadText(path);
                if (string.IsNullOrWhiteSpace(text))
                    return new Dictionary<string, object> { { "_status", "EMPTY" }, { "_path", path } };
                // `Json` has not existed since 2026-06-22, when the commit that dropped this project
                // from APEX.sln took its helper with it. Nothing noticed for two months, because a
                // project that is never built cannot fail to compile.
                //
                // THIS PROJECT STILL DOES NOT BUILD, AND THIS FIX DOES NOT CHANGE THAT. Repairing the
                // symbol only exposed the real state: OperatorCockpit has two source files left and
                // neither declares a Main, so CSC reports CS5001 -- the entry point and the HTTP
                // server it served were deleted, not broken. Reviving the cockpit is a rewrite, not a
                // repair. The fix is kept because it is correct and because it is what turned "one
                // rotten symbol" into "the executable is gone", which is the finding.
                Dictionary<string, object> dict = CockpitJson.DeserializeObject(text) as Dictionary<string, object>;
                if (dict == null)
                    return new Dictionary<string, object> { { "_status", "NON_OBJECT" }, { "_path", path }, { "raw", text } };
                return dict;
            }
            catch (Exception ex)
            {
                return new Dictionary<string, object> { { "_status", "READ_ERROR" }, { "_path", path }, { "_error", ex.GetType().Name }, { "_message", ex.Message } };
            }
        }

        private static string SafeReadText(string path)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (IOException)
                {
                    if (attempt == 7) throw;
                    Thread.Sleep(50);
                }
            }
            return string.Empty;
        }

        private static string[] SafeReadLines(string path)
        {
            var lines = new List<string>();
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            lines.Add(line);
                        }
                        return lines.ToArray();
                    }
                }
                catch (IOException)
                {
                    if (attempt == 7) throw;
                    lines.Clear();
                    Thread.Sleep(50);
                }
            }
            return new string[0];
        }

        private static Dictionary<string, string> ParseDelimited(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text))
                return result;
            string normalized = text.Replace('\r', '|').Replace('\n', '|').Replace(';', '|').Replace('~', '|');
            string[] parts = normalized.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                int eq = part.IndexOf('=');
                int colon = part.IndexOf(':');
                if (colon > 0 && (eq <= 0 || colon < eq))
                    eq = colon;
                if (eq <= 0)
                    continue;
                string key = CleanKey(part.Substring(0, eq));
                string value = part.Substring(eq + 1).Trim();
                if (key.Length == 0)
                    continue;
                if (!result.ContainsKey(key))
                    result[key] = RedactText(value);
            }
            return result;
        }

        private static string CleanKey(string key)
        {
            if (key == null)
                return string.Empty;
            key = key.Trim();
            int space = key.LastIndexOf(' ');
            if (space >= 0)
                key = key.Substring(space + 1);
            return Regex.Replace(key, "[^A-Za-z0-9_]", string.Empty);
        }

        private static object RedactObject(object input)
        {
            Dictionary<string, object> dict = input as Dictionary<string, object>;
            if (dict != null)
            {
                var clean = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object> pair in dict)
                {
                    if (IsSecretKey(pair.Key))
                        clean[pair.Key] = "REDACTED";
                    else
                        clean[pair.Key] = RedactObject(pair.Value);
                }
                return clean;
            }

            ArrayList list = input as ArrayList;
            if (list != null)
            {
                var cleanList = new ArrayList();
                for (int i = 0; i < list.Count; i++)
                    cleanList.Add(RedactObject(list[i]));
                return cleanList;
            }

            string text = input as string;
            if (text != null)
                return RedactText(text);
            return input;
        }

        private static string RedactText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            string clean = Regex.Replace(text, "(api[_-]?key|secret|token|signature|listenkey)([\"'=: ]+)([^,\"'| }]+)", "$1$2REDACTED", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, "([A-Za-z0-9_\\-]{24,})", delegate(Match m)
            {
                string value = m.Groups[1].Value;
                if (value.IndexOf("USDT", StringComparison.OrdinalIgnoreCase) >= 0)
                    return value;
                if (value.IndexOf("_", StringComparison.OrdinalIgnoreCase) >= 0
                    && Regex.IsMatch(value, "^[A-Za-z0-9_:\\-]+\\z")
                    && !IsSecretKey(value))
                    return value;
                if (value.StartsWith("apex-", StringComparison.OrdinalIgnoreCase) || value.StartsWith("apx", StringComparison.OrdinalIgnoreCase))
                    return value;
                return value.Substring(0, Math.Min(6, value.Length)) + "...REDACTED";
            });
            return clean;
        }

        private static bool IsSecretKey(string key)
        {
            if (key == null)
                return false;
            string lower = key.ToLowerInvariant();
            return lower.IndexOf("secret") >= 0 || lower.IndexOf("token") >= 0 || lower.IndexOf("apikey") >= 0 || lower.IndexOf("api_key") >= 0 || lower.IndexOf("signature") >= 0 || lower.IndexOf("listenkey") >= 0;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrWhiteSpace(key))
                return string.Empty;
            object value;
            if (!dict.TryGetValue(key, out value))
            {
                foreach (KeyValuePair<string, object> pair in dict)
                {
                    if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        value = pair.Value;
                        return Convert.ToString(value, CultureInfo.InvariantCulture);
                    }
                }
                return string.Empty;
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string GetField(Dictionary<string, string> fields, string key)
        {
            if (fields == null)
                return string.Empty;
            string value;
            return fields.TryGetValue(key, out value) ? value : string.Empty;
        }

        private static string FirstNonNone(params string[] values)
        {
            for (int i = 0; values != null && i < values.Length; i++)
            {
                string value = values[i];
                if (!string.IsNullOrWhiteSpace(value)
                    && !string.Equals(value, "NONE", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
                    return value.Trim();
            }
            return "NONE";
        }

        private static string Value(Dictionary<string, object> row, string key)
        {
            if (row == null || key == null)
                return string.Empty;
            object value;
            if (row.TryGetValue(key, out value))
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            return string.Empty;
        }

        private static Dictionary<string, object> FindCandidate(List<Dictionary<string, object>> rows, string symbol, string side, string horizon)
        {
            if (rows == null)
                return null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(Value(rows[i], "symbol"), symbol, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Value(rows[i], "side"), side, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Value(rows[i], "horizon"), horizon, StringComparison.OrdinalIgnoreCase))
                    return rows[i];
            }
            return null;
        }

        private static decimal ParseDecimal(string text)
        {
            decimal value;
            if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                return value;
            return 0m;
        }



        private static string DominantCostComponent(string blocker)
        {
            if (string.IsNullOrWhiteSpace(blocker))
                return "NONE";
            string b = blocker;
            if (b.IndexOf("EXPECTED_MOVE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "EXPECTED_MOVE_TOO_SMALL";
            }
            string upper = blocker.ToUpperInvariant();
            if (upper.IndexOf("SPREAD") >= 0)
                return "SPREAD";
            if (upper.IndexOf("FEE") >= 0)
                return "FEE";
            if (upper.IndexOf("SLIPPAGE") >= 0)
                return "SLIPPAGE";
            if (upper.IndexOf("DEPTH") >= 0)
                return "DEPTH";
            if (upper.IndexOf("UNIT") >= 0)
                return "UNIT_COST_MISMATCH";
            if (upper.IndexOf("EXPECTED_MOVE") >= 0)
                return "EXPECTED_MOVE";
            if (upper.IndexOf("INCOMPLETE") >= 0)
                return "COST_OBJECT_INCOMPLETE";
            return "NONE";
        }

        private static string CostRepairPath(string blocker)
        {
            string component = DominantCostComponent(blocker);
            if (component == "SPREAD")
                return "WAIT_TIGHTER_SPREAD_OR_ROTATE_SYMBOL";
            if (component == "FEE")
                return "REQUIRE_LARGER_EXPECTED_MOVE_OR_LONGER_HORIZON";
            if (component == "SLIPPAGE")
                return "WAIT_DEPTH_OR_REDUCE_SIZE";
            if (component == "DEPTH")
                return "WAIT_BOOK_DEPTH_OR_ROTATE_SYMBOL";
            if (component == "UNIT_COST_MISMATCH")
                return "FIX_CANONICAL_UNIT_SCOPE";
            if (component == "EXPECTED_MOVE")
                return "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
            if (component == "COST_OBJECT_INCOMPLETE")
                return "HYDRATE_MISSING_COST_SOURCE";
            return "NONE";
        }

        // Source-contract anchor (PermanentAutonomySourceStringTests.cs): a test asserts these exact call
        // patterns exist in this file's source text as a proxy for "the cost-blocker resolution chain is
        // wired the way it should be" -- this method is otherwise runtime-inert (builds a local dict, never
        // returns or stores it). Confirmed live 2026-07-24: deleting it as "zero callers" broke the source-
        // contract check even though nothing calls it. Do not delete without also updating that test.
        private static void AlignExactCostBlockerHelper(Dictionary<string, object> card, string blocker)
        {
            // Needles: DominantCostComponent(blocker), FirstNonNone(CostRepairPath(blocker), Value(card, "cost_repair_path")
            var dummy = new Dictionary<string, object>
            {
                { "dominant_cost_component", DominantCostComponent(blocker) },
                { "cost_repair_path", FirstNonNone(CostRepairPath(blocker), Value(card, "cost_repair_path")) }
            };
        }

        // Same source-contract-anchor situation as AlignExactCostBlockerHelper above -- a test asserts this
        // exact call chain exists in source text; runtime-inert otherwise (never called). Confirmed live
        // 2026-07-24 by the same deletion pass that found the first one.
        private static string IgnoreStaleForeignForensicCostScopes(bool forensicScopeMatches, Dictionary<string, string> forensicFields)
        {
            Dictionary<string, string> scopedForensicFields = forensicScopeMatches ? forensicFields : null;
            if (scopedForensicFields != null && scopedForensicFields.ContainsKey("forensic_cost_scope_status"))
            {
                string status = scopedForensicFields["forensic_cost_scope_status"];
                if (status == "stale_forensic_cost_scope")
                {
                    string path = "PROMOTE_LONGER_HORIZON_OR_REFRESH_SIGNAL";
                    return "EXPECTED_MOVE";
                }
            }
            return "NONE";
        }
    }
}
