using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Declared overdraw class. The values are screen-fills at 10 m.</summary>
    public enum OverdrawClass
    {
        Tiny = 0,
        Small = 1,
        Medium = 2,
        Large = 3,
        Huge = 4
    }

    /// <summary>Converts a declared overdraw class and a camera distance to estimated screen-fills.</summary>
    public static class OverdrawScreenFill
    {
        private const float ReferenceDistance = 10f;
        private const float ReferenceDistanceSquared = ReferenceDistance * ReferenceDistance;
        private const float FloorFraction = 0.02f;

        public static float BaseScreenFill(OverdrawClass overdraw)
        {
            switch (overdraw)
            {
                case OverdrawClass.Tiny: return 0.002f;
                case OverdrawClass.Small: return 0.01f;
                case OverdrawClass.Medium: return 0.05f;
                case OverdrawClass.Large: return 0.2f;
                case OverdrawClass.Huge: return 0.6f;
                default: return 0.01f;
            }
        }

        /// <summary>1/d² falloff from the 10 m declaration, clamped by a floor so far effects still count.</summary>
        public static float EstimateScreenFill(OverdrawClass overdraw, float distance)
        {
            var baseFill = BaseScreenFill(overdraw);
            var safeDistance = distance < 1f ? 1f : distance;
            var scaled = baseFill * (ReferenceDistanceSquared / (safeDistance * safeDistance));
            var floor = baseFill * FloorFraction;
            return scaled < floor ? floor : scaled;
        }
    }
}
