# Zombera — Second PC Setup Guide (Claude-Executable Runbook)

> **Purpose:** Stand up an identical, fast, corruption-free Zombera Unity development environment on a second Windows PC using **Git** for code/prefabs/settings + **resumable sync** from the Host PC (`DESKTOP-USHVG6Q`) for the ~53 GB of gitignored Unity asset packs.
>
> **How to use with Claude on PC 2:** Open Claude Code / Claude Desktop on PC 2, paste or point it to this file, and tell it: *"Run through `second-pc-setup.md` step by step and stop whenever you need me to sign in or enter a password."*

---

## Architecture (Why We Sync Locally Instead of Opening `A:` Over the Network)

- **DO NOT open `\\HOST\Zombera` directly in Unity.** Unity locks `Library\ArtifactDB`, `SourceAssetDB`, and `Temp\UnityLockfile`; opening one project folder from two PCs corrupts `Library/` and `.git/index.lock`, and Unity crawls over network latency.
- **DO keep a full local copy on PC 2's SSD** (`A:\Zombera` preferred so helper scripts match paths identically, or `C:\Zombera` / `D:\Zombera` with ≥ **150 GB free SSD space**):
  - **Git (`origin` on GitHub):** All C# scripts, scenes (<100 MB), prefabs, ScriptableObjects, UPM `Packages/manifest.json`, `.meta` GUIDs, and tooling.
  - **One-time + incremental asset sync (~53.4 GB):** Only the gitignored bulk Unity asset folders (`03_ThirdParty`, `UMA`, `02_Shared` textures/animations/proxies/downtown/art, and oversized `.unity` scenes) copied from Host PC's read-only SMB share over LAN/NordLynx Meshnet (or USB SSD for the initial copy).
  - **DO NOT copy:** `Library/`, `Temp/`, `Obj/`, `Logs/` (Unity rebuilds `Library/` cleanly once), `artifacts/offline-world/` (71.8 GB), or `A:\ZomberaTemp\wb-par/` (610 GB). PC 2 views the live World 3D Viewer, Prop Library, Building Viewer, and Playground directly through the Host PC's **Grand Orchestrator Hub** (`http://<HOST_IP>:8790`).

---

## Pre-Flight: Host PC One-Time Step (Run on `DESKTOP-USHVG6Q`, ~1 min)

Run once in an **elevated (Administrator) PowerShell** on the Host PC to expose `A:\Zombera` as a **read-only** SMB share (`ZomberaRef`) over your local LAN (`192.168.50.12`) / NordLynx tunnel (`10.5.0.2`):

```powershell
# Creates a read-only share so PC 2 can pull gitignored asset packs safely without risk of overwriting Host files
if (-not (Get-SmbShare -Name 'ZomberaRef' -ErrorAction SilentlyContinue)) {
    New-SmbShare -Name 'ZomberaRef' -Path 'A:\Zombera' -ReadAccess 'Everyone' -Description 'Read-only Zombera asset sync source'
}
# Ensure Windows Firewall allows SMB on Private / Domain / Meshnet profiles
Enable-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -ErrorAction SilentlyContinue
Get-SmbShare -Name 'ZomberaRef' | Format-List Name, Path, ScopeName
```

*(Note: If PC 2 connects across the internet via NordVPN Meshnet rather than local gigabit LAN, ensure NordVPN Meshnet **File Sharing / Local Network Access** is enabled for both devices, OR copy the 53 GB once onto an external USB SSD using the exact same `robocopy` command below.)*

---

## Claude Agent Execution Protocol (Run on PC 2)

> **Instructions for Claude on PC 2:**
> - Execute Phases 1–6 in order.
> - Verify each phase's check before moving on.
> - **Stop and ask the user** before: (a) signing into GitHub / Unity Hub, (b) entering Windows SMB share credentials, or (c) choosing the target drive if `A:` does not exist.
> - Never use `robocopy /MIR` on `Assets\02_Shared\Art\UI` (it contains Git-tracked `HudPreview/`). Always use the exact non-destructive commands below.

