# OrchRecipeLongJobsSteps.ps1 - small steps shared by the two long-run recipes.

function Get-OrchRecipeLongJobTimeout {
    param($Recipe, [int] $TestTimeoutSeconds)
    if ($TestTimeoutSeconds -gt 0) { return $TestTimeoutSeconds }
    return [int]$Recipe.limits.timeoutSeconds
}

function Test-OrchRecipeProcessClean {
    param($Process)
    if ($null -eq $Process) { return $false }
    return [bool]($Process.Started -and -not $Process.TimedOut -and
        -not $Process.StdoutOverflow -and -not $Process.StderrOverflow -and
        $null -ne $Process.ExitCode -and [int]$Process.ExitCode -eq 0)
}

function Read-OrchRecipeJobState {
    param([string] $Path)
    $raw = Read-OrchRecipeBoundedText $Path 1048576
    $data = ConvertFrom-OrchRecipeKeyValueText $raw
    return [pscustomobject]@{
        Raw = $raw; Data = $data
        Running = ([string]$data['running'] -match '^(?i:true)$')
        StartedUtc = ConvertTo-OrchRecipeUtcOrNull ([string]$data['startedUtc'])
    }
}

function Test-OrchRecipeJobStateDone {
    param($State, [DateTime] $NotBeforeUtc, [string] $ExpectedJob)
    if (-not [string]::IsNullOrWhiteSpace($ExpectedJob) -and [string]$State.Data['job'] -ine $ExpectedJob) { return $false }
    if ($State.Running) { return $false }
    if ($NotBeforeUtc -eq [DateTime]::MinValue) { return $true }
    if ($null -eq $State.StartedUtc) { return $false }
    return ($State.StartedUtc -ge $NotBeforeUtc.AddSeconds(-5))
}

function Get-OrchRecipeRunArmedUtc {
    param($Document)
    if ($null -eq $Document) { return $null }
    if ($null -eq $Document.PSObject.Properties['timestamps']) { return $null }
    if ($null -eq $Document.timestamps.PSObject.Properties['armedUtc']) { return $null }
    return (ConvertTo-OrchRecipeUtcOrNull ([string]$Document.timestamps.armedUtc))
}

function Read-OrchRecipePlaytestRun {
    param([string] $Dir)
    $runPath = Join-Path $Dir 'run.json'
    if (-not [IO.File]::Exists($runPath)) { return $null }
    try {
        $item = Get-Item -LiteralPath $runPath -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $null }
        $text = Read-OrchRecipeBoundedText $runPath 8388608
        if ([string]::IsNullOrWhiteSpace($text)) { return $null }
        $doc = $text | ConvertFrom-Json
        return [pscustomobject]@{
            Path = $runPath; ModifiedUtc = $item.LastWriteTimeUtc
            ArmedUtc = Get-OrchRecipeRunArmedUtc $doc
        }
    } catch { return $null }
}

function Get-OrchRecipePlaytestScene {
    param($Recipe, [string] $Exe, [string] $RunDir, [int] $Timeout, [string] $TestIdentity)
    $project = 'A:\Zombera'
    $scene = Invoke-OrchRecipeProcess -Exe $Exe `
        -Arguments @('command', 'eval', 'return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;', '--project-path', $project) `
        -WorkingDirectory $RunDir -TimeoutSeconds ([Math]::Min(60, $Timeout)) `
        -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $name = (Get-OrchRecipeResultText ([string]$scene.Stdout)).Text.Trim()
    $ok = (Test-OrchRecipeProcessClean $scene) -and ($name -ceq 'Boot')
    return [pscustomobject]@{
        Process = $scene; Name = $name; Ok = $ok
        Stdout = [string]$scene.Stdout; Stderr = [string]$scene.Stderr
    }
}

function Get-OrchRecipePlaytestRunId {
    param([string] $Raw)
    $runId = ''
    if ($Raw -match 'runId=(\S+)') { $runId = [string]$Matches[1] }
    return [pscustomobject]@{ Value = $runId; Ok = ($runId -match '^[0-9A-Za-z_.-]{1,80}$') }
}

function Get-OrchRecipeDevBuildErrorDelta {
    param($Report, $Pre)
    $total = ConvertTo-OrchRecipeIntOrNull ([string]$Report.Data['totalErrors'])
    $previous = ConvertTo-OrchRecipeIntOrNull ([string]$Pre.Prior['totalErrors'])
    $delta = $null
    if ($null -ne $total -and $null -ne $previous) { $delta = [int]($total - $previous) }
    $ok = ($null -eq $previous -or ($null -ne $delta -and $delta -le 0))
    return [pscustomobject]@{ Total = $total; Previous = $previous; Delta = $delta; Ok = $ok }
}

function Save-OrchRecipeLongJobEarlyExit {
    param(
        $Recipe, [string] $Status, [string] $ErrorCode, $Checks, $GateRecord, $Plan,
        [string] $PlanPath, [string] $PlanHashBefore, [string] $RunDir, $Process,
        $TotalClock, [DateTime] $RunStartUtc, [string] $StdoutPath, [string] $StderrPath,
        [string] $ResultPath, [string] $BlockName, $BlockValue,
        [string[]] $Artifacts = @(), [string[]] $EmptyArtifacts = @(),
        [string] $Stdout = '', [string] $Stderr = ''
    )
    Write-OrchRecipeCapturedStreams $RunDir $Stdout $Stderr
    foreach ($name in @($EmptyArtifacts)) {
        Write-OrchRecipeTextArtifact (Join-Path $RunDir $name) ''
    }
    Write-OrchRecipeMissingArtifacts $RunDir $Artifacts
    return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status $Status -ErrorCode $ErrorCode -Checks @($Checks) `
        -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
        -Process $Process -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
        -StderrPath $StderrPath -ResultPath $ResultPath -BlockName $BlockName -BlockValue $BlockValue)
}

