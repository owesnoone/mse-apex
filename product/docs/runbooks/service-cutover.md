# Service Cutover

1. Run `tools\publish\publish_current.ps1`.
2. Run `tools\service\install_live_services.ps1` with elevated rights.
3. Run `tools\service\start_live_services.ps1` with elevated rights.
4. Run `tools\audit\rebuild_disk_truth.ps1`.
5. Check `runtime\proofs\service_root_firewall.json` and `runtime\live\machine_verdict.json`.

If firewall fails, stop cutover and fix the violated law before retrying.