# Zombera Godot 4.7.2 — `GodotSteam` Co-op & SDR Relay Setup Guide

Zombera's G9 networking layer (`scripts/Networking/`) is **runtime-safe with zero compile-time dependency on `GodotSteam` binaries**:

- When `GodotSteam` is **not installed** (default CI, offline dev, headless `--smoke-test`), `GodotCoopSessionManager` automatically uses native Godot 4.7 `ENetMultiplayerPeer` (`GodotEnetCoopTransport`) over LAN / localhost UDP with **0 warnings and 0 crashes**.
- The moment `GodotSteam` GDExtension binaries are dropped into `tools/godot-spike/addons/godotsteam/`, `GodotSteamBridge` detects `Engine.HasSingleton("Steam")` and `ClassDB.ClassExists("SteamMultiplayerPeer")` at runtime and upgrades co-op lobbies + P2P transport to **Steamworks Lobbies + SteamNetworkingSockets SDR relay** without recompiling C#.

---

## 1. Download `GodotSteam` GDExtension for Godot 4.7.2

1. Download the **GodotSteam GDExtension** release matching **Godot 4.7.x (ABI 4.7)** from the official GodotSteam releases (`godotsteam-gdextension` with `SteamMultiplayerPeer` support).
2. Download the **Steamworks SDK** (`steam_api64.dll` for Windows x64) from Valve's Steamworks partner portal if not bundled with the GDExtension release.

---

## 2. Drop-In Directory Layout

Place the native extension strictly under `tools/godot-spike/addons/godotsteam/` (never inside Unity `Assets/`):

```text
tools/godot-spike/
  addons/
    godotsteam/
      godotsteam.gdextension
      bin/
        windows/
          libgodotsteam.windows.template_debug.x86_64.dll
          libgodotsteam.windows.template_release.x86_64.dll
          steam_api64.dll
  steam_appid.txt          # Dev/testing only: 480 (Spacewar) or Zombera's Steam AppID
```

Ensure `godotsteam.gdextension` pins:

```ini
[configuration]
entry_symbol = "godotsteam_library_init"
compatibility_minimum = "4.7"
```

---

## 3. Local Development AppID (`steam_appid.txt`)

For local two-account testing in the Godot editor or Windows export directory:

1. Create `tools/godot-spike/steam_appid.txt` containing `480` (Valve's Spacewar test AppID) or Zombera's assigned Steam AppID.
2. Keep the Steam desktop client logged in before launching Godot 4.7.2.
3. Do **not** ship `steam_appid.txt` in retail Steam depots (Steam launches the game with the store AppID automatically).

---

## 4. Runtime Verification Endpoints

Launch Godot 4.7.2 with the HTTP control bridge (`--bridge-port 8794`) and verify:

| Endpoint | Purpose |
|---|---|
| `GET /coop/status` | Confirms `steamPresent`, `steamPeerClassPresent`, active `backend` (`GodotSteam` or `ENet`), connected peers, RTT, and synced Tier-1 entity counts. |
| `POST /coop/host` | Starts a listen-server lobby (`{"port":24777,"maxPlayers":4,"preferSteam":true,"friendsOnly":true}`). Auto-falls back to `ENet` when Steam is unavailable. |
| `POST /coop/join` | Joins an active lobby (`{"address":"127.0.0.1","port":24777}` or `{"steamLobbyId":109775240917157635}`). |
| `POST /coop/leave` | Cleanly leaves the active lobby and closes sockets. |
| `POST /coop/self-test` | Runs an end-to-end loopback `ENetMultiplayerPeer` Host↔Client handshake, Tier-1 `PlaytestHost` drop-in snapshot sync, stale-packet drop check, and live client action round-trip. |

---

## 5. Headless CI / Smoke-Test Verification

```powershell
& "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe" `
  --headless --path tools/godot-spike -- --smoke-test
```

Expected log line:

```text
[Coop] SelfTest=PASS Backend=ENet SteamPresent=False RttMs=... SyncedEntities=...
```
