"""Compare what the LIVE account actually did against what the bench predicted it would do.

WHY THIS EXISTS
---------------
Three discrepancies between model and implementation were found on 2026-08-06 -- all of them by hand,
all of them only because someone happened to look: a stop realising 1619 bps against a 1600 bps stop,
a journal holding 380 records while the engine counted 375, and a config file that had not been valid
JSON for a day. Nothing would have surfaced any of them on its own. Manual inspection does not scale
and does not run while you sleep.

This closes that loop: it reads the real closed-trade journal, keeps only trades attributable to the
edge under test, and checks them against the criteria frozen in acceptance_criteria.json before the
sample existed. It reports DIVERGENCE, not performance -- "are we doing what we modelled" is a
different and far more answerable question than "are we making money".

Run:  python live_vs_bench.py [--json]
"""
from __future__ import annotations

import json
import math
import os
import re
import statistics
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone

APEX = r'C:\APEX'
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
STATE = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'edge_library_execution_state.json')
CRITERIA = os.path.join(APEX, 'storage', 'research', 'acceptance_criteria.json')

# The window every model-side figure on this page is computed over. Matches verify_candidate.py
# and edge_engine, so a daily number and a gate verdict describe the same history.
MODEL_SINCE_Q = '2023Q4'

STOP_RATE_CACHE = os.path.join(APEX, 'storage', 'research', 'model_stop_rate_at_live_config.json')


def model_stop_rate_at_live_config(verbose=False):
    """What the model expects the stop rate to be AT THE CONFIGURATION THE ACCOUNT ACTUALLY RUNS.

    WHY THIS EXISTS AND WHY IT IS NOT THE FROZEN BAND. `acceptance_criteria.json` predicts 14.78%,
    derived 2026-08-07 at `max_concurrent=12` on tier DEEP. The account has run **16 slots with no
    liquidity floor** since 2026-08-12, and the criteria file's own provenance block records that the
    two tiers differ (DEEP 15.17% vs FULL 13.95%). So `stop_rate` has been reading FAIL_HIGH against a
    prediction for a configuration nobody is trading, and there was no number on the page that could
    say how much of the failure is that.

    The frozen bands are NOT re-derived and must never be. Pre-registration is the entire mechanism of
    a burn-in, and refitting a band to the sample it judges destroys it -- the criteria file says so
    itself. This is a SEPARATE, separately-labelled figure, and the daily page prints it next to the
    verdict rather than instead of it. A permanently red check that nobody can attribute stops being
    read, which is how a gate quietly stops gating.

    Cached because it costs a full portfolio simulation. The key is every input that can move the
    answer -- the live configuration, the cost model, and the funding cache's shape -- so a config
    change or a recalibration recomputes it and a plain daily run does not. Same discipline as
    `edge_engine._matrix_cache_key`, which had to learn it the hard way.
    """
    import json as _json
    # Imported here rather than at module scope on purpose: this file is run by a scheduled daily job
    # and everything above it works without the research engine loaded. A heavyweight import at the
    # top would make the whole page fail to render because one supplementary figure could not be
    # computed -- the opposite of the priority.
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    try:
        from bench import Bench, CostModel, FUNDING_DIR
    except ImportError as exc:
        return {'available': False, 'why': 'bench not importable: %s' % exc}
    try:
        cfg = Bench.live_params()
        CostModel.load_calibration(stop_bps=cfg.get('stop', 1600.0), verbose=False)
        names = [f for f in os.listdir(FUNDING_DIR) if f.endswith('.csv')]
        newest = max((os.path.getmtime(os.path.join(FUNDING_DIR, f)) for f in names), default=0.0)
        key = {'cfg': cfg, 'n_funding': len(names), 'newest': round(newest, 3),
               'slip': CostModel.STOP_SLIPPAGE_BPS, 'since_q': MODEL_SINCE_Q}
    except Exception as exc:
        return {'available': False, 'why': 'could not build the cache key: %s' % exc}

    try:
        with open(STOP_RATE_CACHE, encoding='utf-8') as f:
            blob = _json.load(f)
        if blob.get('key') == key:
            return blob['value']
    except (OSError, ValueError, KeyError):
        pass

    try:
        from portfolio_sim import simulate
        r = simulate(since_q=MODEL_SINCE_Q, **cfg)
        taken = [t for t in (r.get('taken') or []) if t.get('reason')]
        if not taken:
            return {'available': False, 'why': 'the simulation took no trades'}
        value = {'available': True,
                 'stop_rate': round(sum(1 for t in taken if t['reason'] == 'stop') / len(taken), 4),
                 'n': len(taken), 'config': cfg, 'since_q': MODEL_SINCE_Q,
                 'stop_slippage_bps': CostModel.STOP_SLIPPAGE_BPS}
    except Exception as exc:
        return {'available': False, 'why': 'simulation failed: %s' % exc}

    try:
        os.makedirs(os.path.dirname(STOP_RATE_CACHE), exist_ok=True)
        tmp = STOP_RATE_CACHE + '.tmp'
        with open(tmp, 'w', encoding='utf-8') as f:
            _json.dump({'key': key, 'value': value}, f, indent=1)
        os.replace(tmp, STOP_RATE_CACHE)
    except OSError:
        pass          # a failed cache write must never break the run that computed the real number
    return value



