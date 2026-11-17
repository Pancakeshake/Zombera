# OrchSlot.ps1 - `orch slot check|run|rollback`: one shared runner fed by slot.json.
# Windows PowerShell 5.1. Only writes under the slot folder; never commits or releases.

if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Stop-OrchProcessTree)) { . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1') }
if (-not (Test-Path function:Start-OrchToolBoundedStreamRead)) { . (Join-Path $PSScriptRoot 'tools\OrchToolStreamCapture.ps1') }
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
if (-not (Test-Path function:Invoke-OrchGitText)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Resolve-OrchRecipeLabRoot)) { . (Join-Path $PSScriptRoot 'OrchRecipePaths.ps1') }
if (-not (Test-Path function:Read-OrchRecipeCatalog)) { . (Join-Path $PSScriptRoot 'OrchRecipeCatalog.ps1') }
if (-not (Test-Path function:Get-OrchUnityGateDecision)) { . (Join-Path $PSScriptRoot 'OrchGateCommands.ps1') }
if (-not (Test-Path function:Get-OrchRecipeGateDecision)) { . (Join-Path $PSScriptRoot 'OrchRecipeGate.ps1') }
if (-not (Test-Path function:Invoke-OrchRecipeProcess)) { . (Join-Path $PSScriptRoot 'OrchRecipeProcess.ps1') }
if (-not (Test-Path function:Test-OrchRecipeEditorState)) { . (Join-Path $PSScriptRoot 'OrchRecipeValidate.ps1') }
if (-not (Test-Path function:Invoke-OrchRecipeRun)) { . (Join-Path $PSScriptRoot 'OrchRecipeRun.ps1') }
if (-not (Test-Path function:Invoke-OrchRecipeRecompileRun)) { . (Join-Path $PSScriptRoot 'OrchRecipeRecompile.ps1') }
if (-not (Test-Path function:Test-OrchLandBinary)) { . (Join-Path $PSScriptRoot 'tools\OrchLandCommon.ps1') }
if (-not (Test-Path function:Read-OrchSlotBookingData)) { . (Join-Path $PSScriptRoot 'OrchSlotCheck.ps1') }
if (-not (Test-Path function:Write-OrchSlotState)) { . (Join-Path $PSScriptRoot 'OrchSlotSteps.ps1') }

function Test-OrchSlotSeams {
    param([string] $StateRoot, [string] $TestExecutorPath, [string] $TestEditorLogPath)
    if ([string]::IsNullOrWhiteSpace($TestExecutorPath) -and [string]::IsNullOrWhiteSpace($TestEditorLogPath)) { return }
    if (-not (Test-OrchUnderTestState $StateRoot)) {
        throw 'slot test seams are allowed only with an ownlab test-state root'
    }
}

