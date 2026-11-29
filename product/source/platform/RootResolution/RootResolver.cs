using System;
using System.IO;
using System.Linq;
using Apex.Contracts;
using Apex.Platform.DiskLayout;

namespace Apex.Platform.RootResolution
{
    public sealed class RootResolver
    {
        private readonly CanonicalLayoutService layoutService;

        public RootResolver(CanonicalLayoutService layoutService)
        {
            this.layoutService = layoutService;
        }

        public CanonicalPaths Resolve(string launchDirectory, bool productionMode)
        {
            var productRoot = Environment.GetEnvironmentVariable("APEX_PRODUCT_ROOT");
            if (!string.IsNullOrWhiteSpace(productRoot))
            {
                return this.Validate(productRoot);
            }

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var pathsToSearch = new[] { launchDirectory, baseDir };
            foreach (var dir in pathsToSearch)
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var hintPath = Path.Combine(dir, "APEX.root_hint.txt");
                if (File.Exists(hintPath))
                {
                    return this.Validate(File.ReadAllText(hintPath).Trim());
                }
            }

            if (productionMode)
            {
                if (!string.IsNullOrWhiteSpace(baseDir))
                {
                    var baseDirNorm = Path.GetFullPath(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (baseDirNorm.EndsWith("product\\publish\\current", StringComparison.OrdinalIgnoreCase) ||
                        baseDirNorm.EndsWith("product/publish/current", StringComparison.OrdinalIgnoreCase))
                    {
                        var parent = Directory.GetParent(baseDirNorm);
                        if (parent != null)
                        {
                            var parent2 = Directory.GetParent(parent.FullName);
                            if (parent2 != null)
                            {
                                return this.Validate(parent2.FullName);
                            }
                        }
                    }
                }

                throw new InvalidOperationException("Production root resolution requires APEX_PRODUCT_ROOT or APEX.root_hint.txt.");
            }

            var developmentRoot = this.FindDevelopmentRoot(launchDirectory);
            if (string.IsNullOrWhiteSpace(developmentRoot))
            {
                throw new InvalidOperationException("Development root resolution failed because no workspace marker was found.");
            }

            return this.Validate(developmentRoot);
        }

        private CanonicalPaths Validate(string productRoot)
        {
            var normalized = Path.GetFullPath(productRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (normalized.IndexOf("\\publish\\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new InvalidOperationException("Publish root cannot become repo root.");
            }

            if (normalized.IndexOf("\\runtime", StringComparison.OrdinalIgnoreCase) >= 0 &&
                normalized.IndexOf("\\runtime\\archives", StringComparison.OrdinalIgnoreCase) < 0 &&
                normalized.IndexOf("/runtime/archives", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException("Runtime root cannot become product root.");
            }

            var paths = this.layoutService.BuildCanonicalPaths(normalized);
            var secretsRootOverride = Environment.GetEnvironmentVariable("APEX_SECRETS_ROOT");
            if (!string.IsNullOrWhiteSpace(secretsRootOverride))
            {
                paths.SecretsRoot = Path.GetFullPath(secretsRootOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            else
            {
                paths.SecretsRoot = this.ResolveSecretsRoot(paths);
            }

            this.ValidateSecretsRoot(paths);
            if (!Directory.Exists(paths.WorkspaceRoot))
            {
                throw new InvalidOperationException("Workspace root is missing.");
            }

            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths.SecretsRoot);
                paths.RuntimeLiveRoot = Path.Combine(paths.RuntimeRoot, "tmp", "validation_live", activeMode);
            }
            else
            {
                var activeMode = Apex.Platform.RootResolution.ActiveModeResolver.Resolve(paths.SecretsRoot);
                paths.RuntimeLiveRoot = Path.Combine(paths.RuntimeRoot, "live", activeMode);
            }

            if (!Directory.Exists(paths.RuntimeLiveRoot))
            {
                Directory.CreateDirectory(paths.RuntimeLiveRoot);
            }

            return paths;
        }

        private string ResolveSecretsRoot(CanonicalPaths paths)
        {
            var driveRoot = Path.GetPathRoot(paths.CanonicalRoot) ?? "C:\\";
            var candidates = new[]
            {
                paths.SecretsRoot,
                Path.Combine(driveRoot, "APEX-SECRETS"),
                Path.Combine(driveRoot, "APEX_SECRETS"),
                Path.Combine(driveRoot, "SECRETS", "APEX")
            };

            var canonicalRoot = Path.GetFullPath(paths.SecretsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var bestCandidate = candidates
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Select(candidate => new
                {
                    Path = Path.GetFullPath(candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    Score = ScoreSecretsRoot(candidate)
                })
                .Where(candidate => candidate.Score > 0)
                .OrderByDescending(candidate => candidate.Score)
                .ThenBy(candidate => string.Equals(candidate.Path, canonicalRoot, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .FirstOrDefault();

            return bestCandidate != null ? bestCandidate.Path : paths.SecretsRoot;
        }

        private static int ScoreSecretsRoot(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !Directory.Exists(candidate))
            {
                return 0;
            }

            var normalized = Path.GetFullPath(candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var score = 1;
            if (File.Exists(Path.Combine(normalized, "binance", "testnet.json"))) score += 8;
            if (File.Exists(Path.Combine(normalized, "binance", "mainnet.json"))) score += 2;
            if (File.Exists(Path.Combine(normalized, "telegram", "bot.json")) || File.Exists(Path.Combine(normalized, "infra", "telegram.json"))) score += 8;
            if (File.Exists(Path.Combine(normalized, "routing", "routing.profiles.json")) || File.Exists(Path.Combine(normalized, "routing", "profiles.json"))) score += 6;
            if (File.Exists(Path.Combine(normalized, "market", "mainnet_route.json"))) score += 4;
            if (File.Exists(Path.Combine(normalized, "local", "overrides.json"))) score += 1;
            return score;
        }

        private void ValidateSecretsRoot(CanonicalPaths paths)
        {
            if (string.IsNullOrWhiteSpace(paths.SecretsRoot))
            {
                throw new InvalidOperationException("Secrets root is missing.");
            }

            var secretsRoot = Path.GetFullPath(paths.SecretsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var forbiddenRoots = new[]
            {
                paths.ProductRoot,
                paths.SourceRoot,
                paths.TestsRoot,
                paths.ToolsRoot,
                paths.DocsRoot,
                paths.PublishRoot,
                paths.RuntimeRoot
            };

            foreach (var forbiddenRoot in forbiddenRoots)
            {
                if (IsUnder(secretsRoot, forbiddenRoot))
                {
                    if (string.Equals(forbiddenRoot, paths.RuntimeRoot, StringComparison.OrdinalIgnoreCase) && IsUnder(secretsRoot, paths.ArchivesRoot))
                    {
                        continue;
                    }
                    throw new InvalidOperationException("Secrets root cannot live under " + forbiddenRoot + ".");
                }
            }
        }

        private static bool IsUnder(string candidate, string root)
        {
            var normalizedCandidate = Path.GetFullPath(candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var normalizedRoot = Path.GetFullPath(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.Equals(normalizedCandidate, normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                   normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private string FindDevelopmentRoot(string launchDirectory)
        {
            var current = new DirectoryInfo(Path.GetFullPath(launchDirectory));
            while (current != null)
            {
                var productCandidate = current.FullName;
                if (File.Exists(Path.Combine(productCandidate, "workspace", "APEX.sln")) && Directory.Exists(Path.Combine(productCandidate, "source")))
                {
                    return productCandidate;
                }

                current = current.Parent;
            }

            return null;
        }
    }
}
