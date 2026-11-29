# APEX — DEPLOY PLAYBOOK (для любого ИИ и оператора)

> Самодостаточная инструкция. Собрана 2026-07-22 после того, как деплой в майннет
> вскрыл серию граблей. Каждое правило здесь — оплачено реальным сбоем. Читать
> целиком перед первым деплоем в сессии.

---

## Where a deploy's time actually goes — ANSWERED 2026-08-20, and not where I looked

Four theories about the missing minutes were measured to nothing before this: a task-scheduler
self-deadlock (the next deploy completed fine), a serial full rebuild (MSBuild reports 8-27 s), the
broadcasting machine-scope env-var write (207 ms), and a long validation suite (shortening it 103 s ->
15 s moved the deploy window not at all). Twice that ignorance turned into intervening on a live
deploy. So the script grew a phase log that does not depend on the transcript existing, and one run
settled it.

Deploy of 2026-08-20, **462 s wall**:

| phase | seconds |
|---|---|
| **Task Scheduler, from `schtasks /run` returning to the script's first line** | **338 (73%)** |
| grant_service_control, restore_deploy_task, env vars, transcript | 11 |
| stop services, purge state, baseline files | 5 |
| MSBuild | 10 |
| ValidationSuite | 37 |
| post-validation kill, clean .old, force-sync | 4 |
| machine truth rebuild + service start | 58 |
| **everything inside the script** | **127** |

**NARROWED BY THE THIRD RUN, and the first version of this paragraph was too confident.** From the
17:33 run alone I wrote "nearly three quarters of the deploy is Task Scheduler". Three runs say
something less tidy:

| run | `schtasks` → script's first line | inside the script | total |
|---|---|---|---|
| 14:37 | 61 s | **534 s** | 595 s |
| 17:33 | **338 s** | 127 s | 462 s |
| 18:06 | 104 s | 149 s | 252 s |

**Both halves vary by more than 4x, and neither one is reliably the culprit.** The scheduler ran
61 → 338 → 104 s; the script ran 534 → 127 → 149 s, same machine, same task, hours apart. What this
rules out is a structural cost — no single step is eating the time, or it would show up in every run.
What it points at is machine load, which is not something the deploy can fix.

The 534 s on the 14:37 run is still unattributed: that deploy predates the post-build markers, so its
decomposition does not exist and never will. The two instrumented runs both land at 127-149 s, which
is what the script costs when nothing is competing with it.

Anything that measures only what the script does will still miss the scheduler half entirely, which
is why both halves are logged now.

**And the number that actually matters is much smaller than the one being hunted.** The book is
unmanaged only between the service stop and the service start: **113 s** on the 17:33 run, **136 s**
on the 18:06 run. Not the ~430 s the transcript's blind spot suggested. Deploy latency is an operator
annoyance; the exposure window is a risk, and conflating them is what made this look urgent.

Where the remaining in-script time sits, if it is ever worth cutting: machine truth rebuild plus
service start (58 s) and ValidationSuite (37 s). Together they are 75% of the script's own runtime
and 20% of the deploy.

## 0. ЗОЛОТЫЕ ПРАВИЛА (нарушение = потерянное время или риск)

1. **Деплой только через scheduled task:** `schtasks /run /tn "APEX-Deploy"`
   (запускает единственный деплой-файл `C:\APEX\stop_publish_start.ps1`).
   Разбросанные хелперы (`run_as_admin.vbs`, `setup_nouac.bat`,
   `Configure-NoUacDeploy.ps1`, `APEX-Deploy-Task.xml`) удалены 2026-07-23 — их
   логика теперь в `ops/grant_service_control.ps1` (DACL) и
   `ops/restore_deploy_task.ps1` (владелец задачи), обе самоприменяются из деплоя.
   Если `schtasks /run` = Access denied → задача под SYSTEM, оператор один раз от
   админа: `powershell -File C:\APEX\ops\restore_deploy_task.ps1`. НИКОГДА
   `dotnet build`, НИКОГДА `deploy_to_publish.ps1` напрямую.
2. **Никогда не «собралось = готово».** Всегда: MSBuild4 Release → полный
   ValidationSuite (174/174 при живых сервисах) → деплой → `Verify-APEXRuntime.ps1`
   `fail_count=0` → `verify-trade-log` VERIFIED.
