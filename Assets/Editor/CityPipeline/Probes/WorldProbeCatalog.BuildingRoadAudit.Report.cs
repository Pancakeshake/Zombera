#if UNITY_EDITOR
// WorldProbeCatalog.BuildingRoadAudit.Report.cs
// The report half of the building-road audit. Split from the measurement half for the same reason the fence
// and structure audits are split: the measurement is geometry and the report is the reading, and the reading
// is the part that has to be unambiguous.
//
// The report leads with the CROSS-TAB rather than a total, because "N buildings are on a carriageway" does
// not distinguish a wrong lot record from a skipped containment test - and those need opposite fixes.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        private static string ComposeBuildingRoadReport(
            CityPrefabRoadNetworkBuilder builder,
            List<RoadCorridor> corridors,
            List<LotFacts> lots,
            List<BuildingFacts> buildings,
            int budget,
            int lotsSkipped,
            int buildingsSkipped)
        {
            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + builder.transform.name + " budget=" + budget);
            report.AppendLine("carriageways=" + corridors.Count + " lots=" + lots.Count +
                              " buildings=" + buildings.Count +
                              " skippedLots=" + lotsSkipped + " skippedBuildings=" + buildingsSkipped);
            if (lotsSkipped > 0 || buildingsSkipped > 0)
            {
                report.AppendLine("NOTE: the budget truncated the scan. The counts below describe what was");
                report.AppendLine("      examined, not the whole city. Re-run with a larger budget.");
            }

            AppendCorridorTable(report, corridors);
            AppendBuildingRoadCrossTab(report, lots, buildings);
            AppendBuildingRoadOffenders(report, corridors, buildings);
            AppendValidatorReplay(report, buildings);
            return report.ToString();
        }

        /// <summary>
        ///     Every carriageway the audit measured against, with the half width it used. Printed because the
        ///     clearance column is meaningless without it: a 12 m and a 6 m road put their curbs at 6 m and 3 m
        ///     from the same centreline, and the bench arterial resolves to 5.0.
        /// </summary>
        private static void AppendCorridorTable(StringBuilder report, List<RoadCorridor> corridors)
        {
            report.AppendLine();
            report.AppendLine("[carriageways, from builder.CachedPolylines]");
            report.AppendLine("  id  class     width  halfWidth  segments   bounds");
            for (var i = 0; i < corridors.Count; i++)
            {
                var corridor = corridors[i];
                report.AppendLine("  " + corridor.Id.ToString(CultureInfo.InvariantCulture).PadLeft(3) + "  " +
                                  corridor.Class.ToString().PadRight(9) + " " +
                                  F2(corridor.WidthMeters).PadLeft(6) + " " +
                                  F2(corridor.HalfWidthMeters).PadLeft(10) + " " +
                                  (corridor.Points.Count - 1).ToString(CultureInfo.InvariantCulture).PadLeft(9) +
                                  "   " + F2(corridor.BoundsXZ.xMin) + ".." + F2(corridor.BoundsXZ.xMax) + ", " +
                                  F2(corridor.BoundsXZ.yMin) + ".." + F2(corridor.BoundsXZ.yMax));
            }
        }

        // ---------------------------------------------------------------- the reading

        private static void AppendBuildingRoadCrossTab(
            StringBuilder report, List<LotFacts> lots, List<BuildingFacts> buildings)
        {
            var lotsOnRoad = 0;
            for (var i = 0; i < lots.Count; i++)
                if (lots[i].RectOnRoad) lotsOnRoad++;

            var onRoadLots = 0;
            var onRoadRectPolygon = 0;
            var onRoadUntestedPath = 0;
            var onRoadCleanLot = 0;
            var onRoadNoLot = 0;
            var deepest = float.MaxValue;
            var tightestBuilding = -1;
            for (var i = 0; i < buildings.Count; i++)
            {
                var building = buildings[i];
                if (building.Hit.CorridorIndex >= 0 && building.Hit.Clearance < deepest)
                {
                    deepest = building.Hit.Clearance;
                    tightestBuilding = i;
                }

                if (!building.OnRoad) continue;
                if (building.LotVerdict == 2)
                {
                    onRoadLots++;
                    if (building.ContainingLotPolygonIsRect) onRoadRectPolygon++;
                    if (Mathf.Abs(building.LocalScale.x - 1f) > 0.001f ||
                        Mathf.Abs(building.LocalScale.z - 1f) > 0.001f)
                    {
                        onRoadUntestedPath++;
                    }
                }
                else if (building.LotVerdict == 1) onRoadCleanLot++;
                else onRoadNoLot++;
            }

            var onRoad = onRoadLots + onRoadCleanLot + onRoadNoLot;

            report.AppendLine();
            report.AppendLine("[totals]");
            report.AppendLine("  lots whose RECT overlaps a carriageway   : " + lotsOnRoad + " of " + lots.Count);
            report.AppendLine("  buildings whose footprint overlaps a road: " + onRoad + " of " + buildings.Count);
            report.AppendLine("  deepest clearance anywhere (negative = inside the carriageway): " +
                              (tightestBuilding >= 0 ? F2(deepest) : "n/a"));
            if (tightestBuilding >= 0)
            {
                report.AppendLine("  that building: area=" + buildings[tightestBuilding].Area + " at " +
                                  F2(buildings[tightestBuilding].Footprint.center.x) + ", " +
                                  F2(buildings[tightestBuilding].Footprint.center.y));
            }

            report.AppendLine();
            report.AppendLine("[THE SPLIT - each of these wants a different fix]");
            report.AppendLine("  A) on a road, inside a lot rect that is ITSELF on a road : " + onRoadLots);
            report.AppendLine("     -> the lot RECORD is over the carriageway. WHICH sub-case it is decides the fix, and");
            report.AppendLine("        the replay below answers it: a polygon that IS the rect means the guard is the same");
            report.AppendLine("        test twice, while a proper clipped polygon means the path that placed the building");
            report.AppendLine("        never ran the guard at all.");
            if (onRoadLots > 0)
            {
                report.AppendLine("     of those, polygon IS its rect (4 verts)                 : " + onRoadRectPolygon);
                report.AppendLine("     of those, NON-UNIT scale = the UNTESTED fill path       : " + onRoadUntestedPath);
                report.AppendLine("     -> TryPlaceCandidateFillExact scales the instance to a SLOT RECT and runs NO");
                report.AppendLine("        containment test. CityCommercialLotLayoutPlanner.BuildPlan takes only a Rect and");
                report.AppendLine("        never sees the polygon, so a slot packed at a clipped lot's corner can reach over");
                report.AppendLine("        the fillet onto the carriageway. Non-unit scale is that path's fingerprint.");
            }
            report.AppendLine("  B) on a road, inside a lot rect that is CLEAN               : " + onRoadCleanLot);
            report.AppendLine("     -> placement escaped a correct lot: the containment test was skipped or");
            report.AppendLine("        defeated. TryPlaceCandidateFillExact runs no containment test at all.");
            report.AppendLine("  C) on a road, inside NO lot rect of its area                : " + onRoadNoLot);
            report.AppendLine("     -> never associated with a lot: the grid-fallback path, a third bug again.");

            if (onRoad == 0)
            {
                report.AppendLine();
                report.AppendLine("  ZERO. No placed building's footprint reaches into any carriageway, so the");
                report.AppendLine("  placement path is NOT putting buildings on roads in this scene. If a render");
                report.AppendLine("  still shows one, the geometry is right and the READING of the render is wrong");
                report.AppendLine("  - check what is actually under the building before changing placement code.");
            }
        }

        private static void AppendBuildingRoadOffenders(
            StringBuilder report, List<RoadCorridor> corridors, List<BuildingFacts> buildings)
        {
            var offenders = new List<BuildingFacts>();
            for (var i = 0; i < buildings.Count; i++)
                if (buildings[i].OnRoad) offenders.Add(buildings[i]);

            if (offenders.Count == 0) return;

            offenders.Sort((x, y) => y.PenetrationMeters.CompareTo(x.PenetrationMeters));
            var shown = Mathf.Min(offenders.Count, MaxBuildingRoadOffenders);
            report.AppendLine();
            report.AppendLine("[worst offenders - deepest into the carriageway first, " + shown + " of " +
                              offenders.Count + "]");
            report.AppendLine("  #   area              footprint centre     size        road       " +
                              "clearance  penetration  lot");

            for (var i = 0; i < shown; i++)
            {
                var offender = offenders[i];
                var corridor = corridors[offender.Hit.CorridorIndex];
                report.AppendLine("  " + i.ToString(CultureInfo.InvariantCulture).PadLeft(3) + " " +
                                  offender.Area.PadRight(17) + " " +
                                  (F2(offender.Footprint.center.x) + ", " +
                                   F2(offender.Footprint.center.y)).PadLeft(19) + " " +
                                  (F2(offender.Footprint.width) + "x" + F2(offender.Footprint.height)).PadLeft(11) +
                                  "  #" + corridor.Id.ToString(CultureInfo.InvariantCulture).PadRight(3) +
                                  " half=" + F2(corridor.HalfWidthMeters).PadLeft(5) + " " +
                                  F2(offender.Hit.Clearance).PadLeft(10) + " " +
                                  F2(offender.PenetrationMeters).PadLeft(12) + "  " + LotVerdictLabel(offender));

                if (offender.LotVerdict == 2)
                {
                    report.AppendLine("      its lot rect " + F2(offender.ContainingLotRect.xMin) + ".." +
                                      F2(offender.ContainingLotRect.xMax) + ", " +
                                      F2(offender.ContainingLotRect.yMin) + ".." +
                                      F2(offender.ContainingLotRect.yMax) + "  (lot=" + PathOf(offender) + ")");
                    var scaled = Mathf.Abs(offender.LocalScale.x - 1f) > 0.001f ||
                                 Mathf.Abs(offender.LocalScale.z - 1f) > 0.001f;
                    report.AppendLine("      that lot's polygon: " + offender.ContainingLotPolygonVerts + " verts, " +
                                      (offender.ContainingLotPolygonIsRect ? "IS the rect" : "a clipped outline") +
                                      "   placed via " +
                                      (scaled
                                          ? "TryPlaceCandidateFillExact - scaled, NO containment test"
                                          : "TryPlaceCandidate - unit scale, containment test ran"));
                }
            }
        }

        private static string LotVerdictLabel(BuildingFacts building)
        {
            return building.LotVerdict switch
            {
                2 => "LOT-ON-ROAD",
                1 => "clean-lot",
                _ => "NO-LOT"
            };
        }

        private static string PathOf(BuildingFacts building)
        {
            return building.Owner != null ? building.Owner.name : "(destroyed)";
        }

        // No formatter is declared here: F2 is defined once by WorldProbeCatalog.Seam.Report.cs and is shared
        // across this partial class, which is why the clearance column shows two decimals.
    }
}
#endif
