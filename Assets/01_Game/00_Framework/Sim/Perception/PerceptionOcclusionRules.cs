// How a ray's distinct blockers turn into sight/sound transmission. Pure so the rules are testable without physics.
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    /// <summary>What a physics hit means to perception. <see cref="Unit" /> hits are ignored entirely.</summary>
    public enum PerceptionBlockerKind
    {
        Unit = 0,
        DoorOpen = 1,
        DoorClosed = 2,
        Solid = 3,

        /// <summary>
        ///     A collider carrying an <see cref="IPerceptionOccluder" /> (window glass, shutter, closed door proxy),
        ///     or a hit point that answers as a sight portal on the world-space provider.
        /// </summary>
        Occluder = 4
    }

    /// <summary>
    ///     Sight is binary per the P2 host contract: any solid (or closed door leaf) blocks, an open door and
    ///     every Unit collider do not. Sound attenuates multiplicatively per distinct blocker.
    ///     An <see cref="PerceptionBlockerKind.Occluder" /> contributes its own factor instead of a default:
    ///     sight is the product of the occluders' SightTransmission01, sound the product of their
    ///     SoundTransmission01 (a solid wall or closed door still forces sight to 0).
    /// </summary>
    public static class PerceptionOcclusionRules
    {
        /// <summary>1 when every blocker is transparent, 0 as soon as one solid or closed door is in the way.</summary>
        public static float SightTransmission(PerceptionBlockerKind[] blockers, int count, PerceptionTuning tuning)
        {
            return SightTransmission(blockers, null, count, tuning);
        }

        /// <summary>As <see cref="SightTransmission(PerceptionBlockerKind[], int, PerceptionTuning)" />, with per-hit occluder factors.</summary>
        public static float SightTransmission(
            PerceptionBlockerKind[] blockers,
            float[] occluderFactors,
            int count,
            PerceptionTuning tuning)
        {
            if (blockers == null || count <= 0) return 1f;

            var safeCount = count > blockers.Length ? blockers.Length : count;
            var transmission = 1f;
            for (var i = 0; i < safeCount; i++)
            {
                var kind = blockers[i];
                if (kind == PerceptionBlockerKind.Solid || kind == PerceptionBlockerKind.DoorClosed) return 0f;
                if (kind == PerceptionBlockerKind.Occluder) transmission *= FactorAt(occluderFactors, i);
            }

            return Clamp01(transmission);
        }

        /// <summary>Product of every distinct blocker's transmission; units, open doors and ignored hits pass.</summary>
        public static float SoundTransmission(PerceptionBlockerKind[] blockers, int count, PerceptionTuning tuning)
        {
            return SoundTransmission(blockers, null, count, tuning);
        }

        /// <summary>As <see cref="SoundTransmission(PerceptionBlockerKind[], int, PerceptionTuning)" />, with per-hit occluder factors.</summary>
        public static float SoundTransmission(
            PerceptionBlockerKind[] blockers,
            float[] occluderFactors,
            int count,
            PerceptionTuning tuning)
        {
            if (blockers == null || count <= 0 || tuning == null) return 1f;

            var transmission = 1f;
            var safeCount = count > blockers.Length ? blockers.Length : count;
            for (var i = 0; i < safeCount; i++)
            {
                switch (blockers[i])
                {
                    case PerceptionBlockerKind.DoorClosed:
                        transmission *= tuning.ClosedDoorSoundTransmission;
                        break;
                    case PerceptionBlockerKind.Solid:
                        transmission *= tuning.WallSoundTransmission;
                        break;
                    case PerceptionBlockerKind.Occluder:
                        transmission *= FactorAt(occluderFactors, i);
                        break;
                }
            }

            return Clamp01(transmission);
        }

        private static float FactorAt(float[] factors, int index)
        {
            if (factors == null || index < 0 || index >= factors.Length) return 0f;
            return Clamp01(factors[index]);
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }
    }
}
