# OrchRecipeRun.ps1 - one run: immutable plan, strict gate, bounded process, semantic validation,
# private evidence and a truthful result record. No retry, no booking mutation.

. (Join-Path $PSScriptRoot 'OrchRecipeOps.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeLongJobs.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeOfflineLab.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipePlayerDrive.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeImageDiff.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeRecompile.ps1')

# Plan resolves FBX input for every blender recipe before the plan exists. Only fbx-audit takes
# an FBX directory; the ping must not be forced to name one. The original resolver is retained.
$script:OrchRecipeFbxInputBase = ${function:Resolve-OrchRecipeFbxInput}
function Resolve-OrchRecipeFbxInput {
    param([string] $InputDir, [string] $LabRoot, [int] $MaxFiles = 200)
    $current = $script:OrchRecipeLastResolved
    if ([string]::IsNullOrWhiteSpace($InputDir) -and $null -ne $current -and
        [string]$current.kind -eq 'blender' -and [string]$current.operation -ne 'fbx-audit') {
        return $null
    }
    if ($null -eq $script:OrchRecipeFbxInputBase) { throw 'FBX input resolver is not loaded' }
    return (& $script:OrchRecipeFbxInputBase -InputDir $InputDir -LabRoot $LabRoot -MaxFiles $MaxFiles)
}

function Write-OrchRecipeNewTextFile {
    param([string] $Path, [string] $Text)
    $enc = New-Object System.Text.UTF8Encoding($false)
    $bytes = $enc.GetBytes($Text)
    $fs = New-Object IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) }
    finally { $fs.Dispose() }
}

