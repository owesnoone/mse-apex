using Apex.Contracts;

namespace Apex.Domains.ExecutionSafety
{
    public static class ExposureClassifier
    {
        public static bool IsFlatOrKnownOwn(ExecutionSessionState session)
        {
            string exposure = ExchangeReadbackGuard.ClassifyExposure(session);
            return string.Equals(exposure, "FLAT_OR_NONE", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(exposure, "KNOWN_OWN_MANAGED", System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
