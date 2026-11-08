# OrchRecipeProcess.ps1 - bounded child execution with original-identity timeout stops.
# Raw stdout/stderr are kept in the private run directory; summaries never contain them.

function Get-OrchRecipeRepoRoot {
    return (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
}

function Get-OrchRecipeTestStateRoot {
    return (Join-Path (Get-OrchRecipeRepoRoot) 'test-state')
}

function Resolve-OrchRecipeExecutable {
    param($Recipe, [string] $TestExecutorPath, [string] $StateRoot)
    $testRoot = Get-OrchRecipeTestStateRoot
    if (Test-OrchUnderTestState $StateRoot) {
        # Fail closed for every test store. A valid fake booking is not permission to select
        # an installed Unity or Blender; the only accepted executable is an explicit fake
        # under this lab's test-state.
        if ([string]::IsNullOrWhiteSpace($TestExecutorPath)) {
            throw 'test-state root requires an explicit -TestExecutorPath inside the lab test-state'
        }
        $full = ConvertTo-OrchRecipeAbsolutePath $TestExecutorPath 'TestExecutorPath'
        if (-not (Test-OrchRecipeUnder $full $testRoot)) { throw 'test executor must be under the lab test-state' }
        if (-not [IO.File]::Exists($full)) { throw "test executor not found: $full" }
        return $full
    }
    if (-not [string]::IsNullOrWhiteSpace($TestExecutorPath)) {
        throw 'test executor injection is allowed only with an ownlab test-state root'
    }
    if ([string]$Recipe.kind -eq 'unity') {
        $known = Join-Path $env:LOCALAPPDATA 'Unity\bin\unity.exe'
        if ([IO.File]::Exists($known)) { return $known }
        $cmd = Get-Command unity -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace([string]$cmd.Source)) { return [string]$cmd.Source }
        throw 'unity CLI was not found at the known installation path or on PATH'
    }
    $blender = 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'
    if ([IO.File]::Exists($blender)) { return $blender }
    throw 'Blender 5.1 was not found at the fixed installation path'
}

function Get-OrchRecipeCimCreationUtc {
    param([int] $ProcessId)
    for ($i = 0; $i -lt 5; $i++) {
        try {
            $row = Get-CimInstance Win32_Process -Filter "ProcessId = $ProcessId" -ErrorAction Stop | Select-Object -First 1
            if ($null -ne $row) { return (ConvertTo-OrchProcessTreeTime $row.CreationDate) }
        } catch { }
        Start-Sleep -Milliseconds 50
    }
    return $null
}

function Test-OrchRecipeTimeWithinMicrosecond {
    param($A, $B)
    if ($null -eq $A -or $null -eq $B -or $A -eq [datetime]::MinValue -or $B -eq [datetime]::MinValue) { return $false }
    return ([Math]::Abs($A.Ticks - $B.Ticks) -le 10)
}

function Stop-OrchRecipeTimedOutTree {
    param(
        $Process, [int] $ExpectedPid, $ExpectedCimStartUtc, $ExpectedNetStartUtc,
        $SafeHandle, [bool] $IdentityAvailable
    )
    if ($null -eq $Process) {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'no-process'; Pids = @() }
    }
    try {
        if ($Process.HasExited) {
            return [pscustomobject]@{ Attempted = $false; Result = 'not-needed'; Reason = 'already-exited'; Pids = @() }
        }
    } catch {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'state-unreadable'; Pids = @() }
    }
    if (-not $IdentityAvailable -or $null -eq $ExpectedCimStartUtc -or $null -eq $ExpectedNetStartUtc) {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'identity-missing'; Pids = @() }
    }
    try {
        if ([int]$Process.Id -ne $ExpectedPid) {
            return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'identity-mismatch'; Pids = @() }
        }
        if (-not (Test-OrchRecipeTimeWithinMicrosecond $Process.StartTime.ToUniversalTime() $ExpectedNetStartUtc)) {
            return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'identity-mismatch'; Pids = @() }
        }
    } catch {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'identity-missing'; Pids = @() }
    }
    # Re-read the same PID's CIM creation under the held Process/SafeHandle. A different
    # stamp means this is not the selected tree, even if the PID still exists.
    $cimNow = Get-OrchRecipeCimCreationUtc $ExpectedPid
    if ($null -eq $cimNow) {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'cim-unavailable'; Pids = @() }
    }
    if (-not (Test-OrchRecipeTimeWithinMicrosecond $cimNow $ExpectedCimStartUtc)) {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'identity-mismatch'; Pids = @() }
    }
    if ($null -eq $SafeHandle) {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'handle-missing'; Pids = @() }
    }
    try {
        if ($SafeHandle.IsClosed -or $SafeHandle.IsInvalid) {
            return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'handle-closed'; Pids = @() }
        }
    } catch {
        return [pscustomobject]@{ Attempted = $false; Result = 'unsafe-stop-skipped'; Reason = 'handle-unreadable'; Pids = @() }
    }
    # Identity is verified against the original Process/SafeHandle and the original CIM
    # creation stamp. The shared helper gets the CIM stamp (lower bound) and no ProcessTable.
    $stopped = @(Stop-OrchProcessTree -RootId $ExpectedPid -StartedAfter $ExpectedCimStartUtc)
    return [pscustomobject]@{ Attempted = $true; Result = 'stopped'; Reason = ''; Pids = @($stopped) }
}

