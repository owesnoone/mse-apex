"""Build a self-contained offline APEX trade review from a closed-trade journal."""

import argparse
from datetime import date, timedelta
from decimal import Decimal, InvalidOperation
import hashlib
import json
import os
from pathlib import Path
import sys
import tempfile


REPO = Path(__file__).resolve().parents[3]
APP = REPO / "product" / "source" / "applications" / "TradeReview"
FILL_REASONS = {"stop", "hold-expiry", "trailing-mfe"}
HASH_FIELDS = (
    "symbol", "side", "entryMs", "entryPrice", "entryRate", "exitMs",
    "exitPrice", "exitRate", "notional", "realizedPnl", "closeReason", "holdActualSec",
)
REQUIRED_NUMERIC = ("entryMs", "entryPrice", "exitMs", "exitPrice", "notional", "realizedPnl")


def sha256(value):
    return hashlib.sha256(value.encode("utf-8")).hexdigest()


def canonical(value):
    if value is None:
        return "null"
    if isinstance(value, Decimal):
        if not value:
            return "0"
        text = format(value, "f")
        return text.rstrip("0").rstrip(".") if "." in text else text
    return str(value)


def inspect_chain(rows):
    """Check the ordered fields and SHA-256 scheme used by EdgeLedger."""
    previous = None
    pre_chain = linked = matched = 0
    seen = set()
    for position, row in enumerate(rows):
        if row.get("hash") is None and previous is None:
            pre_chain += 1
            continue
        head = row.get("hash")
        seed = row.get("prevHash")
        if (
            not isinstance(head, str) or len(head) != 64
            or not isinstance(seed, str)
            or (previous is not None and seed != previous)
            or head in seen or row.get("seq") != position
        ):
            return {"state": "broken", "checked": matched, "linked": linked, "preChain": pre_chain}
        linked += 1
        fields = [canonical(row.get(key)) for key in HASH_FIELDS]
        hold = row.get("holdActualSec")
        if not isinstance(hold, (int, Decimal)) or isinstance(hold, bool) or not Decimal(hold).is_finite():
            return {"state": "broken", "checked": matched, "linked": linked, "preChain": pre_chain}
        double_text = format(float(hold), ".15g").upper()
        if any(
            sha256(seed + ":" + "|".join(fields[:-1] + [hold])) == head
            for hold in {fields[-1], double_text}
        ):
            matched += 1
        seen.add(head)
        previous = head
    result = "verified" if matched == linked and linked else "links" if linked else "unavailable"
    return {"state": result, "checked": matched, "linked": linked, "preChain": pre_chain}


def trade_view(row, index):
    if not isinstance(row, dict):
        raise ValueError(f"Journal record {index + 1} must be a JSON object")
    for key in REQUIRED_NUMERIC:
        value = row.get(key)
        if isinstance(value, bool) or not isinstance(value, (int, Decimal)) or not Decimal(value).is_finite():
            raise ValueError(f"Invalid {key} in journal record {index + 1}")
    for key in ("entryMs", "exitMs"):
        timestamp = row[key]
        if timestamp != int(timestamp) or abs(timestamp) > 8_640_000_000_000_000:
            raise ValueError(f"Invalid UTC timestamp {key} in journal record {index + 1}")
    symbol, side = row.get("symbol"), row.get("side")
    if not isinstance(symbol, str) or not symbol or side not in ("LONG", "SHORT"):
        raise ValueError(f"Invalid trade identity in journal record {index + 1}")
    entry = Decimal(row["entryPrice"])
    exit_price = Decimal(row["exitPrice"])
    notional = Decimal(row["notional"])
    net = Decimal(row["realizedPnl"])
    reason = row.get("closeReason", "")
    if not isinstance(reason, str):
        raise ValueError(f"Invalid closeReason in journal record {index + 1}")
    ordinary = reason in FILL_REASONS and min(entry, exit_price, notional) > 0
    quantity = notional / entry if ordinary else None
    gross = (exit_price - entry) * quantity * (1 if side == "LONG" else -1) if ordinary else None
    carry_bps = row.get("accruedCarryBps")
    carry = notional * Decimal(carry_bps) / 10000 if carry_bps is not None and notional > 0 else None
    return {
        "id": index + 1, "symbol": symbol, "side": side,
        "entryMs": row["entryMs"], "exitMs": row["exitMs"],
        "entryPrice": entry, "exitPrice": exit_price, "notional": notional,
        "exitNotional": quantity * exit_price if quantity is not None else None,
        "quantity": quantity, "net": net, "gross": gross, "funding": carry, "fundingBps": carry_bps,
        "residual": gross + carry - net if gross is not None and carry is not None else None,
        "reason": reason, "edge": row.get("edgeName"), "holdSec": row.get("holdActualSec"),
        "stopBps": row.get("stopBps"), "ordinary": ordinary,
    }


