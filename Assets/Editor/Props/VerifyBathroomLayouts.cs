#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Audits generated buildings for room-layout placement: for every Bathroom
    ///     <see cref="RoomVolume"/>, does a layout stamp sit inside it, and does all of that stamp's
    ///     geometry stay within the room's own bounds?
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Reads SAVED prefabs, so it can be pointed at a single freshly generated building or sweep the
    ///     whole output folder. Runs as an <see cref="EditorJobQueue"/> job because loading a building
    ///     prefab is slow enough to exceed the Pipeline's 30 s main-thread limit.
    ///     </para>
    ///     <para>
    ///     Measured against the room's OWN <c>boundsMin</c>/<c>boundsMax</c> rather than a recomputed cell
    ///     rectangle, so the audit and the placer agree on the same numbers by construction.
    ///     </para>
    /// </remarks>
    public static class VerifyBathroomLayouts
    {
        private const string BuildingsRoot =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        private const string ReportPath = "artifacts/bathroom-layout-audit.txt";

        /// <summary>Slack for float error and for a fixture authored flush against a wall face.</summary>
        private const float Tolerance = 0.05f;

        /// <summary>Menu entry: sweeps every generated building.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Audit Bathroom Layouts", priority = -496)]
        private static void AuditFromMenu()
        {
            if (EditorJobQueue.TryBeginImmediate("audit bathroom layouts", Run, out var error))
                return;

            EditorUtility.DisplayDialog("Audit Bathroom Layouts", "Refused: " + error, "OK");
        }

        /// <summary>Queues the sweep. Returns the queueing error, or null when accepted.</summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin("audit bathroom layouts", Run, out var error) ? null : error;
        }

        /// <summary>The job body: sweep every generated building.</summary>
        public static EditorJobResult Run()
        {
            var report = new StringBuilder();
            var problems = new StringBuilder();
            var result = new LayoutAuditResult();

            foreach (var path in FindBuildingPrefabs())
                AuditPrefabPath(path, result, report, problems);

            report.Insert(0, result.SummaryLine() + "\n\n");
            WriteReport(report);

            if (result.BathroomsAudited == 0)
                return EditorJobResult.Success(
                    "No Bathroom room-volumes found in any generated building — nothing to audit. " +
                    "Generate a building containing a bathroom, then re-run. Report: " + ReportPath);

            if (problems.Length > 0)
                return EditorJobResult.Failure("Bathroom layout audit FAILED:\n" + problems, report.ToString());

            return EditorJobResult.Success(
                $"Audited {result.BathroomsWithLayout}/{result.BathroomsAudited} bathroom(s): " +
                $"all layout geometry inside its room. Report: {ReportPath}");
        }

        /// <summary>
        ///     Audits one already-generated prefab. Used both by the sweep and by a single-building
        ///     verification run, so there is exactly one definition of "correctly placed".
        /// </summary>
        public static void AuditPrefabPath(
            string path, LayoutAuditResult result, StringBuilder report, StringBuilder problems)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                return;

            var volumes = prefab.GetComponentsInChildren<RoomVolume>(true);
            if (volumes.Length == 0)
                return;

            var stamped = prefab.GetComponentsInChildren<RoomLayoutSet>(true);
            var fixtures = CollectFixtureRenderers(prefab);
            var buildingName = System.IO.Path.GetFileNameWithoutExtension(path);
            var bathrooms = 0;

            foreach (var volume in volumes)
            {
                if (!string.Equals(volume.roomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                bathrooms++;
                result.BathroomsAudited++;

                var min = Vector3.Min(volume.boundsMin, volume.boundsMax);
                var max = Vector3.Max(volume.boundsMin, volume.boundsMax);

                // Two ways a bathroom can be dressed, and the audit must accept both: an AUTHORED layout
                // (one prefab instance, recognised by its RoomLayoutSet marker) or PACKED modules (loose
                // fixtures placed along a wall run). Checking only for the marker made every packed room
                // read as empty, which is what this originally reported.
                var mine = LayoutsInside(stamped, volume);
                var packed = FixturesInside(fixtures, min, max);

                if (mine.Count == 0 && packed.Count == 0)
                {
                    report.AppendLine($"  {buildingName} L{volume.floorIndex}: Bathroom has NO furniture.");
                    continue;
                }

                result.BathroomsWithLayout++;

                var label = $"{buildingName} L{volume.floorIndex}";
                if (mine.Count > 0)
                    foreach (var layout in mine)
                        AuditStamp(layout, volume, buildingName, result, report, problems);

                foreach (var fixture in packed)
                    AuditFixture(fixture, min, max, label, report, problems);
            }

            if (bathrooms == 0)
                report.AppendLine($"  {buildingName}: no Bathroom room-volume; skipped.");
        }

        /// <summary>
        ///     Every renderer belonging to a bathroom fixture, found by the object names the placer gives
        ///     them (<c>&lt;Prefab&gt;_&lt;Room&gt;_L&lt;floor&gt;</c>).
        /// </summary>
        private static List<Transform> CollectFixtureRenderers(GameObject prefab)
        {
            var found = new List<Transform>(16);

            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                var name = t.name;
                if (name.StartsWith("Toilet", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("BathTub", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("BathroomVanity", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("WashBasin", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("ShowerSystem", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("TowelHanger", System.StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("TissueHanger", System.StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(t);
                }
            }

            return found;
        }

        /// <summary>Fixture transforms whose centre sits inside the given room rectangle.</summary>
        private static List<Transform> FixturesInside(List<Transform> fixtures, Vector3 min, Vector3 max)
        {
            var inside = new List<Transform>(8);
            var centre = (min + max) * 0.5f;
            var halfX = (max.x - min.x) * 0.5f + Tolerance;
            var halfZ = (max.z - min.z) * 0.5f + Tolerance;

            foreach (var t in fixtures)
            {
                var p = t.localPosition;
                if (Mathf.Abs(p.x - centre.x) > halfX || Mathf.Abs(p.z - centre.z) > halfZ)
                    continue;

                inside.Add(t);
            }

            return inside;
        }

        /// <summary>Checks one packed fixture's geometry against the room it was placed in.</summary>
        private static void AuditFixture(
            Transform fixture, Vector3 min, Vector3 max, string label,
            StringBuilder report, StringBuilder problems)
        {
            var renderers = fixture.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                problems.AppendLine($"{label}/{fixture.name}: has no renderers.");
                return;
            }

            var b = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            report.AppendLine($"  fixture {fixture.name} " +
                              $"x[{b.min.x:F2}..{b.max.x:F2}] y[{b.min.y:F2}..{b.max.y:F2}] " +
                              $"z[{b.min.z:F2}..{b.max.z:F2}]");

            if (b.min.x < min.x - Tolerance || b.max.x > max.x + Tolerance)
                problems.AppendLine($"{label}/{fixture.name}: geometry escapes the room on X " +
                                   $"({b.min.x:F2}..{b.max.x:F2} vs {min.x:F2}..{max.x:F2}).");

            if (b.min.z < min.z - Tolerance || b.max.z > max.z + Tolerance)
                problems.AppendLine($"{label}/{fixture.name}: geometry escapes the room on Z " +
                                   $"({b.min.z:F2}..{b.max.z:F2} vs {min.z:F2}..{max.z:F2}).");

            if (b.min.y < min.y - Tolerance)
                problems.AppendLine($"{label}/{fixture.name}: sinks below the floor " +
                                   $"(y {b.min.y:F2} vs floor {min.y:F2}).");
        }

        /// <summary>Every generated building prefab, sorted for a stable report.</summary>
        public static List<string> FindBuildingPrefabs()
        {
            var paths = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { BuildingsRoot }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                    paths.Add(path);
            }

            paths.Sort(System.StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        /// <summary>
        ///     The layouts whose centre lies inside the given room volume. Both the label parent and the
        ///     layout container sit at the building root, so <c>localPosition</c> is already the
        ///     building-local coordinate both sides are authored in.
        /// </summary>
        private static List<RoomLayoutSet> LayoutsInside(RoomLayoutSet[] stamped, RoomVolume volume)
        {
            var inside = new List<RoomLayoutSet>(2);
            var min = Vector3.Min(volume.boundsMin, volume.boundsMax);
            var max = Vector3.Max(volume.boundsMin, volume.boundsMax);
            var centre = (min + max) * 0.5f;
            var halfX = (max.x - min.x) * 0.5f + Tolerance;
            var halfZ = (max.z - min.z) * 0.5f + Tolerance;

            foreach (var set in stamped)
            {
                var p = set.transform.localPosition;
                if (Mathf.Abs(p.x - centre.x) > halfX || Mathf.Abs(p.z - centre.z) > halfZ)
                    continue;

                inside.Add(set);
            }

            return inside;
        }

        /// <summary>Checks one stamp's geometry against the room it was placed in.</summary>
        private static void AuditStamp(
            RoomLayoutSet layout, RoomVolume volume, string buildingName,
            LayoutAuditResult result, StringBuilder report, StringBuilder problems)
        {
            var min = Vector3.Min(volume.boundsMin, volume.boundsMax);
            var max = Vector3.Max(volume.boundsMin, volume.boundsMax);
            var label = $"{buildingName} L{volume.floorIndex} '{layout.name}'";

            report.AppendLine("=== " + label + " ===");
            report.AppendLine($"  room x[{min.x:F2}..{max.x:F2}] z[{min.z:F2}..{max.z:F2}] floorY={min.y:F2}");

            var renderers = layout.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                problems.AppendLine(label + ": stamp contains no renderers at all.");
                return;
            }

            var b = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

            report.AppendLine($"  geometry x[{b.min.x:F2}..{b.max.x:F2}] y[{b.min.y:F2}..{b.max.y:F2}] " +
                              $"z[{b.min.z:F2}..{b.max.z:F2}] renderers={renderers.Length}");

            if (b.min.x < min.x - Tolerance || b.max.x > max.x + Tolerance)
                problems.AppendLine($"{label}: geometry escapes the room on X " +
                                   $"({b.min.x:F2}..{b.max.x:F2} vs {min.x:F2}..{max.x:F2}).");

            if (b.min.z < min.z - Tolerance || b.max.z > max.z + Tolerance)
                problems.AppendLine($"{label}: geometry escapes the room on Z " +
                                   $"({b.min.z:F2}..{b.max.z:F2} vs {min.z:F2}..{max.z:F2}).");

            if (b.min.y < min.y - Tolerance)
                problems.AppendLine($"{label}: geometry sinks below the floor " +
                                   $"(y {b.min.y:F2} vs floor {min.y:F2}).");
        }

        /// <summary>Writes the report so a reader does not have to pull it through the console.</summary>
        public static void WriteReport(StringBuilder report)
        {
            var root = System.IO.Directory.GetParent(Application.dataPath);
            if (root == null)
                return;

            var path = System.IO.Path.Combine(root.FullName, ReportPath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, report.ToString());
        }

        /// <summary>Running totals for one audit sweep.</summary>
        public sealed class LayoutAuditResult
        {
            public int BathroomsAudited;
            public int BathroomsWithLayout;

            public string SummaryLine() =>
                $"AUDIT: {BathroomsAudited} Bathroom room-volume(s); " +
                $"{BathroomsWithLayout} received a layout stamp.";
        }
    }
}
#endif
