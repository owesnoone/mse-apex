using System;
using System.Collections.Generic;

namespace Apex.Domains.DecisionKernel
{
    public sealed class PortfolioCorrelationEngine
    {
        private static readonly PortfolioCorrelationEngine instance = new PortfolioCorrelationEngine();
        public static PortfolioCorrelationEngine Instance
        {
            get { return instance; }
        }

        private readonly object stateLock = new object();
        private readonly Dictionary<string, CircularBuffer> returnVectors = new Dictionary<string, CircularBuffer>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, decimal> lastPrices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        private readonly CircularBuffer[] sectorBufs = new CircularBuffer[16];

        private PortfolioCorrelationEngine() { }

        public void Reset()
        {
            lock (stateLock)
            {
                returnVectors.Clear();
                lastPrices.Clear();
            }
        }

        public void UpdatePrice(string symbol, decimal price)
        {
            if (string.IsNullOrEmpty(symbol) || price <= 0m) return;

            lock (stateLock)
            {
                decimal lastPrice;
                if (lastPrices.TryGetValue(symbol, out lastPrice))
                {
                    if (lastPrice > 0m)
                    {
                        decimal pctReturn = (price - lastPrice) / lastPrice;
                        CircularBuffer vector;
                        if (!returnVectors.TryGetValue(symbol, out vector))
                        {
                            vector = new CircularBuffer(30);
                            returnVectors[symbol] = vector;
                        }

                        vector.Add(pctReturn);
                    }
                }
                lastPrices[symbol] = price;
            }
        }

        public decimal CalculateCorrelation(string symbolA, string symbolB)
        {
            if (string.IsNullOrEmpty(symbolA) || string.IsNullOrEmpty(symbolB)) return 0m;
            if (string.Equals(symbolA, symbolB, StringComparison.OrdinalIgnoreCase)) return 1.0m;

            lock (stateLock)
            {
                CircularBuffer bufA;
                CircularBuffer bufB;
                if (!returnVectors.TryGetValue(symbolA, out bufA) || !returnVectors.TryGetValue(symbolB, out bufB))
                {
                    return 0m;
                }

                int count = Math.Min(bufA.Count, bufB.Count);
                if (count < 10) return 0m;

                decimal sumA = 0m, sumB = 0m;
                for (int i = 0; i < count; i++)
                {
                    int idxA = bufA.Count - count + i;
                    int idxB = bufB.Count - count + i;
                    sumA += bufA.GetAt(idxA);
                    sumB += bufB.GetAt(idxB);
                }

                decimal meanA = sumA / count;
                decimal meanB = sumB / count;

                decimal num = 0m;
                decimal denA = 0m;
                decimal denB = 0m;

                for (int i = 0; i < count; i++)
                {
                    int idxA = bufA.Count - count + i;
                    int idxB = bufB.Count - count + i;
                    decimal diffA = bufA.GetAt(idxA) - meanA;
                    decimal diffB = bufB.GetAt(idxB) - meanB;

                    num += diffA * diffB;
                    denA += diffA * diffA;
                    denB += diffB * diffB;
                }

                if (denA <= 0m || denB <= 0m) return 0m;

                double denom = Math.Sqrt((double)denA * (double)denB);
                if (denom <= 0) return 0m;

                double corr = (double)num / denom;
                return Math.Round((decimal)corr, 4);
            }
        }

