#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Builds the hand-authored bathroom room-layout prefabs under
    ///     <c>Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS CODE AND NOT HAND-EDITED YAML. A layout prefab holds nested prefab instances, and
    ///     each child reference in the YAML has to name the source prefab's internal Transform fileID.
    ///     A wrong fileID does not fail loudly — Unity silently drops the child — so hand-authoring these
    ///     is a defect generator. Driving <see cref="PrefabUtility"/> instead makes every child reference
    ///     correct by construction.
    ///     </para>
    ///     <para>
    ///     POSITIONS ARE DERIVED FROM MEASURED BOUNDS, NEVER FROM PIVOTS. The furniture pack places each
    ///     pivot at a different point inside its fixture's geometry, so every position below is computed by
    ///     <see cref="AtBackWall"/> / <see cref="AtRightWall"/> from a measured <c>min</c> recorded in
    ///     <c>artifacts/chosen-fixtures.txt</c>. Two measured traps this avoids, both of which shipped into
    ///     a first draft of these layouts:
    ///     </para>
    ///     <list type="bullet">
    ///     <item><description>
    ///     Six of the seven <c>TissueHanger</c> variants carry geometry roughly 19-47 METRES from their own
    ///     origin (measured). Placing one where it looks right puts it outside the building entirely. Only
    ///     <c>TissueHanger01</c> is usable.
    ///     </description></item>
    ///     <item><description>
    ///     The shower systems hang BELOW their pivot (<c>min.y</c> between -0.29 and -0.62), so the pack
    ///     authors them as wall-mounted heads rather than as floor-standing columns. Placed at y = 0 they
    ///     sink through the floor.
    ///     </description></item>
    ///     </list>
    ///     <para>
    ///     Runs as an <see cref="EditorJobQueue"/> job, not inline: <c>SaveAsPrefabAsset</c> exceeds the
    ///     Pipeline's 30 s main-thread limit, and a direct call is re-queued and re-run by the client.
    ///     </para>
    /// </remarks>
    public static class RoomLayoutPrefabBuilder
    {
        private const string PropsRoot = "Assets/02_Shared/Prefabs/Props Library/Bathroom";
        private const string OutRoot = "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom";
        private const string ReportPath = "artifacts/built-layouts.txt";

        private const int CellSize = 3;

        /// <summary>Inner wall face of a 3 m cell, measured from the cell centre.</summary>
        private const float WallHalf = 1.5f;

        /// <summary>
        ///     Tolerance for the "inside the cell" test. A fixture authored to sit exactly ON a wall face is
        ///     a pass, not a breach, so a tiny positive slack is required or every flush fixture fails.
        /// </summary>
        private const float FitTolerance = 0.02f;

        /// <summary>Menu entry for a human. Queues rather than running inline for the reason above.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Build Bathroom Layouts", priority = -499)]
        private static void BuildFromMenu()
        {
            if (EditorJobQueue.TryBeginImmediate("build bathroom layouts", Run, out var error))
                return;

            EditorUtility.DisplayDialog("Build Bathroom Layouts", "Refused: " + error, "OK");
        }

        /// <summary>Queues the build. Returns the queueing error, or null when accepted.</summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin("build bathroom layouts", Run, out var error) ? null : error;
        }

        /// <summary>The job body. Idempotent: it overwrites the same two prefab paths every run.</summary>
        public static EditorJobResult Run()
        {
            if (!AssetDatabase.IsValidFolder(OutRoot))
                return EditorJobResult.Failure($"Output folder '{OutRoot}' does not exist.");

            var report = new StringBuilder();
            var problems = new StringBuilder();

            var built = 0;
            built += BuildLayout("BathroomLayout_A", "ensuite with tub", 1, 1, "3x3", LayoutTub(), report, problems) ? 1 : 0;
            built += BuildLayout("BathroomLayout_B", "ensuite with walk-in shower", 1, 1, "3x3", LayoutShower(), report, problems) ? 1 : 0;
            built += BuildLayout("BathroomLayout_C", "galley bath, 3x6 m", 1, 2, "3x6", LayoutGalley(), report, problems) ? 1 : 0;

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            WriteReport(report);

            var failures = problems.ToString().Trim();
            if (built == 0)
                return EditorJobResult.Failure("No layouts were built. See " + ReportPath, failures);

            if (failures.Length > 0)
                return EditorJobResult.Failure(
                    "Layouts were built but FAILED validation:\n" + failures, report.ToString());

            return EditorJobResult.Success($"Built and validated {built} layout(s). Report: {ReportPath}");
        }

        /// <summary>One fixture to place: which prefab, its pivot position, and its yaw.</summary>
        private readonly struct Fixture
        {
            internal readonly string Prefab;
            internal readonly Vector3 Pivot;
            internal readonly float Yaw;

            internal Fixture(string prefab, Vector3 pivot, float yaw = 0f)
            {
                Prefab = prefab;
                Pivot = pivot;
                Yaw = yaw;
            }
        }

        // ── Measured bounds of each fixture the layouts use ───────────────────────
        // Source: artifacts/chosen-fixtures.txt (instanced bounds, pivot at origin, no rotation).
        // These are what let a placement say WHERE the geometry goes instead of where the pivot goes.

        private static readonly Bounds Vanity03 = MakeBounds(-0.52f, 0.00f, -0.24f, 0.52f, 0.80f, 0.23f);
        private static readonly Bounds Vanity05 = MakeBounds(-0.52f, 0.00f, -0.27f, 0.52f, 0.89f, 0.23f);
        private static readonly Bounds Basin03 = MakeBounds(-0.30f, 0.00f, -0.23f, 0.30f, 0.33f, 0.29f);
        private static readonly Bounds Basin05 = MakeBounds(-0.26f, -0.01f, -0.26f, 0.26f, 0.42f, 0.33f);
        private static readonly Bounds Toilet01 = MakeBounds(-0.19f, 0.00f, -0.34f, 0.19f, 0.81f, 0.25f);
        private static readonly Bounds Tub03 = MakeBounds(-0.68f, 0.00f, -0.31f, 0.68f, 0.47f, 0.31f);
        private static readonly Bounds Tray06 = MakeBounds(-0.51f, 0.00f, -0.51f, 0.69f, 0.51f, 0.69f);
        private static readonly Bounds Shower01 = MakeBounds(-0.16f, -0.32f, -0.48f, 0.16f, 1.22f, 0.00f);
        private static readonly Bounds Shower03 = MakeBounds(-0.16f, -0.32f, -0.52f, 0.16f, 1.23f, 0.00f);
        private static readonly Bounds Shower04 = MakeBounds(-0.11f, -0.29f, -0.21f, 0.23f, 0.96f, 0.00f);
        private static readonly Bounds Towel03 = MakeBounds(-0.42f, -0.03f, -0.10f, 0.42f, 0.03f, 0.00f);
        private static readonly Bounds Towel04 = MakeBounds(-0.42f, -0.11f, -0.21f, 0.42f, 0.11f, 0.00f);
        private static readonly Bounds Tissue01 = MakeBounds(-0.05f, -0.05f, -0.11f, 0.24f, 0.05f, 0.00f);

        private static Bounds MakeBounds(
            float minX, float minY, float minZ, float maxX, float maxY, float maxZ) =>
            new(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f),
                new Vector3(maxX - minX, maxY - minY, maxZ - minZ));

        /// <summary>
        ///     Pivot for a fixture standing on the floor with its BACK EDGE flush to the <c>-Z</c> back wall.
        /// </summary>
        /// <param name="local">Measured bounds of the unrotated fixture.</param>
        /// <param name="alongX">Where the fixture's CENTRE should sit along the wall.</param>
        /// <param name="wallZ">The back wall's inner face, in layout space.</param>
        /// <remarks>
        ///     <c>z</c> places the geometry's deepest point exactly on the wall and <c>y</c> lifts its lowest
        ///     point to zero. Both come from <c>min</c>, which is the whole point: a fixture whose pivot sits
        ///     at the front of its own geometry would otherwise be pushed half a metre into the room.
        /// </remarks>
        private static Vector3 AtBackWall(in Bounds local, float alongX, float wallZ) =>
            new(alongX, -local.min.y, wallZ - local.min.z);

        /// <summary>
        ///     Pivot for a fixture whose back edge is flush to the <c>+X</c> wall, rotated 90 degrees so its
        ///     back faces <c>+X</c> and it faces into the room.
        /// </summary>
        /// <remarks>
        ///     At yaw 90 the fixture's local <c>-Z</c> back direction maps to world <c>+X</c>, so the depth
        ///     consumed off the wall is <c>-min.z</c>, and its local X extent becomes the world Z extent.
        ///     <paramref name="alongZ"/> is therefore the fixture's CENTRE along Z.
        /// </remarks>
        private static Vector3 AtRightWall(in Bounds local, float alongZ, float wallX) =>
            new(wallX - (-local.min.z), -local.min.y, alongZ);

        /// <summary>
        ///     Ensuite with a tub, authored against the MIN Z wall: the back wall is -Z, so the layout reads
        ///     as a normal bathroom when the stamp is unrotated. Vanity and toilet share the back wall, the
        ///     tub lies along the +X wall with the shower above it, and the accessories sit on the back wall.
        /// </summary>
        private static Fixture[] LayoutTub()
        {
            return new[]
            {
                new Fixture("BathroomVanity03", AtBackWall(Vanity03, 0.58f, -WallHalf)),
                new Fixture("WashBasin03", new Vector3(0.58f, 0.80f, -WallHalf - Vanity03.min.z)),
                new Fixture("Toilet01", AtBackWall(Toilet01, -0.90f, -WallHalf)),
                // Tub length on Z so its 0.62 of depth goes into the room on X and it clears the toilet,
                // whose deepest point is x = -0.71. 1.36 of length fits the 2.2 m usable run.
                new Fixture("BathTub03", AtRightWall(Tub03, 0f, WallHalf), 90f),
                // Shower column over the tub's -Z end, flush to the +X wall. Its local X extent (rotation
                // puts it on world Z) is centred on the placement, hence alongZ = -0.40.
                new Fixture("ShowerSystem03", AtRightWall(Shower03, -0.40f, WallHalf), 90f),
                // Rail at ~1.10-1.32 m: a normal towel height, clear of the tub on both axes.
                new Fixture("TowelHanger04", new Vector3(-0.30f, 1.21f, -WallHalf - Towel04.min.z)),
                // TissueHanger01 ONLY. 02-07 carry geometry tens of metres from their origin.
                new Fixture("TissueHanger01", new Vector3(-0.48f, 0.70f, -WallHalf - Tissue01.min.z)),
            };
        }

        /// <summary>
        ///     Ensuite with a walk-in shower instead of a tub: the freed floor takes a square shower tray in
        ///     the +X / +Z corner, and the same back-wall run for vanity and toilet.
        /// </summary>
        private static Fixture[] LayoutShower()
        {
            return new[]
            {
                new Fixture("BathroomVanity05", AtBackWall(Vanity05, 0.30f, -WallHalf)),
                new Fixture("WashBasin05", new Vector3(0.30f, 0.89f, -WallHalf - Vanity05.min.z)),
                new Fixture("Toilet01", AtBackWall(Toilet01, -0.90f, -WallHalf)),
                // 1.20 square tray whose pivot reaches +0.69 on both axes: centre at 1.5 - 0.69 = 0.81 puts
                // its far edges exactly on both wall faces.
                new Fixture("BathTub06", new Vector3(0.81f, 0f, 0.81f)),
                new Fixture("ShowerSystem04", AtRightWall(Shower04, 0.81f, WallHalf), 90f),
                new Fixture("TowelHanger03", new Vector3(-0.30f, 1.13f, -WallHalf - Towel03.min.z)),
                new Fixture("TissueHanger01", new Vector3(-0.48f, 0.70f, -WallHalf - Tissue01.min.z)),
            };
        }

        /// <summary>
        ///     Galley bath for the measured 1x2-cell (3 x 6 m) room — the most frequent bathroom shape the
        ///     generator produces, and not square, so it is placed UNROTATED on an exact footprint match.
        ///     Everything runs along the back wall with the fixtures spaced across the room's whole depth,
        ///     which is what a narrow bathroom's circulation actually allows.
        /// </summary>
        /// <remarks>
        ///     Authored for the rear (-Z) wall with the doorway in the front (+Z) wall, so the strip of
        ///     floor at +Z stays clear: the audit checks no fixture reaches past z = 2.7, leaving a 0.9 m
        ///     entry zone in a 6 m room.
        /// </remarks>
        private static Fixture[] LayoutGalley()
        {
            // Cells are 3 m, so a 1x2 room is 3 m deep (Z) by 6 m wide (X) here, centred on the origin:
            // x -1.5..1.5 walls read as z, and z -3.0..3.0.
            const float halfDepth = 3f;

            return new[]
            {
                // Toilet nearest the door end. Pulled to -1.20 rather than -0.90 because the tub's own
                // 1.36 m centred at 1.05 reaches back to x 0.37 — measured, after a first pass at -0.90 and
                // 1.10 left only 0.35 m of gap and pushed the tub 0.28 m THROUGH the +X wall.
                new Fixture("Toilet01", AtBackWall(Toilet01, -1.20f, -halfDepth)),
                // Vanity in the middle of the run.
                new Fixture("BathroomVanity03", AtBackWall(Vanity03, 0.20f, -halfDepth)),
                new Fixture("WashBasin03", new Vector3(0.20f, 0.80f, -halfDepth - Vanity03.min.z)),
                // Tub at the far end, still along the back wall (length on X, so unrotated). Its centre is
                // chosen so its FAR EDGE lands on the +X wall rather than by eye: the extent past the pivot
                // on that side is 0.68, so the centre is 1.50 - 0.68 = 0.82. A first pass at 1.10 measured
                // x 0.42..1.78 and pushed the tub 0.28 m through the wall.
                new Fixture("BathTub03", AtBackWall(Tub03, 0.82f, -halfDepth)),
                // Shower over the tub's centre, at the same x.
                new Fixture("ShowerSystem01", new Vector3(0.82f, -Shower01.min.y, -halfDepth - Shower01.min.z)),
                new Fixture("TowelHanger04", new Vector3(-0.30f, 1.21f, -halfDepth - Towel04.min.z)),
                new Fixture("TissueHanger01", new Vector3(-1.20f, 0.70f, -halfDepth - Tissue01.min.z)),
            };
        }

        /// <summary>
        ///     Instantiates the fixtures under a temporary root, attaches the layout descriptor, validates the
        ///     result against the cell, and saves it as a prefab under the room's SIZE folder.
        /// </summary>
        /// <param name="sizeFolder">
        ///     Sub-folder of <see cref="OutRoot"/> holding layouts for one footprint, named
        ///     <c>&lt;cellsX&gt;x&lt;cellsZ&gt;</c>. Layouts are filed per size because a room's furniture set is
        ///     what differs between sizes, and a flat folder makes a 1x1 layout and a 1x2 layout
        ///     indistinguishable at a glance.
        /// </param>
        private static bool BuildLayout(
            string name, string label, int cellsX, int cellsZ, string sizeFolder, Fixture[] fixtures,
            StringBuilder report, StringBuilder problems)
        {
            var scene = new GameObject(name);

            try
            {
                var outFolder = OutRoot + "/" + sizeFolder;
                RoomPropPalette.EnsureFolders(outFolder);

                var placed = 0;
                foreach (var f in fixtures)
                {
                    var path = PropsRoot + "/" + f.Prefab + ".prefab";
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (source == null)
                    {
                        problems.AppendLine(name + ": missing prefab " + path);
                        continue;
                    }

                    var instance = PrefabUtility.InstantiatePrefab(source, scene.transform) as GameObject;
                    if (instance == null)
                    {
                        problems.AppendLine(name + ": could not instance " + path);
                        continue;
                    }

                    instance.name = f.Prefab;
                    instance.transform.localPosition = f.Pivot;
                    instance.transform.localRotation = Quaternion.Euler(0f, f.Yaw, 0f);
                    instance.transform.localScale = Vector3.one;
                    placed++;
                }

                if (placed != fixtures.Length)
                    problems.AppendLine($"{name}: placed {placed} of {fixtures.Length} fixtures.");

                var set = scene.AddComponent<RoomLayoutSet>();
                set.cellsX = cellsX;
                set.cellsZ = cellsZ;
                set.authoredDoorWall = DoorWall.MinZ;
                set.doorClearanceRadius = 1.0f;
                set.footprintMargin = 0.4f;
                set.variantLabel = label;

                ValidateLayout(name, scene, cellsX, cellsZ, report, problems);

                var outPath = outFolder + "/" + name + ".prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(scene, outPath, out var success);
                if (!success || saved == null)
                {
                    problems.AppendLine(name + ": failed to save " + outPath);
                    return false;
                }

                report.AppendLine("  saved " + outPath);
                report.AppendLine();
                return true;
            }
            finally
            {
                Object.DestroyImmediate(scene);
            }
        }

        /// <summary>
        ///     Checks every fixture against the CELL RECTANGLE it is authored for, and reports each violation.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Per CHILD, deliberately. A combined axis-aligned box over all renderers is computed from each
        ///     renderer's own world bounds, so a single fixture whose mesh sits far from its pivot — exactly
        ///     the <c>TissueHanger</c> defect above — inflates the whole layout's box and makes every other
        ///     fixture look wrong too. Checking each child isolates the actual offender.
        ///     </para>
        ///     <para>
        ///     Bounds are derived from the authored cell count, not from a fixed 3x3, so a 1x2 layout is
        ///     checked against its own 3x6 envelope.
        ///     </para>
        /// </remarks>
        private static void ValidateLayout(
            string name, GameObject scene, int cellsX, int cellsZ, StringBuilder report, StringBuilder problems)
        {
            var halfX = cellsX * CellSize * 0.5f;
            var halfZ = cellsZ * CellSize * 0.5f;

            report.AppendLine("=== " + name + " ===");
            report.AppendLine($"  cells={cellsX}x{cellsZ} envelope {cellsX * CellSize}x{cellsZ * CellSize} m");
            report.AppendLine("  children=" + scene.transform.childCount);

            foreach (Transform child in scene.transform)
            {
                var renderers = child.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    problems.AppendLine($"{name}/{child.name}: no renderers at all.");
                    continue;
                }

                var b = renderers[0].bounds;
                for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);

                report.AppendLine("  " + child.name.PadRight(20) + " min=" + F(b.min) + " max=" + F(b.max));

                if (b.min.x < -halfX - FitTolerance || b.max.x > halfX + FitTolerance)
                    problems.AppendLine($"{name}/{child.name}: escapes the envelope on X " +
                                       $"(x {b.min.x:F2}..{b.max.x:F2}, envelope {-halfX:F2}..{halfX:F2}).");

                if (b.min.z < -halfZ - FitTolerance || b.max.z > halfZ + FitTolerance)
                    problems.AppendLine($"{name}/{child.name}: escapes the envelope on Z " +
                                       $"(z {b.min.z:F2}..{b.max.z:F2}, envelope {-halfZ:F2}..{halfZ:F2}).");

                if (b.min.y < -FitTolerance)
                    problems.AppendLine($"{name}/{child.name}: sits BELOW the floor (min.y {b.min.y:F2}).");

                if (b.max.y > CellSize)
                    problems.AppendLine($"{name}/{child.name}: pokes above the ceiling (max.y {b.max.y:F2}).");
            }

            report.AppendLine();
        }

        private static void WriteReport(StringBuilder report)
        {
            var root = Directory.GetParent(Application.dataPath);
            if (root == null)
                return;

            var path = System.IO.Path.Combine(root.FullName, ReportPath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, report.ToString());
        }

        private static string F(Vector3 v) =>
            "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";
    }
}
#endif
