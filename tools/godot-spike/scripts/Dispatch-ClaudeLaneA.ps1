<#
.SYNOPSIS
  Headless Antigravity -> External Claude CLI Bridge dispatcher for Godot Marathon Lane A (World/GFX).
  Uses authenticated claude.exe -p --output-format stream-json strictly inside A:\ZomberaTemp\wt-godot-claude
  with unbuffered async Process I/O (AutoFlush) + real-time heartbeat in cli-runs/<TaskId>-live.txt.
  Refuses to dispatch if wt-godot-claude has active uncommitted work unless -Force is passed.
#>
param(
    [Parameter(Mandatory = $true)][string]$TaskId,
    [string]$Brief = "",
    [string]$BriefFile = "",
    [string]$Model = "opus",
    [int]$FastVisualFrames = 0,
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
if (-not [string]::IsNullOrWhiteSpace($BriefFile)) {
    if (-not (Test-Path -LiteralPath $BriefFile)) { throw "BriefFile not found: $BriefFile" }
    $Brief = [IO.File]::ReadAllText($BriefFile, [System.Text.Encoding]::UTF8)
}
if ([string]::IsNullOrWhiteSpace($Brief)) { throw "Provide either -Brief or -BriefFile." }
$claudeExe = Join-Path $env:USERPROFILE '.local\bin\claude.exe'
$worktree = 'A:\ZomberaTemp\wt-godot-claude'
$logRoot = 'A:\Zombera\artifacts\godot-factory\claude\dispatches'
$liveDir = 'A:\Zombera\artifacts\godot-factory\claude\cli-runs'
New-Item -ItemType Directory -Force -Path $logRoot | Out-Null
New-Item -ItemType Directory -Force -Path $liveDir | Out-Null

if (-not (Test-Path -LiteralPath $claudeExe)) { throw "Claude CLI not found at $claudeExe" }
if (-not (Test-Path -LiteralPath $worktree)) { throw "Track A worktree missing: $worktree" }

# Verify CLI OAuth auth status first (never bypass auth)
$authRaw = & $claudeExe auth status 2>&1
$authJson = $authRaw | Out-String | ConvertFrom-Json
if (-not $authJson.loggedIn) { throw "Claude CLI is not signed in. Run: & '$claudeExe' auth login" }

# Guard against colliding with an active Claude Desktop / CLI edit session in wt-godot-claude
$dirty = @(git -C $worktree status --short | Where-Object { $_ -notmatch '^\?\? tools/(offline-world/simhost|orch-hub/src/.+/bin)/' })
if ($dirty.Count -gt 0 -and -not $Force) {
    $msg = "wt-godot-claude has $($dirty.Count) active uncommitted Track A changes (likely active Claude session). Pass -Force or wait for commit."
    if ($DryRun) {
        [ordered]@{ ok = $true; dryRun = $true; readyToDispatch = $false; reason = $msg; authEmail = $authJson.email; dirtyCount = $dirty.Count } | ConvertTo-Json -Compress
        exit 0
    }
    throw $msg
}

$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$promptPath = Join-Path $logRoot "$stamp-$TaskId.prompt.txt"
$outLog = Join-Path $logRoot "$stamp-$TaskId.stream.jsonl"
$errLog = Join-Path $logRoot "$stamp-$TaskId.err.log"
$liveFile = Join-Path $liveDir "$TaskId-live.txt"

$fastVisualNote = if ($FastVisualFrames -gt 0) { "`n6. FAST VISUAL SWEEP (EXP-016 prep): For intermediate visual-only Capture-GodotQaSuite.ps1 iterations, pass -BenchmarkFrames $FastVisualFrames (reserve 120-frame runs for final perf signoff)." } else { '' }
$fullPrompt = @"
You are External Claude Marathon Director owning Lane A (World, Kits, Streetscape, Lighting, VFX, QA)
strictly inside worktree A:\ZomberaTemp\wt-godot-claude (branch godot/claude-world-gfx).

HARD RULES:
1. NEVER edit Unity Assets/, ProjectSettings/, or A:\ZomberaTemp\wt-godot-agy.
2. Wrap all real-GPU D3D12 Godot captures with tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1.
3. Keep all .cs files < 500 lines, 0 warnings, 0 errors.
4. Update A:\Zombera\artifacts\godot-factory\claude\state.json and commit cleanly on godot/claude-world-gfx when verified.
5. NON-INTERACTIVE HEADLESS CLI RULE: You are running under claude -p. NEVER launch long commands with run_in_background and end your turn to wait — claude -p exits immediately and kills background jobs! Always execute dotnet build, Capture-GodotQaSuite.ps1, visual checks, and git commit SYNCHRONOUSLY before your final message.$fastVisualNote

ASSIGNED TASK ($TaskId):
$Brief
"@

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($promptPath, $fullPrompt, $utf8NoBom)

$cliArgs = @(
    '-p', '--model', $Model, '--output-format', 'stream-json', '--verbose',
    '--permission-mode', 'bypassPermissions',
    '--add-dir', $worktree, '--add-dir', 'A:\Zombera\artifacts\godot-factory\claude'
)

if ($DryRun) {
    [ordered]@{
        ok = $true; dryRun = $true; readyToDispatch = $true
        claudeExe = $claudeExe; authEmail = $authJson.email; subscription = $authJson.subscriptionType
        worktree = $worktree; fastVisualFrames = $FastVisualFrames; promptPath = $promptPath; streamLog = $outLog; liveHeartbeat = $liveFile
    } | ConvertTo-Json -Compress
    exit 0
}

function Format-LiveHeartbeat([string]$JsonLine, [int]$EventCount) {
    $ts = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $evType = 'raw'
    $detail = ''
    try {
        $obj = $JsonLine | ConvertFrom-Json
        if ($null -ne $obj.type) { $evType = [string]$obj.type }
        if ($null -ne $obj.subtype) { $evType = "$evType/$($obj.subtype)" }
        if ($null -ne $obj.message -and $null -ne $obj.message.content) {
            foreach ($c in @($obj.message.content)) {
                if ($c.type -eq 'tool_use' -and $null -ne $c.name) { $detail = "tool=$($c.name)"; break }
                if ($c.type -eq 'text' -and $null -ne $c.text) { $detail = ([string]$c.text -replace '\s+', ' ').Trim(); break }
            }
        } elseif ($null -ne $obj.result) {
            $detail = ([string]$obj.result -replace '\s+', ' ').Trim()
        }
    } catch {
        $detail = ($JsonLine -replace '\s+', ' ').Trim()
    }
    if ($detail.Length -gt 140) { $detail = $detail.Substring(0, 140) + '...' }
    return "[$ts] task=$TaskId events=$EventCount type=$evType $detail".Trim()
}

$escapedArgs = ($cliArgs | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $claudeExe
$psi.Arguments = $escapedArgs
$psi.WorkingDirectory = $worktree
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = $utf8NoBom
$psi.StandardErrorEncoding = $utf8NoBom

$proc = New-Object System.Diagnostics.Process
$proc.StartInfo = $psi
$outWriter = New-Object System.IO.StreamWriter($outLog, $false, $utf8NoBom)
$outWriter.AutoFlush = $true
$errWriter = New-Object System.IO.StreamWriter($errLog, $false, $utf8NoBom)
$errWriter.AutoFlush = $true
$eventCount = 0

try {
    [IO.File]::WriteAllText($liveFile, "[$( (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') )] task=$TaskId events=0 type=starting model=$Model", $utf8NoBom)
    [void]$proc.Start()
    $proc.StandardInput.Write($fullPrompt)
    $proc.StandardInput.Close()

    $outTask = $proc.StandardOutput.ReadLineAsync()
    $errTask = $proc.StandardError.ReadLineAsync()
    $outDone = $false
    $errDone = $false

    while (-not ($outDone -and $errDone)) {
        $waitList = New-Object System.Collections.Generic.List[System.Threading.Tasks.Task]
        if (-not $outDone) { $waitList.Add($outTask) }
        if (-not $errDone) { $waitList.Add($errTask) }
        if ($waitList.Count -gt 0) { [void][System.Threading.Tasks.Task]::WaitAny($waitList.ToArray(), 250) }

        if (-not $outDone -and $outTask.IsCompleted) {
            $line = $outTask.Result
            if ($null -eq $line) {
                $outDone = $true
            } else {
                $outWriter.WriteLine($line)
                $eventCount++
                [IO.File]::WriteAllText($liveFile, (Format-LiveHeartbeat $line $eventCount), $utf8NoBom)
                $outTask = $proc.StandardOutput.ReadLineAsync()
            }
        }
        if (-not $errDone -and $errTask.IsCompleted) {
            $eLine = $errTask.Result
            if ($null -eq $eLine) {
                $errDone = $true
            } else {
                $errWriter.WriteLine($eLine)
                $errTask = $proc.StandardError.ReadLineAsync()
            }
        }
    }

    $proc.WaitForExit()
    $exit = $proc.ExitCode
    [IO.File]::WriteAllText($liveFile, "[$( (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') )] task=$TaskId events=$eventCount type=exited exitCode=$exit", $utf8NoBom)
} finally {
    $outWriter.Dispose()
    $errWriter.Dispose()
    $proc.Dispose()
}

[ordered]@{
    ok = ($exit -eq 0); exitCode = $exit; taskId = $TaskId; events = $eventCount
    promptPath = $promptPath; streamLog = $outLog; errLog = $errLog; liveHeartbeat = $liveFile
} | ConvertTo-Json -Compress
if ($exit -ne 0) { exit $exit }
