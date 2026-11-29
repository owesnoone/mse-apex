# APEX secrets templates

These examples mirror the configuration layout. All credentials and identities are placeholders. The examples select dry-run and disable Telegram sending.

| Area | Example | Local filename |
| --- | --- | --- |
| Backup | [backup_key.txt.example](backup_key.txt.example) | `backup_key.txt` |
| Binance | [testnet](binance/testnet.json.example) · [mainnet](binance/mainnet.json.example) | `binance/testnet.json` · `binance/mainnet.json` |
| Routing | [profiles.json.example](routing/profiles.json.example) | `routing/profiles.json`, with `routing/routing.profiles.json` as the legacy name |
| Telegram | [bot.json.example](telegram/bot.json.example) | `telegram/bot.json` |
| Local overrides | [overrides.json.example](local/overrides.json.example) | `local/overrides.json` |
| Telemetry | [configuration](telemetry/telemetry_config.json.example) · [Firebase service account](telemetry/firebase-adminsdk.json.example) | `telemetry/telemetry_config.json` · the provider-assigned service account filename |

The `infra/` and `market/` directories are retained as empty slots. Git ignores local vault files. Follow the [vault runbook](../product/docs/runbooks/secret-vault-setup.md) for real local credentials.
