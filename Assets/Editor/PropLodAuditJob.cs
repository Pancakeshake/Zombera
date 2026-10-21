#if UNITY_EDITOR
// PropLodAuditJob.cs
// MEASURES the modular-building prop library before anything is changed to it.
//
// WHY AN AUDIT FIRST. "Add realistic LOD groups and performance optimisations" is only answerable once the
// numbers exist: which props are actually heavy, whether any already carry an LODGroup, how many distinct
// materials a single prop drags in (each one is a draw call when it is lit), and whether the source meshes are
// even readable (mesh.isReadable gates every runtime/editor mesh operation there is). Guessing at thresholds
// for 606 prefabs would aim the work at the wrong props.
//
// READS ONLY. Nothing under Assets/ is written or re-saved, so this is safe to re-run and safe to run on a
// library that is mid-edit.
//
// BOUNDED, and the budget is enforced HERE rather than by hoping the caller checks: a runaway audit of a
// whole library is exactly the unbounded main-thread scan AGENTS.md §9 exists to prevent.
//
// RUNS AS AN EditorJobQueue JOB. Queue it, then read artifacts/prop-lod-audit.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Read-only measurement pass over the per-room modular building prop library. The roll-up censuses
    ///     live in <c>PropLodAuditJob.Censuses.cs</c>.
    /// </summary>
    public static partial class PropLodAuditJob
    {
        /// <summary>Where the per-room props that get placed into modular buildings live.</summary>
        public const string PropsRoot = "Assets/02_Shared/Prefabs/Props_Per_Room";

        /// <summary>The assembled modular buildings those props are placed into.</summary>
        public const string BuildingsRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        private const string ReportRelativePath = "artifacts/prop-lod-audit.txt";
        private const string CsvRelativePath = "artifacts/prop-lod-audit.csv";

        /// <summary>
        ///     Hard cap on prefabs measured in one run. The cap exists so a runaway or a mis-rooted audit
        ///     aborts with a report rather than pinning the editor.
        /// </summary>
        private const int PrefabBudget = 900;

        /// <summary>Queues the audit. The real result lands in <c>artifacts/prop-lod-audit.txt</c>.</summary>
        public static string Queue(string root = null)
        {
            var target = string.IsNullOrEmpty(root) ? PropsRoot : root;
            if (!EditorJobQueue.TryBegin("audit prop LODs + perf", () => Run(target), out var error))
                return "REFUSED: " + error;

            return "queued; read " + ReportRelativePath +
                   " when artifacts/jobs/last-job.txt says running=false";
        }

        internal static EditorJobResult Run(string root)
        {
            var prefabPaths = CollectPrefabPaths(root);
            if (prefabPaths.Count == 0)
                return EditorJobResult.Failure("no prefabs under " + root);

            var truncated = prefabPaths.Count > PrefabBudget;
            if (truncated)
                prefabPaths.RemoveRange(PrefabBudget, prefabPaths.Count - PrefabBudget);

            var rows = new List<PropRow>(prefabPaths.Count);
            for (var i = 0; i < prefabPaths.Count; i++)
                rows.Add(Measure(prefabPaths[i]));

            var buildingCensus = CensusBuildings();
            var materialCensus = CensusMaterials(rows);
            var exposure = MeasureBuildingExposure();

            WriteReport(Summarize(root, prefabPaths.Count, truncated, rows, buildingCensus, materialCensus, exposure));
            WriteCsv(rows);

            return EditorJobResult.Success(
                "measured=" + rows.Count +
                " withLod=" + Count(rows, r => r.LodGroups > 0) +
                " unreadableMeshes=" + Count(rows, r => r.UnreadableMeshes > 0) +
                " report=" + ReportRelativePath);
        }



        // ---------------------------------------------------------------- reporting

        private static string Summarize(string root, int measured, bool truncated, List<PropRow> rows,
            List<string> buildingCensus, List<string> materialCensus, List<string> exposure)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;

            sb.AppendLine("prop LOD / performance audit");
            sb.AppendLine("root            : " + root);
            sb.AppendLine("prefabs measured: " + measured + (truncated ? " (TRUNCATED at budget)" : ""));
            sb.AppendLine("measured at     : " + DateTime.UtcNow.ToString("o", inv));
            sb.AppendLine();

            long vertices = 0, triangles = 0;
            var materialHistogram = new int[9];
            var triangleBuckets = new int[6];

            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                vertices += r.Vertices;
                triangles += r.Triangles;
                materialHistogram[Mathf.Clamp(r.Materials, 0, 8)]++;
                triangleBuckets[TriangleBucket(r.Triangles)]++;
            }

            sb.AppendLine("--- coverage ---");
            sb.AppendLine("with LODGroup    : " + Count(rows, r => r.LodGroups > 0) + " / " + rows.Count);
            sb.AppendLine("with snap sockets: " + Count(rows, r => r.SocketCount > 0) + " / " + rows.Count);
            sb.AppendLine("with colliders   : " + Count(rows, r => r.Colliders > 0) + " / " + rows.Count);
            sb.AppendLine("with errors      : " + Count(rows, r => !string.IsNullOrEmpty(r.Error)));
            sb.AppendLine("total vertices   : " + vertices.ToString("N0", inv));
            sb.AppendLine("total triangles  : " + triangles.ToString("N0", inv));
            sb.AppendLine();

            sb.AppendLine("--- material count per prop (draw calls when lit) ---");
            for (var i = 0; i < materialHistogram.Length; i++)
            {
                if (materialHistogram[i] == 0) continue;
                var label = i == 8 ? "8+" : i.ToString(inv);
                sb.AppendLine("  " + label.PadLeft(3) + " material(s): " + materialHistogram[i]);
            }

            sb.AppendLine();
            sb.AppendLine("--- triangle count per prop ---");
            var bucketLabels = new[] { "0 (no mesh)", "1-500", "501-2k", "2k-10k", "10k-50k", "50k+" };
            for (var i = 0; i < triangleBuckets.Length; i++)
                sb.AppendLine("  " + bucketLabels[i].PadRight(12) + ": " + triangleBuckets[i]);

            AppendTop(sb, rows, "heaviest props by triangles", r => r.Triangles, 20);
            AppendTop(sb, rows, "most materials per prop", r => r.Materials, 15);
            AppendTop(sb, rows, "most renderers per prop", r => r.Renderers, 15);

            var unreadable = new List<PropRow>();
            for (var i = 0; i < rows.Count; i++)
                if (rows[i].UnreadableMeshes > 0)
                    unreadable.Add(rows[i]);

            sb.AppendLine();
            sb.AppendLine("--- props with NON-READABLE meshes: " + unreadable.Count + " ---");
            sb.AppendLine("(isReadable=false blocks mesh simplification; it does not block LODGroup authoring,");
            sb.AppendLine(" because an LOD level can reference the SAME mesh with a cheaper material or shadow mode)");
            for (var i = 0; i < unreadable.Count && i < 20; i++)
                sb.AppendLine("  " + unreadable[i].UnreadableMeshes + "  " + ShortPath(unreadable[i].Path));
            if (unreadable.Count > 20) sb.AppendLine("  ... +" + (unreadable.Count - 20) + " more");

            var failed = new List<PropRow>();
            for (var i = 0; i < rows.Count; i++)
                if (!string.IsNullOrEmpty(rows[i].Error))
                    failed.Add(rows[i]);

            if (failed.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("--- load failures ---");
                for (var i = 0; i < failed.Count; i++)
                    sb.AppendLine("  " + failed[i].Path + " :: " + failed[i].Error);
            }

            AppendSection(sb, "EXPOSURE - how many props a building actually carries", exposure);
            AppendSection(sb, "ASSEMBLED BUILDING CENSUS", buildingCensus);
            AppendSection(sb, "MATERIAL / INSTANCING CENSUS", materialCensus);

            return sb.ToString();
        }

        private static void AppendSection(StringBuilder sb, string title, List<string> lines)
        {
            if (lines == null || lines.Count == 0) return;

            sb.AppendLine();
            sb.AppendLine("================================================================");
            sb.AppendLine(title);
            sb.AppendLine("================================================================");
            for (var i = 0; i < lines.Count; i++)
                sb.AppendLine(lines[i]);
        }

        private static void AppendTop(StringBuilder sb, List<PropRow> rows, string title,
            Func<PropRow, int> selector, int take)
        {
            var sorted = new List<PropRow>(rows);
            sorted.Sort((a, b) => selector(b).CompareTo(selector(a)));

            sb.AppendLine();
            sb.AppendLine("--- " + title + " ---");
            for (var i = 0; i < sorted.Count && i < take; i++)
            {
                var r = sorted[i];
                sb.AppendLine("  " + selector(r).ToString("N0", CultureInfo.InvariantCulture).PadLeft(9) +
                              "  mats=" + r.Materials.ToString(CultureInfo.InvariantCulture).PadLeft(2) +
                              " rend=" + r.Renderers.ToString(CultureInfo.InvariantCulture).PadLeft(3) +
                              "  " + ShortPath(r.Path));
            }
        }

        private static int TriangleBucket(int triangles)
        {
            if (triangles <= 0) return 0;
            if (triangles <= 500) return 1;
            if (triangles <= 2000) return 2;
            if (triangles <= 10000) return 3;
            if (triangles <= 50000) return 4;
            return 5;
        }

        private static string ShortPath(string path)
        {
            const string marker = "Props_Per_Room/";
            var at = path.IndexOf(marker, StringComparison.Ordinal);
            return at < 0 ? path : path.Substring(at + marker.Length);
        }

        private static int Count(List<PropRow> rows, Func<PropRow, bool> predicate)
        {
            var total = 0;
            for (var i = 0; i < rows.Count; i++)
                if (predicate(rows[i]))
                    total++;

            return total;
        }

        private static void WriteReport(string text)
        {
            var path = Path.Combine(ProjectRoot(), ReportRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static void WriteCsv(List<PropRow> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("path,lodGroups,renderers,meshRenderers,skinnedMeshes,colliders,meshColliders," +
                          "materials,meshes,vertices,triangles,shadowCasters,unreadableMeshes,sockets," +
                          "largestMesh,largestMeshTris,error");

            var inv = CultureInfo.InvariantCulture;
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                sb.Append(Csv(r.Path)).Append(',')
                    .Append(r.LodGroups).Append(',')
                    .Append(r.Renderers).Append(',')
                    .Append(r.MeshRenderers).Append(',')
                    .Append(r.SkinnedMeshes).Append(',')
                    .Append(r.Colliders).Append(',')
                    .Append(r.MeshColliders).Append(',')
                    .Append(r.Materials).Append(',')
                    .Append(r.Meshes).Append(',')
                    .Append(r.Vertices.ToString(inv)).Append(',')
                    .Append(r.Triangles.ToString(inv)).Append(',')
                    .Append(r.ShadowCasters).Append(',')
                    .Append(r.UnreadableMeshes).Append(',')
                    .Append(r.SocketCount).Append(',')
                    .Append(Csv(r.LargestMesh)).Append(',')
                    .Append(r.LargestMeshTris.ToString(inv)).Append(',')
                    .Append(Csv(r.Error))
                    .AppendLine();
            }

            var path = Path.Combine(ProjectRoot(), CsvRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Csv(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.IndexOfAny(new[] { ',', '"', '\n' }) < 0
                ? value
                : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string ProjectRoot()
        {
            var parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
        }
    }
}
#endif