        public bool TryGetSpreadDivergence(string symbolA, string symbolB, out decimal divergenceBps, out string actionA, out string actionB)
        {
            divergenceBps = 0m;
            actionA = "NONE";
            actionB = "NONE";

            if (string.IsNullOrEmpty(symbolA) || string.IsNullOrEmpty(symbolB))
                return false;

            decimal corr = CalculateCorrelation(symbolA, symbolB);
            if (corr < 0.85m)
                return false;

            decimal midPrice = 0m;
            decimal bid, ask;
            if (Apex.Domains.ExchangeClient.LocalL2BookMirror.Instance.TryGetBook(symbolA, out bid, out ask) && bid > 0m && ask > 0m)
            {
                midPrice = (bid + ask) / 2m;
            }
            else
            {
                lock (stateLock)
                {
                    decimal lp;
                    if (lastPrices.TryGetValue(symbolA, out lp) && lp > 0m)
                    {
                        midPrice = lp;
                    }
                }
            }

            if (midPrice <= 0m)
                return false;

            decimal sumA = 0m;
            decimal sumB = 0m;

            lock (stateLock)
            {
                CircularBuffer bufA;
                CircularBuffer bufB;
                if (!returnVectors.TryGetValue(symbolA, out bufA) ||
                    !returnVectors.TryGetValue(symbolB, out bufB))
                {
                    return false;
                }

                for (int i = 0; i < bufA.Count; i++)
                {
                    sumA += bufA.GetAt(i);
                }

                for (int i = 0; i < bufB.Count; i++)
                {
                    sumB += bufB.GetAt(i);
                }
            }

            divergenceBps = Math.Abs(sumA - sumB) * 10000m;
            decimal atrA = VolatilityEngine.Instance.GetAtrBps(symbolA, midPrice);
            if (atrA <= 0m)
            {
                atrA = VolatilityEngine.Instance.GetStandardDeviationBps(symbolA, midPrice);
                if (atrA <= 0m)
                {
                    atrA = 15.0m;
                }
            }

            if (divergenceBps > 3m * atrA)
            {
                if (sumA > sumB)
                {
                    actionA = "SHORT";
                    actionB = "LONG";
                }
                else
                {
                    actionA = "LONG";
                    actionB = "SHORT";
                }
                return true;
            }

            return false;
        }

        public decimal CalculateCovariance(string symbolA, string symbolB)
        {
            if (string.IsNullOrEmpty(symbolA) || string.IsNullOrEmpty(symbolB)) return 0m;

            lock (stateLock)
            {
                CircularBuffer bufA;
                CircularBuffer bufB;
                if (!returnVectors.TryGetValue(symbolA, out bufA) || !returnVectors.TryGetValue(symbolB, out bufB))
                {
                    return 0m;
                }

                int count = Math.Min(bufA.Count, bufB.Count);
                if (count < 10) return 0m;

                decimal sumA = 0m, sumB = 0m;
                for (int i = 0; i < count; i++)
                {
                    int idxA = bufA.Count - count + i;
                    int idxB = bufB.Count - count + i;
                    sumA += bufA.GetAt(idxA);
                    sumB += bufB.GetAt(idxB);
                }

                decimal meanA = sumA / count;
                decimal meanB = sumB / count;

                decimal sumProductDiffs = 0m;
                for (int i = 0; i < count; i++)
                {
                    int idxA = bufA.Count - count + i;
                    int idxB = bufB.Count - count + i;
                    decimal diffA = bufA.GetAt(idxA) - meanA;
                    decimal diffB = bufB.GetAt(idxB) - meanB;

                    sumProductDiffs += diffA * diffB;
                }

                return Math.Round(sumProductDiffs / count, 8);
            }
        }

        public decimal[,] CalculateCovarianceMatrix(string[] symbols)
        {
            if (symbols == null || symbols.Length == 0)
            {
                return new decimal[0, 0];
            }

            int n = symbols.Length;
            decimal[,] matrix = new decimal[n, n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    matrix[i, j] = CalculateCovariance(symbols[i], symbols[j]);
                }
            }
            return matrix;
        }

