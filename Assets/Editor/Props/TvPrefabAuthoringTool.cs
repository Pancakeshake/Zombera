#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Builds the living room's TELEVISION prefab from the model that ships beside the other furniture, and
    ///     gives it the socket a table is stood on.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THERE WAS NO TELEVISION PREFAB. The folder holds <c>SM_Television 1.fbx</c> and nothing that uses it —
    ///     no prefab, no palette entry, no reference anywhere in the project — so "put a socket on the bottom of
    ///     the TV" has nothing to put it on until the prefab exists. This is that step, and it is deliberately
    ///     separate from the socket authoring next door: that tool edits prefabs that are already in the room
    ///     palettes, and running it over a folder that contains a bare <c>.fbx</c> would try to write sockets onto
    ///     an imported model.
    ///     </para>
    ///     <para>
    ///     THE PREFAB IS BUILT THE WAY THE REST OF THE PACK IS: an empty root carrying the name, the transform and
    ///     the sockets, with the model as a child. That is what lets a socket sit at the root and be found by
    ///     <c>prefab.transform.Find</c>, which is what every placer in this project does — and what an imported
    ///     model root cannot offer, because its own transform belongs to the importer.
    ///     </para>
    ///     <para>
    ///     THE NAME FOLLOWS THE PROJECT'S CONVENTION, <c>{Kind}_{X}x{Z}x{Y}_{Colour}</c> in centimetres, with the
    ///     dimensions MEASURED rather than transcribed. Renaming is therefore safe to repeat: the name is a
    ///     statement about the geometry, so it is rebuilt from the geometry every time this runs.
    ///     </para>
    /// </remarks>
    public static class TvPrefabAuthoringTool
    {
        private const string ModelPath =
            "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom/SM_Television 1.fbx";

        private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

        /// <summary>The same band the socket authoring next door uses to find a bottom face.</summary>
        private const float SurfaceBand = 0.03f;

        [MenuItem(MenuPaths.WorldProps + "Build Television Prefab", priority = -879)]
        private static void BuildTelevision()
        {
            Debug.Log(Run());
        }

        public static string Run()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
                return $"[TvPrefabAuthoringTool] '{ModelPath}' did not load.";

            var report = new StringBuilder(2048);

            // Measured on a throwaway copy, because the name depends on the size and the prefab on the name.
            var probe = Object.Instantiate(model);
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Bounds bounds;
            string colour;
            try
            {
                if (!PropSurfaceMap.TryBuild(probe, 64, out var map))
                    return "[TvPrefabAuthoringTool] the model has no geometry to measure.";

                bounds = map.Bounds;
                colour = DescribeColour(probe);
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }

            var name = $"TV_{Cm(bounds.size.x)}x{Cm(bounds.size.z)}x{Cm(bounds.size.y)}_{colour}";
            var path = $"{Folder}/{name}.prefab";

            // Idempotent: a re-run replaces the prefab rather than accumulating sockets or variants.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
                AssetDatabase.DeleteAsset(path);

            var root = new GameObject(name);
            try
            {
                var instance = Object.Instantiate(model);
                instance.name = name + "_model";
                instance.transform.SetParent(root.transform, false);
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;

                if (!PropSurfaceMap.TryBuild(root, 64, out var built))
                {
                    report.AppendLine("  !! the assembled prefab did not measure");
                    return report.ToString();
                }

                if (!built.TryBottomFace(SurfaceBand, out var foot, out var footSize))
                {
                    report.AppendLine("  !! no underside found, so there is nowhere to stand it");
                    return report.ToString();
                }

                WriteSocket(root.transform, PropSnapSockets.SocketBase, foot,
                    Quaternion.LookRotation(Vector3.down, Vector3.forward));

                PrefabUtility.SaveAsPrefabAsset(root, path, out var ok);
                if (!ok)
                {
                    report.AppendLine("  !! save failed");
                    return report.ToString();
                }

                report.AppendLine($"[TvPrefabAuthoringTool] wrote {path}");
                report.AppendLine($"  box X={bounds.size.x:F3} Y={bounds.size.y:F3} Z={bounds.size.z:F3} m " +
                                  $"(colour read as {colour})");
                report.AppendLine($"  {PropSnapSockets.SocketBase} at the centre of its foot: " +
                                  $"{F3(foot)}, foot {footSize.x:F3} x {footSize.y:F3} m");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return report.ToString();
        }

        private static string Cm(float metres) => Mathf.RoundToInt(metres * 100f).ToString("D3");

        private static string F3(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";

        private static void WriteSocket(Transform root, string name, Vector3 localPosition,
            Quaternion localRotation)
        {
            var socket = new GameObject(name).transform;
            socket.SetParent(root, false);
            socket.localPosition = localPosition;
            socket.localRotation = localRotation;
            socket.localScale = Vector3.one;
        }

        /// <summary>
        ///     Names the colour from the average base colour of the model's own materials.
        /// </summary>
        /// <remarks>
        ///     A MEASUREMENT, NOT A LABEL CHOSEN BY HAND, and it prints the value it used so a wrong name can be
        ///     checked rather than argued with. The television is near-black, which the saturated/dark branch
        ///     catches; the neutral branch exists because this tool is the pattern the rest of the pack would
        ///     follow if it were renamed.
        /// </remarks>
        private static string DescribeColour(GameObject model)
        {
            var sum = Vector3.zero;
            var count = 0;

            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null) continue;

                    var tint = material.HasProperty("_BaseColor")
                        ? material.GetColor("_BaseColor")
                        : material.color;

                    if (tint.a <= 0.05f) continue;

                    sum += new Vector3(tint.r, tint.g, tint.b);
                    count++;
                }
            }

            if (count == 0) return "Default";

            var average = sum / count;
            Color.RGBToHSV(new Color(average.x, average.y, average.z), out var hue, out var saturation,
                out var value);

            if (saturation < 0.18f)
            {
                if (value < 0.25f) return "Black";
                return value < 0.55f ? "Grey" : "White";
            }

            var degrees = hue * 360f;
            if (degrees < 15f || degrees >= 345f) return "Red";
            if (degrees < 45f) return "Orange";
            if (degrees < 70f) return "Yellow";
            if (degrees < 165f) return "Green";
            if (degrees < 200f) return "Cyan";
            if (degrees < 260f) return "Blue";
            if (degrees < 300f) return "Purple";
            return "Pink";
        }
    }
}
#endif
