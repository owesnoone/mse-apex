"""Does the model stop trades the account did not -- and if so, was the account right?

THE QUESTION
------------
`checkpoint_decompose.py` measured, on 158 paired trades, that the model and the account disagree
about whether a trade stopped on 6 of them, 5 in one direction: **the model stops out a trade the
account rode to hold-expiry, and each of those is worth about +1,500 bps.** That single subset is
about +47 bps on the mean -- larger than every pricing component put together, and it is the reason
the model reads -46.4 bps where the account reads +18.7 on the same trades.

It was recorded as "suggestive, not established. Worth measuring properly before anything is
changed -- and nothing has been." This is that measurement.

THREE CANDIDATE MECHANISMS, AND HOW THEY ARE SEPARATED
------------------------------------------------------
1. **The account saw the breach and failed to close it.** The post-only exit is rejected with -5022,
   price retraces, the taker escalation closes -- `stop-enforcement-2026-08-21.md`. This leaves a
   fingerprint in the account's OWN record: `maxAdverseBps >= stopBps` on a trade that did not close
   as a stop. Already measured: 3 of 121 before the 2026-08-21 StopLatched fix, **0 of 56 after**.
   Closed, and this script re-checks it rather than trusting the earlier count.

2. **The model is hallucinating the breach.** Its mark bars would have to be wrong, or its entry
   price would, or it prices against the wrong stop level.

3. **Both instruments are honest and the mark really did touch the stop for a very short time.**
   The model reads a 1h bar's low, which is the true extreme of that hour. The account polls. A mark
   excursion lasting a minute is fully visible to the first and invisible to the second.

Mechanisms 2 and 3 look identical at 1h resolution and have opposite consequences, so this script
goes to **1-minute mark bars from data.binance.vision** -- the same series the exchange evaluates the
stop against, at 60x the model's resolution -- and asks of each disputed trade:

    did the mark touch the stop level at all, and if so, for how many minutes?

MEASURED 2026-08-27, AND THE ANSWER WAS NONE OF THE THREE
----------------------------------------------------------
Of 20 apparent disagreements on 177 live trades, **14 were not disagreements**: `stop_hit_ms` returns
None both for "never breached" and for "no series covers this window", and `_trade_hours` -- the path
the live gate uses -- booked the second as a hold-expiry SURVIVOR. Five of those 14 really stopped.
Fixed in `Bench._trade_hours` the same day; the gap between model and account halved, 65 -> 31 bps.

Of the 6 real disagreements, **zero were manufactured stops**. Three are the pre-2026-08-21 live
mechanisms, and three are an ENTRY-PRICE FLIP: the model prices entry at the 8h funding print's mark,
the account prices it where it filled, and on a trade sitting near its stop that difference decides
between -1600 bps and a full hold.

READ THIS BEFORE TRUSTING A BREACH COUNT
----------------------------------------
The first version of this file scored each trade at `max(breach_vs_model_entry,
breach_vs_account_entry)` and concluded the account was polling past its own stops -- ACEUSDT
breaching for 2 minutes against a decision loop that runs every ~2-3.5 minutes is a persuasive story,
and the cadence is real. It was still wrong: a max over two entry bases measures one trade's stop
against another trade's entry. Against the fill the account actually got, ACEUSDT and MOVEUSDT never
reached their stops at all, which is exactly what their own excursion trackers said (1307 and 1565
against 1600). **The account's own record was right and the clever measurement was wrong.**

WHAT THIS SCRIPT DOES NOT DO
----------------------------
It changes nothing. It is a measurement, and its output belongs in measured-surface.md before any
code moves either way.

Run:  python product/research/false_stop_audit.py
"""
from __future__ import annotations

import io
import json
import os
import sys
import zipfile
import datetime as dt
from concurrent.futures import ThreadPoolExecutor

import requests

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bench as B
from bench import Bench, Data, HOUR

APEX = B.APEX
JOURNAL = os.path.join(APEX, 'runtime', 'live', 'mainnet', 'closed_trades.jsonl')
EDGE = 'funding_momentum_neutral'
DAILY = 'https://data.binance.vision/data/futures/um/daily/markPriceKlines'
HEADERS = {'User-Agent': 'Mozilla/5.0'}
MIN = 60_000

