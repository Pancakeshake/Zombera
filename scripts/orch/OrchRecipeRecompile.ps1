# OrchRecipeRecompile.ps1 - `unity.recompile`: reread the Editor.log delta after a domain reload.
# Windows PowerShell 5.1. The log is opened with FileShare ReadWrite|Delete because Unity holds it.

function Get-OrchRecipeRecompileLogPath {
    param([string] $TestEditorLogPath)
    if (-not [string]::IsNullOrWhiteSpace($TestEditorLogPath)) { return [IO.Path]::GetFullPath($TestEditorLogPath) }
    if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { return '' }
    return (Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log')
}

function Get-OrchRecipeLogLength {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return 0L }
    $share = ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
    try {
        $fs = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
        try { return [long]$fs.Length } finally { $fs.Dispose() }
    } catch { return 0L }
}

function Read-OrchRecipeLogDelta {
    param([string] $Path, [long] $Offset)
    $result = [pscustomobject]@{ Text = ''; Offset = 0L; Length = 0L }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $result }
    $share = ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
    $fs = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    try {
        $length = [long]$fs.Length
        $start = [long]$Offset
        if ($start -lt 0 -or $start -gt $length) { $start = 0 }
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $ms = New-Object IO.MemoryStream
        try {
            $buffer = New-Object byte[] 65536
            while ($true) {
                $n = $fs.Read($buffer, 0, $buffer.Length)
                if ($n -le 0) { break }
                $ms.Write($buffer, 0, $n)
            }
            $result.Text = [Text.Encoding]::UTF8.GetString($ms.ToArray())
        } finally { $ms.Dispose() }
        $result.Length = $length
        $result.Offset = $length
    } finally { $fs.Dispose() }
    return $result
}

function Get-OrchRecipeCompileErrorDetail {
    param([string] $Text)
    $lines = @()
    foreach ($m in [regex]::Matches([string]$Text, '(?im)^.*error CS\d+.*$')) {
        $line = $m.Value.Trim()
        if ($line.Length -gt 200) { $line = $line.Substring(0, 200) }
        if ($lines -notcontains $line) { $lines += $line }
        if ($lines.Count -ge 3) { break }
    }
    return ($lines -join ' | ')
}

