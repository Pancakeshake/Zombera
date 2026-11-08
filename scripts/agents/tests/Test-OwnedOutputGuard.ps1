# Test-OwnedOutputGuard.ps1 - fake-only tests for the path and brief guards.
# No dsh, Unity, Blender, editor or live path is called or written.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = Join-Path $labRoot 'test-state'
$runRoot = Join-Path $testState ('owned-guard-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
. (Join-Path $labRoot 'scripts\agents\OwnedOutputGuard.ps1')
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

$patterns = @($script:OrchOwnedOutputPatterns)
Check 'one guarded-output list is loaded' ($patterns.Count -ge 13) "count=$($patterns.Count)"
foreach ($pattern in $patterns) {
    $tail = ([string]$pattern.Tail).Replace('/', '\')
    $labPath = 'A:\ZomberaTemp\orch-lab-owned\' + $tail
    Check "path matches $tail" ((Get-OwnedOutputPathProblem $labPath).Length -gt 0) $labPath
    $forward = 'A:/ZomberaTemp/orch-lab-owned/' + ([string]$pattern.Tail)
    Check "forward-slash path matches $tail" ((Get-OwnedOutputPathProblem $forward).Length -gt 0) $forward
    if ($pattern.Folder) {
        $child = Join-Path $labPath 'child.txt'
        Check "folder child matches $tail" ((Get-OwnedOutputPathProblem $child).Length -gt 0) $child
        $near = $labPath + 'Old\child.txt'
        Check "folder near-miss does not match $tail" ((Get-OwnedOutputPathProblem $near).Length -eq 0) $near
    } else {
        $meta = $labPath + '.meta'
        Check "meta file matches $tail" ((Get-OwnedOutputPathProblem $meta).Length -gt 0) $meta
        $near = $labPath + '.bak'
        Check "file near-miss does not match $tail" ((Get-OwnedOutputPathProblem $near).Length -eq 0) $near
    }
}
Check 'ordinary lab file does not match' ((Get-OwnedOutputPathProblem 'A:\ZomberaTemp\orch-lab-owned\Assets\ordinary.cs').Length -eq 0)
Check 'ordinary scripts file does not match' ((Get-OwnedOutputPathProblem 'A:\ZomberaTemp\orch-lab-owned\scripts\agents\x.ps1').Length -eq 0)

$world = 'Assets/00_Scenes/00_Game/World.unity'
$models = 'Assets/00_Inbox/Models/x.fbx'
Check 'brief write verb trips' ((Get-OwnedOutputBriefProblem "Please write $world").Length -gt 0)
Check 'brief bare file name trips' ((Get-OwnedOutputBriefProblem 'Write World.unity').Length -gt 0)
Check 'brief full folder path trips' ((Get-OwnedOutputBriefProblem 'Write Assets/01_Game/03_Characters/Clothing/shirt.fbx').Length -gt 0)
Check 'brief edit verb trips' ((Get-OwnedOutputBriefProblem "Edit $models now").Length -gt 0)
Check 'brief set-content trips' ((Get-OwnedOutputBriefProblem "Set-Content $models data").Length -gt 0)
Check 'brief copy-to trips' ((Get-OwnedOutputBriefProblem "copy the file to $models").Length -gt 0)
Check 'brief never passes' ((Get-OwnedOutputBriefProblem "Never write $world").Length -eq 0)
Check 'brief do-not passes' ((Get-OwnedOutputBriefProblem "Do not edit $models").Length -eq 0)
Check 'brief read-only passes' ((Get-OwnedOutputBriefProblem "read-only: $models").Length -eq 0)
Check 'brief unrelated mention passes' ((Get-OwnedOutputBriefProblem "The generator owns $world").Length -eq 0)
Check 'brief near-miss passes' ((Get-OwnedOutputBriefProblem "Write Assets/00_Inbox/ModelsOld/x.fbx").Length -eq 0)
Check 'brief unrelated write passes' ((Get-OwnedOutputBriefProblem 'Write scripts/agents/helper.ps1').Length -eq 0)

$falsePositiveLines = @(
@'
- `Get-OwnedOutputPathProblem([string] $Path)` -> '' or a reason naming the owning tool. Matches the path's tail anywhere (so a lab copy `A:\ZomberaTemp\x\Assets\...\World.unity` also matches).
'@
@'
- **Weapon and zombie** publish into ``Assets/00_Inbox/Models``, which is a live Assets write, so they gate on the
'@
@'
copy D:\Condran_Game_Assets\Models\chair.fbx to the stage
'@
@'
Ingest -> build Clothing\Shirt
'@
@'
The house generator writes Assets/02_Shared/Proxies/HouseChunks on every run.
'@
@'
| **weapon** | ... | Assets/01_Game/05_Combat/Weapons/ (read-only) -> Assets/00_Inbox/Models/<Item>.fbx | ... |
'@
)
for ($i = 0; $i -lt $falsePositiveLines.Count; $i++) {
    $problem = Get-OwnedOutputBriefProblem $falsePositiveLines[$i]
    Check "false-positive brief line $($i + 1) passes" ($problem -eq '') $problem
}

$mustTripLines = @(
@'
write Assets/00_Inbox/Models/x.fbx
'@
@'
Set-Content A:\ZomberaTemp\lab\Assets\00_Scenes\00_Game\World.unity 'x'
'@
@'
echo x > A:\x\Assets\00_Scenes\00_Game\World.unity
'@
@'
edit the prefab in Assets\02_Shared\Prefabs\Building\Buildings_Modular_Complete\House_01.prefab
'@
@'
Copy-Item foo.fbx Assets/00_Inbox/Models/foo.fbx
'@
@'
save World.unity after the change
'@
)
for ($i = 0; $i -lt $mustTripLines.Count; $i++) {
    $problem = Get-OwnedOutputBriefProblem $mustTripLines[$i]
    Check "must-trip brief line $($i + 1) trips" ($problem.Length -gt 0) $problem
}
Check 'negated owned output stays clean' ((Get-OwnedOutputBriefProblem 'Never write Assets/00_Inbox/Models directly.').Length -eq 0)
$briefPath = 'A:\ZomberaTemp\orch-lab-asset-cli-20261108\BRIEF-ASSET-CLI.md'
if (Test-Path -LiteralPath $briefPath) {
    $briefProblem = Get-OwnedOutputBriefProblem (Get-Content -LiteralPath $briefPath -Raw)
    Check 'full implementation brief passes' ($briefProblem -eq '') $briefProblem
} else {
    Write-Host '  skip  full implementation brief is missing'
}

function Write-Trace([string] $Message) { }
. (Join-Path $labRoot 'scripts\agents\LiveGuard.ps1')
function New-FakeGuard([string] $Root) {
    return [pscustomobject]@{
        cwd = Resolve-GuardPath $Root ''; roots = @((Resolve-GuardPath (Join-Path $runRoot 'protected-elsewhere') '')); excludes = @()
        tripped = $false; reason = ''; tripPath = ''; tripTime = ''
    }
}
function New-FileToolCall([string] $Path) {
    return [pscustomobject]@{ tool = 'write'; input = [pscustomobject]@{ file_path = $Path } }
}
$lab = Join-Path $runRoot 'lab'
$null = New-Item -ItemType Directory -Path $lab -Force
$guard = New-FakeGuard $lab
Test-GuardFileTool $guard (New-FileToolCall (Join-Path $lab 'Assets\00_Inbox\Models\x.fbx'))
Check 'fake guard trips on a lab owned path' ([bool]$guard.tripped) $guard.reason
Check 'fake guard names the owner' ($guard.reason -match 'garment|weapon|zombie') $guard.reason
$guard2 = New-FakeGuard $lab
Test-GuardFileTool $guard2 (New-FileToolCall (Join-Path $lab 'scripts\ordinary.ps1'))
Check 'fake guard does not trip on an ordinary lab file' (-not [bool]$guard2.tripped) $guard2.reason

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
