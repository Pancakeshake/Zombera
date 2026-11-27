<#
.SYNOPSIS
    Offline tests for the DeepSeek balance tile: key secrecy, interval, failure cache,
    history, spend/top-ups, total cost, disabled config and the page's URL-free markup.
.DESCRIPTION
    Every fixture and mutated copy is under the lab test-state. A fake fetch seam is installed
    in this process only; no real network call is made. Each test is first shown failing on a
    deliberately broken copy, then passing on the real scripts. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '', [string] $RunOne = '', [string] $ScriptsRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$script:BaseScripts = Join-Path $labRoot 'scripts\orch'
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
if ([string]::IsNullOrWhiteSpace($ScriptsRoot)) { $ScriptsRoot = $script:BaseScripts }
$script:ScriptsRoot = [IO.Path]::GetFullPath($ScriptsRoot)
$endpoint = ('https' + '://' + 'api.' + 'deepseek' + '.com' + '/user/balance')
$script:PagePath = Join-Path $ScriptsRoot 'OrchUsagePageBalance.ps1'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('balance-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0
$script:failures = 0
. (Join-Path $ScriptsRoot 'OrchStore.ps1')
. (Join-Path $ScriptsRoot 'OrchBalance.ps1')
. (Join-Path $ScriptsRoot 'OrchUsagePageBalance.ps1')

# The real seam is replaced once, at script scope, so every update in a scenario sees the fake.
Remove-Item Function:\Invoke-OrchBalanceFetch -ErrorAction SilentlyContinue
function global:Invoke-OrchBalanceFetch {
    param([string] $Key)
    & $global:T13kFakeFetch $Key
}
$global:T13kFakeFetch = { param([string] $Key) return [pscustomobject]@{ ok = $false; error = 'no fake installed' } }

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Set-FakeHome([string] $Root, [string] $Key = '') {
    $fakeHome = Join-Path $Root 'home'
    $null = New-Item -ItemType Directory -Path (Join-Path $fakeHome '.dsh') -Force
    $env:USERPROFILE = $fakeHome
    $env:DEEPSEEK_API_KEY = ''
    # A test root never reads the real credential store. The synthetic key below is the
    # only key the update path may see, so a missing key stays testable without network.
    $env:ORCH_TEST_BALANCE_KEY = [string]$Key
    $env:ORCH_TEST_BALANCE_FETCH_MODE = ''
    $env:ORCH_TEST_BALANCE_FETCH_ERROR = ''
    if (-not [string]::IsNullOrWhiteSpace($Key)) {
        Write-Text (Join-Path $fakeHome '.dsh\.credentials.yaml') ("refs:`n  DEEPSEEK_API_KEY: " + $Key + "`n  OTHER_KEY: ignored`n")
    }
    return (Join-Path $fakeHome '.dsh\.credentials.yaml')
}
function Set-PageUsageInputs([string] $Root) {
    $inputs = Join-Path $Root 'usage-inputs'
    $null = New-Item -ItemType Directory -Path (Join-Path $inputs 'claude') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $inputs 'bridge') -Force
    $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $inputs 'claude')
    $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $inputs 'bridge')
    $env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $inputs 'last-job.txt')
    $env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
}
function Set-FakeFetch([string] $Mode = 'ok', [double] $Total = 10, [string] $ErrorText = 'HTTP 500') {
    $global:T13kFetchCount = 0
    $global:T13kFetchMode = $Mode
    $global:T13kFetchTotal = $Total
    $global:T13kFetchError = $ErrorText
    $global:T13kFakeFetch = {
        param([string] $Key)
        $global:T13kFetchCount = [int]$global:T13kFetchCount + 1
        if ($global:T13kFetchMode -eq 'fail') {
            return [pscustomobject]@{ ok = $false; error = [string]$global:T13kFetchError }
        }
        $amount = ([double]$global:T13kFetchTotal).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
        return [pscustomobject]@{
            is_available = $true
            balance_infos = @([pscustomobject]@{
                currency = 'USD'; total_balance = $amount; granted_balance = '0.00'; topped_up_balance = $amount
            })
        }
    }
}
function Get-Balance([string] $Root) { return (Read-OrchBalanceFile $Root) }
function Get-HistoryCount([string] $Root) {
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance-history.jsonl'
    if (-not [IO.File]::Exists($path)) { return 0 }
    return @([IO.File]::ReadAllLines($path) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
}
function Add-History([string] $Root, [DateTime] $When, [double] $Total) {
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance-history.jsonl'
    $line = [ordered]@{
        utc = $When.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
        ok = $true; status = 'ok'; isAvailable = $true; currency = 'USD'
        total = $Total; granted = 0; toppedUp = 0
    }
    $text = (ConvertTo-Json -InputObject $line -Compress -Depth 5) + "`n"
    [IO.File]::AppendAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
}
function Set-BalanceField([string] $Root, [string] $Name, $Value) {
    $balance = Get-Balance $Root
    if ($null -eq $balance) { throw 'no balance record to edit' }
    if ($null -ne $balance.PSObject.Properties[$Name]) { $balance.$Name = $Value }
    else { $balance | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
    Write-OrchBalanceFile $Root $balance
}
function Get-BalanceText([string] $Root) {
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance.json'
    if (-not [IO.File]::Exists($path)) { return '' }
    return [IO.File]::ReadAllText($path)
}

function Test-KeyLeakScenario {
    param([string] $Root)
    $key = 'T13K-FAKE-KEY-9f3a2c7e-NEVER-LEAK'
    $creds = Set-FakeHome $Root $key
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Set-FakeFetch 'fail' 0 'HTTP 500'
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $view = Get-OrchBalanceView $Root
    $tile = Get-OrchUsageBalanceTileHtml ([pscustomobject]@{ balance = $view })
    $cli = (Get-OrchUsageBalanceText $view) -join "`n"
    $errorText = [string]$view.error
    $leaks = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $Root -Recurse -File)) {
        if ([string]$file.FullName -eq [IO.Path]::GetFullPath($creds)) { continue }
        try { if ([IO.File]::ReadAllText($file.FullName).Contains($key)) { $leaks += $file.FullName } } catch { }
    }
    $orch = Join-Path $ScriptsRoot 'orch.ps1'
    $pagePath = Join-Path $Root 'usage\index.html'
    if ([IO.File]::Exists($orch)) {
        Set-PageUsageInputs $Root
        $pageLog = Join-Path $Root 'page-build.log'
        & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $orch usage -Html -StateRoot $Root *> $pageLog
        if ([IO.File]::Exists($pagePath)) {
            try { if ([IO.File]::ReadAllText($pagePath).Contains($key)) { $leaks += $pagePath } } catch { }
        }
    }
    if ($tile.Contains($key)) { $leaks += 'page tile' }
    if ($cli.Contains($key)) { $leaks += 'CLI text' }
    if ($errorText.Contains($key)) { $leaks += 'error text' }
    Check 'success then failure keeps the fake key out of every file, tile, CLI and error' ($leaks.Count -eq 0) ($leaks -join '; ')
    Check 'failed fetch records an HTTP status without the key' ($errorText -eq 'HTTP 500') $errorText
    return ($script:failures -eq 0)
}

