using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Apex.Contracts;

namespace Apex.Domains.ExchangeClient
{
    /// <summary>
    /// Mainnet Binance Futures PUBLIC read-only HTTP client.
    ///
    /// SAFETY CONTRACT:
    ///   - Only unauthenticated public GET endpoints are present.
    ///   - No API key, no API secret, no signed requests.
    ///   - No PlaceOrder, SetLeverage, SetMarginType, GetAccountBalances, or any
    ///     mutating endpoint exists on this class.
    ///   - This client CANNOT be used for execution under any circumstances.
    ///   - Used exclusively for  read-only discovery data (book ticker, spread).
    ///   - All execution,  waves, and testnet orders remain in UnifiedExchangeClient.
    ///
    /// Base URL: https://fapi.binance.com (Binance Futures mainnet public API).
    /// No API key required for any method on this class.
    /// </summary>
    public sealed class BinanceMainnetReadOnlyClient : IMarketDataSource
    {
        private const string MainnetFuturesBase = "https://fapi.binance.com";
        private const string MainnetSpotBase = "https://api.binance.com";
        private const int RequestTimeoutMs = 8000;
        private const int MaxRetries = 2;
        private const int RetryBaseMs = 300;
        private static readonly object KlineCacheSync = new object();
        private static readonly Dictionary<string, BinanceKlineCacheEntry> KlineCache = new Dictionary<string, BinanceKlineCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly object cacheLock = new object();
        private static List<BinanceBookTickerResult> cachedTickers = null;
        private static DateTime lastCacheTime = DateTime.MinValue;
        private static readonly TimeSpan cacheDuration = TimeSpan.FromSeconds(15);

        private static readonly Dictionary<string, DateTime> negativeCache = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private static readonly object negativeCacheLock = new object();
        private static readonly TimeSpan negativeCacheDuration = TimeSpan.FromMinutes(5);

        private static bool isOffline = false;
        private static DateTime nextConnectivityCheckUtc = DateTime.MinValue;
        private static readonly object connectivityLock = new object();

