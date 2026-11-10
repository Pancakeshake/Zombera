# Test-OrchAssetExport.ps1 - fake-only tests for the asset library root, ready marker, export and kit/vehicle rows.
# Every fake library, Assets tree, executor and run directory lives under this lab's test-state.
[CmdletBinding()]
param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = Join-Path $labRoot 'test-state'
$runRoot = Join-Path $testState ('asset-export-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$root = Join-Path $runRoot 'library'
$kits = Join-Path $root 'Condran_Kits'
$vehicles = Join-Path $root 'Condran_Vehicles'
$rawName = 'tmp-raw-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$raw = Join-Path (Join-Path $kits $rawName) 'raw'
$repo = Join-Path $runRoot 'repo'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $dir = Join-Path $runRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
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
function New-Guid([int] $Number) { return ('{0:x32}' -f $Number) }
function New-LibraryFile([string] $Item, [string] $Rel, [string] $Content) {
    $path = Join-Path (Join-Path $root $Item) $Rel
    Write-Text $path $Content
    return $path
}
function New-UnityFile([string] $Rel, [string] $Content, [string] $Guid) {
    $path = Join-Path $repo ($Rel -replace '/', '\')
    Write-Text $path $Content
    Write-Text ($path + '.meta') ("fileFormatVersion: 2`nguid: $Guid`n")
    return $path
}
function New-Meta([string] $Rel, [string] $Guid) {
    Write-Text (Join-Path $repo (($Rel + '.meta') -replace '/', '\')) ("fileFormatVersion: 2`nguid: $Guid`n")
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
function Check-Exit3([string[]] $Arguments, [string] $Reason, [hashtable] $Environment = @{}) {
    $r = Invoke-OrchAssetCli $Arguments $Environment
    Check "exit 3: $Reason" ($r.exit -eq 3 -and $r.out -match [regex]::Escape($Reason)) "exit=$($r.exit) $($r.out)"
}
function Invoke-Refusal([string[]] $Arguments, [string] $Reason) {
    $before = (Get-TreeHash $repo) + '|' + (Get-TreeHash $root)
    $r = Invoke-OrchAssetCli $Arguments
    $after = (Get-TreeHash $repo) + '|' + (Get-TreeHash $root)
    Check "refusal $Reason exits 1" ($r.exit -eq 1) "exit=$($r.exit) $($r.out)"
    Check "refusal $Reason names the reason" ($r.out -match [regex]::Escape($Reason)) $r.out
    Check "refusal $Reason changed no file" ($before -eq $after) ''
    return $r
}
function New-ConfigFile([string] $Name, [string[]] $ItemTrees, [string] $Build, [string[]] $Protected) {
    $path = Join-Path $runRoot $Name
    $config = [ordered]@{
        schema = 'orch.asset.library/1'; root = ''
        itemTrees = @($ItemTrees); build = $Build
        sourceMap = '_organise\unity-source-map.tsv'
        mapColumns = [ordered]@{ library = 'library_path'; unity = 'unity_path'; guid = 'guid'; sha256 = 'sha256'; status = 'status' }
        protectedTrees = @($Protected)
        exportIgnore = @('ready.json', '*-manifest*.json', '*.log')
    }
    Write-Text $path ($config | ConvertTo-Json -Depth 6)
    return $path
}

$null = New-Item -ItemType Directory -Path $root, $kits, $vehicles, $repo, $raw -Force
$null = New-Item -ItemType Directory -Path (Join-Path $root 'Condran_Cleaned_Models') -Force
Write-Text (Join-Path $root 'Condran_Cleaned_Models\keep.txt') 'keep'
Write-Text (Join-Path $raw 'keep.bin') 'raw-keep'
Write-Text (Join-Path $raw 'x.fbx') 'raw-x'

$itemFiles = [ordered]@{
    'Condran_Kits\fence-kit\a.fbx' = 'fence-a'
    'Condran_Kits\fence-kit\sub\b.txt' = 'fence-b'
    'Condran_Kits\fence-kit\kit-manifest.json' = '{"pieces":[1]}'
    'Condran_Kits\no-marker\x.fbx' = 'no-marker'
    'Condran_Kits\stale\x.fbx' = 'stale-v1'
    'Condran_Kits\happy\same.fbx' = 'happy-same'
    'Condran_Kits\happy\copy.fbx' = 'happy-copy'
    'Condran_Kits\happy\kit-manifest.json' = '{"pieces":[1]}'
    'Condran_Kits\no-map\x.fbx' = 'no-map'
    'Condran_Kits\owned\x.fbx' = 'owned'
    'Condran_Kits\meta-missing\x.fbx' = 'meta-missing'
    'Condran_Kits\guid-mismatch\x.fbx' = 'guid-mismatch'
    'Condran_Kits\gate\x.fbx' = 'gate-v2'
    'Condran_Kits\dirty\x.fbx' = 'dirty'
    'Condran_Kits\run\x.fbx' = 'run-v2'
    'Condran_Kits\refresh\x.fbx' = 'refresh'
}
foreach ($key in $itemFiles.Keys) {
    $null = New-LibraryFile (Split-Path $key -Parent) (Split-Path $key -Leaf) $itemFiles[$key]
}

$script:mapRows = @()
function Add-MapRow([string] $LibraryRel, [string] $UnityRel, [string] $Guid, [string] $Status) {
    $full = Join-Path $root $LibraryRel
    $sha = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant()
    $script:mapRows += [ordered]@{
        library = $LibraryRel; unity = $UnityRel; guid = $Guid; sha = $sha
        status = $Status; kind = 'prop'; size = (Get-Item -LiteralPath $full).Length; used = 'none'
    }
}
Add-MapRow 'Condran_Kits\fence-kit\a.fbx' 'Assets\03_Props\fence-a.fbx' (New-Guid 1) 'copied'
Add-MapRow 'Condran_Kits\fence-kit\sub\b.txt' 'Assets\03_Props\fence-b.txt' (New-Guid 2) 'existing'
Add-MapRow 'Condran_Kits\no-marker\x.fbx' 'Assets\03_Props\no-marker.fbx' (New-Guid 3) 'copied'
Add-MapRow 'Condran_Kits\stale\x.fbx' 'Assets\03_Props\stale.fbx' (New-Guid 4) 'copied'
Add-MapRow 'Condran_Kits\happy\same.fbx' 'Assets\03_Props\same.fbx' (New-Guid 5) 'existing'
Add-MapRow 'Condran_Kits\happy\copy.fbx' 'Assets\03_Props\copy.fbx' (New-Guid 6) 'copied'
Add-MapRow 'Condran_Kits\owned\x.fbx' 'Assets\01_Game\03_Characters\Clothing\x.fbx' (New-Guid 7) 'copied'
Add-MapRow 'Condran_Kits\meta-missing\x.fbx' 'Assets\03_Props\meta-missing.fbx' (New-Guid 8) 'copied'
Add-MapRow 'Condran_Kits\guid-mismatch\x.fbx' 'Assets\03_Props\guid-mismatch.fbx' (New-Guid 9) 'copied'
Add-MapRow 'Condran_Kits\gate\x.fbx' 'Assets\03_Props\gate.fbx' (New-Guid 10) 'copied'
Add-MapRow 'Condran_Kits\dirty\x.fbx' 'Assets\03_Props\dirty.fbx' (New-Guid 11) 'copied'
Add-MapRow 'Condran_Kits\run\x.fbx' 'Assets\03_Props\run.fbx' (New-Guid 12) 'copied'
Add-MapRow 'Condran_Kits\refresh\x.fbx' 'Assets\03_Props\refresh.fbx' (New-Guid 13) 'copied'
$rowByLib = @{}
foreach ($row in $script:mapRows) { $rowByLib[$row.library] = $row }

$tsv = @("library_path`tunity_path`tguid`tsha256`tstatus`tkind`tsize`tused_by_prefabs")
foreach ($row in $script:mapRows) {
    $tsv += ($row.library + "`t" + $row.unity + "`t" + $row.guid + "`t" + $row.sha + "`t" + $row.status + "`t" + $row.kind + "`t" + $row.size + "`t" + $row.used)
}
Write-Text (Join-Path $root '_organise\unity-source-map.tsv') (($tsv -join "`n") + "`n")

New-Meta 'Assets/03_Props/fence-a.fbx' $rowByLib['Condran_Kits\fence-kit\a.fbx'].guid
New-Meta 'Assets/03_Props/fence-b.txt' $rowByLib['Condran_Kits\fence-kit\sub\b.txt'].guid
New-Meta 'Assets/03_Props/no-marker.fbx' $rowByLib['Condran_Kits\no-marker\x.fbx'].guid
New-Meta 'Assets/03_Props/stale.fbx' $rowByLib['Condran_Kits\stale\x.fbx'].guid
$null = New-UnityFile 'Assets/03_Props/same.fbx' 'happy-same' $rowByLib['Condran_Kits\happy\same.fbx'].guid
$null = New-UnityFile 'Assets/03_Props/copy.fbx' 'old-copy' $rowByLib['Condran_Kits\happy\copy.fbx'].guid
New-Meta 'Assets/01_Game/03_Characters/Clothing/x.fbx' $rowByLib['Condran_Kits\owned\x.fbx'].guid
New-Meta 'Assets/03_Props/guid-mismatch.fbx' (New-Guid 999)
$null = New-UnityFile 'Assets/03_Props/gate.fbx' 'gate-old' $rowByLib['Condran_Kits\gate\x.fbx'].guid
New-Meta 'Assets/03_Props/dirty.fbx' $rowByLib['Condran_Kits\dirty\x.fbx'].guid
$null = New-UnityFile 'Assets/03_Props/run.fbx' 'run-old' $rowByLib['Condran_Kits\run\x.fbx'].guid
New-Meta 'Assets/03_Props/refresh.fbx' $rowByLib['Condran_Kits\refresh\x.fbx'].guid

$configPath = New-ConfigFile 'asset-library.json' @('Condran_Kits', 'Condran_Vehicles') '_build' @($raw, '{root}\Condran_Cleaned_Models')
$buildRawConfig = New-ConfigFile 'build-raw.json' @('Condran_Kits', 'Condran_Vehicles') ('Condran_Kits\' + $rawName + '\raw') @($raw, '{root}\Condran_Cleaned_Models')
$buildCleanedConfig = New-ConfigFile 'build-cleaned.json' @('Condran_Kits', 'Condran_Vehicles') 'Condran_Cleaned_Models' @($raw, '{root}\Condran_Cleaned_Models')
$treesCleanedConfig = New-ConfigFile 'trees-cleaned.json' @('Condran_Cleaned_Models') '_build' @($raw, '{root}\Condran_Cleaned_Models')
$treesBuildConfig = New-ConfigFile 'trees-build.json' @('_build') '_build' @($raw, '{root}\Condran_Cleaned_Models')
$treesBuildSubConfig = New-ConfigFile 'trees-build-sub.json' @('_build\sub') '_build' @($raw, '{root}\Condran_Cleaned_Models')

$fake = Join-Path $runRoot 'fake-unity.ps1'
$fakeBody = @'
$eval = ''
for ($i = 0; $i -lt $args.Count; $i++) { if ([string]$args[$i] -eq '-EvalFile') { $eval = [string]$args[$i + 1] } }
if ($eval -match 'dirty-before') {
    if ($env:ORCH_EXPORT_FAKE_DIRTY) { [Console]::Out.WriteLine($env:ORCH_EXPORT_FAKE_DIRTY) }
    else { [Console]::Out.WriteLine('dirtyAssets=0 dirtyScenes=0') }
    exit 0
}
if ($env:ORCH_EXPORT_FAKE_META) {
    $path = [string]$env:ORCH_EXPORT_FAKE_META
    $parent = Split-Path $path -Parent
    if (-not [IO.Directory]::Exists($parent)) { $null = [IO.Directory]::CreateDirectory($parent) }
    [IO.File]::WriteAllText($path, "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`n", (New-Object Text.UTF8Encoding($false)))
}
[Console]::Out.WriteLine('refreshed=true')
exit 0
'@
Write-Text $fake $fakeBody
$fakeRunner = Join-Path $runRoot 'fake-run-unity.ps1'
Write-Text $fakeRunner 'exit 0'
$fakeBlender = Join-Path $runRoot 'fake-blender.exe'
Write-Text $fakeBlender 'fake'

$store = New-Case 'store'
Add-TestEvent $store 'queue.book' @{ id = 'e1'; owner = 'tester'; kind = 'editor'; booking = 'fake.json' }
Add-TestEvent $store 'queue.go' @{ id = 'e1' }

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
$configObject = Get-OrchAssetLibraryConfig
foreach ($item in @('Condran_Kits\stale', 'Condran_Kits\happy', 'Condran_Kits\no-map', 'Condran_Kits\owned', 'Condran_Kits\meta-missing', 'Condran_Kits\guid-mismatch', 'Condran_Kits\gate', 'Condran_Kits\dirty', 'Condran_Kits\run', 'Condran_Kits\refresh')) {
    $null = New-OrchAssetReadyMarker $configObject $item 'tester' $false
}
Write-Text (Join-Path $kits 'stale\x.fbx') 'stale-v2'
$rawBefore = Get-TreeHash $raw

Write-Host '1: root config and health'
$r = Invoke-OrchAssetCli @('asset', 'export', 'list', '-StateRoot', $store) @{ CONDRAN_ASSETS_ROOT = '' }
Check 'root unset exits 3 with the message' ($r.exit -eq 3 -and $r.out -match 'asset library root not set \(asset-library.json root or CONDRAN_ASSETS_ROOT\)') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'export', 'list', '-StateRoot', $store)
Check 'env root override lists the library' ($r.exit -eq 0 -and $r.out -match 'item=Condran_Kits/happy') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'export', 'list', '-StateRoot', $store) @{ CONDRAN_ASSETS_ROOT = (Join-Path $runRoot 'missing-root') }
Check 'root unreachable exits 1' ($r.exit -eq 1 -and $r.out -match 'asset library root unreachable') "exit=$($r.exit) $($r.out)"

Write-Host '2: item, build and config refusals are exit 3'
Check-Exit3 @('asset', 'export', 'plan', '..\Condran_Kits\x', '-StateRoot', $store, '-TestRepoRoot', $repo) 'must not contain ..'
Check-Exit3 @('asset', 'export', 'plan', '\Condran_Kits\x', '-StateRoot', $store, '-TestRepoRoot', $repo) 'must be relative'
Check-Exit3 @('asset', 'export', 'plan', 'Other\x', '-StateRoot', $store, '-TestRepoRoot', $repo) 'must start with one of: Condran_Kits, Condran_Vehicles'
Check-Exit3 @('asset', 'export', 'plan', '_build\anything', '-StateRoot', $store, '-TestRepoRoot', $repo) 'must start with one of: Condran_Kits, Condran_Vehicles'
Check-Exit3 @('asset', 'ready', '_build\anything', '-By', 'tester', '-StateRoot', $store) 'must start with one of: Condran_Kits, Condran_Vehicles'
Check-Exit3 @('asset', 'export', 'run', '_build\anything', '-Execute', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner) 'must start with one of: Condran_Kits, Condran_Vehicles'
Check-Exit3 @('asset', 'export', 'plan', ('Condran_Kits\' + $rawName + '\raw'), '-StateRoot', $store, '-TestRepoRoot', $repo) 'protected tree'
Check-Exit3 @('asset', 'export', 'plan', 'x', '-StateRoot', $store, '-TestRepoRoot', $repo) 'protected tree' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $buildRawConfig }
Check-Exit3 @('asset', 'export', 'list', '-StateRoot', $store) 'protected tree' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $buildCleanedConfig }
Check-Exit3 @('asset', 'export', 'list', '-StateRoot', $store) 'protected tree' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $treesCleanedConfig }
Check-Exit3 @('asset', 'export', 'list', '-StateRoot', $store) 'inside the build folder' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $treesBuildConfig }
Check-Exit3 @('asset', 'export', 'list', '-StateRoot', $store) 'inside the build folder' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $treesBuildSubConfig }

Write-Host '3: ready writes, staleness and clear'
$r = Invoke-OrchAssetCli @('asset', 'ready', 'Condran_Kits\fence-kit', '-By', 'tester', '-StateRoot', $store)
$marker = Join-Path $kits 'fence-kit\ready.json'
Check 'ready exits 0 and writes the marker' ($r.exit -eq 0 -and (Test-Path -LiteralPath $marker)) "exit=$($r.exit) $($r.out)"
$ready = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
Check 'marker records schema, by and the two exported files' ($ready.schema -eq 'orch.asset.ready/1' -and $ready.ready -and $ready.by -eq 'tester' -and @($ready.files.PSObject.Properties).Count -eq 2) ($ready | ConvertTo-Json -Depth 5 -Compress)
Check 'marker skips the ignored manifest' ($null -eq $ready.files.PSObject.Properties['kit-manifest.json']) ''
Check 'marker uses a forward-slash relative path' ($null -ne $ready.files.PSObject.Properties['sub/b.txt']) ''
Write-Text (Join-Path $kits 'fence-kit\a.fbx') 'fence-a-changed'
$r = Invoke-OrchAssetCli @('asset', 'export', 'plan', 'Condran_Kits\fence-kit', '-StateRoot', $store, '-TestRepoRoot', $repo)
Check 'edited item is stale' ($r.exit -eq 1 -and $r.out -match 'stale-ready-marker') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'ready', 'Condran_Kits\fence-kit', '-By', 'tester', '-Clear', '-StateRoot', $store)
Check 'clear removes the marker' ($r.exit -eq 0 -and -not (Test-Path -LiteralPath $marker)) "exit=$($r.exit) $($r.out)"

