# Архитектура MSE APEX

## Основной маршрут данных и решения

```mermaid
flowchart TD
    A["Рынок и биржевые данные"] --> B["Discovery / research"]
    B --> C["Decision & policy gates"]
    C --> D["Execution & reconciliation"]
    D --> E["Proof / ledger / audit"]
    E --> F["ServiceHost / Operator / Telegram"]
```

Это концептуальная карта по исходникам и документации, а не гарантия, что все интерфейсы сейчас работают.

## Слои исходников

| Слой | Путь | Назначение |
| --- | --- | --- |
| Контракты | [source/contracts/](../../source/contracts/) | Состояние, исполнение, публикация, доказательства, политики |
| Платформа | [source/platform/](../../source/platform/) | Безопасный JSON, процессы, раскладка диска, публикация, Windows-службы, валидация |
| Домены | [source/domains/](../../source/domains/) | DecisionKernel, ExchangeClient, EdgeDiscovery, MakerExecution, Risk/Capital, MachineState, ProofEngine, Analytics |
| Приложения | [source/applications/](../../source/applications/) | Launcher, ServiceHost, Operator, Doctor, Maintenance, AuditConsole |
| UI | [TelegramMiniApp/](../../source/applications/TelegramMiniApp/), [OperatorCockpit/](../../source/applications/OperatorCockpit/) | Telegram Web UI сохранён, legacy OperatorCockpit неполон |
| Research | [research/](../../research/) | Backtesting, edge search, OOS, execution-cost calibration, statistical checks |
| Tests | [ValidationSuite](../../tests/EndgameTests/) | Изолированный набор C# проверок (Windows ValidationSuite) |
| Ops | [ops/](https://github.com/owesnoone/mse-apex/tree/main/ops) | Сбор данных, watchdog, деплой, диагностика |

## Самые крупные доменные семейства

| Семейство | Исходных файлов |
| --- | ---: |
| `ExchangeClient` | 67 |
| `DecisionKernel` | 32 |
| `Analytics` | 6 |
| `ExecutionSafety` | 6 |
| `ExternalIntegration` | 6 |
| `MachineState` | 6 |
| `MakerExecution` | 5 |
| `EdgeDiscovery` | 4 |
| `RuntimeTruth` | 4 |
| `TradingKernel` | 4 |

Текущая структура каталогов описана в [Current repository layout](../operations/current-repository-layout.md).

## Граница сборки

[APEX.sln](../../workspace/APEX.sln) содержит 10 C# проектов (Contracts, Platform, Domains, ServiceHost, Doctor, Maintenance, AuditConsole, Launcher, Operator, ValidationSuite). Проект [OperatorCockpit.csproj](../../source/applications/OperatorCockpit/OperatorCockpit.csproj) **не включён** в основной `.sln`, а его собственная сборка неполна: три отсутствующих ресурса `wwwroot` и исторически удалённый entry point.

## Конфигурация ≠ текущая торговая правда

Git содержит схемы и безопасные [defaults](../../configuration/defaults/); исторические рабочие `runtime/`, `storage/` и `secrets/` сознательно отсутствуют. Старые документы порой называют `C:\APEX` или `C:\MSE APEX`; это исторические пути, **не инструкция создавать внепроекта живое состояние**. См. [execution-and-config-map](execution-and-config-map.md) и [runtime law](../laws/current-only-runtime-law.md). Любые изменения конфигурации — только офлайн с отдельной проверкой.
