# OrchFleetStart.ps1 - build a worker's stdin header and start the bridge.
# Windows PowerShell 5.1 only. The bridge is always started with -Address and -LabRoot.

if (-not (Test-Path function:Get-OrchFleetAreaDigestPath)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Get-OrchFleetRecentDigests)) { . (Join-Path $PSScriptRoot 'OrchDigest.ps1') }
if (-not (Test-Path function:Get-OrchAgentRosterText)) { . (Join-Path $PSScriptRoot 'OrchAgents.ps1') }

function Get-OrchFleetWorkerHeader {
    param([string] $Root, [string] $Area, [string] $Lab, [string] $TaskFile)
    $lines = @(
        '# orch fleet worker header',
        "area: $Area",
        "lab: $Lab",
        "area file: $(Get-OrchFleetAreaDigestPath $Root $Area)",
        'ownership globs:'
    )
    $globs = @(Get-OrchAreaGlobs $Root $Area)
    if ($globs.Count -eq 0) { $lines += '- (none)' } else { foreach ($g in $globs) { $lines += "- $g" } }
    if (Test-Path function:Get-OrchAgentRosterText) {
        $thread = ''
        if (Test-Path function:Read-OrchAgentRoster) {
            try { $thread = [string](Read-OrchAgentRoster -Root $Root).thread } catch { $thread = '' }
        }
        $rosterArgs = @{ Root = $Root; Address = $Area }
        if (-not [string]::IsNullOrWhiteSpace($thread)) { $rosterArgs['Thread'] = $thread }
        $rosterText = [string](Get-OrchAgentRosterText @rosterArgs)
        if (-not [string]::IsNullOrWhiteSpace($rosterText)) {
            $lines += ''
            $lines += @($rosterText.TrimEnd() -split "`r?`n")
            $lines += ''
        }
    }
    $lines += 'recent digest messages (last 3):'
    $digests = @(Get-OrchFleetRecentDigests $Root $Area 3)
    if ($digests.Count -eq 0) { $lines += '(none)' }
    else {
        foreach ($item in $digests) {
            $m = $item.Message
            $lines += "[$($m.id)] from=$($m.from) utc=$($m.utc)"
            $body = ([string]$m.text).Trim()
            if ($body.Length -gt 1200) { $body = $body.Substring(0, 1200) + '...' }
            $lines += $body
            $lines += ''
        }
    }
    $lines += '# Task brief'
    if ([IO.File]::Exists($TaskFile)) { $lines += [IO.File]::ReadAllText($TaskFile, [Text.Encoding]::UTF8) }
    return (($lines -join "`r`n") + "`r`n")
}

