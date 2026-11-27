# Test-OllamaAutostart.ps1 - local Ollama autostart, back-off and the Info rail row.
# Offline only: probe and launcher seams are scriptblocks; no request, no real launch.
# Windows PowerShell 5.1 only.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

# T19a: every orch suite refuses outside a lab. This station is a lab copy whose
# folder is not named orch-lab*, so accept A:\ZomberaTemp\<lab>\repo only.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
if (Test-OrchLabSuitePath $PSScriptRoot) {
    Assert-OrchLabSuite $PSScriptRoot
} else {
    $suiteFull = [IO.Path]::GetFullPath($PSScriptRoot)
    if ($suiteFull -notmatch '(?i)^A:\\ZomberaTemp\\[^\\]+\\repo\\scripts\\orch\\tests$') {
        [Console]::Error.WriteLine('refused: this suite runs only in a lab copy under A:\ZomberaTemp')
        exit 9
    }
}

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
if (-not ([IO.Path]::GetFullPath($PSScriptRoot)).StartsWith($labRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw "suite is not under the lab root: $PSScriptRoot"
}
$root = Join-Path $testBase ('ollama-autostart-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$root = [IO.Path]::GetFullPath($root)
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a fixture root outside the lab test-state: $root"
}
$null = New-Item -ItemType Directory -Path $root -Force

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchOllamaStart.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatOps.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatOps.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Write-Status([string] $Case, [bool] $Ok, [string] $CheckedUtc, [string] $Model = '', [int] $Busy = 0, [int] $Slots = 4) {
    $backend = [ordered]@{
        name = 'rx6600'; baseUrl = 'http://127.0.0.1:11434'; gpu = 'RX 6600'; slots = $Slots; weight = 1
        pauseDuringEditorSlot = $false; ok = $Ok; error = $(if ($Ok) { '' } else { 'fixture endpoint unavailable' })
        version = '0.40.13-fixture'; checkedUtc = $CheckedUtc; loadedModel = $Model
        busy = $Busy; tokensPerSec = 30; loaded = @(); models = @()
    }
    Write-Json (Join-Path $Case 'usage\ollama-status.json') ([ordered]@{
        ok = $Ok; version = '0.40.13-fixture'
        error = $(if ($Ok) { '' } else { 'rx6600: fixture endpoint unavailable' })
        checkedUtc = $CheckedUtc; loadedModel = $Model; loaded = @(); models = @()
        backends = @($backend)
    })
}
function New-Probe([bool] $Up) { return { param() return $Up }.GetNewClosure() }

# 1. Up: no process check, no launch, no back-off record.
$case = New-Case 'running'
$script:launches = 0
$script:launcher = { param($Path, $Environment) $script:launches++ }
$result = Start-OrchOllamaIfDown -Root $case -NowUtc ([DateTime]::UtcNow) -Probe (New-Probe $true) -Launcher $script:launcher
Check 'a responsive server returns running without launching' ([string]$result.state -eq 'running' -and -not [bool]$result.launched -and $script:launches -eq 0) "state=$($result.state) launches=$script:launches"
Check 'the running result is a small ordered hashtable with checkedUtc' ($result -is [System.Collections.Specialized.OrderedDictionary] -and @($result.Keys).Count -eq 4 -and -not [string]::IsNullOrWhiteSpace([string]$result.checkedUtc)) ($result.Keys -join ',')

# 2. A process named ollama may still be loading: report starting and never launch.
$case = New-Case 'process-present'
$script:launches = 0
$result = Start-OrchOllamaIfDown -Root $case -Probe (New-Probe $false) -ProcessProbe { param() return $true } -Launcher $script:launcher
Check 'an existing ollama process is starting, not launched' ([string]$result.state -eq 'starting' -and -not [bool]$result.launched -and $script:launches -eq 0) "state=$($result.state) launches=$script:launches"

# 3. Down with no process: launch once, pass exactly the RX 6600 child env.
$case = New-Case 'down-launch'
$script:launches = 0
$script:lastLauncherPath = ''
$script:lastLauncherEnv = @{}
$script:launcher = {
    param($Path, $Environment)
    $script:launches++
    $script:lastLauncherPath = [string]$Path
    $script:lastLauncherEnv = @{}
    foreach ($k in $Environment.Keys) { $script:lastLauncherEnv[[string]$k] = [string]$Environment[$k] }
}
$now = [DateTime]::UtcNow
$result = Start-OrchOllamaIfDown -Root $case -NowUtc $now -Probe (New-Probe $false) -ProcessProbe { param() return $false } -Launcher $script:launcher
Check 'a down server with no process is launched exactly once' ([string]$result.state -eq 'launched' -and [bool]$result.launched -and $script:launches -eq 1) "state=$($result.state) launches=$script:launches"
Check 'the launch uses ollama app.exe' ($script:lastLauncherPath -match '(?i)\\Programs\\Ollama\\ollama app\.exe$') $script:lastLauncherPath
Check 'the child gets GGML_VK_VISIBLE_DEVICES=1 (RX 6600, never Vulkan0)' ($script:lastLauncherEnv.ContainsKey('GGML_VK_VISIBLE_DEVICES') -and $script:lastLauncherEnv['GGML_VK_VISIBLE_DEVICES'] -eq '1') ($script:lastLauncherEnv | ConvertTo-Json -Compress)
Check 'the child gets OLLAMA_NUM_PARALLEL=4 and OLLAMA_CONTEXT_LENGTH=8192' ($script:lastLauncherEnv['OLLAMA_NUM_PARALLEL'] -eq '4' -and $script:lastLauncherEnv['OLLAMA_CONTEXT_LENGTH'] -eq '8192') ($script:lastLauncherEnv | ConvertTo-Json -Compress)
Check 'the child environment carries only the three pinned values' ($script:lastLauncherEnv.Keys.Count -eq 3) ($script:lastLauncherEnv.Keys -join ',')
$recordPath = Join-Path $case 'usage\ollama-autostart.json'
$record = $null
if ([IO.File]::Exists($recordPath)) { $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($recordPath)) }
Check 'a successful launch is recorded in usage\ollama-autostart.json' ($null -ne $record -and -not [string]::IsNullOrWhiteSpace([string]$record.lastAttemptUtc) -and [string]$record.state -eq 'launched') $recordPath

