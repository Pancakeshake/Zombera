// Headless regression checks for footfall spacing, landing transitions and surface eligibility.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        internal static bool RunFootContactSelfTest()
        {
            bool stride = true;
            foreach (var hz in new[] { 30, 60, 120 })
            {
                var walk = CountSteps(DirectWalkSpeedMps, hz, out var walkStrength);
                var run = CountSteps(DirectSprintSpeedMps, hz, out var runStrength);
                stride &= walk is >= 10 and <= 13 && run > walk && run <= 16 && runStrength > walkStrength;
            }
            var cadence = new FootContactCadence();
            const float dt = 0.016f;
            cadence.Advance(Vector2.Zero, dt, 0f, false, 1f, out _, out _);
            bool quiet = !cadence.Advance(Vector2.Zero, dt, 0f, true, 1f, out _, out _);
            quiet &= !cadence.Advance(Vector2.One * 100f, dt, 0f, true, 1f, out _, out _);
            quiet &= !cadence.Advance(Vector2.One * 100f, dt, 0.7f, false, 1f, out _, out _);
            bool landing = cadence.Advance(Vector2.One * 100f, dt, 0f, false, 1f, out var strength, out var landed) && landed && strength >= 0.85f;
            quiet &= !cadence.Advance(Vector2.One * 100f, dt, 0f, false, 1f, out _, out _);
            bool surfaces = ClassifyFootSurface(0f, false, FootstepSurface.GrassDirt, WeatherPreset.Clear) == FootContactSurface.Dirt &&
                ClassifyFootSurface(0f, false, FootstepSurface.Gravel, WeatherPreset.Clear) == FootContactSurface.Gravel &&
                ClassifyFootSurface(0.12f, false, FootstepSurface.GrassDirt, WeatherPreset.Storm) == FootContactSurface.ShallowWater &&
                ClassifyFootSurface(1.3f, false, FootstepSurface.GrassDirt, WeatherPreset.Clear) == null &&
                ClassifyFootSurface(0f, false, FootstepSurface.Asphalt, WeatherPreset.Clear) == null &&
                ClassifyFootSurface(0f, true, FootstepSurface.Gravel, WeatherPreset.Clear) == null &&
                ClassifyFootSurface(0f, false, FootstepSurface.GrassDirt, WeatherPreset.Storm) == null;
            var ok = stride && quiet && landing && surfaces;
            GD.Print($"[FootContacts] SelfTest={(ok ? "PASS" : "FAIL")} Strides={stride} IdleAirWarp={quiet} Landing={landing} Surfaces={surfaces}");
            return ok;
        }

        private static int CountSteps(float speed, int hz, out float strength)
        {
            var cadence = new FootContactCadence();
            int count = 0;
            strength = 0f;
            float dt = 1f / hz;
            for (var frame = 0; frame <= hz * 4; frame++)
            {
                if (!cadence.Advance(Vector2.Right * (frame * dt * speed), dt, 0f, true, 1f, out var force, out _)) continue;
                cadence.Accept();
                strength = force;
                count++;
            }
            return count;
        }
    }
}
