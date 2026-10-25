// GarageKitImporter.cs
//
// Brings the garage door fill panel produced by scripts/blender/build_arch_garage.py
// into Assets/02_Shared/Prefabs/Building/Building_Modular_Parts as a ready build
// prefab, alongside the arch kit it fills.
//
// IT IS A FILL, NOT AN OPENING, AND THE BuildPiece TYPE SAYS SO. The arch tiles are
// WallPieceType.Arch - an opening you walk through. This panel is the thing that
// CLOSES that opening, so it is WallPieceType.Full: as far as anything asking "can I
// pass through here" is concerned, a closed garage door is wall, and that is the
// correct answer while it is shut. Modelling it as an Arch or a Door would invite
// passability logic to treat a solid steel sheet as a hole.
//
// Its 2.50 x 2.50 size is not a free parameter - it is the arch kit's OPENING, so it
// is derived from the arch's own geometry in the generator and asserted against the
// arch by verify_arch_garage.py, which composes the two and reports a gap of 0.000000
// at both jambs and the head.
//
// TWO SLOTS, FRONT AND BACK. Slot 0 is authored as STEEL and slot 1 as a plain
// primer, so the metal reads on the outside and the inside of the garage does not.
// Left to itself Unity imports one embedded material per model; both slots are
// re-pointed at shared assets so a row of garage bays batches.
//
// Everything else follows ArchKitImporter deliberately, including the pivot fix - see
// the note on RE-ANCHORING below, which is not optional for FBX out of this pipeline.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static class GarageKitImporter
    {
        private const string Menu = "Tools/World/Building/Import Garage Kit";
        private const string JobName = "import garage kit";

        /// <summary>Generator output, relative to the project root (outside Assets/).</summary>
        private const string SourceDir = "artifacts/blender/arch-garage";

        private const string DestRoot =
            "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
        private const string MeshDir = DestRoot + "/Meshes";

        /// <summary>
        ///     Where Arch_Kit_Garage_Fill.prefab already points, exactly as
        ///     <see cref="ArchKitImporter"/> does - a material at the folder root is
        ///     invisible to the load-or-create guard in Opaque.
        /// </summary>
        private const string MatDir = DestRoot + "/Materials";

        /// <summary>
        ///     The panel's two surfaces. Blender authors ROUGHNESS and URP wants
        ///     SMOOTHNESS, so smoothness = 1 - roughness; copying the Blender roughness
        ///     straight across is the trap that gives steel a mirror finish.
        ///
        ///     0.80 metallic with 0.65 smoothness is what makes it read as sheet metal
        ///     under URP/Lit rather than as painted board.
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

        private static readonly Slot[] Slots =
        {
            new("M_GarageKit_Steel", 0.400f, 0.420f, 0.440f, 0.80f, 0.65f),
            new("M_GarageKit_Back", 0.300f, 0.300f, 0.310f, 0.00f, 0.25f),
        };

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
            // A fill: solid while shut, so WallPieceType.Full rather than Arch.
            new("Arch_Kit_Garage_Fill", Zombera.BuildingSystem.WallPieceType.Full, 150f),
        };

        [MenuItem(Menu, priority = -879)]
        private static void QueueFromMenu()
        {
            var message = Queue();
            if (message.StartsWith("REFUSED", StringComparison.Ordinal))
                Debug.LogError("[GarageKitImporter] " + message);
            else
                Debug.Log("[GarageKitImporter] " + message);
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

            // Import settings must land AFTER the models exist and BEFORE the prefabs
            // are built from them, or the prefabs capture the default settings and any
            // later fix silently does nothing.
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

                // The FBX is exported at 1 unit = 1 m with apply_unit_scale, so the
                // scale is left at 1. Forcing a factor here is how a kit silently
                // arrives 100x too big.
                importer.globalScale = 1f;
                importer.useFileScale = true;

                // Materials are re-pointed at shared assets in BuildPrefabs, so the
                // importer must not also extract an embedded copy per model.
                importer.materialImportMode = ModelImporterMaterialImportMode.None;

                // Weld and optimise are OFF on purpose: the ribs and frame rely on exact
                // coincident faces, and an optimiser that merged vertices across a rib
                // boundary would move the surface and soften the profile the piece
                // exists to show.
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
            // re-imported prefabs a new material GUID and orphan every reference the
            // previous run had written.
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
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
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
                // RE-ANCHOR: X AND Y ON THE ORIGIN, Z ON THE WALL PLANE.
                //
                // NOT OPTIONAL FOR FBX OUT OF THIS PIPELINE, and the reason is invisible
                // from Blender. The exported FBX stores its geometry in CENTIMETRES and
                // carries the unit conversion on its ROOT NODE:
                //
                //     FBX root localScale = (100, 100, 100)
                //     mesh bounds centre  = (-0.015, 0, 0.015)  size = (0.030, 0.001, 0.030)
                //
                // A Blender re-import applies the inverse of that same convention, so it
                // CANCELS the offset and every Blender-side round-trip check looks
                // perfect while Unity keeps the shift. Measured on the arch kit, all
                // three tiles landed 1.50 m left of their transform and the run would not
                // tile.
                //
                // Z IS CENTRED, NOT TAKEN FROM min. The panel is a wall piece, so its mid
                // plane has to BE the wall plane, which is what the arch tiles already do
                // - measured, they sit at z = [-0.0500..0.0500]. Deriving Z from a
                // minimum instead left this panel at z = [-0.0750..0.0200]: 27.5 mm proud
                // of the wall it is supposed to sit flush in, which would show as the
                // door standing off its opening on one side.
                if (TryLocalBounds(root, out var preBounds))
                {
                    var c = preBounds.center;
                    instance.transform.localPosition -=
                        new Vector3(c.x, preBounds.min.y, c.z);
                    log.AppendLine(string.Format(
                        "  {0,-24} re-anchored by ({1:F4}, {2:F4}, {3:F4})", piece.Name,
                        -c.x, -preBounds.min.y, -c.z));
                }
                else
                {
                    log.AppendLine("  " + piece.Name + ": no bounds, cannot re-anchor");
                }

                AddStructureHealth(root, piece);
                AddBuildPiece(root, piece);

                var prefabPath = DestRoot + "/" + piece.Name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                if (!TryLocalBounds(root, out var bounds))
                {
                    log.AppendLine("  " + piece.Name + " has no renderer bounds");
                    return false;
                }

                // A 2.50 x 2.50 fill must report centred == true and size 2.50 x 2.50
                // here, or it will not land in the arch's opening.
                var centred = Mathf.Abs(bounds.center.x) < 1e-3;
                log.AppendLine(string.Format(
                    "  {0,-24} size=({1:F4}, {2:F4}, {3:F4}) centreX={4:F4} centred={5} "
                    + "minZ={6:F4} slots={7} wallType={8} hp={9:F0}",
                    piece.Name, bounds.size.x, bounds.size.y, bounds.size.z,
                    bounds.center.x, centred, bounds.min.z, slots, piece.WallType,
                    piece.Health));
                if (!centred)
                {
                    log.AppendLine(string.Format(
                        "  {0,-24} PIVOT CONTRACT VIOLATED: centreX={1:F4} m, want |centreX| < 0.001 m",
                        piece.Name, bounds.center.x));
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
        ///     Picks the shared surface a slot wants from the EMBEDDED material's name,
        ///     falling back to the FBX slot order. Reading the name matters: a
        ///     positional-only map would put the interior primer on the outside of the
        ///     door without complaining.
        /// </summary>
        private static string ResolveSlotKey(Material embedded, int index, Piece piece,
            System.Text.StringBuilder log)
        {
            var embeddedName = embedded != null ? embedded.name : string.Empty;
            foreach (var slot in Slots)
                if (embeddedName.IndexOf(slot.Name, StringComparison.Ordinal) >= 0)
                    return slot.Name;

            var fallback = index < Slots.Length ? Slots[index].Name : Slots[Slots.Length - 1].Name;
            log.AppendLine("  slot " + index + " of " + piece.Name + " has no M_GarageKit_* name ('"
                + embeddedName + "'); used FBX slot order -> " + fallback);
            return fallback;
        }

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
        ///     Adds the BuildPiece identity. Both fields are private [SerializeField], so
        ///     they go through SerializedObject to be reliably persisted into the prefab.
        ///
        ///     snapPoints is left empty, matching every piece in this folder: it is
        ///     grid-placed, not socket-chained.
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
