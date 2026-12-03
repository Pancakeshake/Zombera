// Detached bedrock pillars at a few exposed headlands. Positions and shapes repeat for each world.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed class GodotSeaStacks
    {
        private const int MaxStacks = 5;
        private const float HeadlandSpacing = 1500f;
        internal readonly record struct Stack(Vector2 Center, float Yaw, float RadiusX, float RadiusZ,
            float Crown, float Depth, int Seed);
        private readonly record struct WaterObstacle(Rect2 Bounds, Vector2[] Outline);
        private readonly List<WaterObstacle> _obstacles = new(MaxStacks);

        internal static List<Stack> Plan(GodotCoastalBluffs bluffs, GodotCoastField coast, WorldTerrainSampler terrain,
            GodotWorldSceneData water, GodotLotGrader grader)
        {
            var result = new List<Stack>(MaxStacks);
            foreach (var site in bluffs.Sites)
            {
                if (site.Exposure < 0.55f || site.Crest < 8f || NearOtherHeadland(result, site.Origin)) continue;
                int seed = unchecked(Mathf.RoundToInt(site.Origin.X) * 73856093 ^ Mathf.RoundToInt(site.Origin.Y) * 19349663);
                var random = new Random(seed);
                float along = random.NextSingle() * 0.50f - 0.25f;
                var shore = site.Origin + site.Inland * site.Shore[4] + site.Along * (site.HalfLength * along);
                var center = shore - site.Inland * (32f + random.NextSingle() * 17f);
                float radius = 6f + 3.5f * random.NextSingle();
                float height = site.Crest * (0.64f + random.NextSingle() * 0.4f);
                float yaw = -site.Along.Angle() + (random.NextSingle() - 0.5f) * 0.48f;
                var stack = new Stack(center, yaw, radius, radius * (0.59f + 0.16f * random.NextSingle()), height, 0f, seed);
                if (!TrySeat(stack, coast, terrain, water, grader, out stack)) continue;
                result.Add(stack);
                // One broken-off remnant gives a single formation a smaller companion across a channel.
                if (result.Count == 1)
                {
                    var remnant = stack with { Center = center + site.Along * (2.8f * radius) - site.Inland * 6f,
                        Yaw = yaw + 0.24f, RadiusX = radius * 0.68f, RadiusZ = stack.RadiusZ * 0.60f,
                        Crown = height * 0.48f, Seed = seed ^ 0x4531ac };
                    if (TrySeat(remnant, coast, terrain, water, grader, out remnant)) result.Add(remnant);
                }
                if (result.Count == MaxStacks) break;
            }
            return result;
        }

        private static bool NearOtherHeadland(List<Stack> stacks, Vector2 center)
        {
            foreach (var stack in stacks)
                if (stack.Center.DistanceSquaredTo(center) < HeadlandSpacing * HeadlandSpacing) return true;
            return false;
        }

        private static bool TrySeat(Stack candidate, GodotCoastField coast, WorldTerrainSampler terrain,
            GodotWorldSceneData water, GodotLotGrader grader, out Stack seated)
        {
            seated = default;
            var center = candidate.Center;
            if (!coast.TrySample(center.X, center.Y, out float inland, out _) || inland > -18f) return false;
            float lowest = terrain.Sample(center.X, center.Y);
            if (lowest > -1.5f || lowest < -24f || !grader.ClearForSeaCliff(center.X, center.Y)) return false;
            for (int i = 0; i < 9; i++)
            {
                var direction = Vector2.FromAngle(i * Mathf.Tau / 8f);
                var rim = (direction * new Vector2(candidate.RadiusX, candidate.RadiusZ) * 1.2f).Rotated(-candidate.Yaw);
                var p = i == 8 ? center : center + rim;
                if (!water.IsWater(p.X, p.Y) || MathF.Abs(water.WaterY(p.X, p.Y, 0f)) > 0.05f) return false;
                float bed = terrain.Sample(p.X, p.Y);
                if (bed > -0.9f) return false;
                lowest = MathF.Min(lowest, bed);
            }
            seated = candidate with { Depth = 1.5f - lowest };
            return true;
        }

        internal void Attach(Node3D terrainRoot, List<Stack> stacks, GodotRockSurfContacts surf = null)
        {
            if (stacks.Count == 0) return;
            var root = new Node3D { Name = "OffshoreSeaStacks" };
            terrainRoot.AddChild(root);
            var material = GodotSeaStackMesh.SharedBedrock();
            foreach (var stack in stacks)
            {
                var shape = GodotSeaStackMesh.Build(stack.Seed, stack.RadiusX, stack.RadiusZ, stack.Crown, stack.Depth, material);
                var pose = new Transform3D(new Basis(Vector3.Up, stack.Yaw), new Vector3(stack.Center.X, 0f, stack.Center.Y));
                var body = new StaticBody3D { Name = $"SeaStack_{_obstacles.Count + 1}", Transform = pose, CollisionLayer = 1, CollisionMask = 0 };
                root.AddChild(body);
                body.AddChild(new MeshInstance3D { Name = "Bedrock", Mesh = shape.Mesh });
                body.AddChild(new CollisionShape3D { Name = "RockCollision", Shape = shape.Collision });
                AddBoatObstacle(shape.Waterline, stack, surf);
            }
        }

        private void AddBoatObstacle(Vector2[] waterline, Stack stack, GodotRockSurfContacts surf = null)
        {
            var outline = new Vector2[waterline.Length];
            for (int i = 0; i < outline.Length; i++)
                outline[i] = stack.Center + waterline[i].Rotated(-stack.Yaw);
            surf?.AddPersistentContour(outline);
            // Allow the 1.5 m-wide skiff to graze the rock with its hull instead of its centreline.
            var offset = Geometry2D.OffsetPolygon(outline, 0.75f);
            var hull = offset.Count > 0 ? offset[0] : outline;
            var bounds = new Rect2(hull[0], Vector2.Zero);
            foreach (var p in hull) bounds = bounds.Expand(p);
            _obstacles.Add(new WaterObstacle(bounds, hull));
        }

        internal static bool PassageMatchesWaterline()
        {
            var stack = new Stack(new Vector2(74f, 191f), 0.8f, 7f, 4f, 11f, 6f, 587);
            var rock = GodotSeaStackMesh.Build(stack.Seed, stack.RadiusX, stack.RadiusZ, stack.Crown, stack.Depth, null);
            using var mesh = rock.Mesh;
            using var collision = rock.Collision;
            var stacks = new GodotSeaStacks();
            stacks.AddBoatObstacle(rock.Waterline, stack);
            var p = new Vector3(stack.Center.X, 0f, stack.Center.Y);
            var crossing = Vector3.Right * 20f;
            var channel = Vector3.Forward * 25f;
            return mesh.GetAabb().Position.Y < 0f && mesh.GetAabb().End.Y > 0f
                && stacks.BlocksBoat(p - crossing, p + crossing)
                && !stacks.BlocksBoat(p - crossing + channel, p + crossing + channel);
        }

        internal bool BlocksBoat(Vector3 previous, Vector3 next)
        {
            var start = new Vector2(previous.X, previous.Z);
            var end = new Vector2(next.X, next.Z);
            if (start.IsEqualApprox(end)) return false;
            end += start.DirectionTo(end) * 1.8f;
            var sweep = new Rect2(start, Vector2.Zero).Expand(end);
            foreach (var obstacle in _obstacles)
            {
                if (!obstacle.Bounds.Intersects(sweep, true)) continue;
                if (Geometry2D.IsPointInPolygon(end, obstacle.Outline)) return true;
                var last = obstacle.Outline[^1];
                foreach (var vertex in obstacle.Outline)
                {
                    if (Geometry2D.SegmentIntersectsSegment(start, end, last, vertex).VariantType != Variant.Type.Nil) return true;
                    last = vertex;
                }
            }
            return false;
        }
    }
}
