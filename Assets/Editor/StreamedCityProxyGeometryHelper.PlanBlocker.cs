// Plan-based proxy blocker: when the proxy root carries a HouseIdentity with a baked plan, the ProxyShellBlocker
// MeshCollider is built from the plan's ground-storey wall edges as thin boxes (doors, arches and open edges left
// out) instead of from the shell render mesh. Same child name, layer and component as the shell blocker, and the
// mesh is added to the existing _ProxyMeshes.asset bundle so the prefab has no loose mesh reference.

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    internal sealed partial class StreamedCityProxyGeometryHelper
    {
        private const string PlanBlockerMeshName = "ProxyPlanBlockerMesh";
        private const float PlanBlockerWallThickness = 0.2f;

        /// <summary>
        ///     True when a plan-based blocker was written. False means "no plan / no mesh bundle", and the caller must
        ///     continue with the shell-mesh blocker; a plan that builds no boxes also reports false.
        /// </summary>
        private bool TryEnsurePlanBlocker(GameObject proxyRoot)
        {
            var identity = proxyRoot.GetComponent<HouseIdentity>();
            var plan = identity != null && identity.Plan != null ? identity.Plan.Plan : null;
            if (plan == null) return false;

            var shellMesh = ResolveShellMesh(proxyRoot.transform);
            var bundlePath = shellMesh != null ? AssetDatabase.GetAssetPath(shellMesh) : null;
            if (string.IsNullOrEmpty(bundlePath)) return false;

            var mesh = BuildPlanBlockerMesh(plan, bundlePath);
            if (mesh == null) return false;

            CreateBlocker(proxyRoot, mesh);
            return true;
        }

        /// <summary>Ground-storey wall boxes -> one closed mesh, added to the proxy's mesh bundle.</summary>
        private static Mesh BuildPlanBlockerMesh(HousePlanData plan, string bundlePath)
        {
            var boxes = new List<HouseBox>();
            HouseProxyBlocker.BuildWallBoxes(plan, PlanBlockerWallThickness, plan.storeyHeight, boxes);
            KeepGroundStorey(boxes, plan);

            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            HouseBlockerMeshBuilder.Build(boxes, vertices, triangles);
            if (vertices.Count == 0) return null;

            var mesh = new Mesh { name = PlanBlockerMeshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            RemoveExistingPlanMesh(bundlePath);
            AssetDatabase.AddObjectToAsset(mesh, bundlePath);
            AssetDatabase.ImportAsset(bundlePath, ImportAssetOptions.ForceUpdate);
            return mesh;
        }

        /// <summary>Storey 0 only: upper storeys get their own NavMeshData in P2, not this ground tile blocker.</summary>
        private static void KeepGroundStorey(List<HouseBox> boxes, HousePlanData plan)
        {
            if (plan.storeyCount <= 1) return;

            var limit = plan.StoreyBaseLocalY(1);
            for (var i = boxes.Count - 1; i >= 0; i--)
            {
                if (boxes[i].center.y >= limit) boxes.RemoveAt(i);
            }
        }

        private static void RemoveExistingPlanMesh(string bundlePath)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(bundlePath);
            for (var i = 0; i < assets.Length; i++)
            {
                if (assets[i] is not Mesh || assets[i].name != PlanBlockerMeshName) continue;
                UnityEngine.Object.DestroyImmediate(assets[i], true);
                return;
            }
        }

        private static void CreateBlocker(GameObject proxyRoot, Mesh mesh)
        {
            var blocker = new GameObject(ShellBlockerChildName);
            blocker.transform.SetParent(proxyRoot.transform, false);
            blocker.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;

            var collider = blocker.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.convex = false;
            collider.isTrigger = false;
            collider.enabled = true;
        }
    }
}
#endif