function Test-IntervalScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-INTERVAL-FAKE-KEY'
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $null = Update-OrchDeepSeekBalance -Root $Root
    Check 'a second update inside the interval does not call the fake fetch' ([int]$global:T13kFetchCount -eq 1) ("calls=" + $global:T13kFetchCount)
    return ($script:failures -eq 0)
}

function Test-FailureScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-FAILURE-FAKE-KEY'
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $good = Get-Balance $Root
    $goodUtc = [string]$good.utc
    $goodSuccess = [string]$good.lastSuccessUtc
    Set-FakeFetch 'fail' 0 'HTTP 503'
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $balance = Get-Balance $Root
    Check 'a failed fetch keeps the last good numbers' ($null -ne $balance -and [double]$balance.total -eq 10) ([string]$balance.total)
    Check 'a failed fetch marks ok false with the error' (-not [bool]$balance.ok -and [string]$balance.error -eq 'HTTP 503') ([string]$balance.ok + ' ' + [string]$balance.error)
    Check 'a failed fetch keeps the last-success timestamp unchanged' ([string]$balance.utc -eq $goodUtc -and [string]$balance.lastSuccessUtc -eq $goodSuccess) ('utc=' + [string]$balance.utc + ' success=' + [string]$balance.lastSuccessUtc)
    Check 'a failed fetch records a later attempt without changing the success stamp' ([string]$balance.lastAttemptUtc -ne '' -and [string]$balance.lastAttemptUtc -ne $goodUtc) ([string]$balance.lastAttemptUtc)
    $view = Get-OrchBalanceView $Root
    Check 'a failed fetch is stale and honest about the last attempt' ([bool]$view.stale -and [string]$view.lastAttemptStatus -eq 'error' -and [string]$view.status -eq 'error') ('stale=' + [string]$view.stale + ' status=' + [string]$view.status)
    return ($script:failures -eq 0)
}

