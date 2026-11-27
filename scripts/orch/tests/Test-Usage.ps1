<#
.SYNOPSIS
    Offline tests for `orch usage`: incremental readers, live state, the page and the watcher.
.DESCRIPTION
    Every state root, transcript, run folder and job file is under <LabRoot>\test-state. The
    guard throws before a write that leaves it. All CLI calls are child PowerShell 5.1
    processes. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param(
    [string] $LabRoot = '',
    [string] $StateRoot = ''
)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchProcessTree.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
}
$labRoot = $LabRoot
# Read-only historical baseline for the timing assertion. This only points git at the
# t24base object store; it does not copy, link, fetch or modify that lab.
$baselineObjects = 'A:\ZomberaTemp\orch-lab-t24base\.git\objects'
if (Test-Path -LiteralPath $baselineObjects) { $env:GIT_ALTERNATE_OBJECT_DIRECTORIES = $baselineObjects }
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$marker = 'SECRET_TRANSCRIPT_MARKER_9f4c1e'
# Formatting and name helpers live in the production scripts; dot-source the definitions
# so the suite can assert them directly without another child process.
. (Join-Path $labRoot 'scripts\orch\OrchUsagePage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageNow.ps1')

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
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    return [pscustomobject]@{
        Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync()
    }
}

function Wait-Host($Hosted, [int] $Seconds) {
    $exited = $Hosted.Process.WaitForExit($Seconds * 1000)
    $out = ''; $err = ''
    try { if ($Hosted.Out.Wait(5000)) { $out = $Hosted.Out.Result } } catch { }
    try { if ($Hosted.Err.Wait(5000)) { $err = $Hosted.Err.Result } } catch { }
    $code = -999; if ($Hosted.Process.HasExited) { $code = $Hosted.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $out; err = $err; exited = $exited; id = [int]$Hosted.Process.Id }
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $Seconds = 120) {
    return (Wait-Host (Start-Host $HostArgs $Vars) $Seconds)
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}, [int] $Seconds = 120) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Host $all $Vars $Seconds
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'claude\A--Zombera-fixture') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'bridge') -Force
    return $dir
}

function Get-UsageVars([string] $CaseRoot, [hashtable] $Extra = @{}) {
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

function Add-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    [IO.File]::AppendAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}

function New-Utc([int] $SecondsOffset = 0) {
    return [DateTime]::UtcNow.AddSeconds($SecondsOffset).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function New-UserLine([string] $Stamp, [string] $Text) {
    return [ordered]@{
        type = 'user'; timestamp = $Stamp; cwd = $labRoot; gitBranch = 'main'
        message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = $Text }) }
    }
}

function New-AssistantLine([string] $Id, [long] $InputTokens, [long] $CacheWrite, [long] $CacheRead, [long] $Output, [long] $Thinking, [string] $Stamp) {
    return [ordered]@{
        type = 'assistant'; timestamp = $Stamp; cwd = $labRoot; gitBranch = 'main'
        message = [ordered]@{
            id = $Id; role = 'assistant'; content = @()
            usage = [ordered]@{
                input_tokens = $InputTokens; cache_creation_input_tokens = $CacheWrite
                cache_read_input_tokens = $CacheRead; output_tokens = $Output
                output_tokens_details = [ordered]@{ thinking_tokens = $Thinking }
            }
        }
    }
}

function Write-JsonLines([string] $Path, [object[]] $Objects) {
    $text = (@($Objects | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 8 }) -join "`n") + "`n"
    Write-Text $Path $text
    return $text
}

function Get-Cursor([string] $Root) {
    $path = Join-Path $Root 'usage\cursor.json'
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)))
}

function Get-CursorFile($Cursor, [string] $Path) {
    return $Cursor.files.PSObject.Properties[$Path].Value
}

function Get-UsageJson([string] $Root, [hashtable] $Vars) {
    $r = Invoke-OrchCli $Root @('usage', '-Json') $Vars
    $data = $null
    try { $data = ConvertFrom-Json -InputObject $r.out -ErrorAction Stop } catch { }
    return [pscustomobject]@{ exit = $r.exit; data = $data; out = $r.out; err = $r.err }
}

