# OrchAssetRun.ps1 - validated parameters, argv, gate, bounded process and result for orch asset run.
# This file wraps existing entry commands. It never contains a pipeline implementation.

function Resolve-OrchAssetParameters {
    param($Entry, [hashtable] $Params, [bool] $RequireRequired = $true, [bool] $RefuseExportOnly = $false)
    if ($null -eq $Params) { $Params = @{} }
    $names = @($Entry.params.PSObject.Properties.Name | Where-Object { $_ })
    $values = @{}
    foreach ($key in @($Params.Keys)) {
        $actual = @($names | Where-Object { $_ -ieq [string]$key } | Select-Object -First 1)
        if ($actual.Count -eq 0) { Throw-Orch 3 "unknown parameter: $key" }
        $name = [string]$actual[0]
        if ($values.ContainsKey($name)) { Throw-Orch 3 "duplicate parameter: $name" }
        $value = [string]$Params[$key]
        if (Test-OrchRecipeControlChars $value) { Throw-Orch 3 "parameter $name contains control characters" }
        if ($value.Contains('..')) { Throw-Orch 3 "parameter $name must not contain .." }
        if ($value -match '["'']') { Throw-Orch 3 "parameter $name must not contain quotes" }
        $def = $Entry.params.$name
        $maxLength = [int]$def.maxLength
        if ($maxLength -gt 0 -and $value.Length -gt $maxLength) { Throw-Orch 3 "parameter $name is too long" }
        try { $match = [regex]::Match($value, [string]$def.pattern) } catch { Throw-Orch 1 "asset catalog pattern is invalid for $name" }
        if (-not $match.Success -or $match.Length -ne $value.Length) { Throw-Orch 3 "parameter $name has an invalid format" }
        $values[$name] = $value
    }
    foreach ($name in $names) {
        if ($values.ContainsKey($name)) { continue }
        $def = $Entry.params.$name
        if (Test-OrchAssetField $def 'default') { $values[$name] = [string]$def.default }
    }
    if ($RequireRequired) {
        foreach ($name in $names) {
            if ([bool]$Entry.params.$name.required -and -not $values.ContainsKey($name)) {
                Throw-Orch 3 "missing required parameter: $name"
            }
        }
    }
    if (Test-OrchAssetLibraryEntry $Entry) {
        $config = Get-OrchAssetLibraryConfig
        $values['library'] = $config.Root
        foreach ($name in $names) {
            if ([string]$Entry.params.$name.type -ne 'libraryItem' -or -not $values.ContainsKey($name)) { continue }
            $resolved = Resolve-OrchAssetLibraryItem $config ([string]$values[$name])
            if ($RefuseExportOnly -and $resolved.ExportOnly) { Throw-Orch 3 "export-only tree: $($values[$name])" }
            $values[$name] = $resolved.Folder
            $values['item'] = $resolved.Folder
        }
        if ($RefuseExportOnly) {
            foreach ($output in @($Entry.outputs)) {
                $expanded = Expand-OrchAssetText ([string]$output) $values
                if (Test-OrchAssetLibraryPathInTrees $expanded $config.ExportOnlyTrees) {
                    Throw-Orch 3 "export-only tree: $expanded"
                }
            }
        }
    }
    return $values
}

function Resolve-OrchAssetTestPath {
    param([string] $StateRoot, [string] $Value, [string] $Name, [bool] $Directory = $false)
    if ([string]::IsNullOrWhiteSpace($Value)) { return '' }
    if (-not (Test-OrchAssetTestState $StateRoot)) { Throw-Orch 3 "$Name is allowed only with an ownlab test-state root" }
    $full = ConvertTo-OrchRecipeAbsolutePath $Value $Name
    if (-not (Test-OrchRecipeUnder $full (Get-OrchRecipeTestStateRoot))) { Throw-Orch 3 "$Name must be under the lab test-state" }
    if ($Directory) {
        if (-not [IO.Directory]::Exists($full)) { Throw-Orch 3 "$Name does not exist: $full" }
    } else {
        if (-not [IO.File]::Exists($full)) { Throw-Orch 3 "$Name does not exist: $full" }
    }
    return $full
}

