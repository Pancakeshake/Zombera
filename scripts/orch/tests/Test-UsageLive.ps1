<#
.SYNOPSIS
    Offline tests for the T13r live page: live.json, /api/live, 5 s visible-only polling.
.DESCRIPTION
    Every fixture and state root is under the lab test-state. Each must-detect check is
    shown on a deliberately broken copy first, then on the real code. Exit 0 only when
    every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
$script:serveStateRoots = @()
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-live-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
# Load the same production definitions the watcher and the page use.
$load = @('OrchStore.ps1', 'OrchCommands.ps1', 'OrchFleetCommon.ps1', 'OrchOwners.ps1', 'OrchLab.ps1',
    'OrchFleetStore.ps1', 'OrchDigest.ps1', 'OrchFleetStart.ps1', 'OrchFleetFinish.ps1', 'OrchFleet.ps1',
    'OrchDispatch.ps1', 'OrchMailCommand.ps1', 'OrchGateCommands.ps1', 'OrchPreflight.ps1', 'OrchSigmap.ps1',
    'OrchLintEditorCalls.ps1', 'OrchClassify.ps1', 'OrchResults.ps1', 'OrchCheck.ps1', 'OrchUsageRead.ps1',
    'OrchUsageReadCursor.ps1', 'OrchUsageReadSources.ps1', 'OrchUsageTotals.ps1', 'OrchUsagePrices.ps1',
    'OrchUsageCli.ps1', 'OrchUsageCliView.ps1', 'OrchUsageCliPage.ps1', 'OrchUsageNow.ps1',
    'OrchUsageResources.ps1', 'OrchUsagePageStyle.ps1', 'OrchUsagePageScript.ps1', 'OrchUsagePageLive.ps1',
    'OrchUsagePageHtml.ps1', 'OrchUsagePage.ps1', 'OrchUsage.ps1')