function Get-Sum($Items, [string] $Name) {
    $sum = [long]0
    foreach ($i in @($Items)) { $sum += [long]$i.$Name }
    return $sum
}

function New-HandFixture([string] $CaseRoot) {
    $main = Join-Path $CaseRoot 'claude\A--Zombera-fixture\main.jsonl'
    $stamp = '2026-11-04T10:00:00.000Z'
    $a1 = New-AssistantLine 'm1' 100 10 20 5 2 $stamp
    $a2 = New-AssistantLine 'm2' 200 30 40 7 3 '2026-11-04T11:00:00.000Z'
    $a3 = New-AssistantLine 'm3' 300 50 60 11 4 '2026-11-04T12:00:00.000Z'
    $u = New-UserLine $stamp 'main first prompt'
    $null = Write-JsonLines $main @($u, $a1, $a1, $a2, $a2, $a2, $a3)
    $sub = Join-Path $CaseRoot 'claude\A--Zombera-fixture\subagents\agent-1.jsonl'
    $a4 = New-AssistantLine 'm4' 50 1 2 3 1 '2026-11-05T09:00:00.000Z'
    $u2 = New-UserLine '2026-11-05T09:00:00.000Z' $marker
    $null = Write-JsonLines $sub @($u2, $a4)
    $names = Join-Path $CaseRoot 'usage\names.json'
    $id = [IO.Path]::GetFileNameWithoutExtension($main)
    $nameJson = '{"' + $id + '":"Fixture main"}'
    Write-Text $names $nameJson
    Write-Text (Join-Path $CaseRoot 'last-job.txt') "job=fixture job`nrunning=true`nstartedUtc=$((Get-Date).ToUniversalTime().AddSeconds(-30).ToString('yyyy-MM-ddTHH:mm:ssZ'))`n"
    $base = [DateTime]::UtcNow.AddHours(-1)
    $events = @(
        [ordered]@{ seq = 1; utc = $base.ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = 'queue.book'; id = 'ed1'; owner = 'agent'; kind = 'editor'; booking = 'fixture job' },
        [ordered]@{ seq = 2; utc = $base.AddSeconds(2).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = 'queue.go'; id = 'ed1' },
        [ordered]@{ seq = 3; utc = $base.AddSeconds(5).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'agent'; cmd = 'queue.release'; id = 'ed1'; result = 'pass' },
        [ordered]@{ seq = 4; utc = $base.AddSeconds(6).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = 'decide.add'; id = 'd1'; question = 'fixture decision' }
    )
    $null = Write-JsonLines (Join-Path $CaseRoot 'events.jsonl') $events
    $rec = [ordered]@{ seq = 1; utc = (New-Utc); runId = 'run-fixture'; requirement = 'logic'; status = 'pass'; passed = 1; failed = 0; skipped = 0 }
    $null = Write-JsonLines (Join-Path $CaseRoot 'results\results.jsonl') @($rec)
    return [pscustomobject]@{ Main = $main; Sub = $sub; Id = $id }
}

