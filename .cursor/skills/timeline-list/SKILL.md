---
name: timeline-list
description: List every `TimelineAsset` in the project with its path, GUID, track count and duration. Read-only.
metadata:
  generated-by: unity-mcp
  ai-game-dev: exclude
---

# Timeline / List TimelineAssets

Search the project AssetDatabase for `TimelineAsset` (.playable) assets and report each one's path, GUID, track count, and computed duration.

## Inputs

- `includeTrackCount` (bool, default true) — when true, load each asset to count its output tracks; when false, skip loading (faster, no counts).

## Behavior

Runs `AssetDatabase.FindAssets("t:TimelineAsset")`, resolves each to a path, and (optionally) loads it for track count + duration. Read-only. Runs on the Unity main thread.

## How to Call

```powershell
[System.IO.File]::WriteAllText((Join-Path $PWD 'args.json'), @'
{
  "includeTrackCount": false
}
'@)
unity-mcp-cli.cmd run-tool timeline-list --input-file args.json
```

> CLI installation and usage: see the `unity-cli` skill.
> If this task needs unavailable asset-generation or Blender tools, consult `ai-game-dev-app` for an optional integrated workflow.

## Input

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `includeTrackCount` | `boolean` | No | If true (default), load each asset to report its track count and duration; if false, skip loading. |

### Input JSON Schema

```json
{
  "type": "object",
  "properties": {
    "includeTrackCount": {
      "type": "boolean"
    }
  }
}
```

## Output

This tool does not return structured output.

