#if UNITY_EDITOR
// BandSplineFitProbe.Layout.cs
// The layout-arithmetic half of BandSplineFitProbe: the ring bounds, corner radius and street lines the
// block grid was actually built from, and the block heights that decide whether a ring corner can hold
// the fillet its road has.
//
// Split from BandSplineFitProbe.cs so no one file carries the whole job.

using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Compares the four ring corners and the hand-drawn sidewalk reference splines.</summary>
    public static partial class BandSplineFitProbe
    {
        /// <summary>
        ///     The layout's own ring arithmetic and what it means for the ring's corner blocks.
        /// </summary>
        /// <remarks>
        ///     A ring corner needs a block at least <c>2 * fillet</c> across in BOTH directions, because the
        ///     fillet is clamped to half the block's smaller span. When the grid's outer band is shorter than
        ///     that, the fillet shrinks and its arc centre slides away from the road's — which is the fault
        ///     this probe exists to name, so it is reported as a distance rather than as a radius.
        /// </remarks>
        private static void AppendRingMath(StringBuilder sb, UnityEngine.SceneManagement.Scene scene)
        {
            sb.AppendLine("=== RING ARITHMETIC ===");
            var settings = ResolveSettings(scene);
            var builder = ResolveBuilder(scene);
            var layout = builder != null ? builder.Layout : null;
            if (layout == null)
            {
                sb.AppendLine("  no layout reachable from the bench builder");
                sb.AppendLine();
                return;
            }

            layout.Normalize();
            var resolved = layout.Resolve(CityJunctionBench.BenchLayoutSeed);
            var center = layout.centerXZ;
            var xMin = center.x - resolved.HalfWidthMeters;
            var xMax = center.x + resolved.HalfWidthMeters;
            var zMin = center.y - resolved.HalfDepthMeters;
            var zMax = center.y + resolved.HalfDepthMeters;
            sb.AppendLine("  city rect   X[" + Pad(xMin) + ".." + Pad(xMax) + "]  Z[" + Pad(zMin) + ".." + Pad(zMax) +
                          "]   halfW=" + Pad(resolved.HalfWidthMeters) + " halfD=" + Pad(resolved.HalfDepthMeters));
            sb.AppendLine("  generateStreetGrid=" + layout.generateStreetGrid +
                          "  clipLocalStreetsToArterialRing=" + layout.clipLocalStreetsToArterialRing +
                          "  arteryRingRadiusNorm=" + Pad(layout.arterialRingRadiusNormalized) +
                          "  spacing=" + Pad(layout.streetSpacingMeters) +
                          "  randomizeSpacing=" + layout.randomizeBlockSpacing);

            // The ring bounds the block grid was ACTUALLY built from, and the street lines it was built
            // between, both taken from the generator by REFLECTION. These members are internal to the world
            // assembly and there is no IVT to this one, so reflection is the only way to ask rather than
            // re-derive — and a re-derivation that misses the outward ring push disagrees with the build it
            // is trying to explain.
            if (!TryResolveRingBounds(layout, resolved, center, out var ringX0, out var ringX1, out var ringZ0,
                    out var ringZ1, out var cornerRadius))
            {
                sb.AppendLine("  ring arithmetic unreachable by reflection - cannot report band heights");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("  ring bounds X[" + Pad(ringX0) + ".." + Pad(ringX1) + "]  Z[" + Pad(ringZ0) + ".." +
                          Pad(ringZ1) + "]   cornerRadius=" + Pad(cornerRadius));

            var rowLines = TryBuildStreetLines(zMin, zMax, layout, resolved.Seed, 101);
            var colLines = TryBuildStreetLines(xMin, xMax, layout, resolved.Seed, 303);
            sb.AppendLine("  row lines  " + (rowLines != null ? JoinLines(rowLines) : "(unreachable)"));
            sb.AppendLine("  col lines  " + (colLines != null ? JoinLines(colLines) : "(unreachable)"));

            if (rowLines != null)
            {
                var bottomRow = FirstInside(rowLines, ringZ0, ringZ1);
                var topRow = LastInside(rowLines, ringZ0, ringZ1);
                sb.AppendLine("  bottom band = " + Pad(bottomRow - ringZ0) + " (row " + Pad(bottomRow) +
                              ", ring Z0 " + Pad(ringZ0) + ")");
                sb.AppendLine("  top band    = " + Pad(ringZ1 - topRow) + " (row " + Pad(topRow) +
                              ", ring Z1 " + Pad(ringZ1) + ")");
            }

            var blocks = CityMathBlockLayoutGenerator.LastGeneratedBlocks;
            if (blocks == null)
            {
                sb.AppendLine("  block list unavailable, so band heights cannot be reported");
                sb.AppendLine();
                return;
            }

            var inset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var fillet = Mathf.Max(0.25f, cornerRadius - inset);
            var required = 2f * fillet + 0.1f;
            sb.AppendLine("  districtInset=" + Pad(inset) + "  fillet the corner needs=" + Pad(fillet) +
                          "  so a ring-corner block must be at least " + Pad(required) + " in BOTH directions");

            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (block?.roundedCorners == CityBlockCornerMask.None)
                    continue;

                var rect = block.boundsXZ;
                var clamped = CityNamedAreaOutlineBuilder.ResolveFilletRadius(
                    rect, block.arterialCornerRadiusMeters, inset);
                sb.AppendLine("    block " + block.id + " " + block.roundedCorners.ToString().PadRight(13) + " " +
                              Pad(rect.width) + " x " + Pad(rect.height) + "   rectClampHint=" + Pad(clamped) +
                              (rect.height < required || rect.width < required
                                  ? "   rect is under the needed span, so the outline is filleted against a" +
                                    " rect GROWN on the far sides"
                                  : "   rect can hold the fillet unaided"));
            }

            sb.AppendLine();
        }

        private static string JoinLines(List<float> lines)
        {
            var text = new StringBuilder();
            for (var i = 0; i < lines.Count; i++)
            {
                if (i > 0)
                    text.Append(", ");
                text.Append(lines[i].ToString("F3", CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        /// <summary>
        ///     The ring bounds and corner radius the generator resolved, read by reflection.
        /// </summary>
        /// <remarks>
        ///     Both members are <c>internal</c> to the world assembly, which has no IVT to this editor one, so
        ///     a direct call will not compile. Reflection keeps this probe honest about asking the generator
        ///     rather than reproducing its arithmetic and quietly disagreeing with it.
        /// </remarks>
        private static bool TryResolveRingBounds(CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
            Vector2 center, out float x0, out float x1, out float z0, out float z1, out float cornerRadius)
        {
            x0 = 0f;
            x1 = 0f;
            z0 = 0f;
            z1 = 0f;
            cornerRadius = 0f;

            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var type = typeof(CityMathRoadLayoutGenerator);

            var resolve = type.GetMethod("ResolveEffectiveSquareArterialRingBounds", Flags);
            if (resolve == null)
                return false;

            object[] args = { layout, resolved, center, 0f, 0f, 0f, 0f };
            resolve.Invoke(null, args);
            x0 = (float)args[3];
            x1 = (float)args[4];
            z0 = (float)args[5];
            z1 = (float)args[6];

            var radius = type.GetMethod("ResolveArterialCornerRadius", Flags);
            if (radius == null)
                return false;

            cornerRadius = (float)radius.Invoke(null, new object[] { layout, resolved, x0, x1, z0, z1 });
            return true;
        }

        private static List<float> TryBuildStreetLines(float axisMin, float axisMax, CityMathRoadLayout layout,
            int seed, int salt)
        {
            var method = typeof(CityMathRoadLayoutGenerator).GetMethod("BuildAxisStreetLinesPublic",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null)
                return null;

            return method.Invoke(null, new object[] { axisMin, axisMax, layout, seed, salt }) as List<float>;
        }

        private static float FirstInside(List<float> lines, float min, float max)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i] > min + 0.01f && lines[i] < max - 0.01f)
                    return lines[i];
            }

            return 0f;
        }

        private static float LastInside(List<float> lines, float min, float max)
        {
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                if (lines[i] > min + 0.01f && lines[i] < max - 0.01f)
                    return lines[i];
            }

            return 0f;
        }

        private static CityPrefabRoadNetworkBuilder ResolveBuilder(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var builder = root.GetComponentInChildren<CityPrefabRoadNetworkBuilder>(true);
                if (builder != null)
                    return builder;
            }

            return null;
        }

        private static IReadOnlyList<RoadPolyline> ResolveRoads(UnityEngine.SceneManagement.Scene scene)
        {
            var builder = ResolveBuilder(scene);
            return builder != null ? builder.CachedPolylines : null;
        }

        private static RoadNetworkSettings ResolveSettings(UnityEngine.SceneManagement.Scene scene)
        {
            var builder = ResolveBuilder(scene);
            return builder != null ? builder.HubRoadNetworkSettings : null;
        }

        private static float NearestRoadDistance(Vector2 point, IReadOnlyList<RoadPolyline> roads)
        {
            var best = float.MaxValue;
            if (roads == null)
                return best;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                for (var p = 0; p < road.pointsXZ.Count - 1; p++)
                {
                    var a = road.pointsXZ[p];
                    var b = road.pointsXZ[p + 1];
                    var delta = b - a;
                    var lenSq = delta.sqrMagnitude;
                    var t = lenSq > 0.000001f ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / lenSq) : 0f;
                    best = Mathf.Min(best, Vector2.Distance(point, a + delta * t));
                }
            }

            return best;
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            if (parent.name == name)
                return parent;
            for (var i = 0; i < parent.childCount; i++)
            {
                var hit = FindDeep(parent.GetChild(i), name);
                if (hit != null)
                    return hit;
            }

            return null;
        }

        private static string Pad(float value) => value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif
