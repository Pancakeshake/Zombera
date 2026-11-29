# Sandbox.Build.ps1 — shared build/runtime plumbing for the offline sandbox. Dot-source it; do not run it.
#
# WHY THIS EXISTS: several chats may run the sandbox at the same time. `dotnet run` rebuilds into the
# shared bin\obj\ on every call, so two calls collide on a locked file or a half-written DLL. Here a
# build happens only when a compiled source is newer than the built DLL, it is serialised by a named
# mutex, and it produces an immutable versioned folder under .build\ whose pointer is swapped atomically.
# A run resolves that folder once and executes `dotnet <dll>` from it, so a rebuild can never hand a
# running process a partially written DLL — it gets a new folder instead.
#
# The source stamp (sources.txt, written by the Sandbox.csproj WriteSandboxSourceStamp target) lists
# every compiled file including the product sources linked from Assets\, which is the only reliable way
# to know that e.g. OutbreakGate.cs changed without duplicating the csproj link list here.

$ErrorActionPreference = 'Stop'

$script:SandboxRoot = $PSScriptRoot
$script:SandboxProject = Join-Path $script:SandboxRoot 'Sandbox.csproj'
$script:SandboxBuildRoot = Join-Path $script:SandboxRoot '.build'
$script:SandboxCurrentFile = Join-Path $script:SandboxBuildRoot 'current.txt'
$script:SandboxBuildLog = Join-Path $script:SandboxBuildRoot 'build.log'
$script:SandboxDllName = 'Zombera.OfflineSandbox.dll'
$script:SandboxOutRoot = [System.IO.Path]::GetFullPath(
    (Join-Path $script:SandboxRoot '..\..\..\artifacts\offline-world\sandbox\out'))
$script:SandboxBuildTimeoutSeconds = 600

# A per-checkout mutex name: two copies of the repo must not serialise each other, but two chats in
# this checkout must. Global\ so it also works across terminal sessions; fall back to Local\ if the
# environment forbids creating a global kernel object.
$sha1 = [System.Security.Cryptography.SHA1]::Create()
$hashBytes = $sha1.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($script:SandboxRoot.ToLowerInvariant()))
$sha1.Dispose()
$script:SandboxMutexSuffix = -join ($hashBytes[0..5] | ForEach-Object { $_.ToString('x2') })
$script:SandboxMutexName = 'Global\Zombera.OfflineSandbox.Build.' + $script:SandboxMutexSuffix

function New-SandboxBuildMutex {
    try {
        return [System.Threading.Mutex]::new($false, $script:SandboxMutexName)
    }
    catch [System.UnauthorizedAccessException] {
        $script:SandboxMutexName = 'Local\Zombera.OfflineSandbox.Build.' + $script:SandboxMutexSuffix
        Write-Host "BUILD note: global mutex refused; using $($script:SandboxMutexName)"
        return [System.Threading.Mutex]::new($false, $script:SandboxMutexName)
    }
}

function Get-SandboxBuildInfo {
    # Reads .build\current.txt and decides whether that build is still current. "Current" means the DLL
    # exists, its source stamp exists, and no stamped source is newer than the DLL.
    $info = [pscustomobject]@{
        VersionDir = $null
        Dll        = $null
        UpToDate   = $false
        Reason     = 'no build yet'
    }

    if (-not (Test-Path -LiteralPath $script:SandboxCurrentFile)) { return $info }
    $version = (Get-Content -LiteralPath $script:SandboxCurrentFile -Raw).Trim()
    if (-not $version) { $info.Reason = 'current.txt is empty'; return $info }

    $versionDir = Join-Path $script:SandboxBuildRoot $version
    $dll = Join-Path $versionDir $script:SandboxDllName
    $stamp = Join-Path $versionDir 'sources.txt'
    $info.VersionDir = $versionDir
    $info.Dll = $dll

    if (-not (Test-Path -LiteralPath $dll)) { $info.Reason = "built DLL missing: $dll"; return $info }
    if (-not (Test-Path -LiteralPath $stamp)) { $info.Reason = 'source stamp missing; rebuild to record it'; return $info }

    $dllTime = (Get-Item -LiteralPath $dll).LastWriteTimeUtc
    foreach ($line in Get-Content -LiteralPath $stamp) {
        $path = $line.Trim()
        if (-not $path) { continue }
        if ($path.StartsWith('?')) {
            # An optional source that was absent at build time; if it exists now, the build lacks it.
            if (Test-Path -LiteralPath $path.Substring(1)) { $info.Reason = "optional source appeared: $($path.Substring(1))"; return $info }
            continue
        }
        $item = Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if ($null -eq $item) { $info.Reason = "source no longer exists: $path"; return $info }
        if ($item.LastWriteTimeUtc -gt $dllTime) {
            $info.Reason = "source newer than the DLL: $path"
            return $info
        }
    }

    $info.UpToDate = $true
    $info.Reason = 'sources unchanged'
    return $info
}

