// Scope: the serialized look of a baked survivor body (uniform scale + one palette tint). Unity-free so
// the offline jobs-lab links it directly.
using System;
using System.Globalization;

namespace Zombera.Characters
{
    /// <summary>What <c>NpcAppearanceVariantSpawner</c> rolled for a non-UMA body.</summary>
    public readonly struct SurvivorLook
    {
        public SurvivorLook(float scale, int tintIndex)
        {
            Scale = scale;
            TintIndex = tintIndex;
        }

        public float Scale { get; }

        /// <summary>Index into the spawner's palette, or -1 when the body carries no tint.</summary>
        public int TintIndex { get; }
    }

    /// <summary>Formats <c>v1|&lt;scale R invariant&gt;|&lt;tintIndex&gt;</c> and validates it on the way back in.</summary>
    public static class SurvivorLookCodec
    {
        private const string Version = "v1";
        private const float MinScale = 0.5f;
        private const float MaxScale = 2f;

        public static string Serialize(SurvivorLook look)
        {
            return Version + "|" +
                   look.Scale.ToString("R", CultureInfo.InvariantCulture) + "|" +
                   look.TintIndex.ToString(CultureInfo.InvariantCulture);
        }

        public static bool TryParse(string json, out SurvivorLook look)
        {
            look = default;
            if (string.IsNullOrEmpty(json)) return false;

            var parts = json.Split('|');
            if (parts.Length != 3) return false;
            if (!string.Equals(parts[0], Version, StringComparison.Ordinal)) return false;

            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
                return false;
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tintIndex))
                return false;

            if (!IsFinite(scale)) return false;
            if (scale < MinScale || scale > MaxScale) return false;
            if (tintIndex < -1) return false;

            look = new SurvivorLook(scale, tintIndex);
            return true;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