# 4. Back-off: never a second launch inside 300 s, then allowed again after it.
$script:launches = 0
$result = Start-OrchOllamaIfDown -Root $case -NowUtc $now.AddSeconds(5) -Probe (New-Probe $false) -ProcessProbe { param() return $false } -Launcher $script:launcher
Check 'a second launch inside 300 s returns backoff without calling the launcher' ([string]$result.state -eq 'backoff' -and -not [bool]$result.launched -and $script:launches -eq 0) "state=$($result.state) launches=$script:launches"
$result = Start-OrchOllamaIfDown -Root $case -NowUtc $now.AddSeconds(301) -Probe (New-Probe $false) -ProcessProbe { param() return $false } -Launcher $script:launcher
Check 'after 300 s the back-off expires and a launch is attempted again' ([string]$result.state -eq 'launched' -and $script:launches -eq 1) "state=$($result.state) launches=$script:launches"
$case2 = New-Case 'backoff-record'
Write-Json (Join-Path $case2 'usage\ollama-autostart.json') ([ordered]@{ lastAttemptUtc = $now.AddSeconds(-10).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); state = 'launched'; reason = 'fixture' })
$script:launches = 0
$result = Start-OrchOllamaIfDown -Root $case2 -NowUtc $now -Probe (New-Probe $false) -ProcessProbe { param() return $false } -Launcher $script:launcher
Check 'a recorded attempt 10 s old is honoured as backoff' ([string]$result.state -eq 'backoff' -and [string]$result.reason -match 'last launch attempt' -and $script:launches -eq 0) "state=$($result.state) reason=$($result.reason)"

# 5. Probe failure is data, not an exception; no record is written.
$case = New-Case 'probe-error'
$threw = $false
$result = $null
try {
    $result = Start-OrchOllamaIfDown -Root $case -Probe { param() throw 'fixture probe failure' } -ProcessProbe { param() return $false } -Launcher $script:launcher
} catch { $threw = $true }
Check 'a throwing probe never throws into the caller' ((-not $threw) -and $null -ne $result) "threw=$threw"
Check 'a probe failure returns down with the reason kept' ([string]$result.state -eq 'down' -and -not [bool]$result.launched -and [string]$result.reason -match 'probe error') "state=$($result.state) reason=$($result.reason)"
Check 'a probe failure writes no autostart record' (-not [IO.File]::Exists((Join-Path $case 'usage\ollama-autostart.json'))) ''