function Resolve-OrchAssetBlenderPath {
    param([string] $StateRoot, [string] $TestBlenderPath)
    $override = Resolve-OrchAssetTestPath $StateRoot $TestBlenderPath 'TestBlenderPath' $false
    if ($override) { return $override }
    $fixed = 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'
    if (-not [IO.File]::Exists($fixed)) { Throw-Orch 1 'Blender 5.1 was not found at the fixed installation path' }
    return $fixed
}

function Resolve-OrchAssetUnityJobPath {
    param([string] $StateRoot, [string] $TestUnityJobPath)
    $override = Resolve-OrchAssetTestPath $StateRoot $TestUnityJobPath 'TestUnityJobPath' $false
    if ($override) { return $override }
    return 'scripts/Run-UnityJob.ps1'
}

function Set-OrchAssetParallelArgs {
    param([string[]] $Arguments)
    $fixed = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt @($Arguments).Count; $i++) {
        $token = [string]$Arguments[$i]
        [void]$fixed.Add($token)
        if ($token -notin @('--workers', '--jobs')) { continue }
        if ($i + 1 -lt @($Arguments).Count -and -not ([string]$Arguments[$i + 1]).StartsWith('-')) { $i++ }
        [void]$fixed.Add('1')
    }
    return @($fixed.ToArray())
}

function Add-OrchAssetTemplateToken {
    param($Token, [hashtable] $Values, [string] $Slot, [string] $EvalFile, [string] $BlenderPath, $Arguments)
    if ($Token -is [string]) {
        $text = [string]$Token
        if ($text.StartsWith('[') -and $text.EndsWith(']')) {
            $inner = $text.Substring(1, $text.Length - 2)
            $ok = $true
            foreach ($match in [regex]::Matches($inner, '\{([A-Za-z][A-Za-z0-9]*)\}')) {
                $name = [string]$match.Groups[1].Value
                if (-not $Values.ContainsKey($name) -or [string]::IsNullOrWhiteSpace([string]$Values[$name])) { $ok = $false }
            }
            if (-not $ok) { return }
            foreach ($part in @($inner -split '\s+' | Where-Object { $_ })) {
                [void]$Arguments.Add((Expand-OrchAssetText $part $Values $BlenderPath $Slot).Replace('{evalFile}', $EvalFile))
            }
            return
        }
        [void]$Arguments.Add((Expand-OrchAssetText $text $Values $BlenderPath $Slot).Replace('{evalFile}', $EvalFile))
        return
    }
    if ($null -eq $Token) { return }
    $when = [string]$Token.whenParam
    if (-not $Values.ContainsKey($when) -or [string]$Values[$when] -cne [string]$Token.equals) { return }
    foreach ($arg in @($Token.args)) {
        [void]$Arguments.Add((Expand-OrchAssetText ([string]$arg) $Values $BlenderPath $Slot).Replace('{evalFile}', $EvalFile))
    }
}