function Wait-SandboxBuildMutex {
    param(
        [System.Threading.Mutex]$Mutex,
        [TimeSpan]$Timeout
    )
    try {
        return $Mutex.WaitOne($Timeout)
    }
    catch [System.Threading.AbandonedMutexException] {
        Write-Host 'BUILD note: previous build owner died; taking over its mutex.'
        return $true
    }
}

function Start-SandboxBuild {
    param([string]$Reason)
    $version = 'v-' + (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssfffZ') + '-p' + $PID + '-' +
        ([guid]::NewGuid().ToString('N').Substring(0, 4))
    $staging = Join-Path $script:SandboxBuildRoot ('.staging-p' + $PID + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $stamp = Join-Path $staging 'sources.txt'
    New-Item -ItemType Directory -Force -Path $staging | Out-Null

    Write-Host "BUILD start pid=$PID reason=$Reason"
    $started = Get-Date
    $startedUtc = $started.ToUniversalTime()
    $buildArguments = @(
        'build', $script:SandboxProject, '-c', 'Release', '--nologo', '-v', 'minimal',
        '-o', $staging, ('-p:SandboxSourceStamp=' + $stamp)
    )
    $output = & dotnet @buildArguments 2>&1
    $exitCode = $LASTEXITCODE
    $seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)

    $logLines = @("[" + $startedUtc.ToString('o') + "] BUILD start pid=$PID reason=$Reason")
    foreach ($line in $output) { $logLines += ('  ' + $line.ToString()) }
    $logLines | Add-Content -LiteralPath $script:SandboxBuildLog

    if ($exitCode -ne 0) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
        Add-Content -LiteralPath $script:SandboxBuildLog -Value "BUILD failed pid=$PID exit=$exitCode"
        throw "sandbox build failed (exit $exitCode); see $($script:SandboxBuildLog)"
    }
    if (-not (Test-Path -LiteralPath $stamp)) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
        Add-Content -LiteralPath $script:SandboxBuildLog -Value "BUILD failed pid=$PID exit=0 missing source stamp"
        throw "sandbox build produced no source stamp at $stamp; the WriteSandboxSourceStamp target did not run"
    }

    # Move the complete folder into place under its final name. Renames within one volume are atomic, so
    # the version folder is either absent or complete; the pointer below is what publishes it.
    $versionDir = Join-Path $script:SandboxBuildRoot $version
    Move-Item -LiteralPath $staging -Destination $versionDir

    # Publish atomically: write a temp pointer, then File.Replace it over current.txt. A reader can only
    # ever see the old complete build or the new complete build.
    $tempPointer = Join-Path $script:SandboxBuildRoot ('current.p' + $PID + '.' + [guid]::NewGuid().ToString('N').Substring(0, 4) + '.tmp')
    [System.IO.File]::WriteAllText($tempPointer, $version, (New-Object System.Text.UTF8Encoding($false)))
    if (Test-Path -LiteralPath $script:SandboxCurrentFile) {
        # A run may be opening current.txt at this instant; File.Replace needs delete access to the old
        # pointer, so retry instead of failing a build over a milliseconds-wide read.
        $published = $false
        for ($attempt = 0; $attempt -lt 50; $attempt++) {
            try {
                [System.IO.File]::Replace($tempPointer, $script:SandboxCurrentFile, [NullString]::Value)
                $published = $true
                break
            }
            catch [System.IO.IOException] {
                Start-Sleep -Milliseconds 100
            }
        }
        if (-not $published) {
            Move-Item -LiteralPath $tempPointer -Destination $script:SandboxCurrentFile -Force
        }
    }
    else {
        Move-Item -LiteralPath $tempPointer -Destination $script:SandboxCurrentFile
    }

    Add-Content -LiteralPath $script:SandboxBuildLog -Value "BUILD done pid=$PID version=$version seconds=$seconds"
    Write-Host "BUILD done pid=$PID version=$version seconds=$seconds"

    return (Get-SandboxBuildInfo)
}

