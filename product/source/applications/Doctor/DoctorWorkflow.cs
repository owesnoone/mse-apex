using System;
using System.Text;
using Apex.Contracts;

namespace Doctor
{
    public sealed class DoctorWorkflow
    {
        public string BuildHealthReport(CanonicalPaths paths, ServiceState serviceState, FirewallState firewallState, AuditSummary auditSummary)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Current Health");
            builder.AppendLine();
            builder.AppendLine("- Product root: " + paths.ProductRoot);
            builder.AppendLine("- Publish root: " + paths.PublishCurrentRoot);
            builder.AppendLine("- Runtime root: " + paths.RuntimeRoot);
            builder.AppendLine("- Firewall pass: " + firewallState.Pass);
            builder.AppendLine("- Service summary: " + serviceState.Summary);
            builder.AppendLine("- Forbidden roots: " + auditSummary.ForbiddenRoots.Count);
            builder.AppendLine("- Timestamp: " + DateTime.UtcNow.ToString("O"));
            if (firewallState.Violations.Count > 0)
            {
                builder.AppendLine("- Violations: " + string.Join(" | ", firewallState.Violations));
            }

            return builder.ToString();
        }
    }
}