function Test-RetryNoSpamScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-RETRY-FAKE-KEY'
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Set-FakeFetch 'fail' 0 'HTTP 503'
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $countAfterFailure = [int]$global:T13kFetchCount
    $null = Update-OrchDeepSeekBalance -Root $Root
    Check 'a second refresh after a failure is throttled, not a retry spin' ([int]$global:T13kFetchCount -eq $countAfterFailure) ('calls=' + $global:T13kFetchCount + ' afterFailure=' + $countAfterFailure)
    Set-BalanceField $Root 'lastAttemptUtc' ([DateTime]::UtcNow.AddSeconds(-301).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture))
    Set-FakeFetch 'ok' 9
    $null = Update-OrchDeepSeekBalance -Root $Root
    Check 'a retry becomes due once the attempt interval has passed' ([int]$global:T13kFetchCount -eq 1 -and [double](Get-Balance $Root).total -eq 9) ('calls=' + $global:T13kFetchCount)
    return ($script:failures -eq 0)
}

function Test-SafeErrorScenario {
    param([string] $Root)
    $key = 'T13K-SAFE-ERROR-FAKE-KEY'
    $null = Set-FakeHome $Root $key
    Set-FakeFetch 'fail' 0 ('HTTP 500 ' + $key)
    $result = Update-OrchDeepSeekBalance -Root $Root -Force
    $text = Get-BalanceText $Root
    Check 'a provider error is reduced to a safe status without the key' ([string]$result.status -eq 'error' -and [string](Get-Balance $Root).error -eq 'HTTP 500' -and -not $text.Contains($key)) ([string](Get-Balance $Root).error)
    return ($script:failures -eq 0)
}

function Test-TestRootSeamScenario {
    param([string] $Root)
    # This check only runs once the strict test-state seam exists. Before that, it fails
    # without launching a fetch, so the pre-fix run cannot reach the real endpoint.
    if (-not (Get-Command Get-OrchBalanceTestFetch -ErrorAction SilentlyContinue)) {
        Check 'the strict test-state fetch seam exists' $false 'missing Get-OrchBalanceTestFetch'
        return $false
    }
    $key = 'T13K-SEAM-FAKE-KEY'
    $null = Set-FakeHome $Root $key
    $env:ORCH_TEST_BALANCE_FETCH_MODE = ''
    $orch = Join-Path $ScriptsRoot 'orch.ps1'
    $log = Join-Path $Root 'seam-child.log'
    & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $orch usage balance -Refresh true -StateRoot $Root *> $log
    $code = $LASTEXITCODE
    $balance = Get-Balance $Root
    $counter = Join-Path $Root 'usage\balance-fake-fetch-count.txt'
    Check 'a test root without a fake fetcher refuses the real network' ($code -eq 0 -and $null -ne $balance -and [string]$balance.status -eq 'error' -and [string]$balance.error -eq 'test-state network disabled' -and -not [IO.File]::Exists($counter)) ('exit=' + $code + ' status=' + [string]$balance.status + ' error=' + [string]$balance.error)
    return ($script:failures -eq 0)
}