function Invoke-OrchSlotRecipe {
    param([string] $RecipeId, $Parameters, [string] $StateRoot, [string] $LabRoot, [string] $Slot,
        [string] $TestExecutorPath, [string] $TestEditorLogPath, [double] $PollIntervalSeconds = 2)
    if ($null -eq $script:OrchSlotCatalog) { $script:OrchSlotCatalog = Read-OrchRecipeCatalog }
    $recipe = Get-OrchRecipeById $script:OrchSlotCatalog $RecipeId
    $resolved = Resolve-OrchRecipeParameters -Recipe $recipe -Params $Parameters
    return Invoke-OrchRecipeRun -Catalog $script:OrchSlotCatalog -Recipe $recipe -Parameters $resolved `
        -LabRoot $LabRoot -StateRoot $StateRoot -Slot $Slot -TestExecutorPath $TestExecutorPath `
        -TestEditorLogPath $TestEditorLogPath -TestTimeoutSeconds 0 -TestIdentity 'normal' `
        -ProjectArtifactRoot $LabRoot -PollIntervalSeconds $PollIntervalSeconds
}

function Get-OrchSlotDirtyCount {
    param($Result)
    $n = 0
    if ([int]::TryParse((Get-OrchSlotCheckDetail $Result 'editor.dirtyOpenScenes'), [ref]$n)) { return $n }
    return $null
}

function Invoke-OrchSlotRestoreCore {
    param([string] $RepoRoot, [string] $StateRoot, [string] $RunDir, [string] $LabRoot, [string] $Slot,
        [string] $ManifestPath, [bool] $Code, $Before, [int] $ReloadWaitSeconds,
        [string] $TestExecutorPath, [string] $TestEditorLogPath, [double] $PollIntervalSeconds)
    $detail = ''
    $errors = @()
    $manifest = $null
    try { $manifest = [IO.File]::ReadAllText($ManifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch { $errors += 'backup manifest is missing or invalid' }
    if ($null -ne $manifest) {
        $errors += @(Restore-OrchSlotBackup -RepoRoot $RepoRoot -RunDir $RunDir -Manifest $manifest)
        $paths = New-Object 'System.Collections.Generic.List[string]'
        $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        foreach ($p in @($manifest.files | ForEach-Object { [string]$_.path })) { if ($p -and $seen.Add($p)) { [void]$paths.Add($p) } }
        foreach ($p in @($manifest.new)) { if ($p -and $seen.Add([string]$p)) { [void]$paths.Add([string]$p) } }
        foreach ($p in @($manifest.deleted)) { if ($p -and $seen.Add([string]$p)) { [void]$paths.Add([string]$p) } }
        if ($paths.Count -gt 0) {
            $status = Invoke-OrchGitText $RepoRoot (@('status', '--porcelain', '--') + @($paths.ToArray()))
            if ($status.exit -ne 0) { $errors += 'git status failed after restore' }
            else {
                foreach ($line in @($status.lines)) {
                    if ([string]::IsNullOrWhiteSpace($line)) { continue }
                    $errors += ('path is still dirty: ' + $line.Trim())
                }
            }
        }
    }
    $after = $null
    if ($errors.Count -eq 0) {
        if ($Code) {
            $params = @{}
            if ($ReloadWaitSeconds -gt 0) { $params['reloadWaitSeconds'] = $ReloadWaitSeconds }
            $r = Invoke-OrchSlotRecipe 'unity.recompile' $params $StateRoot $LabRoot $Slot `
                $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
            if ($r.ExitCode -ne 0) { $detail = 'recompile failed: ' + [string]$r.Result.errorCode }
        }
        $stateRun = Invoke-OrchSlotRecipe 'unity.editor-state' @{} $StateRoot $LabRoot $Slot `
            $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
        $after = Get-OrchSlotDirtyCount $stateRun.Result
        if ($stateRun.ExitCode -ne 0) { $detail = ('editor-state failed: ' + [string]$stateRun.Result.errorCode + ' ' + $detail).Trim() }
    }
    if ($errors.Count -gt 0) { $detail = (@($errors) -join '; ') }
    $changed = $false
    if ($null -ne $Before -and $null -ne $after) { $changed = ([int]$Before -ne [int]$after) }
    return [pscustomobject]@{
        Incomplete = ($errors.Count -gt 0); Detail = $detail; DirtyAfter = $after; DirtyChanged = $changed
    }
}

function Complete-OrchSlotRunFail {
    param($State, [string] $ErrorCode, [string] $Detail, [string] $RepoRoot, [string] $StateRoot,
        [string] $TestExecutorPath, [string] $TestEditorLogPath, [double] $PollIntervalSeconds, $Lines)
    if (-not [bool]$State.applyStarted) {
        $State.result = 'fail'
        Write-OrchSlotState $State ([string]$State.runDir)
        $Lines.Add("run=$($State.id) result=fail error=$ErrorCode")
        return 1
    }
    $rb = Invoke-OrchSlotRestoreCore -RepoRoot $RepoRoot -StateRoot $StateRoot -RunDir ([string]$State.runDir) `
        -LabRoot ([string]$State.labRoot) -Slot ([string]$State.id) -ManifestPath ([string]$State.manifestPath) `
        -Code ([bool]$State.code) -Before $State.dirtyOpenScenesBefore -ReloadWaitSeconds ([int]$State.reloadWaitSeconds) `
        -TestExecutorPath $TestExecutorPath -TestEditorLogPath $TestEditorLogPath -PollIntervalSeconds $PollIntervalSeconds
    $State.dirtyOpenScenesAfter = $rb.DirtyAfter
    $State.dirtyScenesChanged = [bool]$rb.DirtyChanged
    if ($rb.Incomplete) {
        $State.rollback = 'incomplete'; $State.result = 'fail'
        Add-OrchSlotStep $State 'rollback' 'failed' 'rollback-incomplete' $rb.Detail | Out-Null
        $Lines.Add("run=$($State.id) result=fail error=$ErrorCode rollback=incomplete")
        return 2
    }
    $State.rollback = 'complete'; $State.result = 'fail'
    Add-OrchSlotStep $State 'rollback' 'passed' '' $rb.Detail | Out-Null
    $Lines.Add("run=$($State.id) result=fail error=$ErrorCode rollback=complete")
    return 1
}

