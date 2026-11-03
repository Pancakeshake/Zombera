// Scope: pure id mapping from the VFX impact matrix's cue ids to the two existing bullet-impact cues.
using System;

namespace Zombera.Audio
{
    /// <summary>
    ///     The one place to extend when a surface-specific clip exists: every <c>Bullet.Impact*</c> id except flesh
    ///     maps to <see cref="SfxCueKind.BulletImpactWorld" />. <c>Melee.Block</c> and <c>Melee.Parry</c> are
    ///     deliberately silent because <see cref="SfxBlockCueRoute" /> already owns that audio. No dictionary and
    ///     no allocation: two string comparisons on the hot path.
    /// </summary>
    public static class SfxImpactCueMap
    {
        public const string FleshId = "Bullet.ImpactFlesh";
        public const string BulletPrefix = "Bullet.Impact";

        public static SfxCueKind Map(string cueId)
        {
            if (string.IsNullOrEmpty(cueId)) return SfxCueKind.None;
            if (string.Equals(cueId, FleshId, StringComparison.Ordinal)) return SfxCueKind.BulletImpactFlesh;
            if (cueId.StartsWith(BulletPrefix, StringComparison.Ordinal)) return SfxCueKind.BulletImpactWorld;
            return SfxCueKind.None;
        }

        /// <summary>Known-silent ids are not "unknown": they are owned elsewhere and must never log.</summary>
        public static bool IsKnownSilent(string cueId)
        {
            return string.Equals(cueId, "Melee.Block", StringComparison.Ordinal) ||
                   string.Equals(cueId, "Melee.Parry", StringComparison.Ordinal);
        }
    }
}