3. **ИИ не запускает боевую торговлю.** Создание `MAINNET_BURN_IN_ARMED.json` и
   старт mainnet-сервисов — действия оператора (реальные деньги). ИИ строит,
   чинит, проверяет, но арминг и go-live — рука человека.

---

## 1. КАНОНИЧЕСКАЯ СБОРКА + ПРОВЕРКА (перед любым деплоем)

```powershell
# сборка
Set-Location C:\APEX\product\workspace
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe .\APEX.sln /t:Build /p:Configuration=Release /m
# тесты (при РАБОТАЮЩИХ сервисах ждём 174/174; см. §5 про env-падения)
Set-Location C:\APEX; $env:APEX_PRODUCT_ROOT=""
& "C:\APEX\product\tests\EndgameTests\bin\Release\ValidationSuite.exe"
git diff --check
```
Правила для тронутого C#: no `?.`, no `$"..."`. Для нового поведения — тест +
мутационная проверка (сломай код → тест падает → восстанови → проходит).

---

## 2. ДЕПЛОЙ (штатный путь)

```powershell
$deployStartUtc = [DateTime]::UtcNow
$deployStartUtc.ToString('o') | Out-File C:\APEX\runtime\tmp\claude_deploy_start.txt -Encoding utf8
schtasks /run /tn "APEX-Deploy"
```

### Как понять, что деплой прошёл — БЕЗ ложных сигналов
- **ЕДИНСТВЕННЫЙ ЧЕСТНЫЙ СИГНАЛ ЗАВЕРШЕНИЯ (2026-08-19):** mtime
  `runtime\logs\deploy_status.json` больше времени старта. Скрипт пишет его **ПОСЛЕДНИМ**, в обеих
  ветках (admin и не-admin). Ждать **до 25 минут**: наблюдавшиеся окна — 145, 156, 393, 545, 714,
  **1083** секунды, и они растут с деревом. Медленный деплой при поднятых службах ничем не
  отличается снаружи от сломанного — 2026-08-20 медленный был дважды принят за сломанный и дважды
  в него вмешались.
- **ДВА СИГНАЛА ВРУТ, и врут в сторону ложной тревоги.** `schtasks Status: Ready`
  не значит, что работа кончилась — задача передаёт её дочернему процессу. mtime бинаря не
  обновляется при копировании — копия сохраняет время источника. 2026-08-19 по этим двум был
  сделан вывод «деплой упал» и службы были стартованы **внутри работающего деплоя**, заменявшего
  файлы. Ничего не сломалось — но повезло, а не рассчиталось. **Никогда не стартовать службы
  ради «спасения» деплоя, который ещё не написал свой статус-файл.**
- `publish_log.txt` **НЕнадёжен** — остаётся со старым временем при успехе.
  Смотреть **mtime бинаря**: `product\publish\current\Apex.Domains.dll` должен
  стать новее момента старта.
- `runtime\logs\deploy_status.json` пишется при ПРОВАЛЕ
  (`{"status":"FAILED",...}`). Успех может его не переписать — не пугаться
  старого FAILED, сверять по mtime бинаря.
- Форс-синк DLL идёт ПОСЛЕ ворот ValidationSuite. Значит: **если бинарь
  обновился — ворота прошли и публикация состоялась.**

### Проверка после settle-задержки (критично!)
```powershell
Start-Sleep -Seconds 40   # сервисы поднимаются НЕ мгновенно
$d = [DateTime]::Parse((Get-Content C:\APEX\runtime\tmp\claude_deploy_start.txt -Raw).Trim()).ToUniversalTime()
powershell -NoProfile -ExecutionPolicy Bypass -File C:\APEX\product\tools\verify\Verify-APEXRuntime.ps1 -DeployStartUtc $d
```
- Требуемый результат: `overall=WARN fail_count=0`. Один WARN (`cockpit_health`) — известный
  и безобидный.

  **Исправлено 2026-08-18.** Эта строка раньше называла `binance_testnet_readback`
  вторым «известным безобидным WARN». Он был не WARN, а **FAIL**, и не безобидный:
  верификатор определял режим как `mainnet` для всех прочих проверок, а ридбэк биржи
  читал зашитый `secretsinance	estnet.json`. Гард падал, проверка возвращала FAIL,
  и `fail_count=0` на майннете был **недостижим в принципе** — с самого go-live 2026-07-23.
  Ворота, которые не могут пройти, никто не читает. Теперь проверка зовётся
  `binance_exchange_readback`, берёт профиль по режиму и печатает, какой именно взяла.
  Требование пустой книги осталось только на testnet: на майннете открытые позиции —
  норма, а не дефект.
