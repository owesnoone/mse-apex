"""APEX research bench -- honest, portfolio-level, 1h-resolution strategy simulator.

WHY THIS EXISTS
---------------
The production engine (Operator/Program.cs :: SimulateEdgeLib) evaluates the catastrophe stop only
at 8-hour funding prints. Real median time-to-stop is 1.69h, so it is blind to 78.5% of stop events.
That single modelling artifact manufactured winners out of losers: replayed at 1h resolution the
"proven" directional funding-harvest edge is negative at every stop width, and its corrected stop
rate (92.0%) matches live reality (88.5%) almost exactly. Real money was deployed on that artifact.

Design rules, each one a direct response to a way we were fooled:

  1. PESSIMIST BY CONSTRUCTION. Any effect we do not model must push results DOWN, never up. Coarse
     stop sampling violated this and that is precisely why it was dangerous.
  2. CALIBRATED FROM OUR OWN FILLS. Costs are not assumed. We hold 2,221 real fill events and 300+
     real closed trades; the measured stop realisation is -114.7 bps against a -75 bps stop, a ~40 bps
     execution gap. That number goes in the model, not an optimistic guess.
  3. HYPOTHESIS AS DATA, NOT CODE. A strategy is a signal function. Adding a hypothesis must not mean
     writing a new engine, because every bespoke engine carries its own undetected bugs.
  4. PORTFOLIO, NOT TRADE. Risk cancellation happens between positions. A per-trade average cannot
     see it, and market-neutrality is the whole game on futures.
  5. COUNT THE TRIALS. Every run appends to a trials ledger. Testing 20 hypotheses at p<0.05 yields
     one "discovery" by chance; without a counter you cannot tell research from self-deception.

Usage:
    from bench import Bench, funding_signal
    b = Bench()
    b.run("momentum thr=3", funding_signal(threshold_bps=3.0, invert=True), neutral=True)
"""
from __future__ import annotations

import bisect
import csv
import json
import math
import os
import pickle
import random
import statistics
from collections import defaultdict
from datetime import datetime, timezone

APEX = r'C:\APEX'
FUNDING_DIR = os.path.join(APEX, 'storage', 'funding_cache')
KLINE_DIR = os.path.join(APEX, 'storage', 'kline_cache')
MARK_DIR = os.path.join(APEX, 'storage', 'mark_price_cache')
TRIALS_LEDGER = os.path.join(APEX, 'storage', 'research', 'trials_ledger.jsonl')
# The file the LIVE system loads (Operator/Program.cs LoadFromJson). Research reads the same one
# rather than restating it -- see Bench.live_config.
EDGE_LIBRARY = os.path.join(APEX, 'product', 'configuration', 'defaults', 'edge_library.json')

H8 = 8 * 3600 * 1000
HOUR = 3600 * 1000

# ---------------------------------------------------------------------------
# Cost model -- measured, not assumed. See rule 2 above.
# ---------------------------------------------------------------------------
CALIBRATION_FILE = os.path.join(APEX, 'storage', 'research', 'cost_calibration.json')

# Symbols the exchange REFUSES to let this account trade, as opposed to symbols we choose not to.
# Every order sent to one of these comes back:
#
#     -4411  "Please sign TradFi-Perps agreement contract fapi."
#
# They are tokenized equity/ETF perps (AAPL, NVDA, TSLA, SPY, QQQ, SAMSUNG, SKHYNIX, GS, DELL, ...).
# Placement fails at the exchange, so a bench that trades them is modelling a position that cannot
# exist -- 15 of the 100 DEEP-tier symbols, and 4.4% of the modelled book, were unreachable.
#
# HOW THIS WAS MISSED, because the shape of the mistake matters more than the list. The exclusion
# already existed in the repo: funding_harvest_crypto carries all 28 of them in excludeSymbols. That
# edge is DISABLED. funding_momentum_neutral -- the only enabled edge -- was written with its own
# 8-symbol exclusion list and never inherited the other. Knowledge sat in a config block nothing
# read, which is the same failure as a check whose output nothing reads.
#
# The list is the union of that sleeve and every symbol observed returning -4411 in
# el_fill_events.jsonl, which added 29 newer listings the old list predates. It will go stale the
# same way as new tokenized products list; the durable fix is the runtime blacklist that learns from
# a -4411 rather than a constant that has to be maintained.
UNTRADEABLE_TRADFI = frozenset("""
AAPLUSDT ALABUSDT AMDUSDT BBXUSDT BILLUSDT BITOUSDT BOTUSDT BXUSDT CATUSDT COINUSDT CRCLUSDT
DELLUSDT EWYUSDT FWDIUSDT GSUSDT HK1810USDT HOODUSDT HYUNDAIUSDT INTCUSDT KORUUSDT KSTRUSDT
METAUSDT MRVLUSDT MSFTUSDT MSTRUSDT MUUSDT NBISUSDT NOKUSDT NVDAUSDT NVOUSDT ORCLUSDT PAYPUSDT
PENGUSDT PLTRUSDT POPMARTUSDT QNTXUSDT QQQUSDT SAMSUNGUSDT SHAZUSDT SKHYNIXUSDT SNDKUSDT SNOWUSDT
SNXXUSDT SOXLUSDT SOXSUSDT SPCXUSDT SPYUSDT STXXUSDT TBTUSDT TSLAUSDT TSMUSDT TTWOUSDT URNMUSDT
WENUSDT ZHIPUUSDT ZMUSDT
""".split())


def tradeable_universe(data, cap, tier: str | None = 'DEEP') -> list[str]:
    """The symbols research is allowed to model: right capacity tier AND actually placeable.

    Use this rather than filtering on tier alone. Excluding UNTRADEABLE_TRADFI moves the account-level
    result by +1.2pp CAGR (26.3 -> 27.4) and +0.01 Sharpe, so this is not a correction that flatters
    the strategy -- the unreachable names were mildly negative. It is here so bench and live trade the
    same universe, which is a precondition for any live-vs-bench comparison meaning anything.
    """
    syms = data.funding if tier is None else [s for s in data.funding if cap.tier(s) == tier]
    return [s for s in syms if s not in UNTRADEABLE_TRADFI]