foreach ($name in $load) { . (Join-Path $labRoot ('scripts\orch\' + $name)) }

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Get-FreePort {
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $l.Start(); $port = ([Net.IPEndPoint]$l.LocalEndpoint).Port; $l.Stop(); return $port
}
function Invoke-Http {
    param([int] $Port, [string] $Method, [string] $Path, [hashtable] $Headers = @{}, [string] $HostHeader = '')
    $req = [Net.HttpWebRequest]::Create("http://127.0.0.1:$Port$Path")
    $req.Method = $Method; $req.Timeout = 15000; $req.ReadWriteTimeout = 15000
    $req.Proxy = $null; $req.KeepAlive = $false
    if (-not [string]::IsNullOrWhiteSpace($HostHeader)) { $req.Host = $HostHeader }
    foreach ($k in $Headers.Keys) { $req.Headers[[string]$k] = [string]$Headers[$k] }
    try {
        $resp = $req.GetResponse()
        try {
            $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text }
        } finally { $resp.Dispose() }
    } catch {
        $we = $_.Exception
        if ($we -isnot [Net.WebException] -and $null -ne $we.InnerException) { $we = $we.InnerException }
        if ($we -is [Net.WebException] -and $null -ne $we.Response) {
            $resp = $we.Response
            try {
                $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text }
            } finally { $resp.Dispose() }
        }
        return [pscustomobject]@{ Status = 0; Body = $we.Message }
    }
}
function Start-Server([string] $ScriptPath, [string] $Root, [int] $Port, [hashtable] $Vars) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath, 'serve', '-Port', [string]$Port, '-StateRoot', $Root)
    $psi.Arguments = (@($all | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $labRoot; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
    $p = New-Object Diagnostics.Process; $p.StartInfo = $psi; $pStartedAt = Get-Date; $null = $p.Start(); $null = $p.Handle
    $pHandle = $p.Handle; $pCreatedUtc = [DateTime]::MinValue
    for ($i = 0; $i -lt 10 -and $pCreatedUtc -eq [DateTime]::MinValue; $i++) {
        try { $row = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [string]$p.Id) -ErrorAction Stop; if ($null -ne $row) { $pCreatedUtc = ConvertTo-OrchProcessTreeTime $row.CreationDate } } catch { }
        if ($pCreatedUtc -eq [DateTime]::MinValue) { Start-Sleep -Milliseconds 50 }
    }
    if ($pCreatedUtc -eq [DateTime]::MinValue) { throw 'server process creation identity was not available' }
    $p.StandardInput.Close()
    $script:serveStateRoots = @($script:serveStateRoots) + [string]$Root
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $ready = $false
    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        if ($p.HasExited) { break }
        $r = Invoke-Http -Port $Port -Method 'GET' -Path '/api/state'
        if ($r.Status -eq 200) { $ready = $true; break }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) {
        $errText = ''
        Stop-OwnedServeTree $p $pHandle $pCreatedUtc $pStartedAt
        try { if ($err.Wait(3000)) { $errText = $err.Result } } catch { }
        throw "server did not start on $Port`: $errText"
    }
    return [pscustomobject]@{ Process = $p; ProcessHandle = $pHandle; CreationUtc = $pCreatedUtc; StartedAt = $pStartedAt; Out = $out; Err = $err; Port = $Port }
}
function Stop-OwnedServeTree([Diagnostics.Process] $Process, [IntPtr] $OriginalHandle, [DateTime] $CreationUtc, [DateTime] $StartedAt) {
    try {
        if ($Process.HasExited -or $Process.Handle -ne $OriginalHandle) { return }
        $identity = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [string]$Process.Id) -ErrorAction Stop
        if ($null -eq $identity -or (ConvertTo-OrchProcessTreeTime $identity.CreationDate).Ticks -ne $CreationUtc.Ticks) { return }
        $null = Stop-OrchProcessTree -RootId $Process.Id -StartedAfter $StartedAt
    } catch { }
}
function Stop-Server($Server) {
    if ($null -eq $Server) { return }
    Stop-OwnedServeTree $Server.Process $Server.ProcessHandle $Server.CreationUtc $Server.StartedAt
    try { $null = $Server.Process.WaitForExit(5000) } catch { }
}
function Assert-NoServeLeftover {
    $roots = @($script:serveStateRoots)
    $deadline = (Get-Date).AddSeconds(5)
    $left = @()
    do {
        $left = @()
        foreach ($row in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
            if ([int]$row.ProcessId -eq $PID) { continue }
            foreach ($root in $roots) {
                if ($root -and ([string]$row.CommandLine).IndexOf([string]$root, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $left += $row
                    break
                }
            }
        }
        if ($left.Count -gt 0) { Start-Sleep -Milliseconds 200 }
    } while ($left.Count -gt 0 -and (Get-Date) -lt $deadline)
    Check 'no serve or refresh worker outlives the suite' ($left.Count -eq 0) (($left | ForEach-Object { [int]$_.ProcessId }) -join ',')
}
function Get-ServerToken([int] $Port) {
    $r = Invoke-Http -Port $Port -Method 'GET' -Path '/'
    $m = [regex]::Match($r.Body, 'window\.__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
    if (-not $m.Success) { throw 'served page has no control token' }
    return $m.Groups[1].Value
}
Write-Host 'owned test-server teardown: exact original process identity gates the tree stop'
$originalStopTree = (Get-Item Function:\Stop-OrchProcessTree).ScriptBlock
$script:stopTreeCalls = @()
function Stop-OrchProcessTree { param([int] $RootId, [DateTime] $StartedAfter) $script:stopTreeCalls += ,@($RootId, $StartedAfter); return @() }
$currentProcessHandle = Get-Process -Id $PID
$currentHandle = $currentProcessHandle.Handle
$currentIdentity = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [string]$PID)
$currentCreationUtc = ConvertTo-OrchProcessTreeTime $currentIdentity.CreationDate
$lowerBound = $currentCreationUtc.AddSeconds(-1)
Stop-OwnedServeTree $currentProcessHandle $currentHandle $currentCreationUtc $lowerBound
$matchedStopCall = ($script:stopTreeCalls.Count -eq 1 -and [int]$script:stopTreeCalls[0][0] -eq $PID -and [DateTime]$script:stopTreeCalls[0][1] -eq $lowerBound)
$script:stopTreeCalls = @()
Stop-OwnedServeTree $currentProcessHandle $currentHandle $currentCreationUtc.AddSeconds(1) $lowerBound
$mismatchSkippedStop = ($script:stopTreeCalls.Count -eq 0)
Set-Item Function:\Stop-OrchProcessTree $originalStopTree
Check 'matching original handle uses the pre-launch lower bound for descendants' $matchedStopCall
Check 'creation identity mismatch refuses process-tree stop' $mismatchSkippedStop
function Write-TestText([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Get-ChangedKeys($Response) {
    if ($null -eq $Response -or $null -eq $Response.changed) { return @() }
    return @($Response.changed.PSObject.Properties | ForEach-Object { [string]$_.Name } | Sort-Object)
}
function Invoke-Node([string] $Script, [string] $Arg) {
    $out = & node $Script $Arg 2>&1
    return [pscustomobject]@{ exit = $LASTEXITCODE; text = (@($out) -join "`n") }
}

# A fixed resource sample keeps the "nothing changed" controls deterministic.
function Get-OrchUsageResources {
    param([string] $Root, $Now)
    return [ordered]@{
        cpu = 1; cpuText = '1%'; ramUsedGb = 1.0; ramTotalGb = 2.0; ramText = '1.0 / 2.0 GB'
        gpu = $null; vramUsedMb = $null; vramTotalMb = $null; gpuText = 'n/a: no nvidia-smi'
        vramText = 'n/a: no nvidia-smi'; nvidiaSmi = $false; nvidiaNote = 'no nvidia-smi'
        editorHeld = $false; editorText = 'editor: free'; editorSlots = '0 / 1'
        blenderCount = 0; blenderText = '0 running (limit 1)'; freeAGb = 1.0; freeAText = '1.0 GB free'; sampleMs = 1
    }
}

$main = Assert-TestPath (Join-Path $StateRoot 'main')
$null = New-Item -ItemType Directory -Path (Join-Path $main 'bridge') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $main 'claude') -Force
$stamp = [DateTime]::UtcNow.AddMinutes(-2).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
$transcript = @(
    (@{ type = 'custom-title'; customTitle = 'Live chat' } | ConvertTo-Json -Compress),
    (@{ type = 'user'; timestamp = $stamp; cwd = 'A:\Zombera'; gitBranch = 'live' } | ConvertTo-Json -Compress),
    (@{ type = 'assistant'; timestamp = $stamp; cwd = 'A:\Zombera'; gitBranch = 'live'
            message = @{ id = 'm1'; model = 'claude-priced'; role = 'assistant'; content = @()
                usage = @{ input_tokens = 10; cache_creation_input_tokens = 0; cache_read_input_tokens = 0; output_tokens = 2 } } } | ConvertTo-Json -Compress -Depth 8)
)
Write-TestText (Join-Path $main 'claude\live-chat.jsonl') ((@($transcript) -join "`n") + "`n")
$runDir = Assert-TestPath (Join-Path $main 'bridge\20261105-000000-999999')
$null = New-Item -ItemType Directory -Path $runDir -Force
Write-TestText (Join-Path $runDir 'task.txt') "# Live run`nbody`n"
Write-TestText (Join-Path $runDir 'summary.txt') "elapsed: 1s`nexit: 0`n"

$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $main 'bridge')
$env:ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $main 'claude')
$env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $main 'no-job.txt')
$env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
$totals = Update-OrchUsage $main
$now = Get-OrchUsageNow $main $totals 24
$livePath = Join-Path $main 'usage\live.json'
$prevPath = Join-Path $main 'usage\live.prev.json'

