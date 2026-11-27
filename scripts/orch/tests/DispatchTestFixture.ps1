# DispatchTestFixture.ps1 - T18 suite fixtures and broken-copy controls.
# Every path is under A:\ZomberaTemp\orch-lab-dispatch\test-state. No live path is written.
# Windows PowerShell 5.1 only.

$script:DispatchLab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$script:DispatchOrch = Join-Path $script:DispatchLab 'scripts\orch'
$script:DispatchBase = Join-Path $script:DispatchLab 'test-state'
$script:DispatchCaseRoot = Join-Path $script:DispatchBase ('dispatch-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$script:DispatchState = Join-Path $script:DispatchCaseRoot 'state'
$script:DispatchHandoff = Join-Path $script:DispatchState 'handoff'
$script:DispatchBroken = Join-Path $script:DispatchCaseRoot 'broken'
$script:Passes = 0
$script:Failures = 0
$script:MustDetects = 0
$script:LaunchLog = Join-Path $script:DispatchCaseRoot 'launches.jsonl'

$null = New-Item -ItemType Directory -Path $script:DispatchCaseRoot -Force
$null = New-Item -ItemType Directory -Path $script:DispatchHandoff -Force
$null = New-Item -ItemType Directory -Path $script:DispatchBroken -Force
$null = New-Item -ItemType Directory -Path (Join-Path $script:DispatchState 'usage') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $script:DispatchState 'artifacts\orch') -Force
# The dispatcher refuses a test-state launch without its seam; the unit tests replace the
# launcher function, but the guard also wants the name to be set.
$env:ORCH_TEST_THREAD_LAUNCHER = Join-Path $script:DispatchCaseRoot 'fake-launcher.ps1'
$env:ORCH_TEST_DISPATCH_LOG = Join-Path $script:DispatchCaseRoot 'launches.jsonl'
$fakeLauncher = @'
param([string] $TaskFile, [string] $WorkDir, [string] $LabRoot, [string] $Address,
      [string] $SessionId, [string] $TimeoutSec)
$lab = $LabRoot
if ([string]::IsNullOrWhiteSpace($lab)) { $lab = $WorkDir }
if (-not [IO.Directory]::Exists($lab)) { $null = [IO.Directory]::CreateDirectory($lab) }
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
$run = Join-Path (Join-Path $lab 'artifacts\agent-bridge') ($stamp + '-1')
$record = [ordered]@{ name = $Address; taskFile = $TaskFile; lab = $lab; sessionId = [string]$SessionId; runDir = $run; pid = 4242 }
if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_DISPATCH_LOG)) {
    [IO.File]::AppendAllText($env:ORCH_TEST_DISPATCH_LOG, ((ConvertTo-Json -InputObject $record -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
if (-not [IO.Directory]::Exists($run)) { $null = [IO.Directory]::CreateDirectory($run) }
$task = ''
if (-not [string]::IsNullOrWhiteSpace($TaskFile) -and [IO.File]::Exists($TaskFile)) { $task = [IO.File]::ReadAllText($TaskFile) }
[IO.File]::WriteAllText((Join-Path $run 'task.txt'), $task, (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $run 'summary.txt'), ("workdir: $lab`nexit: 0`ncommit: abc1234`nfiles changed: one.ps1`n"), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $run 'final.txt'), 'fixture run done', (New-Object Text.UTF8Encoding($false)))
exit 0
'@
[IO.File]::WriteAllText($env:ORCH_TEST_THREAD_LAUNCHER, $fakeLauncher, (New-Object Text.UTF8Encoding($false)))

# The only Ollama seam: OrchOllama.ps1 dot-sources this file when the suite loads it.
$env:ORCH_TEST_FAKE_OLLAMA = Join-Path $script:DispatchCaseRoot 'fake-ollama.json'
[IO.File]::WriteAllText($env:ORCH_TEST_FAKE_OLLAMA, '{"ok":true,"pick":"","reason":""}', (New-Object Text.UTF8Encoding($false)))
$seamPath = Join-Path $script:DispatchCaseRoot 'fake-ollama.ps1'
$seam = @'
function Invoke-OrchOllamaRequest {
    param($Method = 'GET', $Path = '/api/version', $Body = $null, $TimeoutSec = 120,
          $Root = '', $Backend = '', [string] $BaseUrl = '')
    $ok = $true; $pick = ''; $reason = ''
    $file = $env:ORCH_TEST_FAKE_OLLAMA
    if (-not [string]::IsNullOrWhiteSpace($file) -and [IO.File]::Exists($file)) {
        try { $o = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file)) -ErrorAction Stop
              $pick = [string]$o.pick; $reason = [string]$o.reason
              if ($null -ne $o.PSObject.Properties['ok']) { $ok = [bool]$o.ok }
        } catch { $ok = $false }
    }
    if (-not $ok) { return [pscustomobject]@{ ok = $false; status = 0; error = 'fake ollama failure'; json = $null; text = '' } }
    $content = ConvertTo-Json -InputObject ([ordered]@{ pick = $pick; reason = $reason }) -Compress
    return [pscustomobject]@{
        ok = $true; status = 200; error = ''
        json = [pscustomobject]@{ message = [pscustomobject]@{ content = $content }; prompt_eval_count = 11; eval_count = 7 }
        text = $content
    }
}
'@
[IO.File]::WriteAllText($seamPath, $seam, (New-Object Text.UTF8Encoding($false)))
$env:ORCH_TEST_OLLAMA_SEAM = $seamPath

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:Passes++; Write-Host "  ok    $What" }
    else { $script:Failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:MustDetects++; Write-Host "  must-detect  $What" }
    else { $script:Failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 10) + "`n") }