---

### Phase 1 — Hardware, Disk Space & Network Check

Run in PowerShell on PC 2:

```powershell
# 1. Check available drives and free space (need >= 150 GB free on target SSD: ~60 GB repo+assets + ~40-60 GB Unity Library)
Get-PSDrive -PSProvider FileSystem | Select-Object Name, @{N='FreeGB';E={[math]::Round($_.Free/1GB,1)}}, Root | Format-Table -AutoSize

# 2. Check installed tools
foreach ($cmd in @('git', 'git-lfs', 'dotnet', 'node')) {
    $found = Get-Command $cmd -ErrorAction SilentlyContinue
    Write-Host ("{0,-10}: {1}" -f $cmd, $(if ($found) { (& $cmd --version 2>$null | Select-Object -First 1) } else { 'NOT INSTALLED' }))
}
Write-Host ("Unity 6000.3.10f1 : " + (Test-Path 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe'))
Write-Host ("Blender 5.1       : " + (Test-Path 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'))

# 3. Test reachability to Host PC (use 192.168.50.12 on same LAN, or Host's Meshnet/tunnel IP e.g. 10.5.0.2 / Nord Meshnet name)
$HostIp = '192.168.50.12'   # <-- REPLACE with Host LAN or Meshnet IP if different
Test-NetConnection -ComputerName $HostIp -Port 8790 | Select-Object ComputerName, RemotePort, TcpTestSucceeded
Test-NetConnection -ComputerName $HostIp -Port 445  | Select-Object ComputerName, RemotePort, TcpTestSucceeded
```

- **Check:** Target SSD has **≥ 150 GB free**, `Port 8790` (Hub) succeeds, and `Port 445` (SMB) succeeds (if `Port 445` is blocked across your tunnel, use a USB SSD or Syncthing for Phase 4).
- **Ask user:** Confirm target project root path (`$TargetRoot`, recommended `A:\Zombera` or `C:\Zombera`) and confirm `$HostIp`.

---

### Phase 2 — Install Required Toolchain

Install any missing items below (skip ones already present from Phase 1):

1. **Git for Windows + Git LFS** (required):
   ```powershell
   winget install --id Git.Git -e --source winget
   git lfs install
   ```
2. **Unity Hub + Unity Editor `6000.3.10f1`** (required — exact version from `ProjectSettings/ProjectVersion.txt`, revision `e35f0c77bd8e`):
   ```powershell
   winget install --id Unity.UnityHub -e --source winget
   ```
   - **Stop & ask user** to sign into Unity Hub and install **Unity `6000.3.10f1`** (with **Windows Build Support (IL2CPP / Mono)** module). Or via CLI once Unity Hub is signed in:
     ```powershell
     & "C:\Program Files\Unity Hub\Unity Hub.exe" -- --headless install --version 6000.3.10f1 --changeset e35f0c77bd8e -m windows-il2cpp
     ```
3. **Optional — only if PC 2 will also build Hub/tools or run Blender scripts locally:**
   ```powershell
   winget install --id Microsoft.DotNet.SDK.10 -e --source winget   # Matches Host 10.0.203
   winget install --id OpenJS.NodeJS.LTS -e --source winget          # Node 22/24
   # Blender 5.1 -> install to C:\Program Files\Blender Foundation\Blender 5.1\blender.exe
   ```

---

### Phase 3 — Clone the Zombera Git Repository

Set `$TargetRoot` (e.g. `A:\Zombera` or `C:\Zombera`) and clone:

```powershell
$TargetRoot = 'A:\Zombera'   # <-- Change drive if needed (must be local SSD, >= 150 GB free)
$Branch     = 'chore/deepseek-bridge-blender-pipeline'

# Enable Windows long paths so deep Unity/UPM paths never fail checkout
git config --global core.longpaths true

git clone https://github.com/Pancakeshake/Zombera.git $TargetRoot
git -C $TargetRoot checkout $Branch
git -C $TargetRoot status --short
```

*(If GitHub prompts for credentials, **stop and ask the user** to authenticate via Git Credential Manager / browser.)*