function New-OrchAssetPlan {
    param($Entry, [string] $Type, [hashtable] $Values, [string] $Slot, [string] $StateRoot, [string] $RepoRoot, [string] $TestBlenderPath, [string] $TestUnityJobPath)
    $blenderPath = '<blender>'
    if (@(Get-OrchAssetTemplateArgv $Entry) -contains '<blender>') {
        $blenderPath = Resolve-OrchAssetBlenderPath $StateRoot $TestBlenderPath
    }
    $evalFile = ''
    if (Test-OrchAssetField $Entry 'evalFiles') {
        $mode = if ($Values.ContainsKey('mode')) { [string]$Values['mode'] } else { '' }
        $evalProperty = $Entry.evalFiles.PSObject.Properties[$mode]
        if ($null -eq $evalProperty) { Throw-Orch 3 "unknown mode: $mode" }
        $evalFile = [string]$evalProperty.Value
    }
    $argv = New-Object System.Collections.ArrayList
    foreach ($token in @($Entry.run)) {
        Add-OrchAssetTemplateToken $token $Values $Slot $evalFile $blenderPath $argv
    }
    $argv = @(Set-OrchAssetParallelArgs @($argv.ToArray()))
    if (Test-OrchAssetField $Entry 'evalFiles') {
        $runner = Resolve-OrchAssetUnityJobPath $StateRoot $TestUnityJobPath
        for ($i = 0; $i -lt $argv.Count; $i++) {
            if ([string]$argv[$i] -eq 'scripts/Run-UnityJob.ps1') { $argv[$i] = $runner }
        }
    }
    $gate = [string]$Entry.gate
    $gateNeeded = if ($gate -eq 'unity') { 'editor holder slot' } else { 'blender holder slot' }
    if ([string]$Entry.kind -eq 'blender') { $gateNeeded += ' + no other Blender running' }
    $commandLine = ''
    if ($argv.Count -gt 0) {
        $parts = @()
        foreach ($arg in $argv) { $parts += (Quote-OrchProcessArg ([string]$arg)) }
        $commandLine = ($parts -join ' ')
    }
    return [ordered]@{
        schema = 'orch.asset.plan/1'; type = $Type; owner = [string]$Entry.owner; doc = [string]$Entry.doc
        kind = [string]$Entry.kind; gate = $gate; gateNeeded = $gateNeeded; slot = $Slot
        status = 'planned'; notWired = [string]$Entry.notWired; executable = $(if ($argv.Count -gt 0) { [string]$argv[0] } else { '' })
        argv = @($argv); commandLine = $commandLine; params = $Values
        inputs = @($Entry.inputs | ForEach-Object { Expand-OrchAssetText ([string]$_) $Values $blenderPath $Slot })
        outputs = @($Entry.outputs | ForEach-Object { Expand-OrchAssetText ([string]$_) $Values $blenderPath $Slot })
        check = @($Entry.check); slotChecks = @($Entry.slotChecks); neverDo = @($Entry.neverDo)
        evalFile = $evalFile; blenderPath = $blenderPath; runnerPath = $(if ($evalFile) { Resolve-OrchAssetUnityJobPath $StateRoot $TestUnityJobPath } else { '' })
    }
}

function Get-OrchAssetPlanText {
    param($Plan)
    $lines = @()
    $lines += "type=$($Plan.type) owner=$($Plan.owner)"
    $lines += "kind=$($Plan.kind) gate=$($Plan.gate) ($($Plan.gateNeeded))"
    $lines += "doc=$($Plan.doc)"
    if ($Plan.notWired) { $lines += "notWired=$($Plan.notWired)" }
    if ($Plan.commandLine) { $lines += "command: $($Plan.commandLine)" } else { $lines += 'command: (none: not wired)' }
    if ($Plan.slot) { $lines += "slot=$($Plan.slot)" }
    $paramText = @()
    foreach ($key in @($Plan.params.Keys | Sort-Object)) { $paramText += "$key=$($Plan.params[$key])" }
    $lines += "params: $($paramText -join ', ')"
    $lines += 'inputs:'
    foreach ($input in @($Plan.inputs)) { $lines += "  - $input" }
    $lines += 'outputs:'
    foreach ($output in @($Plan.outputs)) { $lines += "  - $output" }
    $lines += 'check:'
    foreach ($check in @($Plan.check)) { $lines += "  - $(ConvertTo-OrchAssetCheckText $check)" }
    $lines += 'neverDo:'
    foreach ($never in @($Plan.neverDo)) { $lines += "  - $never" }
    $lines += 'plan only: pass -Execute to run'
    return $lines
}

function Write-OrchAssetTextFile {
    param([string] $Path, [string] $Text)
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($Path, [string]$Text, $utf8)
}

function New-OrchAssetRunDirectory {
    param([string] $RepoRoot, [string] $Type)
    $root = Join-Path $RepoRoot 'artifacts\orch-asset'
    if (-not [IO.Directory]::Exists($root)) { $null = [IO.Directory]::CreateDirectory($root) }
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ', [Globalization.CultureInfo]::InvariantCulture)
    $id = [guid]::NewGuid().ToString('N').Substring(0, 8)
    $runDir = Join-Path $root "$Type-$stamp-$id"
    if (-not [IO.Directory]::Exists($runDir)) { $null = [IO.Directory]::CreateDirectory($runDir) }
    return $runDir
}

