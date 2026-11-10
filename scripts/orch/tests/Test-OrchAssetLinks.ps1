# Test-OrchAssetLinks.ps1 - hard-linked _shared files: link plan rule, write-through guard and export guards.
# Every fake library and repo lives under this lab's test-state or its sibling tmp-* folders.
[CmdletBinding()]
param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labParent = Split-Path $labRoot -Parent
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID
$runRoot = Join-Path $labParent ('tmp-links-' + $stamp)
$caseRoot = Join-Path (Join-Path $labRoot 'test-state') ('asset-links-' + $stamp)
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
function Get-Sha([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return 'MISSING' }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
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
function New-LinkLog([bool] $WithLinkLog = $true) {
    $config = [ordered]@{
        schema = 'orch.asset.library/1'; root = $root
        itemTrees = @('Condran_Kits', 'Condran_Vehicles'); build = '_build'
        sourceMap = '_organise\unity-source-map.tsv'
        mapColumns = [ordered]@{ library = 'library_path'; unity = 'unity_path'; guid = 'guid'; sha256 = 'sha256'; status = 'status' }
        protectedTrees = @(); exportIgnore = @('ready.json', '*-manifest*.json', '*.log')
    }
    if ($WithLinkLog) { $config['linkLog'] = '_organise\texture-links-all.tsv' }
    $path = Join-Path $runRoot ($(if ($WithLinkLog) { 'asset-library.json' } else { 'asset-library-nolink.json' }))
    Write-Text $path ($config | ConvertTo-Json -Depth 6)
    return $path
}
$null = New-Item -ItemType Directory -Path $root, $repo, $store, $blenderStore -Force
$script:mapRows = @()
$script:linkRows = @()
$sharedDir = 'UnityLibrary\_shared\02_Shared\Prefabs\Props Library\Fences\Modular_Kit\Materials'
$itemFileRel = 'Condran_Kits\fence-kit\M_FenceKit_Steel.mat'
$sharedFileRel = $sharedDir + '\M_FenceKit_Steel.mat'
$sharedPath = New-File $sharedFileRel 'shared-v1'
$itemPath = New-HardLink $itemFileRel $sharedPath
Add-MapRow $sharedFileRel 'Assets\03_Props\Materials\M_FenceKit_Steel.mat' (New-GuId 1)
Add-LinkRow $itemFileRel $sharedFileRel
$null = New-UnityTarget 'Assets\03_Props\Materials\M_FenceKit_Steel.mat' 'shared-v1' (New-GuId 1)
$null = New-File 'Condran_Kits\fence-kit\kit-manifest.json' '{"pieces":[1]}'

# control (a): sha differs, source without map row, ambiguous, direct map row wins
$null = New-File ($sharedDir + '\mismatch.mat') 'source-v1'
$null = New-File 'Condran_Kits\mismatch\x.mat' 'item-v2'
Add-MapRow ($sharedDir + '\mismatch.mat') 'Assets\03_Props\mismatch.mat' (New-GuId 2)
Add-LinkRow 'Condran_Kits\mismatch\x.mat' ($sharedDir + '\mismatch.mat')
$null = New-UnityTarget 'Assets\03_Props\mismatch.mat' 'source-v1' (New-GuId 2)
$null = New-File ($sharedDir + '\nomap.mat') 'nomap-v1'
$null = New-File 'Condran_Kits\nomap\x.mat' 'nomap-v1'
Add-LinkRow 'Condran_Kits\nomap\x.mat' ($sharedDir + '\nomap.mat')
$null = New-File ($sharedDir + '\ambig-a.mat') 'ambig-v1'
$null = New-File ($sharedDir + '\ambig-b.mat') 'ambig-v1'
$null = New-File 'Condran_Kits\ambig\x.mat' 'ambig-v1'
Add-LinkRow 'Condran_Kits\ambig\x.mat' ($sharedDir + '\ambig-a.mat')
Add-LinkRow 'Condran_Kits\ambig\x.mat' ($sharedDir + '\ambig-b.mat')
$null = New-File 'Condran_Kits\direct\x.mat' 'direct-v1'
Add-MapRow 'Condran_Kits\direct\x.mat' 'Assets\03_Props\direct.mat' (New-GuId 3)
$null = New-UnityTarget 'Assets\03_Props\direct.mat' 'direct-v1' (New-GuId 3)
$null = New-File ($sharedDir + '\direct-other.mat') 'other-v1'
Add-LinkRow 'Condran_Kits\direct\x.mat' ($sharedDir + '\direct-other.mat')

# control (b): shared and its Unity target differ
$sharedChangedRel = $sharedDir + '\changed.mat'
$changedSource = New-File $sharedChangedRel 'shared-v2'
$changedItem = New-HardLink 'Condran_Kits\changed\changed.mat' $changedSource
Add-MapRow $sharedChangedRel 'Assets\03_Props\Materials\changed.mat' (New-GuId 4)
Add-LinkRow 'Condran_Kits\changed\changed.mat' $sharedChangedRel
$changedTarget = New-UnityTarget 'Assets\03_Props\Materials\changed.mat' 'shared-old' (New-GuId 4)

# control (c): library build guard
$guardSource = New-File ($sharedDir + '\guarded.mat') 'guard-v1'
$guardItem = New-HardLink 'Condran_Kits\linked-kit\guarded.mat' $guardSource
$null = New-File 'Condran_Kits\linked-kit\kit-manifest.json' '{"pieces":[2]}'
$unpatchedSource = New-File ($sharedDir + '\unpatched.mat') 'unpatched-v1'
$unpatchedItem = New-HardLink 'Condran_Kits\unpatched-kit\unpatched.mat' $unpatchedSource

# linked-target: Unity destination is a hard link to a sentinel outside the repo
$targetSentinel = Join-Path $runRoot 'target-sentinel.dat'
Write-Text $targetSentinel 'target-v1'
$null = New-File 'Condran_Kits\linked-target\x.fbx' 'target-v1'
Add-MapRow 'Condran_Kits\linked-target\x.fbx' 'Assets\03_Props\linked-target.fbx' (New-GuId 5)
$targetMeta = Join-Path $repo 'Assets\03_Props\linked-target.fbx.meta'
Write-Text $targetMeta ("fileFormatVersion: 2`nguid: " + (New-GuId 5) + "`n")
$null = New-Item -ItemType HardLink -Path (Join-Path $repo 'Assets\03_Props\linked-target.fbx') -Target $targetSentinel

# fail-closed fixtures: a locked linked item and a locked Unity target
$lockedSource = New-File ($sharedDir + '\locked.mat') 'locked-v1'
$lockedItem = New-HardLink 'Condran_Kits\locked-kit\locked.mat' $lockedSource
$null = New-File 'Condran_Kits\locked-kit\kit-manifest.json' '{"pieces":[3]}'
$null = New-File 'Condran_Kits\locked-target\x.fbx' 'locked-target-v1'
Add-MapRow 'Condran_Kits\locked-target\x.fbx' 'Assets\03_Props\locked-target.fbx' (New-GuId 6)
$lockedTarget = New-UnityTarget 'Assets\03_Props\locked-target.fbx' 'locked-target-v1' (New-GuId 6)

$headers = "library_path`tunity_path`tguid`tsha256`tstatus"
Write-Text (Join-Path $root '_organise\unity-source-map.tsv') (($headers + "`n" + ($script:mapRows -join "`n")) + "`n")
$linkHeader = "link_path`tsource_path`tkind`tsize`tresult"
Write-Text (Join-Path $root '_organise\texture-links-all.tsv') (($linkHeader + "`n" + ($script:linkRows -join "`n")) + "`n")

# ready marker hard-linked to a sentinel
$readyFolder = 'Condran_Kits\ready-linked'
$null = New-File ($readyFolder + '\a.txt') 'ready-file'
$readySentinel = Join-Path $runRoot 'ready-sentinel.txt'
Write-Text $readySentinel 'ready-sentinel'
$null = New-HardLink ($readyFolder + '\ready.json') $readySentinel

$configPath = New-LinkLog $true
$noLinkConfig = New-LinkLog $false
$fakeRoot = Join-Path $caseRoot 'fakes'
$fake = Join-Path $fakeRoot 'fake.ps1'
Write-Text $fake 'exit 0'
$fakeRunner = Join-Path $fakeRoot 'fake-run-unity.ps1'
Write-Text $fakeRunner 'exit 0'
$fakeBlender = Join-Path $fakeRoot 'fake-blender.ps1'
Write-Text $fakeBlender 'exit 0'
$builder = Join-Path $fakeRoot 'builder.ps1'
$builderBody = @'
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'builder-ran.txt'), 'ran')
exit 0
'@
Write-Text $builder $builderBody
Add-TestEvent $store 'queue.book' @{ id = 'e1'; owner = 'tester'; kind = 'editor'; booking = 'fake.json' }
Add-TestEvent $store 'queue.go' @{ id = 'e1' }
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
$configObject = Get-OrchAssetLibraryConfig
foreach ($item in @('Condran_Kits\fence-kit', 'Condran_Kits\mismatch', 'Condran_Kits\nomap', 'Condran_Kits\ambig',
        'Condran_Kits\direct', 'Condran_Kits\changed', 'Condran_Kits\linked-target', 'Condran_Kits\locked-target')) {
    $null = New-OrchAssetReadyMarker $configObject $item 'tester' $false
}
function Invoke-KitRun([string] $Item, [string] $Executor) {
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
            '-TestExecutorPath', $Executor, '-Param', ('item=' + $Item))
        return (Invoke-OrchAssetRunCommand -Entry $entry -Type 'kit-fence' -Parsed $parsed -StateRoot $blenderStore -RepoRoot $repo)
    } finally {
        Remove-Item Function:\Get-Process -ErrorAction SilentlyContinue
    }
}
Write-Host '1: a hard-linked item plans through the _shared map row as same'
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\fence-kit', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'linked positive exits 0 with same=1 copy=0' ($r.exit -eq 0 -and $r.out -match 'copy=0 same=1 refused=0') "exit=$($r.exit) $($r.out)"
Check 'linked positive is not no-map-row' ($r.out -notmatch 'no-map-row') $r.out
Check 'linked same names the _shared source' ($r.out -match 'shared source UnityLibrary\\_shared') $r.out
$plan = Get-OrchAssetExportPlan $configObject (Read-OrchAssetSourceMap $configObject) $repo 'Condran_Kits\fence-kit'
Check 'plan record is same through the source row' (@($plan.Files).Count -eq 1 -and $plan.Files[0].Status -eq 'same') ($plan.Files | ConvertTo-Json -Depth 4 -Compress)

