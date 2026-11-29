using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Contracts;

namespace Apex.Platform.DiskLayout
{
    public sealed class CanonicalLayoutService
    {
        public CanonicalPaths BuildCanonicalPaths(string productRoot)
        {
            var normalizedProductRoot = Path.GetFullPath(productRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var canonicalRoot = Directory.GetParent(normalizedProductRoot).FullName;

            var tempSecretsRoot = Path.Combine(canonicalRoot, "secrets");
            var secretsEnv = Environment.GetEnvironmentVariable("APEX_SECRETS_ROOT");
            if (!string.IsNullOrWhiteSpace(secretsEnv))
            {
                tempSecretsRoot = Path.GetFullPath(secretsEnv.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(tempSecretsRoot);

            string liveRoot;
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                liveRoot = Path.Combine(canonicalRoot, "runtime", "tmp", "validation_live", activeMode);
            }
            else
            {
                liveRoot = Path.Combine(canonicalRoot, "runtime", "live", activeMode);
            }

            return new CanonicalPaths
            {
                CanonicalRoot = canonicalRoot,
                ProductRoot = normalizedProductRoot,
                SourceRoot = Path.Combine(normalizedProductRoot, "source"),
                TestsRoot = Path.Combine(normalizedProductRoot, "tests"),
                ToolsRoot = Path.Combine(normalizedProductRoot, "tools"),
                DocsRoot = Path.Combine(normalizedProductRoot, "docs"),
                StaticContractsRoot = Path.Combine(normalizedProductRoot, "contracts"),
                ConfigurationRoot = Path.Combine(normalizedProductRoot, "configuration"),
                PublishRoot = Path.Combine(normalizedProductRoot, "publish"),
                PublishCurrentRoot = Path.Combine(normalizedProductRoot, "publish", "current"),
                WorkspaceRoot = Path.Combine(normalizedProductRoot, "workspace"),
                RuntimeRoot = Path.Combine(canonicalRoot, "runtime"),
                RuntimeLiveRoot = liveRoot,
                RuntimeControlRoot = Path.Combine(canonicalRoot, "runtime", "control"),
                RuntimeLogsRoot = Path.Combine(canonicalRoot, "runtime", "logs"),
                // Mode-scoped 2026-07-24: proofs/reports/discovery are the legacy Court/Owner/Tier
                // pipeline's own per-cycle OUTPUT (what did THIS mode's last cycle decide), same category as
                // RuntimeLiveRoot above -- unlike control (global policy), replay (mode-independent backtest
                // evaluation) and exports (filesystem introspection), which correctly stay unscoped because
                // they are not per-mode data. Mirrors RuntimeLiveRoot's existing mode segment exactly.
                RuntimeProofsRoot = string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase) ? Path.Combine(canonicalRoot, "runtime", "tmp", "validation_proofs", activeMode) : Path.Combine(canonicalRoot, "runtime", "proofs", activeMode),
                RuntimeReportsRoot = Path.Combine(canonicalRoot, "runtime", "reports", activeMode),
                RuntimeReplayRoot = Path.Combine(canonicalRoot, "runtime", "replay"),
                RuntimeDiscoveryRoot = Path.Combine(canonicalRoot, "runtime", "discovery", activeMode),
                RuntimeExportsRoot = Path.Combine(canonicalRoot, "runtime", "exports"),
                RuntimeTmpRoot = Path.Combine(canonicalRoot, "runtime", "tmp"),
                SecretsRoot = Path.Combine(canonicalRoot, "secrets"),
                ArchivesRoot = Path.Combine(canonicalRoot, "archives")
            };
        }

        public AllowlistPolicy BuildAllowlist(CanonicalPaths paths)
        {
            return new AllowlistPolicy
            {
                AllowedRoots = new List<string>
                {
                    paths.CanonicalRoot,
                    paths.ProductRoot,
                    paths.RuntimeRoot,
                    paths.SecretsRoot,
                    paths.ArchivesRoot
                },
                ForbiddenRootNames = new List<string>
                {
                    "bin",
                    "runtime",
                    "operator",
                    "publish"
                },
                SuspiciousTokens = new List<string>
                {
                    "apex",
                    "operator",
                    "runtime",
                    "proof",
                    "report",
                    "log"
                }
            };
        }

        public void EnsureNamedSkeleton(CanonicalPaths paths)
        {
            var requiredDirectories = new[]
            {
                paths.ProductRoot,
                paths.SourceRoot,
                paths.TestsRoot,
                paths.ToolsRoot,
                paths.DocsRoot,
                paths.StaticContractsRoot,
                paths.ConfigurationRoot,
                paths.PublishRoot,
                paths.PublishCurrentRoot,
                paths.WorkspaceRoot,
                paths.RuntimeRoot,
                paths.RuntimeLiveRoot,
                paths.RuntimeControlRoot,
                Path.Combine(paths.RuntimeLogsRoot, "launcher"),
                Path.Combine(paths.RuntimeLogsRoot, "operator"),
                Path.Combine(paths.RuntimeLogsRoot, "services"),
                paths.RuntimeProofsRoot,
                paths.RuntimeReportsRoot,
                Path.Combine(paths.RuntimeReplayRoot, "current"),
                Path.Combine(paths.RuntimeReplayRoot, "baseline"),
                paths.RuntimeDiscoveryRoot,
                paths.RuntimeExportsRoot,
                paths.RuntimeTmpRoot,
                Path.Combine(paths.SecretsRoot, "binance"),
                Path.Combine(paths.SecretsRoot, "telegram"),
                Path.Combine(paths.SecretsRoot, "routing"),
                Path.Combine(paths.SecretsRoot, "local"),
                paths.ArchivesRoot
            };

            foreach (var directory in requiredDirectories)
            {
                Directory.CreateDirectory(directory);
            }
        }

        public bool IsAllowlistedPath(string path, AllowlistPolicy policy)
        {
            var fullPath = Path.GetFullPath(path);
            return policy.AllowedRoots.Any(root =>
            {
                var fullRoot = Path.GetFullPath(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                       fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            });
        }

        public List<string> EnumerateForbiddenRoots(CanonicalPaths paths, AllowlistPolicy policy)
        {
            var violations = new List<string>();
            var driveRoot = Path.GetPathRoot(paths.CanonicalRoot);

            foreach (var directory in SafeEnumerateDirectories(driveRoot))
            {
                if (this.IsAllowlistedPath(directory, policy))
                {
                    continue;
                }

                var name = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar));
                if (policy.ForbiddenRootNames.Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)) ||
                    policy.SuspiciousTokens.Any(token => name.StartsWith(token, StringComparison.OrdinalIgnoreCase)))
                {
                    violations.Add(directory);
                }
            }

