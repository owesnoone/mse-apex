using System.Collections.Generic;

namespace Apex.Contracts
{
    public sealed class PublishPayloadEntry
    {
        public string FileName { get; set; }
        public string SourcePath { get; set; }
        public string PublishPath { get; set; }
        public string SourceHash { get; set; }
        public string PublishHash { get; set; }
        public bool ExistsInRelease { get; set; }
        public bool ExistsInPublish { get; set; }
        public bool HashParity { get; set; }
        public bool MetadataParity { get; set; }
        public string Notes { get; set; }
    }

    public sealed class SourcePublishParityPack
    {
        public SourcePublishParityPack()
        {
            this.Entries = new List<PublishPayloadEntry>();
            this.ReleaseInventory = new List<string>();
            this.PublishInventory = new List<string>();
            this.MissingFiles = new List<string>();
            this.ExtraFiles = new List<string>();
            this.HashDriftFiles = new List<string>();
            this.MetadataDrift = new List<string>();
            this.Constraints = new List<string>();
        }

        public string Classification { get; set; }
        public string ReleaseInventoryHash { get; set; }
        public string PublishInventoryHash { get; set; }
        public int ReleaseFileCount { get; set; }
        public int PublishFileCount { get; set; }
        public int HashParityCount { get; set; }
        public int ComparableFileCount { get; set; }
        public bool FileCountParity { get; set; }
        public bool RootHintParity { get; set; }
        public bool MetadataParity { get; set; }
        public string ParityVerdict { get; set; }
        public List<PublishPayloadEntry> Entries { get; set; }
        public List<string> ReleaseInventory { get; set; }
        public List<string> PublishInventory { get; set; }
        public List<string> MissingFiles { get; set; }
        public List<string> ExtraFiles { get; set; }
        public List<string> HashDriftFiles { get; set; }
        public List<string> MetadataDrift { get; set; }
        public List<string> Constraints { get; set; }
    }

    public sealed class PublishResult
    {
        public PublishResult()
        {
            this.CopiedFiles = new List<string>();
            this.GeneratedFiles = new List<string>();
            this.Violations = new List<string>();
            this.CutoverSteps = new List<string>();
            this.BlockingReasons = new List<string>();
            this.SourcePublishParity = new SourcePublishParityPack();
        }

        public bool Success { get; set; }
        public string PublishRoot { get; set; }
        public string CandidateRoot { get; set; }
        public bool CandidatePayloadVerified { get; set; }
        public bool CutoverApplied { get; set; }
        public bool PartialCutoverPrevented { get; set; }
        public bool LivePayloadLocked { get; set; }
        public bool MetadataComplete { get; set; }
        public string ExactBlocker { get; set; }
        public List<string> CopiedFiles { get; set; }
        public List<string> GeneratedFiles { get; set; }
        public List<string> CutoverSteps { get; set; }
        public List<string> BlockingReasons { get; set; }
        public List<string> Violations { get; set; }
        public SourcePublishParityPack SourcePublishParity { get; set; }
    }
}
