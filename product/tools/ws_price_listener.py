import asyncio, json, os
import websockets

pc_path = r'C:\APEX\runtime\live\mainnet\price_cache.json'
prices = {}

async def listen_prices():
    global prices
    url = "wss://fstream.binance.com/ws/!miniTicker@arr"
    print("Connecting to Binance Futures WebSocket (!miniTicker@arr)...")
    async with websockets.connect(url) as ws:
        print("Connected to Binance WebSocket! Receiving real-time price ticks...")
        count = 0
        while count < 3:
            msg = await ws.recv()
            data = json.loads(msg)
            for item in data:
                prices[item['s']] = float(item['c'])
            count += 1
            print(f"Received WebSocket tick #{count}! Updated {len(prices)} symbol prices.")
            with open(pc_path, 'w', encoding='utf-8') as f:
                json.dump(prices, f)

if __name__ == '__main__':
    try:
        asyncio.run(listen_prices())
    except Exception as e:
        print("WebSocket Error:", e)
