#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static LayoutRoof ReadLayoutRoof(
            Dictionary<string, object> map, int index, float grid)
        {
            var field = "roofs[" + index + "]";
            var roof = new LayoutRoof
            {
                Id = LayoutOptionalString(map, "id", field) ?? ("R" + index),
                Shape = LayoutString(map, "shape", field),
                EaveY = LayoutFloat(map, "eaveY", field),
                Overhang = LayoutOptionalFloat(map, "overhang", field),
                RaiseWalls = LayoutOptionalBool(map, "raiseWalls", field)
            };
            if (roof.Shape != "hip" && roof.Shape != "gable" && roof.Shape != "skillion")
                throw new LayoutException(field + ".shape",
                    "must be hip, gable or skillion, not '" + roof.Shape + "'");
            var outline = LayoutArray(map, "outline", field);
            for (var i = 0; i < outline.Count; i++)
            {
                var point = LayoutPointOf(outline[i], field + ".outline[" + i + "]");
                CheckGrid(point.X, field + ".outline[" + i + "].x", grid);
                CheckGrid(point.Z, field + ".outline[" + i + "].z", grid);
                roof.Outline.Add(new Vector2(point.X, point.Z));
            }

            if (roof.Outline.Count > 1 &&
                PlanDistance(roof.Outline[0], roof.Outline[roof.Outline.Count - 1]) < 1e-5f)
                roof.Outline.RemoveAt(roof.Outline.Count - 1);
            if (roof.Outline.Count < 3)
                throw new LayoutException(field + ".outline", "needs at least 3 vertices");
            ReadRoofPitch(map, field, roof);
            ReadRoofEaves(map, field, roof);
            roof.Ridges.AddRange(ReadRoofLines(map, "ridges", field));
            roof.Hips.AddRange(ReadRoofLines(map, "hips", field));
            roof.Valleys.AddRange(ReadRoofLines(map, "valleys", field));
            roof.EaveEdges.AddRange(ReadRoofLines(map, "eaveEdges", field));
            roof.BargeEdges.AddRange(ReadRoofLines(map, "bargeEdges", field));
            roof.MeetsWall.AddRange(ReadRoofLines(map, "meetsWall", field));
            ReadGableWalls(map, field, roof);
            if (map.TryGetValue("parapet", out var parapet) && parapet != null)
                roof.Parapet = ReadRoofParapet(parapet, field + ".parapet");
            return roof;
        }

        private static void ReadRoofPitch(
            Dictionary<string, object> map, string field, LayoutRoof roof)
        {
            var ratio = LayoutOptionalArray(map, "pitchRatio", field);
            if (ratio.Count == 2 && ratio[0] is double rise && ratio[1] is double run && run > 1e-6)
            {
                roof.Slope = (float)(rise / run);
                LayoutRatioLabel((float)rise, (float)run, out roof.PitchRise, out roof.PitchRun);
                return;
            }

            if (!map.TryGetValue("pitchDeg", out var node) || node is not double degrees)
                throw new LayoutException(field + ".pitchRatio",
                    "needs pitchRatio [rise, run] or pitchDeg");
            roof.Slope = (float)Math.Tan(degrees * Math.PI / 180.0);
            LayoutRatioLabel(roof.Slope, 1f, out roof.PitchRise, out roof.PitchRun);
        }

        /// <summary>Pitch label for the piece id; whole ratios stay whole, others use a 3-digit run.</summary>
        private static void LayoutRatioLabel(float rise, float run, out int labelRise, out int labelRun)
        {
            if (run > 1e-6f && Math.Abs(rise - Mathf.Round(rise)) < 1e-4f &&
                Math.Abs(run - Mathf.Round(run)) < 1e-4f && rise <= 999f && run <= 999f)
            {
                labelRise = Mathf.RoundToInt(rise);
                labelRun = Mathf.RoundToInt(run);
                return;
            }

            labelRise = Mathf.RoundToInt(Mathf.Abs(rise) * 1000f);
            labelRun = 1000;
            var divisor = Gcd(labelRise, labelRun);
            if (divisor > 1)
            {
                labelRise /= divisor;
                labelRun /= divisor;
            }
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0)
            {
                var next = a % b;
                a = b;
                b = next;
            }

            return Math.Abs(a);
        }

        private static void ReadRoofEaves(
            Dictionary<string, object> map, string field, LayoutRoof roof)
        {
            var list = LayoutOptionalArray(map, "eaves", field);
            for (var i = 0; i < list.Count; i++)
            {
                var eaveField = field + ".eaves[" + i + "]";
                var eave = LayoutObject(list[i], eaveField);
                var a = LayoutPointOf(LayoutArray(eave, "a", eaveField), eaveField + ".a");
                var b = LayoutPointOf(LayoutArray(eave, "b", eaveField), eaveField + ".b");
                roof.Eaves.Add(new LayoutRoofEave
                {
                    A = new Vector2(a.X, a.Z),
                    B = new Vector2(b.X, b.Z),
                    Overhang = LayoutOptionalFloat(eave, "overhang", eaveField),
                    Role = LayoutOptionalString(eave, "role", eaveField)
                });
            }
        }

        private static List<LayoutRoofLine> ReadRoofLines(
            Dictionary<string, object> map, string name, string field)
        {
            var lines = new List<LayoutRoofLine>();
            var list = LayoutOptionalArray(map, name, field);
            for (var i = 0; i < list.Count; i++)
            {
                var lineField = field + "." + name + "[" + i + "]";
                var node = LayoutObject(list[i], lineField);
                lines.Add(new LayoutRoofLine
                {
                    A = LayoutPoint3DOf(LayoutArray(node, "a", lineField), lineField + ".a"),
                    B = LayoutPoint3DOf(LayoutArray(node, "b", lineField), lineField + ".b"),
                    Role = LayoutOptionalString(node, "role", lineField)
                });
            }

            return lines;
        }

        private static Vector3 LayoutPoint3DOf(object node, string field)
        {
            if (node is List<object> list && list.Count == 3 &&
                list[0] is double x && list[1] is double y && list[2] is double z)
                return new Vector3((float)x, (float)y, (float)z);
            throw new LayoutException(field, "must be [x, y, z]");
        }

        private static void ReadGableWalls(
            Dictionary<string, object> map, string field, LayoutRoof roof)
        {
            var list = LayoutOptionalArray(map, "gableWalls", field);
            for (var i = 0; i < list.Count; i++)
            {
                var wallField = field + ".gableWalls[" + i + "]";
                var points = list[i] as List<object>;
                if (points == null || points.Count != 2)
                    throw new LayoutException(wallField, "must be two [x, z] points");
                var a = LayoutPointOf(points[0], wallField + "[0]");
                var b = LayoutPointOf(points[1], wallField + "[1]");
                roof.GableWalls.Add(new[] { new Vector2(a.X, a.Z), new Vector2(b.X, b.Z) });
            }
        }
    }
}
#endif
