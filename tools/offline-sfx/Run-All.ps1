#requires -Version 5.1
<#
    One-command offline build + test for the staged SFX service (v1/v1b, v2a, v2b, v2c, v3a, v3c, v3d, v3e, v3f, v3g, v3h, v3i, v3j, v3k, v3l, v3m, v3n, v3o, v3p, v3q, v3r, v3s, v3t, v3u, v3v, live, v3f-live, v3fj).
    No Unity, no dotnet test.

      -Stage v1 (default) reads artifacts\sfx\stage; -Stage v2a reads stage-v2a; -Stage v2b reads stage-v2b;
      -Stage v2c reads stage-v2c; -Stage v3a reads stage-v3a; -Stage v3c reads stage-v3c; -Stage v3d reads stage-v3d.
      -Stage v3e reads stage-v3e and points ZOMBERA_SFX_MAPPING at stage-v3e\mapping.md (40 rows).
      -Stage v3f reads stage-v3f, points ZOMBERA_SFX_MAPPING at stage-v3f\mapping.md (40 rows) and adds the
      harness-only Zombera.AI.StealthContract stub from tools\offline-sfx\contract ONLY while the live
      Zombera.AI.dll lacks StealthActionEvent (it now defines it, so the stub is skipped and CS0433 avoided).
      v3d also points ZOMBERA_SFX_MAPPING at stage-v3d\mapping.md (38 rows).
      -Stage v3g reads stage-v3g, points ZOMBERA_SFX_MAPPING at stage-v3g\mapping.md (50 rows) and loads the
      harness-only Zombera.Gameplay.WeaponContract stub (WeaponEvents.cs; the live Zombera.Gameplay.dll lacks
      those types); the stealth stub is skipped for the same reason as v3f.
      -Stage v3h reads stage-v3h (stage-v3d + graze routing) and points ZOMBERA_SFX_MAPPING at
      stage-v3h\mapping.md (38 rows); no harness-only stub is needed (v3h has no stealth/weapon partial).
      -Stage v3i reads stage-v3i (live folders + v3e + block/break wiring) and points ZOMBERA_SFX_MAPPING at
      stage-v3i\mapping.md (40 rows).
      -Stage v3j reads stage-v3j (live folders + player-vehicle engine sources, horn/crash and Vehicle.Crash)
      and points ZOMBERA_SFX_MAPPING at stage-v3j\mapping.md (41 rows).
      -Stage v3k reads stage-v3k (live folders + the real WeaponEvents firearm bridge, manifest and tests) and
      points ZOMBERA_SFX_MAPPING at stage-v3k\mapping.md (51 rows). It has NO weapon stub: it compiles against
      the live Zombera.Gameplay.dll. With -BreakBridgesWeaponAsmdef it copies stage-v3k\Assets to
      runs\v3k\control\snapshot, removes "Zombera.Gameplay" from the Bridges asmdef, and exits 0 only when the
      strict Bridges build fails on the weapon types (the negative control).
      -Stage v3l reads stage-v3l (the CURRENT live audio folders + manifest-only cull/volume values for the five
      gun handling cues) and points ZOMBERA_SFX_MAPPING at stage-v3l\mapping.md (51 rows). It compiles
      asmdef-strict and compile-checks AgentScripts\sfx (incl. GunSfxProbe.CheckEmpty).
      -Stage v3m reads stage-v3m (live audio folders + the RPR WeaponExplosionEvent bridge, Gun.Explosion cue,
      manifest and tests) and points ZOMBERA_SFX_MAPPING at stage-v3m\mapping.md (52 rows). It compiles
      asmdef-strict against the live Zombera.Gameplay.dll (which already defines WeaponExplosionEvent) and
      compile-checks AgentScripts\sfx (incl. the GunSfxProbe explosion row).
      -Stage v3n reads stage-v3n (current live audio folders + maxDistance 30 m on the three stealth cues,
      manifest value patch and the sibling range test) and points ZOMBERA_SFX_MAPPING at stage-v3n\mapping.md
      (52 rows). It compiles asmdef-strict and compile-checks AgentScripts\sfx (incl. StealthSfxProbe.cs).
      -Stage v3o reads stage-v3o (current live audio folders + the UiLootBuild bridge partial, ItemPickup's one
      loot event, Loot.Pickup maxDistance 30 and the hook/range tests) and points ZOMBERA_SFX_MAPPING at
      stage-v3o\mapping.md (52 rows). It compiles asmdef-strict and compile-checks AgentScripts\sfx
      (incl. UiLootBuildSfxProbe.cs).
      -Stage v3p reads stage-v3p (current live audio folders + four casing cues, the CasingLandedEvent bridge,
      optional manifest priority, the priority-steal guard and the Unity source-priority mapping) and points
      ZOMBERA_SFX_MAPPING at stage-v3p\mapping.md (56 rows). It compiles asmdef-strict and compile-checks
      AgentScripts\sfx (incl. CasingSfxProbe.cs).
      -Stage v3q reads stage-v3q (current live audio folders + the ambience-off guard on SfxAmbientController
      and the weather partial) and points ZOMBERA_SFX_MAPPING at stage-v3q\mapping.md (56 rows). It compiles
      asmdef-strict and compile-checks AgentScripts\sfx (incl. AmbientAudioProbe.cs). With -BreakBedsGuard it
      copies stage-v3q\Assets to runs\v3q\control-beds\snapshot, removes the Awake early return, and exits 0
      only when SfxAmbienceOffTests.BedsOff_AwakeCreatesNoBeds fails (the negative control).
      -Stage v3r reads stage-v3r (current live audio folders + the -6.02 dB Master snapshot entry and its
      mixer test) and points ZOMBERA_SFX_MAPPING at stage-v3r\mapping.md (56 rows). With -BreakMixerCut it
      restores the unpatched mixer in a snapshot and exits 0 only when SfxMixerCutTests fails.
      -Stage v3s reads stage-v3s (v3r + SfxIndoorGain and the SfxService indoor hook) and points
      ZOMBERA_SFX_MAPPING at stage-v3s\mapping.md (56 rows). With -BreakIndoorGain it removes the
      IndoorGainFor factor from ConfigureSource and exits 0 only when Service_ConfigureSourceMultipliesIndoorGain
      fails.
      -Stage v3t reads stage-v3t (current live audio folders + the three Vefects fire loops referenced
      IN PLACE, the in-place builder plan and its tests) and points ZOMBERA_SFX_MAPPING at
      stage-v3t\mapping.md (59 rows). It compiles asmdef-strict and compile-checks AgentScripts\sfx
      (incl. FireCueProbe.cs). With -BreakResolve it removes the in-place early return from
      SfxContentBuilder.PlanDestination in a snapshot, so an in-place row is planned as a copy, and exits 0
      only when FireManifest_BuilderPlansEveryFireClipInPlace fails.
      -Stage v3u reads stage-v3u (v3t + SfxService.GetLoopStartVolume and the recorded per-voice start
      volume) and points ZOMBERA_SFX_MAPPING at stage-v3u\mapping.md (59 rows). It compiles asmdef-strict
      and compile-checks AgentScripts\sfx (incl. the extended FireCueProbe.cs). With -BreakStartVolume it
      makes SetLoopParams also write the recorded start volume in a snapshot and exits 0 only when
      Service_SetLoopParamsDoesNotRewriteTheStartVolume fails.
      -Stage v3v reads stage-v3v (the CURRENT live audio folders + the VFX impact sink, the one-voice
      impact buffer and the footstep listener hook) and points ZOMBERA_SFX_MAPPING at
      stage-v3v\mapping.md (59 rows). It compiles asmdef-strict and compile-checks AgentScripts\sfx
      (incl. ImpactSinkProbe.cs). With -BreakImpactDefer it makes OnWeaponHit play its own cue
      immediately in a snapshot and exits 0 only when the named one-voice tests fail; with
      -BreakFootstepListener it removes the listener call from the tracker snapshot and exits 0 only
      when Hook_NotifiesOncePerEmittedFootstep fails; with -BreakUnknownCueId it changes one non-empty
      VfxSettings SfxCue to Explosion.Unknown and exits 0 only when
      VfxSettings_EveryCueIdMapsAsSpecified fails naming that id.
      -Stage live compiles and tests the CURRENT live Assets\...\Audio folders as-is (no patches), with
      ZOMBERA_SFX_MAPPING unset (the manifest test then reads the live 41-row artifacts\sfx\mapping.md).
      -Stage v3f-live copies the CURRENT live Audio, Editor\Audio and Tests\EditMode\Audio folders into
      runs\v3f-live\snapshot (deleted first), git-inits that scratch repo and applies
      artifacts\sfx\apply\sfx-v3f.diff (loud failure if it does not apply), then compiles and tests exactly
      like -Stage live, with no stealth stub and ZOMBERA_SFX_MAPPING unset.
      -Stage v3fj copies the CURRENT live Audio, Editor\Audio and Tests\EditMode\Audio folders into
      runs\v3fj\snapshot (deleted first), git-inits that scratch repo and applies BOTH
      artifacts\sfx\apply\sfx-v3f.diff and then artifacts\sfx\apply\sfx-v3j.diff (loud failure if either
      does not apply), then compiles and tests like -Stage live with ZOMBERA_SFX_MAPPING pointing at
      artifacts\sfx\stage-v3j\mapping.md (41 rows) and no harness-only stub.

      v3i, v3j, v3k, v3l, v3m, v3n, v3o, v3p, v3q, v3f-live, v3fj and live additionally compile-check every AgentScripts\sfx\*.cs against the stage assemblies
      (one build per file; a run_script body is compiled inside a generated method).

      REFERENCE MODE. live, v3f-live, v3i, v3j, v3k, v3l, v3m, v3n, v3o, v3p, v3q, v3fj and asmdef-control build the four audio assemblies
      ASMDEF-STRICT: tools\offline-sfx\Asmdef-Strict.ps1 parses each assembly's own .asmdef and passes only
      the references it lists (plus the Unity engine/editor refs), failing loudly on an unresolvable one.
      Frozen stages (v1, v2a, v2b, v2c, v3a, v3c, v3d, v3e, v3f, v3g, v3h) keep the LEGACY wide reference
      lists in compile\*.csproj. The AgentScripts probe builds (probe, probeall) always keep the legacy
      wide lists, because run_script bodies see every assembly like the Editor does.

      -Stage asmdef-control copies the CURRENT live audio folders to runs\asmdef-strict\control\snapshot
      like v3f-live (no patch) and builds strict. With -BreakTestsAsmdef it first removes the
      "Zombera.Core" line from the snapshot Tests asmdef: the run must then FAIL with CS0246 IGameEvent at
      SfxStealthCueSelectorTests.cs:282, and exits 0 only when that exact error is seen.

      -RunRootOverride <path> redirects every build/log/test output (and the legacy test root) under that path,
      so an earlier frozen stage can be re-verified without writing its own runs\<stage> folder.

      Frozen stages read a clipped copy of the live artifacts\sfx\mapping.md through a legacy root, because
      their manifest tests pin the row count they were authored against: pre-v3a stages expect 27 rows and
      v3a/v3c expect 33 (both predate the A2/A3 rows). Newer stages point ZOMBERA_SFX_MAPPING at their own
      stage mapping.md.

      1. Compiles the staged runtime, bridges, editor and probe sources against the real
         Library\ScriptAssemblies + Unity managed/editor DLLs (probe = AgentScripts\sfx\SfxProbe.cs).
      2. Builds and runs the SAME EditMode test sources through NUnitLite.
      3. Exit 0 only when every build has 0 errors and every test passes.
