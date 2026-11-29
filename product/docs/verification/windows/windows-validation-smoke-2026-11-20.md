# MSE APEX — isolated ValidationSuite Path smoke — 2026-11-20

## Результат

**PASS: 6/6 выполненных тестов категории `Path`.** Полная ValidationSuite **не** запускалась.

| Поле | Значение |
| --- | --- |
| Окружение | GitHub-hosted `windows-2022`, одноразовый checkout и runner |
| Доказательство | [GitHub Actions run #44776242922](https://github.com/owesnoone/mse-apex/actions/runs/44776242922): **success**, exit code 0 |
| Git commit | `d74c57611391bf4c22124a682588a67366d1006c` (PR #10) |
| Сборка | Release `product/workspace/APEX.sln` перед тестом |
| Команда | `ValidationSuite.exe --category Path` |
| Тестовые env | `APEX_MOCK_EXCHANGE=true`, `APEX_VALIDATION=1`, `APEX_PRODUCT_ROOT` = ephemeral checkout `product` |
| Secrets | `APEX_SECRETS_ROOT` = пустой отдельный каталог внутри runner `RUNNER_TEMP`; никаких пользовательских ключей |
| Сетевой доступ | Перед запуском проверена активность всех профилей Windows Firewall; добавлено и проверено **исходящее BLOCK-правило** именно для `ValidationSuite.exe`. При неуспехе настройки тест не стартует |
| Уборка | Runner и тестовый runtime эфемерны; пользовательские Windows диски не подключались |

### Выполненные проверки

| Тест | Итог |
| --- | --- |
| Hint-based root resolution | PASS |
| Production root rejects missing hint | PASS |
| Publish root cannot become repository root | PASS |
| Runtime root cannot become publish root | PASS |
| Secrets root override works outside repository body | PASS |
| Secrets root under product body is rejected | PASS |

Все остальные перечисленные категории — `SKIPPED`, а не `PASS`. Это существенно: текущий `RunCase` маркирует пропуски как `Passed=true, Details="SKIPPED"` для aggregation, поэтому **успех процесса не означает успех всей тестовой матрицы**.

## Почему нельзя сразу запускать всё

Прочитан исходный [`ValidationSuite/Program.cs`](../../../tests/EndgameTests/Program.cs): `Main` записывает временные файлы runtime-ledger/proofs и потом старается восстановить их. В [`EnhancementsTests.cs`](../../../tests/EndgameTests/EnhancementsTests.cs) имеются реальные TCP handshake и HTTP GET helper методы. Поэтому даже тестовую сборку нельзя пускать на исходном компьютере с реальными ключами; для следующей категории нужен изолированный sandbox, отказ от сетевого доступа и отдельная оценка побочных эффектов.

## Следующее

- Провести поэтапную offline проверку категорий `Service`, `Disk`, `Publish`, `OneKernel`, остальных без реальных обменных credentials; каждая не-покрытая категория остаётся **UNVERIFIED**.
- Зафиксировать полный ValidationSuite exit code, counts executed/skipped/failed и входные fixture-версии.
- Не включать live mode/биржевые ордера. Не называть текущий проект production-ready.

См. [Windows build PASS](windows-build-report-2026-11-20.md) и [SecretMasking.cs](../../../source/platform/Secrets/SecretMasking.cs).
