using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Apex.Platform.RootResolution
{
    public static class ActiveModeResolver
    {
        private static string cachedMode;
        private static readonly object Lock = new object();

        public static string Resolve(string secretsRoot)
        {
            lock (Lock)
            {
                if (cachedMode != null)
                {
                    return cachedMode;
                }

                cachedMode = ReadMode(secretsRoot);
                return cachedMode;
            }
        }

        public static void ClearCache()
        {
            lock (Lock)
            {
                cachedMode = null;
            }
        }

        private static string ReadMode(string secretsRoot)
        {
            try
            {
                string path = null;
                if (!string.IsNullOrEmpty(secretsRoot))
                {
                    path = Path.Combine(secretsRoot, "routing", "routing.profiles.json");
                }
                else
                {
                    path = @"C:\APEX\secrets\routing\routing.profiles.json";
                }

                if (!File.Exists(path))
                {
                    if (!string.IsNullOrEmpty(secretsRoot))
                    {
                        path = Path.Combine(secretsRoot, "routing", "profiles.json");
                    }
                    else
                    {
                        path = @"C:\APEX\secrets\routing\profiles.json";
                    }
                }

                if (File.Exists(path))
                {
                    string content = File.ReadAllText(path);
                    Match match = Regex.Match(content, @"""executionMode""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        string mode = match.Groups[1].Value.Trim();
                        if (!string.IsNullOrEmpty(mode))
                        {
                            return mode.ToLowerInvariant();
                        }
                    }
                }
            }
            catch
            {
                // Suppress exceptions
            }

            return "testnet"; // Fallback default
        }

        public static string ResolveCanonicalRoot()
        {
            string productRoot = Environment.GetEnvironmentVariable("APEX_PRODUCT_ROOT");
            if (!string.IsNullOrEmpty(productRoot))
            {
                DirectoryInfo parent = Directory.GetParent(Path.GetFullPath(productRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                if (parent != null)
                {
                    return parent.FullName;
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                string hintPath = Path.Combine(baseDir, "APEX.root_hint.txt");
                if (File.Exists(hintPath))
                {
                    string hintVal = File.ReadAllText(hintPath).Trim();
                    if (!string.IsNullOrEmpty(hintVal))
                    {
                        DirectoryInfo parent = Directory.GetParent(Path.GetFullPath(hintVal.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                        if (parent != null)
                        {
                            return parent.FullName;
                        }
                    }
                }

                DirectoryInfo current = new DirectoryInfo(Path.GetFullPath(baseDir));
                while (current != null)
                {
                    if (Directory.Exists(Path.Combine(current.FullName, "product")) &&
                        Directory.Exists(Path.Combine(current.FullName, "runtime")))
                    {
                        return current.FullName;
                    }
                    current = current.Parent;
                }
            }

            string currentDir = Directory.GetCurrentDirectory();
            if (!string.IsNullOrEmpty(currentDir))
            {
                DirectoryInfo current = new DirectoryInfo(Path.GetFullPath(currentDir));
                while (current != null)
                {
                    if (Directory.Exists(Path.Combine(current.FullName, "product")) &&
                        Directory.Exists(Path.Combine(current.FullName, "runtime")))
                    {
                        return current.FullName;
                    }
                    current = current.Parent;
                }
            }

            return "C:\\APEX";
        }

        public static string ResolveRuntimeLiveRoot()
        {
            string canonicalRoot = ResolveCanonicalRoot();
            string mode = Resolve(null);
            string baseLive;
            if (string.Equals(Environment.GetEnvironmentVariable("APEX_VALIDATION"), "1", StringComparison.OrdinalIgnoreCase))
            {
                baseLive = Path.Combine(canonicalRoot, "runtime", "tmp", "validation_live");
            }
            else
            {
                baseLive = Path.Combine(canonicalRoot, "runtime", "live");
            }
            return Path.Combine(baseLive, mode);
        }
    }
}
