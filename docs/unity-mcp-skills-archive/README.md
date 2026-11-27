# Unity-MCP Auto-Generated Skills Archive

This folder holds the 178 auto-generated Unity-MCP `SKILL.md` directories archived from `A:\Zombera\.agents\skills\`.

## Why They Were Archived

- Every folder in `.agents/skills/` has its YAML frontmatter injected into the system prompt on **every Antigravity turn**.
- These 178 auto-generated wrappers added ~43,742 characters (~10,900 input tokens) per turn even when working purely on scripts or docs.
- Per [`AGENTS.md`](../../AGENTS.md), Zombera drives Unity via the `unity` CLI first and uses Unity-MCP only as a fallback.

## How to Restore

- **Restore one skill:** copy or move its folder from `docs/unity-mcp-skills-archive/<skill-name>/` back into `.agents/skills/<skill-name>/`.
- **Restore all skills:** move all skill directories back into `.agents/skills/` (or regenerate them from Unity via `unity-skill-generate`).
