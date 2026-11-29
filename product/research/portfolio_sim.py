"""Account-level simulation of the LIVE structure -- not independent baskets.

Why this exists: every per-rebalance figure produced so far (including the +248.1 bps that justified
deploying funding_momentum_neutral) treats each rebalance as an independent basket. The live system
does something structurally different:

  * MaxConcurrent is a cap on TOTAL open positions (12), not per generation
  * each position is held 48h (hold=6), so slots free up gradually and entries trickle in
  * positions from many different entry times coexist and are correlated with each other
  * one equity curve carries all of them

So the live drawdown is a property of the overlapping book, and cannot be read off a per-basket tail.
This simulates the actual mechanics: slot-limited, notional-balanced, marked to market every 8h, and
reports what the ACCOUNT would have done -- max drawdown, worst month, and how long recoveries take.
"""
from __future__ import annotations

import math
import statistics
from collections import defaultdict
from datetime import datetime, timezone

import bench as B
from bench import Bench, Capacity, CostModel, Data, funding_signal, tradeable_universe


# DEFAULTS MIRROR THE DEPLOYED CONFIG, deliberately (fixed 2026-08-06). They used to default to
# hold=12 (96h) -- the parameter that was TESTED AND REJECTED: 96h yields -0.8% CAGR / Sharpe -0.06 at
# account level against +17.0% / 1.68 at 48h, because with slots capped a long hold means sitting in
# stale positions instead of taking fresh signals. Anyone calling simulate() with no arguments got the
# losing configuration and would have concluded the LIVE edge was bad. A bench whose defaults disagree
# with production is a trap, not a tool: keep these in sync with edge_library.json's
# funding_momentum_neutral block.
#
# RE-SYNCED 2026-08-14, because the rule above was stated and then not kept. Four defaults had drifted
# from the deployed config, and the most expensive of them was the UNIVERSE:
#
#   tier            'DEEP' -> None   live sets symbolLiquidityCap.MinAdvUsd = 0, i.e. NO liquidity
#                                    floor at all. DEEP is 80 symbols; live routes off 582 tradeable
#                                    ones. Measured at the live parameters, these are not the same
#                                    strategy at different scale -- the two account curves correlate
#                                    0.072. DEEP: +39.9% CAGR, Sharpe 1.03, maxDD 20.3%, 3.5 open.
#                                    LIVE UNIVERSE: +64.5% CAGR, Sharpe 1.50, maxDD 55.4%, 6.8 open.
#                                    Every account-level drawdown figure ever quoted for this edge --
#                                    11.1% at 12 slots, 18.0% at 10% risk, the whole leverage sweep --
#                                    came from the 80-symbol book. They describe a book the account
#                                    does not hold.
#   max_concurrent  12 -> 16         raised live 2026-08-12 (_slot16Decision)
#   risk_pct        3.0 -> 6.0       live value; a draft analysis already shipped once off the 3%
#                                    default before being caught
#   max_gross_pct   160.0 -> 85.0    live ceiling; 160 was the reverted leverage experiment
#
# The book still does not match: 6.8 modelled against 16 live, and the funding cache covers 605
# symbols against the 819 live reports. The universe was the largest single term, not the last one.
#
# start_equity defaults to the REAL account (2026-08-06), not a round 10,000. CAGR is scale-invariant
# here, so the old default did not bias the return -- but it hid a constraint that is very close to
# binding. Binance USDT-M rejects orders below a ~5 USDT notional. At the live $290 with 3% risk a
# position is $8.70, and the smallest position actually open is $5.01: already at the floor. The sim
# used to place $300 positions and could therefore never discover that the account is roughly a 45%
# drawdown away from being unable to place a trade at all. min_notional makes that visible and counts
# what it blocks instead of silently sizing into fractions the exchange would refuse.
def _quarters_from_curve(curve):
    """Quarterly ACCOUNT return, compounded from consecutive equity points. Percent, like `monthly`.

    Compounding period returns rather than differencing equity endpoints matters: the two disagree
    whenever a quarter boundary falls inside a drawdown, and the endpoint version flatters recoveries.
    """
    q = defaultdict(lambda: 1.0)
    for i in range(1, len(curve)):
        t, e = curve[i]
        _, e0 = curve[i - 1]
        if e0 <= 0:
            continue
        dt = datetime.fromtimestamp(t / 1000, timezone.utc)
        q[f'{dt.year}Q{(dt.month - 1) // 3 + 1}'] *= (e / e0)
    return {k: (v - 1) * 100.0 for k, v in sorted(q.items())}


