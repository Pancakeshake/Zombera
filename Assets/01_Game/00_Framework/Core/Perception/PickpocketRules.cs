// Pickpocket geometry: who counts as standing in the victim's blind rear arc.
using System;

namespace Zombera.Perception
{
    public static class PickpocketRules
    {
        /// <summary>True when the thief is outside the victim's peripheral cone (behind them).</summary>
        public static bool IsBehind(PVec2 victimPos, float victimYaw, PVec2 thiefPos, PerceptionTuning t)
        {
            PVec2 forward = PVec2.FromYawDegrees(victimYaw);
            float angle = PVec2.SignedAngleDegrees(forward, thiefPos - victimPos);
            return MathF.Abs(angle) > t.PeripheralHalfAngle;
        }
    }
}
