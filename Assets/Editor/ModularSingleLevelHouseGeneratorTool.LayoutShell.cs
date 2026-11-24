#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal sealed class LayoutKitPlacement
        {
            internal string Group;
            internal string Key;
            internal string Name;
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal List<Vector2> Clip;
            internal bool HasBox;
            internal Vector3 BoxSize;
            internal Vector3 BoxPivot;
            internal Vector3 Scale = Vector3.one;
            internal List<Vector2> Profile;
            internal bool HasRoof;
            internal float PitchRise;
            internal float PitchRun;
            internal Vector3 LowEdgeA;
            internal Vector3 LowEdgeB;
        }

        internal sealed class LayoutStair
        {
            internal int FromLevel;
            internal int ToLevel;
            internal string Up;
            internal float Rise;
            internal LayoutRect Rect;
            internal LayoutRect BottomLanding;
            internal LayoutRect TopLanding;
        }

        internal sealed class LayoutPorch
        {
            internal string Id;
            internal string RoofId;
            internal LayoutRect Rect;
            internal float FloorY;
            internal bool Posts;
            internal float PostHeight;
            internal readonly List<LayoutPost> PostPositions = new();
        }

        internal sealed class LayoutPost
        {
            internal float X;
            internal float Z;
        }

        internal sealed class LayoutStep
        {
            internal string Axis;
            internal float Line;
            internal float Start;
            internal float End;
        }

        internal readonly struct LayoutRectEdge
        {
            internal readonly string Axis;
            internal readonly float Line;
            internal readonly float Start;
            internal readonly float End;

            internal LayoutRectEdge(string axis, float line, float start, float end)
            {
                Axis = axis;
                Line = line;
                Start = start;
                End = end;
            }
        }

        private static List<LayoutRectEdge> LayoutEdges(LayoutRect rect) => new()
        {
            new LayoutRectEdge("x", rect.Z0, rect.X0, rect.X1),
            new LayoutRectEdge("x", rect.Z1, rect.X0, rect.X1),
            new LayoutRectEdge("z", rect.X0, rect.Z0, rect.Z1),
            new LayoutRectEdge("z", rect.X1, rect.Z0, rect.Z1)
        };

        private static void AddLayoutPlacement(
            LayoutPlan plan, string group, string key, string name, Vector3 position, Quaternion rotation) =>
            plan.ShellPieces.Add(new LayoutKitPlacement
            {
                Group = group,
                Key = key,
                Name = name,
                Position = position,
                Rotation = rotation
            });

        private static int LayoutCm(float metres) => LayoutTie.Cm(metres);

        private static Quaternion LayoutAxisRotation(string axis) =>
            axis == "x" ? Quaternion.identity : Quaternion.Euler(0f, -90f, 0f);

        /// <summary>True when a wall run on this level fully backs the edge segment.</summary>
        private static bool IsLayoutEdgeAgainstRun(
            LayoutLevelPlan level, string axis, float line, float start, float end)
        {
            foreach (var run in level.Runs)
                if (run.Axis == axis && Math.Abs(run.Line - line) <= 0.011f &&
                    run.Start <= start + 0.011f && run.End >= end - 0.011f)
                    return true;
            return false;
        }

        /// <summary>True when the outline itself backs the edge segment (a porch edge against the house).</summary>
        private static bool IsLayoutEdgeOnOutline(
            LayoutLevel level, string axis, float line, float start, float end)
        {
            for (var i = 0; i < level.Outline.Count; i++)
            {
                var a = level.Outline[i];
                var b = level.Outline[(i + 1) % level.Outline.Count];
                var alongX = Math.Abs(a.Z - b.Z) < 1e-5f;
                var alongZ = Math.Abs(a.X - b.X) < 1e-5f;
                if (!alongX && !alongZ)
                    continue;
                if ((alongX ? "x" : "z") != axis)
                    continue;
                var edgeLine = alongX ? a.Z : a.X;
                var lo = alongX ? Mathf.Min(a.X, b.X) : Mathf.Min(a.Z, b.Z);
                var hi = alongX ? Mathf.Max(a.X, b.X) : Mathf.Max(a.Z, b.Z);
                if (Math.Abs(edgeLine - line) <= 0.011f &&
                    lo <= start + 0.011f && hi >= end - 0.011f)
                    return true;
            }

            return false;
        }

        /// <summary>Open spans after removing the excluded intervals, merged and clipped.</summary>
        private static List<(float A, float B)> SubtractLayoutSpans(
            float start, float end, List<(float A, float B)> excluded)
        {
            var clipped = new List<(float A, float B)>();
            foreach (var span in excluded)
            {
                var a = Mathf.Max(start, span.A);
                var b = Mathf.Min(end, span.B);
                if (b - a > 0.005f)
                    clipped.Add((a, b));
            }

            clipped.Sort((left, right) => left.A.CompareTo(right.A));
            var result = new List<(float A, float B)>();
            var cursor = start;
            foreach (var span in clipped)
            {
                if (span.A > cursor + 0.005f)
                    result.Add((cursor, span.A));
                cursor = Mathf.Max(cursor, span.B);
            }

            if (end > cursor + 0.005f)
                result.Add((cursor, end));
            return result;
        }

        /// <summary>
        ///     One foundation band per ground outline edge or open porch edge, filled greedily from
        ///     <see cref="LayoutPlan.WallWidths"/>. Nothing is scaled.
        /// </summary>
        private static bool TryAddLayoutPlinthRun(
            LayoutPlan plan, string group, string namePrefix, string axis, float line,
            float start, float end, float height, out string error)
        {
            error = null;
            var remaining = end - start;
            if (remaining <= 0.005f)
                return true;
            var heightCm = LayoutCm(height);
            var cursor = start;
            foreach (var size in plan.WallWidths)
            {
                var widthCm = LayoutCm(size);
                while (remaining >= size - 0.005f)
                {
                    var position = axis == "x"
                        ? new Vector3(cursor + size * 0.5f, 0f, line)
                        : new Vector3(line, 0f, cursor + size * 0.5f);
                    AddLayoutPlacement(plan, group,
                        "foundation_w" + widthCm + "_h" + heightCm,
                        namePrefix + "_" + axis + "_" + F(line) + "_" + F(cursor),
                        position, LayoutAxisRotation(axis));
                    cursor += size;
                    remaining -= size;
                }
            }

            if (remaining <= 0.005f)
                return true;
            error = namePrefix + ": cannot fill " + remaining.ToString("0.###") +
                    " m at " + axis + "=" + line + " from the wall width set";
            return false;
        }
    }
}
#endif