# 5b. The env probe seam is also inert under test-state, including the throw mode.
$case = New-Case 'env-probe'
$savedProbe = $env:ORCH_TEST_OLLAMA_PROBE
try {
    $env:ORCH_TEST_OLLAMA_PROBE = 'throw'
    $threw = $false
    try { $result = Start-OrchOllamaIfDown -Root $case } catch { $threw = $true }
    Check 'the test-state probe seam never throws either' ((-not $threw) -and [string]$result.state -eq 'down') "threw=$threw state=$($result.state)"
} finally {
    if ($null -eq $savedProbe) { Remove-Item -Path 'env:ORCH_TEST_OLLAMA_PROBE' -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_OLLAMA_PROBE = $savedProbe }
}

# 5c. Test-state without any seam is inert: no probe, no process scan, no launch.
$case = New-Case 'inert'
$result = Start-OrchOllamaIfDown -Root $case
Check 'test-state without a seam is inert and never launches' ([string]$result.state -eq 'unknown' -and -not [bool]$result.launched -and -not [IO.File]::Exists((Join-Path $case 'usage\ollama-autostart.json'))) "state=$($result.state) reason=$($result.reason)"

# 5d. The ORCH_TEST_OLLAMA_LAUNCHER script-path seam is honoured under test-state.
$case = New-Case 'env-launcher'
$launcherPath = Join-Path $case 'fake-launcher.ps1'
Write-Text $launcherPath @'
param($Path, $EnvVars)
$record = [ordered]@{ path = [string]$Path; env = [ordered]@{} }
foreach ($k in $EnvVars.Keys) { $record.env[[string]$k] = [string]$EnvVars[$k] }
$out = Join-Path $PSScriptRoot 'launch-record.json'
[IO.File]::WriteAllText($out, ((ConvertTo-Json -InputObject $record -Depth 5 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
'@
$savedProbe = $env:ORCH_TEST_OLLAMA_PROBE
$savedLauncher = $env:ORCH_TEST_OLLAMA_LAUNCHER
try {
    $env:ORCH_TEST_OLLAMA_PROBE = 'down'
    $env:ORCH_TEST_OLLAMA_LAUNCHER = $launcherPath
    $result = Start-OrchOllamaIfDown -Root $case -NowUtc $now
    $launchRecord = $null
    $launchRecordPath = Join-Path $case 'launch-record.json'
    if ([IO.File]::Exists($launchRecordPath)) { $launchRecord = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($launchRecordPath)) }
    Check 'the ORCH_TEST_OLLAMA_LAUNCHER script path is used under test-state' ([string]$result.state -eq 'launched' -and $null -ne $launchRecord -and $null -ne $launchRecord.env) "state=$($result.state) record=$launchRecordPath"
    Check 'the env launcher receives the three pinned child values' ($null -ne $launchRecord -and [string]$launchRecord.env.GGML_VK_VISIBLE_DEVICES -eq '1' -and [string]$launchRecord.env.OLLAMA_NUM_PARALLEL -eq '4' -and [string]$launchRecord.env.OLLAMA_CONTEXT_LENGTH -eq '8192') ''
} finally {
    if ($null -eq $savedProbe) { Remove-Item -Path 'env:ORCH_TEST_OLLAMA_PROBE' -ErrorAction SilentlyContinue } else { $env:ORCH_TEST_OLLAMA_PROBE = $savedProbe }
    if ($null -eq $savedLauncher) { Remove-Item -Path 'env:ORCH_TEST_OLLAMA_LAUNCHER' -ErrorAction SilentlyContinue } else { $env:ORCH_TEST_OLLAMA_LAUNCHER = $savedLauncher }
}

# 6. Info rail data and rendering: up, down, stale, busy and starting.
$now = [DateTime]::UtcNow
$fresh = $now.AddSeconds(-5).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
$opsCase = New-Case 'ops-up'
Write-Status $opsCase $true $fresh 'qwen2.5-coder:7b' 1
$ops = Get-OrchChatOps -Root $opsCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
Check 'ops.ollama reports running with the loaded model' ([string]$ops.ollama.state -eq 'running' -and [string]$ops.ollama.value -eq 'running · qwen2.5-coder:7b' -and -not [bool]$ops.ollama.stale) "state=$($ops.ollama.state) value=$($ops.ollama.value) stale=$($ops.ollama.stale)"
$html = Get-OrchUsageChatOpsHtml $ops $false
$blenderPos = $html.IndexOf('data-op="blender"')
$ollamaPos = $html.IndexOf('data-op="ollama"')
$balancePos = $html.IndexOf('data-op="balance"')
Check 'the initial HTML renders the Ollama row directly after Blender' ($blenderPos -ge 0 -and $ollamaPos -gt $blenderPos -and $balancePos -gt $ollamaPos) "blender=$blenderPos ollama=$ollamaPos balance=$balancePos"
Check 'the initial Ollama row carries the Ollama label and model text' ($html -match '(?s)data-op="ollama".*?Ollama.*?qwen2\.5-coder:7b') ''
Check 'the initial Ollama row uses the currentColor llama SVG mark' ($html -match '(?s)data-op="ollama".*?data-driver="ollama".*?viewBox="0 0 16 16".*?currentColor') ''

$busyCase = New-Case 'ops-busy'
Write-Status $busyCase $true $fresh '' 1 4
$busyOps = Get-OrchChatOps -Root $busyCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
Check 'ops.ollama shows the busy slot fraction when no model is loaded' ([string]$busyOps.ollama.value -eq 'running · 1/4 busy') "value=$($busyOps.ollama.value)"

$downCase = New-Case 'ops-down'
Write-Status $downCase $false $fresh
$downOps = Get-OrchChatOps -Root $downCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
$downHtml = Get-OrchUsageChatOpsHtml $downOps $false
Check 'ops.ollama reports down from a failed cached status' ([string]$downOps.ollama.state -eq 'down' -and [string]$downOps.ollama.value -eq 'down' -and -not [bool]$downOps.ollama.stale) "state=$($downOps.ollama.state) value=$($downOps.ollama.value)"
Check 'the down row renders the word down' ($downHtml -match '>down<') ''

$staleCase = New-Case 'ops-stale'
Write-Status $staleCase $true $now.AddSeconds(-300).ToString('yyyy-MM-ddTHH:mm:ss.fffZ') 'qwen2.5-coder:7b'
$staleOps = Get-OrchChatOps -Root $staleCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
$staleHtml = Get-OrchUsageChatOpsHtml $staleOps $false
Check 'a checkedUtc older than 120 s marks ops.ollama stale' ([bool]$staleOps.ollama.stale -and [string]$staleOps.ollama.state -eq 'running') "stale=$($staleOps.ollama.stale)"
Check 'the stale Ollama row shows the stale suffix' ($staleHtml -match 'qwen2\.5-coder:7b · stale') ''

$startCase = New-Case 'ops-starting'
Write-Status $startCase $false $now.AddSeconds(-5).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
Write-Json (Join-Path $startCase 'usage\ollama-autostart.json') ([ordered]@{ lastAttemptUtc = $now.AddSeconds(-3).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); state = 'launched'; reason = 'fixture' })
$startOps = Get-OrchChatOps -Root $startCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
Check 'a recent autostart attempt upgrades a down cache to starting' ([string]$startOps.ollama.state -eq 'starting' -and [string]$startOps.ollama.value -eq 'starting') "state=$($startOps.ollama.state) value=$($startOps.ollama.value)"

$unknownCase = New-Case 'ops-unknown'
$unknownOps = Get-OrchChatOps -Root $unknownCase -Mode 'claude' -State $null -Rows @() -NowUtc $now
Check 'no cache and no autostart record stays unknown' ([string]$unknownOps.ollama.state -eq 'unknown' -and [string]$unknownOps.ollama.value -eq 'unknown') "state=$($unknownOps.ollama.state)"

# 7. The live top-chip updater keeps the same Ollama order and values.
$js = Get-OrchUsageChatScript
$jsBlender = $js.IndexOf('topChipSet(host,"blender"')
$jsOllama = $js.IndexOf('topChipSet(host,"ollama"')
Check 'the live chip updater renders the Ollama value directly after Blender' ($jsBlender -ge 0 -and $jsOllama -gt $jsBlender) "blender=$jsBlender ollama=$jsOllama"
Check 'the live chip updater uses the shared text-only topChipSet path' ($js.Contains('function renderTopChips') -and $js.Contains('function topChipSet') -and $js.Contains('textContent=value')) ''

Write-Host "`nollama autostart: $script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