class CostModel:
    """Figures in bps of notional. Most are measured; ENTRY_ADVERSE_SELECTION_BPS is not, and the
    blanket "all measured from real mainnet execution" this docstring used to open with covered it.


    STOP SLIPPAGE IS THE LOAD-BEARING ONE and it carries a defect worse than being old. It was
    measured at n=245 while the configured stop was 75 bps. The live stop is now 1600 bps, and those
    are not the same quantity measured at different times -- they are different quantities. A 75 bps
    stop is triggered by book noise on a thin symbol and exits into a spread; a 1600 bps stop is
    triggered by a real directional move and exits into a book that has already gone. Carrying the
    75 bps number forward is not extrapolation, it is substitution.

    So the constant is now a FALLBACK, not the answer. calibrate_costs.py writes a measurement from
    our own executions; if that measurement exists, has enough sample, and was taken at the stop
    width being modelled, it is used instead. If it does not, the fallback is used AND SAID SO --
    `calibration_note()` is printed by anything that reports a cost-sensitive figure. A number that
    was measured once and quoted forever is indistinguishable from a number that was guessed, and
    this repo has paid for that confusion once already.
    """

    # Binance USDT-M futures VIP0 list price: maker 0.02%, taker 0.05%. FALLBACK ONLY -- this is what
    # the schedule says, not what this account pays. See load_fee_calibration().
    _LIST_MAKER_FEE_BPS = 2.0
    _LIST_TAKER_FEE_BPS = 5.0
    MAKER_FEE_BPS = _LIST_MAKER_FEE_BPS
    TAKER_FEE_BPS = _LIST_TAKER_FEE_BPS
    _fee_source = 'list price VIP0 (no BNB discount assumed)'

    # FALLBACK, measured at a 75 bps stop -- see the class docstring for why that is a problem.
    # Real stop exits realised -114.7 bps against a configured -75 bps stop (n=245); the residual
    # after the taker fee is genuine adverse selection / latency on a fleeing book.
    _FALLBACK_STOP_SLIPPAGE_BPS = 40.0 - TAKER_FEE_BPS
    STOP_SLIPPAGE_BPS = _FALLBACK_STOP_SLIPPAGE_BPS

    MIN_CALIBRATION_SAMPLE = 30
    _calibration: dict | None = None
    _calibration_source = 'fallback (75 bps stop era, n=245)'

    @classmethod
    def load_calibration(cls, stop_bps: float | None = None, verbose: bool = False) -> str:
        """Adopt the measured stop slippage when it is legitimately usable. Returns a status note.

        Refuses in three cases, each of which would otherwise pass silently:
          * no calibration file, or the file declined to emit a figure for want of sample
          * fewer than MIN_CALIBRATION_SAMPLE stops behind the measurement
          * the measurement was taken at a different stop width than the one being modelled
        """
        cls.STOP_SLIPPAGE_BPS = cls._FALLBACK_STOP_SLIPPAGE_BPS
        cls._calibration_source = 'fallback (75 bps stop era, n=245)'
        if not os.path.exists(CALIBRATION_FILE):
            cls._calibration_source = 'fallback -- no calibration file'
        else:
            try:
                with open(CALIBRATION_FILE, encoding='utf-8-sig') as f:
                    cal = json.load(f)
            except Exception as exc:
                cls._calibration_source = 'fallback -- calibration unreadable (%s)' % exc
                cal = None
            if cal:
                ss = cal.get('stop_slippage')
                if not ss:
                    cls._calibration_source = 'fallback -- calibration has no stop figure yet'
                elif int(ss.get('n') or 0) < cls.MIN_CALIBRATION_SAMPLE:
                    cls._calibration_source = ('fallback -- calibration n=%s below %d'
                                               % (ss.get('n'), cls.MIN_CALIBRATION_SAMPLE))
                else:
                    at = ss.get('measured_at_stop_bps')
                    if stop_bps is not None and at is not None and abs(float(at) - float(stop_bps)) > 0.5:
                        cls._calibration_source = ('fallback -- calibration measured at %s bps stop, '
                                                   'modelling %s bps' % (at, stop_bps))
                    else:
                        cls.STOP_SLIPPAGE_BPS = float(ss['mean_bps'])
                        cls._calibration = ss
                        cls._calibration_source = ('measured, n=%d, at %s bps stop'
                                                   % (int(ss['n']), at))
        if verbose:
            print('cost model: stop slippage %.1f bps -- %s'
                  % (cls.STOP_SLIPPAGE_BPS, cls._calibration_source))
        return cls._calibration_source

    # Fees the ACCOUNT pays, not the fees the schedule lists. Written by operator.exe income-report.
    INCOME_FILE = os.path.join(APEX, 'storage', 'research', 'exchange_income.json')
    MIN_FEE_SAMPLE_CLOSES = 100

    @classmethod
    def load_fee_calibration(cls, verbose: bool = False) -> str:
        """Adopt measured round-trip fees when the measurement is complete enough to trust.

        WHY THIS EXISTS (2026-08-13). The list price above assumes VIP0 with no BNB discount. This
        account runs the BNB discount, so `operator.exe income-report` measured USDT commission of
        exactly 0.0000 across 429 closes while real fees left the BNB balance: 0.00024238 BNB on
        $3,682 of notional, i.e. roughly 0.4 bps ROUND TRIP against the 4.0 bps the model assumed.
        Every cost-sensitive figure the bench produced was therefore ~3.5 bps/trade too pessimistic
        on fees. (It was simultaneously too OPTIMISTIC on stop slippage, which is why the net effect
        on returns measured close to zero -- but two errors cancelling is not the same as being right,
        and they do not cancel for every hypothesis.)

        Same discipline as load_calibration: refuse, and SAY SO, rather than silently adopt.
          * no income file, or it reports a partial/rate-limited sweep -> keep list price
          * fewer than MIN_FEE_SAMPLE_CLOSES closes behind it -> keep list price
          * BNB-denominated fees present but no USD price to convert -> the BNB leg is reported, and
            the USD-visible commission is used as the floor it genuinely is
        """
        cls.MAKER_FEE_BPS = cls._LIST_MAKER_FEE_BPS
        cls.TAKER_FEE_BPS = cls._LIST_TAKER_FEE_BPS
        cls._fee_source = 'list price VIP0 (no BNB discount assumed)'
        if not os.path.exists(cls.INCOME_FILE):
            cls._fee_source = 'list price -- no income measurement on disk'
        else:
            try:
                with open(cls.INCOME_FILE, encoding='utf-8-sig') as f:
                    inc = json.load(f)
            except Exception as exc:
                cls._fee_source = 'list price -- income file unreadable (%s)' % exc
                inc = None
            if inc:
                if not inc.get('full_sweep'):
                    cls._fee_source = ('list price -- income run covered %s of %s symbols, not a total'
                                       % (inc.get('symbols_ok'), inc.get('symbols_in_journal')))
                elif int(inc.get('symbols_failed') or 0) > 0:
                    cls._fee_source = ('list price -- income run had %s failed symbols, totals are a '
                                       'lower bound' % inc.get('symbols_failed'))
                else:
                    # USDT commission is what is unambiguously denominated in USD. With the BNB
                    # discount active it is ~0 and the real cost sits in BNB, which this refuses to
                    # convert without a price -- so the adopted figure is an honest FLOOR, and the
                    # note says exactly that rather than pretending fees are free.
                    usd_comm = abs(float(inc.get('commission') or 0.0))
                    notional = float(inc.get('measured_notional_usd') or 0.0)
                    non_usdt = inc.get('non_usdt_income') or {}
                    # THE DANGEROUS CASE, and the reason this refuses instead of adopting.
                    # With the BNB discount active the USD-visible commission is ~0 -- not because
                    # trading is free, but because the fee left a different balance. Adopting that as
                    # the fee model would tell the bench trading costs nothing, which systematically
                    # OVERVALUES high-turnover hypotheses: exactly the shape of a false edge. A
                    # conservative list price is a far cheaper error than a fabricated free lunch.
                    if any(abs(float(v or 0.0)) > 0 for v in non_usdt.values()):
                        cls._fee_source = ('list price -- fees are denominated in %s, so the USD '
                                           'commission (%.6f) is not the cost. Converting needs a '
                                           'price; adopting ~0 would tell the bench trading is free'
                                           % ('/'.join(sorted(non_usdt)), usd_comm))
                    elif notional <= 0:
                        cls._fee_source = ('list price -- income measurement carries no notional to '
                                           'divide by, so no bps figure can be derived')
                    else:
                        rt_bps = usd_comm / notional * 10000.0
                        cls.MAKER_FEE_BPS = rt_bps / 2.0
                        cls.TAKER_FEE_BPS = rt_bps / 2.0
                        cls._fee_source = ('measured %.3f bps round trip from %d closes'
                                           % (rt_bps, int(inc.get('symbols_ok') or 0)))
        if verbose:
            print('cost model: fees maker %.3f / taker %.3f bps -- %s'
                  % (cls.MAKER_FEE_BPS, cls.TAKER_FEE_BPS, cls._fee_source))
        return cls._fee_source

    @classmethod
    def calibration_note(cls) -> str:
        return ('stop slippage %.1f bps [%s]; fees maker %.3f/taker %.3f bps [%s]'
                % (cls.STOP_SLIPPAGE_BPS, cls._calibration_source,
                   cls.MAKER_FEE_BPS, cls.TAKER_FEE_BPS, cls._fee_source))

    # Entries rest as post-only makers. 53-58% of attempts are rejected outright on 1-tick books,
    # which costs latency rather than money, but the fills we DO get are adversely selected: we are
    # filled when the book comes to us, i.e. when price is moving against the position.
    #
    # THE ONLY ASSUMED NUMBER IN THIS CLASS, and the reasoning above is the whole of its provenance.
    # Introduced 2026-08-05 with that sentence and no sample. Every neighbour carries one -- stop
    # slippage n=245, fees 429 closes -- and both have a calibrator that overrides them from live
    # executions and SAYS SO when it declines. This has neither, so it is 3.0 today for the same
    # reason it was 3.0 the day it was typed.
    #
    # It is also not identified by the live checkpoint. That gate compares model against account on
    # the same trades and applies the SAME entry cost to both sides, so this term cancels exactly and
    # a wrong value leaves no residual there. What would measure it is the forward return conditional
    # on being filled versus the forward return of the attempts that were rejected -- the rejects are
    # the counterfactual, and we log them (-5022).
    #
    # MEASURED 2026-08-22, AND IT IS NOT IDENTIFIED BY THIS ACCOUNT. calibrate_entry_selection.py
    # prices 584 filled entries against 477 post-only rejects over 1/2/4/8/24/48h. Nothing reaches
    # |t| = 2 at any horizon. At 1h -- the shortest the data supports, and where a microstructure
    # effect is largest relative to noise -- the two controls straddle zero with opposite signs:
    # within-symbol +6.4 bps (t 0.50), within-hour -8.9 bps (t -0.62), SE of the difference 18 bps.
    #
    # THE FIRST ATTEMPT USED ONLY THE 48h HOLD AND THAT WAS THE WRONG INSTRUMENT, not a wide error
    # bar: at 48h the strategy's own return variance is sd 1,863 bps and the three controls came back
    # +73, +162 and -91 bps. Adverse selection is a statement about the seconds around the fill.
    #
    # Resolving 3 bps at the tightest horizon needs ~37,440 attempts against ~1,061 logged per month:
    # THIRTY-FIVE MONTHS. So this constant cannot be measured at this account's attempt rate, for the
    # same structural reason the burn-in cannot conclude -- variance too large relative to the effect,
    # and waiting does not fix it. What IS established is a bound: the point estimate at 1h implies
    # -2.9 bps against the assumed +3.0, so the magnitude is the right order and the SIGN is not
    # determined. 3.0 is kept because an unresolvable cost charged against ourselves is the safe
    # direction, and it is now a documented bound rather than a sentence.
    #
    # NOT the taker fee, which live_checkpoint.py asserted until 2026-08-22: entry() is
    # MAKER_FEE_BPS + this, and 2.0 + 3.0 happens to equal the 5.0 list taker fee. Re-calibrating the
    # maker fee breaks the coincidence and leaves the identity false.
    ENTRY_ADVERSE_SELECTION_BPS = 3.0

    @classmethod
    def entry(cls) -> float:
        return cls.MAKER_FEE_BPS + cls.ENTRY_ADVERSE_SELECTION_BPS

    @classmethod
    def exit(cls, reason: str) -> float:
        if reason == 'stop':
            # Stops escalate to taker (StopExitTakerFallbackPolicy) precisely because the maker
            # exit fails to fill while price runs -- so they pay taker fee AND slippage.
            return cls.TAKER_FEE_BPS + cls.STOP_SLIPPAGE_BPS
        return cls.MAKER_FEE_BPS

    @classmethod
    def round_trip(cls, reason: str) -> float:
        return cls.entry() + cls.exit(reason)


