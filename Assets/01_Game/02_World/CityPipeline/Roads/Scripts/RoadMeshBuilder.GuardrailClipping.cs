using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     One paved residential or commercial property entrance mouth along a road edge, used to
    ///     clip roadside guardrail runs and their tapered end terminals cleanly clear of the opening.
    /// </summary>
    public readonly struct RoadsideEntranceOpening
    {
        public readonly Vector2 CenterXZ;
        public readonly float HalfWidthMeters;
        public readonly bool IsCommercial;

        public RoadsideEntranceOpening(Vector2 centerXZ, float halfWidthMeters, bool isCommercial)
        {
            CenterXZ = centerXZ;
            HalfWidthMeters = Mathf.Max(0.5f, halfWidthMeters);
            IsCommercial = isCommercial;
        }

        public static RoadsideEntranceOpening FromDrivewayCrossing(
            SidewalkDrivewayCrossing crossing, bool isCommercial = false)
        {
            var halfW = crossing.RampAlongX
                ? crossing.BoundsXZ.width * 0.5f
                : crossing.BoundsXZ.height * 0.5f;
            var center = crossing.HasStreetEdge ? crossing.StreetEdgeCenterXZ : crossing.BoundsXZ.center;
            return new RoadsideEntranceOpening(center, halfW, isCommercial);
        }

        public static RoadsideEntranceOpening FromDrivewayRequest(
            LotDrivewayRequest request, bool isCommercial = false)
        {
            return new RoadsideEntranceOpening(request.StreetPointXZ, request.WidthMeters * 0.5f, isCommercial);
        }
    }

    /// <summary>
    ///     One clipped roadside guardrail sub-segment whose body and sloped end terminals terminate
    ///     on the verge outside every intersecting driveway opening and curb-cut flare.
    /// </summary>
    public readonly struct ClippedGuardrailSpan
    {
        public readonly float StartMeters;
        public readonly float EndMeters;
        public readonly Vector2 StartPointXZ;
        public readonly Vector2 EndPointXZ;
        public readonly float StartTerminalMeters;
        public readonly float EndTerminalMeters;

        public ClippedGuardrailSpan(
            float startMeters, float endMeters,
            Vector2 startPointXZ, Vector2 endPointXZ,
            float startTerminalMeters, float endTerminalMeters)
        {
            StartMeters = startMeters;
            EndMeters = endMeters;
            StartPointXZ = startPointXZ;
            EndPointXZ = endPointXZ;
            StartTerminalMeters = startTerminalMeters;
            EndTerminalMeters = endTerminalMeters;
        }

        public float LengthMeters => Mathf.Max(0f, EndMeters - StartMeters);
    }

    /// <summary>
    ///     Sub-segment driveway-entrance guardrail clipping for Unity road builds (porting the proven
    ///     Orch <c>RoadMeshStreamBuilder.GuardrailEntrances</c> contract): ensures both guardrail runs
    ///     and their sloped end terminals stay &gt;= 1.5 m clear past every flared driveway mouth.
    /// </summary>
    public static partial class RoadMeshBuilder
    {
        /// <summary>Clearance beyond each driveway opening's outer concrete edge (covers curb flare wings).</summary>
        public const float GuardrailEntranceFlareClearanceMeters = 1.65f;
        /// <summary>Additional along-street opening margin for wider commercial apron flares.</summary>
        public const float CommercialEntranceExtraHalfMeters = 2.45f;
        /// <summary>Length of each sloped guardrail end terminal tapered into the grass verge.</summary>
        public const float GuardrailTerminalLengthMeters = 2.40f;
        /// <summary>Maximum lateral distance from a road-edge polyline for an opening to clip its rail.</summary>
        private const float MaxOpeningEdgeDistMeters = 6.50f;
        /// <summary>Minimum useful surviving rail body length after subtracting entrance clips.</summary>
        private const float MinSurvivingGuardrailBodyMeters = 2.50f;

        /// <summary>
        ///     Clips a roadside guardrail run along <paramref name="edgePolylineXZ"/> against every
        ///     residential and commercial entrance opening, reserving both <paramref name="flareClearanceMeters"/>
        ///     (&gt;= 1.5 m) AND the sloped terminal length on each side of every opening.
        /// </summary>
        public static List<ClippedGuardrailSpan> ClipGuardrailRunAroundEntrances(
            IReadOnlyList<Vector2> edgePolylineXZ,
            float runStartMeters,
            float runEndMeters,
            IReadOnlyList<RoadsideEntranceOpening> openings,
            float flareClearanceMeters = GuardrailEntranceFlareClearanceMeters,
            float terminalLengthMeters = GuardrailTerminalLengthMeters)
        {
            var result = new List<ClippedGuardrailSpan>(4);
            if (edgePolylineXZ == null || edgePolylineXZ.Count < 2 || runEndMeters <= runStartMeters + 0.5f)
                return result;

            var cum = BuildCumulativeLengths(edgePolylineXZ);
            var totalLen = cum[cum.Length - 1];
            var clampedStart = Mathf.Clamp(runStartMeters, 0f, totalLen);
            var clampedEnd = Mathf.Clamp(runEndMeters, clampedStart, totalLen);
            if (clampedEnd - clampedStart < MinSurvivingGuardrailBodyMeters)
                return result;

            var clearM = Mathf.Max(1.5f, flareClearanceMeters);
            var termM = Mathf.Max(0f, terminalLengthMeters);
            var clips = CollectMergedEntranceClips(
                edgePolylineXZ, cum, clampedStart, clampedEnd, openings, clearM, termM);

            if (clips.Count == 0)
            {
                AddClippedSpanIfLongEnough(edgePolylineXZ, cum, clampedStart, clampedEnd, termM, result);
                return result;
            }

            var cursor = clampedStart;
            for (var i = 0; i < clips.Count; i++)
            {
                if (clips[i].A > cursor)
                    AddClippedSpanIfLongEnough(edgePolylineXZ, cum, cursor, clips[i].A, termM, result);
                if (clips[i].B > cursor)
                    cursor = clips[i].B;
            }

            if (clampedEnd > cursor)
                AddClippedSpanIfLongEnough(edgePolylineXZ, cum, cursor, clampedEnd, termM, result);

            return result;
        }

        private static List<(float A, float B)> CollectMergedEntranceClips(
            IReadOnlyList<Vector2> edge, float[] cum, float runStart, float runEnd,
            IReadOnlyList<RoadsideEntranceOpening> openings, float clearM, float termM)
        {
            var raw = new List<(float A, float B)>(8);
            if (openings == null || openings.Count == 0)
                return raw;

            for (var i = 0; i < openings.Count; i++)
            {
                var opening = openings[i];
                if (!TryProjectOpeningOntoEdge(edge, cum, opening.CenterXZ, out var station, out var dist))
                    continue;
                if (dist > MaxOpeningEdgeDistMeters + opening.HalfWidthMeters)
                    continue;

                var extraComm = opening.IsCommercial ? CommercialEntranceExtraHalfMeters : 0f;
                var halfClip = opening.HalfWidthMeters + extraComm + clearM + termM;
                var a = station - halfClip;
                var b = station + halfClip;
                if (b <= runStart + 0.05f || a >= runEnd - 0.05f)
                    continue;

                raw.Add((Mathf.Max(runStart, a), Mathf.Min(runEnd, b)));
            }

            return MergeIntervals(raw);
        }

        private static List<(float A, float B)> MergeIntervals(List<(float A, float B)> raw)
        {
            if (raw.Count <= 1)
                return raw;

            raw.Sort((x, y) => x.A.CompareTo(y.A));
            var merged = new List<(float A, float B)>(raw.Count) { raw[0] };
            for (var i = 1; i < raw.Count; i++)
            {
                var last = merged[merged.Count - 1];
                if (raw[i].A <= last.B + 0.05f)
                    merged[merged.Count - 1] = (last.A, Mathf.Max(last.B, raw[i].B));
                else
                    merged.Add(raw[i]);
            }
            return merged;
        }

        private static void AddClippedSpanIfLongEnough(
            IReadOnlyList<Vector2> edge, float[] cum, float startM, float endM,
            float termM, List<ClippedGuardrailSpan> dst)
        {
            var len = endM - startM;
            if (len < MinSurvivingGuardrailBodyMeters)
                return;

            var effectiveTerm = Mathf.Min(termM, len * 0.25f);
            dst.Add(new ClippedGuardrailSpan(
                startM, endM,
                SampleEdgeAtMeters(edge, cum, startM),
                SampleEdgeAtMeters(edge, cum, endM),
                effectiveTerm, effectiveTerm));
        }

        private static float[] BuildCumulativeLengths(IReadOnlyList<Vector2> pts)
        {
            var cum = new float[pts.Count];
            for (var i = 1; i < pts.Count; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            return cum;
        }

        private static bool TryProjectOpeningOntoEdge(
            IReadOnlyList<Vector2> edge, float[] cum, Vector2 point, out float station, out float distance)
        {
            station = 0f;
            distance = float.MaxValue;
            var bestD2 = float.MaxValue;
            var found = false;

            for (var i = 1; i < edge.Count; i++)
            {
                var a = edge[i - 1];
                var b = edge[i];
                var ab = b - a;
                var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / l2) : 0f;
                var q = a + ab * t;
                var d2 = (point - q).sqrMagnitude;
                if (d2 >= bestD2)
                    continue;

                bestD2 = d2;
                station = cum[i - 1] + (cum[i] - cum[i - 1]) * t;
                found = true;
            }

            if (found)
                distance = Mathf.Sqrt(bestD2);
            return found;
        }

        private static Vector2 SampleEdgeAtMeters(IReadOnlyList<Vector2> edge, float[] cum, float meters)
        {
            if (meters <= 0f)
                return edge[0];
            var last = edge.Count - 1;
            if (meters >= cum[last])
                return edge[last];

            for (var i = 1; i <= last; i++)
            {
                if (cum[i] < meters)
                    continue;
                var span = cum[i] - cum[i - 1];
                var t = span > 1e-5f ? Mathf.Clamp01((meters - cum[i - 1]) / span) : 0f;
                return Vector2.Lerp(edge[i - 1], edge[i], t);
            }
            return edge[last];
        }
    }
}