Write-Host '4: plan refusals, one per status'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\no-marker', '-StateRoot', $store, '-TestRepoRoot', $repo) 'no-ready-marker'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\stale', '-StateRoot', $store, '-TestRepoRoot', $repo) 'stale-ready-marker'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\no-map', '-StateRoot', $store, '-TestRepoRoot', $repo) 'no-map-row'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\owned', '-StateRoot', $store, '-TestRepoRoot', $repo) 'owned-output'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\meta-missing', '-StateRoot', $store, '-TestRepoRoot', $repo) 'meta-missing'
$null = Invoke-Refusal @('asset', 'export', 'plan', 'Condran_Kits\guid-mismatch', '-StateRoot', $store, '-TestRepoRoot', $repo) 'guid-mismatch'

Write-Host '5: plan happy path reads backslash rows and writes nothing'
$beforeRepo = Get-TreeHash $repo
$beforeRoot = Get-TreeHash $root
$r = Invoke-OrchAssetCli @('asset', 'export', 'plan', 'Condran_Kits\happy', '-StateRoot', $store, '-TestRepoRoot', $repo)
Check 'happy plan exits 0 with copy=1 same=1 refused=0' ($r.exit -eq 0 -and $r.out -match 'copy=1 same=1 refused=0') "exit=$($r.exit) $($r.out)"
Check 'backslash unity path is normalised for the plan' ($r.out -match [regex]::Escape('Assets/03_Props/copy.fbx')) $r.out
Check 'happy plan ignores the manifest sidecar' ($r.out -notmatch 'kit-manifest') $r.out
Check 'happy plan changed no file' (($beforeRepo -eq (Get-TreeHash $repo)) -and ($beforeRoot -eq (Get-TreeHash $root))) ''
Check 'happy plan wrote no artifacts' (-not (Test-Path -LiteralPath (Join-Path $repo 'artifacts\asset-export'))) ''