function Invoke-OrchRecipeRecompileRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [string] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, [string] $TestEditorLogPath,
        [double] $PollIntervalSeconds = 2
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true ''))
    $logPath = Get-OrchRecipeRecompileLogPath $TestEditorLogPath
    $offset = Get-OrchRecipeLogLength $logPath
    $wait = 240
    if ($Plan.parameters.Contains('reloadWaitSeconds')) { $wait = [int]$Plan.parameters['reloadWaitSeconds'] }
    if ($wait -lt 1) { $wait = 240 }
    $timeout = if ([int]$TestTimeoutSeconds -gt 0) { [int]$TestTimeoutSeconds } else { [int]$Recipe.limits.timeoutSeconds }
    $interval = if ($PollIntervalSeconds -gt 0) { $PollIntervalSeconds } else { 2 }
    $attempts = 0; $verdict = ''; $errorCode = ''; $lastProcess = $null
    $logText = ''; $detail = ''
    while ($true) {
        $attempts++
        $attemptOffset = Get-OrchRecipeLogLength $logPath
        $process = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.argv) -WorkingDirectory $RunDir `
            -TimeoutSeconds $timeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
            -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
        $lastProcess = $process
        if ($process.Started) { Write-OrchRecipeStreamEvidence -RunDir $RunDir -ProcessResult $process }
        else {
            [IO.File]::WriteAllText($StdoutPath, '', (New-Object Text.UTF8Encoding($false)))
            [IO.File]::WriteAllText($StderrPath, '', (New-Object Text.UTF8Encoding($false)))
        }
        $delta = ''; $cursor = $attemptOffset
        $deadline = [DateTime]::UtcNow.AddSeconds($wait)
        while ($true) {
            $read = Read-OrchRecipeLogDelta -Path $logPath -Offset $cursor
            if ($read.Text) { $delta += $read.Text }
            $cursor = $read.Offset
            $text = $delta + "`n" + [string]$process.Stdout
            if ([regex]::IsMatch($text, 'error CS\d+')) { break }
            if ($text -match '(?i)Tundra build failed' -and $text -match '(?i)Script Compilation Error for:') { break }
            if ($text -match 'Begin MonoManager ReloadAssembly' -and $text -match 'Domain Reload Profiling') { break }
            if ([DateTime]::UtcNow -ge $deadline) { break }
            Start-Sleep -Milliseconds ([int][Math]::Max(20, $interval * 1000))
        }
        $combined = $delta + "`n" + [string]$process.Stdout
        if ($attempts -gt 1) { $logText += "--- attempt $attempts ---`n" }
        $logText += $delta
        if ([regex]::IsMatch($combined, 'error CS\d+')) {
            $verdict = 'compile-errors'; $errorCode = 'compile-errors'
            $detail = Get-OrchRecipeCompileErrorDetail $combined
            break
        }
        $cscCrash = ($combined -match '(?i)Tundra build failed' -and $combined -match '(?i)Script Compilation Error for:')
        if ($cscCrash) {
            if ($attempts -ge 2) { $verdict = 'csc-crash'; $errorCode = 'csc-crash'; $detail = 'csc crashed twice'; break }
            continue
        }
        if ($combined -match 'Begin MonoManager ReloadAssembly' -and $combined -match 'Domain Reload Profiling') {
            $verdict = 'passed'; $errorCode = ''
            $detail = "exit=$($process.ExitCode) stdout=" + ([string]$process.Stdout).Trim()
            if ($detail.Length -gt 800) { $detail = $detail.Substring(0, 800) }
            break
        }
        $verdict = 'no-reload'; $errorCode = 'no-reload'
        $detail = "no reload markers within ${wait}s"
        break
    }
    if (-not $lastProcess.Started) { $verdict = 'process-start'; $errorCode = 'process-start'; $detail = 'process did not start' }
    $deltaPath = Join-Path $RunDir 'editor-log-delta.txt'
    Write-OrchRecipeTextArtifact $deltaPath $logText
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.offset' $true ([string]$offset)))
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.attempts' $true ([string]$attempts)))
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.verdict' ($verdict -eq 'passed') $verdict))
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.cli-exit' $true ("exit=" + [string]$lastProcess.ExitCode)))
    $stdoutDetail = [string]$lastProcess.Stdout
    if ($stdoutDetail.Length -gt 800) { $stdoutDetail = $stdoutDetail.Substring(0, 800) }
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.stdout' $true $stdoutDetail))
    [void]$checks.Add((New-OrchRecipeCheck 'recompile.detail' $true $detail))
    $status = 'passed'; if ($verdict -ne 'passed') { $status = 'failed' }
    $endUtc = Get-OrchRecipeUtcNow
    $TotalClock.Stop()
    $result = New-OrchRecipeResultRecord -Status $status -ErrorCode $errorCode -Checks @($checks) `
        -Gate $GateRecord -RecipeId $Recipe.id -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $lastProcess -TotalMs ([int]$TotalClock.ElapsedMilliseconds) -ValidationMs 0 `
        -StartUtc $RunStartUtc -EndUtc $endUtc -StdoutPath $StdoutPath -StderrPath $StderrPath -ReportPath $null `
        -ResultPath $ResultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
    $result.recompile = [ordered]@{
        logPath = $logPath; offset = [long]$offset; attempts = [int]$attempts; verdict = $verdict; detail = $detail
    }
    $result.planSha256After = Get-OrchRecipeSha256 $PlanPath
    $result.planUnchanged = ($result.planSha256After -ceq $PlanHashBefore)
    Write-OrchRecipeNewTextFile $ResultPath ($result | ConvertTo-Json -Depth 12)
    return [pscustomobject]@{ Result = $result; ExitCode = (Get-OrchRecipeExitCode $status) }
}