function Get-DispatchFiles([string] $Root) {
    if (-not [IO.Directory]::Exists($Root)) { return @() }
    return @(Get-ChildItem -LiteralPath $Root -Recurse -File | ForEach-Object { $_.FullName } | Sort-Object)
}
# Hash every file under a folder: relative path, TAB, SHA256. Missing folder is an empty list.
# This is the guard for the lab's real test-state\compare folder.
function Get-DispatchCompareHashes([string] $Path) {
    if (-not [IO.Directory]::Exists($Path)) { return @() }
    $root = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $out = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $root -Recurse -File | Sort-Object -Property FullName)) {
        $full = [IO.Path]::GetFullPath($file.FullName)
        $rel = $full.Substring($root.Length).TrimStart('\')
        $hash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash
        $out += ($rel + "`t" + $hash)
    }
    return @($out)
}
function Invoke-DispatchCli([string[]] $Args, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $parts = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $script:DispatchOrch 'orch.ps1')) + $Args + @('-StateRoot', $script:DispatchState)
    $psi.Arguments = (@($parts | ForEach-Object { if ([string]$_ -match '[\s"]') { '"' + ([string]$_ -replace '"', '\"') + '"' } else { [string]$_ } }) -join ' ')
    $psi.WorkingDirectory = $script:DispatchCaseRoot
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
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(180000)
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}
function Add-DispatchHandoff([string] $Name, [string] $Title, [string] $Carrier, [string] $State,
    [string] $Goal, [string] $Files, [string] $SessionId = '', [long] $SessionBytes = 0, [string] $Lab = '',
    [string] $LastActivity = '2026-11-05T00:00:00Z') {
    $lines = @(
        "# $Title", '', '## Identity', "- name: $Name", "- title: $Title",
        "- carrier: $Carrier", "- draft state: $State", "- last activity: $LastActivity"
    )
    if (-not [string]::IsNullOrWhiteSpace($SessionId)) {
        $lines += "- deepseekSessionId: $SessionId"
        $lines += "- sessionBytes: $SessionBytes"
    }
    if (-not [string]::IsNullOrWhiteSpace($Lab)) { $lines += "- lab: $Lab" }
    $lines += @('', '## Goal', $Goal, '', '## State now', "- Status: $State", '', '## Labs and paths')
    if ([string]::IsNullOrWhiteSpace($Lab)) { $lines += '- (no lab)' } else { $lines += ('- `' + $Lab + '`') }
    $lines += @('', '## Files named')
    foreach ($f in @($Files -split '[\r\n;]+')) { if (-not [string]::IsNullOrWhiteSpace($f)) { $lines += ('- `' + $f + '`') } }
    Write-Text (Join-Path $script:DispatchHandoff ($Name + '.md')) (($lines -join "`r`n") + "`r`n")
}
function Add-DispatchSay([int] $Seq = 1, [string] $Words = 'dispatch fixture task') {
    $line = ConvertTo-Json -InputObject ([ordered]@{
        seq = $Seq; utc = '2026-11-05T00:00:00.000Z'; actor = 'tester'; cmd = 'user.say'; words = $Words; chat = 'fixture'
    }) -Compress -Depth 6
    [IO.File]::AppendAllText((Join-Path $script:DispatchState 'events.jsonl'), ($line + "`n"), (New-Object Text.UTF8Encoding($false)))
    return $Seq
}
function Add-DispatchHold([int] $Seq = 2, [string] $Name = 'bridge-launch') {
    $line = ConvertTo-Json -InputObject ([ordered]@{
        seq = $Seq; utc = '2026-11-05T00:01:00.000Z'; actor = 'tester'; cmd = 'hold.set'; name = $Name; reason = 'fixture hold'
    }) -Compress -Depth 6
    [IO.File]::AppendAllText((Join-Path $script:DispatchState 'events.jsonl'), ($line + "`n"), (New-Object Text.UTF8Encoding($false)))
}
# Broken copies are dot-sourced inside Invoke-DispatchBroken, so their functions live
# only in that function's scope and the real script-scope functions return automatically.
function Reset-DispatchModules { }
# Broken-copy control: parse a changed copy under test-state, run the probe, then restore.
function Invoke-DispatchBroken([string] $File, $Replacements, [scriptblock] $Probe) {
    $source = [IO.File]::ReadAllText((Join-Path $script:DispatchOrch $File), [Text.Encoding]::UTF8)
    # T19a: a Windows checkout is CRLF while the case anchors are written with LF.
    # Compare and patch in LF so a multi-line anchor matches on either checkout.
    $broken = $source.Replace("`r`n", "`n")
    foreach ($rule in @($Replacements)) {
        $old = ([string]$rule.Old).Replace("`r`n", "`n")
        $new = ([string]$rule.New).Replace("`r`n", "`n")
        if (-not $broken.Contains($old)) { throw "broken copy anchor missing in $File : $old" }
        $broken = $broken.Replace($old, $new)
    }
    $broken = $broken.Replace('$PSScriptRoot', ("'" + $script:DispatchOrch + "'"))
    $path = Join-Path $script:DispatchBroken $File
    Write-Text $path $broken
    . $path
    $result = $null
    try { $result = & $Probe } finally { Reset-DispatchModules }
    return $result
}
# The Ollama seam writes its response through this file, so the fake lives in the same
# scope as OrchOllama.ps1 (where its request function is defined).
function Set-DispatchFakeOllama([string] $Pick, [string] $Reason) {
    $record = [ordered]@{ ok = $true; pick = $Pick; reason = $Reason }
    [IO.File]::WriteAllText($env:ORCH_TEST_FAKE_OLLAMA, ((ConvertTo-Json -InputObject $record -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Set-DispatchFakeFlash([string] $Pick, [string] $Reason, [bool] $Ok = $true) {
    # Flash is only reached when a test overrides Invoke-OrchDispatchRanker directly.
    $script:FakeFlashPick = $Pick; $script:FakeFlashReason = $Reason; $script:FakeFlashOk = $Ok
}
# The ORCH_TEST_THREAD_LAUNCHER script is the fake; this only makes the intent explicit.
function Set-DispatchFakeLauncher { }
function Get-DispatchLaunches {
    if (-not [IO.File]::Exists($script:LaunchLog)) { return @() }
    return @([IO.File]::ReadLines($script:LaunchLog) | Where-Object { $_.Trim() } | ForEach-Object { ConvertFrom-Json -InputObject $_ })
}
function Find-DispatchProfile([string] $Name) {
    $profiles = @(Get-OrchDispatchProfiles -Root $script:DispatchState)
    return (Get-OrchDispatchProfileByName -Profiles $profiles -Name $Name)
}
function New-DispatchMatch([string] $Task, [switch] $NoRanker) {
    $config = Get-OrchDispatchConfig -Root $script:DispatchState
    return (Find-OrchDispatchTarget -Task $Task -Root $script:DispatchState -Config $config -NoRanker:$NoRanker)
}