#>
[CmdletBinding()]
param(
    [ValidateSet('v1', 'v2a', 'v2b', 'v2c', 'v3a', 'v3c', 'v3d', 'v3e', 'v3f', 'v3g', 'v3h', 'v3i', 'v3j', 'v3k', 'v3l', 'v3m', 'v3n', 'v3o', 'v3p', 'v3q', 'v3r', 'v3s', 'v3t', 'v3u', 'v3v', 'live', 'v3f-live', 'v3fj', 'asmdef-control')] [string]$Stage = 'v1',
    [string]$RunRootOverride = '',
    [switch]$BreakTestsAsmdef,
    [switch]$BreakBridgesWeaponAsmdef,
    [switch]$BreakCasingSubscription,
    [switch]$BreakStealGuard,
    [switch]$BreakBedsGuard,
    [switch]$BreakMixerCut,
    [switch]$BreakIndoorGain,
    [switch]$BreakResolve,
    [switch]$BreakStartVolume,
    [switch]$BreakImpactDefer,
    [switch]$BreakFootstepListener,
    [switch]$BreakUnknownCueId
)

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$compileRoot = Join-Path $labRoot 'compile'
$unityDataRoot = 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Data'
. (Join-Path $labRoot 'Asmdef-Strict.ps1')

# Reference mode per stage. Strict = only the references the assembly's own .asmdef lists.
# Frozen stages keep the legacy wide lists they were authored and verified against.
$strictStages = @('live', 'v3f-live', 'v3i', 'v3j', 'v3k', 'v3l', 'v3m', 'v3n', 'v3o', 'v3p', 'v3q', 'v3r', 'v3s', 'v3t', 'v3u', 'v3v', 'v3fj', 'asmdef-control')
$legacyStages = @('v1', 'v2a', 'v2b', 'v2c', 'v3a', 'v3c', 'v3d', 'v3e', 'v3f', 'v3g', 'v3h')
$useAsmdefStrict = $strictStages -contains $Stage
if (-not $useAsmdefStrict -and -not ($legacyStages -contains $Stage)) {
    throw "stage '$Stage' has no reference-mode setting (add it to `$strictStages or `$legacyStages)"
}
if ($BreakTestsAsmdef -and $Stage -ne 'asmdef-control') {
    throw '-BreakTestsAsmdef is only valid with -Stage asmdef-control'
}
if ($BreakBridgesWeaponAsmdef -and $Stage -ne 'v3k') {
    throw '-BreakBridgesWeaponAsmdef is only valid with -Stage v3k'
}
if (($BreakCasingSubscription -or $BreakStealGuard) -and $Stage -ne 'v3p') {
    throw '-BreakCasingSubscription and -BreakStealGuard are only valid with -Stage v3p'
}
if ($BreakCasingSubscription -and $BreakStealGuard) {
    throw 'run the two v3p negative controls separately'
}
if ($BreakBedsGuard -and $Stage -ne 'v3q') {
    throw '-BreakBedsGuard is only valid with -Stage v3q'
}
if ($BreakMixerCut -and $Stage -ne 'v3r') {
    throw '-BreakMixerCut is only valid with -Stage v3r'
}
if ($BreakIndoorGain -and $Stage -ne 'v3s') {
    throw '-BreakIndoorGain is only valid with -Stage v3s'
}
if ($BreakResolve -and $Stage -ne 'v3t') {
    throw '-BreakResolve is only valid with -Stage v3t'
}
if ($BreakStartVolume -and $Stage -ne 'v3u') {
    throw '-BreakStartVolume is only valid with -Stage v3u'
}
if (($BreakImpactDefer -or $BreakFootstepListener -or $BreakUnknownCueId) -and $Stage -ne 'v3v') {
    throw '-BreakImpactDefer, -BreakFootstepListener and -BreakUnknownCueId are only valid with -Stage v3v'
}
$v3vControls = @($BreakImpactDefer, $BreakFootstepListener, $BreakUnknownCueId) |
    Where-Object { $_ }