# ---------------------------------------------------------------------------
# Data spine
# ---------------------------------------------------------------------------
class Data:
    """Funding (8h grid) + klines (1h bars, for intra-interval stop detection)."""

    def __init__(self, min_prints: int = 10, load_klines: bool = True):
        self.funding: dict[str, dict[int, tuple[float, float]]] = {}
        self.kl_ts: dict[str, list[int]] = {}
        self.kl_hi: dict[str, list[float]] = {}
        self.kl_lo: dict[str, list[float]] = {}
        # MARK price bars -- what the exchange actually evaluates the stop against.
        self.mk_ts: dict[str, list[int]] = {}
        self.mk_hi: dict[str, list[float]] = {}
        self.mk_lo: dict[str, list[float]] = {}
        self.mark_symbols: set[str] = set()
        self._load_funding(min_prints)
        if load_klines:
            self._load_klines()
        self.times = sorted({t for d in self.funding.values() for t in d})

    @staticmethod
    def _parse_funding_row(row):
        """(t_ms, rate, px) from a funding row, or None.

        storage/funding_cache holds THREE incompatible layouts, discovered 2026-08-06 after the
        universe silently collapsed from ~280 symbols to 92:

          A  1720022400000,0.00010000,60178.96  -- original: time, rate, markPrice
          B  symbol,fundingTime,fundingRate,markPrice,rateType  (header) then symbol-first rows
          C  both of the above glued SIDE BY SIDE, so a row reads
             ",,,BTCUSDT,1691452800000.0,0.00010000,,Regular" -- the first three columns empty

        The old parser read columns 0,1,2 unconditionally and swallowed the ValueError, so layouts
        B and C produced no usable rows and their symbols fell below min_prints and vanished. No
        error, no warning: 513 of 605 files simply stopped existing as far as every backtest was
        concerned. Layout is now detected per row instead of assumed.
        """
        # Layout C: leading empties, real data in the trailing symbol-first group.
        if len(row) >= 8 and not row[0].strip():
            row = row[3:]
        if not row:
            return None
        head = row[0].strip()
        if head and not head[0].isdigit():
            # Layout B: symbol, fundingTime, fundingRate, markPrice, rateType
            if len(row) < 4:
                return None
            try:
                return int(float(row[1])), float(row[2]), float(row[3])
            except (ValueError, IndexError):
                return None
        if len(row) < 3:
            return None
        try:
            return int(float(row[0])), float(row[1]), float(row[2])
        except (ValueError, IndexError):
            return None

    def _load_funding(self, min_prints: int) -> None:
        files = [fn for fn in os.listdir(FUNDING_DIR) if fn.endswith('.csv')]
        dropped = []
        for fn in files:
            d = {}
            with open(os.path.join(FUNDING_DIR, fn), encoding='utf-8-sig') as f:
                for row in csv.reader(f):
                    parsed = self._parse_funding_row(row)
                    if parsed is None:
                        continue
                    t, rate, px = parsed
                    if px > 0:
                        d[round(t / H8) * H8] = (rate, px)
            if len(d) >= min_prints:
                self.funding[fn[:-4]] = d
            else:
                dropped.append((fn[:-4], len(d)))

        self.funding_files_seen = len(files)
        self.funding_symbols_dropped = dropped
        # SILENT DATA LOSS IS THE ENEMY. A loader that quietly keeps 15% of its input produces a
        # backtest that looks completely normal and answers a question nobody asked. If a material
        # share of the universe fails to load, say so loudly rather than returning a tidy number.
        if files and len(dropped) > 0.05 * len(files):
            raise RuntimeError(
                'funding cache: %d of %d symbols failed to load (>5%%). This silently shrank the '
                'universe from ~%d to %d and every result computed on it is answering a different '
                'question. Examples: %s'
                % (len(dropped), len(files), len(files), len(self.funding),
                   ', '.join('%s(%d rows)' % x for x in dropped[:5])))

    def _load_klines(self) -> None:
        for sym in self.funding:
            p = os.path.join(KLINE_DIR, sym + '_1h.csv')
            if not os.path.exists(p):
                continue
            ts, hi, lo = [], [], []
            with open(p, encoding='utf-8-sig') as f:
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) < 6:
                        continue
                    try:
                        ts.append(int(parts[0])); hi.append(float(parts[3])); lo.append(float(parts[4]))
                    except ValueError:
                        continue
            if ts:
                self.kl_ts[sym], self.kl_hi[sym], self.kl_lo[sym] = ts, hi, lo
        self._load_mark_klines()

    def _load_mark_klines(self) -> None:
        """MARK price bars, which is what the live catastrophe stop actually triggers on.

        Ordinary klines are LAST price. The exchange evaluates the stop against MARK. They are
        different series, so detecting stop touches on last-price high/low substitutes one for the
        other and biases every stop rate, win rate and per-trade figure the bench produces -- in a
        known direction but an unknown size. This was written up as unmodellable; it was not, it was
        a download (product/tools/download_mark_price_klines.py).

        Where a symbol has mark bars they REPLACE last-price bars for stop detection. Where it does
        not, the last-price series is still used and the symbol is counted, so the share of the
        result still resting on the substitution is a reported number rather than an assumption.
        """
        if not os.path.isdir(MARK_DIR):
            self.mark_symbols = set()
            return
        loaded = set()
        for sym in self.funding:
            p = os.path.join(MARK_DIR, sym + '_1h.csv')
            if not os.path.exists(p):
                continue
            ts, hi, lo = [], [], []
            with open(p, encoding='utf-8-sig') as f:
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) < 6:
                        continue
                    try:
                        ts.append(int(parts[0])); hi.append(float(parts[2])); lo.append(float(parts[3]))
                    except ValueError:
                        continue
            if ts:
                self.mk_ts[sym], self.mk_hi[sym], self.mk_lo[sym] = ts, hi, lo
                loaded.add(sym)
        self.mark_symbols = loaded

    def resolve_bars(self, sym: str, t0: int, entry_px: float, is_short: bool,
                     stop_bps: float, take_profit_bps: float, t_end: int):
        """Walk 1h bars and report which level was reached first: stop, take-profit, or neither.

        Returns (reason, ms) with reason in {'stop', 'take-profit', None}.

        PESSIMIST RULE ON AMBIGUOUS BARS. A single bar's high and low can both breach -- the stop on
        one side and the target on the other -- and OHLC cannot say which happened first. This assumes
        the STOP fired. That is rule 1 of this file: anything unmodelled must push results down. The
        opposite assumption would manufacture winners out of exactly the volatile bars where a real
        stop is most likely to have been swept.
        """
        ts, hi, lo, _src = self.stop_series(sym, t0, t_end)
        if ts is None:
            return None, None
        i, j = bisect.bisect_left(ts, t0), bisect.bisect_right(ts, t_end)
        for b in range(i, j):
            adverse = ((hi[b] - entry_px) if is_short else (entry_px - lo[b])) / entry_px * 10000.0
            favour = ((entry_px - lo[b]) if is_short else (hi[b] - entry_px)) / entry_px * 10000.0
            if stop_bps > 0 and adverse >= stop_bps:
                return 'stop', ts[b]
            if take_profit_bps > 0 and favour >= take_profit_bps:
                return 'take-profit', ts[b]
        return None, None

    def funding_keys(self, sym: str) -> list[int]:
        """Sorted print timestamps for a symbol, cached. Lets a signal be read AS OF any moment.

        Built lazily and kept, because an as-of lookup runs once per symbol per evaluation and
        re-sorting 3000 keys inside that loop would dominate the simulation.
        """
        cache = getattr(self, '_fkeys', None)
        if cache is None:
            cache = self._fkeys = {}
        ks = cache.get(sym)
        if ks is None:
            ks = cache[sym] = sorted(self.funding.get(sym) or ())
        return ks

    def price_at(self, sym: str, t: int):
        """Close-ish price at time t from the series that COVERS t (mark preferred), or None.

        Needed because every hypothesis this project has ever tested exits on a FUNDING PRINT, so the
        shortest testable horizon was 8 hours and the shortest ever actually tried was 32. Exiting on
        a price bar instead removes that floor. See _trade_hours.

        IT USED TO ASK stop_series WITH NO WINDOW, WHICH IS THE ONE CALL THAT SKIPS THE COVERAGE
        CHECK (fixed 2026-08-22). `stop_series(sym)` with no t0/t_end takes an early branch that
        returns the mark series on mere PRESENCE -- the exact behaviour the 2026-08-14 fix removed
        from the windowed path after a 331-hour-dead mark cache silently turned the stop off. Having
        skipped it, the bisect below then CLAMPS: past the end of the series it returns the final bar
        forever, so asking a year beyond the cache hands back a price rather than None. In
        `_trade_hours` that prices an exit at a frozen quote and books the difference as a return.

        Measured before changing it, because a guard with a hole is not the same as a live
        corruption: 85 symbols have a mark series ending more than a day before their klines, 18 of
        them in the DEEP tradeable universe, 25 symbol-days in total -- all of it ordinary refresh
        lag at the very end of the window. So the cost today is small and the exposure is not: this
        is precisely the shape that cost two weeks of silently unstopped trades once already.

        The fix asks for the window. Where mark does not reach t the klines usually do, so this
        SUBSTITUTES better data rather than dropping the observation, and returns None only when
        neither series covers t -- which callers already handle.
        """
        ts, hi, lo, _src = self.stop_series(sym, t, t)
        if ts is None or not ts:
            return None
        i = bisect.bisect_right(ts, t) - 1
        if i < 0 or i >= len(hi):
            return None
        return (hi[i] + lo[i]) / 2.0

    @staticmethod
    def _covers(ts, t0, t_end) -> bool:
        return bool(ts) and ts[0] <= t0 and ts[-1] >= t_end

    def stop_series(self, sym: str, t0: int | None = None, t_end: int | None = None):
        """(times, highs, lows, source) to evaluate the stop against -- mark price when we have it.

        COVERAGE, NOT MERE PRESENCE (2026-08-14). This used to prefer the mark series whenever the
        symbol appeared in it at all, and the callers then bailed out with "no stop" if the series did
        not reach t_end. mark_price_cache had by then been dead for 331 hours while kline_cache stayed
        current, so for every trade in the last two weeks the bench picked a series that stopped in
        July, found no breach in a window it did not cover, and booked the position as surviving to
        hold-expiry. A stale cache silently turned the stop off.

        That is the same permissive-on-missing-data failure this file's own stop_hit_ms docstring
        warns about, arriving through the series CHOICE rather than the check. So the choice is made
        against the window: the mark series is preferred only where it actually spans the trade, the
        last-price series is the stated fallback, and when neither spans it the answer is 'none' --
        which callers must treat as unmeasurable, never as unstopped.
        """
        if t0 is None or t_end is None:
            if sym in self.mk_ts:
                return self.mk_ts[sym], self.mk_hi[sym], self.mk_lo[sym], 'mark'
            if sym in self.kl_ts:
                return self.kl_ts[sym], self.kl_hi[sym], self.kl_lo[sym], 'last'
            return None, None, None, 'none'
        if sym in self.mk_ts and self._covers(self.mk_ts[sym], t0, t_end):
            return self.mk_ts[sym], self.mk_hi[sym], self.mk_lo[sym], 'mark'
        if sym in self.kl_ts and self._covers(self.kl_ts[sym], t0, t_end):
            return self.kl_ts[sym], self.kl_hi[sym], self.kl_lo[sym], 'last'
        return None, None, None, 'none'

    def stop_coverage(self, sym: str, t0: int, t_end: int) -> str:
        """'mark' | 'last' | 'none' -- which series can honestly answer the stop over this window."""
        return self.stop_series(sym, t0, t_end)[3]

    def has_klines(self, sym: str) -> bool:
        return sym in self.kl_ts

    def stop_hit_ms(self, sym: str, t0: int, entry_px: float, is_short: bool,
                    stop_bps: float, t_end: int) -> int | None:
        """First 1h bar whose adverse EXTREME breaches the stop. None if never, or no kline data.

        Returns None when klines are missing -- callers must decide. Never silently assume 'survived',
        which is exactly the optimistic failure this whole file exists to prevent.
        """
        if stop_bps <= 0:
            return None
        # Mark price when available: it is the series the exchange evaluates the stop against.
        # Falls back to last-price klines, which is a substitution, not an equivalence.
        ts, hi, lo, _src = self.stop_series(sym, t0, t_end)
        if ts is None:
            return None
        i, j = bisect.bisect_left(ts, t0), bisect.bisect_right(ts, t_end)
        for b in range(i, j):
            adv = ((hi[b] - entry_px) if is_short else (entry_px - lo[b])) / entry_px * 10000.0
            if adv >= stop_bps:
                return ts[b]
        return None


METRICS_DIR = os.path.join(APEX, 'storage', 'binance_oi_cache')