Write-Host '2: control (a): link sha mismatch, no source row, ambiguous, direct row wins'
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\mismatch', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'sha mismatch refuses link-sha-mismatch' ($r.exit -eq 1 -and $r.out -match 'link-sha-mismatch') "exit=$($r.exit) $($r.out)"
Check 'sha mismatch is never same or copy' ($r.out -notmatch '(?m)^(same|copy) ') $r.out
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\nomap', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'link source without a map row is no-map-row via link' ($r.exit -eq 1 -and $r.out -match 'no-map-row' -and $r.out -match 'via link') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\ambig', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'two sources for one link path is link-ambiguous' ($r.exit -eq 1 -and $r.out -match 'link-ambiguous') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\direct', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'direct map row wins over the link row' ($r.exit -eq 0 -and $r.out -match 'same=1' -and $r.out -notmatch 'link-sha-mismatch') "exit=$($r.exit) $($r.out)"

Write-Host '3: control (b): changed _shared refuses and export run writes nothing'
$changedBefore = Get-Sha $changedTarget
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\changed', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'changed _shared refuses shared-changed' ($r.exit -eq 1 -and $r.out -match 'shared-changed') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli (@('asset', 'export', 'run', 'Condran_Kits\changed', '-Execute', '-Slot', 'e1', '-StateRoot', $store,
    '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner))
