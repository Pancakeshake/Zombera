// Scope the mounted collision override to authored sectional door approaches and the corresponding straight parking bay.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class AuthoredBuildingPerimeter
    {
        internal bool HasVehicleBays { get; private set; }

        internal bool TryGarageFloor(EnterableBuildingProxy proxy, Vector2 world, out float y)
        {
            y = 0f;
            if (!HasVehicleBays || !Contains(world,0f)) return false;
            foreach (var d in proxy.Doors)
            {
                if (!d.VehicleOpening || d.BlocksMovement || !InBay(proxy,d,world,0f,out float along)) continue;
                if (along > 0.04f) continue;
                y = d.WorldPos.Y;
                return true;
            }
            return false;
        }

        internal bool TryGarageCollision(EnterableBuildingProxy proxy, Vector2 at, float yaw, float halfWidth, float halfLength,
            float vehicleHeight, out bool blocked)
        {
            blocked = false;
            if (!HasVehicleBays) return false;
            bool nearOpening = false;
            foreach (var d in proxy.Doors)
                if (d.VehicleOpening && InBay(proxy,d,at,halfWidth,out _)) { nearOpening = true; break; }
            if (!nearOpening) return false;
            var right = new Vector2(MathF.Cos(yaw),-MathF.Sin(yaw));
            var forward = new Vector2(-right.Y,right.X);
            foreach (var wall in _spans)
            {
                if (wall.Door >= 0 && ClearsVehicle(proxy.Doors[wall.Door], vehicleHeight)) continue;
                if (!TouchesVehicle(wall.Start-at,wall.End-at,right,forward,halfWidth,halfLength)) continue;
                blocked = true;
                break;
            }
            return true;
        }

        private static bool ClearsVehicle(EnterableDoorRecord d, float height) =>
            d.VehicleOpening && !d.BlocksMovement && d.HeightM >= height + 0.04f;

        private static bool InBay(EnterableBuildingProxy p, EnterableDoorRecord d, Vector2 world, float margin, out float along)
        {
            float yaw = p.YawRad + d.LocalYawRad;
            var outward = new Vector2(-MathF.Sin(yaw),-MathF.Cos(yaw));
            var delta = world - new Vector2(d.WorldPos.X,d.WorldPos.Z);
            along = delta.Dot(outward);
            return along <= 12f && along >= -MathF.Max(p.WidthM,p.DepthM) &&
                MathF.Abs(delta.Cross(outward)) <= d.WidthM * 0.5f + margin;
        }

        private static bool TouchesVehicle(Vector2 a, Vector2 b, Vector2 right, Vector2 front, float w, float l)
        {
            const float skin = 0.035f;
            float lo=0f, hi=1f;
            return ClipAxis(a.Dot(right),(b-a).Dot(right),w+skin,ref lo,ref hi) &&
                   ClipAxis(a.Dot(front),(b-a).Dot(front),l+skin,ref lo,ref hi);
        }

        private static bool ClipAxis(float value, float delta, float limit, ref float lo, ref float hi)
        {
            if (MathF.Abs(delta) < 0.00001f) return MathF.Abs(value) <= limit;
            float a=(-limit-value)/delta, b=(limit-value)/delta;
            lo=MathF.Max(lo,MathF.Min(a,b)); hi=MathF.Min(hi,MathF.Max(a,b));
            return lo<=hi;
        }
    }
}