REPORT = os.path.join(APEX, 'storage', 'research', 'live_vs_bench_report.json')

EDGE = 'funding_momentum_neutral'

# Parameters freeze into a position at entry, so a config change leaves live positions running the
# old rules. Those must not be scored against criteria derived at the new ones. Since 2026-08-06 the
# journal carries holdIntervals and stopBps, so a trade is excluded when its own recorded
# configuration differs from the one the criteria were derived at -- by measurement, not by a
# hardcoded list of three symbol names, which is what this was before the field existed.
#
# Records written before the field exists carry 0. They are NOT assumed to match: 0 means unknown,
# and unknown configuration cannot be scored against a specific one.
def config_of(row):
    return (int(row.get('holdIntervals') or 0), float(row.get('stopBps') or 0))


def config_matches(row, want_hold, want_stop) -> bool:
    hold, stop = config_of(row)
    if hold == 0 and stop == 0:
        return False            # unknown configuration -- not scorable
    return hold == int(want_hold) and abs(stop - float(want_stop)) < 0.5


# The journal was created 2026-07-29, six days after go-live, so a fixed number of closes predate it
# and can never be attributed. That baseline gap is expected and is NOT an alert; what must never
# happen is the gap GROWING, which would mean records are being lost now.
BASELINE_UNEXPLAINED_GAP = -6


def load_journal():
    rows = []
    with open(JOURNAL, encoding='utf-8-sig') as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                rows.append(json.loads(line))
            except Exception:
                pass
    return rows


def config_drift(state, want_hold, want_stop):
    """Open positions still running a configuration the edge no longer uses.

    Parameters freeze into a position at ENTRY. A config change therefore does not touch anything
    already open -- those keep running the withdrawn rules until they expire or stop. Found live on
    2026-08-06: three positions were still holding 96h after the edge had been tightened to 48h, a
    hold length the bench measures at -0.0% CAGR against +13.8% for the replacement.

    Nothing surfaced that. It was noticed by reading a position dump by hand, and it would have been
    invisible again the next time a parameter moved. This makes it a reported number.

    Reported, deliberately NOT auto-corrected: force-closing a live position is a real-money action
    with a real cost, and the right response depends on how far the drifted config is from the new
    one. The point is to know, not to react automatically.
    """
    drifted = []
    for p in state.get('open', []):
        hold = int(p.get('holdIntervals') or 0)
        stop = float(p.get('stopBps') or 0)
        if hold != int(want_hold) or abs(stop - float(want_stop)) >= 0.5:
            drifted.append({
                'symbol': p.get('symbol'),
                'side': p.get('side'),
                'edgeName': p.get('edgeName') or '(none)',
                'holdIntervals': hold,
                'stopBps': stop,
                'entryMs': p.get('entryMs'),
                'notional': float(p.get('notional') or 0),
            })
    return drifted


BALANCE = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'balance_debug.txt')


def exchange_truth():
    """USDT margin balance and unrealised PnL as the EXCHANGE reports them.

    This is the only number in the system that cannot be produced by the system. Everything else --
    closedCount, realized, the journal -- is APEX describing itself, and two internal counters
    agreeing proves only that they share an assumption.
    """
    if not os.path.exists(BALANCE):
        return None
    for line in open(BALANCE, encoding='utf-8-sig'):
        if not line.startswith('USDT:'):
            continue
        out = {}
        for part in line.split('|'):
            if '=' not in part:
                continue
            k, v = part.split('=', 1)
            k = k.split(':')[-1].strip()
            try:
                out[k] = float(v.strip())
            except ValueError:
                pass
        if 'MarginBalance' in out:
            return out
    return None


BNB_HISTORY = os.path.join(APEX, 'storage', 'research', 'bnb_balance_history.jsonl')


def bnb_fuel(now_utc):
    """Track the BNB balance that silently pays this account's trading fees.

    WHY THIS EXISTS (2026-08-13). income-report measured that USDT commission is ~0 because the BNB
    fee discount is on: fees leave the BNB balance, not the USDT one. Nothing in the system watched
    that balance. When it empties, fees switch to USDT at the undiscounted rate -- the cost structure
    changes materially and NOTHING would have said so, because every surface that reports "fees"
    reads USDT.

    It also refuses to guess the runway. Two back-of-envelope estimates from the same day disagreed
    ~15x (11.5k closes vs 44 days) because one counted only CLOSED trades while entries on still-open
    positions also pay commission. So this appends observations and derives the burn from the
    RECORDED history instead -- no rate is reported until there is enough spread in time to mean
    anything.
    """
    if not os.path.exists(BALANCE):
        return {'available': False, 'note': 'balance_debug.txt not readable'}
    bal = None
    for line in open(BALANCE, encoding='utf-8-sig'):
        if not line.startswith('BNB:'):
            continue
        for part in line.split('|'):
            if '=' not in part:
                continue
            k, v = part.split('=', 1)
            if k.split(':')[-1].strip() == 'MarginBalance':
                try:
                    bal = float(v.strip())
                except ValueError:
                    pass
    if bal is None:
        return {'available': False, 'note': 'no BNB line in balance_debug.txt'}

    hist = []
    if os.path.exists(BNB_HISTORY):
        for line in open(BNB_HISTORY, encoding='utf-8-sig'):
            line = line.strip()
            if line:
                try:
                    hist.append(json.loads(line))
                except Exception:
                    pass
    stamp = now_utc.isoformat()
    try:
        os.makedirs(os.path.dirname(BNB_HISTORY), exist_ok=True)
        with open(BNB_HISTORY, 'a', encoding='utf-8') as f:
            f.write(json.dumps({'utc': stamp, 'bnb': bal}) + '\n')
    except Exception:
        pass

    out = {'available': True, 'bnb': bal, 'observations': len(hist) + 1}
    usable = [h for h in hist if h.get('bnb') and h.get('utc')]
    if len(usable) >= 2:
        first = min(usable, key=lambda h: h['utc'])
        span_h = (now_utc - datetime.fromisoformat(first['utc'])).total_seconds() / 3600.0
        burned = first['bnb'] - bal
        # Require both a real time span and a real decline before quoting any rate: over a short
        # window the change is dominated by whether a fee happened to land, not by the trend.
        if span_h >= 24.0 and burned > 0:
            per_day = burned / span_h * 24.0
            out['burn_bnb_per_day'] = per_day
            out['days_remaining'] = bal / per_day if per_day > 0 else None
            out['span_hours'] = span_h
        else:
            out['note'] = ('history spans %.1fh (burn %.8f) -- need >=24h and a net decline before a '
                           'rate means anything' % (span_h, burned))
    else:
        out['note'] = 'first observations recorded; a burn rate needs history this run is now building'
    return out


