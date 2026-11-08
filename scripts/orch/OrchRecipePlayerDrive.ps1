# OrchRecipePlayerDrive.ps1 - launch the built player, drive its runtime server and close it.
# Only the pid that this run launched and verified may ever be stopped.

function Get-OrchRecipePlayerDriveWindowsPowerShell {
    return (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe')
}

function Resolve-OrchRecipePlayerDriveExecutable {
    param([string] $TestExecutorPath, [string] $StateRoot)
    $testRoot = Get-OrchRecipeTestStateRoot
    if (Test-OrchUnderTestState $StateRoot) {
        if ([string]::IsNullOrWhiteSpace($TestExecutorPath)) {
            throw 'test-state root requires an explicit -TestExecutorPath inside the lab test-state'
        }
        $full = ConvertTo-OrchRecipeAbsolutePath $TestExecutorPath 'TestExecutorPath'
        if (-not (Test-OrchRecipeUnder $full $testRoot)) { throw 'test executor must be under the lab test-state' }
        if (-not [IO.File]::Exists($full)) { throw "test executor not found: $full" }
        Assert-OrchRecipeNoReparse $full
        return $full
    }
    if (-not [string]::IsNullOrWhiteSpace($TestExecutorPath)) {
        throw 'test executor injection is allowed only with an ownlab test-state root'
    }
    return (Join-Path $env:LOCALAPPDATA 'Unity\bin\unity.exe')
}

function Get-OrchRecipePlayerDriveRoots {
    param([string] $ProjectArtifactRoot)
    $source = 'A:\Zombera'
    if (-not [string]::IsNullOrWhiteSpace($ProjectArtifactRoot)) {
        $source = [IO.Path]::GetFullPath($ProjectArtifactRoot).TrimEnd('\')
    }
    $buildDir = Join-Path $source 'artifacts\build\player'
    return [pscustomobject]@{
        BuildDir = $buildDir
        PlayerExe = (Join-Path $buildDir 'Zombera.exe')
        DescriptorPath = (Join-Path $buildDir '.unity-pipeline-runtime-port')
    }
}

function Get-OrchRecipePlayerDriveExpectedPath {
    param($Roots, [string] $StateRoot)
    if (Test-OrchUnderTestState $StateRoot) { return (Get-OrchRecipePlayerDriveWindowsPowerShell) }
    return $Roots.PlayerExe
}

function Get-OrchRecipePlayerDriveParameter {
    param($Parameters, [string] $Name, [int] $Default)
    if ($null -ne $Parameters -and $Parameters.Contains($Name)) { return [int]$Parameters[$Name] }
    return $Default
}

# The descriptor is read only for these four fields. evalToken and the raw text are never kept.
function Read-OrchRecipePlayerDriveDescriptor {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return $null }
    try {
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $item.Length -gt 65536) { return $null }
        $doc = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($null -eq $doc -or $null -eq $doc.PSObject.Properties['pid']) { return $null }
        $value = 0
        if (-not [int]::TryParse([string]$doc.pid, [ref]$value) -or $value -le 0) { return $null }
        return [pscustomobject]@{
            Pid = $value
            Port = [int]$doc.port
            StartedAt = [string]$doc.startedAt
            UnityVersion = [string]$doc.unityVersion
            ModifiedUtc = $item.LastWriteTimeUtc
        }
    } catch {
        return $null
    }
}

function Get-OrchRecipePlayerDriveProcess {
    param([int] $ProcessId)
    if ($ProcessId -le 0) { return $null }
    try {
        $p = Get-Process -Id $ProcessId -ErrorAction Stop
        $path = ''
        $startUtc = $null
        try { $path = [string]$p.Path } catch { }
        try { $startUtc = $p.StartTime.ToUniversalTime() } catch { }
        return [pscustomobject]@{ Id = $ProcessId; Path = $path; StartUtc = $startUtc }
    } catch {
        return $null
    }
}

function Get-OrchRecipePlayerDrivePreIds {
    $ids = New-Object 'System.Collections.Generic.HashSet[int]'
    foreach ($p in @(Get-Process)) {
        try { [void]$ids.Add([int]$p.Id) } catch { }
    }
    return $ids
}

