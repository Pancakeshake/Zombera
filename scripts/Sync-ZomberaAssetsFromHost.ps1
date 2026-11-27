# Sync-ZomberaAssetsFromHost.ps1 - Resumable second-PC asset sync from Host SMB share (\\192.168.50.12\ZomberaRef).
# Copies ONLY the ~53.4 GB of gitignored Unity packs/scenes while preserving Git-tracked Assets\02_Shared\Art\UI\HudPreview\.
# Safe to re-run anytime: skips unchanged files (/XO), resumes partial files (/Z), never deletes tracked Git files.
param(
    [string] $HostIp     = '192.168.50.12',
    [string] $ShareName  = 'ZomberaRef',
    [string] $HostUser   = 'DESKTOP-USHVG6Q\ZomberaSync',
    [string] $TargetRoot = 'A:\Zombera',
    [string] $Branch     = 'chore/deepseek-bridge-blender-pipeline',
    [switch] $SkipGitClone
)
$ErrorActionPreference = 'Stop'
$SourceRoot = "\\$HostIp\$ShareName"

Write-Host "=== 1. CHECK TARGET DRIVE & CONNECT SHARE ($SourceRoot) ==="
$targetDrive = [IO.Path]::GetPathRoot($TargetRoot).TrimEnd('\')
$driveName = $targetDrive.TrimEnd(':')
$psDrive = Get-PSDrive -Name $driveName -ErrorAction SilentlyContinue
if ($null -eq $psDrive) { throw "Target drive $targetDrive does not exist. Re-run with -TargetRoot 'C:\Zombera' (or your SSD drive)." }
$freeGb = [math]::Round($psDrive.Free / 1GB, 1)
Write-Host ("Target: {0}  (Free space: {1} GB)" -f $TargetRoot, $freeGb)
if ($freeGb -lt 80) { Write-Warning "Low free space ($freeGb GB). Recommend >= 150 GB for assets + Unity Library." }

if (-not (Test-Path "$SourceRoot\Assets\03_ThirdParty")) {
    Write-Host "Authenticating to $SourceRoot as $HostUser ..."
    net use $SourceRoot /delete /y 2>$null | Out-Null
    net use $SourceRoot /user:$HostUser * /persistent:yes
    if ($LASTEXITCODE -ne 0) { throw "Failed to connect to $SourceRoot (check IP, firewall, and ZomberaSync password)." }
}
if (-not (Test-Path "$SourceRoot\Assets\03_ThirdParty")) {
    throw "Connected to $SourceRoot but Assets\03_ThirdParty was not found."
}
Write-Host "SHARE_OK: $SourceRoot"

if (-not $SkipGitClone) {
    Write-Host "=== 2. ENSURE GIT REPO AT $TargetRoot ==="
    git config --global core.longpaths true
    if (-not (Test-Path (Join-Path $TargetRoot '.git'))) {
        git clone https://github.com/Pancakeshake/Zombera.git $TargetRoot
        if ($LASTEXITCODE -ne 0) { throw 'git clone failed' }
    }
    git -C $TargetRoot fetch origin
    git -C $TargetRoot checkout $Branch
    if ($LASTEXITCODE -ne 0) { throw "git checkout $Branch failed" }
}

Write-Host "=== 3. SYNC GITIGNORED UNITY ASSET PACKS (~53.4 GB, RESUMABLE) ==="
$AssetDirs = @(
    'Assets\03_ThirdParty',
    'Assets\02_Shared\Textures',
    'Assets\02_Shared\CG_Downtown',
    'Assets\02_Shared\Proxies',
    'Assets\02_Shared\Animations',
    'Assets\UMA',
    'Assets\02_Shared\Art\BuildingIcons',
    'Assets\02_Shared\Art\Title_LoadingImages',
    'Assets\02_Shared\Art\Character_Portraits',
    'Assets\02_Shared\Art\HDR',
    'Assets\02_Shared\Art\InventoryIcons',
    'Assets\MeshyImports'
)

foreach ($rel in $AssetDirs) {
    $src = Join-Path $SourceRoot $rel
    $dst = Join-Path $TargetRoot $rel
    if (-not (Test-Path $src)) { Write-Host "SKIP (missing on host): $rel"; continue }
    Write-Host "SYNC DIR: $rel"
    robocopy $src $dst /E /Z /XO /MT:8 /R:3 /W:3 /NP /NFL /NDL | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE) on $rel" }
    if (Test-Path ($src + '.meta')) { Copy-Item ($src + '.meta') ($dst + '.meta') -Force }
}

# Preserve Git-tracked Assets\02_Shared\Art\UI\HudPreview\
$uiSrc = Join-Path $SourceRoot 'Assets\02_Shared\Art\UI'
$uiDst = Join-Path $TargetRoot 'Assets\02_Shared\Art\UI'
if (Test-Path $uiSrc) {
    Write-Host 'SYNC DIR: Assets\02_Shared\Art\UI (excluding Git-tracked HudPreview)'
    robocopy $uiSrc $uiDst /E /Z /XO /MT:8 /XD HudPreview /XF HudPreview.meta /R:3 /W:3 /NP /NFL /NDL | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE) on Assets\02_Shared\Art\UI" }
}

$BigScenes = @(
    @{ Dir = 'Assets\00_Scenes\00_Game';               File = 'World.unity' },
    @{ Dir = 'Assets\00_Scenes\01_Test_Dev\World_Gen'; File = 'World_Gen.unity' },
    @{ Dir = 'Assets\00_Scenes\03_Tooling Scenes';     File = 'Quick Play.unity' }
)
foreach ($sc in $BigScenes) {
    $srcDir = Join-Path $SourceRoot $sc.Dir
    $dstDir = Join-Path $TargetRoot $sc.Dir
    if (Test-Path (Join-Path $srcDir $sc.File)) {
        Write-Host ("SYNC SCENE: {0}\{1}" -f $sc.Dir, $sc.File)
        robocopy $srcDir $dstDir $sc.File ($sc.File + '.meta') /Z /XO /R:3 /W:3 /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE) on $($sc.File)" }
    }
}

Write-Host '=== 4. VERIFY CLEAN GIT STATUS ==='
$dirty = @(git -C $TargetRoot status --short)
Write-Host ("SYNC COMPLETE! Untracked/modified git entries: {0}" -f $dirty.Count)
if ($dirty.Count -gt 0) { $dirty | Select-Object -First 15 | ForEach-Object { Write-Host "  $_" } }
Write-Host "Next: Open $TargetRoot in Unity Hub (Editor 6000.6.11f1) and open http://${HostIp}:8790/ in browser."