Write-Host 'live.json: an unchanged pass leaves the file and seq alone'
$fixed = [ordered]@{
    generatedUtc = '2026-01-01T00:00:00.000Z'; localNow = '00:00'; staleAfterSeconds = 60
    testData = $true; holds = @(); sessions = @([ordered]@{ id = 'a'; total = 1 })
}
Remove-Item $livePath, $prevPath -Force -ErrorAction SilentlyContinue
$beforeSeq = [int](Write-OrchUsageLive -Root $main -View $fixed)
$beforeTime = (Get-Item -LiteralPath $livePath).LastWriteTimeUtc
Start-Sleep -Milliseconds 1100
$afterSeq = [int](Write-OrchUsageLive -Root $main -View $fixed)
$afterTime = (Get-Item -LiteralPath $livePath).LastWriteTimeUtc
Check 'first pass writes live.json with a positive seq' ($beforeSeq -ge 1) "seq=$beforeSeq"
Check 'unchanged second pass writes no new live.json' ($beforeTime -eq $afterTime -and $beforeSeq -eq $afterSeq) "before=$beforeTime after=$afterTime seq=$beforeSeq/$afterSeq"

# Must-detect: a writer that never skips must bump the seq on the second pass.
$realLiveText = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchUsageLive.ps1'))
$brokenWriter = $realLiveText.Replace('    if ($unchanged) { return [int]$seq }', '    if ($false) { return [int]$seq }')
$brokenWriterPath = Assert-TestPath (Join-Path $StateRoot 'broken-writer.ps1')
Write-TestText $brokenWriterPath $brokenWriter
Remove-Item $livePath, $prevPath -Force -ErrorAction SilentlyContinue
. $brokenWriterPath
$brokenSeq1 = [int](Write-OrchUsageLive -Root $main -View $fixed)
Start-Sleep -Milliseconds 1100
$brokenSeq2 = [int](Write-OrchUsageLive -Root $main -View $fixed)
$writerDetected = ($brokenSeq2 -gt $brokenSeq1)
Check 'must-detect: removing the skip makes the second pass write (detected)' $writerDetected "seq=$brokenSeq1/$brokenSeq2"
. (Join-Path $labRoot 'scripts\orch\OrchUsageLive.ps1')
if ($writerDetected) { Write-Host '  must-detect: the control was detected, so the skip is active' }

