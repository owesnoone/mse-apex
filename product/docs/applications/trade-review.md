# APEX Trade Review

Trade Review is a local HTML workspace for filtering closed trades, reconciling exchange income, and exporting selected rows to CSV.

## Import a journal

Run this command from the repository root with Python 3.9 or later. On Windows, use `py -3`.

```sh
python3 product/tools/backup/build_trade_review.py --journal ../closed_trades.jsonl --income ../exchange_income.json --output ../trade-review.html
```

The journal is a UTF-8 JSON Lines file with one APEX trade per line. Supply `--income` to show exchange-level totals. Omit it if you only have the journal. Open the resulting report in a browser. The page contains the journal data, styles, and scripts, so it also works offline. Use an output path outside the checkout for account data. Input errors leave an existing report intact.

For a Windows vault protected by DPAPI, run [the vault exporter](../../tools/backup/Export-ApexTradeReview.ps1) with `-Archive` and `-Output` under the same Windows account that encrypted the archive.

## Explore the sample

```sh
python3 product/tools/backup/build_trade_review.py --sample --output ../trade-review-sample.html
```

The sample contains 36 generated trades and matching exchange totals. [Screenshot](screenshots/trade-review.png)

## Provenance and calculations

- Entry and exit prices, entry notional, direction, reason and booked PnL come from `closed_trades.jsonl`.
- For standard exits with valid prices and notional, estimated units equal entry notional divided by entry price. Exit notional is those units times the exit price. Gross price PnL applies the position direction to the price difference. Position reconciliation records remain visible with their original values.
- Estimated funding uses the recorded carry in basis points where present. The reconciliation residual is computed gross PnL plus estimated funding minus the booked PnL. It remains a discrepancy and may reflect costs or different booking assumptions.
- The exchange commission and funding figures come from `exchange_income.json`, an export with its own date and symbol coverage. Amounts in other assets stay in their original units. The export does not establish exact fees per closed trade.
- SHA-256 checks cover the journal hash chain and its original digest. Enrichment fields such as carry and strategy were stored outside the chain by APEX.
