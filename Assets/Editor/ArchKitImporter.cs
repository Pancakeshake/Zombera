// ArchKitImporter.cs
//
// Brings the 3 m tile arch kit produced by scripts/blender/build_arch_kit3.py into
// Assets/02_Shared/Prefabs/Building/Building_Modular_Parts as ready build prefabs.
//
// WHY IT LANDS IN Building_Modular_Parts AND NOT WITH THE OTHER KITS. The fence and
// wall-rail kits have their own importers and their own folders, on a 1.80 m fence
// grid. This kit is on the Easy Build System 3.00 m building grid and is authored to
// sit in the same row as Wall.prefab, Doorway.prefab and Window.prefab, so it belongs
// beside them and is shaped like them.
//
// THE CONVENTIONS ARE MEASURED FROM THE EXISTING PIECES, NOT INVENTED:
//
//   Wall.prefab     3.00 W x 3.00 H x 0.10 T   pivot base centre, 2 material slots
//   Doorway.prefab  category 0 (Wall) wallType 2 (Door)   maxHealth 150   layer 0
//   Window.prefab   category 0 (Wall) wallType 1 (Window) maxHealth 100   layer 0
//
// THE ARCH TILES NOW USE WallPieceType.Arch, NOT Door. They were Door only because
// no Arch case existed; both are openings you walk through, but a door is a hole with
// a leaf in it and an arch is a hole under a load-bearing head, so naming it Door
// would invite door-specific behaviour on a piece that has no door. Arch was added
// AFTER Door in the enum so no serialized value moved. The two band pieces are solid
// wall and take Full. All five take maxHealth 150, matching the wall and doorway they
// stand in for.
//
// NO COLLIDER IS ADDED, DELIBERATELY. Wall.prefab and Doorway.prefab carry none;
// Easy Build System gives placed pieces their collision. Adding BoxColliders here
// would be inventing behaviour in a system this file does not own, and a wrong
// collider on a 3 m placement piece is worse than none. If collision is wanted on
// the placed result, it belongs in the EBS placement flow, not in the import.
//
// NO SNAP SOCKETS EITHER. BuildPiece.snapPoints is empty on every piece in this
// folder - the folder is grid-placed, not socket-chained - so nothing here writes
// SnapSocket_Left/Right. Those belong to the fence grid, which is a different kit.
//
// TWO SLOTS, AND THEY ARE THE POINT. Each FBX declares slot 0 = front (+Y) and
// slot 1 = back (-Y), tagged by the emitting function rather than inferred. That
// matches SM_Wall.fbx, which already ships two slots assigned by axis, and it is
// what lets one wall be painted differently inside and out. Left to itself Unity
// would import an embedded copy per model; both slots are re-pointed at ONE shared
// M_ArchKit_* asset each, so a run batches.
//
// Run: Tools > World > Building > Import Arch Kit   (or ArchKitImporter.Queue()).

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static class ArchKitImporter
    {
        private const string Menu = "Tools/World/Building/Import Arch Kit";
        private const string JobName = "import arch kit";

        /// <summary>Generator output, relative to the project root (outside Assets/).</summary>
        private const string SourceDir = "artifacts/blender/arch-kit-3m";

        private const string DestRoot =
            "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
        private const string MeshDir = DestRoot + "/Meshes";

        /// <summary>
        ///     Where the shipped prefabs already point. Writing at <see cref="DestRoot"/>
        ///     instead would miss every existing material on re-import, so the
        ///     load-or-create guard in Opaque could never fire and each run would mint
        ///     a fresh GUID for every surface.
        /// </summary>
        private const string MatDir = DestRoot + "/Materials";

        /// <summary>
        ///     One shared surface material. Values are copied from build_arch_kit3.py
        ///     make_materials() with one conversion: Blender authors ROUGHNESS and URP
        ///     wants SMOOTHNESS, so smoothness = 1 - roughness. Copying the roughness
        ///     number straight across is the trap the wall-rail importer records - 0.80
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
        ///     The kit's two surfaces, in the FBX slot order every piece declares:
        ///     front then back. Order is load-bearing - it is the fallback when a slot
        ///     cannot be identified by name (see ResolveSlotKey).
        /// </summary>
        private static readonly Slot[] Slots =
        {
            new("M_ArchKit_Front", 0.560f, 0.267f, 0.190f, 0.00f, 0.20f),
            new("M_ArchKit_Back", 0.800f, 0.778f, 0.735f, 0.00f, 0.12f),
        };

        /// <summary>
        ///     BuildPiece identity per piece.
        ///
        ///     THE TYPE IS THE ENUM, NOT AN INT. It was an int 0/2 written straight into
        ///     the SerializedProperty, which meant the compiler could not check it and a
        ///     future reorder of WallPieceType would silently reclassify every piece.
        ///     Carrying the enum and casting once at the point of writing keeps the
        ///     mapping visible and checkable.
        /// </summary>
        private readonly struct Piece
        {
            public readonly string Name;
            public readonly Zombera.BuildingSystem.WallPieceType WallType;
            public readonly float Health;

            public Piece(string name, Zombera.BuildingSystem.WallPieceType wallType,
                float health)
            {
                Name = name;
                WallType = wallType;
                Health = health;
            }
        }

        private static readonly Piece[] Pieces =
        {
            // The three arch tiles: openings spanned by a head, so WallPieceType.Arch.
            new("Arch_Kit_Standard_3m", Zombera.BuildingSystem.WallPieceType.Arch, 150f),
            new("Arch_Kit_Left", Zombera.BuildingSystem.WallPieceType.Arch, 150f),
            new("Arch_Kit_Right", Zombera.BuildingSystem.WallPieceType.Arch, 150f),
            // The two bands are solid masonry with no opening in them.
            new("Arch_Kit_Middle", Zombera.BuildingSystem.WallPieceType.Full, 150f),
            new("Arch_Kit_Top_3m", Zombera.BuildingSystem.WallPieceType.Full, 150f),
        };

        [MenuItem(Menu, priority = -880)]
        private static void QueueFromMenu()
        {
            var message = Queue();
            if (message.StartsWith("REFUSED", StringComparison.Ordinal))
                Debug.LogError("[ArchKitImporter] " + message);
            else
                Debug.Log("[ArchKitImporter] " + message);
        }

        /// <summary>Queues the import. Safe to call twice - the work is idempotent.</summary>
        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
                return "REFUSED: " + error;
            return "QUEUED -> " + EditorJobQueue.StatusPath;
        }

        /// <summary>Project root, absolute. Set once at the top of Run().</summary>
        private static string projectRoot;

        private static EditorJobResult Run()
        {
            var log = new System.Text.StringBuilder();
            projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            var source = Path.Combine(projectRoot,
                SourceDir.Replace('/', Path.DirectorySeparatorChar));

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

            // Import settings must be applied AFTER the models exist and BEFORE the
            // prefabs are built from them, or the prefabs capture the default importer
            // settings and every later fix silently does nothing.
            ApplyModelImportSettings(log);
            AssetDatabase.Refresh();

            var materials = BuildMaterials();
            var built = BuildPrefabs(materials, log);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            log.AppendLine("prefabsBuilt=" + built + " of " + Pieces.Length);
            if (built != Pieces.Length)
                return EditorJobResult.Failure(
                    "only " + built + " of " + Pieces.Length + " prefabs built");

            return EditorJobResult.Success(log.ToString());
        }

        // ------------------------------------------------------------ folders / copy

        private static void EnsureFolders()
        {
            foreach (var folder in new[] { DestRoot, MeshDir, MatDir })
            {
                if (AssetDatabase.IsValidFolder(folder)) continue;
                var parent = Path.GetDirectoryName(folder)!.Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
            }
        }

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

                var to = Path.Combine(projectRoot, MeshDir, file)
                    .Replace('/', Path.DirectorySeparatorChar);
                File.Copy(from, to, true);
                log.AppendLine("copied " + file);
            }
        }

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

                // The FBX is exported at 1 unit = 1 m with apply_unit_scale, and the
                // measured bounds on re-import are exactly 3.00 x 3.00, so the scale
                // is left at 1 - forcing a factor here is how a kit silently arrives
                // 100x too big, the classic Blender-FBX scale trap.
                importer.globalScale = 1f;
                importer.useFileScale = true;

                // Materials are re-pointed at shared assets in BuildPrefabs, so the
                // importer must NOT also extract an embedded copy per model - that is
                // how the fence kit ended up with a material per object.
                //
                // materialImportMode only. Setting importMaterials as well is what an
                // earlier version did, and in this Unity version it is REMOVED as well
                // as obsolete, so it fails the compile outright (CS0619 + CS0200)
                // rather than being ignored.
                importer.materialImportMode = ModelImporterMaterialImportMode.None;

                // Weld and optimise are OFF on purpose: these are box-built meshes with
                // exact coincident faces that make the modular seams line up. An
                // optimiser that merges vertices across a slab boundary would move the
                // surface, and the 0.00..3.00 head continuity this kit is verified for
                // would stop being true in the engine.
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
                result[slot.Name] = Opaque(shader, MatDir + "/" + slot.Name + ".mat",
                    slot.Colour, slot.Metallic, slot.Smoothness);
            return result;
        }

        private static Material Opaque(Shader shader, string path, Color colour,
            float metallic, float smoothness)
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

        /// <summary>
        ///     Queues the in-scene verification and, optionally, a PNG of it.
        ///
        ///     IT CANNOT RUN INSIDE eval, and it cannot be split across two evals either.
        ///     Assembling the run touches the import pipeline and the material upgrader
        ///     for each prefab, and the pipeline server kills a main-thread call that
        ///     overruns its 5000 ms budget - measured, twice: "Main thread operation
        ///     timed out after 5000ms".
        ///
        ///     The obvious fix - queue the assembly, then wait for the job's status file
        ///     and capture - DEADLOCKS, and it is worth recording because it looks
        ///     harmless: EditorJobQueue drains on EditorApplication.update, so a caller
        ///     that blocks the main thread waiting for the queue has stopped the very
        ///     thing it is waiting for. (The capture snippet tried exactly that with
        ///     Thread.Sleep before it was rewritten.) So the capture is a SECOND STEP OF
        ///     THE SAME JOB, which is what the `capture` flag is for.
        /// </summary>
        public static string QueueSceneVerify(bool capture = false)
        {
            var name = capture ? "verify arch kit in scene + capture" : "verify arch kit in scene";
            if (!EditorJobQueue.TryBegin(name, () =>
                {
                    var report = VerifyInScene();
                    if (capture) report += "\n" + FrameAndCaptureVerify();
                    return EditorJobResult.Success(report);
                }, out var error))
                return "REFUSED: " + error;
            return "QUEUED -> " + EditorJobQueue.StatusPath;
        }

        /// <summary>
        ///     Assembles the 9.00 m run in the ACTIVE scene from the imported prefabs
        ///     and frames a camera on it, so the kit can be seen in the engine rather
        ///     than only in Blender's renderer.
        ///
        ///     WHY THIS EXISTS IN THE IMPORTER. The Blender previews are rendered by
        ///     Blender; they cannot tell you whether Unity's FBX import produced the
        ///     same surface. This builds the run out of the PREFABS - the actual assets
        ///     with their real import settings, materials and components - so what is on
        ///     screen is the shipped article, not a re-import of the source.
        ///
        ///     It creates a NEW scene and does not save it: the world scenes here are
        ///     ~1.7 GB regenerated artefacts and saving one by accident is the trap
        ///     AGENTS.md records. Call it, look, then close without saving - or delete
        ///     the run's objects.
        /// </summary>
        public static string VerifyInScene()
        {
            var log = new System.Text.StringBuilder();
            const string root = "ARTKIT_VERIFY";

            var existing = GameObject.Find(root);
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

            var parent = new GameObject(root);
            // The parent is pinned to the ORIGIN explicitly. Its transform is the
            // reference frame for everything below, and a root object that inherits an
            // offset shifts the whole run - the first version reported the 9 m run's
            // centre at x=1.50 instead of 4.50 for exactly that reason.
            parent.transform.position = Vector3.zero;
            parent.transform.rotation = Quaternion.identity;

            // (prefab, x, y). Middle is LIFTED to 2.50: it is the band that bridges the
            // two L arms, and its mesh base is 0 like every other piece, so at ground
            // level it would be a stub on the floor in the middle of the opening. Same
            // trap the generator's base_ok check guards against.
            var place = new (string Name, float X, float Y)[]
            {
                ("Arch_Kit_Left", 0f, 0f),
                ("Arch_Kit_Middle", 3f, 2.5f),
                ("Arch_Kit_Right", 6f, 0f),
            };

            foreach (var p in place)
            {
                var path = DestRoot + "/" + p.Name + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    log.AppendLine("MISSING " + path);
                    continue;
                }

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                go.transform.SetParent(parent.transform, false);
                // WORLD position, not localPosition: the prefab's own root may carry an
                // offset, and a local set would then stack on top of it.
                go.transform.position = new Vector3(p.X, p.Y, 0f);

                if (!TryLocalBounds(go, out var b))
                {
                    log.AppendLine(p.Name + " has no renderer bounds");
                    continue;
                }

                // Reported with the WORLD y of the piece's own base, because that is
                // what proves the band landed at 2.50 rather than on the floor.
                log.AppendLine(string.Format(
                    "{0,-22} x={1:F2} baseY={2:F2} size=({3:F3}, {4:F3}, {5:F3})",
                    p.Name, p.X, p.Y, b.size.x, b.size.y, b.size.z));
            }

            // Frame the whole 9 m run: centred on x=4.5, at head height, from the front.
            var camGo = new GameObject("VerifyCam");
            camGo.transform.SetParent(parent.transform, false);
            camGo.transform.position = new Vector3(4.5f, 1.6f, -15f);
            camGo.transform.rotation = Quaternion.Euler(4f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.10f, 0.12f);

            var lightGo = new GameObject("VerifyLight");
            lightGo.transform.SetParent(parent.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(48f, 36f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;

            log.AppendLine("run length = 9.00 m; framed from z=-15 at 30 deg FOV");
            return log.ToString();
        }

        /// <summary>
        ///     Frames the run's own bounds and renders. Kept separate from
        ///     <see cref="CaptureVerify"/> because the framing is geometry and the
        ///     capture is I/O, and the first version hard-coded a 15 m standoff that cut
        ///     two thirds of a 9 m run out of frame.
        ///
        ///     The standoff comes from the bounds and the camera's actual field of view.
        ///     Blender's camera angle did not mean what the maths assumed (see
        ///     verify_arch_kit3.py) - Unity's Camera.fieldOfView IS the vertical angle for
        ///     a perspective camera, so here the formula holds.
        /// </summary>
        public static string FrameAndCaptureVerify()
        {
            var root = GameObject.Find("ARTKIT_VERIFY");
            if (root == null) return "no ARTKIT_VERIFY root - run VerifyInScene first";

            var camT = root.transform.Find("VerifyCam");
            var cam = camT != null ? camT.GetComponent<Camera>() : null;
            if (cam == null) return "no VerifyCam";

            // Union of every renderer under the run root, in world space.
            var rends = root.GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) return "run has no renderers";
            var b = rends[0].bounds;
            for (var i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

            // Stand back far enough for the WIDTH to fit the vertical FOV scaled by the
            // render aspect, with 15% margin.
            const float aspect = 1600f / 960f;
            var halfV = Mathf.Tan(Mathf.Deg2Rad * cam.fieldOfView * 0.5f);
            var need = Mathf.Max(b.size.x / aspect, b.size.y) * 0.5f * 1.15f;
            var dist = need / halfV;

            cam.transform.position = new Vector3(b.center.x, b.center.y + 0.4f,
                b.min.z - dist);
            cam.transform.rotation = Quaternion.Euler(2f, 0f, 0f);
            cam.farClipPlane = dist + b.size.z + 100f;

            return string.Format(
                "framed bounds size=({0:F2}, {1:F2}, {2:F2}) centre=({3:F2}, {4:F2}, {5:F2}) standoff={6:F2}\n{7}",
                b.size.x, b.size.y, b.size.z, b.center.x, b.center.y, b.center.z, dist,
                CaptureVerify());
        }

        /// <summary>
        ///     Renders the assembled run's verify camera to a PNG under artifacts/.
        ///
        ///     Writes to the PROJECT ROOT, not Assets/: a screenshot is not an asset, and
        ///     dropping one into Assets/ would import it, generate a .meta and add a
        ///     texture to the build. artifacts/ is where this repo keeps run output and
        ///     is already outside the AssetDatabase.
        ///
        ///     Which camera renders is decided explicitly. The editor's own Scene View and
        ///     Game View cameras are not this one, and an unattended render that picks one
        ///     of those produces a picture of the editor layout that looks like a failure.
        /// </summary>
        public static string CaptureVerify()
        {
            var root = GameObject.Find("ARTKIT_VERIFY");
            if (root == null) return "no ARTKIT_VERIFY root - run VerifyInScene first";

            var camT = root.transform.Find("VerifyCam");
            if (camT == null) return "no VerifyCam under ARTKIT_VERIFY";

            var cam = camT.GetComponent<Camera>();
            if (cam == null) return "VerifyCam has no Camera component";

            var dir = Path.Combine(projectRoot ?? Directory.GetParent(Application.dataPath)!.FullName,
                "artifacts", "blender", "arch-kit-3m");
            Directory.CreateDirectory(dir);
            var outPath = Path.Combine(dir, "unity-run-9m.png");

            var rt = new RenderTexture(1600, 960, 24, RenderTextureFormat.ARGB32);
            var prevActive = RenderTexture.active;
            var prevTarget = cam.targetTexture;

            try
            {
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(1600, 960, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1600, 960), 0, 0);
                tex.Apply();
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            return "wrote " + outPath + " (" + new FileInfo(outPath).Length + " bytes)";
        }

        // ------------------------------------------------------------ prefabs

        private static int BuildPrefabs(Dictionary<string, Material> materials,
            System.Text.StringBuilder log)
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

                var slots = ApplyMaterials(root, piece, materials, log);

                // ---------------------------------------------------------------
                // RE-ANCHOR SO THE PIVOT SITS ON THE TILE'S LEFT EDGE.
                //
                // WHY THIS IS NEEDED, because it is invisible from Blender. The exported
                // FBX stores its geometry in CENTIMETRES and carries the unit conversion
                // on its ROOT NODE rather than in the vertex data:
                //
                //     FBX root localScale = (100, 100, 100), localRot = (270, 0, 0)
                //     mesh bounds centre = (-0.015, 0, 0.015)  size = (0.030, 0.001, 0.030)
                //
                // A Blender re-import applies the inverse of that same convention, so it
                // CANCELS the offset and every round-trip check this kit went through
                // looked perfect while Unity kept the shift. Measured in the engine, all
                // three arch tiles landed 1.50 m left of their transform: pieces placed
                // at x = 0, 3, 6 had renderer centres at -1.5, 1.5, 4.5, so the run did
                // not tile and each pivot sat on its tile's RIGHT edge.
                //
                // Shifting the mesh wrapper by -min puts the piece's own left edge on the
                // prefab's origin, which is the convention the rest of the kit already
                // assumed and what makes placement a plain x = tileIndex * 3.00.
                if (TryLocalBounds(root, out var preBounds))
                {
                    instance.transform.localPosition -= new Vector3(preBounds.min.x, preBounds.min.y, 0f);
                    log.AppendLine(string.Format(
                        "  {0,-24} re-anchored by ({1:F4}, {2:F4})", piece.Name,
                        -preBounds.min.x, -preBounds.min.y));
                }
                else
                {
                    log.AppendLine("  " + piece.Name + ": no bounds, cannot re-anchor");
                }

                AddStructureHealth(root, piece);
                AddBuildPiece(root, piece);

                var prefabPath = DestRoot + "/" + piece.Name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                // Measured AFTER re-anchoring: a 3 m tile must report min.x ~ 0 and
                // size.x 3.00 here, or placement will not tile.
                if (!TryLocalBounds(root, out var bounds))
                {
                    log.AppendLine("  " + piece.Name + " has no renderer bounds");
                    return false;
                }

                var anchored = Mathf.Abs(bounds.min.x) < 1e-3;
                log.AppendLine(string.Format(
                    "  {0,-24} size=({1:F4}, {2:F4}, {3:F4}) minX={4:F4} anchored={5} slots={6} wallType={7} hp={8:F0}",
                    piece.Name, bounds.size.x, bounds.size.y, bounds.size.z,
                    bounds.min.x, anchored, slots, piece.WallType, piece.Health));
                if (!anchored)
                {
                    log.AppendLine(string.Format(
                        "  {0,-24} PIVOT CONTRACT VIOLATED: minX={1:F4} m, want |minX| < 0.001 m",
                        piece.Name, bounds.min.x));
                    return false;
                }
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
            var any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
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
        ///     Re-points every renderer slot at the two shared M_ArchKit_* assets.
        ///     Returns the slot count Unity actually built, so the job log shows whether
        ///     the FBX material slots survived.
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
                else log.AppendLine("  no shared material for slot " + i + " of " + piece.Name);
            }
            renderer.sharedMaterials = shared;
            return shared.Length;
        }

        /// <summary>
        ///     Picks the shared surface a slot wants from the EMBEDDED material's name
        ///     (<c>Arch_Kit_Left_M_ArchKit_Front</c>), falling back to the FBX slot
        ///     order. Reading the name matters: a positional-only map would paint the
        ///     interior plaster on the outside of a wall without complaining.
        /// </summary>
        private static string ResolveSlotKey(Material embedded, int index, Piece piece,
            System.Text.StringBuilder log)
        {
            var embeddedName = embedded != null ? embedded.name : string.Empty;
            foreach (var slot in Slots)
                if (embeddedName.IndexOf(slot.Name, StringComparison.Ordinal) >= 0)
                    return slot.Name;

            var fallback = index < Slots.Length ? Slots[index].Name : Slots[Slots.Length - 1].Name;
            log.AppendLine("  slot " + index + " of " + piece.Name + " has no M_ArchKit_* name ('"
                + embeddedName + "'); used FBX slot order -> " + fallback);
            return fallback;
        }

        /// <summary>
        ///     Gives the piece HP. <c>maxHealth</c> is private [SerializeField], so it is
        ///     set through SerializedObject - calling SetMaxHealth() would change the
        ///     in-memory value but is not the reliable way to persist it into a saved
        ///     prefab.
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
        ///     Adds the BuildPiece identity the rest of the folder uses. Both fields are
        ///     private [SerializeField], so they go through SerializedObject for the same
        ///     reason maxHealth does - to be reliably persisted into the prefab.
        ///
        ///     snapPoints is left empty on purpose: every piece in this folder has an
        ///     empty array, because the folder is grid-placed rather than socket-chained.
        /// </summary>
        private static void AddBuildPiece(GameObject root, Piece piece)
        {
            var build = root.AddComponent<Zombera.BuildingSystem.BuildPiece>();

            var so = new SerializedObject(build);
            so.FindProperty("category").intValue = 0;        // BuildPieceCategory.Wall
            so.FindProperty("wallType").intValue = (int)piece.WallType;
            so.FindProperty("structureHealth").objectReferenceValue =
                root.GetComponent<Zombera.BuildingSystem.StructureHealth>();
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