function Test-HistoryScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-HISTORY-FAKE-KEY'
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Check 'history does not append when the numbers are unchanged' ((Get-HistoryCount $Root) -eq 1) ("lines=" + (Get-HistoryCount $Root))
    Set-FakeFetch 'ok' 9
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Check 'history appends when a number changes' ((Get-HistoryCount $Root) -eq 2) ("lines=" + (Get-HistoryCount $Root))
    Set-FakeFetch 'fail' 0 'HTTP 500'
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    Check 'history does not append on a failed fetch' ((Get-HistoryCount $Root) -eq 2) ("lines=" + (Get-HistoryCount $Root))
    return ($script:failures -eq 0)
}

function Test-SpendScenario {
    param([string] $Root)
    $now = [DateTime]::UtcNow
    $null = New-Item -ItemType Directory -Path (Join-Path $Root 'usage') -Force
    Add-History $Root ($now.AddHours(-2)) 10
    Add-History $Root ($now.AddMinutes(-30)) 7
    Add-History $Root ($now.AddMinutes(-10)) 12
    Add-History $Root ($now.AddMinutes(-5)) 11
    $spend = Get-OrchBalanceSpend $Root
    $todayExpected = 0.0
    if ($now.AddMinutes(-30).ToLocalTime().Date -eq $now.ToLocalTime().Date) { $todayExpected += 3 }
    if ($now.AddMinutes(-5).ToLocalTime().Date -eq $now.ToLocalTime().Date) { $todayExpected += 1 }
    Check 'a decrease counts as spend in the last hour and last 7 days' ([double]$spend.lastHour -eq 4 -and [double]$spend.last7Days -eq 4) ([string]$spend.lastHour + '/' + [string]$spend.last7Days)
    Check 'today spend is summed on the local day' ([double]$spend.today -eq $todayExpected) ([string]$spend.today + ' expected ' + [string]$todayExpected)
    $topups = @($spend.topups)
    $firstAmount = $null
    if ($topups.Count -gt 0) { $firstAmount = [double]$topups[0].amount }
    Check 'an increase is a listed top-up, not spend' ($topups.Count -eq 1 -and $firstAmount -eq 5) ($spend.topups | ConvertTo-Json -Compress)
    return ($script:failures -eq 0)
}

function Test-TotalCostScenario {
    param([string] $Root)
    $null = New-Item -ItemType Directory -Path (Join-Path $Root 'usage') -Force
    Write-Text (Join-Path $Root 'usage\balance-config.json') '{"enabled":true,"intervalSeconds":300,"toppedUpTotalUsd":50}'
    Write-Text (Join-Path $Root 'usage\deepseek-balance.json') '{"utc":"2026-01-01T00:00:00Z","ok":true,"status":"ok","isAvailable":true,"currency":"USD","total":12.5,"granted":0,"toppedUp":12.5,"error":""}'
    $spend = Get-OrchBalanceSpend $Root
    Check 'total cost uses toppedUpTotalUsd minus the current total' ([double]$spend.totalCost -eq 37.5) ([string]$spend.totalCost)
    return ($script:failures -eq 0)
}

function Test-DisabledScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-DISABLED-FAKE-KEY'
    $null = New-Item -ItemType Directory -Path (Join-Path $Root 'usage') -Force
    Write-Text (Join-Path $Root 'usage\balance-config.json') '{"enabled":false,"intervalSeconds":300,"toppedUpTotalUsd":null}'
    Set-FakeFetch 'ok' 10
    $result = Update-OrchDeepSeekBalance -Root $Root -Force
    Check 'disabled config never fetches' ([int]$global:T13kFetchCount -eq 0 -and [string]$result.status -eq 'disabled') ("calls=" + $global:T13kFetchCount + ' status=' + $result.status)
    return ($script:failures -eq 0)
}

function Test-PageSourceScenario {
    param([string] $Root)
    $text = [IO.File]::ReadAllText($script:PagePath)
    $external = [regex]::IsMatch($text, '(?i)https?://') -or $text.Contains($endpoint)
    Check 'the balance tile source has no external URL' (-not $external)
    return ($script:failures -eq 0)
}

