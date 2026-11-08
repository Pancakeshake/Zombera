# Sigmap

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### Context Preservation

- **SigMap retrieval works here — reach for it before a broad file search.** `sigmap --query "<topic>"`
  ranks files with a score and a `Sigs` count; `sigmap ask "<question>"` returns ~660 tokens of real
  signatures in ~0.5 s (~$0.003). Measured 2026-10-25: the index holds **2,471 files / 8,734 signature
  lines and zero empty sections**; `--query PlayerSpawner` returns all six partials,
  `--query ChunkLoader` puts `ChunkLoader.cs` first, and `ask "how does world streaming work"` surfaces
  `ChunkLoader.cs` and `StreamingNavMeshTileService.BakeSync.cs`.
- **Rank order only means something when scores differ — ties are unordered.** `--query ZombieController`
  scored **nine** files at `4.60` and put the real `ZombieController.cs` at **rank 8**, behind seven
  `ZombieAnimationController.*` partials that merely contain both tokens. Use the `Sigs` column as the
  tiebreaker (9 there, 1 for each false friend) and read the whole table, not the top row.
- **If a file you expect is absent, suspect the index, not the file.** Only `srcDirs` members are indexed,
  and it respects `.gitignore` — which is why the whole `Assets/Editor/CityPipeline/Build/` toolchain was
  missing until `[Bb]uild/` was anchored. `Assets/Plans/` is **not** indexed at all, so the old "plan docs
  outrank real source" complaint is now structurally impossible — use `rg` for plan documents.
- Read exact line ranges instead of whole files when working from signature anchors.
- **Regeneration is automatic and scoped.** `.git/hooks/post-commit` runs `sigmap --generate` only when the
  commit touched `.cs`/`.py`/`.ps1`/`.js`; `gen-context.config.json` pins `srcDirs` to `Assets/01_Game`,
  `Assets/Editor`, `Assets/Tests`, `Assets/ai.meshy` and `scripts`; `.contextignore` drops `Library/` and the
  285 GB of `clothes-fit/` output. A run takes **~42 s** instead of 5+ minutes and indexes **2,471 of 2,591
  files (95%)**.
- **The C# extractor needs a local patch for `partial` classes.** Upstream `src/extractors/csharp.js`
  accepts only `abstract|sealed|static`, so every `partial class` file extracted **0 signatures** and
  vanished from the index — all 8 `PlayerSpawner*.cs` partials were invisible while their neighbours were
  indexed, which is why coverage stalled at 65%. Adding `partial` took it to 95%. The patch lives in the
  **global** package (`%APPDATA%\npm\node_modules\sigmap\src\extractors\csharp.js` *and* `gen-context.js`,
  which carries a bundled copy), so `npm i -g sigmap` reverts it. Reapply by replacing
  `(?:abstract\s+|sealed\s+|static\s+)?` with `(?:(?:abstract|sealed|static|partial)\s+)*`, then delete
  `.sigmap-cache.json` and regenerate — the cache is mtime-keyed and would otherwise reuse the empty
  extractions.
- **Output goes to the gitignored `.sigmap/context.md`**, never `.github/copilot-instructions.md` — this repo
  reads `AGENTS.md` directly and no longer ships that file. `sigmap ask` / `sigmap --query` work without any
  committed output, so do not add one back.
