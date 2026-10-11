#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Stamps the main ground door's outward yaw offset onto the prefab root
        ///     (<see cref="BuildingDoorAnchor"/>) so placement faces the correct wall
        ///     toward the road without guessing which StairSocket is the front door.
        ///     Mapping matches <see cref="CityBuildingRoadFacingUtility.GetDoorYawOffset"/>:
        ///     +Z=0, -Z=180, +X=270, -X=90.
        ///     NOTE: perimeter wall segments face INWARD (their forward points into the
        ///     house, matching exterior-stair placement), so the door's outward
        ///     direction is <c>Rotation * back</c>, not forward.
        /// </summary>
        private static void StampMainDoorAnchor(GameObject root, GenerationPlan plan)
        {
            if (root == null || plan == null)
                return;

            var doorForward = Vector3.zero;
            var found = false;

            for (var l = 0; l < plan.PerimeterWallPlans.Count && !found; l++)
            {
                var levelPlan = plan.PerimeterWallPlans[l];
                if (levelPlan.Level != 0)
                    continue;

                for (var s = 0; s < levelPlan.Segments.Count; s++)
                {
                    var seg = levelPlan.Segments[s];
                    if (!seg.IsDoor)
                        continue;

                    // Wall segments face inward; the door's outward direction is backward.
                    doorForward = seg.Segment.Rotation * Vector3.back;
                    found = true;
                    break;
                }
            }

            var anchor = root.GetComponent<BuildingDoorAnchor>();
            if (anchor == null)
                anchor = root.AddComponent<BuildingDoorAnchor>();

            if (!found)
            {
                anchor.hasDoor = false;
                return;
            }

            doorForward.y = 0f;
            if (doorForward.sqrMagnitude < 0.0001f)
            {
                anchor.hasDoor = false;
                return;
            }

            doorForward.Normalize();
            var yaw = Mathf.Atan2(doorForward.x, doorForward.z) * Mathf.Rad2Deg;
            var offset = ((-Mathf.Round(yaw / 90f) * 90f) % 360f + 360f) % 360f;

            anchor.hasDoor = true;
            anchor.doorYawOffset = offset;
        }

        private static void ApplyDoorAdapter(GameObject doorGo, GenerationContext context, bool isExterior)
        {
            // 1. Scale first so bounds reflect final mesh size
            var kit = context?.Settings?.KitConfig;
            var doorScale = kit != null ? kit.doorScale : (context?.Settings?.DoorScale ?? Vector3.one);
            if (doorScale != Vector3.one)
                doorGo.transform.localScale = doorScale;

            // 2. Measure scaled bounds and adjust Y so the mesh bottom aligns with the doorframe
            var renderers = doorGo.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var combinedBounds = renderers[0].bounds;
                for (var i = 1; i < renderers.Length; i++)
                    combinedBounds.Encapsulate(renderers[i].bounds);

                // Distance from pivot to bottom of scaled mesh (negative if bottom is below pivot)
                var bottomOffset = combinedBounds.min.y - doorGo.transform.position.y;
                if (Mathf.Abs(bottomOffset) > 0.001f)
                    doorGo.transform.localPosition -= new Vector3(0f, bottomOffset, 0f);

            // All doors need an additional 0.1 Y lift to sit correctly in the frame
            doorGo.transform.localPosition += new Vector3(0f, 0.1f, 0f);
            }

            // 3. Flip rotation 180°: third-party doors often face the opposite direction
            doorGo.transform.localRotation *= Quaternion.Euler(0f, 180f, 0f);

            // 4. Assign FreeWoodDoorPack materials so doors don't take wall materials.
            // Exterior doors each get one random material; all interior doors share one pick.
            ApplyRandomDoorMaterials(doorGo, context, isExterior);

            // 5. Fix the sibling door frame renderer so it gets wall materials
            ApplyDoorFrameMaterials(doorGo, context);

            // 6. Own the door: strip the third-party leaf component and install the first-party
            //    controller, health, and NavMesh carve node.
            _ = WireFirstPartyDoor(doorGo, doorGo.transform.root);
        }

        // ── Retrofit entry points ────────────────────────────────────────────
        //
        // These exist so the retrofit pass over already-generated buildings calls the SAME stamp the
        // generator does. Two implementations of "what a wired door looks like" would drift, and the city
        // would end up containing both flavours — one of them subtly wrong.

        /// <summary>
        ///     Stamps the first-party door stack onto an existing door root. Idempotent.
        ///     Exposed for <see cref="ModularBuildingWiringJob" />.
        /// </summary>
        internal static bool WireFirstPartyDoorForRetrofit(GameObject doorRoot, Transform buildingRoot) =>
            WireFirstPartyDoor(doorRoot, buildingRoot);

        // ── First-party door wiring ──────────────────────────────────────────
        //
        // WHY THIS EXISTS. The generator used to instantiate a Free Wood Door Pack leaf and stop there,
        // which left every generated door with a third-party DoorScript.Door and nothing else: no
        // DoorController (so DoorInteractor had to reach it through the reflection-based
        // ThirdPartyDoorBridge), no DoorHealth (so zombie door-breaking could not target it — DoorHealth.IsValid
        // requires a DoorController), and no DoorBlocker (so opening a door changed no NavMesh at all).
        //
        // The leaf is a nested prefab instance, so removing the third-party component here is recorded as a
        // component-removal override on the BUILDING prefab — the source Door_*.prefab in the pack is never
        // modified and any other user of that pack is unaffected.

        /// <summary>
        ///     Full type name of the third-party door leaf component this replaces. Matched BY NAME so
        ///     <c>Zombera.Editor</c> needs no reference to <c>FreeWoodDoorPack</c> — the same reason
        ///     <c>RuntimePlacedStructureFixer</c> resolves Easy Build types by string.
        /// </summary>
        private const string ThirdPartyDoorTypeName = "DoorScript.Door";

        private const string DoorBlockerNodeName = "DoorBlockerNode";

        /// <summary>Extra metres added to the carve box on every axis so the hole is not knife-edge tight.</summary>
        private const float DoorBlockerPadding = 0.05f;

        /// <summary>
        ///     Installs the first-party door stack on one leaf. Idempotent: an already-wired door is returned
        ///     untouched, because generation — and the retrofit pass over existing prefabs — is re-runnable.
        ///     Returns false when the prefab carries no door leaf at all (the kit <c>Doorway.prefab</c> case),
        ///     which is legitimate: a bare opening is not a door.
        /// </summary>
        /// <param name="buildingRoot">
        ///     The building the door belongs to, used to work out which way is out. Passed in rather than
        ///     derived, so this works both while the generator builds a live hierarchy and while a prefab is
        ///     open in a prefab stage.
        /// </param>
        private static bool WireFirstPartyDoor(GameObject doorRoot, Transform buildingRoot)
        {
            if (doorRoot == null)
                return false;

            if (doorRoot.GetComponent<DoorHealth>() != null)
                return true;

            var leaf = FindOrCreateDoorLeaf(doorRoot);
            if (leaf == null)
                return false;

            var controller = EnsureDoorController(leaf);
            if (controller == null)
                return false;

            var blockerNode = EnsureDoorBlockerNode(doorRoot);
            var obstacle = EnsureCarvingObstacle(blockerNode, doorRoot);

            WireDoorHealth(doorRoot, controller, obstacle);
            WireDoorBlocker(doorRoot, controller, obstacle);
            ApplyOutwardSwing(controller, doorRoot, buildingRoot);
            return true;
        }

        /// <summary>
        ///     The swinging panel: the component host's own transform when it already carries the third-party
        ///     door, otherwise that door's parent (the pack nests <c>Door</c> under the leaf the generator
        ///     instanced).
        /// </summary>
        private static Transform FindOrCreateDoorLeaf(GameObject doorRoot)
        {
            var thirdParty = FindThirdPartyDoorLeaf(doorRoot.transform);
            if (thirdParty == null)
                return null;

            var leaf = thirdParty.transform;
            RemoveThirdPartyDoor(leaf);
            return leaf;
        }

        private static Component FindThirdPartyDoorLeaf(Transform root)
        {
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                if (component.GetType().FullName == ThirdPartyDoorTypeName)
                    return component;
            }

            return null;
        }

        /// <summary>
        ///     Removes the third-party leaf component and the <c>AudioSource</c> its
        ///     <c>[RequireComponent]</c> forced onto the leaf. Both live on the instanced nested prefab, so
        ///     this becomes an override on the building prefab rather than an edit to the source pack.
        /// </summary>
        private static void RemoveThirdPartyDoor(Transform leaf)
        {
            var components = leaf.GetComponents<Component>();
            var before = new StringBuilder();
            foreach (var c in components)
                before.Append(c == null ? "<missing>" : c.GetType().Name).Append(',');

            var removed = false;

            foreach (var component in components)
            {
                if (component == null) continue;

                var typeName = component.GetType().FullName;
                if (typeName != ThirdPartyDoorTypeName && component is not AudioSource)
                    continue;

                UnityEngine.Object.DestroyImmediate(component);
                removed = true;
            }

            var after = new StringBuilder();
            foreach (var c in leaf.GetComponents<Component>())
                after.Append(c == null ? "<missing>" : c.GetType().Name).Append(',');

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Strip on leaf '{leaf.name}': " +
                      $"components before=[{before}] after=[{after}] removed={removed}");
        }

        private static DoorController EnsureDoorController(Transform leaf)
        {
            var controller = leaf.GetComponent<DoorController>();
            if (controller != null)
                return controller;

            return leaf.gameObject.AddComponent<DoorController>();
        }

        /// <summary>
        ///     A non-rotating child of the door WALL, never of the leaf: a NavMeshObstacle that rotates as the
        ///     door swings carves a moving hole and thrashes the NavMesh.
        /// </summary>
        private static GameObject EnsureDoorBlockerNode(GameObject doorRoot)
        {
            var existing = doorRoot.transform.Find(DoorBlockerNodeName);
            if (existing != null)
                return existing.gameObject;

            var node = new GameObject(DoorBlockerNodeName);
            node.transform.SetParent(doorRoot.transform, false);
            return node;
        }

        private static NavMeshObstacle EnsureCarvingObstacle(GameObject blockerNode, GameObject doorRoot)
        {
            if (blockerNode == null)
                return null;

            var obstacle = blockerNode.GetComponent<NavMeshObstacle>();
            if (obstacle == null)
                obstacle = blockerNode.AddComponent<NavMeshObstacle>();

            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
            obstacle.enabled = true;

            SizeObstacleToLeaf(obstacle, doorRoot);
            return obstacle;
        }

        /// <summary>
        ///     Sizes the carve box from the door leaf's renderer bounds, measured in the WALL's local frame.
        ///     The blocker node is a child of the wall, so those numbers are exactly what its box needs —
        ///     and the wall's own scale (<c>DoorScale</c> is 0.90, 0.88, 1.0) is already baked into them.
        /// </summary>
        private static void SizeObstacleToLeaf(NavMeshObstacle obstacle, GameObject doorRoot)
        {
            var renderers = doorRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return;

            var world = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                world.Encapsulate(renderers[i].bounds);

            var min = doorRoot.transform.InverseTransformPoint(world.min);
            var max = doorRoot.transform.InverseTransformPoint(world.max);
            var center = (min + max) * 0.5f;
            var size = new Vector3(
                Mathf.Abs(max.x - min.x),
                Mathf.Abs(max.y - min.y),
                Mathf.Abs(max.z - min.z));

            if (size.y < 0.1f)
                size.y = 2f;

            obstacle.center = center;
            obstacle.size = new Vector3(
                Mathf.Max(0.1f, size.x + DoorBlockerPadding),
                Mathf.Max(0.1f, size.y + DoorBlockerPadding),
                Mathf.Max(0.1f, size.z + DoorBlockerPadding));
        }

        private static void WireDoorHealth(GameObject doorRoot, DoorController controller, NavMeshObstacle obstacle)
        {
            var health = doorRoot.GetComponent<DoorHealth>();
            if (health == null)
                health = doorRoot.AddComponent<DoorHealth>();

            ApplyDoorReferences(new SerializedObject(health), controller, obstacle);
        }

        private static void WireDoorBlocker(GameObject doorRoot, DoorController controller, NavMeshObstacle obstacle)
        {
            var blocker = doorRoot.GetComponent<DoorBlocker>();
            if (blocker == null)
                blocker = doorRoot.AddComponent<DoorBlocker>();

            ApplyDoorReferences(new SerializedObject(blocker), controller, obstacle);
        }

        /// <summary>
        ///     Assigns the leaf and obstacle onto a door component and saves it.
        ///     Written with an explicit null test: <c>FindProperty(...)?.objectReferenceValue = x</c> does not
        ///     compile, because the result of <c>?.</c> is not an assignable variable (CS0131).
        /// </summary>
        private static void ApplyDoorReferences(SerializedObject so, DoorController controller, NavMeshObstacle obstacle)
        {
            var leafProperty = so.FindProperty("doorLeaf");
            if (leafProperty != null)
                leafProperty.objectReferenceValue = controller;

            if (obstacle != null)
            {
                var obstacleProperty = so.FindProperty("obstacle");
                if (obstacleProperty != null)
                    obstacleProperty.objectReferenceValue = obstacle;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        ///     Picks the swing direction so the leaf opens away from its own wall instead of through it.
        ///     <para>
        ///     The leaf occupies +X in the wall's local frame, so rotating it +90° about local Y sweeps it
        ///     toward local -Z and -90° toward +Z. The outward side is the wall-local direction from the
        ///     building centre to the door, so the sign is whichever of those two points at it. Expected
        ///     result for this kit: an exterior door on the east wall reports outward -Z in wall space.
        ///     </para>
        ///     Left at the default sign when the door sits at the building centre (an interior door with no
        ///     outward side), rather than guessing from a degenerate vector.
        /// </summary>
        private static void ApplyOutwardSwing(DoorController controller, GameObject doorRoot, Transform buildingRoot)
        {
            var wall = doorRoot.transform;

            // The building root is passed explicitly rather than read from transform.root: a prefab opened
            // with LoadPrefabContents has its nested instances loaded as SCENE objects, so every child's
            // root is the nested instance root, not the building — and the outward direction would then be
            // measured from the wrong origin, flipping the swing sign.
            var root = buildingRoot != null ? buildingRoot : wall.root;
            if (root == null) return;

            var outward = wall.position - root.position;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.001f)
                return;

            var outwardLocal = wall.InverseTransformDirection(outward.normalized);
            outwardLocal.y = 0f;
            if (outwardLocal.sqrMagnitude < 0.001f)
                return;

            // Direction the leaf sweeps toward when it opens, in wall-local space:
            // +90° about Y takes local right to local back.
            var opensToward = Vector3.Cross(Vector3.up, Vector3.right);
            var sign = Vector3.Dot(opensToward, outwardLocal) >= 0f ? 1 : -1;
            controller.SetSwingSign(sign);
        }

        /// <summary>
        ///     Load the wall materials directly from the kit Wall prefab and apply them
        ///     to the SM_Doorway renderer on a door frame GameObject.
        /// </summary>
        private static void SetFrameMaterials(GameObject frameGo, GenerationContext context)
        {
            if (frameGo == null || context == null) return;

            var r = frameGo.GetComponentInChildren<Renderer>(true);
            if (r == null) return;

            // Use the kit's actual wall prefab, or fall back to hardcoded path.
            var wallPrefab = context.Prefabs?.Wall;
            if (wallPrefab == null)
            {
                wallPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/Wall.prefab");
            }

            if (wallPrefab == null) return;

            var wallR = wallPrefab.GetComponentInChildren<Renderer>(true);
            if (wallR == null || wallR.sharedMaterials == null || wallR.sharedMaterials.Length == 0) return;

            r.sharedMaterials = wallR.sharedMaterials;
            UnityEditor.EditorUtility.SetDirty(r);
        }

        private static void ApplyDoorFrameMaterials(GameObject doorGo, GenerationContext context)
        {
            var parent = doorGo.transform.parent;
            if (parent == null) return;

            // Find sibling door frame — named with "DoorFrame" instead of "_Door_"
            Transform frameT = null;
            for (var i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i);
                if (c.name.IndexOf("DoorFrame", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    frameT = c;
                    break;
                }
            }
            if (frameT == null || frameT.gameObject == null) return;
            SetFrameMaterials(frameT.gameObject, context);
        }

        private const string FreeWoodDoorMaterialsRoot = "Assets/03_ThirdParty/Free Wood Door Pack/Materials";

        private static void ApplyRandomDoorMaterials(GameObject doorGo, GenerationContext context, bool isExterior)
        {
            var materialPaths = CollectDoorMaterialPaths();
            if (materialPaths.Count == 0)
                return;

            var mat = ResolveDoorMaterial(materialPaths, context, isExterior);
            if (mat == null)
                return;

            ApplyMaterialToAllRenderers(doorGo, mat);
        }

        private static List<string> CollectDoorMaterialPaths()
        {
            var materialPaths = new List<string>();
            if (!System.IO.Directory.Exists(FreeWoodDoorMaterialsRoot))
                return materialPaths;

            foreach (var dir in System.IO.Directory.GetDirectories(FreeWoodDoorMaterialsRoot))
            {
                foreach (var file in System.IO.Directory.GetFiles(dir, "*.mat"))
                {
                    var dirName = System.IO.Path.GetFileName(dir);
                    if (dirName.IndexOf("Knob", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    materialPaths.Add(file);
                }
            }

            return materialPaths;
        }

        private static Material ResolveDoorMaterial(List<string> materialPaths, GenerationContext context, bool isExterior)
        {
            if (isExterior)
            {
                var pick = materialPaths[UnityEngine.Random.Range(0, materialPaths.Count)];
                return UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(pick);
            }

            if (context.CachedInteriorDoorMaterial == null)
            {
                var pick = materialPaths[UnityEngine.Random.Range(0, materialPaths.Count)];
                context.CachedInteriorDoorMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(pick);
            }
            return context.CachedInteriorDoorMaterial;
        }

        private static void ApplyMaterialToAllRenderers(GameObject go, Material mat)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                var changed = false;
                for (var i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null)
                    {
                        mats[i] = mat;
                        changed = true;
                    }
                }
                if (changed)
                {
                    r.sharedMaterials = mats;
                    UnityEditor.EditorUtility.SetDirty(r);
                }
            }
        }

        private static GameObject ResolvePerimeterWallPrefab(
            GenerationContext context,
            PlannedPerimeterSegment plannedSegment)
        {
            if (plannedSegment.IsDoor)
                return context.Prefabs.ExteriorDoor ?? context.Prefabs.Doorway;

            if (plannedSegment.IsWindow)
                return context.Prefabs.Window;

            return context.Prefabs.Wall;
        }

        private static string ResolvePerimeterWallTag(PlannedPerimeterSegment plannedSegment, GameObject prefab)
        {
            if (plannedSegment.IsDoor)
                return "Door";

            return prefab.name.Replace(".prefab", "").Replace("Building_", string.Empty);
        }

        private static void TryPlaceExteriorStairsForDoor(
            GenerationContext context,
            Transform stairsParent,
            PlannedPerimeterSegment plannedSegment)
        {
            if (context.Prefabs.ExteriorStairs == null)
                return;

            var inward = plannedSegment.Segment.Rotation * Vector3.forward;
            var stairsPos = plannedSegment.Segment.Position - inward * ExteriorStairsConstants.OutwardOffset;
            stairsPos += (plannedSegment.Segment.Rotation * Vector3.right) * ExteriorStairsConstants.LateralOffset;
            stairsPos.y = ExteriorStairsConstants.YOffset;

            var exteriorStairs = PrefabUtility.InstantiatePrefab(context.Prefabs.ExteriorStairs, stairsParent) as GameObject;
            if (exteriorStairs == null)
                return;

            exteriorStairs.name = $"ExteriorStairs_Door_{plannedSegment.SegmentIndex:D2}";
            exteriorStairs.transform.localPosition = stairsPos;
            exteriorStairs.transform.localRotation =
                plannedSegment.Segment.Rotation * Quaternion.Euler(0f, 180f, 0f);

            var stairSocket = new GameObject($"StairSocket_{plannedSegment.SegmentIndex:D2}");
            stairSocket.transform.SetParent(stairsParent, false);
            stairSocket.transform.localPosition = stairsPos;
            stairSocket.transform.localRotation = Quaternion.identity;
        }

    }
}
#endif