# The deploy that shipped EdgePosition.StopLatched. Trades closing before it are a different system
# and pooling them would hide whether the fix worked -- the same era-pooling error that let a burn-in
# quote 433 trades when only 47 belonged to the configuration being judged.
STOP_LATCH_FIX_MS = int(dt.datetime(2026, 8, 21, 22, 32, tzinfo=dt.timezone.utc).timestamp() * 1000)


def load_live():
    rows = []
    with open(JOURNAL, encoding='utf-8') as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                r = json.loads(line)
            except ValueError:
                continue
            if r.get('edgeName') == EDGE:
                rows.append(r)
    return rows


# ---- 1-minute mark bars --------------------------------------------------------------------------

_session = requests.Session()
_session.headers.update(HEADERS)


def _day_bars(sym: str, day: str):
    """(open_ms, high, low) for one UTC day of 1m mark bars, or [] if the archive has no such day.

    Vision publishes the previous day some hours after it closes, so a trade that closed today has no
    archive yet. That returns [] and the trade is reported as UNCOVERED rather than as a denial --
    the difference matters, because 'no data' and 'no breach' are the same shape and opposite facts.
    """
    url = '%s/%s/1m/%s-1m-%s.zip' % (DAILY, sym, sym, day)
    try:
        r = _session.get(url, timeout=60)
    except requests.RequestException:
        return []
    if r.status_code != 200:
        return []
    try:
        z = zipfile.ZipFile(io.BytesIO(r.content))
    except zipfile.BadZipFile:
        return []
    out = []
    for line in z.read(z.namelist()[0]).decode('utf-8', errors='ignore').splitlines():
        if not line or line[0].isalpha():
            continue
        p = line.split(',')
        if len(p) < 5:
            continue
        try:
            out.append((int(p[0]), float(p[2]), float(p[3])))
        except ValueError:
            continue
    return out


def minute_bars(sym: str, t0: int, t1: int):
    days = []
    d = dt.datetime.fromtimestamp(t0 / 1000, dt.timezone.utc).date()
    end = dt.datetime.fromtimestamp(t1 / 1000, dt.timezone.utc).date()
    while d <= end:
        days.append(d.strftime('%Y-%m-%d'))
        d += dt.timedelta(days=1)
    bars = []
    with ThreadPoolExecutor(max_workers=min(8, len(days))) as ex:
        for chunk in ex.map(lambda dd: _day_bars(sym, dd), days):
            bars.extend(chunk)
    bars.sort()
    return [b for b in bars if t0 <= b[0] <= t1], len(days)


def breach_at_1m(sym, t0, t_end, entry_px, is_short, stop_bps):
    """Minutes whose mark bar reached the stop level, and the worst excursion seen at 1m.

    Returns None when the window is not covered by the archive at all -- see _day_bars.
    """
    lvl = entry_px * (1 + stop_bps / 10000.0) if is_short else entry_px * (1 - stop_bps / 10000.0)
    bars, n_days = minute_bars(sym, t0, t_end)
    if not bars:
        return None
    hits = []
    worst = 0.0
    for ms, hi, lo in bars:
        adverse = (hi - entry_px) if is_short else (entry_px - lo)
        worst = max(worst, adverse / entry_px * 10000.0)
        if (hi >= lvl) if is_short else (lo <= lvl):
            hits.append(ms)
    covered = (bars[-1][0] - bars[0][0]) / max(1, (t_end - t0)) if len(bars) > 1 else 0.0
    return {'level': lvl, 'hits': hits, 'n_bars': len(bars), 'worst_bps': worst,
            'coverage': covered, 'n_days': n_days,
            'first_hit_ms': hits[0] if hits else None}


# ---- the audit -----------------------------------------------------------------------------------