Write-Host '/api/live delta: only the changed section is returned'
$doc = [ordered]@{ generatedUtc = '2026-01-01T00:00:00.000Z'; seq = 2
    sections = [ordered]@{ a = 1; b = 2; c = 3 }; hashes = [ordered]@{ a = 'h1'; b = 'h2'; c = 'h3' } }
$prev = [ordered]@{ seq = 1; hashes = [ordered]@{ a = 'h1'; b = 'old'; c = 'h3' } }
Write-TestText $livePath (ConvertTo-Json -InputObject $doc -Depth 10 -Compress)
Write-TestText $prevPath (ConvertTo-Json -InputObject $prev -Depth 10 -Compress)
$delta = Get-OrchServeLive -Root $main -Since '1'
$deltaKeys = @($delta.changed.Keys | ForEach-Object { [string]$_ } | Sort-Object)
Check 'one changed hash returns exactly that key' ($delta.seq -eq 2 -and ($deltaKeys -join ',') -eq 'b') ("keys=" + ($deltaKeys -join ','))
$same = Get-OrchServeLive -Root $main -Since '2'
Check 'since=current seq returns changed={}' (@($same.changed.Keys).Count -eq 0 -and $same.seq -eq 2)
$codexCache = Join-Path $main 'usage\codex-usage.json'
$codexToday = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
$codexStamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
Write-TestText $codexCache (ConvertTo-Json -InputObject ([ordered]@{
    available = $true; asOfUtc = $codexStamp; collectionAsOfUtc = $codexStamp; asOfLabel = 'collection'
    latestUsageUtc = $codexStamp; stale = $false; partial = $false; catchingUp = $false
    backlogBytes = 4096; pendingFiles = 2; bytesRead = 1024; scope = 'fixture'; notice = ''
    days = @([ordered]@{ date = $codexToday; provider = 'codex'; total = 777; input = 500; cacheRead = 200; cacheWrite = 0; output = 77; thinking = 10; messages = 3 })
}) -Depth 8 -Compress)
$codexDelta = Get-OrchServeLive -Root $main -Since '2' -CodexSince 'older' -IncludeCodex
Check 'Codex cache revision advances without changing live.json seq or publication time' ($codexDelta.seq -eq 2 -and [string]$codexDelta.generatedUtc -eq '2026-01-01T00:00:00.000Z' -and $null -ne $codexDelta.codex -and [string]$codexDelta.codexRevision -ne 'older') ($codexDelta | ConvertTo-Json -Compress -Depth 8)
Check 'Codex overlay includes matching today/week totals, selected chart day and visible backlog' ([long]$codexDelta.codex.today.total -eq 777 -and [long]$codexDelta.codex.week.total -eq 777 -and @($codexDelta.codex.days).Count -eq 1 -and [long]$codexDelta.codex.codexUsage.backlogBytes -eq 4096 -and [long]$codexDelta.codex.codexUsage.bytesRead -eq 1024)
$codexSame = Get-OrchServeLive -Root $main -Since '2' -CodexSince ([string]$codexDelta.codexRevision) -IncludeCodex
Check 'unchanged Codex revision stays out of a browser delta' ($null -eq $codexSame.codex -and $codexSame.seq -eq 2)
$legacySame = Get-OrchServeLive -Root $main -Since '2'
Check 'older clients without Codex cursor retain the small legacy response' ($null -eq $legacySame.codex -and $legacySame.changed.Count -eq 0)
$staleDoc = [ordered]@{ generatedUtc = '2026-01-02T00:00:00.000Z'; seq = 3; sections = [ordered]@{
    since = $codexToday; days = @([ordered]@{ date = $codexToday; provider = 'codex'; total = 888; input = 600; cacheRead = 200; cacheWrite = 0; output = 88; thinking = 0; messages = 4 })
    tokens = [ordered]@{ todayCodex = [ordered]@{ total = 888 }; weekCodex = [ordered]@{ total = 888 } }
    codexUsage = [ordered]@{ available = $true; stale = $false; partial = $false; notice = 'last good fixture' }
}; hashes = [ordered]@{ days = 'd'; tokens = 't'; codexUsage = 'c'; since = 's' } }
Write-TestText $livePath (ConvertTo-Json -InputObject $staleDoc -Depth 10 -Compress)
Write-TestText $codexCache '{broken'
$fallbackDelta = Get-OrchServeLive -Root $main -Since '2' -CodexSince 'older' -IncludeCodex
Check 'corrupt Codex cache keeps published counts and marks them stale on a newer page seq' ($fallbackDelta.seq -eq 3 -and [long]$fallbackDelta.codex.today.total -eq 888 -and [bool]$fallbackDelta.codex.codexUsage.stale -and [string]$fallbackDelta.generatedUtc -eq '2026-01-02T00:00:00.000Z') ($fallbackDelta | ConvertTo-Json -Compress -Depth 8)
Write-TestText $livePath (ConvertTo-Json -InputObject $doc -Depth 10 -Compress)
Write-TestText $prevPath (ConvertTo-Json -InputObject $prev -Depth 10 -Compress)
$brokenApi = $realLiveText.Replace('if ($all -or -not $base.ContainsKey($key) -or [string]$base[$key] -ne $hash) {', 'if ($true) {')
$brokenApiPath = Assert-TestPath (Join-Path $StateRoot 'broken-api.ps1')
Write-TestText $brokenApiPath $brokenApi
. $brokenApiPath
$brokenDelta = Get-OrchServeLive -Root $main -Since '1'
$brokenKeys = @($brokenDelta.changed.Keys | ForEach-Object { [string]$_ } | Sort-Object)
$apiDetected = (($brokenKeys -join ',') -eq 'a,b,c')
Check 'must-detect: ignoring hashes returns all three keys (detected)' $apiDetected ("keys=" + ($brokenKeys -join ','))
. (Join-Path $labRoot 'scripts\orch\OrchUsageLive.ps1')
if ($apiDetected) { Write-Host '  must-detect: the control was detected, so only changed keys are sent' }

