@echo off
REM Daily live-vs-bench divergence check. Writes storage/research/live_vs_bench_report.json,
REM appends to the daily log, and -- on any alert condition -- drops C:\APEX\ALERT_live_vs_bench.txt
REM and exits non-zero so Task Scheduler records a FAILED "Last Result" instead of a silent 0.
REM
REM Read-only against the trading path: it opens the journal and the execution state, nothing else,
REM and never writes into runtime\.
REM
REM The exit code must survive to the end of this file. The previous version ran `echo.` after
REM python, which resets ERRORLEVEL, so the task reported success no matter what the check found --
REM the alert would have existed and gone unreported. Capture it immediately, then exit with it.
cd /d C:\APEX\product\research
python live_vs_bench.py >> C:\APEX\storage\research\live_vs_bench_daily.log 2>&1
set RC=%ERRORLEVEL%
echo. >> C:\APEX\storage\research\live_vs_bench_daily.log
exit /b %RC%
