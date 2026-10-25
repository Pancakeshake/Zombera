#if UNITY_EDITOR
// WallRailKitImporter.cs
//
// Brings the brick + pointed-railing wall kit produced by
// scripts/blender/build_wall_rail_kit.py into the project as ready prefabs: URP
// materials, a BoxCollider on the NavMeshBlocker layer, and SnapSocket_Left/Right so
// the city placer can measure the piece pitch. It is the twin of FenceKitImporter and
// is deliberately shaped like it, so the two files stay diffable.
//
// WHY IT RUNS AS AN EditorJobQueue JOB. Importing assets inside a direct MCP call
// is exactly the pattern AGENTS.md forbids: the MCP client re-queues any call that
// outlives its timeout, so a slow import would be re-executed about ten times. A
// queued job runs on EditorApplication.update with no request in flight, writes
// artifacts/jobs/last-job.txt, and never saves a scene.
//
// THREE SLOTS, AND THE MATERIALS ARE SHARED, NOT PER-PIECE. The kit carries three
// surfaces - brick, stone coping, wrought iron - and every FBX declares all three in
// that order whether or not its polygons use them (the railing and the gate are
// iron-only; the piers are brick + coping). Left alone, Unity imports an embedded copy
// per model, so the kit would arrive as up to 21 materials and split every wall run
// into a batch per piece. Re-pointing every slot at one M_WallKit_* asset per surface
// is what lets a run batch, and it is the same lesson the fence kit already paid for:
// build_wall_rail_kit.py names its materials literally for this reason, because the
// fence generator's derived names once collapsed two unrelated surfaces onto one
// material and made a post out of chain-link mesh.
//
// THE SOCKET VALUES ARE PASSED IN, NOT MEASURED. FenceSocketTool derives the span
// from renderer bounds, which is right for a hand-made prefab and wrong here: the
// generator already knows each piece's exact pitch, and bounds only equal pitch if no
// geometry overhangs - a pier's cap is wider than its shaft (0.54 m over 0.45 m, and
// 0.61 m over 0.50 m on the gate pier), so its bounds are NOT its advance. Passing the
// number removes that assumption.
//
// AND THE PIVOT THE SOCKETS SIT ON IS AUTHORED, NOT MEASURED. Every run-placed builder
// takes `half = pitch * 0.5` and emits -half .. +half (build_wall_rail_kit.py lines
// 288/321/353/371), so the 3.00 m panels span -1.5000 .. +1.5000 and the 1.50 m half
// panel -0.7500 .. +0.7500. The standalone piers use the same centre at another width:
// brick_pier is called at cx = 0.0 (line 343) and builds foot, shaft, cap and top slab
// concentric on it, so they span -0.2700 .. +0.2700 and -0.3050 .. +0.3050 - the CAP
// width, never the shaft. Nothing re-anchors the model the way ArchKitImporter does
// (588-598): that kit wants min.x = 0 on the LEFT edge, this one is centred, and a
// shifted FBX root node would move the geometry out from under the sockets while the
// collider, built from the same measured bounds, still fit. minX is logged per piece so
// that would be visible. REPORTED, not asserted: the Blender round-trip applies the
// inverse of the same FBX convention, so it cancels a root offset and no independent
// engine-side measurement of this pivot exists to gate on.
//
// THE COLLIDER IS A BoxCollider, NOT A MeshCollider. This is the fix recorded in
// docs/handoff-fences.md, section 0: 51,510 non-convex MeshColliders were cooked and
// broadphased at scene load, and swapping them for boxes is a measured load win.
//
// THERE ARE NO TEXTURES IN THIS KIT. The three surfaces are flat colour, so unlike
// FenceKitImporter there is no copy step and no TextureImporter pass - one here would
// only create an empty folder and a second place to forget.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static class WallRailKitImporter
    {
        private const string Menu = "Tools/World/Fences/Import Wall + Rail Kit";
        private const string JobName = "import wall rail kit";

        /// <summary>Generator output, relative to the project root (outside Assets/).</summary>
        private const string SourceDir = "artifacts/blender/wall-rail-kit";

        private const string DestRoot = "Assets/02_Shared/Prefabs/Props Library/Fences/WallRail_Kit";
        private const string MeshDir = DestRoot + "/Meshes";
        private const string MatDir = DestRoot + "/Materials";

        // The blocker layer is NOT redeclared here. StreamingNavMeshTileService.NavMeshBlockerLayer seeds the
        // mask the bake collects by, so this importer cannot drift onto a layer the NavMesh no longer reads -
        // the failure that has no compiler error and no assertion.

        /// <summary>
        ///     One shared surface material. The values are copied from
        ///     build_wall_rail_kit.py make_materials() with one conversion: Blender
        ///     authors ROUGHNESS and URP wants SMOOTHNESS, so smoothness = 1 - roughness.
        ///     Copying the roughness number straight across is the trap - 0.85 for brick
        ///     reads plausible and gives the wall a mirror finish.
        /// </summary>
        private readonly struct Slot
        {
            public readonly string Name;
            public readonly Color Colour;
            public readonly float Metallic;
            public readonly float Smoothness;

            public Slot(string name, float r, float g, float b, float metallic, float smoothness)
            {
                Name = name;
                Colour = new Color(r, g, b);
                Metallic = metallic;
                Smoothness = smoothness;
            }
        }

        /// <summary>
        ///     The kit's three surfaces, in the FBX slot order every piece declares:
        ///     brick, then coping stone, then iron. Order is load-bearing - it is the
        ///     fallback when a slot cannot be identified by name (see ResolveSlotKey).
        /// </summary>
        private static readonly Slot[] Slots =
        {
            new("M_WallKit_Brick", 0.400f, 0.235f, 0.185f, 0.00f, 0.15f),
            new("M_WallKit_Coping", 0.615f, 0.600f, 0.560f, 0.00f, 0.20f),
            new("M_WallKit_Iron", 0.085f, 0.085f, 0.092f, 0.85f, 0.55f),
        };

        private readonly struct Piece
        {
            public readonly string Name;
            /// <summary>Panel pitch in metres, or 0 for a component that is not run-placed.</summary>
            public readonly float Pitch;
            /// <summary>StructureHealth.maxHealth. A gate is cheap to cut; a pier is not.</summary>
            public readonly float Health;

            public Piece(string name, float pitch, float health)
            {
                Name = name;
                Pitch = pitch;
                Health = health;
            }

            public bool IsRunPiece => Pitch > 0.01f;
        }

        private static readonly Piece[] Pieces =
        {
            new("Wall_BrickRail_3m", 3.0f, 200f),
            new("Wall_BrickRail_Half_1m5", 1.5f, 200f),
            new("Wall_BrickRail_Pier_3m", 3.0f, 200f),
            // The gate is deliberately the softest panel in a run: cutting it is the
            // readable way through a walled district, and 160 keeps that a decision
            // rather than a chore.
            new("Wall_BrickRail_Gate_3m", 3.0f, 160f),
            // Bare railing with no masonry to shelter behind - the cheapest piece here.
            new("Wall_Rail_3m", 3.0f, 140f),
            // Both piers are STANDALONE: pitch 0, so no snap sockets (Piece.IsRunPiece).
            // A pier is a post, not a panel - the placer advances it by its 0.54 m shaft,
            // not its 0.61 m cap, which is exactly why its bounds are not a pitch.
            new("Wall_BrickPier", 0f, 260f),
            // The gate pier carries a hanging leaf and is the anchor a breach would have
            // to take out first, so it is the toughest thing in the kit.
            new("Wall_BrickPier_Gate", 0f, 300f),
        };

        [MenuItem(Menu, priority = -890)]
        private static void QueueFromMenu()
        {
            var message = Queue();
            if (message.StartsWith("REFUSED", StringComparison.Ordinal)) Debug.LogError("[WallRailKitImporter] " + message);
            else Debug.Log("[WallRailKitImporter] " + message);
        }

        /// <summary>Queues the import. Safe to call twice - the work is idempotent.</summary>
        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
                return "REFUSED: " + error;
            return "QUEUED -> " + EditorJobQueue.StatusPath;
        }

        private static EditorJobResult Run()
        {
            var log = new System.Text.StringBuilder();
            projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            var source = Path.Combine(projectRoot, SourceDir.Replace('/', Path.DirectorySeparatorChar));

            if (!Directory.Exists(source))
                return EditorJobResult.Failure("generator output not found at " + source);

            try
            {
                AssetDatabase.StartAssetEditing();
                EnsureFolders();
                CopyMeshes(source, log);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            // Import settings must land AFTER the models exist and BEFORE the prefabs are
            // built from them, or the prefabs capture the default settings and every later
            // fix silently does nothing.
            ApplyModelImportSettings(log);
            AssetDatabase.Refresh();

            var materials = BuildMaterials();
            var built = BuildPrefabs(materials, log);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            log.AppendLine("prefabsBuilt=" + built + " of " + Pieces.Length);
            if (built != Pieces.Length)
                return EditorJobResult.Failure("only " + built + " of " + Pieces.Length + " prefabs built");

            return EditorJobResult.Success(log.ToString());
        }

        // ------------------------------------------------------------ copy

        private static void EnsureFolders()
        {
            foreach (var folder in new[] { DestRoot, MeshDir, MatDir })
            {
                if (AssetDatabase.IsValidFolder(folder)) continue;
                var parent = Path.GetDirectoryName(folder)!.Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
            }
        }

        /// <summary>Project root, absolute. Set once at the top of Run().</summary>
        private static string projectRoot;

        private static void CopyMeshes(string source, System.Text.StringBuilder log)
        {
            foreach (var piece in Pieces)
            {
                var file = piece.Name + ".fbx";
                var from = Path.Combine(source, file);
                if (!File.Exists(from))
                {
                    log.AppendLine("MISSING " + file);
                    continue;
                }

                var to = Path.Combine(projectRoot, MeshDir, file).Replace('/', Path.DirectorySeparatorChar);
                File.Copy(from, to, true);
                log.AppendLine("copied " + file);
            }
        }

        // ------------------------------------------------------------ import settings

        /// <summary>
        ///     The same six pins <see cref="ArchKitImporter"/> and <see cref="GarageKitImporter"/> apply,
        ///     because a kit that depends on a committed .meta is one review away from arriving welded.
        /// </summary>
        private static void ApplyModelImportSettings(System.Text.StringBuilder log)
        {
            foreach (var piece in Pieces)
            {
                var path = MeshDir + "/" + piece.Name + ".fbx";
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                {
                    log.AppendLine("no ModelImporter for " + path);
                    continue;
                }

                // The FBX is exported at 1 unit = 1 m with apply_unit_scale, so the scale is
                // left at 1 - forcing a factor here is how a kit silently arrives 100x too big.
                importer.globalScale = 1f;
                importer.useFileScale = true;

                // No embedded material per model. On THIS importer that also removes the names
                // ResolveSlotKey reads back: with no material imported, every slot arrives with
                // no name and takes the FBX-slot-order fallback, so the order declared by
                // build_wall_rail_kit.py make_materials() is what assigns each surface. It is
                // brick, coping, iron for every piece, which is why Slots stays in that order.
                importer.materialImportMode = ModelImporterMaterialImportMode.None;

                // Weld and optimise are OFF on purpose: exact coincident faces are what make the
                // modular joints line up, and an optimiser that merges vertices across a panel or
                // pier boundary moves the surface the pitch - and therefore the sockets - assumes.
                importer.weldVertices = false;
                importer.optimizeMeshPolygons = false;
                importer.optimizeMeshVertices = false;

                importer.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------ materials

        private static Dictionary<string, Material> BuildMaterials()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP/Lit shader not found");

            var result = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var slot in Slots)
            {
                result[slot.Name] = Opaque(shader, MatDir + "/" + slot.Name + ".mat",
                    slot.Colour, slot.Metallic, slot.Smoothness);
            }
            return result;
        }

        private static Material Opaque(Shader shader, string path, Color colour, float metallic, float smoothness)
        {
            // Load first, create only if absent. Creating unconditionally would hand the
            // re-imported prefabs a brand new material GUID and silently orphan every
            // reference the previous run had already written.
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetColor("_BaseColor", colour);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Surface", 0f);          // opaque
            mat.SetFloat("_AlphaClip", 0f);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.renderQueue = -1;
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.enableInstancing = true;           // walls repeat; instancing costs nothing to allow
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------ prefabs

        private static int BuildPrefabs(Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var built = 0;
            foreach (var piece in Pieces)
            {
                var modelPath = MeshDir + "/" + piece.Name + ".fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                if (model == null)
                {
                    log.AppendLine("FAILED to load model " + modelPath);
                    continue;
                }

                if (BuildOne(piece, model, materials, log)) built++;
            }
            return built;
        }

        private static bool BuildOne(Piece piece, GameObject model,
            Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var root = new GameObject(piece.Name);
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.transform.SetParent(root.transform, false);

                if (!TryLocalBounds(root, out var bounds))
                {
                    log.AppendLine("FAILED no renderer bounds on " + piece.Name);
                    return false;
                }

                var slots = ApplyMaterials(root, piece, materials, log);
                SetLayerRecursively(root, Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer);

                // Box, not mesh: see the header note on handoff-fences.md section 0.
                var box = root.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = bounds.size;

                AddStructureHealth(root, piece);

                if (piece.IsRunPiece) AddSockets(root, piece.Pitch);

                var prefabPath = DestRoot + "/" + piece.Name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                // Measured, not assumed: this is what proves the FBX unit scale survived
                // the Blender -> Unity trip. If it reads 300 instead of 3, the importer
                // scale is wrong and every socket pitch is wrong with it. slots is logged
                // for the same reason - see ResolveSlotKey on why a count below 3 here is
                // expected for the iron-only pieces and not a failure. minX is the authored
                // centre made visible: -1.5000 / -0.7500 for the run pieces, -0.2700 and
                // -0.3050 for the piers. Reported, never asserted - no engine measurement
                // of this pivot exists, and a gate on it would fail working kits.
                log.AppendLine(string.Format(
                    "  {0} size=({1:F4}, {2:F4}, {3:F4}) minX={4:F4} slots={5} sockets={6}",
                    piece.Name, bounds.size.x, bounds.size.y, bounds.size.z,
                    bounds.min.x, slots, piece.IsRunPiece ? piece.Pitch.ToString("F3") : "-"));
                return true;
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
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var any = false;
            foreach (var r in renderers)
            {
                var m = root.transform.worldToLocalMatrix * r.localToWorldMatrix;
                var b = r.localBounds;
                for (var i = 0; i < 8; i++)
                {
                    var corner = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, Corner(i)));
                    if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                    else bounds.Encapsulate(corner);
                }
            }
            return any;
        }

        private static Vector3 Corner(int i) => new(
            (i & 1) == 0 ? -1f : 1f,
            (i & 2) == 0 ? -1f : 1f,
            (i & 4) == 0 ? -1f : 1f);

        /// <summary>
        ///     Re-points every renderer slot at the three shared M_WallKit_* assets, which
        ///     is the whole reason this importer exists rather than a plain FBX drop: see
        ///     the header note on shared materials. Returns the slot count Unity actually
        ///     built, so the job log shows whether the FBX material slots survived.
        /// </summary>
        private static int ApplyMaterials(GameObject root, Piece piece,
            Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var slots = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                slots = Mathf.Max(slots, ApplyToRenderer(renderer, piece, materials, log));
            return slots;
        }

        private static int ApplyToRenderer(Renderer renderer, Piece piece,
            Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var shared = renderer.sharedMaterials;
            for (var i = 0; i < shared.Length; i++)
            {
                var key = ResolveSlotKey(shared[i], i, piece, log);
                if (materials.TryGetValue(key, out var mat)) shared[i] = mat;
                else log.AppendLine("  no shared material for slot " + i + " of " + piece.Name + " (key=" + key + ")");
            }
            renderer.sharedMaterials = shared;
            return shared.Length;
        }

        /// <summary>
        ///     Picks the shared surface a slot wants from the EMBEDDED material's name
        ///     (<c>Wall_Rail_3m_M_WallKit_Iron</c>), falling back to the FBX slot order.
        ///
        ///     Position alone is not safe, and the manifest is why: two pieces are
        ///     iron-only and two are brick + coping, so Unity is free to hand back a
        ///     renderer whose slots no longer line up with the three the FBX declared -
        ///     and a positional map would then paint the iron railing brick red without
        ///     complaining. Reading the name gives brick to brick whichever slots
        ///     survive; the fallback stops a renamed material from arriving silently.
        /// </summary>
        private static string ResolveSlotKey(Material embedded, int index, Piece piece,
            System.Text.StringBuilder log)
        {
            var embeddedName = embedded != null ? embedded.name : string.Empty;
            foreach (var slot in Slots)
            {
                if (embeddedName.IndexOf(slot.Name, StringComparison.Ordinal) >= 0) return slot.Name;
            }

            var fallback = index < Slots.Length ? Slots[index].Name : Slots[Slots.Length - 1].Name;
            log.AppendLine("  slot " + index + " of " + piece.Name + " has no M_WallKit_* name ('"
                + embeddedName + "'); used FBX slot order -> " + fallback);
            return fallback;
        }

        /// <summary>
        ///     Gives the piece HP. <c>maxHealth</c> is private [SerializeField], so it is set
        ///     through SerializedObject - calling SetMaxHealth() would change the in-memory
        ///     value but is not the reliable way to persist it into a saved prefab.
        /// </summary>
        private static void AddStructureHealth(GameObject root, Piece piece)
        {
            var health = root.AddComponent<Zombera.BuildingSystem.StructureHealth>();

            var so = new SerializedObject(health);
            so.FindProperty("maxHealth").floatValue = piece.Health;
            so.FindProperty("initializeOnAwake").boolValue = true;
            so.FindProperty("destroyGameObjectOnDeath").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        ///     Sockets sit at +/- half the pitch on the root, and MUST stay direct children:
        ///     the placer resolves them with <c>prefab.transform.Find</c>, which does not
        ///     search the child that holds the mesh. Parenting them under the model instance
        ///     would look correct in the prefab view and place every wall run at zero width.
        /// </summary>
        private static void AddSockets(GameObject root, float pitch)
        {
            var half = pitch * 0.5f;
            AddSocket(root, "SnapSocket_Left", new Vector3(-half, 0f, 0f));
            AddSocket(root, "SnapSocket_Right", new Vector3(half, 0f, 0f));
        }

        private static void AddSocket(GameObject root, string name, Vector3 localPosition)
        {
            var existing = root.transform.Find(name);
            var socket = existing != null ? existing : new GameObject(name).transform;
            if (existing == null) socket.SetParent(root.transform, false);
            socket.localPosition = localPosition;
            socket.localRotation = Quaternion.identity;
            socket.localScale = Vector3.one;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
        }
    }
}
#endif
