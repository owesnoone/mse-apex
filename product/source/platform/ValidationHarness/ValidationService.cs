using System.Linq;
using Apex.Contracts;
using Apex.Platform.Persistence;

namespace Apex.Platform.ValidationHarness
{
    public sealed class ValidationService
    {
        private readonly JsonFileStore store;

        public ValidationService(JsonFileStore store)
        {
            this.store = store;
        }

        public ValidationSummary Persist(CanonicalPaths paths, ValidationSummary summary)
        {
            summary.PassedCount = summary.Cases.Count(item => item.Passed);
            summary.FailedCount = summary.Cases.Count(item => !item.Passed);
            summary.Passed = summary.FailedCount == 0;
            this.store.WriteJson(System.IO.Path.Combine(paths.RuntimeProofsRoot, "validation_summary.json"), summary);
            return summary;
        }
    }
}