function New-OrchAssetResultRecord {
    param([string] $Status, [string] $ErrorCode, $Gate, [string] $Type, $Plan, [string] $RunDir, [datetime] $StartUtc, [datetime] $EndUtc, [int] $DurationMs, $Exit, $Checks, $LinksBroken = @())
    return [ordered]@{
        schema = 'orch.asset.result/1'; status = $Status; errorCode = [string]$ErrorCode; type = $Type
        startUtc = (Format-OrchRecipeUtc $StartUtc); endUtc = (Format-OrchRecipeUtc $EndUtc); durationMs = [int]$DurationMs
        exit = $Exit; checks = @($Checks); gate = $Gate; commandLine = [string]$Plan.commandLine
        linksBroken = @($LinksBroken)
        artifacts = [ordered]@{
            runDir = $RunDir; plan = (Join-Path $RunDir 'plan.json'); stdout = (Join-Path $RunDir 'stdout.txt')
            stderr = (Join-Path $RunDir 'stderr.txt'); result = (Join-Path $RunDir 'result.json')
        }
        notWired = [string]$Plan.notWired
    }
}

function Save-OrchAssetRunLinkFailure {
    param($Plan, [string] $Type, [string] $RunDir, [datetime] $StartUtc, [int] $DurationMs, $LinksBroken, [string] $Reason)
    $end = Get-OrchRecipeUtcNow
    $check = [ordered]@{ name = 'link-break'; ok = $false; detail = $Reason }
    $result = New-OrchAssetResultRecord -Status 'failed' -ErrorCode 'link-break-failed' -Gate ([ordered]@{ ok = $true; rule = '' }) `
        -Type $Type -Plan $Plan -RunDir $RunDir -StartUtc $StartUtc -EndUtc $end -DurationMs $DurationMs `
        -Exit $null -Checks @($check) -LinksBroken @($LinksBroken)
    Write-OrchAssetTextFile (Join-Path $RunDir 'result.json') ($result | ConvertTo-Json -Depth 12)
    $script:OrchResultExit = 1
    return (New-OrchOutput @("asset run failed: link break failed: $Reason", "runDir: $RunDir", 'status: failed') $result)
}

function Get-OrchAssetRunLinkFolders {
    param($Plan)
    $item = [string]$Plan.params['item']
    if ([string]::IsNullOrWhiteSpace($item) -or -not [IO.Directory]::Exists($item)) { return @() }
    foreach ($output in @($Plan.outputs)) {
        if ([string]::IsNullOrWhiteSpace([string]$output)) { continue }
        try { $full = [IO.Path]::GetFullPath([string]$output) } catch { continue }
        if (Test-OrchRecipeUnder $full $item) { return @($item) }
    }
    return @()
}

