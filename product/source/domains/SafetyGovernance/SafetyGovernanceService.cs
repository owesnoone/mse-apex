using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Apex.Contracts;
using Apex.Platform.DiskLayout;

namespace Apex.Domains.SafetyGovernance
{
    public sealed class SafetyGovernanceService
    {
        private readonly CanonicalLayoutService layoutService;

        public SafetyGovernanceService(CanonicalLayoutService layoutService)
        {
            this.layoutService = layoutService;
        }

        public FirewallState Evaluate(CanonicalPaths paths, ServiceState serviceState, AllowlistPolicy allowlist)
        {
            var firewall = new FirewallState
            {
                ExecutablePath = serviceState.Identities.Count == 0 ? string.Empty : serviceState.Identities[0].BinaryPath,
                Summary = serviceState.Summary,
                Pass = serviceState.FirewallPass,
                Violations = serviceState.Violations.ToList()
            };

            if (HasPublishRecursion(paths.PublishCurrentRoot))
            {
                firewall.Violations.Add("Publish recursion detected.");
            }

            if (paths.RuntimeRoot.StartsWith(paths.PublishCurrentRoot, StringComparison.OrdinalIgnoreCase))
            {
                firewall.Violations.Add("Runtime root drifted under publish/current.");
            }

            if (SecretsLeaked(paths))
            {
                firewall.Violations.Add("Secrets leaked into logs, proofs, or reports.");
            }

            var forbiddenRoots = this.layoutService.EnumerateForbiddenRoots(paths, allowlist);
            if (forbiddenRoots.Count > 0)
            {
                firewall.Violations.Add("Forbidden external roots remain present.");
            }

            firewall.Pass = firewall.Violations.Count == 0;
            firewall.Summary = firewall.Pass ? "safety governance PASS" : "safety governance FAIL";
            return firewall;
        }

        private static bool HasPublishRecursion(string publishRoot)
        {
            if (!Directory.Exists(publishRoot))
            {
                return false;
            }

            try
            {
                return Directory.GetDirectories(publishRoot, "*", SearchOption.AllDirectories)
                    .Any(directory => directory.IndexOf("\\publish\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      directory.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch
            {
                return true;
            }
        }

        private static readonly Regex JsonSecretFieldPattern = new Regex("\"(?:apiKey|apiSecret|botToken|chatId)\"\\s*:\\s*\"(?!\\*\\*\\*REDACTED\\*\\*\\*|REPLACE_|<|TODO|CHANGEME)[^\"]+\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex InlineSecretFieldPattern = new Regex("\\b(?:apiKey|apiSecret|botToken|chatId)\\b\\s*[:=]\\s*(?!\\*\\*\\*REDACTED\\*\\*\\*|REPLACE_|<|TODO|CHANGEME)[^\\s,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex BotTokenPattern = new Regex("bot\\d{6,}:[A-Za-z0-9_-]{20,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MbxHeaderPattern = new Regex("X-MBX-APIKEY\\s*[:=]\\s*(?!\\*\\*\\*REDACTED\\*\\*\\*|REPLACE_)[^\\s,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static bool SecretsLeaked(CanonicalPaths paths)
        {
            return DirectoryContainsUnmaskedSecrets(paths.RuntimeReportsRoot) ||
                   DirectoryContainsUnmaskedSecrets(paths.RuntimeProofsRoot) ||
                   DirectoryContainsUnmaskedSecrets(paths.RuntimeLogsRoot);
        }

        private static bool DirectoryContainsUnmaskedSecrets(string root)
        {
            if (!Directory.Exists(root))
            {
                return false;
            }

            try
            {
                foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    var content = File.ReadAllText(file);
                    if (ContainsUnmaskedSecret(content))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static bool ContainsUnmaskedSecret(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return false;
            }

            return JsonSecretFieldPattern.IsMatch(content) ||
                   InlineSecretFieldPattern.IsMatch(content) ||
                   BotTokenPattern.IsMatch(content) ||
                   MbxHeaderPattern.IsMatch(content);
        }
    }
}
