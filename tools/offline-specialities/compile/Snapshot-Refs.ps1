#requires -Version 5.1
<#
    Make a PRIVATE, read-only reference snapshot for the Specialities offline compile.

    Reads (never writes) A:\Zombera\Library\ScriptAssemblies. Another chat may recompile that folder
    at any moment, which would lock DLLs and, worse, mix two compile generations in one snapshot. So:

      1. poll every DLL's name + mtime + length until NOTHING changed for -QuietSeconds (30 s),
         capped at -MaxWaitSeconds (5 min);
      2. copy every *.dll into <OutRoot>\<yyyyMMdd-HHmmss>\ with retry on IOException;
      3. re-read the source signature after the copy; if anything changed during the copy, throw the
         incomplete snapshot away and redo the whole wait+copy (up to -CopyAttempts rounds);
      4. copy the engine/package DLLs the old snapshot holds but Library does not (they do not change);
      5. record source mtime + sha256 + origin for every file in snapshot.json (written LAST, so a
         half-written folder is never picked up by Build-Specialities.ps1).

    No handle is held open: File.Copy and File.OpenRead both close before the next step.

    Usage:
        powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-specialities\compile\Snapshot-Refs.ps1
        ... -QuietSeconds 30 -MaxWaitSeconds 300 -CopyAttempts 3

    Prints one line at the end:  snapshot: <absolute path>
    Exit codes: 0 = snapshot complete, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [string]$OutRoot = '',
    [string]$SourceDir = 'A:\Zombera\Library\ScriptAssemblies',
    [string]$LegacyRefsDir = 'A:\Zombera\tools\offline-world\compile\refs',
    [int]$QuietSeconds = 30,
    [int]$MaxWaitSeconds = 300,
    [int]$CopyAttempts = 3
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

if (-not $OutRoot) { $OutRoot = Join-Path $PSScriptRoot 'refs' }
$OutRoot = [System.IO.Path]::GetFullPath($OutRoot)

function Get-SourceSignature {
    param([string]$Directory)
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($file in @(Get-ChildItem $Directory -Filter *.dll -File -ErrorAction Stop | Sort-Object Name)) {
        $parts.Add(('{0}|{1}|{2}' -f $file.Name, $file.LastWriteTimeUtc.Ticks, $file.Length))
    }
    return ($parts -join "`n")
}

function Copy-WithRetry {
    param([string]$Source, [string]$Destination, [int]$Attempts = 6)
    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        try {
            [System.IO.File]::Copy($Source, $Destination, $true)
            return
        }
        catch [System.IO.IOException] {
            if ($attempt -eq $Attempts) { throw }
            Start-Sleep -Milliseconds (250 * $attempt)
        }
        catch [System.UnauthorizedAccessException] {
            if ($attempt -eq $Attempts) { throw }
            Start-Sleep -Milliseconds (250 * $attempt)
        }
    }
}

