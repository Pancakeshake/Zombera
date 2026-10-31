using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Brief 29 P2 — the vertical envelope half of the highway carver: the exact slope-limited design bed,
    ///     the hard pins (pad plateaus, tunnel portals, bridge abutments), the structure/no-carve span sets and
    ///     the cut/fill cap resolution. Split out of <c>HighwayCorridorCarver.cs</c> so every source file stays
    ///     under 500 lines; the carve loop itself lives in the main file.
    /// </summary>
    public static partial class HighwayCorridorCarver
    {
        // The offline profile loader skips Unity field initializers, so a non-positive serialized value falls
        // back to the same value as the field's code default. In Unity the initializer supplies it directly.
        private const float DefaultMaxCutMeters = 15f;
        private const float DefaultMaxFillMeters = 6f;

        /// <summary>
        ///     The highway's exact design bed. Ground is the current terrain-follow profile; pads, tunnel portals
        ///     (<see cref="MountainTunnel.EntryWorldY" /> / <see cref="MountainTunnel.ExitWorldY" />) and bridge
        ///     abutments are hard pins, and the cut/fill envelope returns the steepest-legal profile between them.
        ///     Stations with no legal profile are returned in <paramref name="infeasible" /> and are not carved.
        /// </summary>
        public static PolylineHeightProfile BuildCorridorProfile(
            LandformField field,
            RoadPolyline road,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> padAnchors,
            IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings,
            List<HighwayProfileEnvelope.InfeasibleSpan> infeasible)
        {
            var design = BuildCorridorDesign(
                field, road, settings, padAnchors, tunnels, crossings, out var envelope);
            if (design == null || envelope == null)
                return design;

            if (infeasible != null)
                infeasible.AddRange(envelope.Spans);
            return design;
        }

        private static PolylineHeightProfile BuildCorridorDesign(
            LandformField field,
            RoadPolyline road,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> padAnchors,
            IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings,
            out HighwayProfileEnvelope.Result envelope)
        {
            envelope = null;
            if (field == null || road?.pointsXZ == null || road.pointsXZ.Count < 2 || settings == null)
                return null;

            var current = PolylineHeightProfile.Build(
                road.pointsXZ,
                xz => TryResolvePadAnchorHeight(padAnchors, xz, out var padY)
                    ? padY
                    : LandformFieldSampling.SampleBilinear(field, xz.x, xz.y),
                resampleSpacingMeters: Mathf.Max(8f, field.CellSize),
                smoothingIterations: 1,
                maxSlopeDegrees: 0f,
                pinEndpoints: false);
            if (current == null || !current.IsValid)
                return null;

            var step = Mathf.Clamp(Mathf.Max(8f, field.CellSize), 4f, 24f);
            var points = RoadMeshBuilder.ResamplePolyline(road.pointsXZ, step);
            if (points == null || points.Count < 2)
                return current;

            var stations = new float[points.Count];
            var ground = new float[points.Count];
            var pinned = new bool[points.Count];
            var pins = new float[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                if (i > 0)
                    stations[i] = stations[i - 1] + Vector2.Distance(points[i - 1], points[i]);
                ground[i] = current.SampleHeightAlongPath(points[i]);
                if (TryResolvePadAnchorHeight(padAnchors, points[i], out var padY))
                {
                    pinned[i] = true;
                    pins[i] = padY;
                }
            }

            PinStructureStations(points, pinned, pins, ground, road.id, tunnels, crossings);
            envelope = HighwayProfileEnvelope.Solve(
                stations,
                ground,
                pinned,
                pins,
                ResolveMaxCut(settings),
                ResolveMaxFill(settings),
                settings.maxHighwayRoadSlopeDegrees);
            return PolylineHeightProfile.FromHeights(points, envelope.Profile);
        }

        private static void PinStructureStations(
            IReadOnlyList<Vector2> points,
            bool[] pinned,
            float[] pins,
            float[] ground,
            int roadId,
            IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings)
        {
            if (tunnels != null)
            {
                for (var i = 0; i < tunnels.Count; i++)
                {
                    var tunnel = tunnels[i];
                    if (tunnel.RoadId != 0 && tunnel.RoadId != roadId)
                        continue;
                    PinNearestStation(points, pinned, pins, tunnel.EntryXZ, tunnel.EntryWorldY);
                    PinNearestStation(points, pinned, pins, tunnel.ExitXZ, tunnel.ExitWorldY);
                }
            }

            if (crossings == null)
                return;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.RoadId != roadId || crossing.RoadClass != RoadClass.Highway)
                    continue;
                // The abutment is where the deck meets the ground: hold the current bed, do not use the deck Y.
                PinNearestStation(points, pinned, pins, crossing.EntryXZ, float.NaN);
                PinNearestStation(points, pinned, pins, crossing.ExitXZ, float.NaN);
            }

            for (var i = 0; i < pins.Length; i++)
                if (pinned[i] && float.IsNaN(pins[i]))
                    pins[i] = ground[i];
        }

        private static void PinNearestStation(
            IReadOnlyList<Vector2> points, bool[] pinned, float[] pins, Vector2 target, float height)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = Vector2.Distance(points[i], target);
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }

            if (best < 0)
                return;
            pinned[best] = true;
            pins[best] = height;
        }

        private static float ResolveMaxCut(RoadNetworkSettings settings) =>
            settings.maxHighwayCutMeters > 0f ? settings.maxHighwayCutMeters : DefaultMaxCutMeters;

        private static float ResolveMaxFill(RoadNetworkSettings settings) =>
            settings.maxHighwayFillMeters > 0f ? settings.maxHighwayFillMeters : DefaultMaxFillMeters;

        /// <summary>
        ///     Flag every design-bed station whose nearest centreline position lies inside a tunnel bore or a
        ///     bridge deck. The carve then skips a cell when its nearest STATION is flagged, wherever it sits
        ///     laterally in the corridor — exactly the acceptance rule, without also eating the approach beyond
        ///     each portal.
        /// </summary>
        private static bool[] BuildStructureStations(
            IReadOnlyList<Vector2> points,
            int roadId,
            IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings)
        {
            var flags = new bool[points?.Count ?? 0];
            if (points == null || points.Count < 2)
                return flags;

            MarkTunnelStations(flags, points, roadId, tunnels);
            MarkCrossingStations(flags, points, roadId, crossings);
            return flags;
        }

        private static void MarkTunnelStations(
            bool[] flags, IReadOnlyList<Vector2> points, int roadId, IReadOnlyList<MountainTunnel> tunnels)
        {
            if (tunnels == null)
                return;
            for (var i = 0; i < tunnels.Count; i++)
            {
                var tunnel = tunnels[i];
                if (tunnel.RoadId != 0 && tunnel.RoadId != roadId)
                    continue;
                MarkStationSpan(flags, points, tunnel.EntryXZ, tunnel.ExitXZ);
            }
        }

        private static void MarkCrossingStations(
            bool[] flags, IReadOnlyList<Vector2> points, int roadId, IReadOnlyList<WaterCrossing> crossings)
        {
            if (crossings == null)
                return;
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.RoadId == roadId && crossing.RoadClass == RoadClass.Highway)
                    MarkStationSpan(flags, points, crossing.EntryXZ, crossing.ExitXZ);
            }
        }

        private static void MarkStationSpan(
            bool[] flags, IReadOnlyList<Vector2> points, Vector2 entry, Vector2 exit)
        {
            var a = NearestStationIndex(points, entry);
            var b = NearestStationIndex(points, exit);
            if (a < 0 || b < 0)
                return;
            var lo = Mathf.Min(a, b);
            var hi = Mathf.Max(a, b);
            for (var i = lo; i <= hi; i++)
                flags[i] = true;
        }

        private static int NearestStationIndex(IReadOnlyList<Vector2> points, Vector2 target)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = Vector2.Distance(points[i], target);
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }

            return best;
        }
    }
}