        public decimal CalculateSectorBeta(string symbol, string activeSymbolsCsv)
        {
            if (string.IsNullOrEmpty(symbol)) return 1.0m;
            string candSector = SectorMapper.GetSector(symbol);
            if (candSector == "UNKNOWN") return 1.0m;

            int activeCount = 0;

            lock (stateLock)
            {
                CircularBuffer candBuf;
                if (!returnVectors.TryGetValue(symbol, out candBuf) || candBuf.Count < 10)
                {
                    return 1.0m;
                }

                if (!string.IsNullOrEmpty(activeSymbolsCsv))
                {
                    int len = activeSymbolsCsv.Length;
                    int start = 0;
                    while (start < len)
                    {
                        int nextComma = activeSymbolsCsv.IndexOf(',', start);
                        int end = (nextComma >= 0) ? nextComma : len;

                        int tokenStart = start;
                        int tokenEnd = end - 1;

                        while (tokenStart <= tokenEnd && char.IsWhiteSpace(activeSymbolsCsv[tokenStart]))
                        {
                            tokenStart++;
                        }

                        while (tokenEnd >= tokenStart && char.IsWhiteSpace(activeSymbolsCsv[tokenEnd]))
                        {
                            tokenEnd--;
                        }

                        if (tokenStart <= tokenEnd)
                        {
                            bool isNone = false;
                            if (tokenEnd - tokenStart + 1 == 4)
                            {
                                if ((activeSymbolsCsv[tokenStart] == 'N' || activeSymbolsCsv[tokenStart] == 'n') &&
                                    (activeSymbolsCsv[tokenStart + 1] == 'O' || activeSymbolsCsv[tokenStart + 1] == 'o') &&
                                    (activeSymbolsCsv[tokenStart + 2] == 'N' || activeSymbolsCsv[tokenStart + 2] == 'n') &&
                                    (activeSymbolsCsv[tokenStart + 3] == 'E' || activeSymbolsCsv[tokenStart + 3] == 'e'))
                                {
                                    isNone = true;
                                }
                            }

                            if (!isNone)
                            {
                                int cutIdx = -1;
                                for (int i = tokenStart; i <= tokenEnd; i++)
                                {
                                    char c = activeSymbolsCsv[i];
                                    if (c == '-' || c == '_')
                                    {
                                        cutIdx = i;
                                        break;
                                    }
                                }

                                int finalEnd = (cutIdx >= 0) ? cutIdx - 1 : tokenEnd;

                                while (finalEnd >= tokenStart && char.IsWhiteSpace(activeSymbolsCsv[finalEnd]))
                                {
                                    finalEnd--;
                                }

                                if (tokenStart <= finalEnd)
                                {
                                    string cleanActive = activeSymbolsCsv.Substring(tokenStart, finalEnd - tokenStart + 1);

                                    if (!string.Equals(cleanActive, symbol, StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (string.Equals(SectorMapper.GetSector(cleanActive), candSector, StringComparison.OrdinalIgnoreCase))
                                        {
                                            CircularBuffer otherBuf;
                                            if (returnVectors.TryGetValue(cleanActive, out otherBuf) && otherBuf.Count >= 10)
                                            {
                                                if (activeCount < 16)
                                                {
                                                    sectorBufs[activeCount] = otherBuf;
                                                    activeCount++;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        if (nextComma < 0) break;
                        start = nextComma + 1;
                    }
                }

                if (activeCount == 0)
                {
                    return 1.0m;
                }

                int N = candBuf.Count;
                for (int b = 0; b < activeCount; b++)
                {
                    CircularBuffer buf = sectorBufs[b];
                    if (buf.Count < N)
                    {
                        N = buf.Count;
                    }
                }

                if (N < 10)
                {
                    for (int b = 0; b < activeCount; b++)
                    {
                        sectorBufs[b] = null;
                    }
                    return 1.0m;
                }

                decimal sumCand = 0m;
                decimal sumSector = 0m;
                for (int i = 0; i < N; i++)
                {
                    int candIdx = candBuf.Count - N + i;
                    sumCand += candBuf.GetAt(candIdx);

                    decimal sectorSum = 0m;
                    for (int b = 0; b < activeCount; b++)
                    {
                        CircularBuffer otherBuf = sectorBufs[b];
                        int otherIdx = otherBuf.Count - N + i;
                        sectorSum += otherBuf.GetAt(otherIdx);
                    }
                    sumSector += sectorSum / activeCount;
                }

                decimal meanCand = sumCand / N;
                decimal meanSector = sumSector / N;

                decimal covariance = 0m;
                decimal sectorVariance = 0m;
                for (int i = 0; i < N; i++)
                {
                    int candIdx = candBuf.Count - N + i;
                    decimal diffCand = candBuf.GetAt(candIdx) - meanCand;

                    decimal sectorSum = 0m;
                    for (int b = 0; b < activeCount; b++)
                    {
                        CircularBuffer otherBuf = sectorBufs[b];
                        int otherIdx = otherBuf.Count - N + i;
                        sectorSum += otherBuf.GetAt(otherIdx);
                    }
                    decimal sectorAvg = sectorSum / activeCount;
                    decimal diffSector = sectorAvg - meanSector;

                    covariance += diffCand * diffSector;
                    sectorVariance += diffSector * diffSector;
                }

                for (int b = 0; b < activeCount; b++)
                {
                    sectorBufs[b] = null;
                }

                if (sectorVariance <= 0m)
                {
                    return 1.0m;
                }

                decimal beta = covariance / sectorVariance;
                return Math.Round(beta, 4);
            }
        }

        private sealed class CircularBuffer
        {
            public readonly decimal[] Buffer;
            public int Head;
            public int Count;
            public readonly int Capacity;

            public CircularBuffer(int capacity)
            {
                this.Capacity = capacity;
                this.Buffer = new decimal[capacity];
                this.Head = 0;
                this.Count = 0;
            }

            public void Add(decimal value)
            {
                Buffer[Head] = value;
                Head = (Head + 1) % Capacity;
                if (Count < Capacity)
                {
                    Count++;
                }
            }

            public decimal GetAt(int index)
            {
                if (Count < Capacity)
                {
                    return Buffer[index];
                }
                else
                {
                    return Buffer[(Head + index) % Capacity];
                }
            }
        }
    }

    public static class SectorMapper
    {
        public static string GetSector(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return "UNKNOWN";
            string s = symbol.ToUpperInvariant();

            if (s.Contains("BTC") || s.Contains("ETH") || s.Contains("SOL") || s.Contains("BNB") || s.Contains("ADA") ||
                s.Contains("XRP") || s.Contains("DOT") || s.Contains("SUI") || s.Contains("NEAR") || s.Contains("AVAX") || s.Contains("LTC") || s.Contains("TRX") || s.Contains("LINK"))
            {
                return "L1";
            }

            if (s.Contains("AAVE") || s.Contains("UNI") || s.Contains("CRV") || s.Contains("MKR") || s.Contains("COMP") ||
                s.Contains("LDO") || s.Contains("PENDLE") || s.Contains("ENA") || s.Contains("JTO") || s.Contains("RAY") || s.Contains("SUSHI") || s.Contains("DYDX") || s.Contains("1INCH"))
            {
                return "DeFi";
            }

            if (s.Contains("FET") || s.Contains("AGIX") || s.Contains("RNDR") || s.Contains("OCEAN") || s.Contains("TAO") ||
                s.Contains("WLD") || s.Contains("ARKM") || s.Contains("AKT") || s.Contains("AI") || s.Contains("GRT") || s.Contains("RENDER"))
            {
                return "AI";
            }

            if (s.Contains("DOGE") || s.Contains("SHIB") || s.Contains("PEPE") || s.Contains("WIF") || s.Contains("BONK") ||
                s.Contains("FLOKI") || s.Contains("MEME") || s.Contains("POPCAT") || s.Contains("PNUT") || s.Contains("BOME"))
            {
                return "Meme";
            }

            return "UNKNOWN";
        }
    }
}
