// LargeKitImporter.Prefabs.cs
//
// Builds one prefab per staged part from the imported FBX, keeping the model's own
// child hierarchy (door leaves _Leaf / _LeafL / _LeafR keep their hinge origins).
// Nothing here flattens, reparents or bakes the leaves.
//
// The prefab root carries StructureHealth and BuildPiece, written through
// SerializedObject because those fields are private [SerializeField] and that is what
// persists reliably into a saved prefab. No collider and no snap point is added: the
// folder is grid-placed and Easy Build System owns collision.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    public static partial class LargeKitImporter
    {
        private static int BuildPrefabs(List<int> tiers,
            Dictionary<string, Material> materials, StringBuilder log)
        {
            var built = 0;
            foreach (var tier in tiers)
            {
                var tierBuilt = 0;
                foreach (var piece in Pieces)
                {
                    if (piece.Tier != tier) continue;

                    var modelPath = MeshDir + "/" + piece.Name + ".fbx";
                    var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                    if (model == null)
                    {
                        log.AppendLine("FAILED to load model " + modelPath);
                        continue;
                    }

                    if (BuildOne(piece, model, materials, log)) tierBuilt++;
                }

                log.AppendLine("tier" + tier + " prefabsBuilt=" + tierBuilt
                    + " of " + CountPieces(tier));
                built += tierBuilt;
            }

            return built;
        }

        private static bool BuildOne(Piece piece, GameObject model,
            Dictionary<string, Material> materials, StringBuilder log)
        {
            var root = new GameObject(piece.Name);
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.transform.SetParent(root.transform, false);

                var slots = ApplyMaterials(root, materials);
                if (slots == 0)
                {
                    log.AppendLine("  " + piece.Name + ": no material slots");
                    return false;
                }

                // ---------------------------------------------------------------
                // RE-ANCHOR TO THE AUTHORED PIVOT.
                //
                // This kit is base-centre (CONVENTIONS.md), not left-edge like the arch
                // kit. PivotX/BaseY are the authored local bounds for this row - 0 for
                // normal parts, and the declared non-zero value for the corner pieces,
                // coping, dock leveller and pitched roof - so this removes any FBX root
                // offset without moving the geometry out from under those pivots. X only;
                // the wall plane is authored centred on z and is left alone.
                if (!TryLocalBounds(root, out var preBounds))
                {
                    log.AppendLine("  " + piece.Name + ": no bounds, cannot re-anchor");
                    return false;
                }

                var shift = new Vector3(piece.PivotX - preBounds.center.x,
                    piece.BaseY - preBounds.min.y, 0f);
                instance.transform.localPosition += shift;
                log.AppendLine(string.Format(
                    "  {0,-28} re-anchored by ({1:F4}, {2:F4})", piece.Name,
                    shift.x, shift.y));

                AddStructureHealth(root, piece);
                AddBuildPiece(root, piece);

                var prefabPath = DestRoot + "/" + piece.Name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                // Measured AFTER re-anchoring. The piece must sit on its declared base
                // and be centred on its declared x, or placement will not line up.
                if (!TryLocalBounds(root, out var bounds))
                {
                    log.AppendLine("  " + piece.Name + " has no renderer bounds");
                    return false;
                }

                var centred = Mathf.Abs(bounds.center.x - piece.PivotX) < 1e-3f;
                var based = Mathf.Abs(bounds.min.y - piece.BaseY) < 1e-3f;
                log.AppendLine(string.Format(
                    "  {0,-28} size=({1:F4}, {2:F4}, {3:F4}) centreX={4:F4} "
                    + "baseY={5:F4} slots={6} wallType={7} hp={8:F0}",
                    piece.Name, bounds.size.x, bounds.size.y, bounds.size.z,
                    bounds.center.x, bounds.min.y, slots, piece.WallType, piece.Health));

                if (centred && based) return true;

                log.AppendLine(string.Format(
                    "  {0,-28} PIVOT CONTRACT VIOLATED: centreX={1:F4} (want {2:F4}), "
                    + "baseY={3:F4} (want {4:F4})", piece.Name, bounds.center.x,
                    piece.PivotX, bounds.min.y, piece.BaseY));
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>Local-space bounds of every renderer under <paramref name="root"/>.</summary>
        private static bool TryLocalBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            var any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var m = root.transform.worldToLocalMatrix * r.localToWorldMatrix;
                var b = r.localBounds;
                for (var i = 0; i < 8; i++)
                {
                    var corner = m.MultiplyPoint3x4(
                        b.center + Vector3.Scale(b.extents, Corner(i)));
                    if (!any)
                    {
                        bounds = new Bounds(corner, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(corner);
                    }
                }
            }

            return any;
        }

        private static Vector3 Corner(int i) => new(
            (i & 1) == 0 ? -1f : 1f,
            (i & 2) == 0 ? -1f : 1f,
            (i & 4) == 0 ? -1f : 1f);

        /// <summary>
        ///     Re-points every renderer slot at the shared M_LargeKit_* asset its
        ///     embedded material names. Returns the largest slot count Unity built, so
        ///     the job log shows whether the FBX slots survived.
        /// </summary>
        private static int ApplyMaterials(GameObject root,
            Dictionary<string, Material> materials)
        {
            var slots = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                slots = Mathf.Max(slots, ApplyToRenderer(renderer, materials));
            return slots;
        }

        private static int ApplyToRenderer(Renderer renderer,
            Dictionary<string, Material> materials)
        {
            var shared = renderer.sharedMaterials;
            for (var i = 0; i < shared.Length; i++)
            {
                var key = ResolveSlot(shared[i], i, renderer);
                if (!materials.TryGetValue(key, out var mat))
                    throw new InvalidOperationException(
                        "no shared material asset for " + key);
                shared[i] = mat;
            }

            renderer.sharedMaterials = shared;
            return shared.Length;
        }

        /// <summary>
        ///     Maps an embedded material name to one of the seven shared surfaces. A
        ///     name that does not match is an error, never a positional fallback: the
        ///     slot order differs per part, so guessing would paint the wrong surface.
        /// </summary>
        private static string ResolveSlot(Material embedded, int index,
            Renderer renderer)
        {
            var embeddedName = embedded != null ? embedded.name : string.Empty;
            foreach (var slot in Slots)
            {
                if (embeddedName.IndexOf(slot.Name, StringComparison.Ordinal) >= 0)
                    return slot.Name;
            }

            throw new InvalidOperationException(
                "unmapped material slot " + index + " on " + renderer.name
                + " (embedded name '" + embeddedName + "')");
        }

        /// <summary>
        ///     Gives the piece HP. <c>maxHealth</c> is private [SerializeField], so it is
        ///     set through SerializedObject - calling SetMaxHealth() would change the
        ///     in-memory value but is not the reliable way to persist it into a saved
        ///     prefab.
        /// </summary>
        private static void AddStructureHealth(GameObject root, Piece piece)
        {
            var health = root.AddComponent<StructureHealth>();

            var so = new SerializedObject(health);
            so.FindProperty("maxHealth").floatValue = piece.Health;
            so.FindProperty("initializeOnAwake").boolValue = true;
            so.FindProperty("destroyGameObjectOnDeath").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        ///     Adds the BuildPiece identity copied from the nearest shipped prefab.
        ///     Both fields are private [SerializeField], so they go through
        ///     SerializedObject for the same reason maxHealth does.
        ///
        ///     snapPoints is left empty on purpose: every piece in this folder has an
        ///     empty array, because the folder is grid-placed rather than socket-chained.
        /// </summary>
        private static void AddBuildPiece(GameObject root, Piece piece)
        {
            var build = root.AddComponent<BuildPiece>();

            var so = new SerializedObject(build);
            so.FindProperty("category").intValue = (int)piece.Category;
            so.FindProperty("wallType").intValue = (int)piece.WallType;
            so.FindProperty("structureHealth").objectReferenceValue =
                root.GetComponent<StructureHealth>();
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
