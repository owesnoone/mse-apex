"""Normalise storage/spot_kline_cache to one layout.

Found by validate_data_caches.py, which is the point of having it: 65 of 250 sampled files carry a
header and EIGHT columns in a different ORDER from the 185 that do not.

    A (185 files, no header)  openTime,closeTime,open,high,low,close,volume        -> close at index 5
    B ( 65 files, header)     timestamp,open,high,low,close,volume,close_time,quote_volume
                                                                                   -> close at index 4

A consumer reading index 5 gets `volume` out of a layout-B file: not a parse error, not a missing
value, just a price silently replaced by a number three orders of magnitude larger. This repo has
already been bitten by exactly this shape -- a column-index mistake that produced plausible numbers
with no error anywhere.

Rewrites B into A. Idempotent: files already in A are left byte-identical.
"""
from __future__ import annotations

import glob
import os
import shutil

APEX = r'C:\APEX'
SRC = os.path.join(APEX, 'storage', 'spot_kline_cache')
BACKUP = os.path.join(APEX, 'storage', 'archive', 'spot_kline_cache_pre_normalise_2026-08-07')


def is_layout_b(first_line: str) -> bool:
    p = first_line.strip().split(',')
    return len(p) == 8 and p[0].strip().lower() in ('timestamp', 'open_time')


def convert(path: str) -> int:
    with open(path, encoding='utf-8-sig') as f:
        lines = f.read().splitlines()
    if not lines or not is_layout_b(lines[0]):
        return 0
    out = []
    for line in lines[1:]:
        p = line.split(',')
        if len(p) < 6:
            continue
        try:
            ts = int(float(p[0]))
            close_time = int(float(p[6])) if len(p) > 6 and p[6].strip() else ts
        except ValueError:
            continue
        # A: openTime, closeTime, open, high, low, close, volume
        out.append('%d,%d,%s,%s,%s,%s,%s' % (ts, close_time, p[1], p[2], p[3], p[4], p[5]))
    if not out:
        return 0
    out.sort(key=lambda l: int(l.split(',')[0]))
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(out) + '\n')
    return len(out)


def main():
    files = sorted(glob.glob(os.path.join(SRC, '*.csv')))
    todo = []
    for p in files:
        with open(p, encoding='utf-8-sig') as f:
            first = f.readline()
        if is_layout_b(first):
            todo.append(p)

    print('spot_kline_cache: %d files, %d in layout B (header + 8 columns, different order)'
          % (len(files), len(todo)))
    if not todo:
        print('nothing to do -- already uniform')
        return

    os.makedirs(BACKUP, exist_ok=True)
    converted = rows = 0
    for p in todo:
        shutil.copy2(p, os.path.join(BACKUP, os.path.basename(p)))
        n = convert(p)
        if n:
            converted += 1
            rows += n
    print('converted %d files (%d rows). Originals copied to %s' % (converted, rows, BACKUP))


if __name__ == '__main__':
    main()