class MetricsData:
    """Binance daily `metrics`: open interest, trader positioning, taker buy/sell balance.

    PARSED BY COLUMN NAME, NOT POSITION, and that is the whole design. storage/binance_oi_cache holds
    FOUR incompatible layouts:

        8 col, time first (SECONDS)  timestamp_ms,symbol,sumOpenInterest,...        100 files
        9 col, symbol first          symbol,sumOpenInterest,...,timestamp_ms,...    278 files
       10 col, symbol first          same plus topTraderLongShortRatio_position     195 files
        7 col, time first (MILLIS)   timestamp_ms,sumOpenInterest,...                32 files

    Column order differs, column count differs, and the epoch unit differs between files -- seconds in
    one layout, milliseconds in another. A positional parser reading this gets 100 of 605 symbols and
    says nothing, which is precisely what happened: an exploration was run on 100 symbols in the
    belief that the other 505 were empty, and the plan that followed was to DOWNLOAD data already
    sitting on disk.

    Every one of these files has a header naming its columns. Reading the header costs one line and
    makes the loader immune to the fifth layout when it appears. Position-based parsing has now cost
    this project the funding cache (513 of 605 symbols lost silently) and this one; the lesson is not
    "detect the layouts", it is "stop guessing where the column is".
    """

    WANTED = {
        'sumopeninterestvalue': 'oi_value',
        'toptraderlongshortratio_account': 'toptrader_ratio',
        'globallongshortratio_account': 'crowd_ratio',
        'takerbuysellvolratio': 'taker_buy_sell',
    }

    # Parsing binance_oi_cache from source costs 272 SECONDS, and every research script that touches
    # positioning data paid it on every run. Measured 2026-08-07 while profiling why a day of
    # exploration took hours: the actual screening of one hypothesis over full history is 2.1s, so
    # load time was ~130x the cost of the thing it enabled. That is the whole reason a day produced 26
    # hypotheses instead of several hundred -- not the maths, not the stop resolution, just paying a
    # four-minute toll per script.
    #
    # The cache is keyed on the directory's file count and newest mtime, so adding or refreshing any
    # metrics file invalidates it automatically. A stale cache here would silently feed old
    # positioning data into new research, which is worse than the 272 seconds -- hence a key that
    # cannot be forgotten rather than a manual --refresh flag.
    # DOWNSAMPLED AT LOAD, and this is the change that actually mattered. The files are named
    # `SYMBOL_1h.csv` and are not hourly: consecutive timestamps are 300 SECONDS apart -- five
    # minutes, corrected 2026-08-23 from the 900 this comment used to claim, measured across a
    # 40-symbol sample. The discard is therefore 95 of every 96 observations, not 31 of 32. 0GUSDT
    # alone carries 100,588 observations. Across 605 symbols that is ~240M floats, a 4.4 GB pickle
    # and 164 seconds to load even from cache.
    #
    # Every consumer of this data queries it the way `_metric` does -- bisect to the last observation
    # at or before t -- on an 8h funding grid. Sub-8h granularity is therefore invisible to every
    # question the bench can ask, and we were paying 96x in memory and load time for resolution
    # nothing reads. Keeping the LAST observation in each bucket is exactly what a query at that
    # bucket would have returned, so this loses nothing rather than approximating.
    #
    # The resolution is part of the cache key: asking for finer data rebuilds rather than silently
    # returning the coarse cache. If a future hypothesis genuinely needs 5-minute positioning, pass
    # resolution_ms=HOUR (or less) and it will be there.
    #
    # ONE FINALLY DID, 2026-08-23. The claim above -- that keeping the last observation in a bucket
    # "loses nothing rather than approximating" -- is exactly true for a LEVEL query and silently
    # false for anything about the PATH. Measured: within-bucket OI range is 1.99x the 8h-to-8h step,
    # so two thirds of open-interest movement never reaches any hypothesis this bench can pose, and
    # all ~3,681 positioning trials in the ledger asked only about levels and differences of levels.
    # `oi_churn.py` reads the raw files at native resolution for the two quantities that are
    # undefined at 8h: how far OI travelled inside the window, and how much of that travel it kept.
    CACHE = os.path.join(APEX, 'storage', 'research', 'metrics_cache.pkl')

    def __init__(self, min_rows: int = 500, use_cache: bool = True, resolution_ms: int = H8):
        self.series: dict[str, tuple[list[int], dict[str, list[float]]]] = {}
        self.files_seen = 0
        self.dropped: list[tuple[str, str]] = []
        self.resolution_ms = max(1, int(resolution_ms))
        if use_cache and self._load_cache(min_rows):
            return
        self._load(min_rows)
        self._downsample()
        if use_cache:
            self._save_cache(min_rows)

    def _downsample(self) -> None:
        """Keep the last observation in each resolution bucket. Identical to what a query returns."""
        r = self.resolution_ms
        if r <= 1:
            return
        for sym, (times, cols) in list(self.series.items()):
            keep = []
            for i, t in enumerate(times):
                if i + 1 == len(times) or (times[i + 1] // r) != (t // r):
                    keep.append(i)
            if len(keep) == len(times):
                continue
            self.series[sym] = ([times[i] for i in keep],
                                {k: [v[i] for i in keep] for k, v in cols.items()})

    def _dir_key(self, min_rows: int):
        if not os.path.isdir(METRICS_DIR):
            return None
        names = [f for f in os.listdir(METRICS_DIR) if f.endswith('.csv')]
        newest = 0.0
        for f in names:
            try:
                newest = max(newest, os.path.getmtime(os.path.join(METRICS_DIR, f)))
            except OSError:
                pass
        return (len(names), round(newest, 3), min_rows, self.resolution_ms,
                tuple(sorted(self.WANTED.items())))

    def _load_cache(self, min_rows: int) -> bool:
        key = self._dir_key(min_rows)
        if key is None or not os.path.exists(self.CACHE):
            return False
        try:
            with open(self.CACHE, 'rb') as f:
                blob = pickle.load(f)
        except Exception:
            return False                        # unreadable cache is simply not used; never guessed at
        if blob.get('key') != key:
            return False
        self.series = blob['series']
        self.files_seen = blob['files_seen']
        self.dropped = blob['dropped']
        return True

    def _save_cache(self, min_rows: int) -> None:
        key = self._dir_key(min_rows)
        if key is None:
            return
        try:
            os.makedirs(os.path.dirname(self.CACHE), exist_ok=True)
            tmp = self.CACHE + '.tmp'
            with open(tmp, 'wb') as f:
                pickle.dump({'key': key, 'series': self.series, 'files_seen': self.files_seen,
                             'dropped': self.dropped}, f, protocol=4)
            os.replace(tmp, self.CACHE)
        except Exception:
            pass                                # a cache that cannot be written must not break a run

    @staticmethod
    def _to_ms(v: float) -> int:
        # Seconds if it lands before ~2001 when read as milliseconds.
        return int(v * 1000) if v < 100_000_000_000 else int(v)

    def _load(self, min_rows: int) -> None:
        if not os.path.isdir(METRICS_DIR):
            return
        for fn in os.listdir(METRICS_DIR):
            if not fn.endswith('.csv'):
                continue
            self.files_seen += 1
            sym = fn.replace('_1h.csv', '').replace('.csv', '')
            path = os.path.join(METRICS_DIR, fn)
            with open(path, encoding='utf-8-sig') as f:
                header = f.readline().rstrip('\n').split(',')
                idx = {}
                t_at = None
                for i, name in enumerate(header):
                    key = name.strip().lower()
                    if key in ('timestamp_ms', 'create_time', 'timestamp'):
                        t_at = i
                    elif key in self.WANTED:
                        idx[self.WANTED[key]] = i
                if t_at is None or 'toptrader_ratio' not in idx:
                    self.dropped.append((sym, 'header lacks timestamp or positioning columns'))
                    continue
                ts: list[int] = []
                cols: dict[str, list[float]] = {k: [] for k in idx}
                for line in f:
                    p = line.rstrip('\n').split(',')
                    if len(p) <= t_at:
                        continue
                    try:
                        t = self._to_ms(float(p[t_at]))
                    except ValueError:
                        continue
                    row = {}
                    ok = True
                    for k, i in idx.items():
                        try:
                            row[k] = float(p[i]) if i < len(p) and p[i].strip() else float('nan')
                        except ValueError:
                            ok = False
                            break
                    if not ok:
                        continue
                    ts.append(t)
                    for k, v in row.items():
                        cols[k].append(v)
            if len(ts) >= min_rows:
                order = sorted(range(len(ts)), key=lambda i: ts[i])
                self.series[sym] = ([ts[i] for i in order],
                                    {k: [v[i] for i in order] for k, v in cols.items()})
            else:
                self.dropped.append((sym, '%d rows' % len(ts)))

    def value_at(self, sym: str, feature: str, t: int):
        s = self.series.get(sym)
        if not s:
            return None
        ts, cols = s
        vals = cols.get(feature)
        if not vals:
            return None
        i = bisect.bisect_right(ts, t) - 1
        if i < 0 or i >= len(vals):
            return None
        v = vals[i]
        return None if v != v else v          # NaN check


# ---------------------------------------------------------------------------
# Signals -- a hypothesis is a function, not an engine (rule 3)
# ---------------------------------------------------------------------------
def funding_signal(threshold_bps: float = 3.0, invert: bool = False):
    """|funding| >= threshold. invert=False collects funding (fade the crowd);
    invert=True takes the paying side (ride the crowd)."""
    def sig(data: Data, sym: str, t: int):
        f = data.funding[sym].get(t)
        if not f:
            return 0
        rate_bps = f[0] * 10000.0
        if abs(rate_bps) < threshold_bps:
            return 0
        short_side = rate_bps > 0
        if invert:
            short_side = not short_side
        return -1 if short_side else +1
    sig.__name__ = f'funding(thr={threshold_bps},invert={invert})'
    return sig


def funding_signal_asof(threshold_bps: float = 3.0, invert: bool = False, max_age_h: int = 8):
    """Same rule, but readable at ANY timestamp -- not only on the 8h funding grid.

    THE CONSTRAINT THIS REMOVES. `funding_signal` does `data.funding[sym].get(t)`, an exact-key
    lookup into a dict whose keys are funding prints. Ask it at 03:00 and it returns 0, so every
    signal in this project has been silently unevaluable anywhere except an 8h boundary. That is not
    a modelling choice, it is a dict lookup -- and it is half of why every hypothesis ever tested
    rebalances every 8h.

    A live system does not have this problem: the last published rate is simply the current rate
    until the next print. This reads it that way -- the most recent print AT OR BEFORE t, refused if
    it is staler than max_age_h so a delisted symbol's final print cannot haunt the rest of history.

    Strictly backward-looking by construction: bisect_right minus one can never return a print
    stamped later than t.
    """
    def sig(data: Data, sym: str, t: int):
        prints = data.funding.get(sym)
        if not prints:
            return 0
        keys = data.funding_keys(sym)
        i = bisect.bisect_right(keys, t) - 1
        if i < 0:
            return 0
        k = keys[i]
        if t - k > max_age_h * HOUR:
            return 0                      # stale: no live system would act on this
        rate_bps = prints[k][0] * 10000.0
        if abs(rate_bps) < threshold_bps:
            return 0
        short_side = rate_bps > 0
        if invert:
            short_side = not short_side
        return -1 if short_side else +1
    sig.__name__ = f'funding_asof(thr={threshold_bps},invert={invert})'
    return sig


# ---------------------------------------------------------------------------
# Engine
# ---------------------------------------------------------------------------
# Sentinel so a cached None -- an unmeasurable trade, which is a real and common answer -- is
# distinguishable from a cache miss. Using None for both would re-resolve every unmeasurable trade
# on every pass, i.e. exactly the trades that are most expensive to decide.
_MISS = object()


class Bench:
    def __init__(self, data: Data | None = None):
        self.data = data or Data()
        # THE CACHE LIVES ON `Data`, NOT ON `Bench`, and that placement is the whole point.
        #
        # portfolio_sim.simulate() constructs a fresh Bench on every call while REUSING the Data it is
        # handed, so a cache owned by Bench is built and thrown away once per configuration -- which
        # is exactly what a sweep does not need. Measured before this move: three configs that resolve
        # identical trades ran 7.1s / 3.4s / 3.8s, and the improvement was a warm process, not the
        # cache. Data is the object a sweep actually shares, and it is immutable for the life of the
        # process, which is what makes hanging mutable state off it safe.
        if not hasattr(self.data, '_trade_cache'):
            self.data._trade_cache = {}
            self.data._trade_cache_hits = 0
            self.data._trade_cache_misses = 0

    def trade_cache_stats(self) -> tuple[int, int, float]:
        """(hits, misses, hit rate). Worth printing at the end of a sweep: a hit rate near zero means
        the sweep is moving hold/stop on every step and the cache is buying nothing."""
        h, m = self.data._trade_cache_hits, self.data._trade_cache_misses
        return h, m, (h / (h + m) if (h + m) else 0.0)

    def _trade(self, sym: str, t0: int, side: int, hold: int, stop_bps: float,
               require_klines: bool, take_profit_bps: float = 0.0) -> tuple[float, str] | None:
        """Returns (net_bps, close_reason) for one position, or None if unmeasurable.

        MEMOISED (2026-08-15), and the reason is arithmetic rather than taste. Resolving one trade
        walks 1h bars and sums carry; a full pass over the universe is ~2M of them. A parameter sweep
        then repeats that pass per configuration -- but MOST AXES DO NOT CHANGE A SINGLE TRADE.
        slots, risk_pct, net_limit_pct, max_gross_pct and min_notional are all portfolio-construction
        knobs applied AFTER resolution; only thr, hold and stop alter what this function returns.

        The 24-configuration sweep run on 2026-08-14 therefore resolved the same trades roughly six
        times over and cost about three hours. The cache is keyed on every input that can change the
        answer, so it is exact, not an approximation -- and `Data` is immutable for the life of a
        process, which is what makes that safe.

        Memory is bounded by clearing when the key set changes shape rather than by growing forever:
        a sweep that moves hold or stop starts a fresh generation instead of accumulating every one.
        """
        # THE COST MODEL IS AN INPUT AND IT WAS NOT IN THE KEY (fixed 2026-08-23).
        #
        # The docstring above says this is "keyed on every input that can change the result". It was
        # not: `_trade_uncached` returns `-stop_bps + carry - CostModel.round_trip(...)`, so stop
        # slippage and every fee change the value, and none of them were in the key. A process that
        # priced trades, then called `load_calibration()` or altered a fee, kept being served the old
        # numbers silently -- and the docstring asserted that could not happen.
        #
        # Found by triggering it: comparing the incumbent at 35 bps stop slippage against the
        # measured 109.6 returned IDENTICAL CAGR, Sharpe, drawdown and t_NW to two decimal places,
        # because the first pass filled the cache and the second read it. A cost change of +74.6 bps
        # on every stop exit moving nothing is not a result, it is a stale read.
        #
        # The cache lives on `data`, not on the Bench instance, so a fresh Bench does not clear it --
        # which is what makes this survive across `simulate()` calls that share one Data.
        #
        # Costs nothing in normal use: these are constants within a run, so the tuple is identical on
        # every call and the hit rate is unchanged. It only bites when the cost model actually moves,
        # which is exactly when the old key was wrong.
        cost_key = (CostModel.STOP_SLIPPAGE_BPS, CostModel.MAKER_FEE_BPS,
                    CostModel.TAKER_FEE_BPS, CostModel.ENTRY_ADVERSE_SELECTION_BPS)
        key = (sym, t0, side, hold, stop_bps, require_klines, take_profit_bps, cost_key)
        data = self.data
        cache = data._trade_cache
        hit = cache.get(key, _MISS)
        if hit is not _MISS:
            data._trade_cache_hits += 1
            return hit
        data._trade_cache_misses += 1
        out = self._trade_uncached(sym, t0, side, hold, stop_bps, require_klines, take_profit_bps)
        # A sweep over portfolio knobs reuses one shape and stays cached; a sweep over hold/stop turns
        # the set over. Cap it so a long multi-shape run cannot climb without limit.
        if len(cache) >= self.TRADE_CACHE_MAX:
            cache.clear()
        cache[key] = out
        return out

    TRADE_CACHE_MAX = 4_000_000

    def _trade_uncached(self, sym: str, t0: int, side: int, hold: int, stop_bps: float,
                        require_klines: bool, take_profit_bps: float = 0.0) -> tuple[float, str] | None:
        d = self.data.funding[sym]
        f0 = d.get(t0)
        if not f0 or f0[1] <= 0:
            return None
        t_end = t0 + hold * H8
        fe = d.get(t_end)
        if not fe:
            return None
        is_short = side < 0
        entry_px = f0[1]

        # Rule 1: if we cannot see intra-interval price, we cannot honestly claim the stop held.
        #
        # Checked against THIS TRADE'S WINDOW, not against the symbol (2026-08-14). has_klines only
        # asked whether the last-price cache holds the symbol at all -- while the stop is evaluated on
        # the MARK series wherever one exists. A symbol with current klines and a mark series that
        # died in July passed this guard and was then measured against bars that stopped before the
        # trade began, which returns "no stop" and books a full-hold winner. See Data.stop_series.
        if require_klines and stop_bps > 0 and self.data.stop_coverage(sym, t0, t_end) == 'none':
            return None

        # TAKE-PROFIT (2026-08-07). Until now the system had NO profit target anywhere: a position
        # was held its full duration whatever happened in between. The live journal records
        # maxFavorableBps, and the first few closes carrying it gave back about a third of their best
        # point before expiry -- n=3, so directional only, which is exactly why this belongs in the
        # bench where there are 20,000 trades instead of three.
        if take_profit_bps > 0:
            reason, hit_ms = self.data.resolve_bars(sym, t0, entry_px, is_short, stop_bps,
                                                    take_profit_bps, t_end)
            if reason is not None:
                k_done = int((hit_ms - t0) // H8)
                carry = sum((d[t0 + k * H8][0] * (1 if is_short else -1) * 10000.0)
                            for k in range(1, k_done + 1) if (t0 + k * H8) in d)
                if reason == 'stop':
                    return self.combine(-stop_bps, carry, 'stop')
                # A target exit rests as a maker: it is a limit order sitting where price came to us,
                # not a panic exit chasing a fleeing book, so it pays the maker leg and no slippage.
                return self.combine(take_profit_bps, carry, 'take-profit')
        else:
            stop_ms = self.data.stop_hit_ms(sym, t0, entry_px, is_short, stop_bps, t_end)
            if stop_ms is not None:
                k_done = int((stop_ms - t0) // H8)
                carry = sum((d[t0 + k * H8][0] * (1 if is_short else -1) * 10000.0)
                            for k in range(1, k_done + 1) if (t0 + k * H8) in d)
                return self.combine(-stop_bps, carry, 'stop')

        carry = sum((d[t0 + k * H8][0] * (1 if is_short else -1) * 10000.0)
                    for k in range(1, hold + 1) if (t0 + k * H8) in d)
        exit_px = fe[1]
        price = ((entry_px - exit_px) if is_short else (exit_px - entry_px)) / entry_px * 10000.0
        return self.combine(price, carry, 'hold-expiry')

    # ---- ONE ARITHMETIC, TWO VIEWS ----------------------------------------------------------------
    @staticmethod
    def combine(price_bps: float, carry_bps: float, reason: str) -> tuple[float, str]:
        """net = price + carry - the cost of exiting THAT way. The one place those three terms meet.

        WHY IT IS A FUNCTION (2026-08-31). The same three-term sum was written out four times in
        `_trade_uncached` alone, and again in `_trade_hours` and in `checkpoint_decompose`. Every copy
        had to remember that a stop pays `round_trip('stop')` -- which carries the measured 109.6 bps
        slippage -- while a hold-expiry or a resting take-profit pays `round_trip('hold')`. That is
        precisely the rule that gets one copy missed during a cost recalibration and produces a table
        nobody can reconcile.

        It exists now because the definitive account null needs the three terms APART: permuting a
        strategy's price predictability while holding its carry fixed means substituting the price
        component and re-combining, which is impossible while the sum lives only inline.
        """
        cost = CostModel.round_trip('stop') if reason == 'stop' else CostModel.round_trip('hold')
        return price_bps + carry_bps - cost, reason

    def trade_components(self, sym: str, t0: int, side: int, hold: int, stop_bps: float,
                         require_klines: bool = True, take_profit_bps: float = 0.0):
        """(price_bps, carry_bps, reason) for one trade, or None wherever `_trade` returns None.

        RECONSTRUCTED FROM THE COMBINED RESULT, NOT RE-DERIVED, and that choice is the point.
        `checkpoint_decompose` re-derives this same arithmetic deliberately, with a comment saying
        that any divergence between it and the gate is a bug in that file. A third independent copy
        for the null would be a third chance to diverge during the next cost change, so this inverts
        `combine()` using the cost rule that produced the number and recomputes only carry -- which
        is a pure function of the symbol's own prints, the side, and the exit time.
        """
        out = self._trade(sym, t0, side, hold, stop_bps, require_klines, take_profit_bps)
        if out is None:
            return None
        net, reason = out
        cost = CostModel.round_trip('stop') if reason == 'stop' else CostModel.round_trip('hold')
        gross = net + cost                      # price + carry
        d = self.data.funding.get(sym, {})
        is_short = side < 0
        if reason == 'stop':
            f0 = d.get(t0)
            entry_px = f0[1] if f0 else None
            stop_ms = (self.data.stop_hit_ms(sym, t0, entry_px, is_short, stop_bps,
                                             t0 + hold * H8) if entry_px else None)
            k_done = int((stop_ms - t0) // H8) if stop_ms is not None else hold
        else:
            k_done = hold
        carry = sum((d[t0 + k * H8][0] * (1 if is_short else -1) * 10000.0)
                    for k in range(1, k_done + 1) if (t0 + k * H8) in d)
        return gross - carry, carry, reason

    def _trade_hours(self, sym: str, t0: int, side: int, hours: int, stop_bps: float):
        """One position held for `hours`, exiting on a PRICE BAR rather than a funding print.

        WHY THIS EXISTS. Every hypothesis in the trials ledger -- all 206 of them -- holds for 32, 48
        or 64 hours. The horizon has never been varied outside that band, and not by choice: _trade
        exits on the funding print at t0 + hold*8h, so 8 hours was the floor and 32 the shortest ever
        run.

        That matters more than it sounds. The positioning candidate died today because its returns
        correlated 0.62 with the live edge despite the raw features correlating 0.10 and the signals
        disagreeing 73% of the time. The reason is structural: any long/short basket over the same
        universe, at the same times, held for the same duration, through the same stop, carries the
        same exposure regardless of what it picks inside. A cleverer signal on that construction is
        close to guaranteed to be a duplicate.

        So the search for a second edge is not a search for a better signal, it is a search for a
        DIFFERENT EXPOSURE -- and holding period is the one axis that changes exposure, has never
        been varied, costs nothing, and needs no new data.

        Cost is charged in full per round trip, which bites far harder here: 15 bps has to be earned
        back in an hour rather than over two days. That is the honest arithmetic of short horizons
        and the reason most of this space should die on the cost screen.
        """
        # ENTRY PRICE MUST NOT COME FROM THE FUNDING DICT ALONE. That dict is keyed on 8h print
        # timestamps, so `funding[sym].get(t0)` returns None for ANY t0 that is not on the funding
        # grid -- and this function's entire reason for existing is to leave that grid.
        #
        # Found 2026-08-07 while sweeping ENTRY OFFSET: entering at +2h/+4h/+6h into the interval
        # instead of at the print. Every offset run returned None for every symbol, and the screener
        # dutifully reported "too few rebalances" for 285 of 412 hypotheses. That reads exactly like a
        # negative result and is not one -- the test never ran. A silent None is the most dangerous
        # possible failure in a research engine, because an untested axis and a dead axis produce the
        # same table.
        #
        # The offset axis matters: every hypothesis this project has tested enters precisely at the 8h
        # print, the single most crowded moment in the funding cycle. price_at reads the 1h klines,
        # which have been on disk the whole time.
        f0 = self.data.funding.get(sym, {}).get(t0)
        entry_px = f0[1] if (f0 and f0[1] > 0) else self.data.price_at(sym, t0)
        if entry_px is None or entry_px <= 0:
            return None
        t_end = t0 + hours * HOUR
        is_short = side < 0

        exit_px = self.data.price_at(sym, t_end)
        if exit_px is None or exit_px <= 0:
            return None

        # THE SAME RULE _trade_uncached HAS HAD SINCE 2026-08-14, AND THIS PATH DID NOT (2026-08-27).
        #
        # `stop_hit_ms` returns None for BOTH "the stop was never touched" and "no price series spans
        # this window", and its own docstring says callers must decide. `_trade_uncached` decides:
        # it refuses the trade. This function did not, so an uncoverable window fell through to the
        # hold-expiry branch below and was booked as a position that SURVIVED ITS STOP -- on no data.
        #
        # That matters because of WHICH path each is on. The backtest calls `_trade`; the live gate
        # (`live_checkpoint.compare`) calls THIS. So the one comparison that judges the model against
        # the real account was the one running without the guard, and its blindness surfaced as
        # agreement. Measured on the 177 live trades of funding_momentum_neutral: 14 (7.9%) have no
        # series spanning them, and 1-minute mark bars from Vision confirm 5 of those 14 REALLY
        # STOPPED -- ONTUSDT breached for 408 minutes, ONGUSDT 117, EDENUSDT 118, BMTUSDT 70. Every
        # one was scored as a hold-expiry survivor, in the model's favour, in the gate's own sample.
        #
        # Returning None hands them to the caller's existing unpriced/too-recent split, which already
        # distinguishes "the model cannot see this" from "this trade is newer than the data" and
        # reports both under their own ceilings.
        if stop_bps > 0 and self.data.stop_coverage(sym, t0, t_end) == 'none':
            return None

        stop_ms = self.data.stop_hit_ms(sym, t0, entry_px, is_short, stop_bps, t_end)

        # Funding is charged only at prints STRICTLY inside the window. Below 8h there is usually
        # none, which is part of the point: a short-horizon trade is a pure price bet with no carry
        # to lean on.
        carry = 0.0
        prints = self.data.funding.get(sym, {})
        k = ((t0 // H8) + 1) * H8
        limit = stop_ms if stop_ms is not None else t_end
        while k < limit:
            f = prints.get(k)
            if f:
                carry += f[0] * (1.0 if is_short else -1.0) * 10000.0
            k += H8

        if stop_ms is not None:
            return -stop_bps + carry - CostModel.round_trip('stop'), 'stop'
        price = ((entry_px - exit_px) if is_short else (exit_px - entry_px)) / entry_px * 10000.0
        return price + carry - CostModel.round_trip('hold'), 'hold-expiry'

    def run(self, name: str, signal, *, hold: int = 6, stop_bps: float = 0.0,
            neutral: bool = False, require_klines: bool = True,
            max_per_side: int = 0, log_trial: bool = True) -> dict:
        """Simulate one hypothesis. neutral=True holds equal dollar long vs short each rebalance."""
        data = self.data
        per_trade: list[float] = []
        per_rebalance: list[tuple[int, float]] = []
        reasons: defaultdict[str, int] = defaultdict(int)
        stop_source: defaultdict[str, int] = defaultdict(int)
        last_usable = data.times[-1] - hold * H8

        for t0 in data.times:
            if t0 > last_usable:
                break
            longs, shorts = [], []
            for sym in data.funding:
                side = signal(data, sym, t0)
                if side == 0:
                    continue
                r = self._trade(sym, t0, side, hold, stop_bps, require_klines)
                if r is None:
                    continue
                net, reason = r
                reasons[reason] += 1
                # Which price series decided this trade's stop. A result carried mostly by
                # last-price symbols is still resting on the mark-vs-last substitution, and that
                # has to be visible in the output rather than known only to whoever built the cache.
                # The series that ACTUALLY answered this trade, not the one the symbol happens to own.
                # `sym in data.mk_ts` reported "mark" for every symbol holding any mark bars at all,
                # including trades the mark series did not span -- so the reported substitution share
                # was itself wrong in the safe-looking direction. See Data.stop_series.
                stop_source[data.stop_coverage(sym, t0, t0 + hold * H8)] += 1
                per_trade.append(net)
                (longs if side > 0 else shorts).append(net)
            if max_per_side > 0:
                longs, shorts = longs[:max_per_side], shorts[:max_per_side]
            if neutral:
                # Equal dollar per side is what cancels the common market factor. A rebalance with
                # only one side available is NOT neutral and is skipped rather than silently counted.
                if longs and shorts:
                    per_rebalance.append((t0, 0.5 * statistics.mean(longs) + 0.5 * statistics.mean(shorts)))
            else:
                pool = longs + shorts
                if pool:
                    per_rebalance.append((t0, statistics.mean(pool)))

        res = self._stats(name, per_trade, per_rebalance, reasons,
                          dict(hold=hold, stop_bps=stop_bps, neutral=neutral,
                               signal=getattr(signal, '__name__', 'custom'),
                               require_klines=require_klines, _stop_source=dict(stop_source)))
        if log_trial:
            self._log_trial(res)
        return res

    # -- statistics -------------------------------------------------------

    @staticmethod
    def autocorr(v: list[float], lag: int) -> float:
        if len(v) <= lag + 2:
            return 0.0
        a, b = v[:-lag], v[lag:]
        ma, mb = statistics.mean(a), statistics.mean(b)
        num = sum((p - ma) * (q - mb) for p, q in zip(a, b))
        da = math.sqrt(sum((p - ma) ** 2 for p in a))
        db = math.sqrt(sum((q - mb) ** 2 for q in b))
        return num / (da * db) if da > 0 and db > 0 else 0.0

    @staticmethod
    def newey_west_se(v: list[float], lag: int) -> float:
        """Standard error of the mean that does NOT assume independent observations.

        THE DEFECT THIS REPLACES, measured 2026-08-08. Positions are held 48h and rebalances happen
        every 8h, so consecutive baskets share five sixths of their holding period. Their returns are
        mechanically autocorrelated -- measured on the live edge: lag 1 +0.564, lag 2 +0.265, lag 3
        +0.088, ~0 by lag 4, exactly the decay an overlap produces.

        `stdev/sqrt(n)` assumes those observations are independent. They are not, so it understates
        the standard error and INFLATES every t-stat the project has ever produced. On the live edge:
        naive t = 3.16, Newey-West t = 2.04, an inflation factor of 1.55x. Every entry in the trials
        ledger written before this date carries that inflation.

        Newey-West with Bartlett weights is the standard correction: it adds the autocovariances out
        to `lag`, tapered so the variance estimate stays positive.

        READ THE COMPANION CAVEAT. The multiple-testing bar is wrong in the OPPOSITE direction --
        Sidak assumes independent TRIALS, and 412 features screened on one construction are nowhere
        near independent, so the true bar is below the quoted one. Correcting the t without correcting
        the bar swaps one bias for another. Both numbers move; see Bench.honest_verdict.
        """
        n = len(v)
        if n < 3:
            return float('nan')
        m = statistics.mean(v)
        s2 = sum((x - m) ** 2 for x in v) / n
        for k in range(1, min(lag, n - 1) + 1):
            gk = sum((v[i] - m) * (v[i - k] - m) for i in range(k, n)) / n
            s2 += 2.0 * (1.0 - k / (lag + 1.0)) * gk
        return math.sqrt(max(s2, 1e-18) / n)

    @staticmethod
    def overlap_lag(hold_intervals: int) -> int:
        """How many neighbouring observations a position can overlap with.

        A hold of h steps overlaps the next h-1 baskets, so h-1 is the obvious truncation -- and it is
        NOT ENOUGH. Bartlett weights taper linearly to zero at the truncation point, so the lags that
        carry the overlap are the ones being down-weighted most.

        CALIBRATED against synthetic series whose answer is known: an h-term moving average of iid
        noise has a true SE inflation of exactly sqrt(h). Measured recovery, n=20000:

            h=3  (theory 1.73)   lag h-1: 1.45   2(h-1): 1.56   3(h-1): 1.60   4(h-1): 1.63
            h=6  (theory 2.45)   lag h-1: 2.00   2(h-1): 2.19   3(h-1): 2.26   4(h-1): 2.30
            h=12 (theory 3.46)   lag h-1: 2.82   2(h-1): 3.11   3(h-1): 3.17   4(h-1): 3.18

        The naive truncation recovers only 80-82% of the correction and therefore still inflates t by
        ~20%. 3(h-1) recovers 90-92% and is where the curve flattens; going further buys almost
        nothing and costs precision as the lag approaches n. Residual under-correction is stated
        rather than hidden: t is still slightly optimistic, just no longer by 55%.
        """
        return max(1, (int(hold_intervals) - 1) * 3)

    @staticmethod
    def _t(v: list[float], lag: int = 0) -> tuple[float, float, float]:
        """(mean, se, t). With lag > 0 the se is Newey-West and the t is honest about overlap."""
        if len(v) < 2:
            return (float('nan'),) * 3
        m = statistics.mean(v)
        se = (Bench.newey_west_se(v, lag) if lag > 0
              else statistics.stdev(v) / math.sqrt(len(v)))
        return m, se, (m / se if se else float('nan'))

    def _stats(self, name, per_trade, per_rebalance, reasons, params) -> dict:
        series = [x for _, x in per_rebalance]
        times = [t for t, _ in per_rebalance]

        # OVERLAP-AWARE by default. A 48h hold on an 8h grid means consecutive baskets share five
        # sixths of their life, so `stdev/sqrt(n)` understates the error and inflates t by ~1.55x on
        # the live construction. The naive figure is kept alongside, deliberately, so the size of the
        # correction stays visible instead of a number quietly changing under everyone.
        lag = Bench.overlap_lag(params.get('hold', 1) if isinstance(params, dict) else 1)
        m, se, t = self._t(series, lag)
        _, naive_se, naive_t = self._t(series, 0)

        # IS/OOS by calendar order -- 67/33, the convention used everywhere else in this repo.
        cut = int(len(series) * 0.67)
        is_m, _, is_t = self._t(series[:cut], lag)
        oos_m, _, oos_t = self._t(series[cut:], lag)

        # Quarter-by-quarter: an edge that lives in one quarter is a regime, not an edge.
        by_q: defaultdict[str, list[float]] = defaultdict(list)
        for ts, x in per_rebalance:
            d = datetime.fromtimestamp(ts / 1000, timezone.utc)
            by_q[f'{d.year}Q{(d.month - 1) // 3 + 1}'].append(x)
        quarters = {q: statistics.mean(v) for q, v in sorted(by_q.items())}
        losing_q = sum(1 for v in quarters.values() if v < 0)

        # Bootstrap the mean -- fixed seed so a rerun cannot be cherry-picked.
        rng = random.Random(20260804)
        boots = []
        if len(series) > 1:
            for _ in range(2000):
                boots.append(statistics.mean([series[rng.randrange(len(series))] for _ in series]))
            boots.sort()
        p_le_zero = (sum(1 for b in boots if b <= 0) / len(boots) * 100.0) if boots else float('nan')

        # Tail risk: a positive mean with a fat left tail is how momentum strategies kill accounts.
        srt = sorted(series)
        worst5 = statistics.mean(srt[:max(1, len(srt) // 20)]) if srt else float('nan')

        return dict(
            name=name, params=params, n_trades=len(per_trade), n_rebalances=len(series),
            mean_bps=m, se_bps=se, t_stat=t,
            # Both, always. The naive pair is what every ledger entry before 2026-08-08 contains, so
            # keeping it makes old and new records comparable instead of silently incommensurable.
            t_stat_naive=naive_t, se_bps_naive=naive_se, nw_lag=lag,
            t_inflation=(naive_t / t) if t not in (0.0,) and t == t else float('nan'),
            autocorr_lag1=Bench.autocorr(series, 1),
            is_mean=is_m, is_t=is_t, oos_mean=oos_m, oos_t=oos_t,
            losing_quarters=losing_q, total_quarters=len(quarters), quarters=quarters,
            boot_p5=(boots[100] if boots else float('nan')),
            boot_p95=(boots[1900] if boots else float('nan')),
            prob_mean_le_zero_pct=p_le_zero,
            worst_5pct_mean=worst5,
            close_reasons=dict(reasons),
            stop_price_source=dict(params.get('_stop_source') or {}),
            utc=datetime.now(timezone.utc).isoformat(),
        )

    @staticmethod
    def _log_trial(res: dict) -> None:
        """Rule 5. Every run is a trial. The count is what makes a t-stat interpretable."""
        os.makedirs(os.path.dirname(TRIALS_LEDGER), exist_ok=True)
        with open(TRIALS_LEDGER, 'a', encoding='utf-8') as f:
            f.write(json.dumps({k: v for k, v in res.items() if k != 'quarters'}) + '\n')

    @staticmethod
    def log_screen(name: str, n: int, mean_bps: float, t_stat: float, verdict: str,
                   note: str = '', **extra) -> None:
        """Record a SCREEN in the same ledger as a formal run, because it is the same act.

        Rule 5 above says every run is a trial. Screening runs were treated as exempt on the grounds
        that they "spend no trials" -- they reject on economic floors and on correlation rather than
        on significance, so the reasoning went that they cost nothing. That reasoning is wrong, and it
        was wrong in a way that flattered whoever was doing the screening, which is the tell.

        On 2026-08-07 two screened candidates produced a t-stat that was then USED TO DECIDE:
        premium_vs_funding at t=5.96 and the liquidation filter at t=3.52. Both were nearly acted on.
        A look at the data that can produce an action is a trial whatever the script is called, and
        leaving 26 of them out of the count makes the bar understate how hard we have been looking.

        The cost of honesty here is small and that is the point: Sidak grows logarithmically, so
        206 -> 232 trials moves the bar from 3.665 to about 3.69. There was never anything to gain by
        not logging, only something to lose.
        """
        os.makedirs(os.path.dirname(TRIALS_LEDGER), exist_ok=True)
        rec = {'kind': 'screen', 'name': name, 'n': n, 'mean_bps': mean_bps, 't_stat': t_stat,
               'verdict': verdict, 'note': note,
               'utc': datetime.now(timezone.utc).isoformat()}
        rec.update(extra)
        with open(TRIALS_LEDGER, 'a', encoding='utf-8') as f:
            f.write(json.dumps(rec) + '\n')

    # Maps the live config's names onto the simulator's. Every one of these is a real parameter of
    # the deployed edge; nothing here is a research-only knob.
    _LIVE_KEYS = (('thr', 'thresholdBps'), ('hold', 'holdIntervals'), ('stop', 'catastropheStopBps'),
                  ('max_concurrent', 'maxConcurrent'), ('risk_pct', 'riskPerTradePct'),
                  ('net_limit_pct', 'maxNetExposurePctOfGross'))

    @staticmethod
    def live_config() -> dict:
        """The parameters the account is running RIGHT NOW, read from the file the live system loads.

        WHY THIS EXISTS, AND IT IS THE SECOND TIME IN TWO DAYS. Every research file used to open with
        a hand-copied `LIVE = dict(thr=2.0, ..., max_concurrent=16, ...)`. Shipping slots 24 on
        2026-08-21 made eight of them lie, and commit 66145e06 went round and corrected all eight.
        Reverting to 16 the next day made SIX of them lie again, in the opposite direction, plus two
        that had been switched to simulate 24 as "live". A literal that has to be maintained in nine
        places is not a configuration, it is nine chances to describe a system nobody is running --
        and unlike a stale doc, this one silently changes what gets MEASURED.

        So research reads the config instead. A revert now propagates by itself, and there is no
        version of the tree where the simulator and the account disagree about what the account does.

        REFUSES rather than guesses. Exactly one edge may be enabled; if the file ever carries two,
        picking the first would quietly measure the wrong strategy, which is the failure this whole
        function exists to prevent. Same for a missing key: a default here would be indistinguishable
        from a real value.
        """
        with open(EDGE_LIBRARY, encoding='utf-8-sig') as f:
            lib = json.load(f)
        live = [e for e in (lib.get('edges') or []) if e.get('enabled')]
        if len(live) != 1:
            raise RuntimeError('edge_library.json has %d enabled edges (%s); research cannot pick one'
                               % (len(live), ', '.join(e.get('name', '?') for e in live)))
        e = live[0]
        cfg = {'edge': e.get('name')}
        for ours, theirs in Bench._LIVE_KEYS:
            if theirs not in e:
                raise RuntimeError('enabled edge %s has no %s' % (e.get('name'), theirs))
            cfg[ours] = float(e[theirs])
        gross = (lib.get('risk') or {}).get('maxGrossExposurePct')
        if gross is None:
            raise RuntimeError('edge_library.json risk block has no maxGrossExposurePct')
        cfg['max_gross_pct'] = float(gross)
        cfg['hold'] = int(cfg['hold'])
        cfg['max_concurrent'] = int(cfg['max_concurrent'])
        return cfg

    @staticmethod
    def live_params() -> dict:
        """`live_config()` without the `edge` label -- ready to splat into portfolio_sim.simulate."""
        cfg = Bench.live_config()
        cfg.pop('edge', None)
        return cfg

    @staticmethod
    def assert_pinned(pinned: dict, why: str) -> dict:
        """For a file whose question is deliberately about a HISTORICAL configuration.

        Pinning is legitimate -- rewriting a past measurement to today's parameters silently restates
        it. What is not legitimate is a pin that has stopped being distinguishable from a current
        claim. This prints the divergence, loudly, and returns the pin unchanged.
        """
        cur = Bench.live_params()
        drift = {k: (v, cur.get(k)) for k, v in pinned.items() if k in cur and cur[k] != v}
        if drift:
            print('PINNED, NOT LIVE -- %s' % why)
            for k, (was, now) in sorted(drift.items()):
                print('   %-16s this file uses %-8s   live is %s' % (k, was, now))
        return pinned

    @staticmethod
    def trials_count() -> int:
        if not os.path.exists(TRIALS_LEDGER):
            return 0
        with open(TRIALS_LEDGER, encoding='utf-8') as f:
            return sum(1 for line in f if line.strip())

    @staticmethod
    def honest_verdict(t_nw: float, n_trials: int | None = None,
                       distinct_families: int | None = None) -> dict:
        """Both corrections at once, because applying only one swaps a bias for a bias.

        TWO ERRORS POINT IN OPPOSITE DIRECTIONS and it is dishonest to fix either alone:

          the t is TOO HIGH   overlapping holds make observations dependent; naive se understates the
                              error by ~1.55x on the live 48h/8h construction. Fixed by newey_west_se.

          the bar is TOO HIGH Sidak assumes independent TRIALS. 412 features screened on one
                              construction are not 412 independent looks -- most are near-duplicates
                              of each other, as their 0.33-0.75 mutual return correlations show. The
                              effective count is far smaller, so the real bar sits below the quoted
                              one.

        There is no closed form for the second. `distinct_families` is a caller-supplied honest guess
        at how many genuinely different constructions have been tried, and the result is reported as a
        RANGE between that and the raw count. A verdict is only safe when it survives BOTH ends.

        The right answer is not a better formula -- it is the empirical null: run the entire search on
        permuted data and see what the best t looks like when nothing is there. Until that exists this
        returns a range and says so.
        """
        n = n_trials if n_trials is not None else Bench.trials_count()
        strict = Bench.deflated_threshold(n)
        fams = distinct_families if distinct_families else max(1, n // 20)
        lenient = Bench.deflated_threshold(fams)
        if t_nw >= strict:
            verdict = 'CLEARS both ends of the bar'
        elif t_nw < lenient:
            verdict = 'FAILS even the lenient end'
        else:
            verdict = 'INSIDE the uncertainty band -- not established, not refuted'
        return {'t_nw': t_nw, 'trials': n, 'bar_strict': strict,
                'assumed_families': fams, 'bar_lenient': lenient, 'verdict': verdict}

    @staticmethod
    def current_bar() -> tuple[int, float]:
        """(trials so far, the bar a result must clear today). Never hardcode the number.

        Four scripts written on 2026-08-07 pasted `DEFLATED_BAR = 3.66` as a constant instead of
        calling this. The value happened to be right on the day it was typed, which is exactly what
        makes a hardcoded bar dangerous: it is indistinguishable from a live one until the ledger
        grows and it silently becomes too lenient. The whole purpose of the ledger is that the bar
        RISES as we look more.
        """
        n = Bench.trials_count()
        return n, Bench.deflated_threshold(n)

    @staticmethod
    def deflated_threshold(n_trials: int) -> float:
        """Sidak-corrected two-sided 5% t-threshold after n independent trials.

        Testing 20 hypotheses at |t|>1.96 yields one 'discovery' by chance. This is the bar a result
        must clear GIVEN how many times we have looked -- the single cheapest defence against
        self-deception, and the one this project did not have when cross-exchange looked real.
        """
        n = max(1, n_trials)
        alpha = 1.0 - (1.0 - 0.05) ** (1.0 / n)
        # Normal-approximation inverse CDF (Acklam), adequate for a reporting threshold.
        p = 1.0 - alpha / 2.0
        a = [-3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02,
             1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00]
        b = [-5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02,
             6.680131188771972e+01, -1.328068155288572e+01]
        c = [-7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00,
             -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00]
        d = [7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00]
        pl = 0.02425
        if p < pl:
            q = math.sqrt(-2 * math.log(p))
            return (((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5]) / ((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1)
        if p <= 1 - pl:
            q = p - 0.5
            r = q * q
            return (((((a[0]*r+a[1])*r+a[2])*r+a[3])*r+a[4])*r+a[5])*q / (((((b[0]*r+b[1])*r+b[2])*r+b[3])*r+b[4])*r+1)
        q = math.sqrt(-2 * math.log(1 - p))
        return -(((((c[0]*q+c[1])*q+c[2])*q+c[3])*q+c[4])*q+c[5]) / ((((d[0]*q+d[1])*q+d[2])*q+d[3])*q+1)

    @staticmethod
    def report(res: dict) -> None:
        n_trials = Bench.trials_count()
        bar = Bench.deflated_threshold(n_trials)
        p = res['params']
        print('=' * 78)
        print(f"{res['name']}   [{p['signal']}, hold={p['hold']}x8h, stop={p['stop_bps']}bps,"
              f" neutral={p['neutral']}]")
        print('=' * 78)
        print(f"  trades {res['n_trades']:>6}   rebalances {res['n_rebalances']:>5}   "
              f"closes {res['close_reasons']}")
        print(f"  mean   {res['mean_bps']:+8.1f} bps   se {res['se_bps']:6.1f}   t {res['t_stat']:+6.2f}")
        print(f"  IS     {res['is_mean']:+8.1f} (t {res['is_t']:+5.2f})    "
              f"OOS {res['oos_mean']:+8.1f} (t {res['oos_t']:+5.2f})")
        print(f"  quarters losing {res['losing_quarters']}/{res['total_quarters']}   "
              f"bootstrap P(mean<=0) {res['prob_mean_le_zero_pct']:.2f}%   "
              f"[P5 {res['boot_p5']:+.0f}, P95 {res['boot_p95']:+.0f}]")
        print(f"  worst 5% of rebalances avg {res['worst_5pct_mean']:+.1f} bps   <- tail, not the mean")
        print(f"  trials logged {n_trials} -> multiple-testing bar |t| > {bar:.2f}")
        verdict = 'PASSES' if (abs(res['t_stat']) > bar and res['oos_t'] > 0 and res['mean_bps'] > 0) else 'does NOT pass'
        print(f"  VERDICT: {verdict} the corrected bar")


if __name__ == '__main__':
    print('loading data ...')
    bench = Bench()
    print(f'  symbols {len(bench.data.funding)}   with 1h klines {len(bench.data.kl_ts)}   '
          f'prints {len(bench.data.times)}')
    print()
    for label, inv, neu in [
        ('collect funding, directional', False, False),
        ('collect funding, NEUTRAL', False, True),
        ('momentum (pay funding), directional', True, False),
        ('momentum (pay funding), NEUTRAL', True, True),
    ]:
        r = bench.run(label, funding_signal(3.0, invert=inv), neutral=neu,
                      stop_bps=0.0, require_klines=False)
        Bench.report(r)
        print()


# ===========================================================================================
# MERGED FROM bench2.py (2026-08-06). The split was accretion, not design -- the name said so:
# "bench, part two". Capacity, walk-forward and the multi-leg loaders are the SAME layer as
# everything above, separated only because this file had grown long. A split engine invites the
# exact failure this bench exists to prevent: two places to fix a cost model, two loaders that
# can drift, and the possibility of importing half of it. Rule 3 of this module -- a hypothesis
# is a function, not a new engine -- has to apply to the engine itself first.
#
#   CAPACITY      -- an edge living only in symbols you cannot trade is not an edge. Killed the
#                    momentum candidate's first incarnation.
#   WALK-FORWARD  -- a single 67/33 split can be survived by luck; a rolling window cannot.
#   MULTI-LEG     -- every structure worth having on futures cancels its dominant risk
#                    mechanically rather than statistically, and needs two legs priced together.
# ===========================================================================================
KLINE_DIR = os.path.join(APEX, 'storage', 'kline_cache')
MARK_DIR = os.path.join(APEX, 'storage', 'mark_price_cache')
SPOT_DIR = os.path.join(APEX, 'storage', 'spot_kline_cache')
PREMIUM_DIR = os.path.join(APEX, 'storage', 'premium_index_cache')
LIQ_DIR = os.path.join(APEX, 'storage', 'liquidation_cache_dormant_2026-07-18')
BOOK_DEPTH_DIR = os.path.join(APEX, 'storage', 'book_depth_cache')
AGG_TRADE_DIR = os.path.join(APEX, 'storage', 'agg_trade_cache')


class HourlyFeatureData:
    """Hourly microstructure features written by `ops/ingest_microstructure.py`.

    WHY THIS IS A GENUINELY NEW SOURCE, not another recombination. Every one of the 1396 logged
    trials was built from hourly-or-coarser aggregates of price, funding and positioning ratios.
    These two caches carry something none of those contain:

        book_depth_cache  resting LIQUIDITY either side of mid (Vision `bookDepth`, a snapshot
                          every 30s across 12 bands from 0.2% to 5%). This is also the quantity
                          `portfolio_sim`'s capacity model explicitly refuses to estimate -- market
                          impact -- so it has value even if it carries no signal at all.
        agg_trade_cache   ORDER FLOW (Vision `aggTrades`, every trade with its aggressor flag).
                          `is_buyer_maker=false` means the buyer lifted the offer.

    Both are downsampled to hourly AT INGEST and only derived features are stored: raw aggTrades is
    ~624k rows per symbol-day, and this repo already knows what happens when a cache keeps
    resolution nothing queries -- binance_oi_cache is 8.9 GB and costs 511 s to rebuild.

    Parsed BY COLUMN NAME for the same reason MetricsData is, so adding a feature column later
    cannot silently shift an existing one. Lazily loaded per symbol.
    """

    def __init__(self, directory: str, symbols=None):
        self.directory = directory
        self._cache: dict[str, dict[str, tuple[list[int], list[float]]] | None] = {}
        self.symbols = set(symbols) if symbols else None

    def series(self, sym: str):
        """{field: (times_ms, values)} for one symbol, or None if it has no file."""
        if sym in self._cache:
            return self._cache[sym]
        p = os.path.join(self.directory, sym + '_1h.csv')
        if not os.path.exists(p):
            self._cache[sym] = None
            return None
        times: list[int] = []
        cols: dict[str, list[float]] = {}
        try:
            with open(p, encoding='utf-8-sig') as f:
                header = f.readline().strip().split(',')
                if not header or header[0] != 'ts_sec':
                    self._cache[sym] = None
                    return None
                names = header[1:]
                for n in names:
                    cols[n] = []
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) != len(header):
                        continue
                    try:
                        ts = int(float(parts[0]))
                        vals = [float(x) for x in parts[1:]]
                    except ValueError:
                        continue
                    times.append(ts * 1000)
                    for n, v in zip(names, vals):
                        cols[n].append(v)
        except OSError:
            # An UNREADABLE file must not be cached as an ABSENT one -- see the recurring bug class.
            return None
        if not times:
            self._cache[sym] = None
            return None
        # Ingest appends day by day and sorts within a day; guarantee global order for bisect.
        if any(times[i] > times[i + 1] for i in range(len(times) - 1)):
            order = sorted(range(len(times)), key=lambda i: times[i])
            times = [times[i] for i in order]
            cols = {n: [v[i] for i in order] for n, v in cols.items()}
        self._cache[sym] = (times, cols)
        return self._cache[sym]

    def value(self, sym: str, field: str, t_ms: int):
        """Last observation at or before t. Strictly backward-looking, like every other source."""
        s = self.series(sym)
        if not s:
            return None
        times, cols = s
        col = cols.get(field)
        if not col:
            return None
        i = bisect.bisect_right(times, t_ms) - 1
        if i < 0 or i >= len(col):
            return None
        v = col[i]
        return None if v != v else v


class PremiumData:
    """HOURLY premium index -- the series the exchange averages to produce the funding rate.

    WHY THIS IS NOT JUST FUNDING AGAIN. Binance computes funding as a clamped, interest-adjusted
    average of the premium index over the interval. So the 8h funding print is a LOSSY SUMMARY of
    this series: it keeps the mean and throws away the path. Everything the live edge trades is the
    summary. What is here and nowhere else:

        * sub-interval resolution -- 8 observations where funding gives 1
        * the SHAPE of the interval (rising, falling, spiking) which the mean cannot express
        * the clamp -- when premium exceeds the cap, funding stops tracking it and the excess is
          invisible in the funding series entirely

    That last one matters most: in a clamped interval the funding rate is literally censored data,
    and the amount of censoring is only observable here.

    Depth is 600 days median, 5.9 years for BTC -- deeper than the funding cache. Layout is the
    standard Binance kline (openTime, O, H, L, C, ...), values as fractions: -0.000435 = -4.35 bps.

    Loaded lazily per symbol: 570 files x 14k rows is 8M floats, and no exploration needs all of it.
    """

    def __init__(self, symbols=None):
        self._cache: dict[str, dict[int, tuple[float, float, float]] | None] = {}
        self.symbols = set(symbols) if symbols else None

    def series(self, sym: str):
        """{hour_ms: (close, high, low)} of the premium index, or None if the symbol has no file."""
        if sym in self._cache:
            return self._cache[sym]
        p = os.path.join(PREMIUM_DIR, sym + '_1h.csv')
        if not os.path.exists(p):
            self._cache[sym] = None
            return None
        out: dict[int, tuple[float, float, float]] = {}
        with open(p, encoding='utf-8-sig') as f:
            for line in f:
                parts = line.strip().split(',')
                if len(parts) < 5:
                    continue
                try:
                    t = int(parts[0])
                    c, hi, lo = float(parts[4]), float(parts[2]), float(parts[3])
                except ValueError:
                    continue                      # header row or garbage; skipped, never guessed at
                # All-zero rows precede the symbol's listing. They are NOT a premium of zero, they
                # are absence, and averaging them in would drag every early-listing symbol toward 0.
                if c == 0.0 and hi == 0.0 and lo == 0.0:
                    continue
                out[t] = (c, hi, lo)
        self._cache[sym] = out or None
        return self._cache[sym]

    def window(self, sym: str, end_ms: int, hours: int) -> list[float]:
        """Closes over the `hours` ending at end_ms (exclusive), oldest first."""
        s = self.series(sym)
        if not s:
            return []
        out = []
        for i in range(hours, 0, -1):
            v = s.get(end_ms - i * HOUR)
            if v is not None:
                out.append(v[0])
        return out


class LiquidationData:
    """DAILY aggregated forced liquidations in USD, long side and short side separately.

    A genuinely different quantity from anything else on disk: funding, premium and open interest all
    describe positioning that chose to exist. This describes positioning that was DESTROYED, at a
    price its holder did not pick. Forced flow is the one input that is mechanically non-informed.

    Two hard limits, stated because they bound what can honestly be asked of it:

      RESOLUTION IS DAILY. The live edge rebalances every 8h, so this can only ever be a daily state
      variable -- a regime or a filter, never an 8h entry trigger. Anything claiming otherwise is
      reading one number three times.

      IT IS STALE. The directory is named `_dormant_2026-07-18` because collection stopped: coverage
      runs 2024-01-01..2026-07-16, so it cannot see the most recent three weeks and cannot be used
      for anything live until collection resumes.
    """

    def __init__(self):
        self.series: dict[str, dict[int, tuple[float, float]]] = {}
        self.days = 0
        self._load()

    def _load(self) -> None:
        if not os.path.isdir(LIQ_DIR):
            return
        for fn in os.listdir(LIQ_DIR):
            if not fn.endswith('.csv'):
                continue
            sym = fn[:-4]
            out: dict[int, tuple[float, float]] = {}
            with open(os.path.join(LIQ_DIR, fn), encoding='utf-8-sig') as f:
                header = f.readline().strip().split(',')
                try:
                    it = header.index('timestamp_ms')
                    il = header.index('long_liq_usd')
                    ish = header.index('short_liq_usd')
                except ValueError:
                    continue                      # by NAME, not position -- see MetricsData
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) <= max(it, il, ish):
                        continue
                    try:
                        out[int(parts[it])] = (float(parts[il]), float(parts[ish]))
                    except ValueError:
                        continue
            if out:
                self.series[sym] = out
                self.days = max(self.days, len(out))

    DAY = 86400000

    def day_of(self, t: int) -> int:
        return (t // self.DAY) * self.DAY

    def imbalance(self, sym: str, t: int, lookback_days: int = 1):
        """(short_liq - long_liq) / total over the days ENDING BEFORE t. None if no data.

        Sign convention: POSITIVE means shorts were the ones liquidated, i.e. forced BUYING hit the
        book. Strictly backward-looking -- the day containing t is excluded, because its liquidations
        include ones that had not happened yet at t.
        """
        s = self.series.get(sym)
        if not s:
            return None
        d0 = self.day_of(t)
        lo = ls = 0.0
        seen = 0
        for i in range(1, lookback_days + 1):
            v = s.get(d0 - i * self.DAY)
            if v is None:
                continue
            lo += v[0]
            ls += v[1]
            seen += 1
        if not seen or (lo + ls) <= 0:
            return None
        return (ls - lo) / (lo + ls)

    def intensity(self, sym: str, t: int, lookback_days: int = 1, baseline_days: int = 30):
        """Total liquidation USD over the lookback, as a multiple of its own trailing baseline.

        Scaled per symbol on purpose: absolute liquidation USD is dominated by market cap, so an
        unscaled version ranks BTC above everything and measures size, not stress.
        """
        s = self.series.get(sym)
        if not s:
            return None
        d0 = self.day_of(t)
        recent = [sum(s[d0 - i * self.DAY]) for i in range(1, lookback_days + 1)
                  if (d0 - i * self.DAY) in s]
        base = [sum(s[d0 - i * self.DAY]) for i in range(1, baseline_days + 1)
                if (d0 - i * self.DAY) in s]
        if not recent or len(base) < baseline_days // 2:
            return None
        b = statistics.mean(base)
        return (statistics.mean(recent) / b) if b > 0 else None


# ---------------------------------------------------------------------------
# Capacity -- how much size can this symbol actually absorb?
# ---------------------------------------------------------------------------
class Capacity:
    """Average daily USD volume per symbol from 1h klines (quote volume approximated).

    A strategy's headline bps is meaningless without knowing the notional it survives. We cap
    participation at a fraction of ADV -- the same convention `symbolLiquidityCap` already uses live
    (maxAdvFractionPct=2.0), chosen at the conservative end because this edge cannot patiently work
    an order over days.
    """

    MAX_ADV_FRACTION = 0.02

    def __init__(self, data: Data):
        self.adv_usd: dict[str, float] = {}
        for sym in data.funding:
            p = os.path.join(KLINE_DIR, sym + '_1h.csv')
            if not os.path.exists(p):
                continue
            vols = []
            with open(p, encoding='utf-8-sig') as f:
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) < 7:
                        continue
                    try:
                        close_px, base_vol = float(parts[5]), float(parts[6])
                    except ValueError:
                        continue
                    if close_px > 0 and base_vol > 0:
                        vols.append(close_px * base_vol)
            if len(vols) >= 24:
                # mean hourly quote volume -> daily
                self.adv_usd[sym] = statistics.mean(vols) * 24.0

    def max_notional(self, sym: str) -> float:
        return self.adv_usd.get(sym, 0.0) * self.MAX_ADV_FRACTION

    def tier(self, sym: str) -> str:
        adv = self.adv_usd.get(sym)
        if adv is None:
            return 'UNKNOWN'
        if adv >= 50_000_000:
            return 'DEEP'
        if adv >= 5_000_000:
            return 'MID'
        return 'THIN'


def by_capacity_tier(bench: Bench, cap: Capacity, name: str, signal, **kw) -> dict:
    """Run the same hypothesis separately per liquidity tier. This is the check that killed the
    momentum candidate: its edge lived entirely in the tier it could not be executed in."""
    out = {}
    for tier in ('DEEP', 'MID', 'THIN', 'UNKNOWN'):
        def tiered(data, sym, t, _tier=tier):
            return signal(data, sym, t) if cap.tier(sym) == _tier else 0
        tiered.__name__ = f'{getattr(signal, "__name__", "sig")}|{tier}'
        out[tier] = bench.run(f'{name} [{tier}]', tiered, log_trial=False, **kw)
    return out


# ---------------------------------------------------------------------------
# Walk-forward -- rolling out-of-sample, not one lucky split
# ---------------------------------------------------------------------------
def walk_forward(bench: Bench, name: str, signal, folds: int = 6, **kw) -> dict:
    """Split the timeline into `folds` sequential blocks and report each block's own mean.

    An edge should be positive in most blocks. One huge block carrying five flat ones is a regime,
    not an edge -- exactly the shape the momentum candidate had (5 of 9 losing quarters behind a
    high mean).
    """
    res = bench.run(name, signal, log_trial=False, **kw)
    times = sorted(res['quarters'].keys())
    if not times:
        return {'folds': [], 'positive': 0, 'total': 0}
    # quarters already give a natural sequential decomposition
    vals = [res['quarters'][q] for q in times]
    size = max(1, len(vals) // folds)
    blocks = [vals[i:i + size] for i in range(0, len(vals), size)][:folds]
    means = [statistics.mean(b) for b in blocks if b]
    return {
        'folds': means,
        'positive': sum(1 for m in means if m > 0),
        'total': len(means),
        'overall': res['mean_bps'],
        'worst_fold': min(means) if means else float('nan'),
    }


# ---------------------------------------------------------------------------
# Multi-leg: perp vs spot basis (market-neutral by construction)
# ---------------------------------------------------------------------------
class SpotData:
    """4h spot klines -- 133 symbols x ~1005 days, every one overlapping the funding universe."""

    def __init__(self, symbols):
        self.close: dict[str, dict[int, float]] = {}
        for sym in symbols:
            p = os.path.join(SPOT_DIR, sym + '_4h.csv')
            if not os.path.exists(p):
                continue
            d = {}
            with open(p, encoding='utf-8-sig') as f:
                for line in f:
                    parts = line.strip().split(',')
                    if len(parts) < 6:
                        continue
                    try:
                        # index 5 = CLOSE. Was 4 (LOW) until 2026-08-05; compared against perp CLOSE
                        # that injected a systematic +76..+154 bps bias and contaminated the basis_carry
                        # result reported as -11.1 bps on 2026-08-04. Any figure from that run is void.
                        d[int(parts[0])] = float(parts[5])
                    except ValueError:
                        continue
            if d:
                self.close[sym] = d

    def price_at(self, sym: str, t: int, tol_ms: int = 4 * 3600 * 1000) -> float | None:
        d = self.close.get(sym)
        if not d:
            return None
        # spot bars are 4h; snap to the bar containing t
        key = (t // (4 * 3600 * 1000)) * (4 * 3600 * 1000)
        if key in d:
            return d[key]
        for k in (key - 4 * 3600 * 1000, key + 4 * 3600 * 1000):
            if k in d and abs(k - t) <= tol_ms:
                return d[k]
        return None


def basis_carry(data: Data, spot: SpotData, hold: int = 6, threshold_bps: float = 3.0,
                cost_bps: float | None = None) -> dict:
    """Short perp + long spot when funding is positive (and the reverse), sized 1:1.

    The price term cancels between the legs by construction, leaving funding carry minus costs and
    minus basis convergence noise. This is the structure the per-trade decomposition pointed at:
    carry is real (+21.6 bps, t~10.8) but unhedged price noise is ~5x larger, so hedging is the only
    way the signal survives. Requires a spot leg, which does not exist in live execution today.
    """
    if cost_bps is None:
        # two legs, both entered and exited as makers
        cost_bps = 2 * (CostModel.MAKER_FEE_BPS * 2)
    rets: list[float] = []
    per_q: defaultdict[str, list[float]] = defaultdict(list)
    for t0 in data.times:
        t_end = t0 + hold * H8
        if t_end > data.times[-1]:
            break
        for sym, d in data.funding.items():
            f0 = d.get(t0)
            if not f0 or f0[1] <= 0:
                continue
            rate_bps = f0[0] * 10000.0
            if abs(rate_bps) < threshold_bps:
                continue
            fe = d.get(t_end)
            if not fe:
                continue
            s0 = spot.price_at(sym, t0)
            s1 = spot.price_at(sym, t_end)
            if not s0 or not s1 or s0 <= 0:
                continue
            is_short_perp = rate_bps > 0
            carry = sum((d[t0 + k * H8][0] * (1 if is_short_perp else -1) * 10000.0)
                        for k in range(1, hold + 1) if (t0 + k * H8) in d)
            # perp leg + opposite spot leg: the common price move cancels, basis change remains
            perp_ret = ((f0[1] - fe[1]) if is_short_perp else (fe[1] - f0[1])) / f0[1] * 10000.0
            spot_ret = ((s1 - s0) if is_short_perp else (s0 - s1)) / s0 * 10000.0
            net = perp_ret + spot_ret + carry - cost_bps
            rets.append(net)
            dt = datetime.fromtimestamp(t0 / 1000, timezone.utc)
            per_q[f'{dt.year}Q{(dt.month - 1) // 3 + 1}'].append(net)
    if len(rets) < 2:
        return {'n': len(rets)}
    m = statistics.mean(rets)
    se = statistics.stdev(rets) / math.sqrt(len(rets))
    cut = int(len(rets) * 0.67)
    q = {k: statistics.mean(v) for k, v in sorted(per_q.items())}
    return {
        'n': len(rets), 'mean_bps': m, 'se_bps': se, 't_stat': m / se if se else float('nan'),
        'is_mean': statistics.mean(rets[:cut]), 'oos_mean': statistics.mean(rets[cut:]),
        'quarters': q, 'losing_quarters': sum(1 for v in q.values() if v < 0), 'total_quarters': len(q),
        'worst_5pct': statistics.mean(sorted(rets)[:max(1, len(rets) // 20)]),
    }
