# Test-Ollama.ps1 - the local Ollama seam, benchmark and fleet worker. PowerShell 5.1 only.
# Fake seam only: no test calls the real server. Exit 0 only when every check passes.
[CmdletBinding()]
param([string] $Only, [string] $LabRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
} else {
    $LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
}
$testBase = [IO.Path]::GetFullPath((Join-Path $LabRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('ollama-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
. (Join-Path $PSScriptRoot 'FixtureRoots.ps1')
$orchDir = Join-Path $LabRoot 'scripts\orch'
$orch = Join-Path $orchDir 'orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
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

$fakePath = Join-Path $root 'fake-seam.ps1'
$fakeText = @'
function Invoke-OrchOllamaRequest {
    param([string] $Method = 'GET', [string] $Path = '/api/version', $Body = $null, [int] $TimeoutSec = 120, [string] $Root = '')
    $mode = [string]$env:ORCH_TEST_OLLAMA_MODE
    if ([string]::IsNullOrWhiteSpace($mode)) { $mode = 'ok' }
    if ($mode -eq 'down') { return [pscustomobject]@{ ok = $false; status = 0; json = $null; text = ''; error = 'fake: connection refused' } }
    if ($Path -eq '/api/version') { return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ version = '0.40.13-fake' }; text = '{}'; error = '' } }
    if ($Path -eq '/api/tags') {
        $m = [pscustomobject]@{ name = 'qwen2.5-coder:7b'; size = 4700000000; modified_at = '2026-11-05T00:00:00Z'; details = [pscustomobject]@{ family = 'qwen2'; parameter_size = '7.6B'; quantization_level = 'Q4_K_M' } }
        return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ models = @($m) }; text = '{}'; error = '' }
    }
    if ($Path -eq '/api/ps') {
        $m = [pscustomobject]@{ name = 'qwen2.5-coder:7b'; size = 4700000000; size_vram = 4300000000; expires_at = '2026-11-05T01:00:00Z' }
        return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ models = @($m) }; text = '{}'; error = '' }
    }
    if ($Path -eq '/api/chat') {
        $ms = 0
        try { $ms = [int]$env:ORCH_TEST_OLLAMA_SLEEP_MS } catch { }
        if ($ms -gt 0) { Start-Sleep -Milliseconds $ms }
        $content = 'fake reply'
        $fmt = ''
        if ($null -ne $Body) { try { $fmt = [string]$Body['format'] } catch { } }
        if ($fmt -eq 'json') {
            $content = '{"suite":"inventory","cases":[]}'
            if ($mode -eq 'badjson') { $content = 'this is not json' }
        }
        $json = [pscustomobject]@{
            message = [pscustomobject]@{ role = 'assistant'; content = $content }
            done = $true
            total_duration = 900000000; load_duration = 100000000
            prompt_eval_count = 100; prompt_eval_duration = 200000000
            eval_count = 50; eval_duration = 300000000
        }
        return [pscustomobject]@{ ok = $true; status = 200; json = $json; text = '{}'; error = '' }
    }
    return [pscustomobject]@{ ok = $false; status = 404; json = $null; text = ''; error = 'fake: unknown path' }
}
'@
Write-Text $fakePath $fakeText
$script:baseVars = Merge-OrchFixtureRoots $root @{
    ORCH_TEST_OLLAMA_SEAM = $fakePath; ORCH_TEST_OLLAMA_MODE = 'ok'; ORCH_TEST_OLLAMA_SLEEP_MS = '0'
}
$env:ORCH_TEST_OLLAMA_SEAM = $fakePath

function Set-FakeMode([string] $Mode, [int] $SleepMs = 0) {
    $env:ORCH_TEST_OLLAMA_MODE = $Mode
    $env:ORCH_TEST_OLLAMA_SLEEP_MS = [string]$SleepMs
    $script:baseVars['ORCH_TEST_OLLAMA_MODE'] = $Mode
    $script:baseVars['ORCH_TEST_OLLAMA_SLEEP_MS'] = [string]$SleepMs
}
function Load-Ollama {
    . (Join-Path $orchDir 'OrchOllama.ps1')
    . (Join-Path $orchDir 'OrchOllamaBenchProbe.ps1')
    . (Join-Path $orchDir 'OrchOllamaBench.ps1')
}
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Get-JsonFrom([string] $Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try { return (ConvertFrom-Json -InputObject $Text -ErrorAction Stop) } catch { return $null }
}

