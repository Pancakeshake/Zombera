<#
  Offline compile gate for E2 host adapters (Windows PowerShell 5.1).

  Copies Unity/ScriptAssemblies references into refs/ (never links live Library DLLs in place), applies the two
  shared-file patches to a temp copy of THIS worktree under tree/repo, then builds four netstandard2.1 projects:
    Host.Core.csproj    the whole 00_Framework/Core tree with NO game-assembly reference (the real asmdef graph)
    Host.Runtime.csproj Economy's World half + UI against Host.Core and the real live seam assemblies
    Host.Save.csproj     patched GameSaveData + live ISaveProvider + EconomySaveProvider
    Host.Editor.csproj   Assets/Editor/Economy tool against UnityEditor
    Host.Probe.csproj    AgentScripts/money/E4Probe.cs against the same snapshot refs
    Host.Medical.csproj  AgentScripts/money/RegisterMedicalItems.cs against UnityEditor

  Exit 0 only when every project builds with 0 errors. Warnings are printed and logged.
#>
[CmdletBinding()]
param(
    [string]$LiveRoot = 'A:\Zombera',
    [string]$UnityRoot = 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data',
    [switch]$SkipSnapshot
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..\..\..')).Path
$refs = Join-Path $here 'refs'
$scriptSnap = Join-Path $refs 'script-assemblies'
$unitySnap = Join-Path $refs 'unity'
$treeRepo = Join-Path $here 'tree\repo'
$out = Join-Path $here 'out'
$patchDir = Join-Path $repo 'artifacts\money\e2\patches'
New-Item -ItemType Directory -Force -Path $scriptSnap, $unitySnap, $treeRepo, $out | Out-Null

function Sync-Folder {
    param([string]$Live, [string]$Snapshot, [string[]]$Filters)
    if (-not (Test-Path $Live)) { throw "Reference source not found: $Live" }
    $liveFiles = @()
    foreach ($filter in $Filters) { $liveFiles += @(Get-ChildItem $Live -Filter $filter -File -ErrorAction SilentlyContinue) }
    if ($liveFiles.Count -eq 0) { throw "No reference DLLs under $Live" }

    $snapNewest = Get-ChildItem $Snapshot -Filter *.dll -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $liveNewest = $liveFiles | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $copy = $SkipSnapshot -eq $false -or $snapNewest -eq $null
    if ($snapNewest -ne $null -and $liveNewest.LastWriteTimeUtc -gt $snapNewest.LastWriteTimeUtc) { $copy = $true }
    if (-not $copy) { return }

    Get-ChildItem $Snapshot -Filter *.dll -File -ErrorAction SilentlyContinue | Remove-Item -Force
    foreach ($file in $liveFiles) { Copy-Item $file.FullName (Join-Path $Snapshot $file.Name) -Force }
    Write-Host "snapshot refreshed: $Snapshot"
}

if (-not $SkipSnapshot) {
    Sync-Folder -Live (Join-Path $LiveRoot 'Library\ScriptAssemblies') -Snapshot $scriptSnap -Filters @('*.dll')
    Sync-Folder -Live (Join-Path $UnityRoot 'Managed\UnityEngine') -Snapshot $unitySnap -Filters @('*.dll')
    foreach ($name in @('UnityEditor.dll', 'UnityEngine.dll')) {
        $path = Join-Path $UnityRoot "Managed\$name"
        if (Test-Path $path) { Copy-Item $path (Join-Path $unitySnap $name) -Force }
    }
}

function Write-ReferencesProps {
    $items = @()
    $scriptDlls = Get-ChildItem $scriptSnap -Filter *.dll -File |
        Where-Object { $_.BaseName -notlike 'Zombera.Tests.*' -and $_.BaseName -notlike '*TestRunner*' }
    foreach ($dll in $scriptDlls) {
        $items += "    <Reference Include=""$($dll.BaseName)""><HintPath>$($dll.FullName)</HintPath><Private>false</Private></Reference>"
    }
    $unityDlls = Get-ChildItem $unitySnap -Filter *.dll -File |
        Where-Object { $_.BaseName -ne 'UnityEngine' -and $_.BaseName -ne 'UnityEditor' }
    foreach ($dll in $unityDlls) {
        $items += "    <Reference Include=""$($dll.BaseName)""><HintPath>$($dll.FullName)</HintPath><Private>false</Private></Reference>"
    }

    $text = "<Project>`r`n  <ItemGroup>`r`n" + ($items -join "`r`n") + "`r`n  </ItemGroup>`r`n</Project>`r`n"
    [System.IO.File]::WriteAllText((Join-Path $refs 'References.props'), $text)

    # Zombera.World's asmdef reference set exactly (plus Zombera.World itself as the self-assembly proxy).
    # A World/Economy type reachable only through an assembly the asmdef does not reference must FAIL.
    $worldNames = @(
        'Zombera.World', 'Zombera.Gameplay', 'Zombera.Save', 'Zombera.UI', 'Zombera.AI',
        'Zombera.EasyBuildAdapter', 'Zombera.World.City', 'Zombera.Audio',
        'Unity.AI.Navigation', 'Unity.TextMeshPro', 'Unity.InputSystem', 'UMA_Core',
        'Unity.RenderPipelines.Universal.Runtime', 'JBooth.MicroSplat.Core', 'UnityEngine.UI')
    $worldItems = @()
    foreach ($dll in $scriptDlls) {
        if ($worldNames -notcontains $dll.BaseName) { continue }
        $worldItems += "    <Reference Include=""$($dll.BaseName)""><HintPath>$($dll.FullName)</HintPath><Private>false</Private></Reference>"
    }
    foreach ($dll in $unityDlls) {
        $worldItems += "    <Reference Include=""$($dll.BaseName)""><HintPath>$($dll.FullName)</HintPath><Private>false</Private></Reference>"
    }
    $worldText = "<Project>`r`n  <ItemGroup>`r`n" + ($worldItems -join "`r`n") + "`r`n  </ItemGroup>`r`n</Project>`r`n"
    [System.IO.File]::WriteAllText((Join-Path $refs 'References.World.props'), $worldText)
    $coreItems = @($items | Where-Object { $_ -notmatch 'Include="Zombera\.' })
    $coreText = "<Project>`r`n  <ItemGroup>`r`n" + ($coreItems -join "`r`n") + "`r`n  </ItemGroup>`r`n</Project>`r`n"
    [System.IO.File]::WriteAllText((Join-Path $refs 'References.Core.props'), $coreText)
}

Write-ReferencesProps

function Copy-WorktreeFile {
    param([string]$Relative)
    $target = Join-Path $treeRepo $Relative
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    Copy-Item (Join-Path $repo $Relative) $target -Force
}

$gameSaveData = 'Assets\01_Game\01_Core\Systems\SaveData\GameSaveData.cs'
$saveManager = 'Assets\01_Game\02_World\SaveIntegration\SaveManager.cs'
Copy-WorktreeFile $gameSaveData
Copy-WorktreeFile $saveManager

if (-not (Test-Path (Join-Path $treeRepo '.git'))) {
    git init -q $treeRepo
    git -C $treeRepo config user.email 'e2@example.invalid'
    git -C $treeRepo config user.name 'E2'
    git -C $treeRepo config core.autocrlf false
    git -C $treeRepo add -A
    git -C $treeRepo commit -qm 'baseline'
} else {
    git -C $treeRepo config core.autocrlf false
    git -C $treeRepo add -A
    $dirty = git -C $treeRepo status --porcelain
    if ($dirty) { git -C $treeRepo -c user.email='e2@example.invalid' -c user.name='E2' commit -qm 'baseline refresh' }
}

git -C $treeRepo checkout -- .
foreach ($patch in @('GameSaveData.diff', 'SaveManager.diff')) {
    $patchPath = Join-Path $patchDir $patch
    if (-not (Test-Path $patchPath)) { throw "Missing patch: $patchPath" }

    # The worktree's exported base can already contain a patch once that change has landed live
    # (E4 did exactly this to GameSaveData/SaveManager). A reverse check is the proof that the
    # change is present; anything that neither applies nor reverses is a real failure.
    # A failed `git apply --check` writes to git's stderr; under $ErrorActionPreference='Stop'
    # Windows PowerShell 5.1 turns that into a terminating NativeCommandError before the exit code
    # can be read. Run both probes under 'Continue' and capture the exit code, never the text.
    $previousEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $null = git -C $treeRepo apply --check $patchPath 2>&1
    $applies = $LASTEXITCODE -eq 0
    $reverses = $false
    if (-not $applies) {
        $null = git -C $treeRepo apply --reverse --check $patchPath 2>&1
        $reverses = $LASTEXITCODE -eq 0
    }
    $ErrorActionPreference = $previousEap

    if ($applies) {
        git -C $treeRepo apply $patchPath
        if ($LASTEXITCODE -ne 0) { throw "git apply failed: $patch" }
        Write-Host "patch applied: $patch"
        continue
    }

    if ($reverses) {
        Write-Host "already landed: $patch"
        continue
    }

    throw "git apply --check failed: $patch (patch neither applies nor is already present)"
}

$failed = $false
$warnings = @()
foreach ($project in @('Host.Core.csproj', 'Host.Runtime.csproj', 'Host.Save.csproj', 'Host.Editor.csproj', 'Host.Probe.csproj', 'Host.Medical.csproj')) {
    $log = Join-Path $out ($project + '.log')
    Write-Host "building $project"
    $output = & dotnet build (Join-Path $here $project) -c Debug -v:minimal -p:MSBuildWarningsAsMessages=MSB3277 2>&1
    $exit = $LASTEXITCODE
    $output | Set-Content -LiteralPath $log
    $projectWarnings = @($output | Where-Object { $_ -match ': warning ' })
    $warnings += $projectWarnings
    if ($exit -ne 0) {
        $failed = $true
        $output | Select-Object -Last 120 | Write-Host
        Write-Host "BUILD FAILED ($exit): $project" -ForegroundColor Red
        continue
    }

    Write-Host "  OK: $project ($($projectWarnings.Count) warning(s))"
}

if ($warnings.Count -gt 0) {
    Write-Host "warnings:" -ForegroundColor Yellow
    $warnings | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
}

if ($failed) { exit 1 }
Write-Host "PASS: 0 errors in Host.Core, Host.Runtime, Host.Save, Host.Editor, Host.Probe and Host.Medical."
exit 0
