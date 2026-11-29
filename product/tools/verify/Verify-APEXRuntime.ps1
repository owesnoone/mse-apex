param(
    [string]$Root = "C:\APEX",
    [string]$DeployStartUtc = "",
    [switch]$SkipBinance,
    [switch]$SkipCockpit,
    [switch]$Json
)

$ErrorActionPreference = "Stop"

function New-Check {
    param(
        [string]$Name,
        [string]$Status,
        [string]$Detail,
        [object]$Data = $null
    )

    [pscustomobject]@{
        name = $Name
        status = $Status
        detail = $Detail
        data = $Data
    }
}

function Read-JsonFile {
    param(
        [string]$Path
    )

    if (!(Test-Path -LiteralPath $Path)) {
        return $null
    }

    $raw = Get-Content -LiteralPath $Path -Raw
    if ([string]::IsNullOrWhiteSpace($raw)) {
        return $null
    }

    return $raw | ConvertFrom-Json
}

function Get-JsonValue {
    param(
        [object]$Object,
        [string[]]$Names,
        [object]$Default = $null
    )

    if ($null -eq $Object) {
        return $Default
    }

    foreach ($name in $Names) {
        $property = $Object.PSObject.Properties[$name]
        if ($null -ne $property -and $null -ne $property.Value) {
            return $property.Value
        }
    }

    return $Default
}