def reconcile_against_exchange(state):
    """Internal realised equity vs the exchange's, and the per-trade size of any gap.

    WHY THIS MATTERS MORE THAN IT LOOKS. EdgeLedger.RealizedUsd does not observe a fill, it COMPUTES
    an outcome:

        priceBps = stopped ? -p.StopBps : PriceBps(p, currentPrice)
        return p.Notional * (grossBps - costBps) / 10000

    A stopped position is booked at exactly its CONFIGURED stop width, and costs are a constant. So
    `realized` is a model of what should have happened, carrying the model's assumptions: no stop
    slippage, fees exactly as configured, carry exactly as accrued. The exchange balance carries what
    did happen. Comparing them is the only way to price those assumptions, and it is the one check
    the system cannot pass by being internally consistent.
    """
    ex = exchange_truth()
    if ex is None:
        return {'available': False, 'note': 'balance_debug.txt not readable'}

    capital0 = float(state.get('capital0') or 0)
    realized = float(state.get('realized') or 0)
    closed = int(state.get('closedCount') or 0)

    internal = capital0 + realized                      # equity excluding open positions
    exchange = ex['MarginBalance'] - ex.get('UnrealizedPnl', 0.0)
    gap = internal - exchange
    open_notional = sum(float(p.get('notional') or 0) for p in state.get('open', []))

    return {
        'available': True,
        'internal_realized_equity': round(internal, 4),
        'exchange_realized_equity': round(exchange, 4),
        'gap_usd': round(gap, 4),
        'gap_per_closed_trade_usd': round(gap / closed, 5) if closed else None,
        'gap_bps_per_trade_at_typical_notional': (
            round(gap / closed / (open_notional / max(1, len(state.get('open', [])))) * 10000, 1)
            if closed and open_notional else None),
        'exchange': {k: round(v, 4) for k, v in ex.items()},
        'meaning': 'POSITIVE gap = the internal ledger claims MORE than the exchange holds, i.e. '
                   'realized PnL is optimistic. RealizedUsd books a stop at exactly its configured '
                   'width and costs at a constant, so unmodelled slippage and fee drift land here.',
    }


LATCH = os.path.join(APEX, 'storage', 'risk_monitor',
                     'circuit_breaker_state_live_edgelib_mainnet.json')
def _breaker_threshold_pct(default=15.0):
    """Read the halt threshold from the SHIPPED CONFIG, never a copy of it.

    This was hardcoded at 15.0, and on 2026-08-07 the config moved to 30 -- so the daily report would
    have kept printing a halt level and headroom that no longer existed, confidently and wrongly.
    That is the same duplicated-constant drift this file exists to catch elsewhere; it had it too.
    """
    path = os.path.join(APEX, 'product', 'configuration', 'defaults', 'edge_library.json')
    try:
        cfg = json.load(open(path, encoding='utf-8-sig'))
        return float(cfg['circuitBreaker']['maxDrawdownPct'])
    except Exception:
        return default


MAX_DRAWDOWN_PCT = _breaker_threshold_pct()