def simulate(thr=2.0, hold=6, stop=1600.0, max_concurrent=16, risk_pct=6.0,
             net_limit_pct=20.0, tier=None, start_equity=290.0, since_q=None, until_q=None,
             max_gross_pct=85.0,
             min_notional=5.0, data=None, conviction_weight=False, signal_override=None,
             universe_override=None, strength_override=None, entry_offset_h=0,
             take_profit_bps=0.0, step_h=None, hold_h=None, book_neutral=False,
             trade_override=None,
             # DEFAULT FLIPPED 2026-08-21. False models a gross ceiling that REFUSES entries;
             # SizePortfolio SCALES. The refusal model puts every position at risk_pct of equity
             # (6.00% = $17.34) where the account runs at grossCap/slots -- 5.31% = $15.76 at 16
             # slots and 3.54% = $10.30 at 24, both confirmed against the live book. It is not a
             # variant, it is the wrong sizing, and leaving it as the default repeats the error in
             # every future measurement. Every account-level number produced before this date was
             # computed with positions ~13% too large.
             gross_by_scaling=True):
    # `data` lets a caller reuse one loaded Data across a sweep. Loading it costs far more than the
    # simulation itself, so a 36-point sweep that reloads every time is dominated by I/O.
    d = data if data is not None else Data()

    # THE MEASURED COST IS THE DEFAULT NOW, NOT AN OPT-IN (2026-08-23 -> made default 2026-08-27).
    #
    # This function never loaded the calibration, so a bare simulate() priced trades with whatever
    # CostModel happened to hold -- the 35.0 bps class fallback unless the caller remembered to call
    # load_calibration first. hunt.py and edge_engine did; churn_filter.py and slot_nw.py did not. So
    # whether an account-level number carried the honest stop cost depended on which script produced
    # it, which is not a property any reader could see in the output.
    #
    # It matters by more than the fallback suggested. Measured stop slippage at the live width is
    # 109.6 bps (n=33) against the 35.0 modelled, and on the incumbent that is CAGR 53.1% -> 39.9%,
    # Sharpe 1.09 -> 0.90, t_NW 1.83 -> 1.51 and a fourth losing quarter.
    #
    # KEYED ON THE STOP WIDTH BEING SIMULATED, which is the whole reason this call belongs here
    # rather than at import. load_calibration REFUSES a measurement taken at a different width --
    # slippage at a 75 bps stop and at a 1600 bps stop are different quantities -- so a sweep over
    # stop widths correctly gets the measurement at 1600 and the fallback elsewhere, automatically.
    # Passing the wrong width would be worse than not calibrating at all.
    #
    # Safe to switch mid-process only because Bench._trade's memo key now carries the cost model
    # (fixed 2026-08-23). Before that, a sweep that changed cost would have been served stale prices
    # with no warning -- which is exactly how this whole correction nearly went unnoticed.
    CostModel.load_calibration(stop_bps=stop, verbose=False)

    b = Bench(d)
    cap = Capacity(d)
    # tradeable_universe, not a raw tier filter: 15 of the 100 DEEP symbols are tokenized-equity
    # perps the exchange refuses to let this account place (-4411), so modelling them simulates
    # positions that cannot exist. See bench.UNTRADEABLE_TRADFI.
    #
    # universe_override exists for exactly one legitimate case: deliberately measuring a universe the
    # account cannot currently trade, to decide whether it is worth acquiring the permission to. It
    # bypasses the exclusion BECAUSE the exclusion is the subject of the question. Any other use is
    # simulating positions that cannot exist -- which is the bug this filter was added to fix.
    universe = set(universe_override) if universe_override else set(tradeable_universe(d, cap, tier))
    # signal_override lets a caller test a FILTERED version of the live signal on the real account
    # mechanics. It exists because a filter's per-trade improvement says nothing about the account: a
    # filter that raises average quality while starving a 12-slot book of candidates leaves slots
    # empty, and empty slots compound nothing. That distinction is only visible here.
    sig = signal_override if signal_override is not None else funding_signal(thr, invert=True)

    def q(t):
        dt = datetime.fromtimestamp(t / 1000, timezone.utc)
        return f'{dt.year}Q{(dt.month - 1) // 3 + 1}'

    equity = start_equity
    curve = []           # (t, equity)
    open_pos = []        # dicts: symbol, side, entry_t, exit_t, notional, net_bps (resolved at open)
    peak = equity
    blocked_min_notional = 0
    # When the account first became too small to place ANY position, and stayed that way. See the
    # bankruptcy check at the end of this function.
    starved_from = None
    clamped_to_floor = 0        # entries the exchange floor RAISED (the live sizer clamps, never refuses)
    clamped_excess_usd = 0.0    # total notional added by that clamp, i.e. size the neutrality maths did not ask for
    capped_entries = 0          # entries whose size hit the 2%-of-ADV ceiling
    capped_notional_usd = 0.0   # notional the ceiling refused, summed over the run
    blocked_capacity = 0        # entries skipped: the symbol's whole cap is under min_notional
    blocked_gross = 0           # entries skipped: the book was already at max_gross_pct
    blocked_net = 0             # entries skipped: would breach net_limit_pct
    blocked_unpriceable = 0     # candidates the model could not price -- see the None branch below
    open_samples = []           # len(open_pos) at each rebalance, to compare against the live book
    book_net_samples = []       # net/gross of the OPEN BOOK at each rebalance -- see the sampling site
    taken = []                  # every position actually ENTERED and settled -- see the settlement site
    max_dd = 0.0
    dd_start = None
    longest_dd_days = 0.0

    # THE TIME GRID IS NO LONGER 8 HOURS (2026-08-08).
    #
    # Every hypothesis this project has tested rebalanced every 8h and held a multiple of 8h -- not
    # because either was chosen, but because the engine exited on funding prints and `d.times` IS the
    # funding grid. Seven structural axes exist (universe, trigger, direction, sizing, horizon, exit,
    # neutrality) and only the signal was ever varied, which is why 412 hypotheses produced one
    # exposure with mutual return correlations of 0.33-0.75.
    #
    # step_h and hold_h express the cadence and the horizon in HOURS. Both default to None, which
    # reproduces the funding-grid behaviour exactly, so no existing result moves. Given values, the
    # simulation walks an hourly grid and uses _trade_hours -- which only started working off-grid
    # today, having silently returned None for every non-8h entry before that.
    if step_h or hold_h:
        step_ms = int(step_h or 8) * B.HOUR
        hold_ms = int(hold_h or hold * 8) * B.HOUR
        first, last = d.times[0], d.times[-1]
        grid = list(range(first, last - hold_ms, step_ms))
    else:
        step_ms = None
        hold_ms = hold * B.H8
        grid = d.times

    for t0 in grid:
        if since_q and q(t0) < since_q:
            continue
        # UNTIL_Q, added 2026-08-27 with the history backfill. Without an END the only way to look at
        # an era was to start there and run to today, so every era's result carried every later era
        # inside it -- and worse, a single compounding path means an era that loses badly makes the
        # NEXT one unmeasurable. That is not hypothetical: on the freshly extended history the live
        # configuration falls from $290 to $80.98 by 2021Q4, and $80.98 x 5.31% = $4.30 is below the
        # $5 exchange floor, so 83,208 entries were blocked and every quarter from 2022Q1 to 2026Q3
        # printed exactly +0.0%. Read naively that says the edge stopped working in 2022. It says
        # nothing of the kind; it says the simulated account ran out of money in 2021.
        #
        # An era comparison needs each era priced on its own capital. since_q + until_q + a fresh
        # start_equity is that.
        if until_q and q(t0) >= until_q:
            break
        if t0 + hold_ms > d.times[-1]:
            break

        # 1. retire positions whose hold has elapsed, realising their pnl
        still = []
        for p in open_pos:
            if p['exit_t'] <= t0:
                equity += p['notional'] * p['net_bps'] / 10000.0
                # THE TRADES ACTUALLY TAKEN -- a different population from the candidates screened.
                # The account enters only the top `max_concurrent` by signal strength, so any per-trade
                # statistic computed over the whole candidate pool describes a book nobody holds. That
                # error made one mean read +58.73 bps and another -4.78 on the same data and the same
                # day. Kelly inputs in particular have to come from here: win rate and profit factor
                # over the screened pool answer a question the account never asks.
                taken.append({'symbol': p['symbol'], 'side': p['side'], 'entry_t': p['entry_t'],
                              'notional': p['notional'], 'net_bps': p['net_bps'],
                              'reason': p.get('reason')})
            else:
                still.append(p)
        open_pos = still

        # 2. fill free slots with the strongest current signals, keeping the book balanced
        free = max_concurrent - len(open_pos)
        if free > 0:
            held = {p['symbol'] for p in open_pos}
            cands = []
            for sym in universe:
                if sym in held:
                    continue
                s = sig(d, sym, t0)
                if s == 0:
                    continue
                # ENTRY OFFSET. Everything this project has ever simulated enters exactly at the 8h
                # funding print -- the single most crowded instant in the cycle, when every
                # funding-based system on the exchange acts at once. entry_offset_h moves only the
                # ENTRY; the signal is still read at the print, because that is when it is published.
                #
                # Held at 0 by default so no existing result silently changes.
                # TRADE_OVERRIDE (2026-08-31) exists for exactly one caller: the definitive account
                # null. Every permutation test before it had to randomise the SIGNAL, which cannot
                # separate two things the incumbent does at once -- select names for extreme funding,
                # and pay that funding by taking the paying side. Shuffling the signal destroys both,
                # so the null stopped bearing a cost the real strategy bears and its bar came out too
                # high. Substituting the trade OUTCOME leaves selection, sides and carry untouched
                # and permutes only the price result, which is the edge's actual claim.
                #
                # It returns (net_bps, reason) or None, the same contract `_trade` has, so a caller
                # that supplies nothing changes nothing.
                if trade_override is not None:
                    r = trade_override(sym, t0, s, hold, stop)
                elif step_ms is not None or entry_offset_h:
                    r = b._trade_hours(sym, t0 + entry_offset_h * B.HOUR, s,
                                       hold_ms // B.HOUR, stop)
                else:
                    r = b._trade(sym, t0, s, hold, stop, True, take_profit_bps)
                if r is None:
                    # A CANDIDATE THE MODEL CANNOT PRICE IS NOT A CANDIDATE THAT DOES NOT EXIST.
                    #
                    # `_trade` returns None when no price series spans the trade, and this loop then
                    # skipped it in silence -- so the simulated account never entered exactly those
                    # symbols, while the live account enters them freely. A model that quietly
                    # declines the trades it finds hard is not being conservative, and the only
                    # defence is that the number sits next to the result.
                    #
                    # CORRECTED SAME DAY, because the first version of this comment overstated it.
                    # It read the split on the 49 live trades -- priceable +155.5 bps, unpriceable
                    # -342.0 bps -- as proof that missing history marks thin, expensive instruments.
                    # Checking WHY each trade was unpriceable killed that: five of the six are simply
                    # trades whose 48h window ends after the price caches do (they end 08-14/08-15
                    # against data through 08-13 23:00), and one is a funding gap. The unpriceable set
                    # is therefore dominated by the MOST RECENT trades, which in this sample happen to
                    # include four stop-outs. Recency, not thinness.
                    #
                    # The bias is real and structural -- a trade that has not finished inside the data
                    # window cannot be priced, and a perp listed yesterday has no history at all -- but
                    # it is a data-EDGE effect, not a quality effect, and the earlier magnitude was
                    # confounded. Count it, report it, and do not attach a story to it.
                    blocked_unpriceable += 1
                    continue
                # WHICH candidates get the scarce slots. Ranking is by |funding| because that is what
                # the live edge does -- but when a caller supplies its own signal it must also supply
                # its own ranking, or the simulation silently becomes a HYBRID: sides chosen by the
                # candidate, slots allocated by the incumbent.
                #
                # Found 2026-08-07, after two hunt.py candidates had already "passed" the
                # account-level test under exactly that mismatch. The screen scored a pure quintile
                # sort on the feature; the simulation scored something else entirely, and the numbers
                # looked like a discovery.
                if strength_override is not None:
                    rank = abs(strength_override(d, sym, t0) or 0.0)
                else:
                    f = d.funding[sym].get(t0)
                    rank = abs(f[0]) if f else 0.0
                # THE CLOSE REASON TRAVELS WITH THE TRADE (2026-08-27). `_trade` returns
                # (net_bps, reason) and this line kept only the number, so the simulated book knew
                # what every position EARNED and not how any of them ENDED. The consequence is that
                # the burn-in's headline check -- stop rate, the one criterion currently reading
                # FAIL_HIGH -- could not be recomputed at the configuration the account actually
                # runs. Its prediction comes from criteria frozen at 12 slots on tier DEEP while live
                # runs 16 slots with no liquidity floor, and there was no way to ask the model what
                # it expects HERE. Now there is; the frozen bands stay frozen, and the comparison at
                # the live configuration is a separate, separately-labelled number.
                cands.append((rank, sym, s, r[0], r[1]))
            cands.sort(reverse=True)

            # BOOK-LEVEL NET EXPOSURE (2026-08-15). Neutrality is enforced on the entry BASKET, both
            # here and in EdgeLibrary.SizePortfolio -- nothing constrains the book that results once
            # baskets from different rebalances overlap and exit asymmetrically. Live was observed at
            # -32.6% of gross against a declared 20% limit, having been +1.5% five hours earlier, so
            # the question "is that drift part of what was measured, or is live running something the
            # bench never modelled?" has to be answerable from the model itself.
            if open_pos:
                _l = sum(p['notional'] for p in open_pos if p['side'] > 0)
                _s = sum(p['notional'] for p in open_pos if p['side'] < 0)
                if _l + _s > 0:
                    book_net_samples.append((_l - _s) / (_l + _s) * 100.0)
            longN = sum(p['notional'] for p in open_pos if p['side'] > 0)
            shortN = sum(p['notional'] for p in open_pos if p['side'] < 0)
            per_pos = equity * risk_pct / 100.0

            # A CHEAP PRE-FILTER, NOT THE FLOOR CHECK. If even the unscaled per-position size is
            # under the floor, no candidate this rebalance can be placed and the whole basket is
            # skipped. The real check is on the final `size`, at the entry point below -- this one
            # tests a number that every later stage shrinks.
            if per_pos < min_notional:
                blocked_min_notional += free
                if starved_from is None:
                    starved_from = t0
                cands = []
            else:
                starved_from = None

            # CONVICTION WEIGHTING (2026-08-07). Positions are otherwise all the same size: the
            # signal decides WHO gets a slot but not how much. Slots are the binding constraint and
            # entries are already ranked by |funding|, so the strongest candidate and the twelfth
            # carry identical risk. This tilts size toward conviction while holding total gross
            # constant, so any gain comes from allocation rather than from quietly adding leverage.
            # THE BASKET IS SIZED LIKE LIVE'S, NOT LIKE THE FREE SLOTS (2026-08-14).
            #
            # This used to be `cands[:free]`, and then neutrality was judged on those few. When two
            # slots are open and the top two candidates are the same side -- which is the normal case,
            # because funding extremes cluster -- the basket has no counterpart and the whole thing is
            # discarded. The book then decays and frees more slots, which makes the next basket just
            # as unbalanced. That feedback, not the candidate supply, is what pinned the simulated
            # book near 6 while live held 16: the universe now offers a MEDIAN OF 35 qualifying
            # candidates per rebalance (62 over the last 30 days), so scarcity stopped being the
            # explanation once the funding cache was completed.
            #
            # Live truncates to MaxConcurrent and balances THAT basket -- SizePortfolio re-forms the
            # full 16 every cycle and the executor opens whichever are not already held. So the
            # basket is formed at full size, balanced, and only then trimmed to what fits.
            basket = cands[:max_concurrent]
            # NEUTRALITY PER REBALANCE BASKET (2026-08-14), matching EdgeLibrary.SizePortfolio's
            # "MARKET-NEUTRALITY (2026-08-05)" block. THIS is what made the simulated book 1.3
            # positions against the 16 live holds.
            #
            # Live balances the ranked basket of ONE rebalance: it sorts by |signal|, trims the
            # heavier side by dropping the weakest, and drops the basket entirely if a side has no
            # counterpart ("an unhedged basket is not the tested strategy"). Each basket is neutral
            # on its own, so a book of six overlapping baskets is neutral by construction.
            #
            # This file used to require the ACCUMULATED book to stay neutral after every single
            # entry. Tilt compounds across baskets, so it refused 13,260 qualifying candidates and
            # simulated a strategy nobody trades.
            #
            # CORRECTED AGAIN 2026-08-14: live does NOT drop positions for neutrality. It has two
            # steps, and only the first is a drop.
            #
            #   1. drop the WHOLE basket if one side has no counterpart at all
            #      ("an unhedged basket is not the tested strategy")
            #   2. DOLLAR-BALANCE: shrink the heavy side's NOTIONAL until the limit is met, keeping
            #      every candidate. EdgeLibrary.SizePortfolio, "DOLLAR-BALANCE THE TWO SIDES".
            #
            # Reading only step 1 and implementing step 2 as a drop reproduced a bug live had already
            # fixed. That code says so in as many words: trimming to equal counts "turned 12 routed
            # candidates into 2 positions on the very first live cycle, discarding 10 real signals and
            # destroying the within-side diversification that the tested strategy relies on. Same net
            # exposure, very different strategy."
            #
            # Measured cost of the drop version: 20,134 refused entries and an average book of 6.6
            # against the live 16. Verified against the live sizer's own output, which is the check
            # that should have been made first -- the 2026-08-14 decision state holds 12 shorts at
            # $8.65 and 4 longs at $17.30. Exactly double on the light side, nothing dropped, net at
            # the 20% limit.
            side_scale = {1: 1.0, -1: 1.0}
            if net_limit_pct > 0.0 and basket:
                k = net_limit_pct / 100.0
                longs = [c for c in basket if c[2] > 0]
                shorts = [c for c in basket if c[2] < 0]
                if not longs or not shorts:
                    blocked_net += len(basket)
                    basket = []
                else:
                    # Equal sizes within a basket, so notional per side is proportional to count.
                    heavy_side = 1 if len(longs) > len(shorts) else -1
                    heavy_n = max(len(longs), len(shorts))
                    light_n = min(len(longs), len(shorts))
                    if abs(heavy_n - light_n) > k * (heavy_n + light_n):
                        # Solve |H - L| / (H + L) = k for H with L fixed: H = L(1+k)/(1-k).
                        allowed = heavy_n * 1.0 if k >= 1.0 else light_n * (1.0 + k) / (1.0 - k)
                        side_scale[heavy_side] = min(1.0, allowed / heavy_n)
            # Only now trim to what the open slots can actually take.
            chosen = basket[:free]

            # THE GROSS CEILING IS ENFORCED BY SCALING, NOT BY REFUSAL (2026-08-20, opt-in via
            # gross_by_scaling). The block further down reads "Same skip-don't-scale semantics as the
            # live SizePortfolio". SizePortfolio does the opposite, and the line is unambiguous:
            #
            #     decimal grossCap = capitalUsd * cfg.MaxGrossExposurePct / 100m;
            #     decimal scale = (gross > grossCap && gross > 0m) ? grossCap / gross : 1m;
            #
            # -- a UNIFORM scale over every target in the book. This is the identical bug shape that
            # starved the simulated book to 1.3 positions on the NET limit, fixed there 2026-08-14 and
            # left standing here on the GROSS one.
            #
            # It is not cosmetic, and it does not cancel out. Refusal keeps the highest-|signal| names
            # at FULL size and drops the tail; scaling keeps the WHOLE book at reduced size. The two
            # agree while the ceiling is slack and diverge exactly where the slot question lives:
            # at 16 slots live requests 16 x 6% = 96% against an 85% ceiling and scales by 0.885
            # (per-position 5.31% -- the live book's big mode is $15.4-16.5 against 5.31% of $296.70
            # = $15.76, so this is confirmed against the account, not inferred). At 24 slots it
            # requests 144% and scales by 0.590. Refusal instead drops roughly ten of those
            # twenty-four and sizes the survivors at full 6%.
            #
            # So the old path modelled raising slots as ADDING capital to the best names. The live
            # system SPREADS the same capital over more names. Those are different strategies, and the
            # slot sweep measured the one nobody is running.
            # CORRECTED 2026-08-21 (second pass): the live scale is a CONSTANT, not a headroom fill.
            #
            # The first version squeezed new entries into whatever gross was left after the open book:
            # `(ceiling - longN - shortN) / (per_pos * len(chosen))`. SizePortfolio does not do that.
            # Its `gross` is the sum of targets over `ranked` -- the top MaxConcurrent ROUTED candidates,
            # which is the intended BOOK -- and existing open positions are not in it:
            #
            #     decimal grossCap = capitalUsd * cfg.MaxGrossExposurePct / 100m;
            #     decimal scale = (gross > grossCap && gross > 0m) ? grossCap / gross : 1m;
            #
            # The routed set is hundreds of symbols every cycle, so `ranked` is MaxConcurrent essentially
            # always and the scale reduces to grossCap / (risk_pct * max_concurrent) -- the same number
            # every cycle. Checked against the account, which is what settles it: at 16 slots
            # 85/(6*16) = 0.885, so 5.31% of $296.70 = $15.76 against an observed big mode of $15.4-16.5;
            # at 24 slots 85/(6*24) = 0.590, so 3.54% = $10.30 against positions that came in at
            # $10.3-10.4 the hour after the change shipped. Both match; the headroom version matches
            # neither.
            gross_scale = 1.0
            if gross_by_scaling and max_gross_pct > 0.0 and chosen and max_concurrent > 0:
                requested_pct = risk_pct * max_concurrent
                if requested_pct > max_gross_pct:
                    gross_scale = max_gross_pct / requested_pct

            # BOOK-LEVEL NEUTRALITY (2026-08-15, opt-in via book_neutral).
            #
            # Everything above balances the BASKET. Nothing balances the BOOK, and the two are not the
            # same once baskets from six rebalances overlap and exit asymmetrically. Measured on this
            # model at the live settings: the book's |net| averages 28.8% of gross against a declared
            # 20% limit, sits outside it 35.7% of the time and reaches 100% -- fully directional -- at
            # the extreme. Live was observed at -32.6%, i.e. exactly where the model says it should be.
            # So live is running what was tested; what was tested simply is not book-neutral.
            #
            # THAT LAST SENTENCE RESTED ON ONE SPOT READING, AND 46 DO NOT SUPPORT IT (2026-08-20).
            # `live_book_neutrality.py` reconstructs the live book from the ledger's own open
            # intervals -- 46 eight-hourly samples over 15.5 days -- and the account lands BETWEEN the
            # two modes on every central statistic:
            #
            #     live         mean 30.1%  median 23.4%  outside 20%: 50.0%  fully directional  0.0%
            #     basket-only  mean 34.6%  median 26.9%               58.4%                     9.6%
            #     book_neutral mean 28.1%  median 18.0%               45.2%                    10.3%
            #
            # So the default is not vindicated, and it is not refuted either -- 46 samples cannot
            # separate the two, and this comment should stop being read as though they had. The one
            # statistic that DOES discriminate goes against BOTH: the account has not been fully
            # directional once, where the models run 9.6-10.3% over full history and 23.1% in
            # book-neutral mode on recent windows. At 23.1% observing zero has probability ~6e-6, so
            # the account refuses that configuration; at 9.6% it is ~1%, which is only marginal.
            #
            # Settled whichever mode is right: the live book runs near 30% net against a declared 20%
            # limit and sits outside it half the time. The configured limit is not what the account
            # achieves.
            #
            # Tightening the BASKET limit does not fix it (10% makes the book breach MORE often, 72.4%,
            # because the same drift is measured against a tighter line). Only a constraint that sees
            # the open book can.
            #
            # The scale solves |(L+fl) - (S+s)| = k(L+fl+S+s) for f, the fraction of the offending
            # side's new notional that still fits, clamped to [0,1]. Scaling, not rejection -- rejection
            # is what starved the simulated book to 1.3 positions and modelled a strategy nobody trades.
            if book_neutral and chosen and net_limit_pct > 0.0:
                k = net_limit_pct / 100.0
                l_new = sum(per_pos for (_, _, sd, _) in chosen if sd > 0)
                s_new = sum(per_pos for (_, _, sd, _) in chosen if sd < 0)
                D = (longN + l_new) - (shortN + s_new)
                G = longN + l_new + shortN + s_new
                if G > 0 and abs(D) > k * G:
                    if D > 0 and l_new > 0:
                        f = (k * (longN + shortN + s_new) - longN + shortN + s_new) / (l_new * (1 - k))
                        side_scale[1] *= max(0.0, min(1.0, f))
                    elif D < 0 and s_new > 0:
                        f = (k * (longN + shortN + l_new) - shortN + longN + l_new) / (s_new * (1 - k))
                        side_scale[-1] *= max(0.0, min(1.0, f))
            if conviction_weight and chosen:
                strengths = [c[0] for c in chosen]
                tot_s = sum(strengths) or 1.0
                weights = [s_ / tot_s * len(chosen) for s_ in strengths]
                # Clamp so one screaming signal cannot become the whole book.
                weights = [max(0.5, min(2.0, w)) for w in weights]
                norm = sum(weights) / len(weights)
                weights = [w / norm for w in weights]
            else:
                weights = [1.0] * len(chosen)

            for (_, sym, side, net_bps, reason), wgt in zip(chosen, weights):
                # keep the whole book inside the net-exposure limit, exactly as the live sizer does
                projL = longN + (per_pos if side > 0 else 0.0)
                projS = shortN + (per_pos if side < 0 else 0.0)
                gross = projL + projS
                # side_scale carries the basket's dollar-balancing: the heavy side is shrunk, never
                # dropped. 1.0 on both sides when the basket was already inside the limit.
                size = per_pos * wgt * side_scale[1 if side > 0 else -1] * gross_scale
                # NEUTRALITY BY SIZING, not by rejection (2026-08-14). This block used to `continue`
                # whenever a candidate would tilt the book past net_limit_pct. Funding extremes
                # cluster on one side, so at the live 20% limit it dropped 13,260 qualifying
                # candidates and the simulated book averaged 1.3 positions against the 16 the live
                # account actually holds -- every account-level figure this file produced described
                # a one-or-two position book. The live sizer reaches the same neutrality by sizing,
                # so the model was wrong, not the limit.
                #
                # With D = longN - shortN and G = longN + shortN, admitting s on the long side needs
                # |D + s| <= k(G + s), i.e. s <= (kG - D) / (1 - k); mirror-image on the short side.
                # Shrink to that allowance instead of refusing. Only refuse when the allowance is
                # below what the exchange would accept anyway.
                # Neutrality is now enforced on the basket above, exactly as the live sizer does.
                # The per-entry allowance that used to sit here was the defect, not the safeguard.
                # GROSS EXPOSURE CEILING (2026-08-14). The live sizer enforces
                # risk.maxGrossExposurePct and this simulator did not model it AT ALL -- only the NET
                # limit above. That gap produced a wrong recommendation on real money the same day:
                # a risk_pct sweep was read as "6% -> 10% buys +67% income", but live was already
                # pinned at its 85% gross ceiling at 6%, so the change moved almost nothing. Every
                # bench row above roughly 5.3% risk at 16 slots described a book the live system
                # would refuse to hold.
                #
                # Same skip-don't-scale semantics as the live SizePortfolio: fill slots until the
                # next one would breach, then leave the rest unfilled.
                if (not gross_by_scaling) and max_gross_pct > 0.0                         and (longN + shortN + size) > equity * max_gross_pct / 100.0:
                    blocked_gross += 1
                    continue
                # CAPACITY CEILING (2026-08-13). Capacity was computed on every run and never
                # applied to size -- `cap` only picked the tier. Sizing therefore had a FLOOR
                # (min_notional) and no ceiling, so the simulator placed any notional at a fixed
                # bps cost: it modelled capital as free, and would have answered "there is no
                # ceiling" to the one question Capacity exists to ask. At the live $290 nothing
                # binds -- 2% of a DEEP symbol's ADV is millions against a $17 position -- which
                # is exactly why it stayed invisible until an account-size sweep asked.
                #
                # Same 2%-of-ADV convention the live sizer uses (maxAdvFractionPct=2.0). This is
                # the only size-dependent constraint that rests on a measurement; per-order market
                # impact is deliberately NOT modelled here, because no calibration for it exists
                # and inventing an impact curve would replace one unfounded answer with another.
                # So these results are an UPPER bound on capacity: real degradation starts sooner.
                ceiling = cap.max_notional(sym)
                if ceiling > 0.0:
                    if ceiling < min_notional:
                        blocked_capacity += 1
                        continue
                    if size > ceiling:
                        capped_notional_usd += size - ceiling
                        capped_entries += 1
                        size = ceiling
                # THE FLOOR HAS TO BE CHECKED ON THE SIZE ACTUALLY PLACED (2026-08-20).
                #
                # The min_notional guard 180 lines up tests `per_pos` -- the size BEFORE the basket's
                # side-balancing scales the heavy side down, before conviction weighting, before the
                # gross scale and before the capacity ceiling. Every one of those shrinks the number
                # that would actually be sent to the exchange, and the smallest observed size/equity
                # ratio at the live settings is 0.0060, not 0.0600: a tenth of what the guard tested.
                #
                # Measured before the fix: 2,107 of 6,921 entries at the live configuration were placed
                # BELOW the $5 exchange floor while `blocked_min_notional` reported 0. That counter is
                # quoted in measured-surface.md as evidence the floor never binds -- for the slot
                # decision specifically, where raising slots shrinks every position. The reassurance
                # was an artefact of testing the wrong variable.
                #
                # It is the neutrality mechanism that produces them, not a bug: reaching the net limit
                # by scaling means the light side keeps full size and the heavy side is shrunk, so a
                # neutral book always has a small mode. The live account shows exactly this -- four
                # positions at ~$6 (all SHORT) against twelve at ~$15.5. Those are real and placeable
                # at 16 slots; scaled again for 24 they would not be.
                # CORRECTED THE SAME DAY (2026-08-20): THE LIVE PATH CLAMPS UP, IT DOES NOT REFUSE.
                #
                # This block first refused any entry under the floor, on the strength of
                # ExecutionIntent.cs:45 ("below minNotional" -> Valid=false). That line is real, but the
                # EdgeLibrary entry path never reaches it, because it raises the size first:
                #
                #     if (lot.MinNotional > 0m && lot.MinNotional > targetNotional)
                #         targetNotional = lot.MinNotional;
                #     qty = CeilToStep(targetNotional / px, lot.StepSize);
                #
                # Confirmed against the account rather than argued: the live book's smallest position is
                # ONGUSDT at $5.0046 -- 62 units at 0.08072, which is exactly a $5.00 target rounded up
                # to the lot step. Not a coincidence, a clamp.
                #
                # So refusing was ITSELF a mismatch with the live sizer, the same shape as the one this
                # file's gross-ceiling comment made ("same skip-don't-scale semantics as the live
                # SizePortfolio", when SizePortfolio scales). One wrong model replaced by another is not
                # progress, and the earlier version of this block produced a headline -- "the book is
                # fully directional 43.8% of the time" -- that described neither the old engine nor the
                # account.
                #
                # What the clamp actually costs is precision, not participation. Neutrality scales the
                # HEAVY side down, so the clamped positions are the heavy side, and raising them back to
                # the floor leaves the book slightly MORE tilted the heavy way than the limit intends.
                # clamped_to_floor counts how often that happens; it is the honest measure of how much
                # of the neutrality mechanism this account size can actually express.
                if size < min_notional:
                    clamped_to_floor += 1
                    clamped_excess_usd += min_notional - size
                    size = min_notional
                open_pos.append({'symbol': sym, 'side': side, 'entry_t': t0,
                                 'exit_t': t0 + hold_ms, 'notional': size, 'net_bps': net_bps,
                                 'reason': reason})
                if side > 0:
                    longN += size
                else:
                    shortN += size

        # THE BOOK COUNTER MUST SAMPLE EVERY PERIOD, AFTER THE ENTRIES (2026-08-20).
        #
        # `open_samples` was appended inside the candidate branch, which two things spoiled at once:
        # it only ran in periods that produced candidates (1,693 of 3,066 at the live settings), and
        # it recorded the book BEFORE that period's own entries joined it. The reported 7.43 average
        # against a live book of 16 was therefore partly a property of the counter. Time-weighted over
        # every period the same run holds about 13.5.
        #
        # This matters beyond tidiness: "the bench simulates a book a twelfth the size of the live
        # one" was the headline finding of 2026-08-14 and the reason portfolio_sim was rewritten. Part
        # of the gap it was chasing was in the instrument reading the book, not in the book.
        open_samples.append(len(open_pos))
        curve.append((t0, equity))
        if equity > peak:
            peak = equity
            if dd_start is not None:
                longest_dd_days = max(longest_dd_days, (t0 - dd_start) / 86400000.0)
                dd_start = None
        else:
            if dd_start is None:
                dd_start = t0
            dd = (peak - equity) / peak * 100.0
            max_dd = max(max_dd, dd)

    if len(curve) < 10:
        return None

    eq = [e for _, e in curve]
    rets = [(eq[i] / eq[i - 1] - 1.0) for i in range(1, len(eq)) if eq[i - 1] > 0]
    years = (curve[-1][0] - curve[0][0]) / (365.25 * 86400000.0)
    cagr = ((eq[-1] / eq[0]) ** (1 / years) - 1) * 100 if years > 0 and eq[-1] > 0 else -100.0
    sd = statistics.stdev(rets) if len(rets) > 1 else 0.0
    sharpe = (statistics.mean(rets) / sd * math.sqrt(3 * 365)) if sd > 0 else 0.0

    by_month = defaultdict(list)
    for (t, _), r in zip(curve[1:], rets):
        dt = datetime.fromtimestamp(t / 1000, timezone.utc)
        by_month[f'{dt.year}-{dt.month:02d}'].append(r)
    monthly = {}
    for m, v in sorted(by_month.items()):
        acc = 1.0
        for x in v:
            acc *= (1 + x)
        monthly[m] = (acc - 1) * 100

    # SILENT IS THE ENEMY. A caller that never reads `starved_from` must still be told, because the
    # numbers it is about to print are arithmetically valid and factually meaningless.
    if starved_from is not None:
        _t = datetime.fromtimestamp(starved_from / 1000, timezone.utc).strftime('%Y-%m-%d')
        print('  *** ACCOUNT STARVED from %s: equity x risk_pct fell below the $%.2f minimum '
              'notional and never recovered. %d entries blocked; every later period is a FLAT LINE, '
              'not a measurement. Re-run with a window (since_q/until_q) or a larger start_equity '
              'before quoting anything below. ***'
              % (_t, min_notional, blocked_min_notional))
    return {
        'final': eq[-1], 'start': eq[0], 'cagr': cagr, 'sharpe': sharpe,
        'max_dd': max_dd, 'longest_dd_days': longest_dd_days,
        'monthly': monthly,
        'worst_month': min(monthly.values()) if monthly else 0.0,
        'losing_months': sum(1 for v in monthly.values() if v < 0),
        'total_months': len(monthly),
        'blocked_min_notional': blocked_min_notional,
        'clamped_to_floor': clamped_to_floor,
        'clamped_excess_usd': clamped_excess_usd,
        'capped_entries': capped_entries,
        'capped_notional_usd': capped_notional_usd,
        'blocked_capacity': blocked_capacity,
        'blocked_gross': blocked_gross,
        'blocked_net': blocked_net,
        'blocked_unpriceable': blocked_unpriceable,
        'avg_open': (sum(open_samples) / len(open_samples)) if open_samples else 0.0,
        # The book's realised net exposure, not the basket's. abs-mean and the tails are the
        # decision-relevant shape: a limit honoured on average and breached at the extremes is
        # not a limit.
        # The raw series, not just its summary. Whether the tilt COSTS anything is a question
        # about when it happens relative to the equity curve, and no aggregate can answer it.
        'book_net_series': book_net_samples,
        'book_net_abs_mean': (sum(abs(x) for x in book_net_samples) / len(book_net_samples)) if book_net_samples else 0.0,
        'book_net_p95_abs': (sorted(abs(x) for x in book_net_samples)[int(0.95 * len(book_net_samples))] if book_net_samples else 0.0),
        'book_net_max_abs': (max((abs(x) for x in book_net_samples), default=0.0)),
        'book_net_breach_pct': (100.0 * sum(1 for x in book_net_samples if abs(x) > net_limit_pct) / len(book_net_samples)) if book_net_samples else 0.0,
        'max_open': max(open_samples) if open_samples else 0,
        'max_gross_pct': max_gross_pct,
        'start_equity': start_equity,
        'min_notional': min_notional,
        # The raw equity curve and its period returns. Summary statistics cannot answer the only
        # question that matters when judging a SECOND edge -- whether its account curve is correlated
        # with the first one's. Two strategies can post identical CAGR and Sharpe and be the same
        # trade; only the return series shows that.
        'curve': curve,
        'rets': rets,
        # QUARTERS BELONG IN THE ENGINE (2026-08-15). This project's standing rule is that a headline
        # surviving every aggregate check can still die on decomposition -- it has killed the regime
        # gates, book depth, order flow and a threshold setting. Yet every caller that wanted quarters
        # rebuilt the same loop over `curve` by hand; three separate copies of it were written in one
        # day. A check that mandatory should not be something each script re-implements, because the
        # copy that gets it subtly wrong is the one nobody notices.
        'quarters': _quarters_from_curve(curve),
        'taken': taken,
        # THE ACCOUNT CAN GO BROKE AND THE RESULT STILL LOOKS LIKE A RESULT (2026-08-27).
        #
        # `starved_from` is the moment equity fell so far that `equity * risk_pct` no longer clears
        # the exchange's minimum notional, after which nothing can be entered and every remaining
        # quarter prints exactly +0.0%. The summary statistics do not say so: CAGR, Sharpe, maxDD and
        # the quarter table are all computed happily over a flat line.
        #
        # This became a live hazard the day the caches were backfilled to 2020Q1. On the extended
        # history a bare simulate() at the live configuration falls from $290 to $80.98 by 2021Q4 --
        # 5.31% of that is $4.30 against a $5 floor -- and 83,208 entries are blocked. Reading the
        # resulting table naively says the edge stopped working in 2022. It says the simulator ran
        # out of money in 2021, and the two are not remotely the same claim.
        #
        # Every caller that sweeps without a `since_q` is now exposed to this, so it is reported as a
        # field AND printed, rather than left for each script to rediscover.
        'starved_from': starved_from,
        'starved_pct_of_window': (100.0 * blocked_min_notional
                                  / max(1, blocked_min_notional + len(taken))),
    }


if __name__ == '__main__':
    print('=== ACCOUNT-LEVEL SIM of the LIVE structure (12 slots, 48h holds, neutral 20%) ===')
    for label, kwargs in [
        ('full history', {}),
        ('post-spike only', {'since_q': '2025Q4'}),
        ('stop 800 (tighter)', {'stop': 800.0}),
        ('6 slots (half size)', {'max_concurrent': 6}),
        ('risk 1.5% per pos', {'risk_pct': 1.5}),
    ]:
        r = simulate(**kwargs)
        if not r:
            print(f'{label}: insufficient data')
            continue
        print(f"\n-- {label} --")
        print(f"   CAGR {r['cagr']:+8.1f}%   Sharpe {r['sharpe']:5.2f}   "
              f"maxDD {r['max_dd']:5.1f}%   longest DD {r['longest_dd_days']:.0f}d")
        print(f"   worst month {r['worst_month']:+6.1f}%   losing months {r['losing_months']}/{r['total_months']}")