if ($v3vControls.Count -gt 1) {
    throw 'run the three v3v negative controls separately'
}
# Resolve the override up front: v3f-live/v3fj derive their snapshot root from the run root, so an
# override must be known before that snapshot is built (otherwise it would still write runs\<stage>\snapshot).
$runRootOverridePath = if ([string]::IsNullOrWhiteSpace($RunRootOverride)) {
    ''
}
else {
    [System.IO.Path]::GetFullPath($(if ([System.IO.Path]::IsPathRooted($RunRootOverride)) {
        $RunRootOverride
    }
    else {
        Join-Path $repoRoot $RunRootOverride
    }))
}
if ($Stage -eq 'v3i') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3i'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3i'
}
elseif ($Stage -eq 'v3j') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3j'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3j'
}
elseif ($Stage -eq 'v3k') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3k'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3k'
    }
    if ($BreakBridgesWeaponAsmdef) { $stageRoot = Join-Path $runRoot 'snapshot' }
}
elseif ($Stage -eq 'v3l') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3l'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3l'
    }
}
elseif ($Stage -eq 'v3m') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3m'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3m'
    }
}
elseif ($Stage -eq 'v3n') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3n'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3n'
    }
}
elseif ($Stage -eq 'v3o') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3o'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3o'
    }
}
elseif ($Stage -eq 'v3p') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3p'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3p'
    }

    if ($BreakCasingSubscription -or $BreakStealGuard) {
        $controlName = if ($BreakCasingSubscription) { 'control-subscription' } else { 'control-steal' }
        $controlRoot = Join-Path $repoRoot ('artifacts\sfx\runs\v3p\' + $controlName)
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else { $controlRoot }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3p\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3p\mapping.md') `
            -Destination $stageRoot -Force

        if ($BreakCasingSubscription) {
            $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\Bridges\SfxGameplayBridge.Casings.cs'
            $text = [System.IO.File]::ReadAllText($target)
            $updated = [regex]::Replace($text,
                '(?m)^[ \t]*bus\.Subscribe<CasingLandedEvent>\(OnCasingLanded\);[ \t]*\r?\n', '')
            if ($updated -eq $text) { throw "control: no CasingLandedEvent subscription line in $target" }
            [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host 'CONTROL: removed the CasingLandedEvent subscription' -ForegroundColor Yellow
        }
        else {
            $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\SfxStealPolicy.cs'
            $text = [System.IO.File]::ReadAllText($target)
            $updated = [regex]::Replace($text,
                '(?m)^[ \t]*if \(best >= 0 && hasRequestPriority && requestPriority < voices\[best\]\.Priority\) return -1;[ \t]*\r?\n',
                '')
            if ($updated -eq $text) { throw "control: no steal-guard line in $target" }
            [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host 'CONTROL: removed the request-priority steal guard' -ForegroundColor Yellow
        }
    }
}
elseif ($Stage -eq 'v3q') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3q'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3q'
    }

    if ($BreakBedsGuard) {
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot 'artifacts\sfx\runs\v3q\control-beds'
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3q\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3q\mapping.md') `
            -Destination $stageRoot -Force

        $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\SfxAmbientController.cs'
        $text = [System.IO.File]::ReadAllText($target)
        $updated = [regex]::Replace($text, '(?m)^[ \t]*if \(!_bedsEnabled\) return;[ \t]*\r?\n', '')
        if ($updated -eq $text) { throw "control: no Awake early return in $target" }
        [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: removed the SfxAmbientController Awake early return' -ForegroundColor Yellow
    }
}
elseif ($Stage -eq 'v3r') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3r'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3r'
    }

    if ($BreakMixerCut) {
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot 'artifacts\sfx\runs\v3r\control-mixer'
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3r\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3r\mapping.md') `
            -Destination $stageRoot -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3r-base\Assets\02_Shared\Audio\Mixers\Zombera.mixer') `
            -Destination (Join-Path $stageRoot 'Assets\02_Shared\Audio\Mixers\Zombera.mixer') -Force
        Write-Host 'CONTROL: restored the unpatched mixer in the v3r snapshot' -ForegroundColor Yellow
    }
}
elseif ($Stage -eq 'v3s') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3s'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3s'
    }

    if ($BreakIndoorGain) {
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot 'artifacts\sfx\runs\v3s\control-indoor'
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3s\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3s\mapping.md') `
            -Destination $stageRoot -Force

        $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\SfxService.cs'
        $text = [System.IO.File]::ReadAllText($target)
        $updated = [regex]::Replace($text,
            '(?m)^([ \t]*source\.volume = ComputeVolume\(cue\) \* volumeScale) \* IndoorGainFor\(cue, position, is2D\);',
            '$1;')
        if ($updated -eq $text) { throw "control: no IndoorGainFor volume factor in $target" }
        [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: removed the IndoorGainFor factor from ConfigureSource' -ForegroundColor Yellow
    }
}
elseif ($Stage -eq 'v3t') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3t'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3t'
    }

    if ($BreakResolve) {
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot 'artifacts\sfx\runs\v3t\control-resolve'
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3t\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3t\mapping.md') `
            -Destination $stageRoot -Force

        $target = Join-Path $stageRoot 'Assets\Editor\Audio\SfxContentBuilder.cs'
        $text = [System.IO.File]::ReadAllText($target)
        $updated = [regex]::Replace($text,
            '(?m)^([ \t]*)if \(IsInPlace\(clip\)\) return null;[ \t]*$',
            '$1if (false) return null;')
        if ($updated -eq $text) { throw "control: no in-place early return in PlanDestination ($target)" }
        [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: made PlanDestination give an in-place row a copy destination' -ForegroundColor Yellow
    }
}
elseif ($Stage -eq 'v3u') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3u'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3u'
    }

    if ($BreakStartVolume) {
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot 'artifacts\sfx\runs\v3u\control-start-volume'
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3u\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3u\mapping.md') `
            -Destination $stageRoot -Force

        $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\SfxService.cs'
        $text = [System.IO.File]::ReadAllText($target)
        $pattern = '(?m)^([ \t]*)_sources\[i\]\.volume = Mathf\.Clamp01\(volume01\);[ \t]*$'
        $sites = [regex]::Matches($text, $pattern)
        if ($sites.Count -ne 1) {
            throw "control: expected exactly one SetLoopParams volume clamp in $target, found $($sites.Count)"
        }
        $updated = [regex]::Replace($text, $pattern, {
            param($match)
            $indent = $match.Groups[1].Value
            $indent + '_sources[i].volume = Mathf.Clamp01(volume01);' + "`n" +
                $indent + '_loopStartVolumes[i] = _sources[i].volume;'
        })
        if ($updated -eq $text) { throw "control: SetLoopParams volume clamp was not rewritten ($target)" }
        [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: SetLoopParams also rewrites the recorded start volume' -ForegroundColor Yellow
    }
}
elseif ($Stage -eq 'v3v') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3v'
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3v'
    }

    if ($BreakImpactDefer -or $BreakFootstepListener -or $BreakUnknownCueId) {
        $controlName = if ($BreakImpactDefer) { 'control-immediate-play' } elseif ($BreakFootstepListener) {
            'control-no-footstep'
        }
        else {
            'control-unknown-cue'
        }
        $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
            Join-Path $repoRoot ('artifacts\sfx\runs\v3v\' + $controlName)
        }
        $stageRoot = Join-Path $runRoot 'snapshot'
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3v\Assets') `
            -Destination $stageRoot -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $repoRoot 'artifacts\sfx\stage-v3v\mapping.md') `
            -Destination $stageRoot -Force

        if ($BreakImpactDefer) {
            $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\Bridges\SfxGameplayBridge.Weapons.cs'
            $text = [System.IO.File]::ReadAllText($target)
            $updated = $text.Replace('ImpactVoice.Hit(gameEvent.Point, kind.Value);',
                'ImpactVoice.PlayNow(gameEvent.Point, kind.Value);')
            if ($updated -eq $text) { throw "control: no ImpactVoice.Hit call in $target" }
            [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host 'CONTROL: OnWeaponHit plays its own cue immediately again' -ForegroundColor Yellow
        }
        elseif ($BreakFootstepListener) {
            $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\Bridges\SfxFootstepTracker.cs'
            $text = [System.IO.File]::ReadAllText($target)
            $updated = [regex]::Replace($text,
                '(?m)^[ \t]*if \(listener != null\) listener\.OnFootstep\(point, ground, zombie\);[ \t]*\r?\n', '')
            if ($updated -eq $text) { throw "control: no listener.OnFootstep call in $target" }
            [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host 'CONTROL: removed the footstep listener call' -ForegroundColor Yellow
        }
        else {
            $target = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Vfx\Generated\Resources\VfxSettings.asset'
            $text = [System.IO.File]::ReadAllText($target)
            $pattern = '(?m)^([ \t]*- Surface: 1\r?\n[ \t]*Class: 0\r?\n' +
                '[ \t]*EffectKey: impact\.bullet\.concrete\r?\n' +
                '[ \t]*DecalKey: decal\.hole\.concrete\r?\n' +
                '[ \t]*SfxCue:[ \t]*)Bullet\.ImpactConcrete([ \t]*)$'
            $sites = [regex]::Matches($text, $pattern)
            if ($sites.Count -ne 1) {
                throw "control: expected exactly one concrete SfxCue site in $target, found $($sites.Count)"
            }

            $updated = [regex]::Replace($text, $pattern, '${1}Explosion.Unknown${2}')
            if ($updated -eq $text -or $updated -notmatch 'SfxCue: Explosion\.Unknown') {
                throw "control: VfxSettings SfxCue value was not rewritten in $target"
            }

            [System.IO.File]::WriteAllText($target, $updated, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host 'CONTROL: changed one VfxSettings SfxCue value to Explosion.Unknown' -ForegroundColor Yellow
        }
    }
}
elseif ($Stage -eq 'live') {
    $stageRoot = $repoRoot
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\live'
}
elseif ($Stage -eq 'asmdef-control') {
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\asmdef-strict\control'
    }
    $stageRoot = Join-Path $runRoot 'snapshot'
}
elseif ($Stage -eq 'v3fj') {
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3fj'
    }
    $stageRoot = Join-Path $runRoot 'snapshot'
}
elseif ($Stage -eq 'v3f-live') {
    $runRoot = if ($runRootOverridePath) { $runRootOverridePath } else {
        Join-Path $repoRoot 'artifacts\sfx\runs\v3f-live'
    }
    $stageRoot = Join-Path $runRoot 'snapshot'
}
elseif ($Stage -eq 'v3h') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3h'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3h'
}
elseif ($Stage -eq 'v3g') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3g'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3g'
}
elseif ($Stage -eq 'v3f') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3f'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3f'
}
elseif ($Stage -eq 'v3e') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3e'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3e'
}
elseif ($Stage -eq 'v3d') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3d'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3d'
}
elseif ($Stage -eq 'v3c') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3c'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3c'
}
elseif ($Stage -eq 'v3a') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3a'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3a'
}
elseif ($Stage -eq 'v2c') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2c'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2c'
}
elseif ($Stage -eq 'v2b') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2b'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2b'
}
elseif ($Stage -eq 'v2a') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2a'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2a'
}
else {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v1b'
}
if ($runRootOverridePath) {
    $runRoot = $runRootOverridePath
}
$buildRoot = Join-Path $runRoot 'build'
$logRoot = Join-Path $runRoot 'logs'
$legacyRoot = if ([string]::IsNullOrWhiteSpace($RunRootOverride)) {
    Join-Path $repoRoot 'artifacts\sfx\runs\v3a\legacy-root'
}
else {
    Join-Path $runRoot 'legacy-root'
}

# Frozen stages were authored against smaller mapping snapshots, and their manifest tests assert that row
# count. Keep them green by giving each a legacy root whose mapping.md is the live file clipped to the row
# ceiling that stage was written for: pre-v3a stages pin the 27 A0 rows, v3a/v3c pin the 33 v1+A1 rows.
function Initialize-LegacyTestRoot([string]$SourceRoot, [string]$LegacyRoot, [int]$KeepRows = 27) {
    $assets = Join-Path $LegacyRoot 'Assets'
    $mappingDir = Join-Path $LegacyRoot 'artifacts\sfx'
    New-Item -ItemType Directory -Force -Path $LegacyRoot, $mappingDir, $assets | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $LegacyRoot 'AGENTS.md'), "# Legacy SFX mapping root`n", $utf8)
    $mapping = Get-Content (Join-Path $repoRoot 'artifacts\sfx\mapping.md')
    $legacyMapping = $mapping | Where-Object {
        if ($_ -match '^\|\s*(\d+)\s*\|') { [int]$Matches[1] -le $KeepRows } else { $true }
    }
    [System.IO.File]::WriteAllLines((Join-Path $mappingDir 'mapping.md'), $legacyMapping, $utf8)

    $thirdParty = Join-Path $assets '03_ThirdParty'
    New-Item -ItemType Directory -Force -Path $thirdParty | Out-Null
    $packLink = Join-Path $thirdParty 'Universal Sound FX'
    if (-not (Test-Path -LiteralPath $packLink)) {
        New-Item -ItemType Junction -Path $packLink `
            -Target (Join-Path $repoRoot 'Assets\03_ThirdParty\Universal Sound FX') | Out-Null
    }

    # Copy the stage's own manifest; never read the (possibly applied) Assets copy.
    $editorAudio = Join-Path $assets 'Editor\Audio'
    $existing = Get-Item -LiteralPath $editorAudio -Force -ErrorAction SilentlyContinue
    if ($existing -and $existing.LinkType -eq 'Junction') {
        & cmd.exe /c rmdir "$editorAudio" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'could not remove legacy Audio junction' }
    }

    New-Item -ItemType Directory -Force -Path $editorAudio | Out-Null
    Copy-Item -LiteralPath (Join-Path $SourceRoot 'Assets\Editor\Audio\sfx-manifest.json') `
        -Destination (Join-Path $editorAudio 'sfx-manifest.json') -Force

    return $LegacyRoot
}