function Get-FileSha256 {
    param(
        [string]$Path
    )

    if (!(Test-Path -LiteralPath $Path)) {
        return ""
    }

    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-SafeAgeSeconds {
    param(
        [string]$Path
    )

    if (!(Test-Path -LiteralPath $Path)) {
        return $null
    }

    $item = Get-Item -LiteralPath $Path
    return [math]::Round(([DateTime]::UtcNow - $item.LastWriteTimeUtc).TotalSeconds, 1)
}

function Convert-PositionSummary {
    param(
        [object[]]$Positions
    )

    $rows = @()
    foreach ($position in $Positions) {
        if ($null -eq $position) {
            continue
        }

        $rows += [pscustomobject]@{
            symbol = [string]$position.Symbol
            position_amt = [string]$position.PositionAmt
            entry_price = [string]$position.EntryPrice
            unrealized_profit = [string]$position.UnrealizedProfit
            mark_price = [string]$position.MarkPrice
            leverage = [int]$position.Leverage
            has_open_position = [bool]$position.HasOpenPosition
        }
    }

    return $rows
}

function Convert-OrderSummary {
    param(
        [object[]]$Orders
    )

    $rows = @()
    foreach ($order in $Orders) {
        if ($null -eq $order) {
            continue
        }

        $rows += [pscustomobject]@{
            order_id = [string]$order.OrderId
            client_order_id = [string]$order.ClientOrderId
            symbol = [string]$order.Symbol
            side = [string]$order.Side
            type = [string]$order.Type
            time_in_force = [string]$order.TimeInForce
            status = [string]$order.Status
            executed_qty = [string]$order.ExecutedQty
            orig_qty = [string]$order.OrigQty
            price = [string]$order.Price
        }
    }

    return $rows
}

function Get-BinanceReadback {
    param(
        [string]$RootPath,
        [string]$Mode
    )

    $release = Join-Path $RootPath "product\publish\current"
    if (!(Test-Path -LiteralPath $release)) {
        $release = Join-Path $RootPath "product\source\applications\Launcher\bin\Release"
    }

    $contracts = Join-Path $release "Apex.Contracts.dll"
    $platform = Join-Path $release "Apex.Platform.dll"
    $domains = Join-Path $release "Apex.Domains.dll"
    foreach ($assembly in @($contracts, $platform, $domains)) {
        if (!(Test-Path -LiteralPath $assembly)) {
            return [pscustomobject]@{
                status = "ASSEMBLY_MISSING"
                detail = $assembly
            }
        }
    }

    Add-Type -Path $contracts
    Add-Type -Path $platform
    Add-Type -Path $domains

    # THE PROFILE MUST MATCH THE MODE BEING VERIFIED. Until 2026-08-18 this was the literal string
    # "secrets\binance\testnet.json", while every other check in this script resolved
    # runtime\live\$mode correctly. On mainnet that pointed the exchange readback at testnet
    # credentials: connectivity fails, the guard fails, the check returns FAIL -- so the post-deploy
    # acceptance gate the playbook states as "fail_count=0" could never reach 0 in the mode the real
    # account runs in. It has been red since mainnet go-live on 2026-07-23, and a gate that cannot
    # pass is a gate nobody reads.
    $secretName = if ($Mode -like "mainnet*") { "mainnet.json" } else { "testnet.json" }
    $secretPath = Join-Path $RootPath ("secrets\binance\" + $secretName)
    if (!(Test-Path -LiteralPath $secretPath)) {
        return [pscustomobject]@{
            status = "SECRET_MISSING"
            detail = ($secretName + " secret profile missing for mode " + $Mode)
        }
    }

    $secretRaw = Get-Content -LiteralPath $secretPath -Raw
    $serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $profile = $serializer.Deserialize($secretRaw, [Apex.Contracts.BinanceSecretProfile])
    $client = New-Object Apex.Domains.ExchangeClient.UnifiedExchangeClient($profile)

    $connectivity = $client.CheckConnectivity()
    $ordersError = ""
    $orders = $client.GetAllOpenOrders([ref]$ordersError)
    $positionsError = ""
    $positions = $client.GetFuturesPositions([ref]$positionsError)
    $openPositions = @()
    foreach ($position in $positions) {
        if ($null -ne $position -and [bool]$position.HasOpenPosition) {
            $openPositions += $position
        }
    }

    return [pscustomobject]@{
        status = "READBACK_OK"
        mode = $Mode
        secret_profile = $secretName
        connected = [bool]$connectivity.Connected
        testnet_guard = [bool]$connectivity.TestnetGuardPass
        connectivity_error = [string]$connectivity.Error
        open_orders_count = @($orders).Count
        open_orders_error = [string]$ordersError
        open_positions_count = @($openPositions).Count
        open_positions_error = [string]$positionsError
        open_orders = @(Convert-OrderSummary @($orders))
        open_positions = @(Convert-PositionSummary @($openPositions))
    }
}

$rootPath = [System.IO.Path]::GetFullPath($Root)
$mode = "testnet"
$profilePath = Join-Path $rootPath "secrets\routing\routing.profiles.json"
if (!(Test-Path -LiteralPath $profilePath)) {
    $profilePath = Join-Path $rootPath "secrets\routing\profiles.json"
}
if (Test-Path -LiteralPath $profilePath) {
    $profileRaw = Get-Content -LiteralPath $profilePath -Raw
    if ($profileRaw -match '"executionMode"\s*:\s*"([^"]+)"') {
        $mode = $Matches[1].Trim().ToLower()
    }
}
$runtime = Join-Path $rootPath ("runtime\live\" + $mode)
$product = Join-Path $rootPath "product"
$release = Join-Path $product "source\applications\Launcher\bin\Release"
$publish = Join-Path $product "publish\current"
$checks = @()

$systemPath = Join-Path $runtime "SYSTEM_STATE.json"
if (!(Test-Path -LiteralPath $systemPath)) {
    $systemPath = Join-Path $runtime "system_state.json"
}

$sessionPath = Join-Path $runtime "execution_session_state.json"
$nextActionPath = Join-Path $runtime "next_action.json"
$incidentsPath = Join-Path $runtime "SYSTEM_INCIDENTS.json"
$system = Read-JsonFile $systemPath
$session = Read-JsonFile $sessionPath
$nextAction = Read-JsonFile $nextActionPath
$incidents = Read-JsonFile $incidentsPath

$services = @()
foreach ($serviceName in @("APEX-LIVE", "APEX-PROD")) {
    $svc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    $serviceProcessId = $null
    if ($null -ne $svc) {
        $process = Get-CimInstance Win32_Service -Filter ("Name='" + $serviceName + "'") -ErrorAction SilentlyContinue
        if ($null -ne $process) {
            $serviceProcessId = $process.ProcessId
        }
    }

    $services += [pscustomobject]@{
        name = $serviceName
        status = if ($null -eq $svc) { "MISSING" } else { [string]$svc.Status }
        pid = $serviceProcessId
    }
}

$serviceOk = ($services | Where-Object { $_.status -ne "Running" }).Count -eq 0
$checks += New-Check "services" $(if ($serviceOk) { "PASS" } else { "FAIL" }) "APEX-LIVE/APEX-PROD service status" $services

$payload = @("Apex.Contracts.dll", "Apex.Platform.dll", "Apex.Domains.dll", "APEX.exe")
$parity = @()
foreach ($name in $payload) {
    $releasePath = Join-Path $release $name
    $publishPath = Join-Path $publish $name
    $releaseHash = Get-FileSha256 $releasePath
    $publishHash = Get-FileSha256 $publishPath
    $parity += [pscustomobject]@{
        name = $name
        release_exists = [bool](Test-Path -LiteralPath $releasePath)
        publish_exists = [bool](Test-Path -LiteralPath $publishPath)
        match = ($releaseHash.Length -gt 0 -and $releaseHash -eq $publishHash)
        release_hash = $releaseHash
        publish_hash = $publishHash
    }
}

$parityOk = ($parity | Where-Object { -not $_.match }).Count -eq 0
$checks += New-Check "publish_parity" $(if ($parityOk) { "PASS" } else { "FAIL" }) "Release hashes match publish/current" $parity

$pdbCount = 0
if (Test-Path -LiteralPath $publish) {
    $pdbCount = @(Get-ChildItem -LiteralPath $publish -Filter *.pdb -Recurse -File).Count
}
$checks += New-Check "publish_pdb_count" $(if ($pdbCount -eq 0) { "PASS" } else { "FAIL" }) ("publish/current PDB count = " + $pdbCount) @{ count = $pdbCount }

$activeIncidents = Get-JsonValue $incidents @("active_incidents", "ActiveIncidents") @()
$incidentCount = @($activeIncidents).Count
$explicitIncidentCount = Get-JsonValue $incidents @("incident_count", "IncidentCount") $null
if ($null -ne $explicitIncidentCount) {
    $incidentCount = [int]$explicitIncidentCount
}
$checks += New-Check "incidents" $(if ($incidentCount -eq 0) { "PASS" } else { "FAIL" }) ("active incidents = " + $incidentCount) $incidents

$deployCutoff = $null
if (![string]::IsNullOrWhiteSpace($DeployStartUtc)) {
    $parsedDeploy = [DateTime]::MinValue
    if ([DateTime]::TryParse($DeployStartUtc, [ref]$parsedDeploy)) {
        $deployCutoff = $parsedDeploy.ToUniversalTime()
    }
}

$freshnessRows = @()
foreach ($path in @($systemPath, $sessionPath, $nextActionPath)) {
    $exists = Test-Path -LiteralPath $path
    $lastWrite = $null
    $afterDeploy = $null
    if ($exists) {
        $item = Get-Item -LiteralPath $path
        $lastWrite = $item.LastWriteTimeUtc.ToString("o")
        if ($null -ne $deployCutoff) {
            $afterDeploy = $item.LastWriteTimeUtc -gt $deployCutoff
        }
    }

    $freshnessRows += [pscustomobject]@{
        path = $path
        exists = $exists
        last_write_utc = $lastWrite
        age_sec = Get-SafeAgeSeconds $path
        after_deploy_start = $afterDeploy
    }
}

$freshnessOk = ($freshnessRows | Where-Object { -not $_.exists }).Count -eq 0
if ($null -ne $deployCutoff) {
    $freshnessOk = $freshnessOk -and (($freshnessRows | Where-Object { $_.after_deploy_start -ne $true }).Count -eq 0)
}
$checks += New-Check "runtime_freshness" $(if ($freshnessOk) { "PASS" } else { "FAIL" }) "state/session/action files exist and satisfy deploy freshness when provided" $freshnessRows

$target = Get-JsonValue $system @("current_target", "CurrentTarget", "target", "Target") ""
$targetSymbol = Get-JsonValue $system @("current_symbol", "CurrentSymbol", "symbol", "Symbol") ""
$targetSide = Get-JsonValue $system @("current_side", "CurrentSide", "side", "Side") ""
$targetHorizon = Get-JsonValue $system @("current_horizon", "CurrentHorizon", "horizon", "Horizon") ""
if ([string]::IsNullOrWhiteSpace([string]$target) -and (![string]::IsNullOrWhiteSpace([string]$targetSymbol) -or ![string]::IsNullOrWhiteSpace([string]$targetSide) -or ![string]::IsNullOrWhiteSpace([string]$targetHorizon))) {
    $target = ([string]$targetSymbol + "_" + [string]$targetSide + "_" + [string]$targetHorizon).Trim("_")
}

$profilesPath = "$root\secrets\routing\routing.profiles.json"
$executionMode = "testnet"
if (Test-Path -LiteralPath $profilesPath) {
    try {
        $profiles = Read-JsonFile $profilesPath
        $executionMode = Get-JsonValue $profiles @("executionMode", "ExecutionMode") "testnet"
    }
    catch {}
}

$lawfulState = Get-JsonValue $system @("current_lawful_state", "CurrentLawfulState", "lawful_state", "LawfulState") ""
$readyTestnetEdgeCount = Get-JsonValue $system @("ready_testnet_edge_count", "ReadyTestnetEdgeCount", "ready_edges", "ReadyEdges") ""
$decisionCardState = Get-JsonValue $system @("decision_card_state", "DecisionCardState") ""
$sessionDecisionCardState = Get-JsonValue $session @("DecisionCardState", "decision_card_state") ""

if ($executionMode -eq "mainnet_paper" -or $decisionCardState -like "*PAPER*") {
    $lawfulState = [string]$lawfulState -replace "TESTNET", "PAPER"
    $decisionCardState = [string]$decisionCardState -replace "TESTNET", "PAPER"
    $sessionDecisionCardState = [string]$sessionDecisionCardState -replace "TESTNET", "PAPER"
}

$stateSummary = [pscustomobject]@{
    mainnet_state = Get-JsonValue $system @("mainnet_state", "MainnetState") ""
    lawful_state = $lawfulState
    final_blocker = Get-JsonValue $system @("final_blocker", "FinalBlocker", "current_blocker", "CurrentBlocker", "ExactBlocker") ""
    current_next_action = Get-JsonValue $system @("current_next_action", "CurrentNextAction", "next_action", "NextAction") (Get-JsonValue $nextAction @("next_action", "NextAction", "action", "Action") "")
    target = $target
    ready_paper_edge_count = if ($executionMode -eq "mainnet_paper") { $readyTestnetEdgeCount } else { $null }
    ready_testnet_edge_count = if ($executionMode -ne "mainnet_paper") { $readyTestnetEdgeCount } else { $null }
    decision_card_state = $decisionCardState
    session_decision_card_state = $sessionDecisionCardState
}
$mainnetOk = [string]$stateSummary.mainnet_state -eq "LOCKED_NO_PROOF"
$checks += New-Check "runtime_truth_summary" $(if ($mainnetOk) { "PASS" } else { "FAIL" }) "SYSTEM_STATE final truth summary" $stateSummary

# A CHECK THAT WARNS ON EVERY RUN IS NOT A CHECK (2026-08-20).
#
# This warned "OperatorCockpit health unavailable" on every verification for two months, and the
# reason was never a sick cockpit: the project left APEX.sln on 2026-06-22 along with its entry
# point, so no binary has existed to answer. An unconditional warning teaches an operator to skim
# past the whole list, which is expensive when the list also carries publish parity and the Binance
# readback.
#
# So the absent case is now reported as absent -- INFO, not WARN -- and WARN is kept for what it was
# meant to catch: a cockpit that IS deployed and is not answering. If the project is ever revived,
# this check starts meaning something again with no further edit.
if (-not $SkipCockpit) {
    $cockpitBinary = Join-Path $rootPath "product\source\applications\OperatorCockpit\bin\Release\OperatorCockpit.exe"
    if (-not (Test-Path $cockpitBinary)) {
        $checks += New-Check "cockpit_health" "INFO" "OperatorCockpit is not deployed (no binary; project left APEX.sln 2026-06-22 and has no Main). Not a runtime fault." $null
    }
    else {
        try {
            $cockpit = Invoke-RestMethod -Uri "http://127.0.0.1:8765/api/health" -TimeoutSec 4
            $checks += New-Check "cockpit_health" "PASS" "OperatorCockpit health endpoint responded" $cockpit
        }
        catch {
            $checks += New-Check "cockpit_health" "WARN" ("OperatorCockpit binary exists but its health endpoint did not answer: " + $_.Exception.Message) $null
        }
    }
}

if (-not $SkipBinance) {
    try {
        $readback = Get-BinanceReadback $rootPath $mode
        $readbackOk = $readback.status -eq "READBACK_OK" -and $readback.connected -eq $true -and $readback.testnet_guard -eq $true
        # A FLAT BOOK IS A TESTNET EXPECTATION, NOT A UNIVERSAL ONE. On mainnet the account is
        # supposed to be holding positions; demanding flat there would report a working edge as a
        # defect. On testnet, orders left behind after a deploy are worth a WARN.
        $flatExpected = -not ($mode -like "mainnet*")
        $flatOk = $readback.open_orders_count -eq 0 -and $readback.open_positions_count -eq 0
        $readbackStatus = if (-not $readbackOk) { "FAIL" } elseif ($flatExpected -and -not $flatOk) { "WARN" } else { "PASS" }
        $checks += New-Check "binance_exchange_readback" $readbackStatus ("direct Binance readback against the " + $mode + " profile; Binance wins for safety") $readback
    }
    catch {
        $checks += New-Check "binance_exchange_readback" "FAIL" ("direct Binance readback failed: " + $_.Exception.Message) $null
    }
}

$failCount = @($checks | Where-Object { $_.status -eq "FAIL" }).Count
$warnCount = @($checks | Where-Object { $_.status -eq "WARN" }).Count
$overall = if ($failCount -gt 0) { "FAIL" } elseif ($warnCount -gt 0) { "WARN" } else { "PASS" }
$result = [pscustomobject]@{
    generated_at_utc = [DateTime]::UtcNow.ToString("o")
    root = $rootPath
    overall = $overall
    fail_count = $failCount
    warn_count = $warnCount
    checks = $checks
}

if ($Json) {
    $result | ConvertTo-Json -Depth 12
}
else {
    Write-Host ("APEX_RUNTIME_VERIFY overall=" + $overall + " fail_count=" + $failCount + " warn_count=" + $warnCount)
    foreach ($check in $checks) {
        Write-Host ("[" + $check.status + "] " + $check.name + " - " + $check.detail)
    }

    Write-Host ""
    Write-Host "Runtime summary:"
    $stateSummary | Format-List | Out-String | Write-Host

    if (-not $SkipBinance) {
        $binanceCheck = $checks | Where-Object { $_.name -eq "binance_exchange_readback" } | Select-Object -First 1
        if ($null -ne $binanceCheck -and $null -ne $binanceCheck.data) {
            Write-Host "Binance readback:"
            $binanceCheck.data | Format-List status,mode,secret_profile,connected,testnet_guard,open_orders_count,open_positions_count,open_orders_error,open_positions_error | Out-String | Write-Host
            if (@($binanceCheck.data.open_orders).Count -gt 0) {
                Write-Host "Open orders:"
                $binanceCheck.data.open_orders | Format-Table -AutoSize | Out-String | Write-Host
            }
            if (@($binanceCheck.data.open_positions).Count -gt 0) {
                Write-Host "Open positions:"
                $binanceCheck.data.open_positions | Format-Table -AutoSize | Out-String | Write-Host
            }
        }
    }
}

if ($failCount -gt 0) {
    exit 1
}

exit 0
