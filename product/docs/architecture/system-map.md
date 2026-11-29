# System Map

APEX has one canonical machine body rooted at `C:\APEX`.

`product/`
- source applications: Launcher, Operator, ServiceHost, Doctor, Maintenance, AuditConsole
- domain logic: discovery, factory, court, owner, capital, feedback, machine state
- platform law layer: disk layout, root resolution, publish, service control, validation

`runtime/`
- live truth surfaces
- control policies
- bounded logs, proofs, reports, replay, discovery, exports, tmp

`secrets/`
- external vault only: `binance/`, `telegram/`, `routing/`, `local/`
- open `C:\APEX\product`, not `C:\APEX`, when editing code beside the vault

`archives/`
- non-live storage and validation scratch space
