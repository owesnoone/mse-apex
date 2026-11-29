using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Apex.Platform.Serialization;

namespace Apex.Platform.Persistence
{
    public sealed class JsonFileStore
    {
        // ASYNC_WRITE_LAW:
        // Proof-contract writes (40+ files per cycle) must not block the fast loop.
        // WriteJsonAsync / WriteTextAsync enqueue work to a single background thread.
        // Last-write-wins per path: if the same path is queued twice before the thread
        // drains it, only the most-recent content is written (saves unnecessary I/O).
        // The background thread is daemon-like: it will not keep the process alive.

        private static readonly object QueueLock = new object();
        private static readonly Dictionary<string, string> PendingWrites =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> WriteOrder = new Queue<string>();
        private static bool BackgroundRunning = false;

        private readonly SafeJson json;
        private readonly object cacheLock = new object();
        private readonly Dictionary<string, string> textCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public JsonFileStore(SafeJson json)
        {
            this.json = json;
        }

        public void WriteJson<T>(string path, T value)
        {
            this.WriteText(path, this.json.Serialize(value));
        }

        // Non-blocking: serialises immediately (on the caller thread) then enqueues the text.
        // Safe to call from the fast loop for low-priority proof contract writes.
        public void WriteJsonAsync<T>(string path, T value)
        {
            this.WriteTextAsync(path, this.json.Serialize(value));
        }

        public void WriteTextAsync(string path, string content)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            string safeContent = content ?? string.Empty;
            if (IsHotFile(path))
            {
                MmfFileStore.Write(path, safeContent);
            }
            lock (this.cacheLock)
            {
                this.textCache[path] = safeContent;
            }
            lock (QueueLock)
            {
                if (!PendingWrites.ContainsKey(path))
                    WriteOrder.Enqueue(path);
                PendingWrites[path] = safeContent;
                if (!BackgroundRunning)
                {
                    BackgroundRunning = true;
                    var thread = new Thread(DrainQueue);
                    thread.IsBackground = true;
                    thread.Name = "JsonFileStore.AsyncDrain";
                    thread.Start();
                }
            }
        }

        public T ReadJson<T>(string path, T fallback)
        {
            string text = this.ReadText(path, null);
            if (text == null)
            {
                return fallback;
            }

            return this.json.Deserialize<T>(text);
        }

        public bool TryReadJson<T>(string path, out T value)
        {
            value = default(T);
            string text = this.ReadText(path, null);
            if (text == null)
            {
                return false;
            }

            try
            {
                value = this.json.Deserialize<T>(text);
                return true;
            }
            catch
            {
                value = default(T);
                return false;
            }
        }

        public void WriteText(string path, string content)
        {
            if (IsHotFile(path))
            {
                MmfFileStore.Write(path, content);
            }
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var safeContent = content ?? string.Empty;
            lock (this.cacheLock)
            {
                this.textCache[path] = safeContent;
            }

            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                    using (var writer = new StreamWriter(fs, Encoding.UTF8))
                    {
                        writer.Write(safeContent);
                    }
                    return;
                }
                catch (IOException ex)
                {
                    if (attempt == 7)
                    {
                        throw new IOException("Failed to write file after 8 attempts: " + path, ex);
                    }
                    Thread.Sleep(100 * (attempt + 1));
                }
            }
        }

        public string ReadText(string path, string fallback)
        {
            if (string.IsNullOrEmpty(path))
                return fallback;

            if (IsHotFile(path))
            {
                string mmfContent = MmfFileStore.Read(path);
                if (mmfContent != null)
                {
                    lock (this.cacheLock)
                    {
                        this.textCache[path] = mmfContent;
                    }
                    return mmfContent;
                }
            }

            lock (this.cacheLock)
            {
                string cached;
                if (this.textCache.TryGetValue(path, out cached))
                {
                    return cached;
                }
            }

            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var reader = new StreamReader(fs, Encoding.UTF8))
                        {
                            string text = reader.ReadToEnd();
                            lock (this.cacheLock)
                            {
                                this.textCache[path] = text;
                            }
                            return text;
                        }
                    }
                    break;
                }
                catch (IOException)
                {
                    if (attempt == 7) break;
                    Thread.Sleep(50 * (attempt + 1));
                }
            }
            return fallback;
        }

        public void DeleteIfExists(string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                lock (this.cacheLock)
                {
                    this.textCache.Remove(path);
                }
            }
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        public void ClearCache()
        {
            lock (this.cacheLock)
            {
                this.textCache.Clear();
            }
        }

        private static void DrainQueue()
        {
            while (true)
            {
                string path = null;
                string content = null;

                lock (QueueLock)
                {
                    while (WriteOrder.Count > 0)
                    {
                        string candidate = WriteOrder.Dequeue();
                        if (PendingWrites.ContainsKey(candidate))
                        {
                            path = candidate;
                            content = PendingWrites[candidate];
                            PendingWrites.Remove(candidate);
                            break;
                        }
                    }

                    if (path == null)
                    {
                        BackgroundRunning = false;
                        return;
                    }
                }

                // Write outside the lock
                try
                {
                    var directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrWhiteSpace(directory))
                        Directory.CreateDirectory(directory);

                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        try
                        {
                            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                            using (var writer = new StreamWriter(fs, Encoding.UTF8))
                            {
                                writer.Write(content);
                            }
                            break;
                        }
                        catch (IOException)
                        {
                            if (attempt == 7) break;
                            Thread.Sleep(100 * (attempt + 1));
                        }
                    }
                }
                catch { /* non-blocking drain: never crash the background thread */ }
            }
        }

        public static void WaitForQueueToDrain()
        {
            for (int i = 0; i < 400; i++)
            {
                lock (QueueLock)
                {
                    if (WriteOrder.Count == 0 && !BackgroundRunning)
                    {
                        return;
                    }
                }
                Thread.Sleep(25);
            }
        }

        private bool IsHotFile(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            string fileName = Path.GetFileName(path).ToLowerInvariant();
            return fileName == "system_state.json"
                || fileName == "execution_session_state.json"
                || fileName == "runtime_policy_state.json"
                || fileName == "machine_verdict.json"
                || fileName == "next_action.json"
                || fileName == "current_owner.json"
                || fileName == "autonomy_status.json";
        }
    }
}