# True when the compiled assembly already carries that type name in its metadata. Used to decide whether a
# harness-only contract stub is still needed: the live assemblies keep gaining those types, and referencing
# both the stub and the real assembly duplicates every enum/event (CS0433). Read bytes only, never load.
function Test-AssemblyTypeName([string]$AssemblyPath, [string]$TypeName) {
    if (-not (Test-Path $AssemblyPath)) { return $false }
    $text = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($AssemblyPath))
    return $text.IndexOf($TypeName, [StringComparison]::Ordinal) -ge 0
}

# v3f-live/v3fj: rebuild a snapshot from the CURRENT live audio folders, then prove and apply the given
# delta(s) in order (v3f-live = sfx-v3f.diff; v3fj = sfx-v3f.diff then sfx-v3j.diff). The scratch repo is
# git-initialised so every patch is validated by git itself; a failed check or apply throws (never silently
# tests an unpatched copy). Only the three live folders are copied.
function Initialize-LiveSfxSnapshot([string]$RepoRootPath, [string]$SnapshotRoot,
    [string]$RunRootPath, [string[]]$DiffPaths) {
    $snapshot = [System.IO.Path]::GetFullPath($SnapshotRoot)
    $guardRoot = [System.IO.Path]::GetFullPath($RunRootPath)
    if (-not $snapshot.StartsWith($guardRoot + [System.IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing to touch a snapshot outside the run root $guardRoot`: $snapshot"
    }

    if (Test-Path -LiteralPath $snapshot) {
        Remove-Item -LiteralPath $snapshot -Recurse -Force
    }

    $folders = @(
        'Assets\01_Game\00_Framework\Audio',
        'Assets\Editor\Audio',
        'Assets\Tests\EditMode\Audio'
    )
    foreach ($relative in $folders) {
        $source = Join-Path $RepoRootPath $relative
        if (-not (Test-Path -LiteralPath $source)) { throw "live folder missing: $source" }
        $destination = Join-Path $snapshot $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $source -Destination $destination -Recurse -Force
    }

    $initOutput = & git -C $snapshot init 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw ("git init failed in ${snapshot}:`n" + ($initOutput -join "`n"))
    }

    $applied = @()
    foreach ($diffPath in $DiffPaths) {
        $diffName = Split-Path -Leaf $diffPath
        $checkOutput = & git -C $snapshot apply --check $diffPath 2>&1
        $checkExit = $LASTEXITCODE
        if ($checkExit -ne 0) {
            throw ("$diffName does not apply to the live snapshot (check exit $checkExit):`n" +
                ($checkOutput -join "`n"))
        }

        $applyOutput = & git -C $snapshot apply $diffPath 2>&1
        $applyExit = $LASTEXITCODE
        if ($applyExit -ne 0) {
            throw ("$diffName failed to apply to the live snapshot (apply exit $applyExit):`n" +
                ($applyOutput -join "`n"))
        }

        # git status collapses untracked directories in a never-committed scratch repo, so count the diff's
        # own paths instead rather than reporting "1 changed entry".
        $numstat = @(& git -C $snapshot apply --numstat $diffPath 2>&1 | Where-Object { $_ -match '\S' })
        $applied += [pscustomobject]@{
            Diff = $diffPath
            CheckExit = $checkExit
            ApplyExit = $applyExit
            ChangedFiles = $numstat.Count
        }
    }

    return [pscustomobject]@{ Root = $snapshot; Applied = $applied }
}

