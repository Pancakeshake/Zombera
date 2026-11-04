using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Outcome of one rule's control: it must pass on a healthy plan and fail on a broken one.</summary>
    public sealed class ControlResult
    {
        public string Rule { get; set; } = string.Empty;
        public bool Ok { get; set; }
        public int HealthyViolations { get; set; }
        public int MutatedViolations { get; set; }
    }

    /// <summary>
    ///     Every rule gets a control. The healthy plan is hand-built, so a passing control says the rule
    ///     accepts a plan known to be right; the mutator breaks exactly one thing, so a failing control
    ///     says the rule can see that thing.
    /// </summary>
    public static class Controls
    {
        private readonly struct ControlCase
        {
            public readonly Func<PlanView> Build;
            public readonly Action<PlanView> Break;

            public ControlCase(Func<PlanView> build, Action<PlanView> breakIt)
            {
                Build = build;
                Break = breakIt;
            }
        }

        public static List<ControlResult> Run(IReadOnlyList<IPlanRule> rules)
        {
            var table = Table();
            var results = new List<ControlResult>(rules.Count);
            foreach (var rule in rules)
            {
                if (rule is PlanDeterministicRule deterministic)
                {
                    results.Add(CheckDeterministic(deterministic));
                    continue;
                }

                if (!table.TryGetValue(rule.Name, out var control))
                {
                    results.Add(new ControlResult { Rule = rule.Name, Ok = false });
                    continue;
                }

                results.Add(Check(rule, control));
            }

            return results;
        }

        private static ControlResult Check(IPlanRule rule, ControlCase control)
        {
            var healthyPlan = control.Build();
            var healthy = Count(rule, healthyPlan);
            control.Break(healthyPlan);
            var mutated = Count(rule, healthyPlan);
            return new ControlResult
            {
                Rule = rule.Name,
                Ok = healthy == 0 && mutated > 0,
                HealthyViolations = healthy,
                MutatedViolations = mutated
            };
        }

        private static ControlResult CheckDeterministic(PlanDeterministicRule rule)
        {
            var first = ControlPlans.Healthy();
            var second = ControlPlans.Healthy();
            rule.Feed(first, second);
            var healthy = Count(rule, first);
            second.Depth += 1;
            var mutated = Count(rule, first);
            return new ControlResult
            {
                Rule = rule.Name,
                Ok = healthy == 0 && mutated > 0,
                HealthyViolations = healthy,
                MutatedViolations = mutated
            };
        }

        private static int Count(IPlanRule rule, PlanView plan)
        {
            var violations = new List<Violation>();
            rule.Check(plan, violations);
            var count = 0;
            foreach (var violation in violations)
                if (string.Equals(violation.Rule, rule.Name, StringComparison.Ordinal))
                    count++;
            return count;
        }

        private static Dictionary<string, ControlCase> Table() => new(StringComparer.Ordinal)
        {
            ["plan_computes"] = new(ControlPlans.Healthy, plan =>
            {
                plan.Computed = false;
                plan.Error = "control: planner threw";
            }),
            ["floor_has_interior_plan"] = new(ControlPlans.Healthy, plan =>
            {
                plan.Levels[0].Rooms.Clear();
                plan.Levels[0].RoomAt = null;
            }),
            ["grid_fully_owned"] = new(ControlPlans.Healthy, plan => plan.Levels[0].RoomAt[0, 0] = 99),
            ["room_has_cells"] = new(ControlPlans.Healthy, plan =>
                plan.Levels[0].Rooms.Add(new RoomView { Index = 3, Name = "Storage", Type = "Storage" })),
            ["room_contiguous"] = new(ControlPlans.Healthy, plan => plan.Levels[0].RoomAt[3, 0] = 0),
            ["room_min_size"] = new(ControlPlans.Healthy,
                plan => plan.RoomConfigs[ControlPlans.Living].MinTiles = 100),
            ["required_rooms_present"] = new(ControlPlans.Healthy, plan =>
                plan.RequiredRooms.Add(new RequiredRoomView { Type = "Bedroom", MinCount = 1, MaxCount = 1 })),
            ["required_adjacency_honoured"] = new(ControlPlans.Healthy,
                plan => plan.AdjacencyRules.Add(ControlPlans.Living + "|" + ControlPlans.Kitchen + "|Required")),
            ["forbidden_adjacency_honoured"] = new(ControlPlans.Healthy,
                plan => plan.AdjacencyRules.Add(ControlPlans.Living + "|" + ControlPlans.Hall + "|Avoid")),
            ["wall_on_seam"] = new(ControlPlans.Healthy, plan => plan.Levels[0].InteriorWalls[0].X += 0.4f),
            ["wall_separates_two_rooms"] = new(ControlPlans.Healthy, plan => plan.Levels[0].RoomAt[2, 2] = 0),
            ["wall_pair_matches_grid"] = new(ControlPlans.Healthy,
                plan => plan.Levels[0].InteriorWalls[0].RoomA = 2),
            ["edge_not_doubled"] = new(ControlPlans.Healthy, plan =>
                plan.Levels[0].InteriorWalls.Add(ControlPlans.CopyWall(plan.Levels[0].InteriorWalls[0]))),
            ["room_edge_not_a_hole"] = new(ControlPlans.Healthy, plan => plan.Levels[0].InteriorWalls.RemoveAll(
                w => Math.Abs(w.X - 4.5f) < 0.001f && Math.Abs(w.Z) < 0.001f)),
            ["generator_wall_lookup_correct"] = new(ControlPlans.Healthy,
                plan => plan.Levels[0].InteriorWalls[0].GenResolved = false),
            ["generator_arch_lookup_correct"] = new(ControlPlans.Healthy,
                plan => plan.Levels[0].GenArchCovered.Add((0, 0, 0, 1))),
            ["arch_on_room_seam"] = new(ControlPlans.HealthyArch, plan => plan.Levels[0].Arches[0].Tiles = 0),
            ["arch_rooms_allow_open_plan"] = new(ControlPlans.HealthyArch,
                plan => plan.RoomConfigs[ControlPlans.Hall].AllowOpenPlan = false),
            ["front_door_exists"] = new(ControlPlans.Healthy, plan => plan.GroundDoorIndices.Clear()),
            ["room_reachable_from_front_door"] = new(ControlPlans.Healthy, plan =>
            {
                foreach (var wall in plan.Levels[0].InteriorWalls)
                    wall.IsDoorway = false;
            }),
            ["room_has_opening"] = new(ControlPlans.Healthy, plan =>
            {
                var wall = ControlPlans.FindWall(plan.Levels[0], 7.5f, 3f, false);
                if (wall != null)
                    wall.IsDoorway = false;
            }),
            ["door_window_exclusive"] = new(ControlPlans.Healthy, plan =>
            {
                plan.Levels[0].Perimeter[0].IsDoor = true;
                plan.Levels[0].Perimeter[0].IsWindow = true;
            }),
            ["front_door_room_allowed"] = new(ControlPlans.Healthy,
                plan => plan.RoomConfigs[ControlPlans.Living].BlockFrontDoor = true),
            ["front_door_not_stair_cell"] = new(ControlPlans.Healthy, plan =>
                plan.Stairs.Add(new StairView { LowerLevel = 0, Ix = 1, Iz = 0, RotationY = 0f })),
            ["commercial_door_on_storefront"] = new(ControlPlans.Commercial,
                plan => ControlPlans.AddDoorAt(plan, plan.Levels[0], 4)),
            ["commercial_no_side_windows"] = new(ControlPlans.Commercial,
                plan => plan.Levels[0].Perimeter[8].IsWindow = true),
            ["doorway_not_blocked_by_stair"] = new(ControlPlans.HealthyStair, plan =>
            {
                var wall = ControlPlans.FindWall(plan.Levels[0], 4.5f, 3f, false);
                if (wall != null)
                    wall.IsDoorway = true;
            }),
            ["template_exterior_door_range"] = new(ControlPlans.Healthy, plan =>
            {
                plan.MinExteriorDoors = 5;
                plan.MaxExteriorDoors = 6;
            }),
            ["perimeter_ring_complete"] = new(ControlPlans.Healthy,
                plan => plan.Levels[0].Perimeter.RemoveAt(plan.Levels[0].Perimeter.Count - 1)),
            ["skyscraper_floor_within_lower"] = new(ControlPlans.HealthyStair,
                plan => plan.Levels[1].OffsetX += 30f),
            ["stair_count_matches"] = new(ControlPlans.HealthyStair, plan => plan.Stairs.Clear()),
            ["stair_in_bounds"] = new(ControlPlans.HealthyStair, plan => plan.Stairs[0].Ix = 99),
            ["stair_entrance_in_footprint"] = new(ControlPlans.HealthyStair, plan =>
            {
                plan.Stairs[0].Ix = 0;
                plan.Stairs[0].RotationY = 270f;
            }),
            ["stair_cell_is_stairwell"] = new(ControlPlans.HealthyStair,
                plan => plan.Levels[1].Rooms[2].Type = ControlPlans.Living),
            ["stair_entrance_open"] = new(ControlPlans.HealthyStair,
                plan => ControlPlans.AddWall(plan.Levels[0], 3f, 4.5f, true, 2, 0, false)),
            ["stair_extra_opening"] = new(ControlPlans.HealthyStair, plan => plan.Levels[0].InteriorWalls.RemoveAll(
                w => Math.Abs(w.X - 1.5f) < 0.001f && Math.Abs(w.Z - 3f) < 0.001f)),
            ["upper_landing_skipped"] = new(ControlPlans.HealthyStair, plan => plan.SkipUpperLanding.Clear())
        };
    }
}