function Get-Sha256 {
    param([string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        try { return ([System.BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
        finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

function Wait-Quiescent {
    param([string]$Directory, [int]$Quiet, [int]$Cap)

    $started = Get-Date
    $signature = Get-SourceSignature $Directory
    $lastChange = Get-Date
    while ($true) {
        Start-Sleep -Milliseconds 1500
        $current = Get-SourceSignature $Directory
        if ($current -ne $signature) {
            $signature = $current
            $lastChange = Get-Date
        }
        $quietFor = ((Get-Date) - $lastChange).TotalSeconds
        if ($quietFor -ge $Quiet) {
            return [pscustomobject]@{
                Signature = $signature
                QuietSeconds = [math]::Round($quietFor, 1)
                WaitedSeconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)
            }
        }
        if (((Get-Date) - $started).TotalSeconds -ge $Cap) {
            throw ("Library\ScriptAssemblies did not stay quiet for {0}s within {1}s (last change {2:N1}s ago). Refusing an unstable snapshot." -f $Quiet, $Cap, $quietFor)
        }
    }
}

function New-SnapshotDirectory {
    param([string]$Root)
    if (-not (Test-Path $Root)) { New-Item -ItemType Directory -Force -Path $Root | Out-Null }
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
    $candidate = Join-Path $Root $stamp
    $suffix = 1
    while (Test-Path $candidate) {
        $suffix++
        $candidate = Join-Path $Root ($stamp + '-' + $suffix)
    }
    New-Item -ItemType Directory -Force -Path $candidate | Out-Null
    return $candidate
}

$exitCode = 2
try {
    if (-not (Test-Path $SourceDir)) { throw "Reference source missing: $SourceDir" }
    if (-not (Test-Path $LegacyRefsDir)) { throw "Legacy snapshot missing: $LegacyRefsDir" }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }

    $liveFiles = @(Get-ChildItem $SourceDir -Filter *.dll -File)
    if ($liveFiles.Count -eq 0) { throw "No DLLs in $SourceDir" }

    $attempt = 0
    $snapshotDir = $null
    $quietInfo = $null
    while ($true) {
        $attempt++
        $quietInfo = Wait-Quiescent $SourceDir $QuietSeconds $MaxWaitSeconds
        $before = Get-SourceSignature $SourceDir
        $snapshotDir = New-SnapshotDirectory $OutRoot

        $copied = 0
        foreach ($file in @(Get-ChildItem $SourceDir -Filter *.dll -File | Sort-Object Name)) {
            Copy-WithRetry $file.FullName (Join-Path $snapshotDir $file.Name)
            $copied++
        }
        Write-Host ("snapshot attempt {0}: copied {1} LIVE DLL(s) in {2:N1}s" -f $attempt, $copied, ((Get-Date) - (Get-Item $snapshotDir).CreationTime).TotalSeconds)

        $after = Get-SourceSignature $SourceDir
        if ($after -eq $before) { break }

        Write-Host '  source changed during copy; discarding this snapshot and redoing'
        Remove-Item -Recurse -Force $snapshotDir
        $snapshotDir = $null
        if ($attempt -ge $CopyAttempts) {
            throw ("Library\ScriptAssemblies changed during {0} consecutive copy attempts; cannot take a consistent snapshot." -f $CopyAttempts)
        }
    }

    # Engine / package DLLs that Library does not hold (they do not change) come from the old refs.
    $liveNames = @{}
    foreach ($file in @(Get-ChildItem $SourceDir -Filter *.dll -File)) { $liveNames[$file.Name] = $true }
    $legacyCopied = 0
    foreach ($file in @(Get-ChildItem $LegacyRefsDir -Filter *.dll -File | Sort-Object Name)) {
        if ($liveNames.ContainsKey($file.Name)) { continue }
        Copy-WithRetry $file.FullName (Join-Path $snapshotDir $file.Name)
        $legacyCopied++
    }

    $records = New-Object System.Collections.Generic.List[object]
    foreach ($file in @(Get-ChildItem $snapshotDir -Filter *.dll -File | Sort-Object Name)) {
        $origin = 'live'
        $sourcePath = Join-Path $SourceDir $file.Name
        if (-not (Test-Path $sourcePath)) {
            $origin = 'legacy-refs'
            $sourcePath = Join-Path $LegacyRefsDir $file.Name
        }
        $sourceItem = Get-Item $sourcePath
        $records.Add([pscustomobject]@{
            name = $file.Name
            origin = $origin
            sourceMtimeUtc = $sourceItem.LastWriteTimeUtc.ToString('o')
            bytes = $file.Length
            sha256 = Get-Sha256 $file.FullName
        })
    }

    $snapshot = [pscustomobject]@{
        stamp = (Split-Path $snapshotDir -Leaf)
        createdAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        snapshotPath = $snapshotDir
        liveSource = $SourceDir
        legacySource = $LegacyRefsDir
        quietSeconds = $QuietSeconds
        observedQuietSeconds = $quietInfo.QuietSeconds
        waitedSeconds = $quietInfo.WaitedSeconds
        copyAttempts = $attempt
        liveDlls = $liveFiles.Count
        legacyDlls = $legacyCopied
        totalDlls = $records.Count
        files = $records.ToArray()
    }
    $snapshotPath = Join-Path $snapshotDir 'snapshot.json'
    $json = $snapshot | ConvertTo-Json -Depth 5
    [System.IO.File]::WriteAllText($snapshotPath, $json, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ("snapshot complete: {0} DLL(s), {1} from LIVE, {2} from legacy refs, quiet {3:N1}s" -f $records.Count, $liveFiles.Count, $legacyCopied, $quietInfo.QuietSeconds)
    Write-Host ('snapshot: ' + $snapshotDir)
    $exitCode = 0
}
catch {
    Write-Host ('HARNESS FAILURE: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = 2
}

exit $exitCode
