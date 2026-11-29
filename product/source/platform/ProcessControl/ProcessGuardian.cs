using System;
using System.IO;

namespace Apex.Platform.ProcessControl
{
    public sealed class ProcessGuardian : IDisposable
    {
        private FileStream lockStream;

        public bool TryAcquire(string lockPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath));

            try
            {
                this.lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public void Touch()
        {
            if (this.lockStream != null)
            {
                try
                {
                    this.lockStream.SetLength(0);
                    this.lockStream.Flush(true);
                }
                catch { }
            }
        }

        public void Dispose()
        {
            if (this.lockStream != null)
            {
                this.lockStream.Dispose();
            }
        }
    }
}