function Start-OrchFleetRun {
    param([string] $Root, $Job, [string] $Lab)
    $runDir = Join-Path (Get-OrchFleetDir $Root) 'runs'
    if (-not [IO.Directory]::Exists($runDir)) { $null = [IO.Directory]::CreateDirectory($runDir) }
    $header = Get-OrchFleetWorkerHeader $Root ([string]$Job.area) $Lab ([string]$Job.taskFile)
    $headerPath = Join-Path $runDir ([string]$Job.id + '-task.md')
    Write-OrchTextAtomic -Path $headerPath -Text $header
    $null = Consume-OrchFleetDigestInbox $Root ([string]$Job.area)
    $outPath = Join-Path $runDir ([string]$Job.id + '.out.txt')
    $errPath = Join-Path $runDir ([string]$Job.id + '.err.txt')
    foreach ($p in @($outPath, $errPath)) { try { if ([IO.File]::Exists($p)) { [IO.File]::Delete($p) } } catch { } }
    $kind = [string]$Job.kind
    if ([string]::IsNullOrWhiteSpace($kind)) { $kind = 'deepseek' }
    $jobTimeout = [int](Read-OrchFleetConfig $Root).jobTimeoutSec
    if ($kind -eq 'ollama') {
        $model = [string]$Job.model
        if ([string]::IsNullOrWhiteSpace($model)) { throw 'fleet: ollama job has no model' }
        $promptFile = [string]$Job.promptFile
        if ([string]::IsNullOrWhiteSpace($promptFile)) { $promptFile = [string]$Job.taskFile }
        $resultFile = Join-Path $runDir ([string]$Job.id + '.result.json')
        $worker = Join-Path $PSScriptRoot 'OrchOllamaWorker.ps1'
        $timeout = 900
        if ($jobTimeout -gt 0) { $timeout = $jobTimeout }
        $maxQueue = 0
        if ($null -ne $Job.PSObject.Properties['maxQueueMs']) { $maxQueue = [int]$Job.maxQueueMs }
        $backend = ''
        if ($null -ne $Job.PSObject.Properties['backend']) { $backend = [string]$Job.backend }
        $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $worker,
            '-Model', $model, '-PromptFile', $promptFile, '-ResultFile', $resultFile,
            '-Root', $Root, '-JobId', [string]$Job.id, '-TimeoutSec', [string]$timeout,
            '-MaxQueueMs', [string]$maxQueue)
        if (-not [string]::IsNullOrWhiteSpace($backend)) { $hostArgs += @('-Backend', $backend) }
        $quoted = ($hostArgs | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
        $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $quoted -WorkingDirectory $Lab -PassThru -WindowStyle Hidden -RedirectStandardOutput $outPath -RedirectStandardError $errPath
        if ($null -eq $p -or [int]$p.Id -le 0) { throw 'fleet: the ollama worker did not start' }
        return [pscustomobject]@{
            pid = [int]$p.Id; headerPath = $headerPath; stdoutPath = $outPath; stderrPath = $errPath
            runDir = ''; startedUtc = (Get-OrchUtc); resultFile = $resultFile
        }
    }
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge,
        '-TaskFile', $headerPath, '-Address', [string]$Job.area, '-StateRoot', $Root,
        '-LabRoot', $Lab, '-WorkDir', $Lab, '-ResultJson', '-MaxFinalChars', '600')
    if (@($Job.needs) -contains 'blender') { $hostArgs += '-AllowBlender' }
    if ($jobTimeout -gt 0) { $hostArgs += @('-TimeoutSec', [string]$jobTimeout) }
    $dsh = $env:ORCH_FLEET_DSH_ENTRY
    if (-not [string]::IsNullOrWhiteSpace($dsh)) { $hostArgs += @('-DshEntry', $dsh) }
    $quoted = ($hostArgs | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $quoted -WorkingDirectory $Lab -PassThru -WindowStyle Hidden -RedirectStandardOutput $outPath -RedirectStandardError $errPath
    if ($null -eq $p -or [int]$p.Id -le 0) { throw 'fleet: the bridge process did not start' }
    return [pscustomobject]@{
        pid = [int]$p.Id; headerPath = $headerPath; stdoutPath = $outPath; stderrPath = $errPath
        runDir = ''; startedUtc = (Get-OrchUtc)
    }
}

function Get-OrchFleetBridgeRecord {
    param([string] $StdoutPath)
    if ([string]::IsNullOrWhiteSpace($StdoutPath) -or -not [IO.File]::Exists($StdoutPath)) { return $null }
    $last = ''
    $stream = $null
    try {
        # Start-Process keeps the redirect open for the life of the bridge; a plain
        # [IO.File]::ReadLines opens with FileShare.Read and fails while it is writing.
        $stream = New-Object IO.FileStream($StdoutPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $reader = New-Object IO.StreamReader($stream)
        try {
            while ($null -ne ($line = $reader.ReadLine())) {
                if ($line.Trim().StartsWith('{')) { $last = $line }
            }
        } finally { $reader.Dispose() }
    } catch { return $null }
    finally { if ($null -ne $stream) { try { $stream.Dispose() } catch { } } }
    if ([string]::IsNullOrWhiteSpace($last)) { return $null }
    try { return (ConvertFrom-Json -InputObject $last -ErrorAction Stop) } catch { return $null }
}