Write-Host '6: run needs a slot and the gate before any copy'
$assetsBefore = Get-TreeHash (Join-Path $repo 'Assets')
$r = Invoke-OrchAssetCli @('asset', 'export', 'run', 'Condran_Kits\gate', '-Execute', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner)
Check 'run without -Slot exits 2 needs-slot' ($r.exit -eq 2 -and $r.out -match 'needs-slot') "exit=$($r.exit) $($r.out)"
Check 'needs-slot copied nothing' ($assetsBefore -eq (Get-TreeHash (Join-Path $repo 'Assets'))) ''
$r = Invoke-OrchAssetCli @('asset', 'export', 'run', 'Condran_Kits\gate', '-Execute', '-Slot', 'wrong', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner)
Check 'run with the wrong slot exits 6' ($r.exit -eq 6 -and $r.out -match 'blocked') "exit=$($r.exit) $($r.out)"
Check 'gate refusal copied nothing' ($assetsBefore -eq (Get-TreeHash (Join-Path $repo 'Assets'))) ''

Write-Host '7: dirty-before stops the run'
$r = Invoke-OrchAssetCli @('asset', 'export', 'run', 'Condran_Kits\dirty', '-Execute', '-Slot', 'e1', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner) @{ ORCH_EXPORT_FAKE_DIRTY = 'dirtyAssets=1 dirtyScenes=0' }
Check 'dirty dirtyAssets=1 exits 1' ($r.exit -eq 1 -and $r.out -match 'dirtyAssets=1') "exit=$($r.exit) $($r.out)"
Check 'dirty run copied nothing' ($assetsBefore -eq (Get-TreeHash (Join-Path $repo 'Assets'))) ''

