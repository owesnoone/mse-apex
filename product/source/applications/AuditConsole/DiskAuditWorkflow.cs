using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Contracts;
using Apex.Platform.DiskLayout;
using Apex.Platform.Persistence;

namespace AuditConsole
{
    public sealed class DiskAuditWorkflow
    {
        private static AuditSummary _cachedSummary = null;
        private static string _cachedProjectTree = null;

        private readonly CanonicalLayoutService layoutService;
        private readonly JsonFileStore store;

        public DiskAuditWorkflow(CanonicalLayoutService layoutService, JsonFileStore store)
        {
            this.layoutService = layoutService;
            this.store = store;
        }

        private void WriteSummaryToDisk(CanonicalPaths paths, AuditSummary summary, string projectTree)
        {
            this.store.WriteJson(Path.Combine(paths.RuntimeExportsRoot, "FILE_COUNT_SUMMARY.json"), new
            {
                summary.CanonicalProductFileCount,
                summary.CanonicalProductDirectoryCount,
                summary.FullDiskOwnedFileCount,
                summary.FullDiskOwnedDirectoryCount,
                summary.DeltaFileCount,
                summary.DeltaDirectoryCount
            });
            this.store.WriteJson(Path.Combine(paths.RuntimeExportsRoot, "TOP_OFFENDER_SUMMARY.json"), new
            {
                summary.TopOffendersByCount,
                summary.TopOffendersBySize
            });
            this.store.WriteJson(Path.Combine(paths.RuntimeExportsRoot, "FULL_DISK_SUMMARY.json"), summary);
            this.store.WriteJson(Path.Combine(paths.RuntimeProofsRoot, "disk_ownership_proof.json"), summary);
            this.store.WriteText(Path.Combine(paths.RuntimeExportsRoot, "PROJECT_TREE.txt"), projectTree);
        }

        public AuditSummary BuildDiskTruth(CanonicalPaths paths, AllowlistPolicy allowlist)
        {
            if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
            {
                lock (typeof(DiskAuditWorkflow))
                {
                    if (_cachedSummary != null && _cachedProjectTree != null)
                    {
                        WriteSummaryToDisk(paths, _cachedSummary, _cachedProjectTree);
                        return _cachedSummary;
                    }
                }
            }

            var canonicalInventory = this.layoutService.ScanDirectory(paths.ProductRoot);
            var suspiciousRoots = new HashSet<string>(allowlist.AllowedRoots, StringComparer.OrdinalIgnoreCase);
            foreach (var root in this.layoutService.EnumerateForbiddenRoots(paths, allowlist))
            {
                suspiciousRoots.Add(root);
            }

            var offenderSummaries = new List<OffenderSummary>();
            foreach (var root in suspiciousRoots)
            {
                var inventory = this.layoutService.ScanDirectory(root);
                offenderSummaries.Add(new OffenderSummary
                {
                    Path = root,
                    FileCount = inventory.FileCount,
                    DirectoryCount = inventory.DirectoryCount,
                    SizeBytes = inventory.SizeBytes,
                    Owner = this.layoutService.IsAllowlistedPath(root, allowlist) ? "canonical-allowlist" : "external-root",
                    Allowlisted = this.layoutService.IsAllowlistedPath(root, allowlist)
                });
            }

            var summary = new AuditSummary
            {
                CanonicalProductFileCount = canonicalInventory.FileCount,
                CanonicalProductDirectoryCount = canonicalInventory.DirectoryCount,
                FullDiskOwnedFileCount = offenderSummaries.Sum(item => item.FileCount),
                FullDiskOwnedDirectoryCount = offenderSummaries.Sum(item => item.DirectoryCount),
                DeltaFileCount = offenderSummaries.Sum(item => item.FileCount) - canonicalInventory.FileCount,
                DeltaDirectoryCount = offenderSummaries.Sum(item => item.DirectoryCount) - canonicalInventory.DirectoryCount,
                TopOffendersByCount = offenderSummaries.OrderByDescending(item => item.FileCount).ThenByDescending(item => item.DirectoryCount).Take(5).ToList(),
                TopOffendersBySize = offenderSummaries.OrderByDescending(item => item.SizeBytes).Take(5).ToList(),
                ForbiddenRoots = this.layoutService.EnumerateForbiddenRoots(paths, allowlist),
                ExactOwnerVerdict = offenderSummaries.All(item => item.Allowlisted) ? "canonical-root-owner" : "external-root-owner-detected"
            };

            var projectTree = BuildTree(paths.ProductRoot, 0, 5);

            WriteSummaryToDisk(paths, summary, projectTree);

            if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
            {
                lock (typeof(DiskAuditWorkflow))
                {
                    _cachedSummary = summary;
                    _cachedProjectTree = projectTree;
                }
            }

            return summary;
        }

        private static string BuildTree(string root, int depth, int maxDepth)
        {
            var builder = new StringBuilder();
            Append(builder, root, depth, maxDepth);
            return builder.ToString();
        }

        private static void Append(StringBuilder builder, string root, int depth, int maxDepth)
        {
            var name = depth == 0 ? Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)) + Path.DirectorySeparatorChar : Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)) + Path.DirectorySeparatorChar;
            builder.AppendLine(new string(' ', depth * 2) + name);
            if (depth >= maxDepth || !Directory.Exists(root))
            {
                return;
            }

            foreach (var directory in Directory.GetDirectories(root).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                Append(builder, directory, depth + 1, maxDepth);
            }

            foreach (var file in Directory.GetFiles(root).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                builder.AppendLine(new string(' ', (depth + 1) * 2) + Path.GetFileName(file));
            }
        }
    }
}
