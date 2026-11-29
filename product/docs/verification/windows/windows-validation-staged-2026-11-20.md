# MSE APEX — staged isolated Windows ValidationSuite — 2026-11-20

## Результат

**PASS: 11/11 реально выполненных проверок, 0 failures.** [GitHub Actions run #44777790998](https://github.com/owesnoone/mse-apex/actions/runs/44777790998), branch PR #11, Windows Server 2022. Исполнялись **четыре выбранные категории**, не вся ValidationSuite.

| Категория | Выполнено | PASS | FAIL |
| --- | ---: | ---: | ---: |
| Path | 6 | 6 | 0 |
| Disk | 2 | 2 | 0 |
| OneKernel | 1 | 1 | 0 |
| External | 2 | 2 | 0 |
| **Всего** | **11** | **11** | **0** |

### Проверенные инварианты

- **Path:** корректное нахождение корня, защита от неверных publish/runtime/secret путей, поведение hint и environment override.
- **Disk:** allowlist не включает внешнюю временную директорию; proofs/reports/discovery изолированы по режимам.
- **OneKernel:** структурные требования ядра и ключевые исходные модули присутствуют и соответствуют тестовому source contract.
- **External:** шаблоны секретов содержат placeholders, а генерация отчёта внешних интеграций маскирует контрольные тестовые значения. Это в том числе проверка модуля [`SecretMasking.cs`](../../../source/platform/Secrets/SecretMasking.cs).

## Изоляция и команда

Сначала GitHub Actions скомпилировал `product/workspace/APEX.sln` в `Release`. Затем по очереди вызвал `ValidationSuite.exe --category <name>` для `Path`, `Disk`, `OneKernel`, `External`.

- Диск: только **одноразовый Windows runner/checkout**. User/production диски недоступны.
- Secrets: `APEX_SECRETS_ROOT` — **пустой** каталог в `RUNNER_TEMP`; ни одного настоящего ключа.
- `APEX_PRODUCT_ROOT` — текущий `product` внутри ephemeral checkout.
- `APEX_VALIDATION=1`, `APEX_MOCK_EXCHANGE=true`.
- До запуска проверены включённые Windows Firewall profiles и установлен **исходящий deny для `ValidationSuite.exe`**; отказ установки = отказ запуска.
- `External` создаёт **фиктивные тестовые** профили для проверки маскировки, не подключается к реальным аккаунтам.

[Исходный workflow](https://github.com/owesnoone/mse-apex/blob/main/.github/workflows/offline-validation-smoke.yml).

## Что **не** следует заключать

Старый `RunCase` записывает невыбранные категории как `Passed=true / Details=SKIPPED`. Поэтому результат job `success` **не является** результатом всей ValidationSuite. Из 11 утверждений 11 были действительно вызваны; `Service`, `Publish`, Runtime/Execution/EdgeLibrary и другие широкие батчи **не проверялись** в этом прогоне.

Для `Service` и `Publish` исторические тесты требуют опубликованных `product/publish/current` бинарников/хешей и Windows Service Control Manager. Их запуск на обычном CI без fixture означает непроверенную среду, а не поломку ядра. Нужен отдельный fixture-only сценарий без установки или управления настоящими службами.

## Следующие этапы

1. Провести инвентаризацию тестов на файловые, сетевые и процессные side effects.
2. Расширять покрытие в отдельных sandbox categories/fixtures с outbound deny; фиксировать executed/skipped/failed отдельно.
3. Полную ValidationSuite и интеграцию объявлять пройденными **только после реального полного офлайн-прогона** с доказательствами.
4. Оригинальный Git graph 813 коммитов по-прежнему требует доступа к настоящим `.git` objects.

[Первый Path-only smoke](windows-validation-smoke-2026-11-20.md) · [Windows build](windows-build-report-2026-11-20.md) · [Статические проверки](../source-checks.md).