Check 'export run of a changed _shared stays refused' ($r.exit -eq 1 -and $r.out -match 'shared-changed') "exit=$($r.exit) $($r.out)"
Check 'export run left the Unity target bytes alone' ($changedBefore -eq (Get-Sha $changedTarget)) ''

Write-Host '4: control (c): the build guard breaks the item link before launch'
$guardBefore = Get-Sha $guardSource
Check 'guard fixture starts with link count 2' ((Get-OrchAssetLinkCount $guardItem) -eq 2) "count=$((Get-OrchAssetLinkCount $guardItem))"
$guardOut = Invoke-KitRun 'Condran_Kits\linked-kit' $fake
Check 'guarded kit run exits 0' ($script:OrchResultExit -eq 0 -and $guardOut.Data.status -eq 'passed') "exit=$($script:OrchResultExit) $($guardOut.Text -join ' ')"
Check 'guarded item link count is 1' ((Get-OrchAssetLinkCount $guardItem) -eq 1) "count=$((Get-OrchAssetLinkCount $guardItem))"
Check 'guarded _shared bytes are unchanged' ($guardBefore -eq (Get-Sha $guardSource)) ''
$result = $guardOut.Data
Check 'run record lists the broken link' ($null -ne $result -and @($result.linksBroken) -contains 'guarded.mat') ($result | ConvertTo-Json -Depth 4 -Compress)
[IO.File]::WriteAllText($guardItem, 'builder-v2', (New-Object Text.UTF8Encoding($false)))
Check 'mock in-place build leaves the _shared copy unchanged' ($guardBefore -eq (Get-Sha $guardSource)) ''
Check 'mock in-place build changed the item copy' ((Get-Content -LiteralPath $guardItem -Raw) -eq 'builder-v2') ''

