# Test-ControlSeeds.ps1 - offline lab tests for Phase 1 World & Seeds Control Centre:
# 3D progress.txt waterfall, 2D chain seeds + city-layout + building library, benchmark CSVs,
# seed history ledger, path-traversal/allowlist guards, compact AI digest, JS syntax & UI markup.
# Windows PowerShell 5.1 only. All writes stay strictly under <LabRoot>\test-state.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
$utf8 = New-Object Text.UTF8Encoding($false)

. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchServeDispatch.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlSeeds.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlSeedsHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlSeedsScript.ps1')
. (Join-Path $repo 'scripts\orch\OrchServeControlActions.ps1')

$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Fix([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

$state = Join-Path $repo ('test-state\control-seeds-' + [guid]::NewGuid().ToString('N'))
$proj = Join-Path $state 'proj'
$orchRoot = Join-Path $state 'orch'
$null = New-Item -ItemType Directory -Path $proj -Force
$null = New-Item -ItemType Directory -Path $orchRoot -Force

try {
    # Fixture 1: 3D progress.txt with two runs (collector must parse only the latest run)
    $prog = @(
        '--- run started 2026-09-01T01:00:00.000Z ---'
        '2026-09-01T01:00:01.000Z stage=OldStage progress=1.00 old'
        '--- run started 2026-11-25T10:00:00.000Z ---'
        '2026-11-25T10:00:00.100Z stage=ResetGeneratedWorld progress=0.05 Reset'
        '2026-11-25T10:00:00.600Z stage=ResetGeneratedWorld progress=1.00 Reset complete (144 tiles)'
        '2026-11-25T10:00:01.000Z stage=CarveWaterFeatures progress=0.10 Water repair pass 1/4: 12 footprint issue(s)'
        '2026-11-25T10:00:03.500Z stage=CarveWaterFeatures progress=1.00 Carved 144 tiles'
        '2026-11-25T10:00:04.500Z stage=ValidateAndPublish progress=1.00 Published'
    ) -join "`n"
    Write-Fix (Join-Path $proj 'artifacts\world-pipeline\progress.txt') ($prog + "`n")

    # Fixture 2: 2D offline chain seeds (seed-1 + small-1) + PNG map + city-layout manifest
    $timings1 = '{"seed":1,"scaleDivisor":1,"grid":{"width":801,"height":801,"cellSizeMeters":15},"rivers":1,"lakes":1,"pads":13,"citySites":13,"landmarkSites":4,"biomeCount":8,"validateClean":false,"validate":"2 footprint issue(s)","highways":{"count":17,"lengthMeters":30513.78},"roads":{"crossings":3,"tunnels":7},"totalMs":25154,"steps":[{"name":"6-landforms","ms":591,"allocBytes":3443856,"nested":false},{"name":"10c-overlay","ms":13,"allocBytes":688080,"nested":true},{"name":"10-carve","ms":5074,"allocBytes":76247776,"nested":false}]}'
    $timingsSmall = '{"seed":1,"scaleDivisor":4,"grid":{"width":201,"height":201,"cellSizeMeters":15},"rivers":1,"lakes":0,"pads":4,"citySites":4,"landmarkSites":1,"biomeCount":6,"validateClean":true,"validate":"clean","highways":{"count":4,"lengthMeters":4200},"roads":{"crossings":1,"tunnels":0},"totalMs":1200,"steps":[{"name":"6-landforms","ms":45,"allocBytes":1048576,"nested":false}]}'
    Write-Fix (Join-Path $proj 'artifacts\offline-world\chain\seed-1\timings.json') $timings1
    Write-Fix (Join-Path $proj 'artifacts\offline-world\chain\small-1\timings.json') $timingsSmall
    $imgDir = Join-Path $proj 'artifacts\offline-world\chain\img'
    $null = New-Item -ItemType Directory -Path $imgDir -Force
    [IO.File]::WriteAllBytes((Join-Path $imgDir 'chain-seed-1.png'), [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jU4sAAAAASUVORK5CYII='))
    Write-Fix (Join-Path $proj 'artifacts\offline-world\city-layout\seed-1\layout-manifest.json') '{"seed":1,"roadsSeed":-615,"tier":"Large","counts":{"areas":470,"lots":4426,"streets":160,"curvedLots":46}}'

    # Fixture 3: Benchmark CSV + Building library catalog & layout JSON
    Write-Fix (Join-Path $proj 'artifacts\offline-world\bench\debug-Zombera.OfflineWorld.Bench.LandformBench-report.csv') ("Method,Mean,StdDev,Allocated`nGenerate,453.4 ms,17.51 ms,2.46 MB`n")
    Write-Fix (Join-Path $proj 'artifacts\offline-world\building-library\catalog.json') '{"schema":"zombera.offline-city-buildings/1","models":{"ambulance-station":{"name":"ambulance station","obj":"models/a.obj","layout":"layouts/ambulance-station.json","checks":{"check_overlaps":0,"check_layout_shell":0,"check_layout_roofs":0,"check_part_reuse":1}}}}'
    Write-Fix (Join-Path $proj 'artifacts\offline-world\building-library\layouts\ambulance-station.json') '{"id":"ambulance_station","spec":"L-shaped station","street":"south","storeys":1,"grid":0.5,"levels":[{"level":0,"outline":[[0,0],[32,0],[32,26],[0,26]],"rooms":[{"id":"r1","type":"Garage","label":"Bays","rects":[[0,0,10,10]]}]}]}'

    # 1. Unified collector checks
    $world = Get-OrchControlWorldData -Root $orchRoot -ProjectRoot $proj
    Check '3D pipeline parser extracts only latest run with stage ms and warning count' `
        ($world.pipeline3d.available -and $world.pipeline3d.stageCount -eq 3 -and $world.pipeline3d.totalMs -eq 4500 -and $world.pipeline3d.warningCount -eq 1 -and $world.pipeline3d.status -eq 'complete') `
        "stages=$($world.pipeline3d.stageCount) total=$($world.pipeline3d.totalMs) warn=$($world.pipeline3d.warningCount) status=$($world.pipeline3d.status)"

    $s1 = @($world.seeds | Where-Object { $_.id -eq 'seed-1' })[0]
    Check '2D chain seeds filter nested steps, merge city-layout counts, and detect map PNG' `
        ($world.seeds.Count -eq 2 -and $null -ne $s1 -and $s1.steps.Count -eq 2 -and $s1.hasMapImage -and $s1.cityLayout.lots -eq 4426 -and $world.fastestFullMs -eq 25154) `
        "count=$($world.seeds.Count) steps=$($s1.steps.Count) map=$($s1.hasMapImage)"

    Check 'benchmarks CSV and building library catalog parse cleanly' `
        ($world.benchmarks.Count -eq 1 -and $world.benchmarks[0].suite -eq 'LandformBench' -and $world.buildings.count -eq 1 -and $world.buildings.cleanCount -eq 1) ''

    # 2. Safe media & layout endpoints + path traversal rejection
    $goodImg = Read-OrchControlMediaBlob -ProjectRoot $proj -Kind 'chain-map' -Id 'seed-1'
    $badImg1 = Read-OrchControlMediaBlob -ProjectRoot $proj -Kind 'chain-map' -Id '..\secret'
    $badImg2 = Read-OrchControlMediaBlob -ProjectRoot $proj -Kind 'other' -Id 'seed-1'
    Check 'control-media serves allowlisted PNG and rejects traversal / unknown kind' `
        ($goodImg.ok -and $goodImg.mime -eq 'image/png' -and -not $badImg1.ok -and $badImg1.code -eq 400 -and -not $badImg2.ok -and $badImg2.code -eq 400) ''

    $goodLay = Read-OrchControlBuildingLayout -ProjectRoot $proj -Id 'ambulance-station'
    $badLay = Read-OrchControlBuildingLayout -ProjectRoot $proj -Id '..\catalog'
    Check 'control-layout serves valid layout JSON and blocks traversal' `
        ($goodLay.ok -and $goodLay.body.layout.id -eq 'ambulance_station' -and -not $badLay.ok -and $badLay.code -eq 400) ''

    # 3. Allowlisted actions (2D city-layout dry test, 3D world queue + hold guard, compact AI digest)
    $r2d = Invoke-OrchServeControlCityLayout -Body ([pscustomobject]@{ scope = 'Stage21'; seed = 7 }) -Root $orchRoot -ProjectRoot $proj
    $badScope = $false
    try { $null = Invoke-OrchServeControlCityLayout -Body ([pscustomobject]@{ scope = 'Stage21; rm -rf' }) -Root $orchRoot -ProjectRoot $proj } catch { $badScope = $true }
    Check '2D city-layout runner records test-mode seed history and rejects non-allowlisted scope' `
        ($r2d.ok -and $r2d.testMode -and $badScope -and @(Read-OrchControlSeedHistory -Root $orchRoot).Count -eq 1) ''

    $r3d = Invoke-OrchServeControlQueueWorld -Body ([pscustomobject]@{ mode = 'content'; seed = 1 }) -Root $orchRoot
    Check '3D world queue dispatches EditorJobQueue recipe and logs seed history' `
        ($r3d.ok -and $r3d.queued -and @(Read-OrchControlSeedHistory -Root $orchRoot).Count -eq 2) ''

    $dig = Invoke-OrchServeControlSendDigest -Body ([pscustomobject]@{ agent = 'deepseek'; seedId = 'seed-1' }) -Root $orchRoot -ProjectRoot $proj
    Check 'compact diagnostic digest writes <= 1600 chars (~400 tokens) evidence JSON and queues dispatch' `
        ($dig.ok -and $dig.chars -gt 80 -and $dig.chars -le 1600 -and [IO.File]::Exists($dig.digestFile)) "chars=$($dig.chars)"

    # 4. HTML markup, CSS zero-max-width/zero-URL check, and JS syntax check via node --check
    $html = Get-OrchControlSeedsHtml $world
    $css = Get-OrchControlSeedsCss
    $js = Get-OrchControlSeedsScript
    $jsFile = Join-Path $state 'control-seeds.js'
    [IO.File]::WriteAllText($jsFile, $js, $utf8)
    $nodeOk = $true
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    if ($null -ne $nodeCmd) {
        & $nodeCmd.Source --check $jsFile 2>&1 | Out-Null
        $nodeOk = ($LASTEXITCODE -eq 0)
    }
    $noExternalUrl = ($html -notmatch 'https?://') -and ($css -notmatch 'https?://') -and ($js -notmatch 'https?://')
    $noInnerHtml = ($js -notmatch 'innerHTML')
    $noPageMaxWidth = -not [regex]::IsMatch($css, '(?s)(?:\.wrap|main|header\.top|\.chat-view)\{[^}]*max-width')
    Check 'World & Seeds HTML/CSS/JS has ARIA panel, 3D viewer card, no external URLs, no innerHTML, and passes node --check' `
        ($html.Contains('id="panel-world"') -and $html.Contains('id="world-seed-waterfall"') -and $html.Contains('id="world-open-buildings"') -and $html.Contains('id="world-3d-card"') -and $html.Contains('id="world-3d-frame"') -and $html.Contains('id="world-source-select"') -and $noExternalUrl -and $noInnerHtml -and $noPageMaxWidth -and $nodeOk) `
        "url=$noExternalUrl inner=$noInnerHtml mw=$noPageMaxWidth node=$nodeOk"

    # 5. Live wb-par baseline + viewer-current fixture discovery in PS collector
    $wbFx = Join-Path $state 'wb-par'
    Write-Fix (Join-Path $wbFx 'current-baseline.txt') "runs/P3-R186fl`n"
    Write-Fix (Join-Path $wbFx 'runs\P3-R186fl\maps\chain\seed-1\timings.json') $timings1
    Write-Fix (Join-Path $wbFx 'viewer-current\SOURCE.txt') "runs/P3-R186fl`n"
    Write-Fix (Join-Path $wbFx 'viewer-current\seed-1\scene\scene.json') '{"seed":1}'
    Write-Fix (Join-Path $wbFx 'viewer-current\seed-1\viewer\index.html') '<!doctype html><title>3D</title>'
    $worldLive = Get-OrchControlWorldData -Root $orchRoot -ProjectRoot $proj -WbParRoot $wbFx
    $blSeed = @($worldLive.seeds | Where-Object { $_.id -eq 'baseline-seed-1' })[0]
    Check 'wb-par baseline and viewer-current seeds prepend ahead of repo-chain archive' `
        ($worldLive.baselineRun -eq 'P3-R186fl' -and $worldLive.viewerCurrent.available -and $worldLive.viewerCurrent.seedCount -eq 1 -and $null -ne $blSeed -and $blSeed.has3dViewer -and $worldLive.seeds[0].id -eq 'baseline-seed-1') `
        "bl=$($worldLive.baselineRun) v3=$($worldLive.viewerCurrent.seedCount)"
} finally {
    Remove-Item -LiteralPath $state -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "control seeds: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