Write-Host '8: run copies, backs up and leaves the .meta bytes alone'
$metaPath = Join-Path $repo 'Assets\03_Props\run.fbx.meta'
$metaBefore = (Get-FileHash -LiteralPath $metaPath -Algorithm SHA256).Hash
$r = Invoke-OrchAssetCli @('asset', 'export', 'run', 'Condran_Kits\run', '-Execute', '-Slot', 'e1', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner)
Check 'happy run exits 0 ok=true' ($r.exit -eq 0 -and $r.out -match 'ok=true') "exit=$($r.exit) $($r.out)"
$reportPath = Join-Path $repo 'artifacts\asset-export\Condran_Kits__run.json'
Check 'run wrote the report' (Test-Path -LiteralPath $reportPath) $reportPath
$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
Check 'report ok, copied 1, same 0, slot e1' ($report.ok -and @($report.copied).Count -eq 1 -and [int]$report.same -eq 0 -and $report.slot -eq 'e1') ($report | ConvertTo-Json -Depth 5 -Compress)
Check 'library bytes reached Unity' ((Get-Content -LiteralPath (Join-Path $repo 'Assets\03_Props\run.fbx') -Raw) -eq 'run-v2') ''
$backup = @(Get-ChildItem -LiteralPath (Join-Path $repo 'artifacts\asset-export\runs') -Recurse -File | Where-Object { $_.Name -eq 'run.fbx' -and $_.FullName -match '\\backup\\' })
Check 'old Unity bytes were backed up' ($backup.Count -eq 1 -and (Get-Content -LiteralPath $backup[0].FullName -Raw) -eq 'run-old') ''
Check '.meta bytes are identical' ($metaBefore -eq (Get-FileHash -LiteralPath $metaPath -Algorithm SHA256).Hash) ''
Check 'report records dirty-before and refresh' ($report.dirtyBefore -eq 'dirtyAssets=0 dirtyScenes=0' -and $report.refresh -eq 'refreshed=true') ($report | ConvertTo-Json -Depth 5 -Compress)

