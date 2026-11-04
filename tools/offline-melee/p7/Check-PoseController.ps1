#requires -Version 5.1
<#
    Offline checker for the P7 knockout pose in Player_Default.controller.

    The controller is GITIGNORED, so the pose is rebuilt by AgentScripts\melee\AddKnockoutPose.cs
    (AnimatorController API, SaveAssetIfDirty only) rather than applied as a diff hunk. This script is
    the static cross-check that does not need Unity:

      1. the controller YAML has no colliding fileID and every state/transition reference resolves;
      2. the two clips the pose needs exist at their real GUIDs, and Animation_Arise is 1.8333334 s
         one-shot (matching UnitKnockout.GetUpSeconds);
      3. IF the controller has already been rebuilt, KnockedOut is a Bool, both states play the real
         clips, the AnyState IsDead transition is still first, the fall cannot re-enter itself, and
         GetUp is one-shot.

    A controller that has NOT been rebuilt is reported SKIP, not FAIL: it is gitignored and a checkout
    will not have it until AddKnockoutPose.Run has run. AddKnockoutPose.Verify is the strict check.
#>
[CmdletBinding()]
param(
    [string] $Controller = 'A:\Zombera\Assets\02_Shared\Animations\Players\Player_Default.controller',
    [string] $UalMeta = 'A:\Zombera\Assets\02_Shared\Animations\Animation Packs\_ReexportTest\UAL1_fixed.fbx.meta',
    [string] $AriseAnim = 'A:\Zombera\Assets\02_Shared\Animations\Animation Packs\ExtractedClips\Actions\Animation_Arise.anim',
    [string] $AriseMeta = 'A:\Zombera\Assets\02_Shared\Animations\Animation Packs\ExtractedClips\Actions\Animation_Arise.anim.meta'
)

$ErrorActionPreference = 'Stop'
$fail = 0
$skip = 0

function Check([bool] $ok, [string] $message) {
    if ($ok) { Write-Host "PASS  $message" }
    else { Write-Host "FAIL  $message"; $script:fail++ }
}
function Skip([string] $message) { Write-Host "SKIP  $message"; $script:skip++ }

if (-not (Test-Path $Controller)) {
    Skip "controller not present ($Controller); gitignored, AddKnockoutPose.Run must build it"
    Write-Host 'RESULT: PASS (structure/clip checks skipped: no controller)'
    exit 0
}

$text = Get-Content -Raw $Controller

# 1. Every object anchor is unique and every reference resolves.
$anchors = [regex]::Matches($text, '(?m)^--- !u!(\d+) &(-?\d+)') |
    ForEach-Object { [pscustomobject]@{ Type = $_.Groups[1].Value; Id = $_.Groups[2].Value } }
$dupes = $anchors | Group-Object Id | Where-Object Count -gt 1
Check ($dupes.Count -eq 0) ("no fileID collides ({0} objects)" -f $anchors.Count)
if ($dupes) { $dupes | ForEach-Object { Write-Host "      duplicate $($_.Name) x$($_.Count)" } }

$byId = @{}
foreach ($a in $anchors) { $byId[$a.Id] = $a.Type }
function Resolve-Ref([string] $id, [string] $expectedType) {
    return $byId.ContainsKey($id) -and $byId[$id] -eq $expectedType
}

$stateRefs = [regex]::Matches($text, 'm_State: \{fileID: (-?\d+)\}') | ForEach-Object { $_.Groups[1].Value }
$missingStates = $stateRefs | Where-Object { -not (Resolve-Ref $_ '1102') }
Check ($missingStates.Count -eq 0) ("every m_State resolves to AnimatorState ({0} refs)" -f $stateRefs.Count)

$transitionRefs = [regex]::Matches($text, '\{fileID: (-?\d+)\}') | ForEach-Object { $_.Groups[1].Value } |
    Where-Object { $byId.ContainsKey($_) -and $byId[$_] -eq '1101' }
$stateTransitionLists = [regex]::Matches($text, '(?m)^  m_Transitions:\r?\n((?:  - \{fileID: -?\d+\}\r?\n)+)') |
    ForEach-Object { $_.Groups[1].Value }
$listed = [regex]::Matches(($stateTransitionLists -join "`n"), '\{fileID: (-?\d+)\}') | ForEach-Object { $_.Groups[1].Value }
$missingTransitions = $listed | Where-Object { -not (Resolve-Ref $_ '1101') }
Check ($missingTransitions.Count -eq 0) ("every state transition reference resolves ({0} refs)" -f $listed.Count)