function Invoke-OrchSlotCheck {
    param([string] $Booking, [string] $RepoRoot, [string] $StateRoot, [string[]] $Gates = @())
    $check = Test-OrchSlotBookingData -Path $Booking -RepoRoot $RepoRoot -Gates $Gates
    $lines = @()
    if ($check.ok) { $lines += 'slot check ok' } else { $lines += @($check.reasons) }
    return [pscustomobject]@{ ExitCode = $(if ($check.ok) { 0 } else { 1 }); Text = @($lines); Data = $check }
}

function Invoke-OrchSlotRun {
    param([string] $Booking, [string] $RepoRoot, [string] $StateRoot, [string] $TestExecutorPath,
        [string] $TestEditorLogPath, [double] $PollIntervalSeconds = 2, [string[]] $Gates = @())
    if ([string]::IsNullOrWhiteSpace($RepoRoot)) { $RepoRoot = Get-OrchLiveRepoRoot }
    Test-OrchSlotSeams $StateRoot $TestExecutorPath $TestEditorLogPath
    $check = Test-OrchSlotBookingData -Path $Booking -RepoRoot $RepoRoot -Gates $Gates
    $data = $check.data
    $lines = New-Object 'System.Collections.Generic.List[string]'
    if (-not $data.labRoot) {
        foreach ($reason in @($check.reasons)) { $lines.Add([string]$reason) }
        return [pscustomobject]@{ ExitCode = 1; Text = @($lines.ToArray()); Data = $check }
    }
    $runDir = New-OrchSlotRunDirectory $data.labRoot $data.id
    $facts = Get-OrchSlotPatchFacts -Path $data.patchPath -RepoRoot $RepoRoot
    $state = New-OrchSlotState -Id $data.id -Actor $data.actor -Booking $data.path -RunDir $runDir `
        -LabRoot $data.labRoot -RepoRoot $RepoRoot -StateRoot $StateRoot -Patch $data.patchPath `
        -PatchSha256 $data.patchSha256 -TestFilter $data.testFilter -TestFilterType $data.testFilterType `
        -Hook $data.hook -HookTimeoutSec $data.hookTimeoutSec -Code $facts.Code -ReloadWaitSeconds $data.reloadWaitSeconds
    Write-OrchSlotState $state $runDir
    try {
        if (-not $check.ok) {
            $detail = @($check.reasons) -join '; '
            Add-OrchSlotStep $state 'preflight' 'failed' 'preflight' $detail | Out-Null
            $state.result = 'fail'; Write-OrchSlotState $state $runDir
            foreach ($reason in @($check.reasons)) { $lines.Add([string]$reason) }
            return [pscustomobject]@{ ExitCode = 1; Text = @($lines.ToArray()); Data = $state }
        }
        $store = Read-OrchStore $StateRoot
        $st = ConvertTo-OrchState @($store.Events) $store.Health
        if ([string]$st.holder -cne [string]$data.actor -or [string]$st.holderBooking -cne [string]$data.id) {
            $detail = "holder=$($st.holder) holderBooking=$($st.holderBooking) expected actor=$($data.actor) booking=$($data.id)"
            Add-OrchSlotStep $state 'preflight' 'failed' 'blocked' $detail | Out-Null
            $state.result = 'blocked'; Write-OrchSlotState $state $runDir
            $lines.Add('blocked: ' + $detail)
            return [pscustomobject]@{ ExitCode = 6; Text = @($lines.ToArray()); Data = $state }
        }
        $pre = Invoke-OrchSlotRecipe 'unity.editor-state' @{} $StateRoot $data.labRoot $data.id `
            $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
        $state.dirtyOpenScenesBefore = Get-OrchSlotDirtyCount $pre.Result
        Write-OrchSlotState $state $runDir
        if ($pre.ExitCode -ne 0) {
            $detail = [string]$pre.Result.errorCode
            Add-OrchSlotStep $state 'preflight' 'failed' $detail $detail ([string]$pre.Result.artifacts.runDir) | Out-Null
            $state.result = 'fail'; Write-OrchSlotState $state $runDir
            $lines.Add("preflight failed: $detail")
            return [pscustomobject]@{ ExitCode = 1; Text = @($lines.ToArray()); Data = $state }
        }
        $editorText = ''
        try { $editorText = [IO.File]::ReadAllText([string]$pre.Result.artifacts.stdout, [Text.Encoding]::UTF8) } catch { }
        if ($editorText -match '(?i)isCompiling=True' -or $editorText -match '(?i)isPlaying=True') {
            $detail = 'editor is compiling or playing'
            Add-OrchSlotStep $state 'preflight' 'failed' 'editor-state' $detail ([string]$pre.Result.artifacts.runDir) | Out-Null
            $state.result = 'fail'; Write-OrchSlotState $state $runDir
            $lines.Add("preflight failed: $detail")
            return [pscustomobject]@{ ExitCode = 1; Text = @($lines.ToArray()); Data = $state }
        }
        Add-OrchSlotStep $state 'preflight' 'passed' '' ("dirtyOpenScenes=" + [string]$state.dirtyOpenScenesBefore) '' | Out-Null
        $lines.Add('step preflight passed')

        $backup = Backup-OrchSlotTouched -RepoRoot $RepoRoot -RunDir $runDir -Facts $facts
        $state.manifestPath = $backup.Path; Write-OrchSlotState $state $runDir
        Add-OrchSlotStep $state 'backup' 'passed' '' ("files=" + @($backup.Manifest.files).Count) '' | Out-Null
        $lines.Add('step backup passed')

        $state.applyStarted = $true; Write-OrchSlotState $state $runDir
        $applied = Invoke-OrchGitText $RepoRoot @('apply', $data.patchPath)
        if ($applied.exit -ne 0) {
            $detail = 'git apply failed: ' + (Get-OrchSlotFirstLine $applied.out)
            Add-OrchSlotStep $state 'apply' 'failed' 'apply' $detail '' | Out-Null
            return [pscustomobject]@{ ExitCode = (Complete-OrchSlotRunFail $state 'apply' $detail $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines); Text = @($lines.ToArray()); Data = $state }
        }
        $verify = @(Test-OrchSlotAppliedPaths -RepoRoot $RepoRoot -Facts $facts)
        if ($verify.Count -gt 0) {
            $detail = @($verify) -join '; '
            Add-OrchSlotStep $state 'apply' 'failed' 'apply' $detail '' | Out-Null
            return [pscustomobject]@{ ExitCode = (Complete-OrchSlotRunFail $state 'apply' $detail $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines); Text = @($lines.ToArray()); Data = $state }
        }
        $state.patchApplied = $true; Write-OrchSlotState $state $runDir
        Add-OrchSlotStep $state 'apply' 'passed' '' ("paths=" + @($facts.Paths).Count) '' | Out-Null
        $lines.Add('step apply passed')

        if ($facts.Code) {
            $params = @{}
            if ($data.reloadWaitSeconds -gt 0) { $params['reloadWaitSeconds'] = $data.reloadWaitSeconds }
            $recompile = Invoke-OrchSlotRecipe 'unity.recompile' $params $StateRoot $data.labRoot $data.id `
                $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
            $recipeDir = [string]$recompile.Result.artifacts.runDir
            if ($recompile.ExitCode -ne 0) {
                $detail = [string]$recompile.Result.errorCode
                Add-OrchSlotStep $state 'recompile' 'failed' $detail $detail $recipeDir | Out-Null
                return [pscustomobject]@{ ExitCode = (Complete-OrchSlotRunFail $state $detail $detail $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines); Text = @($lines.ToArray()); Data = $state }
            }
            Add-OrchSlotStep $state 'recompile' 'passed' '' ('attempts=' + [string]$recompile.Result.recompile.attempts) $recipeDir | Out-Null
            $lines.Add('step recompile passed')
        } else {
            Add-OrchSlotStep $state 'recompile' 'skipped' '' 'no code paths' '' | Out-Null
            $lines.Add('step recompile skipped')
        }

        if ([string]::IsNullOrWhiteSpace($data.testFilter)) {
            Add-OrchSlotStep $state 'tests' 'skipped' '' 'no testFilter' '' | Out-Null
            $lines.Add('step tests skipped')
        } else {
            $params = @{ filter = $data.testFilter }
            if (-not [string]::IsNullOrWhiteSpace($data.testFilterType)) { $params['filterType'] = $data.testFilterType }
            $tests = Invoke-OrchSlotRecipe 'unity.editmode-tests' $params $StateRoot $data.labRoot $data.id `
                $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
            $recipeDir = [string]$tests.Result.artifacts.runDir
            if ($tests.ExitCode -ne 0) {
                $detail = [string]$tests.Result.errorCode
                Add-OrchSlotStep $state 'tests' 'failed' $detail $detail $recipeDir | Out-Null
                return [pscustomobject]@{ ExitCode = (Complete-OrchSlotRunFail $state $detail $detail $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines); Text = @($lines.ToArray()); Data = $state }
            }
            Add-OrchSlotStep $state 'tests' 'passed' '' ('filter=' + $data.testFilter) $recipeDir | Out-Null
            $lines.Add('step tests passed')
        }

        if ([string]::IsNullOrWhiteSpace($data.hookPath)) {
            Add-OrchSlotStep $state 'hook' 'skipped' '' 'no hook' '' | Out-Null
            $lines.Add('step hook skipped')
        } else {
            $hook = Invoke-OrchSlotHook -HookPath $data.hookPath -RunDir $runDir -Id $data.id `
                -Actor $data.actor -TimeoutSeconds $data.hookTimeoutSec
            if ($hook.Status -ne 'passed') {
                Add-OrchSlotStep $state 'hook' 'failed' $hook.ErrorCode $hook.Detail '' | Out-Null
                return [pscustomobject]@{ ExitCode = (Complete-OrchSlotRunFail $state $hook.ErrorCode $hook.Detail $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines); Text = @($lines.ToArray()); Data = $state }
            }
            Add-OrchSlotStep $state 'hook' 'passed' '' $hook.Detail '' | Out-Null
            $lines.Add('step hook passed')
        }

        $keep = Invoke-OrchSlotRecipe 'unity.editor-state' @{} $StateRoot $data.labRoot $data.id `
            $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds
        $state.dirtyOpenScenesAfter = Get-OrchSlotDirtyCount $keep.Result
        $changed = $false
        if ($null -ne $state.dirtyOpenScenesBefore -and $null -ne $state.dirtyOpenScenesAfter) {
            $changed = ([int]$state.dirtyOpenScenesBefore -ne [int]$state.dirtyOpenScenesAfter)
        }
        $state.dirtyScenesChanged = [bool]$changed
        Add-OrchSlotStep $state 'keep' 'passed' '' ("dirtyOpenScenesAfter=" + [string]$state.dirtyOpenScenesAfter + " changed=" + [string]$changed) '' | Out-Null
        $state.result = 'pass'; Write-OrchSlotState $state $runDir
        $lines.Add("run=$($data.id) result=pass runDir=$runDir")
        $lines.Add('orch queue release ' + $data.id + ' -Result pass -Actor "' + $data.actor + '"')
        return [pscustomobject]@{ ExitCode = 0; Text = @($lines.ToArray()); Data = $state }
    } catch {
        $message = $_.Exception.Message
        Add-OrchSlotStep $state 'run' 'failed' 'internal' $message '' | Out-Null
        $code = Complete-OrchSlotRunFail $state 'internal' $message $RepoRoot $StateRoot $TestExecutorPath $TestEditorLogPath $PollIntervalSeconds $lines
        return [pscustomobject]@{ ExitCode = $code; Text = @($lines.ToArray()); Data = $state }
    }
}

