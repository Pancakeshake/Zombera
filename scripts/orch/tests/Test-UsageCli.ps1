<#
.SYNOPSIS
    Offline tests for CLI call timings: Claude, DeepSeek, orch, redaction, percentiles,
    incremental reads, running calls, suggestions and the must-detect swap control.
.DESCRIPTION
    Every fixture and every state root is under A:\ZomberaTemp\orch-lab\test-state.
    Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-cli-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCli.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCliView.ps1')

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Start-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}

function Wait-Host($Hosted, [int] $Seconds) {
    $exited = $Hosted.Process.WaitForExit($Seconds * 1000)
    $out = ''; $err = ''
    try { if ($Hosted.Out.Wait(5000)) { $out = $Hosted.Out.Result } } catch { }
    try { if ($Hosted.Err.Wait(5000)) { $err = $Hosted.Err.Result } } catch { }
    $code = -999; if ($Hosted.Process.HasExited) { $code = $Hosted.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $out; err = $err; exited = $exited }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}, [int] $Seconds = 120) {
    return (Wait-Host (Start-Host (@($orch) + $OrchArgs + @('-StateRoot', $Root)) $Vars) $Seconds)
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'claude\A--Zombera-fixture') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'bridge') -Force
    return $dir
}

function Get-Vars([string] $CaseRoot, [hashtable] $Extra = @{}) {
    $vars = @{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $CaseRoot 'claude\A--Zombera-fixture')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $CaseRoot 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $CaseRoot 'last-job.txt')
        ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    }
    foreach ($k in $Extra.Keys) { $vars[$k] = $Extra[$k] }
    return $vars
}

function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-JsonLines([string] $Path, [object[]] $Objects) {
    Write-Text $Path (((@($Objects | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 10 })) -join "`n") + "`n")
}

function Format-Stamp([DateTime] $Value) {
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function New-ToolUse([string] $Id, [string] $Command, [string] $Stamp) {
    return [ordered]@{
        type = 'assistant'; timestamp = $Stamp; cwd = 'A:\Zombera'; gitBranch = 'main'
        message = [ordered]@{
            id = ('m-' + $Id); role = 'assistant'
            content = @([ordered]@{ type = 'tool_use'; id = $Id; name = 'Bash'; input = [ordered]@{ command = $Command } })
        }
    }
}

function New-ToolResult([string] $Id, [string] $Stamp) {
    return [ordered]@{
        type = 'user'; timestamp = $Stamp; cwd = 'A:\Zombera'; gitBranch = 'main'
        message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'tool_result'; tool_use_id = $Id; content = 'ok' }) }
    }
}

function New-UsageJson([string] $Root, [hashtable] $Vars) {
    $r = Invoke-OrchCli $Root @('usage', '-Json') $Vars
    $data = $null
    try { $data = ConvertFrom-Json -InputObject $r.out -ErrorAction Stop } catch { }
    return [pscustomobject]@{ exit = $r.exit; data = $data; out = $r.out; err = $r.err }
}

function New-Page([string] $Root, [hashtable] $Vars) {
    $r = Invoke-OrchCli $Root @('usage', '-Html') $Vars
    $path = Join-Path $Root 'usage\index.html'
    if ($r.exit -ne 0 -or -not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ exit = $r.exit; text = ''; data = $null; err = $r.err; path = $path } }
    $text = [IO.File]::ReadAllText($path)
    $m = [regex]::Match($text, '<script type="application/json" id="usage-data">(.*?)</script>')
    $data = $null
    try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { }
    return [pscustomobject]@{ exit = $r.exit; text = $text; data = $data; err = $r.err; path = $path }
}

function Get-CliRecords($Data) { return @($Data.cli | Where-Object { $null -ne $_ }) }