def circuit_breaker_state():
    """The REAL latch file the live loop reads, not a synthetic one.

    The breaker's logic, its persistence and its gate are all covered by behavioural tests now. What
    no test can see is the state of the actual file in production: whether the high-water mark is
    sane, how far the account is from tripping, and whether it has silently failed to persist.

    Two ways this has already gone wrong in this repo, both live:
      * a SHARED latch file leaked the high-water mark across capital bases -- the mainnet_paper
        track persisted HWM=$10,000, real mainnet compared its ~$311 account against that peak,
        computed a 96.88% drawdown and halted every real entry on a peak that never belonged to it.
        Fixed by scoping the path per mode; this check re-reads the mode-scoped file so a regression
        shows up as an absurd HWM rather than as silence.
      * Save() swallowed its own write failures, so the in-memory latch could say TRIPPED while the
        file said otherwise and the next restart resumed trading after a halt.
    """
    if not os.path.exists(LATCH):
        return {'available': False, 'note': 'latch file missing: ' + LATCH}
    try:
        d = json.load(open(LATCH, encoding='utf-8-sig'))
    except Exception as exc:
        # An unreadable latch defaults to "never tripped", the permissive answer. Say so loudly.
        return {'available': False, 'note': 'latch UNREADABLE (%s) -- the code that reads it falls '
                                            'back to Tripped=false' % exc}
    hwm = float(d.get('highWaterMarkUsd') or 0)
    ex = exchange_truth()
    equity = ex['MarginBalance'] if ex else None
    out = {
        'available': True,
        'tripped': bool(d.get('tripped')),
        'high_water_mark_usd': round(hwm, 2),
        'max_drawdown_pct': MAX_DRAWDOWN_PCT,
        'current_equity_usd': round(equity, 2) if equity else None,
    }
    if equity and hwm > 0:
        dd = (hwm - equity) / hwm * 100.0
        trip_at = hwm * (1 - MAX_DRAWDOWN_PCT / 100.0)
        out['drawdown_pct'] = round(dd, 2)
        out['halts_new_entries_at_usd'] = round(trip_at, 2)
        out['headroom_usd'] = round(equity - trip_at, 2)
        # A high-water mark wildly out of scale with the account is the shared-file bug returning.
        out['hwm_plausible'] = 0.2 <= (equity / hwm) <= 5.0
        if not out['hwm_plausible']:
            out['problem'] = ('high-water mark %.2f is implausible against equity %.2f -- this is the '
                              'shape of the cross-mode HWM leak that halted all real entries on '
                              '2026-07-22' % (hwm, equity))
    return out


ALERT_FILE = os.path.join(APEX, 'ALERT_live_vs_bench.txt')

# Gap growth that counts as an alert. The LEVEL includes history from before the accounting fixes;
# only GROWTH means the ledger is still drifting from the exchange today.
#
# Env-overridable so the alert PATH can be exercised end to end -- scheduler exit code and all --
# without editing thresholds into the file and forgetting to edit them back. An alerting mechanism
# that has never been observed firing is an assumption, not a control.
GAP_ALERT_USD = float(os.environ.get('APEX_GAP_ALERT_USD', 5.00))
HEADROOM_ALERT_USD = float(os.environ.get('APEX_HEADROOM_ALERT_USD', 25.00))

FILLS = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'el_fill_events.jsonl')
PLACEMENT_WINDOW_HOURS = 48
CONTROL_FAILURE_ALERT_PCT = 10.0

# Rejections the exchange issues for reasons that are OURS, not the market's. Each one is an order
# that never reached the book because of how we built it or which symbol we chose.
CONTROL_FAILURE_CODES = {
    -4411: 'symbol requires the TradFi-Perps agreement -- this account cannot trade it AT ALL, so it '
           'should be in excludeSymbols. Its appearance means the exclusion list has gone stale.',
    -1111: 'quantity precision over the asset maximum -- our step-size rounding',
    -4014: 'price not on the tick size -- our tick rounding',
    -4015: 'clientOrderId >= 36 chars -- our id builder',
    -1100: 'illegal characters in clientOrderId -- our id builder',
}
# -5022 (post-only would have crossed) is NOT in that set. It is the mechanism working: the order was
# refused because taking would have made us a taker. Counting it as a fault would alert every day and
# train the reader to ignore the file.


def placement_health(window_hours: int = PLACEMENT_WINDOW_HOURS):
    """Why entry orders are failing, split into our fault and the market's.

    THE GAP THIS CLOSES. On 2026-07-29 the signal favoured tokenized-equity perps and 918 entry
    orders were rejected in one day by an exchange permission this account does not hold. Nothing
    noticed, for a specific and repeatable reason: a failed placement costs API calls rather than
    money, so no equity check, no reconciliation and no per-trade statistic moves at all. It surfaced
    ten days later only because someone read a fill-event log by hand.

    A WINDOW, NOT A LIFETIME TOTAL. The lifetime aggregate says 52% of entry attempts failed for
    reasons in our control, which reads like an ongoing emergency and is not one -- essentially all
    of it is that single day plus a rounding bug fixed on 2026-07-24. Pooling a fixed era with a
    current one produces a number describing neither, which is the same defect this repo just built a
    guard against in calibrate_costs.py. Judge the recent window; report the lifetime figure as
    history and label it as history.
    """
    if not os.path.exists(FILLS):
        return {'available': False, 'note': 'el_fill_events.jsonl missing'}

    cutoff = (datetime.now(timezone.utc).timestamp() - window_hours * 3600) * 1000.0
    recent, lifetime = Counter(), Counter()
    recent_syms = defaultdict(set)
    n_recent = n_life = 0
    for line in open(FILLS, encoding='utf-8-sig'):
        line = line.strip()
        if not line:
            continue
        try:
            e = json.loads(line)
        except Exception:
            continue
        if 'EL_ENTRY' not in str(e.get('clientOrderId', '')):
            continue
        outcome = e.get('outcome')
        key = outcome
        if outcome == 'PLACE_FAILED':
            m = re.search(r'"code":(-?\d+)', e.get('detail') or '')
            key = int(m.group(1)) if m else 'PLACE_FAILED_NO_CODE'
        n_life += 1
        lifetime[key] += 1
        if float(e.get('placedMs') or 0) >= cutoff:
            n_recent += 1
            recent[key] += 1
            if key in CONTROL_FAILURE_CODES:
                recent_syms[key].add(e.get('symbol'))

    control = sum(v for k, v in recent.items() if k in CONTROL_FAILURE_CODES)
    filled = recent.get('FILLED', 0)
    return {
        'available': True,
        'window_hours': window_hours,
        'attempts_in_window': n_recent,
        'filled_in_window': filled,
        'fill_rate_pct': round(100.0 * filled / n_recent, 1) if n_recent else None,
        'control_failures': control,
        'control_failure_pct': round(100.0 * control / n_recent, 1) if n_recent else None,
        'control_detail': {str(k): {'n': recent[k], 'symbols': sorted(recent_syms[k])[:12],
                                    'meaning': CONTROL_FAILURE_CODES[k]}
                           for k in recent if k in CONTROL_FAILURE_CODES},
        'post_only_rejections': recent.get(-5022, 0),
        'breakdown_in_window': {str(k): v for k, v in recent.most_common()},
        'lifetime_attempts': n_life,
        'lifetime_note': 'lifetime counts include eras with since-fixed defects and are history, not '
                         'a current measurement -- judge attempts_in_window',
    }


