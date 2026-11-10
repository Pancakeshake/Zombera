# Test-OrchAssetGameReady.ps1 - export-only trees: ready/export work, recipe builds refuse.
[CmdletBinding()]
param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labParent = Split-Path $labRoot -Parent
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID
$runRoot = Join-Path $labParent ('tmp-game-ready-' + $stamp)
$caseRoot = Join-Path (Join-Path $labRoot 'test-state') ('game-ready-' + $stamp)
$root = Join-Path $runRoot 'lib'
$repo = Join-Path $caseRoot 'repo'
$store = Join-Path $caseRoot 'store'
$blenderStore = Join-Path $caseRoot 'blender-store'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $parent = Split-Path $Path -Parent
    if ($parent -and -not [IO.Directory]::Exists($parent)) { $null = [IO.Directory]::CreateDirectory($parent) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Get-TreeHash([string] $Path) {
    if (-not [IO.Directory]::Exists($Path)) { return '' }
    $parts = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $Path -Recurse -File -Force | Sort-Object FullName)) {
        $relative = $file.FullName.Substring($Path.Length).TrimStart('\')
        $parts += $relative + '=' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    return ($parts -join "`n")
}
function New-GuId([int] $Number) { return ('{0:x32}' -f $Number) }
function New-File([string] $Rel, [string] $Content) {
    $path = Join-Path $root $Rel
    Write-Text $path $Content
    return $path
}
function New-HardLink([string] $Rel, [string] $Target) {
    $path = Join-Path $root $Rel
    if (-not [IO.Directory]::Exists((Split-Path $path -Parent))) { $null = [IO.Directory]::CreateDirectory((Split-Path $path -Parent)) }
    if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path -Force }
    $null = New-Item -ItemType HardLink -Path $path -Target $Target
    return $path
}
function New-UnityTarget([string] $Rel, [string] $Content, [string] $Guid) {
    $path = Join-Path $repo $Rel
    Write-Text $path $Content
    Write-Text ($path + '.meta') ("fileFormatVersion: 2`nguid: $Guid`n")
    return $path
}
function Add-MapRow([string] $LibraryRel, [string] $UnityRel, [string] $Guid) {
    $script:mapRows += ($LibraryRel + "`t" + $UnityRel + "`t" + $Guid + "`t" + ('0' * 64) + "`t" + 'copied')
}
function Add-LinkRow([string] $LinkRel, [string] $SourceRel) {
    $script:linkRows += ($LinkRel + "`t" + $SourceRel + "`t" + 'material' + "`t" + '1' + "`t" + 'linked')
}
function New-Config([string] $Name, [string[]] $ExportOnly, [string[]] $Protected = @(), [string] $Build = '_build',
    [string[]] $ItemTrees = @('Condran_Kits', 'Condran_Vehicles')) {
    $config = [ordered]@{
        schema = 'orch.asset.library/1'; root = $root
        itemTrees = @($ItemTrees); exportOnlyTrees = @($ExportOnly); build = $Build
        sourceMap = '_organise\unity-source-map.tsv'; linkLog = '_organise\texture-links-all.tsv'
        mapColumns = [ordered]@{ library = 'library_path'; unity = 'unity_path'; guid = 'guid'; sha256 = 'sha256'; status = 'status' }
        protectedTrees = @($Protected); exportIgnore = @('ready.json', '*-manifest*.json', '*.log')
    }
    $path = Join-Path $runRoot $Name
    Write-Text $path ($config | ConvertTo-Json -Depth 6)
    return $path
}
function Invoke-OrchAssetCli([string[]] $Arguments, [hashtable] $Environment = @{}) {
    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, [string]$Environment[$key], 'Process')
    }
    $savedErrorAction = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $out = & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch @Arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $savedErrorAction
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
    }
    return [pscustomobject]@{ exit = $code; out = (($out | ForEach-Object { [string]$_ }) -join "`n") }
}
function Add-TestEvent([string] $Root, [string] $Cmd, [hashtable] $Fields = @{}) {
    $path = Join-Path $Root 'events.jsonl'
    $seq = 1
    if (Test-Path -LiteralPath $path) { $seq = @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() }).Count + 1 }
    $event = [ordered]@{
        seq = $seq; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        actor = 'tester'; cmd = $Cmd
    }
    foreach ($key in $Fields.Keys) { $event[$key] = $Fields[$key] }
    [IO.File]::AppendAllText($path, (($event | ConvertTo-Json -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}

$null = New-Item -ItemType Directory -Path $root, $repo, $store, $blenderStore -Force
$script:mapRows = @()
$script:linkRows = @()
$sharedRel = 'UnityLibrary\_shared\02_Shared\Props\linked.mat'
$sharedPath = New-File $sharedRel 'link-v1'
$null = New-File 'Condran_Kits\control\kit-manifest.json' '{"pieces":[1]}'
$null = New-File 'Condran_Game_Ready\Kits\x\x.fbx' 'x-v1'
$null = New-File 'Condran_Game_Ready\Props\Furniture\Bed01\bed.fbx' 'bed-v1'
Add-MapRow 'Condran_Game_Ready\Props\Furniture\Bed01\bed.fbx' 'Assets\03_Props\bed.fbx' (New-GuId 1)
$null = New-UnityTarget 'Assets\03_Props\bed.fbx' 'bed-v1' (New-GuId 1)
$null = New-File 'Condran_Game_Ready\Props\Furniture\Linked\linked.mat' 'placeholder'
$null = New-HardLink 'Condran_Game_Ready\Props\Furniture\Linked\linked.mat' $sharedPath
Add-MapRow $sharedRel 'Assets\03_Props\linked.mat' (New-GuId 2)
$null = New-UnityTarget 'Assets\03_Props\linked.mat' 'link-v1' (New-GuId 2)
Add-LinkRow 'Condran_Game_Ready\Props\Furniture\Linked\linked.mat' $sharedRel

$headers = "library_path`tunity_path`tguid`tsha256`tstatus"
Write-Text (Join-Path $root '_organise\unity-source-map.tsv') (($headers + "`n" + ($script:mapRows -join "`n")) + "`n")
$linkHeader = "link_path`tsource_path`tkind`tsize`tresult"
Write-Text (Join-Path $root '_organise\texture-links-all.tsv') (($linkHeader + "`n" + ($script:linkRows -join "`n")) + "`n")

$configPath = New-Config 'asset-library.json' @('Condran_Game_Ready')
$fakeRoot = Join-Path $caseRoot 'fakes'
$builder = Join-Path $fakeRoot 'builder.ps1'
$builderBody = @'
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'builder-ran.txt'), 'ran')
exit 0
'@
Write-Text $builder $builderBody
$builderMarker = Join-Path $fakeRoot 'builder-ran.txt'
$fakeBlender = Join-Path $fakeRoot 'fake-blender.ps1'
Write-Text $fakeBlender 'exit 0'
Add-TestEvent $blenderStore 'queue.book' @{ id = 'b1'; owner = 'tester'; kind = 'blender'; booking = 'fake.json' }
Add-TestEvent $blenderStore 'queue.go' @{ id = 'b1' }

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\tools\OrchToolStreamCapture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeGate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
. (Join-Path $labRoot 'scripts\agents\OwnedOutputGuard.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAssetRun.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAssetCheck.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAssetLibrary.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAssetExport.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAsset.ps1')