$unpatchedBefore = Get-Sha $unpatchedSource
Check 'unpatched fixture starts with link count 2' ((Get-OrchAssetLinkCount $unpatchedSource) -eq 2) "count=$((Get-OrchAssetLinkCount $unpatchedSource))"
[IO.File]::WriteAllText($unpatchedItem, 'unpatched-v2', (New-Object Text.UTF8Encoding($false)))
Check 'unpatched in-place write changes the _shared file' ($unpatchedBefore -ne (Get-Sha $unpatchedSource)) ''

Write-Host '4b: an unreadable linked item stops the build before launch'
$builderMarker = Join-Path $fakeRoot 'builder-ran.txt'
$lockedBefore = Get-Sha $lockedSource
$lockedStream = $null
try {
    $lockedStream = [IO.File]::Open($lockedItem, 'Open', 'Read', 'None')
    $lockedOut = Invoke-KitRun 'Condran_Kits\locked-kit' $builder
} finally {
    if ($null -ne $lockedStream) { $lockedStream.Dispose() }
}
Check 'locked linked item run exits 1' ($script:OrchResultExit -eq 1) "exit=$($script:OrchResultExit) $($lockedOut.Text)"
Check 'locked linked item names the unknown count' (($lockedOut.Text -join "`n") -match 'link count unknown') ($lockedOut.Text -join "`n")
$lockedResult = $lockedOut.Data
Check 'locked linked item records link-break-failed' ($null -ne $lockedResult -and $lockedResult.errorCode -eq 'link-break-failed' -and $lockedResult.status -eq 'failed') ($lockedResult | ConvertTo-Json -Depth 4 -Compress)
Check 'locked linked item wrote the failed record' (Test-Path -LiteralPath (Join-Path $lockedResult.artifacts.runDir 'result.json')) ''
Check 'locked linked item did not launch the builder' (-not (Test-Path -LiteralPath $builderMarker)) ''
Check 'locked linked item leaves the _shared bytes unchanged' ($lockedBefore -eq (Get-Sha $lockedSource)) ''

