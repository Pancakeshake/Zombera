#if UNITY_EDITOR
// Engine-free template math: the exact BuildWriter ids, family and box-bounds rules.
using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.Editor
{
    internal static class RoofPartTemplateMath
    {
        private static readonly (string Token, string Family, bool Starts)[] _families =
        {
            ("ceiling", "ceiling", false),
            ("wall_ext", "wall_ext", false),
            ("wall_int", "wall_int", false),
            ("roof_ridge", "roof_ridge", false),
            ("roof ridge", "roof_ridge", false),
            ("roof_trapezoid", "roof_trapezoid", false),
            ("roof trapezoid", "roof_trapezoid", false),
            ("gable_infill", "gable_infill", false),
            ("gableinfill", "gable_infill", false),
            ("gable", "roof_gable", false),
            ("roof_cut", "roof_cut", false),
            ("ridge_cap", "roof_ridge", false),
            ("ridgecap", "roof_ridge", false),
            ("hip_cap", "roof_hip", false),
            ("hipcap", "roof_hip", false),
            ("valley", "roof_valley", false),
            ("fascia", "roof_fascia", false),
            ("barge", "roof_barge", false),
            ("flashing", "roof_flashing", false),
            ("roof_panel", "roof_panel", false),
            ("roof panel", "roof_panel", false),
            ("roof_flat", "roof_flat", false),
            ("roofflat", "roof_flat", false),
            ("roof", "roof_other", false),
            ("gutter bracket", "gutter", false),
            ("gutter", "gutter", false),
            ("downpipe", "gutter", false),
            ("fusebox", "fuse_box", false),
            ("fuse box", "fuse_box", false),
            ("intwall_doorframe", "wall_door", false),
            ("doorway", "wall_door", false),
            ("doorframe", "wall_door", false),
            ("door_", "door", true),
            (" door_", "door", false),
            ("window_modular", "window_trim", false),
            ("window_moulding", "window_trim", false),
            ("window moulding", "window_trim", false),
            ("window", "wall_window", false),
            ("stair", "stair", false),
            ("foundation", "foundation", false),
            ("rail", "rail", false),
            ("post", "post", false),
            ("step", "steps", false),
            ("deck", "deck", false),
            ("floor", "floor", false),
            ("arch", "arch", false),
            ("parapet", "wall", false),
            ("wall", "wall", false),
            ("partition", "wall", false)
        };

        // BuildWriter.FamilyOf, same order and strings.
        public static string FamilyOf(string instanceName, string assetPath)
        {
            var name = instanceName ?? string.Empty;
            var file = Path.GetFileNameWithoutExtension(assetPath ?? string.Empty);
            var text = (name + " " + file).ToLowerInvariant();
            foreach (var rule in _families)
                if (rule.Starts
                        ? text.StartsWith(rule.Token, StringComparison.Ordinal)
                        : text.Contains(rule.Token))
                    return rule.Family;
            return "kit";
        }

        // TemplateBox.Bounds with Unity's float arithmetic and 6-decimal rounding.
        public static double[] BoxBounds(double[] size, double[] pivot, double[] scale, double[] pos,
            double[] rot)
        {
            var loX = -(float)pivot[0];
            var loY = -(float)pivot[1];
            var loZ = -(float)pivot[2];
            var hiX = (float)size[0] - (float)pivot[0];
            var hiY = (float)size[1] - (float)pivot[1];
            var hiZ = (float)size[2] - (float)pivot[2];
            var minX = float.MaxValue;
            var minY = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxY = float.MinValue;
            var maxZ = float.MinValue;
            for (var mask = 0; mask < 8; mask++)
            {
                var x = (mask & 1) == 0 ? loX : hiX;
                var y = (mask & 2) == 0 ? loY : hiY;
                var z = (mask & 4) == 0 ? loZ : hiZ;
                Rotate(rot, x * (float)scale[0], y * (float)scale[1], z * (float)scale[2],
                    out var wx, out var wy, out var wz);
                wx += (float)pos[0];
                wy += (float)pos[1];
                wz += (float)pos[2];
                if (wx < minX) minX = wx;
                if (wy < minY) minY = wy;
                if (wz < minZ) minZ = wz;
                if (wx > maxX) maxX = wx;
                if (wy > maxY) maxY = wy;
                if (wz > maxZ) maxZ = wz;
            }

            return new[]
            {
                Round(minX), Round(minY), Round(minZ),
                Round(maxX), Round(maxY), Round(maxZ)
            };
        }

        // Unity's native Quaternion * Vector3 (t-vector form), kept in float and in its operation order.
        private static void Rotate(double[] rot, float vx, float vy, float vz,
            out float ox, out float oy, out float oz)
        {
            var x = (float)rot[0];
            var y = (float)rot[1];
            var z = (float)rot[2];
            var w = (float)rot[3];
            var tx = 2f * (y * vz - z * vy);
            var ty = 2f * (z * vx - x * vz);
            var tz = 2f * (x * vy - y * vx);
            ox = vx + w * tx + (y * tz - z * ty);
            oy = vy + w * ty + (z * tx - x * tz);
            oz = vz + w * tz + (x * ty - y * tx);
        }

        // Adds the writer's duplicate suffixes in instantiation order.
        public static void AssignIds(List<string> paths)
        {
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < paths.Count; i++)
            {
                var id = paths[i];
                if (ids.TryGetValue(id, out var seen))
                {
                    ids[id] = seen + 1;
                    paths[i] = id + "~" + (seen + 1);
                }
                else
                {
                    ids[id] = 1;
                }
            }
        }

        public static void SortByIdOrdinal(List<RoofPart> parts)
        {
            parts.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        }

        internal static double Round(float value)
        {
            var rounded = Math.Round(value, 6);
            return rounded == 0 ? 0.0 : rounded;
        }
    }
}
#endif
