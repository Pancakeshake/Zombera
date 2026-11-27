// CityGroundModel.SubCellPads: pads for building footprints that hold no field cell centre.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>Stamps the pad into every cell whose centre the footprint holds; returns how many it wrote.</summary>
        private static int StampFootprintCells(LandformField field, List<Vector2> chosen, float pad, bool[] buildingMask, bool stamped)
        {
            var min = chosen[0];
            var max = chosen[0];
            for (var i = 1; i < chosen.Count; i++)
            {
                min = Vector2.Min(min, chosen[i]);
                max = Vector2.Max(max, chosen[i]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            var written = 0;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    if (!Inside(field.CellCenterXZ(x, z), chosen, stamped ? 1e-4f : 0f))
                        continue;
                    var index = field.Index(x, z);
                    field.WorldHeights[index] = pad;
                    buildingMask[index] = true;
                    written++;
                }
            }

            return written;
        }

        /// <summary>
        /// P19 R38: a footprint smaller than a field cell holds no cell centre, so StampBuildings writes nothing and
        /// the building sits metres off the town ground. Give it the cells its bounds overlap, after every centred
        /// footprint is stamped. Cells a footprint centre holds are kept, and roads stamped later still win.
        /// </summary>
        private static void StampSubCellPads(LandformField field, List<CityGroundLot> lots, bool[] buildingMask)
        {
            foreach (var lot in lots)
            {
                CellSpan(field, lot.Building, out var x0, out var x1, out var z0, out var z1);
                for (var z = z0; z <= z1; z++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        var index = field.Index(x, z);
                        if (!buildingMask[index])
                            field.WorldHeights[index] = lot.Pad;
                    }
                }
            }
        }

        private static void CellSpan(LandformField field, float[][] points, out int x0, out int x1, out int z0, out int z1)
        {
            var min = new Vector2(points[0][0], points[0][1]);
            var max = min;
            foreach (var p in points)
            {
                min = Vector2.Min(min, new Vector2(p[0], p[1]));
                max = Vector2.Max(max, new Vector2(p[0], p[1]));
            }

            x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            x1 = Mathf.Clamp(Mathf.FloorToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            z1 = Mathf.Clamp(Mathf.FloorToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
        }
    }
}
