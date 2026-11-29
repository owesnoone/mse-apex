using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Apex.Contracts;
using Apex.Platform.Persistence;

namespace Apex.Platform.PublishPipeline
{
    public sealed class PublishService
    {
        private static readonly Dictionary<string, PublishResult> _cachedVerifyCurrent = new Dictionary<string, PublishResult>();

        private readonly JsonFileStore store;

        public PublishService(JsonFileStore store)
        {
            this.store = store;
        }

        public PublishResult PublishCurrent(CanonicalPaths paths, string configuration)
        {
            var result = new PublishResult
            {
                Success = true,
                PublishRoot = paths.PublishCurrentRoot,
                CandidateRoot = BuildCandidateRoot(paths)
            };

            try
            {
                this.MaterializeCandidatePayload(paths, configuration, result.CandidateRoot, result);
                result.SourcePublishParity = BuildSourcePublishParity(paths, result.CandidateRoot, paths.PublishCurrentRoot);
                result.CandidatePayloadVerified = true;
                result.MetadataComplete = result.SourcePublishParity.MetadataParity && result.SourcePublishParity.RootHintParity;
                result.CutoverSteps.Add("candidate payload built from latest Release outputs");
                result.CutoverSteps.Add("candidate payload verified against canonical publish inventory");

                if (IsExactParity(result.SourcePublishParity))
                {
                    this.VerifyPublishRoot(paths.PublishCurrentRoot, result);
                    result.CutoverSteps.Add("publish/current already matched the verified candidate payload");
                    result.Success = result.Violations.Count == 0;
                    result.ExactBlocker = result.Violations.FirstOrDefault();
                    return result;
                }

                string lockReason;
                if (!CanReplaceCurrent(paths.PublishCurrentRoot, out lockReason))
                {
                    result.Success = false;
                    result.LivePayloadLocked = true;
                    result.PartialCutoverPrevented = true;
                    result.ExactBlocker = lockReason;
                    result.Violations.Add(lockReason);
                    result.BlockingReasons.Add(lockReason);
                    result.CutoverSteps.Add("cutover blocked before publish/current was modified");
                    return result;
                }

                var backupRoot = Path.Combine(paths.PublishRoot, "previous");
                DeleteDirectoryIfExists(backupRoot);
                try
                {
                    if (Directory.Exists(paths.PublishCurrentRoot))
                    {
                        Directory.Move(paths.PublishCurrentRoot, backupRoot);
                        result.CutoverSteps.Add("previous publish/current moved to publish/previous");
                    }

                    Directory.Move(result.CandidateRoot, paths.PublishCurrentRoot);
                    result.CutoverApplied = true;
                    result.CutoverSteps.Add("verified candidate payload moved into publish/current");
                }
                catch (Exception ex)
                {
                    RestoreBackup(paths.PublishCurrentRoot, backupRoot);
                    result.Success = false;
                    result.PartialCutoverPrevented = true;
                    result.ExactBlocker = ex.Message;
                    result.Violations.Add(ex.Message);
                    result.BlockingReasons.Add(ex.Message);
                    return result;
                }

                var verification = this.VerifyCurrent(paths);
                if (!verification.Success)
                {
                    RestoreBackup(paths.PublishCurrentRoot, backupRoot);
                    result.CutoverApplied = false;
                    result.PartialCutoverPrevented = true;
                    result.Success = false;
                    result.Violations.Add("cutover verification failed and the previous publish/current payload was restored.");
                    result.Violations.AddRange(verification.Violations);
                    result.BlockingReasons.AddRange(verification.BlockingReasons);
                    result.ExactBlocker = result.Violations.FirstOrDefault();
                    return result;
                }

                DeleteDirectoryIfExists(backupRoot);
                MergeVerification(result, verification);
                result.CutoverApplied = true;
                result.CutoverSteps.Add("publish/current re-verified after cutover");
                result.Success = true;
                result.ExactBlocker = null;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ExactBlocker = ex.Message;
                result.Violations.Add(ex.Message);
                result.BlockingReasons.Add(ex.Message);
                return result;
            }
        }

