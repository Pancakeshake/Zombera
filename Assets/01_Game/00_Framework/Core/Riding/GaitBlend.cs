// Scope: the gait clip weights for a ground speed, blended between the horse's own gait speeds.
namespace Zombera.Riding
{
    /// <summary>
    ///     Clip weights for idle, walk, trot, canter and gallop. The blend runs between the horse's gait speeds
    ///     (its anchors), not the clips' ground speeds, so a horse holding a gait plays that one clip: two
    ///     blended footfall cycles never plant a hoof, and with the clips' ground speeds as anchors a horse
    ///     slower or faster than its clips blended two gaits at every steady speed. Playback rate stays the
    ///     caller's speed / clip ground speed.
    /// </summary>
    public static class GaitBlend
    {
        public const int ClipCount = 5;
        private const float MinSpeed = 0.0001f;

        /// <summary>
        ///     Writes five weights summing to 1. Anchors are walk, trot, canter and gallop speeds; each is raised
        ///     to at least the one before it, so an unordered tuning still blends monotonically.
        /// </summary>
        public static void Weights(float speed, float walk, float trot, float canter, float gallop, float[] weights)
        {
            for (var i = 0; i < ClipCount; i++) weights[i] = 0f;

            trot = trot > walk ? trot : walk;
            canter = canter > trot ? canter : trot;
            gallop = gallop > canter ? gallop : canter;

            if (speed <= walk)
            {
                var moving = walk > MinSpeed ? Clamp01(speed / walk) : 1f;
                weights[0] = 1f - moving;
                weights[1] = moving;
            }
            else if (speed <= trot) Blend(1, 2, walk, trot, speed, weights);
            else if (speed <= canter) Blend(2, 3, trot, canter, speed, weights);
            else if (speed <= gallop) Blend(3, 4, canter, gallop, speed, weights);
            else weights[4] = 1f;
        }

        private static void Blend(int from, int to, float fromSpeed, float toSpeed, float speed, float[] weights)
        {
            var t = toSpeed > fromSpeed ? Clamp01((speed - fromSpeed) / (toSpeed - fromSpeed)) : 1f;
            weights[from] = 1f - t;
            weights[to] = t;
        }

        private static float Clamp01(float value)
        {
            return value < 0f ? 0f : value > 1f ? 1f : value;
        }
    }
}
