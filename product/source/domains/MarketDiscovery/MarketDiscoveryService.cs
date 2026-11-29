using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.MarketDiscovery
{
    public sealed class MarketDiscoveryService
    {
        // Session-hour windows (UTC): asia=0-8, europe=7-16, us=13-22
        private static string InferActiveSession(DateTime utcNow)
        {
            var hour = utcNow.Hour;
            if (hour >= 13 && hour < 22) return "us";
            if (hour >= 7 && hour < 16) return "europe";
            return "asia";
        }

        // Regime priority based on day-of-week + time patterns
        // Weekend/early week â†’ range-bias; mid-week â†’ trend-bias; end-week â†’ shock/reversal
        private static string InferRegimeBias(DateTime utcNow)
        {
            var dow = (int)utcNow.DayOfWeek;
            var hour = utcNow.Hour;
            if (dow == 0 || dow == 6) return "range";
            if (dow >= 1 && dow <= 2) return "trend";
            if (dow == 3 && hour >= 12) return "trend";
            if (dow >= 4) return hour >= 14 ? "shock" : "reversal";
            return "range";
        }

        public DiscoveryState Run(DiscoveryPolicy policy, DateTime utcNow)
        {
            return this.Run(policy, utcNow, null);
        }

        public DiscoveryState Run(DiscoveryPolicy policy, DateTime utcNow, IList<string> dynamicSymbols)
        {
            var state = new DiscoveryState();
            var symbols = BuildSymbolUniverse(policy, dynamicSymbols);
            var families = BuildFamilyUniverse(policy);

            if (symbols.Count == 0 ||
                policy.Sessions.Count == 0 ||
                policy.Regimes.Count == 0 ||
                families.Count == 0 ||
                policy.HoldingBehaviors.Count == 0 ||
                policy.StructuralMotifs.Count == 0 ||
                policy.VolatilityStates.Count == 0)
            {
                return state;
            }

            var activeSession = InferActiveSession(utcNow);
            var regimeBias = InferRegimeBias(utcNow);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var startOffset = utcNow.DayOfYear % symbols.Count;
            var rotations = Math.Max(1, policy.MarketRotationSize);
            var symbolsPerSession = policy.SymbolsPerSession;
            var variantsPerSymbol = symbols.Count >= 50 ? 3 : 1;

            for (var rotation = 0; rotation < rotations; rotation++)
            {
                foreach (var session in policy.Sessions)
                {
                    for (var index = 0; index < Math.Min(symbolsPerSession, symbols.Count); index++)
                    {
                        for (var variant = 0; variant < variantsPerSymbol; variant++)
                        {
                            var symbol = symbols[(startOffset + rotation + index) % symbols.Count];
                            var regime = policy.Regimes[(rotation + index + variant * 3) % policy.Regimes.Count];
                            var family = families[(rotation + index + session.Length + variant * 5) % families.Count];
                            var holdingBehavior = policy.HoldingBehaviors[(rotation + index + symbol.Length + variant * 7) % policy.HoldingBehaviors.Count];
                            var structuralMotif = policy.StructuralMotifs[(rotation + index + family.Length + session.Length + variant * 11) % policy.StructuralMotifs.Count];
                            var volatilityState = policy.VolatilityStates[(rotation + index + regime.Length + variant * 13) % policy.VolatilityStates.Count];
                            var key = string.Join("|", symbol, family, regime, session, holdingBehavior, structuralMotif, volatilityState);
                            if (!seen.Add(key))
                            {
                                continue;
                            }

                            state.Universe.Add(new DiscoverySlice
                            {
                                Rotation = rotation,
                                Symbol = symbol,
                                Family = family,
                                Regime = regime,
                                Session = session,
                                HoldingBehavior = holdingBehavior,
                                StructuralMotif = structuralMotif,
                                VolatilityState = volatilityState
                            });
                        }
                    }
                }
            }

            // Post-pass: ensure all static policy symbols are present in the universe
            if (policy != null && policy.Symbols != null)
            {
                var existingSymbols = new HashSet<string>(state.Universe.Select(s => s.Symbol), StringComparer.OrdinalIgnoreCase);
                var idx = 0;
                foreach (var policySymbol in policy.Symbols)
                {
                    if (string.IsNullOrWhiteSpace(policySymbol)) continue;
                    var upperSymbol = policySymbol.Trim().ToUpperInvariant();
                    if (!existingSymbols.Contains(upperSymbol))
                    {
                        foreach (var session in policy.Sessions)
                        {
                            for (var variant = 0; variant < variantsPerSymbol; variant++)
                            {
                                var regime = policy.Regimes[(idx + variant * 3) % policy.Regimes.Count];
                                var family = families[(idx + session.Length + variant * 5) % families.Count];
                                var holdingBehavior = policy.HoldingBehaviors[(idx + upperSymbol.Length + variant * 7) % policy.HoldingBehaviors.Count];
                                var structuralMotif = policy.StructuralMotifs[(idx + family.Length + session.Length + variant * 11) % policy.StructuralMotifs.Count];
                                var volatilityState = policy.VolatilityStates[(idx + regime.Length + variant * 13) % policy.VolatilityStates.Count];

                                state.Universe.Add(new DiscoverySlice
                                {
                                    Rotation = 0,
                                    Symbol = upperSymbol,
                                    Family = family,
                                    Regime = regime,
                                    Session = session,
                                    HoldingBehavior = holdingBehavior,
                                    StructuralMotif = structuralMotif,
                                    VolatilityState = volatilityState
                                });
                            }
                        }
                        idx++;
                    }
                }
            }

            // Context-aware re-ordering: promote slices that match active session + regime bias
            state.Universe = state.Universe
                .OrderByDescending(s => ContextScore(s, activeSession, regimeBias))
                .ThenBy(s => s.Rotation)
                .ThenBy(s => s.Symbol)
                .ToList();

            return state;
        }

        public DiscoveryAnalytics BuildAnalytics(DiscoveryState state, IList<BranchCandidate> candidates)
        {
            var alive = candidates.Where(c => c.Alive).ToList();
            var total = candidates.Count;
            var analytics = new DiscoveryAnalytics
            {
                UniverseSize = state.Universe.Count,
                UniqueSymbols = state.Universe.Select(s => s.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                UniqueFamilies = state.Universe.Select(s => s.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                UniqueMotifs = state.Universe.Select(s => s.StructuralMotif).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                UniqueRegimes = state.Universe.Select(s => s.Regime).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                UniqueSessions = state.Universe.Select(s => s.Session).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                PremiumDensity = total == 0 ? 0 : Math.Round((double)alive.Count / total, 4),
                DiversityScore = ComputeDiversityScore(state.Universe)
            };

            analytics.FamilyCoverage.AddRange(state.Universe.Select(s => s.Family).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f));
            analytics.MotifCoverage.AddRange(state.Universe.Select(s => s.StructuralMotif).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m));
            analytics.RegimeCoverage.AddRange(state.Universe.Select(s => s.Regime).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r));
            analytics.SessionCoverage.AddRange(state.Universe.Select(s => s.Session).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s));

            if (analytics.UniqueFamilies == 0) analytics.Blockers.Add("no-families-in-universe");
            if (analytics.UniqueMotifs <= 1) analytics.Blockers.Add("motif-diversity-weak");
            if (analytics.PremiumDensity < 0.30) analytics.Blockers.Add("premium-density-below-30pct");

            analytics.DiscoveryVerdict = analytics.Blockers.Count == 0
                ? analytics.DiversityScore >= 0.75 ? "DISCOVERY_STRONG" : "DISCOVERY_MEDIUM"
                : "DISCOVERY_WEAK";

            return analytics;
        }

        private static double ContextScore(DiscoverySlice slice, string activeSession, string regimeBias)
        {
            var score = 0.0;
            if (string.Equals(slice.Session, activeSession, StringComparison.OrdinalIgnoreCase)) score += 2.0;
            if (string.Equals(slice.Regime, regimeBias, StringComparison.OrdinalIgnoreCase)) score += 1.5;
            return score;
        }

        private static List<string> BuildSymbolUniverse(DiscoveryPolicy policy, IList<string> dynamicSymbols)
        {
            var symbols = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (policy != null && policy.Symbols != null)
            {
                foreach (var symbol in policy.Symbols)
                {
                    if (!string.IsNullOrWhiteSpace(symbol) && seen.Add(symbol.Trim()))
                    {
                        symbols.Add(symbol.Trim().ToUpperInvariant());
                    }
                }
            }

            if (dynamicSymbols != null && dynamicSymbols.Count > 0)
            {
                foreach (var symbol in dynamicSymbols)
                {
                    if (!string.IsNullOrWhiteSpace(symbol) && seen.Add(symbol.Trim()))
                    {
                        symbols.Add(symbol.Trim().ToUpperInvariant());
                    }
                }
            }

            return symbols;
        }

        private static List<string> BuildFamilyUniverse(DiscoveryPolicy policy)
        {
            var families = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var required = new[]
            {
                "micro-structure",
                "mean-reversion",
                "momentum",
                "breakout",
                "carry",
                "volatility-expansion",
                "range-compression",
                "trend-continuation",
                "reversal",
                "liquidity-sweep",
                "spread-normalization",
                "session-volatility",
                "funding-carry-dislocation",
                "compression-breakout",
                "post-spike-mean-reversion"
            };

            if (policy != null && policy.Families != null)
            {
                foreach (var family in policy.Families)
                {
                    if (!string.IsNullOrWhiteSpace(family) && seen.Add(family.Trim()))
                    {
                        families.Add(family.Trim());
                    }
                }
            }

            foreach (var family in required)
            {
                if (seen.Add(family))
                {
                    families.Add(family);
                }
            }

            return families;
        }

        private static double ComputeDiversityScore(IList<DiscoverySlice> universe)
        {
            if (universe.Count == 0) return 0;
            var families = universe.Select(s => s.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var regimes = universe.Select(s => s.Regime).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var motifs = universe.Select(s => s.StructuralMotif).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var sessions = universe.Select(s => s.Session).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var maxFamilies = 15.0;
            var maxRegimes = 8.0;
            var maxMotifs = 9.0;
            var maxSessions = 3.0;
            return Math.Round(
                (families / maxFamilies + regimes / maxRegimes + motifs / maxMotifs + sessions / maxSessions) / 4.0, 4);
        }
    }
}