def build_alerts(result):
    """Conditions that must reach a human, not a log file.

    The daily check has been writing a report and appending to a log since it was built, and nobody
    reads either. That was tolerable at 3% per position. It is not at 6%: the risk doubled today
    while live verification stands at 3 attributed trades of a 150 target and zero stop closes since
    the accounting fixes, so an unnoticed divergence now costs twice as much and there is no
    validated instrument to catch it. Passive monitoring is the weak link, not the absence of checks.

    So this returns real conditions, the runner exits non-zero on any of them, and an ALERT file
    lands at the repo root where it cannot be missed.
    """
    alerts = []
    i = result['integrity']
    if i['chain_breaks']:
        alerts.append('JOURNAL CHAIN BROKEN at seq %s -- the tamper-evident log no longer verifies'
                      % i['chain_breaks'][:3])
    if i['append_failures_counter'] > 0:
        alerts.append('%d closed trades FAILED to reach the journal -- per-trade stats are a lower '
                      'bound, see closed_trades_append_failures.jsonl'
                      % i['append_failures_counter'])
    if i.get('gap_grew'):
        alerts.append('journal/engine gap grew past its %d baseline -- records are being lost now'
                      % i['baseline_gap'])

    r = result.get('exchange_reconciliation') or {}
    if r.get('available') and abs(r.get('gap_usd') or 0) > GAP_ALERT_USD:
        alerts.append('ledger disagrees with the exchange by $%.2f (%.1f bps/trade) -- realized PnL '
                      'is drifting from what the account actually holds'
                      % (r['gap_usd'], r.get('gap_bps_per_trade_at_typical_notional') or 0))

    ph = result.get('placement_health') or {}
    if ph.get('available') and ph.get('attempts_in_window'):
        for code, d in (ph.get('control_detail') or {}).items():
            alerts.append('%d entry orders rejected for a reason IN OUR CONTROL (%s): %s  symbols: %s'
                          % (d['n'], code, d['meaning'], ', '.join(d['symbols']) or '?'))
        pct = ph.get('control_failure_pct') or 0
        if pct > CONTROL_FAILURE_ALERT_PCT and not ph.get('control_detail'):
            alerts.append('%.0f%% of entry attempts in the last %dh failed for reasons in our control'
                          % (pct, ph['window_hours']))

    bf = result.get('bnb_fuel') or {}
    # Fires only on a rate derived from >=24h of recorded history, never on a guess. 30 days is
    # chosen to leave room to act (top up, or accept the switch to USDT fees) rather than to be
    # dramatic -- running dry is not dangerous, it just silently makes every trade cost more.
    if bf.get('available') and bf.get('days_remaining') is not None and bf['days_remaining'] < 30:
        alerts.append('BNB fee balance runs out in ~%.0f days (%.8f left, %.8f/day) -- when it does, '
                      'fees switch to USDT at the undiscounted rate and every cost figure shifts'
                      % (bf['days_remaining'], bf['bnb'], bf['burn_bnb_per_day']))

    cb = result.get('circuit_breaker') or {}
    if cb.get('available'):
        if cb.get('tripped'):
            alerts.append('CIRCUIT BREAKER TRIPPED -- new entries are halted')
        if cb.get('problem'):
            alerts.append(cb['problem'])
        head = cb.get('headroom_usd')
        if head is not None and head < HEADROOM_ALERT_USD:
            alerts.append('only $%.2f of equity between here and the breaker halting entries at $%.2f'
                          % (head, cb.get('halts_new_entries_at_usd') or 0))

    for name, c in (result.get('checks') or {}).items():
        if isinstance(c, dict) and str(c.get('verdict', '')).startswith('FAIL'):
            alerts.append('%s is OUTSIDE its pre-registered band: observed %s, band %s'
                          % (name, c.get('observed'), c.get('band_at_n')))
    return alerts


