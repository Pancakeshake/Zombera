#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    internal static partial class CityPrefabResidentialLotBuilder
    {
        /// <summary>Reused piece buffer — fence placement is single-threaded and non-reentrant.</summary>
        private static readonly List<CityFencePiece> FencePieceScratch = new();

        /// <summary>Probe radius for the driveway/door-path gate cut; one cell is 0.5 m.</summary>
        private const float FenceCutProbeRadiusMeters = 0.15f;

        /// <summary>Piece length per resolved fence prefab (socket span, else renderer-bounds estimate).</summary>
        private static readonly Dictionary<GameObject, float> FencePieceLengthCache = new();

        private static GameObject ResolveResidentialFencePrefab(GameObject fencePrefab)
        {
            var resolvedFence = fencePrefab;
            if (resolvedFence == null)
            {
                resolvedFence = AssetDatabase.LoadAssetAtPath<GameObject>(FencePrefabPath);
                if (resolvedFence == null)
                    Debug.LogWarning("[CityPrefabResidentialLotBuilder] Fence prefab not found.");
            }

            var proxyFence = ResolveProxyFence(resolvedFence);
            return proxyFence != null ? proxyFence : resolvedFence;
        }

        private static int PlaceFencesForLot(
            LotPlacement lot, FenceChoice choice, Transform parent, Rect blockBounds,
            float floorVisualHeight, HashSet<string> placedEdges,
            IReadOnlyList<Vector2> outline, bool fenceAllEdges = false,
            StreetPlacementGrid placementGrid = null, ActiveTerrainHeightSampler ground = null)
        {
            var groundY = parent.position.y + floorVisualHeight + 0.01f;
            var pieces = FencePieceScratch;
            pieces.Clear();

            CityLotFencePlanner.PlanLot(pieces, BuildFenceLot(lot), BuildFenceStyle(choice), blockBounds, outline,
                fenceAllEdges, groundY, placedEdges, GateProbe(placementGrid),
                choice.Prefab == null ? null : StampFence(placementGrid)); // live never stamped a prefab-less run
            if (ground != null)
                CityLotFencePlanner.DropToGround(pieces, 0,
                    xz => ground.TrySample(xz, out var y) ? y : float.NaN, floorVisualHeight + 0.01f);
            return InstantiatePieces(pieces, choice, parent);
        }

        private static CityFenceLot BuildFenceLot(LotPlacement lot) => new()
        {
            Bounds = lot.Bounds,
            FrontFace = lot.FrontFace,
            IsResidentialFrontage = lot.IsResidentialFrontage,
            IsCurvedLot = lot.IsCurvedLot,
            IsCornerLot = lot.IsCornerLot,
            ClippedOutline = lot.ClippedOutline,
            FrontageEdge = lot.FrontageEdge
        };

        private static CityFenceStyle BuildFenceStyle(FenceChoice choice) => new()
        {
            PieceLength = ResolveFencePieceLength(choice.Prefab),
            StretchToFit = choice.StretchToFit,
            EdgeOpenings = choice.EdgeOpenings,
            OpeningWidth = choice.OpeningWidth,
            HasEndPost = choice.EndPost != null
        };

        private static Func<Vector2, bool> GateProbe(StreetPlacementGrid grid) =>
            grid == null ? null : point => FenceCutAt(grid, point);

        private static Action<Vector2, Vector2> StampFence(StreetPlacementGrid grid) =>
            grid == null
                ? null
                : (from, to) => grid.StampFlagsSegment(from, to, 0.1f, StreetGridFlags.Fence);

        private static int InstantiatePieces(List<CityFencePiece> pieces, FenceChoice choice, Transform parent)
        {
            var placed = 0;
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var rotation = Quaternion.Euler(0f, piece.YawDegrees, 0f);
                placed += piece.Role == CityFencePieceRole.Panel
                    ? InstantiatePiece(choice.Prefab, piece.Position, rotation, piece.ScaleX, choice, parent)
                    : PlaceRunEndPost(choice, parent, piece.Position, rotation);
            }

            return placed;
        }

        /// <summary>
        ///     Orientation for a piece standing on a run: the prefab's local +X along the run
        ///     direction, which is the contract the Blender kits are built to.
        /// </summary>
        /// <remarks>
        ///     Shared rather than inlined at each call site because the perimeter path also has to
        ///     orient a column that flanks an entrance opening, and a second copy of this rule
        ///     would be a second thing to keep in step with the kits.
        /// </remarks>
        private static Quaternion EdgeRotation(float x0, float z0, float x1, float z1)
        {
            var dir = new Vector3(x1 - x0, 0f, z1 - z0).normalized;
            return Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);
        }

        private static bool FenceCutAt(StreetPlacementGrid grid, Vector2 point) =>
            grid.AnyCircle(point, FenceCutProbeRadiusMeters, StreetLayer.Driveway,
                StreetGridFlags.DoorPath);

        /// <summary>
        ///     One placed module. <paramref name="xScale"/> is the piece's <em>target</em> X
        ///     scale, not a multiplier — the kit prefabs ship at scale 1.
        /// </summary>
        /// <remarks>
        ///     No per-piece undo: the parent Fences / DistrictLots container is registered once
        ///     per area, and undo of that container covers all fence children.
        /// </remarks>
        private static int InstantiatePiece(
            GameObject fencePrefab, Vector3 position, Quaternion quat, float xScale,
            FenceChoice choice, Transform parent)
        {
            if (fencePrefab == null) return 0;
            var instance = PrefabUtility.InstantiatePrefab(fencePrefab, parent) as GameObject;
            if (instance == null) return 0;

            instance.transform.SetPositionAndRotation(position, quat);
            if (!Mathf.Approximately(xScale, 1f))
            {
                var scale = instance.transform.localScale;
                scale.x = xScale;
                instance.transform.localScale = scale;
            }

            ApplyShade(instance, choice.Shade);
            return 1;
        }

        /// <summary>
        ///     Overrides slot 0 of every renderer on a placed piece with the area's shade.
        /// </summary>
        /// <remarks>
        ///     Slot 0 only, and deliberately: on the chain-link panel slot 1 is the alpha-cutout
        ///     infill plane, and painting that with an opaque Colorbond colour would turn the mesh
        ///     into a solid sheet. Slot 0 is the structural surface on every kit prefab.
        /// </remarks>
        private static void ApplyShade(GameObject instance, Material shade)
        {
            if (shade == null) return;

            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (var r = 0; r < renderers.Length; r++)
            {
                var shared = renderers[r].sharedMaterials;
                if (shared.Length == 0) continue;
                shared[0] = shade;
                renderers[r].sharedMaterials = shared;
            }
        }

        /// <summary>
        ///     Places the style's end post at the far end of the run, so a run never terminates
        ///     bare. Two runs meeting at a corner then land post-to-post rather than panel-to-panel.
        /// </summary>
        private static int PlaceRunEndPost(FenceChoice choice, Transform parent, Vector3 endPosition, Quaternion quat)
        {
            if (choice.EndPost == null) return 0;

            var post = PrefabUtility.InstantiatePrefab(choice.EndPost, parent) as GameObject;
            if (post == null) return 0;

            post.transform.SetPositionAndRotation(endPosition, quat);
            // The post takes the run's shade too, or a Colorbond run would terminate in a
            // galvanised-grey post and read as a different fence.
            ApplyShade(post, choice.Shade);
            return 1;
        }

        private static float ResolveFencePieceLength(GameObject fencePrefab)
        {
            if (fencePrefab == null) return 0f;

            if (FencePieceLengthCache.TryGetValue(fencePrefab, out var cached))
                return cached;

            var length = MeasureFenceSocketSpan(fencePrefab);
            if (length < 0.01f) length = EstimateFencePrefabLength(fencePrefab);
            if (length < 0.01f) length = 1f;

            FencePieceLengthCache[fencePrefab] = length;
            return length;
        }

        private static float MeasureFenceSocketSpan(GameObject prefab)
        {
            if (prefab == null) return 0f;

            var left = prefab.transform.Find("SnapSocket_Left");
            var right = prefab.transform.Find("SnapSocket_Right");
            if (left == null || right == null) return 0f;

            return Mathf.Abs(right.localPosition.x - left.localPosition.x);
        }

        private static GameObject ResolveProxyFence(GameObject original)
        {
            if (original == null) return null;

            var originalPath = AssetDatabase.GetAssetPath(original);
            if (string.IsNullOrEmpty(originalPath)) return null;

            var dir = System.IO.Path.GetDirectoryName(originalPath).Replace('\\', '/');
            var name = System.IO.Path.GetFileNameWithoutExtension(originalPath);
            var proxyPath = dir + "/Proxies/" + name + "_Proxy.prefab";

            return AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
        }

        private static float EstimateFencePrefabLength(GameObject prefab)
        {
            if (prefab == null) return 1f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return 1f;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return Mathf.Max(0.5f, bounds.size.x);
        }
    }
}
#endif