function Save-OrchAssetBlocked {
    param([string] $Rule, [string] $Reason, $Gate, [string] $Type, $Plan, [string] $RunDir, [datetime] $StartUtc)
    Write-OrchAssetTextFile (Join-Path $RunDir 'plan.json') ($Plan | ConvertTo-Json -Depth 12)
    Write-OrchAssetTextFile (Join-Path $RunDir 'stdout.txt') ''
    Write-OrchAssetTextFile (Join-Path $RunDir 'stderr.txt') ''
    $end = Get-OrchRecipeUtcNow
    $check = [ordered]@{ name = 'gate'; ok = $false; detail = "$Rule $Reason" }
    $result = New-OrchAssetResultRecord -Status 'blocked' -ErrorCode $Rule -Gate $Gate -Type $Type -Plan $Plan -RunDir $RunDir `
        -StartUtc $StartUtc -EndUtc $end -DurationMs ([int](($end - $StartUtc).TotalMilliseconds)) -Exit $null -Checks @($check)
    Write-OrchAssetTextFile (Join-Path $RunDir 'result.json') ($result | ConvertTo-Json -Depth 12)
    $script:OrchResultExit = 6
    return (New-OrchOutput @("blocked: $Rule $Reason", "runDir: $RunDir", "status: blocked") $result)
}

function Get-OrchAssetLaunchSpec {
    param($Plan, [string] $StateRoot, [string] $RepoRoot, [string] $TestExecutorPath)
    $argv = @($Plan.argv)
    if ($argv.Count -eq 0) { Throw-Orch 3 'run is not wired; there is no argv' }
    $args = @()
    if ($argv.Count -gt 1) { $args = @($argv[1..($argv.Count - 1)]) }
    if (-not [string]::IsNullOrWhiteSpace($TestExecutorPath)) {
        $exe = Resolve-OrchAssetTestPath $StateRoot $TestExecutorPath 'TestExecutorPath' $false
        return [pscustomobject]@{ Exe = $exe; Arguments = $args }
    }
    if (Test-OrchAssetTestState $StateRoot) { Throw-Orch 3 'test-state root requires an explicit -TestExecutorPath inside the lab test-state' }
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if ([string]$Plan.kind -eq 'unity') { return [pscustomobject]@{ Exe = $powershell; Arguments = $args } }
    if ([string]$Plan.executable -ieq 'powershell') { return [pscustomobject]@{ Exe = $powershell; Arguments = $args } }
    if ([string]$Plan.kind -eq 'python') {
        $python = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $python) { Throw-Orch 1 'python was not found on PATH' }
        return [pscustomobject]@{ Exe = [string]$python.Source; Arguments = $args }
    }
    return [pscustomobject]@{ Exe = [string]$Plan.blenderPath; Arguments = $args }
}

function Assert-OrchAssetBlenderAvailable {
    param($Plan, [string] $StateRoot, [string] $TestBlenderPath)
    $path = Resolve-OrchAssetBlenderPath $StateRoot $TestBlenderPath
    if ($Plan.blenderPath -eq '<blender>') { $Plan.blenderPath = $path }
    if (-not [IO.File]::Exists($path)) { Throw-Orch 1 'Blender 5.1 was not found at the fixed installation path' }
}

function Invoke-OrchAssetRunCommand {
    param($Entry, [string] $Type, $Parsed, [string] $StateRoot, [string] $RepoRoot)
    $values = Resolve-OrchAssetParameters -Entry $Entry -Params $Parsed.Params -RequireRequired $true -RefuseExportOnly $true
    $plan = New-OrchAssetPlan -Entry $Entry -Type $Type -Values $values -Slot ([string]$Parsed.Slot) -StateRoot $StateRoot `
        -RepoRoot $RepoRoot -TestBlenderPath $Parsed.TestBlenderPath -TestUnityJobPath $Parsed.TestUnityJobPath
    if (-not $Parsed.Execute) { return (New-OrchOutput (Get-OrchAssetPlanText $plan) $plan) }
    $start = Get-OrchRecipeUtcNow
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $runDir = New-OrchAssetRunDirectory $RepoRoot $Type
    Write-OrchAssetTextFile (Join-Path $runDir 'plan.json') ($plan | ConvertTo-Json -Depth 12)
    if ([string]::IsNullOrWhiteSpace([string]$plan.notWired) -eq $false -and @($plan.argv).Count -eq 0) {
        return (Save-OrchAssetBlocked 'no-queued-entry' ([string]$plan.notWired) $null $Type $plan $runDir $start)
    }
    $gate = Get-OrchRecipeGateDecision -Recipe ([pscustomobject]@{ kind = [string]$Entry.gate }) -StateRoot $StateRoot -Slot ([string]$Parsed.Slot)
    if (-not $gate.Ok) { return (Save-OrchAssetBlocked ([string]$gate.Rule) ([string]$gate.Reason) $gate $Type $plan $runDir $start) }
    if ([string]$Entry.kind -eq 'blender') {
        Assert-OrchAssetBlenderAvailable $plan $StateRoot $Parsed.TestBlenderPath
        $others = @(Get-Process -Name blender -ErrorAction SilentlyContinue)
        if ($others.Count -gt 0) { return (Save-OrchAssetBlocked 'blender-running' 'another Blender process is already running' $gate $Type $plan $runDir $start) }
        try { (Get-Process -Id $PID).PriorityClass = 'Idle' } catch { }
    }
    $linksBroken = @()
    foreach ($folder in @(Get-OrchAssetRunLinkFolders $plan)) {
        try { $linksBroken += @(Break-OrchAssetFolderLinks $folder) }
        catch { return (Save-OrchAssetRunLinkFailure $plan $Type $runDir $start ([int]$clock.ElapsedMilliseconds) $linksBroken ([string]$_.Exception.Message)) }
    }
    $launch = Get-OrchAssetLaunchSpec $plan $StateRoot $RepoRoot $Parsed.TestExecutorPath
    $timeout = if ([int]$Parsed.TestTimeoutSeconds -gt 0) { [int]$Parsed.TestTimeoutSeconds } else { 7200 }
    $process = Invoke-OrchRecipeProcess -Exe ([string]$launch.Exe) -Arguments @($launch.Arguments) -WorkingDirectory $RepoRoot `
        -TimeoutSeconds $timeout -MaxStdoutBytes 8388608 -MaxStderrBytes 8388608
    if ($process.Started) { Write-OrchRecipeStreamEvidence -RunDir $runDir -ProcessResult $process }
    else { Write-OrchAssetTextFile (Join-Path $runDir 'stdout.txt') ''; Write-OrchAssetTextFile (Join-Path $runDir 'stderr.txt') '' }
    $checkResult = Invoke-OrchAssetCheck -Entry $Entry -Type $Type -RepoRoot $RepoRoot -Values $values
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add([ordered]@{ name = 'process.start'; ok = [bool]$process.Started; detail = $(if ($process.Started) { 'started' } else { 'process did not start' }) })
    [void]$checks.Add([ordered]@{ name = 'process.exit'; ok = $true; detail = "exit=$($process.ExitCode) (not the verdict)" })
    [void]$checks.Add([ordered]@{ name = 'process.timeout'; ok = (-not [bool]$process.TimedOut); detail = $(if ($process.TimedOut) { 'timed out' } else { '' }) })
    if ($process.StdoutOverflow -or $process.StderrOverflow -or $process.CaptureError) {
        [void]$checks.Add([ordered]@{ name = 'process.capture'; ok = $false; detail = 'output capture failed or exceeded the limit' })
    }
    foreach ($c in @($checkResult.Data.checks)) { [void]$checks.Add($c) }
    $ok = ($process.Started -and -not $process.TimedOut -and -not $process.StdoutOverflow -and -not $process.StderrOverflow -and -not $process.CaptureError -and [bool]$checkResult.Data.ok)
    $status = if ($process.TimedOut) { 'timed-out' } elseif ($ok) { 'passed' } else { 'failed' }
    $end = Get-OrchRecipeUtcNow
    $result = New-OrchAssetResultRecord -Status $status -ErrorCode $(if ($ok) { '' } else { 'check-failed' }) -Gate ([ordered]@{ ok = $true; rule = '' }) `
        -Type $Type -Plan $plan -RunDir $runDir -StartUtc $start -EndUtc $end -DurationMs ([int]$clock.ElapsedMilliseconds) `
        -Exit $process.ExitCode -Checks @($checks) -LinksBroken @($linksBroken)
    Write-OrchAssetTextFile (Join-Path $runDir 'result.json') ($result | ConvertTo-Json -Depth 12)
    $exit = if ($status -eq 'passed') { 0 } elseif ($status -eq 'timed-out') { 124 } else { 1 }
    $script:OrchResultExit = $exit
    $lines = @()
    foreach ($line in @($checkResult.Text)) { $lines += $line }
    $lines += "process: exit=$($process.ExitCode) timeout=$($process.TimedOut)"
    $lines += "linksBroken=$(@($linksBroken).Count)"
    $lines += "status: $status"
    $lines += "runDir: $runDir"
    return (New-OrchOutput $lines $result)
}
