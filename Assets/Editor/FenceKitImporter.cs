#if UNITY_EDITOR
// FenceKitImporter.cs
//
// Brings the modular fence kit produced by scripts/blender/build_fence_kit.py into
// the project as ready prefabs: URP materials, a BoxCollider on the NavMeshBlocker
// layer, and SnapSocket_Left/Right so the city placer can measure the piece pitch.
//
// WHY IT RUNS AS AN EditorJobQueue JOB. Importing assets inside a direct MCP call
// is exactly the pattern AGENTS.md forbids: the MCP client re-queues any call that
// outlives its timeout, so a slow import would be re-executed about ten times. A
// queued job runs on EditorApplication.update with no request in flight, writes
// artifacts/jobs/last-job.txt, and never saves a scene.
//
// THE SOCKET VALUES ARE PASSED IN, NOT MEASURED. FenceSocketTool derives the span
// from renderer bounds, which is right for a hand-made prefab and wrong here: the
// generator already knows each piece's exact pitch, and bounds only equal pitch if
// no geometry overhangs. Passing the number removes that assumption.
//
// AND THE PIVOT THE SOCKETS SIT ON IS AUTHORED, NOT MEASURED. +/-pitch/2 lands on the
// panel's own ends only because build_fence_kit.py centres every piece on x = 0
// (`half = pitch * 0.5`, lines 174/197/224), so the mesh spans -pitch/2 .. +pitch/2.
// Nothing here re-anchors the model the way ArchKitImporter does (588-598): a shifted
// FBX root node would move the geometry out from under the sockets while the collider,
// built from measured bounds, still fit. minX is logged per piece so that is visible.
//
// THE COLLIDER IS A BoxCollider, NOT A MeshCollider. This is the fix recorded in
// docs/handoff-fences.md, section 0: 51,510 non-convex MeshColliders were cooked and
// broadphased at scene load, and swapping them for boxes is a measured load win.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static class FenceKitImporter
    {
        private const string Menu = "Tools/World/Fences/Import Modular Fence Kit";
        private const string JobName = "import modular fence kit";

        /// <summary>Generator output, relative to the project root (outside Assets/).</summary>
        private const string SourceDir = "artifacts/blender/fence-kit";

        private const string DestRoot = "Assets/02_Shared/Prefabs/Props Library/Fences/Modular_Kit";
        private const string MeshDir = DestRoot + "/Meshes";
        private const string TexDir = DestRoot + "/Textures";
        private const string MatDir = DestRoot + "/Materials";

        // The blocker layer is NOT redeclared here. StreamingNavMeshTileService.NavMeshBlockerLayer seeds the
        // mask the bake collects by, so this importer cannot drift onto a layer the NavMesh no longer reads -
        // the failure that has no compiler error and no assertion.

        /// <summary>Texture tile is exactly 0.200 m, so the material repeats 5x per metre.</summary>
        private const float ChainlinkTiling = 5f;

        private readonly struct Piece
        {
            public readonly string Name;
            /// <summary>Panel pitch in metres, or 0 for a component that is not run-placed.</summary>
            public readonly float Pitch;
            /// <summary>
            ///     Unity material key for slot 0. NOT the name the FBX assigns to that slot - the
            ///     FBX carries Blender's name (M_FenceKit_PostSteel) and ApplyMaterials maps by
            ///     slot INDEX, which is why kit-manifest.json's slot0 and this key differ.
            /// </summary>
            public readonly string Slot0Material;
            /// <summary>StructureHealth.maxHealth. Thin wire is cheap to cut; sheet steel is not.</summary>
            public readonly float Health;

            public Piece(string name, float pitch, string slot0Material, float health)
            {
                Name = name;
                Pitch = pitch;
                Slot0Material = slot0Material;
                Health = health;
            }

            public bool IsRunPiece => Pitch > 0.01f;
        }

        private static readonly Piece[] Pieces =
        {
            new("Fence_Panel_Paling_3m", 3.0f, "M_FenceKit_Timber", 120f),
            new("Fence_Panel_Sheet_4m", 4.0f, "M_FenceKit_Sheet", 220f),
            // Chain-link is deliberately the softest panel: thin galvanised wire is the
            // one fence type a survivor can cut through quickly, and it gives the
            // Military districts a readable weakness.
            new("Fence_Panel_Chainlink_4m", 4.0f, "M_FenceKit_Steel", 70f),
            // THE BARBED VARIANT, from build_fence_barbed_kit.py. Same 4.0 m pitch as
            // the plain panel above, so the two interleave in one run with no seam -
            // only the height differs. 95 rather than 70 because the barbed topping is
            // three more wire lines to get through; still far below sheet steel.
            new("Fence_Panel_ChainlinkBarbed_4m", 4.0f, "M_FenceKit_Steel", 95f),
            new("Fence_Gate_3m", 3.0f, "M_FenceKit_Timber", 150f),
            new("Fence_Post_Timber", 0f, "M_FenceKit_Timber", 260f),
            new("Fence_Post_Steel", 0f, "M_FenceKit_Steel", 380f),
            // Run end post for the barbed variant. 2.50 m, matching the barbed panel's
            // post: a 1.85 m Fence_Post_Steel terminating a barbed run reads as a
            // missing piece, which is the exact failure PlaceRunEndPost exists to stop.
            new("Fence_Post_Steel_Barbed", 0f, "M_FenceKit_Steel", 400f),
            new("Fence_Rail_Timber", 0f, "M_FenceKit_Timber", 90f),
        };

        private static readonly string[] Textures =
        {
            "T_FenceKit_Chainlink_AlbedoAlpha.png",
            "T_FenceKit_Chainlink_Normal.png",
        };

        [MenuItem(Menu, priority = -900)]
        private static void QueueFromMenu()
        {
            var message = Queue();
            if (message.StartsWith("REFUSED", StringComparison.Ordinal)) Debug.LogError("[FenceKitImporter] " + message);
            else Debug.Log("[FenceKitImporter] " + message);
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
                CopyTextures(source, log);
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

            ConfigureTextureImporters(log);
            var materials = BuildMaterials(log);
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
            foreach (var folder in new[] { DestRoot, MeshDir, TexDir, MatDir })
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

        private static void CopyTextures(string source, System.Text.StringBuilder log)
        {
            foreach (var file in Textures)
            {
                var from = Path.Combine(source, file);
                if (!File.Exists(from))
                {
                    log.AppendLine("MISSING " + file);
                    continue;
                }

                var to = Path.Combine(projectRoot, TexDir, file).Replace('/', Path.DirectorySeparatorChar);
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

                // Materials are re-pointed at shared assets in BuildPrefabs, so the importer
                // must not also extract an embedded copy per model.
                importer.materialImportMode = ModelImporterMaterialImportMode.None;

                // Weld and optimise are OFF on purpose: exact coincident faces are what make the
                // modular seams line up, and an optimiser that merges vertices across a panel
                // boundary moves the surface the pitch - and therefore the sockets - assumes.
                importer.weldVertices = false;
                importer.optimizeMeshPolygons = false;
                importer.optimizeMeshVertices = false;

                importer.SaveAndReimport();
            }
        }

        private static void ConfigureTextureImporters(System.Text.StringBuilder log)
        {
            foreach (var file in Textures)
            {
                var path = TexDir + "/" + file;
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null)
                {
                    log.AppendLine("no TextureImporter for " + path);
                    continue;
                }

                var isNormal = file.Contains("Normal");
                importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.sRGBTexture = !isNormal;
                // The albedo carries the wire in its ALPHA, so Unity must not decide the
                // image is opaque and drop it - that would make the mesh solid.
                importer.alphaIsTransparency = !isNormal;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------ materials

        private static Dictionary<string, Material> BuildMaterials(System.Text.StringBuilder log)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP/Lit shader not found");

            var result = new Dictionary<string, Material>(StringComparer.Ordinal);

            result["M_FenceKit_Timber"] = Opaque(shader, MatDir + "/M_FenceKit_Timber.mat",
                new Color(0.400f, 0.286f, 0.192f), 0f, 0.18f);
            result["M_FenceKit_Sheet"] = Opaque(shader, MatDir + "/M_FenceKit_Sheet.mat",
                new Color(0.222f, 0.232f, 0.238f), 0.30f, 0.52f);
            result["M_FenceKit_Steel"] = Opaque(shader, MatDir + "/M_FenceKit_Steel.mat",
                new Color(0.545f, 0.560f, 0.575f), 0.75f, 0.60f);
            result["M_FenceKit_Chainlink"] = Chainlink(shader, log);

            return result;
        }

        private static Material Opaque(Shader shader, string path, Color colour, float metallic, float smoothness)
        {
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
            mat.enableInstancing = true;           // fences repeat; instancing costs nothing to allow
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material Chainlink(Shader shader, System.Text.StringBuilder log)
        {
            var path = MatDir + "/M_FenceKit_Chainlink.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetColor("_BaseColor", Color.white);   // the albedo carries the wire colour

            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_FenceKit_Chainlink_AlbedoAlpha.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/T_FenceKit_Chainlink_Normal.png");
            if (albedo == null) log.AppendLine("WARNING chain-link albedo did not import");
            if (normal == null) log.AppendLine("WARNING chain-link normal did not import");

            mat.SetTexture("_BaseMap", albedo);
            mat.SetTextureScale("_BaseMap", new Vector2(ChainlinkTiling, ChainlinkTiling));
            mat.SetFloat("_Metallic", 0.70f);
            mat.SetFloat("_Smoothness", 0.42f);

            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            // Alpha CLIP, not alpha blend: a cutout keeps the mesh in the opaque queue, so
            // it sorts correctly and needs no per-pixel sorting. The infill is a 4 mm BOX,
            // not a quad, so it is already double-sided and needs no _Cull change.
            //
            // The cutoff property is "_Cutoff", NOT "_AlphaCutoff". URP/Lit declares
            // _Cutoff; _AlphaCutoff is an HDRP name that survives only as dead serialized
            // data in converted materials (M_Fence_modular.mat carries both, which is what
            // makes the wrong one look plausible). HasProperty is checked rather than
            // assumed, because setting a missing float silently does nothing.
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_AlphaClip", 1f);
            SetIfPresent(mat, "_Cutoff", 0.5f);
            SetIfPresent(mat, "_AlphaCutoff", 0.5f);
            // Alpha-to-coverage turns the hard clip into a dithered dissolve when MSAA is
            // on, which softens the far-distance pop described in the class header.
            SetIfPresent(mat, "_AlphaToMask", 1f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        ///     Sets a float only when the shader actually declares it. A silent no-op on a
        ///     missing property is how "_AlphaCutoff" looked correct while doing nothing.
        /// </summary>
        private static void SetIfPresent(Material mat, string property, float value)
        {
            if (mat.HasProperty(property)) mat.SetFloat(property, value);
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

                ApplyMaterials(root, piece, materials, log);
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
                // the Blender -> Unity trip. If it reads 400 instead of 4, the importer
                // scale is wrong and every socket pitch is wrong with it. minX is the
                // engine-side pivot number the arch kit asserts and this kit only reports,
                // because no engine measurement of the fence pivot exists to assert against.
                log.AppendLine(string.Format(
                    "  {0} size=({1:F4}, {2:F4}, {3:F4}) minX={4:F4} sockets={5}",
                    piece.Name, bounds.size.x, bounds.size.y, bounds.size.z,
                    bounds.min.x, piece.IsRunPiece ? piece.Pitch.ToString("F3") : "-"));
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

        private static void ApplyMaterials(GameObject root, Piece piece,
            Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            // Slot order matters: slot 1 on the chain-link panel is the infill plane and
            // slot 0 is the post and rails. Swapping them rebuilds the original bug where
            // the post was made of chain-link mesh.
            var slots = new[] { piece.Slot0Material, "M_FenceKit_Chainlink" };
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var shared = renderer.sharedMaterials;
                for (var i = 0; i < shared.Length; i++)
                {
                    var key = i < slots.Length ? slots[i] : piece.Slot0Material;
                    if (materials.TryGetValue(key, out var mat)) shared[i] = mat;
                    else log.AppendLine("  no material for slot " + i + " of " + piece.Name + " (key=" + key + ")");
                }
                renderer.sharedMaterials = shared;
            }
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

        private static void AddSockets(GameObject root, float pitch)
        {
            // Authored, not measured: build_fence_kit.py builds every panel from -pitch/2 to
            // +pitch/2 (`half = pitch * 0.5`), so these offsets are the mesh's own ends.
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
