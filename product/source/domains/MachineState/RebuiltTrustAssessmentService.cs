using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Apex.Contracts;

namespace Apex.Domains.MachineState
{
    // TRUST-LAYER DEMOLITION (2026-08-06).
    //
    // Assess() was a single ~1,450-line method chaining several hundred Build*Pack calls across three
    // partial files totalling 15,631 lines, populating a RebuiltTrustStatus with roughly a hundred
    // verdict surfaces. What justified removing it, measured rather than assumed:
    //
    //   * Only TWO fields had a consumer outside this assembly -- CommandCompleteness and
    //     SurfaceCompleteness, passed to MultiEdgeProductDomination, which reads nothing from them
    //     but .Classification and .StaleSurfaces. The six ExecutionFlowService branches that used the
    //     rest were removed in slice 1.
    //   * The 85 validation tests covering this layer are TAUTOLOGICAL. The one named "canonical
    //     publish converges to source authority" compares no binaries and hashes nothing; it asserts
    //     that a classification string is non-empty and a list is non-empty -- that this code ran,
    //     not that anything it claims is true. Same shape for "live payload converges to canonical
    //     publish" and the other 83.
    //   * The genuine invariant those names promise DOES exist, independently, and survives:
    //     Verify-APEXRuntime.ps1 :: publish_parity SHA256-compares Apex.Contracts.dll,
    //     Apex.Platform.dll, Apex.Domains.dll and APEX.exe between Release and publish/current.
    //   * It never gated trading. Real limits live in edge_library.json (circuitBreaker,
    //     maxGrossExposurePct, maxConcurrent, symbolLiquidityCap) and are applied by
    //     FastLoopOrchestrator, which has never consulted any of this.
    //   * Its verdicts were partly TEST FIXTURE: until today the deploy ran ValidationSuite against
    //     the real runtime/live root, overwriting 49 state files, which this evaluator then read back
    //     as evidence about the live machine.
    //
    // So: fifteen thousand lines producing a confident verdict about itself, verified only by tests
    // that checked it had produced one. Kept the two packs with a real consumer; removed the rest.
    public sealed partial class RebuiltTrustAssessmentService
    {
        public RebuiltTrustStatus Assess(
            CanonicalPaths paths,
            PolicyBundle policies,
            ServiceState serviceState,
            FirewallState firewallState,
            AuditSummary auditSummary,
            PublishResult publishResult,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            DominationStatus dominationStatus,
            AutonomyStatus autonomyStatus,
            ValidationSummary validationSummary)
        {
            paths = paths ?? new CanonicalPaths();
            policies = policies ?? new PolicyBundle();
            serviceState = serviceState ?? new ServiceState();
            validationSummary = validationSummary ?? new ValidationSummary();

            var operatorSource = SafeReadAllText(Path.Combine(paths.SourceRoot ?? string.Empty, "applications", "Operator", "Program.cs"));

            return new RebuiltTrustStatus
            {
                CommandCompleteness = this.BuildCommandCompleteness(paths, validationSummary, operatorSource),
                SurfaceCompleteness = this.BuildSurfaceCompleteness(paths, policies, serviceState)
            };
        }

        // Moved here from the deleted TrustFinalityEvaluator.cs.
        private static string SafeReadAllText(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }
}
