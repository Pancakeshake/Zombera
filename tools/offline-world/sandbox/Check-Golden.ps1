param(
    [int]$Seed = 1,
    [int]$Days = 7,
    [switch]$Update,
    [switch]$Build
)

# Check-Golden.ps1 — runs the sandbox twice into unique temp directories with timing OFF (tickMs would
# make the metrics non-deterministic) and requires identical SHA-256 for metrics.ndjson, summary.json and
# every frame PNG. It then compares the same run against the committed golden/seed-1.json. Exit 8 on
# mismatch.
#
# Concurrency: the golden check uses the same build-once plumbing as Run-Sandbox.ps1 (Sandbox.Build.ps1)
# and never calls `dotnet run` or builds into a shared bin\obj\. A source change produces a new immutable
# .build\ folder and only repoints .build\current.txt atomically, so a sandbox run that is already
# executing keeps its own complete folder and is never handed a half-written DLL.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Sandbox.Build.ps1')

$goldenPath = Join-Path $PSScriptRoot ('golden\seed-' + $Seed + '.json')
$dll = Get-SandboxDll -Force:$Build

function Get-Sha256([string]$path) {
    (Get-FileHash -Path $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Compare-Tree([string]$a, [string]$b) {
    $aMetrics = Get-Sha256 (Join-Path $a 'metrics.ndjson')
    $bMetrics = Get-Sha256 (Join-Path $b 'metrics.ndjson')
    if ($aMetrics -ne $bMetrics) { return "metrics SHA differs: $aMetrics vs $bMetrics" }
    $aSummary = Get-Sha256 (Join-Path $a 'summary.json')
    $bSummary = Get-Sha256 (Join-Path $b 'summary.json')
    if ($aSummary -ne $bSummary) { return "summary SHA differs: $aSummary vs $bSummary" }

    $aFrames = @(Get-ChildItem (Join-Path $a 'frames') -Filter *.png | Sort-Object Name)
    $bFrames = @(Get-ChildItem (Join-Path $b 'frames') -Filter *.png | Sort-Object Name)
    if ($aFrames.Count -ne $bFrames.Count) { return "frame count differs: $($aFrames.Count) vs $($bFrames.Count)" }
    for ($i = 0; $i -lt $aFrames.Count; $i++) {
        if ($aFrames[$i].Name -ne $bFrames[$i].Name) { return "frame name differs at $i" }
        if ((Get-Sha256 $aFrames[$i].FullName) -ne (Get-Sha256 $bFrames[$i].FullName)) {
            return "frame SHA differs: $($aFrames[$i].Name)"
        }
    }

    return $null
}

function Compare-Golden([string]$runDir, [string]$path) {
    if (-not (Test-Path $path)) { return "golden file missing: $path" }
    $golden = Get-Content $path -Raw | ConvertFrom-Json
    $summary = Get-Content (Join-Path $runDir 'summary.json') -Raw | ConvertFrom-Json
    $metricsSha = Get-Sha256 (Join-Path $runDir 'metrics.ndjson')
    $summarySha = Get-Sha256 (Join-Path $runDir 'summary.json')
    if ($golden.metricsSha256 -ne $metricsSha) { return "golden metrics SHA differs" }
    if ($golden.summarySha256 -ne $summarySha) { return "golden summary SHA differs" }
    if ($golden.cities -ne $summary.totals.cities) { return "golden city count differs" }
    if ($golden.records -ne $summary.totals.records) { return "golden record count differs" }
    if ($golden.frameCount -ne @(Get-ChildItem (Join-Path $runDir 'frames') -Filter *.png).Count) {
        return "golden frame count differs"
    }
    foreach ($goldenCity in $golden.perCity) {
        $city = $summary.cities | Where-Object { $_.id -eq $goldenCity.id }
        if ($null -eq $city) { return "golden city missing from run: $($goldenCity.id)" }
        if ($goldenCity.persons -ne $city.persons) { return "golden persons differ: $($goldenCity.id)" }
        if ($goldenCity.houses -ne $city.houses) { return "golden houses differ: $($goldenCity.id)" }
        if ($goldenCity.citySeed -ne $city.citySeed) { return "golden citySeed differs: $($goldenCity.id)" }
        foreach ($field in @('alive','sheltering','infected','collapsed','turned','dead','fled','frontCells')) {
            if ($goldenCity.day3.$field -ne $city.day3.$field) { return "golden day3.$field differs: $($goldenCity.id)" }
            if ($goldenCity.day7.$field -ne $city.day7.$field) { return "golden day7.$field differs: $($goldenCity.id)" }
        }
    }
    return $null
}

# Unique temp directories per process: two chats may run Check-Golden at the same time, and two runs of
# the same check must never read each other's output.
$first = Join-Path ([System.IO.Path]::GetTempPath()) ('sandbox-golden-a-' + [guid]::NewGuid().ToString('N'))
$second = Join-Path ([System.IO.Path]::GetTempPath()) ('sandbox-golden-b-' + [guid]::NewGuid().ToString('N'))
try {
    $runArguments = @($dll, '--seed', $Seed, '--days', $Days, '--out', $first)
    & dotnet @runArguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "sandbox run A failed with exit $LASTEXITCODE" }
    $runArguments = @($dll, '--seed', $Seed, '--days', $Days, '--out', $second)
    & dotnet @runArguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "sandbox run B failed with exit $LASTEXITCODE" }

    $treeError = Compare-Tree $first $second
    if ($treeError) { Write-Host "GOLDEN FAIL: $treeError"; exit 8 }

    if ($Update) {
        $runArguments = @($dll, '--seed', $Seed, '--days', $Days, '--out', $first, '--write-golden', $goldenPath)
        & dotnet @runArguments | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "golden write failed with exit $LASTEXITCODE" }
        Write-Host "GOLDEN UPDATED: $goldenPath"
        exit 0
    }

    $goldenError = Compare-Golden $first $goldenPath
    if ($goldenError) { Write-Host "GOLDEN FAIL: $goldenError"; exit 8 }

    $frames = @(Get-ChildItem (Join-Path $first 'frames') -Filter *.png).Count
    Write-Host "GOLDEN PASS seed=$Seed days=$Days frames=$frames metrics=$(Get-Sha256 (Join-Path $first 'metrics.ndjson'))"
    exit 0
}
finally {
    Remove-Item -Recurse -Force $first, $second -ErrorAction SilentlyContinue
}
