// Wall half of HousePlanExtractor: classifies generator wall names and snaps one wall transform to exactly one
// cell edge. The transform formulas are the generator's own (see HouseFixtures.cs for the file:line record).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public static partial class HousePlanExtractor
    {
        /// <summary>Cell-boundary rounding tolerance; the kit's 0.049 m wall inset is 0.016 of a cell.</summary>
        private const float EdgeLineEpsilon = 0.01f;

        private static void MapWallParts(
            IReadOnlyList<HousePartRecord> parts,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            if (parts == null) return;

            for (var i = 0; i < parts.Count; i++)
                MapWallPart(parts[i], i, grid, result, partEdges);
        }

        private static void MapWallPart(
            in HousePartRecord part,
            int partIndex,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            var container = ClassifyStructuralParent(part.path);
            if (container == StructuralContainer.None) return;

            var name = FileName(part.path);
            if (name.Length == 0)
            {
                NoteUnmatched(result, part.path, "empty part path");
                return;
            }

            switch (container)
            {
                case StructuralContainer.FloorLevel:
                    MapFloorLevelPart(part, name, result);
                    return;
                case StructuralContainer.Exterior:
                    MapExteriorContainerPart(part, partIndex, name, grid, result, partEdges);
                    return;
                default:
                    MapInteriorContainerPart(part, partIndex, name, grid, result, partEdges);
                    return;
            }
        }

        private static void MapFloorLevelPart(
            in HousePartRecord part,
            string name,
            HousePlanExtractResult result)
        {
            if (TryParseFloorName(name, out _, out _, out _)) return;
            if (IsIgnoredStructuralName(name)) return;
            NoteUnmatched(result, part.path, "unrecognised floor-level part");
        }

        private static void MapExteriorContainerPart(
            in HousePartRecord part,
            int partIndex,
            string name,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            if (name.StartsWith("Wall_L", StringComparison.Ordinal))
            {
                MapExteriorWall(part, partIndex, name, grid, result, partEdges);
                return;
            }

            if (IsIgnoredStructuralName(name)) return;
            NoteUnmatched(result, part.path, "unrecognised exterior part");
        }

        private static void MapInteriorContainerPart(
            in HousePartRecord part,
            int partIndex,
            string name,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            if (name.StartsWith("IntWall_", StringComparison.Ordinal)
                || name.StartsWith("Arch", StringComparison.Ordinal))
            {
                MapInteriorWall(part, partIndex, name, grid, result, partEdges);
                return;
            }

            // A door leaf directly under the container still carries the controller, not a wall.
            if (part.hasDoorController) return;
            if (IsIgnoredStructuralName(name)) return;
            NoteUnmatched(result, part.path, "unrecognised interior part");
        }

        private static void MapExteriorWall(
            in HousePartRecord part,
            int partIndex,
            string name,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            if (!TryParseExteriorName(name, out var level, out var tag))
            {
                // A door frame with an unparseable level is still decoration, never matched to an edge.
                if (name.EndsWith("_DoorFrame", StringComparison.Ordinal)) return;
                NoteUnmatched(result, part.path, "unparseable exterior wall name");
                return;
            }

            // A perimeter door ships with a sibling Wall_L*_DoorFrame in front of the door prefab
            // (Building.cs:415-425). It is decoration for a door edge and must never turn it Solid.
            if (name.EndsWith("_DoorFrame", StringComparison.Ordinal))
            {
                AddUnmappedEdge(partEdges, partIndex, level);
                return;
            }

            if (level < 0 || level >= grid.Plan.storeyCount)
            {
                NoteUnmatched(result, part.path, "exterior wall storey out of range");
                return;
            }

            MapEdge(partIndex, part.localPosition, part.localRotation, level, ExteriorKind(tag),
                grid, result, partEdges, part.path);
        }

        private static void MapInteriorWall(
            in HousePartRecord part,
            int partIndex,
            string name,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges)
        {
            // Interior wall parts carry no level in their name; they are placed at floorPlan.FloorY, i.e.
            // originLocal.y + storey * storeyHeight (Building.cs:774-787). ArchHeader_* pieces sit at the top
            // of the same storey's opening, so the storey is the floor band containing the piece, not the
            // nearest level (a header 2.5 m up would round into the next storey).
            //
            // The +0.01 (3 cm at a 3 m storey) absorbs the float32 error in
            // floorY + storey*storeyHeight - originLocal.y. On the 15-storey skyscraper, storey 1 arrives a
            // few ULPs below 3.0 m, so a bare FloorToInt puts every storey-1 wall on storey 0 and its Solid
            // edge overwrites the ground edge. 0.01 is far below half a storey, so the ArchHeader rule above
            // (a header 2.5 m up stays on its own storey) is unchanged.
            var storey = Mathf.FloorToInt(
                (part.localPosition.y - grid.Origin.y) / grid.StoreyHeight + 0.01f);
            var kind = InteriorKind(name);
            if (kind == HouseEdgeKind.None)
            {
                AddUnmappedEdge(partEdges, partIndex, storey);
                return;
            }

            if (!grid.Plan.InStorey(storey))
            {
                NoteUnmatched(result, part.path, "interior wall storey out of range");
                return;
            }

            MapEdge(partIndex, part.localPosition, part.localRotation, storey, kind,
                grid, result, partEdges, part.path);
        }

        private static HouseEdgeKind ExteriorKind(string tag)
        {
            if (tag == "Door" || tag.Contains("Door")) return HouseEdgeKind.Door;
            if (tag.Contains("Window") || tag.Contains("ShopGlass")) return HouseEdgeKind.Window;
            return HouseEdgeKind.Solid;
        }

        private static HouseEdgeKind InteriorKind(string name)
        {
            if (name.StartsWith("IntWall_DoorFrame_", StringComparison.Ordinal)) return HouseEdgeKind.None;
            if (name.StartsWith("IntWall_Door_", StringComparison.Ordinal)) return HouseEdgeKind.Door;
            // Arch_/ArchHeader_ pieces are the walkable arch opening (Arches.cs:576-590). IntWall_ArchFill_ is
            // the Wall-prefab fill of the same span (Arches.cs:705,747) and shares its edge, so it also reads
            // as an arch opening rather than downgrading it to Solid.
            if (name.StartsWith("IntWall_ArchFill_", StringComparison.Ordinal)) return HouseEdgeKind.Arch;
            if (name.StartsWith("Arch", StringComparison.Ordinal)) return HouseEdgeKind.Arch;
            return HouseEdgeKind.Solid;
        }

        private static void MapEdge(
            int partIndex,
            Vector3 position,
            Quaternion rotation,
            int storey,
            HouseEdgeKind kind,
            GridInfo grid,
            HousePlanExtractResult result,
            List<HousePartEdge> partEdges,
            string path)
        {
            if (kind == HouseEdgeKind.None)
            {
                AddUnmappedEdge(partEdges, partIndex, storey);
                return;
            }

            var plan = grid.Plan;
            var alongX = RunAlongX(rotation);
            var gx = (position.x - grid.Origin.x) / grid.Cell;
            var gz = (position.z - grid.Origin.z) / grid.Cell;

            // Perpendicular axis: wall pieces sit on a cell boundary (perimeter inset 0.049, interior pull
            // 0.05), so round. Run axis: pieces sit on a cell centre (or, for edge-pivoted arch pieces, the
            // tile's left boundary), so floor with a small epsilon.
            if (alongX)
            {
                ApplyHEdge(plan, storey, Mathf.RoundToInt(gz), Mathf.FloorToInt(gx + EdgeLineEpsilon),
                    kind, result, partIndex, partEdges, path);
                return;
            }

            ApplyVEdge(plan, storey, Mathf.RoundToInt(gx), Mathf.FloorToInt(gz + EdgeLineEpsilon),
                kind, result, partIndex, partEdges, path);
        }

        private static void ApplyVEdge(
            HousePlanData plan,
            int storey,
            int line,
            int span,
            HouseEdgeKind kind,
            HousePlanExtractResult result,
            int partIndex,
            List<HousePartEdge> partEdges,
            string path)
        {
            if (line < 0 || line > plan.width || span < 0 || span >= plan.depth)
            {
                AddUnmappedEdge(partEdges, partIndex, storey);
                NoteUnmatched(result, path, "wall off the plan grid");
                return;
            }

            ApplyKind(plan.vEdges, plan.VEdgeIndex(storey, line, span), kind);
            AddMappedEdge(partEdges, partIndex, plan, kind, true, storey, line, span);
        }

        private static void ApplyHEdge(
            HousePlanData plan,
            int storey,
            int line,
            int span,
            HouseEdgeKind kind,
            HousePlanExtractResult result,
            int partIndex,
            List<HousePartEdge> partEdges,
            string path)
        {
            if (line < 0 || line > plan.depth || span < 0 || span >= plan.width)
            {
                AddUnmappedEdge(partEdges, partIndex, storey);
                NoteUnmatched(result, path, "wall off the plan grid");
                return;
            }

            ApplyKind(plan.hEdges, plan.HEdgeIndex(storey, line, span), kind);
            AddMappedEdge(partEdges, partIndex, plan, kind, false, storey, line, span);
        }

        /// <summary>Records the ground-storey edge a wall part resolved to; upper storeys are not tagged.</summary>
        private static void AddMappedEdge(
            List<HousePartEdge> partEdges,
            int partIndex,
            HousePlanData plan,
            HouseEdgeKind kind,
            bool vertical,
            int storey,
            int line,
            int span)
        {
            if (partEdges == null || storey != 0) return;

            var edgeIndex = HouseWallEdges.EdgeIndex(plan, vertical, line, span);
            if (edgeIndex < 0) return;

            partEdges.Add(new HousePartEdge
            {
                PartIndex = partIndex,
                EdgeIndex = edgeIndex,
                Kind = kind,
            });
        }

        /// <summary>Records a ground-storey wall part that mapped to no edge, so the baker can count it.</summary>
        private static void AddUnmappedEdge(List<HousePartEdge> partEdges, int partIndex, int storey)
        {
            if (partEdges == null || storey != 0) return;

            partEdges.Add(new HousePartEdge
            {
                PartIndex = partIndex,
                EdgeIndex = -1,
                Kind = HouseEdgeKind.None,
            });
        }

        /// <summary>True when the piece runs along X (yaw 0/180); false when it runs along Z (yaw +-90).</summary>
        private static bool RunAlongX(in Quaternion rotation)
        {
            var x = 1f - 2f * (rotation.y * rotation.y + rotation.z * rotation.z);
            var z = 2f * (rotation.x * rotation.z - rotation.w * rotation.y);
            return Mathf.Abs(x) >= Mathf.Abs(z);
        }

        private static void ApplyKind(byte[] edges, int index, HouseEdgeKind kind)
        {
            var current = (HouseEdgeKind)edges[index];
            if (Rank(kind) > Rank(current)) edges[index] = (byte)kind;
        }

        /// <summary>Door survives every other piece on its edge; Arch beats Window/Solid; Window beats Solid.</summary>
        private static int Rank(HouseEdgeKind kind) => kind switch
        {
            HouseEdgeKind.Door => 4,
            HouseEdgeKind.Arch => 3,
            HouseEdgeKind.Window => 2,
            HouseEdgeKind.Solid => 1,
            _ => 0,
        };

        private static bool TryParseExteriorName(string name, out int level, out string tag)
        {
            level = 0;
            tag = null;
            const string prefix = "Wall_L";
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;

            var i = prefix.Length;
            if (!TryReadInt(name, ref i, out level)) return false;
            if (!TryExpect(name, ref i, '_')) return false;
            if (!TryReadInt(name, ref i, out _)) return false;
            if (!TryExpect(name, ref i, '_')) return false;
            if (i >= name.Length) return false;

            tag = name.Substring(i);
            return true;
        }
    }
}
