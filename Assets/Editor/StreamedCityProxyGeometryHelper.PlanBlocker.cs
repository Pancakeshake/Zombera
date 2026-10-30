// Plan-based proxy blocker: when the proxy root carries a HouseIdentity with a baked plan, the ProxyShellBlocker
// is replaced by a "PlanEdges" child holding one bare BoxCollider per ground-storey plan edge. Solid/Window
// edges keep the whole cell blocked; a Door edge blocks only its two side walls so the 1.2 m opening stays
// walkable; Arch and open edges stay fully open. One collider per edge (rather than one merged mesh) is what lets
// the NavMesh host disable a single destroyed wall and re-bake. No mesh sub-asset is written any more; a legacy
// ProxyPlanBlockerMesh is removed from the proxy's mesh bundle when present.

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
        private const string PlanEdgesChildName = "PlanEdges";
        private const string PlanEdgeNamePrefix = "PlanEdge_";
        private const float PlanBlockerWallThickness = 0.2f;

        /// <summary>
        ///     True when the proxy has a plan and a PlanEdges blocker child was written. False means "no plan":
        ///     the caller must continue with the shell-mesh blocker.
        /// </summary>
        private bool TryEnsurePlanBlocker(GameObject proxyRoot)
        {
            RemoveExistingPlanEdges(proxyRoot.transform);

            var identity = proxyRoot.GetComponent<HouseIdentity>();
            var plan = identity != null && identity.Plan != null ? identity.Plan.Plan : null;
            if (plan == null) return false;

            RemoveLegacyPlanMesh(proxyRoot);

            var boxes = new List<HouseEdgeBox>();
            HouseWallEdges.BuildWallEdgeBoxes(plan, PlanBlockerWallThickness, plan.storeyHeight, boxes);
            KeepGroundStorey(boxes, plan);
            CreatePlanEdges(proxyRoot, boxes);
            return true;
        }

        /// <summary>
        ///     The old retrofit path rewrote one shared mesh sub-asset. Per-edge BoxColliders have no mesh to
        ///     rewrite, so this refuses clearly and the caller must re-bake the proxy (EnsureProxyShellBlocker).
        /// </summary>
        internal bool TryRebuildPlanBlockerInPlace(GameObject proxyRoot, out string failureReason)
        {
            failureReason = "plan blockers are per-edge BoxColliders under '" + PlanEdgesChildName +
                            "'; re-bake the proxy instead of rewriting a mesh";
            return false;
        }

        /// <summary>Storey 0 only: upper storeys get their own NavMeshData in P2, not this ground tile blocker.</summary>
        private static void KeepGroundStorey(List<HouseEdgeBox> boxes, HousePlanData plan)
        {
            if (plan.storeyCount <= 1) return;

            var limit = plan.StoreyBaseLocalY(1);
            for (var i = boxes.Count - 1; i >= 0; i--)
            {
                if (boxes[i].Box.center.y >= limit) boxes.RemoveAt(i);
            }
        }

        private static void CreatePlanEdges(GameObject proxyRoot, List<HouseEdgeBox> boxes)
        {
            var root = new GameObject(PlanEdgesChildName);
            root.transform.SetParent(proxyRoot.transform, false);
            root.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;

            for (var i = 0; i < boxes.Count; i++) CreatePlanEdge(root.transform, boxes[i]);
        }

        private static void CreatePlanEdge(Transform root, HouseEdgeBox box)
        {
            var child = new GameObject(PlanEdgeName(box));
            child.transform.SetParent(root, false);
            child.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;

            var collider = child.AddComponent<BoxCollider>();
            collider.center = box.Box.center;
            collider.size = box.Box.size;
            collider.isTrigger = false;
            collider.enabled = true;
        }

        private static string PlanEdgeName(HouseEdgeBox box)
        {
            var name = PlanEdgeNamePrefix + box.EdgeIndex;
            return box.Part == HouseWallEdges.WholeEdgePart ? name : name + "_" + box.Part;
        }

        /// <summary>Removes every stale PlanEdges child, not only the first, so a re-bake cannot stack blockers.</summary>
        private static void RemoveExistingPlanEdges(Transform proxyRoot)
        {
            for (var i = proxyRoot.childCount - 1; i >= 0; i--)
            {
                var child = proxyRoot.GetChild(i);
                if (child.name == PlanEdgesChildName) UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
        }

        /// <summary>Drops the merged plan mesh a previous bake added to the proxy's mesh bundle.</summary>
        private static void RemoveLegacyPlanMesh(GameObject proxyRoot)
        {
            var shellMesh = ResolveShellMesh(proxyRoot.transform);
            var bundlePath = shellMesh != null ? AssetDatabase.GetAssetPath(shellMesh) : null;
            if (!string.IsNullOrEmpty(bundlePath)) RemoveExistingPlanMesh(bundlePath);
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
    }
}
#endif