function Test-ClaudeDurations {
    Write-Host 'claude: 1.2 s, 45 s and 3 min calls are exact and descending; tools classify'
    $d = New-Case 'claude-durations'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $lines = @(
        (New-ToolUse 'c1' 'git status' (Format-Stamp $b.AddSeconds(-1.2))),
        (New-ToolResult 'c1' (Format-Stamp $b)),
        (New-ToolUse 'c2' 'python x.py' (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 'c2' (Format-Stamp $b)),
        (New-ToolUse 'c3' '"C:\Program Files\Blender Foundation\Blender\blender.exe" -b' (Format-Stamp $b.AddSeconds(-180))),
        (New-ToolResult 'c3' (Format-Stamp $b))
    )
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\calls.jsonl') $lines
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $calls = @(Get-CliRecords $u.data | Where-Object { [string]$_.source -eq 'claude' } | Sort-Object { [int]$_.durationMs } -Descending)
    Check 'three finished Claude calls' ($calls.Count -eq 3) ($calls | ConvertTo-Json -Depth 4)
    $durations = @($calls | ForEach-Object { [int]$_.durationMs })
    Check 'durations are 180000, 45000, 1200 in that order' (($durations -join ',') -eq '180000,45000,1200') ($durations -join ',')
    Check 'tools are blender, python, git' ((@($calls | ForEach-Object { [string]$_.tool }) -join ',') -eq 'blender,python,git') (@($calls | ForEach-Object { $_.tool }) -join ',')
}

function Test-CommandToolClassification {
    Write-Host 'classification: leading location/assignments are skipped; powershell -File names its script tool'
    $real = 'Set-Location A:\ZomberaTemp\vfx-lab; & .\offline\Run-Lab.ps1 2>&1 | Select-Object -Last 30; "exit=$LASTEXITCODE"'
    $cases = @(
        @('cd A:\Zombera; git status', 'git'),
        @('Set-Location A:\Zombera && git status', 'git'),
        @('pushd A:\Zombera; python x.py', 'python'),
        @('$p = ''A:\Zombera''; git status', 'git'),
        @('$env:FOO = ''bar''; node x.js', 'node'),
        @('cd "A:\Some;Dir"; git status', 'git'),
        @($real, 'powershell'),
        @('powershell -NoProfile -File scripts\orch\orch.ps1 usage', 'orch'),
        @('powershell.exe -ExecutionPolicy Bypass -File A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1 -Task x', 'deepseek'),
        @('& A:\Zombera\scripts\agents\Invoke-DeepSeekBatch.ps1 -Task x', 'deepseek'),
        @('Get-Content A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1', 'other'),
        @('git -C A:\Zombera status', 'git'),
        @('', 'other')
    )
    foreach ($c in $cases) {
        $got = Get-OrchUsageCommandTool $c[0]
        Check ('tool: ' + $c[0] + ' -> ' + $c[1]) ($got -eq $c[1]) "got=$got"
    }
    $sug = Get-OrchUsageTimeSuggestions
    Check 'orch has a suggestion default' ($sug.Tools.ContainsKey('orch') -and [double]$sug.Tools['orch'] -gt 0) ($sug.Tools | ConvertTo-Json -Compress)
    Check 'deepseek has a suggestion default' ($sug.Tools.ContainsKey('deepseek') -and [double]$sug.Tools['deepseek'] -gt 0) ($sug.Tools | ConvertTo-Json -Compress)
}

function Test-DeepSeekDurations {
    Write-Host 'deepseek: utc timestamps give durations; a line without utc stays untimed'
    $d = New-Case 'deepseek-durations'
    $folder = Join-Path $d ('bridge\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-0')
    $null = New-Item -ItemType Directory -Path $folder -Force
    Write-Text (Join-Path $folder 'task.txt') "# DeepSeek calls`nbody`n"
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $events = @(
        [ordered]@{ type = 'tool_call'; callId = 'd1'; utc = (Format-Stamp $b.AddSeconds(-45)); tool = 'Bash'; input = [ordered]@{ command = 'git log' } },
        [ordered]@{ type = 'tool_result'; callId = 'd1'; utc = (Format-Stamp $b) },
        [ordered]@{ type = 'tool_call'; callId = 'd2'; tool = 'Bash'; input = [ordered]@{ command = 'node x.js' } },
        [ordered]@{ type = 'tool_result'; callId = 'd2' },
        [ordered]@{ type = 'tool_call'; callId = 'd3'; utc = (Format-Stamp $b.AddSeconds(-10)); tool = 'Bash'; input = [ordered]@{ command = 'python -c 1' } }
    )
    Write-JsonLines (Join-Path $folder 'events.ndjson') $events
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $calls = @(Get-CliRecords $u.data | Where-Object { [string]$_.source -eq 'deepseek' })
    $timed = @($calls | Where-Object { [string]$_.tool -eq 'git' })
    $untimed = @($calls | Where-Object { [string]$_.tool -eq 'node' })
    Check 'a timed DeepSeek call is 45 s' ($timed.Count -eq 1 -and [int]$timed[0].durationMs -eq 45000 -and [bool]$timed[0].timed) ($calls | ConvertTo-Json -Depth 4)
    Check 'one untimed call, no duration' ($untimed.Count -eq 1 -and -not [bool]$untimed[0].timed -and $null -eq $untimed[0].durationMs) ($calls | ConvertTo-Json -Depth 4)
    Check 'the unanswered DeepSeek call is running' (@($u.data.cliRunning | Where-Object { [string]$_.tool -eq 'python' }).Count -eq 1) ($u.data.cliRunning | ConvertTo-Json -Depth 4)
}

function Test-OrchCall {
    Write-Host 'orch: a unity.call event with durationMs is listed with source orch'
    $d = New-Case 'orch-call'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $events = @(
        [ordered]@{ seq = 1; utc = (Format-Stamp $b.AddSeconds(-60)); actor = 'tester'; cmd = 'log'; text = 'seed' },
        [ordered]@{ seq = 2; utc = (Format-Stamp $b); actor = 'tester'; cmd = 'unity.call'; slot = 's1'; args = @('command', 'ev' + 'al'); exit = 0; startUtc = (Format-Stamp $b.AddSeconds(-5)); durationMs = 5000; stdoutBytes = 2 }
    )
    Write-JsonLines (Join-Path $d 'events.jsonl') $events
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $calls = @(Get-CliRecords $u.data | Where-Object { [string]$_.source -eq 'orch' })
    Check 'one orch call with 5000 ms' ($calls.Count -eq 1 -and [int]$calls[0].durationMs -eq 5000 -and [string]$calls[0].tool -eq 'unity') ($calls | ConvertTo-Json -Depth 4)
}

function Test-RunningRows {
    Write-Host 'running: 2 min shows, 10 s does not; a running unity call past 10 s is flagged'
    $d = New-Case 'running'
    $b = [DateTime]::UtcNow
    $lines = @(
        (New-ToolUse 'r1' 'git status' (Format-Stamp $b.AddSeconds(-120))),
        (New-ToolUse 'r2' 'git status' (Format-Stamp $b.AddSeconds(-10)))
    )
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\running.jsonl') $lines
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $slow = @($p.data.cli.slowest24 | Where-Object { $_.running })
    Check 'the 2 min unanswered call is a Running row' ($slow.Count -eq 1 -and [string]$slow[0].command -eq 'git status' -and [int]$slow[0].elapsedSeconds -ge 100) ($p.data.cli.slowest24 | ConvertTo-Json -Depth 4)
    $top = @($p.data.cli.top50 | Where-Object { $_.running -and [string]$_.command -eq 'git status' })
    Check 'the 10 s unanswered call is not shown' ($top.Count -eq 1) ($p.data.cli.top50 | ConvertTo-Json -Depth 4)
    Check 'the card has a live-ticking Running row' ($p.text.Contains('data-cli-start=') -and $p.text.Contains('Running'))
}

function Test-RunningUnityFlag {
    Write-Host 'running unity: past the 10 s suggestion it is over and flagged live'
    $d = New-Case 'running-unity'
    $b = [DateTime]::UtcNow
    $command = 'un' + 'ity command ev' + 'al "return 1"'
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\u.jsonl') @((New-ToolUse 'u1' $command (Format-Stamp $b.AddSeconds(-11))))
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $row = @($p.data.cli.top50 | Where-Object { $_.running -and [string]$_.tool -eq 'unity' })
    Check 'the running unity call is over its 10 s suggestion' ($row.Count -eq 1 -and [bool]$row[0].over -and [double]$row[0].overRatio -gt 1) ($p.data.cli.top50 | ConvertTo-Json -Depth 4)
    $proc = @($p.data.processes | Where-Object { [string]$_.kind -eq 'cli' })
    Check 'the running-process row carries the Over pill' ($proc.Count -eq 1 -and [bool]$proc[0].over) ($p.data.processes | ConvertTo-Json -Depth 4)
    Check 'the page contains an Over pill' ($p.text.Contains('pill over'))
}

function Test-Redaction {
    Write-Host 'redaction: a 40-char hex token and an sk- key are <redacted> in page and text'
    $d = New-Case 'redaction'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $hex = 'a' * 40
    $key = 'sk-' + ('b' * 20)
    $token = 'c' * 12
    $command = 'git log ' + $hex + ' ' + $key + ' X-Orch-Token: ' + $token
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\secret.jsonl') @(
        (New-ToolUse 's1' $command (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 's1' (Format-Stamp $b))
    )
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $rec = @($p.data.cli.top50 | Where-Object { [string]$_.tool -eq 'git' })[0]
    Check 'the page command has <redacted>' ($null -ne $rec -and ([string]$rec.command).Contains('<redacted>')) ([string]$rec.command)
    Check 'the page has no raw hex, sk- key or token value' (-not $p.text.Contains($hex) -and -not $p.text.Contains($key) -and -not $p.text.Contains($token))
    $text = Invoke-OrchCli $d @('usage') (Get-Vars $d)
    Check 'the text output has <redacted> and no raw token' ($text.out.Contains('<redacted>') -and -not $text.out.Contains($hex) -and -not $text.out.Contains($key) -and -not $text.out.Contains($token)) $text.out
}

function Test-Percentiles {
    Write-Host 'percentiles: 20 hand-known durations give p50 10 s and p95 19 s'
    $d = New-Case 'percentiles'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $lines = @()
    for ($i = 1; $i -le 20; $i++) {
        $lines += (New-ToolUse ('p' + $i) 'git status' (Format-Stamp $b.AddSeconds(-$i)))
        $lines += (New-ToolResult ('p' + $i) (Format-Stamp $b))
    }
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\p.jsonl') $lines
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $git = @($p.data.cli.stats | Where-Object { [string]$_.tool -eq 'git' })[0]
    Check 'count=20, p50=10000, p95=19000, max=20000, total=210000' ($null -ne $git -and [int]$git.count -eq 20 -and [int]$git.p50Ms -eq 10000 -and [int]$git.p95Ms -eq 19000 -and [int]$git.maxMs -eq 20000 -and [long]$git.totalMs -eq 210000) ($git | ConvertTo-Json -Depth 4)
}

function Test-Incremental {
    Write-Host 'incremental: a second pass over unchanged files reads 0 new bytes and keeps records'
    $d = New-Case 'incremental'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\one.jsonl') @(
        (New-ToolUse 'i1' 'git status' (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 'i1' (Format-Stamp $b))
    )
    $vars = Get-Vars $d
    $u1 = New-UsageJson $d $vars
    $u2 = New-UsageJson $d $vars
    Check 'both passes exit 0' ($u1.exit -eq 0 -and $u2.exit -eq 0 -and $null -ne $u1.data -and $null -ne $u2.data) "exit1=$($u1.exit) exit2=$($u2.exit)"
    if ($null -eq $u1.data -or $null -eq $u2.data) { return }
    Check 'the first pass reads bytes' ([long]$u1.data.bytesRead -gt 0) ([string]$u1.data.bytesRead)
    Check 'the second pass reads 0 new bytes' ([long]$u2.data.bytesRead -eq 0) ([string]$u2.data.bytesRead)
    $a = @(Get-CliRecords $u1.data | ForEach-Object { [string]$_.tool + ':' + [string]$_.durationMs })
    $b2 = @(Get-CliRecords $u2.data | ForEach-Object { [string]$_.tool + ':' + [string]$_.durationMs })
    Check 'the same records survive the second pass' (($a -join ',') -eq ($b2 -join ',')) (($a -join ',') + ' vs ' + ($b2 -join ','))
}

function Test-ControlSwap {
    Write-Host 'must-detect control: swapping call and result timestamps makes the duration case fail'
    $d = New-Case 'control'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\control.jsonl') @(
        (New-ToolUse 'x1' 'git status' (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 'x1' (Format-Stamp $b))
    )
    $normal = New-UsageJson $d (Get-Vars $d)
    $normalMs = @(Get-CliRecords $normal.data | Where-Object { [string]$_.source -eq 'claude' })[0].durationMs
    Remove-Item -LiteralPath (Join-Path $d 'usage') -Recurse -Force -ErrorAction SilentlyContinue
    $control = New-UsageJson $d (Get-Vars $d @{ ORCH_TEST_USAGE_CLI_SWAP_TIMESTAMPS = '1' })
    $controlMs = @(Get-CliRecords $control.data | Where-Object { [string]$_.source -eq 'claude' })[0].durationMs
    $detected = ([int]$normalMs -eq 45000 -and [int]$controlMs -eq 0)
    Check 'must-detect control: swapped timestamps give 0 ms (detected)' $detected "normal=$normalMs control=$controlMs"
    if ($detected) { Write-Host '  must-detect: the control was detected, so durations really come from the two timestamps' }
}

function Write-Suggestions([string] $Path) {
    $payload = [ordered]@{
        git = 30; unity = 10; other = 120
        overrides = @([ordered]@{ match = ('re' + 'compile'); seconds = 120 })
    }
    Write-Text $Path ((ConvertTo-Json -InputObject $payload -Depth 6) + "`n")
}

# Narrow meaning: no control kills or stops a flagged call. The pause button is a
# page-wide control with a title, not a visible kill/stop label or id, so it stays legal.
function Test-NoFlaggedCallKillControl([string] $Html) {
    if ([regex]::IsMatch($Html, '(?i)\bdata-kill\b')) { return $false }
    foreach ($m in [regex]::Matches($Html, '(?is)<button\b([^>]*)>(.*?)</button>')) {
        $attrs = $m.Groups[1].Value
        $label = [regex]::Replace($m.Groups[2].Value, '<[^>]*>', '')
        if ($label -match '(?i)\b(kill|stop)\b') { return $false }
        $id = [regex]::Match($attrs, '(?i)\bid\s*=\s*["'']([^"'']*)["'']')
        if ($id.Success -and $id.Groups[1].Value -match '(?i)(kill|stop)') { return $false }
    }
    $flagged = [regex]::Matches($Html, '(?is)<tr\b[^>]*(?:data-flagged\s*=\s*["'']true["'']|data-over\s*=\s*["'']true["'']|class\s*=\s*["''][^"'']*(?:flagged|over)[^"'']*["''])[^>]*>(.*?)</tr>')
    foreach ($row in $flagged) {
        if ($row.Groups[1].Value -match '(?i)<button\b') { return $false }
    }
    return $true
}

function Test-Suggestions {
    Write-Host 'suggestions: 1.5x is amber, 2 s is quiet, 4x is red, a match override wins'
    $d = New-Case 'suggestions'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $sug = Join-Path $d 'suggestions.json'
    Write-Suggestions $sug
    $lines = @(
        (New-ToolUse 'g1' 'git status' (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 'g1' (Format-Stamp $b)),
        (New-ToolUse 'g2' 'git status' (Format-Stamp $b.AddSeconds(-2))),
        (New-ToolResult 'g2' (Format-Stamp $b)),
        (New-ToolUse 'g3' 'git status' (Format-Stamp $b.AddSeconds(-120))),
        (New-ToolResult 'g3' (Format-Stamp $b)),
        (New-ToolUse 'u1' ('un' + 'ity command re' + 'compile') (Format-Stamp $b.AddSeconds(-60))),
        (New-ToolResult 'u1' (Format-Stamp $b))
    )
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\s.jsonl') $lines
    $vars = Get-Vars $d @{ ORCH_TEST_USAGE_SUGGESTIONS = $sug }
    $p = New-Page $d $vars
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $rows = @($p.data.cli.top50)
    $fast = @($rows | Where-Object { [int]$_.durationMs -eq 2000 })[0]
    $mid = @($rows | Where-Object { [int]$_.durationMs -eq 45000 })[0]
    $slow = @($rows | Where-Object { [int]$_.durationMs -eq 120000 })[0]
    $override = @($rows | Where-Object { [string]$_.tool -eq 'unity' })[0]
    Check 'a 45 s git call is flagged at 1.5x amber' ($null -ne $mid -and [bool]$mid.over -and [math]::Abs([double]$mid.overRatio - 1.5) -lt 0.01 -and -not [bool]$mid.overRed) ($mid | ConvertTo-Json -Depth 4)
    Check 'a 2 s git call is not flagged' ($null -ne $fast -and -not [bool]$fast.over) ($fast | ConvertTo-Json -Depth 4)
    Check 'a 4x call is red' ($null -ne $slow -and [bool]$slow.overRed -and [math]::Abs([double]$slow.overRatio - 4) -lt 0.01) ($slow | ConvertTo-Json -Depth 4)
    Check 'the match override wins over the unity default' ($null -ne $override -and [double]$override.suggestionSeconds -eq 120 -and -not [bool]$override.over) ($override | ConvertTo-Json -Depth 4)
    Check 'the page has no control that kills or stops a flagged call' (Test-NoFlaggedCallKillControl $p.text)
    Check 'the pause button stays legal' ($p.text.Contains('id="pause-btn"') -and $p.text.Contains('Pause all'))
    $bad = $p.text.Replace('</main>', '<table><tr data-flagged="true"><td><span class="pill over">Over 2.0x</span></td><td><button data-kill>Kill</button></td></tr></table></main>')
    $badPath = Assert-TestPath (Join-Path $d 'usage\bad-kill.html')
    Write-Text $badPath $bad
    Check 'must-detect: a data-kill button in a flagged row fails the narrowed check' (-not (Test-NoFlaggedCallKillControl ([IO.File]::ReadAllText($badPath))))
    $badStop = $p.text.Replace('</main>', '<table><tr data-flagged="true"><td><button id="stop-call">Close</button></td></tr></table></main>')
    $badStopPath = Assert-TestPath (Join-Path $d 'usage\bad-stop.html')
    Write-Text $badStopPath $badStop
    Check 'must-detect: a kill/stop id inside a flagged row fails the narrowed check' (-not (Test-NoFlaggedCallKillControl ([IO.File]::ReadAllText($badStopPath))))
    Check 'the page has the Over pill and the suggestion text' ($p.text.Contains('pill over') -and $p.text.Contains('suggested'))
}

function Test-SuggestionsFallback {
    Write-Host 'suggestions: a missing or corrupt file falls back to the defaults with one INFO line'
    $d = New-Case 'suggestions-fallback'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\f.jsonl') @(
        (New-ToolUse 'f1' 'git status' (Format-Stamp $b.AddSeconds(-45))),
        (New-ToolResult 'f1' (Format-Stamp $b))
    )
    $missing = Join-Path $d 'missing.json'
    $p1 = New-Page $d (Get-Vars $d @{ ORCH_TEST_USAGE_SUGGESTIONS = $missing })
    Check 'missing file: page exits 0 with one INFO notice' ($p1.exit -eq 0 -and $null -ne $p1.data -and ([string]$p1.data.cli.suggestionsNotice) -match '^INFO usage-time-suggestions:') "exit=$($p1.exit) notice=$($p1.data.cli.suggestionsNotice)"
    $row1 = @($p1.data.cli.top50 | Where-Object { [int]$_.durationMs -eq 45000 })[0]
    Check 'missing file: the default 30 s git suggestion still flags 1.5x' ($null -ne $row1 -and [math]::Abs([double]$row1.overRatio - 1.5) -lt 0.01) ($row1 | ConvertTo-Json -Depth 4)
    $corrupt = Join-Path $d 'corrupt.json'
    Write-Text $corrupt 'this is not json'
    Remove-Item -LiteralPath (Join-Path $d 'usage') -Recurse -Force -ErrorAction SilentlyContinue
    $p2 = New-Page $d (Get-Vars $d @{ ORCH_TEST_USAGE_SUGGESTIONS = $corrupt })
    Check 'corrupt file: page exits 0 with one INFO notice' ($p2.exit -eq 0 -and $null -ne $p2.data -and ([string]$p2.data.cli.suggestionsNotice) -match '^INFO usage-time-suggestions:') "exit=$($p2.exit) notice=$($p2.data.cli.suggestionsNotice)"
    $text = Invoke-OrchCli $d @('usage') (Get-Vars $d @{ ORCH_TEST_USAGE_SUGGESTIONS = $corrupt })
    Check 'the text report also carries the INFO line' ($text.out -match 'INFO usage-time-suggestions:') $text.out
}

. (Join-Path $PSScriptRoot 'Test-UsageCliIcons.ps1')
. (Join-Path $PSScriptRoot 'Test-UsageCliEnded.ps1')

try {
    Test-ClaudeDurations
    Test-CommandToolClassification
    Test-DeepSeekDurations
    Test-OrchCall
    Test-RunningRows
    Test-RunningUnityFlag
    Test-Redaction
    Test-Percentiles
    Test-Incremental
    Test-ControlSwap
    Test-Suggestions
    Test-SuggestionsFallback
    Test-DeepSeekFinalEnded
    Test-DeepSeekNoLinkStaleEnded
    Test-DeepSeekLiveStaysRunning
    Test-ClaudeLaterResultEnded
    Test-ClaudeTranscriptStaleEnded
    Test-RunningCountExcludesEnded
    Test-StaleMinutesConfig
    Test-Icons
    Test-IconsMissingAsset
    Test-UnityIcons
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
