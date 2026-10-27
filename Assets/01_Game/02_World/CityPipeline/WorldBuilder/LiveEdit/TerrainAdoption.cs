using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder.LiveEdit
{
    /// <summary>
    ///     Re-registers the terrain tiles already standing in the scene into the live
    ///     <see cref="WorldTileCatalog"/>, so a live replay can run after the artifact bag has been emptied.
    ///     <para>
    ///     WHY THIS IS NECESSARY: the catalog, the plan, the landform field and the hydrology plan are plain C#
    ///     objects hanging off <c>WorldBuilderService</c>, and Unity does not serialise them. Every domain
    ///     reload - which every script edit triggers - leaves them null while the 144 <see cref="Terrain"/>
    ///     objects survive, because those ARE scene objects. Without this step a replay could only start from
    ///     <c>AllocateTerrainGrid</c>, and that stage allocates a terrain UNCONDITIONALLY when the catalog has
    ///     forgotten the live one, so it would silently build a second set of 144 terrains on top of the first.
    ///     </para>
    ///     <para>
    ///     It only ever ADOPTS: a tile that already has a live terrain is left untouched, and a coordinate
    ///     outside the session grid is ignored. It cannot move, resize or destroy anything.
    ///     </para>
    /// </summary>
    public static class TerrainAdoption
    {
        /// <summary>
        ///     Adopts the scene's terrains into <paramref name="context"/>'s catalog and reports how many were
        ///     registered. Returns 0 with <paramref name="error"/> set when there is nothing to adopt.
        /// </summary>
        public static int Adopt(WorldBuildContext context, out string error)
        {
            error = null;
            var catalog = context?.WorldBuilder?.TileCatalog;
            if (catalog == null)
            {
                error = "the world builder has no tile catalog";
                return 0;
            }

            var session = context.Session;
            if (session.TilesPerSide <= 0)
            {
                error = "the session has no tile grid";
                return 0;
            }

            if (catalog.Count == 0)
                catalog.Configure(session);

            if (!WorldTileInfoUtility.TryGetWorldTerrainGridTerrains(out var terrains))
            {
                error = "no WorldTerrainGrid root with terrains was found in the open scene(s)";
                return 0;
            }

            var tileSize = session.TileSizeMeters > 0f ? session.TileSizeMeters : WorldMapSizeSettings.TileSizeMeters;
            var origin = session.WorldOriginXZ;
            var adopted = 0;
            var alreadyKnown = 0;
            var offGrid = 0;
            var skippedInactive = 0;
            var adoptedCoords = new List<WorldTileCoord>(terrains.Count);
            for (var i = 0; i < terrains.Count; i++)
            {
                switch (TryAdoptOne(catalog, terrains[i], origin, tileSize, session.TilesPerSide, out var coord))
                {
                    case Adoption.Adopted:
                        adoptedCoords.Add(coord);
                        adopted++;
                        break;
                    case Adoption.AlreadyRegistered:
                        alreadyKnown++;
                        break;
                    case Adoption.Inactive:
                        skippedInactive++;
                        break;
                    default:
                        offGrid++;
                        break;
                }
            }

            if (adopted == 0)
            {
                // Distinguish the two cases: reporting "none sat on a grid coordinate" when they were in fact
                // already registered sends the reader looking for a layout bug that does not exist.
                error = alreadyKnown > 0
                    ? alreadyKnown + " terrain(s) were already registered in the catalog"
                    : "found " + terrains.Count + " terrain(s) but none sat on a grid coordinate";
                error = WithSkippedInactive(error, skippedInactive);
                return 0;
            }

            // Transitions run after every SetTerrain so a state change cannot depend on adoption order.
            for (var i = 0; i < adoptedCoords.Count; i++)
                AdvanceToAllocated(catalog, adoptedCoords[i]);

            error = WithSkippedInactive(
                offGrid > 0 ? offGrid + " terrain(s) were off the session grid and were ignored" : null,
                skippedInactive);
            return adopted;
        }

        /// <summary>
        ///     Adopts the open scene's terrains into <paramref name="catalog"/> and advances them to
        ///     <paramref name="upTo"/>, without needing a build context.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     FOR A WORLD THAT IS LOADED, NOT BUILT. When the generation pipeline does not run - which is the
        ///     shipped configuration, because regenerating a 12 km world on every boot is what made loading slow -
        ///     <c>EnsureBuildSession</c> has already called <c>TileCatalog.Configure</c>, leaving every tile at
        ///     <see cref="WorldTileState.None" />. Nothing then advances them, because every writer of a transition
        ///     is a pipeline stage. The catalog and the scene therefore disagree permanently: 144 terrains stand in
        ///     the scene and the catalog believes it has none.
        ///     <para>
        ///     That disagreement is what the world-session loading gates read. Terrain never reports ready, the
        ///     NavMesh service has no tiles to enqueue (<c>pendingTileBakes=0</c>, <c>bootstrapHadTriangles=False</c>)
        ///     so no NavMesh is ever built at all, and the stages wait out their full timeouts against a world that
        ///     is already built on disk.
        ///     </para>
        ///     <para>
        ///     Adoption is the honest fix rather than re-running the stages: this content was produced by the
        ///     editor pipeline and is already correct, so the catalog has to be told what is there, not made to
        ///     build it again. As with <see cref="Adopt(WorldBuildContext, out string)"/> this ONLY adopts - a tile
        ///     already holding a live terrain is left alone, and it can never move, resize or destroy anything.
        ///     </para>
        ///     </remarks>
        public static int Adopt(WorldTileCatalog catalog, WorldMapSession session, WorldTileState upTo, out string error)
        {
            error = null;
            if (catalog == null)
            {
                error = "no tile catalog";
                return 0;
            }

            if (session.TilesPerSide <= 0)
            {
                error = "the session has no tile grid";
                return 0;
            }

            if (catalog.Count == 0)
                catalog.Configure(session);

            if (!WorldTileInfoUtility.TryGetWorldTerrainGridTerrains(out var terrains))
            {
                error = "no WorldTerrainGrid root with terrains was found in the open scene(s)";
                return 0;
            }

            var tileSize = session.TileSizeMeters > 0f ? session.TileSizeMeters : WorldMapSizeSettings.TileSizeMeters;
            var origin = session.WorldOriginXZ;
            var adopted = 0;
            var alreadyKnown = 0;
            var offGrid = 0;
            var skippedInactive = 0;
            var adoptedCoords = new List<WorldTileCoord>(terrains.Count);

            for (var i = 0; i < terrains.Count; i++)
            {
                switch (TryAdoptOne(catalog, terrains[i], origin, tileSize, session.TilesPerSide, out var coord))
                {
                    case Adoption.Adopted:
                        adoptedCoords.Add(coord);
                        adopted++;
                        break;
                    case Adoption.AlreadyRegistered:
                        alreadyKnown++;
                        break;
                    case Adoption.Inactive:
                        skippedInactive++;
                        break;
                    default:
                        offGrid++;
                        break;
                }
            }

            // Advance whatever is present, including tiles already registered by an earlier adoption whose state
            // is still below the target - a repeated call must converge rather than only work once.
            var advanced = 0;
            for (var i = 0; i < adoptedCoords.Count; i++)
                advanced += AdvanceTo(catalog, adoptedCoords[i], upTo);

            if (adopted == 0 && advanced == 0)
            {
                error = alreadyKnown > 0
                    ? alreadyKnown + " terrain(s) were already registered and already at or above " + upTo
                    : "found " + terrains.Count + " terrain(s) but none sat on a grid coordinate";
                error = WithSkippedInactive(error, skippedInactive);
                return 0;
            }

            error = WithSkippedInactive(
                offGrid > 0 ? offGrid + " terrain(s) were off the session grid and were ignored" : null,
                skippedInactive);
            return adopted;
        }

        /// <summary>
        ///     Registers ONE terrain that became active after session start and steps its tile, one legal
        ///     transition at a time, up to <paramref name="upTo"/>. Returns true when the tile is registered at or
        ///     above <paramref name="upTo"/>; false (with a reason) when the terrain is null/inactive, the
        ///     coordinate is off the catalog grid, or a transition is refused.
        /// </summary>
        /// <remarks>
        ///     Idempotent: a catalog entry that already holds this live terrain is only advanced, never
        ///     re-registered. A DIFFERENT live terrain at the same coordinate is refused rather than overwritten,
        ///     because two objects claiming one tile is exactly what <see cref="TryAdoptOne"/> guards against. Callers
        ///     pass <see cref="WorldTileState.TerrainReady"/> - the level <c>RuntimeSession</c> adopts standing
        ///     terrains to - so crossing into ContentReady does not fire the gameplay apply / road rebuild storm.
        /// </remarks>
        public static bool AdoptOne(
            WorldTileCatalog catalog,
            WorldTileCoord coord,
            Terrain terrain,
            WorldTileState upTo,
            out string error)
        {
            error = null;
            if (catalog == null)
            {
                error = "no tile catalog";
                return false;
            }

            if (terrain == null || terrain.terrainData == null)
            {
                error = "the terrain is null or has no terrain data";
                return false;
            }

            if (!terrain.gameObject.activeInHierarchy)
            {
                error = "the terrain is inactive";
                return false;
            }

            if (!catalog.Contains(coord))
            {
                error = "the coordinate " + coord + " is off the catalog grid";
                return false;
            }

            catalog.TryGetTile(coord, out var info);
            WorldTileInfoUtility.TryGetLiveTerrain(info, out var registered);
            if (registered != null && registered != terrain)
            {
                error = "the tile already holds a different live terrain";
                return false;
            }

            // An already-registered live terrain is only advanced; only an unassigned tile is adopted.
            if (registered == null)
                catalog.SetTerrain(coord, terrain);

            AdvanceTo(catalog, coord, upTo);
            if (!catalog.TryGetTile(coord, out var updated))
            {
                error = "the tile disappeared from the catalog";
                return false;
            }

            if (updated.State < upTo)
            {
                error = "the tile stopped at " + updated.State + " before reaching " + upTo;
                return false;
            }

            return true;
        }

        /// <summary>
        ///     Walks a tile up to <paramref name="upTo"/>, one legal step at a time.
        /// </summary>
        /// <remarks>
        ///     Stepwise rather than a single jump because each transition raises the tile-state event that the
        ///     streaming services subscribe to; a jump would publish a state nobody announced. Returns the number of
        ///     steps taken so a caller can tell "already there" from "advanced".
        /// </remarks>
        private static int AdvanceTo(WorldTileCatalog catalog, WorldTileCoord coord, WorldTileState upTo)
        {
            var steps = 0;

            while (steps < WorldTileStateSteps && catalog.TryGetTile(coord, out var info) && info.State < upTo)
            {
                var next = (WorldTileState)((byte)info.State + 1);
                if (!catalog.TryTransition(coord, info.State, next))
                    break;

                steps++;
            }

            return steps;
        }

        /// <summary>Guards <see cref="AdvanceTo"/> against an unbounded loop if a transition ever stops advancing.</summary>
        private const int WorldTileStateSteps = 8;

        private enum Adoption
        {
            Rejected,
            Adopted,
            AlreadyRegistered,
            Inactive
        }

        /// <summary>
        ///     Reports terrains that were left unadopted because they are deactivated, so the count is not read as
        ///     a layout bug. Returns <paramref name="note"/> unchanged when there were none.
        /// </summary>
        private static string WithSkippedInactive(string note, int skippedInactive)
        {
            if (skippedInactive <= 0) return note;

            var skipped = skippedInactive + " inactive terrain(s) were skipped";
            return string.IsNullOrEmpty(note) ? skipped : note + "; " + skipped;
        }

        private static Adoption TryAdoptOne(
            WorldTileCatalog catalog,
            Terrain terrain,
            Vector2 origin,
            float tileSize,
            int tilesPerSide,
            out WorldTileCoord coord)
        {
            coord = default;
            if (terrain?.terrainData == null)
                return Adoption.Rejected;

            // A deactivated tile is deliberately OUT OF PLAY - tile streaming switches off what is out of range - so
            // adopting it would cover it with chunks and queue NavMesh bakes for geometry that is not live.
            // Activating it later must re-run adoption rather than inherit a registration made while it was hidden.
            if (!terrain.gameObject.activeInHierarchy)
                return Adoption.Inactive;

            // The grid is laid out on exact tile multiples, so rounding recovers the coordinate without
            // depending on the terrain's name.
            var position = terrain.transform.position;
            var x = Mathf.RoundToInt((position.x - origin.x) / tileSize);
            var z = Mathf.RoundToInt((position.z - origin.y) / tileSize);
            if (x < 0 || z < 0 || x >= tilesPerSide || z >= tilesPerSide)
                return Adoption.Rejected;

            coord = new WorldTileCoord(x, z);
            if (!catalog.Contains(coord))
                return Adoption.Rejected;

            // Never overwrite a live registration: SetTerrain is idempotent for the same terrain, but a
            // different terrain at the same coordinate would mean two objects claim one tile, and the
            // catalog's own is the one the rest of the pipeline has been writing to.
            if (catalog.TryGetTile(coord, out var existing) &&
                WorldTileInfoUtility.TryGetLiveTerrain(existing, out _))
                return Adoption.AlreadyRegistered;

            catalog.SetTerrain(coord, terrain);
            return Adoption.Adopted;
        }

        private static void AdvanceToAllocated(WorldTileCatalog catalog, WorldTileCoord coord)
        {
            if (!catalog.TryGetTile(coord, out var info))
                return;
            if (info.State == WorldTileState.None)
                catalog.TryTransition(coord, WorldTileState.None, WorldTileState.Allocated);
        }

        /// <summary>
        ///     Rebuilds the landform field's container when the artifact bag has lost it, sized from the plan.
        ///     The HEIGHTS are not filled here - the caller restores those from a snapshot - so this only has to
        ///     get the dimensions and origin exactly right.
        /// </summary>
        public static bool TryRecreateField(WorldBuildContext context, int cells, out string error)
        {
            error = null;
            var plan = context?.Artifacts?.Plan;
            if (plan == null)
            {
                error = "the world plan is gone, so the field's size and origin cannot be recovered";
                return false;
            }

            if (plan.Width * plan.Height != cells)
            {
                error = "the plan describes a " + plan.Width + "x" + plan.Height + " field (" +
                        plan.Width * plan.Height + " cells) but the snapshot holds " + cells +
                        " - the snapshot is from a different world";
                return false;
            }

            context.Artifacts.SetLandforms(
                new LandformField(plan.Width, plan.Height, plan.CellSizeMeters, plan.PlanningOriginXZ));
            return true;
        }
    }
}
