# Test-ReliabilityNegativeControl.ps1 - prove the baseline fails the PID-reuse and
# checking-forever cases that the reliability change fixes. Lab-only fake evidence.
# Windows PowerShell 5.1 only.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $repo 'test-state') ('reliability-negative-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$fixtures = Join-Path $PSScriptRoot 'fixtures'
$baseCommit = '69ef0ba77202a380df46969fbba88f6e2cfdee34'
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Json([string] $Path, $Value) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Value -Depth 8 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}
function Quote-Arg([string] $Value) { if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }; return '"' + $Value + '"' }
function Invoke-Probe {
    param([string] $Script, [string[]] $Arguments, [hashtable] $Environment = @{}, [int] $TimeoutSec = 90)
    $saved = @{}
    foreach ($key in @($Environment.Keys)) {
        $saved[$key] = [Environment]::GetEnvironmentVariable([string]$key, 'Process')
        [Environment]::SetEnvironmentVariable([string]$key, [string]$Environment[$key], 'Process')
    }
    try {
        $line = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Script) + @($Arguments) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $psi.Arguments = $line
        $psi.WorkingDirectory = $root
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $p = New-Object System.Diagnostics.Process
        $p.StartInfo = $psi
        $null = $p.Start()
        $creationTimeUtc = $p.StartTime.ToUniversalTime()
        $outTask = $p.StandardOutput.ReadToEndAsync()
        $errTask = $p.StandardError.ReadToEndAsync()
        $exited = $p.WaitForExit($TimeoutSec * 1000)
        if (-not $exited) { Stop-OrchTestTree -RootId $p.Id -StartedAfter $creationTimeUtc }
        $outText = ''; $errText = ''
        try { if ($outTask.Wait(5000)) { $outText = $outTask.Result } } catch { }
        try { if ($errTask.Wait(5000)) { $errText = $errTask.Result } } catch { }
        $code = -999
        if ($p.HasExited) { $code = [int]$p.ExitCode }
        return [pscustomobject]@{ exit=$code; out=$outText; err=$errText }
    } finally {
        foreach ($key in @($Environment.Keys)) { [Environment]::SetEnvironmentVariable([string]$key, $saved[$key], 'Process') }
    }
}
. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendRecovery.ps1')
. (Join-Path $fixtures 'ReliabilityCommon.ps1')

# Materialize the exact baseline files for the control.
$baselineDir = Join-Path $root 'baseline-scripts'
Copy-Item -LiteralPath (Join-Path $repo 'scripts\orch') -Destination $baselineDir -Recurse -Force
foreach ($file in @('OrchThreadsCollect.ps1', 'OrchChatOps.ps1', 'OrchChatSendNonces.ps1')) {
    $text = (& git -C $repo show ($baseCommit + ':scripts/orch/' + $file)) -join "`n"
    if ([string]::IsNullOrWhiteSpace($text)) { throw ('baseline file could not be read: ' + $file) }
    [IO.File]::WriteAllText((Join-Path $baselineDir $file), $text, (New-Object Text.UTF8Encoding($false)))
}

