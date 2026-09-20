#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Pad rerouting: a city on the river must cost a BEND, not sever the waterway.
    /// </summary>
    /// <remarks>
    ///     Driven through <see cref="HydrologyPadRouting" /> directly rather than through
    ///     <c>HydrologySolver.Solve</c>. The claims worth pinning are "the detour clears the trench it will dig",
    ///     "authored geometry outside the obstructed span survives" and "the same world yields the same detour";
    ///     a world session would add cost without adding to any of them.
    /// </remarks>
    public sealed class HydrologyPadRoutingTests
    {
        private const int Side = 40;
        private const float Cell = 16f;
        private const float LandY = 20f;
        private const int CourseZ = 20;
        private const int FirstCell = 2;
        private const int LastCell = 37;

        // The pad's core lands on x cells 16..23 of the course row: 8 obstructed controls of 36.
        private const int CoreMinX = 16;
        private const int CoreMaxX = 23;

        // Wet half-width + shoulder = 62 m = 4 cells, so the inflated wall reaches 4 cells past the core.
        private const float WetHalfWidth = 30f;
        private const float BankShoulder = 32f;

        private static readonly int RadiusCells =
            Mathf.CeilToInt((WetHalfWidth + BankShoulder) / Cell);

        [Test]
        public void Reroute_MovesOnlyTheObstructedSpanAndKeepsBothEndpoints()
        {
            Build(out var request, out var core, out var course);
            Assert.IsTrue(HydrologyPadRouting.HasBlockedSpan(request.Blocked), "the pad must obstruct the course");

            Assert.IsTrue(HydrologyPadRouting.TryRerouteAll(request, out var routed, out var error), error);

            Assert.AreEqual(course[0], routed.Points[0], "the source control is authored, not routed");
            Assert.AreEqual(
                course[course.Length - 1],
                routed.Points[routed.Points.Length - 1],
                "the mouth control is authored, not routed");

            // Everything upstream of the obstructed span survives with the SAME index, so the authored route
            // leading into the pad is untouched rather than resampled. The span starts at the INFLATED boundary,
            // four cells before the core, not at the core.
            ResolveObstructedSpan(request.Field, core, course, out var first, out var last);
            Assert.Greater(first, 0, "the pad must obstruct interior controls, not the endpoint");
            for (var i = 0; i < first; i++)
                Assert.AreEqual(course[i], routed.Points[i], $"control {i} is upstream of the obstructed span");
            Assert.Less(last, course.Length - 1, "the pad must not reach the downstream endpoint");

            Assert.Greater(
                routed.Points.Length, course.Length,
                "the detour must ADD controls to go around the pad");
            Assert.AreEqual(routed.Points.Length, routed.Widths.Length);
            Assert.AreEqual(routed.Points.Length, routed.Depths.Length);
        }

        [Test]
        public void Reroute_ClearsTheSweptTrenchWidthAroundThePad()
        {
            Build(out var request, out var core, out _);
            Assert.IsTrue(HydrologyPadRouting.TryRerouteAll(request, out var routed, out var error), error);

            var field = request.Field;
            // Preconditions: pin where the core actually lands, so a mis-stated Rect cannot make this test vacuous.
            Assert.IsTrue(core[field.Index(CoreMinX, CourseZ)], "core must cover the course row");
            Assert.IsTrue(core[field.Index(CoreMaxX, CourseZ)], "core must cover the course row");
            Assert.IsFalse(core[field.Index(CoreMinX - 1, CourseZ)], "core must begin at CoreMinX");
            Assert.IsFalse(core[field.Index(CoreMaxX + 1, CourseZ)], "core must end at CoreMaxX");

            var radiusCells = RadiusCells;
            var radiusSq = radiusCells * radiusCells;

            for (var i = 0; i < routed.Points.Length; i++)
            {
                var cell = ToCell(field, routed.Points[i]);
                Assert.IsTrue(InField(field, cell), $"routed control {i} left the grid");
                Assert.IsFalse(
                    core[field.Index(cell.x, cell.y)],
                    $"routed control {i} sits INSIDE a pad core");
                Assert.IsTrue(
                    ClearsEveryCoreCell(core, field, cell, radiusSq),
                    $"routed control {i} at {cell} does not clear the inflated wall around the pad");
            }
        }

        [Test]
        public void Reroute_IsDeterministic()
        {
            Build(out var request, out _, out _);

            Assert.IsTrue(HydrologyPadRouting.TryRerouteAll(request, out var first, out var firstError), firstError);
            Assert.IsTrue(
                HydrologyPadRouting.TryRerouteAll(request, out var second, out var secondError), secondError);

            // The result feeds a fingerprint that decides whether a build mutates the scene, so an unstable
            // detour would show up as a rebuild that never converges.
            CollectionAssert.AreEqual(first.Points, second.Points, "same world, different detour");
            CollectionAssert.AreEqual(first.Widths, second.Widths, "same world, different widths");
            CollectionAssert.AreEqual(first.Depths, second.Depths, "same world, different depths");
        }

        [Test]
        public void Reroute_InterpolatesWidthAcrossTheBend()
        {
            Build(out var request, out _, out _, startWidth: 20f, endWidth: 60f);
            Assert.IsTrue(HydrologyPadRouting.TryRerouteAll(request, out var routed, out var error), error);

            for (var i = 1; i < routed.Widths.Length; i++)
            {
                Assert.GreaterOrEqual(
                    routed.Widths[i] + 0.001f, routed.Widths[i - 1],
                    $"width stepped backwards at control {i}; a bend must not narrow the river");
            }

            Assert.AreEqual(20f, routed.Widths[0], 0.001f);
            Assert.AreEqual(60f, routed.Widths[routed.Widths.Length - 1], 0.001f);
        }

        [Test]
        public void Reroute_FailsCleanlyWhenTheObstructedSpanTouchesAnEndpoint()
        {
            // A second pad over the course's FIRST control. Control 0 carries the source, so there is no upstream
            // geometry to reroute from: the router must refuse rather than move the river's origin, and the caller
            // then falls back to splitting.
            Build(out var request, out _, out _, extraPad: new Rect(24f, 300f, 32f, 56f));

            Assert.IsFalse(HydrologyPadRouting.TryRerouteAll(request, out _, out var error));
            StringAssert.Contains("endpoint", error);
        }

        [Test]
        public void Reroute_DoesNothingWhenNoControlIsObstructed()
        {
            Build(out var request, out _, out _);
            for (var i = 0; i < request.Blocked.Length; i++)
                request.Blocked[i] = false;

            // Null error distinguishes "nothing to do" from "could not do it": the caller must not report a
            // routing failure for a course that never touched a pad.
            Assert.IsFalse(HydrologyPadRouting.TryRerouteAll(request, out _, out var error));
            Assert.IsNull(error);
        }

        /// <summary>A flat field, one pad straddling the course, and the course laid along cell centres.</summary>
        private static void Build(
            out HydrologyPadRouting.RoutingRequest request,
            out bool[] core,
            out Vector2[] course,
            float startWidth = 40f,
            float endWidth = 40f,
            Rect? extraPad = null)
        {
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(Side, Side, Cell, LandY);

            // Plateau spans cell centres x 264..372 and z 240..368; the 16 m prune margin widens that to
            // x cells 16..23 on the course row, and z cells 15..22.
            var pad = new CityFlattenPad(new Rect(276f, 256f, 96f, 96f), LandY, 150f)
            {
                HydrologyPruneMarginMeters = 16f
            };
            var pads = BuildPads(pad, extraPad);
            core = HydrologyPadProtection.BuildMask(
                field, pads, 0f, HydrologyPadProtection.PadFootprint.Core);

            var points = new List<Vector2>();
            var widths = new List<float>();
            var depths = new List<float>();
            var blocked = new List<bool>();
            var span = LastCell - FirstCell;
            for (var x = FirstCell; x <= LastCell; x++)
            {
                points.Add(field.CellCenterXZ(x, CourseZ));
                var t = span > 0 ? (x - FirstCell) / (float)span : 0f;
                widths.Add(Mathf.Lerp(startWidth, endWidth, t));
                depths.Add(4f);
                blocked.Add(core[field.Index(x, CourseZ)]);
            }

            course = points.ToArray();
            request = new HydrologyPadRouting.RoutingRequest(
                field,
                pads,
                core,
                course,
                widths.ToArray(),
                depths.ToArray(),
                blocked.ToArray(),
                WetHalfWidth,
                BankShoulder);
        }

        private static CityFlattenPad[] BuildPads(CityFlattenPad pad, Rect? extraPad)
        {
            if (!extraPad.HasValue)
                return new[] { pad };

            var extra = new CityFlattenPad(extraPad.Value, LandY, 150f)
            {
                HydrologyPruneMarginMeters = 16f
            };
            return new[] { pad, extra };
        }

        /// <summary>
        ///     First and last course index whose own trench would overlap the pad, derived here from cell distance
        ///     rather than by asking the router, so the test cannot agree with a bug by construction.
        /// </summary>
        private static void ResolveObstructedSpan(
            LandformField field, bool[] core, Vector2[] course, out int first, out int last)
        {
            first = -1;
            last = -1;
            var radiusSq = RadiusCells * RadiusCells;
            for (var i = 0; i < course.Length; i++)
            {
                var cell = ToCell(field, course[i]);
                if (!InField(field, cell) || ClearsEveryCoreCell(core, field, cell, radiusSq))
                    continue;
                if (first < 0)
                    first = i;
                last = i;
            }
        }

        private static Vector2Int ToCell(LandformField field, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize),
            Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize));

        private static bool InField(LandformField field, Vector2Int cell) =>
            cell.x >= 0 && cell.y >= 0 && cell.x < field.Width && cell.y < field.Height;

        /// <summary>
        ///     Independently re-derives the clearance the router promises: no core cell within the inflated
        ///     radius, measured as a cell distance rather than by rebuilding the router's own mask.
        /// </summary>
        private static bool ClearsEveryCoreCell(
            bool[] core, LandformField field, Vector2Int cell, int radiusSq)
        {
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    if (!core[field.Index(x, z)])
                        continue;
                    var dx = cell.x - x;
                    var dz = cell.y - z;
                    if (dx * dx + dz * dz <= radiusSq)
                        return false;
                }
            }

            return true;
        }
    }
}
#endif