function Get-OrchRecipeSha256 {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [IO.File]::ReadAllBytes($Path)
        return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Get-OrchRecipeAdapterPath {
    $repo = Get-OrchRecipeRepoRoot
    return (Join-Path $repo 'scripts\blender\OrchRecipeBlenderAudit.py')
}

function Get-OrchRecipeExitCode {
    param([string] $Status)
    switch ($Status) {
        'passed' { return 0 }
        'planned' { return 0 }
        'blocked' { return 6 }
        'timed-out' { return 124 }
        default { return 1 }
    }
}

function Invoke-OrchRecipeValidation {
    param(
        $Recipe, [string] $Stdout, [int] $ExpectedCount, [int] $ExpectedFaces,
        [string[]] $InputNames, [DateTime] $RunStartUtc, [string] $ReportPath,
        [string] $RunDir, $Plan
    )
    switch ([string]$Recipe.validation) {
        'unity.version' { return (Test-OrchRecipeUnityVersion $Stdout) }
        'unity.harness-status' { return (Test-OrchRecipeHarnessStatus $Stdout) }
        'unity.harness-selfcheck' { return (Test-OrchRecipeHarnessSelfcheck $Stdout) }
        'blender.fbx-audit' {
            return (Read-OrchRecipeBlenderReport -Path $ReportPath -ExpectedCount $ExpectedCount `
                -ExpectedFaces $ExpectedFaces -InputNames $InputNames -RunStartUtc $RunStartUtc)
        }
        'unity.status' { return (Test-OrchRecipeUnityStatus $Stdout) }
        'unity.eval-ping' { return (Test-OrchRecipeEvalPing $Stdout) }
        'unity.editor-state' { return (Test-OrchRecipeEditorState $Stdout) }
        'unity.compile-check' { return (Test-OrchRecipeCompileCheck $Stdout) }
        'unity.console-delta' { return (Test-OrchRecipeConsoleDelta -Stdout $Stdout -RunDir $RunDir) }
        'unity.screenshot-camera' { return (Test-OrchRecipeScreenshot -Stdout $Stdout -Plan $Plan) }
        'unity.screenshot-sceneview' { return (Test-OrchRecipeScreenshot -Stdout $Stdout -Plan $Plan) }
        'blender.startup-ping' { return (Test-OrchRecipeBlenderPing $Stdout) }
        default { throw "unsupported validation: $($Recipe.validation)" }
    }
}

function Backup-OrchRecipeProjectOutput {
    param($Recipe, [string] $ProjectRoot, [string] $RunDir, [DateTime] $RunStartUtc)
    if (@($Recipe.projectOutputs).Count -eq 0) { return $null }
    $output = Resolve-OrchRecipeProjectOutput -Recipe $Recipe -ProjectRoot $ProjectRoot `
        -RunStartUtc $RunStartUtc -RequireFresh $false
    if (-not $output.Exists) {
        return [ordered]@{ path = [string]$output.Path; existed = $false; backup = $null; sha256 = $null; mtimeUtc = $null; size = 0 }
    }
    $backup = Copy-OrchRecipeProjectOutputSnapshot -Source $output.Path -RunDir $RunDir -Name 'selfcheck-prior.txt'
    return [ordered]@{
        path = [string]$output.Path; existed = $true; backup = $backup
        sha256 = (Get-OrchRecipeSha256 $backup); mtimeUtc = $output.LastWriteUtc; size = [long]$output.Size
    }
}

function New-OrchRecipeResultRecord {
    param(
        [string] $Status, [string] $ErrorCode, $Checks, $Gate, [string] $RecipeId,
        $Plan, [string] $PlanPath, [string] $PlanHashBefore, [string] $RunDir,
        $Process, [int] $TotalMs, [int] $ValidationMs, [DateTime] $StartUtc,
        [DateTime] $EndUtc, $StdoutPath, $StderrPath,
        $ReportPath, [string] $ResultPath, [bool] $InputStable, $ProjectOutput, $ProjectOutputBackup
    )
    $processExit = $null; $timedOut = $false; $processMs = 0
    if ($null -ne $Process) {
        $processExit = $Process.ExitCode
        $timedOut = [bool]$Process.TimedOut
        $processMs = [int]$Process.ProcessDurationMs
    }
    $streamsPath = $null
    if ($null -ne $StdoutPath) { $streamsPath = Join-Path $RunDir 'streams.json' }
    $stopRecord = $null
    if ($null -ne $Process) { $stopRecord = $Process.Stop }
    return [ordered]@{
        schema = 'orch.recipe.result/1'
        status = $Status
        recipe = $RecipeId
        errorCode = $ErrorCode
        processExit = $processExit
        timedOut = $timedOut
        startUtc = (Format-OrchRecipeUtc $StartUtc)
        endUtc = (Format-OrchRecipeUtc $EndUtc)
        durationMs = [int]$TotalMs
        processDurationMs = $processMs
        validationDurationMs = [int]$ValidationMs
        checks = @($Checks)
        gate = $Gate
        artifacts = [ordered]@{
            runDir = $RunDir
            plan = $PlanPath
            result = $ResultPath
            stdout = $StdoutPath
            stderr = $StderrPath
            streams = $streamsPath
            report = $ReportPath
        }
        planSha256Before = $PlanHashBefore
        planSha256After = $null
        planUnchanged = $false
        inputStable = [bool]$InputStable
        projectOutput = $ProjectOutput
        projectOutputBackup = $ProjectOutputBackup
        stop = $stopRecord
        limitations = @($Plan.notes)
    }
}

function Invoke-OrchRecipeRun {
    param(
        $Catalog, $Recipe, $Parameters, [string] $LabRoot, [string] $StateRoot,
        [string] $Slot, [string] $TestExecutorPath, [int] $TestTimeoutSeconds,
        [string] $TestIdentity, [string] $ProjectArtifactRoot,
        [string] $TestEditorLogPath, [double] $PollIntervalSeconds = 2
    )
    $runStartUtc = Get-OrchRecipeUtcNow
    $totalClock = [Diagnostics.Stopwatch]::StartNew()
    $run = New-OrchRecipeRunDirectory $LabRoot
    $runDir = $run.RunDir
    $planPath = Join-Path $runDir 'plan.json'
    $resultPath = Join-Path $runDir 'result.json'
    $stdoutPath = Join-Path $runDir 'stdout.txt'
    $stderrPath = Join-Path $runDir 'stderr.txt'
    $isTool = ([string]$Recipe.kind -eq 'tool')
    $isMulti = ([string]$Recipe.operation -eq 'editmode-tests')
    $isRecompile = ([string]$Recipe.operation -eq 'recompile')
    $isDevBuild = ([string]$Recipe.operation -eq 'dev-build')
    $isPlaytest = ([string]$Recipe.operation -eq 'playtest-baseline')
    $isOfflineLab = ([string]$Recipe.operation -eq 'offline-lab')
    $isPlayerDrive = ([string]$Recipe.operation -eq 'player-drive')
    $adapter = $null
    if ([string]$Recipe.operation -eq 'fbx-audit') {
        $adapter = Get-OrchRecipeAdapterPath
        if (-not [IO.File]::Exists($adapter)) { throw "Blender adapter not found: $adapter" }
    }
    $exe = $null
    $input = $null
    if (-not $isTool) {
        $exe = Resolve-OrchRecipeExecutable -Recipe $Recipe -TestExecutorPath $TestExecutorPath -StateRoot $StateRoot
        if ([string]$Recipe.operation -eq 'fbx-audit') {
            $input = Resolve-OrchRecipeFbxInput -InputDir ([string]$Parameters['inputDir']) -LabRoot $run.LabRoot -MaxFiles 200
        }
    } elseif ($isOfflineLab) {
        $exe = Resolve-OrchRecipeOfflineLabExecutable -TestExecutorPath $TestExecutorPath -StateRoot $StateRoot
    } elseif ($isPlayerDrive) {
        $exe = Resolve-OrchRecipePlayerDriveExecutable -TestExecutorPath $TestExecutorPath -StateRoot $StateRoot
    }
    $plan = New-OrchRecipePlan -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -LabRoot $run.LabRoot `
        -RunDir $runDir -StateRoot $StateRoot -Slot $Slot -ExecutablePath $exe -AdapterPath $adapter -InputInfo $input `
        -ProjectArtifactRoot $ProjectArtifactRoot
    $planText = $plan | ConvertTo-Json -Depth 12
    Write-OrchRecipeNewTextFile $planPath $planText
    $planHashBefore = Get-OrchRecipeSha256 $planPath

    $gateRecord = [ordered]@{ ok = $true; rule = '' }
    if (-not $isTool) {
        $gate = Get-OrchRecipeGateDecision -Recipe $Recipe -StateRoot $StateRoot -Slot $Slot
        if (-not $gate.Ok) {
            $check = New-OrchRecipeCheck 'gate' $false 'recipe gate refused'
            $gateRecord = [ordered]@{ ok = $false; rule = [string]$gate.Rule }
            $endUtc = Get-OrchRecipeUtcNow
            $result = New-OrchRecipeResultRecord -Status 'blocked' -ErrorCode $gate.Rule -Checks @($check) `
                -Gate $gateRecord -RecipeId $Recipe.id -Plan $plan -PlanPath $planPath -PlanHashBefore $planHashBefore `
                -RunDir $runDir -Process $null -TotalMs ([int]$totalClock.ElapsedMilliseconds) -ValidationMs 0 `
                -StartUtc $runStartUtc -EndUtc $endUtc -StdoutPath $null -StderrPath $null -ReportPath $null `
                -ResultPath $resultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
            $result.planSha256After = Get-OrchRecipeSha256 $planPath
            $result.planUnchanged = ($result.planSha256After -ceq $planHashBefore)
            Write-OrchRecipeNewTextFile $resultPath ($result | ConvertTo-Json -Depth 12)
            return [pscustomobject]@{ Result = $result; ExitCode = 6 }
        }
    }

    $reportPath = if ([string]$Recipe.operation -eq 'fbx-audit') { Join-Path $runDir 'blender-audit.json' } else { $null }
    if ($null -ne $reportPath -and [IO.File]::Exists($reportPath)) { throw 'artifact path was pre-created; refusing to run' }
    $projectBackup = $null
    if (@($Recipe.projectOutputs).Count -gt 0) {
        try {
            $projectBackup = Backup-OrchRecipeProjectOutput -Recipe $Recipe -ProjectRoot $ProjectArtifactRoot `
                -RunDir $runDir -RunStartUtc $runStartUtc
        } catch {
            $check = New-OrchRecipeCheck 'selfcheck.prior-backup' $false 'prior project artifact could not be backed up safely'
            $endUtc = Get-OrchRecipeUtcNow
            $totalClock.Stop()
            $result = New-OrchRecipeResultRecord -Status 'failed' -ErrorCode 'selfcheck-backup' -Checks @($check) `
                -Gate $gateRecord -RecipeId $Recipe.id -Plan $plan -PlanPath $planPath -PlanHashBefore $planHashBefore `
                -RunDir $runDir -Process $null -TotalMs ([int]$totalClock.ElapsedMilliseconds) -ValidationMs 0 `
                -StartUtc $runStartUtc -EndUtc $endUtc -StdoutPath $null -StderrPath $null -ReportPath $null `
                -ResultPath $resultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
            $result.planSha256After = Get-OrchRecipeSha256 $planPath
            $result.planUnchanged = ($result.planSha256After -ceq $planHashBefore)
            Write-OrchRecipeNewTextFile $resultPath ($result | ConvertTo-Json -Depth 12)
            return [pscustomobject]@{ Result = $result; ExitCode = 1 }
        }
    }
    if ($isDevBuild) {
        return (Invoke-OrchRecipeDevBuildRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath `
            -StateRoot $StateRoot -ProjectArtifactRoot $ProjectArtifactRoot)
    }
    if ($isPlaytest) {
        return (Invoke-OrchRecipePlaytestBaselineRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath `
            -StateRoot $StateRoot -ProjectArtifactRoot $ProjectArtifactRoot -TestExecutorPath $TestExecutorPath)
    }
    if ($isOfflineLab) {
        return (Invoke-OrchRecipeOfflineLabRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath `
            -StateRoot $StateRoot -ProjectArtifactRoot $ProjectArtifactRoot)
    }
    if ($isPlayerDrive) {
        return (Invoke-OrchRecipePlayerDriveRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath `
            -StateRoot $StateRoot -ProjectArtifactRoot $ProjectArtifactRoot)
    }
    if ($isMulti) {
        return (Invoke-OrchRecipeEditModeRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath)
    }
    if ($isRecompile) {
        return (Invoke-OrchRecipeRecompileRun -Recipe $Recipe -Exe $exe -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity `
            -StdoutPath $stdoutPath -StderrPath $stderrPath -ResultPath $resultPath `
            -TestEditorLogPath $TestEditorLogPath -PollIntervalSeconds $PollIntervalSeconds)
    }
    if ($isTool) {
        return (Invoke-OrchRecipeToolRun -Recipe $Recipe -Parameters $Parameters -Plan $plan -PlanPath $planPath `
            -PlanHashBefore $planHashBefore -RunDir $runDir -RunStartUtc $runStartUtc -TotalClock $totalClock `
            -GateRecord $gateRecord -ResultPath $resultPath)
    }
    $process = Invoke-OrchRecipeProcess -Exe $exe -Arguments @($plan.argv) -WorkingDirectory $runDir `
        -TimeoutSeconds $(if ($TestTimeoutSeconds -gt 0) { $TestTimeoutSeconds } else { [int]$Recipe.limits.timeoutSeconds }) `
        -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) `
        -TestIdentity $TestIdentity
    $validationStartUtc = Get-OrchRecipeUtcNow
    $validationClock = [Diagnostics.Stopwatch]::StartNew()
    if ($process.Started) { Write-OrchRecipeStreamEvidence -RunDir $runDir -ProcessResult $process }
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true ''))
    if ($null -ne $projectBackup) {
        [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.prior-backup' $true $(if ($projectBackup.existed) { 'prior report copied' } else { 'no prior report' })))
    }
    $validationOk = $true; $validationCode = ''
    if (-not $process.Started) {
        [void]$checks.Add((New-OrchRecipeCheck 'process.start' $false 'process did not start'))
        $validationOk = $false; $validationCode = 'process-start'
    } else {
        [void]$checks.Add((New-OrchRecipeCheck 'process.exit' ($null -ne $process.ExitCode -and [int]$process.ExitCode -eq 0) "exit=$($process.ExitCode)"))
        if ($process.TimedOut) { [void]$checks.Add((New-OrchRecipeCheck 'process.timeout' $false 'timed out')); $validationOk = $false; $validationCode = 'timeout' }
        if ($process.StdoutOverflow -or $process.StderrOverflow) {
            [void]$checks.Add((New-OrchRecipeCheck 'output.bounded' $false 'captured output exceeded the limit'))
            $validationOk = $false; $validationCode = 'output-overflow'
        }
        if (-not [string]::IsNullOrWhiteSpace([string]$process.CaptureError)) {
            [void]$checks.Add((New-OrchRecipeCheck 'output.capture' $false ([string]$process.CaptureError)))
            $validationOk = $false; $validationCode = 'capture'
        }
    }
    $semanticAllowed = ($process.Started -and -not $process.TimedOut -and -not $process.StdoutOverflow `
        -and -not $process.StderrOverflow -and [string]::IsNullOrWhiteSpace([string]$process.CaptureError) `
        -and $null -ne $process.ExitCode -and [int]$process.ExitCode -eq 0)
    if ($semanticAllowed) {
        $expectedCount = 0; $expectedFaces = 0
        if ($Parameters.Contains('expectedCount')) { $expectedCount = [int]$Parameters['expectedCount'] }
        if ($Parameters.Contains('expectedFaces')) { $expectedFaces = [int]$Parameters['expectedFaces'] }
        $inputNames = @()
        if ($null -ne $input) { $inputNames = @($input.Files | ForEach-Object { [string]$_.Name }) }
        $validation = Invoke-OrchRecipeValidation -Recipe $Recipe -Stdout ([string]$process.Stdout) `
            -ExpectedCount $expectedCount -ExpectedFaces $expectedFaces -InputNames $inputNames `
            -RunStartUtc $runStartUtc -ReportPath $reportPath -RunDir $runDir -Plan $plan
        foreach ($c in @($validation.Checks)) { [void]$checks.Add($c) }
        if (-not $validation.Ok) { $validationOk = $false; $validationCode = [string]$validation.ErrorCode }
    } elseif ($validationOk) {
        $validationOk = $false
    }
    $projectOutput = $null
    if (@($Recipe.projectOutputs).Count -gt 0) {
        $projectOutput = [ordered]@{
            path = ''; declared = $true; exists = $false; fresh = $false
            newWrite = $false; bodyOk = $false; snapshot = $null
        }
        try {
            $po = Resolve-OrchRecipeProjectOutput -Recipe $Recipe -ProjectRoot $ProjectArtifactRoot -RunStartUtc $runStartUtc
            $projectOutput.path = [string]$po.Path
            $projectOutput.exists = [bool]$po.Exists
            $projectOutput.fresh = [bool]$po.Fresh
            $newWrite = ($po.Exists -and $po.Fresh)
            if ($newWrite -and $null -ne $projectBackup -and $projectBackup.existed) {
                $newWrite = (([DateTime]$po.LastWriteUtc) -ne ([DateTime]$projectBackup.mtimeUtc)) -or
                    ([long]$po.Size -ne [long]$projectBackup.size)
            }
            $projectOutput.newWrite = [bool]$newWrite
            $outputOk = ($semanticAllowed -and $validationOk -and $newWrite)
            if ($outputOk) {
                $projectOutput.snapshot = Copy-OrchRecipeProjectOutputSnapshot -Source $po.Path -RunDir $runDir
                $body = [IO.File]::ReadAllText([string]$projectOutput.snapshot, [Text.Encoding]::UTF8)
                $projectOutput.bodyOk = ($body -match '^\uFEFF?failures=0(\r?\n|$)')
                $outputOk = [bool]$projectOutput.bodyOk
            }
            [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.project-output' $outputOk $(if ($outputOk) { '' } else { 'SelfCheck did not write a fresh, changed, failures=0 known project artifact' })))
            if (-not $outputOk) { $validationOk = $false; if (-not $validationCode) { $validationCode = 'selfcheck-output' } }
        } catch {
            [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.project-output' $false 'SelfCheck project artifact could not be read safely'))
            $validationOk = $false; $validationCode = 'selfcheck-output'
        }
    }
    $inputStable = $true
    if ($null -ne $input) {
        try {
            $after = Resolve-OrchRecipeFbxInput -InputDir ([string]$Parameters['inputDir']) -LabRoot $run.LabRoot -MaxFiles 200
            $same = Compare-OrchRecipeFbxIdentity -Before $input.Files -After $after.Files
            $inputStable = [bool]$same.Ok
            [void]$checks.Add((New-OrchRecipeCheck 'input.stable' $inputStable ([string]$same.Reason)))
        } catch {
            $inputStable = $false
            [void]$checks.Add((New-OrchRecipeCheck 'input.stable' $false 'input could not be re-read'))
        }
    }
    $validationClock.Stop()
    $validationMs = [int]$validationClock.ElapsedMilliseconds

    $status = 'passed'; $errorCode = ''
    if (-not $process.Started) { $status = 'failed'; $errorCode = 'process-start' }
    elseif ($process.TimedOut) { $status = 'timed-out'; $errorCode = 'timeout' }
    elseif ($process.StdoutOverflow -or $process.StderrOverflow) { $status = 'failed'; $errorCode = 'output-overflow' }
    elseif (-not [string]::IsNullOrWhiteSpace([string]$process.CaptureError)) { $status = 'failed'; $errorCode = 'capture' }
    elseif ($null -eq $process.ExitCode -or [int]$process.ExitCode -ne 0) { $status = 'failed'; $errorCode = 'process-exit' }
    elseif (-not $validationOk) { $status = 'failed'; $errorCode = $validationCode }
    elseif (-not $inputStable) { $status = 'failed'; $errorCode = 'input-changed' }
    $endUtc = Get-OrchRecipeUtcNow
    $totalClock.Stop()
    $result = New-OrchRecipeResultRecord -Status $status -ErrorCode $errorCode -Checks @($checks) `
        -Gate $gateRecord -RecipeId $Recipe.id -Plan $plan -PlanPath $planPath -PlanHashBefore $planHashBefore `
        -RunDir $runDir -Process $process -TotalMs ([int]$totalClock.ElapsedMilliseconds) -ValidationMs $validationMs `
        -StartUtc $runStartUtc -EndUtc $endUtc -StdoutPath $stdoutPath -StderrPath $stderrPath `
        -ReportPath $reportPath -ResultPath $resultPath -InputStable $inputStable -ProjectOutput $projectOutput `
        -ProjectOutputBackup $projectBackup
    $result.planSha256After = Get-OrchRecipeSha256 $planPath
    $result.planUnchanged = ($result.planSha256After -ceq $planHashBefore)
    Write-OrchRecipeNewTextFile $resultPath ($result | ConvertTo-Json -Depth 12)
    return [pscustomobject]@{ Result = $result; ExitCode = (Get-OrchRecipeExitCode $status) }
}
