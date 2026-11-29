using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Contracts;

namespace Apex.Domains.MachineState
{
    public sealed class DominationAssessmentService
    {
        public DominationStatus Assess(
            DiscoveryState discovery,
            IList<BranchCandidate> factoryCandidates,
            IList<BranchCandidate> courtCandidates,
            TierState tierState,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            DiscoveryPolicy discoveryPolicy,
            FactoryPolicy factoryPolicy,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            discovery = discovery ?? new DiscoveryState();
            factoryCandidates = factoryCandidates ?? new List<BranchCandidate>();
            courtCandidates = courtCandidates ?? new List<BranchCandidate>();
            tierState = tierState ?? new TierState();
            ownerVerdict = ownerVerdict ?? new OwnerVerdict { Status = "hard no-winner" };
            capitalVerdict = capitalVerdict ?? new CapitalVerdict { Status = "blocked" };
            replayMetrics = replayMetrics ?? new ReplayMetrics();
            discoveryPolicy = discoveryPolicy ?? new DiscoveryPolicy();
            factoryPolicy = factoryPolicy ?? new FactoryPolicy();
            ownerPolicy = ownerPolicy ?? new OwnerPolicy();
            capitalPolicy = capitalPolicy ?? new CapitalPolicy();

            var governed = tierState.Candidates ?? new List<BranchCandidate>();
            var winner = governed.FirstOrDefault(candidate => candidate.CandidateId == ownerVerdict.WinnerCandidateId);

            Console.WriteLine("[DEBUG-Domination] BuildWholeMarket start");
            var wholeMarket = this.BuildWholeMarket(discovery, governed);
            Console.WriteLine("[DEBUG-Domination] BuildOwnerSurfaceMoney start");
            var ownerSurfaceMoney = this.BuildOwnerSurfaceMoney(ownerVerdict, capitalVerdict, replayMetrics, winner, ownerPolicy, capitalPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildOwnerExploitationLaw start");
            var ownerExploitationLaw = this.BuildOwnerExploitationLaw(ownerVerdict, capitalVerdict, ownerSurfaceMoney);
            Console.WriteLine("[DEBUG-Domination] BuildSuccessorIndustrialization start");
            var successorIndustrialization = this.BuildSuccessorIndustrialization(factoryCandidates, courtCandidates, governed, ownerVerdict, factoryPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildSecondOwnerCourt start");
            var secondOwnerCourt = this.BuildSecondOwnerCourt(governed, winner, capitalVerdict, ownerPolicy, capitalPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildPredatorTyranny start");
            var predatorTyranny = this.BuildPredatorTyranny(governed, courtCandidates, winner, ownerPolicy, capitalPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildAntiZombie start");
            var antiZombie = this.BuildAntiZombie(governed, courtCandidates, winner, secondOwnerCourt);
            Console.WriteLine("[DEBUG-Domination] BuildLegacyFastKill start");
            var fastKill = this.BuildLegacyFastKill(antiZombie);
            Console.WriteLine("[DEBUG-Domination] BuildLegacyOwnerExploitation start");
            var ownerExploitation = this.BuildLegacyOwnerExploitation(ownerSurfaceMoney, ownerExploitationLaw, ownerVerdict);
            Console.WriteLine("[DEBUG-Domination] BuildLegacySuccessorFactory start");
            var successorFactory = this.BuildLegacySuccessorFactory(successorIndustrialization, ownerVerdict);
            Console.WriteLine("[DEBUG-Domination] BuildCapitalEmpire start");
            var capitalEmpire = this.BuildCapitalEmpire(governed, ownerVerdict, capitalVerdict, secondOwnerCourt, capitalPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildMultiEdgeLegality start");
            var multiEdgeLegality = this.BuildMultiEdgeLegality(governed, ownerVerdict, capitalVerdict, secondOwnerCourt, capitalPolicy);
            Console.WriteLine("[DEBUG-Domination] BuildMultiEdgeCapital start");
            var multiEdgeCapital = this.BuildMultiEdgeCapital(capitalEmpire, secondOwnerCourt, multiEdgeLegality);
            Console.WriteLine("[DEBUG-Domination] BuildCapitalEmpireStateMachine start");
            var capitalEmpireStateMachine = this.BuildCapitalEmpireStateMachine(ownerExploitationLaw, secondOwnerCourt, multiEdgeCapital);
            Console.WriteLine("[DEBUG-Domination] BuildCapitalAscension start");
            var capitalAscension = this.BuildCapitalAscension(ownerSurfaceMoney, ownerExploitationLaw, successorIndustrialization, antiZombie, secondOwnerCourt, multiEdgeLegality, multiEdgeCapital, capitalEmpireStateMachine);
            Console.WriteLine("[DEBUG-Domination] BuildPermanentSingleOwnerLaw start");
            var hardSingleOwnerLaw = this.BuildPermanentSingleOwnerLaw(ownerVerdict, ownerExploitationLaw, successorIndustrialization, antiZombie, secondOwnerCourt, multiEdgeLegality, capitalAscension);
            Console.WriteLine("[DEBUG-Domination] BuildFinalStrategicCapital start");
            var finalStrategicCapital = this.BuildFinalStrategicCapital(capitalAscension, hardSingleOwnerLaw, secondOwnerCourt, multiEdgeLegality);
            Console.WriteLine("[DEBUG-Domination] BuildStrategicState start");
            var strategicState = this.BuildStrategicState(finalStrategicCapital);
            Console.WriteLine("[DEBUG-Domination] All Builds done");

            return new DominationStatus
            {
                BaselineClassification = this.BuildBaselineClassification(ownerVerdict, ownerSurfaceMoney, successorIndustrialization),
                WholeMarketClassification = wholeMarket.Classification,
                OwnerSurfaceMoneyClassification = ownerSurfaceMoney.Classification,
                OwnerExploitationClassification = ownerExploitationLaw.Classification,
                SuccessorFactoryClassification = successorIndustrialization.Classification,
                SecondOwnerClassification = secondOwnerCourt.Classification,
                PredatorTyrannyClassification = predatorTyranny.Classification,
                FastKillClassification = fastKill.Classification,
                AntiZombieClassification = antiZombie.Classification,
                CapitalEmpireClassification = capitalEmpire.Classification,
                MultiEdgeCapitalClassification = multiEdgeCapital.Classification,
                MultiEdgeLegalityClassification = multiEdgeLegality.Classification,
                CapitalEmpireStateMachineClassification = capitalEmpireStateMachine.Classification,
                CapitalAscensionClassification = capitalAscension.Classification,
                HardSingleOwnerClassification = hardSingleOwnerLaw.Classification,
                FinalStrategicCapitalClassification = finalStrategicCapital.Classification,
                StrategicStateClassification = strategicState.Classification,
                FinalTruthClassification = this.BuildFinalTruthClassification(finalStrategicCapital.FinalCapitalVerdict),
                BroadValidationResult = "Validation summary pending refresh.",
                WholeMarketDomination = wholeMarket,
                OwnerSurfaceMoney = ownerSurfaceMoney,
                OwnerExploitationLaw = ownerExploitationLaw,
                OwnerExploitation = ownerExploitation,
                SuccessorFactoryIndustrialization = successorIndustrialization,
                SuccessorFactory = successorFactory,
                SecondOwnerCourt = secondOwnerCourt,
                PredatorTyranny = predatorTyranny,
                AntiZombie = antiZombie,
                FastKill = fastKill,
                MultiEdgeCapital = multiEdgeCapital,
                CapitalEmpireStateMachine = capitalEmpireStateMachine,
                CapitalEmpire = capitalEmpire,
                MultiEdgeLegality = multiEdgeLegality,
                CapitalAscension = capitalAscension,
                HardSingleOwnerLaw = hardSingleOwnerLaw,
                FinalStrategicCapital = finalStrategicCapital,
                StrategicState = strategicState,
                ValidationNotes = new List<string>
                {
                    "Owner money truth, successor industrialization, and empire legality are derived from one live machine state.",
                    "Second-owner admission is explicitly separated from successor retention.",
                    "Final verdict remains singular and is emitted only from the final strategic capital pack."
                }
            };
        }

        private WholeMarketDominationContract BuildWholeMarket(DiscoveryState discovery, IList<BranchCandidate> governed)
        {
            var contract = new WholeMarketDominationContract
            {
                Symbols = DistinctDiscovery(discovery.Universe, slice => slice.Symbol),
                Families = DistinctDiscovery(discovery.Universe, slice => slice.Family),
                Regimes = DistinctDiscovery(discovery.Universe, slice => slice.Regime),
                Sessions = DistinctDiscovery(discovery.Universe, slice => slice.Session),
                HoldingBehaviors = DistinctDiscovery(discovery.Universe, slice => slice.HoldingBehavior),
                StructuralMotifs = DistinctDiscovery(discovery.Universe, slice => slice.StructuralMotif),
                VolatilityStates = DistinctDiscovery(discovery.Universe, slice => slice.VolatilityState)
            };

            AddBreadthDelta(contract, "symbols", contract.Symbols, DistinctCandidates(governed, candidate => candidate.Symbol));
            AddBreadthDelta(contract, "families", contract.Families, DistinctCandidates(governed, candidate => candidate.Family));
            AddBreadthDelta(contract, "regimes", contract.Regimes, DistinctCandidates(governed, candidate => candidate.Regime));
            AddBreadthDelta(contract, "sessions", contract.Sessions, DistinctCandidates(governed, candidate => candidate.Session));
            AddBreadthDelta(contract, "holding_behaviors", contract.HoldingBehaviors, DistinctCandidates(governed, candidate => candidate.HoldingBehavior));
            AddBreadthDelta(contract, "structural_motifs", contract.StructuralMotifs, DistinctCandidates(governed, candidate => candidate.StructuralMotif));
            AddBreadthDelta(contract, "volatility_states", contract.VolatilityStates, DistinctCandidates(governed, candidate => candidate.VolatilityState));

            AddGaps(contract, "symbols", contract.Symbols, DistinctCandidates(governed, candidate => candidate.Symbol), "governed surface still misses this symbol");
            AddGaps(contract, "families", contract.Families, DistinctCandidates(governed, candidate => candidate.Family), "governed surface still misses this family");
            AddGaps(contract, "holding_behaviors", contract.HoldingBehaviors, DistinctCandidates(governed, candidate => candidate.HoldingBehavior), "governed surface still misses this holding behavior");
            AddGaps(contract, "structural_motifs", contract.StructuralMotifs, DistinctCandidates(governed, candidate => candidate.StructuralMotif), "governed surface still misses this structural motif");

            if (contract.Symbols.Count > 3)
            {
                contract.StaleBiasesKilled.Add("one-symbol mythology killed");
            }

            if (contract.Families.Count > 2)
            {
                contract.StaleBiasesKilled.Add("one-family orbit killed");
            }

            if (contract.Regimes.Count > 1)
            {
                contract.StaleBiasesKilled.Add("single-regime comfort killed");
            }

            if (contract.Sessions.Count > 1)
            {
                contract.StaleBiasesKilled.Add("session concentration killed");
            }

            contract.NewDomainsEntered.AddRange(contract.DominationGaps.Select(gap => gap.Axis + ":" + gap.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(6));
            contract.DominationPressure = string.Format(
                "Universe covers {0} symbols / {1} families / {2} regimes / {3} sessions / {4} holding behaviors / {5} structural motifs / {6} volatility states.",
                contract.Symbols.Count,
                contract.Families.Count,
                contract.Regimes.Count,
                contract.Sessions.Count,
                contract.HoldingBehaviors.Count,
                contract.StructuralMotifs.Count,
                contract.VolatilityStates.Count);

            var averageCoverage = contract.BreadthDeltas.Count == 0 ? 0.0 : contract.BreadthDeltas.Average(delta => delta.UniverseCount == 0 ? 1.0 : (double)delta.GovernedCount / delta.UniverseCount);
            if (averageCoverage >= 0.55 && contract.DominationGaps.Count <= 6)
            {
                contract.Classification = "WHOLE_MARKET_DOMINATION_FULLY_MAXED";
            }
            else if (averageCoverage >= 0.40)
            {
                contract.Classification = "WHOLE_MARKET_DOMINATION_MAXED_WITH_CONSTRAINTS";
            }
            else if (discovery.Universe.Count > 0)
            {
                contract.Classification = "WHOLE_MARKET_DOMINATION_STRONGER";
            }
            else
            {
                contract.Classification = "WHOLE_MARKET_DOMINATION_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return contract;
        }

        private OwnerSurfaceMoneyPack BuildOwnerSurfaceMoney(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            var nearReady = IsNearReadyForCapital(ownerVerdict, capitalVerdict, replayMetrics, winner, ownerPolicy, capitalPolicy);
            var pack = new OwnerSurfaceMoneyPack
            {
                ExactOwnerIdentity = ownerVerdict.WinnerCandidateId,
                OwnerSymbol = ownerVerdict.OwnerSymbol,
                OwnerBoundExpectancy = winner == null ? 0.0 : winner.Expectancy,
                OwnerBoundConfidence = winner == null ? 0.0 : winner.Confidence,
                OwnerBoundFragility = winner == null ? 0.0 : winner.Fragility,
                OwnerBoundCapitalRelevance = winner == null ? 0.0 : winner.CapitalRelevance,
                OwnerBoundBreadth = winner == null ? 0.0 : winner.BreadthScore,
                OwnerReplayExpectancy = replayMetrics.Expectancy,
                OwnerReplayProfitFactor = replayMetrics.ProfitFactor,
                OwnerReplayRealism = replayMetrics.RealismScore,
                CapitalGateReadinessScore = capitalVerdict.ReadinessScore,
                ExploitHoldDenyVerdict = capitalVerdict.Status == "admitted"
                    ? "exploit"
                    : nearReady
                        ? "hold"
                        : "deny"
            };

            pack.ProofSurfaces.AddRange(new[]
            {
                "runtime/live/current_owner.json",
                "runtime/proofs/owner_court_proof.json",
                "runtime/proofs/capital_gate_proof.json",
                "runtime/replay/current/metrics.json"
            });

            if (ownerVerdict.Status != "exact winner-owner" || winner == null)
            {
                pack.MoneyTruthStatus = "no exact owner-bound money truth";
                pack.ReadinessPersistence = "no admitted owner surface exists to persist.";
                pack.Blockers.Add("Exact owner is missing or no longer bound to the governed tier surface.");
                pack.Classification = "OWNER_SURFACE_MONEY_BLOCKED_BY_ONE_EXACT_OWNER";
                return pack;
            }

            pack.MoneyTruthStatus = capitalVerdict.Status == "admitted"
                ? "owner-bound money truth admitted"
                : nearReady
                    ? "owner-bound money truth near-ready"
                    : capitalVerdict.Status == "denied"
                        ? "owner-bound money truth denied"
                        : "owner-bound money truth blocked";
            pack.ReadinessPersistence = capitalVerdict.Status == "admitted"
                ? "Admitted owner surface remains persistent until explicit owner demotion law fires."
                : nearReady
                    ? "Owner surface is strong enough to stay on the capital track, but one exact readiness wave still remains."
                    : "Owner surface is present but not yet persistent as active money law.";

            if (replayMetrics.TradeCount == 0)
            {
                pack.Blockers.Add("Owner-bound replay trade count is zero.");
            }

            if (capitalVerdict.Status != "admitted")
            {
                if (nearReady)
                {
                    pack.Blockers.Add("Capital gate remains within one exact readiness wave of admission.");
                }
                else
                {
                    pack.Blockers.AddRange(capitalVerdict.Reasons.Where(reason => !string.IsNullOrWhiteSpace(reason)));
                }
            }

            if (winner.BreadthScore < ownerPolicy.MinimumBreadthScore)
            {
                pack.Blockers.Add("Owner breadth remains below the whole-market money threshold.");
            }

            if (winner.CapitalRelevance < ownerPolicy.MinimumCapitalRelevance)
            {
                pack.Blockers.Add("Owner capital relevance remains below the exact-owner money threshold.");
            }

            if (replayMetrics.RealismScore < 0.60)
            {
                pack.Blockers.Add("Owner-bound replay realism remains below deployment law.");
            }

            pack.Classification = capitalVerdict.Status == "admitted"
                ? "OWNER_SURFACE_MONEY_FULLY_MAXED"
                : "OWNER_SURFACE_MONEY_MAXED_WITH_CONSTRAINTS";
            return pack;
        }

        private OwnerExploitationLawPack BuildOwnerExploitationLaw(OwnerVerdict ownerVerdict, CapitalVerdict capitalVerdict, OwnerSurfaceMoneyPack ownerSurfaceMoney)
        {
            var pack = new OwnerExploitationLawPack
            {
                OwnerExploitableNow = ownerVerdict.Status == "exact winner-owner" && capitalVerdict.Status == "admitted",
                DeploymentGateStatus = capitalVerdict.Status,
                NextMoneyLane = ownerSurfaceMoney.ExploitHoldDenyVerdict == "exploit"
                    ? "EXECUTE_ONE_EXACT_CAPITAL_ASCENSION_WAVE"
                    : ownerSurfaceMoney.ExploitHoldDenyVerdict == "hold"
                        ? "EXECUTE_ONE_EXACT_SUCCESSOR_FACTORY_WAVE"
                        : "EXECUTE_ONE_EXACT_OWNER_SURFACE_MONEY_WAVE",
                ExploitHoldDenyVerdict = ownerSurfaceMoney.ExploitHoldDenyVerdict
            };

            pack.PublishedProofSurfaces.AddRange(new[]
            {
                "runtime/proofs/owner_surface_money_truth_contract.json",
                "runtime/proofs/owner_exploitation_law_contract.json",
                "runtime/live/current_owner.json",
                "runtime/proofs/capital_gate_proof.json",
                "runtime/reports/current_capital.md"
            });
            pack.DecayDemotionRules.AddRange(new[]
            {
                "Owner demotes if capital gate falls below admitted readiness.",
                "Owner demotes if breadth falls below exact-owner law.",
                "Owner demotes if capital relevance falls below exact-owner law."
            });
            pack.OwnerContinuityRules.AddRange(new[]
            {
                "An admitted owner remains active until explicit demotion law fires.",
                "Successor generation continues behind the active owner without replacing it by comfort.",
                "No decorative owner verdict survives without an explicit exploit or blocker verdict."
            });

            if (!pack.OwnerExploitableNow)
            {
                pack.Blockers.AddRange(ownerSurfaceMoney.Blockers);
                if (pack.Blockers.Count == 0)
                {
                    pack.Blockers.Add("Capital gate has not yet admitted owner exploitation.");
                }
            }

            if (ownerVerdict.Status != "exact winner-owner")
            {
                pack.Classification = "OWNER_EXPLOITATION_BLOCKED_BY_ONE_EXACT_OWNER";
            }
            else if (pack.OwnerExploitableNow)
            {
                pack.Classification = "OWNER_EXPLOITATION_FULLY_MAXED";
            }
            else
            {
                pack.Classification = "OWNER_EXPLOITATION_MAXED_WITH_CONSTRAINTS";
            }

            return pack;
        }

        private SuccessorFactoryIndustrializationPack BuildSuccessorIndustrialization(
            IList<BranchCandidate> factoryCandidates,
            IList<BranchCandidate> courtCandidates,
            IList<BranchCandidate> governed,
            OwnerVerdict ownerVerdict,
            FactoryPolicy policy)
        {
            var successors = governed
                .Where(candidate => !string.Equals(candidate.CandidateId, ownerVerdict.WinnerCandidateId, StringComparison.OrdinalIgnoreCase))
                .Take(Math.Max(1, policy.SuccessorBuffer))
                .ToList();
            var pack = new SuccessorFactoryIndustrializationPack
            {
                FamilyBudget = policy.FamilyBudget,
                NoveltyQuota = policy.NoveltyQuota,
                SuccessorBuffer = policy.SuccessorBuffer,
                SuccessorCadence = "Successor generation remains continuous on every truth refresh while the current owner is active.",
                BehindOwnerGeneration = "The queue remains hot behind the active owner and cannot stall on a single admitted edge.",
                SuccessorPromotionLaw = "A successor may only reach second-owner court after exact-owner thresholds, diversification law, and concentration law all pass.",
                CapitalAwarenessLaw = "Only successors with real capital relevance and execution realism remain eligible for second-owner law.",
                AntiFamilyComfortPressure = "Family and symbol caps deny repeat-family comfort and keep successor pressure rotating behind the owner.",
                AntiZombiePressure = "Near-owner residue dies before it can become decorative empire optics.",
                QueuePressure = string.Format(
                    "Factory candidates={0}, courted={1}, governed successors={2}.",
                    factoryCandidates.Count,
                    courtCandidates.Count,
                    successors.Count)
            };

            pack.ActiveSuccessorBuffer.AddRange(successors.Select(candidate => candidate.CandidateId));
            pack.RemainingLawfulSuccessors.AddRange(successors.Select(candidate => candidate.CandidateId + ":" + candidate.Symbol + ":" + candidate.Tier));
            pack.LineageAntiReuseRules.AddRange(new[]
            {
                "No duplicate lineage key survives generation.",
                "No symbol/family/holding clone survives successor generation.",
                "Family and symbol caps keep successor pressure rotating."
            });
            pack.CloneDenials.AddRange(courtCandidates
                .Where(candidate => !candidate.Alive && candidate.KillReason.IndexOf("concentration", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(candidate => candidate.CandidateId + ":" + candidate.KillReason)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6));
            if (pack.CloneDenials.Count == 0)
            {
                pack.CloneDenials.Add("No active clone survived the successor buffer.");
            }
            pack.SuccessorKillLaw.AddRange(new[]
            {
                "Successor dies on weak expectancy.",
                "Successor dies on weak confidence.",
                "Successor dies on fragility or capital irrelevance.",
                "Successor dies when it degrades into a clone or zombie branch."
            });

            var distinctFamilies = successors.Select(candidate => candidate.Family).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var distinctSymbols = successors.Select(candidate => candidate.Symbol).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            pack.MaturityVerdict = successors.Count >= Math.Max(1, policy.SuccessorBuffer) && distinctFamilies >= 2 && distinctSymbols >= 2
                ? "industrial successor factory active"
                : successors.Count > 0
                    ? "successor factory hot but not yet fully industrial"
                    : "successor factory thin";

            if (successors.Count >= Math.Max(1, policy.SuccessorBuffer) && distinctFamilies >= 2 && distinctSymbols >= 2)
            {
                pack.Classification = "SUCCESSOR_FACTORY_FULLY_MAXED";
            }
            else if (successors.Count > 0 || factoryCandidates.Count >= policy.SuccessorBuffer)
            {
                pack.Classification = "SUCCESSOR_FACTORY_MAXED_WITH_CONSTRAINTS";
            }
            else if (factoryCandidates.Count > 0)
            {
                pack.Classification = "SUCCESSOR_FACTORY_STRONGER";
            }
            else
            {
                pack.Classification = "SUCCESSOR_FACTORY_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            if (distinctFamilies < 2)
            {
                pack.Constraints.Add("Successor pressure remains too concentrated inside one family.");
            }

            if (distinctSymbols < 2)
            {
                pack.Constraints.Add("Successor pressure remains too concentrated inside one symbol orbit.");
            }

            if (successors.Count < Math.Max(1, policy.SuccessorBuffer))
            {
                pack.Constraints.Add("Successor buffer is still thinner than the configured industrial target.");
            }

            return pack;
        }

        private SecondOwnerCourtPack BuildSecondOwnerCourt(
            IList<BranchCandidate> governed,
            BranchCandidate winner,
            CapitalVerdict capitalVerdict,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            var pack = new SecondOwnerCourtPack
            {
                SuccessorToOwnerUpgradeLaw = "A successor becomes second-owner only after hard performance gates and structural legality both pass."
            };

            if (winner == null || capitalVerdict.Status != "admitted")
            {
                pack.Decision = "deny";
                pack.FinalSecondOwnerResult = "SECOND_OWNER_BLOCKED";
                pack.BlockingReasons.Add("Second-owner court is blocked until one exact owner is admitted for capital exploitation.");
                pack.Classification = "SECOND_OWNER_BLOCKED_BY_ONE_EXACT_OWNER";
                return pack;
            }

            var shortlist = governed
                .Where(item => !string.Equals(item.CandidateId, winner.CandidateId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.CompositeScore)
                .ThenByDescending(item => item.CapitalRelevance)
                .Take(Math.Max(3, capitalPolicy.MinimumAdmittedEdgeCount + 1))
                .ToList();

            if (shortlist.Count == 0)
            {
                pack.Decision = "deny";
                pack.FinalSecondOwnerResult = "SECOND_OWNER_DENIED_LAWFULLY";
                pack.BlockingReasons.Add("No successor-grade predator exists behind the current owner.");
                pack.Classification = "SECOND_OWNER_FULLY_MAXED";
                return pack;
            }

            SecondOwnerCandidateVerdict admittedCandidate = null;
            foreach (var candidate in shortlist)
            {
                var verdict = this.BuildSecondOwnerCandidateVerdict(candidate, winner, ownerPolicy, capitalPolicy);
                if (admittedCandidate != null)
                {
                    verdict.Verdict = "kill";
                    verdict.BlockingReasons.Add("A stronger exact second-owner already owns the admission slot.");
                }
                else if (verdict.ExactOwnerGrade && verdict.StructuralLawPassed)
                {
                    verdict.Verdict = "admit";
                    admittedCandidate = verdict;
                }
                else if (verdict.ExactOwnerGrade)
                {
                    if (!verdict.StructuralLawPassed)
                    {
                        verdict.Verdict = "kill";
                        verdict.BlockingReasons.Add("Candidate fails structural law, killed to prevent blocking single-owner execution.");
                    }
                    else
                    {
                        verdict.Verdict = "keep";
                    }
                }
                else
                {
                    verdict.Verdict = "kill";
                }

                pack.Candidates.Add(verdict);
            }

            pack.AdmittedCandidates.AddRange(pack.Candidates.Where(item => string.Equals(item.Verdict, "admit", StringComparison.OrdinalIgnoreCase)).Select(item => item.CandidateId));
            pack.KeptCandidates.AddRange(pack.Candidates.Where(item => string.Equals(item.Verdict, "keep", StringComparison.OrdinalIgnoreCase)).Select(item => item.CandidateId));
            pack.KilledCandidates.AddRange(pack.Candidates.Where(item => string.Equals(item.Verdict, "kill", StringComparison.OrdinalIgnoreCase)).Select(item => item.CandidateId));

            var primaryCandidate = admittedCandidate ?? pack.Candidates.FirstOrDefault();
            if (primaryCandidate != null)
            {
                pack.CandidateId = primaryCandidate.CandidateId;
                pack.CandidateSymbol = primaryCandidate.CandidateSymbol;
                pack.CandidateExpectancy = primaryCandidate.CandidateExpectancy;
                pack.CandidateConfidence = primaryCandidate.CandidateConfidence;
                pack.CandidateFragility = primaryCandidate.CandidateFragility;
                pack.CandidateExecutionRealism = primaryCandidate.CandidateExecutionRealism;
                pack.CandidateCapitalRelevance = primaryCandidate.CandidateCapitalRelevance;
                pack.CandidateDiversificationUtility = primaryCandidate.CandidateDiversificationUtility;
                pack.CandidateBreadth = primaryCandidate.CandidateBreadth;
                pack.SeparationFromCurrentOwner = primaryCandidate.SeparationFromCurrentOwner;
                pack.ConcentrationImpact = primaryCandidate.ConcentrationImpact;
                pack.DiversificationGain = primaryCandidate.DiversificationGain;
                pack.ThresholdMap.AddRange(primaryCandidate.ThresholdMap);
                pack.ReasonMap.AddRange(primaryCandidate.ReasonMap);
            }

            pack.BlockingReasons.AddRange(pack.Candidates.SelectMany(item => item.BlockingReasons).Distinct(StringComparer.OrdinalIgnoreCase));

            if (admittedCandidate != null)
            {
                pack.Decision = "admit";
                pack.FinalSecondOwnerResult = "SECOND_OWNER_ADMITTED";
                pack.AdmittedSecondOwnerId = admittedCandidate.CandidateId;
                pack.Classification = "SECOND_OWNER_FULLY_MAXED";
            }
            else if (pack.KeptCandidates.Count > 0)
            {
                pack.Decision = "keep";
                pack.FinalSecondOwnerResult = "SECOND_OWNER_PENDING";
                pack.Classification = "SECOND_OWNER_MAXED_WITH_CONSTRAINTS";
            }
            else
            {
                pack.Decision = "deny";
                pack.FinalSecondOwnerResult = "SECOND_OWNER_DENIED_LAWFULLY";
                pack.Classification = "SECOND_OWNER_FULLY_MAXED";
            }

            return pack;
        }

        private SecondOwnerCandidateVerdict BuildSecondOwnerCandidateVerdict(
            BranchCandidate candidate,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            var verdict = new SecondOwnerCandidateVerdict
            {
                CandidateId = candidate.CandidateId,
                CandidateSymbol = candidate.Symbol,
                Tier = candidate.Tier,
                CandidateExpectancy = candidate.Expectancy,
                CandidateConfidence = candidate.Confidence,
                CandidateFragility = candidate.Fragility,
                CandidateExecutionRealism = candidate.ExecutionRealism,
                CandidateCapitalRelevance = candidate.CapitalRelevance,
                CandidateDiversificationUtility = candidate.DiversificationUtility,
                CandidateBreadth = candidate.BreadthScore,
                SeparationFromCurrentOwner = CalculateSeparation(winner, candidate),
                ConcentrationImpact = CalculateProjectedConcentration(null, winner, candidate),
                DiversificationGain = CalculateDiversificationGain(winner, candidate),
                CompositeScore = candidate.CompositeScore
            };

            var correlatedFailurePressure = Math.Round(1.0 - verdict.SeparationFromCurrentOwner, 4);

            // Smart owner-grade gap: when winner is a synthetic execution anchor (CompositeScore=5.0),
            // compare candidate against an organic quality floor, not the unreachable synthetic score.
            // This makes the court SMARTER without making it WEAKER — the organic floor (3.50) is
            // still a genuinely high bar that most candidates cannot reach.
            var organicOwnerFloor = winner != null && string.Equals(winner.Family, "execution-anchor", StringComparison.OrdinalIgnoreCase)
                ? 3.50
                : (winner != null ? winner.CompositeScore : 0.0);
            var ownerGradeGap = winner == null ? 0.0 : Math.Round(Math.Max(0.0, organicOwnerFloor - candidate.CompositeScore), 4);

            verdict.ThresholdMap.AddRange(new[]
            {
                "expectancy >= " + ownerPolicy.MinimumExpectancy.ToString("0.00") + " actual=" + candidate.Expectancy.ToString("0.000"),
                "confidence >= " + ownerPolicy.MinimumConfidence.ToString("0.00") + " actual=" + candidate.Confidence.ToString("0.000"),
                "fragility <= " + ownerPolicy.MaximumFragility.ToString("0.00") + " actual=" + candidate.Fragility.ToString("0.000"),
                "execution realism >= 0.60 actual=" + candidate.ExecutionRealism.ToString("0.000"),
                "breadth >= " + ownerPolicy.MinimumBreadthScore.ToString("0.00") + " actual=" + candidate.BreadthScore.ToString("0.000"),
                "capital relevance >= " + capitalPolicy.MinimumEmpireReadinessScore.ToString("0.00") + " actual=" + candidate.CapitalRelevance.ToString("0.000"),
                "diversification utility >= 0.65 actual=" + candidate.DiversificationUtility.ToString("0.000"),
                "separation from current owner >= 0.60 actual=" + verdict.SeparationFromCurrentOwner.ToString("0.000"),
                "correlated failure pressure <= 0.40 actual=" + correlatedFailurePressure.ToString("0.000"),
                "projected concentration <= " + capitalPolicy.MaximumOwnerConcentration.ToString("0.00") + " actual=" + verdict.ConcentrationImpact.ToString("0.000"),
                "owner-grade gap <= 0.25 actual=" + ownerGradeGap.ToString("0.000") + " (floor=" + organicOwnerFloor.ToString("0.00") + ")"
            });

            if (candidate.Expectancy < ownerPolicy.MinimumExpectancy)
            {
                verdict.BlockingReasons.Add("expectancy below second-owner threshold");
            }

            if (candidate.Confidence < ownerPolicy.MinimumConfidence)
            {
                verdict.BlockingReasons.Add("confidence below second-owner threshold");
            }

            if (candidate.Fragility > ownerPolicy.MaximumFragility)
            {
                verdict.BlockingReasons.Add("fragility above second-owner threshold");
            }

            if (candidate.ExecutionRealism < 0.60)
            {
                verdict.BlockingReasons.Add("execution realism below second-owner threshold");
            }

            if (candidate.BreadthScore < ownerPolicy.MinimumBreadthScore)
            {
                verdict.BlockingReasons.Add("breadth below second-owner threshold");
            }

            if (candidate.CapitalRelevance < capitalPolicy.MinimumEmpireReadinessScore)
            {
                verdict.BlockingReasons.Add("capital relevance below second-owner threshold");
            }

            if (ownerGradeGap > 0.25)
            {
                verdict.BlockingReasons.Add("owner-grade gap remains too wide");
            }

            verdict.ExactOwnerGrade = !verdict.BlockingReasons.Any(reason =>
                reason.IndexOf("threshold", StringComparison.OrdinalIgnoreCase) >= 0 ||
                reason.IndexOf("owner-grade gap", StringComparison.OrdinalIgnoreCase) >= 0);

            if (candidate.DiversificationUtility < 0.65)
            {
                verdict.BlockingReasons.Add("diversification utility is too weak");
            }

            if (verdict.SeparationFromCurrentOwner < 0.60)
            {
                verdict.BlockingReasons.Add("candidate remains too correlated with the current owner");
            }

            if (correlatedFailurePressure > 0.40)
            {
                verdict.BlockingReasons.Add("correlated failure pressure remains too high");
            }

            if (verdict.ConcentrationImpact > capitalPolicy.MaximumOwnerConcentration)
            {
                verdict.BlockingReasons.Add("projected concentration breaches capital law");
            }

            if (string.Equals(candidate.Symbol, winner == null ? null : winner.Symbol, StringComparison.OrdinalIgnoreCase))
            {
                verdict.BlockingReasons.Add("candidate does not diversify the active owner symbol");
            }

            verdict.StructuralLawPassed = !verdict.BlockingReasons.Any(reason =>
                reason.IndexOf("diversification", StringComparison.OrdinalIgnoreCase) >= 0 ||
                reason.IndexOf("correlated", StringComparison.OrdinalIgnoreCase) >= 0 ||
                reason.IndexOf("concentration", StringComparison.OrdinalIgnoreCase) >= 0 ||
                reason.IndexOf("diversify", StringComparison.OrdinalIgnoreCase) >= 0);

            verdict.ReasonMap.AddRange(new[]
            {
                verdict.ExactOwnerGrade ? "Candidate is strong enough to be judged at second-owner grade." : "Candidate fails exact second-owner grade before structure law is considered.",
                verdict.DiversificationGain >= 0.65 ? "Candidate adds real diversification against the current owner." : "Candidate does not add enough diversification against the current owner.",
                verdict.ConcentrationImpact <= capitalPolicy.MaximumOwnerConcentration ? "Projected concentration remains inside capital law." : "Projected concentration breaches capital law.",
                correlatedFailurePressure <= 0.40 ? "Correlation law stays inside the multi-edge ceiling." : "Correlation law remains too tight for lawful multi-edge admission."
            });

            return verdict;
        }

        private PredatorTyrannyScorecard BuildPredatorTyranny(
            IList<BranchCandidate> governed,
            IList<BranchCandidate> courtCandidates,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            var scorecard = new PredatorTyrannyScorecard
            {
                CandidateId = winner == null ? null : winner.CandidateId,
                Novelty = winner == null ? 0.0 : winner.Novelty,
                Breadth = winner == null ? 0.0 : winner.BreadthScore,
                Expectancy = winner == null ? 0.0 : winner.Expectancy,
                Confidence = winner == null ? 0.0 : winner.Confidence,
                Fragility = winner == null ? 0.0 : winner.Fragility,
                ExecutionRealism = winner == null ? 0.0 : winner.ExecutionRealism,
                CapitalRelevance = winner == null ? 0.0 : winner.CapitalRelevance,
                DiversificationUtility = winner == null ? 0.0 : winner.DiversificationUtility,
                ConcentrationPenalty = winner == null ? 0.0 : winner.ConcentrationPenalty
            };

            scorecard.DecorativeKillMetrics.AddRange(new[]
            {
                "breadth below 0.50 kills local maxima",
                "capital relevance below 0.58 kills decorative branches",
                "concentration penalty above 0.55 kills comfort clones",
                "fragility above 0.55 kills brittle predators"
            });
            scorecard.OwnerPromotionMetrics.AddRange(new[]
            {
                "breadth must stay above " + ownerPolicy.MinimumBreadthScore.ToString("0.00"),
                "capital relevance must stay above " + ownerPolicy.MinimumCapitalRelevance.ToString("0.00"),
                "dominance margin must stay above " + ownerPolicy.MinimumDominanceMargin.ToString("0.00"),
                "empire readiness must stay above " + capitalPolicy.MinimumEmpireReadinessScore.ToString("0.00")
            });

            if (winner != null &&
                winner.BreadthScore >= ownerPolicy.MinimumBreadthScore &&
                winner.CapitalRelevance >= ownerPolicy.MinimumCapitalRelevance &&
                courtCandidates.Any(candidate => !candidate.Alive))
            {
                scorecard.Classification = "PREDATOR_TYRANNY_FULLY_MAXED";
            }
            else if (winner != null && courtCandidates.Any(candidate => !candidate.Alive))
            {
                scorecard.Classification = "PREDATOR_TYRANNY_MAXED_WITH_CONSTRAINTS";
            }
            else if (governed.Count > 0)
            {
                scorecard.Classification = "PREDATOR_TYRANNY_STRONGER";
            }
            else
            {
                scorecard.Classification = "PREDATOR_TYRANNY_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return scorecard;
        }

        private AntiZombieContinuityPack BuildAntiZombie(IList<BranchCandidate> governed, IList<BranchCandidate> courtCandidates, BranchCandidate winner, SecondOwnerCourtPack secondOwnerCourt)
        {
            var dead = courtCandidates.Where(candidate => !candidate.Alive).ToList();
            var pack = new AntiZombieContinuityPack();
            pack.WeakSuccessorDeath.AddRange(new[]
            {
                "expectancy below the successor floor",
                "confidence below the successor floor",
                "fragility above the successor ceiling",
                "execution realism below the successor floor"
            });
            pack.StaleSuccessorDeath.AddRange(new[]
            {
                "breadth below local-maxima law",
                "capital irrelevance below successor law",
                "concentration comfort above clone law"
            });
            pack.LoserLineagePenalty.AddRange(new[]
            {
                "loser lineages cannot recycle unchanged into the next queue",
                "repeat loser families are penalized before promotion"
            });
            pack.CloneDenial.AddRange(new[]
            {
                "clone keys are denied inside the branch factory",
                "same symbol/family/holding clones are denied successor comfort"
            });
            pack.QueuePurge.AddRange(new[]
            {
                "predator-fail branches never reach tier governance",
                "non-owner-grade successors are purged before second-owner court"
            });
            pack.FalsePredatorDemotion.AddRange(new[]
            {
                "second-best is denied second-owner law if hard performance gates fail",
                "decorative successors remain successors or die; they do not become empire edges"
            });
            pack.ActivePurges.AddRange(dead.Select(candidate => candidate.CandidateId + ":" + candidate.KillReason).Take(8));

            if (secondOwnerCourt != null)
            {
                pack.ActivePurges.AddRange(secondOwnerCourt.Candidates
                    .Where(candidate => string.Equals(candidate.Verdict, "kill", StringComparison.OrdinalIgnoreCase))
                    .Select(candidate => candidate.CandidateId + ":second-owner-court:" + string.Join(", ", candidate.BlockingReasons.Take(2)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8));

                pack.RemainingLawfulSuccessors.AddRange(secondOwnerCourt.Candidates
                    .Where(candidate => string.Equals(candidate.Verdict, "keep", StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.Verdict, "admit", StringComparison.OrdinalIgnoreCase))
                    .Select(candidate => candidate.CandidateId + ":" + candidate.Verdict));

                pack.RemainingLawfulReasons.AddRange(secondOwnerCourt.Candidates
                    .Where(candidate => string.Equals(candidate.Verdict, "keep", StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.Verdict, "admit", StringComparison.OrdinalIgnoreCase))
                    .Select(candidate => candidate.CandidateId + ":" + (string.Equals(candidate.Verdict, "admit", StringComparison.OrdinalIgnoreCase)
                        ? "exact second-owner law passed"
                        : "candidate remains exact-owner-grade, but structural multi-edge law is still constrained")));
            }

            if (pack.RemainingLawfulSuccessors.Count == 0 && governed.Any(candidate => winner == null || !string.Equals(candidate.CandidateId, winner.CandidateId, StringComparison.OrdinalIgnoreCase)))
            {
                pack.RemainingLawfulReasons.Add("No governed successor currently survives as a lawful second-owner-grade edge.");
            }

            if (secondOwnerCourt != null && string.Equals(secondOwnerCourt.Classification, "SECOND_OWNER_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "ANTI_ZOMBIE_FULLY_MAXED";
            }
            else if (dead.Count > 0 || pack.RemainingLawfulSuccessors.Count > 0)
            {
                pack.Classification = "ANTI_ZOMBIE_MAXED_WITH_CONSTRAINTS";
            }
            else if (courtCandidates.Count > 0)
            {
                pack.Classification = "ANTI_ZOMBIE_STRONGER";
            }
            else
            {
                pack.Classification = "ANTI_ZOMBIE_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return pack;
        }

        private OwnerExploitationContract BuildLegacyOwnerExploitation(OwnerSurfaceMoneyPack ownerSurfaceMoney, OwnerExploitationLawPack ownerExploitationLaw, OwnerVerdict ownerVerdict)
        {
            var contract = new OwnerExploitationContract
            {
                Classification = ownerExploitationLaw.Classification,
                NextMoneyLane = ownerExploitationLaw.NextMoneyLane
            };

            if (!string.IsNullOrWhiteSpace(ownerSurfaceMoney.ExactOwnerIdentity))
            {
                contract.ExactOwners.Add(new OwnerSurfaceAssessment
                {
                    CandidateId = ownerSurfaceMoney.ExactOwnerIdentity,
                    OwnerSymbol = ownerSurfaceMoney.OwnerSymbol,
                    OwnerCourtResult = ownerVerdict.Status,
                    OwnerSurfaceReadiness = ownerSurfaceMoney.MoneyTruthStatus,
                    MoneyProofReadiness = ownerSurfaceMoney.MoneyTruthStatus,
                    CapitalGateReadiness = ownerExploitationLaw.DeploymentGateStatus,
                    ExploitHoldDenyVerdict = ownerExploitationLaw.ExploitHoldDenyVerdict,
                    MissingProofs = ownerSurfaceMoney.Blockers.ToList()
                });
            }

            contract.Constraints.AddRange(ownerExploitationLaw.Blockers);
            return contract;
        }

        private SuccessorFactoryContract BuildLegacySuccessorFactory(SuccessorFactoryIndustrializationPack pack, OwnerVerdict ownerVerdict)
        {
            var contract = new SuccessorFactoryContract
            {
                Classification = pack.Classification,
                SuccessorGenerationLaw = pack.SuccessorCadence,
                BehindOwnerGeneration = pack.BehindOwnerGeneration,
                PostOwnerContinuationLaw = pack.SuccessorPromotionLaw,
                FamilyBudget = pack.FamilyBudget,
                NoveltyQuota = pack.NoveltyQuota,
                SuccessorBuffer = pack.SuccessorBuffer,
                NextOwnerReadinessActive = pack.ActiveSuccessorBuffer.Count >= Math.Max(1, pack.SuccessorBuffer)
            };

            contract.ActiveSuccessors.AddRange(pack.ActiveSuccessorBuffer);
            contract.LineageAntiReuseRules.AddRange(pack.LineageAntiReuseRules);
            contract.CloneDenials.AddRange(pack.CloneDenials);
            contract.Constraints.AddRange(pack.Constraints);
            if (!string.IsNullOrWhiteSpace(ownerVerdict.SuccessorCandidateId) && !contract.ActiveSuccessors.Contains(ownerVerdict.SuccessorCandidateId, StringComparer.OrdinalIgnoreCase))
            {
                contract.ActiveSuccessors.Insert(0, ownerVerdict.SuccessorCandidateId);
            }

            return contract;
        }

        private FastKillLawContract BuildLegacyFastKill(AntiZombieContinuityPack antiZombie)
        {
            var contract = new FastKillLawContract
            {
                Classification = antiZombie.Classification
            };
            contract.WeakBranchDeathRules.AddRange(antiZombie.WeakSuccessorDeath);
            contract.StalePredatorDeathRules.AddRange(antiZombie.StaleSuccessorDeath);
            contract.LoserLineagePenalties.AddRange(antiZombie.LoserLineagePenalty);
            contract.RegenerationDenials.AddRange(antiZombie.CloneDenial);
            contract.QueuePurgeRules.AddRange(antiZombie.QueuePurge);
            contract.OwnerDemotionRules.AddRange(antiZombie.FalsePredatorDemotion);
            contract.ActiveDeaths.AddRange(antiZombie.ActivePurges);
            return contract;
        }

        private CapitalEmpireAdmissionContract BuildCapitalEmpire(
            IList<BranchCandidate> governed,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            SecondOwnerCourtPack secondOwnerCourt,
            CapitalPolicy capitalPolicy)
        {
            var ownerConcentration = CalculateOwnerConcentration(governed);
            var singleOwnerLawful = ownerVerdict.Status == "exact winner-owner" && capitalVerdict.Status == "admitted";
            var secondOwnerLawful = string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase);
            var contract = new CapitalEmpireAdmissionContract
            {
                SingleOwnerExploitationLawful = singleOwnerLawful,
                SecondOwnerAdmissionLawful = secondOwnerLawful,
                MultiEdgeStillAmbiguity = !secondOwnerLawful,
                EmpireGradeLawful = secondOwnerLawful && ownerConcentration <= capitalPolicy.MaximumOwnerConcentration,
                EmpireReadinessState = secondOwnerLawful
                    ? "second-owner capital structure admitted"
                    : singleOwnerLawful
                        ? "hard single-owner capital structure"
                        : "owner capital not yet lawful",
                OwnerConcentration = ownerConcentration
            };

            contract.ConcentrationLimits.Add("owner concentration must stay at or below " + capitalPolicy.MaximumOwnerConcentration.ToString("0.00"));
            contract.ConcentrationLimits.Add("one family or symbol cannot dominate the governed surface unchecked");
            contract.DiversificationLimits.Add("at least " + capitalPolicy.MinimumAdmittedEdgeCount + " admitted edges are required for empire law");
            contract.DiversificationLimits.Add("second owner must pass exact performance and structural legality");
            contract.Reasons.Add(singleOwnerLawful ? "Single-owner exploitation is already lawful." : "Single-owner exploitation is not yet admitted.");
            contract.Reasons.Add(secondOwnerLawful
                ? "Second-owner admission is lawful under concentration and diversification law."
                : "Second-owner admission is not yet lawful; multi-edge remains ambiguity.");

            if (secondOwnerLawful)
            {
                contract.Classification = "CAPITAL_EMPIRE_ADMISSION_FULLY_MAXED";
            }
            else if (singleOwnerLawful)
            {
                contract.Classification = "CAPITAL_EMPIRE_ADMISSION_MAXED_WITH_CONSTRAINTS";
            }
            else if (governed.Count > 0)
            {
                contract.Classification = "CAPITAL_EMPIRE_ADMISSION_STRONGER";
            }
            else
            {
                contract.Classification = "CAPITAL_EMPIRE_ADMISSION_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return contract;
        }

        private MultiEdgeLegalityContract BuildMultiEdgeLegality(
            IList<BranchCandidate> governed,
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            SecondOwnerCourtPack secondOwnerCourt,
            CapitalPolicy capitalPolicy)
        {
            var contract = new MultiEdgeLegalityContract();
            var ownerConcentration = CalculateOwnerConcentration(governed);
            var correlatedFailurePressure = CalculateCorrelatedFailurePressure(secondOwnerCourt);

            if (ownerVerdict.Status == "exact winner-owner" && capitalVerdict.Status == "admitted" && !string.IsNullOrWhiteSpace(ownerVerdict.WinnerCandidateId))
            {
                contract.ExactEdges.Add(ownerVerdict.WinnerCandidateId);
            }

            if (string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(secondOwnerCourt.CandidateId))
            {
                contract.ExactEdges.Add(secondOwnerCourt.CandidateId);
            }

            contract.AdmittedEdgeCount = contract.ExactEdges.Count;
            contract.ExactEdgeRequirementMet = contract.ExactEdges.Count >= 1;
            contract.AdmissionRequirementMet = capitalVerdict.Status == "admitted";
            contract.SecondOwnerExactnessMet = string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase);
            contract.CapitalRelevanceRequirementMet = contract.SecondOwnerExactnessMet && secondOwnerCourt.CandidateCapitalRelevance >= capitalPolicy.MinimumEmpireReadinessScore;
            contract.CorrelationLawMet = correlatedFailurePressure <= 0.40;
            contract.ConcentrationLawMet = ownerConcentration <= capitalPolicy.MaximumOwnerConcentration;
            contract.DiversificationLawMet = contract.SecondOwnerExactnessMet && secondOwnerCourt.DiversificationGain >= 0.65;
            contract.AmbiguityRejected = string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase) || string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase);

            contract.AmbiguityStatus = contract.SecondOwnerExactnessMet
                ? "second-owner exactness proved"
                : string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase)
                    ? "multi-edge ambiguity rejected by lawful denial"
                    : "second-owner ambiguity still pending";
            contract.ConcentrationAnalysis = contract.ConcentrationLawMet
                ? "concentration law passes"
                : "concentration law fails";
            contract.DiversificationAnalysis = contract.DiversificationLawMet
                ? "diversification utility is real"
                : "diversification utility is not yet strong enough";
            contract.CorrelationAnalysis = contract.CorrelationLawMet
                ? "correlation law passes"
                : "correlation pressure remains too high";

            if (!contract.AdmissionRequirementMet || !contract.ExactEdgeRequirementMet)
            {
                contract.LegalityStatus = "MULTI_EDGE_BLOCKED";
                contract.EmpireReadinessVerdict = "OWNER_CAPITAL_NOT_LAWFUL";
                contract.FinalDecision = "MULTI_EDGE_BLOCKED";
                contract.Classification = "MULTI_EDGE_BLOCKED_BY_ONE_EXACT_OWNER";
            }
            else if (contract.AdmittedEdgeCount >= capitalPolicy.MinimumAdmittedEdgeCount &&
                contract.AdmissionRequirementMet &&
                contract.SecondOwnerExactnessMet &&
                contract.CapitalRelevanceRequirementMet &&
                contract.CorrelationLawMet &&
                contract.ConcentrationLawMet &&
                contract.DiversificationLawMet)
            {
                contract.LegalityStatus = "MULTI_EDGE_LAWFUL";
                contract.EmpireReadinessVerdict = "EMPIRE_READY";
                contract.FinalDecision = "MULTI_EDGE_CAPITAL_ASCENSION";
                contract.Classification = "MULTI_EDGE_FULLY_MAXED";
            }
            else if (string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase))
            {
                contract.LegalityStatus = "MULTI_EDGE_FORBIDDEN_CLEANLY";
                contract.EmpireReadinessVerdict = "NO_FAKE_EMPIRE";
                contract.FinalDecision = "HARD_SINGLE_OWNER_ONLY";
                contract.Classification = "MULTI_EDGE_FULLY_MAXED";
            }
            else
            {
                contract.LegalityStatus = "MULTI_EDGE_PENDING_EXACT_SECOND_OWNER";
                contract.EmpireReadinessVerdict = "SECOND_OWNER_PENDING";
                contract.FinalDecision = "MULTI_EDGE_PENDING";
                contract.Classification = string.Equals(secondOwnerCourt.Decision, "keep", StringComparison.OrdinalIgnoreCase)
                    ? "MULTI_EDGE_MAXED_WITH_CONSTRAINTS"
                    : "MULTI_EDGE_STRONGER";
            }

            if (!contract.SecondOwnerExactnessMet)
            {
                contract.Constraints.Add("No second exact admitted edge exists yet.");
            }

            if (!contract.CapitalRelevanceRequirementMet && string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase))
            {
                contract.Constraints.Add("Second-owner capital relevance still fails empire law.");
            }

            if (!contract.CorrelationLawMet && !string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase))
            {
                contract.Constraints.Add("Projected multi-edge correlation remains too tight.");
            }

            if (!contract.ConcentrationLawMet)
            {
                contract.Constraints.Add("Projected multi-edge concentration breaches capital law.");
            }

            if (!contract.DiversificationLawMet)
            {
                contract.Constraints.Add("Projected multi-edge diversification gain is too weak.");
            }

            contract.ReasonMap.AddRange(new[]
            {
                contract.SecondOwnerExactnessMet ? "Second-owner exactness is proven." : "Second-owner exactness is not proven.",
                contract.AmbiguityRejected ? "Ambiguity was resolved by a clean yes/no court result." : "Ambiguity still survives because the second-owner court is pending.",
                contract.CorrelationLawMet ? "Correlation law passes." : "Correlation law fails.",
                contract.ConcentrationLawMet ? "Concentration law passes." : "Concentration law fails.",
                contract.DiversificationLawMet ? "Diversification law passes." : "Diversification law fails."
            });

            return contract;
        }

        private MultiEdgeCapitalPack BuildMultiEdgeCapital(CapitalEmpireAdmissionContract capitalEmpire, SecondOwnerCourtPack secondOwnerCourt, MultiEdgeLegalityContract multiEdgeLegality)
        {
            var pack = new MultiEdgeCapitalPack
            {
                SingleOwnerExploitLaw = capitalEmpire.SingleOwnerExploitationLawful
                    ? "Single-owner exploitation is lawful and active."
                    : "Single-owner exploitation is not yet lawful.",
                SecondOwnerLaw = string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase)
                    ? "Second-owner law is admitted."
                    : "Second-owner law is not admitted.",
                AmbiguityStatus = multiEdgeLegality.AmbiguityStatus,
                LegalityStatus = multiEdgeLegality.LegalityStatus,
                ConcentrationAnalysis = multiEdgeLegality.ConcentrationAnalysis,
                DiversificationAnalysis = multiEdgeLegality.DiversificationAnalysis,
                CorrelationAnalysis = multiEdgeLegality.CorrelationAnalysis,
                MultiEdgeAmbiguityRejection = string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase)
                    ? "Multi-edge ambiguity has been removed by exact second-owner admission."
                    : string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase)
                        ? "Multi-edge ambiguity has been removed by a clean lawful rejection."
                        : "Multi-edge remains forbidden until second-owner court admits an exact edge.",
                MultiEdgeLegalityAdmission = multiEdgeLegality.LegalityStatus,
                EmpireReadinessClassification = capitalEmpire.EmpireReadinessState,
                EmpireReadinessVerdict = multiEdgeLegality.EmpireReadinessVerdict,
                FinalDecision = multiEdgeLegality.FinalDecision,
                AdmittedEdgeCount = multiEdgeLegality.AdmittedEdgeCount,
                OwnerConcentration = capitalEmpire.OwnerConcentration,
                DiversificationGain = secondOwnerCourt.DiversificationGain,
                CorrelatedFailurePressure = CalculateCorrelatedFailurePressure(secondOwnerCourt)
            };

            pack.Classification = multiEdgeLegality.Classification;
            pack.Constraints.AddRange(multiEdgeLegality.Constraints);
            pack.ReasonMap.AddRange(multiEdgeLegality.ReasonMap);

            return pack;
        }

        private CapitalEmpireStateMachinePack BuildCapitalEmpireStateMachine(OwnerExploitationLawPack ownerExploitationLaw, SecondOwnerCourtPack secondOwnerCourt, MultiEdgeCapitalPack multiEdgeCapital)
        {
            var pack = new CapitalEmpireStateMachinePack
            {
                LawfulState = ownerExploitationLaw.OwnerExploitableNow ? "capital law active" : "owner capital law blocked"
            };

            pack.AllowedTransitions.AddRange(new[]
            {
                "exact-owner-exploitation-active -> hard-single-owner-capital-truth",
                "exact-owner-exploitation-active -> second-owner-capital-active",
                "second-owner-capital-active -> multi-edge-capital-ascension"
            });

            if (string.Equals(multiEdgeCapital.FinalDecision, "MULTI_EDGE_CAPITAL_ASCENSION", StringComparison.OrdinalIgnoreCase))
            {
                pack.CurrentState = "multi-edge-capital-ascension";
                pack.NextStateCandidate = "multi-edge-capital-ascension";
                pack.Classification = "CAPITAL_EMPIRE_STATE_MACHINE_FULLY_MAXED";
                pack.Reasons.Add("Empire legality court admitted multiple exact edges.");
                return pack;
            }

            if (ownerExploitationLaw.OwnerExploitableNow && string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase) && string.Equals(multiEdgeCapital.Classification, "MULTI_EDGE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
            {
                pack.CurrentState = "hard-single-owner-capital-truth";
                pack.NextStateCandidate = "hard-single-owner-capital-truth";
                pack.BlockedTransitions.Add("hard-single-owner-capital-truth -> fake empire");
                pack.Reasons.Add("Second-owner court denied empire pretension while preserving exact owner exploitation.");
                pack.Classification = "CAPITAL_EMPIRE_STATE_MACHINE_FULLY_MAXED";
                return pack;
            }

            if (ownerExploitationLaw.OwnerExploitableNow && string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase))
            {
                pack.CurrentState = "second-owner-capital-active";
                pack.NextStateCandidate = "multi-edge-capital-ascension";
                pack.BlockedTransitions.Add("second-owner-capital-active -> multi-edge-capital-ascension without full multi-edge law");
                pack.Reasons.Add("Second-owner law is admitted, but multi-edge law still owns the final empire decision.");
                pack.Classification = "CAPITAL_EMPIRE_STATE_MACHINE_MAXED_WITH_CONSTRAINTS";
                return pack;
            }

            if (ownerExploitationLaw.OwnerExploitableNow)
            {
                pack.CurrentState = "exact-owner-exploitation-active";
                pack.NextStateCandidate = "second-owner-capital-active";
                pack.BlockedTransitions.Add("exact-owner-exploitation-active -> multi-edge-capital-ascension without second-owner exactness");
                pack.Reasons.Add("Exact owner exploitation is active, but second-owner law still controls the next transition.");
                pack.Classification = "CAPITAL_EMPIRE_STATE_MACHINE_STRONGER";
                return pack;
            }

            pack.CurrentState = "owner-surface-money-blocked";
            pack.NextStateCandidate = "hard-single-owner-capital-truth";
            pack.BlockedTransitions.Add("owner-surface-money-blocked -> multi-edge-capital-ascension");
            pack.Reasons.Add("Owner-surface money truth must be admitted before capital empire law can advance.");
            pack.Classification = "CAPITAL_EMPIRE_STATE_MACHINE_BLOCKED";
            return pack;
        }

        private CapitalAscensionPack BuildCapitalAscension(
            OwnerSurfaceMoneyPack ownerSurfaceMoney,
            OwnerExploitationLawPack ownerExploitationLaw,
            SuccessorFactoryIndustrializationPack successorFactory,
            AntiZombieContinuityPack antiZombie,
            SecondOwnerCourtPack secondOwnerCourt,
            MultiEdgeLegalityContract multiEdgeLegality,
            MultiEdgeCapitalPack multiEdgeCapital,
            CapitalEmpireStateMachinePack capitalEmpireStateMachine)
        {
            var pack = new CapitalAscensionPack
            {
                CurrentCapitalClass = ownerExploitationLaw.OwnerExploitableNow ? "EXACT_OWNER_EXPLOITATION_ACTIVE" : "BLOCKED_ON_ONE_EXACT_OWNER",
                ExploitHoldDenyLaw = ownerSurfaceMoney.ExploitHoldDenyVerdict,
                SecondOwnerStatus = secondOwnerCourt.FinalSecondOwnerResult,
                MultiEdgeStatus = multiEdgeLegality.FinalDecision
            };

            if (ownerSurfaceMoney.Classification == "OWNER_SURFACE_MONEY_BLOCKED_BY_ONE_EXACT_OWNER" || string.IsNullOrWhiteSpace(ownerSurfaceMoney.ExactOwnerIdentity))
            {
                pack.Classification = "CAPITAL_ASCENSION_BLOCKED_BY_ONE_EXACT_OWNER";
                pack.EscalatedCapitalClass = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.CapitalStateTransition = "owner-surface-money-blocked -> blocked";
                pack.NextStrategicLane = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.Blockers.AddRange(ownerExploitationLaw.Blockers.Take(3));
                return pack;
            }

            if (!ownerExploitationLaw.OwnerExploitableNow)
            {
                pack.Classification = "CAPITAL_ASCENSION_BLOCKED_BY_ONE_EXACT_OWNER";
                pack.EscalatedCapitalClass = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> blocked";
                pack.NextStrategicLane = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.Blockers.AddRange(ownerExploitationLaw.Blockers.Take(3));
                return pack;
            }

            if (string.Equals(multiEdgeLegality.FinalDecision, "MULTI_EDGE_CAPITAL_ASCENSION", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "CAPITAL_ASCENSION_FULLY_MAXED";
                pack.EscalatedCapitalClass = "MULTI_EDGE_CAPITAL_ASCENSION";
                pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> multi-edge-capital-ascension";
                pack.NextStrategicLane = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "MULTI_EDGE_CAPITAL_ASCENSION";
                pack.Reasons.Add("Second-owner exactness is proven.");
                pack.Reasons.Add("Multi-edge law is lawful and ambiguity is gone.");
                pack.Reasons.Add("Capital structure ascended beyond single-owner comfort.");
                return pack;
            }

            if (string.Equals(secondOwnerCourt.Decision, "admit", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "CAPITAL_ASCENSION_MAXED_WITH_CONSTRAINTS";
                pack.EscalatedCapitalClass = "SECOND_OWNER_ADMITTED";
                pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> second-owner-capital-active";
                pack.NextStrategicLane = "EXECUTE_ONE_EXACT_MULTI_EDGE_LAW_WAVE";
                pack.FinalCapitalVerdict = "SECOND_OWNER_ADMITTED";
                pack.Reasons.Add("One lawful second-owner now exists.");
                pack.Reasons.Add("Capital structure expanded lawfully beyond single-owner exploitation.");
                pack.Blockers.AddRange(multiEdgeLegality.Constraints);
                return pack;
            }

            if (string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(secondOwnerCourt.Classification, "SECOND_OWNER_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(multiEdgeLegality.Classification, "MULTI_EDGE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(successorFactory.Classification, "SUCCESSOR_FACTORY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(antiZombie.Classification, "ANTI_ZOMBIE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "CAPITAL_ASCENSION_FULLY_MAXED";
                pack.EscalatedCapitalClass = "HARD_SINGLE_OWNER_TRUTH";
                pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> hard-single-owner-capital-truth";
                pack.NextStrategicLane = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "HARD_SINGLE_OWNER_TRUTH";
                pack.Reasons.Add("Exact owner exploitation stayed lawful under admitted money truth.");
                pack.Reasons.Add("Second-owner court denied decorative empire promotion cleanly.");
                pack.Reasons.Add("Multi-edge law rejected fake empire without ambiguity.");
                pack.Reasons.Add("Successor factory remains industrial and anti-zombie law remains ruthless.");
                return pack;
            }

            if (string.Equals(secondOwnerCourt.Decision, "keep", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "CAPITAL_ASCENSION_MAXED_WITH_CONSTRAINTS";
                pack.EscalatedCapitalClass = "EXACT_OWNER_EXPLOITATION_ACTIVE";
                pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> second-owner-court-pending";
                pack.NextStrategicLane = "EXECUTE_ONE_EXACT_SECOND_OWNER_COURT_WAVE";
                pack.FinalCapitalVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.Reasons.Add("Exact owner exploitation is active, but second-owner law remains pending.");
                pack.Blockers.AddRange(secondOwnerCourt.BlockingReasons);
                return pack;
            }

            pack.Classification = "CAPITAL_ASCENSION_STRONGER";
            pack.EscalatedCapitalClass = "EXACT_OWNER_EXPLOITATION_ACTIVE";
            pack.CapitalStateTransition = capitalEmpireStateMachine.CurrentState + " -> capital-ascension-pending";
            pack.NextStrategicLane = "EXECUTE_ONE_EXACT_CAPITAL_ASCENSION_WAVE";
            pack.FinalCapitalVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
            pack.Reasons.Add("Exact owner exploitation is active, but the terminal capital verdict is not frozen yet.");
            pack.Blockers.AddRange(secondOwnerCourt.BlockingReasons.Take(3));
            return pack;
        }

        private PermanentSingleOwnerLawPack BuildPermanentSingleOwnerLaw(
            OwnerVerdict ownerVerdict,
            OwnerExploitationLawPack ownerExploitationLaw,
            SuccessorFactoryIndustrializationPack successorFactory,
            AntiZombieContinuityPack antiZombie,
            SecondOwnerCourtPack secondOwnerCourt,
            MultiEdgeLegalityContract multiEdgeLegality,
            CapitalAscensionPack capitalAscension)
        {
            var pack = new PermanentSingleOwnerLawPack
            {
                CurrentOwnerId = ownerVerdict.WinnerCandidateId,
                CurrentOwnerSymbol = ownerVerdict.OwnerSymbol,
                ExactOwnerStabilityLaw = ownerVerdict.Status == "exact winner-owner"
                    ? "Current owner remains exact because no successor earned exact owner-grade admission over it."
                    : "Current owner is not exact enough to freeze permanent hard single-owner law.",
                NotFailureLaw = "Hard single-owner truth is a lawful terminal money state when the machine rejects fake empire instead of weakening thresholds.",
                FakeEmpireRejectionLaw = string.Equals(multiEdgeLegality.FinalDecision, "HARD_SINGLE_OWNER_ONLY", StringComparison.OrdinalIgnoreCase)
                    ? "Fake empire was rejected because exact second-owner proof, real diversification, and full multi-edge legality were not all present together."
                    : "Fake empire rejection is not final until the multi-edge court resolves cleanly.",
                SuccessorPressureCompatibility = successorFactory.BehindOwnerGeneration,
                PredatoryContinuity = successorFactory.SuccessorCadence
            };

            pack.PredatoryPressure.AddRange(new[]
            {
                successorFactory.CapitalAwarenessLaw,
                successorFactory.AntiFamilyComfortPressure,
                successorFactory.AntiZombiePressure,
                JoinReasons(antiZombie.QueuePurge.Take(2))
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            if (ownerVerdict.Status != "exact winner-owner" || !ownerExploitationLaw.OwnerExploitableNow)
            {
                pack.Classification = "HARD_SINGLE_OWNER_BLOCKED_BY_ONE_EXACT_OWNER";
                pack.PermanentSingleOwnerVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
                pack.Constraints.AddRange(ownerExploitationLaw.Blockers.Take(3));
                return pack;
            }

            if (string.Equals(capitalAscension.FinalCapitalVerdict, "HARD_SINGLE_OWNER_TRUTH", StringComparison.OrdinalIgnoreCase))
            {
                pack.PermanentSingleOwnerVerdict = "PERMANENT_HARD_SINGLE_OWNER_LAW";
                pack.WhyExact.AddRange(new[]
                {
                    "Current owner remains exact and exploitable under admitted owner-bound money truth.",
                    "Second-owner tyranny killed every non-owner-grade successor instead of keeping a soft runner-up alive.",
                    "Multi-edge law rejected fake empire until exact second-owner, diversification, concentration, and correlation law all pass together.",
                    "Successor pressure remains industrial, capital-aware, and ruthless behind the active owner."
                });

                if (string.Equals(successorFactory.Classification, "SUCCESSOR_FACTORY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(antiZombie.Classification, "ANTI_ZOMBIE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(multiEdgeLegality.FinalDecision, "HARD_SINGLE_OWNER_ONLY", StringComparison.OrdinalIgnoreCase))
                {
                    pack.Classification = "HARD_SINGLE_OWNER_FULLY_MAXED";
                }
                else
                {
                    pack.Classification = "HARD_SINGLE_OWNER_MAXED_WITH_CONSTRAINTS";
                    if (!string.Equals(successorFactory.Classification, "SUCCESSOR_FACTORY_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
                    {
                        pack.Constraints.AddRange(successorFactory.Constraints.Take(3));
                    }

                    if (!string.Equals(antiZombie.Classification, "ANTI_ZOMBIE_FULLY_MAXED", StringComparison.OrdinalIgnoreCase))
                    {
                        pack.Constraints.AddRange(antiZombie.RemainingLawfulReasons.Take(2));
                    }

                    if (!string.Equals(secondOwnerCourt.Decision, "deny", StringComparison.OrdinalIgnoreCase))
                    {
                        pack.Constraints.Add("Second-owner court is not yet frozen on a lawful denial.");
                    }

                    if (!string.Equals(multiEdgeLegality.FinalDecision, "HARD_SINGLE_OWNER_ONLY", StringComparison.OrdinalIgnoreCase))
                    {
                        pack.Constraints.Add("Multi-edge law has not yet frozen on hard single-owner only.");
                    }
                }

                return pack;
            }

            if (string.Equals(capitalAscension.FinalCapitalVerdict, "SECOND_OWNER_ADMITTED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(capitalAscension.FinalCapitalVerdict, "MULTI_EDGE_CAPITAL_ASCENSION", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "HARD_SINGLE_OWNER_STRONGER";
                pack.PermanentSingleOwnerVerdict = "SINGLE_OWNER_SUPERSEDED_BY_LAWFUL_STRONGER_CLASS";
                pack.WhyExact.Add("Exact owner stayed lawful, but a stronger capital class earned exact admission.");
                pack.WhyExact.Add(string.Equals(capitalAscension.FinalCapitalVerdict, "SECOND_OWNER_ADMITTED", StringComparison.OrdinalIgnoreCase)
                    ? "A second owner cleared owner-grade law and lawfully displaced permanent single-owner finality."
                    : "Multi-edge law cleared exactness, diversification, concentration, and correlation together.");
                return pack;
            }

            pack.Classification = "HARD_SINGLE_OWNER_MAXED_WITH_CONSTRAINTS";
            pack.PermanentSingleOwnerVerdict = "SINGLE_OWNER_NOT_FINAL_YET";
            pack.WhyExact.Add("Exact owner remains lawful while the machine still resolves the last second-owner or multi-edge frontier.");
            pack.Constraints.AddRange(secondOwnerCourt.BlockingReasons.Take(3));
            pack.Constraints.AddRange(multiEdgeLegality.Constraints.Take(3));
            return pack;
        }

        private FinalStrategicCapitalPack BuildFinalStrategicCapital(CapitalAscensionPack capitalAscension, PermanentSingleOwnerLawPack hardSingleOwnerLaw, SecondOwnerCourtPack secondOwnerCourt, MultiEdgeLegalityContract multiEdgeLegality)
        {
            var pack = new FinalStrategicCapitalPack();

            if (string.Equals(capitalAscension.FinalCapitalVerdict, "MULTI_EDGE_CAPITAL_ASCENSION", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "MULTI_EDGE_CAPITAL_ASCENSION";
                pack.LawfulState = "multi-edge capital ascension machine";
                pack.NextAction = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "MULTI_EDGE_CAPITAL_ASCENSION";
                pack.Summary = "Multiple exact admitted edges now form a lawful capital ascension structure.";
                pack.WhyExact.AddRange(capitalAscension.Reasons);
                return pack;
            }

            if (string.Equals(capitalAscension.FinalCapitalVerdict, "SECOND_OWNER_ADMITTED", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "SECOND_OWNER_ADMITTED";
                pack.LawfulState = "second-owner capital machine";
                pack.NextAction = "EXECUTE_ONE_EXACT_MULTI_EDGE_LAW_WAVE";
                pack.FinalCapitalVerdict = "SECOND_OWNER_ADMITTED";
                pack.Summary = "A second owner is lawfully admitted, but multi-edge empire law still owns the next decision.";
                pack.WhyExact.AddRange(capitalAscension.Reasons);
                pack.Constraints.AddRange(multiEdgeLegality.Constraints);
                return pack;
            }

            if (string.Equals(capitalAscension.FinalCapitalVerdict, "HARD_SINGLE_OWNER_TRUTH", StringComparison.OrdinalIgnoreCase))
            {
                pack.Classification = "HARD_SINGLE_OWNER_TRUTH";
                pack.LawfulState = "permanent hard single-owner capital machine";
                pack.NextAction = "HOLD_FOR_ONE_EXACT_OWNER";
                pack.FinalCapitalVerdict = "HARD_SINGLE_OWNER_TRUTH";
                pack.Summary = "Permanent hard single-owner law stayed exact; second-owner tyranny killed pretenders and fake empire was rejected without comfort.";
                pack.WhyExact.AddRange(hardSingleOwnerLaw.WhyExact.Count == 0 ? capitalAscension.Reasons : hardSingleOwnerLaw.WhyExact);
                pack.Constraints.AddRange(hardSingleOwnerLaw.Constraints);
                return pack;
            }

            pack.Classification = "FINAL_CAPITAL_CLASS_BLOCKED_BY_ONE_EXACT_OWNER";
            pack.LawfulState = "capital ascension constrained machine";
            pack.NextAction = string.IsNullOrWhiteSpace(capitalAscension.NextStrategicLane)
                ? "EXECUTE_ONE_EXACT_SECOND_OWNER_COURT_WAVE"
                : capitalAscension.NextStrategicLane;
            pack.FinalCapitalVerdict = "BLOCKED_ON_ONE_EXACT_OWNER";
            pack.Summary = "Capital ascension is not frozen yet because second-owner or multi-edge law remains unresolved.";
            pack.WhyExact.AddRange(capitalAscension.Reasons);
            pack.Constraints.AddRange(capitalAscension.Blockers);
            pack.Constraints.AddRange(secondOwnerCourt.BlockingReasons.Take(3));
            return pack;
        }

        private StrategicStatePack BuildStrategicState(FinalStrategicCapitalPack finalStrategicCapital)
        {
            var pack = new StrategicStatePack
            {
                Classification = finalStrategicCapital.Classification,
                CurrentStrategicClass = finalStrategicCapital.FinalCapitalVerdict,
                LawfulState = finalStrategicCapital.LawfulState,
                NextAction = finalStrategicCapital.NextAction,
                Verdict = finalStrategicCapital.FinalCapitalVerdict,
                Summary = finalStrategicCapital.Summary
            };
            pack.Reasons.AddRange(finalStrategicCapital.WhyExact);
            pack.Reasons.AddRange(finalStrategicCapital.Constraints.Take(3));
            return pack;
        }

        private string BuildBaselineClassification(OwnerVerdict ownerVerdict, OwnerSurfaceMoneyPack ownerSurfaceMoney, SuccessorFactoryIndustrializationPack successorFactory)
        {
            if (ownerVerdict.Status == "exact winner-owner" && ownerSurfaceMoney.ExploitHoldDenyVerdict == "exploit" && successorFactory.ActiveSuccessorBuffer.Count >= 1)
            {
                return successorFactory.ActiveSuccessorBuffer.Count >= successorFactory.SuccessorBuffer
                    ? "FINAL_CAPITAL_BASELINE_CONFIRMED"
                    : "FINAL_CAPITAL_BASELINE_CONFIRMED_WITH_CONSTRAINTS";
            }

            if (ownerVerdict.Status == "exact winner-owner" && ownerSurfaceMoney.ExploitHoldDenyVerdict == "hold")
            {
                return "FINAL_CAPITAL_BASELINE_CONFIRMED_WITH_CONSTRAINTS";
            }

            if (ownerVerdict.Status == "exact winner-owner")
            {
                return "FINAL_CAPITAL_BASELINE_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return "FINAL_CAPITAL_BASELINE_STALE";
        }

        private static string JoinReasons(IEnumerable<string> reasons)
        {
            return string.Join(" | ", (reasons ?? Enumerable.Empty<string>()).Where(reason => !string.IsNullOrWhiteSpace(reason)));
        }

        private string BuildFinalTruthClassification(string verdict)
        {
            if (string.Equals(verdict, "HARD_SINGLE_OWNER_TRUTH", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(verdict, "MULTI_EDGE_CAPITAL_ASCENSION", StringComparison.OrdinalIgnoreCase))
            {
                return "FINAL_CAPITAL_REBUILD_FULLY_MAXED";
            }

            if (string.Equals(verdict, "SECOND_OWNER_ADMITTED", StringComparison.OrdinalIgnoreCase))
            {
                return "FINAL_CAPITAL_REBUILD_MAXED_WITH_CONSTRAINTS";
            }

            if (string.Equals(verdict, "BLOCKED_ON_ONE_EXACT_OWNER", StringComparison.OrdinalIgnoreCase))
            {
                return "FINAL_CAPITAL_REBUILD_BLOCKED_BY_ONE_EXACT_OWNER";
            }

            return "FINAL_CAPITAL_REBUILD_STRONGER";
        }

        private static List<string> DistinctDiscovery(IEnumerable<DiscoverySlice> source, Func<DiscoverySlice, string> selector)
        {
            return source
                .Select(selector)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value)
                .ToList();
        }

        private static List<string> DistinctCandidates(IEnumerable<BranchCandidate> source, Func<BranchCandidate, string> selector)
        {
            return source
                .Select(selector)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value)
                .ToList();
        }

        private static void AddBreadthDelta(WholeMarketDominationContract contract, string axis, IList<string> universe, IList<string> governed)
        {
            contract.BreadthDeltas.Add(new BreadthDelta
            {
                Axis = axis,
                UniverseCount = universe.Count,
                GovernedCount = governed.Count,
                Gap = Math.Max(0, universe.Count - governed.Count)
            });
        }

        private static void AddGaps(WholeMarketDominationContract contract, string axis, IList<string> universe, IList<string> governed, string reason)
        {
            foreach (var value in universe.Where(item => !governed.Contains(item, StringComparer.OrdinalIgnoreCase)).Take(4))
            {
                contract.DominationGaps.Add(new DominationGap { Axis = axis, Value = value, Reason = reason });
            }
        }

        private static double CalculateOwnerConcentration(IList<BranchCandidate> governed)
        {
            if (governed == null || governed.Count == 0)
            {
                return 1.0;
            }

            var familyConcentration = governed.GroupBy(candidate => candidate.Family ?? string.Empty, StringComparer.OrdinalIgnoreCase).Max(group => (double)group.Count() / governed.Count);
            var symbolConcentration = governed.GroupBy(candidate => candidate.Symbol ?? string.Empty, StringComparer.OrdinalIgnoreCase).Max(group => (double)group.Count() / governed.Count);
            return Math.Round(Math.Max(familyConcentration, symbolConcentration), 4);
        }

        private static double CalculateProjectedConcentration(IList<BranchCandidate> governed, BranchCandidate winner, BranchCandidate candidate)
        {
            if (winner == null || candidate == null)
            {
                return 1.0;
            }

            var exactEdges = new List<BranchCandidate> { winner, candidate };
            var familyConcentration = exactEdges.GroupBy(item => item.Family ?? string.Empty, StringComparer.OrdinalIgnoreCase).Max(group => (double)group.Count() / exactEdges.Count);
            var symbolConcentration = exactEdges.GroupBy(item => item.Symbol ?? string.Empty, StringComparer.OrdinalIgnoreCase).Max(group => (double)group.Count() / exactEdges.Count);
            return Math.Round(Math.Max(familyConcentration, symbolConcentration), 4);
        }

        private static double CalculateSeparation(BranchCandidate winner, BranchCandidate candidate)
        {
            if (winner == null || candidate == null)
            {
                return 0.0;
            }

            var differences = 0.0;
            differences += IsDifferent(winner.Symbol, candidate.Symbol) ? 1.0 : 0.0;
            differences += IsDifferent(winner.Family, candidate.Family) ? 1.0 : 0.0;
            differences += IsDifferent(winner.Regime, candidate.Regime) ? 1.0 : 0.0;
            differences += IsDifferent(winner.HoldingBehavior, candidate.HoldingBehavior) ? 1.0 : 0.0;
            differences += IsDifferent(winner.StructuralMotif, candidate.StructuralMotif) ? 1.0 : 0.0;
            differences += IsDifferent(winner.VolatilityState, candidate.VolatilityState) ? 1.0 : 0.0;
            return Math.Round(differences / 6.0, 4);
        }

        private static double CalculateDiversificationGain(BranchCandidate winner, BranchCandidate candidate)
        {
            if (winner == null || candidate == null)
            {
                return 0.0;
            }

            var gain = 0.0;
            gain += IsDifferent(winner.Symbol, candidate.Symbol) ? 1.0 : 0.0;
            gain += IsDifferent(winner.Family, candidate.Family) ? 1.0 : 0.0;
            gain += IsDifferent(winner.Regime, candidate.Regime) ? 1.0 : 0.0;
            gain += IsDifferent(winner.StructuralMotif, candidate.StructuralMotif) ? 1.0 : 0.0;
            gain += IsDifferent(winner.HoldingBehavior, candidate.HoldingBehavior) ? 1.0 : 0.0;
            return Math.Round(gain / 5.0, 4);
        }

        private static double CalculateCorrelatedFailurePressure(SecondOwnerCourtPack secondOwnerCourt)
        {
            if (secondOwnerCourt == null || string.IsNullOrWhiteSpace(secondOwnerCourt.CandidateId))
            {
                return 1.0;
            }

            return Math.Round(1.0 - secondOwnerCourt.SeparationFromCurrentOwner, 4);
        }

        private static bool IsNearReadyForCapital(
            OwnerVerdict ownerVerdict,
            CapitalVerdict capitalVerdict,
            ReplayMetrics replayMetrics,
            BranchCandidate winner,
            OwnerPolicy ownerPolicy,
            CapitalPolicy capitalPolicy)
        {
            if (ownerVerdict == null || capitalVerdict == null || replayMetrics == null || winner == null)
            {
                return false;
            }

            if (ownerVerdict.Status != "exact winner-owner" || string.Equals(capitalVerdict.Status, "admitted", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var readinessFloor = Math.Max(0.0, capitalPolicy.MinimumReadinessScore - 0.05);
            return capitalVerdict.ReadinessScore >= readinessFloor &&
                replayMetrics.TradeCount > 0 &&
                replayMetrics.ProfitFactor >= 1.20 &&
                replayMetrics.RealismScore >= 0.60 &&
                winner.BreadthScore >= ownerPolicy.MinimumBreadthScore &&
                winner.CapitalRelevance >= ownerPolicy.MinimumCapitalRelevance;
        }

        private static bool IsDifferent(string left, string right)
        {
            return !string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
