// Uniform sampling inside a cone (spherical cap) around local +Z; the adapter rotates it into aim space.
using System;
using Zombera.Core;

namespace Zombera.Combat.Firearms
{
    /// <summary>Unit direction in a local frame whose +Z is the aim axis.</summary>
    public readonly struct ConeDirection
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public ConeDirection(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    public static class ShotSpreadSampler
    {
        private const float TwoPi = 6.283185307179586f;
        private const float DegreesToRadians = 0.017453292519943295f;

        public static ConeDirection Sample(IRandomSource random, float halfAngleDegrees)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (!(halfAngleDegrees > 0f))
            {
                return new ConeDirection(0f, 0f, 1f);
            }

            var angle = halfAngleDegrees > 180f ? 180f : halfAngleDegrees;
            var cosMax = (float)Math.Cos(angle * (double)DegreesToRadians);
            var cosTheta = cosMax + ((1f - cosMax) * random.NextFloat01());
            if (cosTheta > 1f)
            {
                cosTheta = 1f;
            }

            var sinTheta = (float)Math.Sqrt(Math.Max(0.0, 1.0 - ((double)cosTheta * cosTheta)));
            var phi = random.NextFloat01() * TwoPi;
            return new ConeDirection(
                sinTheta * (float)Math.Cos(phi),
                sinTheta * (float)Math.Sin(phi),
                cosTheta);
        }
    }
}