Write-Host 'page: no polling while hidden, and no external URL'
$harnessPath = Assert-TestPath (Join-Path $StateRoot 'live-harness.js')
$liveJsPath = Assert-TestPath (Join-Path $StateRoot 'live-script.js')
$harness = @'
const fs = require("fs"), vm = require("vm");
const code = fs.readFileSync(process.argv[2], "utf8");
let listeners = {}, fetchCount = 0, intervals = 0, cleared = 0, codexRenders = [];
const ctx = {
  document: { visibilityState: "hidden", addEventListener: (n, f) => { listeners[n] = f; },
    querySelectorAll: () => [], getElementById: () => null, activeElement: null, documentElement: { scrollTop: 0 } },
  window: { pageYOffset: 0, scrollTo: () => {} },
  DATA: { liveSeq: 1, codexRevision: "old", days: [{provider:"claude",date:"2026-01-01"},{provider:"codex",date:"old"}], tokens: {}, planUsage: { codex: { usedPercent: 42 } } }, CTRL: { token: "t" },
  actionsOn: () => true, markStale: () => {}, updateHoldState: () => {},
  renderChart: (p) => { codexRenders.push("chart:"+p); }, renderUsageTiles: () => { codexRenders.push("tiles"); }, renderTokenTotals: () => { codexRenders.push("totals"); },
  fetch: (url) => { fetchCount++; ctx.fetchUrl=url; return Promise.resolve({ ok: true, json: () => Promise.resolve({ seq: 1, changed: {}, codexRevision: "new", codex: { days:[{provider:"codex",date:"2026-01-02"}], today:{total:5}, week:{total:9}, codexUsage:{available:true,backlogBytes:10} } }) }); },
  setInterval: () => { intervals++; return intervals; }, clearInterval: () => { cleared++; }
};
ctx.globalThis = ctx;
vm.createContext(ctx);
vm.runInContext(code, ctx);
const hiddenFetch = fetchCount, hiddenIntervals = intervals;
ctx.document.visibilityState = "visible";
listeners.visibilitychange();
const visibleFetch = fetchCount, visibleIntervals = intervals;
ctx.document.visibilityState = "hidden";
listeners.visibilitychange();
(async()=>{await new Promise(resolve=>setImmediate(resolve));console.log(JSON.stringify({ hiddenFetch: hiddenFetch, hiddenIntervals: hiddenIntervals,
  visibleFetch: visibleFetch, visibleIntervals: visibleIntervals, cleared: cleared, fetchUrl: ctx.fetchUrl,
  codexRevision: ctx.codexRevision, days: ctx.DATA.days, todayCodex: ctx.DATA.tokens.todayCodex, weekCodex: ctx.DATA.tokens.weekCodex,
  planUsage: ctx.DATA.planUsage, renders: codexRenders }));})();