# --- PID reuse: baseline treats mere PID existence as running ----------------
$baselineProbe = Join-Path $root 'baseline-collect-probe.ps1'
[IO.File]::WriteAllText($baselineProbe, @'
param([string] $BaselineDir, [string] $Root, [string] $ResultPath)
$ErrorActionPreference = 'Stop'
. (Join-Path $BaselineDir 'OrchStore.ps1')
. (Join-Path $BaselineDir 'OrchThreads.ps1')
. (Join-Path $BaselineDir 'OrchThreadsCollect.ps1')
$thread = 'baseline-pid'; $job = [guid]::NewGuid().ToString()
$dir = Get-OrchThreadDir $Root $thread
$null = New-Item -ItemType Directory -Path $dir -Force
$task = Join-Path $dir 'turn-1.md'; [IO.File]::WriteAllText($task, 'baseline task')
$pending = [ordered]@{ messageId=$job; name=$thread; text='baseline'; taskFile=$task; lab=$Root; pid=$PID
    stdoutPath=(Join-Path $dir ('.run-' + $job + '.out.txt')); stderrPath=''; startedUtc=(Get-OrchUtc)
    provider='deepseek'; state='running'; processCreationUtc='2000-01-01T00:00:00.000000Z'
    processExpectedPath=$task; processMarker='wrong.ps1' }
[IO.File]::WriteAllText((Join-Path $dir ('.pending-' + $job + '.json')), (ConvertTo-Json -InputObject $pending -Depth 8), (New-Object Text.UTF8Encoding($false)))
$summary = Collect-OrchThreadRuns -Root $Root -Name $thread
$rows = @(Read-OrchThreadMessages -Root $Root -Name $thread)
$result = [ordered]@{ pending=[int]$summary.pending; interrupted=[int]$summary.interrupted; unknown=[int]$summary.unknown; failed=[int]$summary.failed
    interruptedRows=@($rows | Where-Object { [string]$_.sourceId -like 'run-interrupted:*' }).Count }
[IO.File]::WriteAllText($ResultPath, ((ConvertTo-Json -InputObject $result -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
'@, (New-Object Text.UTF8Encoding($false)))
$baselineRoot = Join-Path $root 'baseline-pid-root'
$null = New-Item -ItemType Directory -Path $baselineRoot -Force
$baselineResult = Join-Path $root 'baseline-pid-result.json'
$baselineRun = Invoke-Probe -Script $baselineProbe -Arguments @('-BaselineDir',$baselineDir,'-Root',$baselineRoot,'-ResultPath',$baselineResult)
$baselineInfo = Read-Json $baselineResult
Check 'negative control: baseline reports a reused live PID as still pending forever' `
    ($baselineRun.exit -eq 0 -and $null -ne $baselineInfo -and [int]$baselineInfo.pending -eq 1 -and
     [int]$baselineInfo.interrupted -eq 0 -and [int]$baselineInfo.interruptedRows -eq 0) `
    "exit=$($baselineRun.exit) info=$($baselineInfo | ConvertTo-Json -Compress) err=$($baselineRun.err)"

$newRoot = Join-Path $root 'new-pid-root'
$null = New-Item -ItemType Directory -Path $newRoot -Force
$newThread = 'new-pid'
$newJob = [guid]::NewGuid().ToString()
$newDir = Get-OrchThreadDir $newRoot $newThread
$null = New-Item -ItemType Directory -Path $newDir -Force
$newTask = Join-Path $newDir 'turn-1.md'; [IO.File]::WriteAllText($newTask, 'new task')
$newPending = [ordered]@{ messageId=$newJob; name=$newThread; text='new'; taskFile=$newTask; lab=$newRoot; pid=4242
    stdoutPath=(Join-Path $newDir ('.run-' + $newJob + '.out.txt')); stderrPath=''; startedUtc=(Get-OrchUtc)
    provider='deepseek'; state='running'; processCreationUtc='2000-01-01T00:00:00.000000Z'
    processExpectedPath=$newTask; processMarker='wrong.ps1' }
$null = Write-OrchThreadPending -Root $newRoot -Name $newThread -Record $newPending
$emptyTable = Join-Path $root 'empty-table.json'; [IO.File]::WriteAllText($emptyTable, '[]', (New-Object Text.UTF8Encoding($false)))
$newResult = Join-Path $root 'new-pid-result.json'
$newRun = Invoke-Probe -Script (Join-Path $fixtures 'ReliabilityCollectorController.ps1') -Arguments @('-StateRoot',$newRoot,'-ResultPath',$newResult,'-Name',$newThread) -Environment @{ ORCH_TEST_CHAT_OPS_PROCESS_TABLE=$emptyTable }
$newInfo = Read-Json $newResult
Check 'reliability collector uses verified identity and stops the reused-PID running indicator' `
    ($newRun.exit -eq 0 -and $null -ne $newInfo -and [int]$newInfo.interrupted -eq 1 -and [int]$newInfo.pending -eq 0) `
    "exit=$($newRun.exit) info=$($newInfo | ConvertTo-Json -Compress) err=$($newRun.err)"

# --- checking-forever: baseline never classifies an incomplete nonce ---------
$nonceProbe = Join-Path $root 'baseline-nonce-probe.ps1'
[IO.File]::WriteAllText($nonceProbe, @'
param([string] $NonceDir, [string] $Root, [string] $ResultPath)
$ErrorActionPreference = 'Stop'
function New-OrchThreadId { return [guid]::NewGuid().ToString() }
function Get-OrchUtc { return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
. (Join-Path $NonceDir 'OrchChatSendNonces.ps1')
$id = [guid]::NewGuid().ToString(); $mid = [guid]::NewGuid().ToString()
$hash = 'a' * 64
$path = Get-OrchChatSendNoncePath $Root $id -Create
$record = [ordered]@{ version=1; clientSendId=$id; payloadHash=$hash; name='grandplan'; messageId=$mid; serverMessageId=$mid; status='checking'; createdUtc='2026-01-01T00:00:00.000Z' }
[IO.File]::WriteAllText($path, ((ConvertTo-Json -InputObject $record -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
$counter = Join-Path $Root 'nonce-counter.txt'
$execute = { param($serverId, $nonce, $payloadHash) [IO.File]::AppendAllText($counter, 'x'); return [ordered]@{ ok=$true; id=$serverId; status='sent' } }.GetNewClosure()
$receipt = Invoke-OrchChatSendIdempotent -Root $Root -ClientSendId $id -PayloadHash $hash -Name 'grandplan' -Execute $execute
$count = 0; if ([IO.File]::Exists($counter)) { $count = ([IO.File]::ReadAllText($counter)).Length }
$result = [ordered]@{ status=[string]$receipt.status; ok=[bool]$receipt.ok; executed=$count; note=[string]$receipt.note }
[IO.File]::WriteAllText($ResultPath, ((ConvertTo-Json -InputObject $result -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
'@, (New-Object Text.UTF8Encoding($false)))
$baselineNonceRoot = Join-Path $root 'baseline-nonce-root'
$null = New-Item -ItemType Directory -Path $baselineNonceRoot -Force
$baselineNonceResult = Join-Path $root 'baseline-nonce-result.json'
$baselineNonceRun = Invoke-Probe -Script $nonceProbe -Arguments @('-NonceDir',$baselineDir,'-Root',$baselineNonceRoot,'-ResultPath',$baselineNonceResult)
$baselineNonce = Read-Json $baselineNonceResult
Check 'negative control: baseline leaves an incomplete nonce as a bare checking receipt forever' `
    ($baselineNonceRun.exit -eq 0 -and $null -ne $baselineNonce -and [string]$baselineNonce.status -eq 'checking' -and [int]$baselineNonce.executed -eq 0) `
    "exit=$($baselineNonceRun.exit) info=$($baselineNonce | ConvertTo-Json -Compress) err=$($baselineNonceRun.err)"

$newNonceRoot = Join-Path $root 'new-nonce-root'
$null = New-Item -ItemType Directory -Path $newNonceRoot -Force
$newNonceId = [guid]::NewGuid().ToString(); $newMid = [guid]::NewGuid().ToString()
$newHash = 'a' * 64
$newNoncePath = Get-OrchChatSendNoncePath $newNonceRoot $newNonceId -Create
$newRecord = [ordered]@{ version=1; clientSendId=$newNonceId; payloadHash=$newHash; name='grandplan'; messageId=$newMid; serverMessageId=$newMid; status='checking'; createdUtc='2026-01-01T00:00:00.000Z' }
[IO.File]::WriteAllText($newNoncePath, ((ConvertTo-Json -InputObject $newRecord -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
$newNonceCounter = Join-Path $newNonceRoot 'nonce-counter.txt'
$newNonceExecute = { param($serverId, $nonce, $payloadHash) [IO.File]::AppendAllText($newNonceCounter, 'x'); return [ordered]@{ ok=$true; id=$serverId; status='sent' } }.GetNewClosure()
$newNonceReceipt = Invoke-OrchChatSendIdempotent -Root $newNonceRoot -ClientSendId $newNonceId -PayloadHash $newHash -Name 'grandplan' -Execute $newNonceExecute
$newNonceExecuted = 0
if ([IO.File]::Exists($newNonceCounter)) { $newNonceExecuted = ([IO.File]::ReadAllText($newNonceCounter)).Length }
Check 'reliability nonce recovery classifies the incomplete reservation without re-executing it' `
    ([string]$newNonceReceipt.status -ne 'checking' -and $newNonceExecuted -eq 0 -and [string]$newNonceReceipt.note -notmatch 'A:\\') `
    "receipt=$($newNonceReceipt | ConvertTo-Json -Compress) executed=$newNonceExecuted"

Write-Host "reliability negative control: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