Write-Host '9: a refresh that creates a .meta fails and lists it'
$newMeta = Join-Path $repo 'Assets\03_Props\refresh-added.fbx.meta'
$r = Invoke-OrchAssetCli @('asset', 'export', 'run', 'Condran_Kits\refresh', '-Execute', '-Slot', 'e1', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner) @{ ORCH_EXPORT_FAKE_META = $newMeta }
Check 'new .meta exits 1' ($r.exit -eq 1 -and $r.out -match 'meta files changed') "exit=$($r.exit) $($r.out)"
$report = Get-Content -LiteralPath (Join-Path $repo 'artifacts\asset-export\Condran_Kits__refresh.json') -Raw | ConvertFrom-Json
Check 'report metaChanges lists the new .meta' (@($report.metaChanges | Where-Object { $_ -match 'refresh-added\.fbx\.meta' }).Count -gt 0) ($report | ConvertTo-Json -Depth 5 -Compress)
Check 'the new .meta still exists' (Test-Path -LiteralPath $newMeta) $newMeta

Write-Host '10: kit and vehicle plans resolve their item trees'
$r = Invoke-OrchAssetCli @('asset', 'kit-fence', 'run', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender)
Check 'kit-fence plan exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
Check 'kit-fence --out is the resolved item folder' ($r.out -match [regex]::Escape("--out $root\Condran_Kits\fence-kit")) $r.out
$r = Invoke-OrchAssetCli @('asset', 'kit-fence', 'run', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender, '-Param', 'item=..\Condran_Kits\x')
Check 'kit item with .. exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'kit-fence', 'run', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender) @{ CONDRAN_ASSETS_ROOT = '' }
Check 'kit with the root unset exits 3' ($r.exit -eq 3 -and $r.out -match 'asset library root not set') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'vehicle', 'run', '-StateRoot', $store, '-TestRepoRoot', $repo, '-Param', 'car=Sedan', '-Param', 'item=Condran_Vehicles\Harley')
Check 'vehicle plan selects one car and the item folder' ($r.exit -eq 0 -and $r.out -match '-Only Sedan' -and $r.out -match [regex]::Escape("-ExportDir $root\Condran_Vehicles\Harley")) "exit=$($r.exit) $($r.out)"

