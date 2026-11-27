# Test-Dispatch.ps1 - T18: profiles, matcher, decide/send, record, compare and the page.
# Windows PowerShell 5.1 only. Every state root is under the lab test-state.
# No real DeepSeek launch, no real Ollama request, no real mailbox send: every seam is faked.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot 'DispatchTestFixture.ps1')

# Hash the real comparison folder before any case runs. Every case must leave it untouched,
# including a -Only 1 invocation; the guard below is outside the case filter.
$script:RealCompareDir = Join-Path $script:DispatchBase 'compare'
$script:RealCompareBefore = @(Get-DispatchCompareHashes $script:RealCompareDir)

# Load the real modules once. The fixture helpers reset them after each broken copy.
foreach ($name in @('OrchStore.ps1', 'OrchCommands.ps1', 'OrchOllamaCommands.ps1',
        'OrchOllama.ps1', 'OrchOllamaConfig.ps1', 'OrchRouter.ps1', 'OrchSummaryStore.ps1',
        'OrchSummaryCheck.ps1', 'OrchChats.ps1', 'OrchHandoff.ps1', 'OrchThreads.ps1',
        'OrchChatMail.ps1')) {
    . (Join-Path $script:DispatchOrch $name)
}
foreach ($name in @('OrchDispatchProfile.ps1', 'OrchDispatchRuns.ps1', 'OrchDispatchCode.ps1',
        'OrchDispatchMatch.ps1', 'OrchDispatchDecide.ps1', 'OrchDispatchRecord.ps1',
        'OrchDispatchSend.ps1', 'OrchDispatchCompare.ps1', 'OrchDispatchCommands.ps1',
        'OrchUsagePageDispatch.ps1')) {
    . (Join-Path $script:DispatchOrch $name)
}
# T18b: the output-root resolver and the rebuild helper are their own production files.
# Load them when present so this suite exercises the same functions the CLI dot-sources.
foreach ($name in @('OrchDispatchCompareOutput.ps1', 'OrchDispatchCompareRebuild.ps1')) {
    $path = Join-Path $script:DispatchOrch $name
    if ([IO.File]::Exists($path)) { . $path }
}

# --- the fixture chats -------------------------------------------------------
$powerLab = Join-Path $script:DispatchState 'dispatch-labs\power-grid'
$meleeLab = Join-Path $script:DispatchState 'dispatch-labs\melee-weapons'
$idleLab = Join-Path $script:DispatchState 'dispatch-labs\deep-idle'
$bigLab = Join-Path $script:DispatchState 'dispatch-labs\deep-big'
$runLab = Join-Path $script:DispatchState 'dispatch-labs\deep-run'
$noiseLab = Join-Path $script:DispatchState 'dispatch-labs\zeppelin'
foreach ($d in @($powerLab, $meleeLab, $idleLab, $bigLab, $runLab, $noiseLab)) { $null = New-Item -ItemType Directory -Path $d -Force }

Add-DispatchHandoff 'power-grid' 'Power Grid' 'claude' 'idle' `
    'Build the power grid voltage, generators and wiring for every house.' `
    'Assets/01_Game/Power/PowerGrid.cs' '' 0 $powerLab '2026-11-05T00:00:00Z'
Add-DispatchHandoff 'melee-weapons' 'Melee Weapons' 'claude' 'idle' `
    'Plan melee weapon combat damage, blades and blunt specialities.' `
    'Assets/01_Game/Melee/MeleeWeapon.cs' '' 0 $meleeLab '2026-11-05T02:00:00Z'
Add-DispatchHandoff 'deep-idle' 'Deep Navmesh' 'deepseek' 'idle' `
    'Fix navmesh pathing so the player can walk on the ground in the streamed world.' `
    'Assets/01_Game/Nav/NavMeshBuilder.cs' 'local_ds_idle' 1000 $idleLab '2026-11-05T01:00:00Z'
Add-DispatchHandoff 'deep-big' 'Big Save System' 'deepseek' 'idle' `
    'Stop the save system rewriting slots the player did not change.' `
    'Assets/01_Game/Save/SaveSlots.cs' 'local_ds_big' 5000000 $bigLab '2026-11-05T03:00:00Z'
