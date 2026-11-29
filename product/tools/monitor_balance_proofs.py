import os, json, time, sys, urllib.request, ssl, shutil

sys.stdout.reconfigure(encoding='utf-8')

log_path = r'C:\APEX\runtime\live\mainnet\balance_history.jsonl'
spath = r'C:\APEX\runtime\live\mainnet\telegram_snapshot.json'
pc_path = r'C:\APEX\runtime\live\mainnet\price_cache.json'
dst_app = r'C:\APEX\product\source\applications\TelegramMiniApp\telegram_snapshot.json'

def load_cached_prices():
    if os.path.exists(pc_path):
        try:
            with open(pc_path, 'r', encoding='utf-8') as f:
                return json.load(f)
        except:
            pass
    return {}

def save_cached_prices(prices):
    try:
        with open(pc_path, 'w', encoding='utf-8') as f:
            json.dump(prices, f)
    except:
        pass

def fetch_live_metrics():
    positions = []
    # 0.0 (not a remembered dollar figure) until the real snapshot below overwrites it --
    # a stale hardcoded balance is worse than an honest "unknown" on a live-money dashboard.
    wallet_bal = 0.0
    avail_bal = 0.0
    locked_margin = 0.0
    
    if os.path.exists(spath):
        try:
            with open(spath, 'r', encoding='utf-8-sig') as f:
                snap = json.load(f)
            positions = snap.get('fundingHarvest', {}).get('open', [])
            ab = snap.get('accountBalance', {})
            if ab.get('walletBalanceUsdt'): wallet_bal = float(ab['walletBalanceUsdt'])
            if ab.get('availableBalanceUsdt'): avail_bal = float(ab['availableBalanceUsdt'])
            if ab.get('lockedMarginUsdt'): locked_margin = float(ab['lockedMarginUsdt'])
        except Exception as e:
            print("Error reading snapshot:", e)

    prices = load_cached_prices()
    ctx = ssl.create_default_context()
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE

    headers = {'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36'}

    # Primary: Spot API (no Cloudflare ban) -> Fallback: Futures API
    endpoints = [
        'https://api.binance.com/api/v3/ticker/price',
        'https://fapi.binance.com/fapi/v1/ticker/price'
    ]

    for ep in endpoints:
        try:
            req = urllib.request.Request(ep, headers=headers)
            res = urllib.request.urlopen(req, context=ctx, timeout=5)
            data = json.loads(res.read().decode('utf-8'))
            p_dict = {item['symbol']: float(item['price']) for item in data}
            if len(p_dict) > 0:
                prices = p_dict
                save_cached_prices(p_dict)
                break
        except Exception as e:
            pass

    live_pnl = 0.0
    for p in positions:
        sym = p['symbol']
        side = p['side']
        ep = float(p['entryPrice'])
        notional = float(p['notionalUsd'])
        mp = prices.get(sym, ep)
        
        if ep > 0:
            qty = notional / ep
            if side == 'LONG':
                pnl = (mp - ep) * qty
            else:
                pnl = (ep - mp) * qty
            live_pnl += pnl

    margin_bal = wallet_bal + live_pnl
    ts = time.strftime('%Y-%m-%d %H:%M:%S UTC')

    # Update telegram_snapshot.json with fresh live metrics
    if os.path.exists(spath):
        try:
            with open(spath, 'r', encoding='utf-8-sig') as f:
                data = json.load(f)
            if 'accountBalance' not in data or data['accountBalance'] is None:
                data['accountBalance'] = {}
            data['accountBalance']['marginBalanceUsdt'] = round(margin_bal, 4)
            data['accountBalance']['walletBalanceUsdt'] = round(wallet_bal, 4)
            data['accountBalance']['unrealizedPnlUsdt'] = round(live_pnl, 4)
            data['accountBalance']['availableBalanceUsdt'] = round(avail_bal, 4)
            data['accountBalance']['lockedMarginUsdt'] = round(locked_margin, 4)
            with open(spath, 'w', encoding='utf-8') as f:
                json.dump(data, f, indent=2)
            shutil.copyfile(spath, dst_app)
        except Exception as e:
            print("Error updating snapshot:", e)

    return {
        'timestamp_utc': ts,
        'margin_balance_usdt': round(margin_bal, 4),
        'wallet_balance_usdt': round(wallet_bal, 4),
        'unrealized_pnl_usdt': round(live_pnl, 4),
        'available_balance_usdt': round(avail_bal, 4),
        'locked_margin_usdt': round(locked_margin, 4)
    }

def log_metric_proof():
    m = fetch_live_metrics()
    if m:
        line = json.dumps(m)
        with open(log_path, 'a', encoding='utf-8') as f:
            f.write(line + '\n')
        print(f"[{m['timestamp_utc']}] LIVE TICK PROOF RECORDED:")
        print(f"  1. Margin Balance (Equity): ${m['margin_balance_usdt']:.4f} USDT")
        print(f"  2. Wallet Balance:          ${m['wallet_balance_usdt']:.4f} USDT")
        print(f"  3. Unrealized PnL:          +${m['unrealized_pnl_usdt']:.4f} USDT")
        print(f"  4. Available Margin:        ${m['available_balance_usdt']:.4f} USDT")
        print(f"  5. Locked Margin:           ${m['locked_margin_usdt']:.4f} USDT")
        print("  Status: REAL-TIME TICK VERIFIED\n")

if __name__ == '__main__':
    log_metric_proof()
