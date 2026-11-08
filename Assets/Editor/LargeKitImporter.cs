// LargeKitImporter.cs
//
// Brings the 50 tier 1-3 large-building parts into
// Assets/02_Shared/Prefabs/Building/Building_Modular_Parts as ready build prefabs.
//
// SOURCE: artifacts/blender/large-kit/tier1, tier2 and tier3, written by
// scripts/build_kit.py --tier <N> --export. That tree is outside Assets/ on
// purpose: generator output is not an asset until this importer has copied it in.
// Every tier folder that exists is imported; a part whose FBX is missing is an
// error in the job result, so a half-staged tier cannot pass silently.
//
// LAYOUT: every FBX lands in .../Building_Modular_Parts/Meshes, every shared surface
// in .../Materials, every prefab at .../Building_Modular_Parts/<Name>.prefab. Nothing
// is written anywhere else.
//
// IDENTITY: category, wallType and maxHealth are copied from the nearest shipped
// prefab, not invented. LargeKitImporter.Pieces.cs names the source prefab for
// every group.
//
// PIVOTS: this kit is authored base-centre (CONVENTIONS.md), unlike the arch kit's
// left-edge pivot. BuildOne normalises each piece to the authored pivot and base
// recorded on its table row. The non-zero rows are the two corner pieces, the
// coping, the dock leveller and the pitched roof.
//
// NO COLLIDERS AND NO SNAP SOCKETS. Every piece in this folder is grid-placed and
// relies on the Easy Build System for collision; BuildPiece.snapPoints stays empty.
//
// Run: Tools > World > Building > Import Large Kit, or Queue().

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class LargeKitImporter
    {
        private const string Menu = "Tools/World/Building/Import Large Kit";
        private const string JobName = "import large kit";

        /// <summary>Generator output, relative to the project root (outside Assets/).</summary>
        private const string SourceRoot = "artifacts/blender/large-kit";

        private const string DestRoot =
            "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
        private const string MeshDir = DestRoot + "/Meshes";

        /// <summary>
        ///     Where the shipped prefabs point. Writing at <see cref="DestRoot"/> instead
        ///     would miss every existing material on re-import, so the load-or-create
        ///     guard in LoadOrCreate could never fire and each run would mint a fresh
        ///     GUID for every surface.
        /// </summary>
        private const string MatDir = DestRoot + "/Materials";

        private static readonly int[] Tiers = { 1, 2, 3 };

        [MenuItem(Menu, priority = -879)]
        private static void QueueFromMenu()
        {
            var message = Queue();
            if (message.StartsWith("REFUSED", StringComparison.Ordinal))
                Debug.LogError("[LargeKitImporter] " + message);
            else
                Debug.Log("[LargeKitImporter] " + message);
        }

        /// <summary>Queues the import. Safe to call twice - the work is idempotent.</summary>
        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
                return "REFUSED: " + error;
            return "QUEUED -> " + EditorJobQueue.StatusPath;
        }

        /// <summary>Project root, absolute.</summary>
        private static string ProjectRoot =>
            Directory.GetParent(Application.dataPath)!.FullName;

        private static string TierFolder(string projectRoot, int tier) =>
            Path.Combine(projectRoot, SourceRoot, "tier" + tier)
                .Replace('/', Path.DirectorySeparatorChar);

        private static EditorJobResult Run()
        {
            var log = new StringBuilder();
            var projectRoot = ProjectRoot;
            var sourceRoot = Path.Combine(projectRoot,
                SourceRoot.Replace('/', Path.DirectorySeparatorChar));

            if (!Directory.Exists(sourceRoot))
                return EditorJobResult.Failure("generator output not found at " + sourceRoot);

            var staged = new List<int>();
            foreach (var tier in Tiers)
                if (Directory.Exists(TierFolder(projectRoot, tier))) staged.Add(tier);

            if (staged.Count == 0)
                return EditorJobResult.Failure("no tier folders under " + sourceRoot);

            log.AppendLine("staged tiers=" + string.Join(",", staged));
            foreach (var tier in Tiers)
                if (!staged.Contains(tier))
                    log.AppendLine("tier" + tier + " folder absent, skipped");
            try
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    EnsureFolders();
                    CopyMeshes(projectRoot, staged, log);
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                    AssetDatabase.Refresh();
                }

                // Import settings must be applied AFTER the models exist and BEFORE the
                // prefabs are built, or the prefabs capture the default importer settings
                // and every later fix silently does nothing.
                ApplyModelImportSettings(staged, log);
                AssetDatabase.Refresh();

                var materials = BuildMaterials();
                var built = BuildPrefabs(staged, materials, log);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                var expected = CountStaged(staged);
                log.AppendLine("prefabsBuilt=" + built + " of " + expected
                    + " staged (" + Pieces.Length + " in table)");
                if (built != expected)
                    return EditorJobResult.Failure(
                        "only " + built + " of " + expected + " staged prefabs built",
                        log.ToString());

                return EditorJobResult.Success(log.ToString());
            }
            catch (Exception exception)
            {
                log.AppendLine(exception.GetType().Name + ": " + exception.Message);
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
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

        private static void CopyMeshes(string projectRoot, List<int> tiers,
            StringBuilder log)
        {
            foreach (var tier in tiers)
            {
                var source = TierFolder(projectRoot, tier);
                foreach (var piece in Pieces)
                {
                    if (piece.Tier != tier) continue;

                    var file = piece.Name + ".fbx";
                    var from = Path.Combine(source, file);
                    if (!File.Exists(from))
                        throw new InvalidOperationException(
                            "missing FBX for " + piece.Name + " at " + from);

                    var to = Path.Combine(projectRoot, MeshDir, file)
                        .Replace('/', Path.DirectorySeparatorChar);
                    File.Copy(from, to, true);
                    log.AppendLine("copied tier" + tier + "/" + file);
                }
            }
        }

        private static void ApplyModelImportSettings(List<int> tiers, StringBuilder log)
        {
            foreach (var tier in tiers)
            {
                foreach (var piece in Pieces)
                {
                    if (piece.Tier != tier) continue;

                    var path = MeshDir + "/" + piece.Name + ".fbx";
                    var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (importer == null)
                    {
                        log.AppendLine("no ModelImporter for " + path);
                        continue;
                    }

                    // The FBX is exported at 1 unit = 1 m with apply_unit_scale, so the
                    // scale stays 1; forcing a factor here is how a kit arrives 100x too
                    // big.
                    importer.globalScale = 1f;
                    importer.useFileScale = true;
                    importer.addCollider = false;

                    // Names are the ONLY slot identity this kit has, so materials must be
                    // imported. None (the arch kit's setting) would leave every slot
                    // unnamed and force the positional fallback this kit is not allowed to
                    // use. InPrefab keeps the extracted copies inside the FBX instead of
                    // writing .mat files next to the meshes.
                    importer.materialImportMode =
                        ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                    importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

                    // Weld and optimise are OFF: exact coincident faces make the modular
                    // seams line up, and merging vertices across a slab boundary moves the
                    // surface the 3.00 m module is measured against.
                    importer.weldVertices = false;
                    importer.optimizeMeshPolygons = false;
                    importer.optimizeMeshVertices = false;

                    importer.SaveAndReimport();
                }
            }
        }

        private static int CountPieces(int tier)
        {
            var count = 0;
            foreach (var piece in Pieces)
                if (piece.Tier == tier) count++;
            return count;
        }

        private static int CountStaged(List<int> tiers)
        {
            var count = 0;
            foreach (var tier in tiers) count += CountPieces(tier);
            return count;
        }
    }
}
#endif