# 1. A non-local base URL is refused before any request is made.
function Test-NonLocalRefused {
    $state = New-Case 'nonlocal'
    Write-Json (Join-Path $state 'usage\ollama-config.json') ([ordered]@{ baseUrl = 'http://192.168.50.9:11434' })
    $saved = $env:ORCH_TEST_OLLAMA_SEAM
    $env:ORCH_TEST_OLLAMA_SEAM = ''
    . (Join-Path $orchDir 'OrchOllama.ps1')
    $threw = $false; $message = ''
    try { $null = Invoke-OrchOllamaRequest -Method GET -Path '/api/version' -Root $state } catch { $threw = $true; $message = $_.Exception.Message }
    MustDetect 'non-local baseUrl is refused' ($threw -and $message -match 'non-local') $message
    $env:ORCH_TEST_OLLAMA_SEAM = $saved
    . Load-Ollama
}

# 2. A down server is data, not an exception; the page still builds.
function Test-DownStatusPage {
    $state = New-Case 'down'
    Set-FakeMode 'down'
    . Load-Ollama
    $status = $null; $threw = $false
    try { $status = Get-OrchOllamaStatus -Root $state } catch { $threw = $true }
    MustDetect 'down status never throws and returns ok:false' ((-not $threw) -and ($null -ne $status) -and (-not $status.ok) -and -not [string]::IsNullOrWhiteSpace($status.error))
    $r = Invoke-Orch $state @('ollama', 'status', '-Json') @{ ORCH_TEST_OLLAMA_MODE = 'down' }
    $data = Get-JsonFrom $r.out
    Check 'down status CLI exits 0 and prints ok:false JSON' ($r.exit -eq 0 -and $null -ne $data -and -not $data.ok) "exit=$($r.exit) out=$($r.out) err=$($r.err)"
    $page = Invoke-Orch $state @('usage', '-Html') @{ ORCH_TEST_OLLAMA_MODE = 'down' }
    $html = ''
    $path = Join-Path $state 'usage\index.html'
    if ([IO.File]::Exists($path)) { $html = [IO.File]::ReadAllText($path) }
    MustDetect 'usage page builds with Ollama down' ($page.exit -eq 0 -and $html.Contains('id="ollama-card"')) "exit=$($page.exit) err=$($page.err)"
    $block = [regex]::Match($html, 'id="ollama-state">([^<]*)<').Groups[1].Value
    Check 'page tile reports down' ($block -eq 'down') "state=$block"
}

# 3. Nanoseconds become ms and tokens/s comes from the server's own counts.
function Test-Timings {
    $state = New-Case 'timings'
    Set-FakeMode 'ok'
    . Load-Ollama
    Check 'ns to ms: 1500000000 -> 1500' ((ConvertFrom-OrchOllamaNs 1500000000) -eq 1500)
    Check 'tokens/s: 50 tokens in 1s -> 50' ((Get-OrchOllamaTokensPerSec 50 1000000000) -eq 50)
    $chat = Invoke-OrchOllamaChat -Model 'fake' -Messages @(@{ role = 'user'; content = 'hi' }) -Root $state
    $t = $chat.timings
    MustDetect 'chat converts total/load/prompt/eval ns to ms' ($t.totalMs -eq 900 -and $t.loadMs -eq 100 -and $t.promptEvalMs -eq 200 -and $t.evalMs -eq 300)
    Check 'chat keeps token counts and computes eval tokens/s' ($t.promptEvalCount -eq 100 -and $t.evalCount -eq 50 -and [math]::Abs([double]$t.evalTokensPerSec - 166.67) -lt 0.01) "tps=$($t.evalTokensPerSec)"
}

# 4. Queue ms is client wall minus the work the server did; the old value is overhead.
function Test-Queue {
    $state = New-Case 'queue'
    Set-FakeMode 'ok'
    . Load-Ollama
    MustDetect 'queue helper: 1200 - (100+200+300) = 600' ((Get-OrchOllamaQueueMs -WallMs 1200 -LoadMs 100 -PromptEvalMs 200 -EvalMs 300) -eq 600)
    Check 'old queue value is kept as overhead: 1200 - 950 = 250' ((Get-OrchOllamaQueueMs -WallMs 1200 -ServerTotalMs 950) -eq 250)
    $bench = Invoke-OrchOllamaBench -Model 'fake' -Concurrency 1 -Requests 1 -Root $state -NoWrite
    $r = @($bench.results)[0]
    $expected = [math]::Round([double]$r.wallMs - ([double]$r.loadMs + [double]$r.promptMs + [double]$r.evalMs), 1)
    $expectedOverhead = [math]::Round([double]$r.wallMs - [double]$r.totalMs, 1)
    Check 'bench request queue = wall - (load + prompt + eval)' ([math]::Abs([double]$r.queueMs - $expected) -lt 0.11) "queue=$($r.queueMs) expected=$expected"
    Check 'bench request overhead = wall - server total' ([math]::Abs([double]$r.overheadMs - $expectedOverhead) -lt 0.11) "overhead=$($r.overheadMs) expected=$expectedOverhead"
    Check 'bench summary keeps maxQueue and maxOverhead apart' ($null -ne $bench.maxQueueMs -and $null -ne $bench.maxOverheadMs) "queue=$($bench.maxQueueMs) overhead=$($bench.maxOverheadMs)"
}

