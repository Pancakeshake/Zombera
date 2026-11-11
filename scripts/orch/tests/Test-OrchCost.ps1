<#
.SYNOPSIS
    Offline tests for `orch cost`: exact Claude and DeepSeek token counts, the privacy rule,
    the JSON file, -Until and a bad date. Every fixture is written under this lab's test-state.
.DESCRIPTION
    Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('cost-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Start-Host([string[]] $HostArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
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
function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [int] $Seconds = 120) {
    return (Wait-Host (Start-Host (@($orch) + $OrchArgs + @('-StateRoot', $Root))) $Seconds)
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-JsonLines([string] $Path, [object[]] $Objects) {
    Write-Text $Path (((@($Objects | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 12 })) -join "`n") + "`n")
}
function New-Tool([string] $Id, [string] $Name, $ToolInput) {
    return [ordered]@{ type = 'tool_use'; id = $Id; name = $Name; input = $ToolInput }
}
function New-Usage([long] $InputTokens, [long] $CacheWrite, [long] $CacheRead, [long] $Output, [hashtable] $Split = $null) {
    $u = [ordered]@{
        input_tokens = $InputTokens; cache_creation_input_tokens = $CacheWrite
        cache_read_input_tokens = $CacheRead; output_tokens = $Output
    }
    if ($null -ne $Split) {
        $u['cache_creation'] = [ordered]@{ ephemeral_1h_input_tokens = $Split.H1; ephemeral_5m_input_tokens = $Split.M5 }
    }
    return $u
}
function New-Assistant([string] $Stamp, [string] $ReqId, $Usage, [object[]] $Content, [bool] $Sidechain = $false) {
    $o = [ordered]@{
        type = 'assistant'; timestamp = $Stamp; requestId = $ReqId
        message = [ordered]@{ role = 'assistant'; content = $Content; usage = $Usage }
    }
    if ($Sidechain) { $o['isSidechain'] = $true }
    return $o
}
function New-User([string] $Stamp) {
    return [ordered]@{
        type = 'user'; timestamp = $Stamp; turnOrigin = 'human'; title = 'MARKER_TITLE'
        message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = 'MARKER_MSG' }) }
    }
}
function Get-CostFile([string] $Root, [string] $Since, [string] $Until) {
    $dir = Join-Path $Root 'artifacts\orch\cost'
    $files = @(Get-ChildItem -LiteralPath $dir -Filter ('cost-' + $Since + '_' + $Until + '-*.json') -File -ErrorAction SilentlyContinue)
    if ($files.Count -ne 1) { return $null }
    return $files[0].FullName
}
function Read-Cost([string] $Path) {
    if (-not $Path) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}

$case = Assert-TestPath (Join-Path $StateRoot 'case')
$transcripts = Assert-TestPath (Join-Path $case 'transcripts')
$runs = Assert-TestPath (Join-Path $case 'runs')
foreach ($dir in @($transcripts, (Join-Path $runs 'ds1'), (Join-Path $runs 'ds2'), (Join-Path $runs 'other'))) {
    $null = New-Item -ItemType Directory -Path $dir -Force
}

# Chat A: split request, compaction, fall, 70-minute gap, three single look-ups, one alone.
$linesA = @()
$linesA += New-User '2026-01-10T09:00:00Z'
$linesA += New-Assistant '2026-01-10T09:01:00Z' 'reqA1' (New-Usage 1000 2000 3000 100 @{ H1 = 1500; M5 = 500 }) @(
    (New-Tool 't-sig' 'Bash' ([ordered]@{ command = 'sigmap --query "MARKER_CMD"' })))