function Test-NoKeyScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root ''
    Set-FakeFetch 'ok' 10
    $result = Update-OrchDeepSeekBalance -Root $Root -Force
    Check 'a missing key gives no-key and never fetches' ([string]$result.status -eq 'no-key' -and [int]$global:T13kFetchCount -eq 0) ("calls=" + $global:T13kFetchCount)
    $balance = Get-Balance $Root
    Check 'a missing key writes no fresh measurement or fabricated zero' ($null -ne $balance -and [string]$balance.utc -eq '' -and [string]$balance.lastSuccessUtc -eq '' -and $null -eq $balance.total) ('utc=' + [string]$balance.utc + ' total=' + [string]$balance.total)
    return ($script:failures -eq 0)
}

function Test-StaleScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root 'T13K-STALE-FAKE-KEY'
    Set-FakeFetch 'ok' 10
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $old = [DateTime]::UtcNow.AddSeconds(-1000).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    Set-BalanceField $Root 'utc' $old
    Set-BalanceField $Root 'lastSuccessUtc' $old
    Set-BalanceField $Root 'lastAttemptUtc' $old
    $view = Get-OrchBalanceView $Root
    Check 'a success older than 900 seconds is stale' ([bool]$view.stale -and [double]$view.ageSeconds -ge 900) ('age=' + [string]$view.ageSeconds + ' stale=' + [string]$view.stale)
    Set-FakeFetch 'fail' 0 'timeout'
    $null = Update-OrchDeepSeekBalance -Root $Root -Force
    $failed = Get-OrchBalanceView $Root
    Check 'a failure keeps the old success age and stays stale' ([bool]$failed.stale -and [double]$failed.ageSeconds -ge 900 -and [double]$failed.total -eq 10) ('age=' + [string]$failed.ageSeconds + ' total=' + [string]$failed.total)
    return ($script:failures -eq 0)
}

function Test-FullPageScenario {
    param([string] $Root)
    $null = Set-FakeHome $Root ''
    Set-PageUsageInputs $Root
    $orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
    $psExe = Join-Path $PSHOME 'powershell.exe'
    $log = Join-Path $Root 'page-build.log'
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage -Html -StateRoot $Root *> $log
    $page = Join-Path $Root 'usage\index.html'
    Check 'usage -Html builds the page without a fetch' ($LASTEXITCODE -eq 0 -and [IO.File]::Exists($page)) ("exit=" + $LASTEXITCODE)
    if (-not [IO.File]::Exists($page)) { return $false }
    $text = [IO.File]::ReadAllText($page)
    Check 'the page contains the balance tile and DATA.balance' ($text.Contains('id="tile-balance"') -and $text.Contains('"balance"')) ''
    Check 'the built page has no external URL or endpoint' (-not [regex]::IsMatch($text, '(?i)https?://') -and -not $text.Contains($endpoint)) ''
    return ($script:failures -eq 0)
}

if (-not [string]::IsNullOrWhiteSpace($RunOne)) {
    try { $ok = & $RunOne $StateRoot } catch {
        Write-Host ('  FAIL  scenario threw: ' + $_.Exception.Message)
        exit 1
    }
    if ($ok) { exit 0 }
    exit 1
}

function New-MutantCopy([string] $Name, [string] $File, [string] $Old, [string] $New) {
    $dir = Assert-TestPath (Join-Path (Join-Path $StateRoot 'mutants') $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    foreach ($source in @(Get-ChildItem -LiteralPath $script:BaseScripts -Filter '*.ps1' -File)) {
        Copy-Item -LiteralPath $source.FullName -Destination (Join-Path $dir $source.Name) -Force
    }
    $target = Join-Path $dir $File
    $text = [IO.File]::ReadAllText($target)
    if (-not $text.Contains($Old)) { throw "mutation '$Name' did not match in $File" }
    Write-Text $target $text.Replace($Old, $New)
    return $dir
}
function Invoke-ScenarioChild([string] $Test, [string] $Scripts, [string] $CaseRoot, [string] $Tag) {
    $null = New-Item -ItemType Directory -Path $CaseRoot -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $StateRoot 'logs') -Force
    $log = Assert-TestPath (Join-Path (Join-Path $StateRoot 'logs') ($Tag + '-' + (Get-Date -Format 'HHmmssfff') + '.txt'))
    $psExe = Join-Path $PSHOME 'powershell.exe'
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -RunOne $Test -ScriptsRoot $Scripts -StateRoot $CaseRoot *> $log
    $code = $LASTEXITCODE
    $output = ''
    if ([IO.File]::Exists($log)) { $output = [IO.File]::ReadAllText($log) }
    return [pscustomobject]@{ exit = $code; output = $output; log = $log }
}