# v3i/live: compile-check every AgentScripts\sfx\*.cs, one build per file. A run_script body (top-level
# statements, no type declaration) is compiled inside a generated method, exactly as run_script wraps it.
function Invoke-AgentSfxProbeAllBuilds([string]$StageRootPath, [string]$BuildRootPath, [string]$ProbeLogRoot,
    [string]$ItemPickupEvent = 'false', [string[]]$SkipFiles = @()) {
    $project = Join-Path $compileRoot 'probeall\Zombera.Audio.ProbeAll.csproj'
    $generatedDir = Join-Path $BuildRootPath 'probeall\generated'
    New-Item -ItemType Directory -Force -Path $generatedDir, $ProbeLogRoot | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $rows = New-Object 'System.Collections.Generic.List[object]'
    $allOk = $true
    $sourceDir = Join-Path $repoRoot 'AgentScripts\sfx'
    foreach ($file in @(Get-ChildItem $sourceDir -Filter *.cs | Sort-Object Name)) {
        if ($SkipFiles -contains $file.Name) {
            Write-Host ("PROBE {0} SKIPPED (names types that exist only in its own stage)" -f $file.Name) `
                -ForegroundColor DarkYellow
            continue
        }

        $text = [System.IO.File]::ReadAllText($file.FullName)
        $source = $file.FullName
        $label = $file.Name
        $typePattern = '(?m)^\s*(?:(?:public|internal|private)\s+)?(?:(?:static|sealed|abstract|partial)\s+)*(?:class|struct|interface|enum|record)\s'
        if (-not [regex]::IsMatch($text, $typePattern)) {
            $source = Join-Path $generatedDir ($file.BaseName + '.wrapped.cs')
            $indented = (($text -replace "`r`n", "`n") -replace '(?m)^', '        ')
            $wrapped = '// generated by Run-All.ps1: ' + $file.Name +
                ' is a run_script body (top-level statements), so it compiles inside a method.' + "`n" +
                'public static class SfxProbeAllGenerated' + "`n{" + "`n" +
                '    public static object Run()' + "`n" + '    {' + "`n" + $indented + "`n" + '    }' + "`n}" + "`n"
            [System.IO.File]::WriteAllText($source, $wrapped, $utf8)
            $label = $file.Name + ' (run_script body, wrapped)'
        }

        Write-Host ("PROBE {0}" -f $label) -ForegroundColor Cyan
        $buildArgs = @('build', $project, '-nologo', '-v:m', "-p:SfxStageRoot=$StageRootPath",
            "-p:SfxBuildRoot=$BuildRootPath", "-p:SfxProbeAllSource=$source",
            "-p:SfxItemPickupEvent=$ItemPickupEvent")
        $output = & dotnet @buildArgs 2>&1
        $buildExit = $LASTEXITCODE
        $output | Set-Content -Path (Join-Path $ProbeLogRoot ($file.BaseName + '.build.log')) -Encoding UTF8
        $errors = @($output | Where-Object { $_ -match ': error ' })
        $ok = ($buildExit -eq 0 -and $errors.Count -eq 0)
        if (-not $ok) {
            $allOk = $false
            foreach ($errorLine in $errors) { Write-Host ("  " + $errorLine) -ForegroundColor Red }
        }
        else {
            Write-Host ("  OK ({0} errors)" -f $errors.Count) -ForegroundColor Green
        }

        $rows.Add([pscustomobject]@{ File = $label; Exit = $buildExit; Errors = $errors.Count; Ok = $ok })
    }

    return [pscustomobject]@{ Ok = $allOk; Rows = $rows }
}

