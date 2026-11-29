# Zombera Autonomous Marathon Fleet (9-Track Claude Opus High Architecture)

This runbook governs the **10 concurrent tracks** collapsed into **4 clean studio panes** across your **Host PC** (Ryzen 9 + RX 6800 XT 16 GB + RX 6600 8 GB + 64 GB RAM + `A:` 4 TB NVMe) and **PC 2** (Blender Prop Conversion + optional overflow), configured so **no two tracks interfere**:

- **Pane 1 — Antigravity Visual & Hub Director** ([antigravity-visual-director-brief.md](antigravity-visual-director-brief.md)): Single Integrator for **AAA World Ladder (`W1→W6`)** + **Combat (`M1→M6`)** (+ Co-op standby) on `:8790`.
- **Pane 2 — Claude Opus High Systems & Asset Director** ([claude-director-brief.md](claude-director-brief.md)): Orchestrates **Outbreak**, **Factions/Dialogue**, **VFX/Shaders**, **UI Crimson**, **Sandbox**, and **Track 6 Asset Pipeline (PC 2 Props → Open-Source Headless Clothing Retopo)** via parallel subagents in `A:\ZomberaTemp\wt-*`.
- **Pane 3 — Modular Character Rig Migration** (Antigravity chat `1550355e` — **COMPLETE**; UMA 2 archived and replaced by owned `ModularCharacterRig`).
- *(Standalone `Prop conversion` chat folds cleanly into Pane 2 Track 6 once its current active batch finishes.)*

---

## 1. Fleet Matrix (Zero-Interference Layout)

| # | Track | Model | Host / GPU | Worktree (`branch`) | State Root (`A:\Zombera\artifacts\`) | Port / Lock | Staggered `/schedule` |
|---|---|---|---|---|---|---|---|
| **1** | **Roads / Lots / World Realism** | Existing lead | Host (`RX 6800 XT`) | `A:\Zombera` *(main)* | `factory/` | Orch Hub **`:8790`** | `0,30 * * * *` |
| **2** | **Combat Marathon (M1–M5 → M6)** | Existing lead | Host (`RX 6800 XT`) | `A:\ZomberaTemp\wt-combat` (`marathon/combat-arena`) | `combat-factory/` | Own Hub **`:8791`** *(Unity slot only at M6)* | `5,35 * * * *` |
| **3** | **Co-op Multiplayer** *(currently `complete`)* | Existing lead | Host *(idle)* | `A:\Zombera` | `factory/coop/` | **Unity Editor Slot** *(idle)* + UDP `7811–7870` | Paused / on-demand |
| **4** | **Prop Conversion** | **Claude Opus** | **PC 2** | PC 2 local | `A:\Condran_Game_Assets` | **PC 2 Blender 5.1** *(0 Host load)* | Continuous on PC 2 |
| **5** | **World Outbreak, Population & Hordes** | **Claude Opus High** | Host CPU (+ `RX 6600` Ollama) | `A:\ZomberaTemp\wt-outbreak` (`marathon/outbreak-hordes`) | `outbreak-factory/` | **None** (headless `.NET`) | `10,40 * * * *` |
| **6** | **Faction Presence, NPC Dialogue, Economy & Wanted** | **Claude Opus High** | Host CPU (+ `RX 6600` Ollama) | `A:\ZomberaTemp\wt-factions` (`marathon/factions-dialogue`) | `factions-factory/` | **None** (headless `.NET`) | `15,45 * * * *` |
| **7** | **Survival Sandbox Systems** *(Fire/Building/Power/Farm/Craft/Vehicles/Save/SFX)* | **Claude Opus High** | Host CPU *(or **PC 2**)* | `A:\ZomberaTemp\wt-sandbox` (`marathon/sandbox-systems`) | `sandbox-factory/` | **None** (headless `.NET`) | `20,50 * * * *` |
| **8** | **VFX, Shaders & Graphics Lab** | **Claude Opus High** | Host (`RX 6800 XT`) | `A:\ZomberaTemp\wt-vfx-gfx` (`marathon/vfx-graphics-lab`) | `vfx-factory/` | Own Hub **`:8792`** (V1–V2) + **Unity Slot** (V3–V6) | `25,55 * * * *` |
| **9** | **UI Toolkit Crimson Polish** | **Claude Opus High** | Host CPU/Chrome | `A:\ZomberaTemp\wt-ui-crimson` (`marathon/ui-crimson`) | `ui-factory/` (+ `ui-visual-loop/`) | Chrome CDP **`:9229`** (`A:` profile); Unity slot at U5 | `12,42 * * * *` |
| **10** | **Modular Character Rig** *(chat `1550355e` — COMPLETE)* | Antigravity | Host (Blender / Unity) | `A:\Zombera` (UMA decommissioned) | `modular-rig-factory/` | **Released** (Unity & Host Blender free) | Complete |