$linesA += New-Assistant '2026-01-10T09:10:00Z' 'reqA2' (New-Usage 20000 0 0 0) @(
    (New-Tool 't-read' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\Foo.cs' })))
$linesA += New-Assistant '2026-01-10T09:11:00Z' 'reqA2' (New-Usage 20000 5000 135000 50) @(
    (New-Tool 't-cat' 'Bash' ([ordered]@{ command = 'cat "MARKER_CMD2"' })))
$linesA += [ordered]@{ type = 'system'; subtype = 'compact_boundary'; timestamp = '2026-01-10T09:20:00Z'; content = 'MARKER_MSG' }
$linesA += New-Assistant '2026-01-10T09:30:00Z' 'reqA3' (New-Usage 4000 12000 4000 10) @()
$linesA += New-User '2026-01-10T10:30:00Z'
$linesA += New-Assistant '2026-01-10T10:40:00Z' 'reqA4' (New-Usage 4000 12000 4000 100) @(
    (New-Tool 't-r4' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\one.txt' })))
$linesA += New-Assistant '2026-01-10T10:41:00Z' 'reqA5' (New-Usage 30000 0 0 200) @(
    (New-Tool 't-r5' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\two.txt' })))
$linesA += New-Assistant '2026-01-10T10:42:00Z' 'reqA6' (New-Usage 40000 0 0 300) @(
    (New-Tool 't-r6' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\three.txt' })))
$linesA += New-User '2026-01-10T13:00:00Z'
$linesA += New-Assistant '2026-01-10T13:01:00Z' 'reqA7' (New-Usage 50000 0 0 400) @(
    (New-Tool 't-r7' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\alone.txt' })))
$linesA += New-Assistant '2026-01-10T13:31:00Z' 'reqA8' (New-Usage 4000 12000 4000 500) @()
$linesA += New-Assistant '2026-01-10T13:35:00Z' 'reqA9' (New-Usage 10000 20000 0 600) @()
$linesA += New-Assistant '2025-12-31T23:00:00Z' 'req-old' (New-Usage 999999 0 0 0) @(
    (New-Tool 't-old' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\old.cs' })))
$linesA += New-Assistant '2026-02-01T00:00:00Z' 'req-new' (New-Usage 888888 0 0 0) @()
$linesA += New-Assistant '2026-01-10T09:05:00Z' 'req-side' (New-Usage 777777 0 0 0) @(
    (New-Tool 't-side' 'Read' ([ordered]@{ file_path = 'A:\MARKER_PATH\side.cs' }))) $true
Write-JsonLines (Join-Path $transcripts 'abcdef12-chat-a.jsonl') $linesA

# Chat B: the second chat, its own turn, no tools.
Write-JsonLines (Join-Path $transcripts '12345678-chat-b.jsonl') @(
    (New-User '2026-01-15T08:00:00Z'),
    (New-Assistant '2026-01-15T08:01:00Z' 'reqB1' (New-Usage 100000 0 0 1000) @())
)

# DeepSeek: one readable run, one missing run, one other provider, one out of range.
$ds1Events = @(
    [ordered]@{ type = 'tool_call'; tool = 'read'; input = [ordered]@{ file_path = 'A:\MARKER_PATH\x.txt' } },
    [ordered]@{ type = 'status'; usage = [ordered]@{ inputTokens = 10000; cacheReadTokens = 5000; cacheWriteTokens = 0; outputTokens = 100 } },
    [ordered]@{ type = 'tool_call'; tool = 'read' },
    [ordered]@{ type = 'status'; usage = [ordered]@{ inputTokens = 20000; cacheReadTokens = 30000; cacheWriteTokens = 10000; outputTokens = 200 } },
    [ordered]@{ type = 'status'; usage = [ordered]@{ inputTokens = 0; cacheReadTokens = 0; cacheWriteTokens = 0; outputTokens = 999 } },
    [ordered]@{ type = 'tool_call'; tool = 'pwsh'; input = [ordered]@{ command = 'MARKER_CMD' } },
    [ordered]@{ type = 'tool_call'; tool = 'other MARKER_TOOL' }
)
$ds1Text = ((@($ds1Events | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 12 })) -join "`n") + "`n{not json`n"
Write-Text (Join-Path $runs 'ds1\events.ndjson') $ds1Text
$null = New-Item -ItemType Directory -Path (Join-Path $runs 'ds2') -Force
Write-JsonLines (Join-Path $runs 'other\events.ndjson') @(
    [ordered]@{ type = 'tool_call'; tool = 'ignored' },
    [ordered]@{ type = 'status'; usage = [ordered]@{ inputTokens = 999999; cacheReadTokens = 999999; cacheWriteTokens = 0; outputTokens = 9 } }
)
Write-JsonLines (Join-Path $runs 'oldrun\events.ndjson') @(
    [ordered]@{ type = 'tool_call'; tool = 'ignored' },
    [ordered]@{ type = 'status'; usage = [ordered]@{ inputTokens = 888888; cacheReadTokens = 0; cacheWriteTokens = 0; outputTokens = 8 } }
)
$indexPath = Assert-TestPath (Join-Path $case 'runs-index.json')
Write-Text $indexPath ((ConvertTo-Json -InputObject ([ordered]@{ runs = @(
    [ordered]@{ provider = 'deepseek'; start = '2026-01-12T10:00:00Z'; path = (Join-Path $runs 'ds1') },
    [ordered]@{ provider = 'deepseek'; start = '2026-01-13T10:00:00Z'; path = (Join-Path $runs 'ds2') },
    [ordered]@{ provider = 'codex'; start = '2026-01-14T10:00:00Z'; path = (Join-Path $runs 'other') },
    [ordered]@{ provider = 'deepseek'; start = '2025-12-31T10:00:00Z'; path = (Join-Path $runs 'oldrun') }
) }) -Depth 10) + "`n")

$common = @('cost', '-Since', '2026-01-01', '-Until', '2026-01-31', '-TranscriptDir', $transcripts, '-RunsIndex', $indexPath)
$r = Invoke-OrchCli $case $common
Check 'orch cost exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
$jsonPath = Get-CostFile $case '2026-01-01' '2026-01-31'
Check 'one JSON file under artifacts\orch\cost' ($null -ne $jsonPath) ([string]$jsonPath)
Check 'cost writes no orch event and no state' ((-not (Test-Path -LiteralPath (Join-Path $case 'events.jsonl'))) -and (-not (Test-Path -LiteralPath (Join-Path $case 'state.json')))) ''
$data = Read-Cost $jsonPath
Check 'the JSON file parses' ($null -ne $data) $r.err
if ($null -eq $data) { Write-Host ''; Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"; exit 1 }

$lines = @($r.out.TrimEnd() -split "\r?\n")
Check 'the last text line is the fixed marker' ($lines[-1] -eq 'counts of tokens sent, not plan quota') $lines[-1]
Check 'the path is the line before the last' ($lines[-2] -eq $jsonPath) ("path=" + $lines[-2])

function Check-Value([string] $What, $Actual, $Expected) {
    Check $What ($Actual -eq $Expected) "got=$Actual expected=$Expected"
}
Check-Value 'claude chats' ([int]$data.claude.chats) 2
Check-Value 'claude requests' ([int]$data.claude.requests) 10
Check-Value 'claude prompt tokens' ([long]$data.claude.prompt_tokens) 476000
Check-Value 'claude mean P' ([double]$data.claude.mean_p) 47600.0
Check-Value 'claude p50 P' ([int]$data.claude.p50_p) 30000
Check-Value 'claude p90 P' ([int]$data.claude.p90_p) 100000
Check-Value 'claude fresh input' ([long]$data.claude.fresh_input) 263000
Check-Value 'claude cache write 1h' ([long]$data.claude.cache_write_1h) 1500
Check-Value 'claude cache write 5m' ([long]$data.claude.cache_write_5m) 61500
Check-Value 'claude cache read' ([long]$data.claude.cache_read) 150000
Check-Value 'claude output' ([long]$data.claude.output) 3260
Check-Value 'claude cache read share' ([double]$data.claude.cache_read_share) 31.5
Check-Value 'requests >= 150000' ([int]$data.claude.requests_ge_150k) 1
Check-Value 'requests >= 150000 share' ([double]$data.claude.requests_ge_150k_share) 10.0
Check-Value 'prompt token share >= 150000' ([double]$data.claude.prompt_tokens_ge_150k_share) 33.6
Check-Value 'compactions' ([int]$data.claude.compactions) 1
Check-Value 'rewrites after compaction requests' ([int]$data.claude.rewrites.'after compaction'.requests) 1
Check-Value 'rewrites after compaction tokens' ([long]$data.claude.rewrites.'after compaction'.tokens) 12000
Check-Value 'rewrites idle >= 60m requests' ([int]$data.claude.rewrites.'idle gap >= 60m'.requests) 1
Check-Value 'rewrites idle >= 60m tokens' ([long]$data.claude.rewrites.'idle gap >= 60m'.tokens) 12000
Check-Value 'rewrites idle 5-60m requests' ([int]$data.claude.rewrites.'idle gap 5-60m'.requests) 1
Check-Value 'rewrites idle 5-60m tokens' ([long]$data.claude.rewrites.'idle gap 5-60m'.tokens) 12000
Check-Value 'rewrites other requests' ([int]$data.claude.rewrites.other.requests) 1
Check-Value 'rewrites other tokens' ([long]$data.claude.rewrites.other.tokens) 20000
Check-Value 'tool calls' ([int]$data.claude.tool_calls) 7
Check-Value 'tool calls per request' ([double]$data.claude.tool_calls_per_request) 0.7
$topTools = @($data.claude.top_tools)
Check-Value 'top tool rows' $topTools.Count 2
Check-Value 'top tool 1 name' ([string]$topTools[0].name) 'Read'
Check-Value 'top tool 1 calls' ([int]$topTools[0].calls) 5
Check-Value 'top tool 1 share' ([double]$topTools[0].share) 71.4
Check-Value 'top tool 2 name' ([string]$topTools[1].name) 'Bash'
Check-Value 'top tool 2 calls' ([int]$topTools[1].calls) 2
Check-Value 'top tool 2 share' ([double]$topTools[1].share) 28.6
Check-Value 'single look-up requests' ([int]$data.claude.lookups.requests) 4
Check-Value 'single look-ups in runs of 2+' ([int]$data.claude.lookups.in_runs) 3
Check-Value 'prompt share in runs' ([double]$data.claude.lookups.run_tokens_share) 18.9
Check-Value 'sigmap ask/--query calls' ([int]$data.claude.sigmap.ask_calls) 1
Check-Value 'look-ups naming .cs' ([int]$data.claude.sigmap.cs_lookups) 1
$topChats = @($data.claude.top_chats)
Check-Value 'top chat rows' $topChats.Count 2
Check-Value 'top chat 1 id' ([string]$topChats[0].chat) 'abcdef12'
Check-Value 'top chat 1 requests' ([int]$topChats[0].requests) 9
Check-Value 'top chat 1 prompt tokens' ([long]$topChats[0].prompt_tokens) 376000
Check-Value 'top chat 1 mean P' ([double]$topChats[0].mean_p) 41777.8
Check-Value 'top chat 2 id' ([string]$topChats[1].chat) '12345678'
Check-Value 'top chat 2 requests' ([int]$topChats[1].requests) 1
Check-Value 'top chat 2 prompt tokens' ([long]$topChats[1].prompt_tokens) 100000
Check-Value 'top chat 2 mean P' ([double]$topChats[1].mean_p) 100000.0

Check-Value 'deepseek runs' ([int]$data.deepseek.runs) 2
Check-Value 'deepseek missing' ([int]$data.deepseek.missing) 1
Check-Value 'deepseek read runs' ([int]$data.deepseek.read_runs) 1
Check-Value 'deepseek tool calls' ([int]$data.deepseek.tool_calls) 4
Check-Value 'deepseek tool calls per readable run' ([double]$data.deepseek.mean_tool_calls_per_run) 4.0
Check-Value 'deepseek prompt calls' ([int]$data.deepseek.prompt_calls) 2
Check-Value 'deepseek prompt tokens' ([long]$data.deepseek.prompt_tokens) 75000
Check-Value 'deepseek cache read share' ([double]$data.deepseek.cache_read_share) 46.7
Check-Value 'deepseek output tokens' ([long]$data.deepseek.output_tokens) 300
Check-Value 'deepseek peak p50' ([int]$data.deepseek.peak_p50) 60000
Check-Value 'deepseek peak max' ([int]$data.deepseek.peak_max) 60000
$dsTools = @($data.deepseek.tools)
Check-Value 'deepseek tool rows' $dsTools.Count 3
Check-Value 'deepseek tool 1' (([string]$dsTools[0].name + ':' + [int]$dsTools[0].calls + ':' + [double]$dsTools[0].share)) 'read:2:50'
Check-Value 'deepseek tool 2' (([string]$dsTools[1].name + ':' + [int]$dsTools[1].calls + ':' + [double]$dsTools[1].share)) 'pwsh:1:25'
Check-Value 'deepseek tool 3' (([string]$dsTools[2].name + ':' + [int]$dsTools[2].calls + ':' + [double]$dsTools[2].share)) 'other:1:25'

Check 'text carries the Claude totals' ($r.out.Contains('claude: 2 chats, 10 requests, 476000 prompt tokens; mean 47600.0, p50 30000, p90 100000')) ''
Check 'text carries the 150k shares' ($r.out.Contains('requests >= 150000: 1 (10.0%), 33.6% of prompt tokens; compactions 1')) ''
Check 'text carries the single look-up share' ($r.out.Contains('single look-ups: 4 requests; 3 in runs of 2+; 18.9% of prompt tokens in those runs')) ''
Check 'text carries the SigMap counts' ($r.out.Contains('sigmap: 1 ask/--query shell calls; 1 look-up calls naming a .cs file')) ''
Check 'text carries the DeepSeek totals' ($r.out.Contains('deepseek: 2 runs (1 missing), 4 tool calls; 4.00 per readable run')) ''
Check 'text carries the DeepSeek peaks' ($r.out.Contains('peak P p50 60000, max 60000')) ''

$allText = $r.out + "`n" + [IO.File]::ReadAllText($jsonPath, [Text.Encoding]::UTF8)
foreach ($marker in @('MARKER_MSG', 'MARKER_CMD', 'MARKER_CMD2', 'MARKER_PATH', 'MARKER_TITLE', 'MARKER_TOOL')) {
    Check "no $marker in the text report or JSON" (-not $allText.Contains($marker)) ''
}

$j = Invoke-OrchCli $case (@('cost', '-Since', '2026-01-01', '-Until', '2026-01-31', '-TranscriptDir', $transcripts, '-RunsIndex', $indexPath) + @('-Json'))
$jData = $null
try { $jData = ConvertFrom-Json -InputObject $j.out -ErrorAction Stop } catch { }
Check '-Json exits 0' ($j.exit -eq 0) "exit=$($j.exit) $($j.err)"
Check '-Json output parses' ($null -ne $jData) $j.out
if ($null -ne $jData) {
    Check-Value '-Json carries the request count' ([int]$jData.claude.requests) 10
    Check-Value '-Json carries the DeepSeek tool calls' ([int]$jData.deepseek.tool_calls) 4
}

$u = Invoke-OrchCli $case @('cost', '-Since', '2026-01-10', '-Until', '2026-01-10', '-TranscriptDir', $transcripts, '-RunsIndex', $indexPath)
$uPath = Get-CostFile $case '2026-01-10' '2026-01-10'
$uData = Read-Cost $uPath
Check '-Until run exits 0 and writes its own file' ($u.exit -eq 0 -and $null -ne $uData) "exit=$($u.exit) $($u.err)"
if ($null -ne $uData) {
    Check-Value '-Until narrows Claude requests' ([int]$uData.claude.requests) 9
    Check-Value '-Until narrows Claude chats' ([int]$uData.claude.chats) 1
    Check-Value '-Until narrows Claude prompt tokens' ([long]$uData.claude.prompt_tokens) 376000
    Check-Value '-Until narrows DeepSeek runs' ([int]$uData.deepseek.runs) 0
}

$bad = Invoke-OrchCli $case @('cost', '-Since', '2026-13-99', '-TranscriptDir', $transcripts, '-RunsIndex', $indexPath)
Check 'a bad date exits 3' ($bad.exit -eq 3) "exit=$($bad.exit) $($bad.err)"
Check 'a bad date prints a usage line' (($bad.err + $bad.out) -match '-Since must be yyyy-MM-dd') ($bad.err + $bad.out)

$missingCase = Assert-TestPath (Join-Path $StateRoot 'missing')
$null = New-Item -ItemType Directory -Path $missingCase -Force
$m = Invoke-OrchCli $missingCase @('cost', '-Since', '2026-01-01', '-Until', '2026-01-31', '-TranscriptDir', (Join-Path $missingCase 'nope'), '-RunsIndex', (Join-Path $missingCase 'nope.json'))
$mPath = Get-CostFile $missingCase '2026-01-01' '2026-01-31'
$mData = Read-Cost $mPath
Check 'a missing transcripts dir and runs index still exit 0' ($m.exit -eq 0 -and $null -ne $mData) "exit=$($m.exit) $($m.err)"
Check 'each missing half reports not found' ($m.out.Contains('claude transcripts: not found') -and $m.out.Contains('deepseek runs index: not found')) $m.out
if ($null -ne $mData) {
    Check 'the missing halves are marked not found in JSON' ((-not [bool]$mData.claude.found) -and (-not [bool]$mData.deepseek.found)) ''
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