'@
Write-TestText $harnessPath $harness
Write-TestText $liveJsPath (Get-OrchUsageLiveScript)
$realRun = Invoke-Node $harnessPath $liveJsPath
$realStat = $null
try { $realStat = ConvertFrom-Json $realRun.text } catch { }
Check 'fake-DOM harness: hidden start performs no fetch and starts no timer' ($realRun.exit -eq 0 -and $null -ne $realStat -and [int]$realStat.hiddenFetch -eq 0 -and [int]$realStat.hiddenIntervals -eq 0) $realRun.text
Check 'fake-DOM harness: visible change polls once and starts the timer' ($null -ne $realStat -and [int]$realStat.visibleFetch -eq 1 -and [int]$realStat.visibleIntervals -eq 1) $realRun.text
Check 'fake-DOM harness: hidden change clears the timer' ($null -ne $realStat -and [int]$realStat.cleared -ge 1) $realRun.text
Check 'Codex cursor redraw merges only Codex days/totals and leaves plan quota alone' ($null -ne $realStat -and $realStat.fetchUrl.Contains('codexSince=old') -and $realStat.codexRevision -eq 'new' -and @($realStat.days | Where-Object provider -eq 'claude').Count -eq 1 -and @($realStat.days | Where-Object provider -eq 'codex').Count -eq 1 -and [int]$realStat.todayCodex.total -eq 5 -and [int]$realStat.weekCodex.total -eq 9 -and [int]$realStat.planUsage.codex.usedPercent -eq 42 -and @($realStat.renders | Where-Object { $_ -eq 'chart:codex' }).Count -eq 1 -and @($realStat.renders | Where-Object { $_ -eq 'totals' }).Count -eq 1) $realRun.text

$brokenJs = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchUsagePageLive.ps1'))
$runningLivePath = Join-Path $labRoot 'scripts\orch\OrchUsageRunningLive.ps1'
if ([IO.File]::Exists($runningLivePath)) { Copy-Item -LiteralPath $runningLivePath -Destination (Join-Path $StateRoot 'OrchUsageRunningLive.ps1') -Force }
$brokenJs = $brokenJs.Replace('if (!actionsOn() || !liveVisible() || liveBusy) { return; }', 'if (!actionsOn() || liveBusy) { return; }')
$brokenJs = $brokenJs.Replace('if (!actionsOn() || !liveVisible()) { return; }', 'if (!actionsOn()) { return; }')
$brokenJs = $brokenJs.Replace('if (liveVisible()) { liveStart(); } else { liveStop(); }', 'liveStart();')
$brokenPagePath = Assert-TestPath (Join-Path $StateRoot 'broken-page-live.ps1')
Write-TestText $brokenPagePath $brokenJs
. $brokenPagePath
$brokenLiveJsPath = Assert-TestPath (Join-Path $StateRoot 'broken-live-script.js')
Write-TestText $brokenLiveJsPath (Get-OrchUsageLiveScript)
$brokenRun = Invoke-Node $harnessPath $brokenLiveJsPath
$brokenStat = $null
try { $brokenStat = ConvertFrom-Json $brokenRun.text } catch { }
$hiddenDetected = ($null -ne $brokenStat -and [int]$brokenStat.hiddenFetch -gt 0)
Check 'must-detect: removing the visibility guard polls while hidden (detected)' $hiddenDetected $brokenRun.text
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageLive.ps1')
if ($hiddenDetected) { Write-Host '  must-detect: the control was detected, so hidden tabs stay quiet' }