---

## 2. Launching the 5 New Chats in Claude Opus (High)

Every new skill is mirrored in both `.agents/skills/<name>/SKILL.md` and `.claude/skills/<name>/SKILL.md`, and its isolated worktree is pre-provisioned under `A:\ZomberaTemp\wt-*`.

When starting or restarting the **Claude Code (Opus High)** fleet:
- One-command launcher: `powershell -NoProfile -ExecutionPolicy Bypass -File A:\Zombera\scripts\orch\Launch-ClaudeMarathons.ps1` (launches all 5 interactive desktop Claude Code sessions with `--model opus --effort high --permission-mode auto --add-dir <worktree>`, registered under `A:\Zombera` so they appear live in Grand Orchestrator Hub `:8790` and `claude --resume`).
- Session registry & exact `--resume` commands: `A:\Zombera\artifacts\orch\marathon-conversations.json`.

### Track 5 — Outbreak, Population & Horde Sim (`cd A:\ZomberaTemp\wt-outbreak`)
- **Kick-off prompt:**
  > *"Start `outbreak-marathon` mode per `.claude/skills/outbreak-marathon/SKILL.md`. Read `A:\Zombera\artifacts\outbreak-factory\state.json`, `backlog.json`, and `docs/zombie-hordes-design.md`. Work strictly in `A:\ZomberaTemp\wt-outbreak` on branch `marathon/outbreak-hordes` (zero Unity/Orch Hub/Blender). Complete Milestone O1 first, commit cleanly, and keep iterating until a hard stop."*
- **Staggered `/schedule` (`10,40 * * * *`):**
  > *"Outbreak marathon heartbeat: read `A:\Zombera\artifacts\outbreak-factory\state.json` and `backlog.json`. Work strictly inside `A:\ZomberaTemp\wt-outbreak` per `.claude/skills/outbreak-marathon/SKILL.md`. Advance the next micro-step, verify headless Monte Carlo invariants, commit on `marathon/outbreak-hordes`, and update state."*

### Track 6 — Faction Presence, NPC Dialogue, Economy & Wanted (`cd A:\ZomberaTemp\wt-factions`)
- **Kick-off prompt:**
  > *"Start `factions-marathon` mode per `.claude/skills/factions-marathon/SKILL.md`. Read `A:\Zombera\artifacts\factions-factory\state.json`, `backlog.json`, and `docs/faction-presence-design.md`. Work strictly in `A:\ZomberaTemp\wt-factions` on branch `marathon/factions-dialogue` (zero Unity/Orch Hub/Blender). Start with Milestone F1 (`Government` faction + `FactionIds` migration + offline suites), commit cleanly, and iterate until a hard stop."*
- **Staggered `/schedule` (`15,45 * * * *`):**
  > *"Factions & Dialogue marathon heartbeat: read `A:\Zombera\artifacts\factions-factory\state.json` and `backlog.json`. Work strictly inside `A:\ZomberaTemp\wt-factions` per `.claude/skills/factions-marathon/SKILL.md`. Advance the next item, run offline faction/dialogue/economy/wanted gates, commit on `marathon/factions-dialogue`, and update state."*

### Track 7 — Survival Sandbox Systems (`cd A:\ZomberaTemp\wt-sandbox` — or run on PC 2)
- **Kick-off prompt:**
  > *"Start `sandbox-marathon` mode per `.claude/skills/sandbox-marathon/SKILL.md`. Read `A:\Zombera\artifacts\sandbox-factory\state.json` and `backlog.json`. Work strictly in `A:\ZomberaTemp\wt-sandbox` on branch `marathon/sandbox-systems` (100% headless `.NET` offline labs + save fuzzing + mutation tests). Start with Milestone S1 (Building/Fire/Power baseline & invariants), commit cleanly, and iterate."*
- **Staggered `/schedule` (`20,50 * * * *`):**
  > *"Sandbox Systems marathon heartbeat: read `A:\Zombera\artifacts\sandbox-factory\state.json` and `backlog.json`. Work strictly inside `A:\ZomberaTemp\wt-sandbox` per `.claude/skills/sandbox-marathon/SKILL.md`. Run the next subsystem invariant/fuzz/mutation cycle, commit on `marathon/sandbox-systems`, and update state."*