Write-Host '11: raw tree is protected and never written'
$rawItem = 'Condran_Kits\' + $rawName + '\raw'
Check-Exit3 @('asset', 'ready', $rawItem, '-By', 'tester', '-StateRoot', $store) 'protected tree'
Check-Exit3 @('asset', 'export', 'plan', $rawItem, '-StateRoot', $store, '-TestRepoRoot', $repo) 'protected tree'
Check-Exit3 @('asset', 'export', 'run', $rawItem, '-Execute', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner) 'protected tree'
Check-Exit3 @('asset', 'kit-fence', 'run', '-StateRoot', $store, '-TestRepoRoot', $repo, '-TestBlenderPath', $fakeBlender, '-Param', ('item=' + $rawItem)) 'protected tree'
Check-Exit3 @('asset', 'export', 'list', '-StateRoot', $store) 'protected tree' @{ CONDRAN_ASSETS_LIBRARY_CONFIG = $buildRawConfig }
Check 'raw tree hash is unchanged at the end' ($rawBefore -eq (Get-TreeHash $raw)) ''

Write-Host '12: committed config is the A: decision'
$committed = Get-Content -LiteralPath (Join-Path $labRoot 'scripts\orch\recipes\asset-library.json') -Raw | ConvertFrom-Json
Check 'committed root is A:\Condran_Game_Assets' ($committed.root -eq 'A:\Condran_Game_Assets') $committed.root
Check 'committed itemTrees are the two siblings' ((@($committed.itemTrees) -join ',') -eq 'Condran_Kits,Condran_Vehicles') (@($committed.itemTrees) -join ',')
Check 'committed protectedTrees are D: and the Cleaned tree' ((@($committed.protectedTrees) -join '|') -eq 'D:\Condran_Game_Assets|{root}\Condran_Cleaned_Models') (@($committed.protectedTrees) -join '|')
Check 'committed exportIgnore has the manifest and log' ((@($committed.exportIgnore) -join ',') -eq 'ready.json,*-manifest*.json,*.log') (@($committed.exportIgnore) -join ',')