# 5. Five requests overlap: the batch is < 2x one request and every result is kept.
function Test-Concurrency {
    $state = New-Case 'concurrency'
    Set-FakeMode 'ok' 900
    . Load-Ollama
    $one = Invoke-OrchOllamaBench -Model 'fake' -Concurrency 1 -Requests 1 -Root $state -NoWrite
    $five = Invoke-OrchOllamaBench -Model 'fake' -Concurrency 5 -Requests 5 -Root $state
    Check 'concurrency 5 keeps 5 results' (@($five.results).Count -eq 5 -and $five.completed -eq 5 -and $five.failed -eq 0) "results=$(@($five.results).Count) completed=$($five.completed)"
    MustDetect 'concurrency 5 batch wall < 2x one request' ($five.batchWallMs -lt (2 * $one.batchWallMs)) "one=$($one.batchWallMs) five=$($five.batchWallMs)"
    $jsonPath = Join-Path $state ("artifacts\orch\ollama\bench-$($five.stamp).json")
    $textPath = Join-Path $state ("artifacts\orch\ollama\bench-$($five.stamp).txt")
    Check 'bench writes json and txt artifacts' ([IO.File]::Exists($jsonPath) -and [IO.File]::Exists($textPath)) $jsonPath
    Check 'bench summary exposes p50/p95/max and queue' ($null -ne $five.p50Ms -and $null -ne $five.p95Ms -and $null -ne $five.maxMs -and $null -ne $five.maxQueueMs)
}

# 6. A reply asked for JSON is checked and an invalid one is counted.
function Test-JsonInvalid {
    $state = New-Case 'json'
    Set-FakeMode 'badjson'
    . Load-Ollama
    $bad = Invoke-OrchOllamaBench -Model 'fake' -Concurrency 1 -Requests 3 -Root $state -NoWrite
    $jsonRows = @($bad.results | Where-Object { $_.format -eq 'json' })
    MustDetect 'invalid JSON reply is counted as jsonValid:false' ($jsonRows.Count -ge 1 -and @($jsonRows | Where-Object { $_.jsonValid -eq $false }).Count -ge 1 -and $bad.jsonInvalid -ge 1) "invalid=$($bad.jsonInvalid)"
    Set-FakeMode 'ok'
    . Load-Ollama
    $good = Invoke-OrchOllamaBench -Model 'fake' -Concurrency 1 -Requests 3 -Root $state -NoWrite
    Check 'valid JSON reply is jsonValid:true' ($good.jsonInvalid -eq 0 -and @($good.results | Where-Object { $_.format -eq 'json' -and $_.jsonValid -eq $true }).Count -ge 1)
}