function Test-OrchRecipePlayerDriveIdentity {
    param($Descriptor, $PreIds, [DateTime] $LaunchUtc, [string] $ExpectedPath)
    if ($null -eq $Descriptor) { return [pscustomobject]@{ Ok = $false; Reason = 'no descriptor' } }
    if ($null -ne $PreIds -and $PreIds.Contains([int]$Descriptor.Pid)) {
        return [pscustomobject]@{ Ok = $false; Reason = 'pid existed before launch' }
    }
    $p = Get-OrchRecipePlayerDriveProcess ([int]$Descriptor.Pid)
    if ($null -eq $p) { return [pscustomobject]@{ Ok = $false; Reason = 'pid is not running' } }
    if ($null -eq $p.StartUtc -or $p.StartUtc -lt $LaunchUtc.AddSeconds(-5)) {
        return [pscustomobject]@{ Ok = $false; Reason = 'start time is too old' }
    }
    if ([string]::IsNullOrWhiteSpace($p.Path) -or
        -not $p.Path.Equals($ExpectedPath, [StringComparison]::OrdinalIgnoreCase)) {
        return [pscustomobject]@{ Ok = $false; Reason = 'path is not the expected player' }
    }
    return [pscustomobject]@{ Ok = $true; Reason = ''; Id = $p.Id; Path = $p.Path; StartUtc = $p.StartUtc }
}

function Start-OrchRecipePlayerDriveLaunch {
    param($Recipe, [string] $Exe, $Roots, [string] $RunDir, $Parameters, [string] $StateRoot, [string] $TestIdentity)
    $launchUtc = Get-OrchRecipeUtcNow
    $preIds = Get-OrchRecipePlayerDrivePreIds
    $runSeconds = Get-OrchRecipePlayerDriveParameter $Parameters 'runSeconds' 240
    $logPath = Join-Path $RunDir 'player.log'
    if (Test-OrchUnderTestState $StateRoot) {
        $launch = Invoke-OrchRecipeProcess -Exe $Exe `
            -Arguments @('launch-player', $Roots.BuildDir, [string]$runSeconds, $logPath) `
            -WorkingDirectory $RunDir -TimeoutSeconds 30 `
            -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) `
            -TestIdentity $TestIdentity
        if (-not $launch.Started) { throw 'launch-player did not start' }
        if ($null -eq $launch.ExitCode) { throw 'launch-player did not finish' }
        if ([int]$launch.ExitCode -ne 0) {
            throw ('launch-player failed with exit ' + [string]$launch.ExitCode)
        }
        return [pscustomobject]@{ LaunchUtc = $launchUtc; PreIds = $preIds }
    }
    $arguments = '-zomberaAutoStart -zomberaRunSeconds={0} -logFile "{1}"' -f $runSeconds, $logPath
    $cmdPath = Join-Path $RunDir 'launch-player.cmd'
    $body = "@echo off`r`ncd /d `"$($Roots.BuildDir)`"`r`nstart `"`" `"$($Roots.PlayerExe)`" $arguments`r`n"
    Write-OrchRecipeNewTextFile $cmdPath $body
    Start-Process explorer.exe -ArgumentList "`"$cmdPath`""
    return [pscustomobject]@{ LaunchUtc = $launchUtc; PreIds = $preIds }
}

function Wait-OrchRecipePlayerDriveDescriptor {
    param([string] $Path, [DateTime] $NotBeforeUtc, [DateTime] $Deadline)
    do {
        $descriptor = Read-OrchRecipePlayerDriveDescriptor $Path
        if ($null -ne $descriptor -and $descriptor.ModifiedUtc -ge $NotBeforeUtc) { return $descriptor }
        if ((Get-OrchRecipeUtcNow) -ge $Deadline) { break }
        Start-Sleep -Seconds 1
    } while ($true)
    return $null
}

function Invoke-OrchRecipePlayerDriveCli {
    param($Recipe, [string] $Exe, [string[]] $Argv, [string] $RunDir, [string] $TestIdentity)
    $process = Invoke-OrchRecipeProcess -Exe $Exe -Arguments $Argv -WorkingDirectory $RunDir `
        -TimeoutSeconds 30 -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $parsed = ConvertFrom-OrchUnityCliOutput -Text ([string]$process.Stdout)
    $ok = ($null -ne $process.ExitCode) -and ([int]$process.ExitCode -eq 0) -and
        ($parsed.Success -ne $false) -and ($parsed.Format -ne 'empty')
    $errorText = [string]$parsed.Error
    if ([string]::IsNullOrWhiteSpace($errorText) -and -not $ok) {
        $errorText = [string]$process.Stderr
        if ([string]::IsNullOrWhiteSpace($errorText)) { $errorText = 'command failed with exit ' + [string]$process.ExitCode }
    }
    return [pscustomobject]@{ Ok = $ok; Parsed = $parsed; Error = $errorText.Trim(); Process = $process }
}

