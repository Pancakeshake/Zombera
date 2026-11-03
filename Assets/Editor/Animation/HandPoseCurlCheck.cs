// Probe/test helper: pure comparison behind the probe's "clearly more curled than Relaxed" assert.
// Kept in the Editor-only assembly (Zombera.Editor) so it never ships in the player.
// Free of UnityEngine so the offline NUnit suite can compile it directly.
namespace Zombera.Editor.Animation
{
    public static class HandPoseCurlCheck
    {
        public const float MinAngleDelta = 5f;
        public const float MinMuscleDelta = 0.05f;

        public static bool IsAboveRelaxed(float angle, float baseAngle, float muscle, float baseMuscle)
        {
            return angle >= baseAngle + MinAngleDelta && muscle <= baseMuscle - MinMuscleDelta;
        }
    }
}
