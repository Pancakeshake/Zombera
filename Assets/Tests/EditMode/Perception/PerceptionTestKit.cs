// Shared builders and tick helpers for the perception EditMode tests (pure C#, no UnityEngine).
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    internal static class PerceptionTestKit
    {
        public const float Epsilon = 1e-4f;

        public static PerceptionTuning Tuning()
        {
            return PerceptionTuning.CreateDefault();
        }

        public static ObserverSense Observer(int id, float x, float z, float yaw, float sightRange)
        {
            return new ObserverSense
            {
                Id = id,
                Position = new PVec2(x, z),
                FacingYawDegrees = yaw,
                SightRange = sightRange,
                PerceptionMultiplier = 1f,
                HearingMultiplier = 1f
            };
        }

        public static TargetExposure Target(int id, float x, float z, PerceptionPosture posture, float speedMps, int stealthLevel, float light01)
        {
            return new TargetExposure
            {
                Id = id,
                Position = new PVec2(x, z),
                Posture = posture,
                SpeedMps = speedMps,
                StealthLevel = stealthLevel,
                Light01 = light01
            };
        }

        /// <summary>Pushes a fresh pair to an exact meter value through the public sight path.</summary>
        public static void SetValue(AwarenessTable table, int observerId, int targetId, float value, PVec2 position, PerceptionTuning tuning)
        {
            table.ApplySight(observerId, targetId, 1f, position, value / tuning.RiseRatePerSecond);
        }

        public static void ApplyUnseen(AwarenessTable table, int observerId, int targetId, float seconds, float dt, PVec2 position)
        {
            int steps = (int)(seconds / dt + 0.5f);
            for (int i = 0; i < steps; i++)
            {
                table.ApplySight(observerId, targetId, 0f, position, dt);
            }
        }

        public static float TimeToAlerted(AwarenessTable table, in ObserverSense observer, in TargetExposure target, float dt, float maxSeconds, PerceptionTuning tuning)
        {
            float elapsed = 0f;
            int steps = (int)(maxSeconds / dt + 0.5f);
            for (int i = 0; i < steps; i++)
            {
                float visibility = SightModel.Visibility(in observer, in target, 1f, tuning);
                table.ApplySight(observer.Id, target.Id, visibility, target.Position, dt);
                elapsed += dt;
                if (table.StateOf(observer.Id, target.Id) == AwarenessState.Alerted) return elapsed;
            }
            return float.PositiveInfinity;
        }

        /// <summary>Triangle wave in [0, length], used to walk a target back and forth at a fixed speed.</summary>
        public static float PingPong(float value, float length)
        {
            float wrapped = value % (2f * length);
            if (wrapped < 0f) wrapped += 2f * length;
            return length - System.MathF.Abs(wrapped - length);
        }
    }
}