function New-OrchRecipePlayerDriveCommandEntry {
    param([string[]] $Argv, $Process)
    return [pscustomobject]@{
        Line = ($Argv -join ' ')
        Stdout = [string]$Process.Stdout
        Stderr = [string]$Process.Stderr
    }
}

function Wait-OrchRecipePlayerDriveStatus {
    param($Recipe, [string] $Exe, [string] $BuildDir, [DateTime] $Deadline, $Commands, [string] $RunDir, [string] $TestIdentity)
    $argv = @('command', 'runtime_status', '--runtime-path', $BuildDir)
    $last = $null
    do {
        $last = Invoke-OrchRecipePlayerDriveCli -Recipe $Recipe -Exe $Exe -Argv $argv `
            -RunDir $RunDir -TestIdentity $TestIdentity
        [void]$Commands.Add((New-OrchRecipePlayerDriveCommandEntry $argv $last.Process))
        if ($last.Ok) { return [pscustomobject]@{ Ok = $true; Value = $last.Parsed; Error = '' } }
        if ((Get-OrchRecipeUtcNow) -ge $Deadline) { break }
        Start-Sleep -Seconds 1
    } while ($true)
    return [pscustomobject]@{ Ok = $false; Value = $last.Parsed; Error = $last.Error }
}

function Close-OrchRecipePlayerDrive {
    param($Recipe, [string] $Exe, $Player, [string[]] $QuitArgv, [bool] $QuitSent, $Commands,
        [string] $RunDir, [string] $TestIdentity)
    $exitSeconds = $null
    $sent = $QuitSent
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $current = Get-OrchRecipePlayerDriveProcess ([int]$Player.Id)
    if ($null -eq $current) {
        $closedBy = 'self-exit'
        if ($sent) { $closedBy = 'quit' }
        return [pscustomobject]@{ ClosedBy = $closedBy; QuitSent = $sent; ExitSeconds = 0.0; Commands = $Commands }
    }
    if (-not $sent) {
        $quit = Invoke-OrchRecipePlayerDriveCli -Recipe $Recipe -Exe $Exe -Argv $QuitArgv `
            -RunDir $RunDir -TestIdentity $TestIdentity
        [void]$Commands.Add((New-OrchRecipePlayerDriveCommandEntry $QuitArgv $quit.Process))
        $sent = $true
    }
    $deadline = (Get-Date).ToUniversalTime().AddSeconds(30)
    do {
        $current = Get-OrchRecipePlayerDriveProcess ([int]$Player.Id)
        if ($null -eq $current) { break }
        if ((Get-Date).ToUniversalTime() -ge $deadline) { break }
        Start-Sleep -Milliseconds 250
    } while ($true)
    $exitSeconds = [Math]::Round($clock.Elapsed.TotalSeconds, 1)
    if ($null -eq $current) {
        return [pscustomobject]@{ ClosedBy = 'quit'; QuitSent = $sent; ExitSeconds = $exitSeconds; Commands = $Commands }
    }
    $sameIdentity = ($null -ne $current.StartUtc) -and ($null -ne $Player.StartUtc) -and
        ($current.StartUtc.Ticks -eq $Player.StartUtc.Ticks) -and
        ([string]$current.Path).Equals([string]$Player.Path, [StringComparison]::OrdinalIgnoreCase)
    $closedBy = 'left-running'
    if ($sameIdentity) {
        try {
            Stop-Process -Id ([int]$Player.Id) -Force -ErrorAction Stop
            $closedBy = 'stopped'
        } catch {
            $closedBy = 'left-running'
        }
    }
    return [pscustomobject]@{ ClosedBy = $closedBy; QuitSent = $sent; ExitSeconds = $exitSeconds; Commands = $Commands }
}

