using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Apex.Platform.Persistence
{
    public static class MmfFileStore
    {
        private const int MaxStateSize = 16 * 1024 * 1024; // 16 MB

        private static readonly bool CanUseGlobal = CheckGlobalSupport();

        private static bool CheckGlobalSupport()
        {
            try
            {
                using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    var principal = new System.Security.Principal.WindowsPrincipal(identity);
                    if (!principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                    {
                        return false;
                    }
                }
            }
            catch
            {
                return false;
            }

            try
            {
                string probeName = "Global\\apex_mmf_probe_test_v16_" + Guid.NewGuid().ToString("N");
                using (var mmf = MemoryMappedFile.CreateOrOpen(probeName, 1024))
                {
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetMapName(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            string name = Path.GetFileName(path).ToLowerInvariant();

            string modePrefix = "";
            try
            {
                string dirName = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dirName))
                {
                    string parentDir = Path.GetFileName(dirName).ToLowerInvariant();
                    if (parentDir == "testnet" || parentDir == "mainnet_paper" || parentDir == "mainnet")
                    {
                        modePrefix = parentDir + "_";
                    }
                }
            }
            catch
            {
            }

            if (path.IndexOf("validation_live", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf("tmp\\validation", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                name = "val_" + name;
            }
            string prefix = CanUseGlobal ? "Global\\" : "";
            return prefix + "apex_mmf_v16_" + modePrefix + name.Replace(".", "_");
        }

        private static readonly System.Collections.Generic.Dictionary<string, MemoryMappedFile> ActiveMaps =
            new System.Collections.Generic.Dictionary<string, MemoryMappedFile>(StringComparer.OrdinalIgnoreCase);
        private static readonly object MapLock = new object();

        private static MemoryMappedFile GetOrCreateMmf(string mapName)
        {
            lock (MapLock)
            {
                MemoryMappedFile mmf;
                if (!ActiveMaps.TryGetValue(mapName, out mmf))
                {
                    try
                    {
                        mmf = MemoryMappedFile.OpenExisting(mapName);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        var security = new MemoryMappedFileSecurity();
                        security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(
                            new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                            MemoryMappedFileRights.FullControl,
                            AccessControlType.Allow));
                        mmf = MemoryMappedFile.CreateOrOpen(
                            mapName,
                            MaxStateSize,
                            MemoryMappedFileAccess.ReadWrite,
                            MemoryMappedFileOptions.None,
                            security,
                            HandleInheritability.None);
                    }
                    ActiveMaps[mapName] = mmf;
                }
                return mmf;
            }
        }

        public static void Write(string path, string content)
        {
            if (string.IsNullOrEmpty(path))
                return;

            string mapName = GetMapName(path);
            if (mapName == null)
                return;

            byte[] bytes = Encoding.UTF8.GetBytes(content ?? string.Empty);
            if (bytes.Length > MaxStateSize - 4)
            {
                Array.Resize(ref bytes, MaxStateSize - 4);
            }

            try
            {
                MemoryMappedFile mmf = GetOrCreateMmf(mapName);
                using (var accessor = mmf.CreateViewAccessor(0, MaxStateSize))
                {
                    accessor.Write(0, bytes.Length);
                    accessor.WriteArray(4, bytes, 0, bytes.Length);
                }
            }
            catch (Exception)
            {
                if (mapName.StartsWith("Global\\"))
                {
                    string localMapName = mapName.Substring(7);
                    try
                    {
                        MemoryMappedFile mmf = GetOrCreateMmf(localMapName);
                        using (var accessor = mmf.CreateViewAccessor(0, MaxStateSize))
                        {
                            accessor.Write(0, bytes.Length);
                            accessor.WriteArray(4, bytes, 0, bytes.Length);
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore write failure to avoid crashing fast loop
                    }
                }
            }
        }

        public static string Read(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            string mapName = GetMapName(path);
            if (mapName == null)
                return null;

            string content = TryReadMmf(mapName);
            if (content == null && mapName.StartsWith("Global\\"))
            {
                content = TryReadMmf(mapName.Substring(7));
            }
            return content;
        }

        private static string TryReadMmf(string mapName)
        {
            try
            {
                MemoryMappedFile mmf = GetOrCreateMmf(mapName);
                using (var accessor = mmf.CreateViewAccessor(0, MaxStateSize))
                {
                    int length;
                    accessor.Read(0, out length);
                    if (length <= 0 || length > MaxStateSize - 4)
                        return null;

                    byte[] bytes = new byte[length];
                    accessor.ReadArray(4, bytes, 0, length);
                    return Encoding.UTF8.GetString(bytes);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
