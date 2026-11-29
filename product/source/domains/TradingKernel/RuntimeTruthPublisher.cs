using Apex.Domains.RuntimeTruth;

namespace Apex.Domains.TradingKernel
{
    public static class RuntimeTruthPublisher
    {
        public static string ProjectCockpitTruth(RuntimeTruthModel truth)
        {
            return CockpitReadModelBuilder.ProjectCompact(truth);
        }
    }
}