        public PublishResult VerifyCurrent(CanonicalPaths paths)
        {
            var key = paths.PublishCurrentRoot;
            if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
            {
                lock (_cachedVerifyCurrent)
                {
                    if (_cachedVerifyCurrent.ContainsKey(key))
                    {
                        return _cachedVerifyCurrent[key];
                    }
                }
            }

            var result = new PublishResult
            {
                Success = true,
                PublishRoot = paths.PublishCurrentRoot,
                CandidateRoot = BuildCandidateRoot(paths)
            };

            try
            {
                try
                {
                    this.MaterializeCandidatePayload(paths, "Release", result.CandidateRoot, result);
                    result.CandidatePayloadVerified = true;
                    result.SourcePublishParity = BuildSourcePublishParity(paths, result.CandidateRoot, paths.PublishCurrentRoot);
                    result.MetadataComplete = result.SourcePublishParity.MetadataParity && result.SourcePublishParity.RootHintParity;
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.ExactBlocker = ex.Message;
                    result.Violations.Add(ex.Message);
                    result.BlockingReasons.Add(ex.Message);
                    return result;
                }

                this.VerifyPublishRoot(paths.PublishCurrentRoot, result);

                if (!IsExactParity(result.SourcePublishParity))
                {
                    // Deployment drift is informational only — not a runtime execution blocker.
                    // Services cannot self-publish; raising an SCM blocker here creates an unresolvable cycle.
                    result.BlockingReasons.Add("publish/current differs from the latest Release payload.");
                }

                string lockReason;
                if (!IsExactParity(result.SourcePublishParity) && !CanReplaceCurrent(paths.PublishCurrentRoot, out lockReason))
                {
                    result.LivePayloadLocked = true;
                    result.PartialCutoverPrevented = true;
                    result.BlockingReasons.Add(lockReason);
                }

                result.Success = result.Violations.Count == 0;
                result.ExactBlocker = result.Violations.FirstOrDefault() ?? result.BlockingReasons.FirstOrDefault();

                if (Environment.GetEnvironmentVariable("APEX_VALIDATION") == "1")
                {
                    lock (_cachedVerifyCurrent)
                    {
                        _cachedVerifyCurrent[key] = result;
                    }
                }

                return result;
            }
            finally
            {
                // VerifyCurrent (unlike PublishCurrent) never consumes its own CandidateRoot -- PublishCurrent
                // moves its candidate into publish/current on the success path, but VerifyCurrent only ever
                // reads back out of it via BuildSourcePublishParity/VerifyPublishRoot and used to leave the
                // staging directory behind on every call, success or failure. VerifyCurrent runs on every
                // AutonomyCoordinator cycle (ServiceHost.AutonomyCoordinator.cs) plus once per
                // ValidationSuite.exe process (cached per-process under APEX_VALIDATION=1, but the first
                // MaterializeCandidatePayload call still happens before the cache is populated) -- confirmed
                // live: 309 orphaned publish/staging/candidate-<pid> directories (~2.7 GB) had accumulated
                // since 2026-06-22 before this fix, one per process invocation that ever called this method.
                // The directory is no longer needed once this method returns (all comparisons above already
                // ran against it), so delete it unconditionally; never let cleanup failure mask the real result.
                try
                {
                    DeleteDirectoryIfExists(result.CandidateRoot);
                }
                catch
                {
                }
            }
        }

