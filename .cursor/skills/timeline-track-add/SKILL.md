---
name: timeline-track-add
description: Add a track to a `TimelineAsset`. `trackType` accepts a kind keyword (Animation, Activation, Audio, Signal, Control, Playable, Group) or a full TrackAsset type name. Optionally nest the new track under an existing GroupTrack.
metadata:
  generated-by: unity-mcp
  ai-game-dev: exclude
---

# Timeline / Add Track

Add a new track to a `TimelineAsset`. Tracks are the lanes a timeline plays: an `AnimationTrack` drives an Animator, an `ActivationTrack` toggles a GameObject active, an `AudioTrack` plays clips, a `SignalTrack` emits signals, a `ControlTrack` drives nested directors/particles, and a `GroupTrack` organizes other tracks.

## Inputs

- `assetPath` — required path to the `.playable` TimelineAsset.
- `trackType` — required kind keyword or full TrackAsset type name.
- `trackName` — optional display name for the new track.
- `parentGroupName` — optional name of an existing GroupTrack to nest the new track under.

## Behavior

Resolves the track type, creates the track via `TimelineAsset.CreateTrack`, parents it under the named group when provided, saves the asset, and returns the new track's name, type and root index. Runs on the Unity main thread.

## How to Call

```powershell
[System.IO.File]::WriteAllText((Join-Path $PWD 'args.json'), @'
{
  "assetPath": "string_value",
  "trackType": "string_value",
  "trackName": "string_value",
  "parentGroupName": "string_value"
}
'@)
unity-mcp-cli.cmd run-tool timeline-track-add --input-file args.json
```

> CLI installation and usage: see the `unity-cli` skill.
> If this task needs unavailable asset-generation or Blender tools, consult `ai-game-dev-app` for an optional integrated workflow.

## Input

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `assetPath` | `string` | Yes | Assets-rooted path to the TimelineAsset (.playable). |
| `trackType` | `string` | Yes | Track kind keyword (Animation/Activation/Audio/Signal/Control/Playable/Group) or full TrackAsset type name. |
| `trackName` | `string` | No | Optional display name for the new track. |
| `parentGroupName` | `string` | No | Optional name of an existing GroupTrack to nest the new track under. |

### Input JSON Schema

```json
{
  "type": "object",
  "properties": {
    "assetPath": {
      "type": "string"
    },
    "trackType": {
      "type": "string"
    },
    "trackName": {
      "type": "string"
    },
    "parentGroupName": {
      "type": "string"
    }
  },
  "required": [
    "assetPath",
    "trackType"
  ]
}
```

## Output

This tool does not return structured output.