def _emit(alerts):
    """Print the alert summary and produce the process exit code.

    The exit code is the point. A daily check that only writes a log is a check nobody runs -- the
    three defects of 2026-08-06 were all found by hand, in reports that had been sitting on disk for
    a day. A non-zero exit makes the scheduled task record a FAILURE, and ALERT_live_vs_bench.txt
    puts the reason somewhere visible instead of on line 400 of a JSON dump.
    """
    if alerts:
        print('\nALERT  (%d) -- written to %s' % (len(alerts), ALERT_FILE))
        for a in alerts:
            print('  * %s' % a)
        return 1
    print('\nno alert conditions')
    return 0


def verdict(observed, lo, hi):
    if observed < lo:
        return 'FAIL_LOW'
    if observed > hi:
        return 'FAIL_HIGH'
    return 'PASS'


def main() -> int:
    as_json = '--json' in sys.argv
    if not os.path.exists(CRITERIA):
        raise SystemExit('no frozen criteria -- run acceptance_criteria.py first')
    crit = json.load(open(CRITERIA, encoding='utf-8'))
    rows = load_journal()
    state = json.load(open(STATE, encoding='utf-8-sig'))

    # ---- integrity checks that do not depend on the edge at all --------------------------------
    breaks = [r['seq'] for i, r in enumerate(rows) if i > 0 and r['prevHash'] != rows[i - 1]['hash']]
    append_failures = int(state.get('closedTradeAppendFailures', -1))
    journal_n = len(rows)
    engine_n = int(state.get('closedCount', -1))
    # Evictions are journal-only telemetry and are never counted by the engine.
    evictions = sum(1 for r in rows if 'evicted' in r.get('closeReason', ''))
    reconciled = (journal_n - evictions) - engine_n

    integrity = {
        'chain_breaks': breaks,
        'journal_records': journal_n,
        'engine_closed_count': engine_n,
        'journal_evictions': evictions,
        'unexplained_gap': reconciled,
        'append_failures_counter': append_failures,
        'baseline_gap': BASELINE_UNEXPLAINED_GAP,
        'gap_grew': reconciled < BASELINE_UNEXPLAINED_GAP,
        'verdict': 'PASS' if (not breaks and append_failures == 0
                              and reconciled >= BASELINE_UNEXPLAINED_GAP) else 'FAIL',
        'note': 'The journal was created 2026-07-29, six days after go-live 2026-07-23, so %d closes '
                'predate it and are permanently unattributable. That baseline is expected and is not '
                'an alert. A gap BELOW the baseline means records are being lost now, which is what '
                'append_failures_counter and this check exist to catch.' % abs(BASELINE_UNEXPLAINED_GAP),
    }

    # ---- the edge under test ------------------------------------------------------------------
    want_hold = crit['config']['hold']
    want_stop = crit['config']['stop_bps']
    attributed = [r for r in rows if r.get('edgeName') == EDGE]
    scored = [r for r in attributed if config_matches(r, want_hold, want_stop)]
    excluded_legacy = len(attributed) - len(scored)
    unattributed = sum(1 for r in rows if not r.get('edgeName'))

    drift = config_drift(state, want_hold, want_stop)
    recon = reconcile_against_exchange(state)
    cb = circuit_breaker_state()
    now_utc = datetime.now(timezone.utc)
    fuel = bnb_fuel(now_utc)

    result = {
        'bnb_fuel': fuel,
        'generated_utc': now_utc.isoformat(),
        'criteria_frozen_utc': crit.get('derived_utc'),
        # WHAT THE PASS/FAIL BANDS WERE DERIVED ON (added 2026-08-15). A verdict is only as meaningful
        # as the population its bands came from, and these came from a different one than the account
        # trades: tier DEEP, ~80 symbols, against live's 742 with no liquidity floor at all.
        #
        # The freeze is deliberately NOT re-derived -- pre-registration is the whole value here, and
        # re-fitting bands with 53 live trades already visible would destroy it. The difference was
        # measured before that decision and is small where it matters: stop rate 15.17% -> 13.95%,
        # win rate 48.42% -> 48.96%. The two criteria that can discriminate barely move.
        #
        # The mean does move enormously, +58.73 -> -4.78 bps, and does not matter: it was already
        # NOT_DISCRIMINATING at any reachable n. Both figures average over EVERY candidate while live
        # trades only the top 16 by signal strength, so neither is the right predictor for the live
        # mean. Recorded rather than quietly carried, because a reader seeing PASS deserves to know
        # which population said so.
        'criteria_provenance': {
            'derived_on_tier': (crit.get('config') or {}).get('tier'),
            'live_routes_on': 'no liquidity floor -- symbolLiquidityCap.MinAdvUsd = 0',
            'measured_difference': {
                'stop_rate_deep_vs_full': [0.1517, 0.1395],
                'win_rate_deep_vs_full': [0.4842, 0.4896],
                'mean_bps_deep_vs_full': [58.73, -4.78],
            },
            'why_not_re_derived': 'Pre-registration is the point. Re-deriving mid-burn-in with 53 '
                                  'live trades visible would fit the bands to the sample they judge.',
        },
        'edge': EDGE,
        'integrity': integrity,
        'exchange_reconciliation': recon,
        'circuit_breaker': cb,
        'placement_health': placement_health(),
        'config_drift': {
            'live_config': {'hold': want_hold, 'stop_bps': want_stop},
            'open_positions': len(state.get('open', [])),
            'on_other_config': len(drift),
            'positions': drift,
        },
        'sample': {
            'attributed_trades': len(attributed),
            'excluded_other_config': excluded_legacy,
            'scored_config': {'hold': want_hold, 'stop_bps': want_stop},
            'scored_trades': len(scored),
            'unattributed_pre_edgename_records': unattributed,
            'n_target': crit['n_target'],
        },
    }

    if len(scored) < 10:
        result['status'] = 'INSUFFICIENT_SAMPLE'
        result['checks'] = {}
    else:
        n = len(scored)
        bps = []
        for r in scored:
            notional = float(r['notional'])
            if notional:
                bps.append(10000.0 * float(r['realizedPnl']) / notional)
        reasons = Counter(r['closeReason'] for r in scored)
        obs_stop = reasons.get('stop', 0) / n
        obs_win = sum(1 for x in bps if x > 0) / len(bps)
        obs_mean = statistics.mean(bps)

        c = crit['criteria_at_n_target']
        # Rescale the pre-registered bands to the sample size we actually have.
        def rescale(pred):
            se = math.sqrt(max(pred * (1 - pred), 1e-12) / n)
            return max(0.0, pred - 1.96 * se), min(1.0, pred + 1.96 * se)

        s_lo, s_hi = rescale(c['stop_rate']['predicted'])
        w_lo, w_hi = rescale(c['win_rate']['predicted'])

        # Stop realisation: the bench books exactly -stop_bps plus modelled slippage. Live can differ,
        # and that gap is pure execution quality -- it is invisible in any aggregate return figure.
        stop_bps_cfg = float(crit['config']['stop_bps'])
        stop_rows = [r for r in scored if r['closeReason'] == 'stop']
        stop_real = []
        for r in stop_rows:
            notional = float(r['notional'])
            if notional:
                stop_real.append(10000.0 * float(r['realizedPnl']) / notional)
        slip = (statistics.mean(stop_real) + stop_bps_cfg) if stop_real else None

        result['status'] = 'SCORED'
        result['checks'] = {
            'stop_rate': {'observed': round(obs_stop, 4), 'predicted': c['stop_rate']['predicted'],
                          'band_at_n': [round(s_lo, 4), round(s_hi, 4)],
                          'verdict': verdict(obs_stop, s_lo, s_hi),
                          # ATTRIBUTION, NOT A SECOND VERDICT. The band above is frozen at 12 slots on
                          # tier DEEP; the account has run 16 slots with no liquidity floor since
                          # 2026-08-12. This says what the model expects HERE, so a reader can tell how
                          # much of a FAIL_HIGH is the configuration having moved. It does not and must
                          # not change the verdict -- refitting a pre-registered band to the sample it
                          # judges is the one thing a burn-in cannot survive.
                          'model_at_live_config': model_stop_rate_at_live_config()},
            'win_rate': {'observed': round(obs_win, 4), 'predicted': c['win_rate']['predicted'],
                         'band_at_n': [round(w_lo, 4), round(w_hi, 4)],
                         'verdict': verdict(obs_win, w_lo, w_hi)},
            'mean_bps_per_trade': {
                'observed': round(obs_mean, 1),
                'predicted': c['mean_bps_per_trade']['predicted'],
                'verdict': 'NOT_DISCRIMINATING',
                'note': 'per-trade sd is %s bps; at any sample size reachable in a burn-in the band '
                        'spans zero, so this cannot pass or fail anything. Reported for drift only.'
                        % crit['model']['sd_bps_per_trade']},
            'stop_slippage_bps': {
                'observed': None if slip is None else round(slip, 1),
                'n_stops': len(stop_real),
                'note': 'realised minus configured stop. Negative = worse than the configured stop.'},
        }
        fails = [k for k, v in result['checks'].items()
                 if isinstance(v, dict) and v.get('verdict', '').startswith('FAIL')]
        result['overall'] = 'DIVERGENCE' if (fails or integrity['verdict'] == 'FAIL') else 'CONSISTENT'
        result['failing_checks'] = fails

    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=2)

    alerts = build_alerts(result)
    result['alerts'] = alerts
    if alerts:
        with open(ALERT_FILE, 'w', encoding='utf-8') as f:
            f.write('APEX live-vs-bench alert  %s\n\n' % result['generated_utc'])
            for a in alerts:
                f.write('  * %s\n' % a)
            f.write('\nfull report: %s\n' % REPORT)
    elif os.path.exists(ALERT_FILE):
        os.remove(ALERT_FILE)          # cleared conditions must clear the alert

    if as_json:
        print(json.dumps(result, indent=2))
        return 1 if alerts else 0

    print('=== LIVE vs BENCH ===  criteria frozen %s' % crit.get('derived_utc', '?')[:19])
    i = result['integrity']
    print('\nINTEGRITY  [%s]' % i['verdict'])
    print('  chain breaks            %s' % (i['chain_breaks'] or 'none'))
    print('  append failures         %d   (must stay 0)' % i['append_failures_counter'])
    print('  journal %d / engine %d / evictions %d -> unexplained gap %d'
          % (i['journal_records'], i['engine_closed_count'], i['journal_evictions'], i['unexplained_gap']))
    r = result['exchange_reconciliation']
    print('\nEXCHANGE RECONCILIATION  (the only number the system cannot fake)')
    if not r.get('available'):
        print('  unavailable: %s' % r.get('note'))
    else:
        print('  internal  capital0+realized = %10.4f' % r['internal_realized_equity'])
        print('  exchange  margin-unrealized = %10.4f' % r['exchange_realized_equity'])
        print('  GAP                         = %+10.4f USD   (%s USD/trade, ~%s bps)'
              % (r['gap_usd'], r['gap_per_closed_trade_usd'],
                 r['gap_bps_per_trade_at_typical_notional']))

    cbs = result['circuit_breaker']
    print('\nCIRCUIT BREAKER  (live latch file, not a synthetic one)')
    if not cbs.get('available'):
        print('  UNAVAILABLE: %s' % cbs.get('note'))
    else:
        print('  tripped=%s  HWM=%.2f  equity=%.2f  drawdown=%.2f%%  halts at %.2f  headroom %.2f'
              % (cbs['tripped'], cbs['high_water_mark_usd'], cbs.get('current_equity_usd') or 0,
                 cbs.get('drawdown_pct') or 0, cbs.get('halts_new_entries_at_usd') or 0,
                 cbs.get('headroom_usd') or 0))
        if cbs.get('problem'):
            print('  ! ' + cbs['problem'])

    bf = result['bnb_fuel']
    print('\nBNB FUEL  (fees are paid in BNB, so they never show up in USDT commission --')
    print('           when this empties, fees switch to USDT at the undiscounted rate)')
    if not bf.get('available'):
        print('  UNAVAILABLE: %s' % bf.get('note'))
    else:
        print('  balance %.8f BNB   observations %d' % (bf['bnb'], bf['observations']))
        if bf.get('days_remaining') is not None:
            print('  burn %.8f BNB/day over %.0fh  ->  ~%.0f days remaining'
                  % (bf['burn_bnb_per_day'], bf['span_hours'], bf['days_remaining']))
        else:
            print('  %s' % bf.get('note'))

    ph = result['placement_health']
    print('\nPLACEMENT HEALTH  (orders that never reached the book cost API calls, not money --')
    print('                   which is exactly why nothing else in this system can see them)')
    if not ph.get('available'):
        print('  unavailable: %s' % ph.get('note'))
    elif not ph.get('attempts_in_window'):
        print('  no entry attempts in the last %dh' % ph['window_hours'])
    else:
        print('  last %dh: %d attempts, %d filled (%.1f%%), %d post-only rejections (expected)'
              % (ph['window_hours'], ph['attempts_in_window'], ph['filled_in_window'],
                 ph['fill_rate_pct'] or 0, ph['post_only_rejections']))
        if ph['control_detail']:
            print('  FAILURES IN OUR CONTROL: %d (%.1f%%)'
                  % (ph['control_failures'], ph['control_failure_pct'] or 0))
            for code, d in ph['control_detail'].items():
                print('    %-7s n=%-4d %s' % (code, d['n'], d['meaning']))
                print('            symbols: %s' % ', '.join(d['symbols']))
        else:
            print('  failures in our control: none')

    cd = result['config_drift']
    print('\nCONFIG DRIFT  [%s]'
          % ('CLEAN' if cd['on_other_config'] == 0
             else '%d of %d open positions on a withdrawn config'
                  % (cd['on_other_config'], cd['open_positions'])))
    for pos in cd['positions']:
        print('  %-14s %-5s hold=%-3d stop=%-7.0f %-26s $%.2f'
              % (pos['symbol'], pos['side'], pos['holdIntervals'], pos['stopBps'],
                 pos['edgeName'], pos['notional']))

    s = result['sample']
    print('\nSAMPLE')
    print('  attributed to %s: %d' % (EDGE, s['attributed_trades']))
    print('  excluded (different or unknown config): %d' % s['excluded_other_config'])
    print('  scoring only hold=%s stop=%s' % (s['scored_config']['hold'], s['scored_config']['stop_bps']))
    print('  scored: %d of %d target' % (s['scored_trades'], s['n_target']))
    print('  pre-edgeName records (unattributable forever): %d' % s['unattributed_pre_edgename_records'])
    # NOT a return. The performance checks need a sample; integrity, reconciliation and the breaker
    # do not, and INSUFFICIENT_SAMPLE is the state this runs in for weeks. Returning here would have
    # silenced exactly the alerts that matter during the period when nothing else is watching.
    if result['status'] != 'SCORED':
        print('\nSTATUS: %s -- not enough attributed trades to score yet.' % result['status'])
        return _emit(alerts)
    print('\nCHECKS  [%s]' % result['overall'])
    for k, v in result['checks'].items():
        if k == 'stop_slippage_bps':
            print('  %-20s %s bps over %d stops' % (k, v['observed'], v['n_stops']))
            continue
        if 'band_at_n' in v:
            print('  %-20s obs %.1f%%  pred %.1f%%  band [%.1f%%, %.1f%%]  %s'
                  % (k, v['observed'] * 100, v['predicted'] * 100,
                     v['band_at_n'][0] * 100, v['band_at_n'][1] * 100, v['verdict']))
        else:
            print('  %-20s obs %+.1f  pred %+.1f  %s' % (k, v['observed'], v['predicted'], v['verdict']))
    print('\nreport: %s' % REPORT)
    return _emit(alerts)


if __name__ == '__main__':
    sys.exit(main() or 0)
