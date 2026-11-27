<#
.SYNOPSIS
    Offline tests for the daily USD->AUD rate: schedule, failure cache, sanity, override,
    page/CLI AUD rendering and the single-source endpoint.
.DESCRIPTION
    Every fixture and mutated copy is under the lab test-state. The fetch is a fake seam in
    this process; no real network call is made. Each case is shown failing on a broken copy
    first, then passing on the real scripts. Exit 0 only when every check passes.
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
$fxEndpoint = ('https' + '://' + 'api.' + 'frankfurter' + '.app' + '/latest?from=USD&to=AUD')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('fx-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0
$script:failures = 0
. (Join-Path $ScriptsRoot 'OrchStore.ps1')
. (Join-Path $ScriptsRoot 'OrchBalance.ps1')
. (Join-Path $ScriptsRoot 'OrchFx.ps1')
. (Join-Path $ScriptsRoot 'OrchUsagePage.ps1')
. (Join-Path $ScriptsRoot 'OrchUsagePageHtml.ps1')
Remove-Item Function:\Invoke-OrchFxFetch -ErrorAction SilentlyContinue
function global:Invoke-OrchFxFetch { & $global:T13kFxFake }
$global:T13kFxFake = { return [pscustomobject]@{ ok = $false; error = 'no fake installed' } }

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
function Set-FakeFx([string] $Mode = 'ok', [double] $Rate = 1.5, [string] $Date = '2026-11-04',
    [string] $ErrorText = 'HTTP 500', [switch] $KeepCount) {
    if (-not $KeepCount) { $global:T13kFxCount = 0 }
    $global:T13kFxMode = $Mode; $global:T13kFxRate = $Rate; $global:T13kFxDate = $Date
    $global:T13kFxError = $ErrorText
    $global:T13kFxFake = {
        $global:T13kFxCount = [int]$global:T13kFxCount + 1
        if ($global:T13kFxMode -eq 'fail') { return [pscustomobject]@{ ok = $false; error = [string]$global:T13kFxError } }
        return [pscustomobject]@{ ok = $true; date = [string]$global:T13kFxDate; rate = [double]$global:T13kFxRate }
    }
}
function Read-Fx([string] $Root) { return (Read-OrchFxFile $Root) }
function Write-FxFile([string] $Root, [string] $FetchedUtc, [double] $Rate = 1.5, [bool] $Ok = $true, [string] $ErrorText = '') {
    $obj = [ordered]@{
        fetchedUtc = $FetchedUtc; rateDate = '2026-11-04'; rate = $Rate
        source = 'frankfurter (ECB)'; ok = $Ok; error = $ErrorText
    }
    Write-Text (Join-Path $Root 'usage\fx-usd-aud.json') ((ConvertTo-Json -InputObject $obj) + "`n")
}
function Get-LocalNoonUtc([int] $DaysOffset) {
    return ([DateTime]::Today.AddDays($DaysOffset).AddHours(12)).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}
function Get-UtcMinutesAgo([int] $Minutes) {
    return [DateTime]::UtcNow.AddMinutes(-$Minutes).ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Test-DailyScenario {
    param([string] $Root)
    Set-FakeFx 'ok' 1.5
    $first = Update-OrchFxRate -Root $Root -Force
    $null = Update-OrchFxRate -Root $Root
    Check 'a second update on the same local day does not fetch' ([int]$global:T13kFxCount -eq 1 -and [string]$first.status -eq 'ok') ("calls=" + $global:T13kFxCount)
    Write-FxFile $Root (Get-LocalNoonUtc -1) 1.5 $true ''
    $global:T13kFxRate = 1.6
    $null = Update-OrchFxRate -Root $Root
    $fx = Read-Fx $Root
    Check 'the next local day fetches and stores the new rate' ([int]$global:T13kFxCount -eq 2 -and [double]$fx.rate -eq 1.6) ("calls=" + $global:T13kFxCount + ' rate=' + $fx.rate)
    return ($script:failures -eq 0)
}

function Test-FailureScenario {
    param([string] $Root)
    Set-FakeFx 'ok' 1.5
    $null = Update-OrchFxRate -Root $Root -Force
    Set-FakeFx 'fail' 1.5 '2026-11-04' 'HTTP 500'
    $null = Update-OrchFxRate -Root $Root -Force
    $failed = Read-Fx $Root
    Check 'a failed fetch keeps the last good rate and marks ok false' ([double]$failed.rate -eq 1.5 -and -not [bool]$failed.ok -and [string]$failed.error -eq 'HTTP 500') ($failed | ConvertTo-Json -Compress)
    Write-FxFile $Root (Get-UtcMinutesAgo 30) 1.5 $false 'HTTP 500'
    $before = [int]$global:T13kFxCount
    $null = Update-OrchFxRate -Root $Root
    Check 'a retry sooner than one hour is not attempted' ([int]$global:T13kFxCount -eq $before) ("calls=" + $global:T13kFxCount)
    Write-FxFile $Root (Get-UtcMinutesAgo 61) 1.5 $false 'HTTP 500'
    Set-FakeFx 'ok' 1.6 '2026-11-04' 'HTTP 500' -KeepCount
    $null = Update-OrchFxRate -Root $Root
    $retried = Read-Fx $Root
    Check 'a retry after one hour is attempted' ([int]$global:T13kFxCount -eq ($before + 1) -and [double]$retried.rate -eq 1.6) ("calls=" + $global:T13kFxCount + ' rate=' + $retried.rate)
    return ($script:failures -eq 0)
}

function Test-RangeScenario {
    param([string] $Root)
    Set-FakeFx 'ok' 1.5
    $null = Update-OrchFxRate -Root $Root -Force
    Set-FakeFx 'ok' 5.0
    $null = Update-OrchFxRate -Root $Root -Force
    $fx = Read-Fx $Root
    Check 'an out-of-range fetch is rejected and the last rate is kept' ([double]$fx.rate -eq 1.5 -and -not [bool]$fx.ok -and [string]$fx.error -eq 'rate out of range') ($fx | ConvertTo-Json -Compress)
    return ($script:failures -eq 0)
}

function Test-OverrideScenario {
    param([string] $Root)
    Write-Text (Join-Path $Root 'usage\balance-config.json') '{"enabled":true,"intervalSeconds":300,"toppedUpTotalUsd":null,"audRateOverride":1.2345}'
    Write-FxFile $Root (Get-LocalNoonUtc 0) 2.0 $true ''
    Set-FakeFx 'ok' 2.0
    $view = Get-OrchFxView $Root
    Check 'the override wins over the stored rate' ([double]$view.rate -eq 1.2345 -and [string]$view.source -eq 'override') ($view | ConvertTo-Json -Compress)
    $money = Format-OrchFxMoney 10 $view '0.00'
    Check 'the override is used for AUD conversion' ($money -eq '$10.00 USD · A$12.35') $money
    $null = Update-OrchFxRate -Root $Root -Force
    Check 'an override does not trigger a fetch' ([int]$global:T13kFxCount -eq 0) ("calls=" + $global:T13kFxCount)
    return ($script:failures -eq 0)
}

function Test-PageScenario {
    param([string] $Root)
    Write-FxFile $Root (Get-LocalNoonUtc 0) 1.5 $true ''
    Write-Text (Join-Path $Root 'usage\deepseek-balance.json') '{"utc":"2026-11-05T00:00:00Z","ok":true,"status":"ok","isAvailable":true,"currency":"USD","total":10,"granted":0,"toppedUp":10,"error":""}'
    $fx = Get-OrchFxView $Root
    $balance = Get-OrchBalanceView $Root
    $view = [ordered]@{
        spend = [ordered]@{ cost = 10.0; costText = '$10.00'; missing = @(); budgetSet = $false; budgetUsd = $null; pct = 0.0 }
        tokens = [ordered]@{ total = 0; messages = 0; input = 0; output = 0 }
        agents = [ordered]@{ working = 0; knownToday = 0; waiting = 0; editorSlots = '0 / 1'; editorText = 'free' }
        testHealth = [ordered]@{ available = $false; passed = 0; total = 0; failures = 0; label = 'runs' }
        mail = [ordered]@{ totalWaiting = 0; orchestratorWaiting = 0 }
        cli = [ordered]@{ over = [ordered]@{ count = 0; worstRatio = 0.0 } }
        fx = $fx; balance = $balance
    }
    $tile = Get-OrchUsageBalanceTileHtml $view
    $kpi = Get-OrchUsageKpiHtml $view
    Check 'the balance tile shows the AUD value at the fixture rate' ($tile.Contains('A$15.00') -and $tile.Contains('1 USD = 1.5000 AUD, ECB 2026-11-04')) $tile
    Check 'the spend KPI shows the AUD value at the fixture rate' ($kpi.Contains('A$15.00')) $kpi
    $orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
    $psExe = Join-Path $PSHOME 'powershell.exe'
    $env:DEEPSEEK_API_KEY = ''
    $env:USERPROFILE = (Join-Path $Root 'home')
    $usageInputs = Join-Path $Root 'usage-inputs'
    $null = New-Item -ItemType Directory -Path (Join-Path $usageInputs 'claude') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $usageInputs 'bridge') -Force
    $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $usageInputs 'claude')
    $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $usageInputs 'bridge')
    $env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $usageInputs 'last-job.txt')
    $env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    Remove-Item -LiteralPath (Join-Path $Root 'usage\fx-usd-aud.json') -Force
    $fx = Get-OrchFxView $Root
    $view.fx = $fx; $view.balance = (Get-OrchBalanceView $Root)
    $tile = Get-OrchUsageBalanceTileHtml $view
    $kpi = Get-OrchUsageKpiHtml $view
    Check 'without a rate the page shows USD only, never A$0.00 or NaN' (-not $tile.Contains('A$') -and -not $kpi.Contains('A$') -and -not $tile.Contains('NaN') -and -not $kpi.Contains('NaN')) ($tile + $kpi)
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage -Html -StateRoot $Root *> (Join-Path $Root 'page-no-fx.log')
    $noFxPath = Join-Path $Root 'usage\index.html'
    $noFxPage = ''
    if ([IO.File]::Exists($noFxPath)) { $noFxPage = [IO.File]::ReadAllText($noFxPath); Copy-Item -LiteralPath $noFxPath -Destination (Join-Path $Root 'index-no-fx.html') -Force }
    Check 'the built page without a rate has no A$ and no NaN' ($LASTEXITCODE -eq 0 -and -not $noFxPage.Contains('A$') -and -not ($noFxPage -match '>NaN<')) ("exit=" + $LASTEXITCODE)

    Write-FxFile $Root (Get-LocalNoonUtc 0) 1.5 $true ''
    $pageLog = Join-Path $Root 'page-build.log'
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage -Html -StateRoot $Root *> $pageLog
    $pagePath = Join-Path $Root 'usage\index.html'
    Check 'usage -Html builds a page' ($LASTEXITCODE -eq 0 -and [IO.File]::Exists($pagePath)) ("exit=" + $LASTEXITCODE)
    if ([IO.File]::Exists($pagePath)) {
        $page = [IO.File]::ReadAllText($pagePath)
        $m = [regex]::Match($page, '<script type="application/json" id="usage-data">(.*?)</script>')
        $data = $null
        try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { }
        Check 'page DATA carries the rate and date' ($null -ne $data -and [double]$data.fx.rate -eq 1.5 -and [string]$data.fx.rateDate -eq '2026-11-04') ''
    }
    $fxCli = Join-Path $Root 'fx-cli.txt'
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage fx -Json -StateRoot $Root *> $fxCli
    $fxData = $null
    try { $fxData = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fxCli)) -ErrorAction Stop } catch { }
    Check 'usage fx -Json prints the rate' ($LASTEXITCODE -eq 0 -and $null -ne $fxData -and [double]$fxData.rate -eq 1.5) ([IO.File]::ReadAllText($fxCli))
    $balCli = Join-Path $Root 'balance-cli.txt'
    & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage balance -StateRoot $Root *> $balCli
    $balText = ''
    if ([IO.File]::Exists($balCli)) { $balText = [IO.File]::ReadAllText($balCli) }
    Check 'usage balance prints the AUD value' ($LASTEXITCODE -eq 0 -and $balText.Contains('A$15.00')) $balText
    return ($script:failures -eq 0)
}