            foreach (var file in SafeEnumerateFiles(driveRoot))
            {
                if (this.IsAllowlistedPath(file, policy))
                {
                    continue;
                }

                var name = Path.GetFileName(file);
                if (name.StartsWith("APEX", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("operator", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(file);
                }
            }

            return violations.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public DiskInventory ScanDirectory(string root)
        {
            var inventory = new DiskInventory { Path = root };
            if (!Directory.Exists(root) && !File.Exists(root))
            {
                return inventory;
            }

            if (File.Exists(root))
            {
                var fileInfo = new FileInfo(root);
                inventory.FileCount = 1;
                inventory.SizeBytes = fileInfo.Length;
                return inventory;
            }

            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                var current = pending.Pop();
                inventory.DirectoryCount += 1;

                foreach (var file in SafeEnumerateFiles(current))
                {
                    inventory.FileCount += 1;
                    try
                    {
                        inventory.SizeBytes += new FileInfo(file).Length;
                    }
                    catch
                    {
                    }
                }

                foreach (var directory in SafeEnumerateDirectories(current))
                {
                    pending.Push(directory);
                }
            }

            inventory.DirectoryCount = Math.Max(0, inventory.DirectoryCount - 1);
            return inventory;
        }

        private static IEnumerable<string> SafeEnumerateDirectories(string root)
        {
            try
            {
                return Directory.Exists(root) ? Directory.GetDirectories(root) : new string[0];
            }
            catch
            {
                return new string[0];
            }
        }

        private static IEnumerable<string> SafeEnumerateFiles(string root)
        {
            try
            {
                return Directory.Exists(root) ? Directory.GetFiles(root) : new string[0];
            }
            catch
            {
                return new string[0];
            }
        }
    }
}
