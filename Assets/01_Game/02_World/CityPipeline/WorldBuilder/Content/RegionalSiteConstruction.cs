using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed class RegionalBuiltPart
    {
        public ulong SiteId { get; }
        public string Kind { get; }
        public string Name { get; }
        public Vector3[] Vertices { get; }
        public int[] Triangles { get; }
        public bool Collidable { get; }

        internal RegionalBuiltPart(ulong siteId, string kind, string name, Vector3[] vertices, int[] triangles,
            bool collidable)
        {
            SiteId = siteId;
            Kind = kind;
            Name = name;
            Vertices = vertices;
            Triangles = triangles;
            Collidable = collidable;
        }
    }

    /// <summary>Builds terrain-fitted surfaces and solid site parts from the approved plan.</summary>
    public static partial class RegionalSiteConstruction
    {
        public const string RootName = "RegionalSites";

        public static IReadOnlyList<RegionalBuiltPart> Plan(IReadOnlyList<RegionalSite> sites, LandformField field) =>
            Plan(sites, field, 0f);

        public static IReadOnlyList<RegionalBuiltPart> Plan(IReadOnlyList<RegionalSite> sites, LandformField field, float seaLevel)
        {
            var result = new List<RegionalBuiltPart>();
            if (sites == null || field == null)
                return result.AsReadOnly();
            foreach (var site in sites)
                BuildSite(site, field, seaLevel, result);
            return result.AsReadOnly();
        }

        private static void BuildSite(RegionalSite site, LandformField field, float seaLevel, List<RegionalBuiltPart> result)
        {
            foreach (var part in site.Parts)
                BuildSitePart(site, part, field, seaLevel, result);
            foreach (var access in site.Access)
                BuildApproach(site.Id, access, field, result);
        }

        private static void BuildSitePart(RegionalSite site, RegionalSitePart part, LandformField field, float seaLevel,
            List<RegionalBuiltPart> result)
        {
            if (part.Outline is not { Count: >= 3 } outline || part.Kind == "UndergroundTank")
                return;
            if (part.Kind == "FerryLanding" && RegionalFerryBoatLayout.TryGetDock(site, out var dock))
            {
                BuildFerryPier(site.Id, dock, field, seaLevel, result);
                return;
            }
            if (part.Kind is "FerryShelter" or "BusStopShelter")
            {
                BuildFerryShelter(site.Id, outline, field, result, part.Kind);
                return;
            }
            var vertices = GroundVertices(outline, field, part.Kind);
            AlignSiteSurface(site, part, field, vertices);
            if (part.Kind == "FerryParkingBay")
                AddParkingBayMarking(site.Id, part.Name, vertices, result);
            else
                BuildSiteSurface(site, part, field, vertices, result);
        }

        private static void AlignSiteSurface(RegionalSite site, RegionalSitePart part, LandformField field, Vector3[] vertices)
        {
            if (part.Kind == "PedestrianCrossing")
                PlaceBridgeDeck(site, field, vertices);
            else if (part.Kind is "Marina" or "FishingPier")
                PlaceWaterfrontDeck(site, field, vertices, part.Kind);
            if (part.SurfaceWorldY.HasValue)
                SetFerryTerminalElevation(vertices, part.SurfaceWorldY.Value, part.Kind);
        }

        private static void BuildSiteSurface(RegionalSite site, RegionalSitePart part, LandformField field,
            Vector3[] vertices, List<RegionalBuiltPart> result)
        {
            var height = StructureHeight(part.Kind);
            var triangles = Face(vertices);
            if (part.Kind == "Canopy")
                BuildCanopy(site.Id, vertices, result, field);
            if (IsEnclosedBuilding(part.Kind) && vertices.Length == 4)
                BuildOpenBuilding(site, ref vertices, triangles, height);
            else if (height > 0f)
                Extrude(ref vertices, triangles, height);
            if (part.Kind == "FerryParking" && part.SurfaceWorldY.HasValue)
                AddFerryParkingSupports(site.Id, vertices, field, result);
            if (part.Kind == "HarborJettyDeck" && vertices.Length == 4)
                AddHarborJettySupports(site.Id, vertices, field, result);
            var solid = part.SurfaceWorldY.HasValue || height > 0f ||
                part.Kind is "PedestrianCrossing" or "FerryLanding" or "Marina" or "FishingPier";
            result.Add(new RegionalBuiltPart(site.Id, part.Kind, part.Name, vertices, triangles.ToArray(), solid));
        }

        private static Vector3[] GroundVertices(IReadOnlyList<Vector2> outline, LandformField field, string kind)
        {
            var vertices = new Vector3[outline.Count];
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] = Ground(field, outline[i], SurfaceOffset(kind));
            return vertices;
        }

        private static float SurfaceOffset(string kind) => kind switch
        {
            "Apron" or "Parking" or "Yard" or "FerryParking" => 0.07f,
            "FerryParkingBay" => 0.15f,
            "Lane" or "FuelDeliveryZone" or "PedRoute" or "CurbCut" => 0.09f,
            "ParkingBay" or "AccessibleBay" or "AccessibleHatch" or "ZebraCrossing" => 0.12f,
            _ => 0.05f
        };

        private static Vector3 Ground(LandformField field, Vector2 point, float offset) =>
            new(point.x, Height(field, point) + offset, point.y);

        private static float Height(LandformField field, Vector2 point) =>
            LandformFieldSampling.SampleBilinear(field, point.x, point.y);

        private static float StructureHeight(string kind) => kind switch
        {
            "Watchtower" => 5f,
            "Barn" or "Warehouse" or "RepairGarage" or "Mill" => 4.5f,
            "GrainSilo" => 7f,
            "Trailhead" => 1.8f,
            _ when IsEnclosedBuilding(kind) => 3.1f,
            "FireLookout" => 6f,
            "Wall" => 2.2f,
            "FuelIsland" => 0.16f,
            "BusBoardingPlatform" => 0.12f,
            "Pump" or "PriceSign" or "AirWater" or "Refuse" => 1.5f,
            "Canopy" => 0.25f,
            _ => 0f
        };

        private static void PlaceBridgeDeck(RegionalSite site, LandformField field, Vector3[] vertices)
        {
            foreach (var access in site.Access)
            {
                if (access.Kind != "FootBridge" || access.PointsXZ is not { Count: >= 2 } banks)
                    continue;
                var start = banks[0];
                var line = banks[^1] - start;
                var from = Height(field, start) + 0.06f;
                var to = Height(field, banks[^1]) + 0.06f;
                for (var i = 0; i < vertices.Length; i++)
                {
                    var t = Vector2.Dot(new Vector2(vertices[i].x, vertices[i].z) - start, line) / line.sqrMagnitude;
                    vertices[i].y = Mathf.Lerp(from, to, t);
                }
                return;
            }
        }

        private static void PlaceWaterfrontDeck(RegionalSite site, LandformField field, Vector3[] vertices, string kind)
        {
            var bank = site.CenterXZ;
            if (kind is "Marina" or "FishingPier")
            {
                foreach (var access in site.Access)
                    if (access.Kind == "FootPath" && access.PointsXZ.Count >= 2)
                        bank = access.PointsXZ[^1];
            }
            var elevation = Height(field, bank) + 0.1f;
            for (var i = 0; i < vertices.Length; i++)
                vertices[i].y = elevation;
        }

        private static List<int> Face(Vector3[] vertices)
        {
            var triangles = new List<int>(3 * (vertices.Length - 2));
            var clockwise = Vector3.Cross(vertices[1] - vertices[0], vertices[2] - vertices[0]).y >= 0f;
            for (var i = 1; i < vertices.Length - 1; i++)
            {
                triangles.Add(0);
                triangles.Add(clockwise ? i : i + 1);
                triangles.Add(clockwise ? i + 1 : i);
            }
            return triangles;
        }

        private static void Extrude(ref Vector3[] vertices, List<int> triangles, float height)
        {
            var count = vertices.Length;
            var clockwise = triangles[1] == 1;
            Array.Resize(ref vertices, count * 2);
            var top = vertices[0].y;
            for (var i = 1; i < count; i++)
                top = Mathf.Max(top, vertices[i].y);
            for (var i = 0; i < count; i++)
            {
                vertices[i + count] = vertices[i];
                vertices[i + count].y = top + height;
                vertices[i].y -= 0.12f;
            }

            for (var i = 0; i < triangles.Count; i++)
                triangles[i] += count;
            for (var i = 0; i < count; i++)
            {
                var next = (i + 1) % count;
                var a = clockwise ? i : next;
                var b = clockwise ? next : i;
                triangles.AddRange(new[] { a, b, b + count, a, b + count, a + count });
            }
        }

        private static void BuildApproach(ulong siteId, RegionalAccess access, LandformField field,
            List<RegionalBuiltPart> result)
        {
            if (access.PointsXZ is not { Count: >= 2 } points || RegionalBusVehicleLayout.IsNetworkTag(access) ||
                access.Kind is "FerryRoute" or "FootBridge" or "FerryBoardwalk")
                return;
            if (access.Kind is "BusBayIn" or "BusBayOut")
            {
                BuildBusBay(siteId, access, field, result);
                return;
            }
            var width = access.Kind switch
            {
                "FootConnector" or "FerryTerminalWalk" or "FerryShelterWalk" or "BusStopWalk" or "HarborJettyWalk" => 2f,
                "FerryDriveway" => 4.5f,
                _ => access.Kind.StartsWith("Foot", StringComparison.Ordinal) ? 1.4f : 4f
            };
            for (var i = 1; i < points.Count; i++)
                BuildApproachSegment(siteId, access.Kind, points[i - 1], points[i], width, field, result,
                    SurfaceStation(access, i - 1), SurfaceStation(access, i));
        }

        private static float? SurfaceStation(RegionalAccess access, int station) =>
            access.SurfaceWorldY != null && station < access.SurfaceWorldY.Count ? access.SurfaceWorldY[station] : null;
        private static void BuildApproachSegment(ulong siteId, string kind, Vector2 start, Vector2 end,
            float width, LandformField field, List<RegionalBuiltPart> result, float? startHeight = null, float? endHeight = null)
        {
            var delta = end - start;
            if (delta.sqrMagnitude < 0.04f)
                return;
            var side = new Vector2(-delta.y, delta.x).normalized * (width * 0.5f);
            var count = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / 3f));
            var vertices = new Vector3[2 * (count + 1)];
            var triangles = new List<int>(count * 6);
            for (var i = 0; i <= count; i++)
            {
                var point = Vector2.Lerp(start, end, (float)i / count);
                vertices[2 * i] = Ground(field, point - side, 0.08f);
                vertices[2 * i + 1] = Ground(field, point + side, 0.08f);
                if (startHeight.HasValue && endHeight.HasValue)
                    vertices[2 * i].y = vertices[2 * i + 1].y = Mathf.Lerp(startHeight.Value, endHeight.Value, (float)i / count);
                if (i < count)
                    triangles.AddRange(new[] { 2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 1, 2 * i + 3, 2 * i + 2 });
            }
            var elevated = startHeight.HasValue && endHeight.HasValue;
            result.Add(new RegionalBuiltPart(siteId, kind, kind, vertices, triangles.ToArray(), elevated));
            if (elevated && kind is "FerryDriveway" or "FerryTerminalWalk" or "HarborJettyWalk")
                AddFerryRampSupports(siteId, vertices, field, result);
        }
    }
}
