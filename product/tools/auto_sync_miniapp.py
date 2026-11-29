import os, json, subprocess, shutil, time, sys

sys.stdout.reconfigure(encoding='utf-8')

spath = r'C:\APEX\runtime\live\mainnet\telegram_snapshot.json'
dst = r'C:\APEX\product\source\applications\TelegramMiniApp\telegram_snapshot.json'

def sync_once():
    try:
        # Run operator.exe telegram-snapshot
        res = subprocess.run([r'C:\APEX\product\publish\current\operator.exe', 'telegram-snapshot'], capture_output=True, text=True, timeout=20)
        
        if os.path.exists(spath):
            shutil.copyfile(spath, dst)
            
        # Run deploy_hosting.py
        dres = subprocess.run(['python', r'C:\APEX\product\tools\deploy_hosting.py'], capture_output=True, text=True, timeout=30)
        
        if 'Release created successfully' in dres.stdout:
            print(f"[{time.strftime('%H:%M:%S')}] Auto-sync SUCCESS! Live Mini App updated at https://mse-apex.web.app/")
        else:
            print(f"[{time.strftime('%H:%M:%S')}] Deploy result: {dres.stdout[:100]}")
    except Exception as e:
        print(f"[{time.strftime('%H:%M:%S')}] Sync error: {e}")

if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == '--loop':
        print("Starting APEX Live Mini App Continuous Auto-Sync Loop (60s interval)...")
        while True:
            sync_once()
            time.sleep(60)
    else:
        sync_once()