Add-DispatchHandoff 'deep-run' 'Running Inventory' 'deepseek' 'running' `
    'Inventory storage, containers and prop storage in houses.' `
    'Assets/01_Game/Inventory/InventoryStore.cs' 'local_ds_run' 100 $runLab '2026-11-05T04:00:00Z'
Add-DispatchHandoff 'zeppelin-noise' 'Zeppelin Airship' 'claude' 'idle' `
    'Airships and zeppelin envelopes, mooring masts and hydrogen.' `
    'Assets/01_Game/Airship/Zeppelin.cs' '' 0 $noiseLab '2026-11-05T05:00:00Z'
$null = Add-DispatchSay 1

Write-Json (Join-Path $script:DispatchState 'usage\dispatch.json') ([ordered]@{
    ranker = 'qwen'; maxResumeBytes = 2097152; minScore = 2
})

# A state with a held bridge-launch and one with ranker=flash and no model id.
$holdState = Join-Path $script:DispatchCaseRoot 'hold-state'
$null = New-Item -ItemType Directory -Path (Join-Path $holdState 'handoff') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $holdState 'usage') -Force
Copy-Item -Path (Join-Path $script:DispatchHandoff '*.md') -Destination (Join-Path $holdState 'handoff') -Force
# A fresh lab per file, so the fake launcher cannot be satisfied by an older run dir.
foreach ($hf in @(Get-ChildItem -LiteralPath (Join-Path $holdState 'handoff') -File -Filter '*.md')) {
    $text = [IO.File]::ReadAllText($hf.FullName)
    $text = $text.Replace($script:DispatchState, $holdState)
    [IO.File]::WriteAllText($hf.FullName, $text, (New-Object Text.UTF8Encoding($false)))
}
Write-Json (Join-Path $holdState 'usage\dispatch.json') ([ordered]@{ ranker = 'qwen'; maxResumeBytes = 2097152; minScore = 2 })
$holdSay = ConvertTo-Json -InputObject ([ordered]@{ seq = 1; utc = '2026-11-05T00:00:00.000Z'; actor = 'tester'; cmd = 'user.say'; words = 'hold task'; chat = 'fixture' }) -Compress
$holdHold = ConvertTo-Json -InputObject ([ordered]@{ seq = 2; utc = '2026-11-05T00:01:00.000Z'; actor = 'tester'; cmd = 'hold.set'; name = 'bridge-launch'; reason = 'fixture hold' }) -Compress
Write-Text (Join-Path $holdState 'events.jsonl') ($holdSay + "`n" + $holdHold + "`n")

$flashState = Join-Path $script:DispatchCaseRoot 'flash-state'
$null = New-Item -ItemType Directory -Path (Join-Path $flashState 'handoff') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $flashState 'usage') -Force
Copy-Item -Path (Join-Path $script:DispatchHandoff '*.md') -Destination (Join-Path $flashState 'handoff') -Force
Write-Json (Join-Path $flashState 'usage\dispatch.json') ([ordered]@{ ranker = 'flash'; maxResumeBytes = 2097152; minScore = 2 })

Write-Host "dispatch: fixture $($script:DispatchCaseRoot)"
. (Join-Path $PSScriptRoot 'DispatchTestCases1.ps1')
if ([string]::IsNullOrWhiteSpace($Only) -or $Only -eq '2') {
    . (Join-Path $PSScriptRoot 'DispatchTestCases2.ps1')
}
Write-Host ''
$script:RealCompareAfter = @(Get-DispatchCompareHashes $script:RealCompareDir)
MustDetect 'the real test-state compare folder is unchanged by the full suite' (($script:RealCompareBefore -join "`n") -eq ($script:RealCompareAfter -join "`n")) "before=$($script:RealCompareBefore.Count) after=$($script:RealCompareAfter.Count)"
Write-Host "dispatch: $script:Passes passed, $script:Failures failed, $script:MustDetects must-detects"
if ($script:MustDetects -eq 0 -or $script:Failures -gt 0) { exit 1 }
exit 0