function Find-OrchSlotLatestAppliedState {
    param($Data)
    $out = Join-Path $Data.dir 'out'
    if (-not [IO.Directory]::Exists($out)) { return $null }
    $pattern = (Get-OrchSlotSafeName $Data.id) + '-*'
    $dirs = @(Get-ChildItem -LiteralPath $out -Directory -Filter $pattern | Sort-Object LastWriteTimeUtc -Descending)
    foreach ($dir in $dirs) {
        $path = Join-Path $dir.FullName 'state.json'
        if (-not [IO.File]::Exists($path)) { continue }
        try { $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) | ConvertFrom-Json } catch { continue }
        # applyStarted is written before git apply, so a run killed mid-apply is still found.
        if ([bool]$raw.applyStarted -and [string]$raw.rollback -ne 'complete') {
            return [pscustomobject]@{ Path = $path; State = $raw }
        }
    }
    return $null
}

function Invoke-OrchSlotRollback {
    param([string] $Booking, [string] $RepoRoot, [string] $StateRoot, [string] $TestExecutorPath,
        [string] $TestEditorLogPath, [double] $PollIntervalSeconds = 2)
    if ([string]::IsNullOrWhiteSpace($RepoRoot)) { $RepoRoot = Get-OrchLiveRepoRoot }
    Test-OrchSlotSeams $StateRoot $TestExecutorPath $TestEditorLogPath
    $data = Read-OrchSlotBookingData $Booking
    if (-not $data.id -or -not $data.dir) {
        return [pscustomobject]@{ ExitCode = 1; Text = @('rollback: slot.json has no id'); Data = $null }
    }
    $found = Find-OrchSlotLatestAppliedState $data
    if ($null -eq $found) {
        return [pscustomobject]@{ ExitCode = 1; Text = @("rollback: no applied run for $($data.id)"); Data = $null }
    }
    $state = [ordered]@{}
    foreach ($prop in $found.State.PSObject.Properties) { $state[$prop.Name] = $prop.Value }
    $state.steps = @($found.State.steps)
    $manifestPath = [string]$state.manifestPath
    if ([string]::IsNullOrWhiteSpace($manifestPath)) { $manifestPath = Join-Path (Join-Path ([string]$state.runDir) 'backup') 'manifest.json' }
    $rb = Invoke-OrchSlotRestoreCore -RepoRoot $RepoRoot -StateRoot $StateRoot -RunDir ([string]$state.runDir) `
        -LabRoot ([string]$state.labRoot) -Slot ([string]$state.id) -ManifestPath $manifestPath `
        -Code ([bool]$state.code) -Before $state.dirtyOpenScenesBefore -ReloadWaitSeconds ([int]$state.reloadWaitSeconds) `
        -TestExecutorPath $TestExecutorPath -TestEditorLogPath $TestEditorLogPath -PollIntervalSeconds $PollIntervalSeconds
    $state.dirtyOpenScenesAfter = $rb.DirtyAfter
    $state.dirtyScenesChanged = [bool]$rb.DirtyChanged
    if ($rb.Incomplete) {
        $state.rollback = 'incomplete'; $state.result = 'fail'
        Add-OrchSlotStep $state 'rollback' 'failed' 'rollback-incomplete' $rb.Detail | Out-Null
        Write-OrchSlotState $state ([string]$state.runDir)
        return [pscustomobject]@{ ExitCode = 2; Text = @("rollback: incomplete $($rb.Detail)"); Data = $state }
    }
    $state.rollback = 'complete'; $state.result = 'rolled-back'
    Add-OrchSlotStep $state 'rollback' 'passed' '' $rb.Detail | Out-Null
    Write-OrchSlotState $state ([string]$state.runDir)
    return [pscustomobject]@{ ExitCode = 1; Text = @("rollback: restored $($state.id)"); Data = $state }
}

function Invoke-OrchSlotCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $script:OrchResultExit = $null
    $usage = 'usage: orch slot check|run|rollback -Booking <slot.json>'
    if ($Verb -notin @('check', 'run', 'rollback')) { Throw-Orch 3 $usage }
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($parsed.Positionals.Count -gt 0) { Throw-Orch 3 $usage }
    $booking = [string](Get-OrchOpt $parsed 'booking')
    if ([string]::IsNullOrWhiteSpace($booking)) { Throw-Orch 3 $usage }
    $full = [IO.Path]::GetFullPath($booking)
    if (-not [IO.File]::Exists($full)) { Throw-Orch 3 "slot: booking file does not exist: $booking" }
    $gates = @()
    $rawGates = Get-OrchOpt $parsed 'gates'
    if (-not [string]::IsNullOrWhiteSpace($rawGates)) { $gates = @($rawGates -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
    $seamExecutor = [string](Get-OrchOpt $parsed 'testexecutorpath')
    $seamLog = [string](Get-OrchOpt $parsed 'testeditorlogpath')
    $poll = 2.0
    $rawPoll = Get-OrchOpt $parsed 'testpollintervalseconds'
    if (-not [string]::IsNullOrWhiteSpace($rawPoll)) {
        $value = 0.0
        if (-not [double]::TryParse($rawPoll, [ref]$value) -or $value -le 0) { Throw-Orch 3 'usage: -TestPollIntervalSeconds must be positive' }
        $poll = $value
    }
    Test-OrchSlotSeams $Root $seamExecutor $seamLog
    $repoRoot = Get-OrchLiveRepoRoot
    if ($Verb -eq 'check') {
        $result = Invoke-OrchSlotCheck -Booking $full -RepoRoot $repoRoot -StateRoot $Root -Gates $gates
    } elseif ($Verb -eq 'run') {
        $result = Invoke-OrchSlotRun -Booking $full -RepoRoot $repoRoot -StateRoot $Root `
            -TestExecutorPath $seamExecutor -TestEditorLogPath $seamLog -PollIntervalSeconds $poll -Gates $gates
    } else {
        $result = Invoke-OrchSlotRollback -Booking $full -RepoRoot $repoRoot -StateRoot $Root `
            -TestExecutorPath $seamExecutor -TestEditorLogPath $seamLog -PollIntervalSeconds $poll
    }
    $script:OrchResultExit = [int]$result.ExitCode
    return (New-OrchOutput (@($result.Text) -join "`n") $result.Data)
}
