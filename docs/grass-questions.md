# Grass — decisions only the user can make

Answer each with one choice. The recommendation is the default if you do not want to decide now.

1. **Scope for v1:** visual grass only, or visual + harvestable + stealth?
   **Recommend:** visual first, with base-building clear only; harvest/stealth in Phase 4. Landscaping clears grass when it lands.
   Reason: the GPU budget and tile streaming must be proven first. Landscaping is not in live yet, so its clear hook comes with it.

2. **Renderer:** Unity Terrain detail grass, or a custom GPU-instanced system?
   **Recommend:** Terrain detail for v1; keep GPU instancing as the Phase-2 fallback.
   Reason: it needs no new renderer and already has a distance/density API; GPU instancing is better but costs a custom 60 m streamer.

3. **Coverage:** lots/yards/parks/verges only, or also open fields and wilderness?
   **Recommend:** lots, yards, parks and verges first; fields later.
   Reason: the first four already have lot, park and road footprint data; fields have no dedicated record and would broaden the first pass.

4. **Harvest granularity:** one harvest state per 2 m detail cell, or per visible clump?
   **Recommend:** per detail cell; clumps are decorative.
   Reason: the 512 detail grid is already the natural state grid, and per-clump state multiplies save and job data for no visual gain.

5. **Regrowth time:** how long after cutting, and does fire recover?
   **Recommend:** 3–5 game days for cut grass, much longer or never for burned grass; make it configurable.
   Reason: this matches a survival timescale without turning grass into a per-frame chore; burned land should read differently from mown land.

6. **Items:** add `mat_fibre` and `feed_hay`, or reuse `mat_cloth` and `mat_rope`?
   **Recommend:** add the two new items; leave the existing rope recipe alone.
   Reason: the item model supports new ids and tags, and silently changing rope’s cloth input would alter existing crafting.

7. **Job style:** automatically posted harvest jobs, or only player-designated harvest orders?
   **Recommend:** automatically post small `harvest` jobs on the farm column, with player priority able to preempt.
   Reason: it fits the existing job board and `JobColumns` mapping without adding a new column; the player still controls priority.

8. **Tall-grass stealth:** full sight block, or a visibility multiplier?
   **Recommend:** a strong multiplier (roughly 0.35–0.5) while the target is inside tall grass, not full invisibility.
   Reason: it preserves the existing cone/distance/light model and avoids a binary “invisible in a lawn” rule.

9. **Trampling:** permanent destruction, or temporary flattening with yield loss?
   **Recommend:** temporary flattening plus a yield penalty, then regrow.
   Reason: permanent destruction under every unit path would erase the lots the feature is meant to improve.

10. **Fire:** ship grass fire with v1, or defer it?
    **Recommend:** defer the spread rules; reserve the data hook in the existing fire owner now.
    Reason: the world-state fire owner already exists, but grass fuel/dryness/spread is a second system and should not block visual grass.

11. **Assets:** free pack, the $11.99 Flora pack, or the $79.99 GPU renderer?
    **Recommend:** free pack for the Phase-2 look test, then the Flora pack if needed; do not buy the renderer before the test.
    Reason: the free/cheap art answers the “is this grass?” question; the renderer only matters after Terrain detail fails.

12. **Performance target:** hold the current 30 fps, or aim for 60 fps?
    **Recommend:** hold 30 fps with a 2 ms grass budget and a 3.5 ms hard cap.
    Reason: the built-player frame is already 29.5 ms with 24.3 ms GPU; 60 fps would require cutting existing GPU work before grass is added.