def main():
    rows = load_live()
    print('=' * 96)
    print('FALSE-STOP AUDIT -- %d live trades of %s' % (len(rows), EDGE))
    print('=' * 96)

    # ---- mechanism 1: the account's own record of a breach it did not close on -------------------
    print('\n[1] BREACH WITHOUT STOP, from the account\'s own excursion tracker')
    pre = post = pre_n = post_n = 0
    flagged = []
    for r in rows:
        st = float(r.get('stopBps') or 0)
        ma = float(r.get('maxAdverseBps') or 0)
        if st <= 0:
            continue
        after = r['exitMs'] >= STOP_LATCH_FIX_MS
        if after:
            post_n += 1
        else:
            pre_n += 1
        if ma >= st and 'stop' not in str(r.get('closeReason', '')):
            flagged.append(r)
            if after:
                post += 1
            else:
                pre += 1
    for r in flagged:
        print('    %-12s %-32s maxAdv %6.0f  stop %5.0f  %s'
              % (r['symbol'], str(r.get('closeReason'))[:32], float(r['maxAdverseBps']),
                 float(r['stopBps']), 'POST-fix' if r['exitMs'] >= STOP_LATCH_FIX_MS else 'pre-fix'))
    print('    pre-fix  %d of %d      POST-fix %d of %d' % (pre, pre_n, post, post_n))
    if post == 0:
        print('    -> the 2026-08-21 StopLatched fix holds. Whatever the model is seeing, it is not this.')

    # ---- mechanisms 2 and 3: what the model claims, and what 1m mark says ------------------------
    print('\n[2] MODEL vs ACCOUNT on whether the trade stopped (bench Data, 1h mark bars)')
    bench = Bench(Data())
    disputes = []
    coverage_seen = {}
    agree_stop = agree_hold = 0
    for r in rows:
        sym, t0 = r.get('symbol'), int(r.get('entryMs') or 0)
        hold_iv = int(r.get('holdIntervals') or 0)
        stop = float(r.get('stopBps') or 0)
        if not sym or t0 <= 0 or hold_iv <= 0 or stop <= 0:
            continue
        is_short = str(r.get('side', '')).upper() == 'SHORT'
        f0 = bench.data.funding.get(sym, {}).get(t0)
        entry_px = f0[1] if (f0 and f0[1] > 0) else bench.data.price_at(sym, t0)
        if not entry_px or entry_px <= 0:
            continue
        t_end = t0 + hold_iv * 8 * HOUR
        # `stop_hit_ms` returns None for BOTH 'never breached' and 'no series spans this window'.
        # stop_series' own docstring warns that callers must treat the second as unmeasurable and
        # never as unstopped -- and every caller in this repo, this file's first draft included,
        # collapsed them into hold-expiry. Ask for the coverage separately, because the two answers
        # are opposite facts wearing the same shape.
        cov = bench.data.stop_coverage(sym, t0, t_end)
        stop_ms = bench.data.stop_hit_ms(sym, t0, entry_px, is_short, stop, t_end)
        model_stop = stop_ms is not None
        live_stop = 'stop' in str(r.get('closeReason', ''))
        if cov != 'none':
            coverage_seen[cov] = coverage_seen.get(cov, 0) + 1
        else:
            coverage_seen['none'] = coverage_seen.get('none', 0) + 1
        if model_stop == live_stop and cov != 'none':
            if model_stop:
                agree_stop += 1
            else:
                agree_hold += 1
            continue
        disputes.append({'r': r, 'entry_px': entry_px, 't0': t0, 't_end': t_end,
                         'is_short': is_short, 'stop': stop, 'model_stop': model_stop,
                         'stop_ms': stop_ms, 'cov': cov})
    print('    agree: %d stop, %d hold-expiry     DISPUTED or UNMEASURABLE: %d'
          % (agree_stop, agree_hold, len(disputes)))
    print('    stop series available per trade: %s' % coverage_seen)

    # The account's exit price is the only exit the account has. A model stop the account did not
    # take is worth (what the model booked) minus (what the trade actually returned), and that is the
    # quantity the checkpoint gap is made of -- report it per trade rather than as a mean.
    # The account measures its adverse excursion from the price it actually FILLED at; the model
    # measures from the funding print's mark. Judging the account's stop against the model's entry
    # price compares two different trades -- the first draft of this file did exactly that and made
    # two account stops look fabricated. Every trade below is scored against BOTH entries.
    print('\n[3] EACH DISPUTED TRADE AT 1-MINUTE MARK RESOLUTION')
    print('    %-12s %-5s %-5s %-5s %9s %9s %7s %8s  %s'
          % ('symbol', 'model', 'live', 'cov', 'worst@mdl', 'worst@acct', 'mins', 'acctAdv',
             'verdict'))
    confirmed = denied = uncovered = unmeasurable = 0
    durations = []
    for d in disputes:
        r = d['r']
        acct_entry = float(r.get('entryPrice') or 0)
        acct_adv = float(r.get('maxAdverseBps') or 0)
        res_m = breach_at_1m(r['symbol'], d['t0'], d['t_end'], d['entry_px'], d['is_short'], d['stop'])
        res_a = (breach_at_1m(r['symbol'], d['t0'], d['t_end'], acct_entry, d['is_short'], d['stop'])
                 if acct_entry > 0 else None)
        model_lbl = 'stop' if d['model_stop'] else ('hold' if d['cov'] != 'none' else 'BLIND')
        live_lbl = 'stop' if 'stop' in str(r.get('closeReason', '')) else 'hold'
        if res_m is None and res_a is None:
            uncovered += 1
            print('    %-12s %-5s %-5s %-5s %9s %9s %7s %8.0f  %s'
                  % (r['symbol'], model_lbl, live_lbl, d['cov'], '-', '-', '-', acct_adv,
                     'UNCOVERED (1m archive not published yet)'))
            continue
        mins = len(res_m['hits']) if res_m else 0
        mins_a = len(res_a['hits']) if res_a else 0
        worst_m = res_m['worst_bps'] if res_m else float('nan')
        worst_a = res_a['worst_bps'] if res_a else float('nan')
        # THE TWO ENTRY BASES ARE NOT INTERCHANGEABLE AND TAKING max() OVER THEM IS A BUG.
        #
        # The first version of this file reported max(mins, mins_a) as "the" breach, and on that
        # reading ACEUSDT and MOVEUSDT looked like genuine 2- and 7-minute breaches the account had
        # polled straight past -- which was written up as "the account under-samples its own stop".
        # It does not. Against the price the account ACTUALLY FILLED AT, neither trade ever reached
        # its stop: their own excursion trackers peak at 1307 and 1565 against a 1600 stop, and the
        # 1m mark agrees, 0 breach minutes.
        #
        # What breached was the stop measured from the MODEL's entry -- the 8h funding print's mark
        # rather than the fill. That is a real and separable defect, and it is a THRESHOLD effect:
        # the two entries differ by single-digit bps on an ordinary trade (7.9 bps, t=-0.55) and that
        # is irrelevant until a trade sits within single-digit bps of its stop, at which point the
        # same difference decides between -1600 bps and a full hold.
        if d['cov'] == 'none':
            unmeasurable += 1
            verdict = 'MODEL BLIND -- no series spans the trade; scored as survived'
        elif mins_a:
            confirmed += 1
            durations.append(mins_a)
            verdict = 'BREACH REAL vs the account fill, %d min' % mins_a
        elif mins:
            entry_flip += 1
            verdict = ('ENTRY-PRICE FLIP -- %d min breach vs the MODEL entry, none vs the fill'
                       % mins)
        else:
            denied += 1
            verdict = 'NO BREACH at 1m against either entry'
        print('    %-12s %-5s %-5s %-5s %9.0f %9.0f %7d %8.0f  %s'
              % (r['symbol'], model_lbl, live_lbl, d['cov'], worst_m, worst_a,
                 max(mins, mins_a), acct_adv, verdict))

    print('\n[4] VERDICT')
    print('    disputed %d   breach REAL %d   entry-price flip %d   no breach %d   model BLIND %d'
          '   no 1m archive %d'
          % (len(disputes), confirmed, entry_flip, denied, unmeasurable, uncovered))
    if entry_flip:
        print('    -> %d trades breach against the MODEL entry and not against the fill. The model'
              % entry_flip)
        print("       prices entry at the 8h funding print's mark; the account prices it where it")
        print('       filled. That gap is noise on an ordinary trade and a coin flip on one sitting')
        print('       near its stop, where it decides between -1600 bps and a full hold.')
    if unmeasurable:
        print('    -> %d of them are not a disagreement at all. `stop_hit_ms` returns None for BOTH'
              % unmeasurable)
        print('       "never breached" and "no series covers this window", and every caller in this')
        print('       repo reads that as hold-expiry. Those trades are scored as SURVIVED on no data.')
        print('       That biases the model toward hold-expiry exactly where its caches end -- i.e.')
        print('       on the most recent trades, which is the population the live gate scores.')
    if durations:
        durations.sort()
        print('    breach duration where real, minutes: min %d  median %d  max %d'
              % (durations[0], durations[len(durations) // 2], durations[-1]))
        short = [x for x in durations if x <= 10]
        if short:
            print('    -> %d breach(es) lasted <=10 min. The model reads an hourly extreme; the account'
                  % len(short))
            print('       polls. A breach that short is fully visible to one and invisible to the other,')
            print('       so the account did not out-trade the model, it UNDER-SAMPLED ITS OWN STOP.')
    if denied:
        print('    -> %d trades show no breach at 1m against either entry price. Those need their own'
              % denied)
        print('       explanation and are not covered by anything measured here.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