Write-Host '13: source scan'
$scan = @(
    'scripts\orch\OrchAsset.ps1', 'scripts\orch\OrchAssetCheck.ps1',
    'scripts\orch\OrchAssetLibrary.ps1', 'scripts\orch\OrchAssetExport.ps1',
    'scripts\orch\OrchAssetRun.ps1', 'scripts\orch\orch.ps1',
    'scripts\orch\recipes\asset-evals\export-dirty-before.cs',
    'scripts\orch\recipes\asset-evals\export-refresh.cs'
)
foreach ($relative in $scan) {
    $text = Get-Content -LiteralPath (Join-Path $labRoot $relative) -Raw
    Check "$relative has no drive-letter library root" ($text -notmatch '[A-Za-z]:\\Condran') ''
}
foreach ($relative in @('scripts\orch\recipes\asset-evals\export-dirty-before.cs', 'scripts\orch\recipes\asset-evals\export-refresh.cs')) {
    $text = Get-Content -LiteralPath (Join-Path $labRoot $relative) -Raw
    Check "$relative is read-only" ($text -notmatch 'SaveAssets|SaveScene|SetDirty') ''
}

$env:CONDRAN_ASSETS_ROOT = $savedRoot
$env:CONDRAN_ASSETS_LIBRARY_CONFIG = $savedConfig
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
Remove-Item -LiteralPath $runRoot -Recurse -Force -ErrorAction SilentlyContinue
if ($script:failures -gt 0) { exit 1 }
exit 0
