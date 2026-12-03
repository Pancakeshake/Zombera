// Exercises the same controller collision query, confirmed contact and delayed VFX used by combat.fire.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        internal static bool TestShotSurfaceRouting(GodotFirearmsBallisticsSystem ballistics)
        {
            var controller = new GodotPlaytestController { _colInitialized = true };
            controller._coopLobby.Free();
            bool ok = CheckSurfaceCase(controller, ballistics, 0f, "SM_Fence_Paling", CoverMaterialKind.WoodFence);
            ok &= CheckSurfaceCase(controller, ballistics, 8f, "SM_Fence_Chainlink", CoverMaterialKind.SheetMetal);
            ok &= CheckSurfaceCase(controller, ballistics, 16f, "SM_Wall_Concrete", CoverMaterialKind.ConcreteWall);
            ok &= CheckSurfaceCase(controller, ballistics, 24f, "Unclassified", CoverMaterialKind.None);
            var sky = new Vector3(-200f, 2f, -200f);
            ok &= !controller.TryShotSurface(sky, Vector3.Up, 12f, out _);
            var bursts = ballistics.Vfx.PenetrationVfx.TotalPenetrationBursts;
            ballistics.FireVisualShot(sky, Vector3.Up, 12f, null);
            AdvanceSurfaceTest(ballistics.Vfx, 0.12f);
            return ok && ballistics.Vfx.ActiveDecalCount == 0 && ballistics.Vfx.PenetrationVfx.TotalPenetrationBursts == bursts;
        }

        private static bool CheckSurfaceCase(GodotPlaytestController controller, GodotFirearmsBallisticsSystem ballistics,
            float z, string prefab, CoverMaterialKind expected)
        {
            var origin = new Vector3(-200f, 1.25f, z);
            controller.AddStaticSegment(new WorldCollisionSegment(-192f, z-2f, -192f, z+2f, 2f, true, 0.1f,
                material: FenceImpactMaterial(prefab)));
            if (!controller.TryShotSurface(origin, Vector3.Right, 16f, out var hit) || hit.Material != expected ||
                !hit.Normal.IsEqualApprox(Vector3.Left) || Mathf.Abs(hit.Position.X + 192.1f) > 0.005f) return false;
            var vfx = ballistics.Vfx;
            vfx.ClearTransientPools();
            var before = vfx.PenetrationVfx.TotalPenetrationBursts;
            ballistics.FireVisualShot(origin, Vector3.Right, 16f, hit);
            vfx.SpawnTracer(ballistics.LastTracerStart, ballistics.LastTracerEnd, false);
            var arrival = GodotBallisticsVfxAndReticle.TracerContactTime(origin.DistanceTo(hit.Position));
            AdvanceSurfaceTest(vfx, arrival * 0.5f); // Submitted at age zero.
            AdvanceSurfaceTest(vfx, arrival * 0.5f + 0.001f); // Submitted before contact even though dt crosses it.
            if (vfx.ActiveTracerCount != 1 || vfx.PenetrationVfx.TotalPenetrationBursts != before || vfx.ActiveDecalCount != 0) return false;
            AdvanceSurfaceTest(vfx, 0.001f); // First submitted frame at or past contact.
            int expectedCount = expected == CoverMaterialKind.None ? 0 : 1;
            return vfx.ActiveTracerCount == 1 && ballistics.LastTracerEnd.IsEqualApprox(hit.Position) &&
                vfx.PenetrationVfx.TotalPenetrationBursts == before + expectedCount &&
                vfx.CoverDecalCount(expected) == expectedCount && vfx.ActiveDecalCount == expectedCount && vfx.ActiveSparkCount == 0;
        }

        private static void AdvanceSurfaceTest(GodotBallisticsVfxAndReticle vfx, float dt) =>
            vfx.Update(dt, 0f, "", 1, 1, 0, false, 0f, false, false);
    }
}