function New-OrchRecipeProcessInfo {
    param([string] $Exe, [string[]] $Arguments)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    $argLine = ConvertTo-OrchArgumentString $Arguments
    if ($Exe -match '(?i)\.ps1$') {
        $hostExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $psi.FileName = $hostExe
        $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File ' + (Quote-OrchProcessArg $Exe)
        if ($argLine) { $psi.Arguments += ' ' + $argLine }
    } elseif ($Exe -match '(?i)\.(cmd|bat)$') {
        $psi.FileName = Join-Path $env:SystemRoot 'System32\cmd.exe'
        $psi.Arguments = '/d /c ' + (Quote-OrchProcessArg $Exe)
        if ($argLine) { $psi.Arguments += ' ' + $argLine }
    } elseif ($Exe -match '(?i)\.js$') {
        $node = Get-Command node -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $node) { throw 'node is required for a .js test executor' }
        $psi.FileName = [string]$node.Source
        $psi.Arguments = (Quote-OrchProcessArg $Exe)
        if ($argLine) { $psi.Arguments += ' ' + $argLine }
    } else {
        $psi.FileName = $Exe
        $psi.Arguments = $argLine
    }
    return $psi
}

function Invoke-OrchRecipeProcess {
    param(
        [string] $Exe, [string[]] $Arguments, [string] $WorkingDirectory,
        [int] $TimeoutSeconds, [int] $MaxStdoutBytes, [int] $MaxStderrBytes,
        [string] $TestIdentity = 'normal'
    )
    if (-not [IO.File]::Exists($Exe)) { throw "executable does not exist: $Exe" }
    if (-not [IO.Directory]::Exists($WorkingDirectory)) { throw "working directory does not exist: $WorkingDirectory" }
    $psi = New-OrchRecipeProcessInfo -Exe $Exe -Arguments $Arguments
    $psi.WorkingDirectory = $WorkingDirectory
    $startUtc = Get-OrchRecipeUtcNow
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $outTask = $null; $errTask = $null
    $stdout = ''; $stderr = ''; $stdoutOverflow = $false; $stderrOverflow = $false
    $stdoutTotal = 0L; $stderrTotal = 0L
    $started = $false; $exitCode = $null; $timedOut = $false; $stillRunning = $false
    $identityAvailable = $false; $processId = 0; $startTimeUtc = $null; $netStartUtc = $null; $safeHandle = $null
    $stop = [pscustomobject]@{ Attempted = $false; Result = 'not-attempted'; Reason = ''; Pids = @() }
    $captureError = ''
    try {
        $null = $p.Start()
        $started = $true
        $processId = [int]$p.Id
        try {
            $netStartUtc = $p.StartTime.ToUniversalTime()
            $safeHandle = $p.SafeHandle
        } catch {
            $netStartUtc = $null; $safeHandle = $null
        }
        if ($null -ne $netStartUtc -and $TestIdentity -ne 'missing') {
            $startTimeUtc = Get-OrchRecipeCimCreationUtc $processId
            if ($TestIdentity -eq 'mismatch' -and $null -ne $startTimeUtc) { $startTimeUtc = $startTimeUtc.AddSeconds(1) }
        }
        $handleOk = ($null -ne $safeHandle)
        if ($handleOk) { try { $handleOk = (-not $safeHandle.IsClosed -and -not $safeHandle.IsInvalid) } catch { $handleOk = $false } }
        $identityAvailable = ($handleOk -and (Test-OrchRecipeTimeWithinMicrosecond $netStartUtc $startTimeUtc))
        $p.StandardInput.Close()
        $outTask = Start-OrchToolBoundedStreamRead -Stream $p.StandardOutput.BaseStream -Limit $MaxStdoutBytes
        $errTask = Start-OrchToolBoundedStreamRead -Stream $p.StandardError.BaseStream -Limit $MaxStderrBytes
        $timeoutMs = [Math]::Max(1, $TimeoutSeconds * 1000)
        $remainingMs = [Math]::Max(1, $timeoutMs - [int]$clock.ElapsedMilliseconds)
        $exited = $p.WaitForExit($remainingMs)
        if (-not $exited) {
            $timedOut = $true
            $stop = Stop-OrchRecipeTimedOutTree -Process $p -ExpectedPid $processId -ExpectedCimStartUtc $startTimeUtc `
                -ExpectedNetStartUtc $netStartUtc -SafeHandle $safeHandle -IdentityAvailable $identityAvailable
            $exited = $p.WaitForExit(5000)
            if (-not $exited) { $stillRunning = $true }
        }
        if ($exited) {
            try { $exitCode = [int]$p.ExitCode } catch { $exitCode = $null }
        }
    } catch {
        $captureError = 'process-start-failed'
    }
    $processEndUtc = Get-OrchRecipeUtcNow
    $processDurationMs = [int]$clock.ElapsedMilliseconds

    $outResult = $null; $errResult = $null
    try {
        if ($null -ne $outTask -and $outTask.Wait(5000)) { $outResult = $outTask.Result }
    } catch { $captureError = 'stdout-read-failed' }
    try {
        if ($null -ne $errTask -and $errTask.Wait(5000)) { $errResult = $errTask.Result }
    } catch { $captureError = 'stderr-read-failed' }
    if ($null -eq $outResult -and $null -ne $p) { try { $p.StandardOutput.BaseStream.Dispose() } catch { } }
    if ($null -eq $errResult -and $null -ne $p) { try { $p.StandardError.BaseStream.Dispose() } catch { } }
    if ($null -eq $outResult -and $null -ne $outTask) { try { if ($outTask.Wait(1000)) { $outResult = $outTask.Result } } catch { } }
    if ($null -eq $errResult -and $null -ne $errTask) { try { if ($errTask.Wait(1000)) { $errResult = $errTask.Result } } catch { } }

    if ($null -ne $outResult) {
        $stdout = [Text.Encoding]::UTF8.GetString($outResult.Bytes)
        $stdoutOverflow = [bool]$outResult.Overflow
        $stdoutTotal = [long]$outResult.TotalBytes
    }
    if ($null -ne $errResult) {
        $stderr = [Text.Encoding]::UTF8.GetString($errResult.Bytes)
        $stderrOverflow = [bool]$errResult.Overflow
        $stderrTotal = [long]$errResult.TotalBytes
    }
    try { $p.Dispose() } catch { }
    return [pscustomobject]@{
        Started = $started
        ExitCode = $exitCode
        TimedOut = $timedOut
        StillRunning = $stillRunning
        IdentityAvailable = $identityAvailable
        ProcessId = $processId
        ProcessStartUtc = $startTimeUtc
        ProcessStartNetUtc = $netStartUtc
        ProcessStartObservedUtc = Format-OrchRecipeUtc $startUtc
        ProcessEndObservedUtc = Format-OrchRecipeUtc $processEndUtc
        ProcessDurationMs = $processDurationMs
        Stop = $stop
        Stdout = $stdout
        Stderr = $stderr
        StdoutOverflow = $stdoutOverflow
        StderrOverflow = $stderrOverflow
        StdoutTotalBytes = $stdoutTotal
        StderrTotalBytes = $stderrTotal
        CaptureError = $captureError
    }
}

function Write-OrchRecipeStreamEvidence {
    param([string] $RunDir, $ProcessResult)
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText((Join-Path $RunDir 'stdout.txt'), [string]$ProcessResult.Stdout, $utf8)
    [IO.File]::WriteAllText((Join-Path $RunDir 'stderr.txt'), [string]$ProcessResult.Stderr, $utf8)
    $meta = [ordered]@{
        stdoutBytes = [long]$ProcessResult.StdoutTotalBytes
        stderrBytes = [long]$ProcessResult.StderrTotalBytes
        stdoutOverflow = [bool]$ProcessResult.StdoutOverflow
        stderrOverflow = [bool]$ProcessResult.StderrOverflow
        retainedStdoutBytes = [Text.Encoding]::UTF8.GetByteCount([string]$ProcessResult.Stdout)
        retainedStderrBytes = [Text.Encoding]::UTF8.GetByteCount([string]$ProcessResult.Stderr)
        captureError = [string]$ProcessResult.CaptureError
    }
    [IO.File]::WriteAllText((Join-Path $RunDir 'streams.json'), ($meta | ConvertTo-Json -Depth 4), $utf8)
}
