#if UNITY_EDITOR
// LandscapingL3Probe.Ground.cs
// ONE place for terrain-height world conversion. Terrain.SampleHeight returns the height RELATIVE to the
// terrain object and EXCLUDES terrain.transform.position.y; the live tiles sit at y = -200, so a world-space
// comparison that omits the base is wrong by exactly 200 m (r3: collider 29.60 vs expected 229.60).
//
// TerrainTileSurface.ReadHeights (Assets/01_Game/02_World/Landscaping/TerrainTileSurface.cs:64,71) adds
// baseY, so LandscapeBaseline.heights is WORLD metres. Every expected/ground value compared with it must be
// world too - hence this helper, used for each SampleHeight call site that needs a world Y.
//
// WorldY(terrainY, relativeHeight) is pure arithmetic so the conversion can be unit-tested without a Terrain.

using UnityEngine;
using Zombera.Landscaping;

namespace Zombera.Editor.Landscaping
{
    internal static class TerrainWorldGround
    {
        /// <summary>Terrain base Y + terrain-relative sampled height. Pure; no Unity state.</summary>
        public static float WorldY(float terrainY, float relativeHeight) =>
            LandscapeL3Verdicts.WorldY(terrainY, relativeHeight);

        /// <summary>World-space ground Y at a world XZ, for the given tile terrain.</summary>
        public static float WorldY(Terrain terrain, float worldX, float worldZ) =>
            WorldY(terrain.transform.position.y, terrain.SampleHeight(new Vector3(worldX, 0f, worldZ)));
    }
}
#endif