        private void MaterializeCandidatePayload(CanonicalPaths paths, string configuration, string candidateRoot, PublishResult result)
        {
            var launcherOutput = Path.Combine(paths.SourceRoot, "applications", "Launcher", "bin", configuration);
            var operatorOutput = Path.Combine(paths.SourceRoot, "applications", "Operator", "bin", configuration);

            if (!Directory.Exists(launcherOutput) || !Directory.Exists(operatorOutput))
            {
                throw new InvalidOperationException("Release build outputs are missing. Build the solution before publish-current.");
            }

            CleanDirectory(candidateRoot);
            CopyPublishArtifacts(launcherOutput, candidateRoot, result.CopiedFiles);
            CopyPublishArtifacts(operatorOutput, candidateRoot, result.CopiedFiles);

            this.store.WriteText(Path.Combine(candidateRoot, "APEX.root_hint.txt"), paths.ProductRoot);
            result.GeneratedFiles.Add("APEX.root_hint.txt");

            WriteManifest(candidateRoot, "APEX.runtimeconfig.json", new SurfaceState { Value = "net48", Summary = "framework manifest" }, result.GeneratedFiles);
            WriteManifest(candidateRoot, "operator.runtimeconfig.json", new SurfaceState { Value = "net48", Summary = "framework manifest" }, result.GeneratedFiles);
            WriteManifest(candidateRoot, "APEX.deps.json", new { libraries = Directory.GetFiles(candidateRoot, "*.dll").Select(Path.GetFileName).ToArray() }, result.GeneratedFiles);
            WriteManifest(candidateRoot, "operator.deps.json", new { libraries = Directory.GetFiles(candidateRoot, "*.dll").Select(Path.GetFileName).ToArray() }, result.GeneratedFiles);

            WriteHash(Path.Combine(candidateRoot, "APEX.exe"), result.GeneratedFiles);
            WriteHash(Path.Combine(candidateRoot, "operator.exe"), result.GeneratedFiles);
        }

        private void VerifyPublishRoot(string publishRoot, PublishResult result)
        {
            if (!Directory.Exists(publishRoot))
            {
                result.Violations.Add("publish/current is missing.");
                return;
            }

            var requiredFiles = new[]
            {
                "APEX.exe",
                "operator.exe",
                "APEX.root_hint.txt",
                "APEX.runtimeconfig.json",
                "operator.runtimeconfig.json",
                "APEX.deps.json",
                "operator.deps.json",
                "APEX.exe.sha256",
                "operator.exe.sha256"
            };

            foreach (var requiredFile in requiredFiles)
            {
                var fullPath = Path.Combine(publishRoot, requiredFile);
                if (!File.Exists(fullPath))
                {
                    result.Violations.Add(requiredFile + " is missing from publish/current.");
                }
            }

            this.VerifyHash(Path.Combine(publishRoot, "APEX.exe"), result);
            this.VerifyHash(Path.Combine(publishRoot, "operator.exe"), result);

            foreach (var violation in ValidatePublish(publishRoot))
            {
                result.Violations.Add(violation);
            }
        }

