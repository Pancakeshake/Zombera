using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldLandmarkPlanner
    {
        /// <summary>A water tower just outside every town pad, on dry ground and clear of roads.</summary>
        private static void PlanTowers(GridData grid, WorldLandmarkPlannerArgs args, List<LandmarkSite> landmarks)
        {
            for (var s = 0; s < args.CitySites.Count; s++)
            {
                var site = args.CitySites[s];
                if (site == null || (site.SiteType != CitySiteType.Town && site.SiteType != CitySiteType.SmallTown))
                    continue;
                var center = site.CenterXZ;
                var radius = Mathf.Max(site.HalfWidthMeters, site.HalfDepthMeters);
                var found = false;
                for (var e = 0; e < 5 && !found; e++)
                {
                    var ring = radius + 45f + e * 45f;
                    for (var i = 0; i < 24; i++)
                    {
                        var angle = 2f * Mathf.PI * i / 24f;
                        var point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * ring;
                        var cell = grid.CellOf(point);
                        var index = grid.Index(cell.x, cell.y);
                        if (grid.Water[index] || grid.Wet[index] || grid.Heights[index] <= args.SeaLevelWorldY + 2f)
                            continue;
                        if (InPad(args.CityPads, point, 10f) || grid.Slope[index] > 20f) continue;
                        if (NearestRoad(args.Roads, point, out _) < RoadClearanceMeters) continue;
                        landmarks.Add(new LandmarkSite
                        {
                            Kind = LandmarkKind.WaterTower,
                            CenterXZ = point,
                            HeightWorldY = grid.Heights[index]
                        });
                        found = true;
                        break;
                    }
                }
            }
        }

        /// <summary>One dam on the first lake outlet that has dry, road-clear ground beside it.</summary>
        private static void PlanDam(GridData grid, WorldLandmarkPlannerArgs args, List<LandmarkSite> landmarks)
        {
            var lakes = args.Hydrology?.Lakes;
            if (lakes == null) return;
            for (var l = 0; l < lakes.Length; l++)
            {
                var lake = lakes[l];
                if (lake == null || !lake.HasOutlet) continue;
                var rings = new[] { 15f, 25f, 40f, 60f, 90f, 120f };
                for (var e = 0; e < rings.Length; e++)
                {
                    var ring = rings[e];
                    for (var i = 0; i < 24; i++)
                    {
                        var angle = 2f * Mathf.PI * i / 24f;
                        var point = lake.OutletXZ + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * ring;
                        var cell = grid.CellOf(point);
                        var index = grid.Index(cell.x, cell.y);
                        if (grid.Water[index] || grid.Wet[index] || grid.Heights[index] <= args.SeaLevelWorldY + 1f)
                            continue;
                        if (InPad(args.CityPads, point, 10f)) continue;
                        if (NearestRoad(args.Roads, point, out _) < RoadClearanceMeters) continue;
                        landmarks.Add(new LandmarkSite
                        {
                            Kind = LandmarkKind.Dam,
                            CenterXZ = point,
                            HeightWorldY = grid.Heights[index],
                            LakeStableId = lake.StableId
                        });
                        return;
                    }
                }
            }
        }

        /// <summary>Every site gets its road distance, an off-road flag and a dirt spur to the nearest road.</summary>
        private static void AttachAccess(IReadOnlyList<RoadPolyline> roads, List<LandmarkSite> landmarks)
        {
            for (var i = 0; i < landmarks.Count; i++)
            {
                var site = landmarks[i];
                var distance = NearestRoad(roads, site.CenterXZ, out var nearest);
                site.RoadDistanceMeters = distance;
                site.OnRoad = distance < OnRoadMeters;
                site.OffRoad = !site.OnRoad;
                if (!site.OffRoad) continue;
                site.SpurPoints = new[] { site.CenterXZ, nearest };
                site.SpurLengthMeters = distance;
            }

            AssignIds(landmarks);
        }

        private static void AssignIds(List<LandmarkSite> landmarks)
        {
            var counts = new int[6];
            for (var i = 0; i < landmarks.Count; i++)
            {
                var site = landmarks[i];
                var prefix = site.Kind switch
                {
                    LandmarkKind.Lighthouse => "lighthouse",
                    LandmarkKind.RadioMast => "mast",
                    LandmarkKind.WaterTower => "tower",
                    LandmarkKind.Dam => "dam",
                    LandmarkKind.Quarry => "quarry",
                    _ => "windfarm"
                };
                site.Id = "w12-" + prefix + "-" + counts[(int)site.Kind];
                counts[(int)site.Kind]++;
            }
        }
    }
}
