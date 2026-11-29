# MSE APEX — Windows Release build report — 2026-11-20

## Итог

**PASS — основное решение APEX.sln компилируется** на GitHub Actions Windows Server 2022 с .NET Framework 4.8. Это **проверка компиляции, не тест работоспособности**, не валидация рынка и не разрешение запускать торговлю.

| Поле | Проверенное значение |
| --- | --- |
| Среда | GitHub Actions `windows-2022`; [runner image `win22/20261116.370`](https://github.com/actions/runner-images/releases/tag/win22%2F20261116.370) |
| IDE/toolchain | Visual Studio 2022 Enterprise, 64-bit MSBuild `17.14.60.43110` |
| Framework | Наличие .NET Framework **4.8** reference assemblies подтверждено шагом Actions |
| Конфигурация | `Release | Any CPU`, `Rebuild`, `RunPostBuildEvent=Never` |
| Git commit при проверке | `d5590be04c800cf230c65feaaf7b604839b97b65` (PR #9) |
| Результат CI | [Windows build run #44774969666](https://github.com/owesnoone/mse-apex/actions/runs/44774969666) — **success**, exit code 0 |
| Компилятор | В сохранённом Actions log не обнаружено диагностик `error CS/MSB/NU` или `warning CS/MSB/NU` |
| Время | 20.11.2026, шаг компиляции ~16:36 UTC |

Команда в workflow:

```powershell
msbuild 'product\workspace\APEX.sln' -target:Rebuild -property:Configuration=Release '-property:Platform=Any CPU' -property:RunPostBuildEvent=Never -verbosity:minimal -nologo
```

### Созданные цели сборки

| Проект | Выход (временный Windows runner) |
| --- | --- |
| Apex.Contracts | `Apex.Contracts.dll` |
| Apex.Platform | `Apex.Platform.dll` |
| Apex.Domains | `Apex.Domains.dll` |
| AuditConsole | `AuditConsole.dll` |
| Doctor | `Doctor.dll` |
| Maintenance | `Maintenance.dll` |
| ServiceHost | `ServiceHost.dll` |
| Launcher | **`APEX.exe`** |
| Operator | `operator.exe` |
| ValidationSuite | **`ValidationSuite.exe`** |

**Бинарные файлы не переносились в Git**: все результаты остаются во временной среде CI. Указанные исполняемые файлы не запускались.

## Путь к успешной сборке

1. Первая попытка [run #44774302689](https://github.com/owesnoone/mse-apex/actions/runs/44774302689) — **FAIL** (`CS0234`): отсутствовал `Apex.Platform.Secrets` в `BoundedLogService.cs`.
2. Найден настоящий [`SecretMasking.cs`](../../../source/platform/Secrets/SecretMasking.cs) включён в исходники `platform/Secrets`, хотя содержит **только C# код маскирования логов, а не ключи**.
3. Модуль `SecretMasking.cs` включён в сборку (blob `b25e5bf1149d2a32be2ebbba8a2a4d40caa59e14`).
4. Повторная Windows компиляция [#44774969666](https://github.com/owesnoone/mse-apex/actions/runs/44774969666) — **PASS**; [read-only source check #44774969651](https://github.com/owesnoone/mse-apex/actions/runs/44774969651) — **PASS**.

## Непроверенное

- **ValidationSuite.exe не запускался**; тесты, offline replay, интеграция, непротиворечивость торговой логики и security controls не подтверждены.
- Legacy OperatorCockpit сознательно вне `APEX.sln` с июня; его старый standalone UI не компилировался.
- Оригинальные `.git` objects/branch graph всё ещё не найдены; 813 исторических текстовых записей отдельно [заархивированы](../../history/README.md).
- Следующий шаг: безопасный офлайн-аудит того, какие тесты можно запускать без внешних побочных эффектов, затем изолированный `ValidationSuite` и проверка на исходном Windows ПК.

**Статус:** **SOURCE ARCHIVED + WINDOWS RELEASE COMPILE PASSED · TESTS UNVERIFIED · NOT PRODUCTION READY**.
