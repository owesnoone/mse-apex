# APEX Operations

| Task | Entry points |
| --- | --- |
| Deployment and service operations | [Deployment runbook](../product/docs/runbooks/deployment.md) · [Scheduled task setup](restore_deploy_task.ps1) · [Service-control grants](grant_service_control.ps1) · [Deploy watchdog](deploy_watchdog.ps1) |
| Market and historical data | [Refresh data](run_data_refresh.ps1) · [Backfill history](backfill_history.py) · [Refresh Vision caches](refresh_vision_caches.py) · [Ingest microstructure](ingest_microstructure.py) |
| Research collectors and reports | [Research job](run_research_job.ps1) · [Macro collector](run_macro_collector.ps1) · [Deribit collector](run_deribit_collector.ps1) · [Edge scan](run_edge_scan.ps1) · [Daily summary](daily_summary.py) |
| Runtime utilities | [Mode switch](set_mode.ps1) · [Log rotation](rotate_logs.ps1) · [Hidden task wrapper](run_hidden.vbs) · [Mutation check](mutation_check.ps1) |
| Desktop diagnostics | [Window focus monitor and Windows task utilities](desktop-focus/README.md) |

See the [operating runbooks](../product/docs/runbooks/) for deployment procedures and [static source checks](../product/docs/verification/source-checks.md) for source verification.