if ($Stage -eq 'live') {
    # Live folders as-is: the manifest test must fall back to the live 41-row artifacts\sfx\mapping.md.
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $repoRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}
elseif ($Stage -eq 'asmdef-control') {
    # Fresh live copy with no patch; -BreakTestsAsmdef then removes Zombera.Core from the snapshot
    # Tests asmdef so the strict build must reproduce Unity's CS0246 IGameEvent in the live slot.
    $liveApply = Initialize-LiveSfxSnapshot -RepoRootPath $repoRoot -SnapshotRoot $stageRoot `
        -RunRootPath $runRoot -DiffPaths @()
    if ($BreakTestsAsmdef) {
        $testsAsmdef = Join-Path $stageRoot 'Assets\Tests\EditMode\Audio\Zombera.Tests.Audio.asmdef'
        $text = [System.IO.File]::ReadAllText($testsAsmdef)
        $updated = [regex]::Replace($text, '(?m)^[ \t]*"Zombera\.Core",[ \t]*\r?\n', '')
        if ($updated -eq $text) {
            throw "control: $testsAsmdef has no 'Zombera.Core' reference line to remove"
        }
        [System.IO.File]::WriteAllText($testsAsmdef, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: removed "Zombera.Core" from the snapshot Tests asmdef' -ForegroundColor Yellow
    }
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
    # The snapshot holds only the audio folders; the mapping and VfxSettings tests read these files from the stage root.
    foreach ($extra in @('artifacts\sfx\mapping.md', 'Assets\01_Game\00_Framework\Vfx\Generated\Resources\VfxSettings.asset',
                         'Assets\02_Shared\Audio\Mixers\Zombera.mixer')) {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $stageRoot $extra)) | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot $extra) -Destination (Join-Path $stageRoot $extra) -Force
    }
}
elseif ($Stage -eq 'v3fj') {
    # Fresh live copy + sfx-v3f.diff then sfx-v3j.diff, in that order. The manifest test reads the patched
    # snapshot manifest; ZOMBERA_SFX_MAPPING is stage-v3j's 41-row file. No harness-only stub.
    $liveApply = Initialize-LiveSfxSnapshot -RepoRootPath $repoRoot -SnapshotRoot $stageRoot `
        -RunRootPath $runRoot -DiffPaths @(
            (Join-Path $repoRoot 'artifacts\sfx\apply\sfx-v3f.diff'),
            (Join-Path $repoRoot 'artifacts\sfx\apply\sfx-v3j.diff'))
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    $env:ZOMBERA_SFX_MAPPING = Join-Path $repoRoot 'artifacts\sfx\stage-v3j\mapping.md'
}
elseif ($Stage -eq 'v3f-live') {
    # Fresh live copy + sfx-v3f.diff. The manifest test reads the applied snapshot manifest; the mapping
    # stays unset so it reads the live 41-row artifacts\sfx\mapping.md, exactly like -Stage live.
    $liveApply = Initialize-LiveSfxSnapshot -RepoRootPath $repoRoot -SnapshotRoot $stageRoot `
        -RunRootPath $runRoot -DiffPaths @(
            (Join-Path $repoRoot 'artifacts\sfx\apply\sfx-v3f.diff'))
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}
elseif ($Stage -eq 'v3a' -or $Stage -eq 'v3c') {
    # These two pin the v1+A1 mapping (33 rows) and have no mapping.md of their own.
    $env:ZOMBERA_ROOT = Initialize-LegacyTestRoot $stageRoot $legacyRoot 33
    Remove-Item Env:ZOMBERA_SFX_MANIFEST -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}
elseif ($Stage -eq 'v3k') {
    if ($BreakBridgesWeaponAsmdef) {
        if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
        Copy-Item -Path (Join-Path $repoRoot 'artifacts\sfx\stage-v3k\Assets') -Destination $stageRoot -Recurse -Force
        $bridgesAsmdef = Join-Path $stageRoot 'Assets\01_Game\00_Framework\Audio\Bridges\Zombera.Audio.Bridges.asmdef'
        $text = [System.IO.File]::ReadAllText($bridgesAsmdef)
        $updated = [regex]::Replace($text, '(?m)^[ \t]*"Zombera\.Gameplay",[ \t]*\r?\n', '')
        if ($updated -eq $text) {
            throw "control: $bridgesAsmdef has no 'Zombera.Gameplay' reference line to remove"
        }
        [System.IO.File]::WriteAllText($bridgesAsmdef, $updated, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host 'CONTROL: removed "Zombera.Gameplay" from the snapshot Bridges asmdef' -ForegroundColor Yellow
    }
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    $env:ZOMBERA_SFX_MAPPING = Join-Path $repoRoot 'artifacts\sfx\stage-v3k\mapping.md'
}
elseif ($Stage -eq 'v3d' -or $Stage -eq 'v3e' -or $Stage -eq 'v3f' -or $Stage -eq 'v3g' -or $Stage -eq 'v3h' -or $Stage -eq 'v3i' -or $Stage -eq 'v3j' -or $Stage -eq 'v3l' -or $Stage -eq 'v3m' -or $Stage -eq 'v3n' -or $Stage -eq 'v3o' -or $Stage -eq 'v3p' -or $Stage -eq 'v3q' -or $Stage -eq 'v3r' -or $Stage -eq 'v3s' -or $Stage -eq 'v3t' -or $Stage -eq 'v3u' -or $Stage -eq 'v3v') {
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    $env:ZOMBERA_SFX_MAPPING = Join-Path $stageRoot 'mapping.md'
}
else {
    $env:ZOMBERA_ROOT = Initialize-LegacyTestRoot $stageRoot $legacyRoot
    Remove-Item Env:ZOMBERA_SFX_MANIFEST -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}

New-Item -ItemType Directory -Force -Path $runRoot, $logRoot | Out-Null
if (Test-Path $buildRoot) { Remove-Item -Recurse -Force $buildRoot }
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null
$assembliesRoot = if ($useAsmdefStrict) { Join-Path $buildRoot 'strict' } else { $buildRoot }

$strictPlan = @()
$itemPickupEvent = 'false'
if ($useAsmdefStrict) {
    # v3o adds ItemPickedUpEvent to Zombera.Gameplay. The live DLL predates it, so the strict Bridges
    # project compiles the real event source until a Unity compile puts the type in the DLL.
    $extraCompileByAssembly = @{}
    if ($Stage -eq 'v3o') {
        $liveGameplayDll = Join-Path $repoRoot 'Library\ScriptAssemblies\Zombera.Gameplay.dll'
        if (-not (Test-AssemblyTypeName $liveGameplayDll 'ItemPickedUpEvent')) {
            $itemPickupEvent = 'true'
            $extraCompileByAssembly['Zombera.Audio.Bridges'] = @(
                (Join-Path $stageRoot 'Assets\01_Game\06_Inventory\Items\ItemPickedUpEvent.cs'))
        }
    }

    $strictPlan = @(New-AsmdefStrictProjects -StageRoot $stageRoot -RepoRootPath $repoRoot `
        -CompileRoot $compileRoot -BuildRoot $buildRoot -UnityDataRoot $unityDataRoot `
        -ExtraCompileByAssembly $extraCompileByAssembly)
    foreach ($plan in $strictPlan) {
        Write-Host ("ASMDEF {0,-24} editor={1,-5} refs=[{2}] external=[{3}] precompiled=[{4}] engine={5}" -f
            $plan.Name, $plan.IsEditor, ($plan.ProjectNames -join ','),
            (($plan.ExternalRefs | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ','),
            (($plan.PrecompiledRefs | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ','),
            $plan.EngineRefs.Count) -ForegroundColor DarkCyan
    }
}

$projects = @()
if ($useAsmdefStrict) {
    # Only the four audio assemblies are strict; the AgentScripts probe below keeps the wide lists.
    foreach ($plan in $strictPlan) {
        $projects += @{ Name = $plan.Meta.AssemblyName; Project = $plan.ProjectPath }
    }
}
else {
    $projects += @(
        @{ Name = 'Zombera.Audio'; Project = Join-Path $compileRoot 'runtime\Zombera.Audio.csproj' },
        @{ Name = 'Zombera.Audio.Bridges'; Project = Join-Path $compileRoot 'bridges\Zombera.Audio.Bridges.csproj' },
        @{ Name = 'Zombera.Editor.Audio'; Project = Join-Path $compileRoot 'editor\Zombera.Editor.Audio.csproj' },
        @{ Name = 'Zombera.Audio.Tests'; Project = Join-Path $compileRoot 'tests\Zombera.Audio.Tests.csproj' }
    )
}
$projects += @{ Name = 'Zombera.Audio.Probe'; Project = Join-Path $compileRoot 'probe\Zombera.Audio.Probe.csproj' }

# The harness-only stubs are only needed while the live assembly lacks the type. Zombera.AI.dll now defines
# StealthActionEvent, so v3f/v3g must use it instead of the stub; Zombera.Gameplay.dll still lacks the weapon
# events, so v3g keeps its stub.
$liveAi = Join-Path $repoRoot 'Library\ScriptAssemblies\Zombera.AI.dll'
$liveGameplay = Join-Path $repoRoot 'Library\ScriptAssemblies\Zombera.Gameplay.dll'
$stealthContract = if (($Stage -eq 'v3f' -or $Stage -eq 'v3g') -and
    -not (Test-AssemblyTypeName $liveAi 'StealthActionEvent')) { 'true' } else { 'false' }
$weaponContract = if ($Stage -eq 'v3g' -and
    -not (Test-AssemblyTypeName $liveGameplay 'WeaponFiredEvent')) { 'true' } else { 'false' }
$buildsOk = $true
$summary = @()
foreach ($item in $projects) {
    $logPath = Join-Path $logRoot ($item.Name + '.build.log')
    Write-Host ("BUILD {0}" -f $item.Name) -ForegroundColor Cyan
    $buildArgs = @('build', $item.Project, '-nologo', '-v:m',
        "-p:SfxStageRoot=$stageRoot", "-p:SfxBuildRoot=$buildRoot",
        "-p:SfxStealthContract=$stealthContract", "-p:SfxWeaponContract=$weaponContract",
        "-p:SfxItemPickupEvent=$itemPickupEvent")
    $output = & dotnet @buildArgs 2>&1
    $buildExit = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8
    $errors = @($output | Where-Object { $_ -match ': error ' })
    $ok = ($buildExit -eq 0 -and $errors.Count -eq 0)
    if (-not $ok) {
        $buildsOk = $false
        foreach ($errorLine in $errors) { Write-Host ("  " + $errorLine) -ForegroundColor Red }
    }
    else {
        Write-Host ("  OK ({0} errors)" -f $errors.Count) -ForegroundColor Green
    }

    $summary += [pscustomobject]@{ Assembly = $item.Name; Exit = $buildExit; Errors = $errors.Count; Ok = $ok }
}

# v3i/v3j/v3f-live/v3fj/live only: every AgentScripts\sfx\*.cs must still compile against these assemblies.
$probeAllOk = $true
$probeAllSummary = @()
if ($Stage -eq 'v3i' -or $Stage -eq 'v3j' -or $Stage -eq 'v3k' -or $Stage -eq 'v3l' -or $Stage -eq 'v3m' -or $Stage -eq 'v3n' -or $Stage -eq 'v3o' -or $Stage -eq 'v3p' -or $Stage -eq 'v3q' -or $Stage -eq 'v3r' -or $Stage -eq 'v3s' -or $Stage -eq 'v3t' -or $Stage -eq 'v3u' -or $Stage -eq 'v3v' -or $Stage -eq 'live' -or $Stage -eq 'v3f-live' -or $Stage -eq 'v3fj') {
    $probeSkip = if ($Stage -eq 'v3v') { @('FireCueProbe.cs') } elseif ($Stage -eq 'v3o' -or $Stage -eq 'v3q' -or $Stage -eq 'v3r' -or $Stage -eq 'v3s' -or $Stage -eq 'v3t' -or $Stage -eq 'v3u') { @() } else { @('UiLootBuildSfxProbe.cs') }
    $probeAll = Invoke-AgentSfxProbeAllBuilds $stageRoot $buildRoot (Join-Path $logRoot 'probeall') `
        $itemPickupEvent $probeSkip
    $probeAllOk = $probeAll.Ok
    $probeAllSummary = $probeAll.Rows
    if (-not $probeAllOk) { $buildsOk = $false }
}