function Get-OrchRecipeDevBuildStatus {
    param($Wait, [bool] $JobOk, $Report, [string] $BuildResult, $Pipeline, [bool] $ErrorsOk)
    if ($Wait.TimedOut) { return @('timed-out', 'timeout') }
    if (-not $JobOk) { return @('failed', 'job-not-ok') }
    if (-not $Report.Fresh) { return @('failed', 'build-report-stale') }
    if ($BuildResult -ne 'Succeeded') { return @('failed', 'build-failed') }
    if (-not $Pipeline.Enabled) { return @('failed', 'pipeline-server-missing') }
    if (-not $ErrorsOk) { return @('failed', 'errors-increased') }
    return @('passed', '')
}

function Get-OrchRecipeDevBuildOutcome {
    param($Pre, $Queue, [DateTime] $QueueStartUtc, [int] $Timeout, [string] $RunDir)
    $checks = New-Object System.Collections.ArrayList
    $wait = Wait-OrchRecipeJobFile -Path $Pre.JobPath -NotBeforeUtc $QueueStartUtc -TimeoutSeconds $Timeout `
        -PollMilliseconds 2000 -ExpectedJob 'build: development player'
    Copy-OrchRecipeBoundedSnapshot -Source $Pre.JobPath -Destination (Join-Path $RunDir 'last-job.txt')
    $report = Get-OrchRecipeBuildReport -BuildPath $Pre.BuildPath -QueueStartUtc $QueueStartUtc -RunDir $RunDir
    $jobOk = ([string]$wait.Data['ok'] -match '^(?i:true)$')
    [void]$checks.Add((New-OrchRecipeCheck 'job.ok' $jobOk $(if ($jobOk) { '' } else { 'last-job.txt did not report ok=true' })))
    $logRead = Read-OrchRecipeEditorLogAfterOffset -Path $Pre.LogPath -Offset $Pre.LogLength
    $pipeline = Write-OrchRecipePipelines -LogText $logRead.Text -RunDir $RunDir -Rotated $logRead.Rotated
    $buildResult = [string]$report.Data['result']
    $errors = Get-OrchRecipeDevBuildErrorDelta -Report $report -Pre $Pre
    $totalErrors = $errors.Total
    $previousErrors = $errors.Previous
    $delta = $errors.Delta
    $errorsOk = $errors.Ok
    [void]$checks.Add((New-OrchRecipeCheck 'build.report' ([bool]$report.Fresh) $(if ($report.Fresh) { '' } else { 'last-build.txt is missing or stale' })))
    [void]$checks.Add((New-OrchRecipeCheck 'build.result' ($buildResult -eq 'Succeeded') "result=$buildResult"))
    [void]$checks.Add((New-OrchRecipeCheck 'build.pipeline-server' $pipeline.Enabled $(if ($pipeline.Enabled) { '' } else { 'Pipeline: Runtime server ENABLED in build was not found' })))
    $errorsDetail = if ($null -eq $previousErrors) { 'no previous build; baseline only' } else { "previous=$previousErrors errors=$totalErrors delta=$delta" }
    [void]$checks.Add((New-OrchRecipeCheck 'build.errors-vs-previous' $errorsOk $errorsDetail))
    if ($logRead.Rotated) { [void]$checks.Add((New-OrchRecipeCheck 'editor-log.rotated' $true 'editor-log-rotated; the editor log shrank and was read from the start')) }
    $status = Get-OrchRecipeDevBuildStatus -Wait $wait -JobOk $jobOk -Report $report -BuildResult $buildResult `
        -Pipeline $pipeline -ErrorsOk $errorsOk
    $buildSeconds = ConvertTo-OrchRecipeDoubleOrNull ([string]$report.Data['buildSeconds'])
    $totalSize = ConvertTo-OrchRecipeDoubleOrNull ([string]$report.Data['totalSizeMB'])
    $devBuild = [ordered]@{
        buildId = [string]$report.Data['buildId']; result = $buildResult
        buildSeconds = $buildSeconds; totalSizeMB = $totalSize
        totalErrors = $totalErrors; previousTotalErrors = $previousErrors; errorsDelta = $delta
        warmUp = $Pre.WarmUp
        editorStartUtc = $(if ($null -ne $Pre.EditorStart) { Format-OrchRecipeUtc $Pre.EditorStart } else { $null })
        pipelineServerEnabled = [bool]$pipeline.Enabled
    }
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'dev-build.json') ($devBuild | ConvertTo-Json -Depth 8)
    return [pscustomobject]@{
        Checks = @($checks); Status = [string]$status[0]; ErrorCode = [string]$status[1]; DevBuild = $devBuild
    }
}

