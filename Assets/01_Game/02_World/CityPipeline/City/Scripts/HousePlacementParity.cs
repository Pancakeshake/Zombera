// Parity measurement half of HousePlacementPins.VerifyParity, split out so the public pin file stays
// below the repo's 500-line file rule. Editor-only because it instantiates prefabs and reads renderer
// bounds. It works in a PREVIEW scene, sets HideAndDontSave, and destroys every instance: no open
// scene is instantiated into, marked dirty or saved, and no asset is saved.
//
// The live side of the comparison is the PREFAB's hierarchy footprint (renderer localBounds X/Z only,
// the measure the pins were captured with) pushed through the instance's local-to-world XZ affine.
// Renderer world bounds are still measured, but only as per-house evidence in the report: they never
// decide PASS/FAIL.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Zombera.World.City
{
    public static class HousePlacementParity
    {
        private const string SourceFolder =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        private const string ProxyFolder = "Assets/02_Shared/Proxies/Buildings_Complete";
        private const string ParityRelativePath = "artifacts/house-interior/roof-props/pins/parity.txt";
        private const string NegativeControlRelativePath =
            "artifacts/house-interior/roof-props/pins/parity-negative-control.txt";
        private const string NegativeControlHouse = "Residential_1_Bedroom_3x3";
        private const float NegativeControlShiftMeters = 0.002f;

        /// <summary>
        ///     The fill-exact route may scale a placed root by up to 1.15 on either XZ axis. Testing the
        ///     uniform case plus each anisotropic axis proves the pinned route consumes the full affine
        ///     (including scale), not just yaw and translation.
        /// </summary>
        private static readonly Vector3[] Scales =
        {
            Vector3.one,
            new(1.15f, 1f, 1f),
            new(1f, 1f, 1.15f)
        };

        internal static string Verify()
        {
            if (!HousePlacementPins.TryLoad(out var loadError))
                return "REFUSED: " + loadError;

            var table = HousePlacementPins.Table;
            if (table == null ||
                table.Entries.Count != Zombera.Interiors.HousePlacementPinTable.ExpectedEntryCount)
                return "REFUSED: parity needs " +
                       Zombera.Interiors.HousePlacementPinTable.ExpectedEntryCount + " pins, found " +
                       (table != null ? table.Entries.Count : 0);

            if (!UnityEditor.AssetDatabase.IsValidFolder(SourceFolder))
                return "REFUSED: source folder missing: " + SourceFolder;

            var paths = FindPrefabPaths(SourceFolder);
            var proxies = HousePlacementPins.LoadProxyMap(ProxyFolder);
            var totals = new Totals();
            var report = new StringBuilder(4096);
            AppendHeader(report);

            for (var i = 0; i < paths.Count; i++)
                AppendHouse(report, paths[i], table, proxies, totals);

            return Finish(report, totals);
        }

        /// <summary>
        ///     Negative control: shift one house's pinned source and proxy centre X by +2 mm IN MEMORY,
        ///     run the normal comparison, and require it to fail. The pin file, the table and parity.txt
        ///     are never written; only parity-negative-control.txt records the result.
        /// </summary>
        public static string VerifyNegativeControl()
        {
            if (!HousePlacementPins.TryLoad(out var loadError))
                return WriteControl("CONTROL BROKEN load: " + loadError);

            var table = HousePlacementPins.Table;
            if (table == null || !table.TryGet(NegativeControlHouse, out var pin))
                return WriteControl("CONTROL BROKEN no pin for " + NegativeControlHouse);

            var sourcePrefab = FindPrefab(SourceFolder, NegativeControlHouse);
            var proxyPrefab = FindPrefab(ProxyFolder, pin.ProxyName);
            if (sourcePrefab == null || proxyPrefab == null)
                return WriteControl("CONTROL BROKEN prefabs missing for " + NegativeControlHouse);

            var shifted = pin.Clone();
            shifted.Source.CenterOffsetX += NegativeControlShiftMeters;
            shifted.Proxy.CenterOffsetX += NegativeControlShiftMeters;

            var failures = new List<string>();
            var sourceMax = MeasureOne(sourcePrefab, shifted, false, failures, out _, out _, out _);
            var proxyMax = MeasureOne(proxyPrefab, shifted, true, failures, out _, out _, out _);
            var max = Math.Max(sourceMax, proxyMax);
            var stop = HousePlacementPins.ParityStopMeters.ToString("0.######");
            if (failures.Count == 0 && max > HousePlacementPins.ParityStopMeters)
                return WriteControl("CONTROL OK failed-as-expected max=" + max.ToString("R")
                                    + " m > stop=" + stop + " m");

            var reason = failures.Count == 0
                ? "max=" + max.ToString("R") + " m <= stop=" + stop + " m"
                : "failures=" + string.Join(", ", failures);
            return WriteControl("CONTROL BROKEN " + reason);
        }

        internal static float MeasureOne(
            GameObject prefab,
            Zombera.Interiors.HousePlacementPin pin,
            bool useProxy,
            List<string> failures,
            out int nonzero,
            out int comparisons,
            out float worldBoundsMax)
        {
            nonzero = 0;
            comparisons = 0;
            worldBoundsMax = 0f;
            if (!CityBuildingPrefabFootprintUtility.TryMeasureHierarchyFootprint(prefab, out var footprint))
            {
                failures.Add("hierarchy-measure-failed " + prefab.name);
                return float.PositiveInfinity;
            }

            var yaws = Yaws(pin);
            var max = 0f;
            GameObject instance = null;

            // A preview scene has no save path and is not the active scene, so instantiating here cannot
            // dirty World/Boot/World_Gen. The scene is closed in the finally block.
            var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                instance = UnityEditor.PrefabUtility.InstantiatePrefab(prefab, preview) as GameObject;
                if (instance == null)
                {
                    failures.Add("instantiate-failed " + prefab.name);
                    return float.PositiveInfinity;
                }

                instance.hideFlags = HideFlags.HideAndDontSave;
                for (var y = 0; y < yaws.Count; y++)
                {
                    instance.transform.SetPositionAndRotation(
                        new Vector3(37.25f, 0f, -19.75f), Quaternion.Euler(0f, yaws[y], 0f));
                    for (var s = 0; s < Scales.Length; s++)
                    {
                        instance.transform.localScale = Scales[s];
                        var label = Label(prefab.name, yaws[y], Scales[s]);
                        var matrix = instance.transform.localToWorldMatrix;
                        if (!TryComputeLive(footprint, matrix, out var live))
                        {
                            failures.Add("live-measure-failed " + label);
                            continue;
                        }

                        if (!HousePlacementPins.TryComputePinnedBoundsXZ(
                                instance, pin, useProxy, out var pinned))
                        {
                            failures.Add("pin-measure-failed " + label);
                            continue;
                        }

                        var difference = MaxRectDifference(live, pinned);
                        comparisons++;
                        if (difference > 0f)
                            nonzero++;
                        max = Math.Max(max, difference);
                        worldBoundsMax = Math.Max(worldBoundsMax, WorldBoundsDifference(instance, pinned));
                    }
                }
            }
            finally
            {
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
            }

            return max;
        }

        private static string WriteControl(string text)
        {
            TryWriteReport(NegativeControlRelativePath, text + "\n");
            return text;
        }

        private static List<string> FindPrefabPaths(string sourceFolder)
        {
            var guids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { sourceFolder });
            var paths = new List<string>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrWhiteSpace(path) &&
                    !path.Replace('\\', '/').StartsWith(
                        sourceFolder + "/Proxies/", StringComparison.OrdinalIgnoreCase))
                    paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static GameObject FindPrefab(string folder, string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName) || !UnityEditor.AssetDatabase.IsValidFolder(folder))
                return null;

            var guids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null &&
                    string.Equals(prefab.name, prefabName, StringComparison.OrdinalIgnoreCase))
                    return prefab;
            }

            return null;
        }

        private static void AppendHeader(StringBuilder report)
        {
            report.AppendLine("# HousePlacementPins.VerifyParity - unchanged prefabs, before regeneration");
            report.AppendLine("# live = hierarchy footprint (the measure pins were captured with) lifted "
                              + "through the instance local-to-world XZ affine");
            report.AppendLine("# world = renderer.bounds XZ difference vs pinned; evidence only, never "
                              + "decides PASS/FAIL");
            report.AppendLine("# max = largest |live - pinned| over minX/minZ/maxX/maxZ and the tested yaws");
            report.AppendLine("# units: metres; stop threshold: "
                              + HousePlacementPins.ParityStopMeters.ToString("0.######"));
        }

        private static void AppendHouse(
            StringBuilder report,
            string path,
            Zombera.Interiors.HousePlacementPinTable table,
            Dictionary<string, GameObject> proxies,
            Totals totals)
        {
            var sourcePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (sourcePrefab == null || !table.TryGet(sourcePrefab.name, out var pin))
            {
                totals.Failures.Add("missing-pin " + Path.GetFileNameWithoutExtension(path));
                return;
            }

            proxies.TryGetValue(sourcePrefab.name, out var proxyPrefab);
            var sourceMax = MeasureOne(
                sourcePrefab, pin, false, totals.Failures, out var sourceNonzero, out var sourceCount,
                out var sourceWorld);
            totals.Add(sourceMax, sourceNonzero, sourceCount, sourceWorld);

            var proxyMax = -1f;
            var proxyWorld = -1f;
            if (proxyPrefab == null)
            {
                totals.Failures.Add("missing-proxy " + sourcePrefab.name);
            }
            else
            {
                proxyMax = MeasureOne(
                    proxyPrefab, pin, true, totals.Failures, out var proxyNonzero, out var proxyCount,
                    out proxyWorld);
                totals.Add(proxyMax, proxyNonzero, proxyCount, proxyWorld);
            }

            var houseMax = Math.Max(sourceMax, proxyMax);
            report.Append(sourcePrefab.name)
                .Append(" source=").Append(sourceMax.ToString("R"))
                .Append(" proxy=").Append(FormatMax(proxyMax))
                .Append(" worldSource=").Append(sourceWorld.ToString("R"))
                .Append(" worldProxy=").Append(FormatMax(proxyWorld))
                .AppendLine();

            if (houseMax > 0f)
                Debug.Log("[HousePlacementPins] parity " + sourcePrefab.name
                          + " max=" + houseMax.ToString("R") + " m");
            totals.Houses++;
            totals.Prefabs += proxyMax >= 0f ? 2 : 1;
        }

        private static string Finish(StringBuilder report, Totals totals)
        {
            report.AppendLine("# comparisons=" + totals.Comparisons + " nonzero=" + totals.Nonzero
                              + " worldWorst=" + totals.WorldWorst.ToString("R"));
            report.AppendLine("# houses=" + totals.Houses + " prefabs=" + totals.Prefabs
                              + " worst=" + totals.Worst.ToString("R") + " m"
                              + " stop=" + HousePlacementPins.ParityStopMeters.ToString("0.######") + " m");

            var wrote = TryWriteReport(ParityRelativePath, report.ToString());
            if (totals.Failures.Count > 0)
                return "FAIL parity: " + string.Join(", ", totals.Failures);
            if (totals.Worst > HousePlacementPins.ParityStopMeters)
                return "FAIL parity: max=" + totals.Worst.ToString("R") + " m > stop="
                       + HousePlacementPins.ParityStopMeters.ToString("0.######") + " m"
                       + " nonzero=" + totals.Nonzero + "/" + totals.Comparisons
                       + (wrote ? " -> " + ParityRelativePath : "");
            return "PARITY PASS houses=" + totals.Houses + " prefabs=" + totals.Prefabs
                   + " max=" + totals.Worst.ToString("R") + " m"
                   + " nonzero=" + totals.Nonzero + "/" + totals.Comparisons
                   + (wrote ? " -> " + ParityRelativePath : " [report write failed]");
        }

        private static bool TryComputeLive(
            BuildingFootprintInfo footprint, Matrix4x4 matrix, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (!Zombera.Interiors.HousePlacementPinBoundsXZ.TryCompute(
                    footprint.WidthMeters,
                    footprint.DepthMeters,
                    footprint.CenterOffsetXZ.x,
                    footprint.CenterOffsetXZ.y,
                    matrix.m00,
                    matrix.m02,
                    matrix.m03,
                    matrix.m20,
                    matrix.m22,
                    matrix.m23,
                    out var minX,
                    out var minZ,
                    out var maxX,
                    out var maxZ))
                return false;

            boundsXZ = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
            return boundsXZ.width > 0.01f && boundsXZ.height > 0.01f;
        }

        private static float WorldBoundsDifference(GameObject instance, Rect pinned) =>
            CityBuildingPrefabFootprintUtility.TryMeasureWorldBoundsXZ(instance, out var world)
                ? MaxRectDifference(world, pinned)
                : 0f;

        private static bool TryWriteReport(string relativePath, string text)
        {
            try
            {
                var parent = Directory.GetParent(Application.dataPath);
                var root = parent != null ? parent.FullName : Application.dataPath;
                var path = Path.Combine(root, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HousePlacementParity] could not write report: " + exception.Message);
                return false;
            }
        }

        private static string FormatMax(float value) =>
            value < 0f ? "missing" : value.ToString("R");

        private static List<float> Yaws(Zombera.Interiors.HousePlacementPin pin)
        {
            var yaws = new List<float> { 0f, 90f, 180f, 270f };
            var door = pin != null ? pin.DoorYawDegrees : 0f;
            door %= 360f;
            if (door < 0f) door += 360f;
            if (Mathf.Abs(door - Mathf.Round(door / 90f) * 90f) > 0.01f)
            {
                // Placement composes the four road faces with this yaw, so a non-cardinal pin is
                // a real case even though today's generator only stamps multiples of 90.
                for (var q = 0; q < 4; q++)
                    yaws.Add((door + q * 90f) % 360f);
            }

            return yaws;
        }

        private static string Label(string prefabName, float yaw, Vector3 scale) =>
            prefabName + "@" + yaw.ToString("0.###") + "@s"
            + scale.x.ToString("0.###") + "x" + scale.z.ToString("0.###");

        private static float MaxRectDifference(Rect a, Rect b) => Mathf.Max(
            Mathf.Max(Mathf.Abs(a.xMin - b.xMin), Mathf.Abs(a.yMin - b.yMin)),
            Mathf.Max(Mathf.Abs(a.xMax - b.xMax), Mathf.Abs(a.yMax - b.yMax)));

        private sealed class Totals
        {
            public readonly List<string> Failures = new();
            public int Houses;
            public int Prefabs;
            public int Comparisons;
            public int Nonzero;
            public float Worst;
            public float WorldWorst;

            public void Add(float max, int nonzero, int comparisons, float world)
            {
                Comparisons += comparisons;
                Nonzero += nonzero;
                Worst = Math.Max(Worst, max);
                WorldWorst = Math.Max(WorldWorst, world);
            }
        }
    }
}
#endif