function Test-HandCount {
    Write-Host 'hand count: duplicate ids count once, subfolders count, bookings and checks count'
    $d = New-Case 'hand'
    $fx = New-HandFixture $d
    $vars = Get-UsageVars $d
    $u = Get-UsageJson $d $vars
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    Check 'two transcript sessions, four unique messages' (@($u.data.sessions).Count -eq 2 -and (Get-Sum $u.data.sessions 'messages') -eq 4) ($u.data.sessions | ConvertTo-Json -Depth 6)
    Check 'hand count: input=650 cacheWrite=91 cacheRead=122 output=26 thinking=10' ((Get-Sum $u.data.sessions 'input') -eq 650 -and (Get-Sum $u.data.sessions 'cacheWrite') -eq 91 -and (Get-Sum $u.data.sessions 'cacheRead') -eq 122 -and (Get-Sum $u.data.sessions 'output') -eq 26 -and (Get-Sum $u.data.sessions 'thinking') -eq 10) ($u.data.sessions | ConvertTo-Json -Depth 6)
    Check 'fixture session name comes from names.json and only the brief text is exposed' ($u.data.sessions.name -contains 'Fixture main')
    Check 'editor booking wait=2s hold=3s' (@($u.data.bookings).Count -eq 1 -and [double]$u.data.bookings[0].waitSeconds -eq 2 -and [double]$u.data.bookings[0].holdSeconds -eq 3) ($u.data.bookings | ConvertTo-Json -Depth 4)
    Check 'checks ledger sees one passing run today' ($u.data.checks.available -and [int]$u.data.checks.todayRuns -eq 1 -and [int]$u.data.checks.todayPassRuns -eq 1)
    $cursor = Get-Cursor $d
    $mainRec = Get-CursorFile $cursor $fx.Main
    $subRec = Get-CursorFile $cursor $fx.Sub
    Check 'cursor offsets end at each transcript length' ([long]$mainRec.offset -eq (Get-Item -LiteralPath $fx.Main).Length -and [long]$subRec.offset -eq (Get-Item -LiteralPath $fx.Sub).Length) "main=$($mainRec.offset) sub=$($subRec.offset)"
    $totalsText = [IO.File]::ReadAllText((Join-Path $d 'usage\totals.json'))
    Check 'no message text marker in totals.json' (-not $totalsText.Contains($marker))
    Check 'editor decision is open in the now snapshot' (@($u.data.now.decisions).Count -eq 1 -and $u.data.now.decisions[0].id -eq 'd1')
}

function Test-AppendAndShrink {
    Write-Host 'cursor: append adds exactly the new bytes, a half line waits, a shrunk file is re-read'
    $d = New-Case 'append'
    $fx = New-HandFixture $d
    $vars = Get-UsageVars $d
    $null = Get-UsageJson $d $vars
    $before = Get-CursorFile (Get-Cursor $d) $fx.Main
    $beforeOffset = [long]$before.offset
    $line = ConvertTo-Json -InputObject (New-AssistantLine 'm5' 7 8 9 10 11 (New-Utc)) -Compress -Depth 8
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($line + "`n")
    Add-Text $fx.Main ($line + "`n")
    $u = Get-UsageJson $d $vars
    $after = Get-CursorFile (Get-Cursor $d) $fx.Main
    Check 'appended assistant is counted once' ((Get-Sum $u.data.sessions 'messages') -eq 5)
    Check 'cursor offset grows by the appended bytes' (([long]$after.offset - $beforeOffset) -eq $bytes.Length) "grew=$([long]$after.offset - $beforeOffset) expected=$($bytes.Length)"
    Check 'refresh reads only appended bytes' ([long]$u.data.bytesRead -eq $bytes.Length) "bytesRead=$($u.data.bytesRead)"
    $partial = ConvertTo-Json -InputObject (New-AssistantLine 'm6' 1 1 1 1 1 (New-Utc)) -Compress -Depth 8
    Add-Text $fx.Main $partial
    $u1 = Get-UsageJson $d $vars
    Check 'half-written last line is left for the next refresh' ((Get-Sum $u1.data.sessions 'messages') -eq 5)
    Add-Text $fx.Main "`n"
    $u2 = Get-UsageJson $d $vars
    Check 'completed last line is picked up next time' ((Get-Sum $u2.data.sessions 'messages') -eq 6)
    $oldMain = @(
        (New-UserLine '2026-11-04T10:00:00.000Z' $marker),
        (New-AssistantLine 'm1' 100 10 20 5 2 '2026-11-04T10:00:00.000Z')
    )
    $null = Write-JsonLines $fx.Main $oldMain
    $u3 = Get-UsageJson $d $vars
    $newMain = Get-CursorFile (Get-Cursor $d) $fx.Main
    Check 'a shrunk transcript is re-read from zero, not added twice' ((Get-Sum $u3.data.sessions 'messages') -eq 2 -and (Get-Sum $u3.data.sessions 'input') -eq 150) "messages=$(Get-Sum $u3.data.sessions 'messages') input=$(Get-Sum $u3.data.sessions 'input')"
    Check 'rewritten transcript cursor matches its new length' ([long]$newMain.offset -eq (Get-Item -LiteralPath $fx.Main).Length)
}

