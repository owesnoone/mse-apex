using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class DiskInventory
    {
        public string Path { get; set; }
        public long FileCount { get; set; }
        public long DirectoryCount { get; set; }
        public long SizeBytes { get; set; }
    }

    public sealed class OffenderSummary
    {
        public string Path { get; set; }
        public long FileCount { get; set; }
        public long DirectoryCount { get; set; }
        public long SizeBytes { get; set; }
        public string Owner { get; set; }
        public bool Allowlisted { get; set; }
    }

    public sealed class AuditSummary
    {
        public AuditSummary()
        {
            this.TopOffendersByCount = new List<OffenderSummary>();
            this.TopOffendersBySize = new List<OffenderSummary>();
            this.ForbiddenRoots = new List<string>();
        }

        public long CanonicalProductFileCount { get; set; }
        public long CanonicalProductDirectoryCount { get; set; }
        public long FullDiskOwnedFileCount { get; set; }
        public long FullDiskOwnedDirectoryCount { get; set; }
        public long DeltaFileCount { get; set; }
        public long DeltaDirectoryCount { get; set; }
        public List<OffenderSummary> TopOffendersByCount { get; set; }
        public List<OffenderSummary> TopOffendersBySize { get; set; }
        public List<string> ForbiddenRoots { get; set; }
        public string ExactOwnerVerdict { get; set; }
    }
}