function Get-SandboxDll {
    # Ensures a current build exists and returns the absolute path to its DLL. This never runs the
    # sandbox: it publishes a complete build folder that the caller executes as `dotnet <dll>`, so no
    # run ever executes a shared bin\ output that another build could be rewriting.
    param([switch]$Force)

    $state = Get-SandboxBuildInfo
    if ($state.UpToDate -and -not $Force) {
        Write-Host ("BUILD reuse " + (Split-Path -Leaf $state.VersionDir) + " (sources unchanged)")
        return $state.Dll
    }

    New-Item -ItemType Directory -Force -Path $script:SandboxBuildRoot | Out-Null
    $mutex = New-SandboxBuildMutex
    $acquired = $false
    try {
        $acquired = Wait-SandboxBuildMutex -Mutex $mutex -Timeout ([TimeSpan]::Zero)
        if (-not $acquired) {
            Write-Host ("BUILD wait pid=$PID (another chat is building; waiting on mutex " +
                $script:SandboxMutexName + " for up to " + $script:SandboxBuildTimeoutSeconds + " s)")
            $acquired = Wait-SandboxBuildMutex -Mutex $mutex `
                -Timeout ([TimeSpan]::FromSeconds($script:SandboxBuildTimeoutSeconds))
            if (-not $acquired) {
                throw "timed out after $($script:SandboxBuildTimeoutSeconds) s waiting for the sandbox build mutex"
            }
            Write-Host "BUILD acquired pid=$PID (the other chat finished building)"
        }

        # Re-check inside the lock: whoever held it may have just built exactly these sources, in which
        # case this process waits but does not build.
        $state = Get-SandboxBuildInfo
        if ($state.UpToDate -and -not $Force) {
            Write-Host ("BUILD reuse " + (Split-Path -Leaf $state.VersionDir) +
                " (reused the build published while waiting)")
            return $state.Dll
        }
        if ($Force -and $state.UpToDate) {
            $state = [pscustomobject]@{
                VersionDir = $state.VersionDir; Dll = $state.Dll; UpToDate = $false
                Reason = 'forced by -Build'
            }
        }

        $built = Start-SandboxBuild -Reason $state.Reason
        if (-not (Test-Path -LiteralPath $built.Dll)) { throw "build completed but $($built.Dll) is missing" }
        return $built.Dll
    }
    finally {
        if ($acquired) {
            try { $mutex.ReleaseMutex() } catch { }
        }
        $mutex.Dispose()
    }
}

function New-SandboxRunId {
    # UTC timestamp + PID + 4 random hex, e.g. 20260205T142233Z-p12345-a1b2. Unique without coordination.
    $utc = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
    $random = -join (1..4 | ForEach-Object { '0123456789abcdef'[(Get-Random -Maximum 16)] })
    return $utc + '-p' + $PID + '-' + $random
}

function New-SandboxRunDirectory {
    param([int]$Seed)
    $runId = New-SandboxRunId
    return (Join-Path (Join-Path $script:SandboxOutRoot ('seed-' + $Seed)) $runId)
}