function Write-OrchRecipePlayerDriveCommands {
    param([string] $RunDir, $Commands)
    $text = New-Object Text.StringBuilder
    foreach ($entry in @($Commands)) {
        [void]$text.AppendLine('> ' + [string]$entry.Line)
        [void]$text.Append([string]$entry.Stdout)
        if (-not [string]::IsNullOrWhiteSpace([string]$entry.Stderr)) {
            [void]$text.AppendLine('--- stderr ---')
            [void]$text.Append([string]$entry.Stderr)
        }
        [void]$text.AppendLine()
    }
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'commands.txt') $text.ToString()
}

function Get-OrchRecipePlayerDriveStatusFields {
    param($Parsed)
    $value = $Parsed.Result
    if ($null -eq $value) { $value = $Parsed.Json }
    if ($null -eq $value -or $value -is [string]) {
        return [pscustomobject]@{ IsPlaying = $null; LoadedLevel = ''; FrameCount = $null }
    }
    $loaded = [string]$value.LoadedLevelName
    $frames = $null
    if ($null -ne $value.FrameCount) { $frames = [int]$value.FrameCount }
    $playing = $null
    if ($null -ne $value.IsPlaying) { $playing = [bool]$value.IsPlaying }
    return [pscustomobject]@{ IsPlaying = $playing; LoadedLevel = $loaded; FrameCount = $frames }
}

function Get-OrchRecipePlayerDriveOutcome {
    param([string] $ErrorCode, [bool] $EvalOk, $Record)
    if (-not [string]::IsNullOrWhiteSpace($ErrorCode)) { return $ErrorCode }
    if (-not $EvalOk) { return 'validation-failed' }
    if ($Record.closedBy -ne 'quit' -and $Record.closedBy -ne 'stopped') { return 'close-failed' }
    if (-not $Record.ping -or [string]::IsNullOrWhiteSpace($Record.loadedLevel)) { return 'validation-failed' }
    return ''
}

function Test-OrchRecipePlayerDrivePreconditions {
    param($Roots)
    if (-not [IO.File]::Exists($Roots.PlayerExe)) {
        return [pscustomobject]@{ ErrorCode = 'player-missing'; Blocked = $false }
    }
    $existing = Read-OrchRecipePlayerDriveDescriptor $Roots.DescriptorPath
    if ($null -ne $existing -and $null -ne (Get-OrchRecipePlayerDriveProcess $existing.Pid)) {
        return [pscustomobject]@{ ErrorCode = 'player-running'; Blocked = $true }
    }
    return [pscustomobject]@{ ErrorCode = ''; Blocked = $false }
}

