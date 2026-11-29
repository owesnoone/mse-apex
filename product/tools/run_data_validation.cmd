@echo off
REM Daily integrity check on the historical caches. Non-zero exit means something is wrong.
cd /d C:\APEX\product\tools
python validate_data_caches.py >> C:\APEX\storage\research\data_cache_validation.log 2>&1
echo. >> C:\APEX\storage\research\data_cache_validation.log
