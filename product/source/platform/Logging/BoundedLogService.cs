using System;
using System.IO;
using Apex.Contracts;
using Apex.Platform.Secrets;

namespace Apex.Platform.Logging
{
    public sealed class BoundedLogService
    {
        public void WriteCurrent(string channelRoot, string message, RuntimePolicy policy)
        {
            this.Append(Path.Combine(channelRoot, "current.log"), Path.Combine(channelRoot, "previous.log"), message, policy.MaxLogBytes);
        }

        public void WriteCurrent(string channelRoot, string logFileName, string message, RuntimePolicy policy)
        {
            this.Append(Path.Combine(channelRoot, logFileName ?? "current.log"), Path.Combine(channelRoot, (logFileName != null ? Path.GetFileNameWithoutExtension(logFileName) + "-prev" + Path.GetExtension(logFileName) : "previous.log")), message, policy.MaxLogBytes);
        }

        public void WriteError(string channelRoot, string message, RuntimePolicy policy)
        {
            this.Append(Path.Combine(channelRoot, "error.log"), null, message, policy.MaxLogBytes);
        }

        public void WriteError(string channelRoot, string logFileName, string message, RuntimePolicy policy)
        {
            this.Append(Path.Combine(channelRoot, logFileName ?? "error.log"), null, message, policy.MaxLogBytes);
        }

        private void Append(string path, string previousPath, string message, int maxBytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > maxBytes)
                    {
                        if (!string.IsNullOrWhiteSpace(previousPath))
                        {
                            File.Copy(path, previousPath, true);
                        }

                        File.Delete(path);
                    }

                    var line = string.Format("[{0:O}] {1}{2}", DateTime.UtcNow, SecretMasking.MaskText(message), Environment.NewLine);
                    using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (var writer = new StreamWriter(stream))
                    {
                        writer.Write(line);
                    }
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 4)
                        return;
                    System.Threading.Thread.Sleep(50 * (attempt + 1));
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt == 4)
                        return;
                    System.Threading.Thread.Sleep(50 * (attempt + 1));
                }
            }
        }
    }
}