function Initialize-OrchRecipePlayerDrive {
    param($Recipe, [string] $Exe, $Roots, [string] $RunDir, $Parameters, [string] $StateRoot,
        [string] $TestIdentity, [int] $BootTimeout, $Record, $Checks)
    $launch = Start-OrchRecipePlayerDriveLaunch -Recipe $Recipe -Exe $Exe -Roots $Roots `
        -RunDir $RunDir -Parameters $Parameters -StateRoot $StateRoot -TestIdentity $TestIdentity
    $Record.launchUtc = Format-OrchRecipeUtc $launch.LaunchUtc
    $deadline = $launch.LaunchUtc.AddSeconds($BootTimeout)
    $descriptor = Wait-OrchRecipePlayerDriveDescriptor -Path $Roots.DescriptorPath `
        -NotBeforeUtc $launch.LaunchUtc -Deadline $deadline
    if ($null -eq $descriptor) {
        [void]$Checks.Add((New-OrchRecipeCheck 'descriptor' $false "no runtime descriptor; check the build's ``Pipeline: Runtime server ENABLED in build`` line"))
        return [pscustomobject]@{ Player = $null; ErrorCode = 'descriptor-timeout'; Deadline = $deadline }
    }
    $Record.bootSeconds = [Math]::Round(((Get-OrchRecipeUtcNow) - $launch.LaunchUtc).TotalSeconds, 1)
    $Record.pid = $descriptor.Pid; $Record.port = $descriptor.Port
    $Record.startedAt = $descriptor.StartedAt; $Record.unityVersion = $descriptor.UnityVersion
    $expectedPath = Get-OrchRecipePlayerDriveExpectedPath -Roots $Roots -StateRoot $StateRoot
    $verified = Test-OrchRecipePlayerDriveIdentity -Descriptor $descriptor -PreIds $launch.PreIds `
        -LaunchUtc $launch.LaunchUtc -ExpectedPath $expectedPath
    [void]$Checks.Add((New-OrchRecipeCheck 'player.identity' ([bool]$verified.Ok) ([string]$verified.Reason)))
    if (-not $verified.Ok) {
        return [pscustomobject]@{ Player = $null; ErrorCode = 'identity-mismatch'; Deadline = $deadline }
    }
    return [pscustomobject]@{ Player = $verified; ErrorCode = ''; Deadline = $deadline }
}

function Invoke-OrchRecipePlayerDriveCommands {
    param($Recipe, [string] $Exe, $Roots, [string] $RunDir, [string] $TestIdentity,
        [DateTime] $Deadline, $Commands, $Checks, $Record)
    $statusResult = Wait-OrchRecipePlayerDriveStatus -Recipe $Recipe -Exe $Exe -BuildDir $Roots.BuildDir `
        -Deadline $Deadline -Commands $Commands -RunDir $RunDir -TestIdentity $TestIdentity
    [void]$Checks.Add((New-OrchRecipeCheck 'runtime.status' ([bool]$statusResult.Ok) ([string]$statusResult.Error)))
    if (-not $statusResult.Ok) {
        return [pscustomobject]@{ ErrorCode = 'server-timeout'; EvalOk = $false; QuitSent = $false }
    }
    $Record.ping = $true
    $fields = Get-OrchRecipePlayerDriveStatusFields $statusResult.Value
    $Record.isPlaying = $fields.IsPlaying; $Record.loadedLevel = $fields.LoadedLevel
    $Record.frameCount = $fields.FrameCount
    $code = 'return Zombera.Core.GameManager.Instance != null ? Zombera.Core.GameManager.Instance.CurrentState.ToString() : string.Empty;'
    $evalArgv = @('command', 'eval', $code, '--runtime-path', $Roots.BuildDir)
    $eval = Invoke-OrchRecipePlayerDriveCli -Recipe $Recipe -Exe $Exe -Argv $evalArgv `
        -RunDir $RunDir -TestIdentity $TestIdentity
    [void]$Commands.Add((New-OrchRecipePlayerDriveCommandEntry $evalArgv $eval.Process))
    [void]$Checks.Add((New-OrchRecipeCheck 'game.state' ([bool]$eval.Ok) ([string]$eval.Error)))
    if (-not $eval.Ok) {
        return [pscustomobject]@{ ErrorCode = 'command-failed'; EvalOk = $false; QuitSent = $false }
    }
    $Record.gameState = [string]$eval.Parsed.Result
    $quitArgv = @('command', 'quit', '--runtime-path', $Roots.BuildDir)
    $quit = Invoke-OrchRecipePlayerDriveCli -Recipe $Recipe -Exe $Exe -Argv $quitArgv `
        -RunDir $RunDir -TestIdentity $TestIdentity
    [void]$Commands.Add((New-OrchRecipePlayerDriveCommandEntry $quitArgv $quit.Process))
    [void]$Checks.Add((New-OrchRecipeCheck 'player.quit' ([bool]$quit.Ok) ([string]$quit.Error)))
    $Record.quitSent = $true
    if (-not $quit.Ok) {
        return [pscustomobject]@{ ErrorCode = 'command-failed'; EvalOk = $true; QuitSent = $true }
    }
    return [pscustomobject]@{ ErrorCode = ''; EvalOk = $true; QuitSent = $true }
}