function Test-UrlOnlyScenario {
    param([string] $Root)
    $bad = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $script:ScriptsRoot -Filter '*.ps1' -File)) {
        if ($file.Name -eq 'OrchFx.ps1') { continue }
        if ([IO.File]::ReadAllText($file.FullName).Contains($fxEndpoint)) { $bad += $file.Name }
    }
    Check 'the frankfurter endpoint appears only in OrchFx.ps1' ($bad.Count -eq 0) ($bad -join ', ')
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

$mutations = @(
    [pscustomobject]@{ Name = 'daily'; File = 'OrchFx.ps1'; Test = 'Test-DailyScenario'
        Old = 'if ($attempt.ToLocalTime().Date -ge (Get-Date).Date) {'; New = 'if ($false) {' },
    [pscustomobject]@{ Name = 'failure-keep'; File = 'OrchFx.ps1'; Test = 'Test-FailureScenario'
        Old = 'if ($null -ne $rate -and (Test-OrchFxRateInRange $rate)) {'; New = 'if ($false) {' },
    [pscustomobject]@{ Name = 'hourly'; File = 'OrchFx.ps1'; Test = 'Test-FailureScenario'
        Old = '} elseif (($now - $attempt).TotalHours -lt 1) {'; New = '} elseif ($false) {' },
    [pscustomobject]@{ Name = 'sanity'; File = 'OrchFx.ps1'; Test = 'Test-RangeScenario'
        Old = 'elseif (-not (Test-OrchFxRateInRange $rate)) {'; New = 'elseif ($false) {' },
    [pscustomobject]@{ Name = 'override'; File = 'OrchFx.ps1'; Test = 'Test-OverrideScenario'
        Old = 'if ($null -ne $override) {'; New = 'if ($false) {' },
    [pscustomobject]@{ Name = 'page-aud'; File = 'OrchFx.ps1'; Test = 'Test-PageScenario'
        Old = "if (-not [bool](Get-OrchFxField `$Fx 'available') -or `$null -eq `$rate) { return `$usd }"
        New = "if (-not [bool](Get-OrchFxField `$Fx 'available') -or `$null -eq `$rate) { return `$usd + ' USD · A`$0.00' }" },
    [pscustomobject]@{ Name = 'url-only'; File = 'OrchUsagePageBalance.ps1'; Test = 'Test-UrlOnlyScenario'
        Old = '# Windows PowerShell 5.1 only. No network and no external URL is ever put on the page.'
        New = ('# Windows PowerShell 5.1 only. ' + $fxEndpoint) }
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

$urlCase = Join-Path $StateRoot 'cases\url-only'
$url = Invoke-ScenarioChild 'Test-UrlOnlyScenario' $script:BaseScripts $urlCase 'clean-url-only'
Check 'clean url-only: endpoint is only in OrchFx.ps1' ($url.exit -eq 0) $url.output
$tooLong = @()
foreach ($file in @(Get-ChildItem -LiteralPath $script:BaseScripts -Filter '*.ps1' -File) + @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Test-Fx.ps1' -File)) {
    if ((Get-Content -LiteralPath $file.FullName).Count -ge 500) { $tooLong += $file.Name }
}
Check 'every touched script is under 500 lines' ($tooLong.Count -eq 0) ($tooLong -join ', ')

Write-Host ''
Write-Host ("fx tests: " + $script:passes + " passed, " + $script:failures + " failed")
if ($script:failures -gt 0) { exit 1 }
exit 0