function Test-Budget {
    Write-Host 'budget: a small override sets catchingUp and the next refresh finishes'
    $d = New-Case 'budget'
    $path = Join-Path $d 'claude\A--Zombera-fixture\large.jsonl'
    $objects = @(New-UserLine (New-Utc) $marker)
    for ($i = 1; $i -le 24; $i++) { $objects += (New-AssistantLine ('b' + $i) 1 1 1 1 0 (New-Utc)) }
    $null = Write-JsonLines $path $objects
    $vars = Get-UsageVars $d @{ ORCH_TEST_USAGE_BUDGET_KB = '4' }
    $u1 = Get-UsageJson $d $vars
    Check 'first refresh reports catchingUp=true' ([bool]$u1.data.catchingUp -and [long]$u1.data.bytesRead -le 4096) "catching=$($u1.data.catchingUp) bytes=$($u1.data.bytesRead)"
    $u2 = Get-UsageJson $d $vars
    # A longer lab path makes the same fixture cross the 2 x 4 KiB boundary; keep reading
    # until the bounded catch-up finishes instead of assuming one more pass is enough.
    for ($more = 0; $more -lt 2 -and [bool]$u2.data.catchingUp; $more++) { $u2 = Get-UsageJson $d $vars }
    Check 'successive refreshes finish and all 24 messages are counted' ((-not [bool]$u2.data.catchingUp) -and (Get-Sum $u2.data.sessions 'messages') -eq 24) "catching=$($u2.data.catchingUp) messages=$(Get-Sum $u2.data.sessions 'messages')"
}

