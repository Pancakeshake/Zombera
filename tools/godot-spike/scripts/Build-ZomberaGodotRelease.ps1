<#
.SYNOPSIS
  Reproducible Windows x64 Release build, portable data/ staging, and Godot 4.7.2 (.NET 10)
  standalone export pipeline for Zombera.
.DESCRIPTION
  1. Enforces Check-GodotArchitectureGuardrails.ps1 (Pass: true, <500L/file, 0 UnityEngine).
  2. Builds ZomberaGodotSpike.csproj in -c Release (0 errors, 0 warnings).
  3. Stages a self-contained portable data/ bundle (seed, GLBs, interior bindings, UI toolkit)
     plus release-manifest.json into -OutDir.
  4. Detects Godot 4.7.2 .NET export templates at %APPDATA%\Godot\export_templates\4.7.2.stable.mono
     (NEVER silently downloads multi-GB templates).
     - When templates exist: exports Windows Desktop x86_64 Zombera.exe + Zombera.pck and
       runs headless --smoke-test on the standalone executable.
     - When templates are absent: stages Release .NET assemblies, verifies the staged data/
       bundle via Godot --headless -- --smoke-test with ZOMBERA_DATA_DIR=<OutDir>\data, and
       emits exact actionable template installation instructions + JSON summary.
#>
[CmdletBinding()]
param(
    [string]$OutDir = "A:\ZomberaTemp\godot-release",
    [string]$SeedName = "wb-par-seed-1",
    [string]$RepoRoot = "",
    [switch]$IncludeKits,
    [switch]$SkipSmokeTest
)

$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $PSScriptRoot
$godotConsole = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$templateDir = Join-Path $env:APPDATA 'Godot\export_templates\4.7.2.stable.mono'
$templateExe = Join-Path $templateDir 'windows_release_x86_64.exe'
$templateConsoleExe = Join-Path $templateDir 'windows_release_x86_64_console.exe'
$presetPath = Join-Path $projectDir 'export_presets.cfg'
$csprojPath = Join-Path $projectDir 'ZomberaGodotSpike.csproj'
$guardrailScript = Join-Path $PSScriptRoot 'Check-GodotArchitectureGuardrails.ps1'

function Resolve-AssetSourceRepo([string]$overrideRoot, [string]$startDir) {
    if (-not [string]::IsNullOrWhiteSpace($overrideRoot) -and (Test-Path -LiteralPath $overrideRoot)) {
        return $overrideRoot
    }
    $cur = Get-Item -LiteralPath $startDir
    for ($i = 0; $i -lt 6 -and $null -ne $cur; $i++) {
        if ((Test-Path -LiteralPath (Join-Path $cur.FullName 'artifacts\orch\gamesim-assets')) -and
            (Test-Path -LiteralPath (Join-Path $cur.FullName 'Assets\01_Game\08_UI\Toolkit'))) {
            return $cur.FullName
        }
        $cur = $cur.Parent
    }
    if (Test-Path -LiteralPath 'A:\Zombera\artifacts\orch\gamesim-assets') { return 'A:\Zombera' }
    throw "Could not locate Zombera asset source repo (pass -RepoRoot)."
}

