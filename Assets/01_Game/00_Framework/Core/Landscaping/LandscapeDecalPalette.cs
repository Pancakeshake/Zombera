// Decal colours per op (PLAN §8.7). Procedural placeholders, not authored art: the op GLYPHS and the
// progress ring remain declared art gaps. Red marks protected ground on every op.
using System;

namespace Zombera.Landscaping
{
    public readonly struct LandscapeDecalColor
    {
        public readonly byte R;
        public readonly byte G;
        public readonly byte B;
        public readonly byte A;

        public LandscapeDecalColor(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public static LandscapeDecalColor Lerp(in LandscapeDecalColor from, in LandscapeDecalColor to, float t)
        {
            float clamp = t < 0f ? 0f : (t > 1f ? 1f : t);
            return new LandscapeDecalColor(
                (byte)Math.Round(from.R + (to.R - from.R) * clamp),
                (byte)Math.Round(from.G + (to.G - from.G) * clamp),
                (byte)Math.Round(from.B + (to.B - from.B) * clamp),
                (byte)Math.Round(from.A + (to.A - from.A) * clamp));
        }
    }

    public static class LandscapeDecalPalette
    {
        public static readonly LandscapeDecalColor Raise = new(96, 176, 92, 140);
        public static readonly LandscapeDecalColor Lower = new(226, 146, 54, 140);
        public static readonly LandscapeDecalColor Flatten = new(88, 178, 214, 140);
        public static readonly LandscapeDecalColor Smooth = new(178, 132, 226, 140);
        public static readonly LandscapeDecalColor Protected = new(222, 44, 38, 220);
        public static readonly LandscapeDecalColor Outline = new(245, 245, 245, 230);
        public static readonly LandscapeDecalColor Ring = new(255, 232, 150, 230);

        public static LandscapeDecalColor ForOp(LandscapeOp op)
        {
            switch (op)
            {
                case LandscapeOp.Raise:
                    return Raise;
                case LandscapeOp.Flatten:
                    return Flatten;
                case LandscapeOp.Smooth:
                    return Smooth;
                default:
                    return Lower;
            }
        }

        /// <summary>Op colour, blended to red where the protection blend is non-zero.</summary>
        public static LandscapeDecalColor Tint(LandscapeOp op, float protection)
        {
            LandscapeDecalColor fill = ForOp(op);
            return protection <= 0f ? fill : LandscapeDecalColor.Lerp(fill, Protected, protection * 0.85f);
        }
    }
}
