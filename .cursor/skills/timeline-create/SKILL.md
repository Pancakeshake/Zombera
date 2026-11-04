---
name: timeline-create
description: Create a new empty `TimelineAsset` (.playable) at a project path. Optionally set the frame rate and a fixed duration mode. Returns the created asset path and GUID.
metadata:
  generated-by: unity-mcp
  ai-game-dev: exclude
---

# Timeline / Create TimelineAsset

Create a new `TimelineAsset` and save it to disk at an `Assets/`-rooted `.playable` path. A `TimelineAsset` is the authoring container holding tracks, clips, and markers for a cutscene or sequence; a scene `PlayableDirector` plays it.

## Inputs

- `assetPath` — required `Assets/...`-rooted path ending in `.playable`. Missing folders are created.
- `frameRate` — optional editor frame rate of the timeline (default 60).
- `durationMode` — optional `BasedOnClips` (default) or `FixedLength`.
- `fixedDuration` — optional duration in seconds, used when `durationMode` is `FixedLength`.

## Behavior

Creates the intermediate folders, instantiates a `TimelineAsset`, applies the editor settings, writes it via `AssetDatabase.CreateAsset`, saves, and returns the path + GUID. Runs on the Unity main thread.

## How to Call

```powershell
[System.IO.File]::WriteAllText((Join-Path $PWD 'args.json'), @'
{
  "assetPath": "string_value",
  "frameRate": 0,
  "durationMode": "string_value",
  "fixedDuration": 0
}
'@)
unity-mcp-cli.cmd run-tool timeline-create --input-file args.json
```

> CLI installation and usage: see the `unity-cli` skill.
> If this task needs unavailable asset-generation or Blender tools, consult `ai-game-dev-app` for an optional integrated workflow.

## Input

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `assetPath` | `string` | Yes | Assets-rooted path ending in '.playable' (e.g. 'Assets/Timelines/Intro.playable'). |
| `frameRate` | `number` | No | Editor frame rate of the timeline (default 60). |
| `durationMode` | `string` | No | Duration mode: 'BasedOnClips' (default) or 'FixedLength'. |
| `fixedDuration` | `number` | No | Fixed duration in seconds, used only when durationMode is 'FixedLength'. |

### Input JSON Schema

```json
{
  "type": "object",
  "properties": {
    "assetPath": {
      "type": "string"
    },
    "frameRate": {
      "type": "number"
    },
    "durationMode": {
      "type": "string"
    },
    "fixedDuration": {
      "type": "number"
    }
  },
  "required": [
    "assetPath"
  ]
}
```

## Output

This tool does not return structured output.