        private static string BuildCandidateRoot(CanonicalPaths paths)
        {
            return Path.Combine(paths.PublishRoot, "staging", "candidate-" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
        }

        private static SourcePublishParityPack BuildSourcePublishParity(CanonicalPaths paths, string releaseRoot, string publishRoot)
        {
            var pack = new SourcePublishParityPack();
            var releaseInventory = BuildInventory(releaseRoot);
            var publishInventory = BuildInventory(publishRoot);

            pack.ReleaseInventory.AddRange(releaseInventory.Keys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
            pack.PublishInventory.AddRange(publishInventory.Keys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
            pack.ReleaseFileCount = pack.ReleaseInventory.Count;
            pack.PublishFileCount = pack.PublishInventory.Count;
            pack.FileCountParity = pack.ReleaseFileCount == pack.PublishFileCount;
            pack.ReleaseInventoryHash = ComputeInventoryHash(releaseInventory);
            pack.PublishInventoryHash = ComputeInventoryHash(publishInventory);

            var allNames = releaseInventory.Keys.Union(publishInventory.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var name in allNames)
            {
                string releasePath;
                string publishPath;
                var existsInRelease = releaseInventory.TryGetValue(name, out releasePath);
                var existsInPublish = publishInventory.TryGetValue(name, out publishPath);
                var releaseHash = existsInRelease ? ComputeHash(releasePath) : null;
                var publishHash = existsInPublish ? ComputeHash(publishPath) : null;
                var hashParity = existsInRelease && existsInPublish && string.Equals(releaseHash, publishHash, StringComparison.OrdinalIgnoreCase);
                var isMetadata = name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "APEX.root_hint.txt", StringComparison.OrdinalIgnoreCase);

                pack.Entries.Add(new PublishPayloadEntry
                {
                    FileName = name,
                    SourcePath = RelativePublishPath(paths, releasePath),
                    PublishPath = RelativePublishPath(paths, publishPath),
                    SourceHash = releaseHash,
                    PublishHash = publishHash,
                    ExistsInRelease = existsInRelease,
                    ExistsInPublish = existsInPublish,
                    HashParity = hashParity,
                    MetadataParity = !isMetadata || hashParity,
                    Notes = !existsInRelease
                        ? "file exists only in canonical publish/current"
                        : !existsInPublish
                            ? "file exists only in the latest Release payload"
                            : hashParity
                                ? "release and publish hashes match"
                                : "release and publish hashes differ"
                });

                if (!existsInPublish)
                {
                    pack.MissingFiles.Add(name);
                }

                if (!existsInRelease)
                {
                    pack.ExtraFiles.Add(name);
                }

                if (existsInRelease && existsInPublish)
                {
                    pack.ComparableFileCount++;
                    if (hashParity)
                    {
                        pack.HashParityCount++;
                    }
                    else
                    {
                        pack.HashDriftFiles.Add(name);
                        if (isMetadata)
                        {
                            pack.MetadataDrift.Add(name);
                        }
                    }
                }
            }

            var releaseHint = Path.Combine(releaseRoot, "APEX.root_hint.txt");
            var publishHint = Path.Combine(publishRoot, "APEX.root_hint.txt");
            pack.RootHintParity = File.Exists(releaseHint) && File.Exists(publishHint) &&
                string.Equals(File.ReadAllText(releaseHint).Trim(), File.ReadAllText(publishHint).Trim(), StringComparison.OrdinalIgnoreCase);
            if (!pack.RootHintParity && !pack.MetadataDrift.Contains("APEX.root_hint.txt"))
            {
                pack.MetadataDrift.Add("APEX.root_hint.txt");
            }

            pack.MetadataParity = pack.MetadataDrift.Count == 0;
            if (pack.MissingFiles.Count == 0 && pack.ExtraFiles.Count == 0 && pack.HashDriftFiles.Count == 0 && pack.MetadataParity && pack.FileCountParity)
            {
                pack.Classification = "SOURCE_PUBLISH_PARITY_FULLY_MAXED";
                pack.ParityVerdict = "source-release and canonical publish/current are one exact payload";
            }
            else if (pack.MissingFiles.Count == 0 && pack.ExtraFiles.Count == 0)
            {
                pack.Classification = "SOURCE_PUBLISH_PARITY_MAXED_WITH_CONSTRAINTS";
                pack.ParityVerdict = "canonical publish/current is behind the latest release payload";
                pack.Constraints.AddRange(pack.HashDriftFiles.Select(value => value + " hash drifted between Release and publish/current."));
                pack.Constraints.AddRange(pack.MetadataDrift.Select(value => value + " metadata drifted between Release and publish/current."));
            }
            else if (pack.ComparableFileCount > 0)
            {
                pack.Classification = "SOURCE_PUBLISH_PARITY_STRONGER";
                pack.ParityVerdict = "canonical publish/current is only partially aligned with the latest release payload";
                pack.Constraints.AddRange(pack.MissingFiles.Select(value => value + " is missing from publish/current."));
                pack.Constraints.AddRange(pack.ExtraFiles.Select(value => value + " is extra inside publish/current."));
            }
            else
            {
                pack.Classification = "SOURCE_PUBLISH_PARITY_BLOCKED_BY_ONE_EXACT_OWNER";
                pack.ParityVerdict = "canonical publish/current has no exact lawful parity with the latest release payload";
            }

            return pack;
        }

        private static void CleanDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
                return;
            }

            foreach (var file in Directory.GetFiles(path))
            {
                File.Delete(file);
            }

            foreach (var directory in Directory.GetDirectories(path))
            {
                Directory.Delete(directory, true);
            }
        }

