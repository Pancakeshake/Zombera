#if UNITY_EDITOR
// Live roof correction hook: collect kit parts, correct them, write Pos/Scale back, optional dumps.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Crafting;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        public static string RoofCorrectionDumpDirectory;

        private static void ApplyRoofCorrections(GameObject root, LayoutPlan plan)
        {
            if (root == null || plan == null) return;
            var parts = RoofPartCollector.Collect(root, plan.ShellPieces, out var transforms);
            Dump(root.name, ".collected.json", parts);
            RoofPartCorrector.Correct(parts);
            Dump(root.name, ".corrected.json", parts);

            var moved = 0;
            var scaled = 0;
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var instance = transforms[i];
                if (Differs(part.Pos, instance.position))
                {
                    instance.position = Vector(part.Pos);
                    moved++;
                }

                if (Differs(part.Scale, instance.localScale))
                {
                    instance.localScale = Vector(part.Scale);
                    scaled++;
                }
            }

            Debug.Log("[RoofCorrection] " + root.name + " parts=" + parts.Count + " moved=" + moved +
                      " scaled=" + scaled);
        }

        private static bool Differs(double[] values, Vector3 current) =>
            Math.Abs(values[0] - current.x) > 1e-9 ||
            Math.Abs(values[1] - current.y) > 1e-9 ||
            Math.Abs(values[2] - current.z) > 1e-9;

        private static Vector3 Vector(double[] values) =>
            new Vector3((float)values[0], (float)values[1], (float)values[2]);

        private static void Dump(string house, string suffix, List<RoofPart> parts)
        {
            var directory = RoofCorrectionDumpDirectory;
            if (string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, house + suffix), Json(house, parts));
        }

        private static string Json(string house, List<RoofPart> parts)
        {
            var builder = new StringBuilder();
            builder.Append("{\"schema\":\"zombera.placed-template/1\",\"house\":\"")
                .Append(MiniJson.Escape(house))
                .Append("\",\"parts\":[");
            for (var i = 0; i < parts.Count; i++)
            {
                if (i > 0) builder.Append(',');
                Part(builder, parts[i]);
            }

            builder.Append("]}");
            return builder.ToString();
        }

        private static void Part(StringBuilder builder, RoofPart part)
        {
            builder.Append("{\"id\":\"").Append(MiniJson.Escape(part.Id ?? ""))
                .Append("\",\"key\":\"").Append(MiniJson.Escape(part.Key ?? ""))
                .Append("\",\"family\":\"").Append(MiniJson.Escape(part.Family ?? ""))
                .Append("\",\"object\":null,\"box\":{\"size\":");
            Numbers(builder, part.Box.Size);
            builder.Append(",\"pivot\":");
            Numbers(builder, part.Box.Pivot);
            builder.Append("},\"scale\":");
            Numbers(builder, part.Scale);
            builder.Append(",\"pos\":");
            Numbers(builder, part.Pos);
            builder.Append(",\"rot\":");
            Numbers(builder, part.Rot);
            builder.Append(",\"bounds\":");
            Numbers(builder, part.Bounds);
            builder.Append(",\"side\":");
            if (part.Side == null) builder.Append("null");
            else builder.Append('"').Append(MiniJson.Escape(part.Side)).Append('"');
            if (part.Roof != null) PartRoof(builder, part.Roof);
            if (part.Profile != null) PartPoints(builder, "profile", part.Profile, 6);
            if (part.Clip != null) PartPoints(builder, "clip", part.Clip, 6);
            builder.Append('}');
        }

        private static void PartRoof(StringBuilder builder, RoofInfo roof)
        {
            builder.Append(",\"roof\":{\"pitch\":");
            Numbers(builder, roof.Pitch);
            builder.Append(",\"lowEdge\":");
            Points(builder, roof.LowEdge, 3);
            builder.Append('}');
        }

        private static void PartPoints(StringBuilder builder, string name, List<double[]> points,
            int digits)
        {
            builder.Append(",\"").Append(name).Append("\":");
            Points(builder, points, digits);
        }

        private static void Points(StringBuilder builder, List<double[]> points, int digits)
        {
            builder.Append('[');
            if (points != null)
                for (var i = 0; i < points.Count; i++)
                {
                    if (i > 0) builder.Append(',');
                    builder.Append('[');
                    Number(builder, Math.Round(points[i][0], digits));
                    builder.Append(',');
                    Number(builder, Math.Round(points[i][1], digits));
                    if (points[i].Length > 2)
                    {
                        builder.Append(',');
                        Number(builder, Math.Round(points[i][2], digits));
                    }

                    builder.Append(']');
                }

            builder.Append(']');
        }

        private static void Numbers(StringBuilder builder, double[] values)
        {
            if (values == null)
            {
                builder.Append("null");
                return;
            }

            builder.Append('[');
            for (var i = 0; i < values.Length; i++)
            {
                if (i > 0) builder.Append(',');
                Number(builder, values[i]);
            }

            builder.Append(']');
        }

        private static void Number(StringBuilder builder, double value) =>
            builder.Append(value.ToString("R", CultureInfo.InvariantCulture));
    }
}
#endif