# 7. A missing GPU counter is unavailable, never zero.
function Test-GpuMissing {
    . Load-Ollama
    $gpu = Get-OrchOllamaGpuSample -UtilizationCounter '\No Such GPU Object(*)\Utilization Percentage' `
        -MemoryCounter '\No Such GPU Object(*)\Dedicated Usage'
    MustDetect 'missing GPU counters report available:false' ((-not $gpu.available) -and (-not $gpu.utilizationAvailable) -and (-not $gpu.memoryAvailable)) "available=$($gpu.available)"
    Check 'missing GPU counters are null, not 0' ($null -eq $gpu.utilizationPct -and $null -eq $gpu.memoryBytes)
}

# 7b. Adapters are reported per LUID; only the one whose VRAM rises is the Ollama adapter.
function Test-GpuAdapters {
    . Load-Ollama
    $samples = @(
        [pscustomobject]@{ gpuAdapters = @(
            [pscustomobject]@{ luid = 'luid_0x0_0xa'; utilizationPct = 5; memoryBytes = 1000 },
            [pscustomobject]@{ luid = 'luid_0x0_0xb'; utilizationPct = 0; memoryBytes = 16000000000 }) },
        [pscustomobject]@{ gpuAdapters = @(
            [pscustomobject]@{ luid = 'luid_0x0_0xa'; utilizationPct = 80; memoryBytes = 2000000000 },
            [pscustomobject]@{ luid = 'luid_0x0_0xb'; utilizationPct = 0; memoryBytes = 16000000000 }) }
    )
    $summary = Get-OrchOllamaGpuAdapterSummary $samples
    $a = @($summary.adapters | Where-Object { $_.luid -eq 'luid_0x0_0xa' })[0]
    $b = @($summary.adapters | Where-Object { $_.luid -eq 'luid_0x0_0xb' })[0]
    MustDetect 'GPU adapters stay separate and the rising adapter is ollamaAdapter' ($summary.available -and @($summary.adapters).Count -eq 2 -and [string]$summary.ollamaAdapter -eq 'luid_0x0_0xa' -and [bool]$a.ollamaAdapter -and -not [bool]$b.ollamaAdapter -and [long]$b.memoryBytes -eq 16000000000) "summary=$($summary | ConvertTo-Json -Depth 6 -Compress)"
    Check 'the 8 GB adapter is not summed with the other adapter' ([long]$a.memoryBytes -eq 2000000000) "a=$($a.memoryBytes) b=$($b.memoryBytes)"
    $grouped = Group-OrchGpuAdapters @(
        [pscustomobject]@{ instance = 'pid_1_luid_0x00000000_0x0000C0A1_phys_0_eng_0'; value = 30 },
        [pscustomobject]@{ instance = 'pid_2_luid_0x00000000_0x0000C0A1_phys_0_eng_0'; value = 50 },
        [pscustomobject]@{ instance = 'luid_0x00000000_0x0000D0B1_phys_0'; value = 10 }
    ) @([pscustomobject]@{ instance = 'luid_0x00000000_0x0000C0A1_phys_0'; value = 2048 })
    Check 'counter instances are grouped by LUID' (@($grouped).Count -eq 2 -and [double]$grouped[0].utilizationPct -eq 80 -and [long]$grouped[0].memoryBytes -eq 2048) ($grouped | ConvertTo-Json -Compress)
}

# 8. CLI status/ask/bench go through the same seam.
function Test-CliCommands {
    $state = New-Case 'cli'
    Set-FakeMode 'ok' 50
    . Load-Ollama
    $s = Invoke-Orch $state @('ollama', 'status', '-Json')
    $sd = Get-JsonFrom $s.out
    Check 'CLI ollama status -Json' ($s.exit -eq 0 -and $null -ne $sd -and $sd.ok -and $sd.version -eq '0.40.13-fake') "exit=$($s.exit) err=$($s.err)"
    $a = Invoke-Orch $state @('ollama', 'ask', '-Model', 'fake', '-Prompt', 'hello', '-Json')
    $ad = Get-JsonFrom $a.out
    Check 'CLI ollama ask -Json prints reply and timings' ($a.exit -eq 0 -and $null -ne $ad -and $ad.reply -eq 'fake reply' -and $ad.timings.totalMs -eq 900) "exit=$($a.exit) err=$($a.err)"
    $b = Invoke-Orch $state @('ollama', 'bench', '-Model', 'fake', '-Concurrency', '2', '-Requests', '2', '-Json')
    $bd = Get-JsonFrom $b.out
    Check 'CLI ollama bench -Json' ($b.exit -eq 0 -and $null -ne $bd -and $bd.completed -eq 2 -and $bd.requests -eq 2) "exit=$($b.exit) err=$($b.err)"
}

# 9. The Ollama URL literal appears in OrchOllama.ps1 only.
function Test-UrlOnly {
    $hits = @()
    foreach ($f in @(Get-ChildItem -LiteralPath $orchDir -Filter '*.ps1' -File)) {
        $text = [IO.File]::ReadAllText($f.FullName)
        if ($text.Contains('11434')) { $hits += $f.Name }
    }
    MustDetect 'Ollama URL appears only in OrchOllama.ps1' ($hits.Count -eq 1 -and $hits[0] -eq 'OrchOllama.ps1') ($hits -join ',')
}

. (Join-Path $PSScriptRoot 'Test-OllamaFleet.ps1')

$tests = [ordered]@{
    'non-local' = 'Test-NonLocalRefused'
    'down-page' = 'Test-DownStatusPage'
    'timings' = 'Test-Timings'
    'queue' = 'Test-Queue'
    'concurrency' = 'Test-Concurrency'
    'json-invalid' = 'Test-JsonInvalid'
    'gpu-missing' = 'Test-GpuMissing'
    'gpu-adapters' = 'Test-GpuAdapters'
    'fleet-ollama' = 'Test-FleetOllama'
    'cli' = 'Test-CliCommands'
    'url-only' = 'Test-UrlOnly'
}
foreach ($name in $tests.Keys) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $name) { continue }
    Write-Host "`n[$name]"
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nollama: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
