# OrchRecipeLongJobs.ps1 - filesystem-only helpers and runs for the two long Unity recipes.
. (Join-Path $PSScriptRoot 'OrchRecipeLongJobsReport.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeLongJobsSteps.ps1')
function Get-OrchRecipeProjectRoot {
    param([string] $ProjectArtifactRoot)
    if ([string]::IsNullOrWhiteSpace($ProjectArtifactRoot)) { return 'A:\Zombera' }
    return [IO.Path]::GetFullPath($ProjectArtifactRoot).TrimEnd('\')
}
function Read-OrchRecipeBoundedText {
    param([string] $Path, [int64] $MaxBytes = 1048576)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Path))
    $info = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked file is not allowed: $Path" }
    if ($info.Length -gt $MaxBytes) { throw "file is too large: $Path" }
    return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
}
function ConvertFrom-OrchRecipeKeyValueText {
    param([string] $Text)
    $result = [ordered]@{}
    if ([string]::IsNullOrEmpty($Text)) { return $result }
    foreach ($line in ($Text -split "`r?`n")) {
        $trimmed = $line.TrimEnd()
        if ($trimmed -match '^---\s') { break }
        if ($trimmed -match '^\s*#' -or $trimmed.Length -eq 0) { continue }
        $equals = $trimmed.IndexOf('=')
        if ($equals -lt 1) { continue }
        $name = $trimmed.Substring(0, $equals).Trim()
        if ($name.Length -eq 0) { continue }
        $result[$name] = $trimmed.Substring($equals + 1).Trim()
    }
    return $result
}
function Read-OrchRecipeKeyValueFile {
    param([string] $Path, [int64] $MaxBytes = 1048576)
    return (ConvertFrom-OrchRecipeKeyValueText (Read-OrchRecipeBoundedText -Path $Path -MaxBytes $MaxBytes))
}
function ConvertTo-OrchRecipeUtcOrNull {
    param([string] $Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $null }
    try {
        return [DateTime]::Parse($Value.Trim(), [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return $null }
}
function ConvertTo-OrchRecipeIntOrNull {
    param([string] $Value)
    $number = 0
    if ([int]::TryParse([string]$Value, [ref]$number)) { return $number }
    return $null
}
function ConvertTo-OrchRecipeDoubleOrNull {
    param([string] $Value)
    $number = 0.0
    if ([double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return $number }
    return $null
}
function Get-OrchRecipeEditorStartUtc {
    param([string] $ProjectArtifactRoot, [string] $StateRoot)
    $root = Get-OrchRecipeProjectRoot $ProjectArtifactRoot
    if (Test-OrchUnderTestState $StateRoot) {
        $text = Read-OrchRecipeBoundedText (Join-Path $root 'fake-editor-start.txt') 65536
        return (ConvertTo-OrchRecipeUtcOrNull $text)
    }
    try {
        $pattern = '(?i)-projectpath\s+"?A:\\Zombera"?(\s|$)'
        $rows = @(Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" -ErrorAction Stop |
            Where-Object { [string]$_.CommandLine -match $pattern })
        if ($rows.Count -ne 1) { return $null }
        return (Get-OrchRecipeCimCreationUtc ([int]$rows[0].ProcessId))
    } catch { return $null }
}
function Wait-OrchRecipeJobFile {
    param(
        [string] $Path,
        [DateTime] $NotBeforeUtc = [DateTime]::MinValue,
        [int] $TimeoutSeconds = 900,
        [int] $PollMilliseconds = 2000,
        [string] $ExpectedJob = ''
    )
    $deadline = (Get-OrchRecipeUtcNow).AddSeconds([Math]::Max(1, $TimeoutSeconds))
    $last = [ordered]@{}
    $raw = $null
    $started = $null
    while ($true) {
        if ([IO.File]::Exists($Path)) {
            try {
                $state = Read-OrchRecipeJobState $Path
                $last = $state.Data
                $raw = $state.Raw
                $started = $state.StartedUtc
                if (Test-OrchRecipeJobStateDone -State $state -NotBeforeUtc $NotBeforeUtc -ExpectedJob $ExpectedJob) {
                    return [pscustomobject]@{ TimedOut = $false; Data = $last; Raw = $raw; StartedUtc = $started }
                }
            } catch { }
        }
        $remainingMs = [int](($deadline - (Get-OrchRecipeUtcNow)).TotalMilliseconds)
        if ($remainingMs -le 0) { break }
        $sleepMs = [Math]::Min([Math]::Max(100, $PollMilliseconds), $remainingMs)
        Start-Sleep -Milliseconds $sleepMs
    }
    return [pscustomobject]@{ TimedOut = $true; Data = $last; Raw = $raw; StartedUtc = $started }
}
function Copy-OrchRecipeBoundedSnapshot {
    param([string] $Source, [string] $Destination, [int64] $MaxBytes = 1048576)
    if ([IO.File]::Exists($Destination)) { throw "snapshot already exists: $Destination" }
    $bytes = New-Object byte[] 0
    if ([IO.File]::Exists($Source)) {
        Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Source))
        $info = Get-Item -LiteralPath $Source -Force -ErrorAction Stop
        if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked snapshot is not allowed: $Source" }
        if ($info.Length -gt $MaxBytes) { throw "snapshot is too large: $Source" }
        $bytes = [IO.File]::ReadAllBytes($Source)
    }
    $stream = New-Object IO.FileStream($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
}
function Write-OrchRecipeCapturedStreams {
    param([string] $RunDir, [string] $Stdout, [string] $Stderr)
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'stdout.txt') ([string]$Stdout)
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'stderr.txt') ([string]$Stderr)
}
function Write-OrchRecipeMissingArtifacts {
    param([string] $RunDir, [string[]] $Names)
    foreach ($name in @($Names)) {
        $path = Join-Path $RunDir $name
        if (-not [IO.File]::Exists($path)) { Write-OrchRecipeTextArtifact $path '' }
    }
}
function Save-OrchRecipeLongJobResult {
    param(
        $Recipe, [string] $Status, [string] $ErrorCode, $Checks, $GateRecord, $Plan,
        [string] $PlanPath, [string] $PlanHashBefore, [string] $RunDir, $Process,
        $TotalClock, [DateTime] $RunStartUtc, [string] $StdoutPath, [string] $StderrPath,
        [string] $ResultPath, [string] $BlockName, $BlockValue
    )
    $endUtc = Get-OrchRecipeUtcNow
    $TotalClock.Stop()
    $result = New-OrchRecipeResultRecord -Status $Status -ErrorCode $ErrorCode -Checks @($Checks) `
        -Gate $GateRecord -RecipeId $Recipe.id -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $Process -TotalMs ([int]$TotalClock.ElapsedMilliseconds) -ValidationMs 0 `
        -StartUtc $RunStartUtc -EndUtc $endUtc -StdoutPath $StdoutPath -StderrPath $StderrPath `
        -ReportPath $null -ResultPath $ResultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
    if (-not [string]::IsNullOrWhiteSpace($BlockName)) { $result[$BlockName] = $BlockValue }
    $result.planSha256After = Get-OrchRecipeSha256 $PlanPath
    $result.planUnchanged = ($result.planSha256After -ceq $PlanHashBefore)
    Write-OrchRecipeNewTextFile $ResultPath ($result | ConvertTo-Json -Depth 12)
    return [pscustomobject]@{ Result = $result; ExitCode = (Get-OrchRecipeExitCode $Status) }
}
function Get-OrchRecipeDevBuildPre {
    param([string] $RunDir, [string] $ProjectRoot, [string] $StateRoot)
    $jobPath = Join-Path $ProjectRoot 'artifacts\jobs\last-job.txt'
    $buildPath = Join-Path $ProjectRoot 'artifacts\build\last-build.txt'
    $job = Read-OrchRecipeKeyValueFile $jobPath
    $running = ([string]$job['running'] -match '^(?i:true)$')
    $priorPath = Join-Path $RunDir 'last-build-prior.txt'
    $priorExists = [IO.File]::Exists($buildPath)
    Copy-OrchRecipeBoundedSnapshot -Source $buildPath -Destination $priorPath
    $priorMtime = $null
    $prior = [ordered]@{}
    if ($priorExists) {
        $priorItem = Get-Item -LiteralPath $buildPath -Force -ErrorAction Stop
        $priorMtime = $priorItem.LastWriteTimeUtc
        $prior = Read-OrchRecipeKeyValueFile $buildPath
    }
    $editorStart = Get-OrchRecipeEditorStartUtc -ProjectArtifactRoot $ProjectRoot -StateRoot $StateRoot
    $warmUp = $null
    if (-not $priorExists) { $warmUp = $true }
    elseif ($null -ne $editorStart) { $warmUp = ($priorMtime -lt $editorStart) }
    $logPath = Get-OrchRecipeEditorLogPath $ProjectRoot $StateRoot
    $logLength = Get-OrchRecipeFileLength $logPath
    return [pscustomobject]@{
        JobPath = $jobPath; BuildPath = $buildPath; Job = $job; Running = $running
        PriorExists = $priorExists; Prior = $prior; PriorMtime = $priorMtime
        EditorStart = $editorStart; WarmUp = $warmUp; LogPath = $logPath; LogLength = $logLength
    }
}
function Get-OrchRecipeEditorLogPath {
    param([string] $ProjectRoot, [string] $StateRoot)
    if (Test-OrchUnderTestState $StateRoot) { return (Join-Path $ProjectRoot 'Editor.log') }
    return (Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log')
}
function Get-OrchRecipeFileLength {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return [int64]0 }
    Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Path))
    $info = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked log is not allowed: $Path" }
    return [int64]$info.Length
}
function Read-OrchRecipeEditorLogAfterOffset {
    param([string] $Path, [int64] $Offset, [int64] $MaxBytes = 67108864)
    if (-not [IO.File]::Exists($Path)) { return [pscustomobject]@{ Text = ''; Rotated = $false } }
    $length = Get-OrchRecipeFileLength $Path
    $rotated = ($length -lt $Offset)
    if ($rotated) { $Offset = 0 }
    $count = [int]([Math]::Min([Math]::Max([int64]0, $length - $Offset), $MaxBytes))
    if ($count -le 0) { return [pscustomobject]@{ Text = ''; Rotated = $rotated } }
    $bytes = New-Object byte[] $count
    $stream = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        [void]$stream.Seek($Offset, [IO.SeekOrigin]::Begin)
        $read = $stream.Read($bytes, 0, $count)
    } finally { $stream.Dispose() }
    if ($read -le 0) { return [pscustomobject]@{ Text = ''; Rotated = $rotated } }
    if ($read -lt $count) { $bytes = $bytes[0..($read - 1)] }
    return [pscustomobject]@{ Text = [Text.Encoding]::UTF8.GetString($bytes); Rotated = $rotated }
}
function Get-OrchRecipeBuildReport {
    param([string] $BuildPath, [DateTime] $QueueStartUtc, [string] $RunDir)
    $exists = [IO.File]::Exists($BuildPath)
    $fresh = $false
    if ($exists) {
        $item = Get-Item -LiteralPath $BuildPath -Force -ErrorAction Stop
        $fresh = ($item.LastWriteTimeUtc -ge $QueueStartUtc.AddSeconds(-5))
    }
    $data = Read-OrchRecipeKeyValueFile $BuildPath
    Copy-OrchRecipeBoundedSnapshot -Source $BuildPath -Destination (Join-Path $RunDir 'last-build.txt')
    return [pscustomobject]@{ Data = $data; Fresh = $fresh; Exists = $exists }
}
function Write-OrchRecipePipelines {
    param([string] $LogText, [string] $RunDir, [bool] $Rotated)
    $lines = @()
    foreach ($line in ($LogText -split "`r?`n")) { if ($line.StartsWith('Pipeline:')) { $lines += $line } }
    $body = ''
    if ($lines.Count -gt 0) { $body = ($lines -join [Environment]::NewLine) + [Environment]::NewLine }
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editor-log-pipeline.txt') $body
    $enabled = [bool](($lines -join "`n") -match 'Pipeline: Runtime server ENABLED in build')
    return [pscustomobject]@{ Enabled = $enabled; Lines = @($lines); Rotated = $Rotated }
}
function Invoke-OrchRecipeDevBuildRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [int] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, [string] $StateRoot, [string] $ProjectArtifactRoot
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true ''))
    $root = Get-OrchRecipeProjectRoot $ProjectArtifactRoot
    $pre = Get-OrchRecipeDevBuildPre -RunDir $RunDir -ProjectRoot $root -StateRoot $StateRoot
    $artifacts = @('dev-build.json', 'last-build.txt', 'last-job.txt', 'editor-log-pipeline.txt')
    if ($pre.Running) {
        [void]$checks.Add((New-OrchRecipeCheck 'job.running' $false 'last-job.txt says running=true; clear a stale flag with Tools > World > Editor Job Queue - Force Reset'))
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'blocked' -ErrorCode 'job-running' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $null -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'devBuild' -BlockValue $null -Artifacts $artifacts)
    }
    $timeout = Get-OrchRecipeLongJobTimeout -Recipe $Recipe -TestTimeoutSeconds $TestTimeoutSeconds
    $queueStart = Get-OrchRecipeUtcNow
    $queue = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.argv) -WorkingDirectory $RunDir `
        -TimeoutSeconds ([Math]::Min(60, $timeout)) -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $queueText = (Get-OrchRecipeResultText ([string]$queue.Stdout)).Text.Trim()
    if ($queueText -match '^(?i)REFUSED:') {
        [void]$checks.Add((New-OrchRecipeCheck 'queue.refused' $false $queueText))
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'blocked' -ErrorCode 'queue-refused' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $queue -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'devBuild' -BlockValue $null -Artifacts $artifacts `
            -Stdout ([string]$queue.Stdout) -Stderr ([string]$queue.Stderr))
    }
    if (-not (Test-OrchRecipeProcessClean $queue) -or $queueText -notmatch '^(?i)QUEUED development build (\S+)') {
        [void]$checks.Add((New-OrchRecipeCheck 'queue' $false "queue did not return a QUEUED line (exit=$($queue.ExitCode))"))
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'failed' -ErrorCode 'queue-failed' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $queue -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'devBuild' -BlockValue $null -Artifacts $artifacts `
            -Stdout ([string]$queue.Stdout) -Stderr ([string]$queue.Stderr))
    }
    [void]$checks.Add((New-OrchRecipeCheck 'queue' $true 'QUEUED development build'))
    $outcome = Get-OrchRecipeDevBuildOutcome -Pre $pre -Queue $queue -QueueStartUtc $queueStart `
        -Timeout $timeout -RunDir $RunDir
    foreach ($check in @($outcome.Checks)) { [void]$checks.Add($check) }
    Write-OrchRecipeCapturedStreams $RunDir ([string]$queue.Stdout) ([string]$queue.Stderr)
    return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status $outcome.Status -ErrorCode $outcome.ErrorCode `
        -Checks @($checks) -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $queue -TotalClock $TotalClock -RunStartUtc $RunStartUtc `
        -StdoutPath $StdoutPath -StderrPath $StderrPath -ResultPath $ResultPath `
        -BlockName 'devBuild' -BlockValue $outcome.DevBuild)
}
function Get-OrchRecipeNewestPlaytestRun {
    param([string] $ProjectRoot)
    $playRoot = Join-Path $ProjectRoot 'artifacts\playtest'
    if (-not [IO.Directory]::Exists($playRoot)) { return $null }
    $candidates = 0
    foreach ($dir in @([IO.Directory]::GetDirectories($playRoot) | Sort-Object -Descending)) {
        $runPath = Join-Path $dir 'run.json'
        if (-not [IO.File]::Exists($runPath)) { continue }
        $candidates++
        if ($candidates -gt 10) { break }
        $candidate = Read-OrchRecipePlaytestRun $dir
        if ($null -ne $candidate) { return $candidate }
    }
    return $null
}
function Get-OrchRecipeMainThreadCounter {
    param($Document)
    if ($null -eq $Document -or $null -eq $Document.PSObject.Properties['counters']) { return $null }
    foreach ($counter in @($Document.counters)) {
        if ([string]$counter.key -ceq 'mainThreadMs') { return $counter }
    }
    return $null
}
function Invoke-OrchRecipePlaytestBaselineRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [int] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, [string] $StateRoot,
        [string] $ProjectArtifactRoot, [string] $TestExecutorPath
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true ''))
    $root = Get-OrchRecipeProjectRoot $ProjectArtifactRoot
    $jobPath = Join-Path $root 'artifacts\jobs\last-job.txt'
    $jobPre = Read-OrchRecipeKeyValueFile $jobPath
    if ([string]$jobPre['running'] -match '^(?i:true)$') {
        [void]$checks.Add((New-OrchRecipeCheck 'job.running' $false 'last-job.txt says running=true; clear a stale flag with Tools > World > Editor Job Queue - Force Reset'))
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'blocked' -ErrorCode 'job-running' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $null -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'playtest' -BlockValue $null `
            -Artifacts @('playtest.json', 'run.json', 'last-job.txt', 'wait-playtest.txt'))
    }
    $timeout = Get-OrchRecipeLongJobTimeout -Recipe $Recipe -TestTimeoutSeconds $TestTimeoutSeconds
    $sceneStage = Get-OrchRecipePlaytestScene -Recipe $Recipe -Exe $Exe -RunDir $RunDir `
        -Timeout $timeout -TestIdentity $TestIdentity
    $stdout = $sceneStage.Stdout; $stderr = $sceneStage.Stderr
    [void]$checks.Add((New-OrchRecipeCheck 'scene.boot' $sceneStage.Ok "scene=$($sceneStage.Name)"))
    if (-not $sceneStage.Ok) {
        Copy-OrchRecipeBoundedSnapshot -Source $jobPath -Destination (Join-Path $RunDir 'last-job.txt')
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'failed' -ErrorCode 'scene-not-boot' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $sceneStage.Process -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'playtest' -BlockValue $null `
            -Artifacts @('playtest.json') -EmptyArtifacts @('run.json', 'wait-playtest.txt') `
            -Stdout $stdout -Stderr $stderr)
    }
    $prior = Get-OrchRecipeNewestPlaytestRun $root
    $armStart = Get-OrchRecipeUtcNow
    $arm = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.argv) -WorkingDirectory $RunDir `
        -TimeoutSeconds ([Math]::Min(60, $timeout)) -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $stdout += [string]$arm.Stdout; $stderr += [string]$arm.Stderr
    $armDetail = "exit=$($arm.ExitCode) timedOut=$($arm.TimedOut); a dropped CLI connection is expected when play mode starts"
    [void]$checks.Add((New-OrchRecipeCheck 'playtest.arm' $true $armDetail))
    $wait = Wait-OrchRecipeJobFile -Path $jobPath -NotBeforeUtc $armStart -TimeoutSeconds $timeout -PollMilliseconds 2000
    Copy-OrchRecipeBoundedSnapshot -Source $jobPath -Destination (Join-Path $RunDir 'last-job.txt')
    if ($wait.TimedOut) {
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'timed-out' -ErrorCode 'timeout' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $arm -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'playtest' -BlockValue $null `
            -Artifacts @('playtest.json') -EmptyArtifacts @('run.json', 'wait-playtest.txt') `
            -Stdout $stdout -Stderr $stderr)
    }
    $jobOk = ([string]$wait.Data['ok'] -match '^(?i:true)$')
    [void]$checks.Add((New-OrchRecipeCheck 'job.ok' $jobOk $(if ($jobOk) { '' } else { 'last-job.txt did not report ok=true' })))
    $runIdInfo = Get-OrchRecipePlaytestRunId ([string]$wait.Raw)
    $runId = $runIdInfo.Value
    [void]$checks.Add((New-OrchRecipeCheck 'playtest.run-id' $runIdInfo.Ok $(if ($runIdInfo.Ok) { $runId } else { 'no valid runId in last-job.txt' })))
    if (-not $jobOk -or -not $runIdInfo.Ok) {
        $code = if (-not $jobOk) { 'job-not-ok' } else { 'no-run-id' }
        return (Save-OrchRecipeLongJobEarlyExit -Recipe $Recipe -Status 'failed' -ErrorCode $code -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $arm -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'playtest' -BlockValue $null `
            -Artifacts @('playtest.json') -EmptyArtifacts @('run.json', 'wait-playtest.txt') `
            -Stdout $stdout -Stderr $stderr)
    }
    $outcome = Get-OrchRecipePlaytestOutcome -Recipe $Recipe -Exe $Exe -RunDir $RunDir -Root $root -RunId $runId `
        -StateRoot $StateRoot -TestIdentity $TestIdentity -Prior $prior -Stdout $stdout -Stderr $stderr
    foreach ($check in @($outcome.Checks)) { [void]$checks.Add($check) }
    Write-OrchRecipeCapturedStreams $RunDir $outcome.Stdout $outcome.Stderr
    return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status $outcome.Status -ErrorCode $outcome.ErrorCode `
        -Checks @($checks) -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $outcome.Process -TotalClock $TotalClock -RunStartUtc $RunStartUtc `
        -StdoutPath $StdoutPath -StderrPath $StderrPath -ResultPath $ResultPath `
        -BlockName 'playtest' -BlockValue $outcome.Playtest)
}
