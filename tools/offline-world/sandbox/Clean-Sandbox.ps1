param(
    [double]$OlderThanHours = 24,
    [switch]$DryRun
)

# Clean-Sandbox.ps1 — prune this sandbox's per-run output folders (and superseded build versions).
#
# Every run leaves its own artifacts\offline-world\sandbox\out\seed-<n>\<runId>\ behind on purpose: the
# folder is the run's evidence, and two chats must never overwrite each other. Nothing deletes them
# automatically, so prune them when they age out:
#
#   powershell -NoProfile -File tools\offline-world\sandbox\Clean-Sandbox.ps1 -OlderThanHours 24 -DryRun
#   powershell -NoProfile -File tools\offline-world\sandbox\Clean-Sandbox.ps1 -OlderThanHours 24
#
# Only directories whose name is a run id (<UTC timestamp>-p<pid>-<4 hex>) and whose last write is older
# than the cutoff are removed. Old .build\v-* folders are removed only when they are not the version the
# current.txt pointer names and are older than the cutoff; folders still mapped by a running process are
# skipped. A --source-root build root (.build\src-<hash8>\) is pruned the same way against its own
# pointer. Legacy files that sit directly in out\seed-<n>\ are not touched.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Sandbox.Build.ps1')

$cutoff = (Get-Date).ToUniversalTime().AddHours(-$OlderThanHours)
$removed = 0
$freed = 0L

function Remove-OldTree([System.IO.DirectoryInfo]$directory) {
    $bytes = 0L
    foreach ($file in Get-ChildItem -LiteralPath $directory.FullName -Recurse -File -ErrorAction SilentlyContinue) {
        $bytes += $file.Length
    }
    if ($DryRun) {
        Write-Host ("DRY-RUN would remove " + $directory.FullName + " (" + $bytes + " bytes)")
        return
    }
    try {
        Remove-Item -LiteralPath $directory.FullName -Recurse -Force -ErrorAction Stop
        Write-Host ("removed " + $directory.FullName + " (" + $bytes + " bytes)")
        $script:removed++
        $script:freed += $bytes
    }
    catch {
        Write-Host ("skipped (in use) " + $directory.FullName)
    }
}

$runIdPattern = '^\d{8}T\d{6}Z-p\d+-[0-9a-f]{4}$'
if (Test-Path -LiteralPath $script:SandboxOutRoot) {
    foreach ($seedDir in Get-ChildItem -LiteralPath $script:SandboxOutRoot -Directory -Filter 'seed-*') {
        foreach ($runDir in Get-ChildItem -LiteralPath $seedDir.FullName -Directory) {
            if ($runDir.Name -notmatch $runIdPattern) { continue }
            if ($runDir.LastWriteTimeUtc -ge $cutoff) { continue }
            Remove-OldTree $runDir
        }
    }
}

if (Test-Path -LiteralPath $script:SandboxBuildRoot) {
    # Brief 49: a --source-root build keeps its own immutable versions under .build\src-<hash8>\ with its
    # own current.txt. Prune those too, using each root's own pointer so its live version is never removed.
    $buildRoots = @($script:SandboxBuildRoot)
    $buildRoots += @(Get-ChildItem -LiteralPath $script:SandboxBuildRoot -Directory -Filter 'src-*' |
        ForEach-Object { $_.FullName })
    foreach ($buildRoot in $buildRoots) {
        $rootPointer = Join-Path $buildRoot 'current.txt'
        $rootCurrent = $null
        if (Test-Path -LiteralPath $rootPointer) {
            $rootCurrent = (Get-Content -LiteralPath $rootPointer -Raw).Trim()
        }
        foreach ($buildDir in Get-ChildItem -LiteralPath $buildRoot -Directory) {
            if ($buildDir.Name -eq $rootCurrent) { continue }
            $isVersion = $buildDir.Name -like 'v-*'
            $isStaging = $buildDir.Name -like '.staging-*'
            if (-not ($isVersion -or $isStaging)) { continue }
            if ($buildDir.LastWriteTimeUtc -ge $cutoff) { continue }
            Remove-OldTree $buildDir
        }
    }
}

if ($DryRun) {
    Write-Host "DRY-RUN complete: nothing removed (cutoff $($cutoff.ToString('o')))"
}
else {
    Write-Host ("CLEAN complete: removed $script:removed folders, $script:freed bytes (cutoff " +
        $cutoff.ToString('o') + ")")
}