$testsDll = Join-Path $assembliesRoot 'tests\Zombera.Audio.Tests.dll'
$resultXml = Join-Path $runRoot 'test-results.xml'
$testLog = Join-Path $logRoot 'tests.run.log'
$passed = 0
$failed = 0
$testExit = 1
if (Test-Path $testsDll) {
    Write-Host 'RUN tests' -ForegroundColor Cyan
    $testOutput = & dotnet $testsDll "--result=$resultXml;format=nunit3" --labels=Off 2>&1
    $testExit = $LASTEXITCODE
    $testOutput | Set-Content -Path $testLog -Encoding UTF8
    if (Test-Path $resultXml) {
        $document = [xml](Get-Content -Path $resultXml -Raw)
        $cases = @($document.SelectNodes("//*[local-name()='test-case']"))
        $passed = @($cases | Where-Object { $_.result -eq 'Passed' }).Count
        $failed = @($cases | Where-Object { $_.result -eq 'Failed' }).Count
    }
}

$testsOk = ($testExit -eq 0 -and $failed -eq 0 -and $passed -gt 0)
Write-Host ''
if ($Stage -eq 'v3f-live' -or $Stage -eq 'v3fj') {
    foreach ($apply in $liveApply.Applied) {
        Write-Host ("APPLY {0} check={1} apply={2} files={3}" -f
            (Split-Path -Leaf $apply.Diff), $apply.CheckExit,
            $apply.ApplyExit, $apply.ChangedFiles)
    }
}
foreach ($row in $summary) {
    Write-Host ("{0,-24} exit={1} errors={2}" -f $row.Assembly, $row.Exit, $row.Errors)
}
foreach ($row in $probeAllSummary) {
    Write-Host ("PROBE {0,-30} exit={1} errors={2}" -f $row.File, $row.Exit, $row.Errors)
}
Write-Host ("MODE stage={0} references={1}" -f $Stage,
    $(if ($useAsmdefStrict) { 'asmdef-strict' } else { 'legacy-wide' }))