$savedRoot = $env:CONDRAN_ASSETS_ROOT
$savedConfig = $env:CONDRAN_ASSETS_LIBRARY_CONFIG
$env:CONDRAN_ASSETS_ROOT = $root
$env:CONDRAN_ASSETS_LIBRARY_CONFIG = $configPath

function Invoke-KitRun([string] $Item) {
    # The suite host may hold a Blender slot; shim only that probe, then call the real run command.
    function Get-Process {
        [CmdletBinding()]
        param([string] $Name, [int] $Id)
        if ($Name -eq 'blender') { return @() }
        return [pscustomobject]@{ Id = $Id; PriorityClass = 'Normal' }
    }
    try {
        $entry = (Read-OrchAssetCatalog).types.'kit-fence'
        $parsed = ConvertTo-OrchAssetParsed @('-Execute', '-Slot', 'b1', '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender,
            '-TestExecutorPath', $builder, '-Param', ('item=' + $Item))
        return (Invoke-OrchAssetRunCommand -Entry $entry -Type 'kit-fence' -Parsed $parsed -StateRoot $blenderStore -RepoRoot $repo)
    } finally {
        Remove-Item Function:\Get-Process -ErrorAction SilentlyContinue
    }
}

Write-Host '1: committed config has the export-only tree'
$committed = Get-Content -LiteralPath (Join-Path $labRoot 'scripts\orch\recipes\asset-library.json') -Raw | ConvertFrom-Json
Check 'committed exportOnlyTrees is Condran_Game_Ready' ((@($committed.exportOnlyTrees) -join ',') -eq 'Condran_Game_Ready') (@($committed.exportOnlyTrees) -join ',')