        public BinanceMainnetReadOnlyClient()
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;
                System.Net.ServicePointManager.DefaultConnectionLimit = 100;
                System.Net.WebRequest.DefaultWebProxy = null;
            }
            catch { }
        }

        // ─────────────────────────────────────────────────────────────────────
        // CONNECTIVITY
        // ─────────────────────────────────────────────────────────────────────

        public bool CheckConnectivity()
        {
            try
            {
                var ping = this.GetPublic("/fapi/v1/ping");
                return ping.Success;
            }
            catch
            {
                return false;
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // BOOK TICKER (primary discovery data source)
        // ─────────────────────────────────────────────────────────────────────

        public BinanceBookTickerResult GetBookTicker(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return new BinanceBookTickerResult { Success = false, Error = "SYMBOL_EMPTY" };

            decimal bid, ask;
            if (LocalL2BookMirror.Instance.TryGetBook(symbol, out bid, out ask))
            {
                return new BinanceBookTickerResult
                {
                    Success = true,
                    Symbol = symbol,
                    BidPrice = bid,
                    AskPrice = ask
                };
            }

            return new BinanceBookTickerResult { Success = false, Error = "SYMBOL_NOT_FOUND_IN_LOCAL_L2_MIRROR" };
        }

        internal List<BinanceBookTickerResult> GetAllBookTickers()
        {
            try
            {
                var localTickers = LocalL2BookMirror.Instance.GetAllBookTickers();
                if (localTickers != null && localTickers.Count > 0)
                {
                    return localTickers;
                }

                lock (cacheLock)
                {
                    if (cachedTickers != null && (DateTime.UtcNow - lastCacheTime) < cacheDuration)
                    {
                        return new List<BinanceBookTickerResult>(cachedTickers);
                    }
                }

                var resp = this.GetPublic("/fapi/v1/ticker/bookTicker");
                if (!resp.Success)
                {
                    var result = new List<BinanceBookTickerResult>();
                    var errResult = new BinanceBookTickerResult();
                    errResult.Success = false;
                    errResult.Error = resp.Error;
                    result.Add(errResult);
                    return result;
                }

                var parsed = ParseBookTickerList(resp.Body);
                if (parsed != null && parsed.Count > 0)
                {
                    lock (cacheLock)
                    {
                        cachedTickers = parsed;
                        lastCacheTime = DateTime.UtcNow;
                    }
                }
                return parsed;
            }
            catch (Exception ex)
            {
                var result = new List<BinanceBookTickerResult>();
                var errResult = new BinanceBookTickerResult();
                errResult.Success = false;
                errResult.Error = ex.Message;
                result.Add(errResult);
                return result;
            }
        }

        private static List<BinanceBookTickerResult> ParseBookTickerList(string json)
        {
            var result = new List<BinanceBookTickerResult>();
            if (string.IsNullOrWhiteSpace(json))
                return result;

            int pos = 0;
            while (pos < json.Length)
            {
                int symbolKey = json.IndexOf("\"symbol\":\"", pos, StringComparison.Ordinal);
                if (symbolKey < 0)
                    break;

                int objectStart = json.LastIndexOf('{', symbolKey);
                int objectEnd = json.IndexOf('}', symbolKey);
                if (objectStart < 0 || objectEnd < objectStart)
                    break;

                string block = json.Substring(objectStart, objectEnd - objectStart + 1);
                string symbol = ParseString(block, "symbol");
                decimal bid = ParseDecimal(block, "bidPrice");
                decimal ask = ParseDecimal(block, "askPrice");
                if (!string.IsNullOrWhiteSpace(symbol) && bid > 0m && ask > 0m)
                {
                    result.Add(new BinanceBookTickerResult
                    {
                        Success = true,
                        Symbol = symbol,
                        BidPrice = bid,
                        AskPrice = ask
                    });
                }

                pos = objectEnd + 1;
            }

            return result;
        }

        // ─────────────────────────────────────────────────────────────────────
        // CURRENT PRICE
        // ─────────────────────────────────────────────────────────────────────

        public BinancePriceResult GetCurrentPrice(string symbol)
        {
            return GetPrice(symbol);
        }

        private static readonly object _priceCacheLock = new object();
        private static Dictionary<string, decimal> _cachedAllPrices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _priceCacheExpiryUtc = DateTime.MinValue;

        internal Dictionary<string, decimal> GetAllPricesCached()
        {
            lock (_priceCacheLock)
            {
                if (DateTime.UtcNow < _priceCacheExpiryUtc && _cachedAllPrices.Count > 0)
                    return _cachedAllPrices;

                RawResponse resp = null;
                try { resp = this.GetPublic("/fapi/v1/ticker/price"); } catch (Exception) { }
                if (resp != null && resp.Success && !string.IsNullOrEmpty(resp.Body))
                {
                    var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                    foreach (Match m in Regex.Matches(resp.Body, "\\{[^{}]*\\}", RegexOptions.CultureInvariant))
                    {
                        string block = m.Value;
                        var sm = Regex.Match(block, "\"symbol\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.CultureInvariant);
                        var pm = Regex.Match(block, "\"price\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
                        if (!sm.Success || !pm.Success) continue;
                        string sym = sm.Groups[1].Value;
                        decimal price = ParseInvariantDecimal(pm.Groups[1].Value);
                        if (price > 0m) map[sym] = price;
                    }
                    if (map.Count > 0)
                    {
                        _cachedAllPrices = map;
                        _priceCacheExpiryUtc = DateTime.UtcNow.AddSeconds(2);
                        return _cachedAllPrices;
                    }
                }
                return _cachedAllPrices;
            }
        }

        public BinancePriceResult GetPrice(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return new BinancePriceResult { Success = false, Error = "SYMBOL_EMPTY" };

            var all = GetAllPricesCached();
            decimal cachedPrice;
            if (all != null && all.TryGetValue(symbol, out cachedPrice) && cachedPrice > 0m)
            {
                return new BinancePriceResult { Success = true, Symbol = symbol, Price = cachedPrice };
            }

            try
            {
                var resp = this.GetPublic("/fapi/v1/ticker/price?symbol=" + Uri.EscapeDataString(symbol));
                if (!resp.Success)
                    return new BinancePriceResult { Success = false, Error = resp.Error };

                var price = ParseDecimal(resp.Body, "price");
                return new BinancePriceResult { Success = price > 0m, Symbol = symbol, Price = price };
            }
            catch (Exception ex)
            {
                return new BinancePriceResult { Success = false, Error = ex.Message };
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // MARK PRICE
        // ─────────────────────────────────────────────────────────────────────

        public BinancePriceResult GetMarkPrice(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return new BinancePriceResult { Success = false, Error = "SYMBOL_EMPTY" };

            decimal bid, ask;
            if (LocalL2BookMirror.Instance.TryGetBook(symbol, out bid, out ask))
            {
                return new BinancePriceResult { Success = true, Symbol = symbol, Price = (bid + ask) / 2m };
            }

            try
            {
                var resp = this.GetPublic("/fapi/v1/premiumIndex?symbol=" + Uri.EscapeDataString(symbol));
                if (!resp.Success)
                    return new BinancePriceResult { Success = false, Error = resp.Error };

                var price = ParseDecimal(resp.Body, "markPrice");
                return new BinancePriceResult { Success = price > 0m, Symbol = symbol, Price = price };
            }
            catch (Exception ex)
            {
                return new BinancePriceResult { Success = false, Error = ex.Message };
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // LOT SIZE FILTER
        // ─────────────────────────────────────────────────────────────────────

        // RATE-LIMIT FIX (2026-07-29, found live: a SECOND real Binance -1003 IP ban within 24h, despite
        // the 2026-07-28 premiumIndex de-duplication fix). GetLotSizeFilter hit /fapi/v1/exchangeInfo
        // completely uncached, once per symbol, on EVERY entry AND exit candidate EVERY live cycle -- with
        // 25+ pending decisions a cycle this is easily the single heaviest-weight call in the whole loop
        // (exchangeInfo is a notoriously expensive endpoint), yet a symbol's LOT_SIZE/PRICE_FILTER
        // essentially never changes within a trading session. Cache per-symbol for an hour -- long enough
        // to eliminate the repeat cost, short enough that a genuine mid-session filter change (rare, and
        // Binance announces them in advance) is picked up the same day.
        private static readonly object _lotSizeCacheLock = new object();
        private static readonly Dictionary<string, BinanceLotSizeFilter> _lotSizeCache = new Dictionary<string, BinanceLotSizeFilter>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DateTime> _lotSizeCacheExpiryUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public BinanceLotSizeFilter GetLotSizeFilter(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return new BinanceLotSizeFilter { Error = "SYMBOL_EMPTY" };

            lock (_lotSizeCacheLock)
            {
                BinanceLotSizeFilter cached;
                DateTime expiry;
                if (_lotSizeCache.TryGetValue(symbol, out cached) && _lotSizeCacheExpiryUtc.TryGetValue(symbol, out expiry) && DateTime.UtcNow < expiry)
                    return cached;
            }

            BinanceLotSizeFilter result;
            try
            {
                var resp = this.GetPublic("/fapi/v1/exchangeInfo?symbol=" + Uri.EscapeDataString(symbol));
                if (!resp.Success)
                    return new BinanceLotSizeFilter { Error = resp.Error };

                result = ParseLotSizeFilter(resp.Body, symbol);
            }
            catch (Exception ex)
            {
                return new BinanceLotSizeFilter { Error = ex.Message };
            }

            if (result != null && result.Found)
            {
                lock (_lotSizeCacheLock)
                {
                    _lotSizeCache[symbol] = result;
                    _lotSizeCacheExpiryUtc[symbol] = DateTime.UtcNow.AddHours(1);
                }
            }
            return result;
        }

        // ─────────────────────────────────────────────────────────────────────
        // FUTURES UNIVERSE (all mainnet perpetual USDT symbols)
        // ─────────────────────────────────────────────────────────────────────

        public List<BinanceFuturesSymbolInfo> GetMainnetFuturesUniverse()
        {
            var result = new List<BinanceFuturesSymbolInfo>();
            try
            {
                var resp = this.GetPublic("/fapi/v1/exchangeInfo");
                if (!resp.Success)
                {
                    result.Add(new BinanceFuturesSymbolInfo { Success = false, Error = resp.Error });
                    return result;
                }

                return ParseFuturesSymbolInfo(resp.Body);
            }
            catch (Exception ex)
            {
                result.Add(new BinanceFuturesSymbolInfo { Success = false, Error = ex.Message });
                return result;
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // PRIVATE: HTTP (public GET only — no auth header, no signing)
        // ─────────────────────────────────────────────────────────────────────

        public static bool HasCachedKlines(string symbol, string interval, int limit)
        {
            if (string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(interval))
                return false;
            string normalizedSymbol = symbol.Trim().ToUpperInvariant();
            string normalizedInterval = interval.Trim().ToLowerInvariant();
            if (limit <= 0) limit = 1500;
            if (limit > 1500) limit = 1500;
            string cacheKey = BuildKlineCacheKey(normalizedSymbol, normalizedInterval, limit);
            DateTime nowUtc = DateTime.UtcNow;
            BinanceKlineCacheEntry cached = null;
            lock (KlineCacheSync)
            {
                if (KlineCache.ContainsKey(cacheKey))
                    cached = KlineCache[cacheKey];
            }
            if (cached != null)
            {
                double cacheAgeSec = Math.Max(0d, (nowUtc - cached.CachedUtc).TotalSeconds);
                if (cacheAgeSec <= BuildKlineCacheTtlSeconds(normalizedInterval))
                    return true;
            }
            return false;
        }

        private static List<BinanceKlineCandle> LoadKlinesFromDisk(string filePath)
        {
            var list = new List<BinanceKlineCandle>();
            if (!File.Exists(filePath))
                return list;

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        var parts = line.Split(',');
                        if (parts.Length >= 7)
                        {
                            list.Add(new BinanceKlineCandle
                            {
                                OpenTimeMs = long.Parse(parts[0]),
                                CloseTimeMs = long.Parse(parts[1]),
                                Open = decimal.Parse(parts[2], CultureInfo.InvariantCulture),
                                High = decimal.Parse(parts[3], CultureInfo.InvariantCulture),
                                Low = decimal.Parse(parts[4], CultureInfo.InvariantCulture),
                                Close = decimal.Parse(parts[5], CultureInfo.InvariantCulture),
                                Volume = decimal.Parse(parts[6], CultureInfo.InvariantCulture)
                            });
                        }
                    }
                }
            }
            catch {}
            return list;
        }

        private static void SaveKlinesToDisk(string filePath, List<BinanceKlineCandle> candles)
        {
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                using (var writer = new StreamWriter(fs, Encoding.UTF8))
                {
                    foreach (var c in candles)
                    {
                        writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6}",
                            c.OpenTimeMs,
                            c.CloseTimeMs,
                            c.Open,
                            c.High,
                            c.Low,
                            c.Close,
                            c.Volume));
                    }
                }
            }
            catch {}
        }

        public BinanceKlineSeriesResult GetKlines(string symbol, string interval, int limit, bool cacheOnly = false)
        {
            BinanceKlineSeriesResult res = GetKlinesInternal(symbol, interval, limit, cacheOnly);
            return res;
        }

        // Backfill-only historical extender for the frozen-window benchmark's kline_cache. Walks
        // BACKWARD from the earliest candle already on disk using Binance's public (read-only)
        // klines endpoint with an explicit `endTime` cursor, merging results into the existing CSV
        // without the 5000-candle trim GetKlinesInternal applies (that trim is correct for the live
        // rolling-window cache used by paper/testnet/mainnet; this method targets a SEPARATE
        // long-horizon archive need for the benchmark's real-history path coverage). No account/auth
        // endpoints touched, no orders placed -- read-only market data only. Paced with an explicit
        // delay between requests since this client applies no outbound rate limiting of its own.
        // Returns the number of NEW candles actually written (0 if nothing older was available/needed).
        public int BackfillKlineHistory(string symbol, string interval, DateTime targetFromUtc, int maxRequests, int delayMs)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            string cacheDir = @"C:\APEX\storage\kline_cache";
            string cacheFile = Path.Combine(cacheDir, string.Format("{0}_{1}.csv", normalizedSymbol, normalizedInterval));
            var diskCandles = LoadKlinesFromDisk(cacheFile);

            long targetFromMs = new DateTimeOffset(DateTime.SpecifyKind(targetFromUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

            var dict = new Dictionary<long, BinanceKlineCandle>();
            foreach (var c in diskCandles) dict[c.OpenTimeMs] = c;
            int newCount = 0;

            // FORWARD (incremental refresh): extend from the newest cached bar toward now. This path was
            // entirely absent -- the method only ever walked BACKWARD from the earliest cached bar toward
            // targetFrom, so once a cache existed and reached targetFrom the whole method was a no-op and
            // the cache froze at its build-time last bar. That silently stalled the perp kline_cache (ADV/
            // liquidity cap, correlation monitor) AND made the scheduled `backfill-spot-klines all 4h` a
            // no-op (see the spot twin below). Found 2026-07-20 by the data-health audit follow-up.
            if (diskCandles.Count > 0)
            {
                long forwardStartMs = diskCandles[diskCandles.Count - 1].OpenTimeMs + 1L;
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                for (int req = 0; req < maxRequests && forwardStartMs < nowMs; req++)
                {
                    string furl = "/fapi/v1/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                        + "&interval=" + Uri.EscapeDataString(normalizedInterval)
                        + "&startTime=" + forwardStartMs.ToString(CultureInfo.InvariantCulture)
                        + "&limit=1500";
                    RawResponse fresp = null;
                    try { fresp = this.GetPublic(furl); } catch (Exception) { }
                    if (fresp == null || !fresp.Success || string.IsNullOrEmpty(fresp.Body))
                        break;
                    var ffetched = ParseKlines(fresp.Body);
                    if (ffetched.Count == 0)
                        break;
                    long newestFetchedMs = long.MinValue;
                    foreach (var c in ffetched)
                    {
                        if (!dict.ContainsKey(c.OpenTimeMs)) newCount++;
                        dict[c.OpenTimeMs] = c;
                        if (c.OpenTimeMs > newestFetchedMs) newestFetchedMs = c.OpenTimeMs;
                    }
                    if (newestFetchedMs < forwardStartMs)
                        break; // no progress, avoid infinite loop
                    forwardStartMs = newestFetchedMs + 1L;
                    if (ffetched.Count < 1500)
                        break; // caught up to the live edge
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }

            // BACKWARD: extend older history toward targetFrom (original behavior, unchanged).
            long earliestMs = diskCandles.Count > 0 ? diskCandles[0].OpenTimeMs : long.MaxValue;
            if (!(diskCandles.Count > 0 && earliestMs <= targetFromMs))
            {
                long cursorEndMs = diskCandles.Count > 0 ? earliestMs - 1L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                for (int req = 0; req < maxRequests && cursorEndMs > targetFromMs; req++)
                {
                    string url = "/fapi/v1/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                        + "&interval=" + Uri.EscapeDataString(normalizedInterval)
                        + "&endTime=" + cursorEndMs.ToString(CultureInfo.InvariantCulture)
                        + "&limit=1500";
                    RawResponse resp = null;
                    try { resp = this.GetPublic(url); } catch (Exception) { }
                    if (resp == null || !resp.Success || string.IsNullOrEmpty(resp.Body))
                        break;
                    var fetched = ParseKlines(resp.Body);
                    if (fetched.Count == 0)
                        break;
                    long oldestFetchedMs = long.MaxValue;
                    foreach (var c in fetched)
                    {
                        if (!dict.ContainsKey(c.OpenTimeMs)) newCount++;
                        dict[c.OpenTimeMs] = c;
                        if (c.OpenTimeMs < oldestFetchedMs) oldestFetchedMs = c.OpenTimeMs;
                    }
                    if (oldestFetchedMs >= cursorEndMs)
                        break; // no progress, avoid infinite loop
                    cursorEndMs = oldestFetchedMs - 1L;
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }

            if (newCount > 0)
            {
                var merged = new List<BinanceKlineCandle>(dict.Values);
                merged.Sort((a, b) => a.OpenTimeMs.CompareTo(b.OpenTimeMs));
                SaveKlinesToDisk(cacheFile, merged);
            }
            return newCount;
        }

        // ─────────────────────────────────────────────────────────────────────
        // SPOT KLINE HISTORY (read-only, public Binance SPOT API) -- powers the perp-spot basis
        // edge hypothesis (Edge #2 candidate). Mirrors BackfillKlineHistory above exactly, but against
        // https://api.binance.com/api/v3/klines (spot market, NOT futures) and a SEPARATE cache
        // directory storage/spot_kline_cache/{SYMBOL}_{interval}.csv so it never collides with the
        // perp kline_cache used by the funding-harvest edge and benchmark. Spot klines cap at 1000
        // candles per request (vs 1500 for futures) -- the only material difference in the walk-back
        // pagination logic. No account/auth endpoints touched, no orders placed.
        public int BackfillSpotKlineHistory(string symbol, string interval, DateTime targetFromUtc, int maxRequests, int delayMs)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            string cacheFile = SpotKlineCacheFile(normalizedSymbol, normalizedInterval);
            var diskCandles = LoadKlinesFromDisk(cacheFile);

            long targetFromMs = new DateTimeOffset(DateTime.SpecifyKind(targetFromUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

            var dict = new Dictionary<long, BinanceKlineCandle>();
            foreach (var c in diskCandles) dict[c.OpenTimeMs] = c;
            int newCount = 0;

            // FORWARD (incremental refresh): extend from the newest cached bar toward now -- the same
            // previously-absent path added to the perp BackfillKlineHistory twin above. Without it the
            // scheduled `backfill-spot-klines all 4h` (run every 8h by run_paper_track.ps1) was a silent
            // no-op for every already-built symbol, freezing the spot cache at build time. Found 2026-07-20.
            if (diskCandles.Count > 0)
            {
                long forwardStartMs = diskCandles[diskCandles.Count - 1].OpenTimeMs + 1L;
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                for (int req = 0; req < maxRequests && forwardStartMs < nowMs; req++)
                {
                    string furl = "/api/v3/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                        + "&interval=" + Uri.EscapeDataString(normalizedInterval)
                        + "&startTime=" + forwardStartMs.ToString(CultureInfo.InvariantCulture)
                        + "&limit=1000";
                    RawResponse fresp = null;
                    try { fresp = this.GetPublicSpot(furl); } catch (Exception) { }
                    if (fresp == null || !fresp.Success || string.IsNullOrEmpty(fresp.Body))
                        break;
                    var ffetched = ParseKlines(fresp.Body);
                    if (ffetched.Count == 0)
                        break;
                    long newestFetchedMs = long.MinValue;
                    foreach (var c in ffetched)
                    {
                        if (!dict.ContainsKey(c.OpenTimeMs)) newCount++;
                        dict[c.OpenTimeMs] = c;
                        if (c.OpenTimeMs > newestFetchedMs) newestFetchedMs = c.OpenTimeMs;
                    }
                    if (newestFetchedMs < forwardStartMs)
                        break; // no progress, avoid infinite loop
                    forwardStartMs = newestFetchedMs + 1L;
                    if (ffetched.Count < 1000)
                        break; // caught up to the live edge
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }

            // BACKWARD: extend older history toward targetFrom (original behavior, unchanged).
            long earliestMs = diskCandles.Count > 0 ? diskCandles[0].OpenTimeMs : long.MaxValue;
            if (!(diskCandles.Count > 0 && earliestMs <= targetFromMs))
            {
                long cursorEndMs = diskCandles.Count > 0 ? earliestMs - 1L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                for (int req = 0; req < maxRequests && cursorEndMs > targetFromMs; req++)
                {
                    string url = "/api/v3/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                        + "&interval=" + Uri.EscapeDataString(normalizedInterval)
                        + "&endTime=" + cursorEndMs.ToString(CultureInfo.InvariantCulture)
                        + "&limit=1000";
                    RawResponse resp = null;
                    try { resp = this.GetPublicSpot(url); } catch (Exception) { }
                    if (resp == null || !resp.Success || string.IsNullOrEmpty(resp.Body))
                        break;
                    var fetched = ParseKlines(resp.Body);
                    if (fetched.Count == 0)
                        break;
                    long oldestFetchedMs = long.MaxValue;
                    foreach (var c in fetched)
                    {
                        if (!dict.ContainsKey(c.OpenTimeMs)) newCount++;
                        dict[c.OpenTimeMs] = c;
                        if (c.OpenTimeMs < oldestFetchedMs) oldestFetchedMs = c.OpenTimeMs;
                    }
                    if (oldestFetchedMs >= cursorEndMs)
                        break; // no progress, avoid infinite loop
                    cursorEndMs = oldestFetchedMs - 1L;
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }

            if (newCount > 0)
            {
                var merged = new List<BinanceKlineCandle>(dict.Values);
                merged.Sort((a, b) => a.OpenTimeMs.CompareTo(b.OpenTimeMs));
                SaveKlinesToDisk(cacheFile, merged);
            }
            return newCount;
        }

        private static string SpotKlineCacheFile(string normalizedSymbol, string normalizedInterval)
        {
            string cacheDir = @"C:\APEX\storage\spot_kline_cache";
            try { if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir); } catch { }
            return Path.Combine(cacheDir, string.Format("{0}_{1}.csv", normalizedSymbol, normalizedInterval));
        }

        // Read-only cache reader for the basis-edge analysis (no live API calls). Mirrors
        // GetFundingHistoryFromCache below.
        public List<BinanceKlineCandle> GetSpotKlinesFromCache(string symbol, string interval)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            return LoadKlinesFromDisk(SpotKlineCacheFile(normalizedSymbol, normalizedInterval));
        }

        // ─────────────────────────────────────────────────────────────────────
        // QUARTERLY (DATED) FUTURES -- powers the cash-and-carry edge (BTC/ETH only; see
        // EdgeLibrary.CashAndCarryUniverse). Unlike perpetuals, Binance quarterly contracts
        // (symbol convention "{BASE}USDT_YYMMDD", USDT-margined fapi ONLY) settle to spot at expiry
        // by construction -- confirmed independently twice (see repository guidelines "Dated-futures (quarterly)
        // cash-and-carry"). YYMMDD is the contract's LAST-FRIDAY-OF-QUARTER-MONTH delivery date at
        // 08:00 UTC -- verified against live exchangeInfo deliveryDate for both currently-listed
        // contracts (e.g. BTCUSDT_260925 -> 2026-09-25 08:00 UTC, an exact last-Friday) and
        // cross-checked by successfully fetching real historical klines for seven older EXPIRED
        // symbols back to 2021-03-26 (Binance still serves klines for expired dated contracts by
        // exact symbol name; only ~2020-Q3-and-earlier symbols 400, so 2021-03-26 is this venue's
        // earliest usable quarterly expiry for USDT-margined contracts). All read-only public
        // endpoints (exchangeInfo, klines) -- no order/leverage/margin/account endpoints touched.
        // ─────────────────────────────────────────────────────────────────────

        // Pure date math, no network call. quarterEndMonth must be one of {3, 6, 9, 12}.
        public static DateTime ComputeQuarterlyExpiryUtc(int year, int quarterEndMonth)
        {
            if (quarterEndMonth != 3 && quarterEndMonth != 6 && quarterEndMonth != 9 && quarterEndMonth != 12)
                throw new ArgumentException("quarterEndMonth must be 3, 6, 9, or 12.", "quarterEndMonth");
            DateTime firstOfNextMonth = quarterEndMonth == 12
                ? new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                : new DateTime(year, quarterEndMonth + 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime lastDayOfMonth = firstOfNextMonth.AddDays(-1);
            while (lastDayOfMonth.DayOfWeek != DayOfWeek.Friday) lastDayOfMonth = lastDayOfMonth.AddDays(-1);
            return new DateTime(lastDayOfMonth.Year, lastDayOfMonth.Month, lastDayOfMonth.Day, 8, 0, 0, DateTimeKind.Utc);
        }

        // All quarterly expiries (last-Friday-of-{Mar,Jun,Sep,Dec}, 08:00 UTC) in [fromUtc, toUtc],
        // ascending. Pure date math, no network call.
        public static List<DateTime> GetQuarterlyExpiriesInRange(DateTime fromUtc, DateTime toUtc)
        {
            var result = new List<DateTime>();
            for (int y = fromUtc.Year - 1; y <= toUtc.Year + 1; y++)
            {
                foreach (int m in new[] { 3, 6, 9, 12 })
                {
                    DateTime exp = ComputeQuarterlyExpiryUtc(y, m);
                    if (exp >= fromUtc && exp <= toUtc) result.Add(exp);
                }
            }
            result.Sort();
            return result;
        }

        // "{BASE}_{yyMMdd}" e.g. BuildQuarterlyContractSymbol("BTCUSDT", 2025-09-26) -> "BTCUSDT_250926".
        // Pure string formatting, no network call.
        public static string BuildQuarterlyContractSymbol(string baseSymbol, DateTime expiryUtc)
        {
            string b = (baseSymbol ?? string.Empty).Trim().ToUpperInvariant();
            return b + "_" + expiryUtc.ToString("yyMMdd", CultureInfo.InvariantCulture);
        }

        // Live discovery of the currently-listed dated contracts (CURRENT_QUARTER/NEXT_QUARTER) for one
        // base symbol, via the same public exchangeInfo endpoint GetMainnetFuturesUniverse uses. Returns
        // at most 2 entries (Binance only ever lists two dated contracts per base asset at a time).
        // Read-only; no order/leverage/margin/account endpoints. Used for live "what would the edge do
        // right now" reporting only -- the historical backtest reads storage/quarterly_kline_cache
        // instead (see BackfillQuarterlyKlineHistory/GetQuarterlyKlinesFromCache).
        // Full /fapi/v1/exchangeInfo response is a single-shot, all-symbols document -- calling it once
        // per CashAndCarryUniverse base symbol (2026-07-30: wired into the live decision cycle, BTCUSDT +
        // ETHUSDT every cycle) would fetch the identical body twice for zero benefit, the exact same
        // amplification bug GetPremiumIndexBodyCached above already fixed for premiumIndex. Dated-futures
        // listings change on the order of days/weeks, not seconds, so a 60s TTL is ample headroom without
        // ever serving a stale contract past its own listing window.
        private static readonly object _exchangeInfoCacheLock = new object();
        private static string _cachedExchangeInfoBody = null;
        private static DateTime _exchangeInfoCacheExpiryUtc = DateTime.MinValue;

        private string GetExchangeInfoBodyCached(out string error)
        {
            error = null;
            lock (_exchangeInfoCacheLock)
            {
                if (DateTime.UtcNow < _exchangeInfoCacheExpiryUtc && !string.IsNullOrEmpty(_cachedExchangeInfoBody))
                    return _cachedExchangeInfoBody;

                RawResponse resp = null;
                try { resp = this.GetPublic("/fapi/v1/exchangeInfo"); } catch (Exception ex) { error = ex.Message; }
                if (resp != null && resp.Success && !string.IsNullOrEmpty(resp.Body))
                {
                    _cachedExchangeInfoBody = resp.Body;
                    _exchangeInfoCacheExpiryUtc = DateTime.UtcNow.AddSeconds(60);
                    return _cachedExchangeInfoBody;
                }
                if (resp != null) error = resp.Error;
                return _cachedExchangeInfoBody;
            }
        }

        public List<BinanceFuturesSymbolInfo> GetActiveQuarterlyContracts(string baseSymbol)
        {
            var result = new List<BinanceFuturesSymbolInfo>();
            string baseNorm = (baseSymbol ?? string.Empty).Trim().ToUpperInvariant();
            if (baseNorm.Length == 0) return result;
            try
            {
                string error;
                string body = GetExchangeInfoBodyCached(out error);
                if (string.IsNullOrEmpty(body))
                {
                    result.Add(new BinanceFuturesSymbolInfo { Success = false, Error = error ?? "exchangeInfo fetch failed" });
                    return result;
                }
                return ParseQuarterlySymbolInfo(body, baseNorm);
            }
            catch (Exception ex)
            {
                result.Add(new BinanceFuturesSymbolInfo { Success = false, Error = ex.Message });
                return result;
            }
        }

        // Same nested-brace-safe block-scanning technique as ParseFuturesSymbolInfo below (a symbol
        // block contains nested filter arrays/objects, so a naive "{...}" regex would truncate early),
        // filtered to ONE base symbol's dated (CURRENT_QUARTER/NEXT_QUARTER) contracts instead of USDT
        // perpetuals.
        private static List<BinanceFuturesSymbolInfo> ParseQuarterlySymbolInfo(string json, string baseNorm)
        {
            var result = new List<BinanceFuturesSymbolInfo>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            var symbolsStart = json.IndexOf("\"symbols\":[", StringComparison.Ordinal);
            if (symbolsStart < 0) return result;
            var pos = symbolsStart + "\"symbols\":[".Length;
            string prefix = baseNorm + "_";
            while (pos < json.Length)
            {
                var symbolKey = json.IndexOf("\"symbol\":\"", pos, StringComparison.Ordinal);
                if (symbolKey < 0) break;
                var objectStart = json.LastIndexOf('{', symbolKey);
                if (objectStart < 0) break;
                var nextSymbolKey = json.IndexOf("\"symbol\":\"", symbolKey + 10, StringComparison.Ordinal);
                var objectEnd = nextSymbolKey > symbolKey
                    ? json.LastIndexOf('}', nextSymbolKey)
                    : json.IndexOf("]}", symbolKey, StringComparison.Ordinal);
                if (objectEnd < objectStart) objectEnd = json.IndexOf('}', symbolKey);
                if (objectEnd < objectStart) break;

                var block = json.Substring(objectStart, objectEnd - objectStart + 1);
                var symbol = ParseString(block, "symbol");
                if (!string.IsNullOrEmpty(symbol) && symbol.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    string contractType = ParseString(block, "contractType");
                    if (string.Equals(contractType, "CURRENT_QUARTER", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(contractType, "NEXT_QUARTER", StringComparison.OrdinalIgnoreCase))
                    {
                        var dm = Regex.Match(block, "\"deliveryDate\"\\s*:\\s*(\\d+)", RegexOptions.CultureInvariant);
                        result.Add(new BinanceFuturesSymbolInfo
                        {
                            Success = true,
                            Symbol = symbol,
                            BaseAsset = baseNorm.EndsWith("USDT", StringComparison.OrdinalIgnoreCase) ? baseNorm.Substring(0, baseNorm.Length - 4) : baseNorm,
                            QuoteAsset = "USDT",
                            Status = ParseString(block, "status"),
                            ContractType = contractType,
                            DeliveryDateMs = dm.Success ? ParseLong(dm.Groups[1].Value) : 0L
                        });
                    }
                }
                pos = nextSymbolKey > symbolKey ? nextSymbolKey : objectEnd + 1;
            }
            return result;
        }

        private static string QuarterlyKlineCacheFile(string normalizedSymbol, string normalizedInterval)
        {
            string cacheDir = @"C:\APEX\storage\quarterly_kline_cache";
            try { if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir); } catch { }
            return Path.Combine(cacheDir, string.Format("{0}_{1}.csv", normalizedSymbol, normalizedInterval));
        }

        // Backfill for ONE dated quarterly contract symbol (e.g. "BTCUSDT_250926"), read-only public
        // FUTURES klines (https://fapi.binance.com/fapi/v1/klines, NOT spot) -- same walk-backward
        // endTime-cursor pagination as BackfillKlineHistory/BackfillSpotKlineHistory above, targeting the
        // SEPARATE storage/quarterly_kline_cache/ directory so it never collides with the live perp
        // kline_cache or storage/spot_kline_cache. A quarterly contract's ENTIRE trading life (~183 daily
        // candles from listing to expiry, confirmed against real data) fits in a single 1500-candle
        // request, so this typically completes in one call; the loop exists only to be robust for finer
        // intervals where a contract's life could exceed 1500 candles. No account/auth endpoints touched.
        public int BackfillQuarterlyKlineHistory(string quarterlySymbol, string interval, DateTime targetFromUtc, int maxRequests, int delayMs)
        {
            string normalizedSymbol = (quarterlySymbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            if (normalizedSymbol.Length == 0 || normalizedInterval.Length == 0) return 0;
            string cacheFile = QuarterlyKlineCacheFile(normalizedSymbol, normalizedInterval);
            var diskCandles = LoadKlinesFromDisk(cacheFile);

            long targetFromMs = new DateTimeOffset(DateTime.SpecifyKind(targetFromUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            long earliestMs = diskCandles.Count > 0 ? diskCandles[0].OpenTimeMs : long.MaxValue;
            if (diskCandles.Count > 0 && earliestMs <= targetFromMs)
                return 0; // already covers the requested range

            var dict = new Dictionary<long, BinanceKlineCandle>();
            foreach (var c in diskCandles) dict[c.OpenTimeMs] = c;

            int newCount = 0;
            long cursorEndMs = diskCandles.Count > 0 ? earliestMs - 1L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for (int req = 0; req < maxRequests && cursorEndMs > targetFromMs; req++)
            {
                string url = "/fapi/v1/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                    + "&interval=" + Uri.EscapeDataString(normalizedInterval)
                    + "&endTime=" + cursorEndMs.ToString(CultureInfo.InvariantCulture)
                    + "&limit=1500";
                RawResponse resp = null;
                try { resp = this.GetPublic(url); } catch (Exception) { }
                if (resp == null || !resp.Success || string.IsNullOrEmpty(resp.Body))
                    break;
                var fetched = ParseKlines(resp.Body);
                if (fetched.Count == 0)
                    break;
                long oldestFetchedMs = long.MaxValue;
                foreach (var c in fetched)
                {
                    if (!dict.ContainsKey(c.OpenTimeMs)) newCount++;
                    dict[c.OpenTimeMs] = c;
                    if (c.OpenTimeMs < oldestFetchedMs) oldestFetchedMs = c.OpenTimeMs;
                }
                if (oldestFetchedMs >= cursorEndMs)
                    break; // no progress, avoid infinite loop
                cursorEndMs = oldestFetchedMs - 1L;
                if (delayMs > 0) Thread.Sleep(delayMs);
            }

            if (newCount > 0)
            {
                var merged = new List<BinanceKlineCandle>(dict.Values);
                merged.Sort((a, b) => a.OpenTimeMs.CompareTo(b.OpenTimeMs));
                SaveKlinesToDisk(cacheFile, merged);
            }
            return newCount;
        }

        // Read-only cache reader for the cash-and-carry backtest (no live API calls). Mirrors
        // GetSpotKlinesFromCache/GetFundingHistoryFromCache.
        public List<BinanceKlineCandle> GetQuarterlyKlinesFromCache(string quarterlySymbol, string interval)
        {
            string normalizedSymbol = (quarterlySymbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            return LoadKlinesFromDisk(QuarterlyKlineCacheFile(normalizedSymbol, normalizedInterval));
        }

        // ─────────────────────────────────────────────────────────────────────
        // FUNDING RATE HISTORY (read-only, public endpoint) -- powers the funding-harvest edge.
        // Forward-paginated via startTime cursor; cached to storage/funding_cache/{SYMBOL}.csv as
        // fundingTime,fundingRate,markPrice. No auth, no trading side effects.
        // ─────────────────────────────────────────────────────────────────────
        public struct BinanceFundingPoint
        {
            public long FundingTimeMs;
            public decimal FundingRate;
            public decimal MarkPrice;
        }

        private static string FundingCacheFile(string normalizedSymbol)
        {
            string cacheDir = @"C:\APEX\storage\funding_cache";
            try { if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir); } catch { }
            return Path.Combine(cacheDir, normalizedSymbol + ".csv");
        }

        private static List<BinanceFundingPoint> LoadFundingFromDisk(string cacheFile)
        {
            var list = new List<BinanceFundingPoint>();
            try
            {
                if (!File.Exists(cacheFile)) return list;
                foreach (var line in File.ReadAllLines(cacheFile))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var parts = line.Split(',');
                    if (parts.Length < 2) continue;
                    long t = ParseLong(parts[0]);
                    decimal fr = ParseInvariantDecimal(parts[1]);
                    decimal mp = parts.Length >= 3 ? ParseInvariantDecimal(parts[2]) : 0m;
                    if (t > 0) list.Add(new BinanceFundingPoint { FundingTimeMs = t, FundingRate = fr, MarkPrice = mp });
                }
            }
            catch { }
            list.Sort((a, b) => a.FundingTimeMs.CompareTo(b.FundingTimeMs));
            return list;
        }

        private static void SaveFundingToDisk(string cacheFile, List<BinanceFundingPoint> points)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var p in points)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", p.FundingTimeMs, p.FundingRate, p.MarkPrice));
                File.WriteAllText(cacheFile, sb.ToString());
            }
            catch { }
        }

        private static List<BinanceFundingPoint> ParseFundingHistory(string json)
        {
            var list = new List<BinanceFundingPoint>();
            if (string.IsNullOrWhiteSpace(json)) return list;
            // Objects: {"symbol":"X","fundingTime":<ms>,"fundingRate":"<r>","markPrice":"<mp>"}
            var matches = Regex.Matches(
                json,
                "\"fundingTime\":(\\d+),\"fundingRate\":\"([^\"]*)\"(?:,\"markPrice\":\"([^\"]*)\")?",
                RegexOptions.CultureInvariant);
            for (int i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                if (m == null || !m.Success) continue;
                decimal mp = m.Groups.Count > 3 && m.Groups[3].Success ? ParseInvariantDecimal(m.Groups[3].Value) : 0m;
                list.Add(new BinanceFundingPoint
                {
                    FundingTimeMs = ParseLong(m.Groups[1].Value),
                    FundingRate = ParseInvariantDecimal(m.Groups[2].Value),
                    MarkPrice = mp
                });
            }
            return list;
        }

        public int BackfillFundingHistory(string symbol, DateTime targetFromUtc, int maxRequests, int delayMs)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            if (normalizedSymbol.Length == 0) return 0;
            string cacheFile = FundingCacheFile(normalizedSymbol);
            var existing = LoadFundingFromDisk(cacheFile);
            var dict = new Dictionary<long, BinanceFundingPoint>();
            foreach (var p in existing) dict[p.FundingTimeMs] = p;

            long targetFromMs = new DateTimeOffset(DateTime.SpecifyKind(targetFromUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            long latestMs = existing.Count > 0 ? existing[existing.Count - 1].FundingTimeMs : 0L;
            long cursorStartMs = latestMs > 0 ? latestMs + 1L : targetFromMs;

            int newCount = 0;
            for (int req = 0; req < maxRequests; req++)
            {
                string url = "/fapi/v1/fundingRate?symbol=" + Uri.EscapeDataString(normalizedSymbol)
                    + "&startTime=" + cursorStartMs.ToString(CultureInfo.InvariantCulture)
                    + "&limit=1000";
                RawResponse resp = null;
                try { resp = this.GetPublic(url); } catch (Exception) { }
                if (resp == null || !resp.Success || string.IsNullOrEmpty(resp.Body)) break;
                var fetched = ParseFundingHistory(resp.Body);
                if (fetched.Count == 0) break;
                long newestFetchedMs = 0L;
                foreach (var p in fetched)
                {
                    if (!dict.ContainsKey(p.FundingTimeMs)) newCount++;
                    dict[p.FundingTimeMs] = p;
                    if (p.FundingTimeMs > newestFetchedMs) newestFetchedMs = p.FundingTimeMs;
                }
                if (newestFetchedMs < cursorStartMs) break; // no progress
                cursorStartMs = newestFetchedMs + 1L;
                if (fetched.Count < 1000) break; // reached the present
                if (delayMs > 0) Thread.Sleep(delayMs);
            }

            if (newCount > 0)
            {
                var merged = new List<BinanceFundingPoint>(dict.Values);
                merged.Sort((a, b) => a.FundingTimeMs.CompareTo(b.FundingTimeMs));
                SaveFundingToDisk(cacheFile, merged);
            }
            return newCount;
        }

        // Read-only cache reader for the funding-harvest edge evaluator (no live API calls).
        public List<BinanceFundingPoint> GetFundingHistoryFromCache(string symbol)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            return LoadFundingFromDisk(FundingCacheFile(normalizedSymbol));
        }

        // Delta-funding velocity producer for the "Funding Velocity / Delta-Funding" edge
        // (repository guidelines 2026-07-27): current live rate minus the most recent CACHED reading (~1
        // funding interval ago), per symbol. Symbols with no cached history are omitted (not
        // zeroed) so the caller can tell "no signal" apart from "genuinely flat".
        public Dictionary<string, decimal> GetFundingVelocity(Dictionary<string, decimal> currentRates)
        {
            var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (currentRates == null) return result;
            foreach (var kv in currentRates)
            {
                List<BinanceFundingPoint> history;
                try { history = GetFundingHistoryFromCache(kv.Key); }
                catch { history = null; }
                if (history != null && history.Count > 0)
                {
                    result[kv.Key] = kv.Value - history[history.Count - 1].FundingRate;
                }
            }
            return result;
        }

        // RATE-LIMIT FIX (2026-07-28, found live: real Binance -1003 IP ban during a rate-limit episode).
        // GetAllFundingRates() and GetAllMarkPrices() both hit the exact same endpoint
        // (/fapi/v1/premiumIndex, full-universe weight) independently -- every live decision cycle called
        // it TWICE for data that comes back in a single response (each symbol block already carries both
        // markPrice and lastFundingRate). That's a pure 2x amplification of this loop's request weight for
        // zero benefit. Cache the raw response for a few seconds so both callers within the same cycle
        // (and any other caller within the TTL window) share one HTTP round trip, mirroring the existing
        // GetAllPricesCached() TTL-cache pattern above for a different endpoint.
        private static readonly object _premiumIndexCacheLock = new object();
        private static string _cachedPremiumIndexBody = null;
        private static DateTime _premiumIndexCacheExpiryUtc = DateTime.MinValue;

        private string GetPremiumIndexBodyCached()
        {
            lock (_premiumIndexCacheLock)
            {
                if (DateTime.UtcNow < _premiumIndexCacheExpiryUtc && !string.IsNullOrEmpty(_cachedPremiumIndexBody))
                    return _cachedPremiumIndexBody;

                RawResponse resp = null;
                try { resp = this.GetPublic("/fapi/v1/premiumIndex"); } catch (Exception) { }
                if (resp != null && resp.Success && !string.IsNullOrEmpty(resp.Body))
                {
                    _cachedPremiumIndexBody = resp.Body;
                    _premiumIndexCacheExpiryUtc = DateTime.UtcNow.AddSeconds(5);
                    return _cachedPremiumIndexBody;
                }
                return _cachedPremiumIndexBody;
            }
        }

        // Current funding rates for ALL USDT-perp symbols in one read-only call (public premiumIndex).
        // Powers the isolated funding-harvest paper runner. Returns symbol -> lastFundingRate (fraction).
        public Dictionary<string, decimal> GetAllFundingRates()
        {
            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            string body = GetPremiumIndexBodyCached();
            if (string.IsNullOrEmpty(body)) return map;
            // Objects: {"symbol":"X",..."markPrice":"..",..."lastFundingRate":"0.00010000",...}
            foreach (Match m in Regex.Matches(body, "\\{[^{}]*\\}", RegexOptions.CultureInvariant))
            {
                string block = m.Value;
                var sm = Regex.Match(block, "\"symbol\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.CultureInvariant);
                var fm = Regex.Match(block, "\"lastFundingRate\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
                if (!sm.Success || !fm.Success) continue;
                string sym = sm.Groups[1].Value;
                if (!sym.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)) continue;
                decimal rate = ParseInvariantDecimal(fm.Groups[1].Value);
                map[sym] = rate;
            }
            return map;
        }

        // Current mark prices for ALL USDT-perp symbols (public premiumIndex). Read-only; used by the
        // paper ledger to mark open paper positions to market. Returns symbol -> markPrice.
        public Dictionary<string, decimal> GetAllMarkPrices()
        {
            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            string body = GetPremiumIndexBodyCached();
            if (string.IsNullOrEmpty(body)) return map;
            foreach (Match m in Regex.Matches(body, "\\{[^{}]*\\}", RegexOptions.CultureInvariant))
            {
                string block = m.Value;
                var sm = Regex.Match(block, "\"symbol\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.CultureInvariant);
                var pm = Regex.Match(block, "\"markPrice\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
                if (!sm.Success || !pm.Success) continue;
                string sym = sm.Groups[1].Value;
                if (!sym.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)) continue;
                decimal mp = ParseInvariantDecimal(pm.Groups[1].Value);
                if (mp > 0m) map[sym] = mp;
            }
            return map;
        }

        // Benchmark-only frozen date range reader. Reads directly from the on-disk kline_cache CSV
        // (no live API calls, no "last N candles from now" anchoring) so that two invocations with the
        // same symbol/interval/range always see byte-identical input data -- the live GetKlines path
        // above is untouched and this has no effect on paper/testnet/mainnet trading.
        public BinanceKlineSeriesResult GetKlinesInRange(string symbol, string interval, DateTime fromUtc, DateTime toUtc)
        {
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            string cacheDir = @"C:\APEX\storage\kline_cache";
            string cacheFile = Path.Combine(cacheDir, string.Format("{0}_{1}.csv", normalizedSymbol, normalizedInterval));
            var allCandles = LoadKlinesFromDisk(cacheFile);

            long fromMs = new DateTimeOffset(DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            long toMs = new DateTimeOffset(DateTime.SpecifyKind(toUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            var ranged = new List<BinanceKlineCandle>();
            foreach (var c in allCandles)
            {
                if (c.OpenTimeMs >= fromMs && c.OpenTimeMs <= toMs)
                {
                    ranged.Add(c);
                }
            }

            var result = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, ranged.Count, ranged, string.Empty);
            result.SourceEndpoint = "LOCAL_CACHE_FROZEN_RANGE";
            return result;
        }

        private BinanceKlineSeriesResult GetKlinesInternal(string symbol, string interval, int limit, bool cacheOnly)
        {
            if (string.IsNullOrWhiteSpace(symbol))
                return new BinanceKlineSeriesResult { Success = false, Error = "SYMBOL_EMPTY", Candles = new List<BinanceKlineCandle>(), HistorySourceVerdict = "HISTORY_SOURCE_SYMBOL_BAD", HistorySourceRootCause = "SYMBOL_BAD", SymbolVerdict = "SYMBOL_BAD", IntervalVerdict = "INTERVAL_UNKNOWN" };
            if (string.IsNullOrWhiteSpace(interval))
                return new BinanceKlineSeriesResult { Success = false, Error = "INTERVAL_EMPTY", Candles = new List<BinanceKlineCandle>(), HistorySourceVerdict = "HISTORY_SOURCE_INTERVAL_BAD", HistorySourceRootCause = "INTERVAL_BAD", SymbolVerdict = "SYMBOL_UNKNOWN", IntervalVerdict = "INTERVAL_BAD" };
            string normalizedSymbol = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            string normalizedInterval = NormalizeInterval(interval);
            string symbolVerdict = IsValidKlineSymbol(normalizedSymbol) ? "SYMBOL_OK" : "SYMBOL_BAD";
            if (!string.Equals(symbolVerdict, "SYMBOL_OK", StringComparison.OrdinalIgnoreCase))
            {
                return new BinanceKlineSeriesResult
                {
                    Success = false,
                    Symbol = normalizedSymbol,
                    Interval = interval,
                    NormalizedInterval = normalizedInterval,
                    Error = "SYMBOL_UNSUPPORTED",
                    Candles = new List<BinanceKlineCandle>(),
                    CacheMiss = true,
                    SourceEndpoint = "/fapi/v1/klines",
                    HistorySourceVerdict = "HISTORY_SOURCE_SYMBOL_BAD",
                    HistorySourceRootCause = "SYMBOL_BAD",
                    SymbolVerdict = symbolVerdict,
                    IntervalVerdict = string.IsNullOrWhiteSpace(normalizedInterval) ? "INTERVAL_BAD" : "INTERVAL_OK"
                };
            }
            if (string.IsNullOrWhiteSpace(normalizedInterval))
            {
                return new BinanceKlineSeriesResult
                {
                    Success = false,
                    Symbol = normalizedSymbol,
                    Interval = interval,
                    NormalizedInterval = "INVALID",
                    Error = "INTERVAL_UNSUPPORTED",
                    Candles = new List<BinanceKlineCandle>(),
                    CacheMiss = true,
                    SourceEndpoint = "/fapi/v1/klines",
                    HistorySourceVerdict = "HISTORY_SOURCE_INTERVAL_BAD",
                    HistorySourceRootCause = "INTERVAL_BAD",
                    SymbolVerdict = symbolVerdict,
                    IntervalVerdict = "INTERVAL_BAD"
                };
            }
            if (limit <= 0)
                limit = 1500;
            if (limit > 1500)
                limit = 1500;

            string cacheKey = BuildKlineCacheKey(normalizedSymbol, normalizedInterval, limit);
            DateTime nowUtc = DateTime.UtcNow;
            BinanceKlineCacheEntry cached = null;
            lock (KlineCacheSync)
            {
                if (KlineCache.ContainsKey(cacheKey))
                    cached = KlineCache[cacheKey];
            }
            if (cached != null)
            {
                double cacheAgeSec = Math.Max(0d, (nowUtc - cached.CachedUtc).TotalSeconds);
                if (cacheAgeSec <= BuildKlineCacheTtlSeconds(normalizedInterval))
                {
                    var cacheResult = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, limit, cached.Candles, string.Empty);
                    cacheResult.CacheHit = true;
                    cacheResult.CacheMiss = false;
                    cacheResult.CacheAgeSec = Math.Round((decimal)cacheAgeSec, 2);
                    cacheResult.SourceFreshnessUtc = cached.CachedUtc.ToString("O", CultureInfo.InvariantCulture);
                    return cacheResult;
                }
            }

            if (cacheOnly)
            {
                return new BinanceKlineSeriesResult
                {
                    Success = false,
                    Symbol = normalizedSymbol,
                    Interval = interval,
                    NormalizedInterval = normalizedInterval,
                    RequestedLimit = limit,
                    Error = "CACHE_MISS_AND_CACHE_ONLY_REQUESTED",
                    Candles = new List<BinanceKlineCandle>(),
                    CacheHit = false,
                    CacheMiss = true,
                    SourceEndpoint = "LOCAL_CACHE"
                };
            }

            string cacheDir = @"C:\APEX\storage\kline_cache";
            string cacheFile = Path.Combine(cacheDir, string.Format("{0}_{1}.csv", normalizedSymbol, normalizedInterval));
            var diskCandles = LoadKlinesFromDisk(cacheFile);

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long intervalMs = GetIntervalMs(normalizedInterval);
            if (intervalMs <= 0L) intervalMs = 30L * 60L * 1000L;

            long lastCandleTimeMs = diskCandles.Count > 0 ? diskCandles[diskCandles.Count - 1].OpenTimeMs : 0L;
            bool diskCacheFresh = diskCandles.Count > 0 && (nowMs - lastCandleTimeMs <= intervalMs);

            if (diskCacheFresh)
            {
                lock (KlineCacheSync)
                {
                    KlineCache[cacheKey] = new BinanceKlineCacheEntry
                    {
                        CachedUtc = nowUtc,
                        Candles = diskCandles
                    };
                }
                var cacheResult = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, limit, diskCandles, string.Empty);
                cacheResult.CacheHit = true;
                cacheResult.CacheMiss = false;
                cacheResult.SourceFreshnessUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture);
                return cacheResult;
            }

            try
            {
                RawResponse resp = null;
                bool isFallback = false;

                string url = "/fapi/v1/klines?symbol=" + Uri.EscapeDataString(normalizedSymbol) + "&interval=" + Uri.EscapeDataString(normalizedInterval);
                if (diskCandles.Count > 0)
                {
                    url += "&startTime=" + lastCandleTimeMs.ToString(CultureInfo.InvariantCulture) + "&limit=1500";
                }
                else
                {
                    url += "&limit=" + Math.Max(limit, 1500).ToString(CultureInfo.InvariantCulture);
                }

                // Real mainnet failure reason, captured BEFORE resp gets reassigned to the testnet
                // fallback response below -- previously discarded entirely, so every one of the
                // hundreds of FALLBACK_TO_TESTNET_SUCCESS events/hour logged only that a fallback
                // happened, never why the mainnet call itself failed (rate limit? ban? timeout?
                // symbol truly absent?). No way to diagnose the actual cause after the fact.
                string mainnetFailureReason = null;
                try
                {
                    resp = this.GetPublic(url);
                    if (resp != null && !resp.Success)
                        mainnetFailureReason = resp.Error;
                }
                catch (Exception mainnetEx)
                {
                    mainnetFailureReason = "EXCEPTION:" + mainnetEx.Message;
                }

                if (resp == null || !resp.Success)
                {
                    if (mainnetFailureReason == null)
                        mainnetFailureReason = "NULL_RESPONSE";
                    try
                    {
                        resp = this.GetPublicTestnet(url);
                        if (resp != null && resp.Success)
                        {
                            isFallback = true;
                        }
                    }
                    catch (Exception)
                    {
                    }
                }


                List<BinanceKlineCandle> mergedCandles = diskCandles;

                if (resp != null && resp.Success)
                {
                    var newCandles = ParseKlines(resp.Body);
                    if (newCandles.Count > 0)
                    {
                        var dict = new Dictionary<long, BinanceKlineCandle>();
                        foreach (var c in diskCandles)
                        {
                            dict[c.OpenTimeMs] = c;
                        }
                        foreach (var c in newCandles)
                        {
                            dict[c.OpenTimeMs] = c;
                        }
                        mergedCandles = new List<BinanceKlineCandle>(dict.Values);
                        mergedCandles.Sort((a, b) => a.OpenTimeMs.CompareTo(b.OpenTimeMs));

                        if (mergedCandles.Count > 5000)
                        {
                            mergedCandles = mergedCandles.GetRange(mergedCandles.Count - 5000, 5000);
                        }

                        SaveKlinesToDisk(cacheFile, mergedCandles);
                    }
                }
                else if (diskCandles.Count > 0)
                {
                    LogKlineFetchError(normalizedSymbol, interval, limit, "NETWORK_FAILED_FALLBACK_TO_DISK_CACHE");
                    lock (KlineCacheSync)
                    {
                        KlineCache[cacheKey] = new BinanceKlineCacheEntry
                        {
                            CachedUtc = nowUtc,
                            Candles = diskCandles
                        };
                    }
                    var cacheResult = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, limit, diskCandles, string.Empty);
                    cacheResult.CacheHit = true;
                    cacheResult.CacheMiss = true;
                    cacheResult.SourceFreshnessUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture);
                    return cacheResult;
                }
                else
                {
                    var errorMsg = (resp != null) ? resp.Error : "MAINNET_AND_TESTNET_OFFLINE";
                    LogKlineFetchError(normalizedSymbol, interval, limit, errorMsg);
                    return new BinanceKlineSeriesResult
                    {
                        Success = false,
                        Symbol = normalizedSymbol,
                        Interval = interval,
                        NormalizedInterval = normalizedInterval,
                        RequestedLimit = limit,
                        Error = errorMsg,
                        Candles = new List<BinanceKlineCandle>(),
                        CacheHit = false,
                        CacheMiss = true,
                        SourceEndpoint = "/fapi/v1/klines"
                    };
                }

                lock (KlineCacheSync)
                {
                    KlineCache[cacheKey] = new BinanceKlineCacheEntry
                    {
                        CachedUtc = nowUtc,
                        Candles = mergedCandles
                    };
                }

                var result = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, limit, mergedCandles, string.Empty);
                result.CacheHit = false;
                result.CacheMiss = true;
                result.CacheAgeSec = 0m;
                result.SourceFreshnessUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture);
                if (isFallback)
                {
                    result.SourceEndpoint = "/fapi/v1/klines (Testnet)";
                    LogKlineFetchError(normalizedSymbol, interval, limit,
                        "FALLBACK_TO_TESTNET_SUCCESS:" + Apex.Platform.Secrets.SecretMasking.MaskText(mainnetFailureReason ?? "UNKNOWN"));
                }
                return result;
            }
            catch (Exception ex)
            {
                if (diskCandles.Count > 0)
                {
                    lock (KlineCacheSync)
                    {
                        KlineCache[cacheKey] = new BinanceKlineCacheEntry
                        {
                            CachedUtc = nowUtc,
                            Candles = diskCandles
                        };
                    }
                    var cacheResult = BuildKlineResultFromCandles(normalizedSymbol, interval, normalizedInterval, limit, diskCandles, string.Empty);
                    cacheResult.CacheHit = true;
                    cacheResult.CacheMiss = true;
                    cacheResult.SourceFreshnessUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture);
                    return cacheResult;
                }

                return new BinanceKlineSeriesResult
                {
                    Success = false,
                    Symbol = normalizedSymbol,
                    Interval = interval,
                    NormalizedInterval = normalizedInterval,
                    RequestedLimit = limit,
                    Error = ex.Message,
                    Candles = new List<BinanceKlineCandle>(),
                    CacheHit = false,
                    CacheMiss = true,
                    SourceEndpoint = "/fapi/v1/klines"
                };
            }
        }

        private static BinanceKlineSeriesResult BuildKlineResultFromCandles(string symbol, string rawInterval, string normalizedInterval, int limit, List<BinanceKlineCandle> candles, string error)
        {
            var sourceCandles = candles ?? new List<BinanceKlineCandle>();
            var safeCandles = new List<BinanceKlineCandle>(sourceCandles);
            int duplicateCount = 0;
            int missingCount = 0;
            int staleCount = 0;
            int badCandleCount = 0;
            int zeroCandleCount = 0;
            int invalidOhlcvCount = 0;
            bool partialLast = false;
            string utcAlignmentVerdict = "UTC_ALIGNMENT_OK";
            long intervalMs = GetIntervalMs(normalizedInterval);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (safeCandles.Count > 0)
            {
                var last = safeCandles[safeCandles.Count - 1];
                if (last != null && last.CloseTimeMs > 0L && last.CloseTimeMs > nowMs)
                {
                    partialLast = true;
                    safeCandles.RemoveAt(safeCandles.Count - 1);
                }
            }
            var seenOpenTimes = new HashSet<long>();
            long previousOpen = 0L;
            for (int i = 0; i < safeCandles.Count; i++)
            {
                var candle = safeCandles[i];
                if (candle == null)
                    continue;
                bool zeroCandle = candle.Open <= 0m || candle.Close <= 0m || candle.High <= 0m || candle.Low <= 0m;
                bool invalidOhlcv = candle.High < candle.Low
                    || candle.High < Math.Max(candle.Open, candle.Close)
                    || candle.Low > Math.Min(candle.Open, candle.Close);
                if (zeroCandle)
                    zeroCandleCount++;
                if (invalidOhlcv)
                    invalidOhlcvCount++;
                if (zeroCandle || invalidOhlcv)
                    badCandleCount++;
                if (!seenOpenTimes.Add(candle.OpenTimeMs))
                    duplicateCount++;
                if (i > 0 && intervalMs > 0L)
                {
                    long delta = candle.OpenTimeMs - previousOpen;
                    if (delta > intervalMs)
                        missingCount += (int)Math.Max(1L, (delta / intervalMs) - 1L);
                    if (delta <= 0L)
                        utcAlignmentVerdict = "UTC_ALIGNMENT_ERROR";
                }
                if (intervalMs > 0L)
                {
                    if ((candle.OpenTimeMs % intervalMs) != 0L)
                        utcAlignmentVerdict = "UTC_ALIGNMENT_ERROR";
                    if (i == safeCandles.Count - 1)
                    {
                        long staleThreshold = intervalMs * 2L;
                        if ((nowMs - candle.OpenTimeMs) > staleThreshold)
                            staleCount++;
                    }
                }
                previousOpen = candle.OpenTimeMs;
            }

            string integritySeed = symbol + "|" + normalizedInterval + "|" + safeCandles.Count.ToString(CultureInfo.InvariantCulture) + "|" + duplicateCount.ToString(CultureInfo.InvariantCulture) + "|" + missingCount.ToString(CultureInfo.InvariantCulture);
            string verdict = "HISTORY_SOURCE_OK";
            string rootCause = "NONE";
            string intervalVerdict = string.IsNullOrWhiteSpace(normalizedInterval) ? "INTERVAL_BAD" : "INTERVAL_OK";
            string symbolVerdict = IsValidKlineSymbol(symbol) ? "SYMBOL_OK" : "SYMBOL_BAD";
            if (!string.Equals(symbolVerdict, "SYMBOL_OK", StringComparison.OrdinalIgnoreCase))
            {
                verdict = "HISTORY_SOURCE_SYMBOL_BAD";
                rootCause = "SYMBOL_BAD";
            }
            else if (!string.Equals(intervalVerdict, "INTERVAL_OK", StringComparison.OrdinalIgnoreCase))
            {
                verdict = "HISTORY_SOURCE_INTERVAL_BAD";
                rootCause = "INTERVAL_BAD";
            }
            else if (zeroCandleCount > 0)
            {
                verdict = "HISTORY_SOURCE_DATA_BAD";
                rootCause = "ZERO_CANDLES";
            }
            else if (invalidOhlcvCount > 0 || badCandleCount > 0)
            {
                verdict = "HISTORY_SOURCE_DATA_BAD";
                rootCause = invalidOhlcvCount > 0 ? "INVALID_OHLCV" : "BAD_CANDLES";
            }
            else if (duplicateCount > 0)
            {
                verdict = "HISTORY_SOURCE_DATA_BAD";
                rootCause = "DUPLICATE_CANDLES";
            }
            else if (missingCount > 0)
            {
                verdict = "HISTORY_SOURCE_INSUFFICIENT_DEPTH";
                rootCause = "MISSING_CANDLES";
            }
            else if (utcAlignmentVerdict != "UTC_ALIGNMENT_OK")
            {
                verdict = "HISTORY_SOURCE_TIME_ALIGNMENT_BAD";
                rootCause = "UTC_ALIGNMENT_ERROR";
            }
            else if (partialLast)
            {
                rootCause = "PARTIAL_LAST_CANDLE_REJECTED";
            }
            else if (staleCount > 0)
            {
                verdict = "HISTORY_SOURCE_CACHE_STALE";
                rootCause = "CACHE_STALE";
            }

            return new BinanceKlineSeriesResult
            {
                Success = string.IsNullOrWhiteSpace(error),
                Symbol = symbol,
                Interval = rawInterval,
                NormalizedInterval = normalizedInterval,
                RequestedLimit = limit,
                Error = error,
                Candles = safeCandles,
                SourceEndpoint = "/fapi/v1/klines",
                CandleCount = safeCandles.Count,
                MissingCandleCount = missingCount,
                DuplicateCandleCount = duplicateCount,
                StaleCandleCount = staleCount,
                BadCandleCount = badCandleCount,
                ZeroCandleCount = zeroCandleCount,
                InvalidOhlcvCount = invalidOhlcvCount,
                PartialLastCandleUsed = partialLast,
                UtcAlignmentVerdict = utcAlignmentVerdict,
                HistorySourceVerdict = verdict,
                HistorySourceRootCause = rootCause,
                IntervalVerdict = intervalVerdict,
                SymbolVerdict = symbolVerdict,
                IntegrityHash = Math.Abs(integritySeed.GetHashCode()).ToString("X", CultureInfo.InvariantCulture),
                StaleRejectionReason = rootCause
            };
        }

        private static string BuildKlineCacheKey(string symbol, string interval, int limit)
        {
            return symbol + "|" + interval + "|" + limit.ToString(CultureInfo.InvariantCulture) + "|MAINNET_READ_ONLY_PUBLIC_KLINES";
        }

        private static int BuildKlineCacheTtlSeconds(string interval)
        {
            return 900;
        }

        private static string NormalizeInterval(string interval)
        {
            string value = (interval ?? string.Empty).Trim().ToLowerInvariant();
            switch (value)
            {
                case "1m":
                case "3m":
                case "5m":
                case "15m":
                case "30m":
                case "1h":
                case "2h":
                case "4h":
                case "8h":
                case "12h":
                    return value;
                case "24h":
                case "1d":
                    return "1d";
                case "2d":
                    return "1d";
                case "72h":
                case "3d":
                    return "3d";
                default:
                    return string.Empty;
            }
        }

        private static bool IsValidKlineSymbol(string symbol)
        {
            string value = (symbol ?? string.Empty).Trim().ToUpperInvariant();
            if (value.Length < 6 || value.Length > 30)
                return false;
            bool hasLetter = false;
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch >= 'A' && ch <= 'Z')
                    hasLetter = true;
                else if (!(ch >= '0' && ch <= '9'))
                    return false;
            }

            return hasLetter;
        }

        private static long GetIntervalMs(string interval)
        {
            switch ((interval ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "1m": return 1L * 60L * 1000L;
                case "3m": return 3L * 60L * 1000L;
                case "5m": return 5L * 60L * 1000L;
                case "15m": return 15L * 60L * 1000L;
                case "30m": return 30L * 60L * 1000L;
                case "1h": return 60L * 60L * 1000L;
                case "2h": return 2L * 60L * 60L * 1000L;
                case "4h": return 4L * 60L * 60L * 1000L;
                case "8h": return 8L * 60L * 60L * 1000L;
                case "12h": return 12L * 60L * 60L * 1000L;
                case "24h":
                case "1d": return 24L * 60L * 60L * 1000L;
                case "2d": return 48L * 60L * 60L * 1000L;
                case "72h":
                case "3d": return 72L * 60L * 60L * 1000L;
                default: return 0L;
            }
        }

        private RawResponse GetPublic(string path)
        {
            lock (connectivityLock)
            {
                if (isOffline && DateTime.UtcNow < nextConnectivityCheckUtc)
                {
                    return new RawResponse { Success = false, Error = "MAINNET_REST_API_OFFLINE" };
                }
            }

            var url = MainnetFuturesBase + path;
            string lastError = null;

            for (var attempt = 1; attempt <= MaxRetries; attempt++)
            {
                BinanceGlobalRateLimiter.Throttle();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.Timeout = RequestTimeoutMs;
                    req.UserAgent = "APEX-MAINNET-READONLY/1.0";
                    // NO X-MBX-APIKEY header — this is intentional and enforced.
                    req.ContentLength = 0;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        lock (connectivityLock)
                        {
                            isOffline = false;
                        }
                        BinanceGlobalRateLimiter.ReportUsedWeight(BinanceGlobalRateLimiter.TryParseUsedWeight(resp.Headers));
                        return new RawResponse { Success = true, Body = reader.ReadToEnd() };
                    }
                }
                catch (WebException webEx)
                {
                    string errorBody = null;
                    if (webEx.Response != null)
                    {
                        try
                        {
                            using (var response = webEx.Response)
                            {
                                // A -1003 ban itself still carries this header (the response that tells us
                                // we just got banned is also the most valuable weight reading we'll ever
                                // see) -- capture it here too, not just on the success path above.
                                BinanceGlobalRateLimiter.ReportUsedWeight(BinanceGlobalRateLimiter.TryParseUsedWeight(response.Headers));
                                using (var r = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                                    errorBody = r.ReadToEnd();
                            }
                        }
                        catch { }
                    }

                    lastError = errorBody ?? webEx.Message;

                    // No retry on symbol validation errors
                    if (errorBody != null
                        && (errorBody.Contains("-1100") || errorBody.Contains("-1102")
                            || errorBody.Contains("-1121")))
                    {
                        return new RawResponse { Success = false, Error = lastError };
                    }

                    if (webEx.Status != WebExceptionStatus.ProtocolError)
                    {
                        lock (connectivityLock)
                        {
                            isOffline = true;
                            nextConnectivityCheckUtc = DateTime.UtcNow.AddMinutes(5);
                        }
                        return new RawResponse { Success = false, Error = "MAINNET_REST_API_OFFLINE" };
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    lock (connectivityLock)
                    {
                        isOffline = true;
                        nextConnectivityCheckUtc = DateTime.UtcNow.AddMinutes(5);
                    }
                    return new RawResponse { Success = false, Error = "MAINNET_REST_API_OFFLINE" };
                }

                if (attempt < MaxRetries)
                    Thread.Sleep(RetryBaseMs * attempt);
            }

            return new RawResponse { Success = false, Error = lastError ?? "unknown error" };
        }

        // Public (unauthenticated) GET against Binance's SPOT mainnet REST API
        // (https://api.binance.com) -- separate host from MainnetFuturesBase above, deliberately
        // isolated from the futures isOffline/connectivity-cache state so a spot-API hiccup never
        // marks the (unrelated) futures client offline. Used only by BackfillSpotKlineHistory.
        private RawResponse GetPublicSpot(string path)
        {
            var url = MainnetSpotBase + path;
            string lastError = null;

            for (var attempt = 1; attempt <= MaxRetries; attempt++)
            {
                BinanceGlobalRateLimiter.Throttle();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.Timeout = RequestTimeoutMs;
                    req.UserAgent = "APEX-MAINNET-READONLY/1.0";
                    // NO X-MBX-APIKEY header — this is intentional and enforced.
                    req.ContentLength = 0;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return new RawResponse { Success = true, Body = reader.ReadToEnd() };
                    }
                }
                catch (WebException webEx)
                {
                    string errorBody = null;
                    if (webEx.Response != null)
                    {
                        try
                        {
                            using (var response = webEx.Response)
                            using (var r = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                                errorBody = r.ReadToEnd();
                        }
                        catch { }
                    }

                    lastError = errorBody ?? webEx.Message;

                    // No retry on symbol validation / bad-request errors
                    if (errorBody != null
                        && (errorBody.Contains("-1100") || errorBody.Contains("-1102")
                            || errorBody.Contains("-1121")))
                    {
                        return new RawResponse { Success = false, Error = lastError };
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }

                if (attempt < MaxRetries)
                    Thread.Sleep(RetryBaseMs * attempt);
            }

            return new RawResponse { Success = false, Error = lastError ?? "unknown error" };
        }

        private RawResponse GetPublicTestnet(string path)
        {
            var url = "https://testnet.binancefuture.com" + path;
            string lastError = null;

            for (var attempt = 1; attempt <= MaxRetries; attempt++)
            {
                BinanceGlobalRateLimiter.Throttle();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.Timeout = RequestTimeoutMs;
                    req.UserAgent = "APEX-TESTNET-FALLBACK/1.0";
                    req.ContentLength = 0;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return new RawResponse { Success = true, Body = reader.ReadToEnd() };
                    }
                }
                catch (WebException webEx)
                {
                    string errorBody = null;
                    if (webEx.Response != null)
                    {
                        try
                        {
                            using (var response = webEx.Response)
                            using (var r = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                                errorBody = r.ReadToEnd();
                        }
                        catch { }
                    }
                    lastError = errorBody ?? webEx.Message;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }

                if (attempt < MaxRetries)
                    Thread.Sleep(RetryBaseMs * attempt);
            }

            return new RawResponse { Success = false, Error = lastError ?? "unknown error" };
        }

        private static readonly object _klineLogLock = new object();
        private static void LogKlineFetchError(string symbol, string interval, int limit, string error)
        {
            try
            {
                lock (_klineLogLock)
                {
                    string dir = @"C:\APEX\runtime\logs";
                    if (!System.IO.Directory.Exists(dir))
                    {
                        System.IO.Directory.CreateDirectory(dir);
                    }
                    string path = System.IO.Path.Combine(dir, "kline_fetch_errors.log");
                    string message = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] Symbol: {1}, Interval: {2}, Limit: {3}, Error: {4}\r\n",
                        System.DateTime.UtcNow, symbol, interval, limit, error);
                    System.IO.File.AppendAllText(path, message, System.Text.Encoding.UTF8);
                }
            }
            catch { }
        }

        // ─────────────────────────────────────────────────────────────────────
        // PRIVATE: JSON FIELD PARSING
        // ─────────────────────────────────────────────────────────────────────

        private static decimal ParseDecimal(string json, string field)
        {
            if (json == null) return 0m;
            var key = "\"" + field + "\":";
            var idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return 0m;
            idx += key.Length;
            var quoted = idx < json.Length && json[idx] == '"';
            if (quoted) idx++;
            var endChars = quoted ? new[] { '"' } : new[] { ',', '}', '\n', ']' };
            var end = json.IndexOfAny(endChars, idx);
            if (end < 0) end = json.Length;
            var token = json.Substring(idx, end - idx).Trim();
            decimal result;
            decimal.TryParse(token, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out result);
            return result;
        }

        private static string ParseString(string json, string field)
        {
            if (json == null) return null;
            var key = "\"" + field + "\":\"";
            var idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return null;
            idx += key.Length;
            var end = json.IndexOf('"', idx);
            if (end < 0) return null;
            return json.Substring(idx, end - idx);
        }

        private static List<BinanceKlineCandle> ParseKlines(string json)
        {
            var candles = new List<BinanceKlineCandle>();
            if (string.IsNullOrWhiteSpace(json))
                return candles;

            var matches = Regex.Matches(
                json,
                "\\[(\\d+),\"([^\"]+)\",\"([^\"]+)\",\"([^\"]+)\",\"([^\"]+)\",\"([^\"]+)\",(\\d+)",
                RegexOptions.CultureInvariant);
            for (int i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                if (match == null || !match.Success || match.Groups.Count < 8)
                    continue;
                candles.Add(new BinanceKlineCandle
                {
                    OpenTimeMs = ParseLong(match.Groups[1].Value),
                    Open = ParseInvariantDecimal(match.Groups[2].Value),
                    High = ParseInvariantDecimal(match.Groups[3].Value),
                    Low = ParseInvariantDecimal(match.Groups[4].Value),
                    Close = ParseInvariantDecimal(match.Groups[5].Value),
                    Volume = ParseInvariantDecimal(match.Groups[6].Value),
                    CloseTimeMs = ParseLong(match.Groups[7].Value)
                });
            }

            return candles;
        }

        private static long ParseLong(string raw)
        {
            long value;
            return long.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out value) ? value : 0L;
        }

        private static decimal ParseInvariantDecimal(string raw)
        {
            decimal value;
            return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out value) ? value : 0m;
        }

        private static BinanceLotSizeFilter ParseLotSizeFilter(string json, string symbol)
        {
            var filter = new BinanceLotSizeFilter { Found = false };
            if (string.IsNullOrWhiteSpace(json)) { filter.Error = "Empty exchangeInfo payload."; return filter; }

            var symbolBlock = json;
            if (!string.IsNullOrWhiteSpace(symbol))
            {
                var symbolToken = "\"symbol\":\"" + symbol + "\"";
                var symbolIdx = json.IndexOf(symbolToken, StringComparison.OrdinalIgnoreCase);
                if (symbolIdx >= 0)
                {
                    var nextIdx = json.IndexOf("\"symbol\":\"", symbolIdx + symbolToken.Length, StringComparison.Ordinal);
                    symbolBlock = nextIdx > symbolIdx ? json.Substring(symbolIdx, nextIdx - symbolIdx) : json.Substring(symbolIdx);
                }
            }

            var searchToken = "\"filterType\":\"LOT_SIZE\"";
            var idx2 = symbolBlock.IndexOf(searchToken, StringComparison.Ordinal);
            if (idx2 < 0) { filter.Error = "LOT_SIZE filter not found."; return filter; }
            idx2++;
            var blockStart = symbolBlock.LastIndexOf('{', idx2);
            var blockEnd = symbolBlock.IndexOf('}', idx2);
            if (blockStart < 0 || blockEnd < 0) { filter.Error = "Cannot parse LOT_SIZE block."; return filter; }

            var block = symbolBlock.Substring(blockStart, blockEnd - blockStart + 1);
            filter.Found = true;
            filter.MinQty = ParseDecimal(block, "minQty");
            filter.MaxQty = ParseDecimal(block, "maxQty");
            filter.StepSize = ParseDecimal(block, "stepSize");

            // REAL BUG FIX (2026-07-29, found live: persistent -1111/-4014 precision/tick-size rejections
            // continuing for days AFTER the 2026-07-24 rounding fix was deployed). That fix's rounding math
            // (Math.Ceiling/Floor against lot.TickSize in FastLoopOrchestrator) was always correct, but this
            // parser never populated TickSize at all -- it only ever read minQty/maxQty/stepSize from the
            // LOT_SIZE filter block, never tickSize from the SEPARATE PRICE_FILTER block Binance returns.
            // filter.TickSize was silently 0m for every symbol, forever, so every "lot.TickSize > 0m" guard
            // at the call site was always false and the rounding code path never actually ran. Same
            // block-extraction pattern as MIN_NOTIONAL directly below.
            var pidx = symbolBlock.IndexOf("\"filterType\":\"PRICE_FILTER\"", StringComparison.Ordinal);
            if (pidx >= 0)
            {
                var ps = symbolBlock.LastIndexOf('{', pidx);
                var pe = symbolBlock.IndexOf('}', pidx);
                if (ps >= 0 && pe >= 0)
                {
                    var pb = symbolBlock.Substring(ps, pe - ps + 1);
                    filter.TickSize = ParseDecimal(pb, "tickSize");
                }
            }

            var midx = symbolBlock.IndexOf("MIN_NOTIONAL", StringComparison.Ordinal);
            if (midx >= 0)
            {
                var ns = symbolBlock.LastIndexOf('{', midx);
                var ne = symbolBlock.IndexOf('}', midx);
                if (ns >= 0 && ne >= 0)
                {
                    var nb = symbolBlock.Substring(ns, ne - ns + 1);
                    var n = ParseDecimal(nb, "minNotional");
                    if (n == 0m) n = ParseDecimal(nb, "notional");
                    filter.MinNotional = n;
                }
            }

            return filter;
        }

        private static List<BinanceFuturesSymbolInfo> ParseFuturesSymbolInfo(string json)
        {
            var result = new List<BinanceFuturesSymbolInfo>();
            if (string.IsNullOrWhiteSpace(json)) return result;

            var symbolsStart = json.IndexOf("\"symbols\":[", StringComparison.Ordinal);
            if (symbolsStart < 0) return result;

            var pos = symbolsStart + "\"symbols\":[".Length;
            while (pos < json.Length)
            {
                var symbolKey = json.IndexOf("\"symbol\":\"", pos, StringComparison.Ordinal);
                if (symbolKey < 0) break;
                var objectStart = json.LastIndexOf('{', symbolKey);
                if (objectStart < 0) break;
                var nextSymbolKey = json.IndexOf("\"symbol\":\"", symbolKey + 10, StringComparison.Ordinal);
                var objectEnd = nextSymbolKey > symbolKey
                    ? json.LastIndexOf('}', nextSymbolKey)
                    : json.IndexOf("]}", symbolKey, StringComparison.Ordinal);
                if (objectEnd < objectStart) objectEnd = json.IndexOf('}', symbolKey);
                if (objectEnd < objectStart) break;

                var block = json.Substring(objectStart, objectEnd - objectStart + 1);
                var symbol = ParseString(block, "symbol");
                var info = new BinanceFuturesSymbolInfo
                {
                    Symbol = symbol,
                    BaseAsset = ParseString(block, "baseAsset"),
                    QuoteAsset = ParseString(block, "quoteAsset"),
                    Status = ParseString(block, "status"),
                    ContractType = ParseString(block, "contractType")
                };
                var lot = ParseLotSizeFilter(block, symbol);
                info.MinQty = lot.MinQty;
                info.MaxQty = lot.MaxQty;
                info.StepSize = lot.StepSize;
                info.MinNotional = lot.MinNotional;
                info.Success = IsUsdtPerpetualTradingSymbol(info) && lot.Found && lot.StepSize > 0m;
                info.Error = info.Success ? null : "SYMBOL_FILTERED";
                if (info.Success) result.Add(info);

                pos = nextSymbolKey > symbolKey ? nextSymbolKey : objectEnd + 1;
            }

            return result;
        }

        private static bool IsUsdtPerpetualTradingSymbol(BinanceFuturesSymbolInfo info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.Symbol)) return false;
            if (!string.Equals(info.QuoteAsset, "USDT", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(info.Status, "TRADING", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(info.ContractType, "PERPETUAL", StringComparison.OrdinalIgnoreCase)) return false;
            var symbol = info.Symbol.ToUpperInvariant();
            if (!symbol.EndsWith("USDT", StringComparison.Ordinal) || symbol.IndexOf("_", StringComparison.Ordinal) >= 0) return false;
            if (symbol.EndsWith("UPUSDT", StringComparison.Ordinal)
                || symbol.EndsWith("DOWNUSDT", StringComparison.Ordinal)
                || symbol.EndsWith("BULLUSDT", StringComparison.Ordinal)
                || symbol.EndsWith("BEARUSDT", StringComparison.Ordinal)) return false;
            var baseAsset = (info.BaseAsset ?? string.Empty).ToUpperInvariant();
            var stableBases = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "USDT", "USDC", "BUSD", "FDUSD", "TUSD", "USDP", "DAI", "EUR", "GBP", "TRY", "BRL", "UST", "USTC"
            };
            return !stableBases.Contains(baseAsset);
        }

        // ─────────────────────────────────────────────────────────────────────
        // PRIVATE: RAW HTTP RESPONSE
        // ─────────────────────────────────────────────────────────────────────

        private sealed class RawResponse
        {
            public bool Success { get; set; }
            public string Body { get; set; }
            public string Error { get; set; }
        }

        private sealed class BinanceKlineCacheEntry
        {
            public DateTime CachedUtc { get; set; }
            public List<BinanceKlineCandle> Candles { get; set; }
        }

        public sealed class BinanceKlineCandle
        {
            public long OpenTimeMs { get; set; }
            public long CloseTimeMs { get; set; }
            public decimal Open { get; set; }
            public decimal High { get; set; }
            public decimal Low { get; set; }
            public decimal Close { get; set; }
            public decimal Volume { get; set; }
        }

        public sealed class BinanceKlineSeriesResult
        {
            public BinanceKlineSeriesResult()
            {
                this.Candles = new List<BinanceKlineCandle>();
            }

            public bool Success { get; set; }
            public string Symbol { get; set; }
            public string Interval { get; set; }
            public string NormalizedInterval { get; set; }
            public int RequestedLimit { get; set; }
            public string Error { get; set; }
            public List<BinanceKlineCandle> Candles { get; set; }
            public string SourceEndpoint { get; set; }
            public string SourceFreshnessUtc { get; set; }
            public string IntegrityHash { get; set; }
            public int CandleCount { get; set; }
            public int MissingCandleCount { get; set; }
            public int DuplicateCandleCount { get; set; }
            public int StaleCandleCount { get; set; }
            public int BadCandleCount { get; set; }
            public int ZeroCandleCount { get; set; }
            public int InvalidOhlcvCount { get; set; }
            public bool PartialLastCandleUsed { get; set; }
            public string UtcAlignmentVerdict { get; set; }
            public string HistorySourceVerdict { get; set; }
            public string HistorySourceRootCause { get; set; }
            public string IntervalVerdict { get; set; }
            public string SymbolVerdict { get; set; }
            public bool CacheHit { get; set; }
            public bool CacheMiss { get; set; }
            public decimal CacheAgeSec { get; set; }
            public string StaleRejectionReason { get; set; }
        }
    }
}
