# Zombera Godot 4.7.2 — Windows x64 Standalone Release Export & Packaging Runbook

This guide covers building, staging, exporting, verifying, and shipping a standalone Windows x64 `Zombera.exe` (Godot 4.7.2 `.NET 10` / C# / Forward+ D3D12 / Jolt Physics) with **zero dependency on the development repo or Unity `Assets/`**.

---

## 1. Prerequisites

1. **Godot 4.7.2 `.NET` (Mono) Windows x64** installed at:
   `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`
2. **`.NET 10` SDK** (`dotnet --version`).
3. **Godot 4.7.2 `.NET` Export Templates** installed at:
   `%APPDATA%\Godot\export_templates\4.7.2.stable.mono\`
   (must contain `windows_release_x86_64.exe` and `windows_release_x86_64_console.exe`).

### Installing Export Templates (Manual / Opt-In — Never Auto-Downloaded by CI)

- **Option A (Godot Editor UI):** Open `tools/godot-spike/project.godot` in Godot 4.7.2 `.NET` → **Editor → Manage Export Templates → Download and Install** for `4.7.2.stable.mono`.
- **Option B (Offline `.tpz` Archive):** Download `Godot_v4.7.2-stable_mono_export_templates.tpz` from the official Godot `4.7.2-stable` GitHub release (it is a `.zip` archive), then extract the `templates/` directory contents into `%APPDATA%\Godot\export_templates\4.7.2.stable.mono\`:

```powershell
$dst = "$env:APPDATA\Godot\export_templates\4.7.2.stable.mono"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Expand-Archive -Path "$env:USERPROFILE\Downloads\Godot_v4.7.2-stable_mono_export_templates.tpz" -DestinationPath "$env:TEMP\godot-tpl" -Force
Copy-Item -Path "$env:TEMP\godot-tpl\templates\*" -Destination $dst -Recurse -Force
```

---

## 2. One-Command Release Build & Packaging

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File tools\godot-spike\scripts\Build-ZomberaGodotRelease.ps1 `
  -OutDir "A:\ZomberaTemp\godot-release"
```

What `Build-ZomberaGodotRelease.ps1` runs:
1. **`Check-GodotArchitectureGuardrails.ps1`** — enforces `< 500` lines/file and `0` `using UnityEngine;` references.
2. **`dotnet build ZomberaGodotSpike.csproj -c Release`** — enforces `0` errors and `0` warnings across all 4 projects (`SimCore`, `ZomberaOrchHub.UnityCore`, `ZomberaOrchHub.WorldSim`, `ZomberaGodotSpike`).
3. **Portable `data/` Staging** — copies runtime world seed (`scene.json` + `terrain.bin`), GLB character/garment/vehicle/combat assets, interior prop bindings, and Crimson UI art/icons into `<OutDir>\data\` and generates `data\release-manifest.json` with SHA-256 hashes. Pass `-IncludeKits` to also bundle `kit/` and `edge-kit/`.
4. **Windows x64 Release Export**:
   - **When export templates are installed:** runs `Godot --headless --export-release "Windows Desktop" "<OutDir>\Zombera.exe"` using `tools/godot-spike/export_presets.cfg`, then executes `Zombera.console.exe --headless -- --smoke-test` directly from `<OutDir>`.
   - **When export templates are absent:** stages Release `.NET` assemblies into `<OutDir>\staged-dotnet-release\`, verifies the staged `<OutDir>\data\` folder via `Godot --headless -- --smoke-test` with `ZOMBERA_DATA_DIR=<OutDir>\data`, and returns `exportStatus: "STAGED_AWAITING_TEMPLATES"` with exact install instructions.

---

## 3. Standalone Directory Layout & Path Precedence

```text
A:\ZomberaTemp\godot-release\
  Zombera.exe                                  # GUI launcher (Forward+ D3D12)
  Zombera.console.exe                          # Headless / CI / dedicated-server console wrapper
  Zombera.pck                                  # Godot scenes & shaders (unembedded for fast Steam delta patches)
  data_ZomberaGodotSpike_windows_x86_64\       # .NET 10 managed assemblies & native host
  data\
    release-manifest.json                      # Build version, git SHA, asset inventory & SHA-256 hashes
    seeds\wb-par-seed-1\
      scene.json
      terrain.bin
    gamesim-assets\                            # Character/garment/vehicle/combat GLBs & manifests
    interiors\interior-prop-bindings.json
    ui-toolkit\Art\ , Icons\                   # Crimson UI artwork, seed maps & SVG icons
```

### Runtime Path & Cache Resolution (`ZomberaWorldLocator.cs` + `WorldSimSceneLoader.Cache.cs`)

| Resource | Standalone Precedence | Dev-Repo Fallback |
|---|---|---|
| Portable `data/` root | `ZOMBERA_DATA_DIR` → `<exeDir>\data` → `<projectDir>\data` | Repo root (`ZOMBERA_REPO_ROOT` or ancestor `Assets/`+`tools/`) |
| World Seed | `--seed <id>` → `data\seeds\{wb-par-seed-1,seed-1,default}` | `artifacts\offline-world\road-kit\...\partial-production-profiles` |
| GLBs / Vehicles / Combat | `data\gamesim-assets\` | `artifacts\orch\gamesim-assets\` |
| Interior Bindings | `data\interiors\interior-prop-bindings.json` | `scripts\orch\world-viewer\interior-lab\interior-prop-bindings.json` |
| Crimson UI Toolkit | `data\ui-toolkit\` | `Assets\01_Game\08_UI\Toolkit\` |
| `ZWS1` Binary World Cache | `ZOMBERA_WORLDSIM_CACHE_DIR` → `%LOCALAPPDATA%\Zombera\worldsim-cache` | `A:\ZomberaTemp\worldsim-cache` |
| Saves & Local Mods | `user://zombera_saves/` & `user://mods/` (`%APPDATA%\Godot\app_userdata\Zombera Godot 4 Spike\`) | Same `user://` |

Set `ZOMBERA_DISABLE_WORLDSIM_CACHE=1` to bypass the `ZWS1` cache when profiling cold world loads.

---

## 4. Steamworks / `GodotSteam` Deployment Checklist

See [`GODOTSTEAM_SETUP.md`](GODOTSTEAM_SETUP.md) for the GDExtension drop-in layout. Before uploading a Steam depot:

1. Place GodotSteam release DLLs + `steam_api64.dll` in `tools/godot-spike/addons/godotsteam/bin/windows/` so `Build-ZomberaGodotRelease.ps1` copies them beside `Zombera.exe`.
2. **Exclude `steam_appid.txt` from retail Steam depots** — Steam supplies the store AppID on launch; keep `steam_appid.txt` (`480` or Zombera's assigned AppID) for local testing only.
3. Keep `binary_format/embed_pck=false` in `export_presets.cfg` so SteamPipe delta updates patch `Zombera.pck` and `data\` efficiently instead of re-uploading the full executable.
4. Keep `debug/export_console_wrapper=2` for staging/QA depots (enables `Zombera.console.exe --headless -- --smoke-test`), and optionally set `0` for retail Steam depots if a console wrapper binary is undesired.
5. Verify a clean offline launch (Steam client closed) falls back cleanly to `ENetMultiplayerPeer` LAN co-op with `0` crashes (`[Coop] SelfTest=PASS Backend=ENet`).