- **Check:** `Test-Path "$TargetRoot\ProjectSettings\ProjectVersion.txt"` is `True` and reads `6000.3.10f1`.

---

### Phase 4 — Sync Gitignored Unity Asset Packs (~53.4 GB)

These folders are intentionally in `.gitignore` (third-party packs, raw art/textures, and >100 MB scenes) and must be copied once from the Host PC so Unity opens with zero missing prefabs/shaders/materials.

#### 4A. Map or Test the Read-Only Source Path
```powershell
$SourceRoot = '\\192.168.50.12\ZomberaRef'   # <-- Or '\\<HOST_MESHNET_IP>\ZomberaRef' or 'E:\ZomberaBackup' (USB SSD)
Test-Path "$SourceRoot\Assets\03_ThirdParty"
```
*(If Windows asks for SMB credentials for the Host PC, **stop and ask the user** to connect once with `net use $SourceRoot /user:<HostUsername> *`.)*

#### 4B. Run Resumable `robocopy` Sync (Safe to Re-Run Anytime!)
Save and run the script below — it copies **only** the required gitignored packs (~53.35 GB total), preserves Git-tracked `UI\HudPreview\`, resumes cleanly if interrupted (`/Z`), uses 8 threads (`/MT:8`), and skips unchanged files on future re-runs (`/XO`):

```powershell
$SourceRoot = '\\192.168.50.12\ZomberaRef'   # <-- Host SMB share or USB SSD root
$TargetRoot = 'A:\Zombera'                   # <-- PC 2 local clone root

$AssetDirs = @(
    'Assets\03_ThirdParty',                  # 26.50 GB (Enviro 3, EasyRoads, vendor packs)
    'Assets\02_Shared\Textures',             #  8.66 GB
    'Assets\02_Shared\CG_Downtown',          #  7.11 GB
    'Assets\02_Shared\Proxies',              #  1.95 GB
    'Assets\02_Shared\Animations',           #  1.90 GB
    'Assets\UMA',                            #  0.92 GB
    'Assets\02_Shared\Art\BuildingIcons',    #  0.11 GB
    'Assets\02_Shared\Art\Title_LoadingImages',
    'Assets\02_Shared\Art\Character_Portraits',
    'Assets\02_Shared\Art\HDR',
    'Assets\02_Shared\Art\InventoryIcons',
    'Assets\MeshyImports'
)

foreach ($rel in $AssetDirs) {
    $src = Join-Path $SourceRoot $rel
    $dst = Join-Path $TargetRoot $rel
    if (-not (Test-Path $src)) { Write-Host "SKIP (not on host): $rel"; continue }
    Write-Host "SYNC DIR: $rel"
    robocopy $src $dst /E /Z /XO /MT:8 /R:3 /W:3 /NP /NFL /NDL | Out-Null
    # Also copy the folder's root .meta file if present (preserves Unity folder GUID)
    if (Test-Path ($src + '.meta')) { Copy-Item ($src + '.meta') ($dst + '.meta') -Force }
}

# Special case: Assets\02_Shared\Art\UI contains Git-tracked HudPreview/ — copy everything EXCEPT HudPreview
$uiSrc = Join-Path $SourceRoot 'Assets\02_Shared\Art\UI'
$uiDst = Join-Path $TargetRoot 'Assets\02_Shared\Art\UI'
if (Test-Path $uiSrc) {
    Write-Host "SYNC DIR: Assets\02_Shared\Art\UI (excluding tracked HudPreview)"
    robocopy $uiSrc $uiDst /E /Z /XO /MT:8 /XD HudPreview /XF HudPreview.meta /R:3 /W:3 /NP /NFL /NDL | Out-Null
}