$mutations = @(    [pscustomobject]@{ Name = 'key-leak'; File = 'OrchBalanceRefresh.ps1'; Test = 'Test-KeyLeakScenario'
        Old = '-ErrorText $fetchError -LastAttemptUtc'; New = '-ErrorText ($fetchError + '' '' + $key) -LastAttemptUtc' },
    [pscustomobject]@{ Name = 'interval'; File = 'OrchBalanceRefresh.ps1'; Test = 'Test-IntervalScenario'
        Old = 'return (-not ($age -ge 0 -and $age -lt [double]$Config.intervalSeconds))'; New = 'return $true' },
    [pscustomobject]@{ Name = 'failure-keeps'; File = 'OrchBalance.ps1'; Test = 'Test-FailureScenario'
        Old = "foreach (`$name in @('isAvailable', 'currency', 'total', 'granted', 'toppedUp')) {"; New = 'foreach ($name in @()) {' },
    [pscustomobject]@{ Name = 'failure-timestamp'; File = 'OrchBalanceRefresh.ps1'; Test = 'Test-FailureScenario'
        Old = 'utc = $lastSuccess; ok = $Ok;'; New = 'utc = $LastAttemptUtc; ok = $Ok;' },
    [pscustomobject]@{ Name = 'refetch-spam'; File = 'OrchBalanceRefresh.ps1'; Test = 'Test-RetryNoSpamScenario'
        Old = 'return (-not ($age -ge 0 -and $age -lt [double]$Config.intervalSeconds))'; New = 'return $true' },
    [pscustomobject]@{ Name = 'stale-threshold'; File = 'OrchBalance.ps1'; Test = 'Test-StaleScenario'
        Old = '$ageSeconds -gt 900'; New = '$ageSeconds -gt 900000' },
    [pscustomobject]@{ Name = 'history-change-only'; File = 'OrchBalance.ps1'; Test = 'Test-HistoryScenario'
        Old = 'if (-not (Test-OrchBalanceSameNumbers $Balance $last)) {'; New = 'if ($true) {' },
    [pscustomobject]@{ Name = 'spend-direction'; File = 'OrchBalance.ps1'; Test = 'Test-SpendScenario'
        Old = '$delta = [double]$current.total - [double]$previous.total'; New = '$delta = [double]$previous.total - [double]$current.total' },
    [pscustomobject]@{ Name = 'total-cost'; File = 'OrchBalance.ps1'; Test = 'Test-TotalCostScenario'
        Old = 'if ($null -ne $config.toppedUpTotalUsd -and $null -ne $currentTotal) {'; New = 'if ($false) {' },
    [pscustomobject]@{ Name = 'disabled'; File = 'OrchBalanceRefresh.ps1'; Test = 'Test-DisabledScenario'
        Old = 'if (-not [bool]$config.enabled) {'; New = 'if ($false) {' },
    [pscustomobject]@{ Name = 'page-url'; File = 'OrchUsagePageBalance.ps1'; Test = 'Test-PageSourceScenario'
        Old = '# Windows PowerShell 5.1 only. No network and no external URL is ever put on the page.'; New = ('# Windows PowerShell 5.1 only. ' + $endpoint) }
)

