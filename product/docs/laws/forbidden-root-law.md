# Forbidden Root Law

APEX may create and own only the canonical roots under `C:\APEX`.

Fatal violations:
- root-level `C:\bin`
- root-level `C:\runtime`
- root-level `C:\publish`
- root-level `C:\operator`
- any non-canonical APEX-like root outside the allowlist

The disk audit and service firewall both treat forbidden external roots as machine-breaking.