def load_journal(raw, raw_income=None):
    rows = []
    for line_number, line in enumerate(raw.lstrip("\ufeff").splitlines(), 1):
        if not line.strip():
            continue
        try:
            rows.append(json.loads(line, parse_float=Decimal))
        except json.JSONDecodeError as error:
            raise ValueError(f"Invalid journal JSON on line {line_number}: {error.msg}") from error
    if not rows:
        raise ValueError("The journal contains no closed trade records")
    trades = [trade_view(row, index) for index, row in enumerate(rows)]
    income = json.loads(raw_income.lstrip("\ufeff"), parse_float=Decimal) if raw_income is not None else None
    if raw_income is not None and not isinstance(income, dict):
        raise ValueError("The exchange income export must be a JSON object")
    income = income or None
    if income:
        per_symbol = income.get("per_symbol", [])
        if not isinstance(per_symbol, list) or any(not isinstance(row, dict) for row in per_symbol):
            raise ValueError("The exchange income per_symbol field must contain JSON objects")
        income = {key: income[key] for key in (
            "generated_utc", "symbols_ok", "symbols_failed", "symbols_in_journal", "full_sweep",
            "realized_pnl", "commission", "funding_fee", "other", "exchange_net", "non_usdt_income", "per_symbol",
        ) if key in income}
        income["per_symbol"] = [
            {key: row[key] for key in ("symbol", "commission", "funding", "exchange_net") if key in row}
            for row in per_symbol
        ]
    return {
        "mode": "journal", "trades": trades, "income": income,
        "journalSha": sha256(raw), "integrity": inspect_chain(rows),
    }


def demo_data():
    symbols = ("BTCUSDT", "ETHUSDT", "SOLUSDT", "LINKUSDT")
    movements = (35, -16, 21, 12, -38, 55, -20, 24, -8, 27, 20, -15)
    start = date(2026, 1, 1)
    rows = []
    for i in range(36):
        direction = 1 if i % 3 else -1
        entry = Decimal((100, 50, 20, 25)[i % 4])
        notional = Decimal(400 + 25 * (i % 12))
        move = Decimal(movements[i % len(movements)]) / 10000
        exit_ms = ((start + timedelta(days=i // 2)) - date(1970, 1, 1)).days * 86400000 + i % 2 * 43200000
        rows.append({
            "symbol": symbols[i % 4], "side": "LONG" if direction == 1 else "SHORT",
            "entryMs": exit_ms - 7200000, "exitMs": exit_ms, "entryPrice": entry,
            "exitPrice": entry * (1 + direction * move), "notional": notional,
            "realizedPnl": notional * (move - Decimal("0.00016")),
            "closeReason": "stop" if move < 0 else "hold-expiry", "holdActualSec": 7200,
            "accruedCarryBps": Decimal(2), "edgeName": "demo", "stopBps": 150,
        })
    trades = [trade_view(row, i) for i, row in enumerate(rows)]
    income = {
        "generated_utc": "2026-01-18T16:00:00Z", "symbols_ok": 4, "symbols_failed": 0,
        "symbols_in_journal": 4, "full_sweep": True, "commission": -sum(row["residual"] for row in trades),
        "funding_fee": sum(row["funding"] for row in trades), "realized_pnl": sum(row["gross"] for row in trades),
        "other": 0, "exchange_net": sum(row["net"] for row in trades), "non_usdt_income": {},
    }
    return {"mode": "demo", "trades": trades, "income": income}


def build_page(data, destination):
    html = (APP / "index.html").read_text(encoding="utf-8")
    data_json = json.dumps(data, ensure_ascii=True, default=float, allow_nan=False).replace("<", "\\u003c")
    for marker, text in {
        "/* APP_CSS */": (APP / "style.css").read_text(encoding="utf-8"),
        "/* APP_JS */": (APP / "app.js").read_text(encoding="utf-8"),
        "__APEX_DATA_JSON__": data_json,
    }.items():
        if html.count(marker) != 1:
            raise ValueError(f"Invalid viewer template marker: {marker}")
        html = html.replace(marker, text, 1)
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=destination.parent, delete=False) as file:
        temp = Path(file.name)
        try:
            file.write(html)
        except BaseException:
            file.close()
            temp.unlink(missing_ok=True)
            raise
    try:
        os.replace(temp, destination)
    finally:
        temp.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--sample", "--demo", action="store_true", help="Use built-in synthetic records.")
    source.add_argument("--journal", type=Path, help="Read the APEX closed-trade JSONL file.")
    parser.add_argument("--income", type=Path, help="Read an optional exchange income JSON export.")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.income and not args.journal:
        parser.error("--income requires --journal.")
    destination = args.output.resolve()
    if not args.sample and destination.is_relative_to(REPO):
        parser.error("Write trade reports outside the Git checkout.")
    if any(source_path and source_path.resolve() == destination for source_path in (args.journal, args.income)):
        parser.error("The output path must differ from the input files.")
    try:
        if args.sample:
            data = demo_data()
        elif args.journal:
            journal = args.journal.read_bytes().decode("utf-8")
            income = args.income.read_bytes().decode("utf-8") if args.income else None
            data = load_journal(journal, income)
        else:
            # The Windows vault exporter provides an envelope over stdin.
            if sys.stdin.isatty():
                raise ValueError("Pass --journal or --sample.")
            envelope = json.load(sys.stdin.buffer)
            if not isinstance(envelope, dict) or not isinstance(envelope.get("ledger"), str):
                raise ValueError("Pass --journal or provide a journal envelope on stdin.")
            income = envelope.get("income")
            if income is not None and not isinstance(income, str):
                raise ValueError("The envelope income field must contain JSON text.")
            data = load_journal(envelope["ledger"], income)
        build_page(data, destination)
    except (OSError, ValueError, InvalidOperation, OverflowError, TypeError) as error:
        parser.exit(1, f"Trade Review: {error}\n")
    print(f"Saved {len(data['trades'])} records to {destination}")
    if data.get("integrity"):
        print(json.dumps(data["integrity"]))


if __name__ == "__main__":
    main()