### Track 8 — VFX, Shaders & Graphics Lab (`cd A:\ZomberaTemp\wt-vfx-gfx`)
- **Kick-off prompt:**
  > *"Start `vfx-graphics-marathon` mode per `.claude/skills/vfx-graphics-marathon/SKILL.md`. Read `A:\Zombera\artifacts\vfx-factory\state.json`, `backlog.json`, and `docs/vfx-foundation-design.md`. Work strictly in `A:\ZomberaTemp\wt-vfx-gfx` on branch `marathon/vfx-graphics-lab`. Run V1–V2 completely offline (own Hub port `:8792` via `Start-OrchHub.ps1 -Port 8792`, never touch `:8790`/`:8791`), then use the orch-gated Unity Editor slot for V3–V6 enforcing <=1.5ms steady / <=2.5ms spike GPU budget."*
- **Staggered `/schedule` (`25,55 * * * *`):**
  > *"VFX & Graphics Lab marathon heartbeat: read `A:\Zombera\artifacts\vfx-factory\state.json` and `backlog.json`. Work strictly inside `A:\ZomberaTemp\wt-vfx-gfx` (port `:8792` offline; orch-gated Unity slot for V3–V6) per `.claude/skills/vfx-graphics-marathon/SKILL.md`. Advance the next step, verify GPU/overdraw budgets, commit on `marathon/vfx-graphics-lab`, and update state."*

### Track 9 — UI Toolkit Crimson Polish (`cd A:\ZomberaTemp\wt-ui-crimson`)
- **Kick-off prompt:**
  > *"Start `ui-crimson-marathon` mode per `.claude/skills/ui-crimson-marathon/SKILL.md`. Read `A:\Zombera\artifacts\ui-factory\state.json`, `backlog.json`, and `docs/agents/ui-toolkit-crimson.md`. Work strictly in `A:\ZomberaTemp\wt-ui-crimson` on branch `marathon/ui-crimson`, using CDP `:9229` and `A:\Zombera\artifacts\ui-visual-loop\` (never write Chrome profiles to `C:`). Start Milestone U1, capture/stitch & inspect contact sheets, commit cleanly, and iterate."*
- **Staggered `/schedule` (`12,42 * * * *`):**
  > *"UI Crimson marathon heartbeat: read `A:\Zombera\artifacts\ui-factory\state.json` and `backlog.json`. Work strictly inside `A:\ZomberaTemp\wt-ui-crimson` (CDP `:9229`) per `.claude/skills/ui-crimson-marathon/SKILL.md` and `docs/agents/ui-toolkit-crimson.md`. Polish the next screen batch, capture/stitch & inspect contact sheets, commit on `marathon/ui-crimson`, and update state."*

---

## 3. Infrastructure Safeguards
- **Multi-Port Orch Hub:** `tools/orch-hub/Start-OrchHub.ps1` and `Launch-OrchHub.vbs` resolve their repo root dynamically and only stop processes matching their own `dist\ZomberaOrchHub.dll` path or target `-Port`, so `:8790` (Roads), `:8791` (Combat), and `:8792` (VFX Lab) never cross-kill.
- **RX 6600 Dedicated Local AI:** Once `ollama serve` is started with `OLLAMA_MODELS=A:\Caches\ollama\models`, `http://127.0.0.1:11434` (`rx6600` backend, 8 GB VRAM) accelerates bulk dialogue/fuzz/log checks with zero impact on the RX 6800 XT (16 GB VRAM).
- **`C:` Space Protection:** All heavy caches (`HF_HOME`, `PIP_CACHE_DIR`, `NPM_CONFIG_CACHE`, `NUGET_PACKAGES`, `PLAYWRIGHT_BROWSERS_PATH`, `UV_CACHE_DIR`, `OLLAMA_MODELS`, `UPM_CACHE_ROOT`, Unity Asset Store) and User `TEMP`/`TMP` are relocated to `A:\Caches` and `A:\Temp` via `scripts/ops/Move-CachesToADrive.ps1`. Use `scripts/ops/Reclaim-CDriveAdmin.ps1` in an elevated PowerShell window to move `pagefile.sys` to `A:` NVMe and disable `hiberfil.sys` for another ~80–100+ GB.