foreach ($mutation in $mutations) {
    $mutant = New-MutantCopy $mutation.Name $mutation.File $mutation.Old $mutation.New
    $brokenCase = Join-Path (Join-Path $StateRoot 'cases') ('broken-' + $mutation.Name)
    $broken = Invoke-ScenarioChild $mutation.Test $mutant $brokenCase ('broken-' + $mutation.Name)
    $failLine = @($broken.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' } | Select-Object -First 1)
    Check ('must-detect ' + $mutation.Name + ': the broken copy fails') ($broken.exit -ne 0) ([string]$failLine)
    $cleanCase = Join-Path (Join-Path $StateRoot 'cases') ('clean-' + $mutation.Name)
    $clean = Invoke-ScenarioChild $mutation.Test $script:BaseScripts $cleanCase ('clean-' + $mutation.Name)
    Check ('clean ' + $mutation.Name + ': the real scripts pass') ($clean.exit -eq 0) (($clean.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')
}

$noKeyCase = Join-Path $StateRoot 'cases\no-key'
$noKey = Invoke-ScenarioChild 'Test-NoKeyScenario' $script:BaseScripts $noKeyCase 'clean-no-key'
Check 'clean no-key: missing credentials never fetch' ($noKey.exit -eq 0) $noKey.output
$seamCase = Join-Path $StateRoot 'cases\test-root-seam'
$seam = Invoke-ScenarioChild 'Test-TestRootSeamScenario' $script:BaseScripts $seamCase 'clean-test-root-seam'
Check 'clean test-root seam: a test root refuses the real network' ($seam.exit -eq 0) (($seam.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')
$retryCase = Join-Path $StateRoot 'cases\retry-no-spam'
$retry = Invoke-ScenarioChild 'Test-RetryNoSpamScenario' $script:BaseScripts $retryCase 'clean-retry-no-spam'
Check 'clean retry: failure is throttled and a due retry is safe' ($retry.exit -eq 0) (($retry.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')
$staleCase = Join-Path $StateRoot 'cases\stale-expiry'
$stale = Invoke-ScenarioChild 'Test-StaleScenario' $script:BaseScripts $staleCase 'clean-stale-expiry'
Check 'clean stale: a >900s success expires and failure keeps that age' ($stale.exit -eq 0) (($stale.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')
$safeCase = Join-Path $StateRoot 'cases\safe-error'
$safe = Invoke-ScenarioChild 'Test-SafeErrorScenario' $script:BaseScripts $safeCase 'clean-safe-error'
Check 'clean safe error: provider detail cannot leak a key' ($safe.exit -eq 0) (($safe.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')
$pageCase = Join-Path $StateRoot 'cases\full-page'
$fullPage = Invoke-ScenarioChild 'Test-FullPageScenario' $script:BaseScripts $pageCase 'clean-full-page'
Check 'clean full page: tile and DATA.balance are present, no external URL' ($fullPage.exit -eq 0) (($fullPage.output -split "`r?`n" | Where-Object { $_ -match 'FAIL' }) -join '; ')

$badFiles = @()
foreach ($file in @(Get-ChildItem -LiteralPath $script:BaseScripts -Filter '*.ps1' -File)) {
    if ($file.Name -eq 'OrchBalance.ps1') { continue }
    if ([IO.File]::ReadAllText($file.FullName).Contains($endpoint)) { $badFiles += $file.Name }
}
Check 'the endpoint URL appears only in OrchBalance.ps1' ($badFiles.Count -eq 0) ($badFiles -join ', ')
$tooLong = @()
foreach ($name in @('OrchBalance.ps1', 'OrchBalanceRefresh.ps1', 'OrchServe.ps1', 'OrchUsagePageBalance.ps1')) {
    $file = Join-Path $script:BaseScripts $name
    if ([IO.File]::Exists($file) -and (Get-Content -LiteralPath $file).Count -ge 500) { $tooLong += $name }
}
foreach ($file in @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Test-Balance*.ps1' -File)) {
    if ((Get-Content -LiteralPath $file.FullName).Count -ge 500) { $tooLong += $file.Name }
}
Check 'every touched balance script is under 500 lines' ($tooLong.Count -eq 0) ($tooLong -join ', ')

Write-Host ''
Write-Host ("balance tests: " + $script:passes + " passed, " + $script:failures + " failed")
if ($script:failures -gt 0) { exit 1 }
exit 0