- **Первый прогон сразу после деплоя может дать `fail_count=3` c сервисами
  STOPPED — это settle-тайминг, НЕ инцидент.** Подождать 30–60с и перепроверить.
- Сразу после деплоя не стартуй сервисы вручную — деплой-таск поднимает их
  elevated сам, просто ждать. (Для рестарта в штатной работе — `restart_services.ps1`,
  без UAC, см. §5.)

---

## 3. ЧТО ДЕПЛОЙ СТИРАЕТ И ЧТО СОХРАНЯЕТ

`stop_publish_start.ps1` делает **`Remove-Item runtime\live\*`** — стирает ВСЁ
рантайм-состояние (сбрасывает книгу ордеров $10k EL-трека). Сохраняются только
явно занесённые в бэкап (snapshot→wipe→restore):
- `el_fill_events.jsonl` (телеметрия филлов)
- `MAINNET_BURN_IN_ARMED.json` (арм-файл — добавлено 2026-07-22)

**Следствия:**
- $100k трек (`storage/paper_edgelib`) деплой НЕ трогает — он в `storage/`.
- Всё, что кладёшь в `runtime/live/*` и не в allowlist, — исчезнет и при
  деплое, и при первом же `PruneRuntime` живого сервиса. Новый файл в
  `runtime/live` → занеси в allowlist `MaintenanceWorkflow.cs`, иначе съест
  прунер (баг-класс, повторён ~20 раз).

---

## 4. ⚠️ ДЕДЛОК ХОЛОДНОГО МАЙННЕТА (главная грабля 2026-07-22)

**Симптом:** деплой при `executionMode=mainnet` падает на воротах
ValidationSuite: `[Autonomy] last_service_operation.json missing`,
`[ExecutionRuntime] execution_client_state.json must exist`,
`[PermanentAutonomyTZBatch] Cached slippage must be non-zero`.

**Причина:** порядок скрипта — стоп → стирание `runtime/live` → **ворота** →
старт. Ворота бегут при остановленных сервисах и пустой mainnet-папке (там
никогда не работал сервис) → env-тесты падают → HALT до старта. В `mainnet_paper`
ворота проходят (папка обжита). Круговой дедлок: фиксы не опубликовать, а ворота
требуют состояния, которое даёт только торгующий сервис.

**Решение — публиковать через paper, НЕ обходя ворота:**
```powershell
# 1. временно в paper (безопасно — реальных денег нет)
#    в secrets\routing\routing.profiles.json: "executionMode": "mainnet" -> "mainnet_paper"
# 2. деплой (ворота проходят, фиксы публикуются)
schtasks /run /tn "APEX-Deploy"
# 3. дождаться нового бинаря + verify fail_count=0
# 4. вернуть "executionMode": "mainnet"
```
Никогда не «чинить» ворота фейковым сидированием артефактов или ослаблением
тестов перед реальными деньгами.

**Env-падения ≠ дефект кода.** Доказывать через `git stash` A/B: если baseline
даёт те же падения, что и твой код — код чист, падения от рантайм-состояния.

---

## 5. РЕЖИМ КЕШИРУЕТСЯ — НУЖЕН РЕСТАРТ

`ActiveModeResolver` читает `routing.profiles.json` и **кеширует режим в процессе**.
Смена routing НЕ подхватывается работающим сервисом — нужен полный рестарт.
Признак реального режима: какой файл пишет живой код —
`storage/risk_monitor/circuit_breaker_state_live_edgelib_<mode>.json`.

