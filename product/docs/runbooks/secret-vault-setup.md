# Secret Vault Setup

The only lawful vault root is `C:\APEX\secrets`.

Write real values only to:

- `C:\APEX\secrets\binance\testnet.json`
- `C:\APEX\secrets\binance\mainnet.json`
- `C:\APEX\secrets\telegram\bot.json`
- `C:\APEX\secrets\routing\profiles.json`
- `C:\APEX\secrets\local\overrides.json`

Start from the repo templates in `product\configuration\templates\`.

Workspace law:

- open `C:\APEX\product`
- do not open `C:\APEX`
- keep the vault outside the opened workspace

Safe edit flow:

1. Close any `C:\APEX` workspace window.
2. Open `C:\APEX\product` only.
3. Edit the vault files with a plain editor such as Notepad.
4. Run the validation and external-readiness wave after every change.

Rotation law:

1. Replace the provider secret at Binance or Telegram.
2. Update the matching vault file.
3. Re-run validation.

Revocation law:

1. Revoke the provider credential first.
2. Remove or replace the local vault value second.
