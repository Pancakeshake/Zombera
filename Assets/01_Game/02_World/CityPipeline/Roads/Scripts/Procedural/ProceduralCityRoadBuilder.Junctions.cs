using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class ProceduralCityRoadBuilder
    {
        // ──────────────────────────────────────────────
        //  Junction paving
        // ──────────────────────────────────────────────
        //
        // Split out of ProceduralCityRoadBuilder.Asphalt.cs. A junction is not an asphalt strip: it is a
        // filled polygon that has to agree with the strips it joins, both in material and in the
        // road-relative channel the shader reads. Keeping that reasoning next to the strip sweep made both
        // harder to follow, and the file had gone over its length budget.

        private static void EmitJunctionFills(
            Transform networkRoot,
            IReadOnlyList<RoadPolyline> roads,
            ProceduralCityRoadBuildOptions options,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight)
        {
            var plan = options.JunctionPlan;
            if (plan == null || plan.Fills.Count == 0)
                return;

            var asphaltRoot = EnsureChildFolder(networkRoot, ProceduralRoadNetworkNames.Asphalt);

            // MUST match the strips' tile, not the footpath tile. Both are world-anchored, so the sheet
            // stays aligned, but a different divisor changes the texture FREQUENCY and puts a visible
            // density step at every junction rim. The strips use roadUvWorldUnitsPerTile (4 m default)
            // while this used footpathUvWorldUnitsPerTile (2 m) - a 2x jump at the boundary.
            var tile = Mathf.Max(0.25f, settings.roadUvWorldUnitsPerTile);
            var lift = Mathf.Max(0f, settings.roadSurfaceLiftMeters);
            var draws = ProceduralRoadNetworkNames.Junctions;

            // ONE MESH PER MATERIAL, not one per fill and not one for everything.
            //
            // Not one for everything: a junction does not join roads of a single class, and paving it with a
            // fixed material is what made it read as a grey patch against the local streets. Each fill
            // therefore resolves the material of the widest arm it joins.
            //
            // Not one per fill either: that turned 26 junctions into 26 renderers where there used to be 1.
            // Grouping by material keeps the count at the number of road classes present while letting each
            // family wear its own sheet, and it is what the accumulator's draw key is for.
            var byMaterial = new List<KeyValuePair<Material, List<RoadJunctionFill>>>();
            var fallbacks = 0;

            for (var f = 0; f < plan.Fills.Count; f++)
            {
                var fill = plan.Fills[f];
                var material = ResolveAsphaltMaterial(fill.DominantRoadClass, settings, roads);
                if (material == null)
                {
                    fallbacks++;
                    continue;
                }

                GetOrAddFamily(byMaterial, material).Add(fill);
            }

            var placed = 0;
            for (var g = 0; g < byMaterial.Count; g++)
            {
                var material = byMaterial[g].Key;
                var fills = byMaterial[g].Value;

                var verts = new List<Vector3>(fills.Count * 24);
                var uvs = new List<Vector2>(fills.Count * 24);
                var uv1 = new List<Vector3>(fills.Count * 24);
                var tris = new List<int>(fills.Count * 48);

                for (var i = 0; i < fills.Count; i++)
                {
                    // The fill is FLAT at one height. Sampling per vertex would let a junction twist across
                    // its own surface, and the point of the fill is to be coplanar with the arms it joins -
                    // which are flat too, because the strip sweep clamps every vertex against the ground.
                    var y = resolveHeight(fills[i].CentreXZ) + lift;
                    fills[i].Triangulate(verts, uvs, uv1, tris, y, tile);
                }

                var mesh = new Mesh { name = "Junctions_" + material.name };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetUVs(1, uv1);
                mesh.SetTriangles(tris, 0, true);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                if (options.Accumulator != null)
                {
                    options.Accumulator.AppendMesh(draws, material, mesh);
                    placed += fills.Count;
                    continue;
                }

                var go = new GameObject(mesh.name);
                go.transform.SetParent(asphaltRoot, false);
                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mf.sharedMesh = mesh;
                mr.sharedMaterial = material;
                placed += fills.Count;
            }

            Debug.Log(
                "[ProceduralCityRoadBuilder] Junction fills=" + placed +
                " solved=" + plan.SolvedJunctions +
                " materials=" + byMaterial.Count +
                " unresolved=" + fallbacks +
                " unattributedArms=" + plan.UnattributedArms + ".",
                networkRoot);
        }

        /// <summary>The material family list entry for this material, created on first use.</summary>
        private static List<RoadJunctionFill> GetOrAddFamily(
            List<KeyValuePair<Material, List<RoadJunctionFill>>> families,
            Material material)
        {
            for (var i = 0; i < families.Count; i++)
            {
                if (families[i].Key == material)
                    return families[i].Value;
            }

            var created = new List<RoadJunctionFill>(8);
            families.Add(new KeyValuePair<Material, List<RoadJunctionFill>>(material, created));
            return created;
        }

        /// <summary>
        ///     The asphalt material a junction of this class should be paved with: the same one its widest
        ///     arm's class uses, so the fill is the same sheet, the same base map, the same ARM map and the
        ///     same smoothness as the road running into it.
        /// </summary>
        /// <remarks>
        ///     <c>settings.junctionMaterial</c> stays the explicit override: when it is set, every junction
        ///     uses it, which is what an author asking for a distinct junction surface wants. Left unset -
        ///     the shipping default - each junction follows its own road class instead.
        /// </remarks>
        private static Material ResolveAsphaltMaterial(
            RoadClass roadClass,
            RoadNetworkSettings settings,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (settings != null && settings.junctionMaterial != null)
                return settings.junctionMaterial;

            for (var i = 0; i < roads.Count; i++)
            {
                if (roads[i] != null && roads[i].roadClass == roadClass)
                    return ResolveAsphaltMaterial(roads[i], settings);
            }

            return roads.Count > 0 ? ResolveAsphaltMaterial(roads[0], settings) : null;
        }
    }
}