function Get-OrchRecipePlaytestDiscard {
    param($Prior, $EditorStart)
    if ($null -eq $Prior) { return $true }
    if ($null -eq $EditorStart -or $null -eq $Prior.ArmedUtc) { return $null }
    return ($Prior.ArmedUtc -lt $EditorStart)
}

function Get-OrchRecipePlaytestWaitExe {
    param([string] $Exe, [string] $StateRoot)
    if (Test-OrchUnderTestState $StateRoot) { return $Exe }
    return (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe')
}

function Get-OrchRecipePlaytestStatus {
    param([bool] $WaitOk, $Fields)
    if (-not $WaitOk) { return @('failed', 'wait-incomplete') }
    if (-not $Fields.Ok) { return @('failed', 'run-missing') }
    if (-not $Fields.OutcomeOk) { return @('failed', 'outcome') }
    return @('passed', '')
}

function Get-OrchRecipePlaytestOutcome {
    param(
        $Recipe, [string] $Exe, [string] $RunDir, [string] $Root, [string] $RunId,
        [string] $StateRoot, [string] $TestIdentity, $Prior, [string] $Stdout, [string] $Stderr
    )
    $checks = New-Object System.Collections.ArrayList
    $waitExe = Get-OrchRecipePlaytestWaitExe -Exe $Exe -StateRoot $StateRoot
    $waitArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'A:\Zombera\scripts\Wait-PlayTestRun.ps1',
        '-RunId', $RunId, '-TimeoutSeconds', '420')
    $waitProcess = Invoke-OrchRecipeProcess -Exe $waitExe -Arguments $waitArgs -WorkingDirectory $RunDir `
        -TimeoutSeconds 480 -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $stdout = $Stdout + [string]$waitProcess.Stdout
    $stderr = $Stderr + [string]$waitProcess.Stderr
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'wait-playtest.txt') ([string]$waitProcess.Stdout + [string]$waitProcess.Stderr)
    $runPath = Join-Path (Join-Path $Root 'artifacts\playtest') (Join-Path $RunId 'run.json')
    Copy-OrchRecipeBoundedSnapshot -Source $runPath -Destination (Join-Path $RunDir 'run.json') -MaxBytes 8388608
    $doc = $null
    try {
        $text = Read-OrchRecipeBoundedText $runPath 8388608
        if (-not [string]::IsNullOrWhiteSpace($text)) { $doc = $text | ConvertFrom-Json }
    } catch { }
    $waitOk = Test-OrchRecipeProcessClean $waitProcess
    [void]$checks.Add((New-OrchRecipeCheck 'playtest.wait' $waitOk "exit=$($waitProcess.ExitCode)"))
    $fields = Get-OrchRecipePlaytestFields $doc
    if ($fields.Ok) {
        [void]$checks.Add((New-OrchRecipeCheck 'playtest.outcome' $fields.OutcomeOk "outcome=$($fields.Outcome)"))
        [void]$checks.Add((New-OrchRecipeCheck 'playtest.run-json' $true ''))
    } else {
        [void]$checks.Add((New-OrchRecipeCheck 'playtest.run-json' $false 'run.json is missing or unreadable'))
    }
    $editorStart = Get-OrchRecipeEditorStartUtc -ProjectArtifactRoot $Root -StateRoot $StateRoot
    $discard = Get-OrchRecipePlaytestDiscard -Prior $Prior -EditorStart $editorStart
    $playtest = [ordered]@{
        runId = $RunId; outcome = $fields.Outcome; joinedMs = $fields.JoinedMs; fpsMedian = $fields.FpsMedian
        mainThreadMsP50 = $fields.MainThreadMsP50; mainThreadMsMean = $fields.MainThreadMsMean
        settleSeconds = $fields.SettleSeconds; settleFrames = $fields.SettleFrames; discard = $discard
        editorStartUtc = $(if ($null -ne $editorStart) { Format-OrchRecipeUtc $editorStart } else { $null })
    }
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'playtest.json') ($playtest | ConvertTo-Json -Depth 8)
    $status = Get-OrchRecipePlaytestStatus -WaitOk $waitOk -Fields $fields
    return [pscustomobject]@{
        Checks = @($checks); Status = [string]$status[0]; ErrorCode = [string]$status[1]
        Playtest = $playtest; Process = $waitProcess; Stdout = $stdout; Stderr = $stderr
    }
}
