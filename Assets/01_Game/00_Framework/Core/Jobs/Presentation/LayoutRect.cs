// Design-pixel rectangle shared by the pure Jobs-tab layout. No UnityEngine dependency.
using System;

namespace Zombera.Jobs.Presentation
{
    /// <summary>
    ///     Axis-aligned rectangle in the 1672x940 HUD design frame (origin top-left, y grows down).
    ///     Kept separate from <c>Rect</c>/<c>RectTransform</c> so the layout can be tested offline.
    /// </summary>
    public readonly struct LayoutRect : IEquatable<LayoutRect>
    {
        public readonly float X;
        public readonly float Y;
        public readonly float W;
        public readonly float H;

        public LayoutRect(float x, float y, float w, float h)
        {
            X = x;
            Y = y;
            W = w;
            H = h;
        }

        public float Right => X + W;

        public float Bottom => Y + H;

        public float CenterX => X + (W * 0.5f);

        public float CenterY => Y + (H * 0.5f);

        public bool Contains(float x, float y) => x >= X && x < Right && y >= Y && y < Bottom;

        public bool Overlaps(in LayoutRect other) =>
            X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

        public bool IsInside(in LayoutRect bounds, float tolerance = 0.01f) =>
            X >= bounds.X - tolerance && Y >= bounds.Y - tolerance &&
            Right <= bounds.Right + tolerance && Bottom <= bounds.Bottom + tolerance;

        public bool IsEmpty => W <= 0f || H <= 0f;

        public bool Equals(LayoutRect other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && W.Equals(other.W) && H.Equals(other.H);

        public override bool Equals(object obj) => obj is LayoutRect other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = X.GetHashCode();
                hash = (hash * 397) ^ Y.GetHashCode();
                hash = (hash * 397) ^ W.GetHashCode();
                return (hash * 397) ^ H.GetHashCode();
            }
        }

        public override string ToString() =>
            "(" + X + "," + Y + "," + W + "," + H + ")";
    }
}
