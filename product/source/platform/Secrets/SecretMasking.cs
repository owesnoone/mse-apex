using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Apex.Platform.Secrets
{
    public static class SecretMasking
    {
        public static string MaskText(string text, IEnumerable<string> sensitiveValues = null)
        {
            var masked = text ?? string.Empty;
            foreach (var value in (sensitiveValues ?? new string[0])
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(item => item.Length))
            {
                masked = masked.Replace(value, "***REDACTED***");
            }

            masked = Regex.Replace(masked, "(\"(?:apiKey|apiSecret|botToken|chatId)\"\\s*:\\s*\")[^\"]*(\")", "$1***REDACTED***$2", RegexOptions.IgnoreCase);
            masked = Regex.Replace(masked, "(\\b(?:apiKey|apiSecret|botToken|chatId)\\b\\s*[:=]\\s*)[^\\s,;]+", "$1***REDACTED***", RegexOptions.IgnoreCase);
            masked = Regex.Replace(masked, "bot\\d{6,}:[A-Za-z0-9_-]{20,}", "***REDACTED***", RegexOptions.IgnoreCase);
            masked = Regex.Replace(masked, "(X-MBX-APIKEY\\s*[:=]\\s*)[^\\s,;]+", "$1***REDACTED***", RegexOptions.IgnoreCase);
            return masked;
        }

        public static bool IsPlaceholder(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            var trimmed = value.Trim();
            return trimmed.StartsWith("REPLACE_", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("<", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("CHANGEME", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("TODO", StringComparison.OrdinalIgnoreCase);
        }
    }
}
