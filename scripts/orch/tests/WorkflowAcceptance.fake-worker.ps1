param(
    [string]$TaskFile, [string]$LabRoot, [string]$WorkDir, [int]$TimeoutSec = 60,
    [switch]$ResultJson, [string]$Model = '', [string]$ReasoningEffort = '', [string]$ProfileId = '',
    [string]$Role = 'orchestrator', [string]$Address = '', [string[]]$Image = @(),
    [string]$SessionId = '', [string]$RetryOf = '', [string]$RetryClientSendId = '',
    [string]$Tier = 'mechanical'
)
# WorkflowAcceptance.fake-worker.ps1 - a real local child that produces the normal
# codex bridge artifacts for the production collector. It makes no network or model call.
$ErrorActionPreference = 'Stop'
$state = $env:WF_STATE_ROOT
$captureDir = $env:WF_CAPTURE_DIR
if ([string]::IsNullOrWhiteSpace($captureDir)) { $captureDir = Join-Path $state 'captures' }
$null = New-Item -ItemType Directory -Path $captureDir -Force
$taskText = if (Test-Path -LiteralPath $TaskFile) { [IO.File]::ReadAllText($TaskFile) } else { '' }
$nonce = ''
$search = $Address
if ($Role -eq 'orchestrator') {
    # The task history contains earlier cases' WF- markers. Only the current
    # "## User message" section identifies this send.
    $idx = $taskText.LastIndexOf('## User message')
    if ($idx -ge 0) { $search = $taskText.Substring($idx) } else { $search = $taskText }
}
$m = [regex]::Match($search, 'WF-([a-f0-9]{12})')
if (-not $m.Success) { $m = [regex]::Match($taskText, 'WF-([a-f0-9]{12})') }
if ($m.Success) { $nonce = $m.Groups[1].Value }
if ([string]::IsNullOrWhiteSpace($nonce)) { $nonce = 'unknown' }
$plan = $null
$planPath = Join-Path $state 'wf-plan.json'
if (Test-Path -LiteralPath $planPath) {
    try {
        $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($planPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $doc.PSObject.Properties[$nonce]) { $plan = $doc.$nonce }
    } catch { $plan = $null }
}
$holdForReload = ($null -ne $plan -and $null -ne $plan.PSObject.Properties['holdForReload'] -and [bool]$plan.holdForReload -and $Role -eq 'worker')
# Count attempts per address so a retry can succeed where the first worker leaf failed.
$attempt = 1
$attemptPath = Join-Path $captureDir ('attempt-' + ($Address -replace '[^a-zA-Z0-9_.-]', '_') + '.txt')
for ($i = 0; $i -lt 50; $i++) {
    try {
        $fs = [IO.File]::Open($attemptPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        try {
            $length = [int]$fs.Length
            $raw = New-Object byte[] $length
            $read = 0
            while ($read -lt $length) {
                $n = $fs.Read($raw, $read, $length - $read)
                if ($n -le 0) { break }
                $read += $n
            }
            $existing = (New-Object Text.UTF8Encoding($false)).GetString($raw, 0, $read)
            $attempt = [int](@($existing -split "`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count) + 1
            $null = $fs.Seek(0, [IO.SeekOrigin]::End)
            $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes([string]$attempt + "`n")
            $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true)
        } finally { $fs.Dispose() }
        break
    } catch { Start-Sleep -Milliseconds 50 }
}
$runStamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$runDir = Join-Path (Join-Path (Join-Path $LabRoot 'artifacts') 'agent-bridge') ($runStamp + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$imageEvidence = @()
foreach ($path in @($Image)) {
    $sha = ''
    try { $sha = (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant() } catch { $sha = 'missing' }
    $imageEvidence += [ordered]@{ path = [string]$path; sha256 = $sha; bytes = $(if (Test-Path -LiteralPath $path) { (Get-Item -LiteralPath $path).Length } else { 0 }) }
}
$capture = [ordered]@{
    pid = $PID; role = $Role; address = $Address; nonce = $nonce; attempt = $attempt
    taskFile = $TaskFile; lab = $LabRoot; runDir = $runDir; model = $Model; effort = $ReasoningEffort
    profileId = $ProfileId; images = @($imageEvidence); sessionId = $SessionId
    retryOf = $RetryOf; retryClientSendId = $RetryClientSendId
    taskHash = ''
    originalWordsPresent = $false
}
$sourceRoot = $env:ORCH_REPO_ROOT
if ([string]::IsNullOrWhiteSpace($sourceRoot)) { throw 'workflow acceptance fake worker: trusted source root is missing' }
$sourceRoot = [IO.Path]::GetFullPath($sourceRoot).TrimEnd('\')
if ($sourceRoot -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*$') { throw 'workflow acceptance fake worker: source root is outside the trusted suite clone' }
. (Join-Path $sourceRoot 'scripts\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite (Join-Path $sourceRoot 'scripts\orch\tests')
. (Join-Path $sourceRoot 'scripts\orch\tests\WorkflowAcceptance.helpers.ps1')
$createdUtc = Get-WfProcessStartUtc $PID
if ($null -eq $createdUtc) { throw 'workflow acceptance fake worker: own process creation identity is unavailable' }
$capture.creationUtc = $createdUtc.ToString('o')
$capture.holdForReload = $holdForReload
if (Test-Path -LiteralPath $TaskFile) {
    $capture.taskHash = (Get-FileHash -LiteralPath $TaskFile -Algorithm SHA256).Hash.ToLowerInvariant()
    $capture.originalWordsPresent = $taskText.Contains('WF-' + $nonce)
}
$capturePath = Join-Path $captureDir ('capture-' + (Get-Date).ToString('HHmmssfff') + '-' + $PID + '.json')
[IO.File]::WriteAllText($capturePath, (ConvertTo-Json -InputObject $capture -Depth 6), (New-Object Text.UTF8Encoding($false)))

$failed = ($Role -eq 'worker' -and $null -ne $plan -and [bool]$plan.fail -and $attempt -eq 1)
$progressText = if ($Role -eq 'orchestrator') { 'acceptance progress: delegating to worker WF-' + $nonce } else { 'acceptance progress: worker started WF-' + $nonce }
$event = [ordered]@{ type='item.completed'; item=[ordered]@{ id=('wf-' + $PID + '-' + $attempt); type='agent_message'; text=$progressText; recipient='user' } }
[IO.File]::WriteAllText((Join-Path $runDir 'events.ndjson'), ((ConvertTo-Json -InputObject $event -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
if ($holdForReload) {
    $releasePath = Join-Path $state 'reconnect.release'
    $deadline = (Get-Date).AddSeconds(90)
    while (-not (Test-Path -LiteralPath $releasePath -PathType Leaf) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path -LiteralPath $releasePath -PathType Leaf)) { throw 'workflow acceptance fake worker: reconnect release timed out' }
}
if ($Role -eq 'orchestrator') {
    $action = [ordered]@{ action='thread-send'; name=('wf-work-' + $nonce); text=('Return a short result for this acceptance task. WF-' + $nonce); worker='luna' }
    $final = 'REPLY: I am delegating the scoped task.' + "`n" + (ConvertTo-Json -InputObject ([ordered]@{ actions=@($action) }) -Compress -Depth 6)
    $record = [ordered]@{ ok=$true; exitCode=0; provider='codex'; model=$Model; effort=$ReasoningEffort; runDir=$runDir
        final=$final; finishedUtc=(Get-Date).ToUniversalTime().ToString('o'); sessionId=$SessionId
        usage=[ordered]@{ inputTokens=11; outputTokens=7; costUsd=0 } }
    $exit = 0
} elseif ($failed) {
    $final = 'fixture worker failure WF-' + $nonce
    $record = [ordered]@{ ok=$false; exitCode=1; provider='codex'; model=$Model; effort=$ReasoningEffort; runDir=$runDir
        errors=@('fixture worker failed'); finishedUtc=(Get-Date).ToUniversalTime().ToString('o'); sessionId=$SessionId
        final=$final }
    $exit = 1
} else {
    $final = 'REPLY: acceptance worker result WF-' + $nonce
    $record = [ordered]@{ ok=$true; exitCode=0; provider='codex'; model=$Model; effort=$ReasoningEffort; runDir=$runDir
        final=$final; finishedUtc=(Get-Date).ToUniversalTime().ToString('o'); sessionId=$SessionId
        usage=[ordered]@{ inputTokens=13; outputTokens=9; costUsd=0 } }
    $exit = 0
}
[IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $final, (New-Object Text.UTF8Encoding($false)))
$json = ConvertTo-Json -InputObject $record -Compress -Depth 6
[IO.File]::WriteAllText((Join-Path $runDir 'run.json'), $json, (New-Object Text.UTF8Encoding($false)))
Write-Output $json
exit $exit
