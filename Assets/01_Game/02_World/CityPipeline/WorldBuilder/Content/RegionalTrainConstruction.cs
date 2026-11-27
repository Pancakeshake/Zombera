using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Station and railway surfaces share the same three-dimensional path used for vehicle motion.
    public static class RegionalTrainConstruction
    {
        public static IReadOnlyList<RegionalBuiltPart> Plan(IReadOnlyList<RegionalRailService> services)
        {
            var parts = new List<RegionalBuiltPart>();
            if (services == null)
                return parts;
            var stations = new HashSet<ulong>();
            foreach (var service in services)
            {
                if (!service.HasPhysicalVehicle)
                    continue;
                if (stations.Add(service.FromStationId))
                    AddStation(service.FromAccess, parts);
                if (stations.Add(service.ToStationId))
                    AddStation(service.ToAccess, parts);
                AddTrack(service, parts);
            }
            return parts;
        }

        private static void AddStation(RegionalRailAccess access, List<RegionalBuiltPart> parts)
        {
            var outline = RegionalTrainLayout.PlatformOutline(access);
            var position = access.BoardingPosition;
            var deck = new Vector3[4];
            for (var i = 0; i < deck.Length; i++)
                deck[i] = RegionalTrainLayout.AtHeight(outline[i], position.y);
            AddDeck(access.StationId, "RailPlatform", deck, parts);
            AddStrip(access.StationId, "RailStationWalk", access.ApproachPath, 1.25f, 0f, 0f, parts, true);
            AddShelter(access, parts);
        }

        private static void AddShelter(RegionalRailAccess access, List<RegionalBuiltPart> parts)
        {
            var axis = RegionalTrainLayout.AtHeight(access.PlatformAxis, 0f);
            var outward = (new Vector3(access.BoardingPosition.x, 0f, access.BoardingPosition.z) -
                new Vector3(access.TrackStation.x, 0f, access.TrackStation.z)).normalized;
            var center = access.BoardingPosition + outward * 1.65f + axis * 5f;
            AddPrism(access.StationId, "RailShelter", center + Vector3.up * 2.35f, axis, outward, 3f, 0.82f, 0.18f, parts);
            AddPrism(access.StationId, "RailShelter", center - axis * 2.7f, axis, outward, 0.09f, 0.09f, 2.35f, parts);
            AddPrism(access.StationId, "RailShelter", center + axis * 2.7f, axis, outward, 0.09f, 0.09f, 2.35f, parts);
        }

        private static void AddTrack(RegionalRailService service, List<RegionalBuiltPart> parts)
        {
            var track = RegionalTrainLayout.WithTrackTails(service);
            const int meshSegments = 36;
            for (var first = 0; first < track.Length - 1; first += meshSegments)
            {
                var count = Mathf.Min(meshSegments + 1, track.Length - first);
                var section = new System.ArraySegment<Vector3>(track, first, count);
                AddStrip(service.Id, "RailDeck", section, RegionalTrainLayout.BallastHalfWidthMeters, 0f, -0.17f, parts, true);
                AddStrip(service.Id, "RailHead", section, 0.068f, -RegionalTrainLayout.RailGaugeMeters * 0.5f, 0f, parts);
                AddStrip(service.Id, "RailHead", section, 0.068f, RegionalTrainLayout.RailGaugeMeters * 0.5f, 0f, parts);
                AddSleepers(service.Id, section, parts);
                AddViaductPiers(service, track, first, count, parts);
            }
            foreach (var span in service.RoadOverpasses)
                AddOverpassBeam(service.Id, track, span, parts);
        }

        private static void AddOverpassBeam(ulong id, IReadOnlyList<Vector3> track, WorldRailBridge span,
            List<RegionalBuiltPart> parts)
        {
            var points = new List<Vector3>();
            foreach (var point in track)
                if (span.Contains(RegionalTrainLayout.XZ(point)))
                    points.Add(point);
            if (points.Count < 2)
                return;

            var vertices = new List<Vector3>();
            var faces = new List<int>();
            for (var i = 1; i < points.Count; i++)
                AddOverpassSection(points[i - 1], points[i], vertices, faces);
            parts.Add(new RegionalBuiltPart(id, "RailPier", "Rail overpass deck", vertices.ToArray(), faces.ToArray(), false));
        }

        private static void AddOverpassSection(Vector3 start, Vector3 end, List<Vector3> vertices, List<int> faces)
        {
            var side = new Vector3(start.z - end.z, 0f, end.x - start.x).normalized * 1.95f;
            var a = start - side - Vector3.up * 0.17f;
            var b = start + side - Vector3.up * 0.17f;
            var c = end + side - Vector3.up * 0.17f;
            var d = end - side - Vector3.up * 0.17f;
            var depth = Vector3.up * 0.73f;
            AddQuad(vertices, faces, c, b, b - depth, c - depth);
            AddQuad(vertices, faces, a, d, d - depth, a - depth);
            AddQuad(vertices, faces, d - depth, c - depth, b - depth, a - depth);
        }

        private static void AddViaductPiers(RegionalRailService line, IReadOnlyList<Vector3> track, int first, int count,
            List<RegionalBuiltPart> parts)
        {
            if (line.TrackGroundHeights == null)
                return;
            var last = Mathf.Min(first + count - 1, track.Count - 2);
            for (var i = Mathf.Max(1, first + 1); i <= last; i++)
            {
                var center = track[i];
                var support = IsOverpassBearing(line.RoadOverpasses, RegionalTrainLayout.XZ(center));
                if (!support && (i % 6 != 0 || line.IsRoadOverpass(RegionalTrainLayout.XZ(center))))
                    continue;
                var run = track[i + 1] - track[i - 1];
                var axis = new Vector3(run.x, 0f, run.z).normalized;
                var side = new Vector3(-axis.z, 0f, axis.x);
                var ground = line.TrackGroundHeights[i - 1] - 0.25f;
                var height = center.y - ground - 0.18f;
                if (height < 1.2f)
                    continue;
                AddPrism(line.Id, "RailPier", new Vector3(center.x, ground, center.z), axis, side, 0.75f, 1.35f, height, parts);
            }
        }

        private static bool IsOverpassBearing(IReadOnlyList<WorldRailBridge> spans, Vector2 point)
        {
            foreach (var span in spans)
                if (span.StartXZ == point || span.EndXZ == point)
                    return true;
            return false;
        }

        private static void AddSleepers(ulong id, IReadOnlyList<Vector3> track, List<RegionalBuiltPart> parts)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (var i = 1; i < track.Count; i++)
            {
                var run = track[i] - track[i - 1];
                var length = run.magnitude;
                var axis = run.normalized;
                var side = new Vector3(-axis.z, 0f, axis.x).normalized * 1.08f;
                for (var d = 0.38f; d < length; d += 0.76f)
                {
                    var center = track[i - 1] + axis * d - Vector3.up * 0.07f;
                    var half = axis * 0.10f;
                    AddQuad(vertices, indices, center - half - side, center + half - side,
                        center + half + side, center - half + side);
                }
            }
            if (indices.Count > 0)
                parts.Add(new RegionalBuiltPart(id, "RailSleeper", "Track sleepers", vertices.ToArray(), indices.ToArray(), false));
        }

        private static void AddStrip(ulong id, string kind, IReadOnlyList<Vector3> points, float width,
            float offset, float lift, List<RegionalBuiltPart> parts, bool collidable = false)
        {
            var vertices = new Vector3[points.Count * 2];
            var indices = new int[(points.Count - 1) * 6];
            for (var i = 0; i < points.Count; i++)
            {
                var forward = points[Mathf.Min(points.Count - 1, i + 1)] - points[Mathf.Max(0, i - 1)];
                var side = new Vector3(-forward.z, 0f, forward.x).normalized;
                var center = points[i] + side * offset + Vector3.up * lift;
                vertices[i * 2] = center - side * width;
                vertices[i * 2 + 1] = center + side * width;
                if (i > 0)
                    StripFace(indices, i - 1);
            }
            parts.Add(new RegionalBuiltPart(id, kind, kind, vertices, indices, collidable));
        }

        private static void StripFace(int[] faces, int i)
        {
            var v = i * 2;
            var k = i * 6;
            faces[k] = v;
            faces[k + 1] = v + 1;
            faces[k + 2] = v + 2;
            faces[k + 3] = v + 1;
            faces[k + 4] = v + 3;
            faces[k + 5] = v + 2;
        }

        private static void AddDeck(ulong id, string kind, Vector3[] deck, List<RegionalBuiltPart> parts)
        {
            var upward = Vector3.Cross(deck[1] - deck[0], deck[2] - deck[0]).y >= 0f;
            var indices = upward ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
            parts.Add(new RegionalBuiltPart(id, kind, kind, deck, indices, true));
        }

        private static void AddPrism(ulong id, string kind, Vector3 center, Vector3 axis, Vector3 side,
            float halfLength, float halfWidth, float height, List<RegionalBuiltPart> parts)
        {
            var along = axis * halfLength;
            var across = side * halfWidth;
            var a = center - along - across;
            var b = center + along - across;
            var c = center + along + across;
            var d = center - along + across;
            var up = Vector3.up * height;
            var vertices = new List<Vector3>(20);
            var indices = new List<int>(30);
            if (Vector3.Cross(b - a, c - a).y < 0f)
                (b, d) = (d, b);
            AddQuad(vertices, indices, a + up, b + up, c + up, d + up);
            AddQuad(vertices, indices, b, a, a + up, b + up);
            AddQuad(vertices, indices, c, b, b + up, c + up);
            AddQuad(vertices, indices, d, c, c + up, d + up);
            AddQuad(vertices, indices, a, d, d + up, a + up);
            parts.Add(new RegionalBuiltPart(id, kind, kind, vertices.ToArray(), indices.ToArray(), false));
        }

        private static void AddQuad(List<Vector3> vertices, List<int> indices, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var v = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            indices.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
        }
    }
}
