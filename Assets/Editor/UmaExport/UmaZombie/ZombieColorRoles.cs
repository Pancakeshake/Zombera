// ZombieColorRoles.cs
// Pure classification of one UMA shared colour for the baked zombie look (design §2.1): which
// colours the seam leaves to the profile (skin/hair/eyes), which it rewrites in the recipe
// (garments/lips/eye base) and which it must not touch at all.
// "Pure" by the UMA-zombies brief: no UnityEditor reference, no native Unity API, no MonoBehaviour.

using System;

namespace Zombera.Editor
{
    /// <summary>What a <c>UMAData.UMARecipe.sharedColors</c> entry means to the zombie pass.</summary>
    public enum ZombieColorRole
    {
        Skip = 0,
        Skin = 1,
        Hair = 2,
        Eyes = 3,
        Lips = 4,
        EyeBase = 5,
        Garment = 6
    }

    /// <summary>
    ///     Classifies a shared colour by its UMA name and its index in the recipe. The eye base
    ///     (<c>Eye Overlay</c>) is UNNAMED, so it can only be recognised by position: index 4 on the
    ///     male base recipe and index 5 on the female one.
    /// </summary>
    public static class ZombieColorRoles
    {
        private const string SkinName = "Skin";
        private const string HairName = "Hair";
        private const string EyesName = "Eyes";
        private const string LipstickName = "Lipstick";
        private const string TattooName = "Tattoo";
        private const string SharedColorFiveName = "SharedColor 5";

        private const string MaleRace = "HumanMale";
        private const string FemaleRace = "HumanFemale";

        private const int MaleEyeBaseIndex = 4;
        private const int FemaleEyeBaseIndex = 5;

        /// <summary>
        ///     Maps <paramref name="sharedColorName" /> at <paramref name="index" /> in
        ///     <paramref name="race" />'s recipe to the role the zombie pass gives it. Never throws.
        /// </summary>
        public static ZombieColorRole Classify(string sharedColorName, int index, string race)
        {
            if (EqualsName(sharedColorName, SkinName)) return ZombieColorRole.Skin;
            if (EqualsName(sharedColorName, HairName)) return ZombieColorRole.Hair;
            if (EqualsName(sharedColorName, EyesName)) return ZombieColorRole.Eyes;
            if (EqualsName(sharedColorName, LipstickName)) return ZombieColorRole.Lips;

            // Both are declared by UMA's base recipes but carry no colour the zombie look should touch.
            if (EqualsName(sharedColorName, TattooName)) return ZombieColorRole.Skip;
            if (EqualsName(sharedColorName, SharedColorFiveName)) return ZombieColorRole.Skip;

            if (!string.IsNullOrEmpty(sharedColorName)) return ZombieColorRole.Garment;

            return IsEyeBaseIndex(index, race) ? ZombieColorRole.EyeBase : ZombieColorRole.Skip;
        }

        private static bool EqualsName(string value, string expected)
        {
            return string.Equals(value, expected, StringComparison.Ordinal);
        }

        private static bool IsEyeBaseIndex(int index, string race)
        {
            if (string.Equals(race, MaleRace, StringComparison.OrdinalIgnoreCase))
                return index == MaleEyeBaseIndex;

            if (string.Equals(race, FemaleRace, StringComparison.OrdinalIgnoreCase))
                return index == FemaleEyeBaseIndex;

            return false;
        }
    }
}
