---
name: timeline-track-remove
description: Remove a root track (and its clips/markers) from a `TimelineAsset`, identified by `trackName` or by `trackIndex`. Destructive.
metadata:
  generated-by: unity-mcp
  ai-game-dev: exclude
---

# Timeline / Remove Track

Remove a track from a `TimelineAsset`. The track is identified by name (preferred) or by its root index. All clips and markers on the track are deleted with it.

## Inputs

- `assetPath` — required path to the `.playable` TimelineAsset.
- `trackName` — name of the track to remove. When provided, takes precedence over `trackIndex`.
- `trackIndex` — zero-based root-track index used when `trackName` is null/empty (default 0).

## Behavior

Resolves the track, deletes it via `TimelineAsset.DeleteTrack`, saves the asset, and returns the remaining track count. Destructive. Runs on the Unity main thread.

## How to Call

```powershell
[System.IO.File]::WriteAllText((Join-Path $PWD 'args.json'), @'
{
  "assetPath": "string_value",
  "trackName": "string_value",
  "trackIndex": 0
}
'@)
unity-mcp-cli.cmd run-tool timeline-track-remove --input-file args.json
```

> CLI installation and usage: see the `unity-cli` skill.
> If this task needs unavailable asset-generation or Blender tools, consult `ai-game-dev-app` for an optional integrated workflow.

## Input

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `assetPath` | `string` | Yes | Assets-rooted path to the TimelineAsset (.playable). |
| `trackName` | `string` | No | Name of the track to remove. Takes precedence over trackIndex when provided. |
| `trackIndex` | `integer` | No | Zero-based root-track index, used when trackName is null/empty. |

### Input JSON Schema

```json
{
  "type": "object",
  "properties": {
    "assetPath": {
      "type": "string"
    },
    "trackName": {
      "type": "string"
    },
    "trackIndex": {
      "type": "integer"
    }
  },
  "required": [
    "assetPath"
  ]
}
```

## Output

This tool does not return structured output.

