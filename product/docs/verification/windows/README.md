# Windows Build & Validation Reports

| Report | Coverage |
| --- | --- |
| [Windows Release build](windows-build-report-2026-11-20.md) | Full .NET Framework 4.8 Release compilation of `APEX.sln` |
| [Initial path smoke](windows-validation-smoke-2026-11-20.md) | Isolated path and secret-masking checks |
| [Staged validation](windows-validation-staged-2026-11-20.md) | Multi-category isolated checks across core domains |
| [Expanded validation](windows-validation-expanded-2026-11-20.md) | Extended offline coverage across seven test categories |

Automated Windows verification is configured via:
- [Windows build workflow](../../../../.github/workflows/windows-build.yml) — Release compilation of `product/workspace/APEX.sln`.
- [Isolated validation workflow](../../../../.github/workflows/offline-validation-smoke.yml) — offline ValidationSuite execution with mock exchange and blocked outbound network access.
- [Static source checks](../source-checks.md) — cross-platform Python, JSON, `.csproj`, and `.sln` verification.