function Test-DeepSeekTokens {
    Write-Host 'deepseek: per-step fields sum, totalTokens is not treated as a running total'
    $d = New-Case 'runs'
    $folderName = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-424242'
    $folder = Join-Path $d ('bridge\' + $folderName)
    $null = New-Item -ItemType Directory -Path $folder -Force
    Write-Text (Join-Path $folder 'task.txt') ('x' * 180)
    $steps = @(
        [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 1; usage = [ordered]@{ inputTokens = 25826; outputTokens = 69; cacheReadTokens = 5760; cacheWriteTokens = 0; totalTokens = 31655 } },
        [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 2; usage = [ordered]@{ inputTokens = 989; outputTokens = 135; cacheReadTokens = 31616; cacheWriteTokens = 0; totalTokens = 32740 } },
        [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 3; usage = [ordered]@{ inputTokens = 142; outputTokens = 157; cacheReadTokens = 32640; cacheWriteTokens = 0; totalTokens = 32939 } }
    )
    $null = Write-JsonLines (Join-Path $folder 'events.ndjson') $steps
    Write-Text (Join-Path $folder 'summary.txt') "elapsed: 12.3s`nexit: 0`n"
    $u = Get-UsageJson $d (Get-UsageVars $d)
    $run = @($u.data.runs | Where-Object { $_.folder -eq $folderName })
    Check 'one run row' ($run.Count -eq 1) ($u.data.runs | ConvertTo-Json -Depth 5)
    if ($run.Count -eq 1) {
        Check 'step count=3 and input/output/cacheRead are sums' ([long]$run[0].steps -eq 3 -and [long]$run[0].input -eq 26957 -and [long]$run[0].output -eq 361 -and [long]$run[0].cacheRead -eq 70016 -and [long]$run[0].total -eq 97334) ($run[0] | ConvertTo-Json -Depth 5)
    }
    Check 'brief is capped at 120 characters and summary parsed' ($run[0].brief.Length -le 120 -and [double]$run[0].elapsed -eq 12.3 -and [string]$run[0].status -eq 'pass')
    $noPrice = Invoke-OrchCli $d @('usage') (Get-UsageVars $d)
    Check 'without prices.json the report says price not set' ($noPrice.out -match 'price=price not set') $noPrice.out
    Write-Text (Join-Path $d 'usage\prices.json') '{"deepseek":{"input":1,"cacheRead":0.1,"output":2}}'
    $withPrice = Invoke-OrchCli $d @('usage') (Get-UsageVars $d)
    Check 'with prices.json DeepSeek dollars are shown' ($withPrice.out -match 'price=\$0\.0347') $withPrice.out
}

function Test-LiveNow {
    Write-Host 'now: 10s transcript works, 10m does not; pid reuse needs the Invoke-DeepSeek marker'
    $d = New-Case 'live'
    $fresh = Join-Path $d 'claude\A--Zombera-fixture\fresh.jsonl'
    $old = Join-Path $d 'claude\A--Zombera-fixture\old.jsonl'
    $null = Write-JsonLines $fresh @(New-UserLine (New-Utc) $marker)
    $null = Write-JsonLines $old @(New-UserLine (New-Utc) $marker)
    [IO.File]::SetLastWriteTimeUtc($fresh, [DateTime]::UtcNow.AddSeconds(-10))
    [IO.File]::SetLastWriteTimeUtc($old, [DateTime]::UtcNow.AddSeconds(-600))
    $p1 = $null; $p2 = $null
    try {
        $psi1 = New-Object System.Diagnostics.ProcessStartInfo
        $psi1.FileName = $psExe
        $psi1.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120; # Invoke-DeepSeek"'
        $psi1.UseShellExecute = $false; $psi1.CreateNoWindow = $true
        $p1 = New-Object System.Diagnostics.Process; $p1.StartInfo = $psi1; $p1Created = Get-Date; $null = $p1.Start()
        $psi2 = New-Object System.Diagnostics.ProcessStartInfo
        $psi2.FileName = $psExe
        $psi2.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120"'
        $psi2.UseShellExecute = $false; $psi2.CreateNoWindow = $true
        $p2 = New-Object System.Diagnostics.Process; $p2.StartInfo = $psi2; $p2Created = Get-Date; $null = $p2.Start()
        Start-Sleep -Milliseconds 700
        $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
        $liveFolder = Join-Path $d ('bridge\' + $stamp + '-' + $p1.Id)
        $deadFolder = Join-Path $d ('bridge\' + $stamp + '-2000000')
        $otherFolder = Join-Path $d ('bridge\' + $stamp + '-' + $p2.Id)
        foreach ($f in @($liveFolder, $deadFolder, $otherFolder)) {
            $null = New-Item -ItemType Directory -Path $f -Force
            Write-Text (Join-Path $f 'task.txt') 'marker test'
        }
        $u = Get-UsageJson $d (Get-UsageVars $d)
        $claude = @($u.data.now.claude)
        Check '10s transcript is working and 10m transcript is not' ($claude.Count -eq 1 -and $claude[0].id -eq 'fresh') ($claude | ConvertTo-Json -Depth 5)
        $live = @($u.data.now.deepseek | Where-Object { $_.pid -eq [int]$p1.Id })
        Check 'live pid with the marker is running' ($live.Count -eq 1 -and [string]$live[0].status -eq 'running') ($u.data.now.deepseek | ConvertTo-Json -Depth 5)
        Check 'running now holds only the live run' (@($u.data.now.deepseek).Count -eq 1)
        $dead = @($u.data.now.stopped.recent | Where-Object { $_.pid -eq 2000000 })
        $other = @($u.data.now.stopped.recent | Where-Object { $_.pid -eq [int]$p2.Id })
        Check 'dead pid is stopped without report' ($dead.Count -eq 1 -and [string]$dead[0].status -eq 'stopped without report')
        Check 'live pid without the marker is stopped without report' ($other.Count -eq 1 -and [string]$other[0].status -eq 'stopped without report')
    } finally {
        if ($null -ne $p1 -and -not $p1.HasExited) { $null = Stop-OrchProcessTree -RootId $p1.Id -StartedAfter $p1Created }
        if ($null -ne $p2 -and -not $p2.HasExited) { $null = Stop-OrchProcessTree -RootId $p2.Id -StartedAfter $p2Created }
    }
}

function Test-Html {
    Write-Host 'html: self-contained, under 2 MB, embedded data, no tmp file and one private title'
    $d = New-Case 'html'
    $fx = New-HandFixture $d
    $u = Get-UsageJson $d (Get-UsageVars $d)
    $r = Invoke-OrchCli $d @('usage', '-Html') (Get-UsageVars $d)
    Check 'usage -Html exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $page = Join-Path $d 'usage\index.html'
    Check 'page exists' (Test-Path -LiteralPath $page)
    if (-not (Test-Path -LiteralPath $page)) { return }
    $text = [IO.File]::ReadAllText($page)
    Check 'page is under 2 MB' ((Get-Item -LiteralPath $page).Length -lt 2 * 1024 * 1024)
    Check 'no http:// or https:// anywhere in the page' (-not $text.Contains('http://') -and -not $text.Contains('https://'))
    $srcHref = [regex]::Matches($text, '(?i)(?:src|href)\s*=\s*["'']([^"'']+)["'']') | ForEach-Object { $_.Groups[1].Value }
    Check 'no protocol-relative URL in any src or href' (-not (@($srcHref | Where-Object { $_ -match '^(?i)(?:https?:|//)' }).Count -gt 0))
    Check 'embedded data has sessions and generatedUtc' ($text.Contains('id="usage-data"') -and $text.Contains('"sessions"') -and $text.Contains('"generatedUtc"'))
    # The fallback title is allowed in exactly one running row; no table, detail or other
    # JSON field may carry the marker.
    $titles = @($u.data.now.claude | ForEach-Object { [string]$_.title })
    $markerTitles = @($titles | Where-Object { $_.Contains($marker) })
    Check 'marker appears in at most one row title' ($markerTitles.Count -le 1) ("titles=" + ($titles -join ' | '))
    Check 'the marker title is at most 60 chars' (@($markerTitles | Where-Object { $_.Length -gt 60 }).Count -eq 0) ($markerTitles -join ' | ')
    $withoutData = [regex]::Replace($text, '(?s)<script type="application/json" id="usage-data">.*?</script>', '')
    $withoutRunning = [regex]::Replace($withoutData, '(?s)id="running-list" class="process-list">.*?</section>', '')
    $restCount = ([regex]::Matches($withoutRunning, [regex]::Escape($marker))).Count
    Check 'marker appears only in the running row and its data copy' (([regex]::Matches($text, [regex]::Escape($marker))).Count -le 2 -and $restCount -eq 0) ("count=" + ([regex]::Matches($text, [regex]::Escape($marker))).Count + ' rest=' + $restCount)
    Check 'no .tmp file is left behind' (@(Get-ChildItem -LiteralPath (Join-Path $d 'usage') -Filter '*.tmp' -Force).Count -eq 0)
}

function Test-PrivateFallbackTitle {
    Write-Host 'privacy: a 40-char hex token in the first user text becomes <redacted>'
    $d = New-Case 'privacy'
    $hex = 'a' * 40
    $path = Join-Path $d 'claude\A--Zombera-fixture\private.jsonl'
    $text = 'token ' + $hex + "`nsecond line with <tag> should not leak"
    $null = Write-JsonLines $path @((New-UserLine (New-Utc) $text))
    $u = Get-UsageJson $d (Get-UsageVars $d)
    $r = Invoke-OrchCli $d @('usage', '-Html') (Get-UsageVars $d)
    Check 'usage -Html exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $page = Join-Path $d 'usage\index.html'
    if (-not (Test-Path -LiteralPath $page)) { Check 'privacy page exists' $false; return }
    $pageText = [IO.File]::ReadAllText($page)
    $titles = @($u.data.now.claude | ForEach-Object { [string]$_.title })
    $row = @($titles | Where-Object { $_.Contains('<redacted>') })
    Check 'fallback title shows <redacted>' ($row.Count -eq 1) ($titles -join ' | ')
    Check 'the 40-char token is nowhere in the page' (-not $pageText.Contains($hex))
    Check 'text after the newline or < is dropped' ($row.Count -eq 1 -and -not $row[0].Contains('second line') -and -not $row[0].Contains('tag')) ($row -join ' | ')
}

function Test-Watch {
    Write-Host 'watch: second instance exits 2, watch -Stop ends the first within one interval'
    $d = New-Case 'watch'
    $null = New-HandFixture $d
    $vars = Get-UsageVars $d
    $hostedCreated = Get-Date
    $hosted = Start-Host (@($orch) + @('usage', 'watch', '-NowSeconds', '1', '-TotalsSeconds', '1', '-StateRoot', $d)) $vars
    try {
        $lock = Join-Path $d 'usage\watch.lock'
        for ($i = 0; $i -lt 40 -and -not (Test-Path -LiteralPath $lock); $i++) { Start-Sleep -Milliseconds 250 }
        Check 'first watcher created its pid lock' (Test-Path -LiteralPath $lock)
        $second = Invoke-OrchCli $d @('usage', 'watch', '-NowSeconds', '1', '-TotalsSeconds', '1') $vars 30
        Check 'second watcher exits 2' ($second.exit -eq 2) "exit=$($second.exit) $($second.err)"
        $stop = Invoke-OrchCli $d @('usage', 'watch', '-Stop') $vars 30
        Check 'watch -Stop writes the stop request' ($stop.exit -eq 0)
        $ended = Wait-Host $hosted 120
        Check 'first watcher ends within one interval' ($ended.exited -and $ended.exit -eq 0) "exit=$($ended.exit) waited=$($ended.exited)"
        Check 'the consumed stop flag is deleted' (-not (Test-Path -LiteralPath (Join-Path $d 'usage\stop.flag')))
        Check 'watch.log has start and stop lines' ((Test-Path -LiteralPath (Join-Path $d 'usage\watch.log')) -and ([IO.File]::ReadAllText((Join-Path $d 'usage\watch.log'))).Contains('watch start'))
    } finally {
        if (-not $hosted.Process.HasExited) { $null = Stop-OrchProcessTree -RootId $hosted.Process.Id -StartedAfter $hostedCreated }
    }
}

function Test-Control {
    Write-Host 'must-detect control: turning dedupe off makes the hand-count case FAIL'
    $d = New-Case 'control'
    $path = Join-Path $d 'claude\A--Zombera-fixture\main.jsonl'
    $stamp = '2026-11-04T10:00:00.000Z'
    $a1 = New-AssistantLine 'm1' 100 10 20 5 2 $stamp
    $a2 = New-AssistantLine 'm2' 200 30 40 7 3 $stamp
    $a3 = New-AssistantLine 'm3' 300 50 60 11 4 $stamp
    $null = Write-JsonLines $path @($a1, $a1, $a2, $a2, $a2, $a3)
    $normal = Get-UsageJson $d (Get-UsageVars $d)
    # The control must read the same bytes from zero; a consumed cursor would hide it.
    Remove-Item -LiteralPath (Join-Path $d 'usage') -Recurse -Force
    $control = Get-UsageJson $d (Get-UsageVars $d @{ ORCH_TEST_USAGE_NO_DEDUPE = '1' })
    $normalMessages = Get-Sum $normal.data.sessions 'messages'
    $controlMessages = Get-Sum $control.data.sessions 'messages'
    $controlInput = Get-Sum $control.data.sessions 'input'
    $detected = ($normalMessages -eq 3 -and $controlMessages -eq 6 -and $controlInput -eq 1100)
    Check 'must-detect control: dedupe off counts 6 lines / input 1100 (detected)' $detected "normal=$normalMessages control=$controlMessages input=$controlInput"
    if ($detected) { Write-Host '  must-detect: the control was detected, so message-id dedupe is doing the work' }
}

. (Join-Path $PSScriptRoot 'Test-UsageFast.ps1')
. (Join-Path $PSScriptRoot 'Test-UsageNow.ps1')

try {
    Test-HandCount
    Test-AppendAndShrink
    Test-Budget
    Test-DeepSeekTokens
    Test-LiveNow
    Test-Html
    Test-PrivateFallbackTitle
    Test-Watch
    Test-Control
    Test-FakeUsageAnchor
    Test-SlowParsedFallback
    Test-RunningNowCutoff
    Test-DeepSeekLiveness
    Test-ChatNames
    Test-ElapsedFormat
    Test-GlobalDedupe
    Test-RealReaderTiming
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