Write-Host '5: ready.json is replaced, never written through a hard link'
$readyBefore = Get-Sha $readySentinel
$r = Invoke-OrchAssetCli (@('asset', 'ready', 'Condran_Kits\ready-linked', '-By', 'tester', '-StateRoot', $store))
Check 'ready on a linked marker exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
Check 'ready sentinel bytes are unchanged' ($readyBefore -eq (Get-Sha $readySentinel)) ''
Check 'ready marker has its own content' ((Get-Content -LiteralPath (Join-Path $root ($readyFolder + '\ready.json')) -Raw) -match 'orch.asset.ready/1') ''

Write-Host '6: a hard-linked Unity destination is linked-target and is not written'
$sentinelBefore = Get-Sha $targetSentinel
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\linked-target', '-StateRoot', $store, '-TestRepoRoot', $repo))
Check 'linked Unity destination refuses linked-target' ($r.exit -eq 1 -and $r.out -match 'linked-target') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli (@('asset', 'export', 'run', 'Condran_Kits\linked-target', '-Execute', '-Slot', 'e1', '-StateRoot', $store,
    '-TestRepoRoot', $repo, '-TestExecutorPath', $fake, '-TestUnityJobPath', $fakeRunner))
Check 'linked-target export run stays refused' ($r.exit -eq 1 -and $r.out -match 'linked-target') "exit=$($r.exit) $($r.out)"
Check 'linked-target sentinel bytes are unchanged' ($sentinelBefore -eq (Get-Sha $targetSentinel)) ''

Write-Host '6b: an unreadable Unity target refuses link-unknown'
$targetStream = $null
try {
    $targetStream = [IO.File]::Open($lockedTarget, 'Open', 'Read', 'None')
    $r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\locked-target', '-StateRoot', $store, '-TestRepoRoot', $repo))
} finally {
    if ($null -ne $targetStream) { $targetStream.Dispose() }
}
Check 'unreadable Unity target refuses link-unknown' ($r.exit -eq 1 -and $r.out -match 'link-unknown') "exit=$($r.exit) $($r.out)"
Check 'link-unknown detail names the unknown count' ($r.out -match 'link count unknown') $r.out
Check 'link-unknown is never same or copy' ($r.out -notmatch '(?m)^(same|copy) ') $r.out

Write-Host '7: a missing linkLog keeps the old no-map-row behaviour'
$r = Invoke-OrchAssetCli (@('asset', 'export', 'plan', 'Condran_Kits\fence-kit', '-StateRoot', $store, '-TestRepoRoot', $repo)) @{
    CONDRAN_ASSETS_LIBRARY_CONFIG = $noLinkConfig
}
Check 'missing linkLog refuses no-map-row' ($r.exit -eq 1 -and $r.out -match 'no-map-row') "exit=$($r.exit) $($r.out)"

Write-Host '8: committed config names the link log'
$committed = Get-Content -LiteralPath (Join-Path $labRoot 'scripts\orch\recipes\asset-library.json') -Raw | ConvertFrom-Json
Check 'committed linkLog is the texture link log' ($committed.linkLog -eq '_organise\texture-links-all.tsv') $committed.linkLog

$env:CONDRAN_ASSETS_ROOT = $savedRoot
$env:CONDRAN_ASSETS_LIBRARY_CONFIG = $savedConfig
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
Remove-Item -LiteralPath $runRoot, $caseRoot -Recurse -Force -ErrorAction SilentlyContinue
if ($script:failures -gt 0) { exit 1 }
exit 0
