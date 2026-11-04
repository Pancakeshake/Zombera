using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Open-plan arch span rules.</summary>
    public static class ArchRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("arch_on_room_seam",
                "Each arch tile covers exactly one in-grid seam between the two rooms the span declares; Tiles>=1.",
                CheckOnSeam);
            yield return new Rule("arch_rooms_allow_open_plan",
                "Both rooms an arch joins must allow open plan; an unknown config is reported as such.",
                CheckOpenPlan);
        }

        private static void CheckOnSeam(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                foreach (var arch in level.Arches)
                {
                    if (arch.Tiles < 1)
                    {
                        Report.Add(plan, into, "arch_on_room_seam", level.Level,
                            "arch span at (" + F(arch.X) + "," + F(arch.Z) + ") has Tiles=" + arch.Tiles);
                        continue;
                    }

                    var edges = PlanGeometry.ArchEdges(arch);
                    if (edges.Count != arch.Tiles)
                    {
                        Report.Add(plan, into, "arch_on_room_seam", level.Level,
                            "arch span at (" + F(arch.X) + "," + F(arch.Z) + ") axis=" +
                            (arch.AlongX ? "AlongX" : "AlongZ") + " is off-seam; resolved " +
                            edges.Count + " of " + arch.Tiles + " tiles");
                        continue;
                    }

                    foreach (var edge in edges)
                    {
                        if (!PlanGeometry.InGrid(edge.Ax, edge.Az, level.Width, level.Depth) ||
                            !PlanGeometry.InGrid(edge.Bx, edge.Bz, level.Width, level.Depth))
                        {
                            Report.AddEdge(plan, into, "arch_on_room_seam", level.Level,
                                "arch tile edge is outside the " + level.Width + "x" + level.Depth + " grid",
                                edge);
                            continue;
                        }

                        if (!PlanQuery.HasInterior(level))
                            continue;

                        var roomA = PlanQuery.RoomAt(level, edge.Ax, edge.Az);
                        var roomB = PlanQuery.RoomAt(level, edge.Bx, edge.Bz);
                        var matches = (roomA == arch.RoomA && roomB == arch.RoomB)
                                      || (roomA == arch.RoomB && roomB == arch.RoomA);
                        if (matches)
                            continue;
                        Report.AddEdge(plan, into, "arch_on_room_seam", level.Level,
                            "arch declares " + arch.RoomA + "|" + arch.RoomB + " but tile edge separates " +
                            roomA + "|" + roomB, edge,
                            new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                    }
                }
            }
        }

        private static void CheckOpenPlan(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                foreach (var arch in level.Arches)
                {
                    CheckRoom(plan, into, level, arch, arch.RoomA);
                    CheckRoom(plan, into, level, arch, arch.RoomB);
                }
            }
        }

        private static void CheckRoom(PlanView plan, List<Violation> into, LevelView level, ArchView arch,
            int roomIndex)
        {
            var type = PlanQuery.RoomType(level, roomIndex);
            if (!plan.RoomConfigs.TryGetValue(type, out var config))
            {
                Report.Add(plan, into, "arch_rooms_allow_open_plan", level.Level,
                    "arch " + arch.RoomA + "|" + arch.RoomB + " room " + roomIndex + " type " + type +
                    " has no config entry");
                return;
            }

            if (config.AllowOpenPlan)
                return;
            Report.Add(plan, into, "arch_rooms_allow_open_plan", level.Level,
                "arch joins room " + roomIndex + " (" + type + ") but AllowOpenPlan is false");
        }

        private static string F(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }
}
