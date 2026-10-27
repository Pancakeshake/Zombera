// Shared helpers for the offline harness: paths, polyline/settings factories, compact case descriptions
// and a pass/fail ledger per invariant (the ledger is what the tests.md report is built from).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal static class TestPaths
    {
        public static string ArtifactRoot
        {
            get
            {
                var overridden = System.Environment.GetEnvironmentVariable("ZOMBERA_OFFLINE_ARTIFACTS");
                return string.IsNullOrWhiteSpace(overridden)
                    ? @"A:\Zombera\artifacts\agent-bridge\grandplan\offline"
                    : overridden;
            }
        }

        public static string SvgDir => System.IO.Path.Combine(ArtifactRoot, "svg");

        public static void EnsureDirs()
        {
            System.IO.Directory.CreateDirectory(SvgDir);
        }
    }

    internal static class Fixtures
    {
        public static TrafficLaneGraphSettings Settings(bool leftHand = true)
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 1.5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = leftHand,
                RoadClassFilter = TrafficRoadClassFilter.All
            };
        }

        public static RoadPolyline Road(
            int id,
            RoadClass roadClass,
            float width,
            params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = roadClass,
                widthMeters = width,
                pointsXZ = new List<Vector2>(points)
            };
        }

        public static string X(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        public static string P(Vector2 p) => "(" + X(p.x) + "," + X(p.y) + ")";

        public static string Describe(IReadOnlyList<RoadPolyline> roads)
        {
            var sb = new StringBuilder();
            if (roads == null)
            {
                sb.Append("roads=null");
                return sb.ToString();
            }

            sb.Append("roads=").Append(roads.Count).Append(' ');
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null)
                {
                    sb.Append("[null] ");
                    continue;
                }

                sb.Append('[').Append(i).Append(':').Append(road.roadClass)
                    .Append(" w=").Append(X(road.widthMeters)).Append(' ');
                if (road.pointsXZ == null)
                {
                    sb.Append("points=null] ");
                    continue;
                }

                for (var p = 0; p < road.pointsXZ.Count; p++)
                {
                    if (p > 0) sb.Append("->");
                    sb.Append(P(road.pointsXZ[p]));
                }

                sb.Append("] ");
            }

            return sb.ToString();
        }

        public static string Describe(LaneCase c)
        {
            return "seed=" + c.Seed + " family=" + c.Family + " " + Describe(c.Roads);
        }
    }

    internal sealed class LaneCase
    {
        public int Seed;
        public string Family;
        public List<RoadPolyline> Roads;
        public TrafficLaneGraphSettings Settings;
        public bool CheckHandedness = true;

        public string Describe()
        {
            return Fixtures.Describe(this);
        }
    }

    internal sealed class CheckLedger
    {
        private readonly Dictionary<string, int> _passed = new();
        private readonly Dictionary<string, int> _failed = new();
        private readonly List<string> _failures = new();

        public IReadOnlyList<string> Failures => _failures;

        public void Check(string invariant, LaneCase c, bool ok, string detail = null)
        {
            if (ok)
            {
                _passed[invariant] = Passed(invariant) + 1;
                return;
            }

            _failed[invariant] = Failed(invariant) + 1;
            var line = invariant + " | " + c.Describe();
            if (!string.IsNullOrEmpty(detail)) line += " | " + detail;
            _failures.Add(line);
        }

        public int Passed(string invariant) => _passed.TryGetValue(invariant, out var n) ? n : 0;

        public int Failed(string invariant) => _failed.TryGetValue(invariant, out var n) ? n : 0;

        public IDictionary<string, int> PassedCounts => _passed;
        public IDictionary<string, int> FailedCounts => _failed;

        public void PrintSummary()
        {
            var keys = new SortedSet<string>(_passed.Keys);
            keys.UnionWith(_failed.Keys);
            foreach (var key in keys)
            {
                TestContext.Progress.WriteLine(
                    $"LEDGER {key} passed={Passed(key)} failed={Failed(key)}");
            }
        }

        public void AssertNoFailures(string group)
        {
            if (_failures.Count == 0) return;

            var shown = Math.Min(_failures.Count, 25);
            var sb = new StringBuilder();
            sb.Append(group).Append(": ").Append(_failures.Count).Append(" invariant failure(s).");
            for (var i = 0; i < shown; i++) sb.Append('\n').Append("  ").Append(_failures[i]);
            if (_failures.Count > shown) sb.Append("\n  ... ").Append(_failures.Count - shown).Append(" more");
            Assert.Fail(sb.ToString());
        }
    }
}