function Save-OrchRecipePlayerDriveResult {
    param($Recipe, $Plan, [string] $PlanPath, [string] $PlanHashBefore, [string] $RunDir,
        [DateTime] $RunStartUtc, $TotalClock, $GateRecord, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, $Checks, $Record, [string] $Status, [string] $ErrorCode)
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'player-drive.json') ($Record | ConvertTo-Json -Depth 8)
    Write-OrchRecipeCapturedStreams $RunDir '' ''
    return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status $Status -ErrorCode $ErrorCode `
        -Checks @($Checks) -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $null -TotalClock $TotalClock -RunStartUtc $RunStartUtc `
        -StdoutPath $StdoutPath -StderrPath $StderrPath -ResultPath $ResultPath `
        -BlockName 'playerDrive' -BlockValue $Record)
}

function Invoke-OrchRecipePlayerDriveRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [int] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, [string] $StateRoot, [string] $ProjectArtifactRoot
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true 'no slot needed'))
    $roots = Get-OrchRecipePlayerDriveRoots $ProjectArtifactRoot
    $parameters = $Plan.parameters
    $bootTimeout = Get-OrchRecipePlayerDriveParameter $parameters 'bootTimeoutSeconds' 180
    $record = [ordered]@{
        buildDir = $roots.BuildDir; launchUtc = $null; pid = $null; port = $null
        startedAt = ''; unityVersion = ''; bootSeconds = $null
        ping = $false; isPlaying = $null; loadedLevel = ''; frameCount = $null; gameState = ''
        quitSent = $false; closedBy = 'left-running'; exitSeconds = $null
    }
    $commands = New-Object System.Collections.ArrayList
    $player = $null
    $quitSent = $false
    $evalOk = $false
    $errorCode = ''
    $status = 'failed'
    try {
        $pre = Test-OrchRecipePlayerDrivePreconditions $roots
        $errorCode = $pre.ErrorCode
        if ($pre.Blocked) { $status = 'blocked' }
        if ($errorCode -eq '') {
            $init = Initialize-OrchRecipePlayerDrive -Recipe $Recipe -Exe $Exe -Roots $roots `
                -RunDir $RunDir -Parameters $parameters -StateRoot $StateRoot -TestIdentity $TestIdentity `
                -BootTimeout $bootTimeout -Record $record -Checks $checks
            $errorCode = $init.ErrorCode
            $player = $init.Player
            if ($errorCode -eq '') {
                $commandState = Invoke-OrchRecipePlayerDriveCommands -Recipe $Recipe -Exe $Exe -Roots $roots `
                    -RunDir $RunDir -TestIdentity $TestIdentity -Deadline $init.Deadline `
                    -Commands $commands -Checks $checks -Record $record
                $errorCode = $commandState.ErrorCode
                $evalOk = $commandState.EvalOk
                $quitSent = $commandState.QuitSent
            }
        }
    } catch {
        if ([string]::IsNullOrWhiteSpace($errorCode)) {
            $errorCode = 'launch-failed'
            [void]$checks.Add((New-OrchRecipeCheck 'launch' $false $_.Exception.Message))
        }
    } finally {
        if ($null -ne $player) {
            $quitArgv = @('command', 'quit', '--runtime-path', $roots.BuildDir)
            $closed = Close-OrchRecipePlayerDrive -Recipe $Recipe -Exe $Exe -Player $player -QuitArgv $quitArgv `
                -QuitSent $quitSent -Commands $commands -RunDir $RunDir -TestIdentity $TestIdentity
            $record.quitSent = [bool]$closed.QuitSent
            $record.closedBy = [string]$closed.ClosedBy
            $record.exitSeconds = $closed.ExitSeconds
            $commands = $closed.Commands
        }
    }
    Write-OrchRecipePlayerDriveCommands -RunDir $RunDir -Commands $commands
    $errorCode = Get-OrchRecipePlayerDriveOutcome -ErrorCode $errorCode -EvalOk $evalOk -Record $record
    if ($errorCode -eq '') { $status = 'passed' }
    return (Save-OrchRecipePlayerDriveResult -Recipe $Recipe -Plan $Plan -PlanPath $PlanPath `
        -PlanHashBefore $PlanHashBefore -RunDir $RunDir -RunStartUtc $RunStartUtc -TotalClock $TotalClock `
        -GateRecord $GateRecord -StdoutPath $StdoutPath -StderrPath $StderrPath -ResultPath $ResultPath `
        -Checks $checks -Record $record -Status $status -ErrorCode $errorCode)
}