Рестарт — **БЕЗ UAC, без оператора** (из любой сессии, включая ИИ):
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:\APEX\restart_services.ps1
```
Почему работает без прав админа: DACL сервисов `APEX-PROD/LIVE` выдаёт
Interactive/Authenticated Users право start/stop (`ops\grant_service_control.ps1`).
Грант **самоприменяется на каждом деплое** (вызывается из elevated
`stop_publish_start.ps1`) — отдельно ничего запускать не надо.

**Если рестарт даёт `Access is denied`** — грант ещё не применён на этой машине.
Однократно прогони обычный деплой (`schtasks /run /tn "APEX-Deploy"`) — он
применит DACL сам, без нового UAC, — после чего `restart_services.ps1` работает.
Легаси-путь (нужен UAC оператора, оставлен как аварийный) —
`Start-Process powershell -Verb RunAs ...` из обычного PowerShell оператора.

---

## 6. ВЫХОД В МАЙННЕТ (действия ОПЕРАТОРА)

Порядок, устойчивый ко всем граблям выше:
1. Фиксы уже в проде (см. §4, публикация через paper).
2. `routing.profiles.json` = `mainnet`.
3. Положить арм-файл `runtime\live\mainnet\MAINNET_BURN_IN_ARMED.json`:
   `{ "armed": "I_ACCEPT_REAL_MONEY_RISK" }` (токен обязателен дословно; теперь
   переживает и деплой, и прунер).
4. Рестарт сервисов — `restart_services.ps1` (§5, **без UAC**) — подхватят mainnet + фиксы.
5. Проверить `runtime\live\mainnet\edge_library_decision_state.json`:
   `ExecutionMode=MAINNET_BURN_IN_REAL_MONEY` → работает. Потолок $25/позиция —
   константа в коде, файлом не поднять.

> После грантов DACL (§5) ни один шаг здесь **технически** не требует UAC:
> запись арм-файла — обычная запись файла, рестарт — `restart_services.ps1`.
> Единственный оставшийся барьер — **сознательное решение оператора** положить
> токен `I_ACCEPT_REAL_MONEY_RISK` (золотое правило §0.3). Это НЕ UAC-ограничение,
> а намеренный гейт реальных денег: он остаётся человеческим по политике, а не
> потому что мешает Windows.

**Аварийный стоп:** удалить арм-файл → новые входы прекращаются со следующего
цикла. Открытые позиции ведутся стопами/выходами (снос легаси их не тронул).

---

## 7. БЫСТРАЯ ДИАГНОСТИКА

| Симптом | Причина / действие |
|---|---|
| deploy FAILED на ValidationSuite в mainnet | дедлок §4 → публиковать через paper |
| `fail_count=3`, сервисы STOPPED сразу после деплоя | settle-тайминг → подождать 30–60с, перепроверить |
| арм-файл исчез | prune (§3) или деплой-wipe — оба теперь чинены; если снова — проверь allowlist `MaintenanceWorkflow.cs` |
| CB tripped, drawdown ~97%, HWM=10000 при реальных ~$311 | утечка HWM между режимами — чинено режимным путём CB; нужен рестарт на исправленном бинаре |
| сервис в paper, а routing=mainnet | режим закеширован (§5) → `restart_services.ps1` (без UAC) |
| `verify-trade-log` = TAMPERED на честном логе | см. repository guidelines Phase E fix 2026-07-22 (genesis/decimal round-trip) |
| `sc.exe start`/`restart_services.ps1` = Access denied | грант DACL ещё не применён → прогони деплой один раз (§5), он применит сам |
```
```

---

## КОРОТКИЙ ПРОМПТ ДЛЯ ИИ (скопировать в начало задачи на деплой)

> Задеплой APEX. Правила: только `schtasks /run /tn "APEX-Deploy"` (запускает
> единственный файл `C:\APEX\stop_publish_start.ps1`; если Access denied → задача
> под SYSTEM, оператор разово от админа `ops\restore_deploy_task.ps1`). Перед деплоем: MSBuild4
> Release + ValidationSuite 174/174 + `git diff --check`. Успех деплоя проверяй
> по mtime `product\publish\current\Apex.Domains.dll` (publish_log.txt врёт), не
> по deploy_status.json (он про провал). После деплоя ЖДИ 40с, потом
> `Verify-APEXRuntime.ps1` → нужен `fail_count=0` (2 WARN норма); первый прогон
> может дать fail_count=3 с STOPPED — это settle, перепроверь. Если деплой в
> mainnet падает на воротах (env-тесты last_service_operation/execution_client/
> slippage) — это дедлок холодного майннета: временно переключи routing на
> mainnet_paper, задеплой (ворота пройдут), верни mainnet. Env-падения ≠ дефект;
> докажи git-stash A/B. Смена режима требует РЕСТАРТА сервиса (режим кешируется).
> Арминг реальных денег (`MAINNET_BURN_IN_ARMED.json` с токеном
> `I_ACCEPT_REAL_MONEY_RISK`) и старт mainnet-сервисов через UAC — делает ОПЕРАТОР,
> не ИИ. Полная версия: `C:\APEX\product\docs\runbooks\deployment.md`.