function Copy-FilteredTree([string]$src, [string]$dst, [string[]]$excludeExts = @('.meta', '.tmp')) {
    if (-not (Test-Path -LiteralPath $src)) { return 0 }
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    $count = 0
    $srcNorm = (Get-Item -LiteralPath $src).FullName.TrimEnd('\', '/')
    foreach ($file in (Get-ChildItem -LiteralPath $srcNorm -Recurse -File)) {
        if ($excludeExts -contains $file.Extension.ToLowerInvariant()) { continue }
        $rel = $file.FullName.Substring($srcNorm.Length).TrimStart('\', '/')
        $target = Join-Path $dst $rel
        $parent = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        $count++
    }
    return $count
}

function Get-FileSha256([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return "" }
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# 1. Guardrails
if (-not (Test-Path -LiteralPath $presetPath)) { throw "Missing export_presets.cfg at $presetPath" }
$presetText = Get-Content -LiteralPath $presetPath -Raw
if ($presetText -notmatch 'name="Windows Desktop"' -or $presetText -notmatch 'binary_format/architecture="x86_64"') {
    throw "export_presets.cfg does not contain a valid Windows Desktop x86_64 preset."
}

$guardRaw = & powershell -NoProfile -ExecutionPolicy Bypass -File $guardrailScript -ProjectDir $projectDir
if ($LASTEXITCODE -ne 0) { throw "Architecture guardrails failed." }
$guardObj = ($guardRaw -join "`n") | ConvertFrom-Json
if (-not $guardObj.Pass) { throw "Architecture guardrails returned Pass=false." }

# 2. Release .NET build (0 errors, 0 warnings)
$buildOut = & dotnet build $csprojPath -c Release --nologo 2>&1
$buildExit = $LASTEXITCODE
$buildText = ($buildOut | Out-String)
if ($buildExit -ne 0) {
    Write-Error $buildText
    throw "Release build failed with exit code $buildExit"
}
$warnMatch = [regex]::Match($buildText, '(\d+)\s+Warning\(s\)')
$warnCount = if ($warnMatch.Success) { [int]$warnMatch.Groups[1].Value } else { 0 }
if ($warnCount -ne 0) {
    Write-Error $buildText
    throw "Release build produced $warnCount warning(s); expected 0."
}

# 3. Stage portable data/ bundle
$assetRepo = Resolve-AssetSourceRepo $RepoRoot $projectDir
$dataDir = Join-Path $OutDir 'data'
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null

$seedCandidates = @(
    (Join-Path $assetRepo 'artifacts\offline-world\road-kit\city-pad-mix\partial-production-profiles'),
    (Join-Path $assetRepo 'artifacts\offline-world\road-kit\20261113-metropolis-unity-baseline\offline\scene'),
    (Join-Path $assetRepo 'artifacts\offline-world\road-kit\20261113-first-slice\preview-final\scene')
)
$seedSrc = $seedCandidates | Where-Object {
    (Test-Path -LiteralPath (Join-Path $_ 'scene.json')) -and (Test-Path -LiteralPath (Join-Path $_ 'terrain.bin'))
} | Select-Object -First 1
if (-not $seedSrc) { throw "No valid world seed (scene.json + terrain.bin) found under $assetRepo" }

$seedDst = Join-Path $dataDir ("seeds\" + $SeedName)
New-Item -ItemType Directory -Force -Path $seedDst | Out-Null
Copy-Item -LiteralPath (Join-Path $seedSrc 'scene.json') -Destination (Join-Path $seedDst 'scene.json') -Force
Copy-Item -LiteralPath (Join-Path $seedSrc 'terrain.bin') -Destination (Join-Path $seedDst 'terrain.bin') -Force
$stagedCount = 2

$stagedCount += Copy-FilteredTree (Join-Path $assetRepo 'artifacts\orch\gamesim-assets') (Join-Path $dataDir 'gamesim-assets')
$interiorsDst = Join-Path $dataDir 'interiors'
New-Item -ItemType Directory -Force -Path $interiorsDst | Out-Null
$bindingsSrc = @(
    (Join-Path $assetRepo 'scripts\orch\world-viewer\interior-lab\interior-prop-bindings.json'),
    (Join-Path $assetRepo 'Assets\Resources\Interiors\interior-prop-bindings.json')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($bindingsSrc) {
    Copy-Item -LiteralPath $bindingsSrc -Destination (Join-Path $interiorsDst 'interior-prop-bindings.json') -Force
    $stagedCount++
}

$stagedCount += Copy-FilteredTree (Join-Path $assetRepo 'Assets\01_Game\08_UI\Toolkit\Art') (Join-Path $dataDir 'ui-toolkit\Art')
$stagedCount += Copy-FilteredTree (Join-Path $assetRepo 'Assets\01_Game\08_UI\Toolkit\Icons') (Join-Path $dataDir 'ui-toolkit\Icons')

if ($IncludeKits) {
    $wbPar = 'A:\ZomberaTemp\wb-par\viewer-current'
    if (Test-Path -LiteralPath (Join-Path $wbPar 'kit')) {
        $stagedCount += Copy-FilteredTree (Join-Path $wbPar 'kit') (Join-Path $dataDir 'kit')
    }
    if (Test-Path -LiteralPath (Join-Path $wbPar 'edge-kit')) {
        $stagedCount += Copy-FilteredTree (Join-Path $wbPar 'edge-kit') (Join-Path $dataDir 'edge-kit')
    }
}

$steamBinDir = Join-Path $projectDir 'addons\godotsteam\bin\windows'
$godotSteamBundled = $false
if (Test-Path -LiteralPath $steamBinDir) {
    foreach ($dll in (Get-ChildItem -LiteralPath $steamBinDir -Filter '*.dll' -File)) {
        Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $OutDir $dll.Name) -Force
        $godotSteamBundled = $true
    }
}

# Locate Release compiled .NET output
$releaseBinDir = Join-Path $projectDir '.godot\mono\temp\bin\Release'
$releaseDll = Join-Path $releaseBinDir 'ZomberaGodotSpike.dll'
if (-not (Test-Path -LiteralPath $releaseDll)) {
    throw "Expected Release assembly missing: $releaseDll"
}

$templatesPresent = (Test-Path -LiteralPath $templateExe)
$exePath = Join-Path $OutDir 'Zombera.exe'
$consoleExePath = Join-Path $OutDir 'Zombera.console.exe'
$pckPath = Join-Path $OutDir 'Zombera.pck'
$exportStatus = ''
$standaloneSmokeOk = $false
$standaloneSmokeStderr = -1
$standaloneSmokeLines = @()
$templateInstallHint = "Download Godot_v4.7.2-stable_mono_export_templates.tpz from https://github.com/godotengine/godot-builds/releases/tag/4.7.2-stable (or install via Godot 4.7.2 Editor -> Editor -> Manage Export Templates) and extract templates/* into `"$templateDir`", then re-run scripts\Build-ZomberaGodotRelease.ps1."

if ($templatesPresent) {
    if (-not (Test-Path -LiteralPath $godotConsole)) { throw "Godot console exe not found: $godotConsole" }
    $expOut = Join-Path $OutDir 'godot-export.out.log'
    $expErr = Join-Path $OutDir 'godot-export.err.log'
    $expProc = Start-Process -FilePath $godotConsole -ArgumentList @(
        '--headless', '--path', $projectDir, '--export-release', 'Windows Desktop', $exePath
    ) -NoNewWindow -Wait -PassThru -RedirectStandardOutput $expOut -RedirectStandardError $expErr
    if ($expProc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $exePath) -or -not (Test-Path -LiteralPath $pckPath)) {
        throw "Godot --export-release failed (exit=$($expProc.ExitCode)). Check $expErr"
    }
    $exportStatus = 'EXPORTED_WINDOWS_X64'

    if (-not $SkipSmokeTest) {
        $runBin = if (Test-Path -LiteralPath $consoleExePath) { $consoleExePath } else { $exePath }
        $sOut = Join-Path $OutDir 'standalone-smoke.out.log'
        $sErr = Join-Path $OutDir 'standalone-smoke.err.log'
        $sp = Start-Process -FilePath $runBin -WorkingDirectory $OutDir -ArgumentList @('--headless', '--', '--smoke-test') `
            -NoNewWindow -Wait -PassThru -RedirectStandardOutput $sOut -RedirectStandardError $sErr
        $errLines = if (Test-Path -LiteralPath $sErr) { @(Get-Content -LiteralPath $sErr | Where-Object { $_.Trim().Length -gt 0 }) } else { @() }
        $standaloneSmokeStderr = $errLines.Count
        $standaloneSmokeLines = @(Get-Content -LiteralPath $sOut | Select-String -Pattern '\[ZomberaGodotSpike\]|\[Paths\]|\[Coop\]|\[HordeSIMD\]|\[MegaHorde\]|\[Outbreak\]|\[Landscaping\]|\[Fortifications\]|\[SMOKE_OK\]' | ForEach-Object { $_.Line })
        $standaloneSmokeOk = ($sp.ExitCode -eq 0 -and $standaloneSmokeStderr -eq 0 -and ($standaloneSmokeLines -match '\[SMOKE_OK\]').Count -gt 0)
        if (-not $standaloneSmokeOk) { throw "Exported Zombera.exe smoke test failed (exit=$($sp.ExitCode), stderr=$standaloneSmokeStderr)." }
    }
}
else {
    # Stage Release .NET assemblies so the package layout is verified while awaiting templates
    $stagedBinDir = Join-Path $OutDir 'staged-dotnet-release'
    Copy-FilteredTree $releaseBinDir $stagedBinDir @('.pdb') | Out-Null
    $exportStatus = 'STAGED_AWAITING_TEMPLATES'

    if (-not $SkipSmokeTest) {
        if (-not (Test-Path -LiteralPath $godotConsole)) { throw "Godot console exe not found: $godotConsole" }
        $sOut = Join-Path $OutDir 'standalone-data-smoke.out.log'
        $sErr = Join-Path $OutDir 'standalone-data-smoke.err.log'
        $prevData = $env:ZOMBERA_DATA_DIR
        $prevCache = $env:ZOMBERA_WORLDSIM_CACHE_DIR
        try {
            $env:ZOMBERA_DATA_DIR = $dataDir
            $env:ZOMBERA_WORLDSIM_CACHE_DIR = ''
            $sp = Start-Process -FilePath $godotConsole -ArgumentList @('--headless', '--path', $projectDir, '--', '--smoke-test') `
                -NoNewWindow -Wait -PassThru -RedirectStandardOutput $sOut -RedirectStandardError $sErr
            $errLines = if (Test-Path -LiteralPath $sErr) { @(Get-Content -LiteralPath $sErr | Where-Object { $_.Trim().Length -gt 0 }) } else { @() }
            $standaloneSmokeStderr = $errLines.Count
            $standaloneSmokeLines = @(Get-Content -LiteralPath $sOut | Select-String -Pattern '\[ZomberaGodotSpike\]|\[Paths\]|\[Coop\]|\[HordeSIMD\]|\[MegaHorde\]|\[Outbreak\]|\[Landscaping\]|\[Fortifications\]|\[SMOKE_OK\]' | ForEach-Object { $_.Line })
            $standaloneSmokeOk = ($sp.ExitCode -eq 0 -and $standaloneSmokeStderr -eq 0 `
                -and ($standaloneSmokeLines -match 'Mode=Standalone').Count -gt 0 `
                -and ($standaloneSmokeLines -match '\[Paths\] SelfTest=PASS').Count -gt 0 `
                -and ($standaloneSmokeLines -match '\[SMOKE_OK\]').Count -gt 0)
            if (-not $standaloneSmokeOk) { throw "Staged standalone data/ smoke test failed (exit=$($sp.ExitCode), stderr=$standaloneSmokeStderr)." }
        }
        finally {
            $env:ZOMBERA_DATA_DIR = $prevData
            $env:ZOMBERA_WORLDSIM_CACHE_DIR = $prevCache
        }
    }
}

$dataFiles = @(Get-ChildItem -LiteralPath $dataDir -Recurse -File)
$dataMb = [math]::Round((($dataFiles | Measure-Object Length -Sum).Sum / 1MB), 2)
$gitSha = try { (& git -C $projectDir rev-parse --short HEAD 2>$null).Trim() } catch { "unknown" }

$manifest = [ordered]@{
    schemaVersion = 1
    product = 'Zombera'
    version = '0.15.0'
    engine = 'Godot 4.7.2 (.NET 10 / C# / Forward+ D3D12)'
    gitSha = $gitSha
    builtUtc = (Get-Date).ToUniversalTime().ToString('o')
    exportStatus = $exportStatus
    seedName = $SeedName
    seedSource = $seedSrc
    dataFilesCount = $dataFiles.Count
    dataSizeMb = $dataMb
    kitsIncluded = [bool]$IncludeKits
    godotSteamBundled = $godotSteamBundled
    hashes = [ordered]@{
        sceneJsonSha256 = Get-FileSha256 (Join-Path $seedDst 'scene.json')
        terrainBinSha256 = Get-FileSha256 (Join-Path $seedDst 'terrain.bin')
        releaseAssemblySha256 = Get-FileSha256 $releaseDll
    }
}
$manifestPath = Join-Path $dataDir 'release-manifest.json'
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

$summary = [ordered]@{
    ok = $true
    exportStatus = $exportStatus
    version = '0.15.0'
    gitSha = $gitSha
    guardrailsPass = [bool]$guardObj.Pass
    releaseBuildOk = $true
    releaseBuildWarnings = $warnCount
    templatesPresent = $templatesPresent
    templateDir = $templateDir
    templateConsolePresent = (Test-Path -LiteralPath $templateConsoleExe)
    templateInstallHint = if ($templatesPresent) { "" } else { $templateInstallHint }
    outDir = $OutDir
    dataDir = $dataDir
    manifestPath = $manifestPath
    stagedFiles = $dataFiles.Count
    stagedMb = $dataMb
    exePath = if (Test-Path -LiteralPath $exePath) { $exePath } else { "" }
    pckPath = if (Test-Path -LiteralPath $pckPath) { $pckPath } else { "" }
    standaloneSmokeOk = $standaloneSmokeOk
    standaloneSmokeStderr = $standaloneSmokeStderr
    standaloneSmokeLines = $standaloneSmokeLines
}
$summaryPath = Join-Path $OutDir 'release-build-summary.json'
$summary | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $summaryPath -Encoding UTF8
$summary | ConvertTo-Json -Depth 5
