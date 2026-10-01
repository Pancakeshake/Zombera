#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     How far is the walkable ground nearest a building's centre from that centre? The answer separates a
    ///     house a unit can walk into from one that is sealed, and it needs no world session to obtain.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY IT IS WORTH MEASURING. Buildings are proxy clones whose only collider is one box over the whole
    ///         footprint, and the source building prefabs carry no colliders at all - so nothing about a house is in
    ///         the NavMesh and units walk through walls. Adding the shell to the NavMesh blocker layer is the
    ///         candidate fix, and whether it keeps houses ENTERABLE depends on whether the shell geometry has a
    ///         doorway. Baking a shell alone cannot answer that (walls are vertical, so Recast has no walkable
    ///         surface to produce), and a ray test against a placed proxy is confounded by the box that wraps it.
    ///     </para>
    ///     <para>
    ///         SO IT BAKES THE BUILDING'S OWN MESHES AND ASKS THE ENGINE. Recast builds a walkable surface from the
    ///         floors; if the shell around them is closed, that surface is an island and the nearest walkable ground
    ///         to a point in the middle of the house is the street outside it, several metres away. If there is a
    ///         doorway, it is inside. The distance is the number; the threshold only has to separate "at my feet"
    ///         from "past the wall".
    ///     </para>
    /// </remarks>
    public sealed class BuildingProxyDoorwayTests
    {
        private const string ProxyFolder = "Assets/02_Shared/Proxies/Buildings_Complete";

        /// <summary>Bake volume around a proxy. Small on purpose: this measures the building, not the world.</summary>
        private static readonly Bounds BakeBounds = new(new Vector3(0f, 12f, 0f), new Vector3(140f, 60f, 140f));

        /// <summary>A sample within this of the centre counts as "walkable ground inside the building". The nearest
        /// real floor is at the centre; the nearest street outside is at least half a footprint away (~7 m).</summary>
        private const float InsideToleranceMeters = 2.5f;

        [Test]
        public void EveryProxy_WalkableGroundNearestItsCentre_IsEitherInsideOrOutsideTheFootprint()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { ProxyFolder });
            if (guids.Length == 0)
                Assert.Ignore("no proxy prefabs under '" + ProxyFolder + "' - nothing to measure");

            var tested = 0;
            var enterable = 0;
            var sealedBuildings = 0;
            var skipped = new List<string>();
            var lines = new List<string>();

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                if (!TryBakeAndMeasure(prefab, out var centre, out var nearestWalkable, out var reason))
                {
                    skipped.Add(System.IO.Path.GetFileNameWithoutExtension(path) + " (" + reason + ")");
                    continue;
                }

                tested++;
                var offset = Vector2.Distance(new Vector2(centre.x, centre.z),
                    new Vector2(nearestWalkable.x, nearestWalkable.z));
                if (offset <= InsideToleranceMeters) enterable++;
                else sealedBuildings++;

                if (lines.Count < 12)
                {
                    lines.Add("  " + System.IO.Path.GetFileNameWithoutExtension(path)
                              + " nearestWalkableToCentre=" + offset.ToString("F2") + "m"
                              + (offset <= InsideToleranceMeters ? "  <- ENTERABLE" : "  <- sealed"));
                }
            }

            for (var i = 0; i < lines.Count; i++) Debug.Log("[BuildingProxyDoorway] " + lines[i]);

            Debug.Log("[BuildingProxyDoorway] tested=" + tested + " enterable=" + enterable
                      + " sealed=" + sealedBuildings
                      + (skipped.Count > 0 ? " skipped=" + skipped.Count + ": " + string.Join("; ", skipped) : string.Empty));

            if (tested == 0)
                Assert.Ignore("no proxy prefab could be baked; reasons: " + string.Join("; ", skipped));
        }

        /// <summary>
        ///     Bakes one proxy's meshes and reports the building centre and the walkable point nearest it.
        /// </summary>
        private static bool TryBakeAndMeasure(
            GameObject prefab, out Vector3 centre, out Vector3 nearestWalkable, out string reason)
        {
            centre = Vector3.zero;
            nearestWalkable = Vector3.zero;
            reason = string.Empty;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                reason = "no renderers";
                return false;
            }

            var bounds = renderers[0].bounds;
            for (var r = 1; r < renderers.Length; r++) bounds.Encapsulate(renderers[r].bounds);

            var sources = new List<NavMeshBuildSource>();
            for (var r = 0; r < renderers.Length; r++)
            {
                var filter = renderers[r].GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;

                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Mesh,
                    sourceObject = filter.sharedMesh,
                    transform = renderers[r].transform.localToWorldMatrix,
                    area = 0
                });
            }

            if (sources.Count == 0)
            {
                reason = "no meshes on its renderers";
                return false;
            }

            NavMesh.RemoveAllNavMeshData();

            var data = NavMeshBuilder.BuildNavMeshData(
                NavMesh.GetSettingsByID(0), sources, BakeBounds, Vector3.zero, Quaternion.identity);
            if (data == null)
            {
                reason = "BuildNavMeshData returned null";
                return false;
            }

            NavMesh.AddNavMeshData(data);

            centre = new Vector3(bounds.center.x, bounds.min.y + 1.0f, bounds.center.z);
            var filter2 = new NavMeshQueryFilter { areaMask = NavMesh.AllAreas, agentTypeID = 0 };
            if (!NavMesh.SamplePosition(centre, out var hit, 60f, filter2))
            {
                reason = "no walkable ground within 60m of the centre";
                return false;
            }

            nearestWalkable = hit.position;
            return true;
        }

        [TearDown]
        public void TearDown() => NavMesh.RemoveAllNavMeshData();
    }
}