# This focused live-page unit test deliberately loads no ChatState owner; give the
# direct in-process render a complete, deterministic chat fixture. The CLI child tests
# above continue to load the real production builder from orch.ps1.
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
function Get-OrchChatState { param($Root, $Rows, [switch] $ServerMode) return (New-OrchChatViewFixture -ServerMode:$ServerMode) }

$pagePath = Join-Path $main 'usage\index.html'
$null = Write-OrchUsagePage $main $totals $now '' 'session'
$pageText = [IO.File]::ReadAllText($pagePath)
$srcHref = [regex]::Matches($pageText, '(?i)(?:src|href)\s*=\s*["'']([^"'']+)["'']') | ForEach-Object { $_.Groups[1].Value }
$external = (@($srcHref | Where-Object { $_ -match '^(?i)(?:https?:|//)' }).Count -gt 0) -or ([regex]::IsMatch($pageText, 'fetch\(\s*["''](?:https?:)?//'))
Check 'page has no external URL in src/href/fetch' (-not $external)
$brokenPageText = $pageText.Replace('</body>', '<img src="https://evil.example/x.png"></body>')
$brokenExternal = [regex]::IsMatch($brokenPageText, '(?i)(?:src|href)\s*=\s*["''](?:https?:|//)')
Check 'must-detect: an injected external src is caught (detected)' $brokenExternal
Check 'the page gates the existing state poll on visibility' ($pageText.Contains('if(document.visibilityState!=="hidden"){refreshState();}'))
if ($brokenExternal) { Write-Host '  must-detect: the control was detected, so the external URL scan is active' }

