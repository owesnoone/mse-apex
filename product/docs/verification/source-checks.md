# Static Source Integrity Checks

`product/tools/verify/verify_static_sources.py` performs read-only structural validation across the repository without executing application code or contacting external services:

- Parses all tracked Python modules via `ast.parse`.
- Validates all tracked JSON configuration and contract files.
- Parses all C# `.csproj` XML manifests and verifies every `ProjectReference` resolves inside the repository.
- Verifies all `.sln` solution project references resolve to existing `.csproj` files.
- Enforces minimum file-count baselines so structural files cannot be dropped accidentally.

Run locally from the repository root:

```sh
python3 product/tools/verify/verify_static_sources.py
python3 -m unittest discover -s product/tests/TradeReview -v
```