Write-Host ("tests passed={0} failed={1} exit={2}" -f $passed, $failed, $testExit)

if ($BreakBridgesWeaponAsmdef) {
    $failLog = Join-Path $logRoot 'Zombera.Audio.Bridges.build.log'
    $failText = if (Test-Path -LiteralPath $failLog) { Get-Content -LiteralPath $failLog -Raw } else { '' }
    $weaponErrors = @($failText -split "`r?`n" | Where-Object {
        $_ -match 'error CS(0234|0246)' -and
        ($_ -match 'SfxWeaponCueSelector\.cs' -or $_ -match 'SfxGameplayBridge\.Weapons\.cs')
    })
    if ($weaponErrors.Count -gt 0 -and -not $buildsOk) {
        foreach ($line in $weaponErrors) { Write-Host ('CONTROL: ' + $line) }
        Write-Host 'CONTROL: FAIL AS EXPECTED - strict Bridges build cannot see the weapon types' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakBedsGuard) {
    $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
    if ($buildsOk -and -not $testsOk -and $failed -eq 1 -and
        $failText -match 'BedsOff_AwakeCreatesNoBeds') {
        Write-Host 'CONTROL: FAIL AS EXPECTED - BedsOff_AwakeCreatesNoBeds sees three beds without the guard' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakMixerCut) {
    $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
    if ($buildsOk -and -not $testsOk -and $failText -match 'SfxMixerCutTests') {
        Write-Host 'CONTROL: FAIL AS EXPECTED - SfxMixerCutTests fails on the unpatched mixer' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakIndoorGain) {
    $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
    if ($buildsOk -and -not $testsOk -and $failText -match 'Service_ConfigureSourceMultipliesIndoorGain') {
        Write-Host 'CONTROL: FAIL AS EXPECTED - the volume line no longer multiplies IndoorGainFor' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakResolve) {
    $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
    if ($buildsOk -and -not $testsOk -and $failText -match 'FireManifest_BuilderPlansEveryFireClipInPlace') {
        Write-Host 'CONTROL: FAIL AS EXPECTED - PlanDestination copies an in-place row again' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakStartVolume) {
    $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
    if ($buildsOk -and -not $testsOk -and $failed -eq 1 -and
        $failText -match 'Service_SetLoopParamsDoesNotRewriteTheStartVolume') {
        Write-Host 'CONTROL: FAIL AS EXPECTED - SetLoopParams rewrites the recorded start volume' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($BreakImpactDefer -or $BreakFootstepListener -or $BreakUnknownCueId) {
    $failedNames = @()
    if (Test-Path -LiteralPath $resultXml) {
        $controlDoc = [xml](Get-Content -Path $resultXml -Raw)
        $failedNames = @($controlDoc.SelectNodes("//*[local-name()='test-case']") |
            Where-Object { $_.result -eq 'Failed' } | ForEach-Object { [string]$_.fullname })
    }

    if ($BreakImpactDefer) {
        $expected = @(
            'Zombera.Audio.Tests.SfxImpactVoiceTests.HitThenSink_PlaysOnlyTheSinkCue',
            'Zombera.Audio.Tests.SfxImpactVoiceTests.SinkThenHit_PlaysOnlyTheSinkCue',
            'Zombera.Audio.Tests.SfxImpactVoiceTests.HitAlone_PlaysItsOwnCueAfterTheFlush',
            'Zombera.Audio.Tests.SfxImpactVoiceTests.SinkFarFromHit_PlaysTwoVoices',
            'Zombera.Audio.Tests.SfxImpactVoiceTests.FullBuffer_NeverDropsAHit'
        )
        $actual = @($failedNames | Sort-Object)
        $want = @($expected | Sort-Object)
        $same = $actual.Count -eq $want.Count
        if ($same) {
            for ($i = 0; $i -lt $actual.Count; $i++) {
                if ($actual[$i] -ne $want[$i]) { $same = $false; break }
            }
        }

        if ($buildsOk -and -not $testsOk -and $same) {
            Write-Host ('CONTROL: FAIL AS EXPECTED - immediate play fails only the named one-voice tests (' +
                $actual.Count + ')') -ForegroundColor Green
            exit 0
        }
        Write-Host ('CONTROL: DID NOT FAIL AS EXPECTED - failed=[' + ($actual -join '; ') + ']') `
            -ForegroundColor Red
        exit 1
    }

    if ($BreakUnknownCueId) {
        $expectedName = 'Zombera.Audio.Tests.SfxImpactCueMapTests.VfxSettings_EveryCueIdMapsAsSpecified'
        $failText = if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Raw } else { '' }
        $named = $failText -match 'non-empty VfxSettings cue id is not mapped: Explosion\.Unknown'
        if ($buildsOk -and -not $testsOk -and $failed -eq 1 -and $failedNames.Count -eq 1 -and
            $failedNames[0] -eq $expectedName -and $named) {
            Write-Host ('CONTROL: FAIL AS EXPECTED - VfxSettings_EveryCueIdMapsAsSpecified names ' +
                'Explosion.Unknown') -ForegroundColor Green
            exit 0
        }
        Write-Host ('CONTROL: DID NOT FAIL AS EXPECTED - failed=[' + ($failedNames -join '; ') +
            '] namedUnknown=' + $named) -ForegroundColor Red
        exit 1
    }

    $expectedName = 'Zombera.Audio.Tests.SfxFootstepHookTests.Hook_NotifiesOncePerEmittedFootstep'
    if ($buildsOk -and -not $testsOk -and $failed -eq 1 -and $failedNames.Count -eq 1 -and
        $failedNames[0] -eq $expectedName) {
        Write-Host 'CONTROL: FAIL AS EXPECTED - Hook_NotifiesOncePerEmittedFootstep sees no listener call' `
            -ForegroundColor Green
        exit 0
    }
    Write-Host ('CONTROL: DID NOT FAIL AS EXPECTED - failed=[' + ($failedNames -join '; ') + ']') `
        -ForegroundColor Red
    exit 1
}

if ($BreakTestsAsmdef) {
    $failLog = Join-Path $logRoot 'Zombera.Audio.Tests.build.log'
    $failText = if (Test-Path -LiteralPath $failLog) { Get-Content -LiteralPath $failLog -Raw } else { '' }
    # Roslyn drops method-body errors (the old IGameEvent at :282) once declaration errors exist, so match the namespace.
    $hasCore = $failText -match "CS0234: The type or namespace name '\w+' does not exist in the namespace 'Zombera\.Core'"
    if ($hasCore -and -not $testsOk) {
        Write-Host 'CONTROL: FAIL AS EXPECTED - CS0234 missing Zombera.Core types in the Tests build' -ForegroundColor Green
        exit 0
    }
    Write-Host 'CONTROL: DID NOT FAIL AS EXPECTED' -ForegroundColor Red
    exit 1
}

if ($buildsOk -and $testsOk) {
    Write-Host 'SFX OFFLINE: GREEN' -ForegroundColor Green
    exit 0
}

Write-Host 'SFX OFFLINE: RED' -ForegroundColor Red
exit 1

