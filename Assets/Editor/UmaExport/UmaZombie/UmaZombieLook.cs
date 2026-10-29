// Pure colour maths for the baked UMA zombie look (§2.1 pass 1, §R1 Look row).
// Editor-side only: no UnityEditor reference, no native Unity APIs, no MonoBehaviour. Every
// transform is deterministic from its inputs; jitter uses System.Random(seed), never UnityEngine.Random.

using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Stateless colour transforms applied to a civilian's appearance before UMA bakes the atlas:
    ///     grey-green skin that keeps its luminance, pale eyes, drained hair, grimy garments, grey-violet lips.
    /// </summary>
    public static class UmaZombieLook
    {
        // Rec.709 luma coefficients. Used for both the grey blend and the ordering-preserving skin tint.
        private const float Rec709Red = 0.2126f;
        private const float Rec709Green = 0.7152f;
        private const float Rec709Blue = 0.0722f;

        // Grime strength is jittered by ±25% of the configured value, seeded per (seed, garmentIndex).
        private const float GrimeJitterFraction = 0.25f;

        // FNV-1a 64-bit: offset basis and prime. A stable hash, unlike string.GetHashCode.
        private const ulong FnvOffsetBasis = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        // Guards the tint-luminance division; a black tint simply targets black.
        private const float MinLuminance = 1e-6f;

        /// <summary>Rec.709 relative luminance of a colour; alpha is ignored.</summary>
        public static float Luminance(Color color)
        {
            return (Rec709Red * color.r) + (Rec709Green * color.g) + (Rec709Blue * color.b);
        }

        /// <summary>
        ///     Darkens the civilian to <paramref name="p" />.skinDarken of its luminance, pulls saturation
        ///     toward the race's inverse (neutralising) zombie tint, then applies a deterministic
        ///     ±<paramref name="p" />.skinJitter scale. Both the grey and the tint target the darkened
        ///     luminance, so the whole result darkens. Alpha is kept.
        /// </summary>
        /// <param name="raceName">The baked race; an ordinal-ignore-case "Female" fragment picks the female tint.</param>
        public static Color Skin(Color civilian, int seed, UmaZombieLookParams p, string raceName)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));

            var targetLuminance = Luminance(civilian) * EffectiveSkinDarken(p.skinDarken);
            var grey = new Color(targetLuminance, targetLuminance, targetLuminance, civilian.a);
            var tint = ScaleTintToLuminance(SkinTintForRace(p, raceName), targetLuminance);
            var skin = Color.Lerp(grey, tint, Mathf.Clamp01(p.skinTintStrength));

            var jitter = JitterFactor(seed, p.skinJitter);
            var jittered = new Color(skin.r * jitter, skin.g * jitter, skin.b * jitter, civilian.a);
            return ClampRgb(jittered);
        }

        // The crowd bodies are HumanMale / HumanFemale; anything without "Female" (including an empty
        // race) takes the male tint, which is also the older single-tint look.
        private static Color SkinTintForRace(UmaZombieLookParams p, string raceName)
        {
            var female = !string.IsNullOrEmpty(raceName) &&
                         raceName.IndexOf("Female", StringComparison.OrdinalIgnoreCase) >= 0;
            return female ? p.zombieSkinTintFemale : p.zombieSkinTintMale;
        }

        // F14e calibration exponents, fitted per channel from the real F14b (tan) and F14d (blue)
        // Unity renders: rendered_sRGB = texture_sRGB * skin_linear^exponent. p = 1 is a plain
        // display-domain multiply; the fitted values are within 4% of it. The F14d model assumed a
        // LINEAR multiply, which predicts neutral for its inverse-linear tint and is why it rendered
        // blue. Kept public so the offline tests can assert the real rendered colour of a pick.
        public const float RenderedRedExponent = 0.890f;
        public const float RenderedGreenExponent = 0.963f;
        public const float RenderedBlueExponent = 0.974f;

        /// <summary>
        ///     The calibrated rendered colour of a skin texel: the sRGB-encoded body texture multiplied,
        ///     in the display domain, by the linear skin colour raised to its per-channel exponent.
        ///     Purely a prediction/model helper for tuning and tests; it does not run during a bake.
        /// </summary>
        public static Color Rendered(Color skinTexelSrgb, Color skin)
        {
            return new Color(
                RenderedChannel(skinTexelSrgb.r, skin.r, RenderedRedExponent),
                RenderedChannel(skinTexelSrgb.g, skin.g, RenderedGreenExponent),
                RenderedChannel(skinTexelSrgb.b, skin.b, RenderedBlueExponent),
                skinTexelSrgb.a);
        }

        private static float RenderedChannel(float texel, float skin, float exponent)
        {
            return Mathf.Clamp01(texel * Mathf.Pow(Mathf.Clamp01(skin), exponent));
        }

        /// <summary>The iris colour (pale grey by default), clamped to 0..1.</summary>
        public static Color Iris(UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            return ClampRgb(p.irisColor);
        }

        /// <summary>The eye-base colour (yellowed by default), clamped to 0..1.</summary>
        public static Color EyeBase(UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            return ClampRgb(p.eyeBaseColor);
        }

        /// <summary>Desaturates the civilian hair, then darkens it by <see cref="UmaZombieLookParams.hairDarken" />.</summary>
        public static Color Hair(Color civilian, UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));

            var grey = Greyscale(civilian);
            var desaturated = Color.Lerp(civilian, grey, Mathf.Clamp01(p.hairDesaturate));
            var darken = 1f - Mathf.Clamp01(p.hairDarken);
            var darkened = new Color(desaturated.r * darken, desaturated.g * darken, desaturated.b * darken, civilian.a);
            return ClampRgb(darkened);
        }

        /// <summary>
        ///     Desaturates and multiplies a garment colour, then lerps it toward
        ///     <see cref="UmaZombieLookParams.grimeColor" /> with a ±25% strength jitter from
        ///     (<paramref name="seed" />, <paramref name="garmentIndex" />). Alpha is kept.
        /// </summary>
        public static Color Garment(Color civilian, int seed, int garmentIndex, UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));

            var desaturated = Color.Lerp(civilian, Greyscale(civilian), Mathf.Clamp01(p.garmentDesaturate));
            var multiplied = new Color(
                desaturated.r * p.garmentMultiply,
                desaturated.g * p.garmentMultiply,
                desaturated.b * p.garmentMultiply,
                civilian.a);

            var grime = new Color(p.grimeColor.r, p.grimeColor.g, p.grimeColor.b, civilian.a);
            var strength = GrimeStrength(seed, garmentIndex, p.grimeStrength);
            var grimy = Color.Lerp(multiplied, grime, strength);
            return ClampRgb(CapAtInputLuminance(grimy, civilian));
        }

        /// <summary>The lip colour (grey-violet by default), clamped to 0..1.</summary>
        public static Color Lips(UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            return ClampRgb(p.lipColor);
        }

        /// <summary>
        ///     FNV-1a (64-bit) over the invariant-culture text of every parameter field, as 16 lowercase
        ///     hex characters. Stable across runs; any field change changes the hash.
        /// </summary>
        public static string ParamsHash(UmaZombieLookParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));

            var hash = Fnv1a64(BuildParamsText(p));
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        // A look asset serialized before skinDarken existed deserializes it as 0; treat that (and any
        // negative) as the default rather than baking a black twin. Values above 1 mean "no darkening".
        private static float EffectiveSkinDarken(float configured)
        {
            if (configured <= 0f) return UmaZombieLookParams.DefaultSkinDarken;
            return Mathf.Clamp01(configured);
        }

        /// <summary>Scales the tint's RGB so its luminance matches the civilian's, preserving ordering.</summary>
        private static Color ScaleTintToLuminance(Color tint, float targetLuminance)
        {
            var tintLuminance = Luminance(tint);
            if (tintLuminance <= MinLuminance) return new Color(0f, 0f, 0f, tint.a);

            var scale = targetLuminance / tintLuminance;
            return new Color(tint.r * scale, tint.g * scale, tint.b * scale, tint.a);
        }

        private static Color Greyscale(Color color)
        {
            var grey = Luminance(color);
            return new Color(grey, grey, grey, color.a);
        }

        private static float JitterFactor(int seed, float amount)
        {
            if (amount <= 0f) return 1f;

            var random = new System.Random(seed);
            var offset = ((float)random.NextDouble() * 2f) - 1f;
            return 1f + (offset * amount);
        }

        private static float GrimeStrength(int seed, int garmentIndex, float configuredStrength)
        {
            var random = new System.Random(CombineSeed(seed, garmentIndex));
            var offset = ((float)random.NextDouble() * 2f) - 1f;
            var strength = configuredStrength * (1f + (offset * GrimeJitterFraction));
            return Mathf.Clamp01(strength);
        }

        // Grime is lighter than near-black cloth, so the lerp alone can lift a very dark garment above its
        // input luminance. The look must always read darker, so cap that case just below the input. Typical
        // cloth is already darker and is returned untouched.
        private static Color CapAtInputLuminance(Color garment, Color civilian)
        {
            var inputLuminance = Luminance(civilian);
            var outputLuminance = Luminance(garment);
            if (inputLuminance <= 0f || outputLuminance < inputLuminance) return garment;

            var scale = (inputLuminance * 0.999f) / outputLuminance;
            return new Color(garment.r * scale, garment.g * scale, garment.b * scale, garment.a);
        }

        // Mixing the two ints keeps neighbouring garment indices from sharing a seed.
        private static int CombineSeed(int seed, int garmentIndex)
        {
            unchecked
            {
                var mixed = (uint)seed * 2654435761u;
                mixed ^= (uint)garmentIndex * 2246822519u;
                return (int)mixed;
            }
        }

        private static Color ClampRgb(Color color)
        {
            return new Color(
                Mathf.Clamp01(color.r),
                Mathf.Clamp01(color.g),
                Mathf.Clamp01(color.b),
                color.a);
        }

        private static ulong Fnv1a64(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var hash = FnvOffsetBasis;
            for (var i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                hash = unchecked(hash * FnvPrime);
            }

            return hash;
        }

        // One canonical, labelled line per field. "R" round-trips a float; invariant culture keeps the
        // text identical on every machine, which is what makes the hash a stable asset fingerprint.
        private static string BuildParamsText(UmaZombieLookParams p)
        {
            var text = new StringBuilder(320);
            AppendColor(text, "zombieSkinTintMale", p.zombieSkinTintMale);
            AppendColor(text, "zombieSkinTintFemale", p.zombieSkinTintFemale);
            AppendFloat(text, "skinTintStrength", p.skinTintStrength);
            AppendFloat(text, "skinJitter", p.skinJitter);
            AppendFloat(text, "skinDarken", EffectiveSkinDarken(p.skinDarken));
            AppendColor(text, "irisColor", p.irisColor);
            AppendColor(text, "eyeBaseColor", p.eyeBaseColor);
            AppendFloat(text, "hairDesaturate", p.hairDesaturate);
            AppendFloat(text, "hairDarken", p.hairDarken);
            AppendFloat(text, "garmentMultiply", p.garmentMultiply);
            AppendFloat(text, "garmentDesaturate", p.garmentDesaturate);
            AppendColor(text, "grimeColor", p.grimeColor);
            AppendFloat(text, "grimeStrength", p.grimeStrength);
            AppendColor(text, "lipColor", p.lipColor);
            AppendInt(text, "addDecayOverlaysMale", p.addDecayOverlaysMale ? 1 : 0);
            AppendInt(text, "version", p.version);
            return text.ToString();
        }

        private static void AppendColor(StringBuilder text, string name, Color color)
        {
            text.Append(name).Append('=');
            AppendComponent(text, color.r);
            text.Append(',');
            AppendComponent(text, color.g);
            text.Append(',');
            AppendComponent(text, color.b);
            text.Append(',');
            AppendComponent(text, color.a);
            text.Append(';');
        }

        private static void AppendFloat(StringBuilder text, string name, float value)
        {
            text.Append(name).Append('=');
            AppendComponent(text, value);
            text.Append(';');
        }

        private static void AppendInt(StringBuilder text, string name, int value)
        {
            text.Append(name).Append('=').Append(value.ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        private static void AppendComponent(StringBuilder text, float value)
        {
            text.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