Write-Host '2: config overlap is exit 3'
$overlapItem = New-Config 'overlap-item.json' @('Condran_Kits')
$overlapBuild = New-Config 'overlap-build.json' @('_build\ready')
$overlapProtected = New-Config 'overlap-protected.json' @('Condran_Game_Ready') @('{root}\Condran_Game_Ready')
$overlapNested = New-Config 'overlap-nested.json' @('Condran_Kits\sub')
foreach ($case in @(
        @{ Name = 'exportOnlyTrees in itemTrees'; Config = $overlapItem },
        @{ Name = 'exportOnlyTrees inside build'; Config = $overlapBuild },
        @{ Name = 'exportOnlyTrees inside a protected tree'; Config = $overlapProtected },
        @{ Name = 'exportOnlyTrees inside an item tree'; Config = $overlapNested })) {
    $r = Invoke-OrchAssetCli @('asset', 'export', 'list', '-StateRoot', $store) @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $case.Config }
    Check "config: $($case.Name) exits 3" ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
}

Write-Host '3: recipe build refuses an export-only item before any write'
$kitsFolder = Join-Path $root 'Condran_Game_Ready\Kits\x'
$bedFolder = Join-Path $root 'Condran_Game_Ready\Props\Furniture\Bed01'
$kitsBefore = Get-TreeHash $kitsFolder
$bedBefore = Get-TreeHash $bedFolder
Remove-Item -LiteralPath $builderMarker -ErrorAction SilentlyContinue
foreach ($item in @('Condran_Game_Ready\Kits\x', 'Condran_Game_Ready\Props\Furniture\Bed01')) {
    $r = Invoke-OrchAssetCli @('asset', 'kit-fence', 'run', '-Execute', '-Slot', 'b1', '-StateRoot', $blenderStore,
        '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender, '-TestExecutorPath', $builder, '-Param', ('item=' + $item))
    Check "run on $item exits 3" ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
    Check "run on $item names export-only tree" ($r.out -match 'export-only tree: Condran_Game_Ready') $r.out
}
Check 'export-only run did not launch the builder' (-not (Test-Path -LiteralPath $builderMarker)) ''
Check 'export-only run changed no item folder' (($kitsBefore -eq (Get-TreeHash $kitsFolder)) -and ($bedBefore -eq (Get-TreeHash $bedFolder))) ''
Check 'export-only run wrote no run directory' (-not (Test-Path -LiteralPath (Join-Path $repo 'artifacts\orch-asset'))) ''

Write-Host '4: the same recipe on an item tree still passes'
$controlOut = Invoke-KitRun 'Condran_Kits\control'
Check 'buildable control run exits 0' ($script:OrchResultExit -eq 0 -and $controlOut.Data.status -eq 'passed') "exit=$($script:OrchResultExit) $($controlOut.Text -join ' ')"
Check 'buildable control launched the builder' (Test-Path -LiteralPath $builderMarker) ''

Write-Host '5: ready, plan and list work on an export-only item'
$r = Invoke-OrchAssetCli @('asset', 'ready', 'Condran_Game_Ready\Props\Furniture\Bed01', '-By', 'tester', '-StateRoot', $store)
Check 'ready on an export-only item exits 0' ($r.exit -eq 0 -and (Test-Path -LiteralPath (Join-Path $bedFolder 'ready.json'))) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'export', 'plan', 'Condran_Game_Ready\Props\Furniture\Bed01', '-StateRoot', $store, '-TestRepoRoot', $repo)
Check 'export plan on an export-only item exits 0 with same=1' ($r.exit -eq 0 -and $r.out -match 'copy=0 same=1 refused=0') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'export', 'list', '-StateRoot', $store)
Check 'export list walks the export-only tree' ($r.exit -eq 0 -and $r.out -match 'item=Condran_Game_Ready/Props/Furniture/Bed01') "exit=$($r.exit) $($r.out)"

Write-Host '6: the link rule still plans same under Game_Ready'
$r = Invoke-OrchAssetCli @('asset', 'ready', 'Condran_Game_Ready\Props\Furniture\Linked', '-By', 'tester', '-StateRoot', $store)
Check 'ready on the linked Game_Ready item exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'export', 'plan', 'Condran_Game_Ready\Props\Furniture\Linked', '-StateRoot', $store, '-TestRepoRoot', $repo)
Check 'linked Game_Ready item plans same' ($r.exit -eq 0 -and $r.out -match 'copy=0 same=1 refused=0' -and $r.out -match 'shared source') "exit=$($r.exit) $($r.out)"

$env:CONDRAN_ASSETS_ROOT = $savedRoot
$env:CONDRAN_ASSETS_LIBRARY_CONFIG = $savedConfig
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
Remove-Item -LiteralPath $runRoot, $caseRoot -Recurse -Force -ErrorAction SilentlyContinue
if ($script:failures -gt 0) { exit 1 }
exit 0
