// Scope: pure footprint geometry for the horse's shot collider, shared by the prefab builder, the
// runtime body and the offline tests.
using System;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     The horse body as an axis-aligned box at the root: full footprint width and length, and the body
    ///     height up from the root. Every firearm shot casts against <c>Physics.DefaultRaycastLayers</c>, which
    ///     includes the Default layer, so a collider of this shape on the horse root is what a bullet hits. A
    ///     muzzle above <see cref="Top" /> cannot start inside it.
    /// </summary>
    public readonly struct HorseShotBox
    {
        /// <summary>Body height used when the caller has no tuning value.</summary>
        public const float DefaultBodyHeight = 1.7f;

        public readonly float Width;
        public readonly float Length;
        public readonly float Height;
        public readonly float CenterY;

        public HorseShotBox(float halfWidth, float halfLength, float bodyHeight = DefaultBodyHeight)
        {
            Width = Math.Max(0.1f, halfWidth * 2f);
            Length = Math.Max(0.1f, halfLength * 2f);
            Height = Math.Max(0.1f, bodyHeight);
            CenterY = Height * 0.5f;
        }

        /// <summary>World height of the box's top face above the horse root.</summary>
        public float Top => Height;

        /// <summary>True when a ray starting at this height cannot begin inside the body box.</summary>
        public bool MuzzleStartsAbove(float muzzleHeight)
        {
            return muzzleHeight > Top;
        }
    }
}
