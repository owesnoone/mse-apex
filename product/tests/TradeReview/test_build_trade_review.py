import hashlib
import importlib.util
import json
import subprocess
import sys
import tempfile
from decimal import Decimal
from pathlib import Path
import unittest


tool = Path(__file__).resolve().parents[2] / "tools" / "backup" / "build_trade_review.py"
spec = importlib.util.spec_from_file_location("build_trade_review", tool)
review = importlib.util.module_from_spec(spec)
spec.loader.exec_module(review)


class TradeReviewTests(unittest.TestCase):
    def setUp(self):
        self.row = {
            "symbol": "EXAMPLE", "side": "SHORT", "entryMs": 1000, "exitMs": 7000,
            "entryPrice": 100, "exitPrice": 103, "entryRate": Decimal("0.0006"),
            "exitRate": None, "notional": 10000, "realizedPnl": -299, "closeReason": "stop",
            "holdActualSec": 6, "accruedCarryBps": 12,
        }

    def test_short_loss_contains_carry_and_unallocated_residual(self):
        trade = review.trade_view(self.row, 0)
        self.assertEqual(trade["quantity"], 100)
        self.assertEqual(trade["exitNotional"], 10300)
        self.assertEqual(trade["gross"], -300)
        self.assertEqual(trade["funding"], 12)
        self.assertEqual(trade["residual"], 11)
        self.assertNotIn("commission", trade)

    def test_missing_funding_and_reconciliations_are_not_estimated(self):
        self.row.pop("accruedCarryBps")
        self.assertIsNone(review.trade_view(self.row, 0)["residual"])
        self.row["closeReason"] = "phantom-position-evicted"
        trade = review.trade_view(self.row, 0)
        self.assertIsNone(trade["gross"])
        self.assertIsNone(trade["exitNotional"])
        self.assertEqual(trade["net"], -299)

    def test_chain_reports_a_modified_booked_value(self):
        payload = "genesis:v2:EXAMPLE|SHORT|1000|100|0.0006|7000|103|null|10000|-299|stop|6"
        self.row.update(seq=0, prevHash="genesis:v2", hash=hashlib.sha256(payload.encode()).hexdigest())
        self.assertEqual(review.inspect_chain([self.row])["state"], "verified")
        self.row["realizedPnl"] = -298
        result = review.inspect_chain([self.row])
        self.assertEqual(result["state"], "links")
        self.assertEqual(result["checked"], 0)

    def test_imports_journal_and_optional_exchange_income(self):
        with tempfile.TemporaryDirectory() as directory:
            directory = Path(directory)
            journal = directory / "closed_trades.jsonl"
            income = directory / "exchange_income.json"
            report = directory / "trade-review.html"
            journal.write_bytes(b"\xef\xbb\xbf" + json.dumps(self.row, default=float).encode() + b"\r\n")
            original = journal.read_bytes()
            income.write_text('{"exchange_net": -299}', encoding="utf-8")
            run = subprocess.run(
                [sys.executable, str(tool), "--journal", str(journal),
                 "--income", str(income), "--output", str(report)],
                capture_output=True, check=True,
            )
            self.assertIn(b"Saved 1 records", run.stdout)
            html = report.read_text(encoding="utf-8")
            self.assertIn('"mode": "journal"', html)
            self.assertIn('"exchange_net": -299', html)
            self.assertIn(hashlib.sha256(original.decode().encode()).hexdigest(), html)
            self.assertEqual(journal.read_bytes(), original)

    def test_invalid_journal_preserves_existing_report(self):
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "closed_trades.jsonl"
            report = Path(directory) / "trade-review.html"
            journal.write_text('{"broken"', encoding="utf-8")
            report.write_text("previous report", encoding="utf-8")
            run = subprocess.run(
                [sys.executable, str(tool), "--journal", str(journal), "--output", str(report)],
                capture_output=True,
            )
            self.assertEqual(run.returncode, 1)
            self.assertIn(b"Invalid journal JSON on line 1", run.stderr)
            self.assertEqual(report.read_text(encoding="utf-8"), "previous report")

    def test_demo_exchange_totals_reconcile(self):
        report = review.demo_data()
        booked = sum(row["net"] for row in report["trades"])
        self.assertEqual(report["income"]["exchange_net"], booked)
        json.dumps(report, default=float, allow_nan=False)


if __name__ == "__main__":
    unittest.main()
