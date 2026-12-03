// One threshold-to-grade profile feeds the stair/ramp mesh and walkable height queries.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class BuildingEntryAccess
    {
        public Vector3 Threshold { get; private init; }
        public Vector3 Out { get; private init; }
        public Vector3 Right { get; private init; }
        public Vector3 RunStart { get; private init; }
        public Vector3 RunOut { get; private init; }
        public Vector3 RunRight => Vector3.Up.Cross(RunOut);
        public float Width { get; private init; }
        public float Landing { get; private init; }
        public float Run { get; private init; }
        public float Toe { get; private init; }
        public float FootLeft { get; private init; }
        public float FootCenter { get; private init; }
        public float FootRight { get; private init; }
        public int Steps { get; private init; }
        public bool Vehicle { get; private init; }
        internal GodotKitLibrary.Finish TreadFinish { get; private set; } = GodotKitLibrary.Finish.ConcreteFloor;
        internal GodotKitLibrary.Finish RiserFinish { get; private set; } = GodotKitLibrary.Finish.Concrete;

        public void SetKitFinish(string name)
        {
            if (Vehicle) return;
            if (name is "house-cottage" or "house-2" or "house-tiny" or "house-fibro" or "house-annex-flat" or "house-farm-manager" or "house-r1e")
                TreadFinish = GodotKitLibrary.Finish.Deck;
            if (name is "house-duplex" or "house-workers-cottage" or "house-home-office" or "semi-detached-pair" or "terrace-row")
                RiserFinish = GodotKitLibrary.Finish.Brick;
        }
        public float Length => Landing + Run + Toe;
        public float Rise => Threshold.Y - FootCenter;

        public static BuildingEntryAccess Fit(Vector3 threshold, Vector3 outward, float width, bool vehicleBay,
            Func<float, float, float> sampleGround, float available = float.PositiveInfinity, int turn = 0, float extraLanding = 0f)
        {
            var normal = new Vector3(outward.X, 0, outward.Z).Normalized();
            var right = Vector3.Up.Cross(normal);
            float span = MathF.Max(width + (vehicleBay ? 0.20f : 0.24f), vehicleBay ? width : 1.08f);
            float landing = MathF.Min(vehicleBay ? 0.48f : 0.76f, available * 0.32f);
            float toe = MathF.Min(0.34f, available * 0.20f);
            if (turn != 0) landing = span;
            landing += extraLanding;
            float limit = MathF.Min(available - landing - toe, vehicleBay ? 36f : 20f);
            var heading = turn == 0 ? normal : right * Math.Sign(turn);
            var runStart = turn == 0 ? threshold + normal * landing
                : threshold + normal * (landing - span * 0.5f) + heading * (span * 0.5f);
            var start = runStart + heading * toe;
            float run = FitRun(start, heading, vehicleBay, MathF.Max(0.08f, limit), sampleGround);
            var end = runStart + heading * (run + toe);
            var runRight = Vector3.Up.Cross(heading);
            float center = sampleGround(end.X, end.Z);
            var leftFoot = end - runRight * (span * 0.5f);
            var rightFoot = end + runRight * (span * 0.5f);
            float rise = MathF.Abs(threshold.Y - center);
            int steps = vehicleBay || rise <= 0.065f ? 0 : Math.Max(1, (int)MathF.Ceiling(rise / 0.175f));
            return new() { Threshold = threshold, Out = normal, Right = right, RunStart = runStart, RunOut = heading, Width = span, Landing = landing,
                Run = run, Toe = toe, Vehicle = vehicleBay, Steps = steps, FootCenter = center,
                FootLeft = sampleGround(leftFoot.X, leftFoot.Z), FootRight = sampleGround(rightFoot.X, rightFoot.Z) };
        }

        private static float FitRun(Vector3 start, Vector3 normal, bool vehicle, float limit, Func<float,float,float> sample)
        {
            // First viable contact is important on a hillside: fixed-point iterations can alternate
            // between the level yard and a completely different terrace metres beyond it.
            const float increment = 0.25f;
            const float first = 0.08f;
            float best = first, bestSlope = float.PositiveInfinity;
            for (float distance = first; ; distance = MathF.Min(limit, distance + increment))
            {
                var tip = start + normal * distance;
                float rise = MathF.Abs(start.Y - sample(tip.X, tip.Z));
                float needed = vehicle ? rise * 6f : MathF.Ceiling(rise / 0.175f) * 0.30f;
                if ((!vehicle && rise <= 0.035f) || distance >= needed)
                    return distance;
                float slope = rise / distance;
                if (slope < bestSlope) { best = distance; bestSlope = slope; }
                if (distance >= limit) return best;
            }
        }

        public bool TryHeight(float x, float z, out float height)
        {
            var delta = new Vector3(x - Threshold.X, 0, z - Threshold.Z);
            float along = delta.Dot(Out), side = delta.Dot(Right);
            height = Threshold.Y;
            if (along >= -0.04f && along <= Landing && MathF.Abs(side) <= Width * 0.5f + 0.002f) return true;
            var distance = new Vector3(x - RunStart.X, 0, z - RunStart.Z);
            along = distance.Dot(RunOut);
            side = distance.Dot(RunRight);
            if (along < -0.002f || along > Run + Toe + 0.002f || MathF.Abs(side) > Width * 0.5f + 0.002f) return false;
            float t = Math.Clamp(along / Run, 0f, 1f);
            if (Steps > 0) t = MathF.Min(Steps, MathF.Floor(t * Steps) + 1f) / Steps;
            height = Mathf.Lerp(Threshold.Y, FootCenter, t);
            if (along > Run)
                {
                float d = Math.Clamp((along - Run) / Toe, 0f, 1f);
                float s = Math.Clamp(side * 2f / Width, -1f, 1f);
                height = FootCenter + (s < 0f ? MathF.Max(0f, d - (1f + s)) * (FootLeft - FootCenter)
                    : MathF.Min(d, s) * (FootRight - FootCenter));
            }
            return true;
        }

        public static Mesh BuildVisual(BuildingEntryAccess plan)
        {
            var builder = new EntryAccessGeometry();
            builder.Add(plan);
            var mesh = builder.Commit();
            mesh.SurfaceSetMaterial(0, GD.Load<ShaderMaterial>("res://assets/house_surfaces/building.tres"));
            return mesh;
        }
    }
}
