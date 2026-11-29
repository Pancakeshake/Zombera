using System;

// Keeps captured crowd headings in radians; 4-value captures keep the old displacement fallback.
internal static class CrowdHeading
{
    public static float Resolve(float heading, float velocityX, float velocityY, float velocityZ)
    {
        if (float.IsFinite(heading)) return heading;
        return velocityX * velocityX + velocityY * velocityY + velocityZ * velocityZ > 0.0001f
            ? MathF.Atan2(velocityX, velocityZ)
            : 0f;
    }

    // Shortest arc so a +pi to -pi crossing does not spin the pedestrian the long way round.
    public static float Interpolate(float from, float to, float fraction)
    {
        return from + MathF.IEEERemainder(to - from, 2f * MathF.PI) * fraction;
    }
}