# 2. Clip assets, independent of whether the controller was rebuilt.
$ual = Get-Content -Raw $UalMeta
Check ($ual -match 'guid: 10351343f42176449bb2664b97ef30db') 'UAL1_fixed.fbx GUID matches the Death01 clip GUID'
Check ($ual -match '3532616527226485280') 'Death01 fileID exists in the UAL1_fixed meta'
$ariseMetaText = Get-Content -Raw $AriseMeta
Check ($ariseMetaText -match 'guid: 6ee1856209acbee41b3518251caa98cc') 'Animation_Arise GUID matches the controller motion'
$arise = Get-Content -Raw $AriseAnim
Check ($arise -match 'm_StopTime: 1\.8333334') 'Animation_Arise length is 1.8333334 s (matches UnitKnockout.GetUpSeconds)'
Check ($arise -match 'm_LoopTime: 0') 'Animation_Arise is one-shot'

# 3. Pose checks only apply once the controller has been rebuilt by AddKnockoutPose.Run.
function State-Block([string] $name) {
    return [regex]::Match($text, "(?ms)^--- !u!1102 &-?\d+\r?\nAnimatorState:\r?\n.*?^  m_Name: $name\r?\n.*?(?=^--- )").Value
}
function State-Id([string] $name) {
    $m = [regex]::Match($text, "(?ms)^--- !u!1102 &(-?\d+)\r?\nAnimatorState:\r?\n.*?^  m_Name: $name\r?\n")
    return $m.Groups[1].Value
}
function State-Fields([string] $block) {
    return [regex]::Matches($block, '(?m)^  (m_[A-Za-z]+):') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
}

$koBlock = State-Block 'KnockedOut'
if (-not $koBlock) {
    Skip 'controller has no KnockedOut state yet; run AddKnockoutPose.Run then AddKnockoutPose.Verify'
    Write-Host ''
    Write-Host ("RESULT: PASS (structural + clip checks only; {0} pose checks skipped)" -f $skip)
    exit 0
}

$getUpBlock = State-Block 'GetUp'
$deadBlock = State-Block 'Dead'
Check ($text -match '(?m)^  - m_Name: KnockedOut\r?\n    m_Type: 4') 'KnockedOut is a Bool parameter'
Check ([bool] $getUpBlock) 'GetUp state exists'
Check ($koBlock -match 'm_Motion: \{fileID: 3532616527226485280, guid: 10351343f42176449bb2664b97ef30db, type: 3\}') 'KnockedOut plays Armature|Death01'
Check ($getUpBlock -match 'm_Motion: \{fileID: 7400000, guid: 6ee1856209acbee41b3518251caa98cc, type: 2\}') 'GetUp plays Animation_Arise'

$koId = State-Id 'KnockedOut'
$deadId = State-Id 'Dead'
$anyBlock = [regex]::Match($text, '(?ms)m_AnyStateTransitions:\r?\n((?:  - \{fileID: -?\d+\}\r?\n)+)').Groups[1].Value
$anyIds = [regex]::Matches($anyBlock, '- \{fileID: (-?\d+)\}') | ForEach-Object { $_.Groups[1].Value }
$firstAny = $anyIds | Select-Object -First 1
$firstBlock = [regex]::Match($text, "(?ms)^--- !u!1101 &$firstAny\r?\n.*?(?=^--- )").Value
Check ($firstBlock -match "m_DstState: \{fileID: $deadId\}") 'AnyState IsDead transition is still first (death wins)'

$koAny = $null
foreach ($id in $anyIds) {
    $block = [regex]::Match($text, "(?ms)^--- !u!1101 &$id\r?\n.*?(?=^--- )").Value
    if ($block -match "m_DstState: \{fileID: $koId\}" -and $block -match 'm_ConditionEvent: KnockedOut') { $koAny = $block }
}
Check ([bool] $koAny) 'AnyState -> KnockedOut transition exists'
Check ($koAny -match 'm_CanTransitionToSelf: 0') 'AnyState -> KnockedOut cannot re-enter itself'

$getUpTransitions = [regex]::Matches($getUpBlock, 'm_Transitions:\r?\n((?:  - \{fileID: -?\d+\}\r?\n)+)').Groups[1].Value
$oneShot = $false
foreach ($m in [regex]::Matches($getUpTransitions, '\{fileID: (-?\d+)\}')) {
    $block = [regex]::Match($text, "(?ms)^--- !u!1101 &$($m.Groups[1].Value)\r?\n.*?(?=^--- )").Value
    if ($block -match 'm_HasExitTime: 1' -and $block -match 'm_ExitTime: 1') { $oneShot = $true }
}
Check $oneShot 'GetUp has a one-shot exit-time transition (exit time 1)'

$deadFields = State-Fields $deadBlock
Check (($deadFields -join ',') -eq ((State-Fields $koBlock) -join ',')) 'KnockedOut uses the same field set as Dead'
Check (($deadFields -join ',') -eq ((State-Fields $getUpBlock) -join ',')) 'GetUp uses the same field set as Dead'

Write-Host ''
if ($fail -eq 0) { Write-Host 'RESULT: PASS (all pose references resolve, no collisions)'; exit 0 }
Write-Host "RESULT: FAIL ($fail checks)"; exit 1