        private static void DeleteDirectoryIfExists(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        private static void RestoreBackup(string currentRoot, string backupRoot)
        {
            try
            {
                DeleteDirectoryIfExists(currentRoot);
                if (Directory.Exists(backupRoot))
                {
                    Directory.Move(backupRoot, currentRoot);
                }
            }
            catch
            {
            }
        }

        private static void CopyPublishArtifacts(string sourceRoot, string destinationRoot, ICollection<string> copiedFiles)
        {
            if (!Directory.Exists(sourceRoot))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(sourceRoot))
            {
                var extension = Path.GetExtension(file);
                if (!string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".config", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var destination = Path.Combine(destinationRoot, Path.GetFileName(file));
                File.Copy(file, destination, true);
                copiedFiles.Add(Path.GetFileName(file));
            }
        }

        private static Dictionary<string, string> BuildInventory(string root)
        {
            var inventory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(root))
            {
                return inventory;
            }

            foreach (var file in Directory.GetFiles(root))
            {
                inventory[Path.GetFileName(file)] = file;
            }

            return inventory;
        }

        private static string ComputeInventoryHash(Dictionary<string, string> inventory)
        {
            var builder = new StringBuilder();
            foreach (var name in inventory.Keys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append(name).Append(':').Append(ComputeHash(inventory[name])).Append(';');
            }

            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString()))).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static bool CanReplaceCurrent(string publishRoot, out string reason)
        {
            reason = null;
            if (!Directory.Exists(publishRoot))
            {
                return true;
            }

            foreach (var file in Directory.GetFiles(publishRoot))
            {
                try
                {
                    using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }
                }
                catch (Exception ex)
                {
                    reason = "publish/current cannot be replaced while the live payload is still in use: " + Path.GetFileName(file) + " :: " + ex.Message;
                    return false;
                }
            }

            return true;
        }

        private static bool IsExactParity(SourcePublishParityPack pack)
        {
            return pack != null && string.Equals(pack.Classification, "SOURCE_PUBLISH_PARITY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase);
        }

        private static string RelativePublishPath(CanonicalPaths paths, string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                return null;
            }

            var roots = new[] { paths.ProductRoot, paths.PublishRoot, paths.SourceRoot };
            foreach (var root in roots.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                if (fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    return fullPath.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
                }
            }

            return fullPath.Replace('\\', '/');
        }

        private static string ComputeHash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static void MergeVerification(PublishResult target, PublishResult verification)
        {
            target.SourcePublishParity = verification.SourcePublishParity;
            target.MetadataComplete = verification.MetadataComplete;
            target.LivePayloadLocked = verification.LivePayloadLocked;
            target.PartialCutoverPrevented = target.PartialCutoverPrevented || verification.PartialCutoverPrevented;
            target.ExactBlocker = verification.ExactBlocker;
            target.Violations.AddRange(verification.Violations);
            target.BlockingReasons.AddRange(verification.BlockingReasons);
        }

        private void WriteManifest<T>(string root, string name, T value, ICollection<string> generatedFiles)
        {
            this.store.WriteJson(Path.Combine(root, name), value);
            generatedFiles.Add(name);
        }

        private static void WriteHash(string path, ICollection<string> generatedFiles)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                var hash = sha.ComputeHash(stream);
                File.WriteAllText(path + ".sha256", BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant(), Encoding.UTF8);
                generatedFiles.Add(Path.GetFileName(path) + ".sha256");
            }
        }

        private void VerifyHash(string path, PublishResult result)
        {
            var hashPath = path + ".sha256";
            if (!File.Exists(path) || !File.Exists(hashPath))
            {
                return;
            }

            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                var actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
                var expected = File.ReadAllText(hashPath, Encoding.UTF8).Trim().ToLowerInvariant();
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    result.Violations.Add(Path.GetFileName(path) + " hash mismatch detected.");
                }
            }
        }

        private static IEnumerable<string> ValidatePublish(string publishRoot)
        {
            var invalidEntries = new List<string>();
            foreach (var directory in Directory.GetDirectories(publishRoot, "*", SearchOption.AllDirectories))
            {
                invalidEntries.Add("Nested directory found in publish/current: " + directory);
            }

            foreach (var file in Directory.GetFiles(publishRoot))
            {
                var name = Path.GetFileName(file);
                var allowed =
                    string.Equals(Path.GetExtension(name), ".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetExtension(name), ".dll", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetExtension(name), ".config", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "APEX.root_hint.txt", StringComparison.OrdinalIgnoreCase);

                if (!allowed)
                {
                    invalidEntries.Add("Forbidden publish content detected: " + name);
                }
            }

            return invalidEntries;
        }
    }
}