Write-Host 'token: /api/live without X-Orch-Token is refused'
$vars = @{
    ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $main 'bridge')
    ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $main 'claude')
    ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $main 'no-job.txt')
    ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    ORCH_TEST_OLLAMA_PROBE = 'down'
    ORCH_TEST_SERVE_REFRESH_DELAY_MS = '15000'
    ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $main 'codex-sessions')
    # Keep /api/state's chat build on the fixture, not the real Claude session roots.
    ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $main 'chats-sessions')
    ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $main 'chats-projects')
}
if (-not (Test-OrchUnderTestState $main)) { throw 'refusing the serve integration test: test-only seams are not active for its StateRoot' }
$server = $null
$brokenServer = $null
try {
    $codexSessionDir = Join-Path $vars.ORCH_TEST_CODEX_SESSIONS_ROOT 'fixture'
    $null = New-Item -ItemType Directory -Path $codexSessionDir -Force
    $metaLine = [ordered]@{ type = 'session_meta'; timestamp = [DateTime]::UtcNow.AddMinutes(-2).ToString('yyyy-MM-ddTHH:mm:ssZ'); payload = [ordered]@{ id = 'fixture-thread' } }
    $usageLine = [ordered]@{ type = 'event_msg'; timestamp = [DateTime]::UtcNow.AddMinutes(-1).ToString('yyyy-MM-ddTHH:mm:ssZ'); payload = [ordered]@{ type = 'token_count'; info = [ordered]@{ total_token_usage = [ordered]@{ input_tokens = 10; cached_input_tokens = 2; output_tokens = 3; reasoning_output_tokens = 1 } } } }
    Write-TestText (Join-Path $codexSessionDir 'rollout-fixture.jsonl') ((ConvertTo-Json $metaLine -Compress -Depth 8) + "`n" + (ConvertTo-Json $usageLine -Compress -Depth 8) + "`n")
    $slowStamp = [DateTime]::UtcNow.AddMinutes(-3).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    Write-TestText (Join-Path $main 'usage\live.json') (ConvertTo-Json -InputObject ([ordered]@{
        generatedUtc = $slowStamp; seq = 9; sections = [ordered]@{ generatedUtc = $slowStamp; today = (Get-Date).ToString('yyyy-MM-dd'); since = ''
            days = @(); tokens = [ordered]@{ todayCodex = [ordered]@{ total = 0 }; weekCodex = [ordered]@{ total = 0 } }
            codexUsage = [ordered]@{ available = $false; stale = $true; partial = $true; notice = 'waiting for fixture collector' }; codexRevision = 'old' }
        hashes = [ordered]@{}
    }) -Depth 10 -Compress)
    $port = Get-FreePort
    $server = Start-Server $orch $main $port $vars
    $token = Get-ServerToken $port
    $noToken = Invoke-Http -Port $port -Method 'GET' -Path '/api/live?since=0'
    $withToken = Invoke-Http -Port $port -Method 'GET' -Path '/api/live?since=0' -Headers @{ 'X-Orch-Token' = $token }
    $withCodexCursor = Invoke-Http -Port $port -Method 'GET' -Path '/api/live?since=0&codexSince=old' -Headers @{ 'X-Orch-Token' = $token }
    $olderDelta = $null; try { $olderDelta = ConvertFrom-Json $withToken.Body } catch { }
    $cursorDelta = $null; try { $cursorDelta = ConvertFrom-Json $withCodexCursor.Body } catch { }
    Check '/api/live without the token is 403' ($noToken.Status -eq 403) "status=$($noToken.Status) $($noToken.Body)"
    Check '/api/live with the token is 200 and carries seq/changed' ($withToken.Status -eq 200 -and $withToken.Body -match '"seq"' -and $withToken.Body -match '"changed"') "status=$($withToken.Status) $($withToken.Body)"
    Check '/api/live skips the independent overlay for older non-opted-in clients' ($withToken.Status -eq 200 -and $null -ne $olderDelta -and $null -eq $olderDelta.PSObject.Properties['codex'] -and $null -eq $olderDelta.PSObject.Properties['codexRevision']) "status=$($withToken.Status) $($withToken.Body)"
    Check '/api/live token-checked Codex cursor opts into the independent overlay' ($withCodexCursor.Status -eq 200 -and $null -ne $cursorDelta -and $null -ne $cursorDelta.PSObject.Properties['codexRevision'] -and $null -ne $cursorDelta.PSObject.Properties['codex']) "status=$($withCodexCursor.Status) $($withCodexCursor.Body)"
    $fastCodex = $null
    for ($i = 0; $i -lt 40 -and $null -eq $fastCodex; $i++) {
        $candidate = Invoke-Http -Port $port -Method 'GET' -Path '/api/live?since=9&codexSince=old' -Headers @{ 'X-Orch-Token' = $token }
        if ($candidate.Status -eq 200 -and $candidate.Body -match '"available":true') { $fastCodex = ConvertFrom-Json $candidate.Body } else { Start-Sleep -Milliseconds 200 }
    }
    Check 'Codex child publishes an advancing revision while the full refresh remains held' ($null -ne $fastCodex -and [int]$fastCodex.seq -eq 9 -and [string]$fastCodex.generatedUtc -eq $slowStamp -and [bool]$fastCodex.codex.codexUsage.available -and [long]$fastCodex.codex.today.total -gt 0) ($fastCodex | ConvertTo-Json -Compress -Depth 7)
    Stop-Server $server; $server = $null

    # Must-detect on a deliberately broken copy of the whole server tree.
    $brokenDir = Assert-TestPath (Join-Path $StateRoot 'broken-tree')
    $null = New-Item -ItemType Directory -Path $brokenDir -Force
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination $brokenDir -Recurse -Force
    $brokenHttpPath = Join-Path $brokenDir 'scripts\orch\OrchServeHttp.ps1'
    $brokenHttp = [IO.File]::ReadAllText($brokenHttpPath)
    $needle = "if (-not (Test-OrchServeToken -Token `$req.Headers['X-Orch-Token'] -Expected `$script:OrchServeToken)) {"
    $at = $brokenHttp.IndexOf($needle)
    if ($at -lt 0) { throw 'could not find the live token check to break' }
    $brokenHttp = $brokenHttp.Substring(0, $at) + 'if ($false) {' + $brokenHttp.Substring($at + $needle.Length)
    [IO.File]::WriteAllText($brokenHttpPath, $brokenHttp, (New-Object Text.UTF8Encoding($false)))
    $brokenPort = Get-FreePort
    $brokenServer = Start-Server (Join-Path $brokenDir 'scripts\orch\orch.ps1') $main $brokenPort $vars
    $brokenNoToken = Invoke-Http -Port $brokenPort -Method 'GET' -Path '/api/live?since=0'
    $tokenDetected = ($brokenNoToken.Status -eq 200)
    Check 'must-detect: dropping the token check makes no-token /api/live pass (detected)' $tokenDetected "status=$($brokenNoToken.Status) $($brokenNoToken.Body)"
    if ($tokenDetected) { Write-Host '  must-detect: the control was detected, so the token check is active' }
} finally {
    Stop-Server $brokenServer
    Stop-Server $server
}
Assert-NoServeLeftover

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