# Copy oversized >100 MB Unity scenes (~6.2 GB total — required for immediate Play Mode parity)
$BigScenes = @(
    @{ Dir = 'Assets\00_Scenes\00_Game';             File = 'World.unity' },
    @{ Dir = 'Assets\00_Scenes\01_Test_Dev\World_Gen'; File = 'World_Gen.unity' },
    @{ Dir = 'Assets\00_Scenes\03_Tooling Scenes';   File = 'Quick Play.unity' }
)
foreach ($sc in $BigScenes) {
    $srcDir = Join-Path $SourceRoot $sc.Dir
    $dstDir = Join-Path $TargetRoot $sc.Dir
    if (Test-Path (Join-Path $srcDir $sc.File)) {
        Write-Host "SYNC SCENE: $($sc.Dir)\$($sc.File)"
        robocopy $srcDir $dstDir $sc.File ($sc.File + '.meta') /Z /XO /R:3 /W:3 /NP | Out-Null
    }
}

Write-Host "ASSET SYNC COMPLETE"
```

- **Check:** Run `git -C $TargetRoot status --short` — it MUST still be clean (every synced file is covered by `.gitignore`, so zero untracked spam should appear!).

---

### Phase 5 — First Open in Unity `6000.3.10f1` & Verification

1. Open **Unity Hub** → **Add project from disk** → select `$TargetRoot` (`A:\Zombera`) → ensure Editor version is **`6000.3.10f1`**.
2. Open the project. **First import takes ~15–30 minutes** while Unity generates `Library/` and downloads UPM registry packages from `Packages/manifest.json`.
3. Once Unity finishes importing, verify:
   - **Console has 0 C# compile errors** (red errors).
   - Open `Assets/00_Scenes/00_Game/World.unity` (or `Quick Play.unity`) — verify no pink/magenta shaders and UMA/Enviro/props resolve cleanly.
   - *(Optional)* Save the sync snippet from Phase 4B locally as `A:\ZomberaTemp\Sync-ZomberaAssets.ps1` so PC 2 can pull newly added packs anytime in seconds.

---

### Phase 6 — Connect PC 2 to the Host Grand Orchestrator Hub & Live Agent Reporter

PC 2 does **not** need to run its own Orchestrator Hub or copy the 610 GB `wb-par` folder:

1. **Open the Hub in Chrome/Edge:**
   - **URL:** `http://<HOST_IP>:8790` (e.g. `http://192.168.50.12:8790` on LAN, or your Meshnet/tunnel URL)
   - Sign in once with your Display Name + Studio Passcode to use **Playground**, **World 3D Viewer** (auto-tunes to `LAN Fast 201px` + zoom-in real buildings), **Prop Library** (cached micro-thumbnails), **Building Viewer**, and **Flow Notes**.

2. **Start the Remote Agent Reporter on PC 2** (so PC 2's Claude Desktop, Claude Code, Antigravity, and Codex chats appear live on the shared Playground Pyramid labeled with your username neatly above each card!):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "$TargetRoot\scripts\orch\Start-RemoteAgentReporter.ps1" `
     -HubUrl "http://192.168.50.12:8790" -Owner "Eve" -SaveConfig
   ```
   *(Enter the Studio Passcode once when prompted — `-SaveConfig` encrypts it locally with Windows DPAPI so future launches need no flags. Replace `"Eve"` and the Host IP if using Meshnet.)*

---

## Day-to-Day Multi-PC Git & Collaboration Rules

1. **Always pull before working:**
   ```powershell
   git -C $TargetRoot pull --rebase origin chore/deepseek-bridge-blender-pipeline
   ```
   *(Close Unity or pause play mode before large pulls, then let Unity re-import.)*
2. **Work on feature branches or separate scenes/prefabs** — avoid editing the exact same `.unity` scene or large `.prefab` on both PCs at the same time (YAML scenes don't auto-merge cleanly).
3. **If you add a new third-party pack or big texture/FBX** on either PC, re-run the `robocopy` sync (or set up **Syncthing** on just the Phase 4B ignored folders if you want automatic two-way pack syncing in the background).
4. **Never commit** files inside `Library/`, `Temp/`, `artifacts/`, `Assets/03_ThirdParty/`, `Assets/UMA/`, or >100 MB `.unity` scenes — `.gitignore` already protects these.
